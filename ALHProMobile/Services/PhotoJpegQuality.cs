using System.Text.Json;

namespace ALHProMobile.Services;

internal static class PhotoJpegQuality
{
    // Keep the previous encoder setting for legacy jobs and corrupt preferences.
    internal const int Default = 92;
    internal static int Resolve(int value) => value is >= 1 and <= 100 ? value : Default;

    internal static int FromJob(JsonElement request) =>
        request.ValueKind == JsonValueKind.Object &&
        request.TryGetProperty("jpegQuality", out var field) &&
        field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out int value)
            ? Resolve(value) : Default;
}
