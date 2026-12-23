using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SimpleMALClient.Core.Api;

/// <summary>Sends GraphQL queries (AniList and AnimeThemes both work this way). Neither needs an account or key.</summary>
internal static class GraphQl
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="service">Name for error messages, e.g. "AniList".</param>
    /// <exception cref="HttpRequestException">It couldn't be reached, or answered with an error.</exception>
    public static async Task<T> QueryAsync<T>(
        HttpClient http, string service, string endpoint, string query, object variables, CancellationToken ct) where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new { query, variables }),
            };
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await http.SendAsync(request, ct);

            // Both limit how many requests you can send a minute, and say how long to wait when you go over.
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt == 0)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10);
                await Task.Delay(wait < TimeSpan.FromSeconds(60) ? wait : TimeSpan.FromSeconds(60), ct);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"{service} returned {(int)response.StatusCode} {response.StatusCode}", null, response.StatusCode);
            }

            var body = await response.Content.ReadFromJsonAsync<Response<T>>(Json, ct);
            if (body?.Data is null)
                throw new HttpRequestException($"{service} returned an error: {body?.Errors?.FirstOrDefault()?.Message ?? "no data"}");
            return body.Data;
        }
    }

    private sealed class Response<T> where T : class
    {
        public T? Data { get; set; }
        public List<Error>? Errors { get; set; }
    }

    private sealed class Error
    {
        public string? Message { get; set; }
    }
}
