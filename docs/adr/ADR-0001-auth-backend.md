# ADR-0001: Google 認証 + 軽量バックエンド経由の OCR/翻訳プロキシ（決定 1-B）

- ステータス: **Accepted（at1 レビュー確定 2026-06-19）**
- 日付: 2026-06-19（起案）/ 2026-06-19（確定）
- 起案: pm1 / レビュー・確定: at1
- 承認: kim（決定1 = 1-B / §6 未決事項は「おまかせ＝推奨採用」で確定）
- 関連: 実装計画 `docs/IMPLEMENTATION_PLAN.md` Phase 4（項目4）
- 後続成果物: クライアント差し替え実装（pg1）/ バックエンド実構築（gc1）/ 認証ゲート UI（pg1）

> 本 ADR は**設計判断と I/O 契約の固定**を扱う。GCP / Cloud Run / Docker の**実構築は gc1 の領域**であり、
> 本 ADR 確定後に su1 経由で gc1 起動を要請する（pm1/at1 から gc1 は直接起動しない）。
> §7（API I/O 契約）と §8（セキュリティ要件）は **gc1・pg1 が実装に着手できる確定仕様**である。

---

## 1. コンテキスト

現状の capture-2ai は、クライアント（MAUI Blazor Hybrid）が **OpenAI API を直叩き**する
（`OpenAIOcrService` / `TranslationService`）。`Authorization` ヘッダに OpenAI API キーを直接付与しており、
その API キーはユーザ入力かビルド時埋め込み（XOR 難読化）でクライアント側に存在する。
XOR 難読化は暗号化ではなく、配布バイナリから容易に復元できる（SKILL.md §5 既知の落とし穴）。

kim の要件（項目4）:
- アプリ初回利用時に **Google アカウント登録を必須**化する。
- **未登録ユーザは OCR 機能・翻訳機能を利用できない**。
- 決定 1-B: **専用の軽量バックエンドを新設**。Google 認証＋OCR/翻訳プロキシを提供し、
  **API キーはサーバ保持**。クライアントはプロキシ経由で OCR/翻訳を呼ぶ。

## 2. 決定

### 2.1 全体構成
```
[MAUI クライアント] --(Google OAuth/OIDC)--> [Google Identity]
        |                                          |
        |  (1) サインイン → ID トークン取得          |
        |  (2) ID トークンを backend へ提示          |
        v                                          v
[軽量バックエンド (Cloud Run, コンテナ)] -- 検証 --> 短命JWT(access)+refresh 発行
        |  (3) 以後、クライアントは backend の access JWT で
        |      /ocr /translate を呼ぶ（OpenAI キーは backend 保持）
        v
   [OpenAI API]  (キーは Secret Manager でサーバ保持)
```

### 2.2 認証フロー（OIDC）
- クライアントは **Google OAuth 2.0 / OpenID Connect** でサインインし ID トークン（Google 発行 JWT）を得る
  （MAUI は `WebAuthenticator` を利用。`POST /auth/google` のボディで backend へ渡す）。
- backend は Google の公開鍵（JWKS）で ID トークンの署名・`aud`・`iss`・`exp` を検証 → ユーザを登録/特定 →
  **backend 独自の短命アクセス JWT（自己完結, 既定 TTL 15 分）＋リフレッシュトークン（TTL 30 日, 失効可能）** を発行。
- クライアントはアクセス JWT を SecureStorage に保持し、`/ocr` `/translate` `/me` `/models` 呼び出しの
  `Authorization: Bearer <accessJwt>` に付与。`401` を受けたら `POST /auth/refresh` で再発行、
  リフレッシュも無効なら再サインインへ誘導する。

### 2.3 クライアント側の差し替え（capture-2ai）
- `IOcrBackend` 抽象を新設し、実装を **`OpenAIDirectBackend`（現行・移行期の保険）** と
  **`ProxyBackend`（本命）** で差し替え可能にする。**選択は feature flag（既定 = Proxy）** で行い、
  `OpenAIDirectBackend` は**ビルドには残すが UI からは露出しない**（§6-3 で確定）。
- `OpenAIOcrService` / `TranslationService` は `IOcrBackend` に依存させ、HTTP 送信先と
  認証ヘッダを切り替える。**画像→OCR→翻訳の上位フロー（`CaptureWorkflowService`）は不変**。
- 認証ゲート: 起動時 `GET /me` で利用可否を確認。未登録/不可なら OCR・翻訳ボタンを無効化し
  登録導線を表示。`SettingsService` に登録状態とトークン（access/refresh）を SecureStorage で保持。

### 2.4 サーバ実装（gc1 領域 — 設計指針のみ。I/O 契約は §7 で固定）
- Cloud Run 上のステートレスコンテナ（言語/FW は gc1 裁量。最小依存推奨）。**§6-4 で確定。**
- OpenAI キーは **Secret Manager**（環境変数直書き禁止）。
- Google OAuth 同意画面・OAuth クライアント ID 発行は GCP コンソール作業（gc1）。
- 監査ログ・最小権限の SA・CORS/オリジン制限（§8）。

## 3. 検討した代替案
- **1-A: クライアントに API キーを持たせ続ける（現状維持）** → 未登録ゲート・キー秘匿の要件を満たせず却下。
- **クライアント直 OAuth + OpenAI 直叩き（バックエンドなし）** → API キーがクライアントに残り 1-B の主目的（キーのサーバ保持）に反する。却下。
- 決定 1-B を採用。

## 4. 影響・リスク
- **プライバシー**: OCR 画像がバックエンド（→ OpenAI）を経由する。**サーバ無保存**（§6-2 で確定）。同意文言は kim 確認（§9）。
- **可用性/コスト**: バックエンド障害で OCR/翻訳が全停止。Cloud Run のスケール/コスト監視が必要（gc1）。ローカル機能（キャプチャ/編集/コピー）は影響を受けない（§6-5）。
- **移行**: 既存ユーザの OpenAI キー設定 UI は隠す（§6-3）。`OpenAIDirectBackend` は feature flag 保険として残置。
- **外部依存**: Google OAuth ポリシー・同意画面審査要件はバックエンド確定前に再確認（§5）。

## 5. 外部ポリシー URL（生存確認済み 2026-06-19, HTTP 200）
- Cloud Run docs: https://cloud.google.com/run/docs
- Google OAuth 2.0: https://developers.google.com/identity/protocols/oauth2
- Google OpenID Connect: https://developers.google.com/identity/openid-connect/openid-connect
- Google tokeninfo / ID トークン検証: https://developers.google.com/identity/openid-connect/openid-connect#validatinganidtoken
- .NET MAUI WebAuthenticator: https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/communication/authentication

> gc1 は実構築着手時に OAuth 同意画面の審査要件・スコープ最小化（`openid email profile` のみ）・Cloud Run の
> 制約/料金を再確認すること（adr-external-policy-recheck の作法）。

---

## 6. 未決事項の確定（kim「おまかせ＝推奨採用」により確定）

| # | 論点 | **確定** | 根拠 |
|---|---|---|---|
| 1 | セッショントークン方式 | **短命アクセス JWT（自己完結, HS256/RS256, TTL 15 分）＋リフレッシュトークン（TTL 30 日, サーバ側で失効可能）** | ステートレスな Cloud Run と相性が良い。アクセス JWT は自己完結で `/ocr` 毎の DB 参照不要。失効はリフレッシュ側で担保（§8-3） |
| 2 | OCR 画像のサーバ保存ポリシー | **無保存（プロキシのみ）。画像バイト列・base64 を永続ストレージ／ログに一切残さない。リクエストスコープのメモリでのみ保持し、応答後に破棄** | プライバシー最優先。PII を含む画面キャプチャをサーバに残さない（§8-4） |
| 3 | 既存クライアント側 OpenAI キー UI | **UI から隠す。移行期は `OpenAIDirectBackend` を feature flag（既定 Off）で保険として残置するが、設定画面には露出しない** | キー秘匿が 1-B の主目的。直叩き経路は緊急時のフォールバックとしてコードに温存 |
| 4 | バックエンド実装スタック | **gc1 裁量（言語/FW 自由・最小依存推奨）。ただし §7 の OCR/翻訳 I/O 契約は本 ADR で固定**し、スタックに依存せず準拠必須 | I/O を固定すればクライアント実装（pg1）とサーバ実装（gc1）を並行できる |
| 5 | 未登録/オフライン時 UX | **OCR・翻訳機能のみロック（ボタン無効化＋登録導線表示）。キャプチャ・画像編集・クリップボードコピー等のローカル機能は使用可** | ネットワーク不要のローカル価値を損なわない。OCR/翻訳だけがバックエンド依存 |

### 6.1 機能ロックの粒度（確定 #5 の実装指針）
- `GET /me` の応答（`ocrEnabled` / `translateEnabled`）と、ネットワーク到達性で**機能単位**にゲートする。
- ロック対象: 設定の「キャプチャ後 OCR」「自動翻訳」トグル、Home のキャプチャ→OCR 経路の OCR 部分。
- 非ロック（常時可）: 範囲キャプチャ、画像のみクリップボードコピー、**画像エディタ（項目1）全機能**、履歴の画像/テキスト閲覧・コピー。
- オフライン時は OCR/翻訳ボタンを無効化し「オフラインのため OCR/翻訳は利用できません」を表示。登録済みでもネットワーク断なら同様。

---

## 7. API I/O 契約（確定 — gc1/pg1 実装基準）

- 全エンドポイント: ベース URL `https://<cloud-run-host>`、`Content-Type: application/json; charset=utf-8`（`/ocr` のみ multipart 併用可）。
- 認証ヘッダ: `Authorization: Bearer <accessJwt>`（`/auth/google` を除く）。
- 文字コード UTF-8。タイムスタンプは RFC3339(UTC)。サイズ・言語コードは下記制約に従う。
- **エラーは全エンドポイント共通エンベロープ**（§7.7）で返し、クライアントは `error.code` で分岐、`error.message`（日本語）を `OcrException` 互換でそのまま表示してよい。

### 7.1 `POST /auth/google` — ID トークン検証 → トークン発行（認証不要）
リクエスト:
```json
{ "idToken": "<Google が発行した OIDC ID トークン(JWT)>" }
```
レスポンス `200`:
```json
{
  "accessToken": "<backend 発行の短命 JWT>",
  "tokenType": "Bearer",
  "expiresIn": 900,
  "refreshToken": "<opaque リフレッシュトークン>",
  "user": { "sub": "<backend 内部ユーザID>", "email": "user@example.com", "name": "山田太郎" },
  "entitlements": { "ocrEnabled": true, "translateEnabled": true }
}
```
- 検証失敗（署名/`aud`/`iss`/`exp` 不正）: `401 invalid_id_token`。
- Google からメール未取得（`email_verified=false` 等）: `403 email_unverified`。

### 7.2 `POST /auth/refresh` — アクセストークン再発行（認証不要・refresh で認証）
リクエスト:
```json
{ "refreshToken": "<opaque リフレッシュトークン>" }
```
レスポンス `200`:
```json
{ "accessToken": "<新 access JWT>", "tokenType": "Bearer", "expiresIn": 900, "refreshToken": "<ローテーション後の refresh>" }
```
- **リフレッシュトークンはローテーション必須**（使い捨て・再利用検知で家系全体を失効）。
- 失効/不正: `401 invalid_refresh_token` → クライアントは再サインインへ。

### 7.3 `GET /me` — 登録状態・利用可否（要 access JWT）
レスポンス `200`:
```json
{
  "user": { "sub": "<内部ユーザID>", "email": "user@example.com", "name": "山田太郎" },
  "entitlements": { "ocrEnabled": true, "translateEnabled": true },
  "usage": { "ocrCallsToday": 12, "dailyLimit": 200 }
}
```
- 起動時・トークン更新後に呼び、クライアントの機能ゲートを設定する。`usage` は任意（無くてもクライアントは動作）。

### 7.4 `POST /ocr` — 画像 → 認識テキスト（要 access JWT）
- **方式 A（JSON, 既定）**:
```json
{
  "imageBase64": "<PNG の base64（data URI プレフィックス無し）>",
  "model": "gpt-4o-mini",
  "additionalPrompt": "表は維持して抽出してください"
}
```
- 方式 B（multipart/form-data）: `image`=PNG バイナリ, `model`=テキスト, `additionalPrompt`=テキスト。**大きい画像は方式 B を推奨**。
- 制約: 画像は **PNG, 最大 10 MB**（超過は `413 image_too_large`）。`additionalPrompt` は最大 2000 文字でサーバ側もサニタイズ（制御文字除去）。`model` 未指定時はサーバ既定（`gpt-4o-mini`）。
- レスポンス `200`:
```json
{ "text": "認識されたテキスト…", "model": "gpt-4o-mini" }
```
- サーバはプロンプトインジェクション対策の system プロンプト（現 `OpenAIOcrService.SystemPrompt` 相当）を**サーバ側で固定付与**する（クライアントは指示文を送らない）。
- テキスト未検出: `200` で `{ "text": "" }`（クライアントが「検出できませんでした」を表示）。
- OpenAI 側 `finish_reason=length`: `422 result_truncated` / `content_filter`: `422 content_filtered`。

### 7.5 `POST /translate` — テキスト → 翻訳（要 access JWT）
```json
{ "text": "翻訳対象テキスト", "targetLanguage": "en" }
```
- `targetLanguage` は `SettingsService.SupportedLanguages` の Code（`en/ja/zh-Hans/ko/th/vi/id/ru/zh-Hant-TW`）。未知コードはサーバが英語フォールバック。`text` 最大 20,000 文字（超過 `413 text_too_large`）。
- レスポンス `200`:
```json
{ "translatedText": "translated result", "targetLanguage": "en" }
```
- 空訳文: `422 empty_translation`。

### 7.6 `GET /models` — 利用可能モデル一覧（要 access JWT）
レスポンス `200`:
```json
{ "models": ["gpt-4o", "gpt-4o-mini", "gpt-4.1", "gpt-4.1-mini"], "default": "gpt-4o-mini" }
```
- サーバが許可するモデルに限定して返す（コスト統制）。クライアント既存の `IsLikelyVisionModel` 絞り込みはサーバ側でも適用可。

### 7.7 共通エラーエンベロープ ＆ HTTP ↔ コード ↔ 日本語メッセージ マッピング
全エラーは次の形:
```json
{ "error": { "code": "invalid_id_token", "message": "サインインに失敗しました。もう一度お試しください。", "retryable": false } }
```

| HTTP | `error.code` | クライアント表示（日本語, OcrException 互換） | クライアント動作 |
|---|---|---|---|
| 400 | `bad_request` | リクエストが不正です。 | 再試行不可 |
| 401 | `unauthorized` / `token_expired` | サインインの有効期限が切れました。 | `/auth/refresh`→失敗なら再サインイン |
| 401 | `invalid_id_token` | サインインに失敗しました。もう一度お試しください。 | 再サインイン |
| 401 | `invalid_refresh_token` | 再ログインが必要です。 | 再サインイン |
| 403 | `email_unverified` | メールアドレスが未確認のため利用できません。 | 登録導線 |
| 403 | `not_entitled` | この機能は現在ご利用いただけません。 | 機能ロック維持 |
| 413 | `image_too_large` / `text_too_large` | 画像（またはテキスト）が大きすぎます。範囲を狭めて再試行してください。 | 再試行可 |
| 422 | `result_truncated` | 認識結果が出力上限に達して途中で切れました。範囲を狭めて再試行してください。 | 再試行可 |
| 422 | `content_filtered` | コンテンツフィルタによりブロックされました。別の範囲で再試行してください。 | 再試行可 |
| 422 | `empty_translation` | 翻訳結果が空でした。 | 非致命（原文継続） |
| 429 | `rate_limited` | リクエストが多すぎます。しばらく待って再試行してください。 | `Retry-After` 尊重 |
| 5xx | `upstream_error` / `internal` | サーバでエラーが発生しました。しばらく待って再試行してください。 | 再試行可 |

- `429` は `Retry-After` ヘッダ（秒）を返す。クライアントは指数バックオフ。
- 既存 `OpenAIOcrService.BuildApiErrorMessage` の日本語整形ロジックは `ProxyBackend` でも踏襲し、`error.message` をそのまま採用してよい。

---

## 8. セキュリティ要件（OWASP 観点・確定 — gc1/pg1 遵守必須）

1. **ID トークン検証（Google OIDC）**: backend は Google JWKS（`https://www.googleapis.com/oauth2/v3/certs`）で署名検証し、`aud`=自アプリの OAuth クライアント ID、`iss`∈`{accounts.google.com, https://accounts.google.com}`、`exp` 未失効、`email_verified=true` を必須確認。`tokeninfo` エンドポイント依存ではなくローカル JWKS 検証（鍵はキャッシュ＋ローテーション追従）。**ID トークンを保存・ログ出力しない。**
2. **backend JWT 署名/鍵管理**: アクセス JWT は RS256（鍵は Secret Manager / KMS、公開鍵のみ検証側に）または HS256（共有鍵を Secret Manager）。`alg=none` 拒否、`alg` ホワイトリスト固定。`kid` で鍵ローテーション対応。アクセス JWT TTL ≤ 15 分。
3. **失効（revocation）**: 自己完結アクセス JWT は短命にして失効リスクを最小化。**リフレッシュトークンはサーバ側ストア（ハッシュ保存）で失効管理＋ローテーション＋再利用検知**。ログアウト/不正検知で family 失効。`jti` 重複検知でリプレイ防止。
4. **画像の PII 扱い**: §6-2 のとおり**無保存**。リクエストボディ（画像 base64/バイナリ）・OCR 結果テキストを**アクセスログ／構造化ログに出力しない**（ロガーのフィールドマスキング必須）。Cloud Run のリクエストログは本文を含めない設定。OpenAI への送信は TLS。保持期間ゼロ（メモリのみ）。
5. **CORS / オリジン制限**: API は MAUI ネイティブ HttpClient からの呼び出しが主で本来 CORS 不要だが、ブラウザ起点の悪用を防ぐため **CORS は許可オリジンを空 or 明示ホワイトリストのみ**。プリフライト最小化。`Origin`/`Referer` を信頼の根拠にしない（認証は JWT のみ）。
6. **レート制限／濫用対策**: ユーザ（`sub`）単位の**日次/分次クォータ**（例: 200 calls/日, 20 calls/分）。超過は `429 rate_limited`＋`Retry-After`。IP 単位の粗いスロットルも併用。OpenAI コスト保護のため `model` をサーバ許可リストに限定（§7.6）。
7. **入力検証**: `Content-Length`/画像サイズ上限（10 MB）、MIME=PNG 限定、`additionalPrompt`・`text` の長さ上限とサニタイズ（制御文字・双方向制御文字除去はサーバ側でも実施）。JSON は厳格パース（未知フィールド無視）。
8. **トランスポート/ヘッダ**: HTTPS 強制（HSTS）。`X-Content-Type-Options: nosniff`、`Cache-Control: no-store`（認証・OCR 応答）。Cloud Run は最小権限 SA、OpenAI キーは Secret Manager 注入（環境変数直書き禁止）。
9. **クライアント保管**: access/refresh トークンは SecureStorage（Win=DPAPI / mac=キーチェーン）。平文フォールバック時は既存 `UsingPlaintextFallback` 警告と同様の注意表示を流用。トークンをログ・履歴・クリップボードへ出さない。

---

## 9. kim 確認が必要な論点（確定せず確認待ち）
- **OCR 画像をバックエンド経由で OpenAI に送ることへの同意文言**（プライバシーポリシー文面・初回同意 UI の有無）。本 ADR は「サーバ無保存」を確定済みだが、ユーザ向け文言の最終決定は kim。
- それ以外の §6 5 点・§7 I/O 契約・§8 セキュリティ要件は本 ADR で**確定**。

## 10. 後続アクション
- gc1: §7/§8 準拠の最小プロキシ（`/auth/google` `/auth/refresh` `/me` `/ocr` `/translate` `/models`）を Cloud Run に構築。OAuth クライアント ID・同意画面・Secret Manager 設定。
- pg1: `IOcrBackend` 抽象＋`ProxyBackend`/`OpenAIDirectBackend`（feature flag）、認証ゲート（`GET /me`）、トークン保管（SecureStorage）、Google サインイン（`WebAuthenticator`→`/auth/google`）。
- pt1: `IOcrBackend` モックで 200/401/403/413/422/429 ハンドリング、トークン更新（401→refresh→retry）、機能ゲート状態遷移を単体検証。
- pt2: 未登録→OCR 不可表示、登録完走→OCR 可、トークン失効→再認証、オフライン→ローカル機能のみ可、を E2E 検証。
