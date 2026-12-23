import { randomBytes, timingSafeEqual } from 'node:crypto';
import { spawn } from 'node:child_process';
import {
  closeSync,
  existsSync,
  mkdirSync,
  openSync,
  readdirSync,
  readFileSync,
  readSync,
  renameSync,
  statSync,
  unlinkSync,
  writeFileSync,
} from 'node:fs';
import { createServer, request as httpRequest } from 'node:http';
import { homedir, platform } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const PLUGIN_ROOT = resolve(__dirname, '..', '..');
const PILL_EXE = join(PLUGIN_ROOT, 'bin', 'agy-pill.exe');

function resolveAppDataDir() {
  const execData = process.env.ANTIGRAVITY_EXECUTABLE_DATA_DIR;
  if (execData) {
    for (let d = execData; d !== dirname(d); d = dirname(d)) {
      if (basename(d) === 'sidecar_data') {
        return dirname(d);
      }
    }
  }
  return process.env.ANTIGRAVITY_SIDECAR_APP_DATA_DIR || join(homedir(), '.gemini', 'antigravity');
}

const APP_DATA_DIR = resolveAppDataDir();
const BRAIN_ROOT = join(APP_DATA_DIR, 'brain');
const DATA_DIR = join(APP_DATA_DIR, 'sidecar_data', 'agy-pill');
const LEGACY_DATA_DIR = join(APP_DATA_DIR, 'sidecar_data', 'codex-pill');
mkdirSync(DATA_DIR, { recursive: true });

const SETTINGS_PATH = join(DATA_DIR, 'settings.json');
const BRIDGE_PATH = join(DATA_DIR, 'bridge.json');
const BRIDGE_STATE_PATH = join(DATA_DIR, 'bridge-state.json');

function migrateLegacyData() {
  try {
    if (existsSync(SETTINGS_PATH) || !existsSync(join(LEGACY_DATA_DIR, 'settings.json'))) return;
    for (const name of ['settings.json', 'bridge.json', 'bridge-state.json']) {
      const src = join(LEGACY_DATA_DIR, name);
      if (existsSync(src)) writeFileSync(join(DATA_DIR, name), readFileSync(src));
    }
  } catch {}
}
migrateLegacyData();

const DEFAULTS = {
  theme: 'light',
  scale: 1.0,
  acrylicLevel: 'standard',
  language: 'en',
  left: -99999,
  top: -99999,
  visible: true,
  command: '',
  commandSeq: 0,
};

function writeJsonAtomic(filePath, obj) {
  try {
    const tmp = `${filePath}.tmp.${process.pid}`;
    writeFileSync(tmp, JSON.stringify(obj, null, 2), 'utf8');
    renameSync(tmp, filePath);
  } catch {
    try { writeFileSync(filePath, JSON.stringify(obj, null, 2), 'utf8'); } catch {}
  }
}

function normalizeTheme(t) {
  return (t === 'dark' || t === 'obsidian') ? 'dark' : 'light';
}

function normalizeAcrylicLevel(l) {
  return (l === 'clear' || l === 'frosted') ? l : 'standard';
}

function normalizeLanguage(l) {
  const v = String(l || '').trim().toLowerCase();
  return (v === 'zh' || v === 'zh-cn' || v === 'zh-hans' || v === 'cn') ? 'zh' : 'en';
}

function readSettings() {
  try {
    if (existsSync(SETTINGS_PATH)) {
      const raw = readFileSync(SETTINGS_PATH, 'utf8').replace(/^\uFEFF/, '');
      const parsed = JSON.parse(raw);
      return {
        ...DEFAULTS,
        ...parsed,
        theme: normalizeTheme(parsed?.theme),
        acrylicLevel: normalizeAcrylicLevel(parsed?.acrylicLevel),
        language: normalizeLanguage(parsed?.language),
      };
    }
  } catch {}
  return { ...DEFAULTS };
}

function patchSettings(patch, command = '') {
  const cur = readSettings();
  const next = {
    ...cur,
    ...patch,
    ...(patch?.theme ? { theme: normalizeTheme(patch.theme) } : {}),
    ...(patch?.acrylicLevel ? { acrylicLevel: normalizeAcrylicLevel(patch.acrylicLevel) } : {}),
    ...(patch?.language ? { language: normalizeLanguage(patch.language) } : { language: normalizeLanguage(cur.language) }),
    command,
    commandSeq: command ? Date.now() : (cur.commandSeq || 0),
  };
  writeJsonAtomic(SETTINGS_PATH, next);
  return next;
}

function ensurePillProcessRunning(extraArgs = []) {
  if (platform() !== 'win32' || !existsSync(PILL_EXE)) return false;
  try {
    const child = spawn(PILL_EXE, extraArgs, {
      detached: true,
      stdio: 'ignore',
      windowsHide: true,
    });
    child.unref();
    return true;
  } catch {
    return false;
  }
}

function restartPillProcess() {
  patchSettings({}, 'quit');
  setTimeout(() => {
    patchSettings({ visible: true }, '');
    ensurePillProcessRunning();
  }, 550);
}

// ---------------------------------------------------------------------------
// Lightweight Transcript Tail Inspector (for rich live stage preview in panel)
// ---------------------------------------------------------------------------

let transcriptCache = { path: '', key: '', scanAt: 0, phase: 'idle', task: '', tool: 'Idle', fallbackTitle: '' };

function unquoteArg(val) {
  if (val == null) return '';
  const s = String(val).trim();
  if (s.length >= 2 && s.startsWith('"') && s.endsWith('"')) {
    try { return String(JSON.parse(s)).trim(); } catch {}
    return s.slice(1, -1).trim();
  }
  return s;
}

function shortToolName(raw) {
  const s = String(raw || '');
  const idx = s.lastIndexOf('_fast_');
  if (idx >= 0) return s.slice(idx + 6);
  return s.startsWith('mcp_') ? s.slice(4) : s;
}

function cleanTitle(raw) {
  const s = String(raw || '').replace(/^\/[a-zA-Z0-9_-]+\s+/, '').replace(/\s+/g, ' ').trim();
  if (!s) return '';
  return s.length > 24 ? `${s.slice(0, 24)}…` : s;
}

function inspectNewestTranscript() {
  try {
    if (!existsSync(BRAIN_ROOT)) return transcriptCache;
    const now = Date.now();
    if (!transcriptCache.path || now - transcriptCache.scanAt > 2500) {
      transcriptCache.scanAt = now;
      let newestPath = '';
      let newestMtime = 0;
      for (const name of readdirSync(BRAIN_ROOT)) {
        const tf = join(BRAIN_ROOT, name, '.system_generated', 'logs', 'transcript.jsonl');
        try {
          const st = statSync(tf);
          if (st.mtimeMs > newestMtime) {
            newestMtime = st.mtimeMs;
            newestPath = tf;
          }
        } catch {}
      }
      if (newestPath && newestPath !== transcriptCache.path) {
        transcriptCache.path = newestPath;
        transcriptCache.key = '';
      }
    }

    if (!transcriptCache.path || !existsSync(transcriptCache.path)) return transcriptCache;
    const st = statSync(transcriptCache.path);
    const ageSec = (now - st.mtimeMs) / 1000;
    const key = `${st.size}:${st.mtimeMs}`;

    if (key !== transcriptCache.key && st.size > 0) {
      transcriptCache.key = key;
      const win = Math.min(98304, st.size);
      const buf = Buffer.allocUnsafe(win);
      const fd = openSync(transcriptCache.path, 'r');
      try {
        readSync(fd, buf, 0, win, st.size - win);
      } finally {
        closeSync(fd);
      }
      const lines = buf.toString('utf8').split('\n');
      const steps = [];
      for (const raw of lines) {
        const ln = raw.trim();
        if (!ln.startsWith('{') || !ln.endsWith('}')) continue;
        try { steps.push(JSON.parse(ln)); } catch {}
      }

      if (steps.length > 0) {
        let turnStart = 0;
        for (let i = steps.length - 1; i >= 0; i--) {
          if (steps[i]?.type === 'USER_INPUT') {
            turnStart = i;
            const content = String(steps[i]?.content || '');
            const m = /<USER_REQUEST>\s*([\s\S]*?)\s*<\/USER_REQUEST>/.exec(content);
            const t = cleanTitle(m ? m[1] : content);
            if (t) transcriptCache.fallbackTitle = t;
            break;
          }
        }

        let stepTask = '';
        let focusTask = '';
        for (let i = turnStart; i < steps.length; i++) {
          const calls = Array.isArray(steps[i]?.tool_calls) ? steps[i].tool_calls : [];
          for (const tc of calls) {
            const args = tc?.args || {};
            if (tc?.name === 'update_steps' && args.steps) {
              try {
                const arr = typeof args.steps === 'string' ? JSON.parse(args.steps) : args.steps;
                const ip = Array.isArray(arr) ? arr.find((x) => x?.status === 'in_progress' && x?.title) : null;
                stepTask = ip ? String(ip.title).trim() : '';
              } catch {}
            } else if (tc?.name === 'update_focus' && args.focus) {
              focusTask = unquoteArg(args.focus);
            }
          }
        }
        transcriptCache.task = stepTask || focusTask;

        const last = steps[steps.length - 1];
        const calls = Array.isArray(last?.tool_calls) ? last.tool_calls : [];
        if (last?.type === 'PLANNER_RESPONSE' && calls.length === 0) {
          transcriptCache.phase = 'idle';
          transcriptCache.tool = 'Idle';
        } else if (last?.type === 'PLANNER_RESPONSE' && calls.length > 0) {
          let best = -1;
          let phase = 'thinking';
          let tool = 'Thinking…';
          for (const tc of calls) {
            const rawName = String(tc?.name || '');
            const lower = rawName.toLowerCase();
            if (lower === 'update_focus' || lower === 'update_steps') {
              if (best < 0) { best = 0; tool = rawName; }
              continue;
            }
            const args = tc?.args || {};
            let hint = '';
            if (args.Path) {
              const p = unquoteArg(args.Path);
              hint = p.split(/[\\/]/).pop() || '';
            } else if (args.toolSummary) hint = unquoteArg(args.toolSummary);
            else if (args.query) hint = unquoteArg(args.query);
            const fmt = hint ? `${shortToolName(rawName)} · ${hint}` : shortToolName(rawName);

            if (lower.includes('ask_question')) { phase = 'waiting'; tool = fmt; break; }
            if (lower.includes('edit_file') || lower.includes('write_file') || lower.includes('apply_edits')) {
              phase = 'coding'; best = 5; tool = fmt;
            } else if (best < 4 && (lower.includes('run_command') || lower.includes('run_checks'))) {
              phase = 'running'; best = 4; tool = fmt;
            } else if (best < 2 && (lower.includes('read_file') || lower.includes('search') || lower.includes('outline') || lower.includes('read_slices'))) {
              phase = 'reading'; best = 2; tool = fmt;
            } else if (best < 1) {
              best = 1; tool = fmt;
            }
          }
          transcriptCache.phase = phase;
          transcriptCache.tool = tool;
        } else {
          transcriptCache.phase = 'thinking';
          transcriptCache.tool = 'Thinking…';
        }
      }
    }

    if (ageSec > 90) {
      return { ...transcriptCache, phase: 'idle', tool: 'Idle' };
    }
  } catch {}
  return transcriptCache;
}

// ---------------------------------------------------------------------------
// Language Server ConversationService Bridge
// ---------------------------------------------------------------------------

const LS_ADDRESS = (process.env.ANTIGRAVITY_LS_ADDRESS || '').trim();
const CSRF_TOKEN = (process.env.ANTIGRAVITY_CSRF_TOKEN || '').trim();

function callLanguageServer(servicePath, payload) {
  return new Promise((resolvePromise, rejectPromise) => {
    if (!LS_ADDRESS) {
      rejectPromise(new Error('ANTIGRAVITY_LS_ADDRESS unavailable'));
      return;
    }
    const [host, portStr] = LS_ADDRESS.split(':');
    const port = Number(portStr || 80);
    const body = Buffer.from(JSON.stringify(payload || {}), 'utf8');

    const req = httpRequest({
      hostname: host || '127.0.0.1',
      port,
      path: servicePath,
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'Content-Length': body.length,
        'Connect-Protocol-Version': '1',
        ...(CSRF_TOKEN ? {
          'x-antigravity-csrf-token': CSRF_TOKEN,
          'x-codeium-csrf-token': CSRF_TOKEN,
        } : {}),
      },
      timeout: 4000,
    }, (res) => {
      const chunks = [];
      res.on('data', (c) => chunks.push(c));
      res.on('end', () => {
        const text = Buffer.concat(chunks).toString('utf8');
        if (res.statusCode >= 200 && res.statusCode < 300) {
          try { resolvePromise(JSON.parse(text || '{}')); }
          catch { resolvePromise({}); }
        } else {
          rejectPromise(new Error(`LS HTTP ${res.statusCode}: ${text.slice(0, 160)}`));
        }
      });
    });

    req.on('timeout', () => { req.destroy(new Error('LS request timeout')); });
    req.on('error', rejectPromise);
    req.write(body);
    req.end();
  });
}

let latestTelemetry = {
  runningCount: 0,
  activeTitle: '',
  phase: 'idle',
  ongoingTask: '',
  ongoingTool: 'Idle',
  lsConnected: Boolean(LS_ADDRESS),
  updatedAt: 0,
};

async function pollConversationsState() {
  try {
    const s = readSettings();
    if (s.command === 'relaunch') {
      patchSettings({ visible: true }, '');
      ensurePillProcessRunning();
    }
  } catch {}

  const tr = inspectNewestTranscript();
  let runningCount = 0;
  let activeTitle = '';

  if (LS_ADDRESS) {
    try {
      const resp = await callLanguageServer('/product.v1.ConversationService/ListConversations', {
        pageSize: 6,
        includeArchived: false,
      });
      const convs = Array.isArray(resp?.conversations) ? resp.conversations : [];
      for (const c of convs) {
        const rs = String(c?.state?.runState || 'RUN_STATE_IDLE');
        const isRun = rs === 'RUN_STATE_RUNNING';
        const title = cleanTitle(c?.annotations?.title || c?.state?.summary || '');
        if (isRun) {
          runningCount++;
          if (!activeTitle && title) activeTitle = title;
        }
      }
      if (!activeTitle && convs.length > 0) {
        activeTitle = cleanTitle(convs[0]?.annotations?.title || convs[0]?.state?.summary || '');
      }
    } catch {}
  }

  const finalTitle = activeTitle || tr.fallbackTitle || 'Antigravity';
  const finalPhase = tr.phase !== 'idle' ? tr.phase : (runningCount > 0 ? 'thinking' : 'idle');

  latestTelemetry = {
    runningCount,
    activeTitle: finalTitle,
    phase: finalPhase,
    ongoingTask: tr.task || '',
    ongoingTool: finalPhase === 'idle' ? 'Idle' : (tr.tool || 'Thinking…'),
    lsConnected: Boolean(LS_ADDRESS),
    updatedAt: Date.now(),
  };

  writeJsonAtomic(BRIDGE_STATE_PATH, {
    runningCount,
    activeTitle: finalTitle,
    updatedAt: latestTelemetry.updatedAt,
  });
}

function readBody(req, maxBytes = 8192) {
  return new Promise((resolvePromise, rejectPromise) => {
    let raw = '';
    req.on('data', (chunk) => {
      raw += chunk;
      if (raw.length > maxBytes) {
        rejectPromise(new Error('payload too large'));
        req.destroy();
      }
    });
    req.on('end', () => {
      if (!raw.trim()) { resolvePromise({}); return; }
      try { resolvePromise(JSON.parse(raw)); }
      catch { rejectPromise(new Error('invalid json')); }
    });
    req.on('error', rejectPromise);
  });
}

const bridgeToken = randomBytes(24).toString('hex');
const bridgeServer = createServer(async (req, res) => {
  const provided = String(req.headers['x-pill-token'] || '');
  if (!provided || provided.length !== bridgeToken.length ||
      !timingSafeEqual(Buffer.from(provided), Buffer.from(bridgeToken))) {
    res.writeHead(401, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: false, error: 'unauthorized' }));
    return;
  }

  if (req.method === 'POST' && req.url === '/relaunch') {
    const ok = ensurePillProcessRunning();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok }));
    return;
  }

  if (req.method === 'POST' && req.url === '/create-conversation') {
    try {
      const body = await readBody(req);
      const prompt = String(body?.prompt || '').trim();
      if (!prompt) {
        res.writeHead(400, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify({ ok: false, error: 'empty prompt' }));
        return;
      }
      const created = await callLanguageServer('/product.v1.ConversationService/CreateConversation', {
        prompt: [{ text: prompt }],
      });
      setTimeout(pollConversationsState, 250);
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ ok: true, id: created?.conversation?.id || '' }));
    } catch (err) {
      res.writeHead(502, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ ok: false, error: String(err?.message || err) }));
    }
    return;
  }

  res.writeHead(404, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify({ ok: false }));
});

bridgeServer.listen(0, '127.0.0.1', () => {
  const addr = bridgeServer.address();
  if (addr && typeof addr === 'object') {
    writeJsonAtomic(BRIDGE_PATH, { port: addr.port, token: bridgeToken, pid: process.pid });
  }
});

// ---------------------------------------------------------------------------
// Aux Pane Web Control UI (sidecar://agy-pill/pill/)
// ---------------------------------------------------------------------------

function findPreloadJs() {
  const candidates = [
    process.env.ANTIGRAVITY_APP_DATA_DIR && join(process.env.ANTIGRAVITY_APP_DATA_DIR, 'lib', 'node_modules', 'sidecar_sdk', 'preload.js'),
    join(homedir(), '.gemini', 'antigravity', 'lib', 'node_modules', 'sidecar_sdk', 'preload.js'),
  ].filter(Boolean);
  for (const p of candidates) {
    if (existsSync(p)) {
      try { return readFileSync(p, 'utf8'); } catch {}
    }
  }
  return '';
}

function renderControlHtml(uiToken) {
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width, initial-scale=1"/>
<title>AGY Pill</title>
<script src="/preload.js"></script>
<style>
  :root {
    color-scheme: light dark;
    --bg: #f4f5f8;
    --surface: #ffffff;
    --surface-subtle: rgba(24, 25, 29, 0.035);
    --surface-hover: rgba(24, 25, 29, 0.06);
    --seg-track: rgba(24, 25, 29, 0.055);
    --seg-thumb: #ffffff;
    --text: #18191d;
    --text-sec: #5c6370;
    --text-ter: #8a91a0;
    --border: rgba(24, 25, 29, 0.08);
    --divider: rgba(24, 25, 29, 0.06);
    --accent: #4f46e5;
    --accent-soft: rgba(79, 70, 229, 0.10);
    --emerald: #10a37f;
    --amber: #d97706;
    --shadow-sm: 0 1px 2px rgba(15, 23, 42, 0.06), 0 0 0 1px rgba(15, 23, 42, 0.04);
    --focus: 0 0 0 2px var(--bg), 0 0 0 4px var(--accent-soft);
  }
  @media (prefers-color-scheme: dark) {
    :root:not([data-theme="light"]) {
      --bg: #101218;
      --surface: #181b22;
      --surface-subtle: rgba(255, 255, 255, 0.045);
      --surface-hover: rgba(255, 255, 255, 0.08);
      --seg-track: rgba(255, 255, 255, 0.06);
      --seg-thumb: #262a35;
      --text: #f1f3f8;
      --text-sec: #9aa3b5;
      --text-ter: #6d7586;
      --border: rgba(255, 255, 255, 0.08);
      --divider: rgba(255, 255, 255, 0.06);
      --accent: #8b94ff;
      --accent-soft: rgba(139, 148, 255, 0.16);
      --shadow-sm: 0 1px 3px rgba(0, 0, 0, 0.35), 0 0 0 1px rgba(255, 255, 255, 0.06);
    }
  }
  :root[data-theme="dark"] {
    color-scheme: dark;
    --bg: #101218;
    --surface: #181b22;
    --surface-subtle: rgba(255, 255, 255, 0.045);
    --surface-hover: rgba(255, 255, 255, 0.08);
    --seg-track: rgba(255, 255, 255, 0.06);
    --seg-thumb: #262a35;
    --text: #f1f3f8;
    --text-sec: #9aa3b5;
    --text-ter: #6d7586;
    --border: rgba(255, 255, 255, 0.08);
    --divider: rgba(255, 255, 255, 0.06);
    --accent: #8b94ff;
    --accent-soft: rgba(139, 148, 255, 0.16);
    --shadow-sm: 0 1px 3px rgba(0, 0, 0, 0.35), 0 0 0 1px rgba(255, 255, 255, 0.06);
  }
  :root[data-theme="light"] { color-scheme: light; }
  * { box-sizing: border-box; user-select: none; }
  body {
    margin: 0;
    padding: 0;
    font-family: "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", system-ui, sans-serif;
    background: var(--bg);
    color: var(--text);
    font-size: 12.5px;
    line-height: 1.45;
    -webkit-font-smoothing: antialiased;
  }
  .page {
    padding: 16px 20px 20px;
  }
  button:focus-visible, .p-zone:focus-visible, .switch:focus-visible, input:focus-visible {
    outline: none;
    box-shadow: var(--focus);
  }

  .topbar {
    display: flex; align-items: center; justify-content: space-between;
    margin-bottom: 12px; padding: 0 1px;
  }
  .brand { display: flex; align-items: center; gap: 8px; font-weight: 650; font-size: 13.5px; letter-spacing: -0.015em; }
  .brand svg { width: 15px; height: 15px; fill: var(--accent); flex-shrink: 0; }
  .badge {
    display: inline-flex; align-items: center; gap: 6px;
    padding: 3px 9px; border-radius: 999px;
    font-size: 11px; font-weight: 550;
    background: var(--surface); color: var(--text-sec);
    border: 1px solid var(--border);
    transition: color 0.2s ease, background 0.2s ease, border-color 0.2s ease;
  }
  .badge .dot {
    width: 6px; height: 6px; border-radius: 50%;
    background: var(--text-ter); transition: background 0.2s ease, box-shadow 0.2s ease;
  }
  .badge.live { color: var(--accent); border-color: transparent; background: var(--accent-soft); }
  .badge.live .dot { background: var(--accent); box-shadow: 0 0 0 3px var(--accent-soft); }
  .badge.hidden-state { opacity: 0.7; }

  .stage {
    position: relative; overflow: hidden;
    border-radius: 14px; border: 1px solid var(--border);
    padding: 12px 12px 12px; margin-bottom: 14px;
    background:
      radial-gradient(120px 90px at 88% 8%, rgba(99, 102, 241, 0.16), transparent 70%),
      radial-gradient(140px 100px at 72% 100%, rgba(56, 189, 248, 0.14), transparent 72%),
      radial-gradient(90px 80px at 8% 28%, rgba(168, 85, 247, 0.10), transparent 74%),
      var(--surface);
    display: flex; flex-direction: column; gap: 10px;
    min-height: 168px;
  }
  .stage-head, .stage-foot {
    position: relative; z-index: 2;
    display: flex; align-items: center; justify-content: space-between; gap: 8px;
    font-size: 11px; color: var(--text-ter);
  }
  .stage-head strong { font-weight: 600; color: var(--text-sec); }
  .stage-foot { justify-content: flex-start; }

  .stage-inner {
    position: relative; z-index: 2;
    display: flex; flex-direction: column; align-items: flex-end; width: 100%;
    gap: 8px; padding: 4px 2px 2px;
    transform-origin: bottom right; transition: transform 0.2s cubic-bezier(0.2, 0.9, 0.3, 1);
  }

  .glass-surface {
    border-radius: 10px;
    transition: background 0.22s ease, backdrop-filter 0.22s ease, box-shadow 0.22s ease, color 0.22s ease;
  }
  .glass-light.lvl-clear    { background: rgba(255,255,255,0.46); backdrop-filter: blur(14px) saturate(140%); color: #18191d; box-shadow: 0 8px 20px rgba(15,23,42,0.08), inset 0 0 0 1px rgba(0,0,0,0.08); }
  .glass-light.lvl-standard { background: rgba(255,255,255,0.64); backdrop-filter: blur(20px) saturate(145%); color: #18191d; box-shadow: 0 8px 20px rgba(15,23,42,0.09), inset 0 0 0 1px rgba(0,0,0,0.08); }
  .glass-light.lvl-frosted  { background: rgba(255,255,255,0.82); backdrop-filter: blur(28px) saturate(130%); color: #18191d; box-shadow: 0 8px 20px rgba(15,23,42,0.10), inset 0 0 0 1px rgba(0,0,0,0.07); }
  .glass-dark.lvl-clear     { background: rgba(24,27,35,0.42); backdrop-filter: blur(14px) saturate(145%); color: #f4f5f8; box-shadow: 0 10px 24px rgba(0,0,0,0.30), inset 0 0 0 1px rgba(255,255,255,0.14); }
  .glass-dark.lvl-standard  { background: rgba(24,27,35,0.62); backdrop-filter: blur(20px) saturate(150%); color: #f4f5f8; box-shadow: 0 10px 24px rgba(0,0,0,0.34), inset 0 0 0 1px rgba(255,255,255,0.13); }
  .glass-dark.lvl-frosted   { background: rgba(24,27,35,0.82); backdrop-filter: blur(28px) saturate(135%); color: #f4f5f8; box-shadow: 0 10px 24px rgba(0,0,0,0.38), inset 0 0 0 1px rgba(255,255,255,0.12); }

  .mock-task { width: 248px; max-width: 100%; padding: 11px 13px 10px; }
  .mock-task-title { font-size: 12.5px; font-weight: 650; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .mock-task-sub { font-size: 11.5px; color: inherit; opacity: 0.72; margin-top: 3px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .mock-task-tool {
    font-size: 11px; color: var(--accent); margin-top: 4px;
    font-family: "Cascadia Code", Consolas, monospace;
    white-space: nowrap; overflow: hidden; text-overflow: ellipsis;
  }
  .glass-dark .mock-task-tool { color: #9da5ff; }

  .mock-composer {
    width: 258px; max-width: 100%; height: 38px; padding: 4px 5px 4px 12px;
    display: none; align-items: center; gap: 6px;
  }
  .mock-composer.open { display: flex; }
  .mock-composer input {
    flex: 1; min-width: 0; border: none; outline: none; background: transparent;
    color: inherit; font: inherit; font-size: 12.2px; user-select: text;
  }
  .mock-composer input::placeholder { color: currentColor; opacity: 0.48; }
  .enter-btn {
    width: 28px; height: 28px; border-radius: 7px; border: none; background: transparent;
    display: inline-flex; align-items: center; justify-content: center;
    cursor: pointer; color: #4f46e5; flex-shrink: 0; transition: background 0.15s ease;
  }
  .glass-dark .enter-btn { color: #8b94ff; }
  .enter-btn:hover { background: rgba(79, 70, 229, 0.14); }

  .mock-pill {
    height: 38px; padding: 3px;
    display: inline-grid; grid-template-columns: 38px 1px 42px 1px 44px; align-items: center;
  }
  .p-zone {
    height: 32px; border-radius: 7px; display: flex; align-items: center; justify-content: center;
    cursor: pointer; transition: background 0.14s ease;
  }
  .p-zone:hover { background: rgba(127, 127, 127, 0.13); }
  .p-div { width: 1px; height: 15px; background: currentColor; opacity: 0.16; }
  .p-star { width: 15.5px; height: 15.5px; fill: #4f46e5; }
  .glass-dark .p-star { fill: #8b94ff; }
  .p-bars { display: flex; align-items: center; gap: 2.1px; height: 20px; }
  .p-bars i { display: block; width: 2px; border-radius: 1px; background: currentColor; }

  .group-label {
    font-size: 11px; font-weight: 650; color: var(--text-sec);
    margin: 16px 0 4px; letter-spacing: 0.01em;
  }
  .panel-card {
    background: transparent; border: none; border-radius: 0; overflow: visible;
  }
  .setting-row {
    display: flex; align-items: center; justify-content: space-between; gap: 10px;
    padding: 10px 0;
  }
  .setting-row + .setting-row { border-top: 1px solid var(--divider); }
  .row-meta { min-width: 0; }
  .row-title { font-size: 12.5px; font-weight: 550; color: var(--text); }
  .row-sub { font-size: 11px; color: var(--text-sec); margin-top: 2px; }

  .seg {
    display: inline-flex; align-items: center; padding: 2px;
    border-radius: 0; background: var(--seg-track); gap: 2px; flex-shrink: 0;
  }
  .seg button {
    appearance: none; border: none; background: transparent; color: var(--text-sec);
    padding: 5px 10px; border-radius: 0; font: inherit; font-size: 11.5px; font-weight: 550;
    cursor: pointer; transition: color 0.14s ease, background 0.14s ease; white-space: nowrap;
  }
  .seg button:hover { color: var(--text); }
  .seg button.active {
    background: var(--seg-thumb); color: var(--text); font-weight: 650;
    box-shadow: var(--shadow-sm);
  }
  .seg.full { display: grid; width: 100%; }
  .seg.cols-3 { grid-template-columns: repeat(3, 1fr); }
  .seg.cols-4 { grid-template-columns: repeat(4, 1fr); }
  .seg.full button { text-align: center; padding: 6px 4px; }

  .switch {
    position: relative; width: 38px; height: 22px; border-radius: 999px;
    background: var(--seg-track); border: 1px solid var(--border);
    cursor: pointer; transition: background 0.18s ease, border-color 0.18s ease; flex-shrink: 0; padding: 0;
  }
  .switch::after {
    content: ""; position: absolute; top: 2px; left: 2px;
    width: 16px; height: 16px; border-radius: 50%;
    background: #fff; box-shadow: 0 1px 2px rgba(15, 23, 42, 0.18);
    transition: left 0.18s cubic-bezier(0.2, 0.9, 0.3, 1);
  }
  .switch.on { background: var(--accent); border-color: var(--accent); }
  .switch.on::after { left: 18px; background: #ffffff; }

  .action-bar {
    display: grid; grid-template-columns: repeat(3, 1fr); gap: 6px;
    padding: 10px 0 2px; border-top: 1px solid var(--divider); background: transparent;
  }
  .btn-subtle {
    appearance: none; border: 1px solid var(--border); background: transparent;
    color: var(--text); border-radius: 0; padding: 6px 6px;
    font: inherit; font-size: 11.5px; font-weight: 550;
    display: inline-flex; align-items: center; justify-content: center;
    cursor: pointer; transition: background 0.14s ease, transform 0.08s ease;
    white-space: nowrap;
  }
  .btn-subtle:hover { background: var(--surface-hover); }
  .btn-subtle:active { transform: scale(0.985); }

  .demo-grid {
    display: grid; grid-template-columns: repeat(5, 1fr); gap: 6px;
    padding: 8px 0 2px;
  }
  .chip {
    appearance: none; border: 1px solid var(--border); background: transparent;
    color: var(--text-sec); border-radius: 0; padding: 6px 4px;
    font: inherit; font-size: 11.3px; font-weight: 550; text-align: center;
    cursor: pointer; transition: color 0.14s ease, background 0.14s ease, border-color 0.14s ease;
  }
  .chip:hover { background: var(--surface-hover); color: var(--text); }
  .chip.playing { border-color: transparent; color: var(--accent); background: var(--accent-soft); font-weight: 650; }

  .footer {
    margin-top: 14px; padding: 0 2px;
    display: flex; align-items: center; justify-content: space-between; gap: 8px;
    font-size: 11px; color: var(--text-ter);
  }
  .toast {
    position: fixed; left: 50%; bottom: 14px; transform: translateX(-50%) translateY(12px);
    background: var(--text); color: var(--bg); padding: 6px 12px; border-radius: 999px;
    font-size: 11.5px; font-weight: 550; opacity: 0; pointer-events: none;
    transition: opacity 0.2s ease, transform 0.2s ease; z-index: 50;
  }
  .toast.show { opacity: 1; transform: translateX(-50%) translateY(0); }
</style>
</head>
<body>
  <div class="page">
  <!-- Header -->
  <div class="topbar">
    <div class="brand">
      <svg viewBox="0 0 16 16"><path d="M8 0.5C8.55 5.15 10.85 7.45 15.5 8C10.85 8.55 8.55 10.85 8 15.5C7.45 10.85 5.15 8.55 0.5 8C5.15 7.45 7.45 5.15 8 0.5Z"/></svg>
      <span>AGY Pill</span>
    </div>
    <div id="liveBadge" class="badge">
      <span class="dot"></span>
      <span id="liveBadgeText">Standby</span>
    </div>
  </div>

  <!-- Live Interactive Stage -->
  <div class="stage">
    <div class="stage-head">
      <strong data-i18n="preview">Live preview</strong>
    </div>

    <div id="stageInner" class="stage-inner">
      <!-- Replica Task Flyout -->
      <div id="mockTask" class="glass-surface glass-light lvl-standard mock-task">
        <div id="pTitle" class="mock-task-title">Antigravity</div>
        <div id="pTask" class="mock-task-sub" style="display:none"></div>
        <div id="pTool" class="mock-task-tool">Idle</div>
      </div>

      <!-- Inline Quick New Message Bar -->
      <div id="mockComposer" class="glass-surface glass-light lvl-standard mock-composer">
        <input id="quickInput" type="text" placeholder="New message" data-i18n-placeholder="composePlaceholder" autocomplete="off"/>
        <button class="enter-btn" onclick="submitInlinePrompt()" title="Send (Enter)" data-i18n-title="sendEnter">
          <svg width="15" height="15" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round">
            <path d="M13.2 3.5V8.8C13.2 10.2 12.1 11.3 10.7 11.3H3.3"/>
            <path d="M6.4 8.3L3.1 11.3L6.4 14.3"/>
          </svg>
        </button>
      </div>

      <!-- 1:1 Replica Pill Bar -->
      <div id="mockPill" class="glass-surface glass-light lvl-standard mock-pill">
        <div class="p-zone" onclick="act('show')" title="Show and focus" data-i18n-title="showFocus">
          <svg class="p-star" viewBox="0 0 16 16">
            <path d="M8 0.5C8.55 5.15 10.85 7.45 15.5 8C10.85 8.55 8.55 10.85 8 15.5C7.45 10.85 5.15 8.55 0.5 8C5.15 7.45 7.45 5.15 8 0.5Z"/>
          </svg>
        </div>
        <div class="p-div"></div>
        <div class="p-zone" onclick="toggleInlineComposer()" title="New message" data-i18n-title="composeTitle">
          <svg width="17" height="17" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.55" stroke-linecap="round" stroke-linejoin="round">
            <path d="M8.6 2.6H4.8C3.35 2.6 2.3 3.65 2.3 5.1V13.2C2.3 14.65 3.35 15.7 4.8 15.7H12.9C14.35 15.7 15.4 14.65 15.4 13.2V9.4"/>
            <path d="M13.35 2.15C13.9 1.6 14.8 1.6 15.35 2.15L15.85 2.65C16.4 3.2 16.4 4.1 15.85 4.65L9.5 11.0L6.8 11.55L7.35 8.85Z"/>
          </svg>
        </div>
        <div class="p-div"></div>
        <div class="p-zone" onclick="act('toggle-task')" title="Show / hide task card" data-i18n-title="toggleTask">
          <div class="p-bars" id="waveBars">
            <i style="height:5.5px"></i>
            <i style="height:15.5px"></i>
            <i style="height:9.5px"></i>
            <i style="height:12.5px"></i>
            <i style="height:4.8px"></i>
          </div>
        </div>
      </div>
    </div>
  </div>

  <!-- Appearance Card -->
  <div class="group-label" data-i18n="appearance">Appearance</div>
  <div class="panel-card">
    <div class="setting-row">
      <div class="row-meta">
        <div class="row-title" data-i18n="language">Language</div>
      </div>
      <div class="seg">
        <button id="lg-en" class="active" onclick="setCfg({language:'en'})">English</button>
        <button id="lg-zh" onclick="setCfg({language:'zh'})">中文</button>
      </div>
    </div>

    <div class="setting-row">
      <div class="row-meta">
        <div class="row-title" data-i18n="theme">Theme</div>
      </div>
      <div class="seg">
        <button id="th-light" data-i18n="light" onclick="setCfg({theme:'light'})">Light</button>
        <button id="th-dark" data-i18n="dark" onclick="setCfg({theme:'dark'})">Dark</button>
      </div>
    </div>

    <div class="setting-row" style="flex-direction:column;align-items:stretch;gap:7px">
      <div class="row-meta">
        <div class="row-title" data-i18n="acrylic">Clarity</div>
      </div>
      <div class="seg full cols-3">
        <button id="ac-clear" data-i18n="clear" onclick="setCfg({acrylicLevel:'clear'})">Clear</button>
        <button id="ac-standard" data-i18n="standard" onclick="setCfg({acrylicLevel:'standard'})">Standard</button>
        <button id="ac-frosted" data-i18n="frosted" onclick="setCfg({acrylicLevel:'frosted'})">Frosted</button>
      </div>
    </div>

    <div class="setting-row" style="flex-direction:column;align-items:stretch;gap:7px">
      <div class="row-meta" style="display:flex;justify-content:space-between;align-items:baseline">
        <div class="row-title" data-i18n="scale">Scale</div>
        <div class="row-sub" id="scaleDesc">100%</div>
      </div>
      <div class="seg full cols-4">
        <button id="sc-90" onclick="setCfg({scale:0.9})">90%</button>
        <button id="sc-100" onclick="setCfg({scale:1.0})">100%</button>
        <button id="sc-115" onclick="setCfg({scale:1.15})">115%</button>
        <button id="sc-130" onclick="setCfg({scale:1.3})">130%</button>
      </div>
    </div>
  </div>

  <!-- Window & Position Card -->
  <div class="group-label" data-i18n="desktop">Desktop</div>
  <div class="panel-card">
    <div class="setting-row">
      <div class="row-meta">
        <div class="row-title" data-i18n="showPill">Show pill</div>
      </div>
      <button id="visSwitch" class="switch on" onclick="toggleVisible()" aria-label="Visibility" data-i18n-aria="visToggle"></button>
    </div>
    <div class="action-bar">
      <button class="btn-subtle" data-i18n="toggleTaskBtn" onclick="act('toggle-task')">Toggle task card</button>
      <button class="btn-subtle" data-i18n="resetPos" onclick="act('reset')">Reset position</button>
      <button class="btn-subtle" data-i18n="restartPill" onclick="restartPill()">Restart pill</button>
    </div>
  </div>

  <!-- Motion Preview Card -->
  <div class="group-label" data-i18n="previewStates">Status preview</div>
  <div class="panel-card">
    <div class="demo-grid">
      <button class="chip" id="dm-thinking" data-i18n="thinking" onclick="playDemo('thinking')">Thinking</button>
      <button class="chip" id="dm-coding" data-i18n="coding" onclick="playDemo('coding')">Coding</button>
      <button class="chip" id="dm-running" data-i18n="running" onclick="playDemo('running')">Terminal</button>
      <button class="chip" id="dm-waiting" data-i18n="waiting" onclick="playDemo('waiting')">Waiting</button>
      <button class="chip" id="dm-done" data-i18n="done" onclick="playDemo('done')">Done</button>
    </div>
  </div>

  </div>
  <div id="toast" class="toast"></div>

<script>
const TOKEN = ${JSON.stringify(uiToken)};
const IDLE_H = [5.5, 15.5, 9.5, 12.5, 4.8];
const barEls = Array.from(document.querySelectorAll('#waveBars i'));
const barCur = IDLE_H.slice();

let curSettings = { visible: true, theme: 'light', acrylicLevel: 'standard', scale: 1.0, language: 'en' };
let livePhase = 'idle';
let demoPhase = '';
let demoUntil = 0;

const I18N = {
  en: {
    preview: 'Live preview',
    idle: 'Idle',
    composePlaceholder: 'New message',
    sendEnter: 'Send (Enter)',
    showFocus: 'Show and focus',
    composeTitle: 'New message',
    toggleTask: 'Show / hide task card',
    appearance: 'Appearance',
    language: 'Language',
    theme: 'Theme',
    light: 'Light',
    dark: 'Dark',
    acrylic: 'Clarity',
    clear: 'Clear',
    standard: 'Standard',
    frosted: 'Frosted',
    scale: 'Scale',
    desktop: 'Desktop',
    showPill: 'Show pill',
    visToggle: 'Visibility',
    toggleTaskBtn: 'Toggle task card',
    resetPos: 'Reset position',
    restartPill: 'Restart pill',
    previewStates: 'Status preview',
    thinking: 'Thinking',
    coding: 'Coding',
    running: 'Terminal',
    waiting: 'Waiting',
    done: 'Done',
    liveIdle: 'Standby',
    liveHidden: 'Hidden',
    liveRunning: 'Task running',
    liveRunningN: '{n} tasks running',
    restarting: 'Restarting desktop pill…',
    creating: 'Creating a new conversation…',
    created: '✓ Conversation started',
    sendFail: 'Send failed',
    sendFailDetail: 'Send failed: {err}',
    unknownError: 'Unknown error',
    demoThinkingTask: 'Analyze architecture',
    demoCodingTask: 'Refine Fluent acrylic compositing',
    demoRunningTask: 'Compile and verify the component',
    thinkingStatus: 'Thinking…',
    doneStatus: 'Done',
    errorStatus: 'Error',
  },
  zh: {
    preview: '实时预览',
    idle: '空闲',
    composePlaceholder: '发送新消息',
    sendEnter: '发送 (Enter)',
    showFocus: '显示并聚焦',
    composeTitle: '发送新消息',
    toggleTask: '展开 / 收起桌面任务卡',
    appearance: '外观',
    language: '语言',
    theme: '主题',
    light: '浅色',
    dark: '深色',
    acrylic: '透光度',
    clear: '高透',
    standard: '标准',
    frosted: '柔雾',
    scale: '缩放',
    desktop: '桌面',
    showPill: '显示浮窗',
    visToggle: '显示开关',
    toggleTaskBtn: '任务卡显隐',
    resetPos: '重置位置',
    restartPill: '重启浮窗',
    previewStates: '状态预览',
    thinking: '思考',
    coding: '编码',
    running: '终端',
    waiting: '待确认',
    done: '完成',
    liveIdle: '待命中',
    liveHidden: '已隐藏',
    liveRunning: '任务执行中',
    liveRunningN: '{n} 个任务运行中',
    restarting: '正在重启桌面浮窗…',
    creating: '正在创建新会话…',
    created: '✓ 已发起新会话',
    sendFail: '发送失败',
    sendFailDetail: '发送失败: {err}',
    unknownError: '未知错误',
    demoThinkingTask: '分析架构方案',
    demoCodingTask: '优化 Fluent 亚克力合成',
    demoRunningTask: '编译并验证组件',
    thinkingStatus: '推理中…',
    doneStatus: '已完成',
    errorStatus: '执行异常',
  },
};

function currentLang() {
  return (curSettings && curSettings.language === 'zh') ? 'zh' : 'en';
}

function t(key, vars) {
  const table = I18N[currentLang()] || I18N.en;
  let s = table[key] || I18N.en[key] || key;
  if (vars) {
    for (const k of Object.keys(vars)) s = s.split('{' + k + '}').join(String(vars[k]));
  }
  return s;
}

function locStatus(raw) {
  if (!raw || raw === 'Idle' || raw === '空闲') return t('idle');
  if (raw === 'Thinking…' || raw === '推理中…') return t('thinkingStatus');
  if (raw === 'Done' || raw === '已完成') return t('doneStatus');
  if (raw === 'Error' || raw === '执行异常') return t('errorStatus');
  return raw;
}

function applyI18n() {
  document.documentElement.lang = currentLang() === 'zh' ? 'zh-CN' : 'en';
  document.querySelectorAll('[data-i18n]').forEach((el) => { el.textContent = t(el.getAttribute('data-i18n')); });
  document.querySelectorAll('[data-i18n-placeholder]').forEach((el) => { el.setAttribute('placeholder', t(el.getAttribute('data-i18n-placeholder'))); });
  document.querySelectorAll('[data-i18n-title]').forEach((el) => { el.setAttribute('title', t(el.getAttribute('data-i18n-title'))); });
  document.querySelectorAll('[data-i18n-aria]').forEach((el) => { el.setAttribute('aria-label', t(el.getAttribute('data-i18n-aria'))); });
}

function showToast(msg) {
  const el = document.getElementById('toast');
  el.textContent = msg;
  el.classList.add('show');
  clearTimeout(showToast._t);
  showToast._t = setTimeout(() => el.classList.remove('show'), 1900);
}

async function api(path, body) {
  const r = await fetch(path, {
    method: body ? 'POST' : 'GET',
    headers: { 'Content-Type': 'application/json', 'x-sidecar-token': TOKEN },
    body: body ? JSON.stringify(body) : undefined,
  });
  return r.json();
}

function applyGlassClasses(el, dark, lvl) {
  el.classList.remove('glass-light', 'glass-dark', 'lvl-clear', 'lvl-standard', 'lvl-frosted');
  el.classList.add(dark ? 'glass-dark' : 'glass-light', 'lvl-' + lvl);
}

function syncUi(s, telemetry) {
  if (s) {
    curSettings = s;
    applyI18n();
    const dark = s.theme === 'dark';
    const lvl = ['clear', 'standard', 'frosted'].includes(s.acrylicLevel) ? s.acrylicLevel : 'standard';
    const scPct = Math.round((Number(s.scale) || 1) * 100);
    document.documentElement.dataset.theme = dark ? 'dark' : 'light';

    for (const id of ['mockTask', 'mockComposer', 'mockPill']) {
      applyGlassClasses(document.getElementById(id), dark, lvl);
    }

    document.getElementById('lg-en').classList.toggle('active', currentLang() !== 'zh');
    document.getElementById('lg-zh').classList.toggle('active', currentLang() === 'zh');
    document.getElementById('th-light').classList.toggle('active', !dark);
    document.getElementById('th-dark').classList.toggle('active', dark);

    for (const k of ['clear', 'standard', 'frosted']) {
      document.getElementById('ac-' + k).classList.toggle('active', k === lvl);
    }

    document.getElementById('scaleDesc').textContent = scPct + '%';
    for (const v of [90, 100, 115, 130]) {
      const btn = document.getElementById('sc-' + v);
      if (btn) btn.classList.toggle('active', Math.abs(scPct - v) <= 3);
    }
    const previewScale = Math.max(0.92, Math.min(1.08, 0.92 + ((Number(s.scale) || 1) - 0.9) * 0.36));
    document.getElementById('stageInner').style.transform = 'scale(' + previewScale.toFixed(3) + ')';

    const vis = s.visible !== false;
    document.getElementById('visSwitch').classList.toggle('on', vis);
  }

  if (telemetry) {
    livePhase = telemetry.phase || 'idle';
    const badge = document.getElementById('liveBadge');
    const badgeText = document.getElementById('liveBadgeText');
    const vis = curSettings.visible !== false;

    if (!vis) {
      badge.className = 'badge hidden-state';
      badgeText.textContent = t('liveHidden');
    } else if (livePhase !== 'idle' || (telemetry.runningCount || 0) > 0) {
      badge.className = 'badge live';
      badgeText.textContent = (telemetry.runningCount > 1)
        ? t('liveRunningN', { n: telemetry.runningCount })
        : t('liveRunning');
    } else {
      badge.className = 'badge';
      badgeText.textContent = t('liveIdle');
    }

    if (Date.now() >= demoUntil) {
      document.getElementById('pTitle').textContent = telemetry.activeTitle || 'Antigravity';
      const taskEl = document.getElementById('pTask');
      if (telemetry.ongoingTask) {
        taskEl.textContent = telemetry.ongoingTask;
        taskEl.style.display = 'block';
      } else {
        taskEl.textContent = '';
        taskEl.style.display = 'none';
      }
      document.getElementById('pTool').textContent = locStatus(telemetry.ongoingTool);
    }
  }
}

async function act(command) {
  const res = await api('/api/action', { command });
  syncUi(res.settings, res.telemetry);
}

async function setCfg(patch) {
  const res = await api('/api/action', { patch });
  syncUi(res.settings, res.telemetry);
}

function toggleVisible() {
  const nextVis = curSettings.visible === false;
  act(nextVis ? 'show' : 'hide');
}

async function restartPill() {
  showToast(t('restarting'));
  await api('/api/restart-pill', {});
  setTimeout(refresh, 800);
}

function playDemo(kind) {
  demoPhase = kind;
  demoUntil = Date.now() + (kind === 'done' ? 4000 : 5000);
  const presets = {
    thinking: [t('demoThinkingTask'), t('thinkingStatus')],
    coding: [t('demoCodingTask'), 'write_file · CodexPill.cs'],
    running: [t('demoRunningTask'), 'run_command · csc.exe'],
    waiting: ['', 'ask_question'],
    done: ['', t('doneStatus')],
  };
  const [tk, tl] = presets[kind] || ['', t('thinkingStatus')];
  const taskEl = document.getElementById('pTask');
  if (tk) { taskEl.textContent = tk; taskEl.style.display = 'block'; }
  else { taskEl.style.display = 'none'; }
  document.getElementById('pTool').textContent = tl;

  for (const k of ['thinking', 'coding', 'running', 'waiting', 'done']) {
    document.getElementById('dm-' + k).classList.toggle('playing', k === kind);
  }
  act('demo:' + kind);
}

function toggleInlineComposer() {
  const box = document.getElementById('mockComposer');
  const open = !box.classList.contains('open');
  box.classList.toggle('open', open);
  if (open) document.getElementById('quickInput').focus();
}

document.getElementById('quickInput').addEventListener('keydown', (e) => {
  if (e.key === 'Escape') document.getElementById('mockComposer').classList.remove('open');
  else if (e.key === 'Enter') submitInlinePrompt();
});

async function submitInlinePrompt() {
  const input = document.getElementById('quickInput');
  const prompt = input.value.trim();
  if (!prompt) return;
  input.value = '';
  document.getElementById('mockComposer').classList.remove('open');
  showToast(t('creating'));
  try {
    const r = await api('/api/create-conversation', { prompt });
    showToast(r.ok ? t('created') : t('sendFailDetail', { err: r.error || t('unknownError') }));
    setTimeout(refresh, 400);
  } catch {
    showToast(t('sendFail'));
  }
}

/* 60 FPS Waveform Animator matching CodexPill.cs */
function animLoop(nowMs) {
  const t = nowMs / 1000;
  const activeDemo = Date.now() < demoUntil ? demoPhase : '';
  if (!activeDemo && demoPhase) {
    demoPhase = '';
    for (const k of ['thinking', 'coding', 'running', 'waiting', 'done']) {
      document.getElementById('dm-' + k).classList.remove('playing');
    }
  }
  const p = activeDemo || livePhase || 'idle';
  const color = p === 'done' ? 'var(--emerald)' : (p === 'waiting' ? 'var(--amber)' : 'currentColor');

  for (let i = 0; i < 5; i++) {
    let tg = IDLE_H[i];
    if (p === 'thinking') {
      tg = 4.5 + (0.5 + 0.5 * Math.sin(t * 4.4 - i * 0.85)) * 11.5;
    } else if (p === 'coding') {
      const n = 0.5 + 0.5 * (Math.sin(t * 9.2 + i * 1.45) * 0.58 + Math.sin(t * 14.6 - i * 2.15) * 0.42);
      tg = Math.min(18, 4.0 + n * 13.5 * ((i >= 1 && i <= 3) ? 1.15 : 0.82));
    } else if (p === 'running') {
      const d = Math.abs(i - 2);
      tg = 4.2 + (0.5 + 0.5 * Math.sin(t * 7.2 - d * 1.1)) * 14.0 * (1 - d * 0.22);
    } else if (p === 'reading') {
      tg = 4.5 + (0.5 + 0.5 * Math.sin(t * 6.4 - i * 1.15)) * 10.5;
    } else if (p === 'waiting') {
      tg = IDLE_H[i] * (0.72 + 0.42 * (0.5 + 0.5 * Math.sin(t * 3.0)));
    } else if (p === 'done') {
      tg = IDLE_H[i] + (0.5 + 0.5 * Math.sin(t * 4.8)) * 2.5;
    }
    barCur[i] += (tg - barCur[i]) * (p === 'idle' ? 0.18 : 0.30);
    barEls[i].style.height = Math.max(3.5, barCur[i]).toFixed(2) + 'px';
    barEls[i].style.background = color;
  }
  requestAnimationFrame(animLoop);
}
requestAnimationFrame(animLoop);

async function refresh() {
  try {
    const res = await api('/api/state');
    syncUi(res.settings, res.telemetry);
  } catch {}
}
refresh();
setInterval(refresh, 1600);
</script>
</body>
</html>`;
}

const webPort = Number(process.env.ANTIGRAVITY_SIDECAR_WEB_PORT || 0);
const uiToken = String(process.env.ANTIGRAVITY_SIDECAR_UI_TOKEN || '').trim();

if (Number.isInteger(webPort) && webPort > 0 && webPort <= 65535) {
  const preloadJs = findPreloadJs();
  const authorized = (req, urlObj) => {
    if (!uiToken) return true;
    const rawH = req.headers['x-sidecar-token'];
    const provided = String((Array.isArray(rawH) ? rawH[0] : rawH) || urlObj.searchParams.get('token') || '');
    if (provided.length !== uiToken.length) return false;
    return timingSafeEqual(Buffer.from(provided), Buffer.from(uiToken));
  };

  const webServer = createServer(async (req, res) => {
    const urlObj = new URL(req.url || '/', `http://127.0.0.1:${webPort}`);
    if (req.method === 'GET' && urlObj.pathname === '/preload.js') {
      res.writeHead(200, { 'Content-Type': 'application/javascript; charset=utf-8' });
      res.end(preloadJs);
      return;
    }
    if (req.method === 'GET' && urlObj.pathname === '/') {
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
      res.end(renderControlHtml(uiToken));
      return;
    }
    if (!authorized(req, urlObj)) {
      res.writeHead(401, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ error: 'unauthorized' }));
      return;
    }
    if (req.method === 'GET' && urlObj.pathname === '/api/state') {
      res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify({ ok: true, settings: readSettings(), telemetry: latestTelemetry }));
      return;
    }
    if (req.method === 'POST' && urlObj.pathname === '/api/restart-pill') {
      restartPillProcess();
      res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify({ ok: true }));
      return;
    }
    if (req.method === 'POST' && urlObj.pathname === '/api/create-conversation') {
      try {
        const body = await readBody(req);
        const prompt = String(body?.prompt || '').trim();
        if (!prompt) {
          res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
          res.end(JSON.stringify({ ok: false, error: 'Message cannot be empty' }));
          return;
        }
        const created = await callLanguageServer('/product.v1.ConversationService/CreateConversation', {
          prompt: [{ text: prompt }],
        });
        setTimeout(pollConversationsState, 250);
        res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ ok: true, id: created?.conversation?.id || '' }));
      } catch (err) {
        res.writeHead(502, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ ok: false, error: String(err?.message || err) }));
      }
      return;
    }
    if (req.method === 'POST' && urlObj.pathname === '/api/action') {
      try {
        const body = await readBody(req);
        const cmd = typeof body?.command === 'string' ? body.command : '';
        const patch = body?.patch && typeof body.patch === 'object' ? body.patch : {};
        if (cmd === 'show' || cmd === 'reset') patch.visible = true;
        if (cmd === 'hide') patch.visible = false;
        const next = patchSettings(patch, cmd || 'apply');
        if (cmd === 'show' || cmd === 'reset' || next.visible) {
          ensurePillProcessRunning();
        }
        res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ ok: true, settings: next, telemetry: latestTelemetry }));
      } catch (err) {
        res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ ok: false, error: String(err?.message || err) }));
      }
      return;
    }
    res.writeHead(404, { 'Content-Type': 'text/plain' });
    res.end('Not found');
  });

  webServer.listen(webPort, '127.0.0.1');
}

const bootSettings = readSettings();
if (bootSettings.visible !== false) {
  ensurePillProcessRunning();
}

pollConversationsState();
const pollHandle = setInterval(pollConversationsState, 1600);

function shutdown() {
  clearInterval(pollHandle);
  try { unlinkSync(BRIDGE_PATH); } catch {}
  process.exit(0);
}

process.on('SIGTERM', shutdown);
process.on('SIGINT', shutdown);
