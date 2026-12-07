# Capture2AI.Web（Blazor Server, net10.0）コンテナ。
# ビルドコンテキストはリポジトリ直下（Web は Backend / Shared / Editor.Core を ProjectReference するため）。
#   docker build -f Capture2AI.Web/Dockerfile -t ctc-web .

# ---- build stage ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 先に csproj だけコピーして restore レイヤをキャッシュ（依存4プロジェクト）。
COPY Capture2AI.Editor.Core/Capture2AI.Editor.Core.csproj Capture2AI.Editor.Core/
COPY Capture2AI.Backend/Capture2AI.Backend.csproj         Capture2AI.Backend/
COPY Capture2AI.Shared/Capture2AI.Shared.csproj           Capture2AI.Shared/
COPY Capture2AI.Web/Capture2AI.Web.csproj                 Capture2AI.Web/
RUN dotnet restore Capture2AI.Web/Capture2AI.Web.csproj

# 残りのソースをコピーして publish。
COPY Capture2AI.Editor.Core/ Capture2AI.Editor.Core/
COPY Capture2AI.Backend/      Capture2AI.Backend/
COPY Capture2AI.Shared/       Capture2AI.Shared/
COPY Capture2AI.Web/          Capture2AI.Web/
RUN dotnet publish Capture2AI.Web/Capture2AI.Web.csproj \
    -c Release -o /app/publish /p:UseAppHost=false

# ---- runtime stage ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# HEALTHCHECK 用に curl のみ追加（aspnet イメージには同梱されない）。USER 切替前に root で実行。
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# ファイルログ出力先（既定 /app/logs）を用意し、非 root 実行ユーザ($APP_UID)が書き込めるよう所有権を付与する。
# これが無いと root 所有の /app 配下にディレクトリを作れずファイルログが出ない（admin ログDLも空になる）。
# 名前付きボリュームを /app/logs にマウントした場合も、この dir の所有権をボリュームが引き継ぐため書込可。
RUN mkdir -p /app/logs && chown $APP_UID:$APP_UID /app/logs

# Kestrel の待受ポート（aspnet イメージ既定の 8080 を明示）。
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# 無認証・静的 JSON の /healthz でコンテナのハングを検知（--restart unless-stopped と併用）。
HEALTHCHECK --interval=30s --timeout=3s --start-period=20s --retries=3 \
    CMD curl -fsS http://localhost:8080/healthz || exit 1

# 非 root 実行（aspnet イメージ同梱の app ユーザ, UID=$APP_UID=1654）。侵害時のブラスト半径を低減。
# 8080 は非特権ポート・DB は Postgres・DataProtection 鍵は元々非永続のため root 不要。
USER $APP_UID

ENTRYPOINT ["dotnet", "Capture2AI.Web.dll"]
