using Capture2AI.Backend.Data;
using Xunit;

namespace Capture2AI.Backend.Tests;

public class DatabaseUrlTests
{
    [Fact]
    public void Postgres_sqlalchemy_url_converts_to_npgsql()
    {
        var conn = DatabaseUrl.ToNpgsqlConnectionString("postgresql+psycopg://ctc:s3cr3t@ctc-postgres:5432/ctc");
        Assert.Contains("Host=ctc-postgres", conn);
        Assert.Contains("Port=5432", conn);
        Assert.Contains("Database=ctc", conn);
        Assert.Contains("Username=ctc", conn);
        Assert.Contains("Password=s3cr3t", conn);
    }

    [Fact]
    public void Postgres_unix_socket_host_query_is_honored()
    {
        var conn = DatabaseUrl.ToNpgsqlConnectionString(
            "postgresql+psycopg://ctc:pw@/ctc?host=/cloudsql/proj:region:inst");
        Assert.Contains("Host=/cloudsql/proj:region:inst", conn);
        Assert.Contains("Database=ctc", conn);
        Assert.Contains("Username=ctc", conn);
    }

    [Theory]
    [InlineData("sqlite:///./ctc_local.db", "Data Source=./ctc_local.db")]
    [InlineData("sqlite:////var/data/ctc.db", "Data Source=/var/data/ctc.db")]
    public void Sqlite_url_converts(string url, string expected)
    {
        Assert.True(DatabaseUrl.IsSqlite(url));
        Assert.Equal(expected, DatabaseUrl.ToSqliteConnectionString(url));
    }

    [Fact]
    public void Postgres_is_not_sqlite()
    {
        Assert.False(DatabaseUrl.IsSqlite("postgresql+psycopg://ctc:pw@host:5432/ctc"));
    }
}
