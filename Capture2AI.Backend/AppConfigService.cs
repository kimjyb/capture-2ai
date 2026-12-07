using Capture2AI.Backend.Data;
using Microsoft.EntityFrameworkCore;

namespace Capture2AI.Backend;

/// <summary>
/// 管理画面から設定する秘匿値（OpenAI キー等）を DB に暗号化保管する（旧 <c>app_config.py</c> 移植）。
/// set(encrypt=true) で Fernet 暗号化保存、get は is_encrypted の時だけ復号して返す。
/// 空文字/null の set は「削除（未設定扱い）」とし、get は null → 呼び出し側は env フォールバック。
/// </summary>
public sealed class AppConfigService(Capture2AIDbContext db, FernetCrypto crypto)
{
    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        var row = await db.AppConfig.FirstOrDefaultAsync(c => c.Key == key, ct);
        if (row is null || string.IsNullOrEmpty(row.Value))
            return null;
        return row.IsEncrypted ? crypto.Decrypt(row.Value) : row.Value;
    }

    public async Task SetAsync(string key, string? value, bool encrypt = true, CancellationToken ct = default)
    {
        var row = await db.AppConfig.FirstOrDefaultAsync(c => c.Key == key, ct);
        // 空/null は削除（未設定扱い）→ get で null → env フォールバック。
        if (string.IsNullOrEmpty(value))
        {
            if (row is not null)
            {
                db.AppConfig.Remove(row);
                await db.SaveChangesAsync(ct);
            }
            return;
        }
        var stored = encrypt ? crypto.Encrypt(value) : value;
        if (row is null)
            db.AppConfig.Add(new AppConfigRow { Key = key, Value = stored, IsEncrypted = encrypt });
        else
        {
            row.Value = stored;
            row.IsEncrypted = encrypt;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>設定済みキーの一覧（value は返さない＝平文非露出）。</summary>
    public async Task<List<string>> KeysAsync(CancellationToken ct = default)
        => await db.AppConfig.OrderBy(c => c.Key).Select(c => c.Key).ToListAsync(ct);
}
