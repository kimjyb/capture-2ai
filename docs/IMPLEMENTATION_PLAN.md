# Capture2AI 機能追加・改善 実装計画書

- 作成: pm1（プロジェクト管理担当） / 2026-06-19
- 対象リポジトリ（主）: `kimjyb/capture-2ai` — `.NET 10 / MAUI Blazor Hybrid`
- 参照元リポジトリ: `greenshot_mac` — エディタ機能の**参照のみ**（コードは流用不可・新規実装）
- 一次情報: 各プロジェクトの `skills/<project>/SKILL.md`、本リポジトリ `README.md`

> **隔離ルール**: greenshot_mac は WinForms 製 `Greenshot.Editor` を「機能仕様の参照」としてのみ使用する。
> コード・規約・パスを capture-2ai 側へ持ち込まない。エディタは Blazor/Canvas で新規実装する。

---

## 0. 確定済み決定事項（kim 承認済み）

| # | 決定 | 内容 |
|---|---|---|
| 決定1 | 項目4アーキテクチャ = **1-B** | 専用の軽量バックエンドを新設（Cloud Run 等）。Google 認証＋OCR/翻訳プロキシをサーバ提供し、APIキーはサーバ保持。クライアントは未登録だと OCR/翻訳が使えない。 |
| 決定2 | 項目1エディタ機能セット = **2-A** | コア注釈: 矩形 / 楕円 / 矢印 / 線 / フリーハンド / テキスト / 採番ステップ / ハイライト / モザイク / トリミング ＋ Undo/Redo ＋ コピー/保存 |
| 決定3 | 進め方 = **3-A** | まとめて計画化して進める |

---

## 1. 環境制約（計画の前提）

- **実行ホストは Linux ARM64（Parallels ゲスト）で MAUI workload 未導入。** MAUI の Mac/Windows ターゲットはここでビルド・実行できない。
- **コード実装は可能だが、ビルド検証と実機テストは kim の Mac 側で行う必要がある**（特に項目1・項目5）。
- **クロスビルド不可**（各 OS はその OS 上でビルド）。
- 結論: 本計画は「Linux 側でできる作業＝コード実装・設計・静的レビュー」と「Mac 側でしかできない作業＝ビルド/実機検証」を明示的に分離する。各 Phase に **[kim Mac 検証要否]** を付す。

---

## 2. 現状把握（一次情報による確認結果）

### 2.1 主要コンポーネント（capture-2ai）
| 要素 | パス | 役割 |
|---|---|---|
| `Settings.razor` | `Components/Pages/Settings.razor` | 設定画面。現状 `max-width:480px` の素 Bootstrap 縦積み（項目3の対象） |
| `SettingsService` | `Services/SettingsService.cs` | `Preferences`/`SecureStorage` ベースの設定永続化。各設定は bool/string プロパティ |
| `CaptureWorkflowService` | `Services/CaptureWorkflowService.cs` | 範囲キャプチャ→OCR→翻訳→クリップボード→履歴。`CaptureOutcome` を返す（項目1・2の結線点） |
| `OpenAIOcrService` | `Services/OpenAIOcrService.cs` | OpenAI Chat Completions 直叩き（OCR/モデル一覧/接続確認）。**項目4でプロキシ経由へ差し替える境界** |
| `TranslationService` | `Services/TranslationService.cs` | 翻訳（OpenAI 経由）。項目4でプロキシ対象 |
| `AppShellEvents` | `Services/AppShellEvents.cs` | ネイティブ層↔Blazor のイベントバス（capture/navigate/restore） |
| `App.xaml.cs` | `App.xaml.cs` | トレイ/ホットキー/ウィンドウ制御の結線（項目5の中心） |
| トレイ常駐（Mac） | `Platforms/MacCatalyst/TrayIconService.cs` `WindowController.cs` `ObjCInterop.cs` | NSStatusBar / NSWindow を ObjC ランタイム経由で制御（項目5の対象） |

### 2.2 項目5の重要事実
- トレイ常駐の実装（`TrayIconService` + `WindowController` + `App.xaml.cs` の結線 + 新規 `ObjCInterop.cs`）は**既に存在**するが、**git 上は未コミットの作業中状態**（`App.xaml.cs` / `GlobalHotkeyService.cs` / `TrayIconService.cs` / `WindowController.cs` が変更済み・`ObjCInterop.cs` が untracked、計 +424 行）。
- すなわち「未実装」ではなく**既存コードのバグ**。最小化フロー: `WindowController` が `NSWindowDidMiniaturizeNotification` を購読 → `Minimized` 発火 → `App.xaml.cs` が `tray.Show()` + `windowController.HideToTray()` を実行、という設計。

### 2.3 エディタ参照元（greenshot_mac, decision 2-A の裏取り）
decision 2-A の各機能は greenshot_mac の以下に実在（**仕様参照のみ**・流用不可）:
矩形=`RectangleContainer` / 楕円=`EllipseContainer` / 矢印=`ArrowContainer` / 線=`LineContainer` / フリーハンド=`FreehandContainer` / テキスト=`TextContainer` / 採番ステップ=`StepLabelContainer` / ハイライト=`HighlightContainer`+`HighlightFilter` / モザイク=`ObfuscateContainer`+`PixelizationFilter` / トリミング=`CropContainer` / Undo/Redo=`Surface.Undo/Redo/MakeUndoable`（`IMemento` パターン）。

---

## 3. Phase 分割と依存関係

```
Phase 0  基盤整備（テスト基盤・ビルド検証ハーネス確認）         [独立]
Phase 1  項目2 設定追加 + 項目3 設定画面リデザイン            [独立 / 低リスク]
Phase 2  項目5 Mac トレイ最小化バグ修正                       [独立 / Mac実機必須]
Phase 3  項目1 Blazor/Canvas 画像エディタ新規実装             [最大塊 / 独立]
Phase 4  項目4 Google認証 + バックエンド経由 OCR/翻訳         [gc1依存 / インフラ]
```

依存関係:
- **項目2 の「効果」は項目1 に依存**（自動起動先のエディタが存在して初めて意味を持つ）。ただし**設定値（プロパティ＋トグル）自体は独立**して先行実装可能（デフォルト Off なので無害）。→ 設定を Phase 1、結線を Phase 3 末尾に置く。
- 項目3・項目5・項目1・項目4 は相互に独立。並行可能。
- 項目4 はクライアント側改修（OCR/翻訳の呼び出し先差し替え＋認証ゲート）とサーバ側構築（**gc1 領域**）に分かれる。クライアント設計は pm1→at1、インフラ実構築は gc1。

### 推定難易度・規模
| Phase | 難易度 | 規模感 | Mac 検証 |
|---|---|---|---|
| 0 | 低 | 小 | 一部要 |
| 1（項目2/3） | 低〜中 | 小〜中 | 要（ビルド/目視） |
| 2（項目5） | 中〜高 | 中（調査主体） | **必須**（実機デバッグ） |
| 3（項目1） | 高 | 大 | **必須**（描画/入力の実機確認） |
| 4（項目4） | 高 | 大 | 要（認証フロー実機）＋ gc1 |

---

## 4. Phase 詳細

### Phase 0 — 基盤整備
**ゴール**: 以降の Phase が安全に進むための土台を固める。
- テストプロジェクトの有無を確定（現状 `Test Files/` の用途未確認 / SKILL.md 未確認事項1）。無ければ Phase 1 着手時に xUnit のユニットテストプロジェクトを追加する方針を決める。
- 作業中の未コミット変更（項目5 関連 4 ファイル＋`ObjCInterop.cs`）を **kim が一度コミット**して基線を固定（バグ修正の差分を読みやすくするため）。
- graphify をビルド済（`graphify-out/` 生成済）。コード変更後は `graphify update .` を回す運用を徹底。

**成果物**: テスト基盤の方針メモ / コミット済み基線。
**[kim Mac 検証要否]**: 不要（コミットは Mac でなくても可。ただし基線ビルドが通るかは Mac で 1 回確認推奨）。

---

### Phase 1 — 項目2（自動エディタ起動オプション）＋ 項目3（設定画面リデザイン）
**ゴール**: 設定の追加と設定画面の視認性改善。低リスク・先行着手可能。

#### 項目2: 「キャプチャ後に自動で画像編集画面を起動するか」オプション（デフォルト Off）
- `SettingsService` に `AutoLaunchEditorAfterCapture`（bool, 既定 false）を追加。**【本計画で着手済み — §6 参照】**
- `Settings.razor` に項目2 のトグルを追加（UI 文言案: 「キャプチャ後に自動で画像編集画面を開く」、補足「画像編集機能を有効にすると、キャプチャ完了後に編集画面が開きます」）。
- 結線（`CaptureWorkflowService` または `Home.razor` のキャプチャ完了後に編集画面へ遷移）は**項目1 の実体が出来てから Phase 3 末尾で行う**。それまでトグルは存在するが効果なし（=Off 既定で無害）。

#### 項目3: 設定画面リデザイン
現状の課題: 全ブロックが `max-width:480px` の素 Bootstrap 縦積みで窮屈・グルーピングが無い。
方針（人間工学・視認性重視、破壊的変更を避ける）:
- **カードによる機能グルーピング**: 「APIキー/モデル」「OCR・翻訳」「キャプチャ動作（自動編集トグル・遅延）」「ショートカット」「クリップボード監視」をそれぞれ `card` でまとめる。
- レイアウトを `max-width:480px` 固定から**可変幅 2 カラム（広い画面でカードを左右並べ、狭い画面で 1 カラムに折り返す）**へ。`row`/`col-12 col-lg-6` ベース。
- 保存ボタンを**画面下部に固定（sticky footer）**して長いフォームでも常に押せるように。
- 既存の `@code` ロジック（バインド・検証・接続確認）は**変更しない**。マークアップ/CSS のみのリファクタにとどめ回帰リスクを最小化。
- 配色・余白は既存の `wwwroot/app.css` のトークンに合わせる。

**成果物**: `SettingsService.cs` 差分（項目2 プロパティ・着手済）、`Settings.razor` 差分（トグル＋カード化）、必要なら `Settings.razor.css`。
**テスト戦略**:
- pt1（単体）: `SettingsService.AutoLaunchEditorAfterCapture` の get/set/既定値（false）/永続化往復を検証。
- pt2（画面 E2E）: 設定画面が崩れず表示・トグル ON/OFF が保存される・狭幅/広幅でレイアウトが破綻しないことを目視＋（可能なら）スナップショット。
**[kim Mac 検証要否]**: 要（`dotnet build -f net10.0-maccatalyst` ＋設定画面の目視）。Windows でも目視推奨。
**リスク**: 低。CSS 変更で既存の余白/折返しが変わる程度。`@code` 不変更でロジック回帰は回避。

---

### Phase 2 — 項目5（Mac 最小化時にメニューバーへ格納されない不具合の修正）
**ゴール**: Mac で最小化（黄ボタン / Cmd+M）時に、ウィンドウが Dock ではなくメニューバー（画面右上 NSStatusBar）へアイコンとして格納される挙動を確実化する。

**前提**: 実装は存在。バグの所在は「①最小化通知が届かない」「②通知は届くがトレイ表示/退避が失敗」のどこか。Linux ではデバッグ不能 → **原因仮説を絞り込み、kim Mac でのデバッグ手順を提供**する（仮説絞り込みは §5 で実施済み）。

**原因仮説（優先度順、詳細は §5）**:
1. **(最有力)** Catalyst の `UINSWindow` が標準 AppKit の `NSWindowDidMiniaturizeNotification` を**期待どおり発火しない／通知名が異なる**。→ `Minimized` が発火せずトレイ化が始まらない。
2. `Minimized` は発火するが `TrayIconService.Show()` で `NSStatusBar systemStatusBar` / status item button image 取得に失敗し、アイコンが出ない。
3. `HideToTray()` の `deminiaturize→orderOut` が最小化アニメーションと競合し、Dock に残る／復元できない。
4. アプリのアクティベーションポリシー（`.regular`）のままで、Dock からも消えずユーザに「メニューバーに入っていない」と見える。

**修正アプローチ（仮説1 が当たりの場合の本命）**:
- `NSWindowDidMiniaturizeNotification` 一本依存をやめ、**多重シグナルで最小化を捕捉**する: (a) MAUI `Window.Deactivated`/`Window` ライフサイクル、(b) `UISceneDidEnterBackgroundNotification`、(c) AppKit 通知の併用。どれか 1 つでも `Minimized` を冪等に発火。
- それでも不確実な場合は「最小化をインターセプトして自前でトレイ化」する方式（黄ボタン/`performMiniaturize:` をフックし、標準最小化を抑止して `HideToTray` 経由に統一）。
- 切り分けのため**一時的な診断ログ**（どの通知が発火したか）を仕込み、kim にログ取得を依頼。

**成果物**: 原因仮説書（§5）/ 診断ログ入りデバッグビルド手順 / 確定後の修正差分。
**テスト戦略**:
- pt1（単体）: 純粋ロジック部分が乏しいため限定的。`WindowController` の状態遷移（`_hiddenToTray` ガード）を抽出できる範囲でユニット化。
- pt2（画面 E2E）: 自動化困難（OS ウィンドウ挙動）。**kim による手動シナリオ検証**（§下記）を正とする。
**[kim Mac 検証要否]**: **必須**。手順:
1. `cd Capture2AI && dotnet build -f net10.0-maccatalyst`（Xcode 不一致時 `-p:ValidateXcodeVersion=false`）→ `.app` 起動。
2. ウィンドウ表示状態で **黄ボタン**を押す → 期待: メニューバー右上に `text.viewfinder` アイコンが出現し、ウィンドウは消える（Dock に最小化されない）。
3. **Cmd+M** でも同様か確認。
4. メニューバーアイコンをクリック → メニュー（キャプチャ/履歴/設定/表示/終了）が出る → 「表示」でウィンドウ復元。
5. Dock アイコンクリックでも復元できるか。
6. 診断ログ（Console.app で `Capture2AI` を絞る）で**どの最小化通知が発火したか**を記録して pm1 へ返す。
**リスク**: 中〜高。Catalyst+AppKit の挙動は環境依存。署名 identity（ad-hoc）で SecureStorage や権限が不安定なため、検証環境のノイズに注意。

---

### Phase 3 — 項目1（Blazor/Canvas 画像エディタ 新規実装）
**ゴール**: greenshot のエディタ機能（decision 2-A）を、capture-2ai の MAUI Blazor Hybrid 上に **Blazor + HTML5 Canvas** で新規実装し、人間工学的に使いやすい注釈ツールとして提供する。

**スコープ（decision 2-A）**: 矩形 / 楕円 / 矢印 / 線 / フリーハンド / テキスト / 採番ステップ / ハイライト / モザイク / トリミング ＋ Undo/Redo ＋ コピー / 保存。

**アーキテクチャ設計（提案・at1 レビュー対象）**:
- 新ページ `Components/Pages/Editor.razor`（ルート `/editor`）。キャプチャ画像（PNG byte[]）を受け取り編集 → 「コピー」「保存」「OCR に送る」。
- 画像受け渡し: `CaptureWorkflowService` のキャプチャ結果（PNG）を一時保持する `EditorSessionService`（シングルトン, in-memory）を新設。`Home`→`Editor` 遷移時に参照。OCR フローと疎結合に保つ。
- **描画エンジン**: HTML5 Canvas。2 レイヤ構成 — (a) 確定済み描画を焼き込む base canvas、(b) ドラッグ中のプレビュー overlay canvas。Blazor 側はツール状態・モデルを保持し、`IJSRuntime` で JS 描画ヘルパー（`wwwroot/js/editor.js`）を呼ぶ。
- **オブジェクトモデル**（greenshot の `DrawableContainer` 思想を Blazor 用に再設計）: `IAnnotation`（種別・座標・色・線幅 等）のリスト。Undo/Redo は**コマンド/メメント方式**（greenshot `IMemento` 相当）でリストのスナップショットを stack 管理。
- **ツール**: 各注釈は `AnnotationKind` enum＋プロパティ（色/線幅/フォント/モザイク粒度）。モザイクは Canvas の縮小→拡大再描画でピクセル化、ハイライトは半透明矩形（乗算/通常合成）。採番ステップは自動インクリメントの丸番号。トリミングは選択矩形で base 画像を切り出し。
- **入出力**: 「コピー」=Canvas を PNG 化し `IImageClipboardService` 経由（既存）。「保存」=PNG をファイルへ。「OCR に送る」= 既存 `CaptureWorkflowService`/`OpenAIOcrService`（または項目4 後はプロキシ）へ橋渡し。
- **人間工学**: 左ツールバー（アイコン）＋上部プロパティバー（選択ツールの色/線幅）＋下部アクション（Undo/Redo/コピー/保存）。キーボード: Cmd/Ctrl+Z / Shift+Cmd/Ctrl+Z / Delete。タッチ/トラックパッド対応（pointer events）。

**実装の分割（サブフェーズ, pg へ展開する単位）**:
- 3a: エディタ土台（ページ・キャンバス・画像読み込み・座標系・レイヤ）。
- 3b: 基本図形（矩形/楕円/線/矢印/フリーハンド）＋色/線幅プロパティ。
- 3c: テキスト/採番ステップ。
- 3d: ハイライト/モザイク（フィルタ系）。
- 3e: トリミング。
- 3f: Undo/Redo（メメント）＋コピー/保存。
- 3g: 項目2 結線（`AutoLaunchEditorAfterCapture` が ON ならキャプチャ後に `/editor` へ自動遷移）。

**成果物**: `Editor.razor`(+`.razor.css`) / `EditorSessionService.cs` / `wwwroot/js/editor.js` / 注釈モデル群 / 項目2 結線差分。
**テスト戦略**:
- pt1（単体）: 座標変換（表示↔画像画素）、Undo/Redo スタックの不変条件、注釈モデルのシリアライズ、トリミング矩形→切り出し範囲の射影。**座標計算は最も回帰しやすいので UI から切り出して core 化**（greenshot SKILL の品質ルールに準拠）。
- pt2（画面 E2E）: 各ツールで描画→Undo→Redo→コピー/保存が成功するシナリオ。モザイク/ハイライトの見た目確認は目視（スナップショット）。
**[kim Mac 検証要否]**: **必須**（Canvas 描画・pointer/タッチ入力・クリップボード/保存が Mac WebView で動くか）。Windows でも要確認。
**リスク**: 高（最大塊）。Blazor↔JS の往復コスト・WebView の Canvas 性能・クリップボード画像書き込みの OS 差。→ 早期に「土台＋矩形 1 つ＋コピー」で**実機 PoC** を回し、性能と入出力を先に確証してから 3b 以降へ。

---

### Phase 4 — 項目4（Google アカウント登録 + バックエンド経由 OCR/翻訳, 決定 1-B）
**ゴール**: 初回利用時に Google アカウント登録を必須化し、未登録なら OCR/翻訳を不可にする。OpenAI API キーは**サーバ保持**、クライアントはプロキシ経由で OCR/翻訳を呼ぶ。

**役割分担（重要）**:
- **バックエンドのアーキテクチャ設計（1-B 準拠の ADR・API 仕様・認証フロー）= pm1→at1 が作成。** 本計画では ADR ドラフト `docs/adr/ADR-0001-auth-backend.md` を用意（at1 レビュー・確定対象）。
- **GCP / Cloud Run / Docker 等のインフラ実構築 = gc1（Google Cloud & Docker 担当）の領域。** pm1 は設計と実装計画まで。**インフラ着手段階で「gc1 起動が必要」と su1 へ報告**（pm1 から gc1 は直接起動しない）。
- 外部規約・ポリシー（Google OAuth 同意画面要件・スコープ・Cloud Run 料金/制約等）を根拠にする箇所は **URL 生存確認**（adr-external-policy-recheck の作法）を行ってから確定。

**クライアント側設計（capture-2ai）**:
- `OpenAIOcrService` / `TranslationService` の呼び出し先を **OpenAI 直叩きからプロキシ・エンドポイントへ差し替え**（`IOcrBackend` 抽象を切って実装を差し替え可能に）。`Authorization` は OpenAI キーでなく**バックエンド発行のセッショントークン**。
- 認証ゲート: 起動時に登録状態を確認し、未登録なら OCR/翻訳ボタンを無効化＋登録導線を表示。`SettingsService` に登録状態/トークン（SecureStorage）を保持。
- Google サインインは MAUI 上で WebAuthenticator もしくはバックエンド主導の OAuth リダイレクト。具体方式は ADR で確定。

**成果物**: `docs/adr/ADR-0001-auth-backend.md`（ドラフト作成済 — §下記）/ クライアント差し替え設計 / API 仕様ドラフト。
**テスト戦略**:
- pt1（単体）: `IOcrBackend` のモックで OCR/翻訳の呼び出し・トークン付与・401/403 ハンドリングを検証。認証ゲートの状態遷移。
- pt2（画面 E2E）: 未登録→OCR 不可の表示、登録フロー完走→OCR 可、トークン失効時の再認証。
**[kim Mac 検証要否]**: 要（OAuth リダイレクトが Mac で動くか）＋**gc1 によるバックエンド稼働が前提**。
**リスク**: 高。外部 OAuth・サーバ運用・コスト・プライバシー（画像をサーバ経由）。段階的に: まず ADR 確定 → gc1 が最小プロキシを立てる → クライアント差し替え。

---

## 5. 項目5 原因仮説の絞り込み（着手済みの分析）

`App.xaml.cs` の結線は健全（`Minimized += { tray.Show(); HideToTray(); }`、`IsSupported` ガードあり）。`TrayIconService.Show()` も冪等で retain 管理済み。`WindowController.HideToTray()` は alpha=0 で deminiaturize→orderOut する妥当な実装。したがって**ロジック自体は筋が通っており、疑わしいのは「Minimized トリガの発火経路」**。

優先検証順:
1. **最小化通知が発火しているか（最有力）** — `WindowController` ctor の `NSWindowDidMiniaturizeNotification` オブザーバ内に診断ログを入れ、黄ボタン/Cmd+M で発火するか確認。Catalyst の `UINSWindow` は AppKit 通知を出さない/名前が違う可能性が高い。→ 出ないなら MAUI `Window` ライフサイクル or `UISceneDidEnterBackgroundNotification` 併用へ切替。
2. **NSStatusItem が生成できているか** — `Show()` 内で `systemStatusBar`/`statusItemWithLength:`/`button` の各ハンドルが非 Zero かをログ。サンドボックス/署名で失敗する可能性。
3. **退避シーケンスの競合** — `HideToTray` の deminiaturize→orderOut が最小化アニメと競合して Dock に残らないか。必要なら最小化を抑止して直接 orderOut。
4. **アクティベーションポリシー** — ユーザ体感として「メニューバーに入っていない」=Dock にも残る場合、`.accessory` への切替検討。

→ kim には Phase 2 の検証手順 6（Console.app ログ採取）を依頼。仮説1 の結果で修正方針が確定する。

---

## 6. 本計画で着手済みの内容（ビルド非依存・安全）

1. **本計画書の作成**（`docs/IMPLEMENTATION_PLAN.md`）。
2. **項目4 バックエンド ADR ドラフト作成**（`docs/adr/ADR-0001-auth-backend.md`、1-B 準拠、at1 レビュー対象）。
3. **項目2 のデータ基盤を先行実装**: `SettingsService.AutoLaunchEditorAfterCapture`（bool, 既定 false）を追加。
   - 追加のみ・既定 Off・既存挙動に影響なし（消費側は項目1 完了後に結線）。
   - **Linux ではビルド検証不可**のため、kim Mac での `dotnet build -f net10.0-maccatalyst` 通過を要確認。
4. 項目5 の**原因仮説の絞り込み**（§5）と **kim Mac デバッグ手順**（Phase 2）の確定。
5. 項目1 の **Blazor/Canvas エディタ設計**（Phase 3）と項目3 の**リデザイン方針**（Phase 1）の確定。

> 破壊的変更・大規模実装（項目1 本体・項目3 のマークアップ全面改修・項目4 のクライアント差し替え）は**計画提示にとどめ**、着手は段階を踏む（kim 承認 / 基線コミット後）。

---

## 7. 推奨実行順（マイルストーン）

1. **M1**: Phase 0（基線コミット・テスト基盤確定）＋ Phase 1 着手（項目2 設定＝着手済 / 項目3 リデザイン）。Mac でビルド/目視。
2. **M2**: Phase 2（項目5）— kim の診断ログ採取 → 原因確定 → 修正 → 実機検証。
3. **M3**: Phase 3（項目1）— まず PoC（土台＋矩形＋コピー）を Mac 実機確認 → 3b〜3f → 3g で項目2 結線。
4. **M4**: Phase 4（項目4）— ADR 確定（at1）→ **gc1 起動要請（su1 経由）** → 最小プロキシ稼働 → クライアント差し替え。

---

## 8. su1 への要請事項

- **項目4 で gc1 起動が必要なタイミング**: ADR-0001 が at1 レビューで確定し、API 仕様（エンドポイント/認証フロー）が固まった直後。**ここで「gc1 起動が必要」と su1 へ報告**し、Cloud Run + Docker + Google OAuth 同意画面の実構築を gc1 に委ねる（pm1 から gc1 は直接起動しない）。
- **kim 確認が必要な論点**:
  1. 項目5 の基線コミット可否（未コミットのトレイ実装を一度コミットしてよいか）。
  2. 項目4 のプライバシー方針（OCR 画像をバックエンド経由で OpenAI に送る同意・保存有無）。
  3. 項目1 エディタの「OCR に送る」導線の要否（編集後画像を OCR にかけるか）。
  4. 項目3 リデザインの方向性（2 カラム＋カード化）の見た目承認。
- **at1 への依頼**: ADR-0001（項目4 認証/プロキシ）と Phase 3 エディタ設計のレビュー・確定（pm1→at1→pg/pt 階層を遵守）。

---

## 9. 段階4b / 5 / 6 の実現可能性調査（2026-06-19 実地検証）

ADR-0001/0002 を実装に落とす「段階4b（クライアントを backend 経由へ）/ 段階5（Google OIDC 認証ゲート）/
段階6（エディタ Shared 移植＋Web 入力導線＋Web 実走）」について、現状コードを実地検証（ビルド・実走・テスト・
完全性クリティック）した結果を記録する。**結論: 3段階とも実装可能で、実 Google/OpenAI/Cloud Run 無しに
この Mac 単独で実装〜実走検証まで完結できる。**

### 9.1 各段階の判定
| 段階 | 判定 | 要点 |
|---|---|---|
| 4b | feasible-with-deps | OCR/翻訳は Shared の 2 サービスに完全分離済み（HTTP 送信先・Bearer・JSON 整形・`BuildApiErrorMessage` が局所化）。`IOcrBackend`/`ProxyBackend`/`OpenAIDirectBackend`・HTTP DTO は **未実装（grep ゼロ）で全て新規**。Proxy の end-to-end は段階5 のトークンに依存 |
| 5 | feasible-with-deps | **backend 側は完成**（`/auth/google` `/auth/refresh` `/me`＋JWKS 検証＋entitlements＋mock 経路）。クライアント側は認証コードが一切無く全て新規。ローカルは `mint_id_token`＋`AUTH_TEST_JWKS` で実 Google 不要 |
| 6 | feasible-with-deps | エディタ移植自体は素直（`editor.js` は MAUI 非依存）。だが「Web で OCR を動かす」は 4b-B＋5 完了が前提。Web 用プラットフォーム実装群（No-op 含む）が未整備 |
| backend 契約 | feasible-now | ADR §7 I/O・§7.7 エラーエンベロープ（日本語 message 一致）・§8 を実装済み。mock でクライアント結線テストをローカル完結可 |

### 9.2 段階は独立でない（依存チェーン）
「4b・5・6 を独立タスクとして並行発注」は誤り。**「Web で実際に動かす」（段階6 ゴール）は 4b-B(ProxyBackend) と
5(トークン) の両方完了が hard 前提**。4b だけでは全 401、5 だけでは Proxy 経路が無く OCR が backend を叩けない。

**推奨着手順**:
0. backend をこの Mac でローカル起動可に（`uv venv --python 3.11`＋mock env。壊れた `backend/.venv` 再生成）
1. **4b-A**（依存なし）: `IOcrBackend`＋`ProxyContracts`(HTTP DTO)＋`OpenAIDirectBackend`(既存ラップ)。`CaptureWorkflowService`/`Settings.razor` を IOcrBackend 経由へ。OpenAIDirect は認証不要で MAUI 単体 E2E 可
2. **段階5**（4b-A と密結合）: `AuthStateService`＋`BackendAuthClient`(/auth/google,/refresh,/me)＋トークン保管（`ISecureSettingsStore` 再利用）＋single-flight refresh
3. **4b-B**（5 に hard 依存）: `ProxyBackend` 有効化、`Bearer<accessJwt>`、401→refresh→retry、429 バックオフ
4. **5-ゲート結線**: `Home.razor` の `hasApiKey` → `entitlements.ocrEnabled` 置換、Settings の AutoOcr/AutoTranslate 無効化、未登録時サインイン導線
5. **6-A**: `Editor.razor`＋`.razor.css` を `Shared/Components` へ、`editor.js` を `Shared/wwwroot` へ。MAUI 側旧 Editor 削除（重複 `@page "/editor"` 回避）。**MAUI で先に回帰確認**
6. **6-B/C/D**: Web 用プラットフォーム実装（`WebImageClipboard`/`WebSecureSettingsStore`/No-op 群＋`IImageThumbnailer` No-op）＋DI → InputFile/paste 入力導線 → Proxy OCR＋OIDC リダイレクト認証

### 9.3 着手前に潰す落とし穴（完全性クリティック検出）
1. **`HistoryService` は `IImageThumbnailer` も要求** → Web で No-op 登録漏れは**起動即 DI 解決例外**。`CaptureWorkflowService` の依存はこれ含め実質 9 段。Editor を `CaptureWorkflowService` 依存から切り離し `IOcrBackend` 直注入にする設計も検討
2. **`Shared/_Imports.razor` に `@using Capture2AI.Services` / `...Shared.Abstractions` 追加が必須**（現状は MAUI 側 `_Imports` に暗黙依存。移植するとコンパイル不能）
3. **`Editor.razor.css` を RCL へ移すと single-file publish の scoped CSS 欠落バグ**（過去に csproj `_IncludeScopedCssInSingleFile` で塞いだ既知問題）が再発しうる → **実 publish で配布版の無スタイル回帰確認が必須**（最優先制約「既存 MAUI を壊さない」の配布面リスク）
4. **`ProxyBackend` に single-flight refresh が無いと全セッション強制サインアウト**（同時 401 で refresh 多重発火→backend の再利用検知が古いトークンを失効扱い）
5. **CORS 対応は不要**: Web は InteractiveServer（WASM なし）で backend 呼び出しはサーバ間。CORS を必要作業と誤診しない
6. **backend `UserStore` は in-memory**（再起動で登録消失）。オフライン/backend ダウン時の機能ゲート fail-safe 方針が未定義 → 要設計（kim 確認候補）
7. **`/models` は許可モデル 4 種のみ返す** → Proxy 経路でクライアントの `IsLikelyVisionModel` フィルタが二重になる UI 整合が未設計

### 9.4 環境の前提（すべて soft ブロッカー）
- 既定 Python 3.9.6 では backend が PEP604 構文で import 全滅 → `uv venv --python 3.11`（uv 導入済み）
- コミット済み `backend/.venv` は Parallels Linux 由来で壊れている → 再生成 or `.gitignore` 化
- 本番接続時のみ: 実 Google OAuth クライアント ID・同意画面・Cloud Run 配布 URL（**gc1 領域**）

> 詳細根拠（file:line）と検証ログは調査ワークフロー成果物に保持。本節は実装着手時の前提として参照すること。
