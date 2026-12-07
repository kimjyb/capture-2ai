# ADR-0002: Web 版（Blazor Web App）追加とデスクトップ版とのコード共有

- ステータス: **Accepted（su1 確定 2026-06-19）**
- 日付: 2026-06-19
- 起案・確定: su1（kim の方針確認に基づく）
- 承認: kim（「Web版とデスクトップ版の両方を使えるようにしたい」「PWA対応は不要」「Webはサーバへ社内デプロイ」「OpenAIキーは既存 backend プロキシ経由」）
- 関連: ADR-0001（Google 認証 + backend プロキシ）、`backend/`（実装済み）

> 本 ADR は **Web 版の追加方針とコード共有構造の固定** を扱う。デスクトップ版（MAUI）は廃止せず、
> 両者で UI とドメインロジックを共有し、プラットフォーム依存機能のみホスト別に差し替える。

---

## 1. コンテキスト

現状の capture-2ai は **MAUI Blazor Hybrid**（Windows / MacCatalyst 専用）。
UI は Blazor コンポーネント（`Components/`）、ドメインロジックは `Services/` と
UI 非依存ライブラリ `Capture2AI.Editor.Core` に分離済み。OCR/翻訳は backend プロキシ
（ADR-0001、`backend/` 実装済み）経由に寄せる方針。

kim の要件:
- **Web 版とデスクトップ版の両方** を使えるようにする（デスクトップ版は廃止しない）。
- Web 版は **社内サーバへデプロイ** して使う。
- OpenAI キーは **既存 backend プロキシ経由**（キーはサーバ保持）。
- **PWA 対応は不要**。

## 2. 決定

### 2.1 Web 版のホスティング方式 — Blazor Web App（Server interactivity）
- 新規プロジェクト `Capture2AI.Web`（`dotnet new blazor -int Server`、net10.0）を追加する。
- **Server インタラクティブ**を採用。理由:
  1. backend プロキシのキー秘匿・サーバ間通信と相性が良い（C# ロジックがクライアントに落ちない）。
  2. `Editor.Core` や既存サービスをそのまま動かせる（WASM の制約・AOT 配慮が不要）。
  3. 社内サーバ常時接続前提のため SignalR 常時接続が許容できる。
- **PWA 化はしない**（manifest / Service Worker を追加しない）。

### 2.2 コード共有 — Razor Class Library（RCL）
- 共有 UI ライブラリ **`Capture2AI.Shared`**（RCL, net10.0）を新設し、以下を集約:
  - 画像エディタ UI（`Editor.razor` / `Editor.razor.css`）と `wwwroot/js/editor.js`
  - 共有ページ（`Home` / `History` / `Settings` / `Help`）のうち、プラットフォーム非依存にできる部分
  - **プラットフォーム抽象インターフェース**（後述 2.4）
  - `Editor.Core` への参照
- MAUI 版・Web 版はともに RCL を参照し、**同一のエディタ UI を共有**する（二重メンテ回避）。
- 移行は段階的に行い、各段階で MAUI 版（Mac ビルド）と Web 版（Linux 実走）の双方が壊れないことを確認する。

### 2.3 リポジトリ構成（目標）
```
Capture2AI.Editor.Core/      … 注釈・Undo/Redo（UI非依存・既存）
Capture2AI.Shared/           … 共有 UI(RCL) + プラットフォーム抽象 IF（新規）
Capture2AI/                  … MAUI ホスト（Windows/Mac、既存）
Capture2AI.Web/              … Blazor Web App ホスト（社内サーバ、新規）
backend/                                … OCR/翻訳/分析プロキシ（既存・拡張）
```

### 2.4 プラットフォーム抽象（ホスト別に実装を差し替え）
共有 UI はインターフェースにのみ依存し、各ホストが実装を DI 登録する。

| 抽象 | デスクトップ（MAUI）実装 | Web 実装 |
|---|---|---|
| `IScreenCaptureService` | Snipping Tool / mac 範囲選択 | **当面非対応**（将来 `getDisplayMedia`） |
| `IImageClipboardService` | ネイティブ（DPAPI/UIPasteboard） | **Async Clipboard API**（JS interop） |
| `IClipboardMonitor` | 常時監視 | **No-op**（ブラウザ制約で監視不可） |
| `ISettingsStore` | SecureStorage / Preferences | **localStorage**（機微情報は持たない） |
| `IHistoryStore` | ローカル FS | **IndexedDB**（クライアント保持）/ 将来サーバ |
| `IGlobalHotkeyService` / `ITrayIconService` / `IWindowController` | あり | **No-op**（Web 概念外） |
| OCR/翻訳/分析 | `IOcrBackend`（ADR-0001） | 同一 `IOcrBackend`（backend プロキシ経由） |

### 2.5 Web 版の入力導線（キャプチャ代替）
- Web 版の主入力は **画像のアップロード（ファイル選択）と貼り付け（Ctrl/Cmd+V → Async Clipboard / paste イベント）**。
- 取得後は共有エディタで編集 → OCR/分析 → 結果コピー / 画像ダウンロード。
- **OS 全画面の範囲ドラッグ選択はブラウザでは不可**。将来 `getDisplayMedia`（画面共有方式）をオプション追加し得るが、本 ADR の初期スコープ外。

### 2.6 認証（Web 版）
- ADR-0001 の backend は **Google 認証必須**。Web 版もこれに合わせ **Google OIDC** を採用する。
- Web 版は MAUI の `WebAuthenticator` ではなく **ブラウザの OIDC リダイレクト**（`/auth/google` への ID トークン提示）で access JWT を得る。
- 開発初期は backend をローカル起動し、認証ゲートの結線は段階的に行う（最初はエディタ＋アップロード＋（モックまたはローカル backend）OCR の実走を優先）。

### 2.7 AI 分析エンドポイント（backend 拡張）
- 要望「AI に詳しく分析（Markdown）」は現状クライアント実装のみ。backend プロキシ経由方針に合わせ、
  **`POST /analyze`**（画像→Markdown 分析、`/ocr` と同じ認証・レート・サイズ制限）を backend に追加する。

## 3. スコープと段階

1. **基盤**: `Capture2AI.Web`（Blazor Server）を作成し、`Editor.Core` 参照で Linux 上で起動確認。
2. **共有化**: `Capture2AI.Shared`(RCL) を作り、エディタ UI（`Editor.razor` / `editor.js`）を移して両ホストから参照。
3. **抽象差し替え**: プラットフォーム IF を整理し、Web 実装（Clipboard/Settings/History/No-op 群）を提供。
4. **OCR/分析結線**: `IOcrBackend`（Proxy）と backend `/analyze` を実装し、Web に結線。
5. **認証**: Google OIDC ゲートを Web に結線。
6. **デプロイ**: 社内サーバ向け Docker / 起動手順を整備。

各段階で **Linux 上で `dotnet run` し実走検証**できる（Web 版は MAUI と異なり Mac 不要）。

## 4. 影響・リスク

- **既存 MAUI 版を壊さないこと**が最優先。RCL 移行は段階的に行い、各段で MAUI（Mac ビルド）と Web（Linux 実走）の両方を確認する。
- Web 版は **キャプチャ・監視・ホットキー・トレイが無い**機能差がある（ブラウザ制約。ADR で明示し、UI 上も非表示/無効化する）。
- 履歴の保存先が Web ではクライアント（IndexedDB）になり、デスクトップ版とは**共有されない**（別ストア）。将来サーバ集約は別 ADR とする。
- Server 方式は **SignalR 常時接続**前提。社内 LAN/サーバなら問題ないが、回線品質が悪い環境では体感が落ちる。

## 5. 代替案（不採用）

- **WASM 単独**: キー秘匿・backend 認証が複雑化し、C# が全量クライアントに落ちる。Server を採用。
- **Web 版だけにしてデスクトップ廃止**: kim 要件「両方使えるように」に反するため不採用。
- **PWA 化**: kim が不要と明示。manifest/SW を追加しない。
- **razor をコピーして二重管理**: メンテ性が悪い。RCL 共有を採用。
