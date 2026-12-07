using Capture2AI.Backend;
using Capture2AI.Backend.Data;
using Capture2AI.Web.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Capture2AI.Backend.Tests;

public sealed class SecurityHardeningTests
{
    [Fact]
    public void GoogleIdTokenVerifier_fails_closed_when_no_audience_configured()
    {
        var id = new TestGoogleIdentity();
        var token = id.MintIdToken("sub-1", "u@example.com", "U", "any-aud", "https://accounts.google.com");
        var verifier = new GoogleIdTokenVerifier(
            new BackendOptions { AuthTestJwks = id.JwksJson, GoogleAllowedAudiences = [], GoogleClientId = "" },
            new TestHttpClientFactory());

        var ex = Assert.Throws<ApiException>(() => verifier.Verify(token));
        Assert.Equal("invalid_id_token", ex.Code);
    }

    [Fact]
    public void BackendOptions_production_enforces_postgres_case_insensitive_audiences_and_no_dev_flags()
    {
        var cfgSqlite = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IS_PRODUCTION"] = "true",
                ["DATABASE_URL"] = "SQLITE:///./sneaky.db",
            })
            .Build();
        var optSqlite = BackendOptions.FromConfiguration(cfgSqlite);
        Assert.Throws<InvalidOperationException>(() => optSqlite.EffectiveDatabaseUrl());
        Assert.Throws<InvalidOperationException>(() => optSqlite.EffectiveGoogleAudiences());

        foreach (var (key, val) in new[]
        {
            ("CTC_DEV_AUTOLOGIN", "true"),
            ("OPENAI_MOCK", "true"),
            ("AUTH_TEST_JWKS", "{\"keys\":[]}"),
            ("Auth:DevIdToken", "fake.jwt.token"),
        })
        {
            var cfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["IS_PRODUCTION"] = "true",
                    [key] = val,
                })
                .Build();
            var opt = BackendOptions.FromConfiguration(cfg);
            Assert.Throws<InvalidOperationException>(() => opt.ValidateProductionSafety(cfg));
        }
    }

    [Fact]
    public void RefreshTokenStore_handles_null_and_revokes_by_raw_token()
    {
        var store = new RefreshTokenStore(new BackendOptions());
        Assert.Throws<ApiException>(() => store.Rotate(null));
        Assert.Throws<ApiException>(() => store.Rotate(""));

        var raw = store.Issue("u_1", "a@example.com", "Alice");
        store.RevokeByRaw(raw);
        var ex = Assert.Throws<ApiException>(() => store.Rotate(raw));
        Assert.Equal("invalid_refresh_token", ex.Code);
    }

    [Fact]
    public void DatabaseUrl_escapes_semicolon_in_password_without_parameter_injection()
    {
        var url = "postgresql+psycopg://ctc:p%3BSSLMode%3DDisable@db.internal:5432/ctc";
        var connStr = DatabaseUrl.ToNpgsqlConnectionString(url);
        var parsed = new NpgsqlConnectionStringBuilder(connStr);

        Assert.Equal("db.internal", parsed.Host);
        Assert.Equal("ctc", parsed.Username);
        Assert.Equal("p;SSLMode=Disable", parsed.Password);
    }

    [Fact]
    public void OAuthFlowStore_requires_matching_browser_nonce_and_is_single_use()
    {
        var flows = new OAuthFlowStore();
        flows.Put("state-1", "verifier-1", "nonce-1");

        // 不正 nonce（Login CSRF 試行）は拒否される
        Assert.False(flows.TryTake("state-1", "wrong-nonce", out _));
        // すでに試行で回収されているため再試行不可
        Assert.False(flows.TryTake("state-1", "nonce-1", out _));

        // 正常系: 一致する nonce で 1 回だけ成功
        flows.Put("state-2", "verifier-2", "nonce-2");
        Assert.True(flows.TryTake("state-2", "nonce-2", out var v));
        Assert.Equal("verifier-2", v);
        Assert.False(flows.TryTake("state-2", "nonce-2", out _));
    }

    [Fact]
    public void WebEditorImageStore_blocks_cross_user_access_without_deleting_owners_entry()
    {
        var store = new WebEditorImageStore();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        var token = store.Put(png, ownerSub: "u_alice");

        Assert.False(store.Has(token, ownerSub: "u_bob"));
        Assert.Null(store.Take(token, ownerSub: "u_bob"));
        Assert.Null(store.Take(token, ownerSub: null));

        // 他者の不正取得試行で本人の画像が消えていないこと
        Assert.True(store.Has(token, ownerSub: "u_alice"));
        Assert.Equal(png, store.Take(token, ownerSub: "u_alice"));
        Assert.Null(store.Take(token, ownerSub: "u_alice"));
    }

    [Fact]
    public void LogFileService_rejects_traversal_and_symlinks()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ctc-log-test-{Guid.NewGuid():N}");
        var secretFile = Path.Combine(Path.GetTempPath(), $"ctc-secret-{Guid.NewGuid():N}.log");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(secretFile, "SECRET");
            File.WriteAllText(Path.Combine(root, "normal.log"), "OK");
            var linkPath = Path.Combine(root, "link.log");
            File.CreateSymbolicLink(linkPath, secretFile);

            var svc = new LogFileService(root, NullLogger<LogFileService>.Instance);

            Assert.Null(svc.OpenForDownload("../" + Path.GetFileName(secretFile)));
            Assert.Null(svc.OpenForDownload("link.log"));
            Assert.DoesNotContain(svc.List(), f => f.Name == "link.log");
            Assert.Contains(svc.List(), f => f.Name == "normal.log");

            using var s = svc.OpenForDownload("normal.log");
            Assert.NotNull(s);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
            try { File.Delete(secretFile); } catch { }
        }
    }
}
