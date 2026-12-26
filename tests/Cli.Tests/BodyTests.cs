using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;

namespace WarHub.Catalog.Cli.Tests;

public class BodyTests
{
    [Fact]
    public void What_a_person_must_look_at_comes_first_and_long_lists_are_cut()
    {
        var night = new Night(new(["weekly"], ["both"]))
        {
            Rosters = new(new Dictionary<string, RosterFile>(StringComparer.Ordinal) { ["warhammer-colour"] = new() { Brand = "Warhammer Colour", BrandSlug = "warhammer-colour", Releases = [] } }, ["refused"]),
            Guard = new([new(GuardFate.Lost, "iron/1001", "9900000000011"), .. Enumerable.Range(10, 12).Select(number => new GuardFinding(GuardFate.CodeDropped, $"iron/{number}", $"{number}"))]),
            Check = new([new("data/a.yaml", 7, "wrong")], [new("data/b.yaml", null, "idle")]),
            Coverage = "## Catalog coverage\n\n| table |\n",
        };
        night.Failed.Add(new("products", "line one\nline two"));

        Assert.Equal("""
            What shops and makers list today, and the products that follow from it.

            **Run:** https://example.org/run/1

            **Trigger:** schedule

            :warning: A group of sources failed or was cut off. The page of the run says which.

            ### :rotating_light: Failed: products

            The evidence was saved before and is good. The files of these stages are still those of `main`. Do not merge until this is understood.

            **products**

            ```
            line one
            line two
            ```

            ### :rotating_light: Barcodes: published ones are gone

            No record holds them any more. Do not merge before each is found again or declared in `data/catalog/withdrawn-eans.yaml`.

            #### Lost barcodes of products

            - iron/1001 had 9900000000011 and has none now

            #### Product codes that are gone (no loss)

            - iron/10 had the code 10, and no product has it now
            - iron/11 had the code 11, and no product has it now
            - iron/12 had the code 12, and no product has it now
            - iron/13 had the code 13, and no product has it now
            - iron/14 had the code 14, and no product has it now
            - iron/15 had the code 15, and no product has it now
            - iron/16 had the code 16, and no product has it now
            - iron/17 had the code 17, and no product has it now
            - iron/18 had the code 18, and no product has it now
            - iron/19 had the code 19, and no product has it now
            - and 2 more in the log of the run

            ### :rotating_light: Data checks: failed

            Do not merge until this is understood.

            - data/a.yaml:7: wrong

            To look at some time:

            - data/b.yaml: idle

            ### Sources carried over

            This run brought nothing new of these sources, and the branch held changes to them that `main` does not have, so their evidence is the branch's. That is expected of a source that is read once a week. Of any other, `data/review/acquisition-health.md` says why.

            - `weekly`

            The branch had changed these too, but `main` has changed them since, so `main`'s evidence stands:

            - `both`

            ### Paints of Games Workshop

            | brand | releases | current | upcoming | suspected-discontinued | discontinued |
            |---|---:|---:|---:|---:|---:|
            | warhammer-colour | 0 | 0 | 0 | 0 | 0 |

            Left out, because the sources contradict each other or do not say enough:

            - refused

            ## Catalog coverage

            | table |

            """.ReplaceLineEndings("\n"), Body.Of(night, "https://example.org/run/1", "schedule", "cancelled"));
    }

    [Fact]
    public void A_good_night_says_so_in_a_few_words()
    {
        var night = Good();
        Assert.Equal("What shops and makers list today, and the products that follow from it.\n\n### Barcodes: none moved\n\n### Data checks: passed\n\n### Sources carried over: none\n", Body.Of(night, null, null, "success"));
    }

    [Fact]
    public void Only_a_failed_stage_a_lost_barcode_or_a_broken_rule_needs_a_person()
    {
        var (failed, lost, broken, fine) = (Good(), Good(), Good(), Good());
        failed.Failed.Add(new("rosters", "no"));
        lost.Guard = new([new(GuardFate.Lost, "iron/1001", "9900000000011")]);
        broken.Check = new([new("data/a.yaml", null, "wrong")], []);
        fine.Guard = new([new(GuardFate.Repackaged, "iron/1001", "9900000000011", HeldBy: ["iron/1002"])]);
        fine.Check = new([], [new("data/b.yaml", null, "idle")]);
        Assert.Equal([true, true, true, false], ((Night[])[failed, lost, broken, fine]).Select(night => night.IsBad));
    }

    private static Night Good() => new(new([], [])) { Guard = new([]), Check = new([], []) };
}
