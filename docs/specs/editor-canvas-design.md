# 画像エディタ（Blazor/Canvas）詳細設計仕様書 — 項目1 / 決定2-A

- 作成: at1（アーキテクト/テクニカルレビュアー） / 2026-06-19
- 対象: capture-2ai（.NET 10 / MAUI Blazor Hybrid）Phase 3（項目1）
- 決定根拠: kim 承認済み「決定2 = 2-A（コア注釈セット）」
- 参照元（**仕様参照のみ・コード流用不可**）: greenshot_mac `src/Greenshot.Editor/Drawing/*`
- 後続: 本仕様を pg1/pg2 が実装、pt1/pt2 が検証。**ビルド/実機検証は kim Mac 側**（Linux ARM64 では MAUI ビルド不可）

> **隔離ルール**: greenshot_mac（WinForms `Greenshot.Editor`）は機能仕様の参照元としてのみ使用。
> コード・規約・パスを持ち込まず、Blazor/Canvas で**新規実装**する。本仕様の一次情報は
> capture-2ai の SKILL.md と既存サービス群。

---

## 0. スコープ（決定2-A）

矩形 / 楕円 / 矢印 / 線 / フリーハンド / テキスト / 採番ステップ / ハイライト / モザイク / トリミング
＋ Undo/Redo ＋ コピー / 保存。加えて項目2（キャプチャ後の自動エディタ起動, 既定 Off）との結線。

**非スコープ**: 図形の回転、グラデーション塗り、複数画像合成、クラウド保存、レイヤー UI（内部レイヤモデルは持つが UI 露出しない）。

---

## 1. アーキテクチャ

### 1.1 全体構成
```
Components/Pages/Editor.razor            ルート /editor。ツールバー・キャンバス・操作パネルの統括
 ├─ Editor.razor.cs (partial)            ツール状態・モデル・コマンド履歴（C# 側が真実の源）
 ├─ Editor.razor.css                     スコープCSS（ツールバー/カーソル/パネル）
 ├─ Components/Editor/AnnotationCanvas.razor   <canvas> 2枚＋pointer イベント受け口
 ├─ Components/Editor/ToolPalette.razor        ツール選択（左ツールバー）
 ├─ Components/Editor/PropertyBar.razor        選択ツールのプロパティ（色/線幅/フォント/モザイク粒度）
 └─ Components/Editor/ActionBar.razor          Undo/Redo/コピー/保存/OCRに送る/トリミング確定

Services/
 ├─ EditorSessionService.cs              キャプチャ画像(PNG byte[])を Home→Editor へ受け渡すシングルトン
 ├─ Editor/EditorDocument.cs             描画モデル（背景画像＋注釈リスト＋採番カウンタ）
 ├─ Editor/Annotations/*.cs              注釈オブジェクトモデル（後述 §3）
 ├─ Editor/Commands/*.cs                 Undo/Redo コマンド（§5）
 ├─ Editor/Geometry/CoordinateMapper.cs  表示座標↔画像画素座標の射影（**UIから切り出して core 化・単体テスト対象**）
 └─ Editor/EditorExportService.cs        PNG エクスポート（コピー/保存）の C# 側オーケストレーション

wwwroot/js/editor.js                     IJSRuntime から呼ぶ Canvas 描画ヘルパー（描画/合成/ピクセル化/PNG化）
```

### 1.2 描画方式の選定 — **HTML5 Canvas を採用**（SVG を退ける）

| 観点 | HTML5 Canvas（採用） | SVG（不採用） |
|---|---|---|
| モザイク（ピクセル化） | `drawImage` の縮小→拡大、または `getImageData`/`putImageData` で画素平均化が**自然かつ高速** | ラスタ処理が苦手。`<feMorphology>`等では greenshot 同等のブロック平均化が困難 |
| ハイライト（乗算合成） | `globalCompositeOperation='multiply'` で1行 | `mix-blend-mode` は可能だが PNG 書き出し時の合成再現が不安定 |
| 背景画像＋注釈の PNG 書き出し | キャンバスを `toBlob('image/png')` で**そのまま確定画像**にできる（コピー/保存/OCR と直結） | DOM→ラスタ化に `foreignObject`/外部ライブラリが必要で WebView 差が出る |
| 大量フリーハンド点の描画性能 | パスを一括 stroke、確定後は base へ焼き込み軽量 | ノード数増大で DOM が重くなる |
| ヒットテスト（選択/移動/リサイズ） | 自前計算が必要（モデル保持で対応） | DOM ネイティブで楽（唯一の SVG 優位点） |

**結論**: モザイク・ハイライト・PNG 確定書き出し・OCR への橋渡しという本機能の中核が**ラスタ処理**であり、Canvas が圧倒的に適合する。ヒットテストの自前実装コストは、注釈モデルを C# 側に保持する設計（§1.3）で吸収する。**採用 = HTML5 Canvas（2 レイヤ）**。

### 1.3 描画モデル（C# が真実の源 / JS は描画器）
- **オブジェクトモデルは C# 側（`EditorDocument`）が保持**。Blazor は状態・選択・履歴を管理し、`IJSRuntime` で `editor.js` に「このモデルを描け」と命じる。JS 側に永続状態を持たせない（Undo/Redo・テスト容易性のため）。
- **2 レイヤ Canvas**:
  - `baseCanvas`: 背景画像＋**確定済み**注釈を焼き込んだ層（再描画は全注釈の再ラスタ）。
  - `overlayCanvas`: ドラッグ中のプレビュー・選択ハンドル（アドーナ）を描く揮発層。確定で base に反映しクリア。
- **再描画戦略**: モデル変更時 `RenderAll(document)` を JS に投げ、base を全再描画。注釈数は実用上数十のため全再描画で十分（性能 PoC で確認、§10）。ドラッグ中は overlay のみ更新（base は据え置き）。
- **座標系**: モデルは**画像画素座標**で全注釈を保持。表示は aspect-fit でスケールするため `CoordinateMapper` が「表示(CSS)座標↔画像画素座標」を相互変換。pointer イベントの座標は必ず画素座標へ正規化してモデルに格納する（greenshot SKILL の「aspect-fit プレビュー座標→ソース画素境界の射影は最も回帰しやすい」教訓に従い core 化＋単体テスト）。

### 1.4 レイヤー/オブジェクトモデル
- `EditorDocument`:
  - `byte[] BackgroundPng` / `int ImageWidth, ImageHeight`（画素）
  - `List<Annotation> Annotations`（描画順 = リスト順。後の要素が前面）
  - `int StepCounter`（採番ステップの次番号, 既定 1 始まり）
  - `CropRect? PendingCrop`（トリミング確定前の選択）
- **z 順**は単純にリスト順。2-A では z 順変更 UI は出さない（非スコープ）が、モデルは index 操作可能に作り、将来拡張に備える。

---

## 2. ツール共通の操作仕様（選択/移動/リサイズ/削除）

### 2.1 ツールモード
`EditorTool` enum: `Select, Rectangle, Ellipse, Arrow, Line, Freehand, Text, Step, Highlight, Mosaic, Crop`。
- 描画系ツール: `pointerdown`→`move`→`up` で新規注釈を生成（drag で確定サイズ）。確定後**自動的に Select に戻すか否かは設定**（既定: 連続作図のためツール維持。`Select` で選択モード）。
- `Select`: 既存注釈の選択・移動・リサイズ・プロパティ変更・削除。

### 2.2 選択（Select）
- ヒットテスト: overlay 上の `pointerdown` 座標（→画素変換）を**リスト後方（前面）から**各注釈の `HitTest(px,py)` に問い合わせ、最初にヒットした注釈を選択。
- 選択中は overlay に**バウンディングボックス＋リサイズハンドル（8 点）**を描画（greenshot のアドーナ相当を自前実装）。

### 2.3 移動 / リサイズ
- 移動: ハンドル外の本体をドラッグ → `MoveCommand`（全座標を delta 平行移動）。
- リサイズ: 8 ハンドルのいずれかをドラッグ → `ResizeCommand`（対辺/対角を固定してバウンディングボックスを再計算、内部座標をスケール）。フリーハンドは点群をボックス比率でスケール。線/矢印は端点のみ。テキスト/採番ステップは等比のみ（フォントサイズ連動）。
- ドラッグ中は overlay プレビュー、`pointerup` で 1 コマンドとして履歴へ push（§5）。

### 2.4 削除
- 選択中に `Delete`/`Backspace` または ActionBar の削除 → `RemoveCommand`。採番ステップ削除時は**後続番号を詰めて再採番**（§6）。

### 2.5 キーボード/ポインタ
- `Ctrl/Cmd+Z`=Undo, `Ctrl/Cmd+Shift+Z`（または `Ctrl+Y`）=Redo, `Delete/Backspace`=削除, `Esc`=作図キャンセル/選択解除, `Enter`=テキスト確定/トリミング確定。
- **Pointer Events**（`pointerdown/move/up`）で実装し、マウス・トラックパッド・タッチを一元処理。`touch-action: none` でスクロール干渉を抑止。

---

## 3. 各注釈ツールのデータモデル

基底:
```csharp
public abstract class Annotation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public AnnotationKind Kind { get; }
    public string StrokeColor { get; set; } = "#E53935"; // 既定 赤
    public int StrokeWidth { get; set; } = 3;
    public bool Shadow { get; set; } = false;
    public abstract bool HitTest(double px, double py); // 画素座標
    public abstract void Translate(double dx, double dy);
    public abstract void ResizeTo(BoundingBox newBox);
    public abstract BoundingBox Bounds { get; }
}
```

| ツール | クラス | 主フィールド | 操作仕様の要点 |
|---|---|---|---|
| 矩形 | `RectangleAnnotation` | `BoundingBox Box`, `FillColor?`（任意・既定透明） | drag で対角。HitTest=枠線近傍 or 塗り内部 |
| 楕円 | `EllipseAnnotation` | `BoundingBox Box`, `FillColor?` | 楕円式でヒット判定 |
| 線 | `LineAnnotation` | `Point Start, End` | 端点ドラッグでリサイズ。HitTest=線分距離 ≤ StrokeWidth+許容 |
| 矢印 | `ArrowAnnotation : LineAnnotation` | ＋`ArrowHeads`(start/end/both) | 線＋矢じり（三角）を End に描画 |
| フリーハンド | `FreehandAnnotation` | `List<Point> Points`（画素, 間引き済み） | move 中に点追加。確定後はポリライン。リサイズは点群スケール |
| テキスト | `TextAnnotation` | `Point Origin`, `string Text`, `string FontFamily`, `double FontSizePx`, `FillColor?`(背景) | ダブルクリック/作成時にインライン編集（後述 §3.1） |
| 採番ステップ | `StepAnnotation` | `Point Center`, `double Radius`, `int Number`(自動), `FillColor`(既定 DarkRed), `TextColor`(既定 White) | クリックで配置・自動採番（§6） |
| ハイライト | `HighlightAnnotation` | `BoundingBox Box`, `string HighlightColor`(既定 #FFEB3B) | 乗算合成の半透明矩形（§7） |
| モザイク | `MosaicAnnotation` | `BoundingBox Box`, `int PixelSize`(既定 8) | 矩形領域をピクセル化（§7） |
| トリミング | `CropRect`（注釈ではなく文書操作） | `BoundingBox Box` | 確定で背景画像を切り出し全注釈を平行移動（§8） |

補助型: `Point(double X, double Y)`, `BoundingBox(double X, double Y, double W, double H)`（すべて画素座標）。色は CSS カラー文字列で保持（JS へそのまま渡す）。

### 3.1 テキスト編集
- テキストツールでクリック → その位置に**HTML の編集オーバーレイ（`<textarea>` を overlay 上に絶対配置）**を出し、入力中は DOM 編集、確定（Enter/フォーカスアウト）で `TextAnnotation` 化し Canvas へ焼き込む。
- フォント: 既定サンセリフ（`FontFamily.GenericSansSerif` 相当 = `system-ui, sans-serif`）。サイズはプロパティバーで pt 指定（画素換算）。色は StrokeColor を流用。

---

## 4. プロパティバー（PropertyBar）
- 選択中ツール／選択中注釈に応じて表示項目を出し分け:
  - 共通: 線色、線幅（1–20px スライダ）、（図形系）塗り色 ON/OFF。
  - テキスト/採番: フォントサイズ、文字色。
  - ハイライト: ハイライト色（黄/緑/赤/青のプリセット＋任意色）。
  - モザイク: 粒度 `PixelSize`（4/8/16/24 のプリセット＋スライダ, 最小 2）。
- プロパティ変更も `ChangePropertyCommand` として履歴に積む（連続スライダ操作は確定時に 1 コマンドへ集約）。

---

## 5. Undo/Redo（コマンド履歴設計）

### 5.1 方式 — コマンド（Command）パターン
greenshot は `IMemento`（スナップショット）方式だが、**本実装はコマンド方式を採用**する。注釈は数十規模で各操作の差分が小さく、コマンドの `Do/Undo` の方が**メモリ効率・テスト容易性**に優れる（背景画像 byte[] を毎回スナップショットするのは重い）。

```csharp
public interface IEditorCommand
{
    void Apply(EditorDocument doc);   // Redo もこれ
    void Revert(EditorDocument doc);  // Undo
    string Label { get; }             // UIヒント/テスト用
}
```
コマンド一覧: `AddAnnotationCommand` / `RemoveAnnotationCommand` / `MoveCommand` / `ResizeCommand` / `ChangePropertyCommand` / `EditTextCommand` / `CropCommand` / `ReStepCommand`(採番詰め)。

### 5.2 履歴スタック
```csharp
public sealed class CommandHistory
{
    private readonly Stack<IEditorCommand> _undo = new();
    private readonly Stack<IEditorCommand> _redo = new();
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public void Push(IEditorCommand cmd, EditorDocument doc){ cmd.Apply(doc); _undo.Push(cmd); _redo.Clear(); }
    public void Undo(EditorDocument doc){ if(_undo.TryPop(out var c)){ c.Revert(doc); _redo.Push(c);} }
    public void Redo(EditorDocument doc){ if(_redo.TryPop(out var c)){ c.Apply(doc); _undo.Push(c);} }
}
```
- **不変条件（pt1 で検証）**: 任意のコマンド列に対し `Apply`→`Revert` で文書が元状態に戻る（注釈数・各注釈の座標/プロパティが一致）。`Push` で redo がクリアされる。
- **トリミング（`CropCommand`）の Undo**: 背景画像の切り出し前 PNG 参照と注釈の平行移動量を保持して復元（背景は切り出し前 byte[] を Revert 用に退避。1 操作分のみなのでメモリ許容）。
- 履歴上限: 既定 100 コマンド（古いものから破棄）。

---

## 6. 採番ステップ（自動連番）

- `StepAnnotation.Number` は配置時に `EditorDocument.StepCounter++` を割り当て（既定 1 始まり）。
- **削除時の再採番**: ある番号の採番ステップを削除したら、残りの `StepAnnotation` を配置順（または作成時刻順）で 1..N に振り直す `ReStepCommand` を発行。Undo で番号も復元。
- 描画: 円（既定 DarkRed 塗り・White 文字）に番号を中央寄せ。半径は既定 15px（直径 30px, greenshot `DefaultSize` 準拠）。フォントサイズは半径から自動算出（円内に収まるよう ~0.7 係数）。
- クリック配置はポインタ中心に円中心を合わせる（greenshot `HandleMouseDown` の中央寄せ挙動に倣う）。

---

## 7. モザイク（ピクセル化）とハイライトの実装方式

### 7.1 モザイク
- **方式（推奨・高速）**: 対象矩形を `editor.js` で **(1) 一時 canvas に等倍コピー → (2) `imageSmoothingEnabled=false` で `1/PixelSize` に縮小描画 → (3) 同倍率で元サイズへ拡大描画** することでブロック平均化（ピクセル化）を再現。greenshot `PixelizationFilter` のブロック平均と視覚的に同等で、画素ループより大幅に高速。
- 代替（厳密平均が要る場合）: `getImageData`→ブロック平均→`putImageData`。性能 PoC で(1)-(3)が十分なら採用、必要時のみ切替。
- `PixelSize<=1` または矩形が空なら無処理。モザイクは**背景＋下層注釈を含めた確定ピクセルに対して適用**（モザイク注釈描画時点の base を読み取る）。Undo は `RemoveAnnotationCommand` で領域を再描画して戻す。

### 7.2 ハイライト
- **方式**: `globalCompositeOperation='multiply'` で半透明のハイライト色矩形を base に合成（蛍光ペン効果）。乗算合成により下地の文字を残しつつ着色。
- 既定色 `#FFEB3B`（黄）。透明度はプリセット色に内包（例 alpha 0.4）。複数重ねは乗算で自然に濃くなる。
- 確定書き出し時も同じ合成順で base に焼き込むため、コピー/保存/OCR で見た目が一致。

### 7.3 焼き込み順序（重要）
注釈は**リスト順に base へ描画**。モザイク/ハイライトは「自分より前（下）にある背景＋注釈」を対象に合成されるため、リスト順 = z 順が見た目を決める。OCR に送る画像も同じ確定 base を使う。

---

## 8. トリミング
- Crop ツールで矩形選択 → overlay に選択枠＋外側マスク（暗転）表示 → ActionBar「トリミング確定」or `Enter`。
- 確定（`CropCommand.Apply`）: 背景 PNG を選択矩形で切り出して新 `BackgroundPng`/`ImageWidth/Height` に置換。全注釈座標を `(-cropX, -cropY)` 平行移動し、新画像外にはみ出す注釈はクリップ（座標は保持しつつ表示・書き出しは新キャンバス境界でクリップ）。
- Undo: 切り出し前 PNG と平行移動量を退避し復元。
- 切り出しは `editor.js`（`drawImage` の sx,sy,sw,sh）で実施し、C# へ新 PNG を返す。

---

## 9. 画像の入出力

### 9.1 キャプチャ画像の読み込み（Home→Editor）
- **課題**: 現状 `CaptureWorkflowService.RunAsync` は PNG を内部消費（クリップボード＋履歴）し、`CaptureOutcome` に **PNG を露出していない**。エディタに画像を渡す経路が必要。
- **設計**: `EditorSessionService`（シングルトン, in-memory）を新設し、`byte[]? PendingImagePng` を保持。
  - 起動経路 A（明示）: Home/History から「編集」操作 → `EditorSessionService.Load(png)` → `/editor` へ遷移。History からは `HistoryService.GetImagePath` で読み込み可能（既存資産を活用）。
  - 起動経路 B（自動・項目2）: §11 参照。
- `Editor.razor` の `OnInitializedAsync` で `EditorSessionService.PendingImagePng` を取り出し `EditorDocument` を構築。空なら「画像がありません」を表示し Home へ誘導。

### 9.2 コピー（クリップボード）
- 確定 base canvas を `toBlob('image/png')` → byte[] を C# へ → 既存 **`IImageClipboardService.SetImageAsync(png)`** で OS クリップボードへ（Win=DataPackage / mac=UIPasteboard、実装済み）。
- 二重履歴登録の抑止が必要なら `IClipboardMonitor.MarkImageSeen/Pause` を `CaptureWorkflowService` と同パターンで適用（pg 実装時に結線）。

### 9.3 保存（ファイル）
- 確定 PNG を `FileSaver`（MAUI Community Toolkit）またはプラットフォーム保存ダイアログで保存。MVP は `FileSystem.AppDataDirectory` 配下＋共有シート/保存ダイアログ。**保存ダイアログの方式は Mac/Windows 差があるため pg 実装時に確認**（§12）。

### 9.4 OCR へ送る導線（項目4 連携）
- ActionBar「OCR に送る」: 確定 PNG を **`IOcrBackend`（ADR-0001 確定後）経由**で OCR（移行前は `OpenAIOcrService.ExtractTextAsync`）。結果テキストはクリップボードコピー＋（任意）翻訳。
- **未登録/オフライン時**: ADR-0001 §6-5 のとおり「OCR に送る」ボタンのみ無効化（編集・コピー・保存は可）。`GET /me` の `ocrEnabled` とネットワーク到達性でゲート。
- **kim 確認要**（IMPLEMENTATION_PLAN §8）: 「OCR に送る」導線の要否自体は kim 確認事項。実装は導線を用意しつつ、不要なら feature flag で隠せるようにする。

---

## 10. 人間工学的 UI 設計の方針

kim 要件「greenshot と同一にする必要はないが使いやすく再設計」。基本方針:
- 既存 `wwwroot/app.css` のトークン・Bootstrap に整合。アイコンは既存 `bi`（Bootstrap Icons）系を流用。
- 主要操作（作図→プロパティ調整→Undo/コピー）を**最短動線**に。誤操作からの復帰（Undo/Esc）を常時可能に。
- アクセシビリティ: 各ツールに `aria-label`、キーボード操作対応、選択中ツールの視覚的強調。
- Mac/Windows でショートカット表記を出し分け（Cmd/Ctrl）。

### 10.1 【kim 確認要】ツールバー配置パラダイム（3 案 + 推奨）
> デザインパターンの根幹選択のため**確定せず kim 確認**。

| 案 | 配置 | 長所 | 短所 |
|---|---|---|---|
| **A（推奨）** | **左=縦ツールパレット＋上=コンテキストプロパティバー＋下=アクションバー** | 役割分離が明快。プロパティが選択ツールに追従し迷わない。広い画面で破綻しにくい | 3 領域で中央キャンバスがやや狭い |
| B | 上部単一ツールバー（ツール＋プロパティ＋アクションを一列）＋下部ステータス | キャンバス面積最大。シンプル | 項目が多く横溢れ。狭幅で破綻しやすい |
| C | フローティングツールバー（キャンバス上に重畳, greenshot 風） | キャンバス没入感。参照元に近い | 重なりで対象が隠れる。タッチ/小画面で扱いにくい |

**推奨 = 案 A**。理由: 2-A は 11 ツール＋プロパティ＋アクションと項目が多く、役割分離（ツール/プロパティ/アクション）が学習コストと誤操作を最小化する。レスポンシブで狭幅時は左パレットをアイコンのみ／上下バーを折り返す。**kim 確認を経て確定**。

### 10.2 既定動作の論点（軽微・推奨で進行可、kim 異議あれば変更）
- 作図確定後にツールを維持（連続作図）。Select は明示切替。
- 既定線色=赤・線幅=3px・モザイク粒度=8・ハイライト=黄。

---

## 11. 項目2（自動エディタ起動）との結線方針

- 設定 `SettingsService.AutoLaunchEditorAfterCapture`（bool, 既定 false）は**実装済み**。
- 結線点: キャプチャ完了直後。**ただし現状 `CaptureWorkflowService` は PNG を `CaptureOutcome` で返していない**ため、いずれかで PNG をエディタへ渡す:
  - **推奨案**: `CaptureOutcome` に `byte[]? CapturedPng` を**追加**（後方互換: 既存呼び出しは無視可能）。`AutoOcr` オフ（画像のみ）／オンの双方で PNG を保持して返す。Home がキャプチャ成功時に `AutoLaunchEditorAfterCapture` を見て `EditorSessionService.Load(png)`→`Shell.RequestNavigate("/editor")`。
  - 代替案: 直近キャプチャを `EditorSessionService` がキャプチャフロー内で受け取る（`CaptureWorkflowService` に `EditorSessionService` を注入）。Home を介さず疎結合だが責務がやや増える。
- **既定 Off のため、結線するまで及び Off の間は既存挙動に影響なし**。自動起動時は通常どおりクリップボードコピー・履歴保存は行ったうえで、追加でエディタを開く（コピー結果を失わない）。
- 自動起動 ON かつ `AutoOcr` ON の順序: 「キャプチャ→OCR/コピー完了→エディタ起動」。エディタ側で再編集後に「OCR に送る」で再 OCR 可能（任意）。

---

## 12. テスト観点

### 12.1 pt1（単体・ロジック core）
- `CoordinateMapper`: 表示↔画素の往復一致、aspect-fit スケール、端数丸め、矩形射影（**最重要・回帰しやすい**）。
- `CommandHistory`: 各コマンドの `Apply`/`Revert` 不変条件、Undo/Redo 列、`Push` で redo クリア、上限破棄。
- 採番: 連番割当、削除時 `ReStepCommand` の詰め、Undo で番号復元。
- 注釈モデル: `HitTest`/`Translate`/`ResizeTo`/`Bounds` の境界値。線分距離・楕円内外判定。
- トリミング: crop 矩形→新画像サイズ・注釈平行移動の射影、はみ出しクリップ。
- （項目4 連携）「OCR に送る」: `IOcrBackend` モックで送信ペイロード・未登録/オフライン時の無効化。

### 12.2 pt2（画面 E2E）
- 各ツールで描画→Undo→Redo→コピー/保存が成功するシナリオ。
- モザイク/ハイライトの見た目（スナップショット目視）。
- テキスト入力オーバーレイの確定/キャンセル。
- 採番ステップの連番表示・削除再採番。
- 自動起動（項目2 ON）でキャプチャ後に `/editor` が開く／OFF で開かない。
- 未登録/オフラインで「OCR に送る」のみ無効・他は操作可。

---

## 13. Mac / Windows 差で注意すべき点

| 項目 | Windows | macOS (Catalyst) | 対応 |
|---|---|---|---|
| クリップボード画像書き込み | `DataPackage`/`SetBitmap`（実装済） | `UIPasteboard.General.Image`（実装済） | 既存 `IImageClipboardService` を流用。差は吸収済み |
| ショートカット表記 | Ctrl | Cmd | UI で出し分け。pointer/key は WebView 共通だが修飾キー検出に注意 |
| 保存ダイアログ | 標準保存ダイアログ | 共有シート/保存パネル | `FileSaver` 等で抽象化。**pg 実装時に Mac 実機確認** |
| Canvas 性能 | Edge WebView2 | WKWebView | 大画像のモザイク/再描画は WKWebView の方が遅い場合あり。PoC で確認（§14） |
| SecureStorage（項目4 トークン） | DPAPI | キーチェーン（ad-hoc 署名で不安定） | 既存 `UsingPlaintextFallback` パターンを踏襲 |
| タッチ/トラックパッド | — | トラックパッドのジェスチャ干渉 | `touch-action:none`・pointer events で統一 |

---

## 14. 実装の分割（pg 展開単位）と PoC ゲート

IMPLEMENTATION_PLAN §Phase 3 のサブフェーズに準拠:
- **3a 土台**: `/editor` ページ・2 レイヤ Canvas・`EditorSessionService`・`CoordinateMapper`・画像読込。
- **3a-PoC（ゲート）**: 「土台＋矩形 1 つ＋コピー」を **kim Mac 実機**で確認。Blazor↔JS 往復コスト・WebView Canvas 性能・クリップボード書き込みを先に確証してから 3b へ。
- **3b 基本図形**: 矩形/楕円/線/矢印/フリーハンド＋色/線幅。
- **3c テキスト/採番ステップ**。
- **3d ハイライト/モザイク**（§7）。
- **3e トリミング**（§8）。
- **3f Undo/Redo（§5）＋コピー/保存（§9）**。
- **3g 項目2 結線**（§11, `CaptureOutcome` 拡張含む）。

---

## 15. kim 確認が必要な論点（まとめ）
1. **ツールバー配置パラダイム**（§10.1）: 案 A/B/C の 3 案、**推奨 = A**。確定要。
2. **「OCR に送る」導線の要否**（§9.4, IMPLEMENTATION_PLAN §8）: 実装は用意しつつ feature flag で隠せる前提。
3. （軽微）既定動作（§10.2）: 推奨で進行可、異議あれば変更。

## 16. 後続アクション（実装委任の振り分けは報告書 su1 要請事項に記載）
- pg1/pg2 が 3a〜3g を実装、pt1/pt2 が §12 を検証、pd1 が UI（§10）の仕上げ。kim Mac が 3a-PoC 以降の実機検証。
