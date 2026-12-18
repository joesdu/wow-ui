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

function sameFileUri(a, b) {
  if (!a || !b) return false;
  return decodeURIComponent(String(a)).toLowerCase() === decodeURIComponent(String(b)).toLowerCase();
}

function findPosition(text, needle, charOffset = 0) {
  const idx = text.indexOf(needle);
  if (idx < 0) throw new Error(`Needle not found in test fixture: ${needle}`);
  const prefix = text.slice(0, idx + charOffset);
  const lines = prefix.split('\n');
  return {
    line: lines.length - 1,
    character: lines[lines.length - 1].length
  };
}

function writeFixtureFiles(rootDir, files) {
  for (const [relPath, content] of Object.entries(files)) {
    const fullPath = path.join(rootDir, relPath);
    fs.mkdirSync(path.dirname(fullPath), { recursive: true });
    fs.writeFileSync(fullPath, content, 'utf8');
  }
}

function removeDirSafe(dir) {
  if (!dir || !fs.existsSync(dir)) return;
  fs.rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 50 });
}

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
        let matched = false;
        for (let i = 0; i < this.notificationWaiters.length; i++) {
          const waiter = this.notificationWaiters[i];
          if (waiter.predicate(msg)) {
            this.notificationWaiters.splice(i, 1);
            waiter.resolve(msg);
            matched = true;
            break;
          }
        }
        if (!matched) {
          this.notifications.push(msg);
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
      'component-block',
      'component-header-parens',
      'component-body',
      'component-return-view',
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
    expect(pkg.activationEvents).toContain('onLanguage:wowui');
    expect(pkg.activationEvents).toContain('workspaceContains:**/*.wowui');
    expect(fs.existsSync(path.join(EXT_DIR, pkg.main))).toBe(true);

    const lang = pkg.contributes.languages.find((l) => l.id === 'wowui');
    expect(lang).toBeDefined();
    expect(lang.extensions).toContain('.wowui');
    expect(fs.existsSync(path.join(EXT_DIR, lang.configuration))).toBe(true);

    const grammar = pkg.contributes.grammars.find((g) => g.scopeName === 'source.wowui');
    expect(grammar).toBeDefined();
    expect(fs.existsSync(path.join(EXT_DIR, grammar.path))).toBe(true);

    const snippetEntry = pkg.contributes.snippets?.find((s) => s.language === 'wowui');
    expect(snippetEntry).toBeDefined();
    const snippetFilePath = path.join(EXT_DIR, snippetEntry.path);
    expect(fs.existsSync(snippetFilePath)).toBe(true);
    const parsedSnippets = JSON.parse(fs.readFileSync(snippetFilePath, 'utf8'));
    const snippetPrefixes = Object.values(parsedSnippets).map((s) => s.prefix);
    for (const prefix of [
      'wow-component',
      'wow-component-style',
      'wow-import-comp',
      'wow-import-style',
      'wow-for',
      'wow-slot',
      'wow-state'
    ]) {
      expect(snippetPrefixes).toContain(prefix);
    }

    const nestingPattern = pkg.contributes.configurationDefaults?.['explorer.fileNesting.patterns']?.['*.wowui'];
    expect(nestingPattern).toContain('${capture}.wowui.cs');
    expect(nestingPattern).toContain('${capture}.less');
    expect(nestingPattern).toContain('${capture}.css');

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
      expect(archiveFiles.has('extension/language-configuration.json')).toBe(true);
      expect(archiveFiles.has('extension/syntaxes/wowui.tmLanguage.json')).toBe(true);
      expect(archiveFiles.has('extension/snippets/wowui.code-snippets')).toBe(true);

      const contentTypesXml = archiveFiles.get('[Content_Types].xml').toString('utf8');
      expect(contentTypesXml).toContain('Extension="json"');
      expect(contentTypesXml).toContain('Extension="code-snippets"');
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

  test('package-vsix.js auto-increments strict 3-part SemVer without modifying source package.json and supports release overrides', () => {
    const sourcePkgPath = path.join(EXT_DIR, 'package.json');
    const sourcePkgBefore = fs.readFileSync(sourcePkgPath);
    const basePkg = JSON.parse(sourcePkgBefore.toString('utf8'));
    const [baseMajor, baseMinor, basePatch] = basePkg.version.split('.').map(Number);

    const tmp1 = path.join(os.tmpdir(), `wowui-vscode-ver1-${Date.now()}.vsix`);
    const tmp2 = path.join(os.tmpdir(), `wowui-vscode-ver2-${Date.now()}.vsix`);
    const tmpFixed = path.join(os.tmpdir(), `wowui-vscode-fixed-${Date.now()}.vsix`);
    const tmpOverride = path.join(os.tmpdir(), `wowui-vscode-override-${Date.now()}.vsix`);
    const strictThreePart = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/;

    try {
      const r1 = packageVsix({ outputPath: tmp1 });
      const r2 = packageVsix({ outputPath: tmp2 });

      expect(strictThreePart.test(r1.version)).toBe(true);
      expect(strictThreePart.test(r2.version)).toBe(true);

      const [m1, n1, p1] = r1.version.split('.').map(Number);
      const [m2, n2, p2] = r2.version.split('.').map(Number);
      expect(m1).toBe(baseMajor);
      expect(n1).toBe(baseMinor);
      expect(m2).toBe(baseMajor);
      expect(n2).toBe(baseMinor);
      expect(p1).toBeGreaterThan(basePatch);
      expect(p2).toBeGreaterThan(p1);

      // Verify both extension/package.json and extension.vsixmanifest inside the VSIX carry the auto version
      const files1 = readZipArchive(fs.readFileSync(tmp1));
      const archivedPkg1 = JSON.parse(files1.get('extension/package.json').toString('utf8'));
      const manifest1 = files1.get('extension.vsixmanifest').toString('utf8');
      expect(archivedPkg1.version).toBe(r1.version);
      expect(manifest1).toContain(`Version="${r1.version}"`);

      // CLI --no-auto-version keeps exact base version from source package.json
      const fixedProc = Bun.spawnSync([
        'bun', 'run', path.join(EXT_DIR, 'scripts', 'package-vsix.js'),
        '--no-auto-version', '--out', tmpFixed
      ]);
      expect(fixedProc.exitCode).toBe(0);
      const fixedFiles = readZipArchive(fs.readFileSync(tmpFixed));
      const fixedPkg = JSON.parse(fixedFiles.get('extension/package.json').toString('utf8'));
      expect(fixedPkg.version).toBe(basePkg.version);
      expect(fixedFiles.get('extension.vsixmanifest').toString('utf8')).toContain(`Version="${basePkg.version}"`);

      // CLI --version overrides cleanly with strict 3-part SemVer
      const overrideProc = Bun.spawnSync([
        'bun', 'run', path.join(EXT_DIR, 'scripts', 'package-vsix.js'),
        '--version', '0.3.9', '--out', tmpOverride
      ]);
      expect(overrideProc.exitCode).toBe(0);
      const overrideFiles = readZipArchive(fs.readFileSync(tmpOverride));
      const overridePkg = JSON.parse(overrideFiles.get('extension/package.json').toString('utf8'));
      expect(overridePkg.version).toBe('0.3.9');
      expect(overrideFiles.get('extension.vsixmanifest').toString('utf8')).toContain('Version="0.3.9"');

      // Invalid 4-part or prerelease versions are rejected
      expect(() => packageVsix({ outputPath: tmpOverride, version: '0.3.1.123' })).toThrow(/3-part numeric SemVer/i);
      expect(() => packageVsix({ outputPath: tmpOverride, version: '0.3.1-dev.1' })).toThrow(/3-part numeric SemVer/i);
      const badCli = Bun.spawnSync([
        'bun', 'run', path.join(EXT_DIR, 'scripts', 'package-vsix.js'),
        '--version', '0.3.1.123', '--out', tmpOverride
      ]);
      expect(badCli.exitCode).not.toBe(0);

      // Tracked source package.json remains byte-identical
      expect(fs.readFileSync(sourcePkgPath).equals(sourcePkgBefore)).toBe(true);
    } finally {
      for (const f of [tmp1, tmp2, tmpFixed, tmpOverride]) {
        if (fs.existsSync(f)) fs.unlinkSync(f);
      }
    }
  });
  test('extension.js isSyncedDocument filters workspace files and ignores virtual/non-workspace schemes', () => {
    const mkUri = (str, scheme) => ({
      scheme,
      fsPath: str.startsWith('file://') ? new URL(str).pathname.replace(/^\/([A-Za-z]:)/, '$1') : str,
      toString() { return str; }
    });

    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/Card.wowui', 'file'), languageId: 'wowui' })).toBe(true);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/SaveButton.cs', 'file'), languageId: 'csharp' })).toBe(true);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/fields.css', 'file'), languageId: 'css' })).toBe(true);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/index.less', 'file'), languageId: 'less' })).toBe(true);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/assets/logo.svg', 'file'), languageId: 'xml' })).toBe(true);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/assets/icon.svg', 'file'), languageId: 'svg' })).toBe(true);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/Fallback.cs'), languageId: 'plaintext' })).toBe(true);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/assets/Fallback.svg'), languageId: 'plaintext' })).toBe(true);

    expect(extensionMod.isSyncedDocument({ uri: mkUri('git:///C:/repo/SaveButton.cs?ref=HEAD', 'git'), languageId: 'csharp' })).toBe(false);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('git:///C:/repo/assets/logo.svg?ref=HEAD', 'git'), languageId: 'xml' })).toBe(false);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('untitled:Untitled-1', 'untitled'), languageId: 'csharp' })).toBe(false);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('untitled:Untitled-2.svg', 'untitled'), languageId: 'xml' })).toBe(false);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('wowui-generated:///C:/repo/Card.wowui.g.cs', 'wowui-generated'), languageId: 'csharp' })).toBe(false);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('output:wowui', 'output'), languageId: 'log' })).toBe(false);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/README.md', 'file'), languageId: 'markdown' })).toBe(false);
    expect(extensionMod.isSyncedDocument({ uri: mkUri('file:///C:/repo/App.xml', 'file'), languageId: 'xml' })).toBe(false);

    expect(extensionMod.WATCHED_FILES_GLOB).toBe('**/*.{wowui,cs,css,less,svg}');
    expect(extensionMod.isWatchedUri(mkUri('file:///C:/repo/assets/logo.svg', 'file'))).toBe(true);
    expect(extensionMod.isWatchedUri(mkUri('git:///C:/repo/assets/logo.svg?ref=HEAD', 'git'))).toBe(false);
    expect(extensionMod.isWatchedUri(mkUri('file:///C:/repo/App.xml', 'file'))).toBe(false);

    expect(extensionMod.toVirtualProjectedUriString('file:///C:/repo/Card.wowui.g.cs'))
      .toBe('wowui-generated:///C:/repo/Card.wowui.g.cs');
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
    expect(initRes.capabilities.referencesProvider).toBe(true);
    expect(initRes.capabilities.documentSymbolProvider).toBe(true);
    expect(initRes.capabilities.semanticTokensProvider?.full).toBe(true);
    expect(initRes.capabilities.semanticTokensProvider?.legend?.tokenTypes).toContain('keyword');
    expect(initRes.capabilities.semanticTokensProvider?.legend?.tokenTypes).toContain('property');
    expect(initRes.serverInfo.name).toBe('wowui-lsp');
    expect(initRes.serverInfo.version).toBe('0.3.0');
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
    expect(defProp.range.start.line).toBe(5);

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

  test('supports C+D @component, path @import, external .css/.less styles, .wowui.cs code-behind, state:disabled, and semantic tokens', async () => {
    const binaryPath = findAotLspBinary();
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-cd-e2e-'));

    const fieldsCssText = [
      '.note {',
      '    height: 40px;',
      '    border-radius: 6px;',
      '}'
    ].join('\n');

    const indexLessText = [
      '@pad: {token.PaddingSM};',
      '.note {',
      '    padding: @pad;',
      '    color: {token.ColorText};',
      '    background: {token.ColorBgContainer};',
      '}'
    ].join('\n');

    const pageShellText = [
      '@namespace Market.Pages.Owner.Components;',
      '',
      '@component PageShell(string Title) {',
      '    return (',
      '        <div class="page">',
      '            <div class="toolbar">',
      '                <text>{Title}</text>',
      '                <slot name="extra" />',
      '            </div>',
      '            <slot />',
      '        </div>',
      '    );',
      '}'
    ].join('\n');

    const codeBehindText = [
      'using System.Threading.Tasks;',
      'using WowUI.Reactive;',
      '',
      'namespace Market.Pages.Owner;',
      '',
      'public partial class OwnerPage',
      '{',
      '    private readonly Signal<string> Txt = new("");',
      '    private readonly Signal<bool> Saving = new(false);',
      '',
      '    private Task SaveTxtAsync()',
      '    {',
      '        return Task.CompletedTask;',
      '    }',
      '}'
    ].join('\n');

    const ownerPageText = [
      '@namespace Market.Pages.Owner;',
      '@import "./components/PageShell.wowui";',
      '@import "../../styles/fields.css";',
      '@import "./index.less";',
      '',
      '@component OwnerPage(string Heading) {',
      '    return (',
      '        <PageShell Title={Heading}>',
      '            <button slot="extra" onClick={SaveTxtAsync} state:disabled={Saving.Value}>',
      '                {Heading}',
      '            </button>',
      '            <input class="note" bind:value={Txt.Value} />',
      '        </PageShell>',
      '    );',
      '}',
      '',
      '<style scoped lang="css" token="AliasToken">',
      '.note { border-radius: {token.BorderRadiusLG}; }',
      '</style>'
    ].join('\n');

    writeFixtureFiles(tmpDir, {
      'styles/fields.css': fieldsCssText,
      'pages/owner/index.less': indexLessText,
      'pages/owner/components/PageShell.wowui': pageShellText,
      'pages/owner/index.wowui.cs': codeBehindText,
      'pages/owner/index.wowui': ownerPageText
    });

    const ownerUri = pathToFileURL(path.join(tmpDir, 'pages', 'owner', 'index.wowui')).href;
    const codeBehindUri = pathToFileURL(path.join(tmpDir, 'pages', 'owner', 'index.wowui.cs')).href;
    const pageShellUri = pathToFileURL(path.join(tmpDir, 'pages', 'owner', 'components', 'PageShell.wowui')).href;
    const fieldsCssUri = pathToFileURL(path.join(tmpDir, 'styles', 'fields.css')).href;
    const indexLessUri = pathToFileURL(path.join(tmpDir, 'pages', 'owner', 'index.less')).href;

    const client = new LiveLspClient(binaryPath);
    try {
      const initRes = await client.request('initialize', {
        processId: process.pid,
        rootUri: pathToFileURL(tmpDir).href,
        capabilities: {}
      });
      expect(initRes.capabilities.referencesProvider).toBe(true);
      expect(initRes.capabilities.semanticTokensProvider?.full).toBe(true);
      client.notify('initialized', {});

      // Open C+D component and verify clean diagnostics
      const diagPromise = client.waitForNotification(
        (m) => m.method === 'textDocument/publishDiagnostics' && sameFileUri(m.params.uri, ownerUri)
      );
      client.notify('textDocument/didOpen', {
        textDocument: { uri: ownerUri, languageId: 'wowui', version: 1, text: ownerPageText }
      });
      const openDiag = await diagPromise;
      const errors = (openDiag.params.diagnostics || []).filter((d) => d.severity === 1);
      expect(errors).toEqual([]);

      // Go-to-Definition on path-imported <PageShell> and Title param -> PageShell.wowui
      const defShell = await client.request('textDocument/definition', {
        textDocument: { uri: ownerUri },
        position: findPosition(ownerPageText, '<PageShell', 3)
      });
      expect(sameFileUri(defShell?.uri, pageShellUri)).toBe(true);

      const defTitleParam = await client.request('textDocument/definition', {
        textDocument: { uri: ownerUri },
        position: findPosition(ownerPageText, 'Title={Heading}', 2)
      });
      expect(sameFileUri(defTitleParam?.uri, pageShellUri)).toBe(true);

      // Go-to-Definition on .wowui.cs code-behind method and state:disabled signal member
      const defSave = await client.request('textDocument/definition', {
        textDocument: { uri: ownerUri },
        position: findPosition(ownerPageText, 'onClick={SaveTxtAsync}', 11)
      });
      expect(sameFileUri(defSave?.uri, codeBehindUri)).toBe(true);

      const defSaving = await client.request('textDocument/definition', {
        textDocument: { uri: ownerUri },
        position: findPosition(ownerPageText, 'state:disabled={Saving.Value}', 18)
      });
      expect(sameFileUri(defSaving?.uri, codeBehindUri)).toBe(true);

      // Hover & Completion on path-imported C+D component
      const shellHover = await client.request('textDocument/hover', {
        textDocument: { uri: ownerUri },
        position: findPosition(ownerPageText, '<PageShell', 3)
      });
      expect(shellHover?.contents?.value).toContain('PageShell');

      const shellProps = await client.request('textDocument/completion', {
        textDocument: { uri: ownerUri },
        position: findPosition(ownerPageText, '<PageShell ', '<PageShell '.length)
      });
      expect(shellProps.map((i) => i.label)).toContain('Title');

      // External imported .less token completion
      client.notify('textDocument/didOpen', {
        textDocument: { uri: indexLessUri, languageId: 'less', version: 1, text: indexLessText }
      });
      const lessTokenItems = await client.request('textDocument/completion', {
        textDocument: { uri: indexLessUri },
        position: findPosition(indexLessText, '{token.PaddingSM}', '{token.'.length)
      });
      expect(lessTokenItems.some((i) => i.label.includes('PaddingSM'))).toBe(true);

      // External imported .css unsaved edit triggers WOW011 diagnostic
      client.notify('textDocument/didOpen', {
        textDocument: { uri: fieldsCssUri, languageId: 'css', version: 1, text: fieldsCssText }
      });
      const cssWarnPromise = client.waitForNotification(
        (m) => m.method === 'textDocument/publishDiagnostics' &&
          (sameFileUri(m.params.uri, fieldsCssUri) || sameFileUri(m.params.uri, ownerUri)) &&
          (m.params.diagnostics || []).some((d) => d.code === 'WOW011')
      );
      client.notify('textDocument/didChange', {
        textDocument: { uri: fieldsCssUri, version: 2 },
        contentChanges: [{ text: '.note {\n    cursor: pointer;\n    height: 40px;\n}' }]
      });
      const cssWarn = await cssWarnPromise;
      expect(cssWarn.params.diagnostics.some((d) => d.code === 'WOW011')).toBe(true);

      // Semantic tokens on C+D syntax
      const semTokens = await client.request('textDocument/semanticTokens/full', {
        textDocument: { uri: ownerUri }
      });
      expect(Array.isArray(semTokens?.data)).toBe(true);
      expect(semTokens.data.length).toBeGreaterThan(0);
      expect(semTokens.data.length % 5).toBe(0);

      // Virtual C# projection for C+D component
      const proj = await client.request('wowui/projectedDocument', {
        textDocument: { uri: ownerUri }
      });
      expect(proj.isFallback).toBe(false);
      expect(proj.headerIncomplete).toBe(false);
      expect(proj.componentFullName).toBe('Market.Pages.Owner.OwnerPage');
      expect(proj.code).toContain('public partial class OwnerPage');

      const { exitCode } = await client.shutdownAndExit();
      expect(exitCode).toBe(0);
    } finally {
      removeDirSafe(tmpDir);
    }
  });

  test('supports live unsaved bidirectional C# <-> .wowui interop (Proposal §6.1), fallback projection, and cross-language references', async () => {
    const binaryPath = findAotLspBinary();
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-interop-e2e-'));

    const saveButtonV1 = [
      'using System;',
      'using System.Threading.Tasks;',
      'using WowUI.Controls;',
      'using WowUI.Core;',
      'using WowUI.Reactive;',
      '',
      'namespace Market.Controls;',
      '',
      'public sealed class SaveButton : DeclarativeComponent',
      '{',
      '    private readonly Signal<bool> _busy = new(false);',
      '',
      '    public bool Busy',
      '    {',
      '        get => _busy.Value;',
      '        set => _busy.Value = value;',
      '    }',
      '',
      '    public Func<Task>? OnSave { get; set; }',
      '',
      '    protected override UiNode Render() => Ui.Button(Ui.Slot());',
      '}'
    ].join('\n');

    const saveButtonV2 = saveButtonV1.replace('public bool Busy', 'public bool IsBusy');

    const editorCardV1 = [
      '@namespace Market.Pages.Owner;',
      '@using System;',
      '@using System.Threading.Tasks;',
      '@using Market.Controls;',
      '@using WowUI.Reactive;',
      '',
      '@component EditorCard(',
      '    IReadOnlySignal<bool> Saving,',
      '    Func<Task> OnSave',
      ') {',
      '    return (',
      '        <div class="page">',
      '            <div class="toolbar">',
      '                <slot name="title" />',
      '                <SaveButton Busy={Saving.Value} OnSave={OnSave}>',
      '                    <text>Save</text>',
      '                </SaveButton>',
      '            </div>',
      '            <div class="card"><slot /></div>',
      '        </div>',
      '    );',
      '}'
    ].join('\n');

    const editorCardV2 = editorCardV1.replace('Busy={Saving.Value}', 'IsBusy={Saving.Value}');
    const editorCardBroken = editorCardV2.replace('OnSave={OnSave}', 'OnSave={');

    const ownerPageCs = [
      'using System;',
      'using System.Threading.Tasks;',
      'using WowUI.Controls;',
      'using WowUI.Core;',
      'using WowUI.Reactive;',
      '',
      'namespace Market.Pages.Owner;',
      '',
      'public sealed class OwnerPage : DeclarativeComponent',
      '{',
      '    private readonly Signal<bool> Saving = new(false);',
      '',
      '    protected override UiNode Render() =>',
      '        Ui.Component(() => new EditorCard',
      '        {',
      '            Saving = Saving,',
      '            OnSave = SaveTxtAsync',
      '        });',
      '',
      '    private Task SaveTxtAsync() => Task.CompletedTask;',
      '}'
    ].join('\n');

    writeFixtureFiles(tmpDir, {
      'Controls/SaveButton.cs': saveButtonV1,
      'Pages/Owner/EditorCard.wowui': editorCardV1,
      'Pages/Owner/OwnerPage.cs': ownerPageCs
    });

    const saveButtonUri = pathToFileURL(path.join(tmpDir, 'Controls', 'SaveButton.cs')).href;
    const editorCardUri = pathToFileURL(path.join(tmpDir, 'Pages', 'Owner', 'EditorCard.wowui')).href;
    const ownerPageUri = pathToFileURL(path.join(tmpDir, 'Pages', 'Owner', 'OwnerPage.cs')).href;

    const client = new LiveLspClient(binaryPath);
    try {
      const initRes = await client.request('initialize', {
        processId: process.pid,
        rootUri: pathToFileURL(tmpDir).href,
        capabilities: {}
      });
      expect(initRes.capabilities.referencesProvider).toBe(true);
      client.notify('initialized', {});

      // Open all 3 files (C# child, .wowui host, C# consumer)
      client.notify('textDocument/didOpen', {
        textDocument: { uri: saveButtonUri, languageId: 'csharp', version: 1, text: saveButtonV1 }
      });
      const initialCardDiag = client.waitForNotification(
        (m) => m.method === 'textDocument/publishDiagnostics' && sameFileUri(m.params.uri, editorCardUri)
      );
      client.notify('textDocument/didOpen', {
        textDocument: { uri: editorCardUri, languageId: 'wowui', version: 1, text: editorCardV1 }
      });
      const v1Diags = await initialCardDiag;
      expect((v1Diags.params.diagnostics || []).some((d) => d.code === 'WOW029')).toBe(false);

      client.notify('textDocument/didOpen', {
        textDocument: { uri: ownerPageUri, languageId: 'csharp', version: 1, text: ownerPageCs }
      });

      // 1. Unsaved rename Busy -> IsBusy in SaveButton.cs -> EditorCard.wowui immediately gets WOW029
      const wow029Promise = client.waitForNotification(
        (m) => m.method === 'textDocument/publishDiagnostics' &&
          sameFileUri(m.params.uri, editorCardUri) &&
          (m.params.diagnostics || []).some((d) => d.code === 'WOW029')
      );
      client.notify('textDocument/didChange', {
        textDocument: { uri: saveButtonUri, version: 2 },
        contentChanges: [{ text: saveButtonV2 }]
      });
      const wow029Diag = await wow029Promise;
      expect(wow029Diag.params.diagnostics.some((d) => d.code === 'WOW029')).toBe(true);

      // Completion on <SaveButton ...> offers unsaved IsBusy
      const saveBtnCompletions = await client.request('textDocument/completion', {
        textDocument: { uri: editorCardUri },
        position: findPosition(editorCardV1, '<SaveButton ', '<SaveButton '.length)
      });
      expect(saveBtnCompletions.map((i) => i.label)).toContain('IsBusy');

      // Update EditorCard.wowui unsaved to IsBusy={Saving.Value} -> WOW029 clears
      const clearedPromise = client.waitForNotification(
        (m) => m.method === 'textDocument/publishDiagnostics' &&
          sameFileUri(m.params.uri, editorCardUri) &&
          (m.params.diagnostics || []).every((d) => d.code !== 'WOW029')
      );
      client.notify('textDocument/didChange', {
        textDocument: { uri: editorCardUri, version: 2 },
        contentChanges: [{ text: editorCardV2 }]
      });
      await clearedPromise;

      // F12 from EditorCard.wowui IsBusy -> jumps to SaveButton.cs
      const defIsBusy = await client.request('textDocument/definition', {
        textDocument: { uri: editorCardUri },
        position: findPosition(editorCardV2, 'IsBusy={Saving.Value}', 2)
      });
      expect(sameFileUri(defIsBusy?.uri, saveButtonUri)).toBe(true);

      // 2. Reverse F12, Completion, and Hover from OwnerPage.cs -> EditorCard.wowui
      const defEditorCard = await client.request('textDocument/definition', {
        textDocument: { uri: ownerPageUri },
        position: findPosition(ownerPageCs, 'new EditorCard', 6)
      });
      expect(sameFileUri(defEditorCard?.uri, editorCardUri)).toBe(true);

      const defOnSave = await client.request('textDocument/definition', {
        textDocument: { uri: ownerPageUri },
        position: findPosition(ownerPageCs, 'OnSave = SaveTxtAsync', 2)
      });
      expect(sameFileUri(defOnSave?.uri, editorCardUri)).toBe(true);

      const csInitCompletions = await client.request('textDocument/completion', {
        textDocument: { uri: ownerPageUri },
        position: findPosition(ownerPageCs, 'Saving = Saving,', 0)
      });
      const csInitLabels = csInitCompletions.map((i) => i.label);
      expect(csInitLabels).toContain('Saving');
      expect(csInitLabels).toContain('OnSave');

      const csHover = await client.request('textDocument/hover', {
        textDocument: { uri: ownerPageUri },
        position: findPosition(ownerPageCs, 'new EditorCard', 6)
      });
      expect(csHover?.contents?.value).toContain('EditorCard');

      // 3. Cross-language textDocument/references spans .wowui and .cs
      const editorRefs = await client.request('textDocument/references', {
        textDocument: { uri: editorCardUri },
        position: findPosition(editorCardV2, '@component EditorCard(', '@component '.length + 2),
        context: { includeDeclaration: true }
      });
      expect(Array.isArray(editorRefs)).toBe(true);
      expect(editorRefs.some((loc) => sameFileUri(loc.uri, editorCardUri))).toBe(true);
      expect(editorRefs.some((loc) => sameFileUri(loc.uri, ownerPageUri))).toBe(true);

      // 4. Break OnSave={ in EditorCard.wowui -> fallback projection preserves EditorCard & OnSave
      const brokenDiagPromise = client.waitForNotification(
        (m) => m.method === 'textDocument/publishDiagnostics' &&
          sameFileUri(m.params.uri, editorCardUri) &&
          (m.params.diagnostics || []).length > 0
      );
      client.notify('textDocument/didChange', {
        textDocument: { uri: editorCardUri, version: 3 },
        contentChanges: [{ text: editorCardBroken }]
      });
      await brokenDiagPromise;

      const fallbackProj = await client.request('wowui/projectedDocument', {
        textDocument: { uri: editorCardUri }
      });
      expect(fallbackProj.isFallback).toBe(true);
      expect(fallbackProj.headerIncomplete).toBe(false);
      expect(fallbackProj.componentFullName).toBe('Market.Pages.Owner.EditorCard');
      expect(fallbackProj.code).toContain('EditorCard');
      expect(fallbackProj.code).toContain('OnSave');

      const { exitCode } = await client.shutdownAndExit();
      expect(exitCode).toBe(0);
    } finally {
      removeDirSafe(tmpDir);
    }
  });

  test('delivers wowui/projectedDocumentChanged notifications, wowui/mapPosition round-trip, and workspace/didChangeWatchedFiles', async () => {
    const binaryPath = findAotLspBinary();
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-proj-watch-e2e-'));

    const liveCardV1 = [
      '@namespace Live.Projection;',
      '',
      '@component LiveCard(string Title) {',
      '    return (',
      '        <div class="live">',
      '            <text>{Title}</text>',
      '        </div>',
      '    );',
      '}'
    ].join('\n');

    writeFixtureFiles(tmpDir, {
      'LiveCard.wowui': liveCardV1
    });

    const liveCardUri = pathToFileURL(path.join(tmpDir, 'LiveCard.wowui')).href;
    const dynamicBadgePath = path.join(tmpDir, 'DynamicBadge.wowui');
    const dynamicBadgeUri = pathToFileURL(dynamicBadgePath).href;

    const client = new LiveLspClient(binaryPath);
    try {
      await client.request('initialize', {
        processId: process.pid,
        rootUri: pathToFileURL(tmpDir).href,
        capabilities: {}
      });
      client.notify('initialized', {});

      // 1. didOpen triggers wowui/projectedDocumentChanged push notification
      const projPushPromise = client.waitForNotification(
        (m) => m.method === 'wowui/projectedDocumentChanged' && sameFileUri(m.params?.sourceUri, liveCardUri)
      );
      client.notify('textDocument/didOpen', {
        textDocument: { uri: liveCardUri, languageId: 'wowui', version: 1, text: liveCardV1 }
      });
      const pushed = await projPushPromise;
      expect(pushed.params.isFallback).toBe(false);
      expect(pushed.params.componentFullName).toBe('Live.Projection.LiveCard');
      expect(pushed.params.code).toContain('public partial class LiveCard');

      // 2. wowui/mapPosition round-trip (toProjected -> toSource)
      const exprPos = findPosition(liveCardV1, '{Title}', 1);
      const toProj = await client.request('wowui/mapPosition', {
        uri: liveCardUri,
        position: exprPos,
        direction: 'toProjected'
      });
      expect(toProj).not.toBeNull();
      expect(toProj.uri.toLowerCase()).toEndWith('.g.cs');
      expect(typeof toProj.position?.line).toBe('number');

      const toSrc = await client.request('wowui/mapPosition', {
        uri: toProj.uri,
        position: toProj.position,
        direction: 'toSource'
      });
      expect(toSrc).not.toBeNull();
      expect(sameFileUri(toSrc.uri, liveCardUri)).toBe(true);
      expect(toSrc.position.line).toBe(exprPos.line);

      // 3. workspace/didChangeWatchedFiles picks up newly created .wowui component without restart
      const dynamicBadgeText = [
        '@namespace Live.Projection;',
        '',
        '@component DynamicBadge(string Label) {',
        '    return (<text>{Label}</text>);',
        '}'
      ].join('\n');
      fs.writeFileSync(dynamicBadgePath, dynamicBadgeText, 'utf8');
      client.notify('workspace/didChangeWatchedFiles', {
        changes: [{ uri: dynamicBadgeUri, type: 1 }]
      });

      const liveCardV2 = [
        '@namespace Live.Projection;',
        '',
        '@component LiveCard(string Title) {',
        '    return (',
        '        <div class="live">',
        '            <DynamicBadge Label={Title} />',
        '        </div>',
        '    );',
        '}'
      ].join('\n');
      const v2ProjPromise = client.waitForNotification(
        (m) => m.method === 'wowui/projectedDocumentChanged' &&
          sameFileUri(m.params?.sourceUri, liveCardUri) &&
          m.params?.version === 2
      );
      client.notify('textDocument/didChange', {
        textDocument: { uri: liveCardUri, version: 2 },
        contentChanges: [{ text: liveCardV2 }]
      });
      await v2ProjPromise;

      const defBadge = await client.request('textDocument/definition', {
        textDocument: { uri: liveCardUri },
        position: findPosition(liveCardV2, '<DynamicBadge', 3)
      });
      expect(sameFileUri(defBadge?.uri, dynamicBadgeUri)).toBe(true);

      // 4. Delete watched file + didClose emits projectedDocumentChanged with null code
      fs.unlinkSync(dynamicBadgePath);
      client.notify('workspace/didChangeWatchedFiles', {
        changes: [{ uri: dynamicBadgeUri, type: 3 }]
      });

      const closeProjPromise = client.waitForNotification(
        (m) => m.method === 'wowui/projectedDocumentChanged' &&
          sameFileUri(m.params?.sourceUri, liveCardUri) &&
          (m.params?.code === null || m.params?.code === undefined)
      );
      client.notify('textDocument/didClose', {
        textDocument: { uri: liveCardUri }
      });
      const closeProj = await closeProjPromise;
      expect(closeProj.params.code ?? null).toBeNull();

      const { exitCode } = await client.shutdownAndExit();
      expect(exitCode).toBe(0);
    } finally {
      removeDirSafe(tmpDir);
    }
  });

  test('extension.js bridges C# providers, ReferenceProvider, SemanticTokensProvider, file watcher, and live wowui-generated: documents', async () => {
    const binaryPath = findAotLspBinary();
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-ext-bridge-e2e-'));

    const cardText = [
      '@namespace Bridge.Demo;',
      '',
      '@component EditorCard(string Title, bool Saving) {',
      '    return (',
      '        <div class="card">',
      '            <text>{Title}</text>',
      '        </div>',
      '    );',
      '}'
    ].join('\n');

    const ownerCsText = [
      'using System.Threading.Tasks;',
      'using WowUI.Controls;',
      '',
      'namespace Bridge.Demo;',
      '',
      'public sealed class OwnerPage : DeclarativeComponent',
      '{',
      '    protected override UiNode Render() =>',
      '        Ui.Component(() => new EditorCard',
      '        {',
      '            Title = "Hello",',
      '            Saving = false',
      '        });',
      '',
      '    private Task DoneAsync() => Task.CompletedTask;',
      '}'
    ].join('\n');

    writeFixtureFiles(tmpDir, {
      'EditorCard.wowui': cardText,
      'OwnerPage.cs': ownerCsText
    });

    const cardUriStr = pathToFileURL(path.join(tmpDir, 'EditorCard.wowui')).href;
    const ownerUriStr = pathToFileURL(path.join(tmpDir, 'OwnerPage.cs')).href;

    class MockRange {
      constructor(sl, sc, el, ec) {
        this.start = { line: sl, character: sc };
        this.end = { line: el, character: ec };
      }
    }
    class MockUri {
      constructor(str) {
        this._str = str;
        const colon = str.indexOf(':');
        this.scheme = colon > 0 ? str.slice(0, colon) : '';
        this.fsPath = str.startsWith('file://') ? new URL(str).pathname.replace(/^\/([A-Za-z]:)/, '$1') : str;
      }
      toString() { return this._str; }
      static parse(s) { return new MockUri(s); }
    }
    class MockDiagnostic {
      constructor(range, message, severity) { this.range = range; this.message = message; this.severity = severity; }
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
        this.name = name; this.detail = detail; this.kind = kind;
        this.range = range; this.selectionRange = selectionRange; this.children = [];
      }
    }
    class MockSemanticTokensLegend {
      constructor(tokenTypes, tokenModifiers) { this.tokenTypes = tokenTypes; this.tokenModifiers = tokenModifiers; }
    }
    class MockSemanticTokens {
      constructor(data) { this.data = data; }
    }
    class MockEventEmitter {
      constructor() {
        this._listeners = [];
        this.firedUris = [];
        this.event = (fn) => { this._listeners.push(fn); return { dispose() {} }; };
      }
      fire(value) {
        this.firedUris.push(value);
        for (const fn of this._listeners) fn(value);
      }
      dispose() { this._listeners = []; }
    }

    const cardDoc = {
      uri: MockUri.parse(cardUriStr),
      languageId: 'wowui',
      version: 1,
      _text: cardText,
      getText() { return this._text; }
    };
    const ownerDoc = {
      uri: MockUri.parse(ownerUriStr),
      languageId: 'csharp',
      version: 1,
      _text: ownerCsText,
      getText() { return this._text; }
    };

    const handlers = {};
    const commands = {};
    const completionByLang = new Map();
    const hoverByLang = new Map();
    const defByLang = new Map();
    const symbolSelectors = [];
    const semanticSelectors = [];
    let refProvider = null;
    let refSelector = null;
    let semanticProvider = null;
    let watchedGlob = null;
    let virtualContentProvider = null;
    let openedVirtualDoc = null;
    let watcherHandlers = {};
    let projectedChangedResolve = null;

    const keyForSelector = (sel) => (Array.isArray(sel) ? sel.join(',') : String(sel));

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
      SemanticTokensLegend: MockSemanticTokensLegend,
      SemanticTokens: MockSemanticTokens,
      EventEmitter: MockEventEmitter,
      workspace: {
        workspaceFolders: [{ uri: MockUri.parse(pathToFileURL(tmpDir).href), name: 'BridgeDemo' }],
        textDocuments: [cardDoc, ownerDoc],
        getConfiguration: () => ({
          get: (key) => (key === 'lsp.serverPath' ? binaryPath : 'http://127.0.0.1:9229/')
        }),
        createFileSystemWatcher: (glob) => {
          watchedGlob = glob;
          return {
            onDidCreate: (fn) => { watcherHandlers.create = fn; return { dispose() {} }; },
            onDidChange: (fn) => { watcherHandlers.change = fn; return { dispose() {} }; },
            onDidDelete: (fn) => { watcherHandlers.delete = fn; return { dispose() {} }; },
            dispose() {}
          };
        },
        onDidRenameFiles: (fn) => { handlers.rename = fn; return { dispose() {} }; },
        onDidOpenTextDocument: (fn) => { handlers.open = fn; return { dispose() {} }; },
        onDidChangeTextDocument: (fn) => { handlers.change = fn; return { dispose() {} }; },
        onDidSaveTextDocument: (fn) => { handlers.save = fn; return { dispose() {} }; },
        onDidCloseTextDocument: (fn) => { handlers.close = fn; return { dispose() {} }; },
        registerTextDocumentContentProvider: (scheme, provider) => {
          if (scheme === 'wowui-generated') {
            virtualContentProvider = provider;
            provider.onDidChange((uri) => {
              if (projectedChangedResolve && provider.provideTextDocumentContent(uri).includes('IsSaving')) {
                const r = projectedChangedResolve;
                projectedChangedResolve = null;
                r(uri);
              }
            });
          }
          return { dispose() {} };
        },
        openTextDocument: async (uriOrOpts) => {
          if (uriOrOpts && typeof uriOrOpts.toString === 'function' && virtualContentProvider) {
            return {
              uri: uriOrOpts,
              languageId: 'csharp',
              getText: () => virtualContentProvider.provideTextDocumentContent(uriOrOpts)
            };
          }
          return uriOrOpts;
        }
      },
      languages: {
        createDiagnosticCollection: () => ({ set() {}, delete() {}, dispose() {} }),
        registerCompletionItemProvider: (sel, p) => { completionByLang.set(keyForSelector(sel), p); return { dispose() {} }; },
        registerHoverProvider: (sel, p) => { hoverByLang.set(keyForSelector(sel), p); return { dispose() {} }; },
        registerDefinitionProvider: (sel, p) => { defByLang.set(keyForSelector(sel), p); return { dispose() {} }; },
        registerReferenceProvider: (sel, p) => { refSelector = sel; refProvider = p; return { dispose() {} }; },
        registerDocumentSymbolProvider: (sel) => { symbolSelectors.push(sel); return { dispose() {} }; },
        registerDocumentSemanticTokensProvider: (sel, p) => { semanticSelectors.push(sel); semanticProvider = p; return { dispose() {} }; }
      },
      commands: {
        registerCommand: (id, fn) => { commands[id] = fn; return { dispose() {} }; }
      },
      env: { openExternal() {} },
      window: {
        activeTextEditor: { document: cardDoc },
        showTextDocument: async (doc) => { openedVirtualDoc = doc; }
      }
    };

    try {
      const initResult = await extensionMod.activate({ extensionPath: EXT_DIR, subscriptions: [] }, mockVscode);
      expect(initResult.capabilities.referencesProvider).toBe(true);

      // Verify registration scopes: DocumentSymbol & SemanticTokens stay strictly on 'wowui'
      expect(watchedGlob).toBe('**/*.{wowui,cs,css,less,svg}');
      expect(symbolSelectors).toEqual(['wowui']);
      expect(semanticSelectors).toEqual(['wowui']);
      expect(refSelector).toEqual(['wowui', 'csharp']);
      expect(completionByLang.has('csharp')).toBe(true);
      expect(completionByLang.has('css,less')).toBe(true);
      expect(hoverByLang.has('csharp')).toBe(true);
      expect(hoverByLang.has('css,less')).toBe(true);
      expect(defByLang.has('csharp')).toBe(true);

      // C# provider bridge: Definition, Completion, Hover on .wowui component from OwnerPage.cs
      const csDef = await defByLang.get('csharp').provideDefinition(ownerDoc, findPosition(ownerCsText, 'new EditorCard', 6));
      expect(csDef?.length).toBeGreaterThan(0);
      expect(sameFileUri(csDef[0].uri.toString(), cardUriStr)).toBe(true);

      // Non-intrusive: plain C# token returns null so Roslyn retains ownership
      const nonWowDef = await defByLang.get('csharp').provideDefinition(ownerDoc, findPosition(ownerCsText, 'Task.CompletedTask', 2));
      expect(nonWowDef).toBeNull();

      const csComps = await completionByLang.get('csharp').provideCompletionItems(ownerDoc, findPosition(ownerCsText, 'Title = "Hello",', 0));
      expect(csComps.map((c) => c.label)).toContain('Title');
      expect(csComps.map((c) => c.label)).toContain('Saving');

      const csHover = await hoverByLang.get('csharp').provideHover(ownerDoc, findPosition(ownerCsText, 'new EditorCard', 6));
      expect(csHover?.contents?.value).toContain('EditorCard');

      // Cross-language ReferenceProvider
      const refs = await refProvider.provideReferences(
        cardDoc,
        findPosition(cardText, '@component EditorCard(', '@component '.length + 2),
        { includeDeclaration: true }
      );
      expect(refs.some((r) => sameFileUri(r.uri.toString(), cardUriStr))).toBe(true);
      expect(refs.some((r) => sameFileUri(r.uri.toString(), ownerUriStr))).toBe(true);

      // SemanticTokensProvider on .wowui
      const semRes = await semanticProvider.provideDocumentSemanticTokens(cardDoc);
      expect(semRes.data).toBeInstanceOf(Uint32Array);
      expect(semRes.data.length).toBeGreaterThan(0);

      // wowui.showProjectedCSharp opens live wowui-generated: virtual document
      await commands['wowui.showProjectedCSharp']();
      expect(openedVirtualDoc?.uri?.toString()).toStartWith('wowui-generated:');
      expect(openedVirtualDoc.getText()).toContain('public partial class EditorCard');

      // Editing .wowui pushes wowui/projectedDocumentChanged and fires EventEmitter
      const waitLiveUpdate = new Promise((resolve) => { projectedChangedResolve = resolve; });
      cardDoc.version = 2;
      cardDoc._text = cardText.replace('bool Saving', 'bool IsSaving');
      handlers.change({
        document: cardDoc,
        contentChanges: [{ text: cardDoc._text }]
      });
      const updatedVirtualUri = await waitLiveUpdate;
      expect(updatedVirtualUri.toString()).toStartWith('wowui-generated:');
      expect(virtualContentProvider.provideTextDocumentContent(updatedVirtualUri)).toContain('IsSaving');

      // Exercise file watcher & rename handlers safely
      watcherHandlers.change(MockUri.parse(cardUriStr));
      handlers.rename({
        files: [{ oldUri: MockUri.parse(cardUriStr), newUri: MockUri.parse(cardUriStr) }]
      });
    } finally {
      await extensionMod.deactivate();
      removeDirSafe(tmpDir);
    }
  });

  test('supports @import .svg vector icons, Size/Color/Rotate completions, SVG hover/definition, and CSS font-family', async () => {
    const binaryPath = findAotLspBinary();
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-svg-font-e2e-'));

    const logoSvgText = [
      '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">',
      '  <circle cx="12" cy="12" r="10" fill="#1677ff" />',
      '  <path d="M8 12 L11 15 L16 9" stroke="#ffffff" stroke-width="2" fill="none" />',
      '</svg>'
    ].join('\n');

    const iconCardText = [
      '@namespace SvgFont.Demo;',
      '@import LogoIcon = "./assets/logo.svg";',
      '',
      '@component IconBadge(string Label) {',
      '    return (',
      '        <div class="badge">',
      '            <LogoIcon Size={24} />',
      '            <text class="icon-label">{Label}</text>',
      '        </div>',
      '    );',
      '}',
      '',
      '<style scoped lang="css" token="AliasToken">',
      '.badge {',
      '    display: flex;',
      '    gap: 8px;',
      '}',
      '.icon-label {',
      '    font-family: "FluentIcons";',
      '    font-size: 16px;',
      '    color: {token.ColorText};',
      '}',
      '</style>'
    ].join('\n');

    writeFixtureFiles(tmpDir, {
      'assets/logo.svg': logoSvgText,
      'IconBadge.wowui': iconCardText
    });

    const iconCardUri = pathToFileURL(path.join(tmpDir, 'IconBadge.wowui')).href;
    const logoSvgUri = pathToFileURL(path.join(tmpDir, 'assets', 'logo.svg')).href;

    const client = new LiveLspClient(binaryPath);
    try {
      await client.request('initialize', {
        processId: process.pid,
        rootUri: pathToFileURL(tmpDir).href,
        capabilities: {}
      });
      client.notify('initialized', {});

      // 1. Open C+D component with @import .svg and font-family -> 0 diagnostics & 0 WOW011 warnings
      const diagPromise = client.waitForNotification(
        (m) => m.method === 'textDocument/publishDiagnostics' && sameFileUri(m.params.uri, iconCardUri)
      );
      client.notify('textDocument/didOpen', {
        textDocument: { uri: iconCardUri, languageId: 'wowui', version: 1, text: iconCardText }
      });
      const openDiag = await diagPromise;
      const diagnostics = openDiag.params.diagnostics || [];
      expect(diagnostics).toEqual([]);
      expect(diagnostics.some((d) => d.code === 'WOW011')).toBe(false);

      // 2. <LogoIcon  attribute completions offer Size, Color, Rotate
      const iconAttrItems = await client.request('textDocument/completion', {
        textDocument: { uri: iconCardUri },
        position: findPosition(iconCardText, '<LogoIcon ', '<LogoIcon '.length)
      });
      const iconAttrLabels = iconAttrItems.map((i) => i.label);
      expect(iconAttrLabels).toContain('Size');
      expect(iconAttrLabels).toContain('Color');
      expect(iconAttrLabels).toContain('Rotate');

      // 3. Hover on <LogoIcon> shows SVG metadata (viewBox & layers)
      const iconHover = await client.request('textDocument/hover', {
        textDocument: { uri: iconCardUri },
        position: findPosition(iconCardText, '<LogoIcon', 3)
      });
      expect(iconHover?.contents?.value).toBeTruthy();
      expect(iconHover.contents.value).toMatch(/viewBox/i);
      expect(iconHover.contents.value).toContain('0 0 24 24');
      expect(iconHover.contents.value).toMatch(/layer/i);

      // 4. Go-to-Definition on @import and <LogoIcon> jumps to logo.svg
      const defImport = await client.request('textDocument/definition', {
        textDocument: { uri: iconCardUri },
        position: findPosition(iconCardText, './assets/logo.svg', 4)
      });
      expect(sameFileUri(defImport?.uri, logoSvgUri)).toBe(true);

      const defIconTag = await client.request('textDocument/definition', {
        textDocument: { uri: iconCardUri },
        position: findPosition(iconCardText, '<LogoIcon', 3)
      });
      expect(sameFileUri(defIconTag?.uri, logoSvgUri)).toBe(true);

      // 5. CSS property completion inside <style> offers font-family
      const cssPropItems = await client.request('textDocument/completion', {
        textDocument: { uri: iconCardUri },
        position: findPosition(iconCardText, 'font-family: "FluentIcons";', 0)
      });
      expect(cssPropItems.map((i) => i.label)).toContain('font-family');

      const { exitCode } = await client.shutdownAndExit();
      expect(exitCode).toBe(0);
    } finally {
      removeDirSafe(tmpDir);
    }
  });
});
