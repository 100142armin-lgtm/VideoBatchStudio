#!/usr/bin/env node
/**
 * VideoBatchStudio — Ed25519 + SHA-256 Verified Cloud Kernel Updater
 *
 * Security Guarantees:
 * 1. Pinned official Ed25519 public key (hardcoded, never read from network/env).
 * 2. Strict Ed25519 signature verification over `${engine_version}|${engine_seq}|${sha256}`.
 * 3. Strict SHA-256 verification of the raw `kernel-bundle.json` bytes.
 * 4. Monotonic TUF anti-rollback check (`manifest.engine_seq > currentSeq`).
 * 5. Strict 12-file allowlist (pure canvas rendering JS only; never extracts CLI scripts or executables).
 * 6. Isolated staging directory + full VM load smoke self-test before atomic `active.json` switch.
 * 7. Bundled `ScriptBatch/cloud_render/vk-kernel` is NEVER modified, guaranteeing instant 1-click rollback.
 */
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import crypto from 'node:crypto';

const PINNED_ED25519_PUBLIC_KEY_PEM = `-----BEGIN PUBLIC KEY-----
MCowBQYDK2VwAyEAY3FqfdNvfDdXqT/DLYL9yEdCq/LnqDHIxZXiR9lzF2M=
-----END PUBLIC KEY-----
`;

const SAFE_VERSION_RE = /^[0-9]+\.[0-9]+\.[0-9]+(?:-[a-zA-Z0-9._-]+)?$/;

// Strict allowlist: bundle key -> local target filename inside seq_<N>/
const ALLOWED_FILES = [
  ['vk-kernel/reels-locale-text.js', 'reels-locale-text.js'],
  ['vk-kernel/reels-text-direction.js', 'reels-text-direction.js'],
  ['vk-kernel/reels-rich-text.js', 'reels-rich-text.js'],
  ['vk-kernel/reels-anim-engine.js', 'reels-anim-engine.js'],
  ['vk-kernel/reels-style-engine.js', 'reels-style-engine.js'],
  ['vk-kernel/reels-canvas-renderer.js', 'reels-canvas-renderer.js'],
  ['vk-kernel/reels-subtitle-processor.js', 'reels-subtitle-processor.js'],
  ['vk-kernel/reels-scroll-timing.js', 'reels-scroll-timing.js'],
  ['vk-kernel/reels-audio-spectrum.js', 'reels-audio-spectrum.js'],
  ['vk-kernel/reels-overlay.js', 'reels-overlay.js'],
  ['vk-kernel/reels-ae-typography.js', 'reels-ae-typography.js'],
  ['advent/player.js', 'advent-player.js'],
];

function parseArgs(argv) {
  const out = {
    manifestJson: '',
    bundleJson: '',
    cacheDir: '',
    currentSeq: 0,
    allowSameSeq: false,
  };
  for (let i = 2; i < argv.length; i++) {
    const a = argv[i];
    const next = () => argv[++i] || '';
    if (a === '--manifest-json') out.manifestJson = next();
    else if (a === '--bundle-json') out.bundleJson = next();
    else if (a === '--cache-dir') out.cacheDir = next();
    else if (a === '--current-seq') out.currentSeq = Number(next()) || 0;
    else if (a === '--allow-same-seq') out.allowSameSeq = true;
  }
  return out;
}

function runVmSmokeSelfTest(stageDir) {
  const noop = () => {};
  const stubCtx = {
    save: noop, restore: noop, scale: noop, translate: noop, rotate: noop,
    setTransform: noop, clearRect: noop, fillRect: noop, strokeRect: noop,
    beginPath: noop, closePath: noop, moveTo: noop, lineTo: noop, arc: noop,
    rect: noop, roundRect: noop, clip: noop, fill: noop, stroke: noop,
    drawImage: noop, fillText: noop, strokeText: noop, setLineDash: noop,
    measureText: (t) => ({ width: String(t || '').length * 14 }),
    createLinearGradient: () => ({ addColorStop: noop }),
    createRadialGradient: () => ({ addColorStop: noop }),
  };
  const makeStubCanvas = (w = 1080, h = 1920) => ({
    width: w,
    height: h,
    getContext: () => stubCtx,
  });

  const sandbox = {
    console,
    Math,
    Date,
    JSON,
    Map,
    Set,
    WeakMap,
    WeakSet,
    Promise,
    Array,
    Object,
    String,
    Number,
    Boolean,
    RegExp,
    Error,
    TypeError,
    RangeError,
    Uint8Array,
    Uint8ClampedArray,
    Float32Array,
    Int32Array,
    ArrayBuffer,
    URL,
    URLSearchParams,
    Intl,
    setTimeout,
    clearTimeout,
    parseInt,
    parseFloat,
    isNaN,
    isFinite,
    encodeURI,
    encodeURIComponent,
    decodeURI,
    decodeURIComponent,
    devicePixelRatio: 1,
    requestAnimationFrame: (fn) => setTimeout(() => fn(Date.now()), 16),
    cancelAnimationFrame: clearTimeout,
    localStorage: { getItem: () => null, setItem: noop, removeItem: noop },
    navigator: { userAgent: 'VideoBatchStudio-SelfTest' },
    Image: class StubImage {},
    Path2D: class StubPath2D {},
    document: {
      createElement: (tag) => (String(tag).toLowerCase() === 'canvas' ? makeStubCanvas() : { style: {}, addEventListener: noop }),
      getElementById: () => null,
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener: noop,
      body: { appendChild: noop },
      fonts: { check: () => true, add: noop, ready: Promise.resolve() },
    },
    __vnCreateCanvas: makeStubCanvas,
  };
  sandbox.globalThis = sandbox;
  sandbox.window = sandbox;
  sandbox.self = sandbox;

  const ctx = vm.createContext(sandbox);
  for (const [, localName] of ALLOWED_FILES) {
    const fp = path.join(stageDir, localName);
    const code = fs.readFileSync(fp, 'utf8');
    vm.runInContext(code, ctx, { filename: localName, timeout: 10000 });
  }

  if (typeof sandbox.ReelsCanvasRenderer !== 'function') {
    throw new Error('内核自检失败：缺少 ReelsCanvasRenderer');
  }
  if (typeof sandbox.ReelsOverlay?.drawOverlay !== 'function') {
    throw new Error('内核自检失败：缺少 ReelsOverlay.drawOverlay');
  }
  if (typeof sandbox.ReelsSubtitleProcessor?.smartSegmentation !== 'function') {
    throw new Error('内核自检失败：缺少 ReelsSubtitleProcessor.smartSegmentation');
  }
  if (typeof sandbox.Advent?.draw !== 'function' || typeof sandbox.Advent?.prepare !== 'function') {
    throw new Error('内核自检失败：缺少 Advent.draw / Advent.prepare');
  }
}

function pruneOldKernels(kernelsRoot, keepDirName) {
  try {
    const entries = fs.readdirSync(kernelsRoot, { withFileTypes: true })
      .filter((d) => d.isDirectory() && /^seq_\d+$/.test(d.name))
      .map((d) => ({
        name: d.name,
        seq: Number(d.name.slice(4)) || 0,
      }))
      .sort((a, b) => b.seq - a.seq);

    let kept = 0;
    for (const item of entries) {
      if (item.name === keepDirName || kept < 3) {
        kept++;
        continue;
      }
      try {
        fs.rmSync(path.join(kernelsRoot, item.name), { recursive: true, force: true });
      } catch {}
    }
  } catch {}
}

function main() {
  const args = parseArgs(process.argv);
  if (!args.manifestJson || !args.bundleJson || !args.cacheDir) {
    throw new Error('缺少必要参数：--manifest-json / --bundle-json / --cache-dir');
  }
  if (!fs.existsSync(args.manifestJson)) {
    throw new Error(`找不到清单文件：${args.manifestJson}`);
  }
  if (!fs.existsSync(args.bundleJson)) {
    throw new Error(`找不到内核包文件：${args.bundleJson}`);
  }

  const manifest = JSON.parse(fs.readFileSync(args.manifestJson, 'utf8').replace(/^\uFEFF/, ''));
  const version = String(manifest?.engine_version || '').trim();
  const manifestSeq = Number(manifest?.engine_seq);
  const expectedSha = String(manifest?.sha256 || '').trim().toLowerCase();
  const sigB64 = String(manifest?.ed25519_sig || '').trim();

  if (!SAFE_VERSION_RE.test(version)) {
    throw new Error(`非法版本号格式：${version}`);
  }
  if (!Number.isInteger(manifestSeq) || manifestSeq <= 0) {
    throw new Error(`非法版本序号：${manifest?.engine_seq}`);
  }
  if (!/^[a-f0-9]{64}$/.test(expectedSha)) {
    throw new Error('清单缺少有效的 SHA-256 校验值');
  }
  if (!sigB64) {
    throw new Error('清单缺少 Ed25519 官方签名');
  }

  // 1) TUF Anti-Rollback Protection
  if (manifestSeq < args.currentSeq || (!args.allowSameSeq && manifestSeq === args.currentSeq)) {
    throw new Error(`防回滚保护拦截：远端版本序号 (${manifestSeq}) 不高于当前版本 (${args.currentSeq})`);
  }

  // 2) Ed25519 Cryptographic Signature Verification
  const signedPayload = Buffer.from(`${version}|${manifestSeq}|${expectedSha}`, 'utf8');
  let sigOk = false;
  try {
    sigOk = crypto.verify(null, signedPayload, PINNED_ED25519_PUBLIC_KEY_PEM, Buffer.from(sigB64, 'base64'));
  } catch (err) {
    throw new Error(`Ed25519 验签异常：${err?.message || err}`);
  }
  if (!sigOk) {
    throw new Error('安全拦截：Ed25519 官方数字签名校验失败，已拒绝安装此内核包！');
  }

  // 3) SHA-256 Bundle Integrity Verification
  const rawBundleBytes = fs.readFileSync(args.bundleJson);
  const actualSha = crypto.createHash('sha256').update(rawBundleBytes).digest('hex').toLowerCase();
  if (actualSha !== expectedSha) {
    throw new Error(`安全拦截：内核包 SHA-256 哈希不匹配（期望 ${expectedSha.slice(0, 12)}...，实际 ${actualSha.slice(0, 12)}...）`);
  }

  // 4) Parse & Validate Bundle Metadata
  let bundle;
  try {
    bundle = JSON.parse(rawBundleBytes.toString('utf8'));
  } catch (err) {
    throw new Error(`内核包 JSON 解析失败：${err?.message || err}`);
  }
  if (String(bundle?.engine_version || '').trim() !== version || Number(bundle?.engine_seq) !== manifestSeq) {
    throw new Error('安全拦截：内核包内部版本号与已签名清单不一致！');
  }
  if (!bundle?.files || typeof bundle.files !== 'object' || Array.isArray(bundle.files)) {
    throw new Error('内核包结构无效：缺少 files 字典');
  }

  // 5) Extract Allowlisted Files ONLY into Isolated Staging Dir
  const kernelsRoot = path.join(path.resolve(args.cacheDir), 'kernels');
  fs.mkdirSync(kernelsRoot, { recursive: true });
  const stageDir = path.join(kernelsRoot, `seq_${manifestSeq}_${process.pid}.staging`);
  if (fs.existsSync(stageDir)) {
    fs.rmSync(stageDir, { recursive: true, force: true });
  }
  fs.mkdirSync(stageDir, { recursive: true });

  try {
    for (const [bundleKey, localName] of ALLOWED_FILES) {
      const content = bundle.files[bundleKey];
      if (typeof content !== 'string' || content.length < 32) {
        throw new Error(`内核包缺少必需渲染模块：${bundleKey}`);
      }
      fs.writeFileSync(path.join(stageDir, localName), content, 'utf8');
    }

    const verMeta = {
      engine_version: version,
      engine_seq: manifestSeq,
      sha256: actualSha,
      verified_ed25519: true,
      installed_at: new Date().toISOString(),
    };
    fs.writeFileSync(path.join(stageDir, 'version.json'), JSON.stringify(verMeta, null, 2), 'utf8');

    // 6) In-Process VM Smoke Self-Test Before Activation
    runVmSmokeSelfTest(stageDir);

    // 7) Atomic Activation
    const targetDirName = `seq_${manifestSeq}`;
    const targetDir = path.join(kernelsRoot, targetDirName);
    if (fs.existsSync(targetDir)) {
      const backupOld = path.join(kernelsRoot, `seq_${manifestSeq}_old_${process.pid}`);
      try { fs.renameSync(targetDir, backupOld); } catch {}
      try { fs.rmSync(backupOld, { recursive: true, force: true }); } catch {}
    }
    fs.renameSync(stageDir, targetDir);

    const activeObj = {
      engine_version: version,
      engine_seq: manifestSeq,
      dir: targetDirName,
      sha256: actualSha,
      verified_ed25519: true,
      updated_at: new Date().toISOString(),
    };
    const activePath = path.join(kernelsRoot, 'active.json');
    const activeTmp = `${activePath}.${process.pid}.part`;
    fs.writeFileSync(activeTmp, JSON.stringify(activeObj, null, 2), 'utf8');
    fs.renameSync(activeTmp, activePath);

    pruneOldKernels(kernelsRoot, targetDirName);

    console.log(JSON.stringify({
      ok: true,
      engine_version: version,
      engine_seq: manifestSeq,
      sha256: actualSha,
      kernel_dir: targetDir,
      files_installed: ALLOWED_FILES.length,
    }));
  } catch (err) {
    try { if (fs.existsSync(stageDir)) fs.rmSync(stageDir, { recursive: true, force: true }); } catch {}
    throw err;
  }
}

try {
  main();
} catch (err) {
  console.error(JSON.stringify({ ok: false, error: err?.message || String(err) }));
  process.exit(1);
}
