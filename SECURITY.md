# Security Policy

## Supported Versions

最新の `main` ブランチおよび最新のリリースビルドに対してセキュリティ修正を提供します。

| Target | Supported |
| --- | --- |
| `main`（最新） | :white_check_mark: |
| 過去のリリースビルド | :x: |

## Reporting a Vulnerability

セキュリティ上の脆弱性を発見した場合は、公開 Issue には投稿せず、以下のいずれかでリポジトリ管理者へ直接ご連絡ください。

- GitHub の **Security Advisories**（Private vulnerability reporting）
- 社内管理者への直接連絡

報告の際は、再現手順・影響範囲（デスクトップ版 / Web 版）・利用バージョンを含めてください。

## 実装済みセキュリティ対策

### Web 版・Backend API
- **本番起動時 fail-fast 検証**: `ASPNETCORE_ENVIRONMENT=Production` または `IS_PRODUCTION=true` では `JWT_SECRET`（32B 以上）、`APP_ENCRYPTION_KEY`（Fernet 32B）、PostgreSQL `DATABASE_URL`、Google OAuth audience（`GOOGLE_ALLOWED_AUDIENCES` / `GOOGLE_OAUTH_CLIENT_ID`）を必須とし、`CTC_DEV_AUTOLOGIN` / `OPENAI_MOCK` / `AUTH_TEST_JWKS` / `CTC_DEV_ID_TOKEN` が設定されていれば起動を拒否します。
- **Google OIDC / JWT / リフレッシュトークン**: RS256 署名・issuer・audience（常に必須・フェイルクローズ）・`email_verified=true` を検証。アクセス JWT は HS256 短命、リフレッシュトークンはハッシュ保管・ローテーション・再利用検知（family 失効）・サインアウト時の即時失効を行います。
- **OAuth / CSRF / セッション保護**: 認可コード + PKCE に加え `HttpOnly` ブラウザ紐付け nonce Cookie で Login CSRF を防止。`/signin-google`・`/signin-google/callback`・`/auth/*` に per-IP レート制限を適用。`/signout` は `POST` + Antiforgery トークン検証を必須化。
- **HTTP セキュリティヘッダー**: `X-Content-Type-Options: nosniff`、`X-Frame-Options: DENY`、`Referrer-Policy: no-referrer`、`Permissions-Policy`、`Content-Security-Policy`、本番 HSTS、および API / ログ DL の `Cache-Control: no-store` を設定。
- **リバースプロキシ信頼範囲制限**: `X-Forwarded-For` / `X-Forwarded-Proto` はループバックおよびプライベートネットワーク（RFC1918 / ULA）からのみ受理します。
- **マルチユーザー隔離・アップロード検証**: `WebEditorImageStore` は CSPRNG 256bit トークン＋所有者 `sub` 紐付けで IDOR を防止。`WebAppDataPaths` は回路ごとの隔離ディレクトリ（`0700`）を使用。画像アップロードはマジックバイトで安全なラスタ画像（PNG/JPEG/GIF/WebP/BMP）のみ許可し SVG 等を拒否します。
- **管理機能・監査ログ**: `/admin/logs/download` は DB で `IsAdmin` をライブ確認し、パストラバーサルおよびシンボリックリンクを拒否。管理者権限変更・設定変更・ログ DL を監査ログ（`ctc.audit`）へ記録します。

### デスクトップ版（MAUI）
- **CLI 安全実行（コマンドインジェクション / 間接プロンプトインジェクション対策）**:
  - Windows の `.cmd`/`.bat` シムを `cmd.exe /c` 経由で実行する経路を撤去し、ネイティブ `.exe` または `node.exe` + `.js` の直接起動のみ許可します。
  - Antigravity CLI（`agy`）は `--dangerously-skip-permissions` を渡さず、`--sandbox --mode plan`（端末制限＋読み取り専用）で実行します。
  - Claude Code CLI は `--tools "" --safe-mode --no-session-persistence`、Codex CLI は `sandbox=read-only`・`features.shell_tool=false`・`web_search=disabled` で実行します。
  - モデル名・推論強度オプションの先頭 `-` や制御文字による CLI 引数注入を拒否します。
- **クラウド API 通信保護**: OpenAI / Anthropic / Gemini API バックエンドはローカル接続以外の平文 `http://` および URL 埋め込み認証情報を拒否し、API キーは OS セキュアストレージへ保存します。
- **XSS / クリップボード保護**: `MarkdownHtmlRenderer` は全入力を HTML エスケープし、`http`/`https` リンクのみ許可・プレースホルダ保護・正規表現タイムアウトを適用。クリップボード書き出し時に制御文字および BiDi 制御文字（Trojan Source 対策）を除去します。

## 運用上の注意

- API キー、OAuth クライアントシークレット、`JWT_SECRET`、`APP_ENCRYPTION_KEY`、`ctc-prod-secrets.env` 等の機微情報はリポジトリへコミットせず、ローカルファイル権限は `600` を維持してください。
- 本番環境では `OPENAI_MOCK`、`AUTH_TEST_JWKS`、`CTC_DEV_AUTOLOGIN`、`CTC_DEV_ID_TOKEN` を絶対に設定しないでください。
