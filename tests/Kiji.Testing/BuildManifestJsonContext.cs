using System.Text.Json.Serialization;
using Kiji.Incremental;

namespace Kiji.Testing;

[JsonSerializable(typeof(BuildManifest))]
internal sealed partial class BuildManifestJsonContext : JsonSerializerContext;
