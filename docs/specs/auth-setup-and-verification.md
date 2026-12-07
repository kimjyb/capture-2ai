# 認証（Google OAuth）セットアップと検証手順

- 対象: Web 版（`Capture2AI.Web` / in-process C# `Capture2AI.Backend`）の認証構成
- 関連: [ADR-0003](../adr/ADR-0003-auth-gating-admin-db-key.md)、[ADR-0001](../adr/ADR-0001-auth-backend.md)、`stage5-implementation-plan.md`

> **最新ステータス**:
> - **デスクトップ版（MAUI）** はローカルの Codex CLI（`codex app-server` + ChatGPT サインイン）へ移行しており、Google OAuth / `embedded-client-config.txt` / backend プロキシは使用しません（詳細は `README.md` 参照）。
> - **旧 Python `backend/`** は廃止・削除され、C# `Capture2AI.Backend` を `Capture2AI.Web` が in-process でホストする単一サービス構成になっています。下部の MAUI / `backend` に関する歴史的記述は Web 版および設計経緯の参照用です。

## 1. 全体像

クライアント（MAUI / Web）は Google で認証して **Google ID トークン**を取得し、backend `/auth/google` に提示する。
backend は ID トークンを検証（署名/iss/aud/email_verified）して**自前 JWT**を発行し、以後クライアントは
その JWT(Bearer) で `/ocr` `/analyze` `/translate` `/models` `/admin/*` を呼ぶ。OpenAI キーは backend が保持。

```
[MAUI/Web] --Google OAuth--> [Google] --id_token--> /auth/google --(検証)--> 自前JWT
[MAUI/Web] --Bearer 自前JWT--> /ocr 等（OpenAIキーは backend 保持）
```

## 2. Google Cloud Console での OAuth クライアント作成

MAUI（デスクトップ）と Web ではクライアント種別が異なり、**ID トークンの `aud`（=client_id）も別**になる。

| 用途 | クライアント種別 | リダイレクト | 備考 |
|---|---|---|---|
| MAUI(Win/Mac) | **デスクトップ アプリ** | ループバック `http://127.0.0.1:<任意ポート>`（自動許可） | client_id + client_secret（secret は Google 仕様上「非機密」） |
| Web | **ウェブ アプリケーション** | `https://<webホスト>/signin-google/callback`（段階6b で実装） | client_id + client_secret |

同意画面（OAuth consent screen）でスコープ `openid email profile` を設定。

## 3. backend の環境変数

| 変数 | 用途 |
|---|---|
| `GOOGLE_OAUTH_CLIENT_ID` | 単一クライアントの aud 検証値 |
| `GOOGLE_ALLOWED_AUDIENCES` | **複数クライアント共存時**の aud 許可リスト(CSV)。MAUI と Web を両方使う場合は両 client_id を列挙（未設定なら `GOOGLE_OAUTH_CLIENT_ID` 単独） |
| `GOOGLE_ALLOWED_ISS` | 既定 `accounts.google.com,https://accounts.google.com` |
| `JWT_SECRET` | 自前 JWT(HS256) 署名鍵（本番必須） |
| `DATABASE_URL` | Cloud SQL(PostgreSQL)。ローカル/テストは SQLite |
| `APP_ENCRYPTION_KEY` | app_config(OpenAIキー)の Fernet 鍵。本番必須・不正/未設定で起動拒否 |
| `ALLOWED_DOMAINS` | 利用許可ドメイン(CSV)。例 `shirokumapower.com` |
| `DISABLED_EMAILS` | 個別除外(CSV) |
| `ADMIN_EMAILS` | ログイン時に is_admin 付与するメール(CSV) |
| `OPENAI_API_KEY` | OpenAI 直キー（admin 画面でDB設定すればそちらが優先） |
| `OPENAI_MOCK` | `true` で実 OpenAI 不要のモック応答 |

> **重要**: MAUI(デスクトップ client) と Web(Web client) を同一 backend で併用する場合は
> `GOOGLE_ALLOWED_AUDIENCES="<desktop_client_id>,<web_client_id>"` を設定する（`aud` が異なるため）。

## 4. クライアントの設定

### MAUI（段階5b）
- 設定値は 3 つ: `CTC_GOOGLE_CLIENT_ID` / `CTC_GOOGLE_CLIENT_SECRET`（デスクトップ クライアント）、
  `CTC_BACKEND_URL`（既定 `http://localhost:8000`）。
- 供給経路は 2 つ（環境変数が優先）:
  1. **環境変数** — 開発時向け。⚠️ **macOS の `.app` を Finder/Dock から起動するとシェルの環境変数は
     届かない**（launchd の最小環境のみ継承）。ターミナルから `CTC_GOOGLE_CLIENT_ID=... open -n <.app>` と
     起動した場合のみ届く（Windows は setx/システム設定でレジストリ経由で GUI アプリに届く）。
  2. **ビルド時埋め込み** — 配布版向け。リポジトリ直下（優先）or `Capture2AI/` 直下の
     `embedded-client-config.txt`（KEY=VALUE 形式、テンプレート `embedded-client-config.txt.example`）を
     ビルド時に `EmbeddedClientConfig.g.cs` の定数として焼き込む。**Mac 配布版はこちらが必須**。
     desktop クライアントの client_id/secret は Google 仕様上「非機密」のため平文埋め込みで問題ない。
     **埋め込みは Release ビルド限定**（Debug は常に空定数。設定ファイルをリポジトリに常置しても
     開発実行が本番 backend へ誤接続しない）。
- フロー: `MauiGoogleSignIn` がループバック+PKCE でブラウザ認可→id_token→`/auth/google`。

### Web（段階6/6b）
- `appsettings.json` の `Backend:BaseUrl`。
- 段階6b の実 OIDC では Web クライアントの client_id/secret と `/signin-google/callback` を設定（実装時に追記）。

## 5. ローカル検証（実 Google 不要）

`Capture2AI.Web` は `Capture2AI.Backend` を in-process でホストしているため、実 Google OAuth・実 OpenAI キーなしでローカル検証できます。

### 方法 A: Docker Compose（推奨・最速）

```bash
docker compose up --build
# → http://localhost:5083 を開き「Google でサインイン」を押すと dev 用一時 RSA 鍵で自動ログイン
#   （CTC_DEV_AUTOLOGIN=true / OPENAI_MOCK=true / SQLite ephemeral）
```

### 方法 B: `dotnet run`（Docker なし）

```bash
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS=http://127.0.0.1:5083 \
CTC_DEV_AUTOLOGIN=true \
OPENAI_MOCK=true \
JWT_SECRET=dev-jwt-secret-0123456789-abcdefghij \
  dotnet run --project Capture2AI.Web --no-launch-profile
```

### 自動テスト（単体 + WebApplicationFactory 契約 E2E）

```bash
dotnet test Capture2AI.Backend.Tests
dotnet test Capture2AI.Shared.Tests
```

検証ポイント:
- サインイン → `/me` が `isAdmin`/`entitlements` を返す。
- OCR（MAUI=キャプチャ / Web=アップロード）→ backend 経由で `MOCK-OCR` 応答。
- 未サインインでは OCR/翻訳/分析がブロックされる。
- 管理画面（Web、admin のみ）でキー設定（DB 暗号保存）・ユーザーの admin 付与/剥奪。

## 6. 実 Google での E2E チェックリスト（本番前）

1. Google Cloud で desktop / web クライアント作成、同意画面設定。
2. backend に `GOOGLE_ALLOWED_AUDIENCES`（両 client_id）・`JWT_SECRET`・`DATABASE_URL`(Cloud SQL)・`APP_ENCRYPTION_KEY`・`ALLOWED_DOMAINS`・`ADMIN_EMAILS`・`OPENAI_API_KEY` を Secret Manager 経由で設定。
3. `OPENAI_MOCK` を外す（実 OpenAI）。
4. MAUI: `CTC_GOOGLE_CLIENT_ID/SECRET` 設定、実ブラウザでサインイン（ループバック到達を Win/Mac 双方で確認）。
5. Web: Web クライアントで `/signin-google` 経由のサインイン（段階6b）。
6. admin 画面で OpenAI キーを設定し、OCR が DB キーで動作することを確認。

> **未検証事項**: 実 Google OAuth クライアント＋実ブラウザでの E2E は外部設定が必要なため、実装時点では未実施。
> 特に MAUI のループバック（生 TCP）到達は Win(非パッケージ)/Mac Catalyst の実機で要確認。
