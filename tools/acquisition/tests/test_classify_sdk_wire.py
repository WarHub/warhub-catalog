"""The request the real `anthropic` SDK sends for `classify --llm` and `classify --propose-joins`.

Every other classify test fakes `client.messages.create(**kwargs)`, so it sees the keyword
arguments this repository passes and nothing the SDK builds from them. That blind spot is why
`anthropic` was once held below 1.0 by a comment instead of a test: a `temperature=0` the SDK had
stopped accepting would have passed every fake. Here the CLI builds the real `anthropic.Anthropic`
client, with only its transport swapped for an in-process stub, so these tests read the body and
headers the SDK actually puts on the wire. Nothing leaves the process.

API version 2026-10-21, which anthropic 2.x sends, answers `temperature`, `top_p` or `top_k` with
a 400 on every model, even at the default value.
"""
import json
from pathlib import Path

import anthropic
import httpx2
import pytest

from test_classify_joins import _accept_all_same_product, _product, write_products
from test_classify_llm import _accept_all, make_item, seed_taxonomy, write_queue
from warhub_acquisition.classify._llm_common import DEFAULT_MAX_TOKENS, DEFAULT_MODEL
from warhub_acquisition.cli import main
from warhub_acquisition.resolve.resolver import DataPaths
from warhub_acquisition.yamlio import read_yaml

API_VERSION = "2026-10-21"
SAMPLING_PARAMETERS = ("temperature", "top_p", "top_k")


class StubMessagesApi:
    """Answers POST /v1/messages in the API's response shape and keeps every request it got."""

    def __init__(self, respond) -> None:
        self._respond = respond
        self.requests: list[httpx2.Request] = []

    def handle(self, request: httpx2.Request) -> httpx2.Response:
        self.requests.append(request)
        body = json.loads(request.content)
        return httpx2.Response(
            200,
            json={
                "id": f"msg_stub_{len(self.requests)}",
                "type": "message",
                "role": "assistant",
                "model": body["model"],
                "content": [{"type": "text", "text": self._respond(body, len(self.requests))}],
                "stop_reason": "end_turn",
                "stop_sequence": None,
                "usage": {"input_tokens": 1, "output_tokens": 1},
            },
        )


@pytest.fixture
def real_sdk(monkeypatch):
    """Make the CLI's `anthropic.Anthropic(api_key=...)` the real client over a stub transport."""
    # Environment that would change where the request goes or what headers it carries.
    for name in ("ANTHROPIC_BASE_URL", "ANTHROPIC_CUSTOM_HEADERS"):
        monkeypatch.delenv(name, raising=False)
    monkeypatch.setenv("ANTHROPIC_API_KEY", "sk-test-not-real")
    real_client = anthropic.Anthropic

    def install(respond) -> StubMessagesApi:
        stub = StubMessagesApi(respond)
        monkeypatch.setattr(
            anthropic,
            "Anthropic",
            lambda api_key: real_client(
                api_key=api_key,
                max_retries=0,
                http_client=httpx2.Client(transport=httpx2.MockTransport(stub.handle)),
            ),
        )
        return stub

    return install


def messages_request_body(request: httpx2.Request) -> dict:
    assert request.method == "POST"
    assert request.url.path == "/v1/messages"
    assert request.headers["anthropic-version"] == API_VERSION
    body = json.loads(request.content)
    for name in SAMPLING_PARAMETERS:
        assert name not in body, f"`{name}` reaches the wire; API version {API_VERSION} rejects it with a 400"
    assert body["model"] == DEFAULT_MODEL
    assert body["max_tokens"] == DEFAULT_MAX_TOKENS
    assert isinstance(body["system"], str) and body["system"]
    assert [message["role"] for message in body["messages"]] == ["user"]
    return body


def test_classify_llm_sends_api_version_2026_10_21_and_no_sampling_parameters(tmp_path: Path, real_sdk) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_queue(paths, [make_item(0), make_item(1)])
    stub = real_sdk(_accept_all())

    exit_code = main(["classify", "--llm", "--data", str(tmp_path), "--run-date", "2026-07-12"])

    assert exit_code == 0
    assert len(stub.requests) == 1
    body = messages_request_body(stub.requests[0])
    assert [item["entity"] for item in json.loads(body["messages"][0]["content"])] == ["mfr/item-000", "mfr/item-001"]
    # The answer came back through the SDK's own response types and was applied.
    decisions = read_yaml(paths.classifications)
    assert sorted(decisions) == ["mfr/item-000", "mfr/item-001"]
    assert {decision["gameSystem"] for decision in decisions.values()} == {"age-of-sigmar"}


def test_propose_joins_sends_api_version_2026_10_21_and_no_sampling_parameters(tmp_path: Path, real_sdk) -> None:
    paths = DataPaths(tmp_path)
    write_products(
        paths,
        "games-workshop",
        [
            _product("games-workshop/AAA", "Widget", "games-workshop"),
            _product("games-workshop/BBB", "Widget", "games-workshop"),
        ],
    )
    stub = real_sdk(_accept_all_same_product())

    exit_code = main(["classify", "--propose-joins", "--data", str(tmp_path), "--run-date", "2026-07-12"])

    assert exit_code == 0
    assert len(stub.requests) == 1
    messages_request_body(stub.requests[0])
    proposals = read_yaml(paths.root / "review" / "join-proposals.yaml")["proposals"]
    assert [(p["verdict"], p["acceptedCandidate"]) for p in proposals] == [("same-product", True)]
