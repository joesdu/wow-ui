// Zero-dependency VS Code extension for WowUI (.wowui).
// Connects directly to the shared Native AOT .NET 11 Language Server (wowui-lsp --stdio)
// supporting LSP v2 incremental sync (textDocumentSync: 2), live unsaved .cs/.css/.less/.svg
// companion sync, bidirectional C# <-> .wowui completion/hover/definition/references,
// hierarchical DocumentSymbol outline, semantic tokens, and live virtual C# projection.
const cp = require('child_process');
const fs = require('fs');
const path = require('path');
const { WowUiPreviewController, buildPreviewWebviewHtml } = require('./previewPanel');
const { PreviewHostClient, resolvePreviewHostLaunchSpec } = require('./previewClient');

const SYNCED_LANGUAGE_IDS = new Set(['wowui', 'csharp', 'css', 'less', 'svg']);
const SYNCED_EXTENSIONS = new Set(['.wowui', '.cs', '.css', '.less', '.svg']);
const ALLOWED_SCHEMES = new Set(['', 'file', 'vscode-remote', 'vscode-vfs']);
const IGNORED_SCHEMES = new Set([
  'git',
  'untitled',
  'wowui-generated',
  'output',
  'inmemory',
  'debug',
  'vscode-scm',
  'diff',
  'merge-conflict',
  'vscode-terminal',
  'comment'
]);

const PROJECTED_SCHEME = 'wowui-generated';
const WATCHED_FILES_GLOB = '**/*.{wowui,cs,css,less,svg}';

let lspProcess = null;
let nextRequestId = 1;
const pendingRequests = new Map();
const projectedDocuments = new Map();
const virtualToProjectedUri = new Map();
let projectedDocEmitter = null;
let diagnosticsCollection = null;
let rxBuffer = Buffer.alloc(0);
let initializedPromise = null;
let activeVscode = null;
let previewController = null;

function getVscode() {
  if (activeVscode) return activeVscode;
  return require('vscode');
}

function getUriScheme(uri) {
  if (!uri) return '';
  if (typeof uri.scheme === 'string' && uri.scheme.length > 0) {
    return uri.scheme.toLowerCase();
  }
  const str = typeof uri.toString === 'function' ? uri.toString() : String(uri);
  const colon = str.indexOf(':');
  if (colon > 0) {
    return str.slice(0, colon).toLowerCase();
  }
  return '';
}

function getUriExtension(uri, fileName) {
  const candidate = (typeof fileName === 'string' && fileName.length > 0)
    ? fileName
    : (uri && typeof uri.fsPath === 'string' && uri.fsPath.length > 0)
      ? uri.fsPath
      : (uri && typeof uri.toString === 'function' ? uri.toString() : '');
  if (!candidate) return '';
  const clean = candidate.split(/[?#]/)[0];
  return path.extname(clean).toLowerCase();
}

function resolveSyncedLanguageId(doc) {
  if (!doc) return null;
  if (typeof doc.languageId === 'string' && SYNCED_LANGUAGE_IDS.has(doc.languageId)) {
    return doc.languageId;
  }
  const ext = getUriExtension(doc.uri, doc.fileName);
  if (ext === '.wowui') return 'wowui';
  if (ext === '.cs') return 'csharp';
  if (ext === '.css') return 'css';
  if (ext === '.less') return 'less';
  if (ext === '.svg') return 'svg';
  return null;
}

function isSyncedDocument(doc) {
  if (!doc || !doc.uri) return false;
  const scheme = getUriScheme(doc.uri);
  if (IGNORED_SCHEMES.has(scheme) || !ALLOWED_SCHEMES.has(scheme)) {
    return false;
  }
  return resolveSyncedLanguageId(doc) !== null;
}

function isWatchedUri(uri) {
  if (!uri) return false;
  const scheme = getUriScheme(uri);
  if (IGNORED_SCHEMES.has(scheme) || !ALLOWED_SCHEMES.has(scheme)) {
    return false;
  }
  return SYNCED_EXTENSIONS.has(getUriExtension(uri));
}

function toVirtualProjectedUriString(projectedUri) {
  if (!projectedUri) return '';
  if (projectedUri.startsWith(`${PROJECTED_SCHEME}:`)) return projectedUri;
  const colon = projectedUri.indexOf(':');
  if (colon > 0) {
    return `${PROJECTED_SCHEME}:${projectedUri.slice(colon + 1)}`;
  }
  return `${PROJECTED_SCHEME}:///${projectedUri.replace(/^\/+/, '')}`;
}

function getProjectedDocument(uriOrKey) {
  if (!uriOrKey) return null;
  const key = typeof uriOrKey === 'string' ? uriOrKey : uriOrKey.toString();
  if (projectedDocuments.has(key)) {
    return projectedDocuments.get(key);
  }
  const mapped = virtualToProjectedUri.get(key);
  if (mapped && projectedDocuments.has(mapped)) {
    return projectedDocuments.get(mapped);
  }
  return null;
}

function settleAllPending(value) {
  for (const resolve of pendingRequests.values()) {
    resolve(value);
  }
  pendingRequests.clear();
}

function sendLspMessage(payload) {
  if (!lspProcess || !lspProcess.stdin || !lspProcess.stdin.writable || lspProcess.stdin.destroyed) return false;
  const body = Buffer.from(JSON.stringify(payload), 'utf8');
  const header = Buffer.from(`Content-Length: ${body.length}\r\n\r\n`, 'ascii');
  try {
    lspProcess.stdin.write(Buffer.concat([header, body]));
    return true;
  } catch {
    settleAllPending(null);
    return false;
  }
}

function sendLspRequest(method, params) {
  return new Promise((resolve) => {
    if (!lspProcess || !lspProcess.stdin || !lspProcess.stdin.writable || lspProcess.stdin.destroyed) {
      resolve(null);
      return;
    }
    const id = nextRequestId++;
    pendingRequests.set(id, resolve);
    if (!sendLspMessage({ jsonrpc: '2.0', id, method, params })) {
      pendingRequests.delete(id);
      resolve(null);
    }
  });
}

function sendLspNotification(method, params) {
  sendLspMessage({ jsonrpc: '2.0', method, params });
}

function notifyWatchedFiles(changes) {
  if (!Array.isArray(changes) || changes.length === 0) return;
  sendLspNotification('workspace/didChangeWatchedFiles', { changes });
}

function mapLspRangeToVscode(vscode, range) {
  return new vscode.Range(
    range.start.line,
    range.start.character,
    range.end.line,
    range.end.character
  );
}

function mapCompletionKind(vscode, lspKind) {
  // LSP CompletionItemKind is 1-based; VS Code CompletionItemKind enum is 0-based.
  if (typeof lspKind === 'number' && lspKind >= 1) {
    return lspKind - 1;
  }
  return vscode.CompletionItemKind.Property;
}

function mapSymbolKind(vscode, lspKind) {
  // LSP SymbolKind is 1-based; VS Code SymbolKind enum is 0-based.
  if (typeof lspKind === 'number' && lspKind >= 1) {
    return lspKind - 1;
  }
  return vscode.SymbolKind.Module;
}

function mapDocumentSymbol(vscode, sym) {
  const range = mapLspRangeToVscode(vscode, sym.range);
  const selRange = mapLspRangeToVscode(vscode, sym.selectionRange || sym.range);
  const node = new vscode.DocumentSymbol(
    sym.name,
    sym.detail || '',
    mapSymbolKind(vscode, sym.kind),
    range,
    selRange
  );
  if (Array.isArray(sym.children) && sym.children.length > 0) {
    node.children = sym.children.map((child) => mapDocumentSymbol(vscode, child));
  }
  return node;
}

function mapContentChanges(evt) {
  if (evt && Array.isArray(evt.contentChanges) && evt.contentChanges.length > 0) {
    return evt.contentChanges.map((change) => {
      if (change.range) {
        return {
          range: {
            start: { line: change.range.start.line, character: change.range.start.character },
            end: { line: change.range.end.line, character: change.range.end.character }
          },
          text: change.text
        };
      }
      return { text: change.text };
    });
  }
  return [{ text: evt.document.getText() }];
}

function resolveServerLaunchSpec(extensionPath, workspaceRoot, configuredPath) {
  if (configuredPath && configuredPath.trim().length > 0) {
    return { command: configuredPath.trim(), args: ['--stdio'] };
  }

  const exeName = process.platform === 'win32' ? 'wowui-lsp.exe' : 'wowui-lsp';
  const candidateBinaries = [
    path.join(extensionPath, 'server', exeName),
    path.join(workspaceRoot, 'artifacts', 'aot-lsp', 'win-x64', exeName),
    path.join(workspaceRoot, 'src', 'WowUI.LanguageServer', 'bin', 'Release', 'net11.0', 'win-x64', 'publish', exeName)
  ];

  for (const candidate of candidateBinaries) {
    if (fs.existsSync(candidate)) {
      return { command: candidate, args: ['--stdio'] };
    }
  }

  const projectPath = path.join(workspaceRoot, 'src', 'WowUI.LanguageServer', 'WowUI.LanguageServer.csproj');
  return {
    command: 'dotnet',
    args: ['run', '--project', projectPath, '--', '--stdio']
  };
}

function handleLspMessage(vscode, msg) {
  if (msg.id !== undefined && pendingRequests.has(msg.id)) {
    const resolver = pendingRequests.get(msg.id);
    pendingRequests.delete(msg.id);
    resolver(msg.error ? null : msg.result);
    return;
  }

  if (msg.method === 'textDocument/publishDiagnostics' && diagnosticsCollection && msg.params && msg.params.uri) {
    const uri = vscode.Uri.parse(msg.params.uri);
    const items = (msg.params.diagnostics || []).map((d) => {
      const range = mapLspRangeToVscode(vscode, d.range);
      const sev = d.severity === 1
        ? vscode.DiagnosticSeverity.Error
        : d.severity === 2
          ? vscode.DiagnosticSeverity.Warning
          : vscode.DiagnosticSeverity.Information;
      const diag = new vscode.Diagnostic(range, d.message, sev);
      diag.code = d.code;
      diag.source = d.source || 'wowui';
      return diag;
    });
    diagnosticsCollection.set(uri, items);
    return;
  }

  if (msg.method === 'wowui/projectedDocumentChanged' && msg.params && msg.params.projectedUri) {
    const projectedUri = msg.params.projectedUri;
    const virtualUriStr = toVirtualProjectedUriString(projectedUri);
    if (msg.params.code === null || msg.params.code === undefined) {
      projectedDocuments.delete(projectedUri);
      virtualToProjectedUri.delete(virtualUriStr);
    } else {
      projectedDocuments.set(projectedUri, msg.params);
      virtualToProjectedUri.set(virtualUriStr, projectedUri);
    }
    if (projectedDocEmitter && virtualUriStr) {
      projectedDocEmitter.fire(vscode.Uri.parse(virtualUriStr));
    }
  }
}

function handleLspChunk(chunk) {
  const vscode = getVscode();
  rxBuffer = Buffer.concat([rxBuffer, chunk]);
  while (true) {
    const headerEnd = rxBuffer.indexOf('\r\n\r\n');
    if (headerEnd < 0) return;
    const header = rxBuffer.subarray(0, headerEnd).toString('ascii');
    const match = /Content-Length:\s*(\d+)/i.exec(header);
    if (!match) {
      // Discard malformed/non-LSP header block instead of stalling rxBuffer forever.
      rxBuffer = rxBuffer.subarray(headerEnd + 4);
      continue;
    }
    const length = parseInt(match[1], 10);
    const bodyStart = headerEnd + 4;
    if (rxBuffer.length < bodyStart + length) return;

    const jsonText = rxBuffer.subarray(bodyStart, bodyStart + length).toString('utf8');
    rxBuffer = rxBuffer.subarray(bodyStart + length);

    try {
      const msg = JSON.parse(jsonText);
      handleLspMessage(vscode, msg);
    } catch {
      // Ignore malformed chunk
    }
  }
}

function startLanguageServer(context) {
  const vscode = getVscode();
  const cfg = vscode.workspace.getConfiguration('wowui');
  const configuredPath = cfg.get('lsp.serverPath');
  const folders = vscode.workspace.workspaceFolders || [];
  const primaryFolder = folders[0];
  const workspaceRoot = primaryFolder?.uri?.fsPath || path.resolve(context.extensionPath, '..', '..');
  const rootUri = primaryFolder?.uri ? primaryFolder.uri.toString() : null;
  const workspaceFolders = folders.map((f) => ({ uri: f.uri.toString(), name: f.name }));

  const spec = resolveServerLaunchSpec(context.extensionPath, workspaceRoot, configuredPath);
  rxBuffer = Buffer.alloc(0);
  let child = null;
  try {
    child = cp.spawn(spec.command, spec.args, { cwd: workspaceRoot });
  } catch {
    lspProcess = null;
    settleAllPending(null);
    initializedPromise = Promise.resolve(null);
    return initializedPromise;
  }

  lspProcess = child;
  const handleTransportFailure = () => {
    if (lspProcess === child) {
      lspProcess = null;
    }
    settleAllPending(null);
  };

  child.on('error', handleTransportFailure);
  child.on('exit', handleTransportFailure);
  if (child.stdin) {
    child.stdin.on('error', handleTransportFailure);
  }
  if (child.stdout) {
    child.stdout.on('data', handleLspChunk);
    child.stdout.on('error', handleTransportFailure);
  }
  if (child.stderr) {
    // Drain stderr continuously so diagnostic output never fills the OS pipe buffer and deadlocks the server.
    child.stderr.on('data', () => {});
    child.stderr.on('error', () => {});
  }

  initializedPromise = sendLspRequest('initialize', {
    processId: process.pid,
    rootUri,
    workspaceFolders: workspaceFolders.length > 0 ? workspaceFolders : null,
    capabilities: {
      workspace: {
        didChangeWatchedFiles: { dynamicRegistration: false }
      },
      textDocument: {
        synchronization: { dynamicRegistration: false, didSave: true },
        completion: { completionItem: { snippetSupport: false } },
        hover: { contentFormat: ['markdown', 'plaintext'] },
        definition: { linkSupport: false },
        references: { dynamicRegistration: false },
        documentSymbol: { hierarchicalDocumentSymbolSupport: true },
        formatting: { dynamicRegistration: false },
        rangeFormatting: { dynamicRegistration: false },
        onTypeFormatting: { dynamicRegistration: false },
        documentHighlight: { dynamicRegistration: false },
        foldingRange: { dynamicRegistration: false },
        rename: { dynamicRegistration: false, prepareSupport: true }
      }
    }
  }).then((result) => {
    if (result) {
      sendLspNotification('initialized', {});
    }
    return result;
  });

  return initializedPromise;
}

function notifyOpenDocument(doc) {
  if (!isSyncedDocument(doc)) return;
  const languageId = resolveSyncedLanguageId(doc) || doc.languageId;
  sendLspNotification('textDocument/didOpen', {
    textDocument: {
      uri: doc.uri.toString(),
      languageId,
      version: typeof doc.version === 'number' ? doc.version : 1,
      text: typeof doc.getText === 'function' ? doc.getText() : ''
    }
  });
}

async function provideCompletionsFor(vscode, document, position) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/completion', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character }
  });
  if (!Array.isArray(result) || result.length === 0) return [];
  return result.map((item) => {
    const ci = new vscode.CompletionItem(item.label, mapCompletionKind(vscode, item.kind));
    ci.detail = item.detail;
    if (item.documentation) ci.documentation = new vscode.MarkdownString(item.documentation);
    if (item.insertText) ci.insertText = item.insertText;
    if (item.filterText) ci.filterText = item.filterText;
    if (item.sortText) ci.sortText = item.sortText;
    if (Array.isArray(item.additionalTextEdits) && item.additionalTextEdits.length > 0 && vscode.TextEdit) {
      ci.additionalTextEdits = item.additionalTextEdits.map((te) =>
        typeof vscode.TextEdit.replace === 'function'
          ? vscode.TextEdit.replace(mapLspRangeToVscode(vscode, te.range), te.newText)
          : new vscode.TextEdit(mapLspRangeToVscode(vscode, te.range), te.newText)
      );
    }
    return ci;
  });
}

async function provideCodeActionsFor(vscode, document, range) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/codeAction', {
    textDocument: { uri: document.uri.toString() },
    range: {
      start: { line: range.start.line, character: range.start.character },
      end: { line: range.end.line, character: range.end.character }
    },
    context: { diagnostics: [] }
  });
  if (!Array.isArray(result) || result.length === 0) return [];
  return result.map((act) => {
    const kind = act.kind === 'source.organizeImports'
      ? (vscode.CodeActionKind?.SourceOrganizeImports || act.kind)
      : (vscode.CodeActionKind?.QuickFix || act.kind || 'quickfix');
    const ca = typeof vscode.CodeAction === 'function'
      ? new vscode.CodeAction(act.title, kind)
      : { title: act.title, kind };
    ca.isPreferred = Boolean(act.isPreferred);
    if (act.edit && act.edit.changes && typeof vscode.WorkspaceEdit === 'function') {
      const we = new vscode.WorkspaceEdit();
      for (const [uriStr, edits] of Object.entries(act.edit.changes)) {
        const targetUri = vscode.Uri.parse(uriStr);
        for (const te of edits || []) {
          we.replace(targetUri, mapLspRangeToVscode(vscode, te.range), te.newText);
        }
      }
      ca.edit = we;
    } else if (act.edit) {
      ca.edit = act.edit;
    }
    return ca;
  });
}

async function provideSignatureHelpFor(vscode, document, position) {
  if (!isSyncedDocument(document)) return null;
  const result = await sendLspRequest('textDocument/signatureHelp', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character }
  });
  if (!result || !Array.isArray(result.signatures) || result.signatures.length === 0) return null;
  if (typeof vscode.SignatureHelp !== 'function' || typeof vscode.SignatureInformation !== 'function') {
    return result;
  }
  const sh = new vscode.SignatureHelp();
  sh.activeSignature = result.activeSignature || 0;
  sh.activeParameter = result.activeParameter || 0;
  sh.signatures = result.signatures.map((sig) => {
    const si = new vscode.SignatureInformation(
      sig.label,
      sig.documentation ? new vscode.MarkdownString(sig.documentation) : undefined
    );
    if (Array.isArray(sig.parameters) && typeof vscode.ParameterInformation === 'function') {
      si.parameters = sig.parameters.map((p) => new vscode.ParameterInformation(p.label, p.documentation));
    }
    return si;
  });
  return sh;
}

async function provideHoverFor(vscode, document, position) {
  if (!isSyncedDocument(document)) return null;
  const result = await sendLspRequest('textDocument/hover', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character }
  });
  if (!result || !result.contents) return null;
  const markdown = typeof result.contents === 'string'
    ? result.contents
    : (result.contents.value || '');
  if (!markdown) return null;
  const range = result.range ? mapLspRangeToVscode(vscode, result.range) : undefined;
  return new vscode.Hover(new vscode.MarkdownString(markdown), range);
}

async function provideDefinitionFor(vscode, document, position) {
  if (!isSyncedDocument(document)) return null;
  const result = await sendLspRequest('textDocument/definition', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character }
  });
  if (!result) return null;
  const locations = Array.isArray(result) ? result : [result];
  const mapped = locations
    .filter((loc) => loc && loc.uri && loc.range)
    .map((loc) => new vscode.Location(vscode.Uri.parse(loc.uri), mapLspRangeToVscode(vscode, loc.range)));
  return mapped.length > 0 ? mapped : null;
}

async function provideReferencesFor(vscode, document, position, refContext) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/references', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character },
    context: { includeDeclaration: refContext ? Boolean(refContext.includeDeclaration) : true }
  });
  if (!Array.isArray(result) || result.length === 0) return [];
  return result
    .filter((loc) => loc && loc.uri && loc.range)
    .map((loc) => new vscode.Location(vscode.Uri.parse(loc.uri), mapLspRangeToVscode(vscode, loc.range)));
}

function mapLspTextEdits(vscode, edits) {
  if (!Array.isArray(edits) || edits.length === 0) return [];
  return edits
    .filter((te) => te && te.range && typeof te.newText === 'string')
    .map((te) =>
      vscode.TextEdit && typeof vscode.TextEdit.replace === 'function'
        ? vscode.TextEdit.replace(mapLspRangeToVscode(vscode, te.range), te.newText)
        : (typeof vscode.TextEdit === 'function'
            ? new vscode.TextEdit(mapLspRangeToVscode(vscode, te.range), te.newText)
            : { range: mapLspRangeToVscode(vscode, te.range), newText: te.newText })
    );
}

function mapFormattingOptions(options) {
  return {
    tabSize: typeof options?.tabSize === 'number' && options.tabSize > 0 ? options.tabSize : 4,
    insertSpaces: options?.insertSpaces !== false
  };
}

async function provideDocumentFormattingFor(vscode, document, options) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/formatting', {
    textDocument: { uri: document.uri.toString() },
    options: mapFormattingOptions(options)
  });
  return mapLspTextEdits(vscode, result);
}

async function provideDocumentRangeFormattingFor(vscode, document, range, options) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/rangeFormatting', {
    textDocument: { uri: document.uri.toString() },
    range: {
      start: { line: range.start.line, character: range.start.character },
      end: { line: range.end.line, character: range.end.character }
    },
    options: mapFormattingOptions(options)
  });
  return mapLspTextEdits(vscode, result);
}

async function provideOnTypeFormattingFor(vscode, document, position, ch, options) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/onTypeFormatting', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character },
    ch: typeof ch === 'string' ? ch : '',
    options: mapFormattingOptions(options)
  });
  return mapLspTextEdits(vscode, result);
}

async function provideDocumentHighlightsFor(vscode, document, position) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/documentHighlight', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character }
  });
  if (!Array.isArray(result) || result.length === 0) return [];
  return result
    .filter((h) => h && h.range)
    .map((h) => {
      const range = mapLspRangeToVscode(vscode, h.range);
      if (typeof vscode.DocumentHighlight === 'function') {
        const kind = h.kind === 3
          ? vscode.DocumentHighlightKind?.Write
          : h.kind === 2
            ? vscode.DocumentHighlightKind?.Read
            : vscode.DocumentHighlightKind?.Text;
        return new vscode.DocumentHighlight(range, kind);
      }
      return { range, kind: h.kind || 1 };
    });
}

async function provideFoldingRangesFor(vscode, document) {
  if (!isSyncedDocument(document)) return [];
  const result = await sendLspRequest('textDocument/foldingRange', {
    textDocument: { uri: document.uri.toString() }
  });
  if (!Array.isArray(result) || result.length === 0) return [];
  return result
    .filter((f) => f && typeof f.startLine === 'number' && typeof f.endLine === 'number')
    .map((f) => {
      if (typeof vscode.FoldingRange === 'function') {
        const kind = f.kind === 'comment'
          ? vscode.FoldingRangeKind?.Comment
          : f.kind === 'imports'
            ? vscode.FoldingRangeKind?.Imports
            : f.kind === 'region'
              ? vscode.FoldingRangeKind?.Region
              : undefined;
        return new vscode.FoldingRange(f.startLine, f.endLine, kind);
      }
      return f;
    });
}

async function prepareRenameFor(vscode, document, position) {
  if (!isSyncedDocument(document)) return null;
  const result = await sendLspRequest('textDocument/prepareRename', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character }
  });
  if (!result || !result.range) return null;
  return {
    range: mapLspRangeToVscode(vscode, result.range),
    placeholder: result.placeholder || ''
  };
}

async function provideRenameEditsFor(vscode, document, position, newName) {
  if (!isSyncedDocument(document)) return null;
  const result = await sendLspRequest('textDocument/rename', {
    textDocument: { uri: document.uri.toString() },
    position: { line: position.line, character: position.character },
    newName
  });
  if (!result || !result.changes) return null;
  if (typeof vscode.WorkspaceEdit === 'function') {
    const we = new vscode.WorkspaceEdit();
    for (const [uriStr, edits] of Object.entries(result.changes)) {
      const targetUri = vscode.Uri.parse(uriStr);
      for (const te of edits || []) {
        we.replace(targetUri, mapLspRangeToVscode(vscode, te.range), te.newText);
      }
    }
    return we;
  }
  return result;
}

function activate(context, vscodeOverride) {
  activeVscode = vscodeOverride || null;
  const vscode = getVscode();

  projectedDocuments.clear();
  virtualToProjectedUri.clear();
  projectedDocEmitter = null;

  diagnosticsCollection = vscode.languages.createDiagnosticCollection('wowui');
  context.subscriptions.push(diagnosticsCollection);

  if (
    typeof vscode.workspace.registerTextDocumentContentProvider === 'function' &&
    typeof vscode.EventEmitter === 'function'
  ) {
    projectedDocEmitter = new vscode.EventEmitter();
    context.subscriptions.push(
      projectedDocEmitter,
      vscode.workspace.registerTextDocumentContentProvider(PROJECTED_SCHEME, {
        onDidChange: projectedDocEmitter.event,
        provideTextDocumentContent(uri) {
          const entry = getProjectedDocument(uri);
          return entry && typeof entry.code === 'string' ? entry.code : '';
        }
      })
    );
  }

  const initReady = startLanguageServer(context).then((result) => {
    if (result && Array.isArray(vscode.workspace.textDocuments)) {
      for (const openDoc of vscode.workspace.textDocuments) {
        notifyOpenDocument(openDoc);
      }
    }
    return result;
  });

  const folders = vscode.workspace.workspaceFolders || [];
  const previewWorkspaceRoot = folders[0]?.uri?.fsPath || path.resolve(context.extensionPath, '..', '..');
  previewController = new WowUiPreviewController(getVscode, context.extensionPath, previewWorkspaceRoot);

  if (typeof vscode.workspace.createFileSystemWatcher === 'function') {
    const watcher = vscode.workspace.createFileSystemWatcher(WATCHED_FILES_GLOB);
    if (watcher) {
      context.subscriptions.push(watcher);
      if (typeof watcher.onDidCreate === 'function') {
        context.subscriptions.push(
          watcher.onDidCreate((uri) => {
            if (isWatchedUri(uri)) notifyWatchedFiles([{ uri: uri.toString(), type: 1 }]);
          })
        );
      }
      if (typeof watcher.onDidChange === 'function') {
        context.subscriptions.push(
          watcher.onDidChange((uri) => {
            if (isWatchedUri(uri)) notifyWatchedFiles([{ uri: uri.toString(), type: 2 }]);
          })
        );
      }
      if (typeof watcher.onDidDelete === 'function') {
        context.subscriptions.push(
          watcher.onDidDelete((uri) => {
            if (isWatchedUri(uri)) notifyWatchedFiles([{ uri: uri.toString(), type: 3 }]);
          })
        );
      }
    }
  }

  if (typeof vscode.workspace.onDidRenameFiles === 'function') {
    context.subscriptions.push(
      vscode.workspace.onDidRenameFiles((evt) => {
        if (!evt || !Array.isArray(evt.files)) return;
        const changes = [];
        for (const pair of evt.files) {
          if (pair?.oldUri && isWatchedUri(pair.oldUri)) {
            changes.push({ uri: pair.oldUri.toString(), type: 3 });
          }
          if (pair?.newUri && isWatchedUri(pair.newUri)) {
            changes.push({ uri: pair.newUri.toString(), type: 1 });
          }
        }
        notifyWatchedFiles(changes);
      })
    );
  }

  context.subscriptions.push(
    vscode.workspace.onDidOpenTextDocument((doc) => {
      notifyOpenDocument(doc);
    }),
    vscode.workspace.onDidChangeTextDocument((evt) => {
      if (evt && evt.document && isSyncedDocument(evt.document)) {
        sendLspNotification('textDocument/didChange', {
          textDocument: {
            uri: evt.document.uri.toString(),
            version: evt.document.version
          },
          contentChanges: mapContentChanges(evt)
        });
        if (previewController) {
          previewController.onDocumentChanged(evt.document);
        }
      }
    }),
    vscode.workspace.onDidSaveTextDocument((doc) => {
      if (isSyncedDocument(doc)) {
        sendLspNotification('textDocument/didSave', {
          textDocument: { uri: doc.uri.toString() },
          text: doc.getText()
        });
        if (previewController) {
          previewController.onDocumentSaved(doc);
        }
      }
    }),
    ...(typeof vscode.window?.onDidChangeActiveTextEditor === 'function'
      ? [
          vscode.window.onDidChangeActiveTextEditor((editor) => {
            if (previewController) {
              previewController.onActiveEditorChanged(editor);
            }
          })
        ]
      : []),
    ...(typeof vscode.window?.onDidChangeActiveColorTheme === 'function'
      ? [
          vscode.window.onDidChangeActiveColorTheme((colorTheme) => {
            if (previewController) {
              previewController.onColorThemeChanged(colorTheme);
            }
          })
        ]
      : []),
    vscode.workspace.onDidCloseTextDocument((doc) => {
      if (isSyncedDocument(doc)) {
        sendLspNotification('textDocument/didClose', {
          textDocument: { uri: doc.uri.toString() }
        });
        if (diagnosticsCollection) {
          diagnosticsCollection.delete(doc.uri);
        }
      }
    }),
    // Primary .wowui language providers
    vscode.languages.registerCompletionItemProvider('wowui', {
      provideCompletionItems(document, position) {
        return provideCompletionsFor(vscode, document, position);
      }
    }, '.', '<', '@', ':', '{', ' ', '"', '=', '/'),
    ...(typeof vscode.languages.registerCodeActionsProvider === 'function'
      ? [
          vscode.languages.registerCodeActionsProvider('wowui', {
            provideCodeActions(document, range) {
              return provideCodeActionsFor(vscode, document, range);
            }
          })
        ]
      : []),
    ...(typeof vscode.languages.registerSignatureHelpProvider === 'function'
      ? [
          vscode.languages.registerSignatureHelpProvider('wowui', {
            provideSignatureHelp(document, position) {
              return provideSignatureHelpFor(vscode, document, position);
            }
          }, '(', ',')
        ]
      : []),
    vscode.languages.registerHoverProvider('wowui', {
      provideHover(document, position) {
        return provideHoverFor(vscode, document, position);
      }
    }),
    vscode.languages.registerDefinitionProvider('wowui', {
      provideDefinition(document, position) {
        return provideDefinitionFor(vscode, document, position);
      }
    }),
    ...(typeof vscode.languages.registerDocumentFormattingEditProvider === 'function'
      ? [
          vscode.languages.registerDocumentFormattingEditProvider('wowui', {
            provideDocumentFormattingEdits(document, options) {
              return provideDocumentFormattingFor(vscode, document, options);
            }
          })
        ]
      : []),
    ...(typeof vscode.languages.registerDocumentRangeFormattingEditProvider === 'function'
      ? [
          vscode.languages.registerDocumentRangeFormattingEditProvider('wowui', {
            provideDocumentRangeFormattingEdits(document, range, options) {
              return provideDocumentRangeFormattingFor(vscode, document, range, options);
            }
          })
        ]
      : []),
    ...(typeof vscode.languages.registerOnTypeFormattingEditProvider === 'function'
      ? [
          vscode.languages.registerOnTypeFormattingEditProvider('wowui', {
            provideOnTypeFormattingEdits(document, position, ch, options) {
              return provideOnTypeFormattingFor(vscode, document, position, ch, options);
            }
          }, ';', '}', '\n')
        ]
      : []),
    ...(typeof vscode.languages.registerDocumentHighlightProvider === 'function'
      ? [
          vscode.languages.registerDocumentHighlightProvider('wowui', {
            provideDocumentHighlights(document, position) {
              return provideDocumentHighlightsFor(vscode, document, position);
            }
          })
        ]
      : []),
    ...(typeof vscode.languages.registerFoldingRangeProvider === 'function'
      ? [
          vscode.languages.registerFoldingRangeProvider('wowui', {
            provideFoldingRanges(document) {
              return provideFoldingRangesFor(vscode, document);
            }
          })
        ]
      : []),
    ...(typeof vscode.languages.registerRenameProvider === 'function'
      ? [
          vscode.languages.registerRenameProvider('wowui', {
            prepareRename(document, position) {
              return prepareRenameFor(vscode, document, position);
            },
            provideRenameEdits(document, position, newName) {
              return provideRenameEditsFor(vscode, document, position, newName);
            }
          })
        ]
      : []),
    // Non-intrusive C# <-> .wowui interop bridge (returns null / [] for non-WowUI symbols so Roslyn stays in control)
    vscode.languages.registerCompletionItemProvider('csharp', {
      provideCompletionItems(document, position) {
        return provideCompletionsFor(vscode, document, position);
      }
    }, ' ', '{', ',', '\n'),
    vscode.languages.registerHoverProvider('csharp', {
      provideHover(document, position) {
        return provideHoverFor(vscode, document, position);
      }
    }),
    vscode.languages.registerDefinitionProvider('csharp', {
      provideDefinition(document, position) {
        return provideDefinitionFor(vscode, document, position);
      }
    }),
    // Non-intrusive external CSS / LESS bridge (server only responds for stylesheets imported by .wowui components)
    vscode.languages.registerCompletionItemProvider(['css', 'less'], {
      provideCompletionItems(document, position) {
        return provideCompletionsFor(vscode, document, position);
      }
    }, '.', '{'),
    vscode.languages.registerHoverProvider(['css', 'less'], {
      provideHover(document, position) {
        return provideHoverFor(vscode, document, position);
      }
    }),
    // Cross-language Find All References (.wowui <-> .cs)
    ...(typeof vscode.languages.registerReferenceProvider === 'function'
      ? [
          vscode.languages.registerReferenceProvider(['wowui', 'csharp'], {
            provideReferences(document, position, refContext) {
              return provideReferencesFor(vscode, document, position, refContext);
            }
          })
        ]
      : []),
    // DocumentSymbol & SemanticTokens stay strictly scoped to .wowui (never hijack global C#/CSS/LESS/SVG editors)
    vscode.languages.registerDocumentSymbolProvider('wowui', {
      async provideDocumentSymbols(document) {
        const result = await sendLspRequest('textDocument/documentSymbol', {
          textDocument: { uri: document.uri.toString() }
        });
        if (!Array.isArray(result)) return [];
        return result.map((sym) => mapDocumentSymbol(vscode, sym));
      }
    }),
    ...(typeof vscode.languages.registerDocumentSemanticTokensProvider === 'function' &&
      typeof vscode.SemanticTokensLegend === 'function' &&
      typeof vscode.SemanticTokens === 'function'
      ? [
          vscode.languages.registerDocumentSemanticTokensProvider(
            'wowui',
            {
              async provideDocumentSemanticTokens(document) {
                const result = await sendLspRequest('textDocument/semanticTokens/full', {
                  textDocument: { uri: document.uri.toString() }
                });
                const data = result && Array.isArray(result.data) ? new Uint32Array(result.data) : new Uint32Array(0);
                return new vscode.SemanticTokens(data);
              }
            },
            new vscode.SemanticTokensLegend(
              [
                'namespace', 'type', 'class', 'struct', 'interface', 'enum',
                'parameter', 'variable', 'property', 'method', 'function',
                'keyword', 'comment', 'string', 'number', 'operator', 'macro'
              ],
              ['declaration', 'readonly', 'static']
            )
          )
        ]
      : []),
    vscode.commands.registerCommand('wowui.openPreviewToSide', async () => {
      const editor = vscode.window?.activeTextEditor;
      if (!editor || !previewController) return null;
      return previewController.openPreview(editor.document, { beside: true });
    }),
    vscode.commands.registerCommand('wowui.openPreviewBelow', async () => {
      const editor = vscode.window?.activeTextEditor;
      if (!editor || !previewController) return null;
      return previewController.openPreviewBelow(editor.document);
    }),
    vscode.commands.registerCommand('wowui.openPreview', async () => {
      const editor = vscode.window?.activeTextEditor;
      if (!editor || !previewController) return null;
      return previewController.openPreview(editor.document, { beside: false });
    }),
    vscode.commands.registerCommand('wowui.togglePreviewSplitLayout', async () => {
      if (!previewController) return false;
      return previewController.toggleSplitLayout();
    }),
    vscode.commands.registerCommand('wowui.closePreview', () => {
      if (!previewController) return false;
      return previewController.closePreview();
    }),
    vscode.commands.registerCommand('wowui.openDevTools', () => {
      const url = vscode.workspace.getConfiguration('wowui').get('devtools.url') || 'http://127.0.0.1:9229/';
      vscode.env.openExternal(vscode.Uri.parse(url));
    }),
    vscode.commands.registerCommand('wowui.showProjectedCSharp', async () => {
      const editor = vscode.window?.activeTextEditor;
      if (!editor || editor.document.languageId !== 'wowui') return;
      const result = await sendLspRequest('wowui/projectedDocument', {
        textDocument: { uri: editor.document.uri.toString() }
      });
      if (!result || !result.code) return;
      if (result.projectedUri) {
        const virtualUriStr = toVirtualProjectedUriString(result.projectedUri);
        projectedDocuments.set(result.projectedUri, result);
        virtualToProjectedUri.set(virtualUriStr, result.projectedUri);
        if (projectedDocEmitter && virtualUriStr) {
          const virtualUri = vscode.Uri.parse(virtualUriStr);
          projectedDocEmitter.fire(virtualUri);
          const doc = await vscode.workspace.openTextDocument(virtualUri);
          await vscode.window.showTextDocument(doc, { preview: true });
          return;
        }
      }
      const doc = await vscode.workspace.openTextDocument({ language: 'csharp', content: result.code });
      await vscode.window.showTextDocument(doc, { preview: true });
    })
  );

  return initReady;
}

async function deactivate() {
  if (previewController) {
    try {
      await previewController.dispose();
    } catch {
      // Ignore preview cleanup errors during deactivation.
    }
    previewController = null;
  }
  const proc = lspProcess;
  if (proc) {
    let exited = proc.exitCode !== null || proc.signalCode !== null;
    let resolveExit = null;
    const onProcDone = () => {
      exited = true;
      if (resolveExit) {
        const r = resolveExit;
        resolveExit = null;
        r();
      }
    };
    proc.once('exit', onProcDone);
    proc.once('close', onProcDone);
    proc.once('error', onProcDone);

    try {
      let shutdownTimer = null;
      await Promise.race([
        sendLspRequest('shutdown', null),
        new Promise((resolve) => {
          shutdownTimer = setTimeout(resolve, 500);
        })
      ]);
      if (shutdownTimer) clearTimeout(shutdownTimer);
      sendLspNotification('exit', null);
      if (proc.stdin && !proc.stdin.destroyed) {
        try {
          proc.stdin.end();
        } catch {
          // Ignore stdin close errors
        }
      }
    } catch {
      // Ignore shutdown transport errors
    }

    if (!exited && proc.exitCode === null && proc.signalCode === null) {
      try {
        proc.kill();
      } catch {
        // Ignore already exited process
      }
    }

    if (!exited && proc.exitCode === null && proc.signalCode === null) {
      await new Promise((resolve) => {
        const timer = setTimeout(() => {
          if (resolveExit) {
            resolveExit = null;
            resolve();
          }
        }, 1500);
        resolveExit = () => {
          clearTimeout(timer);
          resolve();
        };
      });
    }

    proc.removeListener('exit', onProcDone);
    proc.removeListener('close', onProcDone);
    proc.removeListener('error', onProcDone);
    if (lspProcess === proc) {
      lspProcess = null;
    }
  }
  settleAllPending(null);
  projectedDocuments.clear();
  virtualToProjectedUri.clear();
  projectedDocEmitter = null;
  diagnosticsCollection = null;
  rxBuffer = Buffer.alloc(0);
  initializedPromise = null;
  activeVscode = null;
}

module.exports = {
  activate,
  deactivate,
  mapContentChanges,
  mapCompletionKind,
  mapSymbolKind,
  mapDocumentSymbol,
  resolveServerLaunchSpec,
  isSyncedDocument,
  isWatchedUri,
  WATCHED_FILES_GLOB,
  getProjectedDocument,
  toVirtualProjectedUriString,
  resolvePreviewHostLaunchSpec,
  PreviewHostClient,
  WowUiPreviewController,
  buildPreviewWebviewHtml,
  getPreviewController: () => previewController
};
