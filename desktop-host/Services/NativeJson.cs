using System.IO;
using System.Text.Json;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

internal static class NativeJson
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static T Deserialize<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Native core returned an empty response.");
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False &&
            typeof(T).GetProperty("Ok") == null)
        {
            var message = document.RootElement.TryGetProperty("message", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString() : null;
            throw new InvalidDataException(message ?? "Native operation failed.");
        }
        if (typeof(T) == typeof(DashboardPayload))
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("system", out var system) || system.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("memory", out var memory) || memory.ValueKind != JsonValueKind.Object)
            {
                var message = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var error)
                    ? error.GetString() : null;
                throw new InvalidDataException(message ?? "Native core returned an invalid dashboard.");
            }
        }
        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new InvalidDataException("Native core returned a null response.");
    }
}
