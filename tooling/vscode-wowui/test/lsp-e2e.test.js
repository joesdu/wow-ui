import { describe, expect, test } from 'bun:test';
import fs from 'fs';
import os from 'os';
import path from 'path';
import { pathToFileURL } from 'url';

const EXT_DIR = path.resolve(import.meta.dir, '..');
const REPO_ROOT = path.resolve(EXT_DIR, '..', '..');
const SAMPLES_SHARED_DIR = path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared');

const extensionMod = require(path.join(EXT_DIR, 'extension.js'));
const { packageVsix, readZipArchive } = require(path.join(EXT_DIR, 'scripts', 'package-vsix.js'));

function findAotLspBinary() {
  if (process.env.WOWUI_LSP_PATH && fs.existsSync(process.env.WOWUI_LSP_PATH)) {
    return process.env.WOWUI_LSP_PATH;
  }
  const exeName = process.platform === 'win32' ? 'wowui-lsp.exe' : 'wowui-lsp';
  const rid = process.platform === 'win32'
    ? 'win-x64'
    : (process.platform === 'darwin' ? 'osx-arm64' : 'linux-x64');
  const candidates = [
    path.join(REPO_ROOT, 'artifacts', 'aot-lsp', rid, exeName),
    path.join(REPO_ROOT, 'artifacts', 'aot-lsp', 'win-x64', exeName),
    path.join(REPO_ROOT, 'artifacts', 'aot-lsp', 'linux-x64', exeName),
    path.join(REPO_ROOT, 'artifacts', 'aot-lsp', 'osx-arm64', exeName),
    path.join(REPO_ROOT, 'tooling', 'vs-wowui', 'server', exeName),
    path.join(REPO_ROOT, 'src', 'WowUI.LanguageServer', 'bin', 'Release', 'net11.0', rid, 'publish', exeName)
  ];
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) return candidate;
  }
  throw new Error(
    `Native AOT wowui-lsp binary not found. Run: dotnet publish src/WowUI.LanguageServer -c Release -r win-x64 -o artifacts/aot-lsp/win-x64 -warnaserror`
  );
}

class LiveLspClient {
  constructor(binaryPath) {
    this.proc = Bun.spawn([binaryPath, '--stdio'], {
      stdin: 'pipe',
      stdout: 'pipe',
      stderr: 'pipe'
    });
    this.nextId = 1;
    this.pending = new Map();
    this.notificationWaiters = [];
    this.notifications = [];
    this.rxBuffer = Buffer.alloc(0);
    this._readerDone = this._pumpStdout();
  }

  async _pumpStdout() {
    const reader = this.proc.stdout.getReader();
    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      this.rxBuffer = Buffer.concat([this.rxBuffer, Buffer.from(value)]);
      this._drainMessages();
    }
  }

  _drainMessages() {
    while (true) {
      const headerEnd = this.rxBuffer.indexOf('\r\n\r\n');
      if (headerEnd < 0) return;
      const header = this.rxBuffer.subarray(0, headerEnd).toString('ascii');
      const match = /Content-Length:\s*(\d+)/i.exec(header);
      if (!match) throw new Error(`Malformed LSP header: ${header}`);
      const contentLen = parseInt(match[1], 10);
      const bodyStart = headerEnd + 4;
      if (this.rxBuffer.length < bodyStart + contentLen) return;

      const bodyJson = this.rxBuffer.subarray(bodyStart, bodyStart + contentLen).toString('utf8');
      this.rxBuffer = this.rxBuffer.subarray(bodyStart + contentLen);

      const msg = JSON.parse(bodyJson);
      if (msg.id !== undefined && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) reject(new Error(`LSP error ${msg.error.code}: ${msg.error.message}`));
        else resolve(msg.result);
      } else if (msg.method) {
        this.notifications.push(msg);
        for (let i = 0; i < this.notificationWaiters.length; i++) {
          const waiter = this.notificationWaiters[i];
          if (waiter.predicate(msg)) {
            this.notificationWaiters.splice(i, 1);
            waiter.resolve(msg);
            break;
          }
        }
      }
    }
  }

  _send(payload) {
    const body = Buffer.from(JSON.stringify(payload), 'utf8');
    const header = Buffer.from(`Content-Length: ${body.length}\r\n\r\n`, 'ascii');
    this.proc.stdin.write(Buffer.concat([header, body]));
  }

  request(method, params) {
    const id = this.nextId++;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(new Error(`LSP request '${method}' timed out.`));
      }, 5000);
      this.pending.set(id, {
        resolve: (val) => { clearTimeout(timer); resolve(val); },
        reject: (err) => { clearTimeout(timer); reject(err); }
      });
      this._send({ jsonrpc: '2.0', id, method, params });
    });
  }

  notify(method, params) {
    this._send({ jsonrpc: '2.0', method, params });
  }

  waitForNotification(predicate, timeoutMs = 5000) {
    const existingIdx = this.notifications.findIndex(predicate);
    if (existingIdx >= 0) {
      const [found] = this.notifications.splice(existingIdx, 1);
      return Promise.resolve(found);
    }
    return new Promise((resolve, reject) => {
      const waiter = {
        predicate,
        resolve: (msg) => { clearTimeout(timer); resolve(msg); }
      };
      const timer = setTimeout(() => {
        const idx = this.notificationWaiters.indexOf(waiter);
        if (idx >= 0) this.notificationWaiters.splice(idx, 1);
        reject(new Error('Timed out waiting for LSP notification.'));
      }, timeoutMs);
      this.notificationWaiters.push(waiter);
    });
  }

  async shutdownAndExit() {
    const res = await this.request('shutdown', null);
    this.notify('exit', null);
    this.proc.stdin.end();
    const exitCode = await this.proc.exited;
    await this._readerDone;
    return { shutdownResult: res, exitCode };
  }
}

describe('WowUI VS Code Extension & Grammar Schema', () => {
  test('canonical TextMate grammar and language-configuration are valid JSON and byte-identical', () => {
    const canonicalGrammarPath = path.join(REPO_ROOT, 'tooling', 'grammars', 'wowui.tmLanguage.json');
    const vscodeGrammarPath = path.join(EXT_DIR, 'syntaxes', 'wowui.tmLanguage.json');
    const canonicalLangCfgPath = path.join(REPO_ROOT, 'tooling', 'grammars', 'wowui.language-configuration.json');
    const vscodeLangCfgPath = path.join(EXT_DIR, 'language-configuration.json');

    const canonGrammar = fs.readFileSync(canonicalGrammarPath);
    const vscodeGrammar = fs.readFileSync(vscodeGrammarPath);
    expect(canonGrammar.equals(vscodeGrammar)).toBe(true);

    const canonLangCfg = fs.readFileSync(canonicalLangCfgPath);
    const vscodeLangCfg = fs.readFileSync(vscodeLangCfgPath);
    expect(canonLangCfg.equals(vscodeLangCfg)).toBe(true);

    const parsedGrammar = JSON.parse(canonGrammar.toString('utf8'));
    expect(parsedGrammar.scopeName).toBe('source.wowui');
    expect(parsedGrammar.fileTypes).toContain('wowui');
    for (const key of [
      'directives',
      'script-block',
      'template-block',
      'style-less-block',
      'style-block',
      'template-component-tags',
      'template-slot-tags',
      'token-interpolation',
      'csharp-interpolation'
    ]) {
      expect(parsedGrammar.repository[key]).toBeDefined();
    }
  });

  test('package.json manifest schema and contributed file paths are valid', () => {
    const pkg = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'package.json'), 'utf8'));
    expect(pkg.name).toBe('wowui-vscode');
    expect(pkg.publisher).toBe('wowui');
    expect(pkg.version).toMatch(/^\d+\.\d+\.\d+/);
    expect(pkg.engines?.vscode).toBeTruthy();
    expect(fs.existsSync(path.join(EXT_DIR, pkg.main))).toBe(true);

    const lang = pkg.contributes.languages.find((l) => l.id === 'wowui');
    expect(lang).toBeDefined();
    expect(lang.extensions).toContain('.wowui');
    expect(fs.existsSync(path.join(EXT_DIR, lang.configuration))).toBe(true);

    const grammar = pkg.contributes.grammars.find((g) => g.scopeName === 'source.wowui');
    expect(grammar).toBeDefined();
    expect(fs.existsSync(path.join(EXT_DIR, grammar.path))).toBe(true);

    const commands = pkg.contributes.commands.map((c) => c.command);
    expect(commands).toContain('wowui.openDevTools');
    expect(commands).toContain('wowui.showProjectedCSharp');
    expect(pkg.contributes.configuration.properties['wowui.lsp.serverPath']).toBeDefined();
    expect(pkg.contributes.configuration.properties['wowui.devtools.url']).toBeDefined();
  });

  test('package-vsix.js builds and verifies a valid OPC .vsix archive', () => {
    const tmpOut = path.join(os.tmpdir(), `wowui-vscode-test-${Date.now()}.vsix`);
    try {
      const result = packageVsix({ outputPath: tmpOut });
      expect(fs.existsSync(result.outputPath)).toBe(true);
      expect(result.sizeBytes).toBeGreaterThan(1024);

      const archiveFiles = readZipArchive(fs.readFileSync(result.outputPath));
      expect(archiveFiles.has('[Content_Types].xml')).toBe(true);
      expect(archiveFiles.has('extension.vsixmanifest')).toBe(true);
      expect(archiveFiles.has('extension/package.json')).toBe(true);
      expect(archiveFiles.has('extension/extension.js')).toBe(true);
      expect(archiveFiles.has('extension/syntaxes/wowui.tmLanguage.json')).toBe(true);

      const contentTypesXml = archiveFiles.get('[Content_Types].xml').toString('utf8');
      expect(contentTypesXml).toContain('Extension="json"');
      expect(contentTypesXml).toContain('Extension="js"');
      expect(contentTypesXml).toContain('Extension="md"');
      expect(contentTypesXml).toContain('Extension="vsixmanifest"');
      expect(/Extension="\./.test(contentTypesXml)).toBe(false);

      const manifestXml = archiveFiles.get('extension.vsixmanifest').toString('utf8');
      expect(manifestXml).toContain('Id="wowui-vscode"');
      expect(manifestXml).toContain('InstallationTarget Id="Microsoft.VisualStudio.Code"');
      expect(manifestXml).toContain('Path="extension/package.json"');

      const archivedGrammar = archiveFiles.get('extension/syntaxes/wowui.tmLanguage.json');
      const canonicalGrammar = fs.readFileSync(path.join(REPO_ROOT, 'tooling', 'grammars', 'wowui.tmLanguage.json'));
      expect(archivedGrammar.equals(canonicalGrammar)).toBe(true);
      const grammarText = archivedGrammar.toString('utf8');
      expect(grammarText).not.toContain('"include": "source.cs"');
      expect(grammarText).not.toContain('"include": "source.css"');
      expect(grammarText).not.toContain('"include": "source.css.less"');
    } finally {
      if (fs.existsSync(tmpOut)) fs.unlinkSync(tmpOut);
    }
  });

  test('package-vsix.js fails non-zero when --bundle-lsp path is missing and bundles server cleanly when present', () => {
    const missingPath = path.join(os.tmpdir(), `missing-wowui-lsp-${Date.now()}.exe`);
    expect(() => packageVsix({ bundleLspPath: missingPath })).toThrow(/not found/i);

    // CLI invocation must also exit non-zero on missing --bundle-lsp target
    const cliProc = Bun.spawnSync(['bun', 'run', path.join(EXT_DIR, 'scripts', 'package-vsix.js'), '--bundle-lsp', missingPath]);
    expect(cliProc.exitCode).not.toBe(0);

    // Bundling an existing binary includes extension/server/<name> with ECMA-376 compliant Content_Types
    const realLsp = findAotLspBinary();
    const tmpBundled = path.join(os.tmpdir(), `wowui-vscode-bundled-${Date.now()}.vsix`);
    try {
      const res = packageVsix({ outputPath: tmpBundled, bundleLspPath: realLsp });
      const files = readZipArchive(fs.readFileSync(res.outputPath));
      const expectedEntry = `extension/server/${path.basename(realLsp)}`;
      expect(files.has(expectedEntry)).toBe(true);
      const ct = files.get('[Content_Types].xml').toString('utf8');
      expect(/Extension="\./.test(ct)).toBe(false);
    } finally {
      if (fs.existsSync(tmpBundled)) fs.unlinkSync(tmpBundled);
    }
  });
});

describe('Live Native AOT wowui-lsp.exe --stdio E2E Checklist', () => {
  test('runs full LSP v2 checklist over stdio against real Native AOT wowui-lsp.exe', async () => {
    const binaryPath = findAotLspBinary();
    const client = new LiveLspClient(binaryPath);

    const rootUri = pathToFileURL(SAMPLES_SHARED_DIR).href;
    const docPath = path.join(SAMPLES_SHARED_DIR, 'BunE2eTestCard.wowui');
    const docUri = pathToFileURL(docPath).href;
    const expectedBtnUri = pathToFileURL(path.join(SAMPLES_SHARED_DIR, 'WowButton.wowui')).href;

    const initialLines = [
      '@namespace WowUI.Demo.Shared',
      '@param string Heading = "Bun E2E"',
      '<script>',
      'public void OnAction() { }',
      '</script>',
      '<template>',
      '  <div class="e2e-root">',
      '    <text>{Heading}</text>',
      '    <WowButton Variant="primary" OnClick={OnAction} />',
      '  </div>',
      '</template>',
      '<style scoped lang="less" token="ButtonToken">',
      '@primary: {token.Alias.ColorPrimary};',
      '.pill-box(@r: 6px) {',
      '  border-radius: @r;',
      '}',
      '.e2e-root {',
      '  .pill-box(8px);',
      '  display: flex;',
      '  position: relative;',
      '  color: {token.PrimaryColor};',
      '  background: {token.Alias.ColorBgContainer};',
      '  border-color: @primary;',
      '}',
      '</style>'
    ];
    const initialText = initialLines.join('\n');

    // 1. initialize -> capabilities advertise LSP v2 incremental sync + definition + documentSymbol
    const initRes = await client.request('initialize', {
      processId: process.pid,
      rootUri,
      capabilities: {}
    });
    expect(initRes.capabilities.textDocumentSync).toBe(2);
    expect(initRes.capabilities.hoverProvider).toBe(true);
    expect(initRes.capabilities.definitionProvider).toBe(true);
    expect(initRes.capabilities.documentSymbolProvider).toBe(true);
    expect(initRes.capabilities.semanticTokensProvider?.full).toBe(true);
    expect(initRes.capabilities.semanticTokensProvider?.legend?.tokenTypes).toContain('keyword');
    expect(initRes.capabilities.semanticTokensProvider?.legend?.tokenTypes).toContain('property');
    expect(initRes.serverInfo.name).toBe('wowui-lsp');
    expect(initRes.serverInfo.version).toBe('0.2.0');
    client.notify('initialized', {});

    // 2. didOpen -> clean diagnostics
    const openDiagPromise = client.waitForNotification(
      (m) => m.method === 'textDocument/publishDiagnostics' && m.params.version === 1
    );
    client.notify('textDocument/didOpen', {
      textDocument: { uri: docUri, languageId: 'wowui', version: 1, text: initialText }
    });
    const openDiag = await openDiagPromise;
    expect(openDiag.params.diagnostics).toEqual([]);

    // 3. Incremental ranged didChange introducing unsupported CSS property -> WOW011 warning
    // Line 20: "  color: {token.PrimaryColor};" -> replace "color: {token.PrimaryColor}" with "cursor: pointer"
    const warnDiagPromise = client.waitForNotification(
      (m) => m.method === 'textDocument/publishDiagnostics' && m.params.version === 2
    );
    client.notify('textDocument/didChange', {
      textDocument: { uri: docUri, version: 2 },
      contentChanges: [
        {
          range: { start: { line: 20, character: 2 }, end: { line: 20, character: 29 } },
          text: 'cursor: pointer'
        }
      ]
    });
    const warnDiag = await warnDiagPromise;
    expect(warnDiag.params.diagnostics.length).toBe(1);
    expect(warnDiag.params.diagnostics[0].code).toBe('WOW011');
    expect(warnDiag.params.diagnostics[0].severity).toBe(2);
    expect(warnDiag.params.diagnostics[0].range.start).toEqual({ line: 20, character: 2 });

    // 4. Incremental ranged didChange fixing it back -> 0 diagnostics
    const fixDiagPromise = client.waitForNotification(
      (m) => m.method === 'textDocument/publishDiagnostics' && m.params.version === 3
    );
    client.notify('textDocument/didChange', {
      textDocument: { uri: docUri, version: 3 },
      contentChanges: [
        {
          range: { start: { line: 20, character: 2 }, end: { line: 20, character: 17 } },
          text: 'color: {token.PrimaryColor}'
        }
      ]
    });
    const fixDiag = await fixDiagPromise;
    expect(fixDiag.params.diagnostics).toEqual([]);

    // 5. Completions: CSS property, CSS enum values, scoped ButtonToken, chained AliasToken, Workspace component props
    const cssPropItems = await client.request('textDocument/completion', {
      textDocument: { uri: docUri },
      position: { line: 18, character: 2 }
    });
    const cssLabels = cssPropItems.map((i) => i.label);
    expect(cssLabels).toContain('grid-template-columns');
    expect(cssLabels).toContain('box-shadow');
    expect(cssLabels).toContain('z-index');
    expect(cssLabels).toContain('.pill-box');

    const displayValItems = await client.request('textDocument/completion', {
      textDocument: { uri: docUri },
      position: { line: 18, character: 11 }
    });
    expect(displayValItems.map((i) => i.label)).toContain('flex');
    expect(displayValItems.map((i) => i.label)).toContain('grid');

    const btnTokenItems = await client.request('textDocument/completion', {
      textDocument: { uri: docUri },
      position: { line: 20, character: 16 }
    });
    const btnTokenLabels = btnTokenItems.map((i) => i.label);
    expect(btnTokenLabels).toContain('token.PrimaryColor');
    expect(btnTokenLabels).toContain('token.DefaultHoverBg');
    expect(btnTokenLabels).toContain('token.Alias');

    const aliasTokenItems = await client.request('textDocument/completion', {
      textDocument: { uri: docUri },
      position: { line: 21, character: 27 }
    });
    expect(aliasTokenItems.map((i) => i.label)).toContain('token.Alias.ColorBgContainer');
    expect(aliasTokenItems.map((i) => i.label)).toContain('token.Alias.ColorPrimary');

    const compPropItems = await client.request('textDocument/completion', {
      textDocument: { uri: docUri },
      position: { line: 8, character: 15 }
    });
    const compPropLabels = compPropItems.map((i) => i.label);
    expect(compPropLabels).toContain('Label');
    expect(compPropLabels).toContain('Variant');
    expect(compPropLabels).toContain('Disabled');
    expect(compPropLabels).toContain('OnClick');

    // 6. Hover: Design Token, CSS property, and Workspace Component
    const tokenHover = await client.request('textDocument/hover', {
      textDocument: { uri: docUri },
      position: { line: 20, character: 20 }
    });
    expect(tokenHover.contents.kind).toBe('markdown');
    expect(tokenHover.contents.value).toContain('ButtonToken');
    expect(tokenHover.contents.value).toContain('ColorRgba');

    const compHover = await client.request('textDocument/hover', {
      textDocument: { uri: docUri },
      position: { line: 8, character: 8 }
    });
    expect(compHover.contents.value).toContain('WowUI.Demo.Shared.WowButton');

    // 7. Go-to-Definition: <WowButton>, Variant prop, LESS @primary, LESS .pill-box, and <script> OnAction
    const defComp = await client.request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 8, character: 8 }
    });
    expect(defComp.uri.toLowerCase()).toBe(expectedBtnUri.toLowerCase());

    const defProp = await client.request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 8, character: 18 }
    });
    expect(defProp.uri.toLowerCase()).toBe(expectedBtnUri.toLowerCase());
    expect(defProp.range.start.line).toBe(4);

    const defLessVar = await client.request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 22, character: 18 }
    });
    expect(defLessVar.uri).toBe(docUri);
    expect(defLessVar.range.start.line).toBe(12);

    const defLessMixin = await client.request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 17, character: 5 }
    });
    expect(defLessMixin.uri).toBe(docUri);
    expect(defLessMixin.range.start.line).toBe(13);

    const defMethod = await client.request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 8, character: 44 }
    });
    expect(defMethod.uri).toBe(docUri);
    expect(defMethod.range.start.line).toBe(3);

    // 8. DocumentSymbol hierarchical outline
    const symbols = await client.request('textDocument/documentSymbol', {
      textDocument: { uri: docUri }
    });
    const topNames = symbols.map((s) => s.name);
    expect(topNames).toContain('WowUI.Demo.Shared');
    expect(topNames).toContain('Heading');
    expect(topNames).toContain('<script>');
    expect(topNames).toContain('<template>');
    expect(topNames).toContain('<style>');

    // 9. Virtual C# Projection (wowui/projectedDocument)
    const projection = await client.request('wowui/projectedDocument', {
      textDocument: { uri: docUri }
    });
    expect(projection.projectedUri).toBe(`${docUri}.g.cs`);
    expect(projection.version).toBe(3);
    expect(projection.code).toContain('public partial class BunE2eTestCard : WowComponent');
    expect(projection.mappings.length).toBeGreaterThan(0);

    // 10. Shutdown & Exit cleanly with code 0
    const { shutdownResult, exitCode } = await client.shutdownAndExit();
    expect(shutdownResult).toBeNull();
    expect(exitCode).toBe(0);
  });

  test('extension.js activates against real Native AOT wowui-lsp.exe and bridges all VS Code providers', async () => {
    const binaryPath = findAotLspBinary();
    const handlers = {};
    const commands = {};
    const providers = {};
    const diagnosticsMap = new Map();
    let openedExternalUrl = null;
    let shownProjectedDoc = null;

    class MockRange {
      constructor(sl, sc, el, ec) {
        this.start = { line: sl, character: sc };
        this.end = { line: el, character: ec };
      }
    }
    class MockUri {
      constructor(str) {
        this._str = str;
        this.fsPath = str.startsWith('file://') ? new URL(str).pathname.replace(/^\/([A-Za-z]:)/, '$1') : str;
      }
      toString() { return this._str; }
      static parse(s) { return new MockUri(s); }
    }
    class MockDiagnostic {
      constructor(range, message, severity) {
        this.range = range;
        this.message = message;
        this.severity = severity;
      }
    }
    class MockCompletionItem {
      constructor(label, kind) { this.label = label; this.kind = kind; }
    }
    class MockMarkdownString {
      constructor(value) { this.value = value; }
    }
    class MockHover {
      constructor(contents, range) { this.contents = contents; this.range = range; }
    }
    class MockLocation {
      constructor(uri, range) { this.uri = uri; this.range = range; }
    }
    class MockDocumentSymbol {
      constructor(name, detail, kind, range, selectionRange) {
        this.name = name;
        this.detail = detail;
        this.kind = kind;
        this.range = range;
        this.selectionRange = selectionRange;
        this.children = [];
      }
    }

    const docUriStr = pathToFileURL(path.join(SAMPLES_SHARED_DIR, 'ExtHostProbe.wowui')).href;
    const mockDoc = {
      uri: MockUri.parse(docUriStr),
      languageId: 'wowui',
      version: 1,
      _text: '@namespace WowUI.Demo.Shared\n<template>\n  <WowButton Variant="primary" />\n</template>\n<style scoped>\n.p { color: {token.ColorPrimary}; }\n</style>',
      getText() { return this._text; }
    };

    let diagResolve = null;
    const nextDiag = () => new Promise((resolve) => { diagResolve = resolve; });

    const mockVscode = {
      Range: MockRange,
      Uri: MockUri,
      Diagnostic: MockDiagnostic,
      DiagnosticSeverity: { Error: 0, Warning: 1, Information: 2 },
      CompletionItem: MockCompletionItem,
      CompletionItemKind: { Property: 9 },
      SymbolKind: { Module: 1 },
      MarkdownString: MockMarkdownString,
      Hover: MockHover,
      Location: MockLocation,
      DocumentSymbol: MockDocumentSymbol,
      workspace: {
        workspaceFolders: [{ uri: MockUri.parse(pathToFileURL(SAMPLES_SHARED_DIR).href), name: 'Demo' }],
        textDocuments: [mockDoc],
        getConfiguration: () => ({
          get: (key) => (key === 'lsp.serverPath' ? binaryPath : 'http://127.0.0.1:9229/')
        }),
        onDidOpenTextDocument: (fn) => { handlers.open = fn; return { dispose() {} }; },
        onDidChangeTextDocument: (fn) => { handlers.change = fn; return { dispose() {} }; },
        onDidSaveTextDocument: (fn) => { handlers.save = fn; return { dispose() {} }; },
        onDidCloseTextDocument: (fn) => { handlers.close = fn; return { dispose() {} }; },
        openTextDocument: async (opts) => opts
      },
      languages: {
        createDiagnosticCollection: () => ({
          set: (uri, items) => {
            diagnosticsMap.set(uri.toString(), items);
            if (diagResolve) {
              const r = diagResolve;
              diagResolve = null;
              r(items);
            }
          },
          delete: (uri) => diagnosticsMap.delete(uri.toString()),
          dispose() {}
        }),
        registerCompletionItemProvider: (_lang, p) => { providers.completion = p; return { dispose() {} }; },
        registerHoverProvider: (_lang, p) => { providers.hover = p; return { dispose() {} }; },
        registerDefinitionProvider: (_lang, p) => { providers.definition = p; return { dispose() {} }; },
        registerDocumentSymbolProvider: (_lang, p) => { providers.documentSymbol = p; return { dispose() {} }; }
      },
      commands: {
        registerCommand: (id, fn) => { commands[id] = fn; return { dispose() {} }; }
      },
      env: {
        openExternal: (uri) => { openedExternalUrl = uri.toString(); }
      },
      window: {
        activeTextEditor: { document: mockDoc },
        showTextDocument: async (doc) => { shownProjectedDoc = doc; }
      }
    };

    const context = { extensionPath: EXT_DIR, subscriptions: [] };
    const firstDiagPromise = nextDiag();
    try {
      const initResult = await extensionMod.activate(context, mockVscode);
      expect(initResult.capabilities.textDocumentSync).toBe(2);

      // Initial open diagnostics delivered
      const initialDiags = await firstDiagPromise;
      expect(initialDiags.length).toBe(0);

      // Incremental ranged edit via extension.js onDidChangeTextDocument
      const warnDiagPromise = nextDiag();
      mockDoc.version = 2;
      handlers.change({
        document: mockDoc,
        contentChanges: [{ range: new MockRange(5, 5, 5, 32), text: 'cursor: pointer' }]
      });
      const warnDiags = await warnDiagPromise;
      expect(warnDiags.length).toBe(1);
      expect(warnDiags[0].code).toBe('WOW011');

      // Completion, Hover, Definition, DocumentSymbol through extension.js providers
      const compItems = await providers.completion.provideCompletionItems(mockDoc, { line: 2, character: 15 });
      expect(compItems.some((c) => c.label === 'Variant')).toBe(true);

      const hoverRes = await providers.hover.provideHover(mockDoc, { line: 2, character: 6 });
      expect(hoverRes.contents.value).toContain('WowButton');

      const defRes = await providers.definition.provideDefinition(mockDoc, { line: 2, character: 6 });
      expect(defRes.length).toBe(1);
      expect(defRes[0].uri.toString().toLowerCase()).toContain('wowbutton.wowui');

      const symRes = await providers.documentSymbol.provideDocumentSymbols(mockDoc);
      expect(symRes.some((s) => s.name === '<template>')).toBe(true);

      // Commands: wowui.openDevTools and wowui.showProjectedCSharp
      commands['wowui.openDevTools']();
      expect(openedExternalUrl).toBe('http://127.0.0.1:9229/');

      await commands['wowui.showProjectedCSharp']();
      expect(shownProjectedDoc?.language).toBe('csharp');
      expect(shownProjectedDoc?.content).toContain('public partial class ExtHostProbe : WowComponent');
    } finally {
      await extensionMod.deactivate();
    }
  });

  test('extension.js settles pending requests cleanly when configured LSP binary does not exist', async () => {
    const missingBinary = path.join(os.tmpdir(), `nonexistent-wowui-lsp-${Date.now()}.exe`);
    const providers = {};

    class MockUri {
      constructor(str) { this._str = str; this.fsPath = str; }
      toString() { return this._str; }
      static parse(s) { return new MockUri(s); }
    }
    class MockRange {
      constructor(sl, sc, el, ec) {
        this.start = { line: sl, character: sc };
        this.end = { line: el, character: ec };
      }
    }

    const mockVscode = {
      Range: MockRange,
      Uri: MockUri,
      DiagnosticSeverity: { Error: 0, Warning: 1, Information: 2 },
      CompletionItemKind: { Property: 9 },
      SymbolKind: { Module: 1 },
      workspace: {
        workspaceFolders: [{ uri: MockUri.parse(pathToFileURL(SAMPLES_SHARED_DIR).href), name: 'Demo' }],
        textDocuments: [],
        getConfiguration: () => ({ get: (key) => (key === 'lsp.serverPath' ? missingBinary : '') }),
        onDidOpenTextDocument: () => ({ dispose() {} }),
        onDidChangeTextDocument: () => ({ dispose() {} }),
        onDidSaveTextDocument: () => ({ dispose() {} }),
        onDidCloseTextDocument: () => ({ dispose() {} })
      },
      languages: {
        createDiagnosticCollection: () => ({ set() {}, delete() {}, dispose() {} }),
        registerCompletionItemProvider: (_lang, p) => { providers.completion = p; return { dispose() {} }; },
        registerHoverProvider: (_lang, p) => { providers.hover = p; return { dispose() {} }; },
        registerDefinitionProvider: () => ({ dispose() {} }),
        registerDocumentSymbolProvider: () => ({ dispose() {} })
      },
      commands: { registerCommand: () => ({ dispose() {} }) },
      env: { openExternal() {} },
      window: {}
    };

    try {
      const initResult = await extensionMod.activate({ extensionPath: EXT_DIR, subscriptions: [] }, mockVscode);
      expect(initResult).toBeNull();

      const fakeDoc = { uri: MockUri.parse('file:///Missing.wowui'), languageId: 'wowui' };
      const completions = await providers.completion.provideCompletionItems(fakeDoc, { line: 0, character: 0 });
      expect(completions).toEqual([]);
      const hover = await providers.hover.provideHover(fakeDoc, { line: 0, character: 0 });
      expect(hover).toBeNull();
    } finally {
      await extensionMod.deactivate();
    }
  });
});
