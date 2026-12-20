using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WarHub.CatalogStore;

/// <summary>
/// Shared YAML (de)serializer for all catalog data files. Deterministic and
/// stable: force-quotes ambiguous scalars, omits nulls, disables anchors/aliases.
/// </summary>
public static class CatalogSerializer
{
    public static ISerializer CreateSerializer() =>
        new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithEventEmitter(next => new QuotingEventEmitter(next))
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
            .DisableAliases()
            .Build();

    public static IDeserializer CreateDeserializer() =>
        new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

    /// <summary>
    /// For a file whose every key the model must own -- one the same tool reads AND rewrites, like
    /// a paint brand archive: an unknown key throws (YamlException) instead of being dropped. A
    /// lenient load of such a file is silent erasure, because the dropped key is gone from the
    /// next write.
    /// </summary>
    public static IDeserializer CreateStrictDeserializer() =>
        new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();
}
