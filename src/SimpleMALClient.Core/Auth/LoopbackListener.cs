using System.Net;
using System.Text;
using System.Web;

namespace SimpleMALClient.Core.Auth;

/// <summary>Tiny HTTP server on localhost that catches MAL's OAuth redirect.</summary>
internal sealed class LoopbackListener : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly string _callbackPath;

    public LoopbackListener(string redirectUri)
    {
        var uri = new Uri(redirectUri);
        if (uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)
            throw new AuthException($"The redirect URL must look like http://localhost:PORT/callback (got {redirectUri}).");

        _callbackPath = uri.AbsolutePath.TrimEnd('/');
        // Listening on the root avoids trailing-slash mismatches; we filter by path below.
        _listener.Prefixes.Add($"http://{uri.Host}:{uri.Port}/");
        try
        {
            _listener.Start();
        }
        catch (HttpListenerException e)
        {
            throw new AuthException(
                $"Couldn't listen on {uri.Host}:{uri.Port} for the sign-in callback ({e.Message}). " +
                "Is another program using that port, or another sign-in already in progress?");
        }
    }

    public async Task<Dictionary<string, string>> WaitForCallbackAsync(CancellationToken ct)
    {
        await using var _ = ct.Register(() =>
        {
            try { _listener.Stop(); } catch { /* already stopped */ }
        });

        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }

            var url = context.Request.Url!;
            if (!string.Equals(url.AbsolutePath.TrimEnd('/'), _callbackPath, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = 404; // e.g. /favicon.ico
                context.Response.Close();
                continue;
            }

            var parsed = HttpUtility.ParseQueryString(url.Query);
            var query = parsed.AllKeys
                .Where(k => k is not null)
                .ToDictionary(k => k!, k => parsed[k] ?? "");

            var success = query.ContainsKey("code");
            await RespondAsync(context.Response, success
                ? "You're signed in. You can close this tab and go back to Simple MALClient."
                : "Sign-in wasn't completed. You can close this tab and go back to Simple MALClient.");
            return query;
        }
    }

    private static async Task RespondAsync(HttpListenerResponse response, string message)
    {
        var html = $$"""
            <!doctype html><html><head><meta charset="utf-8"><title>Simple MALClient</title>
            <style>body{font-family:Segoe UI,sans-serif;background:#1c1c1c;color:#eee;display:flex;
            align-items:center;justify-content:center;height:100vh;margin:0}</style></head>
            <body><p>{{WebUtility.HtmlEncode(message)}}</p></body></html>
            """;
        var bytes = Encoding.UTF8.GetBytes(html);
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    public void Dispose()
    {
        try { _listener.Close(); } catch { /* ignore */ }
    }
}
