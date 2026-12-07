namespace Capture2AI.Backend.Data;

/// <summary>
/// SQLAlchemy 形式の DATABASE_URL を EF Core 用に解釈する（秘密 env を書き換えずに済むよう変換のみ行う）。
/// 例: <c>postgresql+psycopg://ctc:pass@ctc-postgres:5432/ctc</c> → Npgsql 接続文字列。
///     <c>sqlite:///./ctc_local.db</c> → <c>Data Source=./ctc_local.db</c>。
/// </summary>
public static class DatabaseUrl
{
    public static bool IsSqlite(string url) => url.StartsWith("sqlite", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>sqlite:///./x.db</c>(相対) / <c>sqlite:////abs/x.db</c>(絶対) → <c>Data Source=...</c>。</summary>
    public static string ToSqliteConnectionString(string url)
    {
        var isAbsolute = url.StartsWith("sqlite:////", StringComparison.OrdinalIgnoreCase);
        var rest = url["sqlite://".Length..].TrimStart('/'); // 先頭スラッシュ群を除去
        if (isAbsolute)
            rest = "/" + rest;                                // 絶対パスは先頭スラッシュを戻す
        return $"Data Source={rest}";
    }

    /// <summary>PostgreSQL の SQLAlchemy URL を Npgsql キー=値 接続文字列へ変換。</summary>
    public static string ToNpgsqlConnectionString(string url)
    {
        // `postgresql+psycopg://` 等のドライバ修飾を除去して標準 URI として解釈する。
        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
            return url; // 既に Npgsql 形式とみなす
        var afterScheme = url[(schemeEnd + 3)..];

        // クエリ（?host=/cloudsql/... 等）を分離。
        string query = "";
        var qIdx = afterScheme.IndexOf('?');
        if (qIdx >= 0)
        {
            query = afterScheme[(qIdx + 1)..];
            afterScheme = afterScheme[..qIdx];
        }

        // userinfo@hostport/db
        string userInfo = "", hostPort, database = "";
        var atIdx = afterScheme.LastIndexOf('@');
        if (atIdx >= 0)
        {
            userInfo = afterScheme[..atIdx];
            afterScheme = afterScheme[(atIdx + 1)..];
        }
        var slashIdx = afterScheme.IndexOf('/');
        if (slashIdx >= 0)
        {
            hostPort = afterScheme[..slashIdx];
            database = afterScheme[(slashIdx + 1)..];
        }
        else
        {
            hostPort = afterScheme;
        }

        string user = "", password = "";
        if (userInfo.Length > 0)
        {
            var colon = userInfo.IndexOf(':');
            if (colon >= 0)
            {
                user = Uri.UnescapeDataString(userInfo[..colon]);
                password = Uri.UnescapeDataString(userInfo[(colon + 1)..]);
            }
            else
            {
                user = Uri.UnescapeDataString(userInfo);
            }
        }

        string host = "", port = "";
        if (hostPort.Length > 0)
        {
            var colon = hostPort.LastIndexOf(':');
            if (colon >= 0)
            {
                host = hostPort[..colon];
                port = hostPort[(colon + 1)..];
            }
            else
            {
                host = hostPort;
            }
        }

        // Cloud SQL Unix socket: ?host=/cloudsql/INSTANCE（host が空のとき query を採用）。
        if (string.IsNullOrEmpty(host) && query.Length > 0)
        {
            foreach (var kv in query.Split('&'))
            {
                var eq = kv.IndexOf('=');
                if (eq > 0 && kv[..eq] == "host")
                    host = Uri.UnescapeDataString(kv[(eq + 1)..]);
            }
        }

        // NpgsqlConnectionStringBuilder で値を適切にエスケープし、パスワード内の ';' や引用符による接続文字列インジェクションを防止する。
        var builder = new Npgsql.NpgsqlConnectionStringBuilder();
        if (host.Length > 0) builder.Host = host;
        if (port.Length > 0 && int.TryParse(port, out var portNum)) builder.Port = portNum;
        if (database.Length > 0) builder.Database = Uri.UnescapeDataString(database);
        if (user.Length > 0) builder.Username = user;
        if (password.Length > 0) builder.Password = password;
        return builder.ConnectionString;
    }
}
