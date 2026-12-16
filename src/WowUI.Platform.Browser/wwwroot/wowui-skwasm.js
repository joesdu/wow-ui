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
          nodes.set(id, el);
          const parent = patch.parentNodeId ? (nodes.get(patch.parentNodeId) ?? container) : container;
          if (parent && typeof parent.appendChild === 'function') {
            parent.appendChild(el);
          }
        }
        applyAttributes(el, patch);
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
  };

  let glContext = null;
  let ctx2d = null;
  if (preferWebGl2 && typeof canvas.getContext === 'function') {
    glContext = canvas.getContext('webgl2', {
      alpha: true,
      antialias: true,
      depth: false,
      stencil: true,
      preserveDrawingBuffer: false,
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
  let pendingRafId = 0;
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
      return true;
    }

    if (glContext && typeof glContext.flush === 'function') {
      glContext.flush();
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
    if (pendingRafId !== 0) return pendingRafId;

    const raf = win?.requestAnimationFrame ?? ((cb) => setTimeout(() => cb(Date.now()), 16));
    pendingRafId = raf((ts) => {
      pendingRafId = 0;
      if (disposed) return;
      if (typeof customCallback === 'function') {
        customCallback(ts);
      } else {
        callbacks.onFrame(ts);
      }
    });
    return pendingRafId;
  }

  function cancelAnimationFrame(requestId) {
    const targetId = requestId || pendingRafId;
    if (!targetId) return;
    const cancel = win?.cancelAnimationFrame ?? clearTimeout;
    cancel(targetId);
    if (targetId === pendingRafId) {
      pendingRafId = 0;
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
        void navigatorObj.clipboard.writeText(clipboardCache);
      }
      return true;
    } catch {
      return false;
    }
  }

  function readClipboardTextSync() {
    return clipboardCache;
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

  const keyTarget = options.keyTarget ?? win;
  listen(keyTarget, 'keydown', (ev) => {
    if (imeComposing) return;
    callbacks.onKey(normalizeKeyEvent(true, ev));
  });
  listen(keyTarget, 'keyup', (ev) => {
    if (imeComposing) return;
    callbacks.onKey(normalizeKeyEvent(false, ev));
  });

  if (imeInput) {
    listen(imeInput, 'compositionstart', () => {
      imeComposing = true;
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
      callbacks.onImeCompositionEnd(committed);
    });
    listen(imeInput, 'input', (ev) => {
      if (imeComposing || ev?.isComposing) return;
      const inserted = typeof ev?.data === 'string' && ev.data.length > 0 ? ev.data : (imeInput.value ?? '');
      imeInput.value = '';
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
    cancelAnimationFrame(pendingRafId);
    for (const cleanup of cleanups) cleanup();
    cleanups.length = 0;
    if (imeInput?.parentNode && typeof imeInput.parentNode.removeChild === 'function') {
      imeInput.parentNode.removeChild(imeInput);
    }
    if (ariaContainer?.parentNode && typeof ariaContainer.parentNode.removeChild === 'function') {
      ariaContainer.parentNode.removeChild(ariaContainer);
    }
  }

  return {
    canvas,
    imeInput,
    ariaContainer,
    ariaNodes: ariaApplier?.nodes ?? new Map(),
    supportsWebGl2: () => glContext !== null,
    getMetrics: () => ({ logicalWidth, logicalHeight, devicePixelRatio, physicalWidth: canvas.width, physicalHeight: canvas.height }),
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
    fetchFontBytes,
    applyAriaPatches,
    applyAriaPatchJson,
    focusAriaNode,
    dispose,
  };
}

/**
 * Registers the ES module exports expected by .NET WASM `[JSImport(..., "wowuiSkwasm")]` bindings.
 */
export function registerWasmImports(setModuleImports, host) {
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
    fetchFontBytes: (url) => host.fetchFontBytes(url),
    applyAriaPatchJson: (json) => host.applyAriaPatchJson(json),
    focusAriaNode: (nodeId) => host.focusAriaNode(nodeId),
    supportsWebGl2: () => host.supportsWebGl2(),
  });
}
