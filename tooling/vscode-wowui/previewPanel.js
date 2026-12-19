// VS Code Webview live interactive preview panel for WowUI (.wowui) components and pages.
// Connects to WowUI.PreviewHost over stdio JSON-RPC 2.0 (dual-mode: live runtime + hot-patch + Static AST fallback).
const path = require('path');
const { PreviewHostClient, resolvePreviewHostLaunchSpec } = require('./previewClient');

function buildPreviewWebviewHtml(cspSource, initialOptions) {
  const safeCsp = cspSource || "'self'";
  const initJson = JSON.stringify(initialOptions || {
    theme: 'light',
    themePreset: 'auto',
    primaryColor: '',
    width: 960,
    height: 640,
    inspectEnabled: false,
    mode: 'auto',
    viewportPreset: 'auto'
  });

  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="UTF-8" />
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src ${safeCsp} data: blob:; style-src ${safeCsp} 'unsafe-inline'; script-src 'unsafe-inline';" />
<meta name="viewport" content="width=device-width, initial-scale=1.0" />
<title>WowUI Live Preview</title>
<style>
  * { box-sizing: border-box; }
  html, body {
    margin: 0;
    padding: 0;
    width: 100%;
    height: 100%;
    overflow: hidden;
    background: var(--vscode-editor-background, #1e1e1e);
    color: var(--vscode-foreground, #cccccc);
    font-family: var(--vscode-font-family, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif);
    font-size: 12px;
    display: flex;
    flex-direction: column;
  }
  .toolbar {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 8px;
    padding: 6px 10px;
    background: var(--vscode-editorWidget-background, #252526);
    border-bottom: 1px solid var(--vscode-panel-border, #3c3c3c);
    user-select: none;
  }
  .toolbar-left {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
    flex: 1;
    min-width: 0;
  }
  .toolbar-actions {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    flex-shrink: 0;
  }
  .icon-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 24px;
    height: 24px;
    padding: 0;
    background: transparent;
    border-color: transparent;
  }
  .icon-btn:hover {
    background: var(--vscode-toolbar-hoverBackground, rgba(255,255,255,0.1));
    border-color: var(--vscode-panel-border, #555);
  }
  .icon-btn.close-btn:hover {
    background: #c42b1c;
    border-color: #c42b1c;
    color: #ffffff;
  }
  .badge {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    padding: 2px 8px;
    border-radius: 999px;
    font-weight: 600;
    font-size: 11px;
    letter-spacing: 0.3px;
    text-transform: uppercase;
  }
  .badge-live { background: rgba(82, 196, 26, 0.18); color: #73d13d; border: 1px solid rgba(82, 196, 26, 0.45); }
  .badge-hot { background: rgba(19, 194, 194, 0.18); color: #36cfc9; border: 1px solid rgba(19, 194, 194, 0.45); }
  .badge-static { background: rgba(250, 173, 20, 0.18); color: #ffc53d; border: 1px solid rgba(250, 173, 20, 0.45); }
  .badge-building { background: rgba(22, 119, 255, 0.2); color: #69b1ff; border: 1px solid rgba(22, 119, 255, 0.5); }
  .sep { width: 1px; height: 18px; background: var(--vscode-panel-border, #3c3c3c); margin: 0 2px; }
  select, button {
    background: var(--vscode-dropdown-background, #3c3c3c);
    color: var(--vscode-dropdown-foreground, #f0f0f0);
    border: 1px solid var(--vscode-dropdown-border, #555);
    border-radius: 4px;
    padding: 3px 7px;
    font-size: 12px;
    cursor: pointer;
    height: 24px;
  }
  button:hover, select:hover { border-color: var(--vscode-focusBorder, #1677ff); }
  button.active {
    background: #1677ff;
    color: #ffffff;
    border-color: #1677ff;
  }
  .swatches { display: inline-flex; align-items: center; gap: 4px; }
  .swatch {
    width: 14px;
    height: 14px;
    border-radius: 50%;
    border: 1.5px solid rgba(255,255,255,0.45);
    padding: 0;
    min-width: 14px;
    height: 14px;
  }
  .swatch.selected { box-shadow: 0 0 0 2px var(--vscode-focusBorder, #fff); }
  .metrics {
    margin-left: auto;
    opacity: 0.78;
    font-variant-numeric: tabular-nums;
    white-space: nowrap;
  }
  .stage-wrap {
    flex: 1;
    overflow: auto;
    display: flex;
    align-items: flex-start;
    justify-content: center;
    padding: 16px;
    background-image: radial-gradient(rgba(128,128,128,0.18) 1px, transparent 1px);
    background-size: 16px 16px;
    position: relative;
  }
  .canvas-frame {
    position: relative;
    box-shadow: 0 8px 28px rgba(0,0,0,0.35);
    border-radius: 6px;
    overflow: hidden;
    border: 1px solid var(--vscode-panel-border, #444);
    background: #f5f5f5;
    outline: none;
  }
  #preview-img {
    display: block;
    user-select: none;
    -webkit-user-drag: none;
  }
  #inspect-hud {
    position: absolute;
    pointer-events: none;
    display: none;
    background: rgba(15, 23, 42, 0.92);
    color: #f8fafc;
    font-family: var(--vscode-editor-font-family, monospace);
    font-size: 11px;
    padding: 3px 7px;
    border-radius: 4px;
    border: 1px solid #1677ff;
    white-space: nowrap;
    z-index: 20;
    box-shadow: 0 4px 12px rgba(0,0,0,0.4);
  }
  .status-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 4px 10px;
    font-size: 11px;
    background: var(--vscode-statusBar-background, #007acc);
    color: var(--vscode-statusBar-foreground, #ffffff);
  }
  .diag-drawer {
    max-height: 140px;
    overflow-y: auto;
    background: var(--vscode-panel-background, #1e1e1e);
    border-top: 1px solid var(--vscode-panel-border, #3c3c3c);
    display: none;
  }
  .diag-drawer.open { display: block; }
  .diag-item {
    display: flex;
    gap: 8px;
    padding: 4px 10px;
    border-bottom: 1px solid rgba(128,128,128,0.12);
    cursor: pointer;
    font-family: var(--vscode-editor-font-family, monospace);
    font-size: 11px;
  }
  .diag-item:hover { background: var(--vscode-list-hoverBackground, rgba(255,255,255,0.06)); }
  .diag-error { color: #ff7875; font-weight: 600; }
  .diag-warning { color: #ffc53d; font-weight: 600; }
  .diag-info { color: #69b1ff; font-weight: 600; }
</style>
</head>
<body>
  <div class="toolbar">
    <div class="toolbar-left">
      <span id="mode-badge" class="badge badge-building">INIT</span>
      <span class="sep"></span>
      <select id="theme-select" title="Design Token Theme">
        <option value="auto">Auto (VS Code)</option>
        <option value="light">Light</option>
        <option value="dark">Dark</option>
        <option value="compact">Compact</option>
        <option value="dark-compact">Dark + Compact</option>
      </select>
      <div class="swatches" title="Primary Accent Color">
        <button class="swatch selected" data-color="" style="background:#1677FF" title="Default (#1677FF)"></button>
        <button class="swatch" data-color="#722ED1" style="background:#722ED1" title="Purple (#722ED1)"></button>
        <button class="swatch" data-color="#52C41A" style="background:#52C41A" title="Green (#52C41A)"></button>
        <button class="swatch" data-color="#FA541C" style="background:#FA541C" title="Volcano (#FA541C)"></button>
        <button class="swatch" data-color="#EB2F96" style="background:#EB2F96" title="Magenta (#EB2F96)"></button>
      </div>
      <span class="sep"></span>
      <select id="viewport-select" title="Viewport Preset">
        <option value="auto">Auto Fit</option>
        <option value="960x640">Laptop 960×640</option>
        <option value="1280x800">Desktop 1280×800</option>
        <option value="768x1024">Tablet 768×1024</option>
        <option value="390x844">Mobile 390×844</option>
      </select>
      <select id="scenario-select" title="[WowPreview] Scenario" style="max-width:190px;"></select>
      <span class="sep"></span>
      <button id="inspect-btn" title="Inspect Box Model & Click to Reveal .wowui Source">Inspect</button>
      <button id="mode-toggle-btn" title="Toggle Auto (Live) vs Static AST Only">Auto</button>
      <button id="rebuild-btn" title="Rebuild Project for Live Runtime">↻ Rebuild</button>
      <span id="metrics-text" class="metrics">--</span>
    </div>
    <div class="toolbar-actions">
      <span class="sep"></span>
      <button id="split-layout-btn" class="icon-btn" title="Toggle Side-by-Side / Top-Bottom Split (切换左右/上下分屏)">
        <svg width="14" height="14" viewBox="0 0 14 14" fill="none" stroke="currentColor" stroke-width="1.2">
          <rect x="1.5" y="2.5" width="11" height="9" rx="1" />
          <line x1="1.5" y1="7" x2="12.5" y2="7" />
        </svg>
      </button>
      <button id="close-preview-btn" class="icon-btn close-btn" title="Close Live Preview (关闭预览视图)">
        <svg width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round">
          <line x1="2.5" y1="2.5" x2="9.5" y2="9.5" />
          <line x1="9.5" y1="2.5" x2="2.5" y2="9.5" />
        </svg>
      </button>
    </div>
  </div>

  <div id="stage-wrap" class="stage-wrap">
    <div id="canvas-frame" class="canvas-frame" tabindex="0">
      <img id="preview-img" alt="WowUI Live Preview Surface" />
      <div id="inspect-hud"></div>
    </div>
  </div>

  <div id="diag-drawer" class="diag-drawer"></div>
  <div class="status-bar">
    <span id="status-text">Starting WowUI PreviewHost...</span>
    <span id="diag-count" style="cursor:pointer;">0 diagnostics</span>
  </div>

<script>
  const vscode = acquireVsCodeApi();
  const state = Object.assign({
    theme: 'light',
    themePreset: 'auto',
    primaryColor: '',
    width: 960,
    height: 640,
    scale: 1,
    scenarioId: '',
    inspectEnabled: false,
    mode: 'auto',
    viewportPreset: 'auto'
  }, ${initJson});

  let logicalW = state.width;
  let logicalH = state.height;
  let moveTimer = null;
  let resizeTimer = null;
  let pendingMove = null;
  let lastSentMoveX = NaN;
  let lastSentMoveY = NaN;
  let lastFrameSequence = 0;
  let currentDiagnostics = [];

  const modeBadge = document.getElementById('mode-badge');
  const themeSelect = document.getElementById('theme-select');
  const viewportSelect = document.getElementById('viewport-select');
  const scenarioSelect = document.getElementById('scenario-select');
  const inspectBtn = document.getElementById('inspect-btn');
  const modeToggleBtn = document.getElementById('mode-toggle-btn');
  const rebuildBtn = document.getElementById('rebuild-btn');
  const splitLayoutBtn = document.getElementById('split-layout-btn');
  const closePreviewBtn = document.getElementById('close-preview-btn');
  const metricsText = document.getElementById('metrics-text');
  const stageWrap = document.getElementById('stage-wrap');
  const canvasFrame = document.getElementById('canvas-frame');
  const imgEl = document.getElementById('preview-img');
  const inspectHud = document.getElementById('inspect-hud');
  const statusText = document.getElementById('status-text');
  const diagDrawer = document.getElementById('diag-drawer');
  const diagCount = document.getElementById('diag-count');

  themeSelect.value = state.themePreset || state.theme || 'auto';
  viewportSelect.value = state.viewportPreset || 'auto';

  function getDeviceScale() {
    return window.devicePixelRatio
      ? Math.min(2, Math.max(1, Math.round(window.devicePixelRatio * 10) / 10))
      : 1;
  }

  function syncAutoFitDimensions() {
    if (state.viewportPreset !== 'auto') return false;
    const availW = Math.floor((stageWrap.clientWidth || 0) - 32);
    const availH = Math.floor((stageWrap.clientHeight || 0) - 32);
    if (availW <= 40 || availH <= 40) return false;
    const nextW = Math.max(220, Math.min(2560, availW));
    const nextH = Math.max(140, Math.min(1600, availH));
    if (Math.abs(nextW - state.width) < 4 && Math.abs(nextH - state.height) < 4) {
      return false;
    }
    state.width = nextW;
    state.height = nextH;
    return true;
  }

  function emitOptions() {
    vscode.postMessage({
      type: 'setOptions',
      options: {
        theme: state.themePreset === 'auto' ? 'auto' : state.theme,
        primaryColor: state.primaryColor || null,
        width: state.width,
        height: state.height,
        scale: getDeviceScale(),
        scenarioId: state.scenarioId || null,
        inspectEnabled: state.inspectEnabled,
        mode: state.mode
      }
    });
  }

  function scheduleAutoFitResize() {
    if (state.viewportPreset !== 'auto') return;
    if (resizeTimer) clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => {
      resizeTimer = null;
      if (syncAutoFitDimensions()) {
        emitOptions();
      }
    }, 85);
  }

  themeSelect.addEventListener('change', () => {
    state.themePreset = themeSelect.value;
    if (themeSelect.value !== 'auto') {
      state.theme = themeSelect.value;
    }
    emitOptions();
  });

  document.querySelectorAll('.swatch').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.swatch').forEach((b) => b.classList.remove('selected'));
      btn.classList.add('selected');
      state.primaryColor = btn.getAttribute('data-color') || '';
      emitOptions();
    });
  });

  viewportSelect.addEventListener('change', () => {
    state.viewportPreset = viewportSelect.value;
    if (state.viewportPreset === 'auto') {
      syncAutoFitDimensions();
    } else {
      const parts = state.viewportPreset.split('x');
      state.width = parseInt(parts[0], 10) || 960;
      state.height = parseInt(parts[1], 10) || 640;
    }
    emitOptions();
  });

  scenarioSelect.addEventListener('change', () => {
    state.scenarioId = scenarioSelect.value;
    emitOptions();
  });

  inspectBtn.addEventListener('click', () => {
    state.inspectEnabled = !state.inspectEnabled;
    inspectBtn.classList.toggle('active', state.inspectEnabled);
    if (!state.inspectEnabled) inspectHud.style.display = 'none';
    emitOptions();
  });

  modeToggleBtn.addEventListener('click', () => {
    state.mode = state.mode === 'static' ? 'auto' : 'static';
    modeToggleBtn.textContent = state.mode === 'static' ? 'Static Only' : 'Auto';
    modeToggleBtn.classList.toggle('active', state.mode === 'static');
    emitOptions();
  });

  rebuildBtn.addEventListener('click', () => {
    vscode.postMessage({ type: 'rebuild' });
  });

  splitLayoutBtn.addEventListener('click', () => {
    vscode.postMessage({ type: 'toggleSplitLayout' });
  });

  closePreviewBtn.addEventListener('click', () => {
    vscode.postMessage({ type: 'closePreview' });
  });

  diagCount.addEventListener('click', () => {
    diagDrawer.classList.toggle('open');
  });

  function toLogicalCoords(evt) {
    const rect = imgEl.getBoundingClientRect();
    if (!rect.width || !rect.height) return { x: 0, y: 0 };
    const x = ((evt.clientX - rect.left) / rect.width) * logicalW;
    const y = ((evt.clientY - rect.top) / rect.height) * logicalH;
    return { x: Math.round(x * 10) / 10, y: Math.round(y * 10) / 10 };
  }

  imgEl.addEventListener('pointermove', (evt) => {
    const p = toLogicalCoords(evt);
    const rx = Math.round(p.x);
    const ry = Math.round(p.y);
    if (rx === lastSentMoveX && ry === lastSentMoveY) return;
    pendingMove = { x: rx, y: ry };
    if (!moveTimer) {
      moveTimer = setTimeout(() => {
        moveTimer = null;
        if (pendingMove) {
          const next = pendingMove;
          pendingMove = null;
          if (next.x !== lastSentMoveX || next.y !== lastSentMoveY) {
            lastSentMoveX = next.x;
            lastSentMoveY = next.y;
            vscode.postMessage({ type: 'pointer', kind: 'move', x: next.x, y: next.y });
          }
        }
      }, 33);
    }
  });

  imgEl.addEventListener('pointerdown', (evt) => {
    canvasFrame.focus();
    const p = toLogicalCoords(evt);
    vscode.postMessage({ type: 'pointer', kind: 'down', x: p.x, y: p.y, button: evt.button });
  });

  imgEl.addEventListener('pointerup', (evt) => {
    const p = toLogicalCoords(evt);
    vscode.postMessage({ type: 'pointer', kind: 'up', x: p.x, y: p.y, button: evt.button });
  });

  imgEl.addEventListener('pointerleave', () => {
    vscode.postMessage({ type: 'pointer', kind: 'leave', x: -1, y: -1 });
  });

  imgEl.addEventListener('wheel', (evt) => {
    evt.preventDefault();
    const p = toLogicalCoords(evt);
    vscode.postMessage({ type: 'pointer', kind: 'wheel', x: p.x, y: p.y, deltaX: evt.deltaX, deltaY: evt.deltaY });
  }, { passive: false });

  canvasFrame.addEventListener('keydown', (evt) => {
    if (evt.key === 'Tab') evt.preventDefault();
    if (evt.key.length === 1 && !evt.ctrlKey && !evt.altKey && !evt.metaKey) {
      vscode.postMessage({ type: 'key', kind: 'text', text: evt.key });
    } else {
      vscode.postMessage({
        type: 'key',
        kind: 'keydown',
        key: evt.key,
        ctrl: evt.ctrlKey,
        shift: evt.shiftKey,
        alt: evt.altKey,
        meta: evt.metaKey
      });
    }
  });

  if (typeof ResizeObserver === 'function') {
    const ro = new ResizeObserver(() => scheduleAutoFitResize());
    ro.observe(stageWrap);
  }
  window.addEventListener('resize', scheduleAutoFitResize);

  function renderDiagnostics(list) {
    currentDiagnostics = Array.isArray(list) ? list : [];
    diagCount.textContent = currentDiagnostics.length === 1
      ? '1 diagnostic'
      : (currentDiagnostics.length + ' diagnostics');
    diagDrawer.innerHTML = '';
    if (currentDiagnostics.length === 0) {
      diagDrawer.classList.remove('open');
      return;
    }
    for (const d of currentDiagnostics) {
      const row = document.createElement('div');
      row.className = 'diag-item';
      const sevClass = d.severity === 'error' ? 'diag-error' : (d.severity === 'warning' ? 'diag-warning' : 'diag-info');
      const shortFile = d.filePath ? d.filePath.split(/[\\/]/).pop() : '';
      row.innerHTML = '<span class="' + sevClass + '">[' + (d.code || 'PRV') + ']</span>'
        + '<span>' + String(d.message || '').replace(/</g, '&lt;') + '</span>'
        + '<span style="margin-left:auto;opacity:0.7;">' + shortFile + ':' + (d.line || 1) + '</span>';
      row.addEventListener('click', () => {
        if (d.filePath) {
          vscode.postMessage({ type: 'revealDiagnostic', filePath: d.filePath, line: d.line || 1, column: d.column || 1 });
        }
      });
      diagDrawer.appendChild(row);
    }
    if (currentDiagnostics.some((d) => d.severity === 'error')) {
      diagDrawer.classList.add('open');
    }
  }

  window.addEventListener('message', (event) => {
    const msg = event.data;
    if (!msg) return;

    if (msg.type === 'status') {
      statusText.textContent = msg.message || msg.state || '';
      if (msg.state === 'building') {
        modeBadge.className = 'badge badge-building';
        modeBadge.textContent = 'BUILDING';
      }
      return;
    }

    if (msg.type === 'frame' && msg.frame) {
      const f = msg.frame;
      if (typeof f.frameSequence === 'number' && f.frameSequence > 0 && f.frameSequence < lastFrameSequence) {
        return;
      }
      if (typeof f.frameSequence === 'number' && f.frameSequence > 0) {
        lastFrameSequence = f.frameSequence;
      }
      logicalW = f.logicalWidth || 960;
      logicalH = f.logicalHeight || 640;

      imgEl.style.width = logicalW + 'px';
      imgEl.style.height = logicalH + 'px';
      imgEl.style.cursor = f.cursor || 'default';
      if (f.pngBase64) {
        imgEl.src = 'data:image/png;base64,' + f.pngBase64;
      }

      if (f.mode === 'live') {
        modeBadge.className = 'badge badge-live';
        modeBadge.textContent = 'LIVE';
      } else if (f.mode === 'hot-patched') {
        modeBadge.className = 'badge badge-hot';
        modeBadge.textContent = 'HOT PATCH';
      } else {
        modeBadge.className = 'badge badge-static';
        modeBadge.textContent = 'STATIC AST';
      }

      metricsText.textContent = (f.renderMs || 0).toFixed(1) + ' ms · ' + (f.nodeCount || 0) + ' nodes';
      statusText.textContent = f.statusMessage || f.componentName || 'Ready';

      if (Array.isArray(f.scenarios)) {
        const key = f.scenarios.map((s) => s.id + ':' + s.name).join('|');
        if (scenarioSelect.dataset.key !== key) {
          scenarioSelect.dataset.key = key;
          scenarioSelect.innerHTML = '';
          for (const s of f.scenarios) {
            const opt = document.createElement('option');
            opt.value = s.id;
            opt.textContent = s.name;
            scenarioSelect.appendChild(opt);
          }
        }
        if (f.activeScenarioId) {
          scenarioSelect.value = f.activeScenarioId;
          state.scenarioId = f.activeScenarioId;
        }
      }

      if (f.inspectHighlight && f.inspectHighlight.box) {
        const b = f.inspectHighlight.box;
        const shortFile = f.inspectHighlight.filePath ? f.inspectHighlight.filePath.split(/[\\/]/).pop() : '';
        inspectHud.textContent = (f.inspectHighlight.elementSummary || b.tag)
          + '  ' + Math.round(b.width) + '×' + Math.round(b.height)
          + (shortFile ? '  ·  ' + shortFile + ':' + f.inspectHighlight.line : '');
        inspectHud.style.display = 'block';
        inspectHud.style.left = Math.max(4, Math.min(logicalW - 220, b.x)) + 'px';
        inspectHud.style.top = (b.y > 28 ? b.y - 26 : b.y + b.height + 6) + 'px';
      } else {
        inspectHud.style.display = 'none';
      }

      renderDiagnostics(f.diagnostics);
    }
  });

  if (state.viewportPreset === 'auto') {
    syncAutoFitDimensions();
  }
  vscode.postMessage({
    type: 'ready',
    width: state.viewportPreset === 'auto' ? state.width : undefined,
    height: state.viewportPreset === 'auto' ? state.height : undefined,
    scale: getDeviceScale()
  });
</script>
</body>
</html>`;
}

class WowUiPreviewController {
  constructor(getVscode, extensionPath, workspaceRoot) {
    this.getVscode = getVscode;
    this.extensionPath = extensionPath;
    this.workspaceRoot = workspaceRoot;
    this.client = null;
    this.panel = null;
    this.sessionId = 'vscode-preview-1';
    this.activeFilePath = null;
    this.followIdeTheme = false;
    this.viewportPreset = 'auto';
    this.options = {
      theme: 'light',
      primaryColor: null,
      width: 960,
      height: 640,
      scale: 1,
      scenarioId: null,
      inspectEnabled: false,
      mode: 'auto'
    };
    this.changeDebounceTimer = null;
    this.lastFrame = null;
    this.unsubscribeNotifications = null;
    this._updateInFlight = false;
    this._pendingUpdate = null;
    this._optionsInFlight = false;
    this._pendingOptions = false;
    this._moveInFlight = false;
    this._pendingMove = null;
  }

  _isIdeDarkTheme(vscode, colorThemeOverride) {
    const ct = colorThemeOverride || vscode?.window?.activeColorTheme;
    if (!ct || typeof ct.kind !== 'number') return false;
    const darkKind = vscode?.ColorThemeKind?.Dark ?? 2;
    const hcDarkKind = vscode?.ColorThemeKind?.HighContrast ?? 3;
    return ct.kind === darkKind || ct.kind === hcDarkKind;
  }

  _resolveEffectiveTheme(vscode, requestedTheme, colorThemeOverride) {
    if (!requestedTheme || requestedTheme === 'auto') {
      return this._isIdeDarkTheme(vscode, colorThemeOverride) ? 'dark' : 'light';
    }
    return requestedTheme;
  }

  _ensureClient() {
    if (this.client) return this.client;
    const vscode = this.getVscode();
    const cfg = vscode.workspace.getConfiguration('wowui');
    const configuredPath = cfg.get('preview.hostPath') || '';
    const spec = resolvePreviewHostLaunchSpec(this.extensionPath, this.workspaceRoot, configuredPath);
    this.client = new PreviewHostClient(spec, this.workspaceRoot);
    this.unsubscribeNotifications = this.client.onNotification((method, params) => {
      this._handleHostNotification(method, params);
    });
    return this.client;
  }

  _handleHostNotification(method, params) {
    if (!params) return;
    if (method === 'preview/frame' && params.sessionId === this.sessionId) {
      this.lastFrame = params;
      if (this.panel && this.panel.webview) {
        this.panel.webview.postMessage({ type: 'frame', frame: params });
      }
      return;
    }

    if (method === 'preview/status' && params.sessionId === this.sessionId) {
      if (this.panel && this.panel.webview) {
        this.panel.webview.postMessage({ type: 'status', state: params.state, message: params.message });
      }
      return;
    }

    if (method === 'preview/revealSource' && params.sessionId === this.sessionId && params.location) {
      this._revealSourceLocation(params.location);
    }
  }

  async _revealSourceLocation(loc) {
    if (!loc || !loc.filePath) return;
    const vscode = this.getVscode();
    try {
      const uri = vscode.Uri.file(loc.filePath);
      const doc = await vscode.workspace.openTextDocument(uri);
      const line = Math.max(0, (loc.line || 1) - 1);
      const col = Math.max(0, (loc.column || 1) - 1);
      const endLine = Math.max(line, (loc.endLine || loc.line || 1) - 1);
      const endCol = Math.max(col, (loc.endColumn || loc.column || 1) - 1);
      const range = new vscode.Range(line, col, endLine, endCol);

      let viewCol = vscode.ViewColumn ? vscode.ViewColumn.One : 1;
      const visibleEditors = Array.isArray(vscode.window?.visibleTextEditors)
        ? vscode.window.visibleTextEditors
        : [];
      const matchingEditor = visibleEditors.find((ed) => {
        const p = ed?.document?.uri?.fsPath || ed?.document?.fileName || '';
        return p && p.toLowerCase() === loc.filePath.toLowerCase();
      });
      if (matchingEditor && matchingEditor.viewColumn !== undefined) {
        viewCol = matchingEditor.viewColumn;
      }

      const editor = await vscode.window.showTextDocument(doc, {
        viewColumn: viewCol,
        preserveFocus: false,
        selection: range
      });
      if (editor && typeof editor.revealRange === 'function') {
        editor.revealRange(range);
      }
    } catch {
      // Ignore if target file was deleted or outside workspace.
    }
  }

  async openPreview(document, besideOrOptions = true) {
    const vscode = this.getVscode();
    if (!document || !document.uri) return null;
    const filePath = document.uri.fsPath || document.fileName;
    if (!filePath) return null;

    const opts = typeof besideOrOptions === 'object' && besideOrOptions !== null
      ? besideOrOptions
      : { beside: Boolean(besideOrOptions) };
    const beside = opts.beside !== undefined ? Boolean(opts.beside) : true;
    const preserveColumn = Boolean(opts.preserveColumn);

    const cfg = vscode.workspace.getConfiguration('wowui');
    let initialThemePreset = this.followIdeTheme ? 'auto' : this.options.theme;
    if (!this.panel) {
      const configuredTheme = cfg.get('preview.defaultTheme') || 'auto';
      initialThemePreset = configuredTheme;
      this.followIdeTheme = configuredTheme === 'auto';
      const effectiveTheme = this._resolveEffectiveTheme(vscode, configuredTheme);
      const configuredViewport = cfg.get('preview.defaultViewport') || 'auto';
      this.viewportPreset = configuredViewport;
      let width = this.options.width;
      let height = this.options.height;
      if (configuredViewport !== 'auto') {
        const parts = String(configuredViewport).split('x');
        if (parts.length === 2) {
          width = parseInt(parts[0], 10) || width;
          height = parseInt(parts[1], 10) || height;
        }
      }
      this.options = { ...this.options, theme: effectiveTheme, width, height };
    }

    this.activeFilePath = filePath;
    const title = `Preview ${path.basename(filePath)}`;
    const column = beside
      ? (vscode.ViewColumn ? vscode.ViewColumn.Beside : 2)
      : (vscode.ViewColumn ? vscode.ViewColumn.Active : 1);

    if (!this.panel) {
      const panel = vscode.window.createWebviewPanel(
        'wowui.livePreview',
        title,
        { viewColumn: column, preserveFocus: true },
        { enableScripts: true, retainContextWhenHidden: true }
      );
      this.panel = panel;
      panel.webview.html = buildPreviewWebviewHtml(panel.webview.cspSource, {
        ...this.options,
        themePreset: initialThemePreset,
        viewportPreset: this.viewportPreset
      });

      panel.webview.onDidReceiveMessage((msg) => {
        this._handleWebviewMessage(msg);
      });

      panel.onDidDispose(() => {
        if (this.panel === panel) {
          this.panel = null;
        }
        this.activeFilePath = null;
        this.lastFrame = null;
        if (this.changeDebounceTimer) {
          clearTimeout(this.changeDebounceTimer);
          this.changeDebounceTimer = null;
        }
        const activeClient = this.client;
        if (activeClient) {
          this.client = null;
          if (this.unsubscribeNotifications) {
            this.unsubscribeNotifications();
            this.unsubscribeNotifications = null;
          }
          activeClient
            .request('preview/close', { sessionId: this.sessionId })
            .catch(() => {})
            .finally(() => {
              activeClient.dispose().catch(() => {});
            });
        }
      });
    } else {
      this.panel.title = title;
      if (typeof this.panel.reveal === 'function') {
        const targetCol = preserveColumn && this.panel.viewColumn !== undefined
          ? this.panel.viewColumn
          : column;
        this.panel.reveal(targetCol, true);
      }
    }

    const client = this._ensureClient();
    await client.ensureStarted();
    const frame = await client.request('preview/open', {
      sessionId: this.sessionId,
      filePath,
      source: typeof document.getText === 'function' ? document.getText() : undefined,
      workspaceRoot: this.workspaceRoot,
      options: this.options
    });
    if (frame) {
      this.lastFrame = frame;
      if (this.panel && this.panel.webview) {
        this.panel.webview.postMessage({ type: 'frame', frame });
      }
    }
    return frame;
  }

  async openPreviewBelow(document) {
    const vscode = this.getVscode();
    const frame = await this.openPreview(document, { beside: true });
    if (typeof vscode.commands?.executeCommand === 'function') {
      try {
        await vscode.commands.executeCommand('workbench.action.editorLayoutTwoRows');
      } catch {
        try {
          await vscode.commands.executeCommand('workbench.action.toggleEditorGroupLayout');
        } catch {
          // Ignore if host environment does not support layout commands.
        }
      }
    }
    return frame;
  }

  async toggleSplitLayout() {
    const vscode = this.getVscode();
    if (typeof vscode.commands?.executeCommand !== 'function') return false;
    try {
      await vscode.commands.executeCommand('workbench.action.toggleEditorGroupLayout');
      return true;
    } catch {
      return false;
    }
  }

  closePreview() {
    if (!this.panel) return false;
    const panel = this.panel;
    try {
      panel.dispose();
    } catch {
      this.panel = null;
    }
    return true;
  }

  onColorThemeChanged(colorTheme) {
    if (!this.followIdeTheme || !this.panel || !this.client) return;
    const vscode = this.getVscode();
    const nextTheme = this._resolveEffectiveTheme(vscode, 'auto', colorTheme);
    if (nextTheme === this.options.theme) return;
    this.options = { ...this.options, theme: nextTheme };
    this.client
      .request('preview/setOptions', {
        sessionId: this.sessionId,
        options: this.options
      })
      .then((frame) => {
        if (frame && this.panel && this.panel.webview) {
          this.lastFrame = frame;
          this.panel.webview.postMessage({ type: 'frame', frame });
        }
      })
      .catch(() => {});
  }

  _postFrame(frame) {
    if (!frame) return;
    this.lastFrame = frame;
    if (this.panel && this.panel.webview) {
      this.panel.webview.postMessage({ type: 'frame', frame });
    }
  }

  async _flushOptions() {
    if (!this.client) return;
    if (this._optionsInFlight) {
      this._pendingOptions = true;
      return;
    }
    this._optionsInFlight = true;
    try {
      while (this.client && this.panel) {
        this._pendingOptions = false;
        const frame = await this.client.request('preview/setOptions', {
          sessionId: this.sessionId,
          options: this.options
        });
        this._postFrame(frame);
        if (!this._pendingOptions) break;
      }
    } finally {
      this._optionsInFlight = false;
    }
  }

  async _flushPointerMove(msg) {
    if (!this.client) return;
    if (this._moveInFlight) {
      this._pendingMove = msg;
      return;
    }
    this._moveInFlight = true;
    try {
      let current = msg;
      while (current && this.client && this.panel) {
        this._pendingMove = null;
        await this.client.request('preview/pointerEvent', {
          sessionId: this.sessionId,
          kind: 'move',
          x: current.x || 0,
          y: current.y || 0,
          deltaX: 0,
          deltaY: 0,
          button: 0
        });
        current = this._pendingMove;
      }
    } finally {
      this._moveInFlight = false;
    }
  }

  async _flushDocumentUpdate(filePath, source, triggerRebuild) {
    if (!this.client || !this.panel) return;
    if (this._updateInFlight) {
      this._pendingUpdate = {
        filePath,
        source,
        triggerRebuild: Boolean(triggerRebuild || this._pendingUpdate?.triggerRebuild)
      };
      return;
    }
    this._updateInFlight = true;
    try {
      let cur = { filePath, source, triggerRebuild: Boolean(triggerRebuild) };
      while (cur && this.client && this.panel) {
        this._pendingUpdate = null;
        const frame = await this.client.request('preview/updateDocument', {
          sessionId: this.sessionId,
          filePath: cur.filePath,
          source: cur.source,
          triggerRebuild: cur.triggerRebuild
        });
        this._postFrame(frame);
        cur = this._pendingUpdate;
      }
    } finally {
      this._updateInFlight = false;
    }
  }

  async _handleWebviewMessage(msg) {
    if (!msg) return;

    if (msg.type === 'toggleSplitLayout') {
      await this.toggleSplitLayout();
      return;
    }

    if (msg.type === 'closePreview') {
      this.closePreview();
      return;
    }

    if (!this.client) return;

    if (msg.type === 'ready') {
      const hasViewport = typeof msg.width === 'number' && msg.width >= 200 &&
        typeof msg.height === 'number' && msg.height >= 120;
      if (hasViewport && (Math.abs(msg.width - this.options.width) >= 4 || Math.abs(msg.height - this.options.height) >= 4)) {
        this.options = {
          ...this.options,
          width: Math.round(msg.width),
          height: Math.round(msg.height),
          scale: typeof msg.scale === 'number' && msg.scale >= 1 ? msg.scale : this.options.scale
        };
        await this._flushOptions();
        return;
      }
      if (this.lastFrame && this.panel && this.panel.webview) {
        this.panel.webview.postMessage({ type: 'frame', frame: this.lastFrame });
      }
      return;
    }

    if (msg.type === 'setOptions' && msg.options) {
      const vscode = this.getVscode();
      const incoming = { ...msg.options };
      if (incoming.theme === 'auto') {
        this.followIdeTheme = true;
        incoming.theme = this._resolveEffectiveTheme(vscode, 'auto');
      } else if (typeof incoming.theme === 'string' && incoming.theme.length > 0) {
        this.followIdeTheme = false;
      }
      this.options = { ...this.options, ...incoming };
      await this._flushOptions();
      return;
    }

    if (msg.type === 'pointer') {
      if (msg.kind === 'move') {
        await this._flushPointerMove(msg);
        return;
      }
      await this.client.request('preview/pointerEvent', {
        sessionId: this.sessionId,
        kind: msg.kind,
        x: msg.x || 0,
        y: msg.y || 0,
        deltaX: msg.deltaX || 0,
        deltaY: msg.deltaY || 0,
        button: msg.button || 0
      });
      return;
    }

    if (msg.type === 'key') {
      await this.client.request('preview/keyEvent', {
        sessionId: this.sessionId,
        kind: msg.kind || 'keydown',
        key: msg.key || null,
        text: msg.text || null,
        ctrl: Boolean(msg.ctrl),
        shift: Boolean(msg.shift),
        alt: Boolean(msg.alt),
        meta: Boolean(msg.meta)
      });
      return;
    }

    if (msg.type === 'rebuild') {
      const frame = await this.client.request('preview/rebuild', {
        sessionId: this.sessionId,
        forceRebuild: true
      });
      this._postFrame(frame);
      return;
    }

    if (msg.type === 'revealDiagnostic' && msg.filePath) {
      await this._revealSourceLocation({
        filePath: msg.filePath,
        line: msg.line || 1,
        column: msg.column || 1,
        endLine: msg.line || 1,
        endColumn: msg.column || 1
      });
    }
  }

  onDocumentChanged(document) {
    if (!this.panel || !this.client || !document || !document.uri) return;
    const filePath = document.uri.fsPath || document.fileName;
    if (!filePath) return;

    if (this.changeDebounceTimer) clearTimeout(this.changeDebounceTimer);
    this.changeDebounceTimer = setTimeout(() => {
      this.changeDebounceTimer = null;
      if (!this.panel || !this.client) return;
      const source = typeof document.getText === 'function' ? document.getText() : '';
      this._flushDocumentUpdate(filePath, source, false).catch(() => {});
    }, 110);
  }

  onDocumentSaved(document) {
    if (!this.panel || !this.client || !document || !document.uri) return;
    const filePath = document.uri.fsPath || document.fileName;
    if (!filePath) return;

    const vscode = this.getVscode();
    const autoRebuild = vscode.workspace.getConfiguration('wowui').get('preview.autoRebuildOnSave');
    const triggerRebuild = autoRebuild === undefined ? true : Boolean(autoRebuild);

    if (this.changeDebounceTimer) {
      clearTimeout(this.changeDebounceTimer);
      this.changeDebounceTimer = null;
    }

    const source = typeof document.getText === 'function' ? document.getText() : '';
    this._flushDocumentUpdate(filePath, source, triggerRebuild).catch(() => {});
  }

  onActiveEditorChanged(editor) {
    if (!this.panel || !editor || !editor.document) return;
    const doc = editor.document;
    const filePath = doc.uri?.fsPath || doc.fileName || '';
    if (!filePath.toLowerCase().endsWith('.wowui')) return;
    if (this.activeFilePath && this.activeFilePath.toLowerCase() === filePath.toLowerCase()) return;
    this.openPreview(doc, { beside: true, preserveColumn: true }).catch(() => {});
  }

  async dispose() {
    if (this.changeDebounceTimer) {
      clearTimeout(this.changeDebounceTimer);
      this.changeDebounceTimer = null;
    }
    if (this.unsubscribeNotifications) {
      this.unsubscribeNotifications();
      this.unsubscribeNotifications = null;
    }
    if (this.panel) {
      try { this.panel.dispose(); } catch {}
      this.panel = null;
    }
    if (this.client) {
      await this.client.dispose();
      this.client = null;
    }
  }
}

module.exports = {
  WowUiPreviewController,
  buildPreviewWebviewHtml
};
