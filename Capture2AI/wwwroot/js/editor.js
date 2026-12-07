// 画像エディタ Canvas 描画ヘルパー（設計仕様 §1.1 / §1.2 / §1.3 / §9.2）
//
// 役割: IJSRuntime から呼ばれる「描画器」。状態は持たず、C# 側（EditorDocument）が
// 真実の源。2 レイヤ構成:
//   - baseCanvas:    背景画像＋確定済み注釈を焼き込む層（RenderAll で全再描画）。
//   - overlayCanvas: ドラッグ中プレビュー・選択ハンドルを描く揮発層（確定で base に反映しクリア）。
//
// 決定2-A 全ツール対応: 矩形/楕円/線/矢印/フリーハンド/テキスト/採番ステップ/
// ハイライト/モザイク/トリミング。

window.c2aiEditor = (function () {
    "use strict";

    const state = {
        baseCanvas: null,
        overlayCanvas: null,
        baseCtx: null,
        overlayCtx: null,
        bgImage: null,
        imageWidth: 0,
        imageHeight: 0,
        dotNetRef: null,
        pointerActive: false,
        zoom: 1,        // 表示拡大率（ステージのレイアウトサイズで表現）
        wrap: null,     // スクロール容器(.editor-canvas-wrap)
        stage: null,    // サイズ可変の内容(.editor-canvas-stage)
        root: null,     // エディタ全体(.editor-root)
        fitScale: 1,    // zoom=1 でのアスペクトフィット倍率
        handActive: false,  // Hand ツール選択中
        spaceHeld: false,   // Space 押下中の一時 Hand
        panning: false,     // Hand ドラッグ中
        panStart: null,
        pointerOverWrap: false,
        resizeObserver: null,
        _onKeyDown: null,
        _onKeyUp: null,
        _onWindowBlur: null,
        _onWrapEnter: null,
        _onWrapLeave: null,
        _keyTarget: null,
        // 画像レイヤー（要望1/2: クリップボード別画像をレイヤーとして追加・サイズ調整・消しゴム）。
        // 方式A（ラスタライズ）: レイヤーは独立 canvas にピクセルを保持し、確定で背景へ焼き込む。
        layer: null,
        // 単一選択中の注釈外接矩形（ホバー時の角リサイズカーソル判定に使用）。
        selectionBox: null,
        hoverResizeCursor: "",
        activeResizeCursor: "",
    };

    // レイヤー編集の操作種別。
    const LAYER_NONE = 0, LAYER_MOVE = 1, LAYER_RESIZE = 2, LAYER_ERASE = 3;

    // ズーム＝ステージ(レイアウト)サイズで表現する。CSS transform はレイアウトに影響せず
    // スクロールバーを出せないため、ステージの width/height(px) を変えてラップの overflow:auto に
    // スクロールさせる。内部解像度(canvas.width/height)は据え置きで、canvas は CSS で 100% フィット。
    // toPixel/toDisplay は getBoundingClientRect ベースのため、この方式でも自動で整合する。

    // zoom=1 でラップにアスペクトフィットする倍率（拡大はしない）。
    function computeFitScale() {
        if (!state.wrap || !state.imageWidth || !state.imageHeight) return 1;
        const cw = state.wrap.clientWidth;
        const ch = state.wrap.clientHeight;
        if (cw <= 0 || ch <= 0) return 1;
        return Math.min(1, cw / state.imageWidth, ch / state.imageHeight);
    }

    function scrollCenterRatio() {
        const w = state.wrap;
        if (!w || w.scrollWidth <= 0 || w.scrollHeight <= 0) return { x: 0.5, y: 0.5 };
        return {
            x: (w.scrollLeft + w.clientWidth / 2) / w.scrollWidth,
            y: (w.scrollTop + w.clientHeight / 2) / w.scrollHeight,
        };
    }

    function restoreScrollCenter(ratio) {
        const w = state.wrap;
        if (!w || !ratio) return;
        w.scrollLeft = Math.max(0, ratio.x * w.scrollWidth - w.clientWidth / 2);
        w.scrollTop = Math.max(0, ratio.y * w.scrollHeight - w.clientHeight / 2);
    }

    function isScrollable() {
        const w = state.wrap;
        if (!w) return false;
        return (w.scrollWidth - w.clientWidth > 1) || (w.scrollHeight - w.clientHeight > 1);
    }

    function notifyScrollable() {
        if (state.dotNetRef) {
            state.dotNetRef.invokeMethodAsync("OnScrollableChanged", isScrollable());
        }
    }

    // ステージのサイズを (画像 × フィット倍率 × zoom) に設定し、ズーム前の中心を維持する。
    function applyStageSize() {
        if (!state.stage || !state.wrap) return;
        const before = scrollCenterRatio();
        state.fitScale = computeFitScale();
        const w = state.imageWidth * state.fitScale * state.zoom;
        const h = state.imageHeight * state.fitScale * state.zoom;
        state.stage.style.width = w + "px";
        state.stage.style.height = h + "px";
        restoreScrollCenter(before);
        notifyScrollable();
    }

    function setZoom(z) {
        state.zoom = Math.max(0.2, Math.min(8, z));
        applyStageSize();
        // ズームボタン等にフォーカスが残ると直後の Space キーがボタン再押下になるため解除する。
        const active = document.activeElement;
        if (active && active.tagName === "BUTTON" && state.root && state.root.contains(active)) {
            active.blur();
        }
        return state.zoom;
    }

    function zoomBy(factor) {
        return setZoom(state.zoom * factor);
    }

    function getScrollRatio() {
        return scrollCenterRatio();
    }

    function setScrollRatio(x, y) {
        if (typeof x === "number" && typeof y === "number") {
            restoreScrollCenter({ x, y });
        }
    }

    function resetZoom() {
        state.zoom = 1;
        applyStageSize();
        if (state.wrap) { state.wrap.scrollLeft = 0; state.wrap.scrollTop = 0; }
        const active = document.activeElement;
        if (active && active.tagName === "BUTTON" && state.root && state.root.contains(active)) {
            active.blur();
        }
        notifyScrollable();
        return 1;
    }

    // Hand パン: ラップを直接スクロールする（dx,dy はポインタ移動量）。
    function panBy(dx, dy) {
        if (!state.wrap) return;
        state.wrap.scrollLeft -= dx;
        state.wrap.scrollTop -= dy;
    }

    // Hand ツールの ON/OFF（C# のツールバーから）。
    function setHandMode(active) {
        state.handActive = !!active;
        updateCursor();
    }

    // 現在のモードに応じてカーソルを更新する（grab/grabbing/リサイズ矢印/既定の crosshair）。
    // Space 押下中はキャンバス上の余白やエディタ全体でも即座に手のひらカーソルへ切り替える。
    function updateCursor() {
        const handMode = state.handActive || state.spaceHeld;
        let overlayCursor = "";
        if (handMode) {
            overlayCursor = state.panning ? "grabbing" : "grab";
        } else if (state.activeResizeCursor) {
            overlayCursor = state.activeResizeCursor;
        } else if (state.hoverResizeCursor) {
            overlayCursor = state.hoverResizeCursor;
        }
        if (state.overlayCanvas) {
            state.overlayCanvas.style.cursor = overlayCursor;
        }
        if (state.wrap) {
            state.wrap.style.cursor = handMode ? overlayCursor : "";
        }
        if (state.root) {
            state.root.style.cursor = state.spaceHeld ? overlayCursor : "";
        }
    }

    // 選択枠の四隅ハンドル判定（0=左上 1=右上 2=左下 3=右下、-1=非ヒット）。
    // C# の ResizeHelper.HitCornerHandle と同一計算でホバー時カーソルと掴み判定を一致させる。
    function hitSelectionCorner(px, py) {
        const b = state.selectionBox;
        if (!b) return -1;
        const scale = displayScale();
        const aw = Math.abs(b.w);
        const ah = Math.abs(b.h);
        const effectiveSide = (aw >= 1 && ah >= 1) ? Math.min(aw, ah) : Math.max(aw, ah);
        const tol = Math.min(12.0 / scale, Math.max(4.0, effectiveSide / 3.0));
        const corners = [
            [b.x, b.y],
            [b.x + b.w, b.y],
            [b.x, b.y + b.h],
            [b.x + b.w, b.y + b.h],
        ];
        for (let i = 0; i < corners.length; i++) {
            if (Math.abs(px - corners[i][0]) <= tol && Math.abs(py - corners[i][1]) <= tol) {
                return i;
            }
        }
        return -1;
    }

    function cornerCursor(handle, box) {
        if (handle < 0) return "";
        if (box) {
            if (Math.abs(box.h) < 1 && Math.abs(box.w) >= 1) return "ew-resize";
            if (Math.abs(box.w) < 1 && Math.abs(box.h) >= 1) return "ns-resize";
        }
        return (handle === 0 || handle === 3) ? "nwse-resize" : "nesw-resize";
    }

    function updateHoverCursor(p) {
        let next = "";
        if (!state.handActive && !state.spaceHeld) {
            if (state.layer) {
                if (state.layer.mode === "transform") {
                    const lh = hitLayerHandle(state.layer, p.x, p.y);
                    if (lh >= 0) {
                        next = cornerCursor(lh, state.layer);
                    } else if (insideLayer(state.layer, p.x, p.y)) {
                        next = "move";
                    }
                }
            } else if (state.selectionBox) {
                const corner = hitSelectionCorner(p.x, p.y);
                if (corner >= 0) {
                    next = cornerCursor(corner, state.selectionBox);
                }
            }
        }
        if (next !== state.hoverResizeCursor) {
            state.hoverResizeCursor = next;
            updateCursor();
        }
    }

    // テキスト入力要素（注釈テキスト・タブ名変更など）では Space を通常の文字入力として扱う。
    function isTextInputTarget(el) {
        if (!el) return false;
        const tag = el.tagName;
        return tag === "TEXTAREA" || tag === "INPUT" || tag === "SELECT" || el.isContentEditable;
    }

    // Space 押下中だけ一時的に Hand モードにする（Photoshop 風）。
    // window で購読し、キャンバス未フォーカス時やツール切替直後でも即座に手のひらカーソルへ切り替わるようにする。
    function attachKeyHandlers() {
        const wrap = state.wrap;
        if (!wrap) return;
        wrap.tabIndex = -1; // プログラム的にフォーカス可能に（キャンバスクリックで focus する）
        state._keyTarget = wrap;

        state._onWrapEnter = () => { state.pointerOverWrap = true; };
        state._onWrapLeave = () => { state.pointerOverWrap = false; };
        wrap.addEventListener("pointerenter", state._onWrapEnter);
        wrap.addEventListener("pointerleave", state._onWrapLeave);

        state._onKeyDown = (ev) => {
            if (!state.dotNetRef) return;
            if (ev.code === "Space") {
                if (isTextInputTarget(ev.target)) return;
                if (ev.target && ev.target.closest && ev.target.closest(".editor-modal-backdrop")) return;
                const tag = ev.target ? ev.target.tagName : "";
                if ((tag === "BUTTON" || tag === "A") && state.root && !state.root.contains(ev.target) && !state.pointerOverWrap) return;
                ev.preventDefault(); // スペースによるスクロール/ボタン誤作動を抑止
                if (!state.spaceHeld) {
                    state.spaceHeld = true;
                    updateCursor();
                }
            }
        };
        state._onKeyUp = (ev) => {
            if (ev.code === "Space") {
                if (state.spaceHeld || state.panning) {
                    state.spaceHeld = false;
                    state.panning = false;
                    updateCursor();
                }
            }
        };
        state._onWindowBlur = () => {
            if (state.spaceHeld || state.panning) {
                state.spaceHeld = false;
                state.panning = false;
                updateCursor();
            }
        };
        window.addEventListener("keydown", state._onKeyDown);
        window.addEventListener("keyup", state._onKeyUp);
        window.addEventListener("blur", state._onWindowBlur);
    }

    // コンテナ/ウィンドウのリサイズでフィット倍率が変わるため、ステージサイズを追従させる。
    function attachResizeObserver() {
        if (!state.wrap || typeof ResizeObserver === "undefined") return;
        state.resizeObserver = new ResizeObserver(() => applyStageSize());
        state.resizeObserver.observe(state.wrap);
    }

    function sizeCanvases() {
        for (const c of [state.baseCanvas, state.overlayCanvas]) {
            c.width = state.imageWidth;
            c.height = state.imageHeight;
        }
    }

    async function init(baseCanvasId, overlayCanvasId, pngBase64, dotNetRef) {
        // 既存のイベントリスナー・ResizeObserver が残っていれば先に解放する（タブ切替時の二重登録防止）
        if (state.overlayCanvas || state._keyTarget || state.resizeObserver) {
            dispose();
        }
        state.baseCanvas = document.getElementById(baseCanvasId);
        state.overlayCanvas = document.getElementById(overlayCanvasId);
        if (!state.baseCanvas || !state.overlayCanvas) {
            throw new Error("editor canvases not found: " + baseCanvasId + "/" + overlayCanvasId);
        }
        state.baseCtx = state.baseCanvas.getContext("2d");
        state.overlayCtx = state.overlayCanvas.getContext("2d");
        state.dotNetRef = dotNetRef;
        state.zoom = 1;
        state.fitScale = 1;

        const img = await loadImage("data:image/png;base64," + pngBase64);
        state.bgImage = img;
        state.imageWidth = img.naturalWidth;
        state.imageHeight = img.naturalHeight;
        sizeCanvases();

        // スクロール容器(.editor-canvas-wrap)とサイズ可変ステージ(.editor-canvas-stage)を導出。
        state.stage = state.overlayCanvas.parentElement;
        state.wrap = state.stage ? state.stage.parentElement : null;
        state.root = state.wrap ? state.wrap.closest(".editor-root") : null;

        attachPointerHandlers();
        attachKeyHandlers();
        attachResizeObserver();
        renderAll({ annotations: [] });
        applyStageSize();

        return { width: state.imageWidth, height: state.imageHeight };
    }

    function loadImage(src) {
        return new Promise((resolve, reject) => {
            const img = new Image();
            img.onload = () => resolve(img);
            img.onerror = () => reject(new Error("failed to load background image"));
            img.src = src;
        });
    }

    function toPixel(ev) {
        const rect = state.overlayCanvas.getBoundingClientRect();
        const scaleX = state.imageWidth / rect.width;
        const scaleY = state.imageHeight / rect.height;
        let px = (ev.clientX - rect.left) * scaleX;
        let py = (ev.clientY - rect.top) * scaleY;
        px = Math.max(0, Math.min(state.imageWidth, px));
        py = Math.max(0, Math.min(state.imageHeight, py));
        return { x: px, y: py };
    }

    function attachPointerHandlers() {
        const c = state.overlayCanvas;
        c.style.touchAction = "none";

        // 右クリック選択でブラウザ標準のコンテキストメニューが出ないように抑止する。
        c.addEventListener("contextmenu", (ev) => {
            ev.preventDefault();
        });

        c.addEventListener("pointerdown", (ev) => {
            if (!state.dotNetRef) return;
            // キャンバス操作開始時にラップへフォーカスを移し、以降の Space パンを有効化する
            // （ボタン等にフォーカスが残っていると Space がそちらに奪われるため）。
            if (state.wrap) { try { state.wrap.focus({ preventScroll: true }); } catch { } }
            // 右クリック: 注釈オブジェクト上の場合は選択（Shift 併用で複数選択）。
            if (ev.button === 2) {
                if (state.layer) {
                    ev.preventDefault();
                    return;
                }
                const p = toPixel(ev);
                state.dotNetRef.invokeMethodAsync("OnRightClick", p.x, p.y, ev.shiftKey);
                ev.preventDefault();
                return;
            }
            if (ev.button !== 0) return;
            // Hand パン（Hand ツール or Space 押下中）はスクロールに割り当て、描画/レイヤーへ渡さない。
            if (state.handActive || state.spaceHeld) {
                state.panning = true;
                c.setPointerCapture(ev.pointerId);
                state.panStart = {
                    x: ev.clientX, y: ev.clientY,
                    sl: state.wrap ? state.wrap.scrollLeft : 0,
                    st: state.wrap ? state.wrap.scrollTop : 0,
                };
                updateCursor();
                ev.preventDefault();
                return;
            }
            // レイヤー編集中は JS 内で完結（C# へは転送しない）。
            if (state.layer) {
                c.setPointerCapture(ev.pointerId);
                layerPointerDown(toPixel(ev), ev);
                ev.preventDefault();
                return;
            }
            state.pointerActive = true;
            c.setPointerCapture(ev.pointerId);
            const p = toPixel(ev);
            if (!ev.shiftKey && state.selectionBox) {
                const corner = hitSelectionCorner(p.x, p.y);
                if (corner >= 0) {
                    state.activeResizeCursor = cornerCursor(corner, state.selectionBox);
                    updateCursor();
                }
            }
            state.dotNetRef.invokeMethodAsync("OnPointerDown", p.x, p.y, ev.shiftKey);
            ev.preventDefault();
        });
        c.addEventListener("pointermove", (ev) => {
            if (!state.dotNetRef) return;
            if (state.panning) {
                if (state.wrap && state.panStart) {
                    state.wrap.scrollLeft = state.panStart.sl - (ev.clientX - state.panStart.x);
                    state.wrap.scrollTop = state.panStart.st - (ev.clientY - state.panStart.y);
                }
                ev.preventDefault();
                return;
            }
            if (state.layer) {
                const lp = toPixel(ev);
                if (state.layer.action === LAYER_NONE) {
                    updateHoverCursor(lp);
                    return;
                }
                layerPointerMove(lp, ev);
                ev.preventDefault();
                return;
            }
            const p = toPixel(ev);
            if (!state.pointerActive) {
                updateHoverCursor(p);
                return;
            }
            state.dotNetRef.invokeMethodAsync("OnPointerMove", p.x, p.y, ev.shiftKey);
            ev.preventDefault();
        });
        const endHandler = (ev) => {
            if (!state.dotNetRef) return;
            if (state.panning) {
                state.panning = false;
                updateCursor();
                ev.preventDefault();
                return;
            }
            if (state.layer) {
                const lp = toPixel(ev);
                layerPointerUp(lp, ev);
                state.activeResizeCursor = "";
                if (ev.type === "pointerup") updateHoverCursor(lp);
                else state.hoverResizeCursor = "";
                updateCursor();
                ev.preventDefault();
                return;
            }
            if (!state.pointerActive) return;
            state.pointerActive = false;
            const p = toPixel(ev);
            state.activeResizeCursor = "";
            if (ev.type === "pointerup") updateHoverCursor(p);
            else state.hoverResizeCursor = "";
            updateCursor();
            state.dotNetRef.invokeMethodAsync("OnPointerUp", p.x, p.y, ev.shiftKey);
            ev.preventDefault();
        };
        c.addEventListener("pointerup", endHandler);
        c.addEventListener("pointercancel", endHandler);
        c.addEventListener("pointerleave", () => {
            if (!state.pointerActive && (!state.layer || state.layer.action === LAYER_NONE)) {
                if (state.hoverResizeCursor) {
                    state.hoverResizeCursor = "";
                    updateCursor();
                }
            }
        });

        // ダブルクリック: 確定済みテキスト注釈の再編集開始に使う（C# 側でヒットテスト）。
        c.addEventListener("dblclick", (ev) => {
            if (!state.dotNetRef) return;
            if (state.handActive || state.spaceHeld || state.panning || state.layer) return;
            const p = toPixel(ev);
            state.dotNetRef.invokeMethodAsync("OnCanvasDoubleClick", p.x, p.y);
            ev.preventDefault();
        });

        // Ctrl/Cmd + ホイールでズーム（ブラウザの既定ズームは抑止）。
        c.addEventListener("wheel", (ev) => {
            if (!(ev.ctrlKey || ev.metaKey)) return;
            ev.preventDefault();
            const factor = ev.deltaY < 0 ? 1.1 : 1 / 1.1;
            const z = zoomBy(factor);
            if (state.dotNetRef) {
                state.dotNetRef.invokeMethodAsync("OnZoomChanged", z);
            }
        }, { passive: false });
    }

    // ---- 注釈ごとの描画 ----
    // ann は C# の ToJsAnnotation が作る形:
    //   { kind, box?:{x,y,w,h}, start?:{x,y}, end?:{x,y}, points?:[{x,y}],
    //     strokeColor, strokeWidth, fillColor?, shadow?, ... 種別ごとの追加プロパティ }

    function applyShadow(ctx, ann) {
        if (ann.shadow) {
            ctx.shadowColor = "rgba(0,0,0,0.35)";
            ctx.shadowBlur = 4;
            ctx.shadowOffsetX = 1;
            ctx.shadowOffsetY = 1;
        }
    }

    function drawRectangle(ctx, ann) {
        const b = ann.box;
        ctx.save();
        applyShadow(ctx, ann);
        if (ann.fillColor) {
            ctx.fillStyle = ann.fillColor;
            ctx.fillRect(b.x, b.y, b.w, b.h);
        }
        ctx.lineWidth = ann.strokeWidth;
        ctx.strokeStyle = ann.strokeColor;
        ctx.strokeRect(b.x, b.y, b.w, b.h);
        ctx.restore();
    }

    function drawEllipse(ctx, ann) {
        const b = ann.box;
        const cx = b.x + b.w / 2;
        const cy = b.y + b.h / 2;
        const rx = Math.abs(b.w / 2);
        const ry = Math.abs(b.h / 2);
        ctx.save();
        applyShadow(ctx, ann);
        ctx.beginPath();
        ctx.ellipse(cx, cy, rx, ry, 0, 0, Math.PI * 2);
        if (ann.fillColor) {
            ctx.fillStyle = ann.fillColor;
            ctx.fill();
        }
        ctx.lineWidth = ann.strokeWidth;
        ctx.strokeStyle = ann.strokeColor;
        ctx.stroke();
        ctx.restore();
    }

    function drawLine(ctx, ann) {
        ctx.save();
        applyShadow(ctx, ann);
        ctx.lineWidth = ann.strokeWidth;
        ctx.strokeStyle = ann.strokeColor;
        ctx.lineCap = "round";
        ctx.beginPath();
        ctx.moveTo(ann.start.x, ann.start.y);
        ctx.lineTo(ann.end.x, ann.end.y);
        ctx.stroke();
        ctx.restore();
    }

    // 矢じり（末端）を style に応じて描く。from→to の向きを基準に to 点へ描画する。
    function drawArrowEnd(ctx, fromX, fromY, toX, toY, size, color, style) {
        const angle = Math.atan2(toY - fromY, toX - fromX);

        if (style === "FilledCircle" || style === "OpenCircle") {
            const r = size * 0.5;
            ctx.beginPath();
            ctx.arc(toX, toY, r, 0, Math.PI * 2);
            if (style === "OpenCircle") {
                ctx.fillStyle = "#ffffff";
                ctx.fill();
                ctx.lineWidth = Math.max(1, size * 0.14);
                ctx.strokeStyle = color;
                ctx.stroke();
            } else {
                ctx.fillStyle = color;
                ctx.fill();
            }
            return;
        }

        if (style === "Square") {
            const s = size * 0.8;
            ctx.save();
            ctx.translate(toX, toY);
            ctx.rotate(angle);
            ctx.fillStyle = color;
            ctx.fillRect(-s / 2, -s / 2, s, s);
            ctx.restore();
            return;
        }

        // 三角（既定）。#4: 後端を内側へ凹ませたバーブ付き＝尖った形の矢じりにする。
        // 開き角の半分を a とする: 30度→15度, 45度→22.5度。notch は後端の凹み深さ。
        const a = style === "Triangle45" ? Math.PI / 8 : Math.PI / 12;
        const notch = size * 0.32; // 後端中央を前方へ寄せて凹ませる量（大きいほど鋭い見た目）。
        const lx = toX - size * Math.cos(angle - a);
        const ly = toY - size * Math.sin(angle - a);
        const rx = toX - size * Math.cos(angle + a);
        const ry = toY - size * Math.sin(angle + a);
        const nx = toX - (size - notch) * Math.cos(angle);
        const ny = toY - (size - notch) * Math.sin(angle);
        ctx.beginPath();
        ctx.moveTo(toX, toY);   // 先端
        ctx.lineTo(lx, ly);     // 左の翼
        ctx.lineTo(nx, ny);     // 後端中央の凹み（バーブ）
        ctx.lineTo(rx, ry);     // 右の翼
        ctx.closePath();
        ctx.fillStyle = color;
        ctx.fill();
    }

    function drawArrow(ctx, ann) {
        ctx.save();
        applyShadow(ctx, ann);
        drawLine(ctx, ann);
        // 矢じりサイズ: strokeWidth*14 / 最小40（要望: 旧 *7/最小20 からさらに 2 倍）。
        const size = Math.max(40, ann.strokeWidth * 14);
        const heads = ann.heads || "End";
        const style = ann.headStyle || "Triangle30";
        if (heads === "End" || heads === "Both") {
            drawArrowEnd(ctx, ann.start.x, ann.start.y, ann.end.x, ann.end.y, size, ann.strokeColor, style);
        }
        if (heads === "Start" || heads === "Both") {
            drawArrowEnd(ctx, ann.end.x, ann.end.y, ann.start.x, ann.start.y, size, ann.strokeColor, style);
        }
        ctx.restore();
    }

    function drawFreehand(ctx, ann) {
        const pts = ann.points || [];
        if (pts.length === 0) return;
        ctx.save();
        applyShadow(ctx, ann);
        ctx.lineWidth = ann.strokeWidth;
        ctx.strokeStyle = ann.strokeColor;
        ctx.lineCap = "round";
        ctx.lineJoin = "round";
        ctx.beginPath();
        ctx.moveTo(pts[0].x, pts[0].y);
        for (let i = 1; i < pts.length; i++) {
            ctx.lineTo(pts[i].x, pts[i].y);
        }
        if (pts.length === 1) {
            // 単一点は小さなドット。
            ctx.arc(pts[0].x, pts[0].y, ann.strokeWidth / 2, 0, Math.PI * 2);
            ctx.fillStyle = ann.strokeColor;
            ctx.fill();
        } else {
            ctx.stroke();
        }
        ctx.restore();
    }

    function drawText(ctx, ann) {
        const fontPx = ann.fontSizePx || 24;
        const family = ann.fontFamily || "system-ui, sans-serif";
        const lines = (ann.text || "").split("\n");
        ctx.save();
        applyShadow(ctx, ann);
        ctx.font = fontPx + "px " + family;
        ctx.textBaseline = "top";
        const lineHeight = fontPx * 1.3;
        // 背景塗り（任意）。
        if (ann.fillColor) {
            let maxW = 0;
            for (const ln of lines) maxW = Math.max(maxW, ctx.measureText(ln).width);
            ctx.fillStyle = ann.fillColor;
            ctx.fillRect(ann.origin.x - 2, ann.origin.y - 2, maxW + 4, lineHeight * lines.length + 4);
        }
        ctx.fillStyle = ann.strokeColor;
        for (let i = 0; i < lines.length; i++) {
            ctx.fillText(lines[i], ann.origin.x, ann.origin.y + i * lineHeight);
        }
        ctx.restore();
    }

    function drawStep(ctx, ann) {
        ctx.save();
        applyShadow(ctx, ann);
        ctx.beginPath();
        ctx.arc(ann.center.x, ann.center.y, ann.radius, 0, Math.PI * 2);
        ctx.fillStyle = ann.circleColor || "#8B0000";
        ctx.fill();
        if (ann.strokeWidth > 0) {
            ctx.lineWidth = ann.strokeWidth;
            ctx.strokeStyle = ann.strokeColor;
            ctx.stroke();
        }
        // 番号。
        const fontPx = ann.radius * 1.2;
        ctx.font = "bold " + fontPx + "px system-ui, sans-serif";
        ctx.fillStyle = ann.textColor || "#FFFFFF";
        ctx.textAlign = "center";
        ctx.textBaseline = "middle";
        ctx.fillText(String(ann.number), ann.center.x, ann.center.y + 1);
        ctx.restore();
    }

    function drawHighlight(ctx, ann) {
        const b = ann.box;
        ctx.save();
        // 乗算合成で蛍光ペン効果（下地の文字を残しつつ着色）。
        ctx.globalCompositeOperation = "multiply";
        ctx.globalAlpha = ann.alpha != null ? ann.alpha : 0.4;
        ctx.fillStyle = ann.highlightColor || "#FFEB3B";
        ctx.fillRect(b.x, b.y, b.w, b.h);
        ctx.restore();
    }

    // 手書き蛍光ペン: 点列を半透明・太線・乗算合成でなぞる。
    // rainbow=true のときは軌跡に沿って虹色（赤→紫）で色相変化させる（OneNote 虹色ペン）。
    function drawFreehandHighlight(ctx, ann) {
        const pts = ann.points || [];
        if (pts.length === 0) return;
        const alpha = ann.alpha != null ? ann.alpha : 0.4;
        const width = ann.strokeWidth || 16;

        // 単色: 1本の連続パスを一度だけ乗算で描く（自己重なりによる黒ずみは起きない）。
        if (!ann.rainbow) {
            ctx.save();
            ctx.globalCompositeOperation = "multiply";
            ctx.globalAlpha = alpha;
            ctx.lineCap = "round";
            ctx.lineJoin = "round";
            ctx.lineWidth = width;
            if (pts.length === 1) {
                ctx.beginPath();
                ctx.arc(pts[0].x, pts[0].y, width / 2, 0, Math.PI * 2);
                ctx.fillStyle = ann.highlightColor || "#FFEB3B";
                ctx.fill();
            } else {
                ctx.strokeStyle = ann.highlightColor || "#FFEB3B";
                ctx.beginPath();
                ctx.moveTo(pts[0].x, pts[0].y);
                for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i].x, pts[i].y);
                ctx.stroke();
            }
            ctx.restore();
            return;
        }

        // 虹色: セグメントごとに色を変えるため、そのまま multiply で描くと頂点の
        // 丸キャップが重なって乗算が二重がけになり黒ずむ。そこで、いったんオフスクリーンに
        // 「不透明（source-over）」で虹ストロークを完成させ、最後に一度だけ multiply + alpha で
        // base へ合成する。これで自己重なりの黒ずみが消える。
        // さらに明度を高め（78%）にして、純色（明度50%）が乗算で暗く濁るのを抑える。
        const off = document.createElement("canvas");
        off.width = ctx.canvas.width;
        off.height = ctx.canvas.height;
        const octx = off.getContext("2d");
        octx.lineCap = "round";
        octx.lineJoin = "round";
        octx.lineWidth = width;

        if (pts.length === 1) {
            octx.beginPath();
            octx.arc(pts[0].x, pts[0].y, width / 2, 0, Math.PI * 2);
            octx.fillStyle = "hsl(0,100%,78%)";
            octx.fill();
        } else {
            // 軌跡の累積距離に対して色相 0→300 度（赤→紫）を割り当てる。
            let total = 0;
            const seglen = [];
            for (let i = 1; i < pts.length; i++) {
                const dx = pts[i].x - pts[i - 1].x;
                const dy = pts[i].y - pts[i - 1].y;
                const d = Math.sqrt(dx * dx + dy * dy);
                seglen.push(d);
                total += d;
            }
            if (total <= 0) total = 1;
            let acc = 0;
            for (let i = 1; i < pts.length; i++) {
                const hue = (acc / total) * 300; // 0=赤 ... 300=紫
                octx.strokeStyle = "hsl(" + hue.toFixed(1) + ",100%,78%)";
                octx.beginPath();
                octx.moveTo(pts[i - 1].x, pts[i - 1].y);
                octx.lineTo(pts[i].x, pts[i].y);
                octx.stroke();
                acc += seglen[i - 1];
            }
        }

        // 完成した虹ストロークを 1 回だけ乗算合成。
        ctx.save();
        ctx.globalCompositeOperation = "multiply";
        ctx.globalAlpha = alpha;
        ctx.drawImage(off, 0, 0);
        ctx.restore();
    }

    // 絵文字スタンプ: 中心に指定サイズで描画。
    function drawEmoji(ctx, ann) {
        ctx.save();
        applyShadow(ctx, ann);
        const size = ann.sizePx || 48;
        ctx.font = size + "px system-ui, \"Apple Color Emoji\", \"Segoe UI Emoji\", \"Noto Color Emoji\", sans-serif";
        ctx.textAlign = "center";
        ctx.textBaseline = "middle";
        ctx.fillText(ann.emoji || "", ann.center.x, ann.center.y);
        ctx.restore();
    }

    // モザイク: 対象矩形を一時 canvas で縮小→拡大してブロック化（§7.1）。
    // base に既に描かれている内容（背景＋下層注釈）を読み取って適用する。
    function drawMosaic(ctx, ann) {
        const b = normalizeBox(ann.box);
        const px = Math.max(2, ann.pixelSize || 8);
        const w = Math.round(b.w);
        const h = Math.round(b.h);
        if (w <= 0 || h <= 0) return;

        const sx = Math.round(b.x);
        const sy = Math.round(b.y);

        // 縮小先サイズ（最低 1px）。
        const sw = Math.max(1, Math.floor(w / px));
        const sh = Math.max(1, Math.floor(h / px));

        const tmp = document.createElement("canvas");
        tmp.width = sw;
        tmp.height = sh;
        const tctx = tmp.getContext("2d");
        tctx.imageSmoothingEnabled = false;
        // 対象領域を縮小コピー。
        tctx.drawImage(ctx.canvas, sx, sy, w, h, 0, 0, sw, sh);

        // 拡大して元領域へ描き戻し（ブロック化）。
        ctx.save();
        ctx.imageSmoothingEnabled = false;
        ctx.drawImage(tmp, 0, 0, sw, sh, sx, sy, w, h);
        ctx.restore();
    }

    function normalizeBox(b) {
        const x = b.w >= 0 ? b.x : b.x + b.w;
        const y = b.h >= 0 ? b.y : b.y + b.h;
        return { x: x, y: y, w: Math.abs(b.w), h: Math.abs(b.h) };
    }

    // 注釈の中心（回転の基準点）。種別ごとの幾何から求める。
    function annCenter(ann) {
        if (ann.box) return { x: ann.box.x + ann.box.w / 2, y: ann.box.y + ann.box.h / 2 };
        if (ann.start && ann.end) return { x: (ann.start.x + ann.end.x) / 2, y: (ann.start.y + ann.end.y) / 2 };
        if (ann.center) return { x: ann.center.x, y: ann.center.y };
        if (ann.points && ann.points.length) {
            let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
            for (const p of ann.points) {
                if (p.x < minX) minX = p.x; if (p.y < minY) minY = p.y;
                if (p.x > maxX) maxX = p.x; if (p.y > maxY) maxY = p.y;
            }
            return { x: (minX + maxX) / 2, y: (minY + maxY) / 2 };
        }
        if (ann.origin) return { x: ann.origin.x, y: ann.origin.y };
        return null;
    }

    // 回転(rotation 度)があれば中心まわりに回してから本体を描く（要望: 選択オブジェクトの回転）。
    function drawAnnotation(ctx, ann) {
        const rot = ann.rotation || 0;
        if (rot) {
            const c = annCenter(ann);
            if (c) {
                ctx.save();
                ctx.translate(c.x, c.y);
                ctx.rotate(rot * Math.PI / 180);
                ctx.translate(-c.x, -c.y);
                drawAnnotationInner(ctx, ann);
                ctx.restore();
                return;
            }
        }
        drawAnnotationInner(ctx, ann);
    }

    function drawAnnotationInner(ctx, ann) {
        switch (ann.kind) {
            case "Rectangle": drawRectangle(ctx, ann); break;
            case "Ellipse": drawEllipse(ctx, ann); break;
            case "Line": drawLine(ctx, ann); break;
            case "Arrow": drawArrow(ctx, ann); break;
            case "Freehand": drawFreehand(ctx, ann); break;
            case "Text": drawText(ctx, ann); break;
            case "Step": drawStep(ctx, ann); break;
            case "Highlight": drawHighlight(ctx, ann); break;
            case "FreehandHighlight": drawFreehandHighlight(ctx, ann); break;
            case "Emoji": drawEmoji(ctx, ann); break;
            case "Mosaic": drawMosaic(ctx, ann); break;
            default: break;
        }
    }

    function renderAll(model) {
        const ctx = state.baseCtx;
        if (!ctx) return;
        ctx.clearRect(0, 0, state.imageWidth, state.imageHeight);
        if (state.bgImage) {
            ctx.drawImage(state.bgImage, 0, 0, state.imageWidth, state.imageHeight);
        }
        const anns = (model && model.annotations) || [];
        // リスト順 = z 順。モザイク/ハイライトは「自分より前に描かれた内容」に作用する。
        for (const ann of anns) {
            drawAnnotation(ctx, ann);
        }
        clearOverlay();
    }

    function renderOverlay(ann) {
        clearOverlay();
        if (ann) {
            // モザイクのプレビューは base 依存のため overlay では枠線のみ表示。
            if (ann.kind === "Mosaic") {
                drawDashedBox(state.overlayCtx, ann.box, "#ffffff");
            } else if (ann.kind === "Highlight") {
                drawHighlight(state.overlayCtx, ann);
            } else if (ann.kind === "FreehandHighlight") {
                drawFreehandHighlight(state.overlayCtx, ann);
            } else {
                drawAnnotation(state.overlayCtx, ann);
            }
        }
    }

    // 表示倍率（画素 1px あたりの CSS px）。縮小表示時のハンドル可視性・当たり判定の補正に使う。
    function displayScale() {
        if (!state.overlayCanvas || !state.imageWidth) return 1;
        const rect = state.overlayCanvas.getBoundingClientRect();
        return rect.width > 0 ? rect.width / state.imageWidth : 1;
    }

    // 選択中の注釈にバウンディングボックス＋ハンドルを表示する（単一選択は四隅ハンドル付き、複数選択は各枠＋全体枠）。
    // ハンドルは表示上つねに約 10 CSS px 四方になるよう画素サイズを補正する（要望2: リサイズ操作）。
    function renderSelection(box) {
        renderSelections(box ? [box] : []);
    }

    function renderSelections(boxes) {
        clearOverlay();
        if (!boxes || boxes.length === 0) return;
        const ctx = state.overlayCtx;
        const scale = displayScale();
        const lw = Math.max(1.2, 1.5 / scale);
        const dashA = Math.max(4, 5 / scale);
        const dashB = Math.max(2.5, 3 / scale);

        if (boxes.length === 1) {
            const b = normalizeBox(boxes[0]);
            state.selectionBox = b;
            ctx.save();
            ctx.setLineDash([dashA, dashB]);
            ctx.lineWidth = lw;
            ctx.strokeStyle = "#2563eb";
            ctx.strokeRect(b.x, b.y, b.w, b.h);
            ctx.setLineDash([]);
            // 四隅ハンドル。
            const hs = 5 / scale;
            ctx.fillStyle = "#2563eb";
            for (const [hx, hy] of [[b.x, b.y], [b.x + b.w, b.y], [b.x, b.y + b.h], [b.x + b.w, b.y + b.h]]) {
                ctx.fillRect(hx - hs, hy - hs, hs * 2, hs * 2);
            }
            ctx.restore();
            return;
        }

        // 複数選択: 各注釈をハイライト枠で囲み、全体の外接矩形を薄い破線で示す。
        let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
        ctx.save();
        for (const raw of boxes) {
            const b = normalizeBox(raw);
            minX = Math.min(minX, b.x);
            minY = Math.min(minY, b.y);
            maxX = Math.max(maxX, b.x + b.w);
            maxY = Math.max(maxY, b.y + b.h);

            // 白ベース＋青破線の2重描画で暗背景/明背景の両方でくっきり視認できるようにする。
            ctx.setLineDash([]);
            ctx.lineWidth = lw + 1 / scale;
            ctx.strokeStyle = "rgba(255, 255, 255, 0.85)";
            ctx.strokeRect(b.x, b.y, b.w, b.h);

            ctx.setLineDash([dashA, dashB]);
            ctx.lineWidth = lw;
            ctx.strokeStyle = "#2563eb";
            ctx.strokeRect(b.x, b.y, b.w, b.h);
        }

        if (isFinite(minX) && isFinite(minY)) {
            const pad = 4 / scale;
            ctx.setLineDash([dashA * 1.4, dashB * 1.4]);
            ctx.lineWidth = Math.max(1, 1.2 / scale);
            ctx.strokeStyle = "rgba(37, 99, 235, 0.55)";
            ctx.strokeRect(minX - pad, minY - pad, (maxX - minX) + pad * 2, (maxY - minY) + pad * 2);
        }
        ctx.restore();
    }

    // トリミングの選択プレビュー: 外側を暗転し、選択枠を破線表示（§8）。
    function renderCropPreview(box) {
        const ctx = state.overlayCtx;
        clearOverlay();
        if (!box) return;
        const b = normalizeBox(box);
        ctx.save();
        ctx.fillStyle = "rgba(0,0,0,0.5)";
        ctx.fillRect(0, 0, state.imageWidth, state.imageHeight);
        ctx.clearRect(b.x, b.y, b.w, b.h);
        ctx.restore();
        drawDashedBox(ctx, box, "#ffffff");
    }

    function drawDashedBox(ctx, box, color) {
        const b = normalizeBox(box);
        ctx.save();
        ctx.setLineDash([6, 4]);
        ctx.lineWidth = 1.5;
        ctx.strokeStyle = color;
        ctx.strokeRect(b.x, b.y, b.w, b.h);
        ctx.restore();
    }

    function clearOverlay() {
        state.selectionBox = null;
        if (!state.activeResizeCursor && !state.layer && state.hoverResizeCursor) {
            state.hoverResizeCursor = "";
            updateCursor();
        }
        if (state.overlayCtx) {
            state.overlayCtx.clearRect(0, 0, state.imageWidth, state.imageHeight);
        }
    }

    // テキスト幅を measureText で計測して返す（C# が Bounds を確定するため §3.1）。
    function measureText(text, fontSizePx, fontFamily) {
        const ctx = state.baseCtx;
        if (!ctx) return 0;
        ctx.save();
        ctx.font = (fontSizePx || 24) + "px " + (fontFamily || "system-ui, sans-serif");
        let maxW = 0;
        for (const ln of (text || "").split("\n")) {
            maxW = Math.max(maxW, ctx.measureText(ln).width);
        }
        ctx.restore();
        return maxW;
    }

    // トリミング: 選択矩形で背景＋確定注釈を切り出し、新しい PNG(base64) を返す（§8）。
    // 切り出し後の新サイズも返し、C# が ImageWidth/Height と注釈座標を更新する。
    function cropExport(box) {
        const b = normalizeBox(box);
        const w = Math.max(1, Math.round(b.w));
        const h = Math.max(1, Math.round(b.h));
        const tmp = document.createElement("canvas");
        tmp.width = w;
        tmp.height = h;
        const tctx = tmp.getContext("2d");
        tctx.drawImage(state.baseCanvas, Math.round(b.x), Math.round(b.y), w, h, 0, 0, w, h);
        const dataUrl = tmp.toDataURL("image/png");
        const comma = dataUrl.indexOf(",");
        return {
            base64: comma >= 0 ? dataUrl.substring(comma + 1) : dataUrl,
            width: w,
            height: h,
        };
    }

    // 切り出した PNG を新しい背景として読み込み直す（cropExport の後に C# から呼ぶ）。
    async function replaceBackground(pngBase64, width, height) {
        const img = await loadImage("data:image/png;base64," + pngBase64);
        state.bgImage = img;
        state.imageWidth = width > 0 ? width : img.naturalWidth;
        state.imageHeight = height > 0 ? height : img.naturalHeight;
        sizeCanvases();
        resetZoom(); // トリミングやタブ切替で寸法が変わるためズームを初期化
        return { width: state.imageWidth, height: state.imageHeight };
    }

    // 画素座標→表示(CSS)座標＋表示倍率。テキスト入力オーバーレイの配置とサイズ補正に使う。
    function toDisplay(px, py) {
        const rect = state.overlayCanvas.getBoundingClientRect();
        const wrap = state.overlayCanvas.parentElement.getBoundingClientRect();
        const scaleX = rect.width / state.imageWidth;
        const scaleY = rect.height / state.imageHeight;
        return {
            x: (rect.left - wrap.left) + px * scaleX,
            y: (rect.top - wrap.top) + py * scaleY,
            scale: scaleX, // 画素1あたりCSS px（等比なので X を採用）
        };
    }

    function exportPngBase64() {
        return new Promise((resolve, reject) => {
            try {
                state.baseCanvas.toBlob((blob) => {
                    if (!blob) {
                        reject(new Error("toBlob returned null"));
                        return;
                    }
                    const reader = new FileReader();
                    reader.onloadend = () => {
                        const dataUrl = reader.result;
                        const comma = dataUrl.indexOf(",");
                        resolve(comma >= 0 ? dataUrl.substring(comma + 1) : dataUrl);
                    };
                    reader.onerror = () => reject(new Error("FileReader failed"));
                    reader.readAsDataURL(blob);
                }, "image/png");
            } catch (e) {
                reject(e);
            }
        });
    }

    // ===== 画像レイヤー（要望1/2: クリップボード別画像をレイヤー追加・サイズ調整・消しゴム） =====
    // 方式A: レイヤーは独立 canvas にピクセルを保持。移動/リサイズ/消しゴムは JS 内で完結し、
    // 確定で背景へ焼き込む（C# が ReplaceBackgroundCommand で Undo 可能に管理）。

    const LAYER_HANDLE = 10; // ハンドルの当たり判定半径（画素）

    // クリップボード PNG をレイヤーとして読み込み、中央に初期配置する。
    async function beginImageLayer(pngBase64, eraseRadius) {
        const img = await loadImage("data:image/png;base64," + pngBase64);

        // レイヤーのピクセルを保持する独立 canvas（元画像の自然サイズ）。
        const lc = document.createElement("canvas");
        lc.width = img.naturalWidth;
        lc.height = img.naturalHeight;
        lc.getContext("2d").drawImage(img, 0, 0);

        // 初期表示サイズ: 背景の 60% 以内に収まるよう等比フィット。
        const maxW = state.imageWidth * 0.6;
        const maxH = state.imageHeight * 0.6;
        let w = img.naturalWidth, h = img.naturalHeight;
        const fit = Math.min(maxW / w, maxH / h, 1);
        w = Math.max(8, w * fit);
        h = Math.max(8, h * fit);

        state.layer = {
            canvas: lc,                 // 消しゴム結果を保持するソース canvas（元解像度）
            x: (state.imageWidth - w) / 2,
            y: (state.imageHeight - h) / 2,
            w: w,
            h: h,
            mode: "transform",          // "transform" | "erase"
            eraseRadius: eraseRadius || 16,
            action: LAYER_NONE,
            startX: 0, startY: 0,
            origX: 0, origY: 0, origW: 0, origH: 0,
        };
        renderLayerOverlay();
    }

    function setLayerMode(mode, eraseRadius) {
        if (!state.layer) return;
        state.layer.mode = mode === "erase" ? "erase" : "transform";
        if (eraseRadius) state.layer.eraseRadius = eraseRadius;
        renderLayerOverlay();
    }

    // レイヤーを overlay に描画＋（transform モード時）選択枠とリサイズハンドルを描く。
    function renderLayerOverlay() {
        const ly = state.layer;
        const ctx = state.overlayCtx;
        clearOverlay();
        if (!ly) return;

        // レイヤー画像本体。
        ctx.save();
        ctx.drawImage(ly.canvas, ly.x, ly.y, ly.w, ly.h);
        ctx.restore();

        // 枠とハンドル（消しゴム中は枠のみ、ハンドル非表示）。
        ctx.save();
        ctx.setLineDash([6, 4]);
        ctx.lineWidth = 1.5;
        ctx.strokeStyle = "#2563eb";
        ctx.strokeRect(ly.x, ly.y, ly.w, ly.h);
        ctx.setLineDash([]);
        if (ly.mode === "transform") {
            const hs = LAYER_HANDLE / 2;
            ctx.fillStyle = "#2563eb";
            for (const [hx, hy] of layerHandles(ly)) {
                ctx.fillRect(hx - hs, hy - hs, hs * 2, hs * 2);
            }
        }
        ctx.restore();
    }

    function layerHandles(ly) {
        return [
            [ly.x, ly.y],                 // 左上
            [ly.x + ly.w, ly.y],          // 右上
            [ly.x, ly.y + ly.h],          // 左下
            [ly.x + ly.w, ly.y + ly.h],   // 右下
        ];
    }

    function hitLayerHandle(ly, px, py) {
        const hs = LAYER_HANDLE;
        const hh = layerHandles(ly);
        for (let i = 0; i < hh.length; i++) {
            if (Math.abs(px - hh[i][0]) <= hs && Math.abs(py - hh[i][1]) <= hs) return i;
        }
        return -1;
    }

    function insideLayer(ly, px, py) {
        return px >= ly.x && px <= ly.x + ly.w && py >= ly.y && py <= ly.y + ly.h;
    }

    function layerPointerDown(p, ev) {
        const ly = state.layer;
        if (!ly) return;

        if (ly.mode === "erase") {
            ly.action = LAYER_ERASE;
            eraseLayerAt(p.x, p.y);
            return;
        }

        // transform: ハンドル上ならリサイズ、内部なら移動。
        const handle = hitLayerHandle(ly, p.x, p.y);
        ly.startX = p.x;
        ly.startY = p.y;
        ly.origX = ly.x; ly.origY = ly.y; ly.origW = ly.w; ly.origH = ly.h;
        if (handle >= 0) {
            ly.action = LAYER_RESIZE;
            ly.handle = handle;
            state.activeResizeCursor = cornerCursor(handle, ly);
            updateCursor();
        } else if (insideLayer(ly, p.x, p.y)) {
            ly.action = LAYER_MOVE;
            state.activeResizeCursor = "move";
            updateCursor();
        } else {
            ly.action = LAYER_NONE;
        }
    }

    function layerPointerMove(p, ev) {
        const ly = state.layer;
        if (!ly || ly.action === LAYER_NONE) return;

        if (ly.action === LAYER_ERASE) {
            eraseLayerAt(p.x, p.y);
            return;
        }

        const dx = p.x - ly.startX;
        const dy = p.y - ly.startY;

        if (ly.action === LAYER_MOVE) {
            ly.x = ly.origX + dx;
            ly.y = ly.origY + dy;
        } else if (ly.action === LAYER_RESIZE) {
            // 角ハンドルでリサイズ（最小 8px）。対角の角を固定する。
            let nx = ly.origX, ny = ly.origY, nw = ly.origW, nh = ly.origH;
            switch (ly.handle) {
                case 0: nx = ly.origX + dx; ny = ly.origY + dy; nw = ly.origW - dx; nh = ly.origH - dy; break; // 左上
                case 1: ny = ly.origY + dy; nw = ly.origW + dx; nh = ly.origH - dy; break;                     // 右上
                case 2: nx = ly.origX + dx; nw = ly.origW - dx; nh = ly.origH + dy; break;                     // 左下
                case 3: nw = ly.origW + dx; nh = ly.origH + dy; break;                                          // 右下
            }
            if (nw >= 8) { ly.x = nx; ly.w = nw; }
            if (nh >= 8) { ly.y = ny; ly.h = nh; }
        }
        renderLayerOverlay();
    }

    function layerPointerUp(p, ev) {
        const ly = state.layer;
        if (!ly) return;
        ly.action = LAYER_NONE;
        renderLayerOverlay();
    }

    // 消しゴム: レイヤーソース canvas の該当位置を destination-out で削る。
    // 画面座標(px,py)はレイヤーの配置矩形に対する相対比率からソース画素へ変換する。
    function eraseLayerAt(px, py) {
        const ly = state.layer;
        if (!ly || ly.w <= 0 || ly.h <= 0) return;
        const sx = (px - ly.x) / ly.w * ly.canvas.width;
        const sy = (py - ly.y) / ly.h * ly.canvas.height;
        // 表示半径をソース解像度に変換。
        const rx = ly.eraseRadius / ly.w * ly.canvas.width;
        const ry = ly.eraseRadius / ly.h * ly.canvas.height;
        const r = Math.max(1, (rx + ry) / 2);
        const lctx = ly.canvas.getContext("2d");
        lctx.save();
        lctx.globalCompositeOperation = "destination-out";
        lctx.beginPath();
        lctx.ellipse(sx, sy, r, r, 0, 0, Math.PI * 2);
        lctx.fill();
        lctx.restore();
        renderLayerOverlay();
    }

    // レイヤーを背景へ焼き込み、新しい背景 PNG(base64) を返す（C# が確定する）。
    function commitImageLayer() {
        const ly = state.layer;
        if (!ly) return null;
        // base に現在の背景＋確定注釈が描かれている前提で、その上にレイヤーを重ねる。
        const ctx = state.baseCtx;
        ctx.save();
        ctx.drawImage(ly.canvas, ly.x, ly.y, ly.w, ly.h);
        ctx.restore();
        state.layer = null;
        state.activeResizeCursor = "";
        state.hoverResizeCursor = "";
        clearOverlay();
        updateCursor();

        const dataUrl = state.baseCanvas.toDataURL("image/png");
        const comma = dataUrl.indexOf(",");
        return {
            base64: comma >= 0 ? dataUrl.substring(comma + 1) : dataUrl,
            width: state.imageWidth,
            height: state.imageHeight,
        };
    }

    function cancelImageLayer() {
        state.layer = null;
        state.activeResizeCursor = "";
        state.hoverResizeCursor = "";
        clearOverlay();
        updateCursor();
    }

    function hasLayer() {
        return state.layer != null;
    }

    function dispose() {
        if (state._onKeyDown) window.removeEventListener("keydown", state._onKeyDown);
        if (state._onKeyUp) window.removeEventListener("keyup", state._onKeyUp);
        if (state._onWindowBlur) window.removeEventListener("blur", state._onWindowBlur);
        if (state._keyTarget) {
            if (state._onWrapEnter) state._keyTarget.removeEventListener("pointerenter", state._onWrapEnter);
            if (state._onWrapLeave) state._keyTarget.removeEventListener("pointerleave", state._onWrapLeave);
        }
        if (state.overlayCanvas) state.overlayCanvas.style.cursor = "";
        if (state.wrap) state.wrap.style.cursor = "";
        if (state.root) state.root.style.cursor = "";
        if (state.resizeObserver) { try { state.resizeObserver.disconnect(); } catch { } }
        state._onKeyDown = null;
        state._onKeyUp = null;
        state._onWindowBlur = null;
        state._onWrapEnter = null;
        state._onWrapLeave = null;
        state._keyTarget = null;
        state.resizeObserver = null;
        state.dotNetRef = null;
        state.bgImage = null;
        state.baseCanvas = null;
        state.overlayCanvas = null;
        state.baseCtx = null;
        state.overlayCtx = null;
        state.wrap = null;
        state.stage = null;
        state.root = null;
        state.handActive = false;
        state.spaceHeld = false;
        state.panning = false;
        state.pointerActive = false;
        state.pointerOverWrap = false;
        state.layer = null;
        state.selectionBox = null;
        state.hoverResizeCursor = "";
        state.activeResizeCursor = "";
        state.zoom = 1;
        state.fitScale = 1;
    }

    return {
        init,
        renderAll,
        renderOverlay,
        renderSelection,
        renderSelections,
        renderCropPreview,
        clearOverlay,
        measureText,
        toDisplay,
        cropExport,
        replaceBackground,
        exportPngBase64,
        setZoom,
        zoomBy,
        resetZoom,
        getScrollRatio,
        setScrollRatio,
        panBy,
        setHandMode,
        beginImageLayer,
        setLayerMode,
        commitImageLayer,
        cancelImageLayer,
        hasLayer,
        dispose,
    };
})();
