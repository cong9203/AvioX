using System.Text.Json;
using System.Text.Json.Serialization;
using AvioX.Core.Models;

namespace AvioX.Core.Storage;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true,
    Converters =
    [
        typeof(JsonSettingsStore.LenientGlassTransparencyModeConverter),
        typeof(JsonSettingsStore.LenientResumePlaybackModeConverter)
    ])]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Dictionary<string, JsonPlaybackResumeStore.ResumeRecord>))]
internal sealed partial class AvioXCoreJsonContext : JsonSerializerContext;
