using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SimpleMALClient.Core.Api;

namespace SimpleMALClient.Core.Auth;

/// <summary>Saves login tokens to disk, encrypted with Windows DPAPI so only this Windows user can read them.</summary>
public sealed class TokenStore(string filePath)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MalClient.TokenStore.v1");

    public TokenSet? Load()
    {
        try
        {
            if (!File.Exists(filePath)) return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(filePath), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<TokenSet>(bytes, MalJson.Options);
        }
        catch (Exception e) when (e is CryptographicException or JsonException or IOException)
        {
            return null; // Corrupt or from another user: treat as signed out.
        }
    }

    public void Save(TokenSet tokens)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var json = JsonSerializer.SerializeToUtf8Bytes(tokens, MalJson.Options);
        File.WriteAllBytes(filePath, ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser));
    }

    public void Delete()
    {
        try { File.Delete(filePath); } catch (IOException) { }
    }
}
