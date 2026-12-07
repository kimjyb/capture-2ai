namespace Capture2AI.Backend.Data;

/// <summary>
/// app_config テーブル（旧 <c>models_db.py</c> の AppConfig）。管理画面から設定する秘匿値を暗号化保管する汎用 key/value。
/// is_encrypted=true のとき value は Fernet 暗号文。既存 Postgres 列名に厳密対応。
/// </summary>
public sealed class AppConfigRow
{
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public string? Value { get; set; }
    public bool IsEncrypted { get; set; }
}
