"""Polite HTTP client: the single place politeness (UA, pacing, retry) is enforced."""
import hashlib
import json
import os
import time
from collections.abc import Mapping
from pathlib import Path
from typing import TYPE_CHECKING, Callable

import httpx

if TYPE_CHECKING:
    # Only for the `robots` type hint below -- a runtime import here would cycle (robots.py
    # already imports FetchError/PoliteClient from this module).
    from warhub_acquisition.acquire.robots import RobotsPolicy

UA = "warhub-catalog-bot/1.0 (+https://github.com/WarHub/warhub-catalog)"

# Generic evergreen-browser UA for the rare descriptor whose origin WAF hard-403s any
# non-browser UA on public, unauthenticated catalog endpoints (politeness.uaProfile: browser --
# see runner.run_source). This changes ONLY the identification string: pacing, retry, robots
# handling and the request footprint stay exactly as configured. Each descriptor using it must
# document why (live-verified 403) inline. Kept deliberately version-frozen: rotating it per
# release would be UA-cloaking churn for zero benefit.
BROWSER_UA = (
    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
    "(KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36"
)

_MAX_ATTEMPTS = 3

# How long a client waits when a site answers 429, and 429 ONLY. A 429 carries the site's own answer
# to "when may I ask again?" (`Retry-After`), and waiting it out is both the polite and the working
# response: Shopify's edge says `retry-after: 60` on the first request of a run and serves the next
# one normally (measured on tistaminis.com, 2026-12-23).
#
# UNTIL THEN THE CEILING WAS 30 SECONDS, so that same answer made the client give up at once. Every
# Shopify source was dropped on its first request on any night the shared runner address was
# throttled, and in detail fetching the client went on to the next URL two seconds after being asked
# to wait sixty.
#
# Two ceilings, because a wait is only affordable if the job still finishes (`timeout-minutes`; a
# cancelled job saves nothing): one per answer, and one for everything a client, i.e. one source's
# run, spends waiting. Past either, the request fails as rate-limited instead of being retried
# sooner than the site asked. A 5xx is deliberately NOT subject to them: it is an upstream fault,
# not a throttle, and its FetchError fails the run rather than degrading it.
_MAX_RETRY_AFTER_SECONDS = 120.0
_MAX_THROTTLE_WAIT_SECONDS = 900.0


def _parses_as_json(response: httpx.Response) -> bool:
    try:
        response.json()
    except ValueError:
        # Poison 2xx body (e.g. an empty response from a misbehaving edge/CDN): never let
        # json.JSONDecodeError escape the client's FetchError contract. Shared by every
        # JSON-accepting method (get_json_response, post_json) so there is exactly one
        # "does this 2xx body actually parse" check in the whole client.
        return False
    return True


def _looks_like_edge_rate_block(response: httpx.Response) -> bool:
    """True when a non-2xx response looks like a Cloudflare-style edge/anti-bot block rather than
    an origin decision. Used only to classify a 403: the public product endpoints this bot fetches
    never require authentication, so a 403 fronted by Cloudflare is a bot-detection/rate wall
    (throttle us -> treat as rate-limited/degraded, retry next run), whereas a 403 with no edge
    signature is left as a genuine error so a real misconfiguration still fails loudly. `cf-ray`
    is present on every Cloudflare-served response (including its challenge/block pages), and a
    `Server: cloudflare` header is the other unambiguous tell."""
    if "cloudflare" in response.headers.get("Server", "").lower():
        return True
    return "cf-ray" in response.headers


def is_bot_challenge(headers: Mapping[str, str]) -> bool:
    """True when Cloudflare answered with a challenge page (`cf-mitigated: challenge`, its
    documented marker for one) instead of passing the request on. That is a site deciding not to
    serve automated clients, not a site asking them to slow down: no wait and no later run gets
    through it, and this bot does not try to look like something else."""
    return headers.get("cf-mitigated", "").strip().lower() == "challenge"


class FetchError(Exception):
    """Raised when a URL could not be fetched after retries.

    `rate_limited` distinguishes an upstream throttle/anti-bot block (which the pipeline treats as
    a DEGRADED, retry-next-run condition -- see cli._run_acquire / acquire/health.py) from a
    genuine fault. A 429 is ALWAYS a rate-limit; a 403 only counts as one when the caller passes
    `rate_limited=True` (PoliteClient._request does so on an edge-block signature -- see
    `_looks_like_edge_rate_block`); every other status defaults to a real error.

    `blocked` marks the one kind of `rate_limited` that no retry will clear: a challenge page (see
    `is_bot_challenge`). Such a source does not fail the run either, but it is reported as blocked,
    because "retries next run" would be untrue.

    `out_of_time` marks a request that was never sent, because the run's time was up (see
    `PoliteClient`'s `deadline`).

    `location` is where a 3xx answer sends the reader. The client follows no redirect, because where
    a page now leads is for the strategy to judge.
    """

    def __init__(
        self, url: str, status: int | None, *, rate_limited: bool | None = None, blocked: bool = False,
        out_of_time: bool = False, location: str | None = None,
    ) -> None:
        self.url = url
        self.location = location
        self.status = status
        self.blocked = blocked
        self.out_of_time = out_of_time
        self.rate_limited = (status == 429 or blocked) if rate_limited is None else rate_limited
        super().__init__(f"no time left to fetch {url}" if out_of_time else f"failed to fetch {url} (status={status})")

    @property
    def ends_queue(self) -> bool:
        """Whether the rest of a detail queue would fare no better this run, so that a strategy leaves
        it for the next one: the site has asked for longer waits than the client may take, or the
        run's time is up. Any other failure is one page's own."""
        return self.status == 429 or self.out_of_time


class RobotsDisallowedError(Exception):
    """A robots.txt policy disallows fetching a URL. Carries machine-readable details, mirroring
    `SourceContractError`/`FetchError`'s `message, details: dict` shape.

    Raised from two places, deliberately:

    1. `runner.run_source`'s base-URL preflight (BEFORE any strategy runs, checking only
       `descriptor.baseUrl`) -- a fast, loud, early failure that gives a better error before any
       strategy-specific work happens. Its `details` includes `"source"` (the descriptor id),
       since `runner.py` knows which source it's checking.
    2. `PoliteClient._request` (below) -- the REAL guarantee this closes: EVERY outgoing request,
       for every strategy, is checked against whatever policy is attached to the client (see
       `PoliteClient.__init__`'s `robots` parameter), not just the base URL. A site that allows
       `/` but disallows some path a strategy actually fetches (e.g. `/products.json`) is caught
       HERE, even though the base-URL preflight alone would have missed it. Its `details` has no
       `"source"` key -- `PoliteClient` is a generic HTTP client with no notion of which
       descriptor it belongs to.
    """

    def __init__(self, message: str, details: dict) -> None:
        self.details = details
        super().__init__(message)


class PoliteClient:
    def __init__(
        self,
        base_url: str | None,
        rps: float = 0.5,
        user_agent: str = UA,
        transport: httpx.BaseTransport | None = None,
        sleep: Callable[[float], None] = time.sleep,
        timeout: float = 30.0,
        robots: "RobotsPolicy | None" = None,
        robots_user_agent: str | None = None,
        deadline: float | None = None,
    ) -> None:
        # Explicit timeout, default 30s -- httpx's own default is 5s, which real slow-but-healthy
        # endpoints blow through: Wayback CDX data pages are 200KB+ and took 3-7s+ in live
        # controller probes (2026-07-13), so at 5s every CDX page fetch became three straight
        # transport timeouts -> FetchError(status=None), killing both arc-* sources' first
        # harvest. Descriptors can raise it further via `politeness.timeoutSeconds` (see
        # runner.run_source), e.g. 60 for the arc-* Wayback sources.
        self._min_interval = 1.0 / rps if rps > 0 else 0.0
        self._sleep = sleep
        self._last_request_at: float | None = None
        self._throttle_waited = 0.0  # seconds spent honouring 429s; see _MAX_THROTTLE_WAIT_SECONDS
        # The `time.monotonic()` after which no request is sent: each raises a `FetchError` marked
        # `out_of_time` instead. A strategy's detail queue then ends the way its budget ends it, and
        # what the run has read is saved, where a cancelled job loses the source's whole night.
        self._deadline = deadline
        self.unsent = 0  # requests refused because the deadline had passed
        self._user_agent = user_agent
        # Robots rules are always evaluated under the canonical bot token, even when the
        # PRESENTED UA is a browser profile (politeness.uaProfile: browser): matching our own
        # rules under a generic browser string would silently skip a site's explicit
        # `warhub-catalog-bot` group -- the bot token is the honest, stricter match.
        self._robots_user_agent = robots_user_agent or user_agent
        # `None` (the default) means "no robots checking" -- used for tests, for the bare probe
        # client `runner.run_source` uses to fetch robots.txt itself (checking robots against the
        # robots.txt fetch would be nonsensical), and for `ignoreRobots: true` descriptors (see
        # acquire/robots.py's module docstring). When set, EVERY request this client makes is
        # checked in `_request` below -- the per-request guarantee, not just a base-URL preflight.
        self._robots = robots
        self._client = httpx.Client(
            base_url=base_url or "",
            headers={"User-Agent": user_agent},
            transport=transport,
            timeout=timeout,
        )
        # Opt-in on-disk GET cache for LOCAL iteration: set WARHUB_HTTP_CACHE_DIR to a directory and
        # every 200 GET (media-API pages, the ~10 MB of trade workbooks, ...) is served from disk on
        # re-runs instead of re-downloaded. Keyed by the fully-resolved URL (params included, request
        # headers -- e.g. the rotating X-WP-Nonce -- excluded, since they don't change the response
        # body). Never expires: delete the directory to refresh. CI never sets the var, so CI always
        # fetches live. Off by default -- a no-op unless the env var is present.
        cache_dir = os.environ.get("WARHUB_HTTP_CACHE_DIR") or None
        self._cache_dir = Path(cache_dir) if cache_dir else None
        if self._cache_dir is not None:
            self._cache_dir.mkdir(parents=True, exist_ok=True)

    def _cache_paths(self, method: str, url: str, params: dict | None) -> tuple[Path, Path]:
        full = str(self._client.build_request(method, url, params=params).url)
        digest = hashlib.sha256(f"{method} {full}".encode()).hexdigest()
        assert self._cache_dir is not None
        base = self._cache_dir / digest
        return base, base.with_suffix(".headers")

    # The cached body is response.content -- httpx has ALREADY decoded any gzip/deflate
    # transfer encoding by then. Replaying the original Content-Encoding header over that
    # decoded body makes httpx try to decompress it a second time on read (DecodingError
    # "incorrect header check" -- live-hit 2026-07-23 on Shopify /products.json, which gzips).
    # Strip the encoding/length framing headers on BOTH write and read: write so new entries
    # are clean, read so caches written before this fix still replay fine.
    _CACHE_STRIP_HEADERS = ("content-encoding", "content-length", "transfer-encoding")

    @classmethod
    def _clean_cache_headers(cls, headers: dict) -> dict:
        return {k: v for k, v in headers.items() if k.lower() not in cls._CACHE_STRIP_HEADERS}

    def _cache_read(self, method: str, url: str, params: dict | None) -> "httpx.Response | None":
        if self._cache_dir is None:
            return None
        body_path, headers_path = self._cache_paths(method, url, params)
        if not body_path.exists():
            return None
        headers = json.loads(headers_path.read_text("utf-8")) if headers_path.exists() else {}
        return httpx.Response(
            200, content=body_path.read_bytes(), headers=self._clean_cache_headers(headers),
            request=self._client.build_request(method, url, params=params),
        )

    def _cache_write(self, method: str, url: str, params: dict | None, response: httpx.Response) -> None:
        if self._cache_dir is None or response.status_code != 200:
            return
        body_path, headers_path = self._cache_paths(method, url, params)
        body_path.write_bytes(response.content)
        headers_path.write_text(
            json.dumps(self._clean_cache_headers(dict(response.headers))), "utf-8"
        )

    @property
    def robots(self) -> "RobotsPolicy | None":
        """The `RobotsPolicy` attached to this client (`None` when robots checking is off -- see
        the constructor's `robots` parameter docs). Public on purpose: `_request` below is the
        checkpoint for every request THIS client makes via httpx, but a strategy that fetches
        through a different transport entirely (`playwright_wp.py`'s Chromium `page.goto`, which
        never calls `_request` -- see `acquire/robots.py`'s module docstring for the full story)
        still receives this same `PoliteClient` per the `Strategy` call signature and needs a way
        to enforce the identical policy itself, without a second robots.txt fetch."""
        return self._robots

    @property
    def user_agent(self) -> str:
        """Public counterpart to `robots` above -- a non-httpx strategy checking `robots.allows`
        itself needs the exact UA string this client would have sent, not a hardcoded guess.

        This is the PRESENTED UA. For a robots decision use `robots_user_agent` instead -- see
        there for why the difference bites."""
        return self._user_agent

    @property
    def robots_user_agent(self) -> str:
        """The UA a robots decision must be evaluated under -- always the canonical bot token, even
        when `uaProfile: browser` makes `user_agent` a browser string.

        Added 2026-08-05 because `playwright_wp.py` was reading `user_agent` for its own
        `robots.allows` call, which is the one place that difference is reachable. Under a browser
        profile `_select_group` reduces the presented UA to `mozilla`, so it matches no
        `warhub-catalog-bot` group a site might publish; the only thing still catching such a rule
        was `PRODUCT_TOKEN` happening to be the second entry in `RobotsPolicy._tokens`. That is a
        correct outcome resting on an accident, and the accident got thinner when the third token
        was retired. No source is affected today (mfr-cmon, the sole playwright_wp source, sets no
        uaProfile), which is exactly why it should be fixed before one is."""
        return self._robots_user_agent

    def _pace(self) -> None:
        now = time.monotonic()
        if self._last_request_at is not None:
            wait = self._min_interval - (now - self._last_request_at)
            if wait > 0:
                self._sleep(wait)
        self._last_request_at = time.monotonic()

    def _backoff_delay(self, attempt: int, retry_after: str | None) -> float:
        if retry_after is not None:
            try:
                return float(retry_after)
            except ValueError:
                pass
        return float(2**attempt)

    def _request(
        self,
        url: str,
        params: dict | None = None,
        accept: Callable[[httpx.Response], bool] | None = None,
        method: str = "GET",
        json_body: object | None = None,
        headers: dict | None = None,
        allow_statuses: tuple[int, ...] = (),
    ) -> httpx.Response:
        # Per-request robots.txt enforcement -- BEFORE pacing/sending, and before the retry loop
        # (the target URL doesn't change across retries, so there's nothing to re-check). This is
        # the real compliance guarantee: a base-URL-only preflight (see runner.run_source) can
        # miss a site that allows `/` but disallows a specific path a strategy actually fetches
        # (e.g. `/products.json`); checking HERE, at the single choke point every request already
        # passes through, means every fetched URL is checked, not just the base URL. Cheap: no
        # network call, `build_request` only resolves the final URL (relative `url` merged against
        # `self._client`'s `base_url`, exactly as the real request will resolve it) and
        # `RobotsPolicy.allows` is a pure in-memory check over the already-parsed policy.
        if self._robots is not None:
            full_url = str(self._client.build_request(method, url, params=params).url)
            if not self._robots.allows(full_url, self._robots_user_agent):
                disallow = self._robots.disallowed_by(full_url, self._robots_user_agent)
                token, rule = disallow if disallow is not None else (self._robots_user_agent, None)
                rule_detail = f" ({rule})" if rule else ""
                raise RobotsDisallowedError(
                    f"robots.txt disallows fetching {full_url} for user-agent {token!r}{rule_detail}",
                    {"type": "robots-disallowed", "url": full_url, "userAgent": token, "rule": rule},
                )

        if self._deadline is not None and time.monotonic() >= self._deadline:
            self.unsent += 1
            raise FetchError(url, None, out_of_time=True)

        last_status: int | None = None
        for attempt in range(_MAX_ATTEMPTS):
            self._pace()
            try:
                response = self._client.request(method, url, params=params, json=json_body, headers=headers)
            except httpx.TransportError:
                last_status = None
                if attempt < _MAX_ATTEMPTS - 1:
                    self._sleep(self._backoff_delay(attempt, None))
                    continue
                raise FetchError(url, None) from None

            if response.status_code == 429 or response.status_code >= 500:
                last_status = response.status_code
                if attempt < _MAX_ATTEMPTS - 1:
                    delay = self._backoff_delay(attempt, response.headers.get("Retry-After"))
                    if response.status_code == 429:
                        # Wait as asked, or stop: never retry sooner than the site said. 429-only ON
                        # PURPOSE, see the comment on the two ceilings.
                        if (
                            delay > _MAX_RETRY_AFTER_SECONDS
                            or self._throttle_waited + delay > _MAX_THROTTLE_WAIT_SECONDS
                        ):
                            raise FetchError(url, last_status)
                        self._throttle_waited += delay
                    self._sleep(delay)
                    continue
                raise FetchError(url, last_status)

            if response.status_code in allow_statuses:
                # The caller declared this status a legitimate, body-bearing outcome rather than a
                # failure, so hand the response back instead of raising. Added for the
                # gw-webstore-paints strategy, whose ONLY way to learn warhammer.com's rotating
                # Next.js buildId is the body of a deliberate 404 (every HTML route is behind a
                # bot wall; see that module's docstring). Deliberately narrow: 429/5xx are matched
                # earlier, so their retry/backoff behaviour is untouched and cannot be waived, and
                # the default `()` leaves every existing caller byte-identical.
                return response

            if not (200 <= response.status_code < 300):
                # Any other non-2xx (404, and — per the goblingaming incident — a
                # 301 redirect with follow_redirects off) is not a politeness/transient
                # concern, so surface it immediately via the same FetchError contract
                # instead of leaking an empty/poison body or an httpx.HTTPStatusError
                # to callers. No retry: redirects and client errors won't fix themselves.
                # Exception: a Cloudflare-style 403 is an edge rate/anti-bot block, not an origin
                # decision, so flag it rate_limited (-> degraded, retry next run) -- but only when
                # the response actually carries an edge signature, so a genuine 403 still fails.
                blocked = is_bot_challenge(response.headers)
                rate_limited = blocked or (
                    response.status_code == 403 and _looks_like_edge_rate_block(response)
                )
                raise FetchError(
                    url, response.status_code, rate_limited=rate_limited, blocked=blocked,
                    location=response.headers.get("Location"),
                )

            if accept is not None and not accept(response):
                # 2xx but the payload failed the caller's validation (e.g. get_json's
                # body doesn't parse as JSON). Observed live: Shopify's edge returning
                # empty-body 200s. Treat like any other transient failure and retry
                # with the same backoff loop before giving up.
                last_status = response.status_code
                if attempt < _MAX_ATTEMPTS - 1:
                    self._sleep(self._backoff_delay(attempt, None))
                    continue
                raise FetchError(url, last_status)

            return response

        raise FetchError(url, last_status)  # unreachable safeguard

    def get_response(
        self,
        url: str,
        params: dict | None = None,
        headers: dict | None = None,
        allow_statuses: tuple[int, ...] = (),
    ) -> httpx.Response:
        """Like `get_json`/`get_text` but returns the full response (headers + body).

        `get_text` is a thin wrapper over this so there is exactly one request/retry/pacing
        code path for the raw-response case.

        No body validation happens at this layer: a 2xx response is returned as-is
        regardless of its content (e.g. non-JSON bodies are fine here — only
        `get_json`/`get_json_response` treat an unparseable body as transient).

        `headers` mirrors `post_json`'s parameter of the same name: per-request extra headers
        merged over the client's own (added for the gw-trade-sheets strategy, whose media API
        requires a public, rotating `X-WP-Nonce` header on GET -- see that module's docstring).

        `allow_statuses` opts specific non-2xx statuses out of the FetchError contract so their
        BODY can be read (see `_request`). Such a response is never written to the offline cache:
        the cache replays everything it holds as a 200, which would silently turn a
        deliberately-fetched error page into an apparent success for some later caller.
        """
        cached = self._cache_read("GET", url, params)
        if cached is not None:
            return cached
        response = self._request(url, params, headers=headers, allow_statuses=allow_statuses)
        if 200 <= response.status_code < 300:
            self._cache_write("GET", url, params, response)
        return response

    def get_json_response(
        self, url: str, params: dict | None = None, headers: dict | None = None
    ) -> tuple[object, httpx.Headers]:
        """Like `get_json` but also exposes response headers.

        Added for the woo strategy (Task 8 fix wave 1): WooCommerce's Store API signals total
        result count via the `X-WP-Total` response header, not the JSON body, so pagination
        needs header access -- but `get_response` deliberately skips body validation, and
        enumeration was calling it and then unguarding `response.json()`, bypassing the very
        poison-2xx-body protection `get_json`'s `accept` hook exists to provide (an
        empty/malformed 200 body would crash the run instead of being retried). `get_json` is
        now a thin wrapper over this so there is exactly one retry+accept code path for the
        JSON case; its signature/behavior is unchanged.
        """
        cached = self._cache_read("GET", url, params)
        if cached is not None:
            return cached.json(), cached.headers
        response = self._request(url, params, accept=_parses_as_json, headers=headers)
        self._cache_write("GET", url, params, response)
        return response.json(), response.headers

    def get_json(self, url: str, params: dict | None = None) -> object:
        return self.get_json_response(url, params)[0]

    def get_text(self, url: str) -> str:
        return self.get_response(url).text

    def post_json(self, url: str, json_body: object, headers: dict | None = None) -> object:
        """POST a JSON body, return the parsed JSON response body.

        Added for the algolia strategy (Task 9): Algolia's search endpoint is a POST, and needs
        two auth headers per request (`x-algolia-application-id`/`x-algolia-api-key`) rather than
        the client-wide `User-Agent` default. Goes through the exact same `_request`
        retry/pacing/accept machinery every other method uses (same poison-2xx-body protection as
        `get_json_response`, via the shared `_parses_as_json` check) -- no separate request path,
        no separate httpx.Client instance.
        """
        response = self._request(url, method="POST", json_body=json_body, headers=headers, accept=_parses_as_json)
        return response.json()
