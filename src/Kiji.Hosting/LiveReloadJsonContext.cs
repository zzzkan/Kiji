using System.Text.Json.Serialization;

namespace Kiji.Hosting;

[JsonSerializable(typeof(string[]))]
internal sealed partial class LiveReloadJsonContext : JsonSerializerContext;
