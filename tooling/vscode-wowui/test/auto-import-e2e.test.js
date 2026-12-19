import { describe, expect, test } from 'bun:test';
import fs from 'fs';
import os from 'os';
import path from 'path';
import { pathToFileURL } from 'url';

const EXT_DIR = path.resolve(import.meta.dir, '..');
const REPO_ROOT = path.resolve(EXT_DIR, '..', '..');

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
  for (const c of candidates) {
    if (fs.existsSync(c)) return c;
  }
  throw new Error('Native AOT wowui-lsp binary not found.');
}

class StdioLspClient {
  constructor(binaryPath) {
    this.proc = Bun.spawn([binaryPath, '--stdio'], { stdin: 'pipe', stdout: 'pipe', stderr: 'pipe' });
    this.nextId = 1;
    this.pending = new Map();
    this.notifications = [];
    this.rxBuffer = Buffer.alloc(0);
    this._reader = this._pump();
  }

  async _pump() {
    const reader = this.proc.stdout.getReader();
    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      this.rxBuffer = Buffer.concat([this.rxBuffer, Buffer.from(value)]);
      this._drain();
    }
  }

  _drain() {
    while (true) {
      const idx = this.rxBuffer.indexOf('\r\n\r\n');
      if (idx < 0) return;
      const hdr = this.rxBuffer.subarray(0, idx).toString('ascii');
      const m = /Content-Length:\s*(\d+)/i.exec(hdr);
      if (!m) return;
      const len = parseInt(m[1], 10);
      const start = idx + 4;
      if (this.rxBuffer.length < start + len) return;
      const body = this.rxBuffer.subarray(start, start + len).toString('utf8');
      this.rxBuffer = this.rxBuffer.subarray(start + len);
      const msg = JSON.parse(body);
      if (msg.id !== undefined && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) reject(new Error(msg.error.message));
        else resolve(msg.result);
      } else if (msg.method) {
        this.notifications.push(msg);
      }
    }
  }

  _send(payload) {
    const body = Buffer.from(JSON.stringify(payload), 'utf8');
    const hdr = Buffer.from(`Content-Length: ${body.length}\r\n\r\n`, 'ascii');
    this.proc.stdin.write(Buffer.concat([hdr, body]));
  }

  request(method, params) {
    const id = this.nextId++;
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject });
      this._send({ jsonrpc: '2.0', id, method, params });
    });
  }

  notify(method, params) {
    this._send({ jsonrpc: '2.0', method, params });
  }

  async close() {
    try {
      await this.request('shutdown', null);
      this.notify('exit', null);
      this.proc.stdin.end();
    } catch {}
    await this.proc.exited;
  }
}

describe('WowUI LSP Auto-@using, CodeActions, Rich Attributes & SignatureHelp (M20)', () => {
  test('auto-imports unimported components, completes unclosed C+D tags/enums/CSS classes, @using namespaces, CodeActions, and SignatureHelp', async () => {
    const lsp = new StdioLspClient(findAotLspBinary());
    try {
      const init = await lsp.request('initialize', {
        processId: process.pid,
        rootUri: null, // Intentionally null to verify lazy solution/project discovery on didOpen!
        capabilities: {}
      });
      expect(init.capabilities.codeActionProvider).toBe(true);
      expect(init.capabilities.signatureHelpProvider?.triggerCharacters).toContain('(');
      expect(init.capabilities.completionProvider?.triggerCharacters).toContain('=');
      lsp.notify('initialized', {});

      // Open a virtual .wowui file inside samples/WowUI.Demo.Shared WITHOUT @using WowUI.AntDesign;
      const demoFile = path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared', 'AutoImportScratch.wowui');
      const demoUri = pathToFileURL(demoFile).href;
      const docText = `@namespace WowUI.Demo.Shared;
@using WowUI.

@component AutoImportScratch {
  public WowButton? SaveRef { get; private set; }
  public void HandleSave() {}
  public int ComputeTotal(int price, int count) => price * count;
  public void TestBody() {
    var x = Signal
    SaveRef.
    ComputeTotal(10, 
  }

  return (
    <div class="hero-box">
      <AntB
      <AntButton 
      <AntButton Type="
      <AntButton Type={
      <AntButton OnClick={
      <div class="
      <div style:
      <AntButton />
    </div>
  );
}

<style scoped token="AliasToken">
.hero-box { padding: 12px; }
.pill-accent { color: {token.ColorPrimary}; }
</style>
`;
      lsp.notify('textDocument/didOpen', {
        textDocument: { uri: demoUri, languageId: 'wowui', version: 1, text: docText }
      });

      // 1. `@using WowUI.|` namespace completion (line 1, char 13)
      const usingItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 1, character: 13 }
      });
      expect(usingItems.some((c) => c.label === 'AntDesign')).toBe(true);
      expect(usingItems.some((c) => c.label === 'ArcDesign')).toBe(true);
      expect(usingItems.some((c) => c.label === 'Reactive')).toBe(true);

      // 2. Unclosed `<AntB` inside C+D `return (...)` -> returns AntButton with auto-@using AdditionalTextEdits!
      const tagItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 15, character: 11 }
      });
      const antBtnItem = tagItems.find((c) => c.label === 'AntButton');
      expect(antBtnItem).toBeTruthy();
      expect(antBtnItem.detail).toContain('WowUI.AntDesign');
      expect(Array.isArray(antBtnItem.additionalTextEdits)).toBe(true);
      expect(antBtnItem.additionalTextEdits[0].newText).toContain('@using WowUI.AntDesign;');

      // 3. Unclosed `<AntButton |` WITHOUT @using -> still completes AntButton properties + auto-@using!
      const attrItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 16, character: 17 }
      });
      const typeAttr = attrItems.find((c) => c.label === 'Type');
      const textAttr = attrItems.find((c) => c.label === 'Text');
      expect(typeAttr).toBeTruthy();
      expect(textAttr).toBeTruthy();
      expect(typeAttr.additionalTextEdits?.[0]?.newText).toContain('@using WowUI.AntDesign;');

      // 4. `<AntButton Type="|` -> completes AntButtonType enum values!
      const enumQuoteItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 17, character: 23 }
      });
      expect(enumQuoteItems.some((c) => c.label === 'Primary')).toBe(true);
      expect(enumQuoteItems.some((c) => c.label === 'Dashed')).toBe(true);

      // 5. `<AntButton Type={|` -> completes AntButtonType.Primary with auto-@using!
      const enumBraceItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 18, character: 23 }
      });
      const primaryEnumExpr = enumBraceItems.find((c) => c.label === 'AntButtonType.Primary');
      expect(primaryEnumExpr).toBeTruthy();
      expect(primaryEnumExpr.additionalTextEdits?.[0]?.newText).toContain('@using WowUI.AntDesign;');

      // 6. `<AntButton OnClick={|` -> prioritizes HandleSave method!
      const eventItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 19, character: 26 }
      });
      const handleSaveItem = eventItems.find((c) => c.label === 'HandleSave');
      expect(handleSaveItem).toBeTruthy();
      expect(handleSaveItem.sortText?.startsWith('0_')).toBe(true);

      // 7. `<div class="|` -> completes CSS classes from <style>!
      const cssClassItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 20, character: 18 }
      });
      expect(cssClassItems.some((c) => c.label === 'hero-box')).toBe(true);
      expect(cssClassItems.some((c) => c.label === 'pill-accent')).toBe(true);

      // 8. `<div style:|` -> completes CSS properties!
      const inlineStyleItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 21, character: 17 }
      });
      expect(inlineStyleItems.some((c) => c.label === 'background')).toBe(true);
      expect(inlineStyleItems.some((c) => c.label === 'padding')).toBe(true);

      // 9. `textDocument/codeAction` on `<AntButton />` (line 22, char 9) -> Quick Fix Add '@using WowUI.AntDesign;'!
      const actions = await lsp.request('textDocument/codeAction', {
        textDocument: { uri: demoUri },
        range: { start: { line: 22, character: 7 }, end: { line: 22, character: 16 } },
        context: { diagnostics: [] }
      });
      const addUsingAct = actions.find((a) => a.title === "Add '@using WowUI.AntDesign;'");
      expect(addUsingAct).toBeTruthy();
      expect(addUsingAct.kind).toBe('quickfix');
      expect(addUsingAct.edit.changes[demoUri][0].newText).toContain('@using WowUI.AntDesign;');

      // 10. C# body `Signal` without `@using WowUI.Reactive;` -> auto-@using AdditionalTextEdits!
      const scriptItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 8, character: 18 }
      });
      const signalItem = scriptItems.find((c) => c.label === 'Signal');
      expect(signalItem).toBeTruthy();
      expect(signalItem.additionalTextEdits?.[0]?.newText).toContain('@using WowUI.Reactive;');

      // 11. Component ref dot-completion `SaveRef.|` -> completes WowButton @param (Label, Variant, Disabled, OnClick)!
      const refMemberItems = await lsp.request('textDocument/completion', {
        textDocument: { uri: demoUri },
        position: { line: 9, character: 12 }
      });
      expect(refMemberItems.some((c) => c.label === 'Label')).toBe(true);
      expect(refMemberItems.some((c) => c.label === 'Variant')).toBe(true);

      // 12. `textDocument/signatureHelp` inside `ComputeTotal(10, |` -> activeParameter: 1!
      const sigHelp = await lsp.request('textDocument/signatureHelp', {
        textDocument: { uri: demoUri },
        position: { line: 10, character: 21 }
      });
      expect(sigHelp).toBeTruthy();
      expect(sigHelp.activeParameter).toBe(1);
      expect(sigHelp.signatures[0].label).toContain('ComputeTotal');
      expect(sigHelp.signatures[0].parameters.length).toBe(2);
    } finally {
      await lsp.close();
    }
  }, 15000);

  test('external project with ONLY compiled WowUI.AntDesign.dll (PE metadata, zero AntDesign source) provides auto-@using and enum completions', async () => {
    const antDllCandidates = [
      path.join(REPO_ROOT, 'src', 'WowUI.AntDesign', 'bin', 'Debug', 'net11.0', 'WowUI.AntDesign.dll'),
      path.join(REPO_ROOT, 'src', 'WowUI.AntDesign', 'bin', 'Release', 'net11.0', 'WowUI.AntDesign.dll')
    ];
    const antDll = antDllCandidates.find((p) => fs.existsSync(p));
    if (!antDll) {
      return; // Skip only if AntDesign DLL not yet built
    }

    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-pe-meta-'));
    const lsp = new StdioLspClient(findAotLspBinary());
    try {
      fs.writeFileSync(path.join(tmpRoot, 'ExternalApp.csproj'), '<Project Sdk="Microsoft.NET.Sdk"></Project>', 'utf8');
      const binDir = path.join(tmpRoot, 'bin', 'Debug', 'net11.0');
      fs.mkdirSync(binDir, { recursive: true });
      fs.copyFileSync(antDll, path.join(binDir, 'WowUI.AntDesign.dll'));

      const pagePath = path.join(tmpRoot, 'HomePage.wowui');
      const pageSource = `@namespace ExternalApp;

@component HomePage {
  return (
    <div>
      <AntB
      <AntButton Type="
    </div>
  );
}
`;
      fs.writeFileSync(pagePath, pageSource, 'utf8');
      const pageUri = pathToFileURL(pagePath).href;

      await lsp.request('initialize', { processId: process.pid, rootUri: pathToFileURL(tmpRoot).href, capabilities: {} });
      lsp.notify('initialized', {});
      lsp.notify('textDocument/didOpen', {
        textDocument: { uri: pageUri, languageId: 'wowui', version: 1, text: pageSource }
      });

      const tags = await lsp.request('textDocument/completion', {
        textDocument: { uri: pageUri },
        position: { line: 5, character: 11 }
      });
      const antBtn = tags.find((c) => c.label === 'AntButton');
      expect(antBtn).toBeTruthy();
      expect(antBtn.additionalTextEdits?.[0]?.newText).toContain('@using WowUI.AntDesign;');

      const enumVals = await lsp.request('textDocument/completion', {
        textDocument: { uri: pageUri },
        position: { line: 6, character: 23 }
      });
      expect(enumVals.some((c) => c.label === 'Primary')).toBe(true);
      expect(enumVals.some((c) => c.label === 'Dashed')).toBe(true);
    } finally {
      await lsp.close();
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  }, 15000);
});
