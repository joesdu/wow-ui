// Zero-dependency JSON-RPC 2.0 stdio client for WowUI.PreviewHost (wowui-preview-host --stdio).
// Shared cleanly by previewPanel.js and Bun automated E2E tests.
const cp = require('child_process');
const fs = require('fs');
const path = require('path');

function resolvePreviewHostLaunchSpec(extensionPath, workspaceRoot, configuredPath) {
  if (configuredPath && configuredPath.trim().length > 0) {
    const trimmed = configuredPath.trim();
    if (trimmed.toLowerCase().endsWith('.dll')) {
      return { command: 'dotnet', args: [trimmed, '--stdio'] };
    }
    return { command: trimmed, args: ['--stdio'] };
  }

  const exeName = process.platform === 'win32' ? 'wowui-preview-host.exe' : 'wowui-preview-host';
  const dllName = 'wowui-preview-host.dll';

  const candidates = [
    path.join(extensionPath, 'preview', exeName),
    path.join(extensionPath, 'preview', dllName),
    path.join(workspaceRoot, 'artifacts', 'preview-host', exeName),
    path.join(workspaceRoot, 'artifacts', 'preview-host', dllName),
    path.join(workspaceRoot, 'tooling', 'WowUI.PreviewHost', 'bin', 'Release', 'net11.0', exeName),
    path.join(workspaceRoot, 'tooling', 'WowUI.PreviewHost', 'bin', 'Release', 'net11.0', dllName),
    path.join(workspaceRoot, 'tooling', 'WowUI.PreviewHost', 'bin', 'Debug', 'net11.0', exeName),
    path.join(workspaceRoot, 'tooling', 'WowUI.PreviewHost', 'bin', 'Debug', 'net11.0', dllName)
  ];

  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      if (candidate.toLowerCase().endsWith('.dll')) {
        return { command: 'dotnet', args: [candidate, '--stdio'] };
      }
      return { command: candidate, args: ['--stdio'] };
    }
  }

  const projectPath = path.join(workspaceRoot, 'tooling', 'WowUI.PreviewHost', 'WowUI.PreviewHost.csproj');
  return {
    command: 'dotnet',
    args: ['run', '--project', projectPath, '--', '--stdio']
  };
}

class PreviewHostClient {
  constructor(launchSpec, cwd) {
    this.launchSpec = launchSpec;
    this.cwd = cwd;
    this.proc = null;
    this.nextId = 1;
    this.pending = new Map();
    this.notificationListeners = new Set();
    this.rxBuffer = Buffer.alloc(0);
    this.initPromise = null;
    this.disposed = false;
  }

  onNotification(listener) {
    this.notificationListeners.add(listener);
    return () => this.notificationListeners.delete(listener);
  }

  ensureStarted() {
    if (this.disposed) return Promise.resolve(null);
    if (this.initPromise && this.proc && this.proc.exitCode === null && !this.proc.killed) {
      return this.initPromise;
    }

    this.rxBuffer = Buffer.alloc(0);
    let child = null;
    try {
      child = cp.spawn(this.launchSpec.command, this.launchSpec.args, {
        cwd: this.cwd,
        stdio: ['pipe', 'pipe', 'pipe']
      });
    } catch {
      this.proc = null;
      this._settleAll(null);
      return Promise.resolve(null);
    }

    this.proc = child;
    const onDown = () => {
      if (this.proc === child) {
        this.proc = null;
        this.initPromise = null;
      }
      this._settleAll(null);
    };

    child.on('error', onDown);
    child.on('exit', onDown);
    if (child.stdin) child.stdin.on('error', onDown);
    if (child.stdout) {
      child.stdout.on('data', (chunk) => this._handleChunk(chunk));
      child.stdout.on('error', onDown);
    }
    if (child.stderr) {
      // Continuously drain stderr so diagnostic logs never stall the OS pipe buffer.
      child.stderr.on('data', () => {});
      child.stderr.on('error', () => {});
    }

    this.initPromise = this.request('preview/initialize', {});
    return this.initPromise;
  }

  _sendPayload(payload) {
    if (!this.proc || !this.proc.stdin || !this.proc.stdin.writable || this.proc.stdin.destroyed) {
      return false;
    }
    const body = Buffer.from(JSON.stringify(payload), 'utf8');
    const header = Buffer.from(`Content-Length: ${body.length}\r\n\r\n`, 'ascii');
    try {
      this.proc.stdin.write(Buffer.concat([header, body]));
      return true;
    } catch {
      this._settleAll(null);
      return false;
    }
  }

  request(method, params) {
    return new Promise((resolve) => {
      if (!this.proc || !this.proc.stdin || !this.proc.stdin.writable || this.proc.stdin.destroyed) {
        resolve(null);
        return;
      }
      const id = this.nextId++;
      this.pending.set(id, resolve);
      if (!this._sendPayload({ jsonrpc: '2.0', id, method, params })) {
        this.pending.delete(id);
        resolve(null);
      }
    });
  }

  notify(method, params) {
    this._sendPayload({ jsonrpc: '2.0', method, params });
  }

  _handleChunk(chunk) {
    this.rxBuffer = Buffer.concat([this.rxBuffer, Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk)]);
    while (true) {
      const headerEnd = this.rxBuffer.indexOf('\r\n\r\n');
      if (headerEnd < 0) return;
      const header = this.rxBuffer.subarray(0, headerEnd).toString('ascii');
      const match = /Content-Length:\s*(\d+)/i.exec(header);
      if (!match) {
        this.rxBuffer = this.rxBuffer.subarray(headerEnd + 4);
        continue;
      }
      const length = parseInt(match[1], 10);
      const bodyStart = headerEnd + 4;
      if (this.rxBuffer.length < bodyStart + length) return;

      const jsonText = this.rxBuffer.subarray(bodyStart, bodyStart + length).toString('utf8');
      this.rxBuffer = this.rxBuffer.subarray(bodyStart + length);

      try {
        const msg = JSON.parse(jsonText);
        if (msg.id !== undefined && this.pending.has(msg.id)) {
          const resolve = this.pending.get(msg.id);
          this.pending.delete(msg.id);
          resolve(msg.error ? null : msg.result);
        } else if (msg.method) {
          for (const listener of this.notificationListeners) {
            try {
              listener(msg.method, msg.params);
            } catch {
              // Keep notification dispatch isolated across listeners.
            }
          }
        }
      } catch {
        // Ignore malformed JSON chunk.
      }
    }
  }

  _settleAll(value) {
    for (const resolve of this.pending.values()) {
      resolve(value);
    }
    this.pending.clear();
  }

  async dispose() {
    this.disposed = true;
    const proc = this.proc;
    this.proc = null;
    this.initPromise = null;
    if (!proc) {
      this._settleAll(null);
      return;
    }

    let exited = proc.exitCode !== null || proc.signalCode !== null;
    let resolveExit = null;
    const onDone = () => {
      exited = true;
      if (resolveExit) {
        const r = resolveExit;
        resolveExit = null;
        r();
      }
    };
    proc.once('exit', onDone);
    proc.once('close', onDone);
    proc.once('error', onDone);

    try {
      let timer = null;
      await Promise.race([
        new Promise((resolve) => {
          const id = this.nextId++;
          this.pending.set(id, resolve);
          const body = Buffer.from(JSON.stringify({ jsonrpc: '2.0', id, method: 'shutdown', params: null }), 'utf8');
          const header = Buffer.from(`Content-Length: ${body.length}\r\n\r\n`, 'ascii');
          try { proc.stdin.write(Buffer.concat([header, body])); } catch { resolve(null); }
        }),
        new Promise((resolve) => { timer = setTimeout(resolve, 400); })
      ]);
      if (timer) clearTimeout(timer);
      const exitBody = Buffer.from(JSON.stringify({ jsonrpc: '2.0', method: 'exit', params: null }), 'utf8');
      const exitHeader = Buffer.from(`Content-Length: ${exitBody.length}\r\n\r\n`, 'ascii');
      try { proc.stdin.write(Buffer.concat([exitHeader, exitBody])); } catch {}
      try { proc.stdin.end(); } catch {}
    } catch {
      // Ignore shutdown transport errors.
    }

    if (!exited && proc.exitCode === null && proc.signalCode === null) {
      try { proc.kill(); } catch {}
      await new Promise((resolve) => {
        const timer = setTimeout(() => {
          if (resolveExit) { resolveExit = null; resolve(); }
        }, 1200);
        resolveExit = () => { clearTimeout(timer); resolve(); };
      });
    }

    proc.removeListener('exit', onDone);
    proc.removeListener('close', onDone);
    proc.removeListener('error', onDone);
    this._settleAll(null);
    this.notificationListeners.clear();
  }
}

module.exports = {
  resolvePreviewHostLaunchSpec,
  PreviewHostClient
};
