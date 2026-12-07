using System.Security.Cryptography;
using System.Text;
using Capture2AI.Backend.Data;
using Microsoft.EntityFrameworkCore;

namespace Capture2AI.Backend;

/// <summary>ドメイン上のユーザ（旧 <c>users.py</c> の dataclass User 相当）。entitlement は email から都度評価。</summary>
public sealed record BackendUser(string Sub, string Email, string Name, bool OcrEnabled, bool TranslateEnabled, bool IsAdmin);

/// <summary>
/// ユーザ/エンタイトルメント管理（旧 <c>users.py</c> 移植・EF Core）。
/// - Google サインインで JIT プロビジョニング。外部ID=google_sub / 内部安定ID=sub(u_xxx)。
/// - is_entitled = ALLOWED_DOMAINS(許可ドメイン) ∧ not DISABLED_EMAILS(個別除外)。
///   ALLOWED_DOMAINS 未設定時は後方互換で denylist のみ（全ロックアウト回避）。
/// - is_admin は entitlement とは独立。ADMIN_EMAILS 該当はログイン毎に付与（剥奪は admin API）。
/// </summary>
public sealed class UserService(Capture2AIDbContext db, BackendOptions options)
{
    private static string DomainOf(string email)
    {
        var at = email.LastIndexOf('@');
        return at >= 0 ? email[(at + 1)..].ToLowerInvariant() : "";
    }

    /// <summary>既存形式を維持: uuid5(NAMESPACE_URL, google_sub) の hex 先頭16桁。JWT sub / rate キー / 照会の単一識別子。</summary>
    public static string StableSub(string googleSub)
    {
        // RFC 4122 NAMESPACE_URL = 6ba7b811-9dad-11d1-80b4-00c04fd430c8
        ReadOnlySpan<byte> ns =
        [
            0x6b, 0xa7, 0xb8, 0x11, 0x9d, 0xad, 0x11, 0xd1,
            0x80, 0xb4, 0x00, 0xc0, 0x4f, 0xd4, 0x30, 0xc8,
        ];
        var name = Encoding.UTF8.GetBytes(googleSub);
        var input = new byte[ns.Length + name.Length];
        ns.CopyTo(input);
        name.CopyTo(input.AsSpan(ns.Length));
        var hash = SHA1.HashData(input);
        var b = new byte[16];
        Array.Copy(hash, b, 16);
        b[6] = (byte)((b[6] & 0x0F) | 0x50); // version 5
        b[8] = (byte)((b[8] & 0x3F) | 0x80); // RFC 4122 variant
        return "u_" + Convert.ToHexStringLower(b)[..16];
    }

    // --- entitlement（ADR §3.6: 許可ドメイン ∧ not denylist）---
    public bool IsEntitled(string? email)
    {
        if (string.IsNullOrEmpty(email))
            return false;
        var e = email.ToLowerInvariant();
        if (options.DisabledEmails.Contains(e))
            return false;
        if (options.AllowedDomains.Count > 0)
            return options.AllowedDomains.Contains(DomainOf(e));
        // ALLOWED_DOMAINS 未設定: denylist のみ（後方互換・全ロックアウト回避）。
        return true;
    }

    // --- JIT プロビジョニング ---
    public async Task<BackendUser> UpsertFromGoogleAsync(string googleSub, string email, string name, CancellationToken ct = default)
    {
        var grantAdmin = options.AdminEmails.Contains(email.ToLowerInvariant());
        var now = DateTime.UtcNow;
        var row = await db.Users.FirstOrDefaultAsync(u => u.GoogleSub == googleSub, ct);
        if (row is null)
        {
            row = new UserRow
            {
                GoogleSub = googleSub,
                Sub = StableSub(googleSub),
                Email = email,
                Name = name,
                IsAdmin = grantAdmin,
                CreatedAt = now,
                LastLoginAt = now,
            };
            db.Users.Add(row);
        }
        else
        {
            row.Email = email;
            row.Name = name;
            row.LastLoginAt = now;
            if (grantAdmin)
                row.IsAdmin = true; // 付与のみ（剥奪は admin API）
        }
        await db.SaveChangesAsync(ct);
        return ToUser(row);
    }

    public async Task<BackendUser?> GetBySubAsync(string? sub, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(sub))
            return null;
        var row = await db.Users.FirstOrDefaultAsync(u => u.Sub == sub, ct);
        return row is null ? null : ToUser(row);
    }

    public async Task<List<BackendUser>> ListUsersAsync(CancellationToken ct = default)
    {
        var rows = await db.Users.OrderBy(u => u.Id).ToListAsync(ct);
        return rows.Select(ToUser).ToList();
    }

    public async Task<BackendUser?> SetAdminAsync(string sub, bool isAdmin, CancellationToken ct = default)
    {
        var row = await db.Users.FirstOrDefaultAsync(u => u.Sub == sub, ct);
        if (row is null)
            return null;
        row.IsAdmin = isAdmin;
        await db.SaveChangesAsync(ct);
        return ToUser(row);
    }

    public Task<int> CountAdminsAsync(CancellationToken ct = default)
        => db.Users.CountAsync(u => u.IsAdmin, ct);

    private BackendUser ToUser(UserRow row)
    {
        var email = row.Email ?? "";
        var entitled = IsEntitled(email);
        return new BackendUser(row.Sub, email, row.Name ?? "", entitled, entitled, row.IsAdmin);
    }
}
