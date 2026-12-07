#!/bin/zsh
# ============================================================
#  Capture2AI - macOS .app ビルド＆起動
#  ※ Mac 上で実行してください（.NET 10 SDK + MAUI ワークロードが必要）
#      dotnet workload install maui
#  このファイルを Finder でダブルクリックすると:
#    1) .app を release/mac/Capture2AI.app に生成
#    2) アプリを起動
#  以降は release/mac/Capture2AI.app をダブルクリックで起動できます
# ============================================================
set -euo pipefail

# 配布で実行権限が落ちても自己修復（次回以降のダブルクリックの保険）
chmod +x "$0" 2>/dev/null || true
# .command はダブルクリック時のカレントがホームになるためスクリプト位置へ移動
cd "$(dirname "$0")"

PROJ="$PWD/Capture2AI/Capture2AI.csproj"
NUGET="$HOME/.nuget/packages/"
DEST="$PWD/release/mac"
APP="Capture2AI.app"

# --- dotnet 未検出チェック（標準的なインストール先も探索）---
if ! command -v dotnet >/dev/null 2>&1; then
  for c in /usr/local/share/dotnet/dotnet /opt/homebrew/bin/dotnet "$HOME/.dotnet/dotnet"; do
    [ -x "$c" ] && export PATH="$(dirname "$c"):$PATH" && break
  done
fi
if ! command -v dotnet >/dev/null 2>&1; then
  echo ".NET SDK が見つかりません。"
  echo "https://dotnet.microsoft.com/download から .NET 10 SDK を入れ、"
  echo "ターミナルで  dotnet workload install maui  を実行してください。"
  read -k1 -r "?何かキーを押すと閉じます..."; exit 1
fi

# このフォルダは Windows と同期共有されており、Windows の obj が混入すると Mac ビルドが壊れるため掃除する
echo "==> クリーン（同期フォルダの Windows obj 混入を回避）"
rm -rf "$PWD/Capture2AI/obj" "$PWD/Capture2AI/bin/Release/net10.0-maccatalyst" 2>/dev/null || true

echo "==> ビルド中... 数分かかります"
# CodesignKey を指定しない → MAUI が自動で ad-hoc 署名を付与する（ローカル起動はこれで十分）
# CreatePackage=false → .pkg ではなく .app を生成
# NuGetPackageFolders → 同期フォルダの Windows パス混入を回避（Mac の正しいパスを使う）
# RuntimeIdentifier=maccatalyst-arm64 → Apple Silicon 用。RID を指定しないとプラットフォーム別ファイル
#   （iOS/Android/Windows）の除外が効かずビルドが壊れる。Intel Mac 対応や配布には maccatalyst-x64
#   もしくは両アーキ（-p:RuntimeIdentifiers=maccatalyst-x64;maccatalyst-arm64 と複数形）に変更する
dotnet publish "$PROJ" \
  -c Release \
  -f net10.0-maccatalyst \
  -p:RuntimeIdentifier=maccatalyst-arm64 \
  -p:CreatePackage=false \
  -p:ValidateXcodeVersion=false \
  /p:NuGetPackageFolders="$NUGET"

# 生成された .app を探す（Release はユニバーサル、単一 RID 指定時は {arch} サブフォルダ配下）
SRC="$(/usr/bin/find "$PWD/Capture2AI/bin/Release/net10.0-maccatalyst" -maxdepth 2 -name "$APP" -type d | head -n1)"
if [ -z "${SRC:-}" ] || [ ! -d "$SRC" ]; then
  echo "エラー: .app が見つかりませんでした。"
  read -k1 -r "?何かキーを押すと閉じます..."; exit 1
fi

echo "==> release/mac へ配置"
mkdir -p "$DEST"
rm -rf "$DEST/$APP"
cp -R "$SRC" "$DEST/"
# 別 Mac へ配布したとき初回ブロックされないよう quarantine を除去（ローカルでは元々付かない）
xattr -dr com.apple.quarantine "$DEST/$APP" 2>/dev/null || true

echo "完了: $DEST/$APP"
open "$DEST/$APP"
echo "アプリを起動しました。以降は release/mac/$APP をダブルクリックで起動できます。"
read -k1 -r "?何かキーを押すと閉じます..."
