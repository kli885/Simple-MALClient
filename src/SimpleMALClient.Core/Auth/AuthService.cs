using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using SimpleMALClient.Core.Api;

namespace SimpleMALClient.Core.Auth;

public class AuthException(string message) : Exception(message);

public sealed class NotSignedInException(string message = "You're not signed in to MyAnimeList.") : AuthException(message);

public sealed record TokenSet(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>
/// MyAnimeList OAuth 2 sign-in for a public (no client secret) desktop app.
/// Uses PKCE with the "plain" method (the only one MAL supports) and a localhost redirect.
/// </summary>
public sealed class AuthService(string clientId, string redirectUri, TokenStore store, HttpClient http)
{
    private const string AuthorizeEndpoint = "https://myanimelist.net/v1/oauth2/authorize";
    private const string TokenEndpoint = "https://myanimelist.net/v1/oauth2/token";
    private const string UnreservedChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private TokenSet? _tokens;

    public string ClientId { get; } = clientId;
    public string RedirectUri { get; } = redirectUri;
    public bool IsSignedIn => _tokens is not null;

    public void LoadSavedTokens() => _tokens = store.Load();

    /// <summary>Opens the browser at MAL's login page and waits for it to redirect back to us.</summary>
    public async Task SignInAsync(CancellationToken ct)
    {
        var verifier = RandomNumberGenerator.GetString(UnreservedChars, 96);
        var state = RandomNumberGenerator.GetString(UnreservedChars, 32);

        // Start listening before the browser opens so we can't miss the redirect.
        using var listener = new LoopbackListener(RedirectUri);

        var url = $"{AuthorizeEndpoint}?response_type=code" +
                  $"&client_id={Uri.EscapeDataString(ClientId)}" +
                  $"&code_challenge={verifier}&code_challenge_method=plain" +
                  $"&state={state}&redirect_uri={Uri.EscapeDataString(RedirectUri)}";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        var query = await listener.WaitForCallbackAsync(ct);

        if (query.TryGetValue("error", out var error))
        {
            query.TryGetValue("message", out var message);
            throw new AuthException(error == "access_denied"
                ? "Sign-in was cancelled on MyAnimeList."
                : $"MyAnimeList refused the sign-in: {message ?? error}");
        }
        if (!query.TryGetValue("state", out var returnedState) || returnedState != state)
            throw new AuthException("Sign-in response didn't match this request. Please try again.");
        if (!query.TryGetValue("code", out var code))
            throw new AuthException("MyAnimeList didn't return an authorization code.");

        var tokens = await RequestTokensAsync(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = verifier,
        }, ct);

        _tokens = tokens;
        store.Save(tokens);
    }

    public void SignOut()
    {
        _tokens = null;
        store.Delete();
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        var tokens = _tokens ?? throw new NotSignedInException();
        if (tokens.ExpiresAt - DateTimeOffset.UtcNow > RefreshMargin)
            return tokens.AccessToken;
        return await RefreshAsync(tokens.AccessToken, ct);
    }

    /// <summary>Gets a new access token. If another call already refreshed past <paramref name="staleToken"/>, reuses it.</summary>
    public async Task<string> RefreshAsync(string staleToken, CancellationToken ct)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            var tokens = _tokens ?? throw new NotSignedInException();
            if (tokens.AccessToken != staleToken)
                return tokens.AccessToken;

            TokenSet fresh;
            try
            {
                fresh = await RequestTokensAsync(new Dictionary<string, string>
                {
                    ["client_id"] = ClientId,
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = tokens.RefreshToken,
                }, ct);
            }
            catch (AuthException)
            {
                // Refresh token is no longer valid (expired or revoked): the user has to log in again.
                SignOut();
                throw new NotSignedInException("Your MyAnimeList session has expired. Please sign in again.");
            }

            _tokens = fresh;
            store.Save(fresh);
            return fresh.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<TokenSet> RequestTokensAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new AuthException($"MyAnimeList rejected the sign-in ({(int)response.StatusCode}): {MalJson.DescribeError(body)}");

        var token = JsonSerializer.Deserialize<TokenResponse>(body, MalJson.Options)
                    ?? throw new AuthException("MyAnimeList returned an empty token response.");
        return new TokenSet(token.AccessToken, token.RefreshToken, DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn));
    }

    private sealed class TokenResponse
    {
        public string AccessToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public int ExpiresIn { get; set; }
    }
}
