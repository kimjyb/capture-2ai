using Capture2AI.Backend;
using Capture2AI.Backend.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Capture2AI.Backend.Tests;

public class UserServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly Capture2AIDbContext _db;

    public UserServiceTests()
    {
        _conn = new SqliteConnection("Filename=:memory:");
        _conn.Open();
        var opt = new DbContextOptionsBuilder<Capture2AIDbContext>().UseSqlite(_conn).Options;
        _db = new Capture2AIDbContext(opt);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private UserService Make(BackendOptions options) => new(_db, options);

    [Fact]
    public void StableSub_matches_python_uuid5_golden()
    {
        // Python: 'u_'+uuid.uuid5(uuid.NAMESPACE_URL, google_sub).hex[:16]
        Assert.Equal("u_28251fc032b95e76", UserService.StableSub("test-google-sub"));
        Assert.Equal("u_0bec2d8075405e36", UserService.StableSub("109876543210987654321"));
    }

    [Fact]
    public void IsEntitled_allowed_domain_and_denylist()
    {
        var svc = Make(new BackendOptions
        {
            AllowedDomains = ["example.com"],
            DisabledEmails = ["bad@example.com"],
        });
        Assert.True(svc.IsEntitled("a@example.com"));
        Assert.False(svc.IsEntitled("a@other.com"));
        Assert.False(svc.IsEntitled("bad@example.com")); // 個別除外が優先
        Assert.False(svc.IsEntitled(""));
        Assert.False(svc.IsEntitled(null));
    }

    [Fact]
    public void IsEntitled_without_allowed_domains_allows_all_except_denylist()
    {
        var svc = Make(new BackendOptions { DisabledEmails = ["bad@x.com"] });
        Assert.True(svc.IsEntitled("anyone@whatever.com")); // 後方互換: 許可ドメイン未設定なら denylist のみ
        Assert.False(svc.IsEntitled("bad@x.com"));
    }

    [Fact]
    public async Task Upsert_creates_then_updates_and_grants_admin()
    {
        var svc = Make(new BackendOptions
        {
            AllowedDomains = ["example.com"],
            AdminEmails = ["admin@example.com"],
        });

        var u1 = await svc.UpsertFromGoogleAsync("gsub-1", "alice@example.com", "Alice");
        Assert.Equal(UserService.StableSub("gsub-1"), u1.Sub);
        Assert.True(u1.OcrEnabled);
        Assert.False(u1.IsAdmin);

        // 2 回目: name 更新・同一 sub・重複作成しない。
        var u1b = await svc.UpsertFromGoogleAsync("gsub-1", "alice@example.com", "Alice Renamed");
        Assert.Equal(u1.Sub, u1b.Sub);
        Assert.Equal("Alice Renamed", u1b.Name);
        Assert.Single(await svc.ListUsersAsync());

        // ADMIN_EMAILS 該当はログイン時に admin 付与。
        var admin = await svc.UpsertFromGoogleAsync("gsub-2", "admin@example.com", "Adm");
        Assert.True(admin.IsAdmin);
        Assert.Equal(1, await svc.CountAdminsAsync());
    }

    [Fact]
    public async Task SetAdmin_and_GetBySub()
    {
        var svc = Make(new BackendOptions { AllowedDomains = ["example.com"] });
        var u = await svc.UpsertFromGoogleAsync("gsub-9", "bob@example.com", "Bob");
        Assert.False((await svc.GetBySubAsync(u.Sub))!.IsAdmin);

        var promoted = await svc.SetAdminAsync(u.Sub, true);
        Assert.True(promoted!.IsAdmin);
        Assert.Equal(1, await svc.CountAdminsAsync());

        Assert.Null(await svc.GetBySubAsync("u_does_not_exist"));
        Assert.Null(await svc.SetAdminAsync("u_does_not_exist", true));
    }

    [Fact]
    public async Task AppConfig_set_get_encrypted_and_delete()
    {
        var options = new BackendOptions { AppEncryptionKey = "cw_0x689RpI-jtRR7oE8h_eQsKImvJapLeSbXpwF4e4=" };
        var appConfig = new AppConfigService(_db, new FernetCrypto(options));

        await appConfig.SetAsync("AI:OpenAiApiKey", "sk-secret", encrypt: true);
        Assert.Equal("sk-secret", await appConfig.GetAsync("AI:OpenAiApiKey")); // 復号して取得
        Assert.Contains("AI:OpenAiApiKey", await appConfig.KeysAsync());

        // 平文は DB に保存されない（暗号文）。
        var raw = await _db.AppConfig.AsNoTracking().FirstAsync(c => c.Key == "AI:OpenAiApiKey");
        Assert.True(raw.IsEncrypted);
        Assert.NotEqual("sk-secret", raw.Value);

        // 空値の set は削除（→ get は null → env フォールバック）。
        await appConfig.SetAsync("AI:OpenAiApiKey", "", encrypt: true);
        Assert.Null(await appConfig.GetAsync("AI:OpenAiApiKey"));
    }
}
