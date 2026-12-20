# The "GW paint rosters" section of catalog-acquire.yml's PR body, from the JSON report
# tools/acquisition/scripts/gen_gw_paint_roster.py writes with --report: the releases of each
# brand by status, then every note the run made. A note that names a refusal or a conflict (the
# run withheld a value rather than guess) is listed with its lines, any other with its count.
#
#   jq -r -f .github/scripts/gw-roster-summary.jq <report.json>
def statuses: ["current", "upcoming", "suspected-discontinued", "discontinued"];
def flagged: test("conflict|refus|cycle|ambiguous|without|unlinked|exception|unusual");
def shown: 10;
def code: if test("`") then . else "`\(.)`" end;

.counts as $c
| [$c | to_entries[] | select(.key | startswith("status.")) | (.key | split(".")) as $k
    | {brand: $k[1], status: $k[-1], n: .value}] as $rows
| (statuses + ([$rows[].status] | unique | map(select(. as $s | statuses | index($s) | not)))) as $cols
| [$c | keys[] | select(startswith("releases.")) | ltrimstr("releases.")] as $brands
| (.lines // {} | to_entries) as $notes
| ( "| brand | releases | " + ($cols | join(" | ")) + " |",
    "|---|---:|" + ($cols | map("---:|") | join("")),
    ( $brands[] as $b
      | "| `\($b)` | \($c["releases." + $b]) | "
        + ($cols | map(. as $s | [$rows[] | select(.brand == $b and .status == $s) | .n] | add // 0 | tostring)
           | join(" | "))
        + " |" ),
    "",
    ( [$notes[] | select(.key | flagged)] as $f
      | if ($f | length) == 0 then "Nothing refused, nothing in conflict."
        else
          "**Refused or in conflict**, withheld rather than guessed (docs/adjudication.md says how to correct one):",
          "",
          ( $f[]
            | "- `\(.key)` (\(.value | length))",
              (.value[:shown][] | "  - \(code)"),
              (if (.value | length) > shown then "  - and \((.value | length) - shown) more (rerun the generator with --report to see them)" else empty end) )
        end ),
    ( [$notes[] | select(.key | flagged | not)] as $o
      | if ($o | length) == 0 then empty
        else "", "Other notes: " + ($o | map("`\(.key)` \(.value | length)") | join(", ")) + "."
        end ) )
