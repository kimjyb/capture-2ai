// Web 専用のクリップボード/ダウンロード/画像正規化ヘルパー（MAUI 非依存）。
// editor.js（window.c2aiEditor）はクリップボードを一切扱わないため、Web では本ファイルが
// .NET 側の WebImageClipboardService / WebTextClipboard、および「保存」ボタンから呼ばれる。
// 注意: navigator.clipboard はセキュアコンテキスト(https/localhost)＋ユーザー操作＋許可が必要。
//       失敗時は false/null を返し、エディタは壊さず劣化動作にとどめる。
window.c2aiEditorClip = (function () {
    "use strict";

    function b64ToBlob(base64, mime) {
        const bin = atob(base64);
        const len = bin.length;
        const bytes = new Uint8Array(len);
        for (let i = 0; i < len; i++) bytes[i] = bin.charCodeAt(i);
        return new Blob([bytes], { type: mime || "image/png" });
    }

    function blobToBase64(blob) {
        return new Promise((resolve, reject) => {
            const reader = new FileReader();
            reader.onloadend = () => {
                const result = String(reader.result || "");
                const comma = result.indexOf(",");
                resolve(comma >= 0 ? result.slice(comma + 1) : "");
            };
            reader.onerror = () => reject(reader.error);
            reader.readAsDataURL(blob);
        });
    }

    function loadImage(src) {
        return new Promise((resolve, reject) => {
            const img = new Image();
            img.onload = () => resolve(img);
            img.onerror = () => reject(new Error("image load failed"));
            img.src = src;
        });
    }

    // PNG バイト列(base64)をブラウザのクリップボードへ画像として書き込む。成功で true。
    async function copyImagePng(base64) {
        try {
            if (!navigator.clipboard || typeof ClipboardItem === "undefined") return false;
            const blob = b64ToBlob(base64, "image/png");
            await navigator.clipboard.write([new ClipboardItem({ "image/png": blob })]);
            return true;
        } catch (e) {
            console.warn("c2aiEditorClip.copyImagePng failed", e);
            return false;
        }
    }

    // クリップボードの画像を PNG base64 で取り出す。無い/失敗/許可拒否なら null。
    async function readImagePng() {
        try {
            if (!navigator.clipboard || !navigator.clipboard.read) return null;
            const items = await navigator.clipboard.read();
            for (const item of items) {
                const type = item.types.find(t => t.startsWith("image/"));
                if (!type) continue;
                const blob = await item.getType(type);
                const raw = await blobToBase64(blob);
                return type === "image/png" ? raw : await toPngBase64(raw, type);
            }
            return null;
        } catch (e) {
            console.warn("c2aiEditorClip.readImagePng failed", e);
            return null;
        }
    }

    // テキストをクリップボードへ。成功で true。
    async function copyText(text) {
        try {
            if (navigator.clipboard && navigator.clipboard.writeText) {
                await navigator.clipboard.writeText(text);
                return true;
            }
        } catch (e) {
            console.warn("c2aiEditorClip.copyText failed", e);
        }
        return false;
    }

    // Blob を <a download> でダウンロードさせる（最も互換性の高い保存手段）。
    // この方式では保存先フォルダを指定できない（ブラウザ既定のダウンロード先へ落ちる。
    // 「毎回保存先を確認する」設定のブラウザだけダイアログが出る）。また、ユーザーが
    // そのダイアログをキャンセルしても JS 側からは検知できない。
    function downloadBlob(blob, filename) {
        const url = URL.createObjectURL(blob);
        const a = document.createElement("a");
        a.href = url;
        a.download = filename || "image.png";
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        // click 直後に revoke するとダウンロードが始まらないブラウザがあるため、少し待ってから解放する。
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }

    // PNG base64 をファイルとしてダウンロードさせる（ブラウザの「保存」）。
    // 「名前を付けて保存」への置き換えにより現在の呼び出し元は無い（saveImageAs を使うこと）。
    // 公開 API を消すと外部の呼び出しが実行時 undefined で落ちるため、後方互換のために残している。
    function downloadPng(base64, filename) {
        downloadBlob(b64ToBlob(base64, "image/png"), filename || "image.png");
    }

    // PNG の Blob を JPEG の Blob へ変換する。
    // JPEG はアルファチャンネルを持てないため、描画前に必ず白背景を敷く。敷かないと透過部分の
    // RGB が 0 のまま JPEG 化され、トリミング外や消しゴムの跡が真っ黒に潰れる。
    async function toJpegBlob(pngBlob, quality) {
        const bitmap = await createImageBitmap(pngBlob);
        const w = bitmap.width, h = bitmap.height;
        try {
            // OffscreenCanvas があれば DOM を汚さずに済む。無い環境では通常の <canvas> にフォールバック。
            const canvas = (typeof OffscreenCanvas !== "undefined")
                ? new OffscreenCanvas(w, h)
                : document.createElement("canvas");
            canvas.width = w;
            canvas.height = h;
            const ctx = canvas.getContext("2d");
            ctx.fillStyle = "#fff"; // ← 透過つぶれ対策（上記コメントの理由）
            ctx.fillRect(0, 0, w, h);
            ctx.drawImage(bitmap, 0, 0);
            if (typeof canvas.convertToBlob === "function")
                return await canvas.convertToBlob({ type: "image/jpeg", quality: quality });
            return await new Promise((resolve, reject) => {
                canvas.toBlob(
                    (b) => (b ? resolve(b) : reject(new Error("jpeg encode failed"))),
                    "image/jpeg",
                    quality);
            });
        } finally {
            // ImageBitmap は GC 任せにせず明示解放する（大きなキャプチャでメモリが張り付くため）。
            if (typeof bitmap.close === "function") bitmap.close();
        }
    }

    // 編集結果(PNG base64)を、ユーザーが選んだ形式・ファイル名で保存する（「名前を付けて保存」）。
    // 形式変換をサーバ(.NET)ではなくブラウザ側で行うのは、Blazor Server では画像バイト列が SignalR を
    // 通るため、変換のたびに往復させると 32MB のメッセージ上限に無駄に近づくから。PNG を一度だけ
    // JS へ渡し、JPEG 化はブラウザ内で完結させる。
    // 戻り値: 保存できたらファイル名、ユーザーがキャンセルしたら null。それ以外の失敗は throw。
    async function saveImageAs(base64Png, suggestedFileName, mimeType, quality) {
        const mime = mimeType || "image/png";
        const isJpeg = mime === "image/jpeg";
        const name = suggestedFileName || ("image" + (isJpeg ? ".jpg" : ".png"));
        let blob = b64ToBlob(base64Png, "image/png");
        if (isJpeg)
            blob = await toJpegBlob(blob, typeof quality === "number" ? quality : 0.9);

        // Chromium 系は File System Access API で「保存先とファイル名を選ぶ」本来の保存ダイアログが出せる。
        if (typeof window.showSaveFilePicker === "function") {
            let handle = null;
            try {
                handle = await window.showSaveFilePicker({
                    suggestedName: name,
                    types: [isJpeg
                        ? { description: "JPEG", accept: { "image/jpeg": [".jpg", ".jpeg"] } }
                        : { description: "PNG", accept: { "image/png": [".png"] } }]
                });
            } catch (e) {
                // ユーザーがダイアログを閉じた場合も AbortError の DOMException で飛んでくる。
                // これは失敗ではないので null を返し、呼び出し側でエラー表示させない。
                if (e && e.name === "AbortError") return null;
                // Blazor Server はクリック→サーバ→JS と往復するため、ユーザー操作の有効時間を
                // 超えると SecurityError/NotAllowedError になることがある。その場合は保存自体を
                // 諦めず、<a download> 方式へ落とす（保存先は選べないが保存はできる）。
                if (e && (e.name === "SecurityError" || e.name === "NotAllowedError")) {
                    downloadBlob(blob, name);
                    return name;
                }
                throw e;
            }
            const writable = await handle.createWritable();
            await writable.write(blob);
            await writable.close();
            return handle.name || name;
        }

        // Safari / Firefox は File System Access API 非対応。従来の <a download> にフォールバックする。
        // この経路は保存先を選べず、キャンセルも検知できないため常に成功扱い（ファイル名）を返す。
        downloadBlob(blob, name);
        return name;
    }

    const ALLOWED_RASTER_MIMES = new Set(["image/png", "image/jpeg", "image/webp", "image/gif", "image/bmp"]);

    // 任意形式の画像(base64＋元 mime)を canvas 経由で PNG base64 へ変換する。
    // editor.js は data:image/png 前提のため、JPEG 等は事前に PNG へ正規化する。
    // SVG 等のアクティブコンテンツを含みうる MIME は許可リストで拒否する。
    async function toPngBase64(base64, mime) {
        const normalized = String(mime || "image/png").trim().toLowerCase();
        if (!ALLOWED_RASTER_MIMES.has(normalized))
            throw new Error("unsupported image mime type");
        const img = await loadImage("data:" + normalized + ";base64," + base64);
        const canvas = document.createElement("canvas");
        canvas.width = img.naturalWidth || img.width;
        canvas.height = img.naturalHeight || img.height;
        const ctx = canvas.getContext("2d");
        ctx.drawImage(img, 0, 0);
        const dataUrl = canvas.toDataURL("image/png");
        const comma = dataUrl.indexOf(",");
        return comma >= 0 ? dataUrl.slice(comma + 1) : "";
    }

    // 画面/ウィンドウ/タブを「画面共有」としてキャプチャし、1 フレームを PNG base64 で返す。
    // getDisplayMedia は MediaStream(動画) を返すため、video へ流して canvas に 1 フレーム描画し PNG 化する。
    // 前提(W3C Screen Capture API): セキュアコンテキスト(https/localhost)＋ユーザー操作(クリック)起点が必須。
    // 制約: 任意矩形のドラッグ選択はブラウザ単体では不可（画面/ウィンドウ/タブ単位）。範囲指定は呼び出し側で
    //       エディタのトリミングに委ねる前提。キャンセル/許可拒否/未対応は例外 or 空となり null を返す（劣化動作）。
    async function captureScreenPng() {
        if (!navigator.mediaDevices || !navigator.mediaDevices.getDisplayMedia) return null;
        let stream = null;
        try {
            stream = await navigator.mediaDevices.getDisplayMedia({ video: true, audio: false });
            const video = document.createElement("video");
            video.srcObject = stream;
            video.muted = true;
            await video.play();
            // メタデータ確定前は videoWidth/Height が 0 のことがあるため、確定を待つ（最大 1 秒で打ち切り）。
            if (!video.videoWidth || !video.videoHeight) {
                await new Promise((resolve) => {
                    video.onloadedmetadata = () => resolve();
                    setTimeout(resolve, 1000);
                });
            }
            const w = video.videoWidth, h = video.videoHeight;
            if (!w || !h) return null;
            const canvas = document.createElement("canvas");
            canvas.width = w;
            canvas.height = h;
            const ctx = canvas.getContext("2d");
            ctx.drawImage(video, 0, 0, w, h);
            const dataUrl = canvas.toDataURL("image/png");
            const comma = dataUrl.indexOf(",");
            return comma >= 0 ? dataUrl.slice(comma + 1) : "";
        } catch (e) {
            // ユーザーのキャンセル/許可拒否(NotAllowedError) も例外になる。エディタは壊さず null を返す。
            console.warn("c2aiEditorClip.captureScreenPng failed", e);
            return null;
        } finally {
            // 取得後は共有トラックを必ず停止（ブラウザ上部の「共有中」表示を消す／リソース解放）。
            if (stream) stream.getTracks().forEach((t) => t.stop());
        }
    }

    // 公開 API。ここに載せ忘れると .NET からの呼び出しが実行時 undefined で落ちる。
    return { copyImagePng, readImagePng, copyText, downloadPng, saveImageAs, toPngBase64, captureScreenPng };
})();
