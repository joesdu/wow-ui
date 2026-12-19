// WowUI Skwasm / SkiaSharp WebAssembly Browser Host Runtime (D-01)
// Self-contained ES module: <canvas> DPR sizing, WebGL2 / 2D RGBA pixel blit from WASM linear memory,
// single-threaded requestAnimationFrame loop, Pointer/Wheel/Keyboard normalization,
// hidden <input> CJK IME proxy positioned at CaretRect, web font fetch() loader, clipboard bridge,
// and minimal ARIA accessibility mirror DOM patch applier (zero visual DOM layout/paint).

export const PointerKind = Object.freeze({
  Move: 1,
  Down: 2,
  Up: 3,
  Cancel: 4,
  Leave: 5,
});

export const KeyModifiers = Object.freeze({
  None: 0,
  Shift: 1 << 0,
  Control: 1 << 1,
  Alt: 1 << 2,
  Meta: 1 << 3,
});

export const AriaPatchKind = Object.freeze({
  Add: 1,
  Update: 2,
  Remove: 3,
});

export const DragPhase = Object.freeze({
  Enter: 1,
  Over: 2,
  Leave: 3,
  Drop: 4,
});

export const DragDropEffect = Object.freeze({
  None: 0,
  Copy: 1,
  Move: 2,
  Link: 4,
});

export function mapEffectToBrowserDropEffect(effect) {
  if ((effect & DragDropEffect.Copy) !== 0) return 'copy';
  if ((effect & DragDropEffect.Move) !== 0) return 'move';
  if ((effect & DragDropEffect.Link) !== 0) return 'link';
  return 'none';
}

export function normalizeDragEvent(phase, ev, canvasRect) {
  const rect = canvasRect ?? { left: 0, top: 0 };
  const dt = ev?.dataTransfer;
  const files = [];
  if (dt?.files && dt.files.length > 0) {
    for (let i = 0; i < dt.files.length; i++) {
      const f = dt.files[i];
      if (!f) continue;
      files.push({
        name: String(f.name ?? ''),
        sizeBytes: Number(f.size ?? 0) || 0,
        contentType: String(f.type ?? ''),
        path: String(f.webkitRelativePath || f.name || ''),
      });
    }
  } else if (phase !== DragPhase.Drop && dt?.items && dt.items.length > 0) {
    // During dragenter/dragover browsers expose DataTransferItemList metadata (kind === 'file') even before drop.
    for (let i = 0; i < dt.items.length; i++) {
      const item = dt.items[i];
      if (item && item.kind === 'file') {
        files.push({
          name: '',
          sizeBytes: 0,
          contentType: String(item.type ?? ''),
          path: '',
        });
      }
    }
  }

  let text = '';
  if (dt && typeof dt.getData === 'function') {
    try {
      text = String(dt.getData('text/plain') ?? '');
    } catch {
      text = '';
    }
  }

  return {
    phase,
    logicalX: (ev?.clientX ?? 0) - rect.left,
    logicalY: (ev?.clientY ?? 0) - rect.top,
    modifiers: extractModifierMask(ev),
    files,
    filesJson: files.length > 0 ? JSON.stringify(files) : '[]',
    text,
  };
}

export function extractModifierMask(ev) {
  let mask = KeyModifiers.None;
  if (ev?.shiftKey) mask |= KeyModifiers.Shift;
  if (ev?.ctrlKey) mask |= KeyModifiers.Control;
  if (ev?.altKey) mask |= KeyModifiers.Alt;
  if (ev?.metaKey) mask |= KeyModifiers.Meta;
  return mask;
}

export function normalizePointerEvent(kind, ev, canvasRect) {
  const rect = canvasRect ?? { left: 0, top: 0 };
  return {
    kind,
    pointerId: typeof ev.pointerId === 'number' ? ev.pointerId : 0,
    logicalX: (ev.clientX ?? 0) - rect.left,
    logicalY: (ev.clientY ?? 0) - rect.top,
    clickCount: typeof ev.detail === 'number' && ev.detail > 0 ? ev.detail : 1,
    modifiers: extractModifierMask(ev),
  };
}

export function normalizeWheelEvent(ev, canvasRect) {
  const rect = canvasRect ?? { left: 0, top: 0 };
  const scale = ev.deltaMode === 1 ? 16 : ev.deltaMode === 2 ? 400 : 1;
  return {
    logicalX: (ev.clientX ?? 0) - rect.left,
    logicalY: (ev.clientY ?? 0) - rect.top,
    deltaX: (ev.deltaX ?? 0) * scale,
    deltaY: (ev.deltaY ?? 0) * scale,
  };
}

export function normalizeKeyEvent(isDown, ev) {
  return {
    isDown: Boolean(isDown),
    code: typeof ev.code === 'string' ? ev.code : '',
    key: typeof ev.key === 'string' ? ev.key : '',
    modifiers: extractModifierMask(ev),
  };
}

/**
 * Applies minimal incremental Add/Update/Remove accessibility patches to an invisible ARIA mirror container.
 * Never touches canvas visuals; purely exposes semantic roles/labels/bounds to screen readers.
 */
export function createAriaPatchApplier(container, doc, onInvoke) {
  const nodes = new Map();

  function applyAttributes(el, patch) {
    if (patch.role) el.setAttribute('role', patch.role);
    if (patch.label !== undefined && patch.label !== null) {
      el.setAttribute('aria-label', String(patch.label));
    }
    if (patch.value !== undefined && patch.value !== null) {
      el.setAttribute('aria-valuetext', String(patch.value));
    } else if (typeof el.removeAttribute === 'function') {
      el.removeAttribute('aria-valuetext');
    }

    if (patch.checked === true || patch.checked === false) {
      el.setAttribute('aria-checked', String(patch.checked));
    } else if (typeof el.removeAttribute === 'function') {
      el.removeAttribute('aria-checked');
    }

    if (patch.disabled) {
      el.setAttribute('aria-disabled', 'true');
    } else if (typeof el.removeAttribute === 'function') {
      el.removeAttribute('aria-disabled');
    }

    el.setAttribute('tabindex', String(patch.tabIndex ?? -1));
    el.setAttribute('data-wowui-node', String(patch.nodeId));

    if (el.style) {
      el.style.position = 'absolute';
      el.style.left = `${patch.x ?? 0}px`;
      el.style.top = `${patch.y ?? 0}px`;
      el.style.width = `${Math.max(1, patch.width ?? 0)}px`;
      el.style.height = `${Math.max(1, patch.height ?? 0)}px`;
      el.style.pointerEvents = 'none';
      el.style.opacity = '0';
    }
  }

  function applyPatches(patches) {
    if (!Array.isArray(patches) || patches.length === 0) return 0;
    let applied = 0;

    for (const patch of patches) {
      const id = patch.nodeId;
      if (patch.kind === AriaPatchKind.Remove) {
        const existing = nodes.get(id);
        if (existing) {
          // Defensively rescue any tracked child elements if Remove arrived before a sibling Update reparented them.
          // Real browser DOM exposes HTMLCollection (array-like, not Array), so check length instead of Array.isArray.
          if (existing.children && existing.children.length > 0 && container && typeof container.appendChild === 'function') {
            for (const child of Array.from(existing.children)) {
              if (child && child.parentNode === existing) {
                container.appendChild(child);
              }
            }
          }
          if (existing.parentNode && typeof existing.parentNode.removeChild === 'function') {
            existing.parentNode.removeChild(existing);
          }
          nodes.delete(id);
          applied++;
        }
        continue;
      }

      if (patch.kind === AriaPatchKind.Add) {
        let el = nodes.get(id);
        if (!el) {
          el = doc.createElement('div');
          if (typeof el.addEventListener === 'function' && typeof onInvoke === 'function') {
            el.addEventListener('click', () => onInvoke(id));
          }
          nodes.set(id, el);
        }
        applyAttributes(el, patch);
        const parent = patch.parentNodeId ? (nodes.get(patch.parentNodeId) ?? container) : container;
        if (parent && typeof parent.appendChild === 'function' && el.parentNode !== parent) {
          parent.appendChild(el);
        }
        applied++;
        continue;
      }

      if (patch.kind === AriaPatchKind.Update) {
        let el = nodes.get(id);
        if (!el) {
          el = doc.createElement('div');
          if (typeof el.addEventListener === 'function' && typeof onInvoke === 'function') {
            el.addEventListener('click', () => onInvoke(id));
          }
          nodes.set(id, el);
        }
        applyAttributes(el, patch);
        const nextParent = patch.parentNodeId ? (nodes.get(patch.parentNodeId) ?? container) : container;
        if (nextParent && typeof nextParent.appendChild === 'function' && el.parentNode !== nextParent) {
          nextParent.appendChild(el);
        }
        applied++;
      }
    }

    return applied;
  }

  function focusNode(nodeId) {
    const el = nodes.get(nodeId);
    if (el && typeof el.focus === 'function') {
      el.focus();
      return true;
    }
    return false;
  }

  return {
    nodes,
    applyPatches,
    focusNode,
  };
}

/**
 * Creates a self-contained WowUI Skwasm browser host attached to a <canvas> element.
 */
export function createWowUiSkwasmHost(canvas, options = {}) {
  if (!canvas) {
    throw new Error('createWowUiSkwasmHost requires a target <canvas> element.');
  }

  const win = options.window ?? (typeof window !== 'undefined' ? window : globalThis);
  const doc = options.document ?? canvas.ownerDocument ?? (typeof document !== 'undefined' ? document : null);
  const fetchImpl = options.fetch ?? (typeof fetch === 'function' ? fetch.bind(globalThis) : null);
  const navigatorObj = options.navigator ?? (typeof navigator !== 'undefined' ? navigator : null);
  const preferWebGl2 = options.preferWebGl2 ?? false;

  const callbacks = {
    onFrame: options.onFrame ?? (() => {}),
    onResize: options.onResize ?? (() => {}),
    onPointer: options.onPointer ?? (() => {}),
    onWheel: options.onWheel ?? (() => {}),
    onKey: options.onKey ?? (() => {}),
    onImeCompositionStart: options.onImeCompositionStart ?? (() => {}),
    onImeCompositionUpdate: options.onImeCompositionUpdate ?? (() => {}),
    onImeCompositionEnd: options.onImeCompositionEnd ?? (() => {}),
    onImeDirectInput: options.onImeDirectInput ?? (() => {}),
    onAriaInvoke: options.onAriaInvoke ?? (() => false),
    onNotificationActivated: options.onNotificationActivated ?? (() => {}),
    onNotificationDismissed: options.onNotificationDismissed ?? (() => {}),
    onDragDrop: options.onDragDrop ?? (() => DragDropEffect.None),
    onStatusText: options.onStatusText ?? (() => {}),
    onFramePresented: options.onFramePresented ?? (() => {}),
  };

  let glContext = null;
  let ctx2d = null;
  if (preferWebGl2 && typeof canvas.getContext === 'function') {
    glContext = canvas.getContext('webgl2', {
      alpha: true,
      antialias: true,
      depth: false,
      stencil: true,
      preserveDrawingBuffer: true,
    });
  }
  if (!glContext && typeof canvas.getContext === 'function') {
    ctx2d = canvas.getContext('2d');
  }

  let logicalWidth = options.logicalWidth ?? (canvas.clientWidth || 1280);
  let logicalHeight = options.logicalHeight ?? (canvas.clientHeight || 720);
  let devicePixelRatio = options.devicePixelRatio ?? (win?.devicePixelRatio || 1);
  let clipboardCache = '';
  let imeComposing = false;
  let suppressTrailingInputText = null;
  let nextRafToken = 1;
  let nativeRafId = 0;
  const pendingRafCallbacks = new Map();
  const activeNotifications = new Map();
  let glBlitState = null;
  let presentedFrameCount = 0;
  let disposed = false;

  const parentHost = canvas.parentElement ?? doc?.body ?? null;

  // Create hidden <input> proxy for browser CJK IME composition
  let imeInput = null;
  if (doc && typeof doc.createElement === 'function') {
    imeInput = doc.createElement('input');
    imeInput.type = 'text';
    imeInput.setAttribute('autocomplete', 'off');
    imeInput.setAttribute('autocorrect', 'off');
    imeInput.setAttribute('autocapitalize', 'off');
    imeInput.setAttribute('spellcheck', 'false');
    imeInput.setAttribute('aria-hidden', 'true');
    imeInput.setAttribute('data-wowui-ime', 'true');
    if (imeInput.style) {
      imeInput.style.position = 'fixed';
      imeInput.style.left = '-9999px';
      imeInput.style.top = '-9999px';
      imeInput.style.width = '1px';
      imeInput.style.height = '1px';
      imeInput.style.opacity = '0';
      imeInput.style.pointerEvents = 'none';
      imeInput.style.border = '0';
      imeInput.style.padding = '0';
    }
    if (parentHost && typeof parentHost.appendChild === 'function') {
      parentHost.appendChild(imeInput);
    }
  }

  // Create minimal ARIA mirror container (accessibility only; zero visual paint)
  let ariaContainer = null;
  let ariaApplier = null;
  if (doc && typeof doc.createElement === 'function') {
    ariaContainer = doc.createElement('div');
    ariaContainer.setAttribute('data-wowui-aria-root', 'true');
    if (ariaContainer.style) {
      ariaContainer.style.position = 'absolute';
      ariaContainer.style.left = '0px';
      ariaContainer.style.top = '0px';
      ariaContainer.style.width = '100%';
      ariaContainer.style.height = '100%';
      ariaContainer.style.pointerEvents = 'none';
      ariaContainer.style.overflow = 'hidden';
    }
    if (parentHost && typeof parentHost.appendChild === 'function') {
      parentHost.appendChild(ariaContainer);
    }
    ariaApplier = createAriaPatchApplier(ariaContainer, doc, (nodeId) => callbacks.onAriaInvoke(nodeId));
  }

  function getCanvasRect() {
    return typeof canvas.getBoundingClientRect === 'function'
      ? canvas.getBoundingClientRect()
      : { left: 0, top: 0, width: logicalWidth, height: logicalHeight };
  }

  function configureCanvas(nextLogicalWidth, nextLogicalHeight, nextDpr) {
    logicalWidth = Math.max(1, Number(nextLogicalWidth) || 1);
    logicalHeight = Math.max(1, Number(nextLogicalHeight) || 1);
    devicePixelRatio = Math.max(0.5, Number(nextDpr) || 1);

    const physW = Math.max(1, Math.ceil(logicalWidth * devicePixelRatio));
    const physH = Math.max(1, Math.ceil(logicalHeight * devicePixelRatio));
    canvas.width = physW;
    canvas.height = physH;
    if (canvas.style) {
      canvas.style.width = `${logicalWidth}px`;
      canvas.style.height = `${logicalHeight}px`;
    }
    if (glContext && typeof glContext.viewport === 'function') {
      glContext.viewport(0, 0, physW, physH);
    }
    return { logicalWidth, logicalHeight, devicePixelRatio, physicalWidth: physW, physicalHeight: physH };
  }

  function ensureWebGl2BlitPipeline(gl) {
    if (glBlitState) return glBlitState;
    if (typeof gl.createShader !== 'function'
      || typeof gl.createProgram !== 'function'
      || typeof gl.createTexture !== 'function'
      || typeof gl.texImage2D !== 'function'
      || typeof gl.drawArrays !== 'function') {
      return null;
    }

    const vsSource = `#version 300 es
      out vec2 vUv;
      void main() {
        vec2 pos = vec2((gl_VertexID == 1) ? 3.0 : -1.0, (gl_VertexID == 2) ? 3.0 : -1.0);
        vUv = pos * 0.5 + 0.5;
        gl_Position = vec4(pos, 0.0, 1.0);
      }`;
    const fsSource = `#version 300 es
      precision mediump float;
      in vec2 vUv;
      uniform sampler2D uFrame;
      out vec4 oColor;
      void main() {
        oColor = texture(uFrame, vUv);
      }`;

    const vs = gl.createShader(gl.VERTEX_SHADER ?? 0x8B31);
    gl.shaderSource?.(vs, vsSource);
    gl.compileShader?.(vs);

    const fs = gl.createShader(gl.FRAGMENT_SHADER ?? 0x8B30);
    gl.shaderSource?.(fs, fsSource);
    gl.compileShader?.(fs);

    const program = gl.createProgram();
    gl.attachShader?.(program, vs);
    gl.attachShader?.(program, fs);
    gl.linkProgram?.(program);
    gl.deleteShader?.(vs);
    gl.deleteShader?.(fs);

    const texture = gl.createTexture();
    const texTarget = gl.TEXTURE_2D ?? 0x0DE1;
    gl.bindTexture?.(texTarget, texture);
    gl.texParameteri?.(texTarget, gl.TEXTURE_WRAP_S ?? 0x2802, gl.CLAMP_TO_EDGE ?? 0x812F);
    gl.texParameteri?.(texTarget, gl.TEXTURE_WRAP_T ?? 0x2803, gl.CLAMP_TO_EDGE ?? 0x812F);
    gl.texParameteri?.(texTarget, gl.TEXTURE_MIN_FILTER ?? 0x2801, gl.LINEAR ?? 0x2601);
    gl.texParameteri?.(texTarget, gl.TEXTURE_MAG_FILTER ?? 0x2800, gl.LINEAR ?? 0x2601);

    const vao = typeof gl.createVertexArray === 'function' ? gl.createVertexArray() : null;
    const samplerLoc = typeof gl.getUniformLocation === 'function' ? gl.getUniformLocation(program, 'uFrame') : null;

    glBlitState = { program, texture, vao, samplerLoc };
    return glBlitState;
  }

  function presentRgbaPixels(rgbaBytes, physicalWidth, physicalHeight) {
    if (disposed || !rgbaBytes || physicalWidth <= 0 || physicalHeight <= 0) return false;

    const clamped = rgbaBytes instanceof Uint8ClampedArray
      ? rgbaBytes
      : new Uint8ClampedArray(rgbaBytes.buffer, rgbaBytes.byteOffset, rgbaBytes.byteLength);

    if (ctx2d) {
      let imageData;
      if (typeof ctx2d.createImageData === 'function') {
        imageData = ctx2d.createImageData(physicalWidth, physicalHeight);
        imageData.data.set(clamped.subarray(0, imageData.data.length));
      } else if (typeof ImageData === 'function') {
        imageData = new ImageData(new Uint8ClampedArray(clamped), physicalWidth, physicalHeight);
      } else {
        imageData = { width: physicalWidth, height: physicalHeight, data: clamped };
      }
      ctx2d.putImageData(imageData, 0, 0);
      presentedFrameCount++;
      callbacks.onFramePresented({ mode: '2d', physicalWidth, physicalHeight, presentedFrameCount });
      return true;
    }

    if (glContext) {
      const blit = ensureWebGl2BlitPipeline(glContext);
      if (!blit) return false;

      const gl = glContext;
      const texTarget = gl.TEXTURE_2D ?? 0x0DE1;
      const rgbaEnum = gl.RGBA ?? 0x1908;
      const ubyteEnum = gl.UNSIGNED_BYTE ?? 0x1401;
      const uploadBytes = new Uint8Array(clamped.buffer, clamped.byteOffset, Math.min(clamped.byteLength, physicalWidth * physicalHeight * 4));

      gl.viewport?.(0, 0, physicalWidth, physicalHeight);
      gl.disable?.(gl.DEPTH_TEST ?? 0x0B71);
      gl.disable?.(gl.SCISSOR_TEST ?? 0x0C11);
      gl.disable?.(gl.BLEND ?? 0x0BE2);
      gl.useProgram?.(blit.program);
      if (blit.vao && typeof gl.bindVertexArray === 'function') {
        gl.bindVertexArray(blit.vao);
      }
      gl.activeTexture?.(gl.TEXTURE0 ?? 0x84C0);
      gl.bindTexture?.(texTarget, blit.texture);
      gl.pixelStorei?.(gl.UNPACK_FLIP_Y_WEBGL ?? 0x9240, 1);
      gl.texImage2D(texTarget, 0, rgbaEnum, physicalWidth, physicalHeight, 0, rgbaEnum, ubyteEnum, uploadBytes);
      if (blit.samplerLoc !== null && typeof gl.uniform1i === 'function') {
        gl.uniform1i(blit.samplerLoc, 0);
      }
      gl.drawArrays(gl.TRIANGLES ?? 0x0004, 0, 3);
      gl.flush?.();
      presentedFrameCount++;
      callbacks.onFramePresented({ mode: 'webgl2-blit', physicalWidth, physicalHeight, presentedFrameCount });
      return true;
    }

    return false;
  }

  function presentWebGl2Frame(physicalWidth, physicalHeight) {
    if (disposed || !glContext) return false;
    if (typeof glContext.viewport === 'function') {
      glContext.viewport(0, 0, physicalWidth, physicalHeight);
    }
    if (typeof glContext.flush === 'function') {
      glContext.flush();
    }
    return true;
  }

  function scheduleAnimationFrame(customCallback) {
    if (disposed) return 0;
    const token = nextRafToken++;
    pendingRafCallbacks.set(token, typeof customCallback === 'function' ? customCallback : null);

    if (nativeRafId === 0) {
      const raf = win?.requestAnimationFrame ?? ((cb) => setTimeout(() => cb(Date.now()), 16));
      nativeRafId = raf((ts) => {
        nativeRafId = 0;
        if (disposed || pendingRafCallbacks.size === 0) return;

        const entries = [...pendingRafCallbacks.values()];
        pendingRafCallbacks.clear();

        let invokeDefaultFrame = false;
        for (const cb of entries) {
          if (typeof cb === 'function') {
            cb(ts);
          } else {
            invokeDefaultFrame = true;
          }
        }
        if (invokeDefaultFrame) {
          callbacks.onFrame(ts);
        }
      });
    }

    return token;
  }

  function cancelAnimationFrame(requestId) {
    if (!requestId || !pendingRafCallbacks.has(requestId)) return;
    pendingRafCallbacks.delete(requestId);
    if (pendingRafCallbacks.size === 0 && nativeRafId !== 0) {
      const cancel = win?.cancelAnimationFrame ?? clearTimeout;
      const handle = nativeRafId;
      nativeRafId = 0;
      cancel(handle);
    }
  }

  function setCursor(cssCursor) {
    if (canvas.style) {
      canvas.style.cursor = cssCursor || 'default';
    }
  }

  function positionImeInput(x, y, width, height) {
    if (!imeInput || !imeInput.style) return;
    const rect = getCanvasRect();
    imeInput.style.left = `${rect.left + x}px`;
    imeInput.style.top = `${rect.top + y}px`;
    imeInput.style.width = `${Math.max(1, width)}px`;
    imeInput.style.height = `${Math.max(1, height)}px`;
  }

  function showImeInput(x, y, width, height, initialText = '') {
    if (!imeInput) return;
    positionImeInput(x, y, width, height);
    imeInput.value = initialText ?? '';
    if (typeof imeInput.focus === 'function') {
      imeInput.focus({ preventScroll: true });
    }
  }

  function updateImeCaretRect(x, y, width, height) {
    positionImeInput(x, y, width, height);
  }

  function hideImeInput() {
    if (!imeInput) return;
    imeComposing = false;
    suppressTrailingInputText = null;
    imeInput.value = '';
    if (imeInput.style) {
      imeInput.style.left = '-9999px';
      imeInput.style.top = '-9999px';
    }
    if (typeof imeInput.blur === 'function') {
      imeInput.blur();
    }
  }

  function writeClipboardText(text) {
    clipboardCache = String(text ?? '');
    try {
      if (navigatorObj?.clipboard && typeof navigatorObj.clipboard.writeText === 'function') {
        const p = navigatorObj.clipboard.writeText(clipboardCache);
        if (p && typeof p.catch === 'function') p.catch(() => {});
      }
      return true;
    } catch {
      return false;
    }
  }

  function readClipboardTextSync() {
    return clipboardCache;
  }

  async function readClipboardTextAsync() {
    try {
      if (navigatorObj?.clipboard && typeof navigatorObj.clipboard.readText === 'function') {
        const text = await navigatorObj.clipboard.readText();
        clipboardCache = String(text ?? '');
        return clipboardCache;
      }
    } catch {
      // Fall back to shadow clipboard cache when browser denies Clipboard Read permission.
    }
    return clipboardCache;
  }

  async function writeClipboardTextAsync(text) {
    clipboardCache = String(text ?? '');
    try {
      if (navigatorObj?.clipboard && typeof navigatorObj.clipboard.writeText === 'function') {
        await navigatorObj.clipboard.writeText(clipboardCache);
      }
      return true;
    } catch {
      return false;
    }
  }

  async function fetchFontBytes(url) {
    if (!fetchImpl || !url) return null;
    const resp = await fetchImpl(url);
    if (!resp || !resp.ok) return null;
    const buf = await resp.arrayBuffer();
    return new Uint8Array(buf);
  }

  function applyAriaPatches(patches) {
    return ariaApplier ? ariaApplier.applyPatches(patches) : 0;
  }

  function applyAriaPatchJson(json) {
    if (!json) return 0;
    const parsed = JSON.parse(json);
    return applyAriaPatches(parsed);
  }

  function focusAriaNode(nodeId) {
    return ariaApplier ? ariaApplier.focusNode(nodeId) : false;
  }

  function getNotificationPermission() {
    const Notif = win?.Notification;
    if (typeof Notif !== 'function') return 'unsupported';
    return String(Notif.permission ?? 'default');
  }

  async function requestNotificationPermission() {
    const Notif = win?.Notification;
    if (typeof Notif !== 'function') return 'unsupported';
    if (Notif.permission === 'granted' || Notif.permission === 'denied') {
      return String(Notif.permission);
    }
    try {
      const result = await Notif.requestPermission();
      return String(result ?? Notif.permission ?? 'default');
    } catch {
      return 'denied';
    }
  }

  function showNotification(id, title, body, iconUrl, silent) {
    const Notif = win?.Notification;
    if (typeof Notif !== 'function' || Notif.permission !== 'granted') return false;
    try {
      const existing = activeNotifications.get(id);
      if (existing) {
        existing.onclose = null;
        if (typeof existing.close === 'function') {
          existing.close();
        }
      }
      const opts = { body: String(body ?? ''), tag: String(id ?? ''), silent: Boolean(silent) };
      if (iconUrl) opts.icon = String(iconUrl);
      const instance = new Notif(String(title ?? ''), opts);
      activeNotifications.set(id, instance);
      instance.onclick = () => {
        try { win?.focus?.(); } catch { /* ignore */ }
        callbacks.onNotificationActivated(String(id ?? ''), '');
      };
      instance.onclose = () => {
        if (activeNotifications.get(id) !== instance) return;
        activeNotifications.delete(id);
        callbacks.onNotificationDismissed(String(id ?? ''));
      };
      return true;
    } catch {
      return false;
    }
  }

  function dismissNotification(id) {
    const instance = activeNotifications.get(id);
    if (!instance) return false;
    activeNotifications.delete(id);
    instance.onclose = null;
    try { instance.close?.(); } catch { /* ignore */ }
    return true;
  }

  function clearNotifications() {
    for (const instance of activeNotifications.values()) {
      instance.onclose = null;
      try { instance.close?.(); } catch { /* ignore */ }
    }
    activeNotifications.clear();
  }

  function setAppBadgeCount(count) {
    try {
      const n = Math.max(0, Number(count) || 0);
      if (n > 0 && typeof navigatorObj?.setAppBadge === 'function') {
        const p = navigatorObj.setAppBadge(n);
        if (p && typeof p.catch === 'function') p.catch(() => {});
        return true;
      }
      if (n === 0 && typeof navigatorObj?.clearAppBadge === 'function') {
        const p = navigatorObj.clearAppBadge();
        if (p && typeof p.catch === 'function') p.catch(() => {});
        return true;
      }
      return false;
    } catch {
      return false;
    }
  }

  function openFilePicker(accept = '', allowMultiple = false, selectDirectory = false) {
    if (!doc || typeof doc.createElement !== 'function') {
      return Promise.resolve('[]');
    }

    return new Promise((resolve) => {
      const input = doc.createElement('input');
      input.type = 'file';
      if (accept) input.accept = String(accept);
      if (allowMultiple) input.multiple = true;
      if (selectDirectory) {
        input.webkitdirectory = true;
        input.setAttribute?.('webkitdirectory', '');
      }
      if (input.style) {
        input.style.position = 'fixed';
        input.style.left = '-9999px';
        input.style.top = '-9999px';
        input.style.opacity = '0';
      }

      let settled = false;
      const finish = (filesList) => {
        if (settled) return;
        settled = true;
        if (input.parentNode && typeof input.parentNode.removeChild === 'function') {
          input.parentNode.removeChild(input);
        }
        const items = [];
        if (filesList && filesList.length > 0) {
          for (let i = 0; i < filesList.length; i++) {
            const file = filesList[i];
            if (!file) continue;
            items.push({
              name: String(file.name ?? ''),
              sizeBytes: Number(file.size ?? 0),
              contentType: file.type ? String(file.type) : null,
              path: String(file.webkitRelativePath || file.name || ''),
            });
          }
        }
        resolve(JSON.stringify(items));
      };

      input.addEventListener?.('change', () => finish(input.files));
      input.addEventListener?.('cancel', () => finish([]));

      const mountTarget = doc.body ?? parentHost;
      if (mountTarget && typeof mountTarget.appendChild === 'function') {
        mountTarget.appendChild(input);
      }
      if (typeof input.click === 'function') {
        input.click();
      } else {
        finish([]);
      }
    });
  }

  function saveFileDownload(suggestedFileName, contentType = 'application/octet-stream', base64Content = '') {
    if (!doc || typeof doc.createElement !== 'function' || !suggestedFileName) {
      return false;
    }

    try {
      let bytes = new Uint8Array(0);
      if (base64Content && typeof atob === 'function') {
        const binary = atob(String(base64Content));
        bytes = new Uint8Array(binary.length);
        for (let i = 0; i < binary.length; i++) {
          bytes[i] = binary.charCodeAt(i);
        }
      }

      const urlApi = win?.URL ?? (typeof URL !== 'undefined' ? URL : null);
      const BlobCtor = win?.Blob ?? (typeof Blob !== 'undefined' ? Blob : null);
      let objectUrl = '';
      if (urlApi && typeof urlApi.createObjectURL === 'function' && typeof BlobCtor === 'function') {
        const blob = new BlobCtor([bytes], { type: String(contentType || 'application/octet-stream') });
        objectUrl = urlApi.createObjectURL(blob);
      }

      const anchor = doc.createElement('a');
      anchor.download = String(suggestedFileName);
      anchor.href = objectUrl || `data:${String(contentType || 'application/octet-stream')};base64,${String(base64Content || '')}`;
      if (anchor.style) {
        anchor.style.display = 'none';
      }
      const mountTarget = doc.body ?? parentHost;
      if (mountTarget && typeof mountTarget.appendChild === 'function') {
        mountTarget.appendChild(anchor);
      }
      if (typeof anchor.click === 'function') {
        anchor.click();
      }
      if (anchor.parentNode && typeof anchor.parentNode.removeChild === 'function') {
        anchor.parentNode.removeChild(anchor);
      }
      if (objectUrl && urlApi && typeof urlApi.revokeObjectURL === 'function') {
        urlApi.revokeObjectURL(objectUrl);
      }
      return true;
    } catch {
      return false;
    }
  }

  // Wire DOM listeners cleanly so dispose() removes every single handler.
  const cleanups = [];
  function listen(target, type, handler) {
    if (!target || typeof target.addEventListener !== 'function') return;
    target.addEventListener(type, handler);
    cleanups.push(() => {
      if (typeof target.removeEventListener === 'function') {
        target.removeEventListener(type, handler);
      }
    });
  }

  listen(canvas, 'pointermove', (ev) => callbacks.onPointer(normalizePointerEvent(PointerKind.Move, ev, getCanvasRect())));
  listen(canvas, 'pointerdown', (ev) => callbacks.onPointer(normalizePointerEvent(PointerKind.Down, ev, getCanvasRect())));
  listen(canvas, 'pointerup', (ev) => callbacks.onPointer(normalizePointerEvent(PointerKind.Up, ev, getCanvasRect())));
  listen(canvas, 'pointercancel', (ev) => callbacks.onPointer(normalizePointerEvent(PointerKind.Cancel, ev, getCanvasRect())));
  listen(canvas, 'pointerleave', (ev) => callbacks.onPointer(normalizePointerEvent(PointerKind.Leave, ev, getCanvasRect())));
  listen(canvas, 'wheel', (ev) => {
    if (typeof ev.preventDefault === 'function') ev.preventDefault();
    callbacks.onWheel(normalizeWheelEvent(ev, getCanvasRect()));
  });

  function dispatchBrowserDrag(phase, ev) {
    if (phase !== DragPhase.Leave && typeof ev?.preventDefault === 'function') {
      ev.preventDefault();
    }
    const payload = normalizeDragEvent(phase, ev, getCanvasRect());
    const effect = Number(callbacks.onDragDrop(payload)) || DragDropEffect.None;
    if (ev?.dataTransfer) {
      ev.dataTransfer.dropEffect = mapEffectToBrowserDropEffect(effect);
    }
    return effect;
  }

  listen(canvas, 'dragenter', (ev) => dispatchBrowserDrag(DragPhase.Enter, ev));
  listen(canvas, 'dragover', (ev) => dispatchBrowserDrag(DragPhase.Over, ev));
  listen(canvas, 'dragleave', (ev) => dispatchBrowserDrag(DragPhase.Leave, ev));
  listen(canvas, 'drop', (ev) => dispatchBrowserDrag(DragPhase.Drop, ev));

  const keyTarget = options.keyTarget ?? win;
  listen(keyTarget, 'keydown', (ev) => {
    if (imeComposing) return;
    suppressTrailingInputText = null;
    callbacks.onKey(normalizeKeyEvent(true, ev));
  });
  listen(keyTarget, 'keyup', (ev) => {
    if (imeComposing) return;
    callbacks.onKey(normalizeKeyEvent(false, ev));
  });

  if (imeInput) {
    listen(imeInput, 'compositionstart', () => {
      imeComposing = true;
      suppressTrailingInputText = null;
      callbacks.onImeCompositionStart();
    });
    listen(imeInput, 'compositionupdate', (ev) => {
      imeComposing = true;
      const text = typeof ev.data === 'string' ? ev.data : (imeInput.value ?? '');
      const caret = typeof imeInput.selectionEnd === 'number' ? imeInput.selectionEnd : text.length;
      callbacks.onImeCompositionUpdate(text, caret);
    });
    listen(imeInput, 'compositionend', (ev) => {
      imeComposing = false;
      const committed = typeof ev.data === 'string' ? ev.data : (imeInput.value ?? '');
      imeInput.value = '';
      suppressTrailingInputText = committed.length > 0 ? committed : null;
      callbacks.onImeCompositionEnd(committed);
    });
    listen(imeInput, 'input', (ev) => {
      if (imeComposing || ev?.isComposing || ev?.inputType === 'insertCompositionText') {
        // Never mutate imeInput.value while an IME composition session is active; doing so aborts CJK composition in browsers.
        return;
      }
      const inserted = typeof ev?.data === 'string' && ev.data.length > 0 ? ev.data : (imeInput.value ?? '');
      imeInput.value = '';
      if (suppressTrailingInputText !== null) {
        const expected = suppressTrailingInputText;
        suppressTrailingInputText = null;
        if (inserted === expected) {
          return;
        }
      }
      if (inserted.length > 0) {
        callbacks.onImeDirectInput(inserted);
      }
    });
  }

  listen(win, 'resize', () => {
    const rect = getCanvasRect();
    const dpr = win?.devicePixelRatio || devicePixelRatio;
    const resized = configureCanvas(rect.width || logicalWidth, rect.height || logicalHeight, dpr);
    callbacks.onResize(resized.logicalWidth, resized.logicalHeight, resized.devicePixelRatio);
  });

  configureCanvas(logicalWidth, logicalHeight, devicePixelRatio);

  function dispose() {
    if (disposed) return;
    disposed = true;
    pendingRafCallbacks.clear();
    if (nativeRafId !== 0) {
      const cancel = win?.cancelAnimationFrame ?? clearTimeout;
      cancel(nativeRafId);
      nativeRafId = 0;
    }
    if (glBlitState && glContext) {
      glContext.deleteTexture?.(glBlitState.texture);
      glContext.deleteProgram?.(glBlitState.program);
      if (glBlitState.vao) glContext.deleteVertexArray?.(glBlitState.vao);
      glBlitState = null;
    }
    for (const cleanup of cleanups) cleanup();
    cleanups.length = 0;
    if (imeInput?.parentNode && typeof imeInput.parentNode.removeChild === 'function') {
      imeInput.parentNode.removeChild(imeInput);
    }
    if (ariaContainer?.parentNode && typeof ariaContainer.parentNode.removeChild === 'function') {
      ariaContainer.parentNode.removeChild(ariaContainer);
    }
  }

  function setStatusText(text) {
    callbacks.onStatusText(String(text ?? ''));
  }

  return {
    canvas,
    imeInput,
    ariaContainer,
    ariaNodes: ariaApplier?.nodes ?? new Map(),
    supportsWebGl2: () => glContext !== null,
    getMetrics: () => ({ logicalWidth, logicalHeight, devicePixelRatio, physicalWidth: canvas.width, physicalHeight: canvas.height, presentedFrameCount }),
    getViewportWidth: () => logicalWidth,
    getViewportHeight: () => logicalHeight,
    getDevicePixelRatio: () => devicePixelRatio,
    setStatusText,
    configureCanvas,
    presentRgbaPixels,
    presentWebGl2Frame,
    scheduleAnimationFrame,
    cancelAnimationFrame,
    setCursor,
    showImeInput,
    updateImeCaretRect,
    hideImeInput,
    writeClipboardText,
    readClipboardTextSync,
    readClipboardTextAsync,
    writeClipboardTextAsync,
    fetchFontBytes,
    applyAriaPatches,
    applyAriaPatchJson,
    focusAriaNode,
    getNotificationPermission,
    requestNotificationPermission,
    showNotification,
    dismissNotification,
    clearNotifications,
    setAppBadgeCount,
    openFilePicker,
    saveFileDownload,
    dispose,
  };
}

/**
 * Registers the ES module exports expected by .NET WASM `[JSImport(..., "wowuiSkwasm")]` bindings.
 */
export function registerWasmImports(setModuleImports, host) {
  const fetchedFontSlots = new Map();
  setModuleImports('wowuiSkwasm', {
    configureCanvas: (w, h, dpr) => host.configureCanvas(w, h, dpr),
    presentRgbaPixels: (memoryView, w, h) => {
      try {
        const bytes = typeof memoryView.slice === 'function' ? memoryView.slice() : memoryView;
        host.presentRgbaPixels(bytes, w, h);
      } finally {
        if (typeof memoryView?.dispose === 'function') memoryView.dispose();
      }
    },
    presentWebGl2Frame: (w, h) => host.presentWebGl2Frame(w, h),
    scheduleAnimationFrame: () => host.scheduleAnimationFrame(),
    cancelAnimationFrame: (id) => host.cancelAnimationFrame(id),
    setCursor: (cursor) => host.setCursor(cursor),
    showImeInput: (x, y, w, h, text) => host.showImeInput(x, y, w, h, text),
    updateImeCaretRect: (x, y, w, h) => host.updateImeCaretRect(x, y, w, h),
    hideImeInput: () => host.hideImeInput(),
    writeClipboardText: (text) => host.writeClipboardText(text),
    readClipboardTextSync: () => host.readClipboardTextSync(),
    readClipboardTextAsync: () => host.readClipboardTextAsync(),
    writeClipboardTextAsync: (text) => host.writeClipboardTextAsync(text),
    fetchFontBytes: (url) => host.fetchFontBytes(url),
    fetchFontBytesToSlot: async (requestId, url) => {
      const bytes = await host.fetchFontBytes(url);
      if (!bytes || bytes.byteLength <= 0) return 0;
      fetchedFontSlots.set(requestId, bytes);
      return bytes.byteLength;
    },
    copyFetchedFontBytes: (requestId, memoryView) => {
      const bytes = fetchedFontSlots.get(requestId);
      fetchedFontSlots.delete(requestId);
      try {
        if (!bytes) return 0;
        if (typeof memoryView.set === 'function') {
          memoryView.set(bytes, 0);
          return bytes.byteLength;
        }
        return 0;
      } finally {
        if (typeof memoryView?.dispose === 'function') memoryView.dispose();
      }
    },
    applyAriaPatchJson: (json) => host.applyAriaPatchJson(json),
    focusAriaNode: (nodeId) => host.focusAriaNode(nodeId),
    getNotificationPermission: () => host.getNotificationPermission(),
    requestNotificationPermission: () => host.requestNotificationPermission(),
    showNotification: (id, title, body, iconUrl, silent) => host.showNotification(id, title, body, iconUrl, silent),
    dismissNotification: (id) => host.dismissNotification(id),
    clearNotifications: () => host.clearNotifications(),
    setAppBadgeCount: (count) => host.setAppBadgeCount(count),
    openFilePicker: (accept, allowMultiple, selectDirectory) => host.openFilePicker(accept, allowMultiple, selectDirectory),
    saveFileDownload: (name, contentType, base64Content) => host.saveFileDownload(name, contentType, base64Content),
    supportsWebGl2: () => host.supportsWebGl2(),
    getViewportWidth: () => host.getViewportWidth(),
    getViewportHeight: () => host.getViewportHeight(),
    getDevicePixelRatio: () => host.getDevicePixelRatio(),
    setStatusText: (text) => host.setStatusText(text),
  });
}
