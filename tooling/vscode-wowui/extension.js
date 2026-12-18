// Zero-dependency VS Code extension for WowUI (.wowui).
// Connects directly to the shared Native AOT .NET 11 Language Server (wowui-lsp --stdio)
// supporting LSP v2 incremental sync (textDocumentSync: 2), compiler-metadata completions,
// hover docs, Go-to-Definition, hierarchical DocumentSymbol outline, and virtual C# projection.
const cp = require('child_process');
const fs = require('fs');
const path = require('path');

let lspProcess = null;
let nextRequestId = 1;
const pendingRequests = new Map();
let diagnosticsCollection = null;
let rxBuffer = Buffer.alloc(0);
let initializedPromise = null;
let activeVscode = null;

function getVscode() {
  if (activeVscode) return activeVscode;
  return require('vscode');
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
      if (msg.id !== undefined && pendingRequests.has(msg.id)) {
        const resolver = pendingRequests.get(msg.id);
        pendingRequests.delete(msg.id);
        resolver(msg.error ? null : msg.result);
      } else if (msg.method === 'textDocument/publishDiagnostics' && diagnosticsCollection) {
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
      }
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
      textDocument: {
        synchronization: { dynamicRegistration: false, didSave: true },
        completion: { completionItem: { snippetSupport: false } },
        hover: { contentFormat: ['markdown', 'plaintext'] },
        definition: { linkSupport: false },
        documentSymbol: { hierarchicalDocumentSymbolSupport: true }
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
  if (!doc || doc.languageId !== 'wowui') return;
  sendLspNotification('textDocument/didOpen', {
    textDocument: {
      uri: doc.uri.toString(),
      languageId: 'wowui',
      version: doc.version,
      text: doc.getText()
    }
  });
}

function activate(context, vscodeOverride) {
  activeVscode = vscodeOverride || null;
  const vscode = getVscode();

  diagnosticsCollection = vscode.languages.createDiagnosticCollection('wowui');
  context.subscriptions.push(diagnosticsCollection);

  const initReady = startLanguageServer(context);
  initReady.then(() => {
    if (Array.isArray(vscode.workspace.textDocuments)) {
      for (const openDoc of vscode.workspace.textDocuments) {
        notifyOpenDocument(openDoc);
      }
    }
  });

  context.subscriptions.push(
    vscode.workspace.onDidOpenTextDocument((doc) => {
      notifyOpenDocument(doc);
    }),
    vscode.workspace.onDidChangeTextDocument((evt) => {
      if (evt.document.languageId === 'wowui') {
        sendLspNotification('textDocument/didChange', {
          textDocument: {
            uri: evt.document.uri.toString(),
            version: evt.document.version
          },
          contentChanges: mapContentChanges(evt)
        });
      }
    }),
    vscode.workspace.onDidSaveTextDocument((doc) => {
      if (doc.languageId === 'wowui') {
        sendLspNotification('textDocument/didSave', {
          textDocument: { uri: doc.uri.toString() },
          text: doc.getText()
        });
      }
    }),
    vscode.workspace.onDidCloseTextDocument((doc) => {
      if (doc.languageId === 'wowui') {
        sendLspNotification('textDocument/didClose', {
          textDocument: { uri: doc.uri.toString() }
        });
        diagnosticsCollection.delete(doc.uri);
      }
    }),
    vscode.languages.registerCompletionItemProvider('wowui', {
      async provideCompletionItems(document, position) {
        const result = await sendLspRequest('textDocument/completion', {
          textDocument: { uri: document.uri.toString() },
          position: { line: position.line, character: position.character }
        });
        return (result || []).map((item) => {
          const ci = new vscode.CompletionItem(item.label, mapCompletionKind(vscode, item.kind));
          ci.detail = item.detail;
          if (item.documentation) ci.documentation = new vscode.MarkdownString(item.documentation);
          if (item.insertText) ci.insertText = item.insertText;
          if (item.filterText) ci.filterText = item.filterText;
          if (item.sortText) ci.sortText = item.sortText;
          return ci;
        });
      }
    }, '.', '<', '@', ':', '{', ' ', '"'),
    vscode.languages.registerHoverProvider('wowui', {
      async provideHover(document, position) {
        const result = await sendLspRequest('textDocument/hover', {
          textDocument: { uri: document.uri.toString() },
          position: { line: position.line, character: position.character }
        });
        if (!result || !result.contents) return null;
        const markdown = typeof result.contents === 'string'
          ? result.contents
          : (result.contents.value || '');
        const range = result.range ? mapLspRangeToVscode(vscode, result.range) : undefined;
        return new vscode.Hover(new vscode.MarkdownString(markdown), range);
      }
    }),
    vscode.languages.registerDefinitionProvider('wowui', {
      async provideDefinition(document, position) {
        const result = await sendLspRequest('textDocument/definition', {
          textDocument: { uri: document.uri.toString() },
          position: { line: position.line, character: position.character }
        });
        if (!result) return null;
        const locations = Array.isArray(result) ? result : [result];
        return locations
          .filter((loc) => loc && loc.uri && loc.range)
          .map((loc) => new vscode.Location(vscode.Uri.parse(loc.uri), mapLspRangeToVscode(vscode, loc.range)));
      }
    }),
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
      const doc = await vscode.workspace.openTextDocument({ language: 'csharp', content: result.code });
      await vscode.window.showTextDocument(doc, { preview: true });
    })
  );

  return initReady;
}

async function deactivate() {
  if (lspProcess) {
    try {
      await Promise.race([
        sendLspRequest('shutdown', null),
        new Promise((resolve) => setTimeout(resolve, 500))
      ]);
      sendLspNotification('exit', null);
    } catch {
      // Ignore shutdown transport errors
    }
    try {
      lspProcess.kill();
    } catch {
      // Ignore already exited process
    }
    lspProcess = null;
  }
  pendingRequests.clear();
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
  resolveServerLaunchSpec
};
