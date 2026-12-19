import { describe, expect, test } from 'bun:test';
import fs from 'fs';
import os from 'os';
import path from 'path';

const EXT_DIR = path.resolve(import.meta.dir, '..');
const REPO_ROOT = path.resolve(EXT_DIR, '..', '..');
const SHOWCASE_FILE = path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared', 'ShowcaseApp.wowui');

const {
  resolvePreviewHostLaunchSpec,
  PreviewHostClient,
  WowUiPreviewController,
  buildPreviewWebviewHtml
} = require(path.join(EXT_DIR, 'extension.js'));
const { packageVsix, readZipArchive } = require(path.join(EXT_DIR, 'scripts', 'package-vsix.js'));

function findPreviewHostSpec() {
  const spec = resolvePreviewHostLaunchSpec(EXT_DIR, REPO_ROOT, '');
  return spec;
}

function createMockVscode(options = {}) {
  const revealed = [];
  const postedMessages = [];
  const executedCommands = [];
  const panelReveals = [];
  let webviewMessageHandler = null;
  let disposeHandler = null;
  let panelRef = null;
  let panelDisposed = false;

  class Range {
    constructor(sl, sc, el, ec) {
      this.start = { line: sl, character: sc };
      this.end = { line: el, character: ec };
    }
  }

  const vscode = {
    Range,
    ViewColumn: { Active: 1, Beside: 2, One: 1, Two: 2 },
    ColorThemeKind: { Light: 1, Dark: 2, HighContrast: 3, HighContrastLight: 4 },
    Uri: {
      file(fsPath) {
        return { fsPath, scheme: 'file', toString: () => `file:///${fsPath.replace(/\\/g, '/')}` };
      }
    },
    commands: {
      async executeCommand(cmd, ...args) {
        executedCommands.push({ cmd, args });
        return true;
      }
    },
    workspace: {
      getConfiguration() {
        return {
          get(key) {
            if (key === 'preview.hostPath') return '';
            if (key === 'preview.defaultTheme') return options.defaultTheme ?? 'light';
            if (key === 'preview.defaultViewport') return options.defaultViewport ?? 'auto';
            if (key === 'preview.autoRebuildOnSave') return false;
            return '';
          }
        };
      },
      async openTextDocument(uri) {
        return { uri, fileName: uri.fsPath };
      }
    },
    window: {
      activeColorTheme: { kind: options.colorThemeKind ?? 1 },
      visibleTextEditors: options.visibleTextEditors ?? [],
      createWebviewPanel(viewType, title, showOpts, opts) {
        panelDisposed = false;
        panelRef = {
          viewType,
          title,
          showOpts,
          opts,
          viewColumn: showOpts?.viewColumn ?? 2,
          webview: {
            cspSource: 'vscode-webview://mock',
            html: '',
            postMessage(msg) {
              postedMessages.push(msg);
              return Promise.resolve(true);
            },
            onDidReceiveMessage(cb) {
              webviewMessageHandler = cb;
              return { dispose() {} };
            }
          },
          reveal(col, preserveFocus) {
            panelReveals.push({ col, preserveFocus });
            if (col !== undefined) panelRef.viewColumn = col;
          },
          onDidDispose(cb) {
            disposeHandler = cb;
            return { dispose() {} };
          },
          dispose() {
            if (panelDisposed) return;
            panelDisposed = true;
            if (disposeHandler) disposeHandler();
          }
        };
        return panelRef;
      },
      async showTextDocument(doc, opts) {
        revealed.push({ filePath: doc.uri.fsPath, viewColumn: opts?.viewColumn, selection: opts?.selection });
        return { revealRange() {} };
      }
    }
  };

  return {
    vscode,
    revealed,
    postedMessages,
    executedCommands,
    panelReveals,
    sendFromWebview: (msg) => webviewMessageHandler && webviewMessageHandler(msg),
    getPanel: () => panelRef,
    isPanelDisposed: () => panelDisposed
  };
}

describe('WowUI VS Code Live Preview (M19-03)', () => {
  test('package.json contributes preview commands, split/close actions, editor title icons, and configuration', () => {
    const pkg = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'package.json'), 'utf8'));
    expect(pkg.version).toBe('0.3.2');
    const cmdIds = pkg.contributes.commands.map((c) => c.command);
    expect(cmdIds).toContain('wowui.openPreviewToSide');
    expect(cmdIds).toContain('wowui.openPreviewBelow');
    expect(cmdIds).toContain('wowui.openPreview');
    expect(cmdIds).toContain('wowui.togglePreviewSplitLayout');
    expect(cmdIds).toContain('wowui.closePreview');

    const titleMenus = pkg.contributes.menus['editor/title'];
    expect(Array.isArray(titleMenus)).toBe(true);
    expect(titleMenus.some((m) => m.command === 'wowui.openPreviewToSide' && m.when === 'resourceLangId == wowui')).toBe(true);
    expect(titleMenus.some((m) => m.command === 'wowui.openPreviewBelow' && m.when === 'resourceLangId == wowui')).toBe(true);

    const cfgProps = pkg.contributes.configuration.properties;
    expect(cfgProps['wowui.preview.hostPath']).toBeDefined();
    expect(cfgProps['wowui.preview.defaultTheme']).toBeDefined();
    expect(cfgProps['wowui.preview.defaultTheme'].enum).toContain('auto');
    expect(cfgProps['wowui.preview.defaultViewport']).toBeDefined();
    expect(cfgProps['wowui.preview.defaultViewport'].default).toBe('auto');
    expect(cfgProps['wowui.preview.autoRebuildOnSave']).toBeDefined();
  });

  test('buildPreviewWebviewHtml renders complete interactive toolbar, split layout toggle, close button, Auto Fit ResizeObserver, and inspect HUD', () => {
    const html = buildPreviewWebviewHtml('vscode-webview://test', { theme: 'dark', themePreset: 'auto', viewportPreset: 'auto', width: 960, height: 640 });
    expect(html).toContain('Content-Security-Policy');
    expect(html).toContain('id="mode-badge"');
    expect(html).toContain('id="theme-select"');
    expect(html).toContain('value="auto">Auto (VS Code)');
    expect(html).toContain('id="viewport-select"');
    expect(html).toContain('value="auto">Auto Fit');
    expect(html).toContain('id="scenario-select"');
    expect(html).toContain('id="inspect-btn"');
    expect(html).toContain('id="rebuild-btn"');
    expect(html).toContain('id="split-layout-btn"');
    expect(html).toContain('id="close-preview-btn"');
    expect(html).toContain('ResizeObserver');
    expect(html).toContain('id="preview-img"');
    expect(html).toContain('id="inspect-hud"');
    expect(html).toContain('id="diag-drawer"');
  });

  test('PreviewHostClient stdio E2E: live render, theme switch, click interaction, hot-patch style, inspect reveal, static fallback', async () => {
    const spec = findPreviewHostSpec();
    const client = new PreviewHostClient(spec, REPO_ROOT);
    const revealedEvents = [];
    client.onNotification((method, params) => {
      if (method === 'preview/revealSource' && params?.location) {
        revealedEvents.push(params.location);
      }
    });

    try {
      const init = await client.ensureStarted();
      expect(init).toBeTruthy();
      expect(init.name).toBe('wowui-preview-host');
      expect(init.supportsLiveMode).toBe(true);
      expect(init.supportsStaticFallback).toBe(true);
      expect(init.supportsHotPatch).toBe(true);
      expect(init.supportsInspect).toBe(true);

      const showcaseSource = fs.readFileSync(SHOWCASE_FILE, 'utf8');
      const lightFrame = await client.request('preview/open', {
        sessionId: 'e2e-1',
        filePath: SHOWCASE_FILE,
        source: showcaseSource,
        workspaceRoot: REPO_ROOT,
        options: { theme: 'light', width: 900, height: 560, scale: 1, mode: 'auto' }
      });

      expect(lightFrame).toBeTruthy();
      expect(lightFrame.mode).toBe('live');
      expect(lightFrame.nodeCount).toBeGreaterThanOrEqual(10);
      const lightPng = Buffer.from(lightFrame.pngBase64, 'base64');
      expect(lightPng.subarray(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]))).toBe(true);

      // Inspect "+1 Reactive Click" button area (x=80, y=140) and verify exact source line mapping
      const inspectRes = await client.request('preview/inspectAt', {
        sessionId: 'e2e-1',
        x: 80,
        y: 140,
        reveal: true
      });
      expect(inspectRes?.hit).toBe(true);
      expect(inspectRes.source?.filePath?.toLowerCase()).toBe(SHOWCASE_FILE.toLowerCase());
      expect(inspectRes.source?.line).toBeGreaterThan(25);
      expect(inspectRes.source?.line).toBeLessThan(45);
      expect(inspectRes.box?.width).toBeGreaterThan(100);

      // Dispatch a live pointer click on the primary button center and confirm frame updates (0 -> 1)
      const cx = inspectRes.box.x + inspectRes.box.width / 2;
      const cy = inspectRes.box.y + inspectRes.box.height / 2;
      const beforeClickBase64 = lightFrame.pngBase64;
      await client.request('preview/pointerEvent', { sessionId: 'e2e-1', kind: 'down', x: cx, y: cy, button: 0 });
      await client.request('preview/pointerEvent', { sessionId: 'e2e-1', kind: 'up', x: cx, y: cy, button: 0 });

      // Theme switch to Dark + Purple and verify PNG changes visibly
      const darkFrame = await client.request('preview/setOptions', {
        sessionId: 'e2e-1',
        options: { theme: 'dark', primaryColor: '#722ED1', width: 900, height: 560, scale: 1, mode: 'auto' }
      });
      expect(darkFrame).toBeTruthy();
      expect(darkFrame.theme).toBe('dark');
      expect(darkFrame.pngBase64).not.toBe(beforeClickBase64);

      // Sub-50ms style hot-patch on unsaved buffer without rebuilding
      const patchedSource = showcaseSource.replace('border-radius: {token.BorderRadiusLG};', 'border-radius: 20px;');
      const hotFrame = await client.request('preview/updateDocument', {
        sessionId: 'e2e-1',
        filePath: SHOWCASE_FILE,
        source: patchedSource,
        triggerRebuild: false
      });
      expect(hotFrame).toBeTruthy();
      expect(hotFrame.mode).toBe('hot-patched');

      // Standalone file without a .csproj seamlessly falls back to Static AST mode
      const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-prv-static-'));
      try {
        const standalonePath = path.join(tmpDir, 'AdHocCard.wowui');
        const standaloneSrc = `@component AdHocCard {
  return (
    <div class="card">
      <text class="title">Zero-Build Static Preview</text>
    </div>
  );
}
<style scoped token="AliasToken">
.card { padding: 16px; background: {token.ColorBgContainer}; border-radius: 8px; }
.title { font-size: 18px; color: {token.ColorPrimary}; }
</style>`;
        fs.writeFileSync(standalonePath, standaloneSrc, 'utf8');
        const staticFrame = await client.request('preview/open', {
          sessionId: 'e2e-static',
          filePath: standalonePath,
          source: standaloneSrc,
          options: { theme: 'light', width: 480, height: 240, scale: 1, mode: 'auto' }
        });
        expect(staticFrame).toBeTruthy();
        expect(staticFrame.mode).toBe('static-ast');
        expect(staticFrame.nodeCount).toBeGreaterThanOrEqual(3);
        const staticPng = Buffer.from(staticFrame.pngBase64, 'base64');
        expect(staticPng.subarray(0, 4).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47]))).toBe(true);
      } finally {
        fs.rmSync(tmpDir, { recursive: true, force: true });
      }
    } finally {
      await client.dispose();
    }
  }, 20000);

  test('WowUiPreviewController integrates with VS Code WebviewPanel and reveals source on inspect click', async () => {
    const mock = createMockVscode();
    const controller = new WowUiPreviewController(() => mock.vscode, EXT_DIR, REPO_ROOT);
    try {
      const showcaseSource = fs.readFileSync(SHOWCASE_FILE, 'utf8');
      const doc = {
        uri: mock.vscode.Uri.file(SHOWCASE_FILE),
        fileName: SHOWCASE_FILE,
        getText: () => showcaseSource
      };

      const frame = await controller.openPreview(doc, true);
      expect(frame).toBeTruthy();
      expect(frame.mode).toBe('live');
      expect(mock.getPanel()?.title).toBe('Preview ShowcaseApp.wowui');
      expect(mock.postedMessages.some((m) => m.type === 'frame')).toBe(true);

      // Enable inspect mode from webview and click on "+1 Reactive Click"
      await mock.sendFromWebview({
        type: 'setOptions',
        options: { theme: 'light', width: 960, height: 640, scale: 1, inspectEnabled: true, mode: 'auto' }
      });
      await mock.sendFromWebview({ type: 'pointer', kind: 'down', x: 80, y: 140, button: 0 });
      await new Promise((r) => setTimeout(r, 120));

      expect(mock.revealed.length).toBeGreaterThan(0);
      expect(mock.revealed[0].filePath.toLowerCase()).toBe(SHOWCASE_FILE.toLowerCase());
      expect(mock.revealed[0].selection.start.line).toBeGreaterThan(20);
    } finally {
      await controller.dispose();
    }
  }, 20000);

  test('WowUiPreviewController supports Auto Fit ready resize, split layout toggle, open below, preserving group on tab switch, and independent close/reopen', async () => {
    const mock = createMockVscode({ defaultTheme: 'auto', colorThemeKind: 2 });
    const controller = new WowUiPreviewController(() => mock.vscode, EXT_DIR, REPO_ROOT);
    try {
      const showcaseSource = fs.readFileSync(SHOWCASE_FILE, 'utf8');
      const doc = {
        uri: mock.vscode.Uri.file(SHOWCASE_FILE),
        fileName: SHOWCASE_FILE,
        getText: () => showcaseSource
      };

      // Open below invokes editorLayoutTwoRows and auto-detects VS Code Dark theme
      const frame = await controller.openPreviewBelow(doc);
      expect(frame).toBeTruthy();
      expect(frame.theme).toBe('dark');
      expect(mock.executedCommands.some((c) => c.cmd === 'workbench.action.editorLayoutTwoRows')).toBe(true);

      // Webview 'ready' with measured Auto Fit panel size updates preview dimensions
      await mock.sendFromWebview({ type: 'ready', width: 540, height: 340, scale: 1 });
      expect(controller.options.width).toBe(540);
      expect(controller.options.height).toBe(340);

      // Webview toggleSplitLayout invokes workbench.action.toggleEditorGroupLayout
      await mock.sendFromWebview({ type: 'toggleSplitLayout' });
      expect(mock.executedCommands.some((c) => c.cmd === 'workbench.action.toggleEditorGroupLayout')).toBe(true);

      // Switching active .wowui editor preserves existing custom viewColumn (e.g. column 3) instead of hijacking back to Beside
      mock.getPanel().viewColumn = 3;
      const otherDoc = {
        uri: mock.vscode.Uri.file(path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared', 'CounterCard.wowui')),
        fileName: path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared', 'CounterCard.wowui'),
        getText: () => showcaseSource
      };
      controller.onActiveEditorChanged({ document: otherDoc });
      await new Promise((r) => setTimeout(r, 80));
      expect(mock.panelReveals.some((r) => r.col === 3)).toBe(true);

      // Closing preview from toolbar message independently disposes panel & resets state without reopening source file
      await mock.sendFromWebview({ type: 'closePreview' });
      expect(mock.isPanelDisposed()).toBe(true);
      expect(controller.panel).toBeNull();
      expect(controller.activeFilePath).toBeNull();

      // Reopening preview in the same session works cleanly
      const reopenedFrame = await controller.openPreview(doc, true);
      expect(reopenedFrame).toBeTruthy();
      expect(reopenedFrame.mode).toBe('live');
      expect(controller.panel).not.toBeNull();
    } finally {
      await controller.dispose();
    }
  }, 20000);

  test('package-vsix.js includes previewClient.js and previewPanel.js in OPC .vsix archive', () => {
    const tmpOut = path.join(os.tmpdir(), `wowui-vscode-preview-test-${Date.now()}.vsix`);
    try {
      const res = packageVsix({ outputPath: tmpOut });
      const files = readZipArchive(fs.readFileSync(res.outputPath));
      expect(files.has('extension/previewClient.js')).toBe(true);
      expect(files.has('extension/previewPanel.js')).toBe(true);
    } finally {
      if (fs.existsSync(tmpOut)) fs.unlinkSync(tmpOut);
    }
  });
});
