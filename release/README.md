# release

| フォルダ | 内容 |
| --- | --- |
| `mac/` | macOS用アプリ（`.app`、ユニバーサル: Apple Silicon / Intel 両対応） |
| `windows/` | Windows用 単一 exe の出力先 |

ビルドはプロジェクトルートのスクリプトを**ダブルクリック**するだけです（各OSはそのOS上で実行）:

- **Windows**: `build-windows-release.cmd` → `windows/Capture2AI.exe`（単一ファイル）に生成＋起動
- **macOS**: `build-mac-release.command` → `mac/Capture2AI.app` に生成＋起動

## AI への接続

アプリの **設定 → AI・モデル** から以下いずれかの接続先を選択できます：

- **Codex CLI**: [Codex CLI](https://learn.chatgpt.com/docs/cli) をインストールし、**設定 → AI・モデル → ChatGPT でサインイン**。
- **Google Antigravity**: `agy` CLI をインストールし、ターミナルでサインイン。
- **Claude Code**: `claude` CLI をインストールし、ターミナルで `claude auth login`。
- **Local LLM**: Ollama（`http://localhost:11434/v1`）・LM Studio（`http://localhost:1234/v1`）・llama.cpp 等の OpenAI 互換 API サーバー（Vision 対応モデルが必要）。

## macOS版の実行

`mac/Capture2AI.app` をダブルクリックで起動します。

- 初回キャプチャ時に「画面収録」の許可を求められます。許可後、アプリの再起動が必要です
- ad-hoc 署名のため、**別のMacへ配布した場合**は初回に Gatekeeper にブロックされることがあります（システム設定 → プライバシーとセキュリティ →「このまま開く」、または配布前に `xattr -dr com.apple.quarantine` で除去）。広く配布する場合は Developer ID 署名＋公証を検討してください

## Windows版の実行

`windows/Capture2AI.exe` の**1ファイルだけ**を配布し、ダブルクリックで起動します。

- インストール不要・.NET ランタイム不要（self-contained・単一ファイル）
- **exe 単体で起動します**。.NET ランタイム・Windows App SDK・Blazor の `wwwroot` まで全て内包（約 300 MB）
- 初回起動時に `%TEMP%\.net\` へ自動展開されるため、初回のみ起動がやや遅くなります
- 未署名のため初回は SmartScreen 警告が出ることがあります（「詳細情報 → 実行」）
