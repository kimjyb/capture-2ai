# 段階5 認証ゲーティング 実装計画

- 日付: 2026-06-22
- 対象: 「未認証では OCR/翻訳を使えない」状態の実現（[ADR-0003](../adr/ADR-0003-auth-gating-admin-db-key.md)）
- 前提: [ADR-0001](../adr/ADR-0001-auth-backend.md)（I/O 契約）/ `docs/IMPLEMENTATION_PLAN.md` §9（依存と落とし穴）
- 作成方法: 6ワークストリーム現状確認 → 計画統合 → 敵対的検証（本書は検証で出た HIGH 指摘を反映済み）

> 本書は「何を・どの順で・どう検証するか」を定める実装計画。決定の正本は ADR-0003。
> 全マイルストーンは **`uv venv` 3.11 + `AUTH_TEST_JWKS` + `mint_id_token` + `OPENAI_MOCK` + in-memory SQLite** で
> **実 Google / 実 OpenAI / 実 PostgreSQL なし・Mac 単独**で検証できるよう設計する（[[web-stack-runs-on-mac-host]]）。

---

## 0. 着手前に解決が必要な未確定事項（openResearch）

| 重要度 | 項目 | 影響 | 解決タイミング |
|---|---|---|---|
| ✅**確定** | **DB 接続先 = Cloud SQL (PostgreSQL)**（ADR-0003 通り。既存 `shiroman-postgres-1` 相乗りは採用しない）。接続方式は **Cloud Run の `--add-cloudsql-instances` による Unix socket**（`postgresql+psycopg://USER:PASS@/DBNAME?host=/cloudsql/INSTANCE_CONNECTION_NAME`）を既定とし、`psycopg[binary]` で接続（`cloud-sql-python-connector`+`pg8000` は使わず依存最小化）。資格情報は Secret Manager 注入。IAM DB 認証/Python Connector は将来オプション | M1 の `DATABASE_URL`・Dockerfile・Cloud Run 設定が確定 | 2026-06-22 確定 |
| **高** | **MAUI デスクトップ OAuth コールバック手段**: `WebAuthenticator`+カスタムURIスキーム vs ループバック `HttpListener`。非パッケージ Windows(`WindowsPackageType=None`)/Mac Catalyst ad-hoc で実動するか | M5b（実 OAuth）がブロックされる。Win/Mac で手段が分かれる可能性 | **M5b 着手前に検証** |
| 中 | **Web の認証スキーム**: Cookie/OIDC か backend JWT 連携か。Web に SecureStorage は無い → トークン保管を Cookie(HttpOnly)/ProtectedSessionStorage/サーバ側セッションのどれにするか | M6-T3 の設計 | M6 着手前 |
| 中 | **RateLimiter の永続化**: in-memory 据え置き（`--max-instances=1` 前提）か Redis 化（既存 `shiroman-redis-1` 稼働中）か。本番複数インスタンスで rate limit が実質 N 倍になる | M1/M2 の境界 | M1 着手前に方針決定 |
| 低 | `cryptography` の top-level pin が PyJWT[crypto] 要求版（現状 transitive 49.0.0）と衝突しない版選定 | M1-T1 | M1 内 |
| 低 | 移行期に `OpenAIDirectBackend`（直叩きアダプタ）を回帰確認用に残すか即削除か | M5 | M5 内で明示 |

---

## 1. 方針と依存順

- 方針: **案1 完全 backend 経由 + 案B 管理画面 DB キー管理**（ADR-0003）。
- 依存順（IMPLEMENTATION_PLAN §9.2 準拠、backend を source of truth として先行）:

```
M1 DB基盤 → M2 認証+永続化 → M3 admin+DBキー → M4 クライアント認証基盤
                                                      ↘
                                          M5a/M5b プロキシ化+ゲート → M6 Web
```

- 根拠: backend が認証/entitlements の権威。クライアント(M4/M5/M6)はその契約を消費。
  「Web で動かす」は **M3(保護API) + M4(トークン) + M5(プロキシ)** が hard 前提（§9.2）。

---

## 2. マイルストーン

### M1: backend DB 基盤（SQLAlchemy 2.0 同期 + Alembic + users/app_config）
**Goal**: DB 依存ゼロの現状に DB 基盤を導入し、`users`/`app_config` の2テーブルと、テスト/ローカル=SQLite・本番=PostgreSQL を切替可能な engine/session を新設。**既存31テストを壊さない**テスト DB ライフサイクルを確立。
**依存**: なし（土台）
**検証**: `uv venv` 3.11 → `pytest`（in-memory SQLite, 既存31件 green）→ `alembic upgrade head`/`downgrade base` が SQLite で往復 → `docker build` 成功。実 PostgreSQL 不要。

| Task | 内容 | 主なファイル | 完了条件 |
|---|---|---|---|
| M1-T1 | 依存追加: SQLAlchemy(2.0.x)/alembic(1.x)/`psycopg[binary]`(slim でビルド依存不要)/`cryptography`(Fernet 用に top-level pin) | `backend/requirements.txt` | `uv venv`(3.11) で install 成功、`import sqlalchemy, alembic; from cryptography.fernet import Fernet` が通る |
| M1-T2 | `db.py`: `DeclarativeBase`、`DATABASE_URL` から engine（本番=PG/未設定=SQLite）、`sessionmaker`、`get_db()`(per-request, finally close)。**同期** SQLAlchemy（既存が全 sync。async 化は main.py 全体に波及するため不採用） | `backend/app/db.py` | SQLite(:memory:)/PG URL 両方で engine 構築が分岐 |
| M1-T3 | `models_db.py`: `users`(id/google_sub unique/email/name/is_admin bool default false/created_at/last_login_at)・`app_config`(id/key unique/value/is_encrypted) | `backend/app/models_db.py` | `create_all()` で2テーブルが unique 制約付き作成、SQLite で CRUD |
| M1-T4 | Alembic 一式（`sqlalchemy.url` は `env.py` で env 注入＝ini に平文を書かない）+ `0001_initial` | `backend/alembic.ini`, `backend/migrations/env.py`, `backend/migrations/versions/0001_initial.py` | `upgrade head`/`downgrade base` が往復 |
| M1-T5 | `config.py` 拡張: `database_url`/`app_encryption_key`/`admin_emails`(_csv)/`allowed_domains`(_csv)/`disabled_emails`(_csv, users.py 直読みから移管)/`is_production`。`effective_app_encryption_key()`（`effective_jwt_secret` 手本）で**本番デフォルト/未設定なら RuntimeError**。**Fernet(key) を起動時に一度構築し不正フォーマット鍵も起動拒否**（critique-low 反映） | `backend/app/config.py` | 本番フラグ ON + 鍵未設定/不正で `get_settings` が RuntimeError |
| M1-T6 | `conftest.py` の `_env` に `DATABASE_URL`(in-memory SQLite)/`APP_ENCRYPTION_KEY`/`ALLOWED_DOMAINS=example.com`/`ADMIN_EMAILS` 注入。**`importlib.reload(main)` で engine が作り直されても DB が消えない構成**: `sqlite:///file:memdb?mode=memory&cache=shared&uri=true` + `StaticPool` で複数コネクション/reload を跨いで同一 DB 共有（または tmp ファイル SQLite を teardown で drop）。各テスト create_all/drop_all（critique-HIGH 反映） | `backend/tests/conftest.py` | 既存31テストが DB 導入後も全 green、テスト間で DB 状態残留なし |
| M1-T7 | `Dockerfile` に `migrations/`・`alembic.ini` の COPY 追加（現状 `COPY app` のみ）。**Cloud SQL 接続**: Cloud Run に `--add-cloudsql-instances=INSTANCE_CONNECTION_NAME` を付与し Unix socket をマウント、`DATABASE_URL`(=`postgresql+psycopg://…?host=/cloudsql/…`)・DB 資格情報は Secret Manager 注入。マイグレーション実行方式を**1つに確定**（推奨: Cloud Run は**別 Job で `alembic upgrade`**、サービス起動は uvicorn のみ。ローカル/Compose は entrypoint で upgrade）。`/healthz` は DB 非依存維持（critique-medium 反映） | `backend/Dockerfile`, Cloud Run デプロイ設定 | `docker build` 成功、migrations/alembic.ini がイメージに含まれる、ローカルは SQLite で検証完結 |

### M2: 認証 + ユーザー永続化（UserStore DB 化 / ドメイン許可 / JIT admin / **refresh の剥奪反映**）
**Goal**: in-memory `UserStore` を DB 永続化。`is_entitled` を `ALLOWED_DOMAINS ∧ not DISABLED_EMAILS` へ。初回/毎回ログインで `ADMIN_EMAILS` 該当に `is_admin` 付与。`/auth/google` `/auth/refresh` `/me` `_require_entitled` を DB 照会ベースに（剥奪即時反映）。外部 I/O 契約は不変（クライアント互換）。
**依存**: M1
**検証**: `pytest`（in-memory SQLite + AUTH_TEST_JWKS + mint_id_token + OPENAI_MOCK）。

| Task | 内容 | 主なファイル | 完了条件 |
|---|---|---|---|
| M2-T1 | `UserStore` を DB(session 注入)へ。`upsert_from_google` = google_sub 照合 upsert + `last_login_at` 更新 + ADMIN_EMAILS 該当付与。**内部 sub 識別子を単一化**: JWT の `sub`・rate キー(`ratelimit.py`)・admin/entitlement の DB 照会キーを**一貫**させる。推奨=**JWT sub は従来形式 `u_xxx` を維持**し DB に `sub`(unique) 列を持たせ `google_sub` と併存。`require_admin`/`_require_entitled`/`get_by_sub` は `claims['sub']→users.sub` で照会（critique-HIGH 反映） | `backend/app/users.py`, `backend/app/models_db.py` | 同一 google_sub 再ログインで重複行なし・last_login 更新、ADMIN_EMAILS 初回で is_admin=True、**既存形式 sub が JWT/rate/admin 照会の全経路で一貫** |
| M2-T2 | `is_entitled` = 「email ドメインが `ALLOWED_DOMAINS` に含まれ かつ `DISABLED_EMAILS` に無い」。空 email=False。DISABLED_EMAILS は config 経由に一本化。`get_by_sub`/`list_users`/`set_admin`/`count_admins` 追加（M3 が利用）。**`is_admin` と `is_entitled` は独立評価**（admin は /admin/* 可だが /ocr は entitlement 必要）を明文化（critique-HIGH/missing 反映） | `backend/app/users.py` | ALLOWED_DOMAINS=example.com で alice@example.com=True / blocked(DISABLED)=False / foo@other.com=False |
| M2-T3 | `main.py` のシングルトン生成（:56-63）と `/auth/google`(:130-147)/`/me`(:163-174)/`_require_entitled`(:177-179) を DB セッション依存へ。`/me`・`_require_entitled` は `claims['email']` 固定でなく **`claims['sub']→DB 再照会**で entitlements を評価（剥奪/付与の即時反映）。ADMIN_EMAILS は**ログイン毎に再評価して付与**（既存ユーザーへの後付けも反映）。`is_admin` は **JWT に焼かない**（security.py:126-141 不変） | `backend/app/main.py` | DISABLED_EMAILS に後から追加したユーザーが既存 access JWT のまま次の /ocr で 403 |
| **M2-T4** | **`/auth/refresh` の DB 連携（最重要セキュリティ）**: `_refresh.rotate()` 後に `sub→DB` で user を再ロードし、**`is_entitled` False なら 403 拒否**、entitlements を最新化して access を再発行。`RefreshStore` の email/name スナップショット依存をやめ、rotate は sub 中心に（email/name/entitlements は DB で都度引く）。これで「剥奪済みユーザーが refresh→新 access で稼働継続」を塞ぐ（critique-HIGH / missing 反映） | `backend/app/main.py`, `backend/app/security.py` | 剥奪済みユーザーの `/auth/refresh` が 403。entitled ユーザーは正常に refresh |
| M2-T5 | `test_api.py` を DB 前提に調整。admin テスト用 email も `ALLOWED_DOMAINS` 配下（例 `admin@example.com`）。新規: 再ログイン重複なし/ドメイン許可・除外・ドメイン外拒否/JIT admin/**剥奪の即時反映（access 経路 + refresh 経路の両方）**/ドメイン外拒否は `authed()` を使わず直接 `/auth/google→403` で検証（critique-HIGH 反映） | `backend/tests/test_api.py`, `backend/tests/conftest.py` | 新旧テスト全 green |

### M3: admin 認可 + DB キー暗号化（require_admin / /admin/* / Fernet / openai_proxy DB キー）
**Goal**: Fernet 暗号ラッパ・`AppConfigService`・`require_admin`(DB 再照会)・`GET /admin/users`・`POST /admin/users/{id}/admin`(安全則4)・`POST`/`GET /admin/config`。`openai_proxy` を DB キー優先→env fallback + 60s キャッシュへ。`/admin/config` は**平文を絶対返さない**。
**依存**: M1, M2
**検証**: `pytest`（in-memory SQLite + AUTH_TEST_JWKS + OPENAI_MOCK）。admin は mint_id_token の email を ADMIN_EMAILS に入れて JIT 付与で再現。

| Task | 内容 | 主なファイル | 完了条件 |
|---|---|---|---|
| M3-T1 | `crypto.py`: Fernet ラッパ（`APP_ENCRYPTION_KEY`）。encrypt/decrypt、**復号失敗は例外+ログ（平文をログに出さない）**。鍵ローテーション余地として `MultiFernet` を検討 | `backend/app/crypto.py` | encrypt→decrypt 一致、不正トークンで例外 |
| M3-T2 | `app_config.py`(`AppConfigService`): `get`/`set(encrypt=True)` upsert。**空文字保存は None 扱い（env fallback）** | `backend/app/app_config.py` | set→get で復号値返却、DB の value は暗号文 |
| M3-T3 | `errors.py` に admin 系（not_admin 403/user_not_found 404/last_admin 409）。`models.py` に `AdminUserModel`/`AdminUsersResponse`/`SetAdminRequest`/`ConfigSetRequest`/`ConfigKeysResponse`（**value を型に含めない=平文非返却を型で固定**） | `backend/app/errors.py`, `backend/app/models.py` | 共通エンベロープで返る、`ConfigKeysResponse` に value 無し |
| M3-T4 | `require_admin`(claims['sub']→DB→is_admin False は 403)。`GET /admin/users`、`POST /admin/users/{id}/admin` の安全則4: 自己降格禁止/対象不在404/同状態冪等/**最後の admin 保護(409、`COUNT(is_admin)<=1` は SELECT FOR UPDATE/行ロックでレース対策)**。`POST /admin/config`/`GET /admin/config`(存在のみ) | `backend/app/main.py` | 非admin が /admin/* で 403、4ガード動作、GET /admin/config が平文非返却 |
| M3-T5 | `openai_proxy._post_chat`(:150-162) の Authorization を **DB キー(`AI:OpenAiApiKey`)優先→env fallback** へ。**OpenAIClient はシングルトン×session は per-request のライフサイクル不一致を回避**: キーを直接渡さず「呼び出し時に `get_db` から短命 session を取得して AppConfig を引く薄いキープロバイダ」を注入し、**60s `(value, ts)` キャッシュは OpenAIClient 側で session 非保持**で持つ（critique-medium 反映） | `backend/app/openai_proxy.py`, `backend/app/main.py` | DB キー設定時はそれが Bearer に使われ、未設定で env fallback、OPENAI_MOCK は従来通り |
| M3-T6 | `test_api.py` に admin/config テスト。openai_proxy のキー選択は **httpx をモックして Authorization ヘッダをアサート**（OPENAI_MOCK ではキー未使用のため）（critique-untestable 反映） | `backend/tests/test_api.py` | 新テスト全 green、GET /admin/config に value 無しをアサート |

### M4: クライアント認証基盤（Shared）
**Goal**: Shared RCL に認証状態・backend 認証クライアント・**トークン保管(SecureStorage のみ・平文禁止)**・DTO・**single-flight refresh** を新設。MAUI/Web 双方が消費する抽象を確定。
**依存**: M2（契約が不変なら M3 と並行可、結線検証は M2/M3 後）
**検証**: Shared ユニットテスト（モック `HttpMessageHandler` で single-flight/camelCase/401 code 分岐）+ ローカル backend で `/auth/google→/me` 結線（mint_id_token の ID トークンを `SignInAsync` に渡す＝実 Google 不要）。

| Task | 内容 | 主なファイル | 完了条件 |
|---|---|---|---|
| M4-T1 | `ProxyContracts.cs`: backend `models.py` ミラーの C# record 群。**全 DTO に camelCase 徹底**（`JsonNamingPolicy.CamelCase` か `[JsonPropertyName]`、不徹底だと 400/422）。`AuthRefreshResponse` にも `tokenType` を含め対称化（critique-low） | `Capture2AI.Shared/Services/Proxy/ProxyContracts.cs` | DTO の JSON が backend の camelCase と一致 |
| M4-T2 | `ITokenStore.cs`（Get/Set/Clear）。**MAUI=`MauiTokenStore`(SecureStorage のみ、書込失敗は保存せず false=要再ログイン)**。既存 `MauiSecureSettingsStore` の平文 Preferences フォールバックは**流用しない**。**Web 用 `WebTokenStore` も同じ `ITokenStore` を実装**（抽象を分裂させない、Web 実装は M6）。AuthStateService は `ITokenStore` のみに依存（critique-medium 反映） | `Capture2AI.Shared/Abstractions/ITokenStore.cs`, `Capture2AI/Services/Platform/MauiTokenStore.cs` | SecureStorage に保存/取得/クリア、失敗時 false（平文に落とさない） |
| M4-T3 | `BackendAuthClient.cs`: `/auth/google`/`/auth/refresh`/`/me`。**エラーは HTTP ステータスでなく `code` で分岐**（`invalid_id_token`/`invalid_refresh_token`=再ログイン、`token_expired`=refresh）。`IClientConfig`(BackendBaseUrl) 抽象（MAUI=ビルド構成/Preferences、Web=appsettings） | `Capture2AI.Shared/Services/Auth/BackendAuthClient.cs`, `Capture2AI.Shared/Abstractions/IClientConfig.cs` | ローカル backend に mint_id_token で /auth/google 成功、token/entitlements 取得 |
| M4-T4 | `IAuthStateService`+`AuthStateService`(Shared 共通実装): IsSignedIn/CurrentUser/Entitlements/GetAccessTokenAsync/SignIn/SignOut/Refresh/StateChanged。**single-flight refresh を所有**（SemaphoreSlim/共有 Task。§9.3-4）。**ID トークン取得部のみ `IGoogleSignIn` で差し替え**（MAUI=OAuth/Web=OIDC）＝Web 専用 AuthStateService を別実装しない。起動時に保管トークンから `/me` 復元、`/me` 401 は再ログイン誘導（critique-medium 反映） | `Capture2AI.Shared/Services/Auth/IAuthStateService.cs`, `.../AuthStateService.cs`, `.../IGoogleSignIn.cs` | 同時複数 RefreshAsync で `/auth/refresh` が1回のみ、SignIn 後 Entitlements が /me と一致 |

### M5a: プロキシ化 + 実行ゲート（ID トークン注入で検証 / 実 Google 不要）
**Goal**: OpenAI 直叩きを廃し全 OCR/翻訳/分析を Bearer 付き backend 経由へ。CaptureWorkflow と MAUI UI の実行ゲートを `IsSignedIn && Entitlements` へ。**直叩きクラス自体の処遇を明示**。
**依存**: M3, M4
**検証**: MAUI 単体実走（Mac, デバッグ）+ ローカル backend(OPENAI_MOCK)。**SignInAsync に mint_id_token の ID トークンを直接渡して**サインイン→OCR/翻訳/分析が MOCK 応答（実 Google/実ブラウザ不要）。

| Task | 内容 | 主なファイル | 完了条件 |
|---|---|---|---|
| M5a-T1 | `IOcrBackend`(apiKey 引数なし)+`ProxyBackend`: `/ocr`/`/analyze`/`/translate`/`/models` を Bearer 付きで。**401 は `code` で分岐**: `token_expired`→AuthStateService.RefreshAsync()(refresh の排他は AuthStateService が所有、ProxyBackend は呼ぶだけ)→再試行1回、`invalid_refresh_token`→即サインアウト。`/models` は backend の許可4種をそのまま使い**クライアント側 IsLikelyVisionModel の二重フィルタを通さない**（§9.3-7） | `.../Proxy/IOcrBackend.cs`, `.../Proxy/ProxyBackend.cs` | OPENAI_MOCK で ExtractTextAsync が MOCK 応答、期限切れで refresh→再試行が**1回だけ**（N 並行 401 でも /auth/refresh は1回） |
| M5a-T2 | `CaptureWorkflowService` を `IOcrBackend` へ。**3経路全て**(RunAsync/OcrImageAsync/AnalyzeImageToClipboardAsync)のゲートを `apiKey 非空`→`IsSignedIn && Entitlements`(OCR/分析=OcrEnabled、翻訳=TranslateEnabled)へ。未認証は日本語サインイン誘導で早期 return。**`SettingsService` に `IAuthStateService` を注入しない**（レイヤ違反回避）。案1 では apiKey 経路は使わないので除去（critique-medium 反映） | `Capture2AI.Shared/Services/CaptureWorkflowService.cs` | 未サインインで3経路が早期 return し backend を叩かない、サインイン+entitled でのみ Proxy 呼び出し |
| M5a-T3 | **直叩きクラスの処遇を明示**: `OpenAIOcrService`/`TranslationService`(api.openai.com 直, `OpenAIOcrService.cs:11`/`TranslationService.cs:10`) を CaptureWorkflow 依存から除去。移行期に `OpenAIDirectBackend` として残すなら**未認証では到達不能**にし、最終的に削除（案1 で未認証経路として残してはならない）（critique-missing 反映） | `Capture2AI.Shared/Services/OpenAIOcrService.cs`, `.../TranslationService.cs` | 直叩きが認証ゲートを迂回する経路が存在しない（grep で未認証到達経路ゼロ） |
| M5a-T4 | `MauiProgram.cs`(:35-41) DI: 名前付き `AddHttpClient`(BaseUrl, dev/prod)、`ITokenStore→MauiTokenStore`、`IClientConfig`、`IAuthStateService→AuthStateService`、`BackendAuthClient`、`IOcrBackend→ProxyBackend`。**`IGoogleSignIn` の MAUI 実装注入（M5b で本実装、M5a はテスト用スタブ可）** | `Capture2AI/MauiProgram.cs` | MAUI 起動時 DI 解決例外なし、CaptureWorkflow が IOcrBackend/IAuthStateService 解決 |
| M5a-T5 | `Home.razor`(hasApiKey:83,99)/`Editor.razor`(AI 系:46-51, ゲート皆無:53,902) を `IsSignedIn && Entitlements` バインドへ。サインイン/サインアウト導線、StateChanged 購読で再描画 | `Capture2AI/Components/Pages/Home.razor`, `.../Editor.razor` | 未サインインで AI ボタン disabled+誘導、サインイン後有効化 |
| **M5a-完了条件(重要)** | **Web プロジェクトも最低限ビルド可能**にする（Shared の CaptureWorkflow 依存変更が Web に即波及するため。M6-T1/T2 のダミー DI を前倒しするか、本 M で Web ビルドを通す）（critique-HIGH/ordering 反映） | — | `dotnet build`(Web 含む) が通る |

### M5b: 実 MAUI OAuth（openResearch 解決後 / 実 Google・実ブラウザ必須）
**Goal**: MAUI デスクトップの Google OAuth 本実装。
**依存**: M5a, openResearch[高] MAUI OAuth
**検証**: MAUI(Mac/Win) 実走（実 Google・実ブラウザ）。**配布版(MaccatalystRelease AOT)の SecureStorage 実機回帰はリスク項目**（マイルストーン完了判定に含めない、[[maccatalyst-release-aot-callback]] 関連）。

| Task | 内容 | 主なファイル | 完了条件 |
|---|---|---|---|
| M5b-T1 | `IGoogleSignIn` の MAUI 実装(`MauiOAuthService`): `WebAuthenticator`+カスタムURIスキーム or ループバック `HttpListener` で Google ID トークン取得→`AuthStateService.SignInAsync`。`Info.plist` の `CFBundleURLTypes`、Windows のスキーム登録/ループバック | `Capture2AI/Services/Platform/MauiOAuthService.cs`, `Platforms/MacCatalyst/Info.plist`, `Platforms/Windows/App.xaml.cs`, `csproj` | MAUI(Mac/Win) でサインイン→ブラウザ→コールバックで ID トークン取得、IsSignedIn=true |

### M6: Web（Shared DI / 認証ゲート / OCR ページ / admin 管理画面）
**Goal**: 素テンプレ Web に Shared サービス+Web アダプタを DI、認証ゲート+OCR/翻訳ページ+admin 管理画面。InteractiveServer=**CORS 不要**。Server の **Scoped** でユーザー間状態漏れを防ぐ。
**依存**: M3, M4, M5a
**検証**: Web(dotnet run)+ ローカル backend(OPENAI_MOCK, AUTH_TEST_JWKS)。サインイン→OCR(アップロード)→admin でキー設定/ユーザー管理。**配布 publish の scoped CSS 回帰確認**（§9.3-3）。

| Task | 内容 | 主なファイル | 完了条件 |
|---|---|---|---|
| M6-T1 | Web アダプタ: `WebSecureSettingsStore`(EmbeddedApiKey=null)/`WebAppDataPaths`/`WebTextClipboard`(JS clipboard)/`NoOpImageThumbnailer`/`WebTokenStore`(ITokenStore)。**§9.3-1 最重要**: `IImageThumbnailer` だけでなく **`CaptureWorkflowService` が解決する全依存**（`IScreenCaptureService`/`IClipboardMonitor`/`IImageClipboardService`)も `UnsupportedException` ダミーで**全登録**（漏れると起動即 DI 例外）。または Editor を CaptureWorkflow から切り離し `IOcrBackend` 直注入を検討（critique-HIGH 反映） | `Capture2AI.Web/Services/*.cs` | CaptureWorkflowService/HistoryService が Web で**完全に** DI 解決 |
| M6-T2 | `Program.cs` DI: 全アダプタ+Shared サービスを **`AddScoped`**（Singleton 流用はトークン/状態漏れの重大リスク）。`AddHttpClient`(appsettings `Backend:BaseUrl`)、`AddCascadingAuthenticationState`/`AddAuthorization`(admin policy)。`_Imports.razor` に `@using Capture2AI.Services`/`.Shared.Abstractions`/`...Authorization`（§9.3-2） | `Capture2AI.Web/Program.cs`, `appsettings.json`, `Components/_Imports.razor` | Web 起動 DI 解決例外なし、Backend:BaseUrl で到達 |
| M6-T3 | Web ログイン導線+`IGoogleSignIn` の Web 実装（Cookie/OIDC or backend JWT 連携=openResearch で確定）→`/auth/google`→トークンをサーバ側保護ストア。`Routes.razor` を AuthorizeRouteView 化、`NavMenu` の Counter/Weather 撤去、admin リンクは AuthorizeView(cosmetic, enforcement は backend require_admin)。Counter/Weather 削除 | `Capture2AI.Web/Components/Pages/Login.razor`, `.../Routes.razor`, `.../Layout/NavMenu.razor` | 未認証で機能ページ→Login、admin リンクは admin のみ |
| M6-T4 | `Home.razor`(Web) を OCR/翻訳ページへ（Shared 経由）。入力は**画像アップロード/貼付→OcrImageAsync/AnalyzeImageToClipboardAsync 限定**（Web は画面範囲キャプチャ不可）。ゲートを認証バインド。Editor を RCL 移植する場合は **single-file scoped CSS 欠落（§9.3-3）に注意し実 publish で回帰確認** | `Capture2AI.Web/Components/Pages/Home.razor` | サインイン後アップロード→OCR/分析が backend(MOCK)で動く |
| M6-T5 | `Admin.razor`: OpenAI キー設定（**保存後入力欄クリア・平文を UI に戻さず設定済みバッジのみ**）→`/admin/config`。ユーザー一覧/付与剥奪→`/admin/users`。admin ゲートは cosmetic、**enforcement は backend require_admin** | `Capture2AI.Web/Components/Pages/Admin.razor` | admin でキー暗号保存・入力欄クリア、付与/剥奪が安全則に従う、非admin はアクセス不可 |

---

## 3. 横断リスク（着手中ずっと意識）

- **既存31テスト総崩れ**（M1-T6）: DB 系 env 未注入で本番バリデーション起動失敗。in-memory SQLite の共有方式を正しく。
- **refresh の剥奪バイパス**（M2-T4, 最大の穴）: access ゲートだけ DB 化しても refresh が古い entitlement で再発行すると剥奪が無効化。
- **内部 sub の不一致**（M2-T1）: JWT sub / rate キー / admin 照会キーの一貫性。
- **single-flight 欠落**（M4-T4/M5a-T1, §9.3-4）: 同時 401 で refresh 多重発火→全セッション強制サインアウト。
- **M5a→M6 の Web ビルド破壊**: Shared 変更が Web に即波及。M5a 完了条件に Web ビルド可を含める。
- **Web の DI ライフタイム**（M6-T2）: Singleton 流用はユーザー間状態漏れ。必ず Scoped。
- **IImageThumbnailer + キャプチャ3IF の Web No-op 漏れ**（M6-T1, §9.3-1）: 起動即 DI 例外。
- **Fernet 鍵ローテーション未設計**: 鍵変更で既存暗号値が全復号不能。`MultiFernet` 余地。
- **/models 二重フィルタ**（§9.3-7）: Proxy では backend models をそのまま。
- **Mac 配布版 SecureStorage**: AOT/ad-hoc 署名で保存失敗→平文禁止のため毎回再ログイン。実機回帰。
- **RateLimiter in-memory**: 複数インスタンスで rate limit が実質 N 倍（max-instances=1 前提 or Redis 化）。

---

## 4. 検証戦略（Mac 単独・実外部サービス不要）

- backend: `uv venv --python 3.11`（コミット済 `.venv` は Linux 由来で壊れ→再生成）+ `pytest`（in-memory SQLite + `AUTH_TEST_JWKS` + `OPENAI_MOCK`）。admin は `mint_id_token` の email を `ADMIN_EMAILS` に入れて JIT 付与で再現。
- クライアント結線: ローカル backend 実走 + `mint_id_token` の ID トークンを `SignInAsync` に注入（M4/M5a は実 Google 不要）。
- 実 Google/実ブラウザが要るのは **M5b のみ**。M6 は Web OIDC で独自に認証取得でき M5b に依存しない。
- 配布面: single-file publish の scoped CSS 回帰（§9.3-3）と Mac 配布版 SecureStorage は**実機/実 publish 検証**（自動化不可、リスク項目）。

---

## 5. 関連
- [ADR-0003](../adr/ADR-0003-auth-gating-admin-db-key.md)（決定の正本）/ [ADR-0001](../adr/ADR-0001-auth-backend.md)（I/O 契約）
- `docs/IMPLEMENTATION_PLAN.md` §9（依存と落とし穴）
- 手本: `study-language-shirokumapower`（設計のみ流用・コード直移植不可）
