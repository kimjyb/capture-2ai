---
name: capture-2ai
description: >
  Capture2AI — 画面範囲をキャプチャしテキスト認識・翻訳・画像分析してクリップボード
  へコピーするデスクトップアプリ（.NET 10 / MAUI Blazor Hybrid、主ターゲット Windows・macOS Catalyst、
  ローカル Codex CLI 連携）および Blazor Server Web 版（in-process C# Backend、Google OAuth + OpenAI プロキシ）。
  各 Agent が capture-2ai 作業を開始する前に必ずロードするプロジェクトスコープ共有スキル。
version: 0.5.0
author: su1 (scaffolded 2026-06-18; 2026-06-22 §10 本番デプロイ追加; 2026-12-05 WSL2/C# Backend統合/Codex移行反映)
tags: [capture-2ai, project, dotnet, maui, blazor, ocr]
---

# capture-2ai プロジェクト 共有ナレッジ

> このスキルは作業開始時に必ずロードしてください。
> 一次情報源は本リポジトリの `README.md`（使い方/ビルド/単一exe化の要点）と `release/README.md`。

---

## 0. 隔離・来歴ルール（重要）

- 知識は本フォルダ内に閉じる。他プロジェクトの規約・パスを持ち込まない。
- **クロスビルド不可**: デスクトップ（MAUI）は各 OS 上でビルドする（Windows は Windows、macOS は Mac）。Web / Backend / Shared / Editor.Core / 各テストは純粋 `net10.0` のため Linux/WSL2 でもビルド・テスト可能。

---

## 1. プロジェクト基本情報

| 項目 | 値 |
|---|---|
| **リポジトリ** | `kimjyb/capture-2ai` (GitHub) |
| **ローカルパス** | リポジトリルート基準（現開発環境: `/home/su1/.hermes/projects/capture-2ai`, WSL2 Ubuntu 26.04） |
| **既定ブランチ** | `main` |
| **主ターゲット** | デスクトップ: Windows 10/11（macOS Catalyst 実装済み・同一コードベース） / Web: Linux Docker（Blazor Server） |
| **第一言語** | UI/ドキュメント=日本語（英語リソース `AppStrings.en.resx` 併設） |
| **機能** | デスクトップ: 範囲キャプチャ → 選択 AI プロバイダー（Codex CLI / Google Antigravity `agy` / Claude Code `claude` / Local LLM）で OCR/分析/翻訳 → クリップボード（画像エディタ・自動保存あり）<br>Web: 画像入力/エディタ → in-process C# Backend（Google OAuth + OpenAI プロキシ） |

---

## 2. スタック・技術構成

| レイヤー | 技術 |
|---|---|
| **ランタイム / SDK** | .NET 10 LTS（`global.json` で `10.0.100` + `latestFeature` を指定） |
| **デスクトップ UI** | .NET MAUI Blazor Hybrid（`Capture2AI/`） |
| **デスクトップ AI** | `RoutingOcrBackend` で動的切替: Codex CLI（`codex app-server`）/ Google Antigravity（`agy -p --output-format json`）/ Claude Code（`claude -p --input-format stream-json --output-format stream-json --safe-mode`）/ Local LLM（OpenAI 互換 HTTP API `/chat/completions`, `/models`） |
| **Web UI + API** | Blazor Web App（InteractiveServer, `Capture2AI.Web`）＋ in-process C# Backend（`Capture2AI.Backend`、Google OAuth + OpenAI API プロキシ、EF Core / PostgreSQL or SQLite） |
| **共有層** | `Capture2AI.Shared`（RCL、`net10.0`）、`Capture2AI.Editor.Core`（UI 非依存エディタコア、`net10.0`） |
| **範囲選択** | Windows=Snipping Tool（`ms-screenclip:` URI, Win10 1809+）/ macOS=標準範囲選択（`screencapture`） |
| **テスト** | xUnit（3 テストプロジェクト、Linux/WSL2/Mac/Win で実行可）＋ GitHub Actions CI（`.github/workflows/ci.yml`） |
| **配布** | self-contained 単一 exe（Windows, 約 255〜270MB）/ MacCatalyst `.app` / Web Docker コンテナ |

---

## 3. ディレクトリ構成

```
Capture2AI.slnx             # ルートソリューション（Linux/CI 対応の純粋 net10.0 7プロジェクト）
global.json                            # .NET 10 SDK 固定（10.0.100 / rollForward: latestFeature）
docker-compose.yml                     # ローカル Web 開発用（CTC_DEV_AUTOLOGIN + OPENAI_MOCK + SQLite）
.github/workflows/ci.yml               # Ubuntu CI（Capture2AI.slnx の restore/build/test）
Capture2AI/                 # MAUI デスクトップホスト（Windows/MacCatalyst）
│  ├── Capture2AI.slnx      # MAUI 単体ソリューション
│  ├── MauiProgram.cs / App.xaml(.cs)
│  ├── Services/Platform/              # Codex / Antigravity / Claude Code 各 CLI バックエンド
│  ├── Components/  Platforms/  wwwroot/  Resources/
Capture2AI.Editor.Core/     # 注釈・Undo/Redo・座標（UI非依存, net10.0）
Capture2AI.Editor.Core.Tests/ # xUnit テスト（67 件）
Capture2AI.Shared/          # 共有 RCL（net10.0）。サービス + Providers(Routing/LocalLlm/CLIプロトコル) + i18n
Capture2AI.Shared.Tests/    # xUnit テスト（62 件）
Capture2AI.Backend/         # 旧 Python backend の C# 移植（EF Core / JWT / Fernet 互換 / OpenAI）
Capture2AI.Backend.Tests/   # xUnit 単体 + WebApplicationFactory 契約 E2E テスト（29 件）
Capture2AI.Web/             # Blazor Server + Backend in-process ホスト + Dockerfile
build-windows-release.cmd / build-mac-release.command   # 1クリック配布ビルド
release/                               # 配布物まとめ（release/README.md 参照）
docs/                                  # ADR / 設計仕様 / 検証ドキュメント
skills/                                # プロジェクト共有スキル（本ファイル）
```

---

## 4. ビルド / 起動 / テストコマンド

```powershell
# Windows（主ターゲット）— 要件: .NET 10 SDK + MAUI workload（dotnet workload install maui）
cd Capture2AI
dotnet build -f net10.0-windows10.0.19041.0
dotnet run   -f net10.0-windows10.0.19041.0
# リリース単一exe: build-windows-release.cmd をダブルクリック
```

```bash
# macOS (Mac Catalyst) — 要件: .NET 10 SDK + MAUI workload + Xcode
cd Capture2AI
dotnet build -f net10.0-maccatalyst   # Xcode 不一致時は -p:ValidateXcodeVersion=false（csproj に既定あり）
# リリース .app: build-mac-release.command をダブルクリック
```

```bash
# Web / 共通ライブラリ / 全自動テスト — Linux(WSL2)・Mac・Windows いずれでも可。MAUI workload 不要
dotnet build Capture2AI.slnx
dotnet test  Capture2AI.slnx   # 計 158 件（Editor.Core 67 + Shared 62 + Backend 29）

# ローカル Web 起動（実 Google / 実 OpenAI 不要、http://localhost:5083）
docker compose up --build

# Docker なしで直接 Web 起動する場合
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5083 \
CTC_DEV_AUTOLOGIN=true OPENAI_MOCK=true JWT_SECRET=dev-jwt-secret-0123456789-abcdefghij \
  dotnet run --project Capture2AI.Web --no-launch-profile
```

---

## 5. ⚠️ 既知の落とし穴

- **単一 exe 化**: `IncludeAllContentForSelfExtract=true` 等に加え、**publish 前に `obj`/`bin` を必ず削除**する。古い中間生成物が残ると起動時に `0xE0434352`（CLASS_E_CLASSNOTAVAILABLE）でクラッシュ。`build-windows-release.cmd` はこのクリーンを自動実行。
- **single-file publish の scoped CSS 欠落対策**: `Capture2AI.csproj` の `_IncludeScopedCssInSingleFile` ターゲットで `$(TargetName).styles.css` を同梱している。RCL 構成を変更した際は実 publish で無スタイル回帰がないか確認する。
- **OS 跨ぎの `obj/` 混入**: Windows / macOS / WSL2 で同じ作業ツリーを使う場合、他 OS のパスが入った `obj/*.nuget.dgspec.json` が残るとビルドや restore が壊れる。OS を跨いでビルドする前に `bin/`・`obj/` を削除して再 restore する。
- **未署名配布**: Windows は初回 SmartScreen 警告（「詳細情報 → 実行」）。macOS は ad-hoc 署名のため別 Mac 配布時に Gatekeeper 警告およびリビルド時の「画面収録」再許可が発生しうる。
- **デスクトップ版の Codex CLI 要件**: 実行端末に Codex CLI が必要（`CodexExecutable.cs` が `PATH`・既定インストール先・npm 配置を探索）。アプリ専用の `CODEX_HOME` を分離しているため、端末側の通常 Codex サインインとは独立して保持される。

---

## 7. 関連スキル（必須ロード）

| スキル名 | 内容 |
|---|---|

---

## 8. 未確認事項（判明し次第更新）

1. macOS 配布形態（Developer ID 署名 / 公証の有無）。

---

## 9. Web 版・Backend の現行構成要点

- **旧 Python `backend/` は完全撤去済み**。全機能は C# `Capture2AI.Backend` へ移植され、`Capture2AI.Web` が in-process でホストしている。
- **Blazor Web は InteractiveServer のみ**（WASM 無し）。自プロセスへループバック呼び出しを行うため **ブラウザ CORS 対応は不要**。
- **ローカル開発は実 Google / 実 OpenAI 不要**: `CTC_DEV_AUTOLOGIN=true`（起動時に一時 RSA 鍵で dev 用 ID トークン・JWKS を生成）＋ `OPENAI_MOCK=true` ＋ `JWT_SECRET`（32B 以上）＋ SQLite で全フロー検証可能。
- **DI / 実装上の注意点**:
  - `HistoryService` は `IImageThumbnailer` を要求するため、Web 側でも登録が必須（登録済み）。
  - `ProxyBackend` は同時 401 での refresh 多重発火を防ぐ single-flight refresh を維持すること。
  - `Capture2AI.Web/Program.cs` の `ForwardedHeadersOptions.KnownNetworks` は .NET 10 で `ASPDEPR005` 警告（`KnownIPNetworks` へ将来移行可）。

---

## 10. 本番デプロイ（GCE 相乗り Docker）と Web 反復手順

> 本番は既存 GCE VM（`<GCE_HOST>`, project=`<GCP_PROJECT>`, zone=`<GCE_ZONE>`）上の相乗り Docker 構成。
> 共有本番機のため、操作は **`ctc-*` / `capture-2ai-*` のみ**に限定し、Caddy は「追記＋reload（または再起動）」を原則とする。既存コンテナを stop/rm/prune しない。

> **構成補足**: 旧 Python `backend/` は廃止・削除済み。現行は C# `Capture2AI.Backend` を **`Capture2AI.Web` が in-process でホスト**する単一アプリ構成（wire 契約・PostgreSQL DB は互換維持）。`OPENAI_MOCK` / `AUTH_TEST_JWKS` / `CTC_DEV_AUTOLOGIN` は本番で絶対に設定しない。

### 10.1 本番トポロジ（GCE 上）
| コンテナ | 役割 | network alias | 公開 URL |
|---|---|---|---|
| `ctc-postgres`（postgres:16-alpine, vol `ctc_pg_data`, `--memory=384m`） | DB | `ctc-postgres` | 内部のみ |
| `capture-2ai-web`（`:v1`, `--memory=512m`） | Blazor Server + C# Backend（in-process） | `ctc-web`（必要に応じて `ctc-backend` も併用） | `https://<PUBLIC_DOMAIN>` |

- network=`<PROD_NETWORK>`（Caddy と同一）。Caddy=`<CADDY_CONTAINER>`。
- **以下は GCE VM（`<GCE_HOST>`）上のリモートパス**（ローカル環境パスではない）:
  - Caddyfile（GCE ホスト）: `<REMOTE_CADDYFILE>` → container `/etc/caddy/Caddyfile`。各サイトは ACME TLS ＋ `reverse_proxy <alias>:8080 {trusted_proxies private_ranges}`。
  - deploy / secrets（GCE ホスト）: `<REMOTE_BASE>/ctc-backend/secrets/`
  - Web build context（GCE ホスト）: `<REMOTE_BASE>/ctc-web-build/`
- アクセス: `gcloud compute ssh <GCE_HOST> --project <GCP_PROJECT> --zone <GCE_ZONE>`。**書き込み SSH は安全ガードで要・明示許可**。

### 10.2 シークレット / env（GCE VM `secrets/`・全て 600。値はチャットに出さない）
- 入力 `ctc-prod-secrets.env`: `OPENAI_API_KEY` / `GOOGLE_WEB_CLIENT_ID` / `GOOGLE_WEB_CLIENT_SECRET` / `ALLOWED_DOMAINS` / `ADMIN_EMAILS`。リポジトリ `Capture2AI.Web/ctc-prod-secrets.env`（**gitignore 済 / .dockerignore 済**）→ **stdin で VM 転送**。
- 生成鍵: `jwt_secret.txt`（HS256 用 32B 以上）/ `app_encryption_key.txt`（Fernet, url-safe base64 32B）/ `pg_password.txt`。
- Web + in-process Backend 本番 env（`ctc-web-prod.env`）: `ASPNETCORE_HTTP_PORTS=8080` / `Auth__Google__ClientId` / `Auth__Google__ClientSecret` / `OPENAI_API_KEY` / `GOOGLE_OAUTH_CLIENT_ID` / `GOOGLE_ALLOWED_AUDIENCES` / `JWT_SECRET` / `APP_ENCRYPTION_KEY` / `DATABASE_URL=postgresql+psycopg://ctc:***@ctc-postgres:5432/ctc` / `ALLOWED_DOMAINS` / `ADMIN_EMAILS` / `IS_PRODUCTION=true`（`Backend__BaseUrl` は空＝自プロセスループバック）。**`OPENAI_MOCK` / `AUTH_TEST_JWKS` / `CTC_DEV_AUTOLOGIN` は本番で絶対に設定しない**。

### 10.3 ⚠️ 実地で踏んだ落とし穴（必読）
1. **`IS_PRODUCTION=true` は SQLite を起動時拒否** → **PostgreSQL 必須**。同様に `IS_PRODUCTION=true` で `APP_ENCRYPTION_KEY` も必須化。
2. **Blazor は Caddy（HTTPS 終端）背後で `Request.Scheme` が http になり、OAuth `redirect_uri` が http→登録 https と不一致でサインイン不可**。対策＝`Program.cs` に `UseForwardedHeaders`（`XForwardedProto`、プライベートネットワーク信頼）を **build 直後**に追加（実装済）。**検証**: `curl -sD- https://<PUBLIC_DOMAIN>/signin-google | grep -i location` の `redirect_uri` が **https** であること。
3. **Caddyfile は単一ファイル bind mount → ホスト側 inode が置換されるとコンテナが旧 inode を見続け、`caddy reload` が "config is unchanged" になり新サイトが出ない**。判定: `stat -c %i <host>` と `docker exec <CADDY_CONTAINER> stat -c %i /etc/caddy/Caddyfile` を比較。不一致なら **`docker restart <CADDY_CONTAINER>`**（証明書は `/data` 永続＝再発行なし。全サイト数秒瞬断）。再起動前に必ず別コンテナで host ファイルを validate。
4. **メモリが薄い**（box 6GiB / **Swap 0** / 通常 avail 1.5–3.5GiB）。.NET ビルド中は avail ~1.4GiB まで低下し、低優先コンテナが OOM される可能性。各コンテナに `--memory`/`--memory-swap` 必須。
5. **ARM64 マシンからデプロイする場合は GCE（x86_64）とアーキが異なる** → **イメージは必ず VM 上でビルド**。
6. 秘密の VM 転送は **`cat > file`（stdin）方式**を使う。

### 10.4 Web 反復デプロイ手順（**修正→チェック→再tar→再転送→リビルド→再作成→テスト→報告**）
```bash
# 接続定数（実値はローカル運用メモまたは環境変数から設定）
P=<GCP_PROJECT> Z=<GCE_ZONE> H=<GCE_HOST>
# 1) ローカル repo でコード修正
# 2) チェック: dotnet build Capture2AI.slnx && dotnet test Capture2AI.slnx
# 3) 再 tar（秘密/bin/obj 除外）→ 漏れ検査
cd <repo-root>
tar czf /tmp/ctc-web-src.tgz --exclude=bin --exclude=obj --exclude=.vs --exclude='*.env' --exclude=.DS_Store \
  .dockerignore Capture2AI.Web Capture2AI.Backend Capture2AI.Shared Capture2AI.Editor.Core
tar tzf /tmp/ctc-web-src.tgz | grep -iE 'secret|\.env$' && echo "LEAK!" || echo clean   # 必ず clean
# 4) 再転送・展開（gcloud 先頭・stdin、展開先は GCE VM 上のリモートパス）＋修正確認
gcloud compute ssh $H --project $P --zone $Z --ssh-flag="-T -o BatchMode=yes" --quiet \
  --command='cd <REMOTE_BASE>/ctc-web-build && tar xzf - && grep -n UseForwardedHeaders Capture2AI.Web/Program.cs' < /tmp/ctc-web-src.tgz
# 5) リビルド（VM・restore キャッシュで publish のみ ~1分）
gcloud compute ssh $H --project $P --zone $Z --ssh-flag="-T -o BatchMode=yes" --quiet \
  --command='cd <REMOTE_BASE>/ctc-web-build && docker build -f Capture2AI.Web/Dockerfile -t capture-2ai-web:v1 . 2>&1 | tail -5'
# 6) コンテナ再作成（env-file 据置・alias/メモリ据置・★ログ永続化ボリューム付き）
gcloud compute ssh $H --project $P --zone $Z --ssh-flag="-T -o BatchMode=yes" --quiet \
  --command='docker rm -f capture-2ai-web 2>/dev/null; docker run -d --name capture-2ai-web --restart unless-stopped --network <PROD_NETWORK> --network-alias ctc-web --memory=512m --memory-swap=512m -v ctc_web_logs:/app/logs --env-file <REMOTE_BASE>/ctc-backend/secrets/ctc-web-prod.env capture-2ai-web:v1 && echo OK'
# 7) テスト（ローカルから公開 URL）
curl -s -o /dev/null -w "login=%{http_code}\n" https://<PUBLIC_DOMAIN>/login                     # 200
curl -sD- -o /dev/null https://<PUBLIC_DOMAIN>/signin-google | grep -i '^location'              # redirect_uri=https
# 8) 報告（差分・確認結果・残課題）
```
- **env だけ変更する時**も `docker restart` では反映されないため、コンテナ再作成が必須。
- **Caddy を変更する時のみ**: host Caddyfile を編集 → `docker run --rm -v <host-Caddyfile>:/tmp/cf:ro caddy:2-alpine caddy validate --config /tmp/cf --adapter caddyfile` → OK なら **`docker restart <CADDY_CONTAINER>`**（§10.3-3 の inode 安全策）。

### 10.5 残課題 / 申し送り
- **実 Google サインイン→実 OCR の E2E はブラウザ操作**（OAuth クライアントの承認済みリダイレクト URI に `https://<PUBLIC_DOMAIN>/signin-google/callback` 登録必須）。
- **DataProtection 鍵が非永続**（Web コンテナ再作成で Cookie 失効＝要再ログイン）。必要なら `/root/.aspnet/DataProtection-Keys` を volume 化。
- **Serilog ファイルログ**: 既定の出力先は `/app/logs`（`ctc-web-.log`・日次/7世代/16MB）。§10.4 step6 の `-v ctc_web_logs:/app/logs` で永続化。admin 画面または `GET /admin/logs/download?file=`（Cookie 認証＋DB の IsAdmin をライブ確認・パストラバーサル防止）で取得可能。別パスにするなら env `Logging__File__Directory`。
