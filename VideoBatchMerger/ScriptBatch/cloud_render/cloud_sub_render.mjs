#!/usr/bin/env node
/**
 * VideoBatchStudio — Local Pinned Cloud Subtitle & FX Lossless Renderer (`cloud_sub_render.mjs`)
 * - Uses VideoBatchStudio's bundled Node.js + SHA256-verified `@napi-rs/canvas` (Rust Skia) + local `vk-kernel` JS modules.
 * - Never executes remote scripts or spawns `npm`; fetches only pure style JSON & `.ttf` font assets over HTTPS.
 * - Composites Cloud FX (`.webm` VP9+Alpha particles / borders / elements) + Cloud Subtitles (`S-*`, `O-*`, `C-*`)
 *   + optional Watermark PNG in a SINGLE FFmpeg pass.
 */
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import vm from 'node:vm';
import { once } from 'node:events';
import { spawn, spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';
import { performance } from 'node:perf_hooks';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_BASE_URL = 'https://vn-subtitle-cloud.fb-muse-dad32d.workers.dev';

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
  'reels-ae-typography.js',
];

function safeResolveSubpathWithin(baseDir, untrustedRel) {
  const cleanRel = String(untrustedRel || '').trim().replace(/\\/g, '/').replace(/^\/+/, '');
  if (!cleanRel || cleanRel.includes('..')) {
    throw new Error(`Invalid relative path: ${untrustedRel}`);
  }
  const absBase = path.resolve(baseDir) + path.sep;
  const resolved = path.resolve(baseDir, cleanRel);
  if (!resolved.startsWith(absBase)) {
    throw new Error(`Subpath traversal blocked: ${untrustedRel}`);
  }
  return resolved;
}

function buildAdventAdj(item, cliArgs, ov) {
  const adj = { ...(item?.adjustments || {}) };
  let scale = Number(adj.scale);
  if (!Number.isFinite(scale) || scale <= 0) scale = 1.0;
  const cliScale = Number(cliArgs.scale);
  if (Number.isFinite(cliScale) && cliScale > 0.3 && cliScale < 3.0 && Math.abs(cliScale - 1.0) > 0.005 && !item?.adjustments?.scale) {
    scale *= cliScale;
  }
  if (ov && Number.isFinite(Number(ov.fontSizeRatio)) && Number(ov.fontSizeRatio) > 0.2) {
    scale *= Number(ov.fontSizeRatio);
  }
  adj.scale = Math.max(0.4, Math.min(2.0, Math.round(scale * 1000) / 1000));

  let dy = Number(adj.dy) || 0;
  const cliDy = Number(cliArgs.dy);
  if (Number.isFinite(cliDy) && cliDy !== 0 && !item?.adjustments?.dy) dy += cliDy;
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

function createLocalAdventHost(napi, baseUrl, cacheDir, fontsCacheDir) {
  const adventCacheDir = path.join(cacheDir, 'advent-1');
  fs.mkdirSync(adventCacheDir, { recursive: true });
  fs.mkdirSync(fontsCacheDir, { recursive: true });
  const regKeys = new Set();

  const fetchAdventMedia = async (file) => {
    const cleanRel = String(file || '').trim().replace(/\\/g, '/').replace(/^\/+/, '');
    const relCache = safeResolveSubpathWithin(adventCacheDir, cleanRel);
    if (fs.existsSync(relCache) && fs.statSync(relCache).size > 0) return relCache;
    return ensureCachedFile(`${baseUrl}/advent/${encodeURI(cleanRel)}`, relCache);
  };

  return {
    create: (w, h) => napi.createCanvas(w, h),
    image: async (file) => napi.loadImage(await fetchAdventMedia(file)),
    font: async (family, relPath) => {
      const famStr = String(family || '').trim();
      if (!famStr) return true;
      let fp = null;
      if (relPath) {
        const cleanRel = String(relPath).replace(/^\/+/, '').replace(/\.\./g, '');
        const fname = path.basename(cleanRel);
        const dest = safeResolveWithin(fontsCacheDir, fname);
        try {
          fp = await ensureCachedFile(`${baseUrl}/r2/${encodeURI(cleanRel)}`, dest);
        } catch {}
      } else {
        const fname = `${famStr}.ttf`;
        const inFonts = safeResolveWithin(fontsCacheDir, fname);
        if (fs.existsSync(inFonts) && fs.statSync(inFonts).size > 0) {
          fp = inFonts;
        } else {
          try {
            fp = await fetchAdventMedia(fname);
          } catch {}
        }
      }
      if (fp && fs.existsSync(fp)) {
        const rk = `${famStr}|${fp}`;
        if (!regKeys.has(rk)) {
          napi.GlobalFonts.registerFromPath(fp, famStr);
          regKeys.add(rk);
        }
      }
      return true;
    },
  };
}

function assertSafeBaseUrl(rawUrl) {
  const u = new URL(rawUrl);
  const isLoopback = ['127.0.0.1', 'localhost', '::1', '[::1]'].includes(u.hostname);
  if (u.protocol !== 'https:' && !(u.protocol === 'http:' && isLoopback)) {
    throw new Error(`Unsafe --base-url protocol (${u.protocol}): HTTPS required.`);
  }
  return u.origin;
}

function safeResolveWithin(baseDir, untrustedName) {
  const clean = path.basename(String(untrustedName || '').trim());
  if (!clean || clean === '.' || clean === '..') {
    throw new Error(`Invalid filename: ${untrustedName}`);
  }
  const absBase = path.resolve(baseDir) + path.sep;
  const resolved = path.resolve(baseDir, clean);
  if (!resolved.startsWith(absBase)) {
    throw new Error(`Path traversal blocked: ${untrustedName}`);
  }
  return resolved;
}

function parseArgs(argv) {
  const out = {
    baseUrl: DEFAULT_BASE_URL,
    code: '',
    itemJson: '',
    video: '',
    srt: '',
    wordsJson: '',
    out: '',
    ffmpeg: 'ffmpeg',
    ffprobe: 'ffprobe',
    canvasDir: '',
    kernelDir: path.join(__dirname, 'vk-kernel'),
    cacheDir: path.join(os.homedir(), '.cache', 'VideoBatchStudio', 'CloudStyleCache'),
    elementsJson: '',
    overridesJson: '',
    watermarkPng: '',
    scale: '',
    dy: '',
    lh: '',
    ls: '',
    font: '',
    anim: '',
    bitratePreset: 1,
    hwEncoder: 'auto',
  };
  for (let i = 2; i < argv.length; i++) {
    const a = argv[i];
    const next = () => argv[++i] || '';
    if (a === '--base-url') out.baseUrl = next().replace(/\/+$/, '');
    else if (a === '--code') out.code = next();
    else if (a === '--item-json') out.itemJson = next();
    else if (a === '--video') out.video = next();
    else if (a === '--srt') out.srt = next();
    else if (a === '--words-json') out.wordsJson = next();
    else if (a === '--out') out.out = next();
    else if (a === '--ffmpeg') out.ffmpeg = next();
    else if (a === '--ffprobe') out.ffprobe = next();
    else if (a === '--canvas-dir') out.canvasDir = next();
    else if (a === '--kernel-dir') out.kernelDir = next();
    else if (a === '--cache-dir') out.cacheDir = next();
    else if (a === '--elements-json') out.elementsJson = next();
    else if (a === '--overrides-json') out.overridesJson = next();
    else if (a === '--watermark-png') out.watermarkPng = next();
    else if (a === '--scale') out.scale = next();
    else if (a === '--dy') out.dy = next();
    else if (a === '--lh') out.lh = next();
    else if (a === '--ls') out.ls = next();
    else if (a === '--font') out.font = next();
    else if (a === '--anim') out.anim = next();
    else if (a === '--bitrate-preset') out.bitratePreset = Number(next()) || 0;
    else if (a === '--hw-encoder') out.hwEncoder = next() || 'auto';
  }
  return out;
}

function loadLocalNapiCanvas(canvasDir) {
  const candidates = [];
  if (canvasDir) {
    candidates.push(path.join(canvasDir, 'node_modules', '@napi-rs', 'canvas', 'index.js'));
    candidates.push(path.join(canvasDir, '@napi-rs', 'canvas', 'index.js'));
  }
  candidates.push(path.join(__dirname, '..', '..', 'tools', 'cloud_render', 'node_modules', '@napi-rs', 'canvas', 'index.js'));
  for (const idxPath of candidates) {
    if (fs.existsSync(idxPath)) {
      const req = createRequire(idxPath);
      return req(idxPath);
    }
  }
  throw new Error('未找到本地云端字幕渲染引擎 (@napi-rs/canvas)，请在软件【组件 / 模型】中一键安装「云端字幕渲染引擎」。');
}

async function fetchBuffer(url) {
  assertSafeBaseUrl(url);
  const resp = await fetch(url, { headers: { 'User-Agent': 'VideoBatchStudio/10.1.0' } });
  if (!resp.ok) throw new Error(`HTTP ${resp.status} fetching ${url}`);
  return Buffer.from(await resp.arrayBuffer());
}

async function fetchJson(url) {
  assertSafeBaseUrl(url);
  const sep = url.includes('?') ? '&' : '?';
  const freshUrl = `${url}${sep}_t=${Date.now()}`;
  const resp = await fetch(freshUrl, {
    headers: { 'User-Agent': 'VideoBatchStudio/10.1.0', 'Cache-Control': 'no-cache' },
  });
  const text = await resp.text();
  let data;
  try { data = JSON.parse(text); } catch {
    throw new Error(`Invalid JSON from ${url}: ${text.slice(0, 200)}`);
  }
  if (!resp.ok || data.ok === false) {
    throw new Error(`API error from ${url}: ${JSON.stringify(data)}`);
  }
  return data;
}

async function ensureCachedFile(url, destPath) {
  fs.mkdirSync(path.dirname(destPath), { recursive: true });
  if (!fs.existsSync(destPath) || fs.statSync(destPath).size === 0) {
    const buf = await fetchBuffer(url);
    const tmp = `${destPath}.${process.pid}.part`;
    fs.writeFileSync(tmp, buf);
    fs.renameSync(tmp, destPath);
  }
  return destPath;
}

function mountVideoKitKernelInProcess(napi, kernelDir) {
  const { createCanvas, Path2D, Image: RawImage, DOMMatrix, DOMPoint, DOMRect } = napi;

  class PatchedImage extends RawImage {
    set src(val) {
      if (typeof val === 'string' && val.startsWith('data:image/svg+xml') && !val.includes(';base64,')) {
        const comma = val.indexOf(',');
        if (comma !== -1) {
          const decoded = decodeURIComponent(val.slice(comma + 1));
          super.src = Buffer.from(decoded, 'utf8');
          return;
        }
      }
      super.src = val;
    }
    get src() {
      return super.src;
    }
  }

  globalThis.window = globalThis;
  globalThis.self = globalThis;
  globalThis.__vnCreateCanvas = createCanvas;
  globalThis.Path2D = Path2D;
  globalThis.Image = PatchedImage;
  if (DOMMatrix) globalThis.DOMMatrix = DOMMatrix;
  if (DOMPoint) globalThis.DOMPoint = DOMPoint;
  if (DOMRect) globalThis.DOMRect = DOMRect;
  globalThis.devicePixelRatio = 1;
  globalThis.localStorage = { getItem: () => null, setItem: () => {}, removeItem: () => {} };
  if (!globalThis.navigator) {
    Object.defineProperty(globalThis, 'navigator', { value: { userAgent: 'VideoBatchStudio-NapiCanvas' }, configurable: true });
  }
  globalThis.requestAnimationFrame = (fn) => setTimeout(() => fn(performance.now()), 16);
  globalThis.cancelAnimationFrame = clearTimeout;
  globalThis.document = {
    createElement(tag) {
      const t = String(tag || '').toLowerCase();
      if (t === 'canvas') return createCanvas(1080, 1920);
      if (t === 'img') return new Image();
      return {
        style: {},
        getContext: () => createCanvas(2, 2).getContext('2d'),
        addEventListener: () => {},
      };
    },
    getElementById: () => null,
    querySelector: () => null,
    querySelectorAll: () => [],
    addEventListener: () => {},
    body: { appendChild: () => {} },
    fonts: { check: () => true, ready: Promise.resolve() },
  };

  for (const f of KERNEL_FILES) {
    const filePath = path.join(kernelDir, f);
    if (!fs.existsSync(filePath)) {
      throw new Error(`Missing local vk-kernel module: ${filePath}`);
    }
    const code = fs.readFileSync(filePath, 'utf8');
    vm.runInThisContext(code, { filename: f });
  }
}

function probeVideo(ffprobeBin, videoPath) {
  const res = spawnSync(
    ffprobeBin,
    [
      '-v', 'error',
      '-select_streams', 'v:0',
      '-show_entries', 'stream=width,height,r_frame_rate,duration',
      '-show_entries', 'format=duration',
      '-of', 'json',
      videoPath,
    ],
    { encoding: 'utf8' }
  );
  if (res.status !== 0) {
    throw new Error(`ffprobe failed on ${videoPath}: ${res.stderr}`);
  }
  const info = JSON.parse(res.stdout || '{}');
  const st = info.streams?.[0] || {};
  const width = Number(st.width) || 1080;
  const height = Number(st.height) || 1920;
  let fps = 30;
  if (st.r_frame_rate && st.r_frame_rate.includes('/')) {
    const [num, den] = st.r_frame_rate.split('/').map(Number);
    if (num > 0 && den > 0) fps = num / den;
  } else if (Number(st.r_frame_rate) > 0) {
    fps = Number(st.r_frame_rate);
  }
  if (!Number.isFinite(fps) || fps < 10 || fps > 120) fps = 30;
  const duration = Number(st.duration) || Number(info.format?.duration) || 6.0;
  return { width, height, fps, duration };
}

let _nvencChecked = null;
function detectWorkingNvenc(ffmpegBin, hwEncoder) {
  if (hwEncoder === 'cpu') return false;
  if (_nvencChecked !== null) return _nvencChecked;
  try {
    const r = spawnSync(
      ffmpegBin,
      ['-hide_banner', '-loglevel', 'error', '-f', 'lavfi', '-i', 'color=c=black:s=64x64:d=0.04', '-c:v', 'h264_nvenc', '-f', 'null', '-'],
      { encoding: 'utf8', timeout: 5000 }
    );
    _nvencChecked = r.status === 0;
  } catch {
    _nvencChecked = false;
  }
  return _nvencChecked;
}

function buildEncoderArgs(useNvenc, bitratePreset) {
  if (useNvenc) {
    if (bitratePreset === 2) return ['-c:v', 'h264_nvenc', '-preset', 'p4', '-rc', 'vbr', '-cq', '20', '-b:v', '6500k', '-maxrate', '8500k', '-bufsize', '16000k', '-pix_fmt', 'yuv420p'];
    if (bitratePreset === 0) return ['-c:v', 'h264_nvenc', '-preset', 'p4', '-rc', 'vbr', '-cq', '25', '-b:v', '3200k', '-maxrate', '4500k', '-bufsize', '8000k', '-pix_fmt', 'yuv420p'];
    return ['-c:v', 'h264_nvenc', '-preset', 'p4', '-rc', 'vbr', '-cq', '22', '-b:v', '4800k', '-maxrate', '6500k', '-bufsize', '12000k', '-pix_fmt', 'yuv420p'];
  }
  if (bitratePreset === 2) return ['-c:v', 'libx264', '-preset', 'veryfast', '-crf', '19', '-maxrate', '8500k', '-bufsize', '16000k', '-pix_fmt', 'yuv420p'];
  if (bitratePreset === 0) return ['-c:v', 'libx264', '-preset', 'veryfast', '-crf', '24', '-maxrate', '4500k', '-bufsize', '8000k', '-pix_fmt', 'yuv420p'];
  return ['-c:v', 'libx264', '-preset', 'veryfast', '-crf', '21', '-maxrate', '6500k', '-bufsize', '12000k', '-pix_fmt', 'yuv420p'];
}

function normalizeSubtitleText(s) {
  return String(s || '').normalize('NFC');
}

function parseSrtToRawCues(srtText) {
  const clean = String(srtText || '').replace(/^\uFEFF/, '').trim();
  if (!clean) return [];
  const toSec = (ts) => {
    const [h, m, s] = ts.replace(',', '.').split(':');
    return Number(h) * 3600 + Number(m) * 60 + parseFloat(s);
  };
  const cues = [];
  for (const block of clean.split(/\r?\n\r?\n+/)) {
    const lns = block.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
    if (lns.length < 2) continue;
    const ti = lns[1].includes('-->') ? 1 : 0;
    const m = lns[ti]?.match(/(\d+:\d+:\d+[,.]\d+)\s*-->\s*(\d+:\d+:\d+[,.]\d+)/);
    if (!m) continue;
    const text = normalizeSubtitleText(lns.slice(ti + 1).join('\n'));
    if (text) {
      cues.push({ start: toSec(m[1]), end: toSec(m[2]), text, _timeUnit: 'sec' });
    }
  }
  return cues;
}

function loadWordTimingsJson(wordsJsonPath) {
  if (!wordsJsonPath || !fs.existsSync(wordsJsonPath)) return [];
  try {
    const arr = JSON.parse(fs.readFileSync(wordsJsonPath, 'utf8').replace(/^\uFEFF/, ''));
    if (!Array.isArray(arr)) return [];
    return arr
      .map((w) => ({
        text: normalizeSubtitleText(w.text ?? w.word ?? '').trim(),
        start: Number(w.start),
        end: Number(w.end),
      }))
      .filter((w) => w.text && Number.isFinite(w.start) && Number.isFinite(w.end));
  } catch {
    return [];
  }
}

function attachExactWordTimings(cues, exactWords) {
  if (!Array.isArray(exactWords) || exactWords.length === 0) return null;
  // Build segments directly with exact word-level timings aligned to cues
  const out = [];
  let cursor = 0;
  for (const cue of cues) {
    const cueStart = Number(cue.start) || 0;
    const cueEnd = Number(cue.end) || cueStart + 0.2;
    const matched = [];
    while (cursor < exactWords.length && exactWords[cursor].end < cueStart - 0.15) {
      cursor++;
    }
    let idx = cursor;
    while (idx < exactWords.length) {
      const w = exactWords[idx];
      const mid = (w.start + w.end) * 0.5;
      if (mid > cueEnd + 0.12) break;
      if (mid >= cueStart - 0.12) {
        matched.push({
          word: w.text,
          text: w.text,
          start: Math.max(0, w.start),
          end: Math.max(w.start + 0.04, w.end),
        });
      }
      idx++;
    }
    if (matched.length > 0) {
      cursor = idx;
      out.push({
        start: matched[0].start,
        end: Math.max(cueEnd, matched[matched.length - 1].end),
        text: matched.map((x) => x.text).join(' '),
        words: matched,
        _timeUnit: 'sec',
      });
    } else {
      out.push(cue);
    }
  }
  return out;
}

function collectAllFontFamilies(item) {
  const set = new Set();
  if (item.font_family) set.add(item.font_family);
  const s = item.style || {};
  if (s.typography?.font_family) set.add(s.typography.font_family);
  if (s.raw_style_params?.font_family) set.add(s.raw_style_params.font_family);
  for (const lay of s.layers || []) {
    for (const k of ['font_family', 'scroll_title_font_family', 'title_font_family', 'body_font_family', 'footer_font_family']) {
      if (lay?.[k]) set.add(String(lay[k]).trim());
    }
  }
  return [...set].filter(Boolean);
}

async function ensureAndRegisterItemFonts(GlobalFonts, baseUrl, fontsCacheDir, item) {
  fs.mkdirSync(fontsCacheDir, { recursive: true });
  const registered = new Set();

  const fontEntries = [...(item.assets?.required_fonts || [])];
  if (item.assets?.emoji_fallback_font?.url) {
    fontEntries.push(item.assets.emoji_fallback_font);
  }
  for (const rf of fontEntries) {
    if (!rf?.url) continue;
    const rawName = rf.file || path.basename(new URL(rf.url).pathname);
    try {
      const localTtf = await ensureCachedFile(rf.url, safeResolveWithin(fontsCacheDir, rawName));
      if (rf.family && !registered.has(`${rf.family}|${localTtf}`)) {
        GlobalFonts.registerFromPath(localTtf, rf.family);
        registered.add(`${rf.family}|${localTtf}`);
      }
      if (rawName.toLowerCase() === 'bevietnampro-bold.ttf' && !registered.has(`BeVietnamPro-Bold|${localTtf}`)) {
        GlobalFonts.registerFromPath(localTtf, 'BeVietnamPro-Bold');
        registered.add(`BeVietnamPro-Bold|${localTtf}`);
      }
    } catch {}
  }

  const allNeeded = collectAllFontFamilies(item);
  const missingFams = allNeeded.filter((fam) => ![...registered].some((k) => k.startsWith(`${fam}|`)));
  if (missingFams.length > 0) {
    try {
      const regResp = await fetchJson(`${baseUrl}/api/v1/fonts`);
      const fontsMap = regResp.fonts || {};
      for (const fam of missingFams) {
        const info = fontsMap[fam];
        if (!info) continue;
        const ttfs = info.all_ttfs?.length ? info.all_ttfs : (info.web_ttf ? [info.web_ttf] : []);
        for (const fk of ttfs) {
          const fname = path.basename(fk);
          const localTtf = await ensureCachedFile(`${baseUrl}/r2/${encodeURI(fk)}`, safeResolveWithin(fontsCacheDir, fname));
          GlobalFonts.registerFromPath(localTtf, fam);
        }
      }
    } catch {}
  }
}

function buildEffectiveSubtitleStyle(item, cliArgs) {
  const def = globalThis.ReelsStyleEngine?.DEFAULT_SUBTITLE_STYLE || {};
  const s = item.style || {};
  const raw = s.raw_style_params || {};
  const merged = { ...def, ...raw };
  merged.box_connected = (raw.box_connected === true);
  const adj = item.adjustments;

  if (adj && adj.hasChanges) {
    const scale = Number(adj.scale) || 1;
    if (adj.font) merged.font_family = adj.font;
    if (typeof adj.bold === 'boolean') {
      merged.bold = adj.bold;
      merged.font_weight = adj.bold ? 800 : 400;
    }
    if (typeof adj.italic === 'boolean') merged.italic = adj.italic;
    if (scale !== 1) {
      merged.fontsize = Math.round((Number(merged.fontsize) || 84) * scale);
      if (merged.border_width) merged.border_width = Number(merged.border_width) * scale;
      if (merged.box_padding_x != null) merged.box_padding_x = Number(merged.box_padding_x) * scale;
      if (merged.box_padding_y != null) merged.box_padding_y = Number(merged.box_padding_y) * scale;
      if (merged.box_radius != null) merged.box_radius = Number(merged.box_radius) * scale;
      if (merged.line_spacing != null && Number(merged.line_spacing) > 4) {
        merged.line_spacing = Number(merged.line_spacing) * scale;
      }
    }
    if (adj.dy) {
      const baseY = Number.isFinite(Number(merged.pos_y)) ? Number(merged.pos_y) : 0.7;
      merged.pos_y = Math.max(0.12, Math.min(0.88, baseY + Number(adj.dy) / 100));
    }
    if (adj.lh && Number(adj.lh) !== 1) {
      const lh = Number(adj.lh);
      const curLs = Number(merged.line_spacing);
      if (curLs > 0 && curLs <= 4) merged.line_spacing = Math.round(curLs * lh * 100) / 100;
      else merged.line_spacing = Math.round(Math.max(12, Number.isFinite(curLs) ? curLs : 28) * lh);
    }
    if (adj.ls) merged.letter_spacing = (Number(merged.letter_spacing) || 0) + Number(adj.ls);
    if (adj.stroke_on !== null && adj.stroke_on !== undefined) {
      const strokeOn = Boolean(adj.stroke_on);
      merged.use_stroke = strokeOn;
      merged.stroke = strokeOn;
      if (strokeOn) {
        if (!(Number(merged.opacity_outline) > 20)) merged.opacity_outline = 255;
        if (adj.sw != null) {
          const effSw = Math.max(1, Number(adj.sw)) * scale;
          merged.border_width = effSw;
          merged.stroke_width = effSw;
        }
        if (adj.sc) {
          const hex = adj.sc.startsWith('#') ? adj.sc : `#${adj.sc}`;
          merged.color_outline = hex;
          merged.stroke_color = hex;
          merged.stroke_expand_enabled = false;
          merged.outline_gradient_enabled = false;
        }
      } else {
        merged.border_width = 0;
        merged.stroke_width = 0;
        merged.opacity_outline = 0;
      }
    }
    if (adj.box !== null && adj.box !== undefined) {
      const boxOn = adj.box === 1 || adj.box === true || adj.box === '1';
      merged.use_box = boxOn;
      merged.bg_enabled = boxOn;
    }
    if (merged.use_box) {
      if (adj.bo != null) {
        const op255 = Math.round((Number(adj.bo) / 100) * 255);
        merged.opacity_bg = op255;
        merged.bg_opacity = Number(adj.bo) / 100;
      }
      if (adj.br != null) {
        const radPx = Number(adj.br) * scale;
        merged.box_radius = radPx;
        merged.bg_radius = radPx;
      }
      if (adj.bc) {
        const hex = adj.bc.startsWith('#') ? adj.bc : `#${adj.bc}`;
        merged.color_bg = hex;
        merged.bg_color = hex;
      }
    }
    if (adj.anim && adj.anim !== 'default') {
      merged.anim_in_type = adj.anim;
      merged.box_wipe_enabled = adj.anim === 'box_wipe';
    }
  }

  // Apply direct local UI overrides (scale / dy) if not already applied via API query
  const cliScale = Number(cliArgs.scale);
  if (Number.isFinite(cliScale) && cliScale > 0.3 && cliScale < 3.0 && Math.abs(cliScale - 1.0) > 0.005 && !adj?.scale) {
    merged.fontsize = Math.round((Number(merged.fontsize) || 84) * cliScale);
    if (merged.border_width) merged.border_width = Number(merged.border_width) * cliScale;
    if (merged.box_padding_x != null) merged.box_padding_x = Number(merged.box_padding_x) * cliScale;
    if (merged.box_padding_y != null) merged.box_padding_y = Number(merged.box_padding_y) * cliScale;
    if (merged.box_radius != null) merged.box_radius = Number(merged.box_radius) * cliScale;
  }
  const cliDy = Number(cliArgs.dy);
  if (Number.isFinite(cliDy) && cliDy !== 0 && !adj?.dy) {
    const baseY = Number.isFinite(Number(merged.pos_y)) ? Number(merged.pos_y) : 0.72;
    merged.pos_y = Math.max(0.12, Math.min(0.88, baseY + cliDy / 100));
  }
  applyUserOverridesToSubtitleStyle(merged, cliArgs._overrides);
  return merged;
}

function applyUserOverridesToSubtitleStyle(merged, ov) {
  if (!ov || typeof ov !== 'object') return;
  if (ov.fontFamily) merged.font_family = String(ov.fontFamily);
  if (Number.isFinite(Number(ov.fontSize)) && Number(ov.fontSize) >= 16) {
    const origFs = Math.max(16, Number(merged.fontsize) || 84);
    const targetFs = Math.round(Number(ov.fontSize));
    const ratio = targetFs / origFs;
    merged.fontsize = targetFs;
    if (ov.strokeWidth == null && merged.border_width) merged.border_width = Number(merged.border_width) * ratio;
    if (merged.box_padding_x != null) merged.box_padding_x = Number(merged.box_padding_x) * ratio;
    if (merged.box_padding_y != null) merged.box_padding_y = Number(merged.box_padding_y) * ratio;
    if (merged.box_radius != null) merged.box_radius = Number(merged.box_radius) * ratio;
    if (merged.line_spacing != null && Number(merged.line_spacing) > 4) merged.line_spacing = Number(merged.line_spacing) * ratio;
  }
  if (typeof ov.bold === 'boolean') { merged.bold = ov.bold; merged.font_weight = ov.bold ? 800 : 400; }
  if (typeof ov.italic === 'boolean') merged.italic = ov.italic;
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
  if (ov.uppercase === true) merged.uppercase = true;
  if (ov.disableGlobalMask !== false) {
    merged.global_mask_enabled = false;
    merged.ambient_lighting_enabled = false;
    merged.ambient_glow_enabled = false;
  }
}

function applyUserOverridesToOverlayLayers(layers, ov) {
  if (!Array.isArray(layers) || !ov || typeof ov !== 'object') return;
  const deltaY = (ov.posYPercent != null && Number.isFinite(Number(ov.posYPercent)))
    ? ((Number(ov.posYPercent) - (Number(ov.basePosYPercent) || 75)) / 100) * 1920
    : 0;
  for (const lay of layers) {
    if (!lay || lay.fixed_text) continue;
    if (ov.fontFamily) lay.font_family = String(ov.fontFamily);
    if (Number.isFinite(Number(ov.fontSize)) && Number(ov.fontSize) >= 16) lay.fontsize = Math.round(Number(ov.fontSize));
    if (ov.textColor) lay.color = ov.textColor;
    if (ov.strokeColor) { lay.use_stroke = true; lay.stroke_color = ov.strokeColor; }
    if (ov.strokeWidth != null && Number.isFinite(Number(ov.strokeWidth))) {
      const sw = Math.max(0, Number(ov.strokeWidth));
      lay.use_stroke = sw > 0.05;
      lay.stroke_width = sw;
    }
    if (ov.highlightBoxColor) lay.bg_color = ov.highlightBoxColor;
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

function buildElementOverlayChains(elements, W, H, startInputIdx) {
  const extraInputs = [];
  const filterParts = [];
  let curV = '0:v';
  let idx = startInputIdx;

  for (let i = 0; i < elements.length; i++) {
    const el = elements[i];
    if (!el || !el.path || !fs.existsSync(el.path)) continue;
    // IMPORTANT: -c:v libvpx-vp9 BEFORE -i preserves VP9 Alpha channel (yuva420p)
    extraInputs.push('-c:v', 'libvpx-vp9', '-stream_loop', '-1', '-i', el.path);
    const inTag = `${idx}:v`;
    const scaledTag = `cel_s_${i}`;
    const outTag = `cel_o_${i}`;
    const curTag = curV === '0:v' ? '[0:v]' : `[${curV}]`;
    const opacity = Math.max(0.1, Math.min(1.0, (Number(el.opacityPct) > 0 ? Number(el.opacityPct) : 100) / 100));
    const alphaFx = opacity < 0.995 ? `,colorchannelmixer=aa=${opacity.toFixed(3)}` : '';

    if (el.mode === 'fullscreen') {
      const scalePct = Math.max(40, Math.min(140, Number(el.scalePct) > 0 ? Number(el.scalePct) : 100));
      const targetW = Math.max(32, Math.round((W * scalePct / 100) / 2) * 2);
      const targetH = Math.max(32, Math.round((H * scalePct / 100) / 2) * 2);
      let xy = '(W-w)/2:(H-h)/2';
      if (el.slot === 'particle' && Number.isFinite(Number(el.xPercent)) && Number.isFinite(Number(el.yPercent)) && Number(el.xPercent) >= 0 && Number(el.yPercent) >= 0) {
        const xn = Math.max(0, Math.min(1, Number(el.xPercent) / 100));
        const yn = Math.max(0, Math.min(1, Number(el.yPercent) / 100));
        xy = `W*${xn.toFixed(4)}-w/2:H*${yn.toFixed(4)}-h/2`;
      }
      filterParts.push(`[${inTag}]scale=${targetW}:${targetH}:flags=lanczos,format=rgba${alphaFx}[${scaledTag}]`);
      filterParts.push(`${curTag}[${scaledTag}]overlay=${xy}:format=auto:shortest=1[${outTag}]`);
    } else {
      const pct = Math.max(10, Math.min(100, Number(el.scalePct) > 0 ? Number(el.scalePct) : 30));
      const targetW = Math.max(32, Math.round((W * pct / 100) / 2) * 2);
      let xy = 'W-w-40:60';
      if (Number.isFinite(Number(el.xPercent)) && Number.isFinite(Number(el.yPercent)) && Number(el.xPercent) >= 0 && Number(el.yPercent) >= 0) {
        const xn = Math.max(0, Math.min(1, Number(el.xPercent) / 100));
        const yn = Math.max(0, Math.min(1, Number(el.yPercent) / 100));
        xy = `W*${xn.toFixed(4)}-w/2:H*${yn.toFixed(4)}-h/2`;
      } else {
        const pos = Number(el.pos) || 1;
        if (pos === 0) xy = '40:60';
        else if (pos === 1) xy = 'W-w-40:60';
        else if (pos === 2) xy = '40:H-h-180';
        else if (pos === 3) xy = 'W-w-40:H-h-180';
        else if (pos === 4) xy = '(W-w)/2:(H-h)/2';
      }
      filterParts.push(`[${inTag}]scale=${targetW}:-1:flags=lanczos,format=rgba${alphaFx}[${scaledTag}]`);
      filterParts.push(`${curTag}[${scaledTag}]overlay=${xy}:format=auto:shortest=1[${outTag}]`);
    }
    curV = outTag;
    idx++;
  }
  return { extraInputs, filterParts, curV, nextIdx: idx };
}

async function main() {
  const tStart = performance.now();
  const args = parseArgs(process.argv);
  if (!args.video || !args.out) {
    throw new Error('Usage: node cloud_sub_render.mjs --code <S-930|O-001|C-XXXX> --video <in.mp4> --out <out.mp4>');
  }
  args.baseUrl = assertSafeBaseUrl(args.baseUrl);
  const fontsCacheDir = path.join(args.cacheDir, 'fonts');
  fs.mkdirSync(path.dirname(path.resolve(args.out)), { recursive: true });

  let elements = [];
  if (args.elementsJson && fs.existsSync(args.elementsJson)) {
    try {
      const parsed = JSON.parse(fs.readFileSync(args.elementsJson, 'utf8').replace(/^\uFEFF/, ''));
      if (Array.isArray(parsed)) elements = parsed;
    } catch {}
  }

  let userOverrides = {};
  if (args.overridesJson && fs.existsSync(args.overridesJson)) {
    try {
      const parsedOv = JSON.parse(fs.readFileSync(args.overridesJson, 'utf8').replace(/^\uFEFF/, ''));
      if (parsedOv && typeof parsedOv === 'object') userOverrides = parsedOv;
    } catch {}
  }
  args._overrides = userOverrides;

  let item = null;
  if (args.itemJson && fs.existsSync(args.itemJson)) {
    const raw = JSON.parse(fs.readFileSync(args.itemJson, 'utf8').replace(/^\uFEFF/, ''));
    item = raw.item || raw;
  } else if (args.code) {
    const q = new URLSearchParams({ preview: '1' });
    for (const k of ['scale', 'dy', 'lh', 'ls', 'font', 'anim']) {
      if (args[k] !== '' && args[k] !== undefined) q.set(k, String(args[k]));
    }
    const resp = await fetchJson(`${args.baseUrl}/api/v1/items/${encodeURIComponent(args.code.trim())}?${q.toString()}`);
    item = resp.item;
  }

  const ffprobeBin = (args.ffprobe && args.ffprobe !== 'ffprobe') ? args.ffprobe : args.ffmpeg.replace(/ffmpeg(\.exe)?$/i, 'ffprobe$1');
  const meta = probeVideo(ffprobeBin, args.video);
  const W = meta.width;
  const H = meta.height;
  const fps = meta.fps;
  const useNvenc = detectWorkingNvenc(args.ffmpeg, args.hwEncoder);
  const vcodecArgs = buildEncoderArgs(useNvenc, args.bitratePreset);

  // If no canvas subtitle/overlay item, just composite elements + watermark in one pass
  if (!item || item.kind === 'element') {
    const chains = buildElementOverlayChains(elements, W, H, 1);
    let curV = chains.curV;
    let nextIdx = chains.nextIdx;
    const extraInputs = [...chains.extraInputs];
    const filterParts = [...chains.filterParts];

    if (args.watermarkPng && fs.existsSync(args.watermarkPng)) {
      extraInputs.push('-i', args.watermarkPng);
      const curTag = curV === '0:v' ? '[0:v]' : `[${curV}]`;
      filterParts.push(`${curTag}[${nextIdx}:v]overlay=0:0:format=auto[v_wm]`);
      curV = 'v_wm';
      nextIdx++;
    }

    const ffArgs = ['-y', '-hide_banner', '-loglevel', 'error', '-i', args.video, ...extraInputs];
    if (filterParts.length > 0) {
      ffArgs.push('-filter_complex', filterParts.join(';'), '-map', `[${curV}]`, '-map', '0:a?');
    } else {
      ffArgs.push('-map', '0:v', '-map', '0:a?');
    }
    ffArgs.push(...vcodecArgs, '-c:a', 'copy', '-movflags', '+faststart', args.out);
    const ff = spawnSync(args.ffmpeg, ffArgs, { encoding: 'utf8' });
    if (ff.status !== 0) throw new Error(`FFmpeg cloud FX overlay failed:\n${ff.stderr}`);
    console.log('PROGRESS:100');
    console.log(JSON.stringify({ ok: true, mode: 'elements_only', encoder: useNvenc ? 'h264_nvenc' : 'libx264', output: path.resolve(args.out) }));
    return;
  }

  // Headless In-Process Skia + Local Pinned VideoKit Kernel Pipeline
  const napi = loadLocalNapiCanvas(args.canvasDir);
  mountVideoKitKernelInProcess(napi, args.kernelDir);
  await ensureAndRegisterItemFonts(napi.GlobalFonts, args.baseUrl, fontsCacheDir, item);
  if (userOverrides.fontFamily) {
    const appFontsDir = path.join(__dirname, '..', '..', 'fonts');
    if (fs.existsSync(appFontsDir)) { try { napi.GlobalFonts.loadFontsFromDir(appFontsDir); } catch {} }
    const winFontsDir = path.join(process.env.WINDIR || 'C:\\Windows', 'Fonts');
    if (fs.existsSync(winFontsDir)) { try { napi.GlobalFonts.loadFontsFromDir(winFontsDir); } catch {} }
  }

  const totalFrames = Math.max(1, Math.round(meta.duration * fps));
  const outputDuration = totalFrames / fps;
  const designW = 1080;
  const designH = item.kind === 'overlay' ? 1920 : (Math.round(1080 * (H / W)) || 1920);
  const needScale = W !== designW || H !== designH;

  const useAdvent = item.style?.engine === 'advent-1' || item.usage_mode === 'advent_canvas';
  let canvas = napi.createCanvas(W, H);
  let ctx = canvas.getContext('2d');
  const renderer = (!useAdvent && globalThis.ReelsCanvasRenderer)
    ? new globalThis.ReelsCanvasRenderer(canvas)
    : null;

  let vStyle = null;
  let segments = [];
  let taskOverlays = [];
  let middleOvs = [];
  let regularOvs = [];
  let adventLang = 'vi';
  let adventAdj = {};
  let adventInput = null;
  let adventScratchCanvas = null;
  let bandY = 0;
  let bandH = H;

  if (useAdvent) {
    adventLang = item.style?.language === 'km' ? 'km' : 'vi';
    globalThis.adventHost = createLocalAdventHost(napi, args.baseUrl, args.cacheDir, fontsCacheDir);
    const adventPlayerPath = path.join(args.kernelDir, 'advent-player.js');
    if (!fs.existsSync(adventPlayerPath)) {
      throw new Error(`Missing local advent-player.js: ${adventPlayerPath}`);
    }
    const adventCode = fs.readFileSync(adventPlayerPath, 'utf8');
    vm.runInThisContext(adventCode, { filename: 'advent-player.js' });

    adventAdj = buildAdventAdj(item, args, userOverrides);
    await globalThis.Advent.prepare(item.style, adventLang, adventAdj);

    if (args.srt && fs.existsSync(args.srt) && !item.style?.png) {
      let rawCues = parseSrtToRawCues(fs.readFileSync(args.srt, 'utf8'));
      if (userOverrides.uppercase === true) {
        rawCues = rawCues.map((c) => ({ ...c, text: String(c.text || '').toUpperCase() }));
      }
      const exactWords = loadWordTimingsJson(args.wordsJson);
      if (exactWords.length > 0) {
        adventInput = attachExactWordTimings(rawCues, exactWords);
      } else {
        adventInput = rawCues.length ? rawCues : null;
      }
    }
    if (userOverrides.textOpacity != null && Number(userOverrides.textOpacity) < 100) {
      adventScratchCanvas = napi.createCanvas(W, H);
    }
  } else if (item.kind === 'overlay') {
    const rawLayers = Array.isArray(item.style?.layers) ? item.style.layers : [];
    taskOverlays = rawLayers.map((ov) => structuredClone(ov));
    if (args.srt && fs.existsSync(args.srt)) {
      const cues = parseSrtToRawCues(fs.readFileSync(args.srt, 'utf8'));
      if (cues.length > 0) {
        let joinedBody = cues.map((c) => c.text).join('\n');
        if (userOverrides.uppercase === true) joinedBody = joinedBody.toUpperCase();
        for (const ov of taskOverlays) {
          if (!ov.fixed_text) {
            if (ov.type === 'scroll') ov.content = joinedBody;
            else if (ov.type === 'textcard') ov.body_text = joinedBody;
          }
        }
      }
    }
    applyUserOverridesToOverlayLayers(taskOverlays, userOverrides);
    if (globalThis.ReelsScrollTiming?.renderingOverlay) {
      taskOverlays = taskOverlays.map((ov) =>
        globalThis.ReelsScrollTiming.renderingOverlay(ov, null, { bodyDuration: outputDuration })
      );
    }
    if (globalThis.ReelsOverlay?.prepareScrollWritingCursorImage) {
      for (const ov of taskOverlays) {
        if (ov && !ov.disabled && ov.type === 'scroll') {
          await globalThis.ReelsOverlay.prepareScrollWritingCursorImage(ov);
        }
      }
    }
    const sorted = taskOverlays
      .filter((ov) => ov && !ov.disabled)
      .slice()
      .sort((a, b) => (Number(a.z_index) || 0) - (Number(b.z_index) || 0));
    middleOvs = sorted.filter((ov) => ov.type === 'decor');
    regularOvs = sorted.filter((ov) => ov.type !== 'decor');
  } else {
    const effStyle = buildEffectiveSubtitleStyle(item, args);
    vStyle = typeof globalThis.getWritingVisualStyle === 'function'
      ? globalThis.getWritingVisualStyle(effStyle)
      : effStyle;
    await renderer.prepareWritingCursorImage(vStyle);

    let rawCues = [];
    if (args.srt && fs.existsSync(args.srt)) {
      rawCues = parseSrtToRawCues(fs.readFileSync(args.srt, 'utf8'));
      if (userOverrides.uppercase === true) {
        rawCues = rawCues.map((c) => ({ ...c, text: String(c.text || '').toUpperCase() }));
      }
    } else {
      const sample = normalizeSubtitleText(item.style?.sample_text_vi || 'VideoBatchStudio Cloud Subtitle Preview');
      rawCues = [{ start: 0.15, end: Math.max(0.5, outputDuration - 0.15), text: sample, _timeUnit: 'sec' }];
    }

    const HYPHEN_LOCK = '\uE01F';
    const exactWords = loadWordTimingsJson(args.wordsJson);
    let withWords;
    if (exactWords.length > 0) {
      const aligned = attachExactWordTimings(rawCues, exactWords);
      withWords = aligned.map((seg) => ({
        ...seg,
        text: String(seg.text || '').replace(/(?<=\p{L})-(?=\p{L})/gu, HYPHEN_LOCK),
        words: Array.isArray(seg.words)
          ? seg.words.map((w) => ({
              ...w,
              word: String(w.word || w.text || '').replace(/(?<=\p{L})-(?=\p{L})/gu, HYPHEN_LOCK),
              text: String(w.text || w.word || '').replace(/(?<=\p{L})-(?=\p{L})/gu, HYPHEN_LOCK),
            }))
          : undefined,
      }));
    } else {
      const protectedCues = rawCues.map((c) => ({
        ...c,
        text: String(c.text || '').replace(/(?<=\p{L})-(?=\p{L})/gu, HYPHEN_LOCK),
      }));
      withWords = globalThis.ReelsSubtitleProcessor.srtToSegmentsWithWords(protectedCues);
    }

    segments = globalThis.ReelsSubtitleProcessor.smartSegmentation(withWords, vStyle, designW, outputDuration);
    const restoreHyphen = (str) => (typeof str === 'string' ? str.replaceAll(HYPHEN_LOCK, '-') : str);
    for (const seg of segments) {
      if (seg.text) seg.text = restoreHyphen(seg.text);
      if (Array.isArray(seg.lines)) seg.lines = seg.lines.map(restoreHyphen);
      if (Array.isArray(seg.words)) {
        for (const w of seg.words) {
          if (w.word) w.word = restoreHyphen(w.word);
          if (w.text) w.text = restoreHyphen(w.text);
        }
      }
    }
    const fullScript = rawCues.map((c) => c.text).join(' ');
    renderer.setContextSegments(segments, fullScript);
  }

  const hasPersistentBgEffects = Boolean(
    vStyle && (
      (vStyle.global_mask_enabled && Number(vStyle.global_mask_opacity ?? 0.5) > 0.005) ||
      vStyle.ambient_lighting_enabled ||
      vStyle.ambient_glow_enabled ||
      vStyle.scrolling_mode ||
      vStyle.fullpage_typewriter ||
      vStyle.anim_in_type === 'rolling_rainbow_karaoke' ||
      vStyle.anim_in_type === 'rolling_quill_karaoke' ||
      vStyle.anim_in_type === 'kinetic_glow_stack'
    )
  );

  const canRoiCrop = !useAdvent
    && item.kind !== 'overlay'
    && !hasPersistentBgEffects
    && vStyle?.anim_in_type !== 'scatter_pop'
    && vStyle?.anim_in_type !== 'word_random_position'
    && !vStyle?.advanced_textbox_enabled;

  if (canRoiCrop) {
    const posYRaw = (typeof vStyle.pos_y === 'number' && vStyle.pos_y <= 1)
      ? vStyle.pos_y
      : ((Number(vStyle.pos_y) || designH * 0.85) / designH);
    const estLines = Math.max(2, Number(vStyle.wrap_lines) || 2);
    const estFsPx = (Number(vStyle.fontsize) || 84) * (H / designH);
    const minSafeH = Math.round(estFsPx * 1.45 * estLines + 260);
    bandH = Math.min(H, Math.max(Math.round(H * 0.44), minSafeH));
    if (bandH < H && bandH % 2 !== 0) bandH = Math.min(H, bandH + 1);
    bandY = Math.max(0, Math.min(H - bandH, Math.round(H * posYRaw - bandH / 2)));
    if (bandY % 2 !== 0 && bandY > 0) bandY -= 1;
    if (bandH < H) {
      canvas = napi.createCanvas(W, bandH);
      ctx = canvas.getContext('2d');
      renderer.ctx = ctx;
      renderer.canvas = canvas;
    }
  }

  // Build unified single-pass FFmpeg filtergraph: base video -> Cloud FX (.webm) -> Cloud Subtitle (pipe:0) -> optional Watermark
  const chains = buildElementOverlayChains(elements, W, H, 1);
  let curV = chains.curV;
  const subInputIdx = chains.nextIdx;
  const extraInputs = [
    ...chains.extraInputs,
    '-f', 'rawvideo',
    '-pix_fmt', 'rgba',
    '-s', `${W}x${bandH}`,
    '-r', String(fps),
    '-i', 'pipe:0',
  ];
  const filterParts = [...chains.filterParts];
  const preSubTag = curV === '0:v' ? '[0:v]' : `[${curV}]`;
  filterParts.push(`${preSubTag}[${subInputIdx}:v]overlay=0:${bandY}:format=auto:shortest=1[v_csub]`);
  curV = 'v_csub';
  let nextIdx = subInputIdx + 1;

  if (args.watermarkPng && fs.existsSync(args.watermarkPng)) {
    extraInputs.push('-i', args.watermarkPng);
    filterParts.push(`[${curV}][${nextIdx}:v]overlay=0:0:format=auto[v_wm]`);
    curV = 'v_wm';
    nextIdx++;
  }

  const ffArgs = [
    '-y',
    '-hide_banner',
    '-loglevel', 'error',
    '-i', args.video,
    ...extraInputs,
    '-filter_complex', filterParts.join(';'),
    '-map', `[${curV}]`,
    '-map', '0:a?',
    ...vcodecArgs,
    '-c:a', 'copy',
    '-movflags', '+faststart',
    args.out,
  ];

  const ffProc = spawn(args.ffmpeg, ffArgs, { stdio: ['pipe', 'ignore', 'pipe'] });
  let ffStderr = '';
  ffProc.stderr.on('data', (chunk) => { ffStderr += chunk.toString(); });
  let ffInputErr = null;
  ffProc.stdin.on('error', (err) => { ffInputErr = err; });

  const emptyFrameBuf = Buffer.alloc(W * bandH * 4, 0);
  const tRender0 = performance.now();
  let segCursor = 0;
  let emptyFramesFast = 0;
  let reusedFramesFast = 0;
  let prevStateKey = null;
  let prevFrameBuf = null;
  let lastProgressPct = -1;

  const animInType = vStyle?.anim_in_type || 'none';
  const animOutType = vStyle?.anim_out_type || 'none';
  const isTimeVaryingAnim = Boolean(
    vStyle && (
      vStyle.box_wipe_enabled ||
      animInType === 'box_wipe' ||
      animInType === 'typewriter' ||
      animInType === 'zoom_typewriter' ||
      vStyle.fullpage_typewriter ||
      vStyle.scrolling_mode ||
      animInType === 'wave' ||
      animInType === 'pendulum' ||
      animInType === 'floating' ||
      animInType === 'holy_glow' ||
      animInType === 'blur_sharp' ||
      animInType === 'kinetic_glow_stack' ||
      animInType === 'rolling_rainbow_karaoke' ||
      animInType === 'rolling_quill_karaoke' ||
      animInType === 'three_word_focus_stack' ||
      animInType === 'word_pop_random' ||
      animInType === 'word_pop_random_pulse' ||
      animInType === 'letter_jump' ||
      animInType === 'char_bounce' ||
      animInType === 'scatter_pop' ||
      animInType === 'word_random_position' ||
      animInType === 'feather_wipe' ||
      animInType === 'speech_feather_wipe' ||
      animInType === 'underline_sweep' ||
      animInType === 'flash_highlight' ||
      animInType === 'metronome' ||
      (vStyle.mixed_layout && vStyle.mixed_layout !== 'none') ||
      vStyle.stroke_expand_enabled ||
      vStyle.box_transition_enabled ||
      vStyle.spectrum_enabled ||
      (globalThis.ReelsAnimEngine?.isCharAnimType && globalThis.ReelsAnimEngine.isCharAnimType(animInType)) ||
      (globalThis.ReelsAeTypography?.isTimeVaryingAeStyle && globalThis.ReelsAeTypography.isTimeVaryingAeStyle(vStyle))
    )
  );
  const steadyInDur = (animInType !== 'none') ? (Number(vStyle?.anim_in_duration) || 0.32) : 0;
  const steadyOutDur = (animOutType !== 'none') ? (Number(vStyle?.anim_out_duration) || 0.25) : 0;

  for (let frameIdx = 0; frameIdx < totalFrames; frameIdx++) {
    if (ffInputErr) break;
    const pct = Math.min(99, Math.floor((frameIdx * 100) / totalFrames));
    if (pct >= lastProgressPct + 5) {
      lastProgressPct = pct;
      console.log(`PROGRESS:${pct}`);
    }

    const t = frameIdx / fps;
    let frameStateKey = null;

    if (useAdvent) {
      if (adventInput?.length && !item.style?.png && (t < adventInput[0].start - 0.22 || t > adventInput[adventInput.length - 1].end + 0.22)) {
        emptyFramesFast++;
        prevStateKey = null;
        prevFrameBuf = null;
        if (!ffProc.stdin.write(emptyFrameBuf)) await once(ffProc.stdin, 'drain');
        continue;
      }
      const userOpacity = (userOverrides.textOpacity != null && Number.isFinite(Number(userOverrides.textOpacity)))
        ? Math.max(0.1, Math.min(1.0, Number(userOverrides.textOpacity) / 100))
        : 1.0;
      if (adventScratchCanvas && userOpacity < 0.999) {
        globalThis.Advent.draw(adventScratchCanvas, item.style, t, adventLang, adventAdj, adventInput);
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        ctx.clearRect(0, 0, W, bandH);
        ctx.save();
        ctx.globalAlpha = userOpacity;
        ctx.drawImage(adventScratchCanvas, 0, 0);
        ctx.restore();
      } else {
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        globalThis.Advent.draw(canvas, item.style, t, adventLang, adventAdj, adventInput);
      }
    } else if (item.kind !== 'overlay') {
      while (segCursor < segments.length - 1 && (segments[segCursor].end || 0) < t) segCursor++;
      let activeSeg = null;
      let activeSegIdx = -1;
      const cand = segments[segCursor];
      if (cand && t >= (cand.start || 0) && t <= (cand.end || 0)) {
        activeSeg = cand;
        activeSegIdx = segCursor;
      } else {
        activeSegIdx = segments.findIndex((seg) => t >= (seg.start || 0) && t <= (seg.end || 0));
        activeSeg = activeSegIdx >= 0 ? segments[activeSegIdx] : null;
      }

      if (!activeSeg && (vStyle.scrolling_mode || vStyle.fullpage_typewriter || vStyle.anim_in_type === 'rolling_rainbow_karaoke' || vStyle.anim_in_type === 'rolling_quill_karaoke') && segments.length > 0) {
        let bestIdx = 0;
        for (let si = 0; si < segments.length; si++) {
          if ((segments[si].start || 0) <= t) bestIdx = si;
        }
        activeSegIdx = bestIdx;
        activeSeg = segments[bestIdx];
      }

      if (!activeSeg && !hasPersistentBgEffects) {
        emptyFramesFast++;
        prevStateKey = null;
        prevFrameBuf = null;
        if (!ffProc.stdin.write(emptyFrameBuf)) await once(ffProc.stdin, 'drain');
        continue;
      }

      if (activeSeg && !isTimeVaryingAnim) {
        const segStart = Number(activeSeg.start) || 0;
        const segEnd = Number(activeSeg.end) || 0;
        const inSteady = (steadyInDur <= 0 || t >= segStart + steadyInDur + 0.05)
          && (steadyOutDur <= 0 || t <= segEnd - steadyOutDur - 0.05);
        if (inSteady) {
          const wordsInfo = activeSeg.words || [];
          const segWords = wordsInfo.length > 0
            ? wordsInfo
            : String(activeSeg.edited_text || activeSeg.text || '').split(/\s+/).filter(Boolean);
          const totalW = Math.max(1, segWords.length);
          const segDur = Math.max(0.001, segEnd - segStart);
          let activeSpokenIdx = -1;
          let spokenCount = 0;
          for (let wi = 0; wi < totalW; wi++) {
            const wInfo = wi < wordsInfo.length ? wordsInfo[wi] : null;
            const ws = (wInfo && Number.isFinite(Number(wInfo.start))) ? Number(wInfo.start) : (segStart + segDur * (wi / totalW));
            const we = (wInfo && Number.isFinite(Number(wInfo.end))) ? Number(wInfo.end) : (segStart + segDur * ((wi + 1) / totalW));
            if (t >= ws - 1e-6) spokenCount++;
            if (activeSpokenIdx < 0 && t >= ws && (wi === totalW - 1 ? t <= we : t < we)) activeSpokenIdx = wi;
          }
          if (activeSpokenIdx < 0) {
            for (let wi = totalW - 1; wi >= 0; wi--) {
              const wInfo = wi < wordsInfo.length ? wordsInfo[wi] : null;
              const ws = (wInfo && Number.isFinite(Number(wInfo.start))) ? Number(wInfo.start) : (segStart + segDur * (wi / totalW));
              if (t >= ws - 1e-6) { activeSpokenIdx = wi; break; }
            }
            if (activeSpokenIdx < 0) activeSpokenIdx = 0;
          }
          let dynBoxSettled = true;
          if (vStyle.dyn_box_anim && activeSpokenIdx >= 0) {
            const wInfo = activeSpokenIdx < wordsInfo.length ? wordsInfo[activeSpokenIdx] : null;
            const activeWs = (wInfo && Number.isFinite(Number(wInfo.start))) ? Number(wInfo.start) : (segStart + segDur * (activeSpokenIdx / totalW));
            const dbDur = Number(vStyle.dyn_box_anim_duration) || 0.15;
            if (t < activeWs + dbDur + 0.03) dynBoxSettled = false;
          }
          if (dynBoxSettled) {
            frameStateKey = `${activeSegIdx}|${activeSpokenIdx}|${spokenCount}`;
            if (frameStateKey === prevStateKey && prevFrameBuf) {
              reusedFramesFast++;
              if (!ffProc.stdin.write(prevFrameBuf)) await once(ffProc.stdin, 'drain');
              continue;
            }
          }
        }
      }

      const userOffsetX = Number(userOverrides.offsetX) || 0;
      const userOpacity = (userOverrides.textOpacity != null && Number.isFinite(Number(userOverrides.textOpacity)))
        ? Math.max(0.1, Math.min(1.0, Number(userOverrides.textOpacity) / 100))
        : 1.0;

      ctx.clearRect(0, 0, W, bandH);
      ctx.save();
      if (bandY !== 0) ctx.translate(0, -bandY);
      if (needScale) ctx.scale(W / designW, H / designH);
      if (userOpacity < 0.999) ctx.globalAlpha = userOpacity;

      if (vStyle.global_mask_enabled && Number(vStyle.global_mask_opacity ?? 0.5) > 0) {
        ctx.save();
        ctx.globalAlpha = Math.max(0, Math.min(1, Number(vStyle.global_mask_opacity ?? 0.5)));
        ctx.fillStyle = vStyle.global_mask_color || '#000000';
        ctx.fillRect(0, 0, designW, designH);
        ctx.restore();
      }

      renderer.renderAmbientLightingBase?.(vStyle, designW, designH);
      const hasKinetic = vStyle.anim_in_type === 'kinetic_glow_stack'
        && typeof renderer.renderKineticGlowBackdrop === 'function';
      if (hasKinetic) renderer.renderKineticGlowBackdrop(vStyle, designW, designH);
      if (userOffsetX !== 0) ctx.translate(userOffsetX, 0);
      if (activeSeg) renderer.renderSubtitle(vStyle, activeSeg, t, designW, designH, false, hasKinetic);
      ctx.restore();
    } else {
      const userOffsetX = Number(userOverrides.offsetX) || 0;
      const userOpacity = (userOverrides.textOpacity != null && Number.isFinite(Number(userOverrides.textOpacity)))
        ? Math.max(0.1, Math.min(1.0, Number(userOverrides.textOpacity) / 100))
        : 1.0;
      ctx.clearRect(0, 0, W, bandH);
      ctx.save();
      if (needScale) ctx.scale(W / designW, H / designH);
      if (userOpacity < 0.999) ctx.globalAlpha = userOpacity;
      if (userOffsetX !== 0) ctx.translate(userOffsetX, 0);

      for (const group of [middleOvs, regularOvs]) {
        for (const ov of group) {
          ov._allOverlays = taskOverlays;
          const ovStart = parseFloat(ov.start || 0);
          const ovEnd = parseFloat(ov.end || 9999);
          if (t >= ovStart && (ov.type === 'scroll' || t <= ovEnd)) {
            ov._selected = false;
            ov._exporting = true;
            ov._exportDuration = outputDuration;
            globalThis.ReelsOverlay.drawOverlay(ctx, ov, t, designW, designH);
          }
        }
      }
      ctx.restore();
    }

    const imgData = ctx.getImageData(0, 0, W, bandH);
    const frameBuf = Buffer.from(imgData.data.buffer, imgData.data.byteOffset, imgData.data.byteLength);
    if (frameStateKey) {
      prevStateKey = frameStateKey;
      prevFrameBuf = frameBuf;
    } else {
      prevStateKey = null;
      prevFrameBuf = null;
    }
    if (!ffProc.stdin.write(frameBuf)) await once(ffProc.stdin, 'drain');
  }

  ffProc.stdin.end();
  const [exitCode] = await once(ffProc, 'close');
  if (exitCode !== 0) {
    throw new Error(`FFmpeg exited with code ${exitCode}:\n${ffStderr}`);
  }

  const renderSec = (performance.now() - tRender0) / 1000;
  const totalSec = (performance.now() - tStart) / 1000;
  console.log('PROGRESS:100');
  console.log(JSON.stringify({
    ok: true,
    mode: 'cloud_skia_lossless',
    encoder: useNvenc ? 'h264_nvenc' : 'libx264',
    code: item.id,
    kind: item.kind,
    frames: totalFrames,
    elements_count: elements.length,
    empty_frames_fast: emptyFramesFast,
    reused_frames_fast: reusedFramesFast,
    render_fps: Math.round((totalFrames / Math.max(0.01, renderSec)) * 10) / 10,
    total_sec: Math.round(totalSec * 100) / 100,
    output: path.resolve(args.out),
  }));
}

main().catch((err) => {
  console.error(JSON.stringify({ ok: false, error: err?.message || String(err) }));
  process.exit(1);
});
