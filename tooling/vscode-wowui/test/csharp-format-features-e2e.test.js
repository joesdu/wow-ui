import { describe, expect, test } from 'bun:test';
import fs from 'fs';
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

function findPosAfter(text, needle) {
  const idx = text.indexOf(needle);
  if (idx < 0) throw new Error(`Needle not found: ${needle}`);
  const prefix = text.slice(0, idx + needle.length);
  const lines = prefix.split('\n');
  return { line: lines.length - 1, character: lines[lines.length - 1].length };
}

function findPosAt(text, needle, offset = 0) {
  const idx = text.indexOf(needle);
  if (idx < 0) throw new Error(`Needle not found: ${needle}`);
  const prefix = text.slice(0, idx + offset);
  const lines = prefix.split('\n');
  return { line: lines.length - 1, character: lines[lines.length - 1].length };
}

function applyTextEdits(text, edits) {
  if (!Array.isArray(edits) || edits.length === 0) return text;
  const lineStarts = [0];
  for (let i = 0; i < text.length; i++) {
    if (text[i] === '\n') lineStarts.push(i + 1);
  }
  const toOffset = (pos) => {
    const base = lineStarts[Math.min(pos.line, lineStarts.length - 1)];
    return Math.min(base + pos.character, text.length);
  };
  const sorted = [...edits]
    .map((e) => ({ start: toOffset(e.range.start), end: toOffset(e.range.end), newText: e.newText }))
    .sort((a, b) => b.start - a.start || b.end - a.end);
  let out = text;
  for (const e of sorted) {
    out = out.slice(0, e.start) + e.newText + out.slice(e.end);
  }
  return out;
}

describe('WowUI LSP C# IntelliSense, Formatting (; } \\n), Rename, Folding & QuickFixes (M21)', () => {
  test('advertises M21 capabilities and serves C# completions inside helper methods & unclosed blocks', async () => {
    const lsp = new StdioLspClient(findAotLspBinary());
    try {
      const init = await lsp.request('initialize', {
        processId: process.pid,
        rootUri: pathToFileURL(REPO_ROOT).href,
        capabilities: {}
      });
      expect(init.serverInfo?.version).toBe('0.4.0');
      expect(init.capabilities.documentFormattingProvider).toBe(true);
      expect(init.capabilities.documentRangeFormattingProvider).toBe(true);
      expect(init.capabilities.documentOnTypeFormattingProvider?.firstTriggerCharacter).toBe(';');
      expect(init.capabilities.documentOnTypeFormattingProvider?.moreTriggerCharacter).toContain('}');
      expect(init.capabilities.documentOnTypeFormattingProvider?.moreTriggerCharacter).toContain('\n');
      expect(init.capabilities.documentHighlightProvider).toBe(true);
      expect(init.capabilities.foldingRangeProvider).toBe(true);
      expect(init.capabilities.renameProvider?.prepareProvider).toBe(true);
      lsp.notify('initialized', {});

      // Regression test: helper method with `return (a + b);` BEFORE unclosed method body
      const uri = pathToFileURL(path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared', 'M21CSharpScratch.wowui')).href;
      const src = `@namespace WowUI.Demo.Shared;
@using System;
@using System.Collections.Generic;
@using WowUI.Reactive;

@component M21CSharpScratch {
    public Signal<int> ClickCount = new(0);

    public int HelperAdd(int a, int b) {
        return (a + b);
    }

    public void OnRun(string label) {
        var c = ClickCount.Value;
        c.
        var items = new List<string>();
        items.
        foreach (var item in items) {
            item.
        }
        var d = DateTime.
        var p = Path.
        Dictionary<string, int> map = new 
        var token = "abc";
        token.
`;
      lsp.notify('textDocument/didOpen', {
        textDocument: { uri, languageId: 'wowui', version: 1, text: src }
      });

      // 1. Inferred int local from ClickCount.Value (even after `return (a + b);` & inside unclosed method!)
      const intComp = await lsp.request('textDocument/completion', {
        textDocument: { uri },
        position: findPosAfter(src, '        c.')
      });
      const intLabels = intComp.map((x) => x.label);
      expect(intLabels).toContain('ToString');
      expect(intLabels).toContain('CompareTo');

      // 2. List<string> members + LINQ extension methods with auto-@using System.Linq;
      const listComp = await lsp.request('textDocument/completion', {
        textDocument: { uri },
        position: findPosAfter(src, '        items.')
      });
      const listLabels = listComp.map((x) => x.label);
      expect(listLabels).toContain('Add');
      expect(listLabels).toContain('Count');
      expect(listLabels).toContain('Where');
      expect(listLabels).toContain('ToList');
      const whereItem = listComp.find((x) => x.label === 'Where');
      expect(whereItem?.additionalTextEdits?.[0]?.newText).toContain('@using System.Linq;');

      // 3. foreach loop variable type inference (string)
      const loopComp = await lsp.request('textDocument/completion', {
        textDocument: { uri },
        position: findPosAfter(src, '            item.')
      });
      const loopLabels = loopComp.map((x) => x.label);
      expect(loopLabels).toContain('Length');
      expect(loopLabels).toContain('Trim');

      // 4. Static BCL members (DateTime. and unimported Path. with auto-@using System.IO;)
      const dtComp = await lsp.request('textDocument/completion', {
        textDocument: { uri },
        position: findPosAfter(src, '        var d = DateTime.')
      });
      expect(dtComp.map((x) => x.label)).toContain('UtcNow');

      const pathComp = await lsp.request('textDocument/completion', {
        textDocument: { uri },
        position: findPosAfter(src, '        var p = Path.')
      });
      const combineItem = pathComp.find((x) => x.label === 'Combine');
      expect(combineItem).toBeDefined();
      expect(combineItem?.additionalTextEdits?.[0]?.newText).toContain('@using System.IO;');

      // 5. Target-typed `= new ` suggestion for generics with spaces
      const newComp = await lsp.request('textDocument/completion', {
        textDocument: { uri },
        position: findPosAfter(src, '        Dictionary<string, int> map = new ')
      });
      expect(newComp.some((x) => x.label.startsWith('Dictionary<string, int>'))).toBe(true);

      // 6. C# local named `token.` must receive string completions, NOT Design Token CSS completions!
      const tokenComp = await lsp.request('textDocument/completion', {
        textDocument: { uri },
        position: findPosAfter(src, '        token.')
      });
      const tokenLabels = tokenComp.map((x) => x.label);
      expect(tokenLabels).toContain('Length');
      expect(tokenLabels).not.toContain('ColorPrimary');
    } finally {
      await lsp.close();
    }
  });

  test('formats on `;`, `}`, `\\n`, full document (idempotent), and range formatting', async () => {
    const lsp = new StdioLspClient(findAotLspBinary());
    try {
      await lsp.request('initialize', { processId: process.pid, rootUri: null, capabilities: {} });
      lsp.notify('initialized', {});

      const uri = pathToFileURL(path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared', 'M21FormatScratch.wowui')).href;
      const messy = `@namespace   WowUI.Demo.Shared;
@using   WowUI.Reactive;
@using System;

@component M21FormatScratch{
public Signal<int> ClickCount=new(0);
public void OnClick(){
int total=ClickCount.Value+1;
if(total>0){
ClickCount.Value=total;
}
}
return (
<div class="card-box">
<text>{ClickCount.Value}</text>
<button onClick={OnClick}>Go</button>
</div>
);
}

<style>
.card-box{
padding:12px;
color:red;
}
</style>
`;
      lsp.notify('textDocument/didOpen', {
        textDocument: { uri, languageId: 'wowui', version: 1, text: messy }
      });

      // 1. On-type formatting on `;` formats `int total=ClickCount.Value+1;`
      const semiPos = findPosAfter(messy, 'int total=ClickCount.Value+1;');
      const onTypeSemi = await lsp.request('textDocument/onTypeFormatting', {
        textDocument: { uri },
        position: semiPos,
        ch: ';',
        options: { tabSize: 4, insertSpaces: true }
      });
      expect(onTypeSemi.length).toBeGreaterThan(0);
      const afterSemi = applyTextEdits(messy, onTypeSemi);
      expect(afterSemi).toContain('        int total = ClickCount.Value + 1;');

      // 1b. On-type formatting on `}` formats the enclosing `if(total>0){ ... }` block
      const closeBraceIdx = messy.indexOf('ClickCount.Value=total;\n}');
      const bracePos = findPosAt(messy, 'ClickCount.Value=total;\n}', 'ClickCount.Value=total;\n}'.length);
      expect(closeBraceIdx).toBeGreaterThan(0);
      const onTypeBrace = await lsp.request('textDocument/onTypeFormatting', {
        textDocument: { uri },
        position: bracePos,
        ch: '}',
        options: { tabSize: 4, insertSpaces: true }
      });
      expect(onTypeBrace.length).toBeGreaterThan(0);
      const afterBrace = applyTextEdits(messy, onTypeBrace);
      expect(afterBrace).toContain('        if (total > 0) {');
      expect(afterBrace).toContain('            ClickCount.Value = total;');

      // 1c. On-type formatting on `\n` formats the just-finished previous line
      const nlPos = { line: semiPos.line + 1, character: 0 };
      const onTypeNl = await lsp.request('textDocument/onTypeFormatting', {
        textDocument: { uri },
        position: nlPos,
        ch: '\n',
        options: { tabSize: 4, insertSpaces: true }
      });
      expect(onTypeNl.length).toBeGreaterThan(0);
      expect(applyTextEdits(messy, onTypeNl)).toContain('        int total = ClickCount.Value + 1;');

      // 2. Range formatting formats only the <style> block, leaving C# untouched
      const styleStart = findPosAt(messy, '<style>');
      const styleEnd = findPosAt(messy, '</style>');
      const rangeEdits = await lsp.request('textDocument/rangeFormatting', {
        textDocument: { uri },
        range: { start: styleStart, end: styleEnd },
        options: { tabSize: 4, insertSpaces: true }
      });
      expect(rangeEdits.length).toBeGreaterThan(0);
      const afterRange = applyTextEdits(messy, rangeEdits);
      expect(afterRange).toContain('.card-box {');
      expect(afterRange).toContain('    padding: 12px;');
      expect(afterRange).toContain('int total=ClickCount.Value+1;'); // Outside range untouched

      // 3. Full document formatting
      const fullEdits = await lsp.request('textDocument/formatting', {
        textDocument: { uri },
        options: { tabSize: 4, insertSpaces: true }
      });
      expect(fullEdits.length).toBeGreaterThan(0);
      const formatted = applyTextEdits(messy, fullEdits);
      expect(formatted).toContain('@namespace WowUI.Demo.Shared;');
      expect(formatted).toContain('@component M21FormatScratch {');
      expect(formatted).toContain('    public Signal<int> ClickCount = new(0);');
      expect(formatted).toContain('        int total = ClickCount.Value + 1;');
      expect(formatted).toContain('        if (total > 0) {');
      expect(formatted).toContain('            ClickCount.Value = total;');
      expect(formatted).toContain('        <div class="card-box">');
      expect(formatted).toContain('            <text>{ClickCount.Value}</text>');
      expect(formatted).toContain('.card-box {');
      expect(formatted).toContain('    padding: 12px;');

      // Verify formatting is idempotent
      lsp.notify('textDocument/didChange', {
        textDocument: { uri, version: 2 },
        contentChanges: [{ text: formatted }]
      });
      const secondPass = await lsp.request('textDocument/formatting', {
        textDocument: { uri },
        options: { tabSize: 4, insertSpaces: true }
      });
      expect(secondPass).toEqual([]);
    } finally {
      await lsp.close();
    }
  });

  test('supports documentHighlight, foldingRange, cross-section rename (C# + CSS class), and extra QuickFixes', async () => {
    const lsp = new StdioLspClient(findAotLspBinary());
    try {
      await lsp.request('initialize', { processId: process.pid, rootUri: null, capabilities: {} });
      lsp.notify('initialized', {});

      const uri = pathToFileURL(path.join(REPO_ROOT, 'samples', 'WowUI.Demo.Shared', 'M21FeaturesScratch.wowui')).href;
      const src = `@namespace WowUI.Demo.Shared;
@using WowUI.Reactive;
@using System;
@using WowUI.Reactive;

@component M21FeaturesScratch {
    public Signal<int> ClickCount = new(0);

    public void Increment() {
        ClickCount.Value++;
    }

    return (
        <div class="card-box">
            <text>{ClickCount.Value}</text>
            <button onClick={HandleRefresh}>Refresh</button>
        </div>
    );
}

<style>
.card-box {
    padding: 12px;
}
</style>
`;
      lsp.notify('textDocument/didOpen', {
        textDocument: { uri, languageId: 'wowui', version: 1, text: src }
      });

      // 1. Document highlight on ClickCount (3 occurrences: field, Increment body, template)
      const countPos = findPosAt(src, 'ClickCount', 2);
      const countHighlights = await lsp.request('textDocument/documentHighlight', {
        textDocument: { uri },
        position: countPos
      });
      expect(countHighlights.length).toBe(3);

      // 2. Document highlight on CSS class `card-box` (2 occurrences: template + <style>)
      const cssPos = findPosAt(src, 'card-box', 2);
      const cssHighlights = await lsp.request('textDocument/documentHighlight', {
        textDocument: { uri },
        position: cssPos
      });
      expect(cssHighlights.length).toBe(2);

      // 3. Folding ranges include imports, regions, and blocks
      const folds = await lsp.request('textDocument/foldingRange', {
        textDocument: { uri }
      });
      expect(folds.length).toBeGreaterThanOrEqual(4);
      expect(folds.some((f) => f.kind === 'imports')).toBe(true);
      expect(folds.some((f) => f.kind === 'region')).toBe(true);

      // 4. PrepareRename rejects reserved keyword `return`
      const retPrep = await lsp.request('textDocument/prepareRename', {
        textDocument: { uri },
        position: findPosAt(src, 'return (', 2)
      });
      expect(retPrep).toBeNull();

      // 5. Rename C# symbol `ClickCount` -> `TotalClicks`
      const prepCount = await lsp.request('textDocument/prepareRename', {
        textDocument: { uri },
        position: countPos
      });
      expect(prepCount?.placeholder).toBe('ClickCount');
      const renameCount = await lsp.request('textDocument/rename', {
        textDocument: { uri },
        position: countPos,
        newName: 'TotalClicks'
      });
      const afterCountRename = applyTextEdits(src, renameCount?.changes?.[uri]);
      expect(afterCountRename).not.toContain('ClickCount');
      expect((afterCountRename.match(/TotalClicks/g) || []).length).toBe(3);

      // 6. Cross-section rename CSS class `card-box` -> `panel-box`
      const renameCss = await lsp.request('textDocument/rename', {
        textDocument: { uri },
        position: cssPos,
        newName: 'panel-box'
      });
      const afterCssRename = applyTextEdits(src, renameCss?.changes?.[uri]);
      expect(afterCssRename).toContain('<div class="panel-box">');
      expect(afterCssRename).toContain('.panel-box {');

      // 7. Extra QuickFixes: Generate event handler `HandleRefresh()` & Organize `@using`
      const handlerPos = findPosAt(src, 'HandleRefresh', 2);
      const actions = await lsp.request('textDocument/codeAction', {
        textDocument: { uri },
        range: { start: handlerPos, end: handlerPos },
        context: { diagnostics: [] }
      });
      const genAction = actions.find((a) => a.title.includes("Generate event handler method 'HandleRefresh()'"));
      expect(genAction).toBeDefined();
      const afterGen = applyTextEdits(src, genAction.edit.changes[uri]);
      expect(afterGen).toContain('    private void HandleRefresh()');

      const orgAction = actions.find((a) => a.title.includes("Organize and sort '@using' directives"));
      expect(orgAction).toBeDefined();
      const afterOrg = applyTextEdits(src, orgAction.edit.changes[uri]);
      expect(afterOrg.indexOf('@using System;')).toBeLessThan(afterOrg.indexOf('@using WowUI.Reactive;'));
      expect((afterOrg.match(/@using WowUI\.Reactive;/g) || []).length).toBe(1);
    } finally {
      await lsp.close();
    }
  });
});
