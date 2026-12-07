namespace Capture2AI.Backend.Data;

/// <summary>
/// users テーブル（旧 <c>models_db.py</c> の User）。外部ID=google_sub / 内部安定ID=sub(u_xxx)。
/// is_admin は JWT に焼かず認可のたびに DB 再照会する（ADR-0003 §3.3）。既存 Postgres 列名に厳密対応。
/// </summary>
public sealed class UserRow
{
    public int Id { get; set; }
    public string GoogleSub { get; set; } = "";
    public string Sub { get; set; } = "";
    public string? Email { get; set; }
    public string? Name { get; set; }
    public bool IsAdmin { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
}
