using System.Security.Cryptography;
using System.Text;

namespace Capture2AI.Backend;

/// <summary>
/// Python <c>cryptography.fernet.Fernet</c> 互換の認証付き暗号（旧 <c>crypto.py</c> 移植）。
/// 既存 DB(app_config) の Fernet 暗号値を**同じ APP_ENCRYPTION_KEY で復号**するために BCL のみで実装する。
///
/// Fernet token = base64url( 0x80 ‖ timestamp[8] ‖ IV[16] ‖ AES-128-CBC暗号文 ‖ HMAC-SHA256[32] )。
/// 鍵(url-safe base64 32byte) = 先頭16B=HMAC 署名鍵 / 後半16B=AES 鍵。
/// TTL は検証しない（旧実装も decrypt に ttl を渡していない）。
/// </summary>
public sealed class FernetCrypto(BackendOptions options)
{
    private const byte Version = 0x80;

    /// <summary>鍵が Fernet 形式（url-safe base64 32byte）か検証。不正は例外。</summary>
    public static void ValidateKey(string key)
    {
        byte[] raw;
        try
        {
            raw = Base64UrlDecode(key);
        }
        catch
        {
            throw new InvalidOperationException("APP_ENCRYPTION_KEY が不正です（Fernet 用 url-safe base64 32byte が必要）。");
        }
        if (raw.Length != 32)
            throw new InvalidOperationException("APP_ENCRYPTION_KEY が不正です（Fernet 用 url-safe base64 32byte が必要）。");
    }

    public string Encrypt(string plaintext)
    {
        var (signingKey, encKey) = SplitKey();
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Span<byte> ts = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(ts, timestamp);

        var iv = RandomNumberGenerator.GetBytes(16);
        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = encKey;
        aes.IV = iv;
        var ciphertext = aes.EncryptCbc(Encoding.UTF8.GetBytes(plaintext), iv, PaddingMode.PKCS7);

        var payload = new byte[1 + 8 + 16 + ciphertext.Length];
        payload[0] = Version;
        ts.CopyTo(payload.AsSpan(1, 8));
        iv.CopyTo(payload.AsSpan(9, 16));
        ciphertext.CopyTo(payload.AsSpan(25));

        var hmac = HMACSHA256.HashData(signingKey, payload);
        var token = new byte[payload.Length + hmac.Length];
        payload.CopyTo(token.AsSpan());
        hmac.CopyTo(token.AsSpan(payload.Length));
        return Base64UrlEncode(token);
    }

    public string Decrypt(string token)
    {
        var (signingKey, encKey) = SplitKey();
        byte[] data;
        try
        {
            data = Base64UrlDecode(token);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("decryption failed", ex);
        }
        // 0x80 ‖ ts[8] ‖ iv[16] ‖ ciphertext ‖ hmac[32] = 最小 57 バイト（暗号文は最低 1 ブロック 16B）。
        if (data.Length < 1 + 8 + 16 + 16 + 32 || data[0] != Version)
            throw new InvalidOperationException("decryption failed");

        var payload = data.AsSpan(0, data.Length - 32);
        var providedMac = data.AsSpan(data.Length - 32, 32);
        var expectedMac = HMACSHA256.HashData(signingKey, payload.ToArray());
        if (!CryptographicOperations.FixedTimeEquals(providedMac, expectedMac))
            throw new InvalidOperationException("decryption failed"); // 改ざん/鍵不一致

        var iv = data.AsSpan(9, 16).ToArray();
        var ciphertext = data.AsSpan(25, data.Length - 32 - 25).ToArray();
        try
        {
            using var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = encKey;
            aes.IV = iv;
            var plain = aes.DecryptCbc(ciphertext, iv, PaddingMode.PKCS7);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("decryption failed", ex);
        }
    }

    private (byte[] signingKey, byte[] encKey) SplitKey()
    {
        var raw = Base64UrlDecode(options.EffectiveAppEncryptionKey());
        if (raw.Length != 32)
            throw new InvalidOperationException("APP_ENCRYPTION_KEY が不正です（Fernet 用 url-safe base64 32byte が必要）。");
        return (raw[..16], raw[16..]);
    }

    // Fernet は url-safe base64（'-'/'_'・パディング '=' あり）。
    internal static byte[] Base64UrlDecode(string s)
    {
        var t = s.Replace('-', '+').Replace('_', '/');
        switch (t.Length % 4)
        {
            case 2: t += "=="; break;
            case 3: t += "="; break;
        }
        return Convert.FromBase64String(t);
    }

    internal static string Base64UrlEncode(byte[] data)
        => Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_');
}
