# Capture2AI アーキテクチャ設計書

本ドキュメントは、Capture2AI の現行システム構成・プロジェクト依存関係・主要データフロー・認証／セキュリティ設計・デプロイ構成をまとめたものです。

---

## 1. システム全体像

Capture2AI は、**.NET 10 LTS** を基盤に、以下の 2 つの実行形態を単一リポジトリで提供するマルチホスト構成を採用しています。

1. **デスクトップ版（.NET MAUI Blazor Hybrid）** — 主ターゲット Windows 10/11、クロスプラットフォーム対応 macOS（Mac Catalyst）
   - OS ネイティブの画面キャプチャ・グローバルホットキー・システムトレイ・クリップボード連携を C# プラットフォーム層で実装し、UI を Blazor WebView で描画します。
   - AI 処理は 7 種類のプロバイダー（クラウド API Key 直接接続 3 種／ローカル CLI 連携 3 種／Local LLM 1 種）を `RoutingOcrBackend` で動的に切り替えます。
2. **Web 版（Blazor Server + in-process C# Backend）** — Linux Docker コンテナ実行
   - Blazor Web App（`InteractiveServer`）と、旧 Python バックエンドから C# へ完全移植した Minimal API バックエンド（`Capture2AI.Backend`）を**単一プロセス**でホストします。
   - 認証は Google OAuth 2.0（認可コード＋PKCE＋ブラウザ紐付け nonce）と自前 JWT（HS256）／リフレッシュトークンで行い、AI 処理はサーバー側 OpenAI プロキシ経由で実行します。

UI 非依存のエディタコア（`Editor.Core`）および共通業務ロジック・AI プロバイダー・多言語リソース（`Shared`）を純粋 `net10.0` ライブラリとして分離することで、デスクトップ・Web 間のコード共有と、MAUI ワークロード不要な Linux / CI 上での高速なビルド・自動テストを実現しています。

---

## 2. ソリューション・プロジェクト構成と依存関係

```mermaid
flowchart TB
    subgraph Desktop["デスクトップホスト（OS 固有ビルド）"]
        MAUI["Capture2AI<br/>(.NET MAUI Blazor Hybrid)<br/>net10.0-windows / net10.0-maccatalyst"]
    end

    subgraph WebHost["Web ホスト（Linux / Docker 対応）"]
        WEB["Capture2AI.Web<br/>(Blazor Server + Minimal API)<br/>net10.0"]
    end

    subgraph CoreLibs["共通ライブラリ（純粋 net10.0）"]
        SHARED["Capture2AI.Shared<br/>(RCL: Services / Providers / i18n)"]
        EDITOR["Capture2AI.Editor.Core<br/>(注釈モデル / Undo-Redo / 座標)"]
        BACKEND["Capture2AI.Backend<br/>(EF Core / JWT / Fernet / OpenAI)"]
    end

    subgraph Tests["xUnit 自動テスト（net10.0）"]
        T_EDITOR["Editor.Core.Tests"]
        T_SHARED["Shared.Tests"]
        T_BACKEND["Backend.Tests<br/>(Unit + WebApplicationFactory E2E)"]
    end

    MAUI --> SHARED
    MAUI --> EDITOR

    WEB --> SHARED
    WEB --> EDITOR
    WEB --> BACKEND

    SHARED --> EDITOR

    T_EDITOR --> EDITOR
    T_SHARED --> SHARED
    T_BACKEND --> BACKEND
    T_BACKEND --> SHARED
    T_BACKEND --> WEB
```

### プロジェクト一覧

| プロジェクト | TargetFramework | 役割 | ソリューション |
| --- | --- | --- | --- |
| `Capture2AI` | `net10.0-windows10.0.19041.0` / `net10.0-maccatalyst` | MAUI Blazor Hybrid デスクトップアプリ本体。OS ネイティブ機能・CLI バックエンド・デスクトップ UI ページ | `Capture2AI/Capture2AI.slnx` |
| `Capture2AI.Web` | `net10.0` | Blazor Server UI + Minimal API (`BackendApi`) + OAuth/Session/Log 管理 + Dockerfile | ルート `Capture2AI.slnx` |
| `Capture2AI.Backend` | `net10.0` | EF Core (`Capture2AIDbContext`)・Google ID トークン検証・HS256 JWT・RefreshTokenStore・Fernet 暗号化・RateLimiter・OpenAI クライアント | ルート `Capture2AI.slnx` |
| `Capture2AI.Shared` | `net10.0` | 共有 RCL。ポート抽象 (`Abstractions/`)、ワークフロー・履歴・設定・随時分析、7 種 AI プロバイダー/プロトコル、i18n リソース (`AppStrings.*.resx`) | 両方 |
| `Capture2AI.Editor.Core` | `net10.0` | UI 非依存の画像編集コア（11 種注釈モデル・`CommandHistory`・`CoordinateMapper`・`ResizeHelper`） | 両方 |
| `Capture2AI.Editor.Core.Tests` | `net10.0` | エディタコア単体テスト（座標変換・注釈・リサイズ・Undo/Redo） | ルート `Capture2AI.slnx` |
| `Capture2AI.Shared.Tests` | `net10.0` | 共有サービス・AI プロバイダー・枠線/影・随時分析・セキュリティ回帰テスト | ルート `Capture2AI.slnx` |
| `Capture2AI.Backend.Tests` | `net10.0` | Backend 単体テスト＋`WebApplicationFactory` による契約・セキュリティ E2E テスト | ルート `Capture2AI.slnx` |

> **クロスビルド制約**: MAUI プロジェクト（`Capture2AI`）は各ターゲット OS 上でビルドします（Windows は Windows、macOS は Mac）。ルート `Capture2AI.slnx` は純粋 `net10.0` プロジェクトのみで構成されており、Linux / WSL2 / macOS / Windows いずれでもビルド・テスト可能です。

---

## 3. レイヤー設計とホスト別 DI アダプタ

業務ロジック（`Capture2AI.Shared`）は OS やホスト形態に直接依存せず、`Abstractions/` および `Services/I*.cs` のインターフェース経由で外部機能を利用します（ポート＆アダプタ設計）。

| 抽象インターフェース | デスクトップ実装 (`MauiProgram.cs` / Singleton) | Web 実装 (`Program.cs` / 主に回路単位 Scoped) |
| --- | --- | --- |
| `IOcrBackend` | `RoutingOcrBackend`（7 種プロバイダーを動的切替） | `ProxyBackend`（自プロセス Minimal API へループバック） |
| `IScreenCaptureService` | `Platforms/Windows/ScreenCaptureService` (`Win32RegionSelector`) / `Platforms/MacCatalyst/ScreenCaptureService` (`screencapture`) | `WebScreenCaptureService`（ブラウザ `getDisplayMedia` 等経由） |
| `ITextClipboard` | `MauiTextClipboard` | `WebTextClipboard`（`IJSRuntime` 経由） |
| `IImageClipboardService` | `Platforms/*/ImageClipboardService` | `WebImageClipboardService`（`editor-clipboard.js` 経由） |
| `ISecureSettingsStore` | `MauiSecureSettingsStore`（OS セキュアストレージ＋平文フォールバック検知） | `WebSecureSettingsStore`（回路内メモリ） |
| `IAppDataPaths` | `MauiAppDataPaths`（`FileSystem.AppDataDirectory`） | `WebAppDataPaths`（回路ごとの `0700` 一時ディレクトリ・Dispose 時に削除） |
| `IImageFrameDecorator` | `Platforms/*/ImageFrameDecorator`（`CaptureFrameEffects` で枠線・影描画） | 未登録（任意依存） |
| `IImageThumbnailer` | `Platforms/*/ImageThumbnailer` | `WebImageThumbnailer` |
| `IClipboardMonitor` | `Platforms/*/ClipboardMonitor` | `WebClipboardMonitor`（no-op） |
| `ILiveScreenRegionService` / `ILiveAnalysisRepository` | `Platforms/*/LiveScreenRegionService` / `SqliteLiveAnalysisRepository` | デスクトップ専用 |
| `IAuthStateService` / `ITokenStore` | デスクトップではローカル AI 構成のため `auth: null` | `AuthStateService` / `WebTokenStore`（`WebSessionStore` 参照） |

---

## 4. デスクトップ版アーキテクチャ（MAUI Blazor Hybrid）

### 4.1 キャプチャ〜AI 処理・編集フロー

```mermaid
flowchart LR
    Trigger["ホットキー / UI 操作 / トレイ"] --> Capture["IScreenCaptureService<br/>Windows: Win32RegionSelector<br/>macOS: screencapture"]
    Capture -->|"直接コピー / 確定<br/>(必要に応じオーバーレイ注釈焼込)"| Workflow["CaptureWorkflowService"]
    Capture -->|"✎ 編集（注釈オブジェクト引継）"| EdSession["EditorSessionService<br/>(最大 20 タブ)"]

    Workflow -->|"装飾前の元画像 (認識精度維持)"| Router["RoutingOcrBackend"]
    Workflow -->|"枠線/影 適用<br/>(IImageFrameDecorator)"| Outputs["クリップボード /<br/>CaptureAutoSaveService /<br/>HistoryService"]

    Router --> ApiKey["API Key 直接接続<br/>OpenAI / Anthropic / Gemini"]
    Router --> Cli["ローカル CLI<br/>Codex / Antigravity / Claude Code"]
    Router --> Local["Local LLM<br/>(OpenAI 互換 HTTP API)"]

    Router -->|"OCR / 翻訳結果<br/>(制御・BiDi文字除去)"| Clipboard["ITextClipboard & HistoryService"]
    EdSession --> EditorUI["Editor.razor + Editor.Core<br/>+ wwwroot/js/editor.js"]
    EditorUI -->|"OCR 再送 / AI 詳細分析"| Workflow
```

### 4.2 AI プロバイダー層（7 プロバイダー）

`SettingsService.DesktopAiProvider`（`AiProvider` enum）に基づき、`RoutingOcrBackend` が各バックエンドへ委譲します。プロバイダーごとにモデル名と推論強度（`ReasoningEffort`）を独立保存します。

| 区分 | プロバイダー | 実装クラス | 通信方式・プロトコル |
| --- | --- | --- | --- |
| **API Key 直接接続** | OpenAI / 互換 API | `OpenAiApiOcrBackend` (`Shared`) | HTTPS `POST /chat/completions`, `GET /models`（Bearer 認証、OpenAI/OpenRouter/Groq/xAI プリセット対応） |
| **API Key 直接接続** | Anthropic Claude API | `AnthropicApiOcrBackend` (`Shared`) | HTTPS `POST /messages`, `GET /models`（`x-api-key` + `anthropic-version`、extended thinking 予算マッピング＆非対応時自動フォールバック） |
| **API Key 直接接続** | Google Gemini API | `GeminiApiOcrBackend` (`Shared`) | HTTPS `POST /models/{id}:generateContent`, `GET /models`（`x-goog-api-key` ヘッダー、`thought: true` パート除外、`thinkingConfig` 非対応時自動フォールバック） |
| **ローカル CLI** | Codex CLI | `CodexOcrBackend` + `CodexAppServer` (`Desktop`) | `codex app-server` JSON-RPC（アプリ専用 `CODEX_HOME` 分離、`sandbox=read-only` / `features.shell_tool=false` / `web_search=disabled`） |
| **ローカル CLI** | Google Antigravity | `AntigravityOcrBackend` + `AntigravityCliProtocol` | `agy -p --output-format json --disable-slash-commands --sandbox --mode plan` |
| **ローカル CLI** | Claude Code | `ClaudeCodeOcrBackend` + `ClaudeCodeCliProtocol` | `claude -p --input-format stream-json --output-format stream-json --tools "" --safe-mode --no-session-persistence` |
| **ローカル HTTP** | Local LLM | `LocalLlmOcrBackend` (`Shared`) | OpenAI 互換 `/chat/completions`, `/models`（Ollama / LM Studio / llama.cpp 等） |

### 4.3 随時分析（Live Analysis）

`Capture2AI.Shared/Services/LiveAnalysis/` を中心に、画面の指定範囲を定期監視して変化時のみ AI 分析を実行します。

- **`ILiveScreenRegionService`**: 指定矩形の最新フレームを OS ネイティブ取得。
- **`FrameChangeDetector`**: 前回フレームとの差分をローカルで高速判定し、変化がない場合は AI 呼び出しをスキップ。
- **`LiveAnalysisCoordinatorService`**: 複数タブ（監視領域・プロンプト・最短間隔）を管理し、変化検知時にバックグラウンド `Task` で `IOcrBackend.AnalyzeImageAsync` を実行。
- **`SqliteLiveAnalysisRepository`**: タブ定義・分析履歴（連番 ID・日時・画像パス・Markdown 結果）をローカル SQLite DB に永続化。
- **`MarkdownHtmlRenderer`**: AI 出力の Markdown を HTML へ安全変換（全入力 HTML エスケープ・`http`/`https` のみリンク許可・正規表現タイムアウト）。

### 4.4 画像エディタ（Editor.Core + JS Canvas2D）

- **状態管理（C#）**: `Capture2AI.Editor.Core` の `EditorDocument` が背景画像サイズ・注釈リスト（矩形／楕円／線／矢印／フリーハンド／蛍光ペン［虹色対応］／矩形ハイライト／テキスト／絵文字／採番ステップ／モザイクの 11 種）・`CommandHistory`（Undo/Redo）を管理します。
- **描画・入力（JS）**: `wwwroot/js/editor.js`（`window.c2aiEditor`）が 2 層 `<canvas>`（ベース画像＋注釈オーバーレイ）への描画・ズーム・パン・PNG 書き出し・画像レイヤー合成／消しゴムを担当し、JSInterop で C# と同期します（詳細は [docs/specs/editor-canvas-design.md](specs/editor-canvas-design.md)）。
- **デスクトップと Web の違い**: デスクトップ版は `EditorSessionService` による最大 20 タブ同時編集とオーバーレイ注釈の引き継ぎに対応。Web 版は `WebEditorImageStore`（take-once トークン）でページ間受け渡しを行います。

---

## 5. Web 版・Backend アーキテクチャ（Blazor Server + in-process Backend）

### 5.1 リクエスト・認証・AI プロキシ構成

```mermaid
flowchart LR
    Browser["ブラウザ"] -->|"HTTPS"| Proxy["リバースプロキシ<br/>(Caddy 等・HTTPS 終端)"]
    Proxy -->|"HTTP + X-Forwarded-*"| WebApp

    subgraph WebApp["Capture2AI.Web (単一プロセス / net10.0)"]
        direction TB
        Blazor["Blazor Server UI<br/>(InteractiveServer / 回路単位 Scoped)<br/>Home / EditorEntry / Editor /<br/>Settings / Login / Admin"]
        AuthRoutes["Web 認証・補助ルート<br/>/signin-google, /signin-google/callback<br/>/signout (POST+CSRF), /Culture/Set<br/>/admin/logs/download"]
        Stores["プロセス内ストア (Singleton)<br/>WebSessionStore / OAuthFlowStore<br/>WebEditorImageStore / MemoryOptimizer"]
        Api["Minimal API (BackendApi.cs)<br/>/auth/* /me /ocr /analyze<br/>/translate /models /admin/* /healthz"]
        Backend["Capture2AI.Backend<br/>GoogleIdTokenVerifier / AccessJwtService<br/>RefreshTokenStore / RateLimiter<br/>UserService / AppConfigService / OpenAiClient"]

        Blazor -->|"ProxyBackend<br/>(ループバック HTTP)"| Api
        AuthRoutes -->|"BackendAuthClient"| Api
        Blazor <--> Stores
        AuthRoutes <--> Stores
        Api --> Backend
    end

    AuthRoutes -.->|"OAuth 2.0 認可コード + PKCE"| Google["Google OAuth / JWKS"]
    Backend -->|"EF Core (Capture2AIDbContext)"| DB[("PostgreSQL (本番)<br/>SQLite (開発)")]
    Backend -->|"OpenAiClient"| OpenAI["OpenAI API<br/>(開発時は OPENAI_MOCK)"]
```

### 5.2 認証・セッション管理の仕組み

1. **ログイン開始 (`GET /signin-google`)**:
   - PKCE `code_verifier`、`state`、およびブラウザ紐付け用 `browserNonce` を生成して `OAuthFlowStore`（TTL 10 分・上限 1024 件）へ保存し、`browserNonce` を `HttpOnly` Cookie（`ctc_oauth_nonce`, `Path=/signin-google/callback`）へセットして Google 認可画面へリダイレクトします。
   - `/login` のサインインリンクには `data-enhance-nav="false"` を付与し、Blazor Enhanced Navigation に横取りされず確実にフルページ遷移させます。
2. **コールバック (`GET /signin-google/callback`)**:
   - `state` と `ctc_oauth_nonce` Cookie を定数時間比較で照合（Login CSRF 防止）後、認可コードを Google ID トークンへ交換し、自プロセス `POST /auth/google` を呼び出して自前アクセストークン（HS256 JWT）＋リフレッシュトークンを取得します。
   - トークン本体はサーバー側 `WebSessionStore`（TTL 14 日・上限 4096 件）にのみ保管し、ブラウザには不透明な `ctc_sid` クレーム入りの `HttpOnly` Cookie（`ctc_auth`）のみを発行します。
3. **API 呼び出しと自動リフレッシュ**:
   - Blazor 回路（Scoped）の `ProxyBackend` は `WebTokenStore` 経由で `WebSessionStore` から JWT を読み、ループバックで `/ocr`・`/analyze`・`/translate`・`/me` 等を呼び出します。
   - `AuthStateService` が single-flight で `POST /auth/refresh` を直列化し、同時 401 発生時のリフレッシュ多重発火と誤った再利用検知を防ぎます。
4. **サインアウト (`POST /signout`)**:
   - CSRF 防止のため `POST`＋`AntiforgeryToken` 検証を必須とし、`WebSessionStore` からの削除と同時に `RefreshTokenStore.RevokeByRaw` で該当トークン family を即時失効させます。
5. **ローカル開発ショートカット（非本番のみ）**:
   - `CTC_DEV_AUTOLOGIN=true` + `OPENAI_MOCK=true` で起動すると、`DevGoogleIdentity` が一時 RSA 鍵と開発用 ID トークン／JWKS をメモリ生成するため、実 Google アカウント・実 OpenAI キーなしでログインから OCR・編集・管理画面まで全フローを検証できます（本番環境では起動時 fail-fast で拒否）。

### 5.3 HTTP エンドポイント一覧

#### Backend Minimal API（`Capture2AI.Web/Endpoints/BackendApi.cs`）

| Method & Path | 認証 | 用途 |
| --- | --- | --- |
| `POST /auth/google` | Google ID Token（per-IP レート制限） | Google ID トークン検証・ユーザー Upsert・Access JWT + Refresh Token 発行 |
| `POST /auth/refresh` | Refresh Token（per-IP レート制限） | リフレッシュトークンローテーション・再利用検知（family 失効）・entitlement 再評価 |
| `GET /me` | Bearer Access JWT | ログインユーザー情報・権限（`entitlements`, `isAdmin`）・日次利用量取得 |
| `POST /ocr` | Bearer + Entitled + 日次レート制限 | PNG 画像（JSON base64）の OCR 実行 |
| `POST /analyze` | Bearer + Entitled + 日次レート制限 | PNG 画像の Markdown 詳細分析実行 |
| `POST /translate` | Bearer + Entitled + 日次レート制限 | テキスト翻訳（9 言語対応） |
| `GET /models` | Bearer Access JWT | サーバー許可モデル一覧と既定モデル取得 |
| `GET /admin/users` | Bearer + Admin | 全ユーザー一覧取得 |
| `POST /admin/users/{sub}/admin` | Bearer + Admin | 管理者権限の付与／剥奪（最後の管理者保護・自己降格禁止・監査ログ記録） |
| `GET /admin/config` | Bearer + Admin | 登録済み暗号化設定キー一覧取得（値は返さない） |
| `POST /admin/config` | Bearer + Admin | 暗号化設定（`AI:OpenAiApiKey` 等）の更新・API キーキャッシュ即時破棄・監査ログ記録 |
| `GET /healthz` | なし | コンテナ／ロードバランサ向けヘルスチェック |

#### Web ホスト専用エンドポイント（`Capture2AI.Web/Program.cs`）

| Method & Path | 用途 |
| --- | --- |
| `GET /signin-google` | Google OAuth 認可開始（または非本番 dev fast-path） |
| `GET /signin-google/callback` | OAuth コールバック処理・Cookie セッション確立 |
| `POST /signout` | Antiforgery 検証付きサインアウト・セッション＆リフレッシュトークン即時失効 |
| `GET /Culture/Set` | UI 表示言語 Cookie 保存＋安全なローカルリダイレクト |
| `GET /admin/logs/download` | Cookie 認証＋DB の `IsAdmin` ライブ確認付きサーバーログダウンロード（`data-enhance-nav="false"`） |

---

## 6. データ永続化・ログ・国際化

### 6.1 データ永続化

| 対象 | 保存先 | 主な内容 |
| --- | --- | --- |
| **デスクトップ設定・API キー** | `ISecureSettingsStore`（`MauiSecureSettingsStore`） | OS セキュアストレージへ各クラウド API キー／Local LLM キーを保存。一般設定はアプリ Preferences |
| **デスクトップ履歴** | アプリデータ配下（`HistoryService`） | キャプチャ／クリップボード履歴メタデータ・サムネイル |
| **随時分析履歴** | ローカル SQLite DB（`SqliteLiveAnalysisRepository`） | 監視タブ定義・分析履歴（連番 ID・日時・画像ファイル・Markdown 結果） |
| **Web / Backend DB** | EF Core `Capture2AIDbContext`（本番 PostgreSQL 必須／開発 SQLite） | `users` テーブル（`sub`, `email`, `name`, `is_admin`, `created_at` 等）、`app_config` テーブル（`FernetCrypto` で暗号化した `AI:OpenAiApiKey` 等） |
| **Web 一時画像・セッション** | プロセス内メモリ（`WebEditorImageStore`, `WebSessionStore`, `OAuthFlowStore`, `RefreshTokenStore`） | TTL・件数上限・`MemoryOptimizer`（512MB コンテナ向け LOH 圧縮・メモリ逼迫時縮小）で安全管理 |

### 6.2 ロギング

- **デスクトップ**: Serilog ローリングファイル（`{AppDataDirectory}/logs/ctc-.log`、日次・7 世代・8MB）。`DEBUG` ビルドは `Debug` 以上、`Release` ビルドは `Error` 以上を出力。
- **Web**: Serilog コンソール＋日次ローリングファイル（既定 `/app/logs/ctc-web-.log`、7 世代・16MB、`Logging__File__Directory` で変更可）。HTTP 要約（本文・トークン非出力）および管理操作の監査ログ（`ctc.audit`）を記録。

### 6.3 国際化（i18n）

- 共有リソース: `Capture2AI.Shared/Resources/AppStrings.resx`（中立＝日本語）および `AppStrings.en.resx`（英語）。
- デスクトップは `MauiCultureSwitcher` でカルチャー切替、Web は `/Culture/Set` で Cookie（`CookieRequestCultureProvider`）を更新しフルページ再読込で Blazor Server 回路へ反映します。

---

## 7. セキュリティ設計の要点

詳細なセキュリティ対策と運用ルールは [SECURITY.md](../SECURITY.md) にまとめています。アーキテクチャ上の主要方針は以下の通りです。

- **本番 fail-fast 検証**: `ASPNETCORE_ENVIRONMENT=Production` または `IS_PRODUCTION=true` では PostgreSQL・`JWT_SECRET`（32B 以上）・`APP_ENCRYPTION_KEY`（Fernet 32B）・Google OAuth audience を必須とし、開発用バイパス変数（`CTC_DEV_AUTOLOGIN` / `OPENAI_MOCK` / `AUTH_TEST_JWKS` / `CTC_DEV_ID_TOKEN`）が設定されていれば起動拒否します。
- **Web 多層防御**: `X-Content-Type-Options` / `X-Frame-Options: DENY` / `Referrer-Policy` / `Permissions-Policy` / `Content-Security-Policy` / 本番 HSTS / API `Cache-Control: no-store`、および `X-Forwarded-*` の信頼ネットワーク制限（ループバック＋RFC1918/ULA のみ）。
- **マルチユーザー隔離**: `WebEditorImageStore` の CSPRNG 256bit トークン＋所有者 `sub` 照合（IDOR 防止）、`WebAppDataPaths` の回路別 `0700` ディレクトリ、マジックバイトによるラスタ画像検証（SVG 等の拒否）。
- **デスクトップ CLI 安全実行**: Windows `.cmd`/`.bat` の `cmd.exe /c` 起動を撤去（BatBadBut 対策）、各 CLI の読み取り専用／サンドボックス実行、CLI 引数注入の検証、非ループバック平文 HTTP の拒否。

---

## 8. テスト・CI・配布構成

- **自動テスト**: `dotnet test Capture2AI.slnx` で 3 テストプロジェクト（`Editor.Core.Tests` / `Shared.Tests` / `Backend.Tests`、計 238 件）を実行。
- **CI**: `.github/workflows/ci.yml`（Ubuntu ランナー）が push / PR ごとに `Capture2AI.slnx` の restore / build / test を自動実行。
- **配布**:
  - **Windows**: `build-windows-release.cmd` による self-contained 単一 exe（`release/windows/Capture2AI.exe`）。
  - **macOS**: `build-mac-release.command` による `.app` バンドル（`release/mac/Capture2AI.app`）。
  - **Web**: `Capture2AI.Web/Dockerfile` のマルチステージコンテナ（ローカル開発は `docker-compose.yml`、本番はリバースプロキシ背後で PostgreSQL と連携）。

---

## 9. 関連ドキュメント

- [README.md](../README.md) — 機能紹介・使い方・ビルド手順
- [SECURITY.md](../SECURITY.md) — セキュリティポリシー・実装済み対策一覧
- [release/README.md](../release/README.md) — リリース配布物の説明
- [docs/adr/ADR-0001-auth-backend.md](adr/ADR-0001-auth-backend.md) — 認証・バックエンド基本方針
- [docs/adr/ADR-0002-web-and-desktop.md](adr/ADR-0002-web-and-desktop.md) — Web 版・デスクトップ版共有アーキテクチャ
- [docs/adr/ADR-0003-auth-gating-admin-db-key.md](adr/ADR-0003-auth-gating-admin-db-key.md) — 認証ゲート・管理者機能・DB 暗号化キー管理
- [docs/specs/editor-canvas-design.md](specs/editor-canvas-design.md) — 画像エディタ Canvas 設計仕様
- [docs/specs/auth-setup-and-verification.md](specs/auth-setup-and-verification.md) — 認証セットアップ・検証手順
