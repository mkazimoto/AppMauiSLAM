using System.Text.Json.Serialization;

namespace LidarSlam.Core;

[JsonSerializable(typeof(SavedMap))]
[JsonSerializable(typeof(SerialSettings))]
internal partial class SlamJsonContext : JsonSerializerContext
{
}
