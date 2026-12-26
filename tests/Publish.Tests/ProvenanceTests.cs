namespace WarHub.Catalog.Publish.Tests;

public class ProvenanceTests
{
    [Theory]
    [InlineData("2026.1.5")]
    [InlineData("2026.1.5.2", "v2026.1.5")]
    [InlineData("2026.1.5.3", "v2026.1.5", "v2026.1.5.2", "v2026.1.6", "v2026.1.4.9")]
    [InlineData("2026.1.5", "v2026.1.5.2", "2026.1.5")]
    public void The_next_version_is_the_first_of_the_day_without_a_tag(string version, params string[] tags) =>
        Assert.Equal(version, Provenance.NextVersion(new(2026, 1, 5), tags));
}
