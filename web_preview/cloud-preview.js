/**
 * VideoBatchStudio — 60FPS Local Cloud Subtitle & FX Live Preview Engine
 * - Lazily loads the 10 bundled local `vk-kernel` JS scripts from `https://app-cloud-kernel.local/`
 * - Loads cached `.ttf` fonts and `.webm` VP9+Alpha overlays from `https://app-cloud-cache.local/`
 * - Supports full local user overrides (font, size, bold/italic, text/stroke/highlight/box colors, X/Y position)
 *   and real-time 60FPS mouse dragging on the 9:16 preview stage.
 */
(function () {
    const KERNEL_HOST = 'https://app-cloud-kernel.local/';
    const KERNEL_FILES = [
        'reels-locale-text.js',
        'reels-text-direction.js',
        'reels-rich-text.js',
        'reels-anim-engine.js',
        'reels-style-engine.js',
        'reels-canvas-renderer.js',
        'reels-subtitle-processor.js',
        'reels-scroll-timing.js',
        'reels-audio-spectrum.js',
        'reels-overlay.js',
        'reels-ae-typography.js'
    ];

    function buildPreviewCuesFromText(rawText, isScrolling) {
        const clean = String(rawText || '').replace(/\s+/g, ' ').trim();
        if (!clean) return [{ start: 0, end: 3.0, text: 'Deus vai abrir portas!', _timeUnit: 'sec' }];

        const maxWords = isScrolling ? 5 : 6;
        const maxChars = isScrolling ? 28 : 34;
        const maxCues = isScrolling ? 5 : 3;

        const chunks = [];
        const hasSpaces = /\s/.test(clean);
        if (hasSpaces) {
            const words = clean.split(' ').filter(Boolean);
            let cur = [];
            let curLen = 0;
            for (const w of words) {
                const addLen = cur.length > 0 ? curLen + 1 + w.length : w.length;
                if (cur.length > 0 && (cur.length >= maxWords || addLen > maxChars)) {
                    chunks.push(cur.join(' '));
                    if (chunks.length >= maxCues) break;
                    cur = [w];
                    curLen = w.length;
                } else {
                    cur.push(w);
                    curLen = addLen;
                    if (cur.length >= 3 && /[.!?;:。！？；：]$/.test(w)) {
                        chunks.push(cur.join(' '));
                        if (chunks.length >= maxCues) { cur = []; break; }
                        cur = [];
                        curLen = 0;
                    }
                }
            }
            if (cur.length > 0 && chunks.length < maxCues) chunks.push(cur.join(' '));
        } else {
            const cjkMax = isScrolling ? 10 : 14;
            for (let i = 0; i < clean.length && chunks.length < maxCues; i += cjkMax) {
                chunks.push(clean.slice(i, i + cjkMax));
            }
        }
        if (chunks.length === 0) chunks.push(clean.slice(0, maxChars));

        const step = 3.0 / chunks.length;
        return chunks.map((ln, idx) => ({
            start: Math.round(idx * step * 1000) / 1000,
            end: Math.round((idx + 1) * step * 1000) / 1000,
            text: ln,
            _timeUnit: 'sec'
        }));
    }

    function buildAdventAdj(item, scaleOverride, dyOverride, ov) {
        const adj = { ...(item?.adjustments || {}) };
        let scale = Number(adj.scale);
        if (!Number.isFinite(scale) || scale <= 0) scale = 1.0;
        const scOv = Number(scaleOverride);
        if (Number.isFinite(scOv) && scOv > 0.3 && scOv < 3.0 && Math.abs(scOv - 1.0) > 0.005 && !item?.adjustments?.scale) {
            scale *= scOv;
        }
        if (ov && Number.isFinite(Number(ov.fontSizeRatio)) && Number(ov.fontSizeRatio) > 0.2) {
            scale *= Number(ov.fontSizeRatio);
        }
        adj.scale = Math.max(0.4, Math.min(2.0, Math.round(scale * 1000) / 1000));

        let dy = Number(adj.dy) || 0;
        const dyOv = Number(dyOverride);
        if (Number.isFinite(dyOv) && dyOv !== 0 && !item?.adjustments?.dy) dy += dyOv;
        if (ov && ov.posYPercent != null && Number.isFinite(Number(ov.posYPercent))) {
            const basePct = Number.isFinite(Number(ov.basePosYPercent)) ? Number(ov.basePosYPercent) : 53;
            dy += (Number(ov.posYPercent) - basePct);
        }
        adj.dy = Math.max(-42, Math.min(42, Math.round(dy * 10) / 10));

        let dx = Number(adj.dx) || 0;
        if (ov && ov.offsetX != null && Number.isFinite(Number(ov.offsetX))) {
            dx += (Number(ov.offsetX) / 1080) * 100;
        }
        adj.dx = Math.max(-42, Math.min(42, Math.round(dx * 10) / 10));

        if (ov && typeof ov === 'object') {
            if (ov.fontFamily) adj.font = String(ov.fontFamily);
            if (typeof ov.bold === 'boolean') adj.bold = ov.bold;
            if (typeof ov.italic === 'boolean') adj.italic = ov.italic;
            if (ov.textColor) adj.tc = ov.textColor;
            if (ov.highlightTextColor) adj.hc = ov.highlightTextColor;
            if (ov.strokeColor) { adj.stroke_on = true; adj.sc = ov.strokeColor; }
            if (ov.strokeWidth != null && Number.isFinite(Number(ov.strokeWidth))) {
                const sw = Math.max(0, Number(ov.strokeWidth));
                adj.stroke_on = sw > 0.05;
                adj.sw = sw;
            }
            if (ov.highlightBoxColor) { adj.box = true; adj.bc = ov.highlightBoxColor; }
            if (ov.highlightBoxOpacity != null && Number.isFinite(Number(ov.highlightBoxOpacity))) {
                adj.bo = Math.max(10, Math.min(100, Number(ov.highlightBoxOpacity)));
            }
        }
        return adj;
    }

    function applyUserOverridesToSubtitleStyle(merged, ov) {
        if (!ov || typeof ov !== 'object') return merged;
        if (ov.fontFamily) {
            merged.font_family = String(ov.fontFamily);
        }
        if (Number.isFinite(Number(ov.fontSize)) && Number(ov.fontSize) >= 16) {
            const origFs = Math.max(16, Number(merged.fontsize) || 84);
            const targetFs = Math.round(Number(ov.fontSize));
            const ratio = targetFs / origFs;
            merged.fontsize = targetFs;
            if (ov.strokeWidth == null && merged.border_width) merged.border_width = Number(merged.border_width) * ratio;
            if (merged.box_padding_x != null) merged.box_padding_x = Number(merged.box_padding_x) * ratio;
            if (merged.box_padding_y != null) merged.box_padding_y = Number(merged.box_padding_y) * ratio;
            if (merged.box_radius != null) merged.box_radius = Number(merged.box_radius) * ratio;
            if (merged.line_spacing != null && Number(merged.line_spacing) > 4) {
                merged.line_spacing = Number(merged.line_spacing) * ratio;
            }
        }
        if (typeof ov.bold === 'boolean') {
            merged.bold = ov.bold;
            merged.font_weight = ov.bold ? 800 : 400;
        }
        if (typeof ov.italic === 'boolean') {
            merged.italic = ov.italic;
        }
        if (ov.textColor) {
            merged.color_text = ov.textColor;
            merged.color_primary = ov.textColor;
            merged.tw_revealed_color = ov.textColor;
            merged.text_gradient_enabled = false;
            merged.primary_gradient_enabled = false;
            merged.fill_gradient_enabled = false;
        }
        if (ov.highlightTextColor) {
            merged.color_high = ov.highlightTextColor;
            merged.highlight_color = ov.highlightTextColor;
            merged.high_gradient_enabled = false;
        }
        if (ov.strokeColor) {
            merged.use_stroke = true;
            merged.stroke = true;
            merged.color_outline = ov.strokeColor;
            merged.stroke_color = ov.strokeColor;
            merged.tw_revealed_stroke_color = ov.strokeColor;
            merged.outline_gradient_enabled = false;
            merged.stroke_expand_enabled = false;
            if (!(Number(merged.opacity_outline) > 20)) merged.opacity_outline = 255;
        }
        if (ov.strokeWidth != null && Number.isFinite(Number(ov.strokeWidth))) {
            const sw = Math.max(0, Number(ov.strokeWidth));
            merged.use_stroke = sw > 0.05;
            merged.stroke = sw > 0.05;
            merged.border_width = sw;
            merged.stroke_width = sw;
            merged.opacity_outline = sw > 0.05 ? 255 : 0;
            if (sw <= 0.05) {
                merged.stroke_expand_enabled = false;
                merged.outline_gradient_enabled = false;
            }
        }
        if (ov.highlightBoxColor) {
            merged.color_bg = ov.highlightBoxColor;
            merged.bg_color = ov.highlightBoxColor;
            merged.color_high_bg = ov.highlightBoxColor;
            merged.bg_gradient_enabled = false;
            merged.adv_bg_gradient_enabled = false;
            merged.box_transition_enabled = false;
        }
        if (ov.highlightBoxOpacity != null && Number.isFinite(Number(ov.highlightBoxOpacity))) {
            const pct = Math.max(10, Math.min(100, Number(ov.highlightBoxOpacity)));
            const op255 = Math.round(pct * 2.55);
            merged.opacity_bg = op255;
            merged.bg_opacity = pct / 100;
            if (merged.dynamic_box) merged.opacity_high_bg = op255;
        }
        if (ov.posYPercent != null && Number.isFinite(Number(ov.posYPercent))) {
            merged.pos_y = Math.max(0.10, Math.min(0.92, Number(ov.posYPercent) / 100));
        }
        if (ov.uppercase === true) {
            merged.uppercase = true;
        }
        if (ov.disableGlobalMask !== false) {
            merged.global_mask_enabled = false;
            merged.ambient_lighting_enabled = false;
            merged.ambient_glow_enabled = false;
        }
        return merged;
    }

    function applyUserOverridesToOverlayLayers(layers, ov) {
        if (!Array.isArray(layers) || !ov || typeof ov !== 'object') return;
        const deltaY = (ov.posYPercent != null && Number.isFinite(Number(ov.posYPercent)))
            ? ((Number(ov.posYPercent) - (Number(ov.basePosYPercent) || 75)) / 100) * 1920
            : 0;
        for (const lay of layers) {
            if (!lay || lay.fixed_text) continue;
            if (ov.fontFamily) lay.font_family = String(ov.fontFamily);
            if (Number.isFinite(Number(ov.fontSize)) && Number(ov.fontSize) >= 16) {
                lay.fontsize = Math.round(Number(ov.fontSize));
            }
            if (ov.textColor) lay.color = ov.textColor;
            if (ov.strokeColor) {
                lay.use_stroke = true;
                lay.stroke_color = ov.strokeColor;
            }
            if (ov.strokeWidth != null && Number.isFinite(Number(ov.strokeWidth))) {
                const sw = Math.max(0, Number(ov.strokeWidth));
                lay.use_stroke = sw > 0.05;
                lay.stroke_width = sw;
            }
            if (ov.highlightBoxColor) {
                lay.bg_color = ov.highlightBoxColor;
            }
            if (ov.highlightBoxOpacity != null && Number.isFinite(Number(ov.highlightBoxOpacity))) {
                lay.bg_opacity = Math.max(0.1, Math.min(1.0, Number(ov.highlightBoxOpacity) / 100));
            }
            if (Math.abs(deltaY) > 1) {
                if (Number.isFinite(Number(lay.y))) lay.y = Number(lay.y) + deltaY;
                if (Number.isFinite(Number(lay.scroll_from_y))) lay.scroll_from_y = Number(lay.scroll_from_y) + deltaY;
                if (Number.isFinite(Number(lay.scroll_to_y))) lay.scroll_to_y = Number(lay.scroll_to_y) + deltaY;
            }
        }
    }

    class CloudPreviewBridge {
        constructor(stage) {
            this.stage = stage;
            this.kernelReady = false;
            this.kernelLoading = null;
            this.loadedKernelSeq = '';
            this.adventReady = false;
            this.adventLoading = null;
            this.loadedAdventSeq = '';
            this.pageKernelSeq = (() => {
                try { return new URLSearchParams(window.location.search).get('kseq') || ''; } catch (_) { return ''; }
            })();
            this.isAdventItem = false;
            this.adventLang = 'vi';
            this.adventAdj = {};
            this.adventInput = null;
            this.loadedFonts = new Set();
            this.fxVideos = [];
            this.fxHitBoxes = [];
            this.hoveredFxSlot = null;
            this.draggingFxSlot = null;
            this.cachedFxKey = '';
            this.cachedSubKey = '';
            this.payload = null;
            this.overrides = {};

            this.offCanvas = document.createElement('canvas');
            this.offCanvas.width = 1080;
            this.offCanvas.height = 1920;
            this.offCtx = this.offCanvas.getContext('2d');
            this.renderer = null;
            this.vStyle = null;
            this.segments = [];
            this.taskOverlays = [];
            this.middleOvs = [];
            this.regularOvs = [];
        }

        hasCloudSubtitle() {
            return Boolean(this.payload && this.payload.enabled && this.payload.item);
        }

        hasAnyFx() {
            return this.fxVideos.length > 0;
        }

        onSubtitleDragged(newOffsetX, newPercent) {
            if (!this.overrides) this.overrides = {};
            this.overrides.offsetX = Math.round(Number(newOffsetX) || 0);
            const pct = Math.max(12, Math.min(90, Math.round(Number(newPercent) || 75)));
            this.overrides.posYPercent = pct;
            if (this.vStyle) {
                this.vStyle.pos_y = pct / 100;
            }
        }

        getKernelSeqTag() {
            const pSeq = this.payload && this.payload.kernelSeq ? String(this.payload.kernelSeq) : '';
            return pSeq || this.pageKernelSeq || '0';
        }

        ensureKernelLoaded() {
            const seqTag = this.getKernelSeqTag();
            if (this.kernelReady && this.loadedKernelSeq === seqTag) return Promise.resolve(true);
            if (this.kernelLoading && this.loadedKernelSeq === seqTag) return this.kernelLoading;
            this.kernelReady = false;
            this.loadedKernelSeq = seqTag;
            this.kernelLoading = (async () => {
                for (const file of KERNEL_FILES) {
                    await new Promise((resolve) => {
                        const sc = document.createElement('script');
                        sc.src = KERNEL_HOST + file + '?seq=' + encodeURIComponent(seqTag);
                        sc.async = false;
                        sc.onload = () => resolve(true);
                        sc.onerror = () => resolve(false);
                        document.head.appendChild(sc);
                    });
                }
                this.kernelReady = typeof window.ReelsCanvasRenderer === 'function';
                return this.kernelReady;
            })();
            return this.kernelLoading;
        }

        ensureAdventLoaded() {
            const seqTag = this.getKernelSeqTag();
            if (this.adventReady && this.loadedAdventSeq === seqTag && window.Advent?.draw) return Promise.resolve(true);
            if (this.adventLoading && this.loadedAdventSeq === seqTag) return this.adventLoading;
            this.adventReady = false;
            this.loadedAdventSeq = seqTag;
            const self = this;
            this.adventLoading = (async () => {
                if (!window.adventHost) {
                    const imgCache = new Map();
                    const fontLoaded = new Set();
                    window.adventHost = {
                        create: (w, h) => Object.assign(document.createElement('canvas'), { width: w, height: h }),
                        image: async (file) => {
                            const cleanRel = String(file || '').trim().replace(/\\/g, '/').replace(/^\/+/, '');
                            if (imgCache.has(cleanRel)) return imgCache.get(cleanRel);
                            const cacheBase = (self.payload && self.payload.adventCacheBase) || 'https://app-cloud-cache.local/advent-1/';
                            const im = new Image();
                            im.src = cacheBase + cleanRel;
                            await im.decode();
                            imgCache.set(cleanRel, im);
                            return im;
                        },
                        font: async (family, relPath) => {
                            const key = String(family || '') + '|' + String(relPath || '');
                            if (fontLoaded.has(key)) return true;
                            fontLoaded.add(key);
                            const fontsBase = (self.payload && self.payload.fontsCacheBase) || 'https://app-cloud-cache.local/fonts/';
                            const fname = relPath
                                ? String(relPath).split('/').pop()
                                : (String(family || '') + '.ttf');
                            const candidates = [fontsBase + encodeURIComponent(fname)];
                            if (relPath) {
                                candidates.push('https://vn-subtitle-cloud.fb-muse-dad32d.workers.dev/r2/' + encodeURI(String(relPath).replace(/^\/+/, '')));
                            }
                            for (const url of candidates) {
                                try {
                                    const ff = new FontFace(family, `url("${url}")`, { weight: '100 900' });
                                    const loaded = await ff.load();
                                    document.fonts.add(loaded);
                                    return true;
                                } catch (_) { }
                            }
                            return true;
                        }
                    };
                }
                await new Promise((resolve) => {
                    const sc = document.createElement('script');
                    sc.src = KERNEL_HOST + 'advent-player.js?seq=' + encodeURIComponent(seqTag);
                    sc.async = false;
                    sc.onload = () => resolve(true);
                    sc.onerror = () => resolve(false);
                    document.head.appendChild(sc);
                });
                this.adventReady = typeof window.Advent?.draw === 'function';
                return this.adventReady;
            })();
            return this.adventLoading;
        }

        async loadFonts(fonts) {
            if (!Array.isArray(fonts) || fonts.length === 0) return;
            let loadedAny = false;
            for (const f of fonts) {
                if (!f || !f.family || !f.url) continue;
                const k = f.family + '|' + f.url;
                if (this.loadedFonts.has(k)) continue;
                this.loadedFonts.add(k);
                try {
                    const ff = new FontFace(f.family, `url("${f.url}")`);
                    const loaded = await ff.load();
                    document.fonts.add(loaded);
                    loadedAny = true;
                } catch (_) { }
            }
            if (loadedAny) this.stage.requestRender();
        }

        syncFxVideos(fxList) {
            const arr = Array.isArray(fxList) ? fxList : [];
            const prevByUrl = new Map();
            for (const oldItem of this.fxVideos) {
                if (oldItem && oldItem.url) prevByUrl.set(oldItem.url, oldItem);
            }

            const nextList = [];
            const keptUrls = new Set();
            for (const fx of arr) {
                if (!fx || !fx.url) continue;
                keptUrls.add(fx.url);
                let existing = prevByUrl.get(fx.url);
                let v = existing ? existing.video : null;
                if (!v) {
                    v = document.createElement('video');
                    v.muted = true;
                    v.loop = true;
                    v.playsInline = true;
                    v.crossOrigin = 'anonymous';
                    v.preload = 'auto';
                    v.src = fx.url;
                    v.addEventListener('loadeddata', () => {
                        v.play().catch(() => { });
                        this.stage.requestRender();
                    });
                    v.load();
                    v.play().catch(() => { });
                }
                const slot = fx.slot || (fx.mode === 'positioned' ? 'element' : 'particle');
                // 拖拽进行中保持实时拖拽坐标不被异步回包覆盖
                const keepDragPos = (this.draggingFxSlot && this.draggingFxSlot === slot && existing);
                nextList.push({
                    video: v,
                    url: fx.url,
                    slot: slot,
                    code: fx.code || '',
                    mode: fx.mode || 'fullscreen',
                    pos: Number(fx.pos ?? 1),
                    xPercent: keepDragPos ? existing.xPercent : Number(fx.xPercent ?? (slot === 'particle' ? 50 : -1)),
                    yPercent: keepDragPos ? existing.yPercent : Number(fx.yPercent ?? (slot === 'particle' ? 50 : -1)),
                    scalePct: Number(fx.scalePct > 0 ? fx.scalePct : (slot === 'element' ? 30 : 100)),
                    opacityPct: Number(fx.opacityPct > 0 ? fx.opacityPct : 100)
                });
            }

            // 彻底释放被替换或清除的旧特效视频，杜绝残留叠加
            for (const oldItem of this.fxVideos) {
                if (oldItem && !keptUrls.has(oldItem.url)) {
                    try { oldItem.video.pause(); oldItem.video.removeAttribute('src'); oldItem.video.load(); } catch (_) { }
                }
            }
            this.fxVideos = nextList;
            if (this.fxVideos.length > 0) {
                this.ensurePlaying();
            }
            this.stage.requestRender();
        }

        hitTestFx(mx, my) {
            // 优先命中动画元素，其次命中粒子特效（边框默认贴合画布不抢占拖拽）
            for (let i = this.fxHitBoxes.length - 1; i >= 0; i--) {
                const hb = this.fxHitBoxes[i];
                if (mx >= hb.x - 8 && mx <= hb.x + hb.w + 8 && my >= hb.y - 8 && my <= hb.y + hb.h + 8) {
                    return hb;
                }
            }
            return null;
        }

        onFxDragged(slot, xPct, yPct) {
            const item = this.fxVideos.find(f => f.slot === slot);
            if (!item) return;
            item.xPercent = Math.max(0, Math.min(100, Math.round(xPct)));
            item.yPercent = Math.max(0, Math.min(100, Math.round(yPct)));
        }

        onFxScaled(slot, scalePct) {
            const item = this.fxVideos.find(f => f.slot === slot);
            if (!item) return;
            const minS = slot === 'particle' ? 40 : 10;
            const maxS = slot === 'particle' ? 140 : 100;
            item.scalePct = Math.max(minS, Math.min(maxS, Math.round(scalePct)));
        }

        ensurePlaying() {
            if (!this.stage.isPlaying) {
                this.stage.isPlaying = true;
                const btn = document.getElementById('btn-play');
                if (btn) {
                    btn.textContent = '⏸️ 暂停';
                    btn.classList.add('active');
                }
            }
        }

        buildEffectiveSubtitleStyle(item, scaleOverride, dyOverride, userOverrides) {
            const def = window.ReelsStyleEngine?.DEFAULT_SUBTITLE_STYLE || {};
            const s = item.style || {};
            const raw = s.raw_style_params || {};
            const merged = { ...def, ...raw };
            merged.box_connected = (raw.box_connected === true);
            const adj = item.adjustments;

            if (adj && adj.hasChanges) {
                const sc = Number(adj.scale) || 1;
                if (adj.font) merged.font_family = adj.font;
                if (typeof adj.bold === 'boolean') { merged.bold = adj.bold; merged.font_weight = adj.bold ? 800 : 400; }
                if (typeof adj.italic === 'boolean') merged.italic = adj.italic;
                if (sc !== 1) {
                    merged.fontsize = Math.round((Number(merged.fontsize) || 84) * sc);
                    if (merged.border_width) merged.border_width = Number(merged.border_width) * sc;
                    if (merged.box_padding_x != null) merged.box_padding_x = Number(merged.box_padding_x) * sc;
                    if (merged.box_padding_y != null) merged.box_padding_y = Number(merged.box_padding_y) * sc;
                    if (merged.box_radius != null) merged.box_radius = Number(merged.box_radius) * sc;
                }
                if (adj.dy) {
                    const baseY = Number.isFinite(Number(merged.pos_y)) ? Number(merged.pos_y) : 0.72;
                    merged.pos_y = Math.max(0.12, Math.min(0.88, baseY + Number(adj.dy) / 100));
                }
                if (adj.anim && adj.anim !== 'default') {
                    merged.anim_in_type = adj.anim;
                    merged.box_wipe_enabled = adj.anim === 'box_wipe';
                }
            }

            const sc = Number(scaleOverride);
            if (Number.isFinite(sc) && sc > 0.3 && sc < 3.0 && Math.abs(sc - 1.0) > 0.005 && !adj?.scale) {
                merged.fontsize = Math.round((Number(merged.fontsize) || 84) * sc);
                if (merged.border_width) merged.border_width = Number(merged.border_width) * sc;
            }
            const dy = Number(dyOverride);
            if (Number.isFinite(dy) && dy !== 0 && !adj?.dy) {
                const baseY = Number.isFinite(Number(merged.pos_y)) ? Number(merged.pos_y) : 0.72;
                merged.pos_y = Math.max(0.12, Math.min(0.88, baseY + dy / 100));
            }

            applyUserOverridesToSubtitleStyle(merged, userOverrides);
            return merged;
        }

        async applyPayload(payload, sampleText) {
            this.payload = payload || null;
            this.overrides = (payload && payload.overrides && typeof payload.overrides === 'object') ? payload.overrides : {};
            this.syncFxVideos(payload?.fx || []);

            if (!this.hasCloudSubtitle()) {
                this.cachedSubKey = '';
                this.isAdventItem = false;
                this.adventInput = null;
                this.vStyle = null;
                this.segments = [];
                this.taskOverlays = [];
                this.middleOvs = [];
                this.regularOvs = [];
                return;
            }

            const ovKey = JSON.stringify(this.overrides);
            const subKey = `${this.getKernelSeqTag()}|${payload.key || payload.code}|${sampleText || ''}|${ovKey}`;
            this.loadFonts(payload.fonts || []);
            if (subKey === this.cachedSubKey && (this.isAdventItem || this.vStyle || this.taskOverlays.length > 0)) {
                return;
            }
            this.cachedSubKey = subKey;

            const item = this.payload.item;
            let text = (sampleText && sampleText.trim())
                ? sampleText.trim()
                : (item.style?.sample_text_vi || 'Deus vai abrir uma grande porta de milagres hoje!');
            if (this.overrides.uppercase === true) text = text.toUpperCase();

            if (item.style?.engine === 'advent-1' || item.usage_mode === 'advent_canvas') {
                const okAdv = await this.ensureAdventLoaded();
                if (!okAdv || !this.hasCloudSubtitle()) return;
                this.isAdventItem = true;
                this.adventLang = item.style?.language === 'km' ? 'km' : 'vi';
                this.adventAdj = buildAdventAdj(item, this.payload.scale, this.payload.dy, this.overrides);
                // 按成片 Whisper 实际断句密度切分短句（每句最多 5~6 词 / 34 字符），
                // 避免整段长文案塞进单句触发 Advent 自动缩字，确保预览字号与成片 1:1 一致
                const isScrollAdvent = item.kind === 'overlay' || Boolean(item.style?.effects?.scrolling_mode) ||
                    String(item.style?.selection || '').toUpperCase().startsWith('R');
                this.adventInput = buildPreviewCuesFromText(text, isScrollAdvent);
                this.vStyle = null;
                this.segments = [];
                this.taskOverlays = [];
                this.middleOvs = [];
                this.regularOvs = [];
                try {
                    await window.Advent.prepare(item.style, this.adventLang, this.adventAdj);
                } catch (e) {
                    console.warn('Advent prepare warning:', e);
                }
                this.ensurePlaying();
                this.stage.requestRender();
                return;
            }

            this.isAdventItem = false;
            const ok = await this.ensureKernelLoaded();
            if (!ok || !this.hasCloudSubtitle()) return;

            if (!this.renderer) {
                this.renderer = new window.ReelsCanvasRenderer(this.offCanvas);
            }

            if (item.kind === 'overlay') {
                const rawLayers = Array.isArray(item.style?.layers) ? item.style.layers : [];
                this.taskOverlays = rawLayers.map((ov) => JSON.parse(JSON.stringify(ov)));
                for (const ov of this.taskOverlays) {
                    if (!ov.fixed_text) {
                        if (ov.type === 'scroll') ov.content = text;
                        else if (ov.type === 'textcard') ov.body_text = text;
                    }
                }
                applyUserOverridesToOverlayLayers(this.taskOverlays, this.overrides);
                if (window.ReelsScrollTiming?.renderingOverlay) {
                    this.taskOverlays = this.taskOverlays.map((ov) =>
                        window.ReelsScrollTiming.renderingOverlay(ov, null, { bodyDuration: 3.0 })
                    );
                }
                if (window.ReelsOverlay?.prepareScrollWritingCursorImage) {
                    for (const ov of this.taskOverlays) {
                        if (ov && !ov.disabled && ov.type === 'scroll') {
                            try { await window.ReelsOverlay.prepareScrollWritingCursorImage(ov); } catch (_) { }
                        }
                    }
                }
                const sorted = this.taskOverlays
                    .filter((ov) => ov && !ov.disabled)
                    .slice()
                    .sort((a, b) => (Number(a.z_index) || 0) - (Number(b.z_index) || 0));
                this.middleOvs = sorted.filter((ov) => ov.type === 'decor');
                this.regularOvs = sorted.filter((ov) => ov.type !== 'decor');
                this.vStyle = null;
                this.segments = [];
            } else {
                const effStyle = this.buildEffectiveSubtitleStyle(item, this.payload.scale, this.payload.dy, this.overrides);
                this.vStyle = typeof window.getWritingVisualStyle === 'function'
                    ? window.getWritingVisualStyle(effStyle)
                    : effStyle;
                try { await this.renderer.prepareWritingCursorImage(this.vStyle); } catch (_) { }

                const rawCues = buildPreviewCuesFromText(text, false);
                const withWords = window.ReelsSubtitleProcessor.srtToSegmentsWithWords(rawCues);
                this.segments = window.ReelsSubtitleProcessor.smartSegmentation(withWords, this.vStyle, 1080, 3.0);
                this.renderer.setContextSegments(this.segments, rawCues.map(c => c.text).join(' '));
                this.taskOverlays = [];
                this.middleOvs = [];
                this.regularOvs = [];
            }

            this.ensurePlaying();
            this.stage.requestRender();
        }

        renderFxLayer(vctx, w, h) {
            this.fxHitBoxes = [];
            if (this.fxVideos.length === 0) return;
            const octx = this.stage.octx;

            for (const item of this.fxVideos) {
                const vid = item.video;
                if (!vid || vid.readyState < 2 || vid.videoWidth <= 0) continue;

                const op = Math.max(0.1, Math.min(1.0, (Number(item.opacityPct) || 100) / 100));
                let dx = 0, dy = 0, dw = w, dh = h;

                if (item.mode === 'fullscreen') {
                    const sc = Math.max(40, Math.min(140, Number(item.scalePct) || 100)) / 100;
                    dw = Math.round(w * sc);
                    dh = Math.round(h * sc);
                    if (item.slot === 'particle' && Number.isFinite(item.xPercent) && Number.isFinite(item.yPercent) && item.xPercent >= 0 && item.yPercent >= 0) {
                        dx = Math.round(w * (item.xPercent / 100) - dw / 2);
                        dy = Math.round(h * (item.yPercent / 100) - dh / 2);
                    } else {
                        dx = Math.round((w - dw) / 2);
                        dy = Math.round((h - dh) / 2);
                    }
                } else {
                    const pct = Math.max(10, Math.min(100, Number(item.scalePct) || 30)) / 100;
                    dw = Math.round(w * pct);
                    dh = Math.round(dw * (vid.videoHeight / Math.max(1, vid.videoWidth)));
                    if (Number.isFinite(item.xPercent) && Number.isFinite(item.yPercent) && item.xPercent >= 0 && item.yPercent >= 0) {
                        dx = Math.round(w * (item.xPercent / 100) - dw / 2);
                        dy = Math.round(h * (item.yPercent / 100) - dh / 2);
                    } else {
                        const marginX = Math.round(w * 0.037);
                        const marginTop = Math.round(h * 0.032);
                        const marginBot = Math.round(h * 0.095);
                        if (item.pos === 0) { dx = marginX; dy = marginTop; }
                        else if (item.pos === 1) { dx = w - dw - marginX; dy = marginTop; }
                        else if (item.pos === 2) { dx = marginX; dy = h - dh - marginBot; }
                        else if (item.pos === 3) { dx = w - dw - marginX; dy = h - dh - marginBot; }
                        else { dx = Math.round((w - dw) / 2); dy = Math.round((h - dh) / 2); }
                    }
                }

                vctx.save();
                if (op < 0.995) vctx.globalAlpha = op;
                vctx.drawImage(vid, dx, dy, dw, dh);
                vctx.restore();

                // 动画元素（以及粒子特效中心热区）支持鼠标直接拖拽与 Ctrl+滚轮缩放
                if (item.slot === 'element') {
                    const cxPct = Math.round(((dx + dw / 2) / Math.max(1, w)) * 100);
                    const cyPct = Math.round(((dy + dh / 2) / Math.max(1, h)) * 100);
                    const hb = { slot: 'element', code: item.code, x: dx, y: dy, w: dw, h: dh, xPercent: cxPct, yPercent: cyPct, scalePct: item.scalePct };
                    this.fxHitBoxes.push(hb);
                    if (octx && !this.stage.isLocked) {
                        const active = this.draggingFxSlot === 'element' || this.hoveredFxSlot === 'element';
                        octx.save();
                        octx.strokeStyle = active ? '#F59E0B' : 'rgba(251, 191, 36, 0.55)';
                        octx.lineWidth = active ? 1.8 : 1.2;
                        octx.setLineDash([4, 4]);
                        octx.strokeRect(dx - 2, dy - 2, dw + 4, dh + 4);
                        octx.fillStyle = active ? '#F59E0B' : 'rgba(251, 191, 36, 0.85)';
                        octx.font = 'bold 10px monospace';
                        octx.fillText(`[元素 ${item.code} ${cxPct}%,${cyPct}% 大小:${item.scalePct}%]`, Math.max(4, dx), Math.max(12, dy - 6));
                        octx.restore();
                    }
                } else if (item.slot === 'particle') {
                    const cxPct = Math.round(((dx + dw / 2) / Math.max(1, w)) * 100);
                    const cyPct = Math.round(((dy + dh / 2) / Math.max(1, h)) * 100);
                    const handleW = Math.min(w * 0.42, Math.max(76, dw * 0.42));
                    const handleH = Math.min(h * 0.28, Math.max(76, dh * 0.28));
                    const hx = Math.round(dx + (dw - handleW) / 2);
                    const hy = Math.round(dy + (dh - handleH) / 2);
                    const hb = { slot: 'particle', code: item.code, x: hx, y: hy, w: handleW, h: handleH, xPercent: cxPct, yPercent: cyPct, scalePct: item.scalePct };
                    // 插入数组前面，确保动画元素优先于粒子热区被点中
                    this.fxHitBoxes.unshift(hb);
                    if (octx && !this.stage.isLocked && (this.draggingFxSlot === 'particle' || this.hoveredFxSlot === 'particle')) {
                        octx.save();
                        octx.strokeStyle = '#60A5FA';
                        octx.lineWidth = 1.5;
                        octx.setLineDash([5, 4]);
                        octx.strokeRect(hx, hy, handleW, handleH);
                        octx.fillStyle = '#93C5FD';
                        octx.font = 'bold 10px monospace';
                        octx.fillText(`[粒子 ${item.code} ${cxPct}%,${cyPct}% 大小:${item.scalePct}%]`, Math.max(4, hx), Math.max(12, hy - 6));
                        octx.restore();
                    }
                }
            }
        }

        renderSubtitleLayer(vctx, w, h, currentTimeMs) {
            if (!this.hasCloudSubtitle()) return false;
            if (this.isAdventItem) {
                if (!this.adventReady || !window.Advent?.draw) return false;
            } else if (!this.kernelReady) {
                return false;
            }
            const item = this.payload.item;
            const t = Math.max(0.05, Math.min(2.95, (currentTimeMs || 0) / 1000.0));
            const ctx = this.offCtx;
            ctx.clearRect(0, 0, 1080, 1920);

            // 拖拽时直接响应实时坐标，松手后由 overrides 持久化接管
            const isDraggingSub = this.stage.dragTarget === 'subtitle';
            const liveOffsetX = isDraggingSub
                ? (Number(this.stage.state.subtitleOffsetX) || 0)
                : (Number(this.overrides.offsetX) || 0);
            const defaultPosY = this.isAdventItem
                ? (Number(item.style?.layout?.pos_y_norm) || 0.533)
                : (this.vStyle && Number.isFinite(Number(this.vStyle.pos_y)) ? Number(this.vStyle.pos_y) : 0.72);
            const livePosYNorm = isDraggingSub
                ? Math.max(0.10, Math.min(0.92, (Number(this.stage.state.subtitleVerticalPercent) || 53) / 100))
                : (this.overrides.posYPercent != null
                    ? Math.max(0.10, Math.min(0.92, Number(this.overrides.posYPercent) / 100))
                    : defaultPosY);

            const textOpacity = (this.overrides.textOpacity != null && Number.isFinite(Number(this.overrides.textOpacity)))
                ? Math.max(0.1, Math.min(1.0, Number(this.overrides.textOpacity) / 100))
                : 1.0;

            try {
                if (this.isAdventItem) {
                    const liveAdj = isDraggingSub
                        ? {
                            ...this.adventAdj,
                            dx: Math.max(-42, Math.min(42, (liveOffsetX / 1080) * 100)),
                            dy: Math.max(-42, Math.min(42, (Number(this.stage.state.subtitleVerticalPercent) - (Number(this.overrides.basePosYPercent) || Math.round(defaultPosY * 100)))))
                        }
                        : this.adventAdj;
                    window.Advent.draw(this.offCanvas, item.style, t, this.adventLang, liveAdj, this.adventInput);
                    vctx.save();
                    if (textOpacity < 0.999) vctx.globalAlpha = textOpacity;
                    vctx.drawImage(this.offCanvas, 0, 0, w, h);
                    vctx.restore();
                } else {
                    ctx.save();
                    if (textOpacity < 0.999) ctx.globalAlpha = textOpacity;

                    if (item.kind === 'overlay') {
                        const dragDeltaY = isDraggingSub
                            ? ((Number(this.stage.state.subtitleVerticalPercent) - (Number(this.overrides.basePosYPercent) || 75)) / 100) * 1920
                            : 0;
                        if (liveOffsetX !== 0 || dragDeltaY !== 0) {
                            ctx.translate(liveOffsetX, dragDeltaY);
                        }
                        for (const group of [this.middleOvs, this.regularOvs]) {
                            for (const ov of group) {
                                ov._allOverlays = this.taskOverlays;
                                ov._selected = false;
                                ov._exporting = true;
                                ov._exportDuration = 3.0;
                                window.ReelsOverlay.drawOverlay(ctx, ov, t, 1080, 1920);
                            }
                        }
                    } else if (this.vStyle && this.segments.length > 0 && this.renderer) {
                        const savedPosY = this.vStyle.pos_y;
                        if (isDraggingSub) this.vStyle.pos_y = livePosYNorm;

                        if (this.vStyle.global_mask_enabled && Number(this.vStyle.global_mask_opacity ?? 0.5) > 0) {
                            ctx.save();
                            ctx.globalAlpha = Math.max(0, Math.min(1, Number(this.vStyle.global_mask_opacity ?? 0.5)));
                            ctx.fillStyle = this.vStyle.global_mask_color || '#000000';
                            ctx.fillRect(0, 0, 1080, 1920);
                            ctx.restore();
                        }
                        this.renderer.renderAmbientLightingBase?.(this.vStyle, 1080, 1920);
                        const hasKinetic = this.vStyle.anim_in_type === 'kinetic_glow_stack'
                            && typeof this.renderer.renderKineticGlowBackdrop === 'function';
                        if (hasKinetic) this.renderer.renderKineticGlowBackdrop(this.vStyle, 1080, 1920);

                        if (liveOffsetX !== 0) ctx.translate(liveOffsetX, 0);
                        let activeSeg = this.segments.find((seg) => t >= (seg.start || 0) && t <= (seg.end || 0)) || this.segments[0];
                        if (activeSeg) {
                            this.renderer.renderSubtitle(this.vStyle, activeSeg, t, 1080, 1920, false, hasKinetic);
                        }
                        if (isDraggingSub) this.vStyle.pos_y = savedPosY;
                    }
                    ctx.restore();

                    vctx.drawImage(this.offCanvas, 0, 0, w, h);
                }

                // 更新鼠标拖拽命中热区（支持直接在 9:16 预览图上拖拽云端字幕 X/Y 位置）
                const boxW = Math.round(w * 0.84);
                const boxH = Math.round(h * 0.18);
                const cx = Math.round(w * 0.5 + (liveOffsetX / 1080) * w);
                const cy = Math.round(h * livePosYNorm);
                this.stage.subtitleBounds = {
                    x: Math.max(4, Math.min(w - boxW - 4, cx - boxW / 2)),
                    y: Math.max(10, Math.min(h - boxH - 10, cy - boxH / 2)),
                    w: boxW,
                    h: boxH
                };
                if (isDraggingSub && this.stage.octx) {
                    const b = this.stage.subtitleBounds;
                    this.stage.octx.save();
                    this.stage.octx.strokeStyle = '#38BDF8';
                    this.stage.octx.lineWidth = 1.5;
                    this.stage.octx.setLineDash([5, 4]);
                    this.stage.octx.strokeRect(b.x, b.y, b.w, b.h);
                    this.stage.octx.restore();
                }

                return true;
            } catch (e) {
                console.error('CloudPreview render error:', e);
                return false;
            }
        }
    }

    window.CloudPreviewBridge = CloudPreviewBridge;
})();
