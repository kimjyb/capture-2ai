using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版のアプリデータ保存先（Scoped / 回路ごと隔離）。
/// 全ユーザー共通の単一ディレクトリにすると履歴ファイル等が他ユーザーと混在する恐れがあるため、
/// 回路ごとに一意の一時ディレクトリを 0700 権限で確保し、回路終了時（Dispose）に削除する。
/// </summary>
public sealed class WebAppDataPaths : IAppDataPaths, IDisposable
{
    public WebAppDataPaths()
    {
        var root = Path.Combine(Path.GetTempPath(), "Capture2AI.Web");
        AppDataDirectory = Path.Combine(root, Guid.NewGuid().ToString("N"));
        try
        {
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                Directory.CreateDirectory(root, ownerOnly);
                Directory.CreateDirectory(AppDataDirectory, ownerOnly);
            }
            else
            {
                Directory.CreateDirectory(AppDataDirectory);
            }
        }
        catch
        {
            // 作成に失敗してもパスは返す（実際に書き込むのは履歴保存時のみで、Web では稀）。
        }
    }

    public string AppDataDirectory { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(AppDataDirectory))
                Directory.Delete(AppDataDirectory, recursive: true);
        }
        catch
        {
            // ベストエフォートの掃除
        }
    }
}
