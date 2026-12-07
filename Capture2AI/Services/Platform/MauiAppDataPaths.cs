using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Services.Platform;

/// <summary>段階2.2: IAppDataPaths の MAUI 実装。MAUI の FileSystem.AppDataDirectory を返す。</summary>
public sealed class MauiAppDataPaths : IAppDataPaths
{
	public string AppDataDirectory => FileSystem.AppDataDirectory;
}
