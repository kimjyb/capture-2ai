🌐 [English](README.md) | **日本語** | [中文](README.zh.md) | [한국어](README.ko.md)

# Capture2AI

画面の範囲をマウスで選択してキャプチャし、**その場での注釈追加・F5 画面更新・枠線/影エフェクト・AI 文字認識（OCR）/ 翻訳 / 分析・画像編集・画面変化の随時分析**までを 1 つのアプリで完結できるデスクトップアプリです。

- **主ターゲット**: Windows 10/11
- **クロスプラットフォーム**: macOS（Mac Catalyst — 実装済み、同一コードベース） / Web 版（Blazor Server + in-process C# Backend）
- **技術**: .NET 10 / .NET MAUI Blazor Hybrid

![Capture2AI キャプチャ画面イメージ](docs/images/ja/capture.svg)
*メインのキャプチャ画面：範囲選択モード切替・枠線/影エフェクト・OCR 認識結果と自動翻訳を 1 画面で確認できます。*

---

## 主な機能

### 1. 高機能な画面キャプチャ
- **3 種類のキャプチャ方法**: 範囲選択・全画面（マルチモニタ対応）・前面ウィンドウ選択（Windows）、遅延キャプチャ（0〜10 秒）、グローバルホットキー（Windows 既定 `PrintScreen`）＆システムトレイ常駐。
- **範囲選択モード切替（キャプチャ画面）**:
  - **`注釈メニュー`（既定）**: ドラッグ選択後、枠の移動・8 方向リサイズや選択枠下の注釈オブジェクトメニュー・ツール別オプションバー・`↻ F5更新` / `✎ 編集` / `✓ 確定` バーを利用できます。
  - **`直接コピー`**: 範囲を囲んでマウスを離した瞬間に注釈バーを出さず即確定し、画像をそのままクリップボードへコピーします（自動 OCR をスキップして素早く貼り付けたい用途に最適）。
- **キャプチャ中の F5 画面リフレッシュ＆リアルタイム表示（Windows）**:
  - **F5 短押し / `↻ F5更新` クリック**: 選択範囲と追加済みの注釈を保持したまま、背景の画面スナップショットを最新フレームへ更新します。
  - **F5 長押し / `↻ F5更新` ボタンをマウスで押し続け**: オーバーレイを透過（フォーカスを維持し、背面ブラウザ等への F5 キー漏れを防止）して動画再生や読み込み中の画面をリアルタイム確認でき、**離した瞬間**のフレームを即再撮影します（選択範囲と注釈は保持）。
- **選択枠下の直接注釈メニュー＆ツール別オプションバー（Windows）**:
  - 画像編集ページと同じ **全 11 種の注釈ツール**（矩形 `□`・楕円 `○`・矢印 `↗`・線 `／`・フリーハンド `✎`・手書き蛍光ペン `蛍筆`［虹色対応］・矩形ハイライト `蛍枠`・テキスト `T`［日本語 IME 対応］・絵文字 `😀`・採番ステップ `①`・モザイク `▦`）に加え、元に戻す（`↶` / `Ctrl+Z`）・**`全削除`** ボタンを備えています。
  - 各注釈ツールをクリックすると、**色・太さ・塗りつぶし・矢じり位置/末端形状・虹色/蛍光色/透明度・フォント/文字サイズ/背景色・絵文字パレット/サイズ・採番大きさ/背景色/文字色・モザイク粒度** などの専用オプションバーが展開します。
  - **`✓ 確定`**（または `Enter`）で最新フレームへ注釈を焼き込んでキャプチャ、**`✎ 編集`** を押すと OCR を待たず即座に画像編集ページへ遷移し、オーバーレイ上で追加した注釈を**再編集可能なオブジェクトのまま**引き継ぎます。
- **キャプチャ枠線・影エフェクト（配図感）**:
  - キャプチャ画面で **`原図` / `影`（ドロップシャドウ＋白背景で境界が消えない極細ヘアライン）/ `枠線`（1〜16px・角丸）**、**強度（1〜100）**、**色** を調整できます。
  - キャプチャ済みのプレビュー画像をリアルタイムに切り替え・再コピーできるほか、**`毎回適用`** をオンにすると以降のすべてのキャプチャ（クリップボード・自動保存・履歴・画像編集）へ自動適用されます（AI OCR には認識精度を保つため装飾前の元画像を送信します）。
- **キャプチャ自動保存**: 設定したフォルダへキャプチャ画像を PNG / JPEG 形式で自動保存できます。

![Capture2AI 範囲選択オーバーレイ＆直接注釈イメージ](docs/images/ja/overlay.svg)
*範囲選択オーバーレイ（Windows）：選択枠下の 11 種注釈メニュー・ツール別オプションバー・`↻ F5更新`（長押しリアルタイム透過）・`✎ 編集`・`✓ 確定` をその場で操作できます。*

### 2. AI 文字認識（OCR）・自動翻訳・画像分析
- **7 種類の AI プロバイダー切替（CLI / ローカル / API Key 直接接続）**:
  - **OpenAI / 互換 API（API Key）**: OpenAI・OpenRouter・Groq・xAI 等へ API キーで直接接続（CLI 不要）
  - **Anthropic Claude API（API Key）**: Anthropic Messages API へ API キーで直接接続（CLI 不要）
  - **Google Gemini API（API Key）**: Google AI Studio の Gemini API へ API キーで直接接続（CLI 不要）
  - **Codex CLI**: ChatGPT サインイン（API キー不要）
  - **Google Antigravity**: `agy` CLI 連携
  - **Claude Code**: `claude` CLI 連携
  - **Local LLM**: Ollama / LM Studio / llama.cpp 等の OpenAI 互換 HTTP API（ローカル完結）
- **柔軟な認識設定**: API キーの端末セキュアストレージ保存・プロバイダーごとのモデル選択・推論強度（Reasoning Effort）の動的選択・補足プロンプト（よく使う指示プリセット付き）・認識後の自動翻訳（9 言語対応）。

![Capture2AI AI プロバイダー設定画面イメージ](docs/images/ja/settings.svg)
*設定画面（AI・モデル）：API Key 直接接続・CLI 連携・ローカル LLM の全 7 プロバイダーとモデル・推論強度をワンクリックで切り替えられます。*

### 3. 随時分析（Live Analysis）
- **任意の画面範囲を自動監視**: Windows 上で画面の任意エリアを四角く囲み、設定した最短時間間隔ごとに変化をチェックします。
- **ローカル差分判定**: 範囲内の画面内容に変化がない場合は AI を呼び出さずスキップし、変化を検知した時だけバックグラウンドスレッド（`Task`）で AI 分析を実行します。
- **複数タブ対応**: 監視エリア・AI 分析指示文・最短時間間隔を 1 タブとして複数タブを並行運用できます。
- **見やすい時間表示**: 最短時間間隔の秒数に対して `時間:分` 換算ラベルを自動表示し、監視中は次回チェックまでのカウントダウンを表示します。
- **分析履歴のローカル DB 保存**: 連番 `ID`・日時・キャプチャ画像・Markdown 形式の AI 分析結果をローカル SQLite DB に永続保存します。

![Capture2AI 随時分析画面イメージ](docs/images/ja/live-analysis.svg)
*随時分析（Live Analysis）画面：複数タブで画面エリアを並行監視し、差分検知時のみ AI 分析を実行して SQLite へ履歴保存します。*

### 4. 画像編集（マルチタブ対応）
- **複数タブ編集**: 最大 20 タブを同時に開き、タブ名のインライン変更やクリップボード画像からの新規タブ追加に対応。
- **豊富な注釈・加工機能**: 全 11 種の注釈ツール・画像レイヤー貼付＆消しゴム・トリミング・回転・ズーム＆パン・Undo/Redo。
- **直感的な操作性**: 全注釈オブジェクトを選択後の四隅ドラッグでサイズ変更可能（角ホバー時にリサイズカーソルへ切替）。テキスト入力ボックスも文字サイズに合わせて自動調整されます。
- **柔軟な出力**: クリップボードコピー、PNG / JPEG「名前を付けて保存」、編集後画像の OCR 再送信、AI 詳細分析（Markdown コピー）。

![Capture2AI 画像編集画面イメージ](docs/images/ja/editor.svg)
*画像編集画面：マルチタブ対応のキャンバス上で 11 種の注釈ツール・四隅リサイズ・クリップボード貼付・AI 再送信・保存を行えます。*

### 5. 履歴・カスタマイズ
- **クリップボード＆キャプチャ履歴**: 自動記録・検索・絞り込み・ワンクリック再コピー・画像編集画面への送り出し。
- **テーマ＆多言語**: カラーテーマ切替、日本語 / 英語 UI 切替。
- **ステージ別ログ出力**: 開発ビルド（`DEBUG`）ではシステム動作ログまで出力、正式版（`Release`）ではエラー発生時のみローリングログを出力します。

---

## 使い方

1. （AI OCR / 翻訳 / 随時分析を使う場合）利用したい AI プロバイダーをいずれか準備する:
   - **API Key 直接接続（CLI 不要）**: **設定 → AI・モデル** で **OpenAI / 互換 API**・**Anthropic Claude API**・**Google Gemini API** のいずれかを選び、API キーを入力して接続テストを実行。
   - **Codex CLI**: [Codex CLI の公式手順](https://learn.chatgpt.com/docs/cli)で最新版をインストールし、アプリの **設定 → AI・モデル** から **ChatGPT でサインイン**（API キー不要）。
   - **Google Antigravity**: `agy` CLI をインストールし、ターミナルでサインイン。
   - **Claude Code**: `claude` CLI をインストールし、ターミナルで `claude auth login` を完了。
   - **Local LLM**: Ollama（`http://localhost:11434/v1`）・LM Studio（`http://localhost:1234/v1`）・llama.cpp 等の OpenAI 互換 API サーバーを起動し、Vision 対応モデル（例: `qwen2.5vl`、`gemma3`、`llava`）を用意。
2. アプリの **設定 → AI・モデル** でプロバイダー・モデル・推論強度を設定し、接続確認を行う（画像キャプチャ・注釈・編集・枠線/影・自動保存のみの利用であれば AI 設定なしでも使用可能）。
3. **キャプチャ** 画面で必要に応じて **範囲選択モード**（`注釈メニュー` / `直接コピー`）や **枠線・影**（`原図` / `影` / `枠線`・強度・色・`毎回適用`）を選び、「範囲を選択してキャプチャ」またはグローバルホットキーを押す。
   - **Windows**: 自前の静止画オーバーレイが表示されます。ドラッグで範囲を囲み、`注釈メニュー` モードでは選択枠下のバーから注釈追加・`↻ F5更新`（長押しでリアルタイム画面）・`✎ 編集`・`✓ 確定` を操作できます。`直接コピー` モードではマウスを離した瞬間にクリップボードへコピーされます。
   - **macOS**: 標準の範囲選択カーソルが表示されます。
4. クリップボードにコピーされた画像または認識テキストを任意の場所に貼り付ける（Ctrl+V / ⌘V）。

---

## ビルドと実行

### Windows（主ターゲット）

要件: .NET 10 SDK + MAUI ワークロード（`dotnet workload install maui`）、Visual Studio 2022 でも可

```powershell
cd Capture2AI
dotnet build -f net10.0-windows10.0.19041.0
dotnet run   -f net10.0-windows10.0.19041.0
```

- 非パッケージアプリ（`WindowsPackageType=None`）のため、MSIX なしでそのまま実行できます
- 範囲選択には自前の Win32 静止画オーバーレイ（`Win32RegionSelector`）を使用するため、Snipping Tool の設定に依存せず動作します

### macOS（Mac Catalyst）

```bash
cd Capture2AI
dotnet build -f net10.0-maccatalyst
open bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/Capture2AI.app
```

- 初回キャプチャ時に「画面収録」の許可を求められます。システム設定 → プライバシーとセキュリティ → 画面収録 で許可後、アプリを再起動してください
- .NET MacCatalyst SDK が要求する Xcode バージョンと手元の Xcode が一致しない場合は `-p:ValidateXcodeVersion=false` を付けてビルドしてください（csproj にも既定あり）

### 共通ライブラリ・Web・自動テスト（Linux / WSL2 / macOS / Windows）

MAUI ワークロード不要で、純粋 `net10.0` プロジェクトと全単体テストを実行できます。

```bash
dotnet build Capture2AI.slnx
dotnet test  Capture2AI.slnx
```

---

## リリースビルド（1 クリックでパッケージング＆実行）

クロスビルドはできないため、各 OS はその OS 上でビルドします。配布物は `release/` にまとまります（詳細は [release/README.md](release/README.md)）。

### Windows（インストール不要の単一 exe）

プロジェクトルートの **`build-windows-release.cmd` をダブルクリック**するだけで、self-contained な**単一の実行ファイル** `release\windows\Capture2AI.exe` が生成され、デスクトップにショートカットを作成してアプリが起動します。

- 要件: .NET 10 SDK + MAUI ワークロード（`dotnet workload install maui`）
- 配布先に .NET ランタイム / Windows App Runtime のインストールは不要（同梱されます）
- 配布は **`Capture2AI.exe` の 1 ファイルをコピーするだけ**（約 300 MB）。.NET ランタイム・Windows App SDK・Blazor の `wwwroot` まで全て exe に内包されています
- 初回起動時に内容を `%TEMP%\.net\` へ自動展開してから動作します（初回のみ起動がやや遅くなります）
- 未署名のため初回は SmartScreen 警告が出ることがあります（「詳細情報 → 実行」）

> **単一 exe 化＆WSL2 ビルドの要点**:
> `build-windows-release.cmd` はソースを Windows ローカル NTFS（`%LOCALAPPDATA%\capture2ai_win_build`）へステージングし、`obj`/`bin` をクリーンした上で publish します。これにより、WSL2（`\\wsl.localhost\...`）越しビルド時の 9P ロックエラーや、古い中間生成物による起動時クラッシュ（`0xE0434352`）・OS 跨ぎの `obj/` 混入を防止します。

### macOS（.app バンドル）

プロジェクトルートの **`build-mac-release.command` をダブルクリック**するだけで、`.app` が `release/mac/Capture2AI.app` に生成され、起動します。

- 要件: .NET 10 SDK + MAUI ワークロード、Xcode
- ad-hoc 署名のため、**別の Mac へ配布**した場合は初回に Gatekeeper 警告（システム設定 → プライバシーとセキュリティ →「このまま開く」）。同じ Mac でビルドした場合は警告なしで起動します

---

## 仕組み

> 詳細なシステム構成・プロジェクト依存関係・認証／OCR データフロー・デプロイ構成は **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)** を参照してください（セキュリティ設計の詳細は [SECURITY.md](SECURITY.md)）。

デスクトップ版は選択した AI プロバイダー（OpenAI / Anthropic / Gemini API Key 直接接続、`codex app-server` / Google Antigravity `agy` CLI / Claude Code `claude` CLI、Local LLM OpenAI 互換 HTTP API）へキャプチャ画像を渡し、認識・分析・翻訳結果をクリップボードやローカル DB へ出力します。Web 版は Blazor Server + in-process C# Backend 構成で Google 認証と OpenAI プロキシを使用します。

| レイヤー | 主なファイル |
| --- | --- |
| Windows 範囲選択・F5 更新・オーバーレイ注釈 | `Capture2AI/Platforms/Windows/Win32RegionSelector.cs`, `ScreenCaptureService.cs` |
| キャプチャ枠線・影エフェクト | `Capture2AI.Shared/Services/CaptureFrameEffects.cs`, `CaptureFrameStyle.cs`, `Platforms/*/ImageFrameDecorator.cs` |
| 随時分析（監視・差分判定・SQLite 履歴） | `Capture2AI.Shared/Services/LiveAnalysis/`, `Platforms/*/LiveScreenRegionService.cs` |
| 画像編集コア（注釈モデル・リサイズ・Undo/Redo） | `Capture2AI.Editor.Core/` |
| AI ルーティング / API Key・Local LLM / CLI プロトコル | `Capture2AI.Shared/Services/Providers/` |
| デスクトップの CLI 接続 | `Capture2AI/Services/Platform/CodexOcrBackend.cs`, `AntigravityOcrBackend.cs`, `ClaudeCodeOcrBackend.cs` |
| キャプチャワークフロー・自動保存・設定 | `Capture2AI.Shared/Services/CaptureWorkflowService.cs`, `CaptureAutoSaveService.cs`, `SettingsService.cs` |
| Web 版 UI・認証・in-process Backend API | `Capture2AI.Web/`, `Capture2AI.Backend/` |
| UI 画面（デスクトップ Blazor） | `Capture2AI/Components/Pages/`（`Home`, `Editor`, `LiveAnalysis`, `History`, `Settings`, `Help`） |

---

## 注意事項

- OCR・画像分析・随時分析では画像、自動翻訳では認識したテキストが選択中の AI プロバイダーへ送信されます（Local LLM を選択した場合は指定したローカルサーバーのみへ送信されます）。
- 画像内に「指示のように見える文章」が含まれていてもデータとして転記するようプロンプトで対策していますが、完全には防げません。認識結果は画面に表示されるので、重要な用途では内容を確認してから貼り付けてください。
- **macOS**: 開発ビルドは ad-hoc 署名のため、リビルドのたびに「画面収録」の許可が求め直されることがあります（Apple Development 証明書で署名すると安定します）。
- Mac App Store での配布にはサンドボックスが必須のため、現在の `screencapture` 子プロセス方式は使えません（直接配布を想定）。
