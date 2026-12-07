using Capture2AI.Backend;
using Xunit;

namespace Capture2AI.Backend.Tests;

public class FernetCryptoTests
{
    // Fernet 公式仕様(spec) のテストベクタ。Python cryptography で暗号化された値を C# 実装が復号できることを保証する
    // ＝既存 DB(app_config) の暗号値を同じ APP_ENCRYPTION_KEY で復号できる、の最小証明。
    private const string SpecKey = "cw_0x689RpI-jtRR7oE8h_eQsKImvJapLeSbXpwF4e4=";
    private const string SpecToken =
        "gAAAAAAdwJ6wAAECAwQFBgcICQoLDA0ODy021cpGVWKZ_eEwCGM4BLLF_5CV9dOPmrhuVUPgJobwOz7JcbmrR64jVmpU4IwqDA==";

    private static FernetCrypto Make(string key) => new(new BackendOptions { AppEncryptionKey = key });

    [Fact]
    public void Decrypt_official_spec_vector()
    {
        var plaintext = Make(SpecKey).Decrypt(SpecToken);
        Assert.Equal("hello", plaintext);
    }

    [Fact]
    public void Encrypt_then_decrypt_roundtrips()
    {
        var crypto = Make(SpecKey);
        const string secret = "sk-proj-EXAMPLE-12345 日本語も";
        var token = crypto.Encrypt(secret);
        Assert.NotEqual(secret, token);
        Assert.Equal(secret, crypto.Decrypt(token));
    }

    [Fact]
    public void Decrypt_with_wrong_key_throws()
    {
        // 別の有効な Fernet 鍵では HMAC 検証に失敗して復号できない（改ざん/鍵不一致検知）。
        const string otherKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="; // 32バイト 0 の鍵（形式は妥当）
        Assert.Throws<InvalidOperationException>(() => Make(otherKey).Decrypt(SpecToken));
    }

    [Fact]
    public void ValidateKey_rejects_bad_format()
    {
        Assert.Throws<InvalidOperationException>(() => FernetCrypto.ValidateKey("not-a-valid-key"));
        FernetCrypto.ValidateKey(SpecKey); // 正常鍵は例外を投げない
    }
}
