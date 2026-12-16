// Zero-dependency VS Code extension for WowUI (.wowui).
// Connects directly to the shared Native AOT .NET 11 Language Server (wowui-lsp --stdio)
// for real-time diagnostics, Design Token / tag / directive completions, and hover docs.
const vscode = require('vscode');
const cp = require('child_process');
const path = require('path');

let lspProcess = null;
let nextRequestId = 1;
const pendingRequests = new Map();
let diagnosticsCollection = null;
let rxBuffer = Buffer.alloc(0);

function sendLspMessage(payload) {
  if (!lspProcess || !lspProcess.stdin.writable) return;
  const body = Buffer.from(JSON.stringify(payload), 'utf8');
  const header = Buffer.from(`Content-Length: ${body.length}\r\n\r\n`, 'ascii');
  lspProcess.stdin.write(Buffer.concat([header, body]));
}

function sendLspRequest(method, params) {
  return new Promise((resolve) => {
    const id = nextRequestId++;
    pendingRequests.set(id, resolve);
    sendLspMessage({ jsonrpc: '2.0', id, method, params });
  });
}

function sendLspNotification(method, params) {
  sendLspMessage({ jsonrpc: '2.0', method, params });
}

function handleLspChunk(chunk) {
  rxBuffer = Buffer.concat([rxBuffer, chunk]);
  while (true) {
    const headerEnd = rxBuffer.indexOf('\r\n\r\n');
    if (headerEnd < 0) return;
    const header = rxBuffer.slice(0, headerEnd).toString('ascii');
    const match = /Content-Length:\s*(\d+)/i.exec(header);
    if (!match) return;
    const length = parseInt(match[1], 10);
    const bodyStart = headerEnd + 4;
    if (rxBuffer.length < bodyStart + length) return;

    const jsonText = rxBuffer.slice(bodyStart, bodyStart + length).toString('utf8');
    rxBuffer = rxBuffer.slice(bodyStart + length);

    try {
      const msg = JSON.parse(jsonText);
      if (msg.id !== undefined && pendingRequests.has(msg.id)) {
        const resolver = pendingRequests.get(msg.id);
        pendingRequests.delete(msg.id);
        resolver(msg.result);
      } else if (msg.method === 'textDocument/publishDiagnostics' && diagnosticsCollection) {
        const uri = vscode.Uri.parse(msg.params.uri);
        const items = (msg.params.diagnostics || []).map((d) => {
          const range = new vscode.Range(
            d.range.start.line, d.range.start.character,
            d.range.end.line, d.range.end.character
          );
          const sev = d.severity === 1 ? vscode.DiagnosticSeverity.Error
            : d.severity === 2 ? vscode.DiagnosticSeverity.Warning
            : vscode.DiagnosticSeverity.Information;
          const diag = new vscode.Diagnostic(range, d.message, sev);
          diag.code = d.code;
          diag.source = 'wowui';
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
  const cfg = vscode.workspace.getConfiguration('wowui');
  const configuredPath = cfg.get('lsp.serverPath');
  const workspaceRoot = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath || path.resolve(context.extensionPath, '..', '..');

  if (configuredPath) {
    lspProcess = cp.spawn(configuredPath, ['--stdio'], { cwd: workspaceRoot });
  } else {
    const projectPath = path.join(workspaceRoot, 'src', 'WowUI.LanguageServer', 'WowUI.LanguageServer.csproj');
    lspProcess = cp.spawn('dotnet', ['run', '--project', projectPath, '--', '--stdio'], { cwd: workspaceRoot });
  }

  lspProcess.stdout.on('data', handleLspChunk);
  sendLspRequest('initialize', { processId: process.pid, rootUri: null, capabilities: {} });
}

function activate(context) {
  diagnosticsCollection = vscode.languages.createDiagnosticCollection('wowui');
  context.subscriptions.push(diagnosticsCollection);

  startLanguageServer(context);

  context.subscriptions.push(
    vscode.workspace.onDidOpenTextDocument((doc) => {
      if (doc.languageId === 'wowui') {
        sendLspNotification('textDocument/didOpen', {
          textDocument: { uri: doc.uri.toString(), languageId: 'wowui', version: doc.version, text: doc.getText() }
        });
      }
    }),
    vscode.workspace.onDidChangeTextDocument((evt) => {
      if (evt.document.languageId === 'wowui') {
        sendLspNotification('textDocument/didChange', {
          textDocument: { uri: evt.document.uri.toString(), version: evt.document.version },
          contentChanges: [{ text: evt.document.getText() }]
        });
      }
    }),
    vscode.languages.registerCompletionItemProvider('wowui', {
      async provideCompletionItems(document, position) {
        const result = await sendLspRequest('textDocument/completion', {
          textDocument: { uri: document.uri.toString() },
          position: { line: position.line, character: position.character }
        });
        return (result || []).map((item) => {
          const ci = new vscode.CompletionItem(item.label, item.kind || vscode.CompletionItemKind.Property);
          ci.detail = item.detail;
          if (item.insertText) ci.insertText = item.insertText;
          return ci;
        });
      }
    }, '.', '<', '@', ':', '{'),
    vscode.languages.registerHoverProvider('wowui', {
      async provideHover(document, position) {
        const result = await sendLspRequest('textDocument/hover', {
          textDocument: { uri: document.uri.toString() },
          position: { line: position.line, character: position.character }
        });
        if (!result || !result.contents) return null;
        return new vscode.Hover(new vscode.MarkdownString(result.contents.value || ''));
      }
    }),
    vscode.commands.registerCommand('wowui.openDevTools', () => {
      const url = vscode.workspace.getConfiguration('wowui').get('devtools.url') || 'http://127.0.0.1:9229/';
      vscode.env.openExternal(vscode.Uri.parse(url));
    })
  );
}

function deactivate() {
  if (lspProcess) {
    sendLspNotification('exit', {});
    lspProcess.kill();
    lspProcess = null;
  }
}

module.exports = { activate, deactivate };
