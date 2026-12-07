# ADR-0003: 認証ゲーティング実装 + 管理者ロール + DB によるキー管理（段階5 実装決定）

- ステータス: **Accepted（kim 決定 2026-06-22）**
- 日付: 2026-06-22
- 起案・記録: Claude（discuss セッション）/ 承認: kim
- 関連: [ADR-0001](ADR-0001-auth-backend.md)（認証/プロキシの I/O 契約）、[ADR-0002](ADR-0002-web-and-desktop.md)、`docs/IMPLEMENTATION_PLAN.md` §9（段階5）
- 手本（ユーザー指定の参照実装）: `study-language-shirokumapower`（兄弟プロジェクト）

> 本 ADR は ADR-0001 を**実装レベルで拡張**する。ADR-0001 が定めた「Google 認証＋backend プロキシ＋API キーはサーバ保持」を前提に、
> **(a) クライアント認証ゲートの実装、(b) 管理者ロール、(c) 管理画面からの DB キー管理、(d) 利用許可（ドメイン許可リスト）** を新たに決定する。

---

## 1. コンテキスト

### 1.1 監査で確定した現状（問題）
2026-06-22 の現状監査（7エージェント全会一致）で、**未認証（backend の JWT 非保持）でも OCR/翻訳が使えてしまう**ことを確認した。

- クライアント（MAUI / Shared / Web）に backend 認証フローが**一切未実装**（Google ログイン・`/auth/google` 呼び出し・JWT 取得/保存・`AuthStateService` 等が grep 0 ヒット）。
- OCR/翻訳/分析は backend を経由せず **OpenAI を直接叩く**（`OpenAIOcrService.cs:11` / `TranslationService.cs:10`）。`Authorization: Bearer` は OpenAI キー。
- 実行可否の唯一のゲートは「OpenAI キーが空でないか」だけ（`CaptureWorkflowService.cs:27-29`）。認証状態を見ていない。
- さらに**埋め込み共有キー（EmbeddedSecrets）にフォールバック**するため（`SettingsService.cs:80-81`）、何も設定せず一度もログインせずに全機能が動く。
- backend の `/ocr` `/analyze` `/translate` は JWT 必須で保護済みだが、**クライアントが呼んでいないためデッドコード**。

→ ADR-0001 / IMPLEMENTATION_PLAN §9 が「段階5 はクライアント側未実装」と記したとおりの状態。本 ADR で実装方針を確定する。

### 1.2 新たな要件（kim）
ADR-0001 の「サーバ環境変数で共通キー1本」に加え、kim から以下が追加された:
- **管理者がアプリ上で OpenAI キーを設定できる**ようにする（デプロイ時の環境変数設定だけに依存しない）。
- 管理者画面は **Web 版**に置き、**Web 版で admin フラグが立つユーザーを管理者として認定**する。
- 認証ゲートは **MAUI と Web の両方**に適用する。
- 利用は **特定ドメインの Google アカウント**に絞る。
- 認証/管理者/DB キー保管のロジックは **`study-language-shirokumapower` を手本**にする。

---

## 2. 決定事項サマリ

| # | 論点 | 決定 |
|---|---|---|
| 1 | 修正方針 | **案1 完全 backend 経由**。OpenAI 直叩きを廃止し、全て JWT 付きで backend 経由 |
| 2 | キー管理 | **案B 管理画面でキー設定**。保管先は **DB** |
| 3 | DB | **Cloud SQL (PostgreSQL)** + SQLAlchemy + Alembic |
| 4 | 管理画面の場所 | **Web 版（Blazor Web）のみ**に追加。MAUI には admin 画面を持たせない |
| 5 | スコープ | **MAUI と Web の両方**（認証ゲートを両方に適用） |
| 6 | admin ロール | `users.is_admin` 単一 bool。**自動付与しない** |
| 7 | 最初の admin | **`ADMIN_EMAILS` 環境変数**（初回ログイン時に該当メールなら `is_admin=True`） |
| 8 | admin 判定 | **`is_admin` を JWT に焼かず、認可のたびに DB 再照会**（`require_admin` 依存。剥奪を即時反映） |
| 9 | admin 付与/剥奪 | 手本の安全則を移植（自己降格禁止・最後の admin 保護・対象不在） |
| 10 | 利用許可 | **ドメイン許可リスト（`ALLOWED_DOMAINS`）∧ 個別 denylist（`DISABLED_EMAILS`）** の両方 |
| 11 | DB キー暗号化 | **Fernet（認証付き）**。鍵は `APP_ENCRYPTION_KEY` 環境変数。本番でデフォルト鍵なら起動拒否 |
| 12 | クライアントのトークン保管 | **SecureStorage のみ・平文フォールバック禁止**（失敗時は再ログイン要求） |
| 13 | 埋め込みキー（EmbeddedSecrets） | **未認証時のみ無効化** |

---

## 3. アーキテクチャ詳細

### 3.1 認証フロー（Google → JIT プロビジョニング → JWT）
- 既存 `backend/app/main.py:130-147` の `/auth/google`（Google ID トークン検証 → upsert → 自前 JWT 発行）は、手本の JIT プロビジョニング設計（GoogleId 照合 → 無ければ作成 / 有れば更新）を**既に満たしている**。
- 差分は**永続層**: `backend/app/users.py` の in-memory `UserStore` を **DB 永続化**へ置換する。
- クライアント（MAUI / Web）には新規に: Google ログイン開始 → ID トークン取得 → `/auth/google` 呼び出し → JWT 受領・保管 → 以後 `Authorization: Bearer <access JWT>` を付与、を実装する。

### 3.2 DB（Cloud SQL PostgreSQL）
- 新規 `backend/app/db.py`（engine/session）、`backend/app/models_db.py`、Alembic マイグレーション。
- テーブル:
  - **`users`**: `id`(内部ID) / `google_sub`(unique, 外部ID) / `email` / `name` / `is_admin`(Bool, `server_default=false`) / `created_at` / `last_login_at`
  - **`app_config`**: `id` / `key`(unique) / `value`(Text) / `is_encrypted`(Bool) ← 手本の `AppConfigs` パターン
- 注意: Cloud SQL は常時起動で、Cloud Run の scale-to-zero コスト利点は一部失われる（運用上、最小構成で許容と判断）。

### 3.3 admin ロールと判定
- `users.is_admin` 単一 bool（手本 `AppUser.IsAdmin` 踏襲）。ロール表は作らない。`upsert_from_google` で **`is_admin` を自動付与しない**。
- **最初の admin**: 環境変数 `ADMIN_EMAILS`(CSV) を初回作成時に評価し、該当メールなら `is_admin=True`。`DISABLED_EMAILS` と同じ CSV パターンを流用。手動 SQL 不要・再現可能。
- **判定（最重要レッスン）**: `is_admin` を **JWT に焼かない**。FastAPI に `require_admin(claims=Depends(require_access))` 依存を新設し、`claims['sub']` から DB ユーザーをロードして `is_admin` を**毎回 DB 照会**、False なら 403。これにより admin 剥奪が即時反映される（手本 `AdminAuthorizationHandler.cs:31-38` の意図を Python の `Depends` で等価実現）。
- **付与/剥奪**: `POST /admin/users/{user_id}/admin`（`require_admin`）。手本 `UserManagementService.cs:25-60` の安全則を移植 — (a) 自己降格拒否 / (b) 対象不在=404 / (c) 同一状態なら冪等 / (d) **最後の admin 保護**（`is_admin=false` かつ `COUNT(is_admin=true) <= 1` なら 409）。一覧は `GET /admin/users`。

### 3.4 DB キー保管（案B）
- 新規 `backend/app/app_config.py`（`AppConfigService.get(key)` / `set(key, value, encrypt=True)` = upsert、`is_encrypted` の時だけ復号）。
- 新規 `backend/app/crypto.py`: **Fernet**（認証付き＝改ざん検知あり）。手本の AES-256-CBC（HMAC なし）からの**格上げ**。鍵は `APP_ENCRYPTION_KEY`（`config.py` に追加、`effective_jwt_secret` 同様に**本番起動時必須バリデーション**。デフォルト/未設定なら起動拒否＝手本 `Program.cs:97-107` 踏襲）。鍵ローテーションは将来 `MultiFernet`（旧鍵併用復号）で対応する余地を残す。
- **管理エンドポイント**: `POST /admin/config`（`require_admin`、body `{key, value}`）で `encrypt=True` 保存。`GET /admin/config` は**キーの存在のみ返し平文は絶対返さない**。
- **消費側**: `backend/app/openai_proxy.py` が現在 `settings.openai_api_key`（env）を読む箇所を、**`AppConfigService.get('AI:OpenAiApiKey')` 優先 → 未設定なら env フォールバック**へ変更。これで「案1 完全 backend 経由」を保ったまま DB キーへ移行。
- **取得タイミング**: リクエスト毎に取得 ＋ 短期プロセスキャッシュ（例 60 秒）で鍵ローテーションを反映（手本の常時プロセスキャッシュより即時性を優先）。

### 3.5 管理画面（Web 版のみ）
- Blazor Web に admin 専用ページを追加（`[Authorize]` 相当 + admin ゲート）。手本 `Admin.razor` の UX をそのまま採用:
  - 保存後に**入力欄を即クリア**、平文を二度と UI に戻さず**「設定済みバッジ」のみ**表示。
  - 任意で**接続確認**（保存済みキーで実 API を叩き成否判定）。
- Web は InteractiveServer なので backend 呼び出しはサーバ間 → **CORS 不要**（既知）。
- **MAUI には admin 画面を持たせない**（Web 版で admin 認定する方針に合致）。表示制御として MAUI/Web 共有の `IUserSession`（仮）に `IsAdmin` を持たせ、ナビの出し分けは cosmetic、権威ある enforcement は必ず backend の `require_admin`。

### 3.6 利用許可（entitlements）
- 手本に entitlements の概念は無い（admin 単一フラグのみ）ため、ここは**独自設計**。
- `backend/app/users.py` の denylist（`DISABLED_EMAILS`）+ `main.py:177-179` `_require_entitled` を、**ドメイン許可リスト ∧ 個別 denylist** へ変更:
  - `ALLOWED_DOMAINS`(CSV) を `_csv_set` で読み、`is_entitled(email)` を「email のドメインが許可リストに含まれる **かつ** `DISABLED_EMAILS` に含まれない」に置換。
- `/me` と `/ocr` `/analyze` `/translate` のゲートはそのまま `is_entitled` を使う。

### 3.7 クライアント認証ゲート（直叩き廃止）
- `CaptureWorkflowService.cs:27-29,110-112,163-165` の実行前チェックを「APIキー有無」→「**認証済み（有効 JWT 保持）＋ entitlements**」へ置換。
- `OpenAIOcrService` / `TranslationService` の **OpenAI 直叩き経路を廃止**し、backend `/ocr` `/analyze` `/translate` を `Bearer <JWT>` で呼ぶ実装へ（ADR-0001 §7 の I/O 契約、`IOcrBackend`/`ProxyBackend` は IMPLEMENTATION_PLAN §9.2 の段階4b 設計に沿う）。
- `Home.razor:83,99` / `Editor.razor:53,902` のボタン制御を `IsAuthenticated`/`entitlements` バインドへ。未認証時はログイン誘導。
- **埋め込みキー（EmbeddedSecrets）**: 未認証時のみ無効化（`SettingsService.GetApiKeyAsync` のフォールバックを認証状態で条件化）。

### 3.8 クライアントのトークン保管
- JWT / リフレッシュトークンは **SecureStorage（DPAPI / Keychain）のみ**。失敗時は**平文 Preferences にフォールバックせず再ログインを要求**（トークン漏洩リスク回避）。

### 3.9 MAUI デスクトップの OAuth（要リサーチ）
- 手本は Web（Cookie）のみで、MAUI デスクトップの Google OAuth は手本に無い。
- 推奨: **`WebAuthenticator`（システムブラウザ）+ カスタム URI スキーム or ループバック**コールバック → Google ID トークン取得 → `/auth/google`。
- 正確なデスクトップ OAuth フロー（Google OAuth クライアント種別・リダイレクト URI・Win/Mac 差異）は**プラン時にリサーチ**する。ローカル検証は `mint_id_token` + `AUTH_TEST_JWKS` で実 Google 不要（IMPLEMENTATION_PLAN §9.1）。

### 3.10 backend BaseUrl の切替
- Web は `appsettings.json`（dev/prod）。MAUI はビルド構成/設定で dev/prod（Cloud Run URL）を切替。

---

## 4. 手本（study-language-shirokumapower）からの移植マッピング

| 移植対象 | 手本（参照 file:line） | capture-2ai での実装 |
|---|---|---|
| JIT プロビジョニング | `WebUserSession.cs:39-77` | `/auth/google` 内の `upsert_from_google`（DB 化） |
| admin ロール | `AppUser.cs:12`, `Migrations/...InitialCreate.cs:60` | `users.is_admin`（Alembic） |
| admin 判定（DB 再照会） | `AdminAuthorizationHandler.cs:19-39` | `Depends(require_admin)`（毎回 DB 照会） |
| admin 付与/剥奪の安全則 | `UserManagementService.cs:25-60` | `POST /admin/users/{id}/admin` の 4 ガード |
| DB キー暗号化保管 | `AppConfigService.cs:26-71`, `EncryptionService.cs:10-66`, `AppConfig.cs:3-9` | `app_config` テーブル + `AppConfigService` + Fernet |
| 管理 UI の UX | `Admin.razor:799-801,1149-1202` | Web 版 admin ページ |
| 本番デフォルト鍵起動拒否 | `Program.cs:97-107` | `config.py` の `APP_ENCRYPTION_KEY` バリデーション |

---

## 5. スタック差異・そのまま移植できない点

- **認証スキームが根本的に異なる**: 手本は ASP.NET Cookie 認証（サーバー側セッション、ID トークン破棄、自前 JWT なし、リフレッシュ概念なし）。本プロジェクトは FastAPI が自前 JWT を発行する stateless 構成。Cookie 前提の `WebUserSession`/`AuthorizeRouteView`/`AdminAuthorizationHandler`/`Challenge`/`SignOut` は**コード直移植不可・設計のみ流用**。
- `IAuthorizationHandler`（ASP.NET Authorization パイプライン）は FastAPI に対応物なし → `Depends(require_admin)` へ。
- captive dependency 回避の `actingAdminUserId` 引数渡しは .NET DI 固有 → FastAPI ではリクエストスコープの `Depends` から現在ユーザーを取れるため**不要**。
- 暗号化方式: 手本は AES-CBC（HMAC なし・改ざん検知なし・復号失敗時に静かに空文字）→ **Fernet/AES-GCM に格上げ**し復号失敗は例外/ログ化。
- キーの粒度: 手本は全ユーザー共用の「全体共通キー」（`AI:OpenAiApiKey`）。本プロジェクトも共通キー方式で一致。将来 per-user キーが必要なら `user:{id}:openai` の名前空間 or 別テーブル。
- **DB が現状存在しない**: backend に DB 依存なし（`UserStore` は in-memory、admin/app_config/users テーブル未実装）。手本の EF Core Migrations は Alembic に読み替えて新規構築。
- entitlements の手本が無い → ドメイン許可リストは独自設計。
- 手本は監査ログ・セッション横断の即時無効化をスコープ外と明記。本プロジェクトの剥奪即時反映は「JWT に is_admin を載せず DB 再照会」で担保する（§3.3）。

---

## 6. 残課題（プラン/実装時に詰める）

- 暗号鍵ローテーション運用（`MultiFernet` 併用復号を入れるか、復号失敗時の挙動）。
- MAUI デスクトップ OAuth の具体フロー（クライアント種別・リダイレクト URI・Win/Mac 差異）。§3.9。
- `app_config` のキー名規約（`AI:OpenAiApiKey` のようなコロン名前空間を将来の TTS/Gemini 等も含め踏襲するか）。
- IMPLEMENTATION_PLAN §9.3 の既存落とし穴の継続管理（`IImageThumbnailer` の Web No-op、scoped CSS の single-file 配布回帰、single-flight refresh、`/models` 二重フィルタ）。
- backend `UserStore` の DB 化に伴う既存テスト（`AUTH_TEST_JWKS` / mock 経路）の更新。

---

## 7. 主に影響を受けるファイル

**backend（新規/変更）**: `app/db.py`(新)・`app/models_db.py`(新)・`app/app_config.py`(新)・`app/crypto.py`(新)・`alembic/`(新)・`app/users.py`(DB 化・許可ロジック)・`app/main.py`(`/admin/*`・`require_admin`・`is_entitled`)・`app/openai_proxy.py`(DB キー優先)・`app/config.py`(`ALLOWED_DOMAINS`/`ADMIN_EMAILS`/`APP_ENCRYPTION_KEY`)

**クライアント（新規/変更）**: `Shared` に `AuthStateService`/`BackendAuthClient`/`IOcrBackend`/`ProxyBackend`(新)・`CaptureWorkflowService`(認証ゲート)・`SettingsService`(埋め込みキー条件化・トークン保管)・`OpenAIOcrService`/`TranslationService`(直叩き廃止)・`Home.razor`/`Editor.razor`(ゲート UI)・Web に admin ページ(新)

---

## 8. 関連
- [ADR-0001](ADR-0001-auth-backend.md)（本 ADR の前提）
- [ADR-0002](ADR-0002-web-and-desktop.md)
- `docs/IMPLEMENTATION_PLAN.md` §9（段階4b/5/6 の依存と落とし穴）
- 手本: `study-language-shirokumapower`（`Documents/07_Admin_User_Management.md` ほか）
