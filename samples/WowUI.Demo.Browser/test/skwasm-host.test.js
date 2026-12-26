import { describe, expect, test } from 'bun:test';
import {
  AriaPatchKind,
  DragDropEffect,
  DragPhase,
  KeyModifiers,
  PointerKind,
  buildSystemCssFont,
  createWowUiBrowserHost,
  createWowUiSkwasmHost,
  registerWasmImports,
} from '../../../src/WowUI.Platform.Browser/wwwroot/wowui-skwasm.js';

function createMockElement(tagName) {
  const listeners = new Map();
  const attributes = new Map();
  const children = [];

  const el = {
    tagName: tagName.toUpperCase(),
    style: {},
    value: '',
    selectionEnd: 0,
    focused: false,
    parentNode: null,
    parentElement: null,
    children,
    attributes,
    setAttribute(name, value) {
      attributes.set(name, String(value));
    },
    getAttribute(name) {
      return attributes.has(name) ? attributes.get(name) : null;
    },
    removeAttribute(name) {
      attributes.delete(name);
    },
    appendChild(child) {
      if (child.parentNode && child.parentNode !== el) {
        child.parentNode.removeChild(child);
      }
      child.parentNode = el;
      child.parentElement = el;
      if (!children.includes(child)) children.push(child);
      return child;
    },
    removeChild(child) {
      const idx = children.indexOf(child);
      if (idx >= 0) children.splice(idx, 1);
      child.parentNode = null;
      child.parentElement = null;
      return child;
    },
    focus() {
      el.focused = true;
    },
    blur() {
      el.focused = false;
    },
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, new Set());
      listeners.get(type).add(fn);
    },
    removeEventListener(type, fn) {
      listeners.get(type)?.delete(fn);
    },
    dispatchEvent(type, payload = {}) {
      const set = listeners.get(type);
      if (!set) return;
      for (const fn of [...set]) fn(payload);
    },
    listenerCount(type) {
      return listeners.get(type)?.size ?? 0;
    },
  };

  return el;
}

function createMockBrowserEnv({ enableWebGl2 = false, initialDpr = 1.5 } = {}) {
  const root = createMockElement('div');
  const doc = {
    body: root,
    createElement(tag) {
      return createMockElement(tag);
    },
  };

  const putImageDataCalls = [];
  const ctx2d = {
    createImageData(w, h) {
      return { width: w, height: h, data: new Uint8ClampedArray(w * h * 4) };
    },
    putImageData(imageData, dx, dy) {
      putImageDataCalls.push({
        dx,
        dy,
        width: imageData.width,
        height: imageData.height,
        data: new Uint8ClampedArray(imageData.data),
      });
    },
  };

  const glCalls = {
    viewports: [],
    flushes: 0,
    shadersCreated: 0,
    programsCreated: 0,
    texturesCreated: 0,
    texUploads: [],
    draws: [],
    deletedResources: 0,
  };
  const gl2 = {
    VERTEX_SHADER: 0x8B31,
    FRAGMENT_SHADER: 0x8B30,
    TEXTURE_2D: 0x0DE1,
    TEXTURE0: 0x84C0,
    RGBA: 0x1908,
    UNSIGNED_BYTE: 0x1401,
    TRIANGLES: 0x0004,
    UNPACK_FLIP_Y_WEBGL: 0x9240,
    viewport(x, y, w, h) {
      glCalls.viewports.push({ x, y, w, h });
    },
    disable() {},
    createShader(type) {
      glCalls.shadersCreated++;
      return { kind: 'shader', type };
    },
    shaderSource() {},
    compileShader() {},
    deleteShader() {},
    createProgram() {
      glCalls.programsCreated++;
      return { kind: 'program' };
    },
    attachShader() {},
    linkProgram() {},
    useProgram() {},
    getUniformLocation(_prog, name) {
      return { uniform: name };
    },
    uniform1i() {},
    createTexture() {
      glCalls.texturesCreated++;
      return { kind: 'texture' };
    },
    activeTexture() {},
    bindTexture() {},
    texParameteri() {},
    pixelStorei() {},
    texImage2D(target, level, internalFormat, width, height, border, format, type, pixels) {
      glCalls.texUploads.push({
        target,
        level,
        internalFormat,
        width,
        height,
        border,
        format,
        type,
        firstPixel: Array.from(pixels.slice(0, 4)),
      });
    },
    createVertexArray() {
      return { kind: 'vao' };
    },
    bindVertexArray() {},
    drawArrays(mode, first, count) {
      glCalls.draws.push({ mode, first, count });
    },
    deleteTexture() {
      glCalls.deletedResources++;
    },
    deleteProgram() {
      glCalls.deletedResources++;
    },
    deleteVertexArray() {
      glCalls.deletedResources++;
    },
    flush() {
      glCalls.flushes++;
    },
  };

  let canvasRect = { left: 20, top: 40, width: 960, height: 540 };
  const canvas = createMockElement('canvas');
  canvas.clientWidth = 960;
  canvas.clientHeight = 540;
  canvas.ownerDocument = doc;
  canvas.getBoundingClientRect = () => canvasRect;
  canvas.getContext = (type) => {
    if (type === 'webgl2') return enableWebGl2 ? gl2 : null;
    if (type === '2d') return ctx2d;
    return null;
  };
  root.appendChild(canvas);

  let nextRafId = 1;
  const rafQueue = new Map();
  const winListeners = new Map();
  const win = {
    devicePixelRatio: initialDpr,
    requestAnimationFrame(cb) {
      const id = nextRafId++;
      rafQueue.set(id, cb);
      return id;
    },
    cancelAnimationFrame(id) {
      rafQueue.delete(id);
    },
    addEventListener(type, fn) {
      if (!winListeners.has(type)) winListeners.set(type, new Set());
      winListeners.get(type).add(fn);
    },
    removeEventListener(type, fn) {
      winListeners.get(type)?.delete(fn);
    },
    dispatchEvent(type, payload = {}) {
      for (const fn of [...(winListeners.get(type) ?? [])]) fn(payload);
    },
    flushRaf(timestamp = 16.67) {
      const entries = [...rafQueue.entries()];
      rafQueue.clear();
      for (const [, cb] of entries) cb(timestamp);
      return entries.length;
    },
  };

  let clipboardWritten = '';
  const nav = {
    clipboard: {
      writeText(text) {
        clipboardWritten = text;
        return Promise.resolve();
      },
    },
  };

  return {
    root,
    doc,
    win,
    canvas,
    nav,
    putImageDataCalls,
    glCalls,
    rafQueue,
    setCanvasRect(next) {
      canvasRect = next;
    },
    getClipboardWritten() {
      return clipboardWritten;
    },
  };
}

describe('wowui-skwasm.js browser host runtime', () => {
  test('configures canvas HiDPI DPR sizing and handles window resize', () => {
    const env = createMockBrowserEnv({ initialDpr: 1.5 });
    const resizes = [];

    const host = createWowUiSkwasmHost(env.canvas, {
      window: env.win,
      document: env.doc,
      navigator: env.nav,
      onResize: (w, h, dpr) => resizes.push({ w, h, dpr }),
    });

    expect(env.canvas.width).toBe(1440);
    expect(env.canvas.height).toBe(810);
    expect(env.canvas.style.width).toBe('960px');
    expect(env.canvas.style.height).toBe('540px');
    expect(host.supportsWebGl2()).toBe(false);

    env.win.devicePixelRatio = 2.0;
    env.setCanvasRect({ left: 0, top: 0, width: 1280, height: 720 });
    env.win.dispatchEvent('resize');

    expect(env.canvas.width).toBe(2560);
    expect(env.canvas.height).toBe(1440);
    expect(resizes).toEqual([{ w: 1280, h: 720, dpr: 2.0 }]);

    host.dispose();
  });

  test('blits RGBA8888 pixels via 2D ImageData and supports WebGL2 present path', () => {
    const env2d = createMockBrowserEnv({ enableWebGl2: false, initialDpr: 1 });
    const host2d = createWowUiSkwasmHost(env2d.canvas, {
      window: env2d.win,
      document: env2d.doc,
      logicalWidth: 4,
      logicalHeight: 2,
      devicePixelRatio: 1,
    });

    const rgba = new Uint8Array(4 * 2 * 4);
    rgba[0] = 22;
    rgba[1] = 119;
    rgba[2] = 255;
    rgba[3] = 255;

    expect(host2d.presentRgbaPixels(rgba, 4, 2)).toBe(true);
    expect(env2d.putImageDataCalls.length).toBe(1);
    expect(env2d.putImageDataCalls[0].width).toBe(4);
    expect(env2d.putImageDataCalls[0].height).toBe(2);
    expect(Array.from(env2d.putImageDataCalls[0].data.slice(0, 4))).toEqual([22, 119, 255, 255]);
    host2d.dispose();

    const envGl = createMockBrowserEnv({ enableWebGl2: true, initialDpr: 2 });
    const hostGl = createWowUiSkwasmHost(envGl.canvas, {
      window: envGl.win,
      document: envGl.doc,
      preferWebGl2: true,
      logicalWidth: 320,
      logicalHeight: 180,
      devicePixelRatio: 2,
    });

    expect(hostGl.supportsWebGl2()).toBe(true);
    expect(hostGl.presentWebGl2Frame(640, 360)).toBe(true);
    expect(envGl.glCalls.flushes).toBe(1);
    expect(envGl.glCalls.viewports.at(-1)).toEqual({ x: 0, y: 0, w: 640, h: 360 });

    // CPU-raster fallback on a WebGL2 canvas must still upload RGBA pixels via texImage2D + fullscreen quad drawArrays
    const glRgba = new Uint8Array(2 * 2 * 4);
    glRgba.set([255, 128, 64, 255], 0);
    expect(hostGl.presentRgbaPixels(glRgba, 2, 2)).toBe(true);
    expect(envGl.glCalls.shadersCreated).toBe(2);
    expect(envGl.glCalls.programsCreated).toBe(1);
    expect(envGl.glCalls.texturesCreated).toBe(1);
    expect(envGl.glCalls.texUploads.length).toBe(1);
    expect(envGl.glCalls.texUploads[0].width).toBe(2);
    expect(envGl.glCalls.texUploads[0].height).toBe(2);
    expect(envGl.glCalls.texUploads[0].firstPixel).toEqual([255, 128, 64, 255]);
    expect(envGl.glCalls.draws).toEqual([{ mode: 0x0004, first: 0, count: 3 }]);

    hostGl.dispose();
    expect(envGl.glCalls.deletedResources).toBe(3); // texture + program + vao
  });

  test('tracks per-token requestAnimationFrame cancellation without stalling sibling callbacks', () => {
    const env = createMockBrowserEnv();
    const calls = [];
    const host = createWowUiSkwasmHost(env.canvas, {
      window: env.win,
      document: env.doc,
      onFrame: (ts) => calls.push(['default', ts]),
    });

    // Two distinct tokens coalesce onto ONE native browser rAF
    const tokenA = host.scheduleAnimationFrame((ts) => calls.push(['A', ts]));
    const tokenB = host.scheduleAnimationFrame((ts) => calls.push(['B', ts]));
    expect(tokenA).toBeGreaterThan(0);
    expect(tokenB).toBeGreaterThan(tokenA);
    expect(env.rafQueue.size).toBe(1);

    // Cancelling tokenA must NOT cancel the native rAF while tokenB is still waiting
    host.cancelAnimationFrame(tokenA);
    expect(env.rafQueue.size).toBe(1);
    expect(env.win.flushRaf(33.3)).toBe(1);
    expect(calls).toEqual([['B', 33.3]]);

    // Cancelling the sole remaining token DOES cancel the native browser rAF
    const tokenC = host.scheduleAnimationFrame();
    expect(env.rafQueue.size).toBe(1);
    host.cancelAnimationFrame(tokenC);
    expect(env.rafQueue.size).toBe(0);
    expect(env.win.flushRaf(50.0)).toBe(0);

    // Default callback fires once when uncancelled
    const tokenD = host.scheduleAnimationFrame();
    expect(tokenD).toBeGreaterThan(tokenC);
    expect(env.win.flushRaf(66.7)).toBe(1);
    expect(calls).toEqual([['B', 33.3], ['default', 66.7]]);

    host.dispose();
  });

  test('forwards normalized Pointer, Wheel, and Keyboard events with modifier bitmasks', () => {
    const env = createMockBrowserEnv();
    const pointers = [];
    const wheels = [];
    const keys = [];

    const host = createWowUiSkwasmHost(env.canvas, {
      window: env.win,
      document: env.doc,
      onPointer: (p) => pointers.push(p),
      onWheel: (w) => wheels.push(w),
      onKey: (k) => keys.push(k),
    });

    env.canvas.dispatchEvent('pointermove', { pointerId: 1, clientX: 120, clientY: 90, shiftKey: true });
    env.canvas.dispatchEvent('pointerdown', { pointerId: 1, clientX: 120, clientY: 90, detail: 1, ctrlKey: true });
    env.canvas.dispatchEvent('pointerup', { pointerId: 1, clientX: 120, clientY: 90, detail: 2 });

    expect(pointers).toEqual([
      { kind: PointerKind.Move, pointerId: 1, logicalX: 100, logicalY: 50, clickCount: 1, modifiers: KeyModifiers.Shift },
      { kind: PointerKind.Down, pointerId: 1, logicalX: 100, logicalY: 50, clickCount: 1, modifiers: KeyModifiers.Control },
      { kind: PointerKind.Up, pointerId: 1, logicalX: 100, logicalY: 50, clickCount: 2, modifiers: KeyModifiers.None },
    ]);

    let prevented = false;
    env.canvas.dispatchEvent('wheel', {
      clientX: 70,
      clientY: 140,
      deltaX: 0,
      deltaY: 3,
      deltaMode: 1,
      preventDefault() {
        prevented = true;
      },
    });
    expect(prevented).toBe(true);
    expect(wheels).toEqual([{ logicalX: 50, logicalY: 100, deltaX: 0, deltaY: 48 }]);

    env.win.dispatchEvent('keydown', { code: 'KeyT', key: 't', ctrlKey: true, altKey: true });
    env.win.dispatchEvent('keyup', { code: 'KeyT', key: 't' });
    expect(keys).toEqual([
      { isDown: true, code: 'KeyT', key: 't', modifiers: KeyModifiers.Control | KeyModifiers.Alt },
      { isDown: false, code: 'KeyT', key: 't', modifiers: KeyModifiers.None },
    ]);

    host.dispose();
  });

  test('drives hidden <input> CJK IME compositionstart/update/end, suppresses keydown during composition, and repositions at CaretRect', () => {
    const env = createMockBrowserEnv();
    const events = [];
    const keys = [];

    const host = createWowUiSkwasmHost(env.canvas, {
      window: env.win,
      document: env.doc,
      onKey: (k) => keys.push(k),
      onImeCompositionStart: () => events.push(['start']),
      onImeCompositionUpdate: (text, caret) => events.push(['update', text, caret]),
      onImeCompositionEnd: (committed) => events.push(['end', committed]),
      onImeDirectInput: (text) => events.push(['input', text]),
    });

    host.showImeInput(80, 120, 2, 22, '');
    expect(host.imeInput.focused).toBe(true);
    expect(host.imeInput.style.left).toBe('100px'); // canvasRect.left (20) + 80
    expect(host.imeInput.style.top).toBe('160px');  // canvasRect.top (40) + 120

    host.imeInput.dispatchEvent('compositionstart');
    // Keydown while composing must be suppressed so raw pinyin keys do not duplicate into editor
    env.win.dispatchEvent('keydown', { code: 'KeyN', key: 'n' });
    expect(keys.length).toBe(0);

    host.imeInput.value = 'ni';
    host.imeInput.selectionEnd = 2;
    host.imeInput.dispatchEvent('compositionupdate', { data: 'ni' });

    host.updateImeCaretRect(96, 120, 2, 22);
    expect(host.imeInput.style.left).toBe('116px');

    host.imeInput.value = '你好';
    host.imeInput.dispatchEvent('compositionend', { data: '你好' });
    expect(host.imeInput.value).toBe(''); // Cleared after commit

    // Browser trailing duplicate non-composing input immediately after compositionend must be deduplicated
    host.imeInput.value = '你好';
    host.imeInput.dispatchEvent('input', { data: '你好', isComposing: false });
    expect(host.imeInput.value).toBe('');

    // insertCompositionText inputType must also never duplicate committed text
    host.imeInput.value = '你好';
    host.imeInput.dispatchEvent('input', { data: '你好', isComposing: false, inputType: 'insertCompositionText' });

    // Non-composing direct input after composition ended still fires normally
    host.imeInput.value = '!';
    host.imeInput.dispatchEvent('input', { data: '!', isComposing: false });
    expect(host.imeInput.value).toBe('');

    expect(events).toEqual([
      ['start'],
      ['update', 'ni', 2],
      ['end', '你好'],
      ['input', '!'],
    ]);

    host.hideImeInput();
    expect(host.imeInput.focused).toBe(false);
    expect(host.imeInput.style.left).toBe('-9999px');
    host.dispose();
  });

  test('applies incremental ARIA mirror Add/Update/Remove patches, fetches web font bytes, and registers WASM imports', async () => {
    const env = createMockBrowserEnv();
    const invoked = [];
    const mockFont = new Uint8Array([0x00, 0x01, 0x00, 0x00, 0x42, 0x43]);

    const host = createWowUiSkwasmHost(env.canvas, {
      window: env.win,
      document: env.doc,
      navigator: env.nav,
      fetch: async (url) =>
        url === '/fonts/inter.ttf'
          ? { ok: true, arrayBuffer: async () => mockFont.buffer }
          : { ok: false, arrayBuffer: async () => new ArrayBuffer(0) },
      onAriaInvoke: (id) => {
        invoked.push(id);
        return true;
      },
    });

    // ARIA Add + Update + Remove via JSON interop path
    const added = host.applyAriaPatchJson(
      JSON.stringify([
        {
          kind: AriaPatchKind.Add,
          nodeId: 1,
          parentNodeId: 0,
          role: 'application',
          label: 'WowUI Showcase',
          disabled: false,
          tabIndex: -1,
          x: 0,
          y: 0,
          width: 960,
          height: 540,
        },
        {
          kind: AriaPatchKind.Add,
          nodeId: 2,
          parentNodeId: 1,
          role: 'button',
          label: '+1 Click',
          checked: false,
          disabled: false,
          tabIndex: 0,
          x: 16,
          y: 120,
          width: 190,
          height: 36,
        },
      ]),
    );
    expect(added).toBe(2);
    expect(host.ariaNodes.size).toBe(2);

    const btnEl = host.ariaNodes.get(2);
    expect(btnEl.getAttribute('role')).toBe('button');
    expect(btnEl.getAttribute('aria-label')).toBe('+1 Click');
    expect(btnEl.getAttribute('aria-checked')).toBe('false');
    expect(btnEl.getAttribute('tabindex')).toBe('0');
    expect(btnEl.style.left).toBe('16px');
    expect(btnEl.style.width).toBe('190px');

    expect(host.focusAriaNode(2)).toBe(true);
    expect(btnEl.focused).toBe(true);
    btnEl.dispatchEvent('click');
    expect(invoked).toEqual([2]);

    // Update label & disabled state
    host.applyAriaPatches([
      {
        kind: AriaPatchKind.Update,
        nodeId: 2,
        parentNodeId: 1,
        role: 'button',
        label: 'Clicked (3)',
        checked: true,
        disabled: true,
        tabIndex: -1,
        x: 16,
        y: 120,
        width: 190,
        height: 36,
      },
    ]);
    expect(btnEl.getAttribute('aria-label')).toBe('Clicked (3)');
    expect(btnEl.getAttribute('aria-checked')).toBe('true');
    expect(btnEl.getAttribute('aria-disabled')).toBe('true');

    // Remove button from ARIA mirror
    host.applyAriaPatches([{ kind: AriaPatchKind.Remove, nodeId: 2 }]);
    expect(host.ariaNodes.size).toBe(1);
    expect(host.ariaNodes.has(2)).toBe(false);

    // Reparenting via Update moves existing node into new parent before old parent is removed
    host.applyAriaPatches([
      { kind: AriaPatchKind.Add, nodeId: 10, parentNodeId: 1, role: 'group', label: 'OldGroup', disabled: false, tabIndex: -1, x: 0, y: 0, width: 100, height: 100 },
      { kind: AriaPatchKind.Add, nodeId: 20, parentNodeId: 1, role: 'group', label: 'NewGroup', disabled: false, tabIndex: -1, x: 0, y: 0, width: 100, height: 100 },
      { kind: AriaPatchKind.Add, nodeId: 30, parentNodeId: 10, role: 'button', label: 'MovedBtn', disabled: false, tabIndex: 0, x: 10, y: 10, width: 80, height: 30 },
    ]);
    const oldGroup = host.ariaNodes.get(10);
    const newGroup = host.ariaNodes.get(20);
    const movedBtn = host.ariaNodes.get(30);
    expect(movedBtn.parentNode).toBe(oldGroup);

    host.applyAriaPatches([
      { kind: AriaPatchKind.Update, nodeId: 30, parentNodeId: 20, role: 'button', label: 'MovedBtn', disabled: false, tabIndex: 0, x: 10, y: 10, width: 80, height: 30 },
      { kind: AriaPatchKind.Remove, nodeId: 10 },
    ]);
    expect(host.ariaNodes.has(10)).toBe(false);
    expect(host.ariaNodes.has(30)).toBe(true);
    expect(movedBtn.parentNode).toBe(newGroup);
    expect(newGroup.children).toContain(movedBtn);

    // Web font fetch
    const fetched = await host.fetchFontBytes('/fonts/inter.ttf');
    expect(Array.from(fetched)).toEqual(Array.from(mockFont));
    expect(await host.fetchFontBytes('/fonts/missing.ttf')).toBeNull();

    // Clipboard bridge (sync + async Promise)
    expect(host.writeClipboardText('WowUI Skwasm')).toBe(true);
    expect(host.readClipboardTextSync()).toBe('WowUI Skwasm');
    expect(env.getClipboardWritten()).toBe('WowUI Skwasm');
    expect(await host.writeClipboardTextAsync('WowUI Async Clipboard')).toBe(true);
    expect(await host.readClipboardTextAsync()).toBe('WowUI Async Clipboard');

    // WASM import registration wrapper
    let registeredName = '';
    let registeredApi = null;
    registerWasmImports((name, api) => {
      registeredName = name;
      registeredApi = api;
    }, host);
    expect(registeredName).toBe('wowuiSkwasm');
    expect(typeof registeredApi.configureCanvas).toBe('function');
    expect(typeof registeredApi.presentRgbaPixels).toBe('function');
    expect(typeof registeredApi.applyAriaPatchJson).toBe('function');
    expect(typeof registeredApi.getNotificationPermission).toBe('function');
    expect(typeof registeredApi.showNotification).toBe('function');
    expect(typeof registeredApi.setAppBadgeCount).toBe('function');

    // Dispose cleans DOM elements & listeners
    host.dispose();
    expect(env.canvas.listenerCount('pointermove')).toBe(0);
    expect(host.imeInput.parentNode).toBeNull();
    expect(host.ariaContainer.parentNode).toBeNull();
  });

  test('bridges browser Web Notifications API and Navigator Badging API', async () => {
    const env = createMockBrowserEnv();
    const createdNotifications = [];
    const activatedIds = [];
    const dismissedIds = [];
    let badgeValue = 0;

    class MockNotification {
      static permission = 'default';
      static async requestPermission() {
        MockNotification.permission = 'granted';
        return 'granted';
      }
      constructor(title, opts) {
        this.title = title;
        this.opts = opts;
        this.closed = false;
        createdNotifications.push(this);
      }
      close() {
        if (this.closed) return;
        this.closed = true;
        this.onclose?.();
      }
    }

    const customWin = { ...env.win, Notification: MockNotification, focus() {} };
    const customNav = {
      ...env.navigator,
      setAppBadge(n) { badgeValue = n; },
      clearAppBadge() { badgeValue = 0; },
    };

    const host = createWowUiSkwasmHost(env.canvas, {
      window: customWin,
      document: env.doc,
      navigator: customNav,
      onNotificationActivated: (id) => activatedIds.push(id),
      onNotificationDismissed: (id) => dismissedIds.push(id),
    });

    expect(host.getNotificationPermission()).toBe('default');
    expect(host.showNotification('n1', 'Blocked', 'Not granted', '', false)).toBe(false);
    expect(await host.requestNotificationPermission()).toBe('granted');
    expect(host.showNotification('n1', 'WowUI Web', 'Notification body', '/icon.png', true)).toBe(true);
    expect(createdNotifications.length).toBe(1);
    expect(createdNotifications[0].title).toBe('WowUI Web');
    expect(createdNotifications[0].opts.silent).toBe(true);

    createdNotifications[0].onclick();
    expect(activatedIds).toEqual(['n1']);

    // Programmatic dismiss closes the browser Notification without spuriously re-emitting
    // onNotificationDismissed (C# BrowserNotificationCenter.Dismiss already emits ApplicationHidden).
    expect(host.dismissNotification('n1')).toBe(true);
    expect(createdNotifications[0].closed).toBe(true);
    expect(dismissedIds).toEqual([]);

    // User-initiated close on a second notification emits onNotificationDismissed exactly once.
    expect(host.showNotification('n2', 'WowUI Web', 'User-dismissable', '', false)).toBe(true);
    expect(createdNotifications.length).toBe(2);
    createdNotifications[1].onclose();
    expect(dismissedIds).toEqual(['n2']);
    expect(host.dismissNotification('n2')).toBe(false);

    expect(host.setAppBadgeCount(5)).toBe(true);
    expect(badgeValue).toBe(5);
    expect(host.setAppBadgeCount(0)).toBe(true);
    expect(badgeValue).toBe(0);

    host.dispose();
  });

  test('bridges browser HTML file/directory picker and save-file download triggers', async () => {
    const env = createMockBrowserEnv();
    const createdInputs = [];
    const createdAnchors = [];
    const revokedUrls = [];
    let lastBlob = null;

    const customDoc = {
      body: env.doc.body,
      createElement(tag) {
        const el = env.doc.createElement(tag);
        if (tag === 'input') {
          el.click = () => {
            createdInputs.push(el);
            if (el.webkitdirectory) {
              el.files = [
                { name: 'a.txt', size: 12, type: 'text/plain', webkitRelativePath: 'project/a.txt' },
                { name: 'b.txt', size: 24, type: 'text/plain', webkitRelativePath: 'project/sub/b.txt' },
              ];
            } else {
              el.files = [
                { name: 'avatar.png', size: 2048, type: 'image/png', webkitRelativePath: '' },
              ];
            }
            el.dispatchEvent('change');
          };
        } else if (tag === 'a') {
          el.clicked = false;
          el.click = () => {
            el.clicked = true;
            createdAnchors.push(el);
          };
        }
        return el;
      },
    };

    const customWin = {
      ...env.win,
      Blob: class MockBlob {
        constructor(parts, opts) {
          this.parts = parts;
          this.type = opts?.type;
          lastBlob = this;
        }
      },
      URL: {
        createObjectURL(blob) {
          return `blob:mock/${blob.type}`;
        },
        revokeObjectURL(url) {
          revokedUrls.push(url);
        },
      },
    };

    const host = createWowUiSkwasmHost(env.canvas, {
      window: customWin,
      document: customDoc,
      navigator: env.navigator,
    });

    const singleJson = await host.openFilePicker('.png,.jpg', false, false);
    const singleFiles = JSON.parse(singleJson);
    expect(singleFiles).toEqual([
      { name: 'avatar.png', sizeBytes: 2048, contentType: 'image/png', path: 'avatar.png' },
    ]);
    expect(createdInputs[0].accept).toBe('.png,.jpg');
    expect(createdInputs[0].multiple).toBeUndefined();
    expect(createdInputs[0].parentNode).toBeNull();

    const dirJson = await host.openFilePicker('', true, true);
    const dirFiles = JSON.parse(dirJson);
    expect(dirFiles.length).toBe(2);
    expect(dirFiles[0].path).toBe('project/a.txt');
    expect(createdInputs[1].multiple).toBe(true);
    expect(createdInputs[1].webkitdirectory).toBe(true);

    expect(host.saveFileDownload('report.txt', 'text/plain', 'SGVsbG8=')).toBe(true);
    expect(createdAnchors.length).toBe(1);
    expect(createdAnchors[0].download).toBe('report.txt');
    expect(createdAnchors[0].clicked).toBe(true);
    expect(createdAnchors[0].parentNode).toBeNull();
    expect(lastBlob?.type).toBe('text/plain');
    expect(revokedUrls).toEqual(['blob:mock/text/plain']);

    let registeredApi = null;
    registerWasmImports((_, api) => { registeredApi = api; }, host);
    expect(typeof registeredApi.openFilePicker).toBe('function');
    expect(typeof registeredApi.saveFileDownload).toBe('function');

    host.dispose();
  });

  test('bridges browser DOM dragenter, dragover, dragleave, and drop with file metadata and dropEffect feedback', () => {
    const env = createMockBrowserEnv();
    const received = [];

    const host = createWowUiSkwasmHost(env.canvas, {
      window: env.win,
      document: env.doc,
      navigator: env.nav,
      onDragDrop: (payload) => {
        received.push(payload);
        return payload.phase === DragPhase.Leave ? DragDropEffect.None : DragDropEffect.Copy;
      },
    });

    const enterDt = {
      dropEffect: 'none',
      items: [{ kind: 'file', type: 'image/png' }],
      files: [],
      getData: () => '',
    };
    let enterPrevented = false;
    env.canvas.dispatchEvent('dragenter', {
      clientX: 120,
      clientY: 140,
      shiftKey: true,
      dataTransfer: enterDt,
      preventDefault() { enterPrevented = true; },
    });
    expect(enterPrevented).toBe(true);
    expect(enterDt.dropEffect).toBe('copy');
    expect(received[0].phase).toBe(DragPhase.Enter);
    expect(received[0].logicalX).toBe(100);
    expect(received[0].logicalY).toBe(100);
    expect(received[0].modifiers).toBe(KeyModifiers.Shift);
    expect(received[0].files.length).toBe(1);

    const dropDt = {
      dropEffect: 'none',
      files: [
        { name: 'design.png', size: 4096, type: 'image/png', webkitRelativePath: '' },
        { name: 'spec.csv', size: 512, type: 'text/csv', webkitRelativePath: 'docs/spec.csv' },
      ],
      getData: (fmt) => (fmt === 'text/plain' ? 'dropped-note' : ''),
    };
    let dropPrevented = false;
    env.canvas.dispatchEvent('drop', {
      clientX: 170,
      clientY: 190,
      dataTransfer: dropDt,
      preventDefault() { dropPrevented = true; },
    });
    expect(dropPrevented).toBe(true);
    expect(dropDt.dropEffect).toBe('copy');
    expect(received[1].phase).toBe(DragPhase.Drop);
    expect(received[1].logicalX).toBe(150);
    expect(received[1].logicalY).toBe(150);
    expect(received[1].text).toBe('dropped-note');
    expect(JSON.parse(received[1].filesJson)).toEqual([
      { name: 'design.png', sizeBytes: 4096, contentType: 'image/png', path: 'design.png' },
      { name: 'spec.csv', sizeBytes: 512, contentType: 'text/csv', path: 'docs/spec.csv' },
    ]);

    env.canvas.dispatchEvent('dragleave', { clientX: 0, clientY: 0, dataTransfer: { dropEffect: 'copy' } });
    expect(received[2].phase).toBe(DragPhase.Leave);

    host.dispose();
    expect(env.canvas.listenerCount('dragover')).toBe(0);
    expect(env.canvas.listenerCount('drop')).toBe(0);
  });

  test('executes WebGL 2.0 analytical SDF draw batches, offscreen SaveLayer FBOs, top-down readback, and Canvas2D system typography', () => {
    // 1. CSS system font stack builder
    expect(buildSystemCssFont('Segoe UI', 14, 600, false)).toContain('"Segoe UI"');
    expect(buildSystemCssFont('Segoe UI', 14, 600, false)).toContain('system-ui');
    expect(buildSystemCssFont('WowUIMono', 13, 400, true)).toContain('italic 400 13px ui-monospace');
    expect(buildSystemCssFont('WowUIEmoji', 16, 400, false)).toContain('Apple Color Emoji');

    // 2. Mock WebGL2 + Canvas2D typography environment
    const drawInstancedCalls = [];
    const attribOffsets = [];
    const fboBinds = [];
    const uboSubUpdates = [];
    let nextId = 1;

    const mockGl2 = {
      VERTEX_SHADER: 0x8B31,
      FRAGMENT_SHADER: 0x8B30,
      COMPILE_STATUS: 0x8B81,
      LINK_STATUS: 0x8B82,
      TEXTURE_2D: 0x0DE1,
      TEXTURE0: 0x84C0,
      ARRAY_BUFFER: 0x8892,
      UNIFORM_BUFFER: 0x8A11,
      DYNAMIC_DRAW: 0x88E8,
      FRAMEBUFFER: 0x8D40,
      COLOR_ATTACHMENT0: 0x8CE0,
      FRAMEBUFFER_COMPLETE: 0x8CD5,
      COLOR_BUFFER_BIT: 0x4000,
      TRIANGLE_STRIP: 0x0005,
      FLOAT: 0x1406,
      R8: 0x8229,
      RED: 0x1903,
      RGBA8: 0x8058,
      RGBA: 0x1908,
      UNSIGNED_BYTE: 0x1401,
      createShader: () => ({ id: nextId++ }),
      shaderSource: () => {},
      compileShader: () => {},
      getShaderParameter: () => true,
      deleteShader: () => {},
      createProgram: () => ({ id: nextId++ }),
      attachShader: () => {},
      linkProgram: () => {},
      getProgramParameter: () => true,
      deleteProgram: () => {},
      useProgram: () => {},
      getUniformBlockIndex: () => 0,
      uniformBlockBinding: () => {},
      getUniformLocation: (_p, name) => ({ name }),
      uniform1i: () => {},
      createVertexArray: () => ({ id: nextId++ }),
      bindVertexArray: () => {},
      deleteVertexArray: () => {},
      enableVertexAttribArray: () => {},
      vertexAttribDivisor: () => {},
      vertexAttribPointer: (loc, _size, _type, _norm, _stride, offset) => {
        if (loc === 0) attribOffsets.push(offset);
      },
      createBuffer: () => ({ id: nextId++ }),
      bindBuffer: () => {},
      bindBufferBase: () => {},
      bufferData: () => {},
      bufferSubData: (target, _off, data) => {
        if (target === 0x8A11) uboSubUpdates.push(Float32Array.from(data));
      },
      deleteBuffer: () => {},
      createSampler: () => ({ id: nextId++ }),
      samplerParameteri: () => {},
      bindSampler: () => {},
      deleteSampler: () => {},
      createTexture: () => ({ id: nextId++ }),
      activeTexture: () => {},
      bindTexture: () => {},
      texParameteri: () => {},
      pixelStorei: () => {},
      texImage2D: () => {},
      texSubImage2D: () => {},
      deleteTexture: () => {},
      createFramebuffer: () => ({ id: nextId++ }),
      bindFramebuffer: (_t, fbo) => fboBinds.push(fbo),
      framebufferTexture2D: () => {},
      checkFramebufferStatus: () => 0x8CD5,
      deleteFramebuffer: () => {},
      viewport: () => {},
      disable: () => {},
      enable: () => {},
      blendEquationSeparate: () => {},
      blendFuncSeparate: () => {},
      clearColor: () => {},
      clear: () => {},
      drawArraysInstanced: (mode, first, count, instCount) => {
        drawInstancedCalls.push({ mode, first, count, instCount });
      },
      readPixels: (_x, _y, w, h, _fmt, _type, dst) => {
        // Bottom row (OpenGL y=0) = red, top row (OpenGL y=h-1) = blue
        for (let x = 0; x < w; x++) {
          dst[x * 4] = 255;
          dst[x * 4 + 3] = 255;
          const topOff = ((h - 1) * w + x) * 4;
          dst[topOff + 2] = 200;
          dst[topOff + 3] = 255;
        }
      },
      flush: () => {},
    };

    let lastDrawnText = '';
    const mockTypoCanvas = {
      width: 128,
      height: 128,
      getContext: () => ({
        font: '',
        textBaseline: 'alphabetic',
        textAlign: 'left',
        fillStyle: '#FFFFFF',
        measureText: (txt) => ({
          width: txt === '🚀' ? 18 : txt.length * 8.5,
          actualBoundingBoxLeft: 0,
          actualBoundingBoxRight: txt === '🚀' ? 18 : 9,
          actualBoundingBoxAscent: 12,
          actualBoundingBoxDescent: 3,
        }),
        clearRect: () => {},
        fillText: (txt) => { lastDrawnText = txt; },
        getImageData: (_x, _y, w, h) => {
          const buf = new Uint8ClampedArray(w * h * 4);
          const idx = (4 * w + 4) * 4;
          if (lastDrawnText === '🚀') {
            buf[idx] = 240;
            buf[idx + 1] = 80;
            buf[idx + 2] = 40;
            buf[idx + 3] = 200;
          } else {
            buf[idx] = 255;
            buf[idx + 1] = 255;
            buf[idx + 2] = 255;
            buf[idx + 3] = 192;
          }
          return { width: w, height: h, data: buf };
        },
      }),
    };

    const env = createMockBrowserEnv();
    const host = createWowUiBrowserHost(env.canvas, {
      window: env.win,
      document: env.doc,
      gl: mockGl2,
      createTypographyCanvas: () => mockTypoCanvas,
    });

    expect(host.supportsWebGl2()).toBe(true);
    expect(host.supportsWebGl2Readback()).toBe(true);
    expect(host.supportsCanvasTypography()).toBe(true);
    expect(host.measureSystemText('WowUI', 'Segoe UI', 14, 400, false)).toBe(42.5);

    const monoGlyph = host.rasterizeSystemGlyph('A', 'Segoe UI', 16, 400, false);
    expect(monoGlyph.isColorRgba).toBe(false);
    expect(monoGlyph.pixelWidth).toBe(1);
    expect(monoGlyph.pixelHeight).toBe(1);
    expect(Array.from(monoGlyph.pixels)).toEqual([192]);

    const emojiGlyph = host.rasterizeSystemGlyph('🚀', 'WowUIEmoji', 16, 400, false);
    expect(emojiGlyph.isColorRgba).toBe(true);
    expect(emojiGlyph.pixels.byteLength).toBe(4);
    expect(emojiGlyph.pixels[3]).toBe(200);
    expect(emojiGlyph.pixels[0]).toBeLessThan(200); // Premultiplied R (240 * 200 / 255 = 188)

    expect(host.initGpuSdfPipeline('#version 300 es\nvoid main(){}', '#version 300 es\nvoid main(){}')).toBe(true);
    expect(host.uploadGpuAtlas(false, 4, 4, new Uint8Array(16), 0, 0, 4, 4, 1)).toBe(true);
    const texHandle = host.uploadGpuTexture(0, 2, 2, new Uint8Array(16));
    expect(texHandle).toBe(1);

    // 2 batches (batch 0 = offscreen pass, batch 1 = root pass sampling offscreen layer with instanceStart=1)
    const batches = new Uint8Array(2 * 112);
    const bv = new DataView(batches.buffer);
    bv.setInt32(0, 0, true); // batch 0 instanceStart = 0
    bv.setInt32(4, 2, true); // batch 0 instanceCount = 2
    bv.setInt32(8, 0, true); // AtlasOnly

    bv.setInt32(112 + 0, 1, true);  // batch 1 instanceStart = 1
    bv.setInt32(112 + 4, 3, true);  // batch 1 instanceCount = 3
    bv.setInt32(112 + 8, 2, true);  // OffscreenLayer (must set u_bOptions.w = 1.0!)
    bv.setInt32(112 + 12, 0, true); // layerIndex = 0

    const passes = new Uint8Array(20);
    const pv = new DataView(passes.buffer);
    pv.setInt32(0, 0, true);  // layerIndex = 0
    pv.setInt32(4, 64, true); // passW
    pv.setInt32(8, 32, true); // passH
    pv.setInt32(12, 0, true); // batchStart = 0
    pv.setInt32(16, 1, true); // batchCount = 1

    const submitRes = host.submitGpuSdfFrame(
      new Uint8Array(4 * 128), 4,
      batches, 2, 1, 1,
      new Uint8Array(2 * 128), 2,
      passes, 1,
      0xFFF5F5F5, 4, 2, true
    );

    expect(submitRes.ok).toBe(true);
    expect(drawInstancedCalls.length).toBe(2);
    expect(drawInstancedCalls[0].instCount).toBe(2);
    expect(drawInstancedCalls[1].instCount).toBe(3);
    expect(attribOffsets).toEqual([0, 128]); // baseInstance offset applied for batch 1 (instanceStart=1 * 128)
    expect(uboSubUpdates[1][15]).toBe(1.0);  // u_bOptions.w = 1.0 for OffscreenLayer UV Y-flip
    expect(fboBinds.at(-1)).toBeNull();      // Main canvas framebuffer bound after offscreen pass

    // Verify top-down readback flipped bottom row (red) and top row (blue)
    expect(submitRes.capturedRgba[2]).toBe(200); // Top-left B = 200
    expect(submitRes.capturedRgba[4 * 4]).toBe(255); // Bottom-left R = 255

    host.releaseGpuTexture(texHandle);
    host.trimGpuSdfResources();
    host.dispose();
  });
});
