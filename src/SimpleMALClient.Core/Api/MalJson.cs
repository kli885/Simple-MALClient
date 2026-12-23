using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleMALClient.Core.Api;

public static class MalJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Turns a MAL error body ({"error": "...", "message": "..."}) into readable text.</summary>
    public static string DescribeError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var message = root.TryGetProperty("message", out var m) ? m.GetString() : null;
            var error = root.TryGetProperty("error", out var e) ? e.GetString() : null;
            var text = string.Join(" - ", new[] { error, message }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (text.Length > 0) return text;
        }
        catch (JsonException)
        {
        }
        body = body.Trim();
        return body.Length > 200 ? body[..200] + "…" : body;
    }
}
