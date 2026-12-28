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

const SYSTEM_UI_FONT_STACK = 'system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", "PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC", sans-serif';
const SYSTEM_MONO_FONT_STACK = 'ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, "Liberation Mono", monospace';
const SYSTEM_EMOJI_FONT_STACK = '"Apple Color Emoji", "Segoe UI Emoji", "Segoe UI Symbol", "Noto Color Emoji", sans-serif';

export function buildSystemCssFont(fontFamily, fontSizePx, fontWeight = 400, italic = false) {
  const raw = String(fontFamily ?? '').trim().replace(/^['"]+|['"]+$/g, '').trim();
  const lower = raw.toLowerCase();
  let stack;
  if (!raw || lower === 'wowuisans' || lower === 'wowuicjk' || lower === 'system-ui' || lower === 'sans-serif' || lower === 'ui-sans-serif') {
    stack = SYSTEM_UI_FONT_STACK;
  } else if (lower === 'segoe ui') {
    stack = `"Segoe UI", ${SYSTEM_UI_FONT_STACK}`;
  } else if (lower === 'inter') {
    stack = `"Inter", ${SYSTEM_UI_FONT_STACK}`;
  } else if (lower === 'wowuimono' || lower === 'consolas' || lower === 'monospace' || lower === 'ui-monospace') {
    stack = SYSTEM_MONO_FONT_STACK;
  } else if (lower === 'wowuiemoji' || lower === 'emoji' || lower === 'segoe ui emoji' || lower === 'apple color emoji' || lower === 'noto color emoji') {
    stack = SYSTEM_EMOJI_FONT_STACK;
  } else if (raw.includes(',')) {
    stack = `${raw}, ${SYSTEM_UI_FONT_STACK}`;
  } else {
    stack = `"${raw.replace(/"/g, '')}", ${SYSTEM_UI_FONT_STACK}`;
  }

  const weight = Math.max(100, Math.min(900, Math.round(Number(fontWeight) || 400)));
  const size = Math.max(1, Number(fontSizePx) || 14);
  return `${italic ? 'italic ' : ''}${weight} ${size}px ${stack}`;
}

/**
 * Creates a self-contained WowUI Browser WebGL2 / Skwasm host attached to a <canvas> element.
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

  let glContext = options.gl ?? null;
  let ctx2d = null;
  if (!glContext && preferWebGl2 && typeof canvas.getContext === 'function') {
    const contextAttrs = options.webGlContextAttributes ?? {
      alpha: false,
      antialias: false,
      depth: false,
      stencil: false,
      premultipliedAlpha: true,
      preserveDrawingBuffer: true,
    };
    glContext = canvas.getContext('webgl2', contextAttrs);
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
  let glSdfState = null;
  let typoCanvas = null;
  let typoCtx2d = null;
  let typoAttempted = false;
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

  function supportsWebGl2Readback() {
    return Boolean(!disposed && glContext && typeof glContext.readPixels === 'function');
  }

  function ensureTypographyContext(minWidth = 128, minHeight = 128) {
    const reqW = Math.max(32, Math.min(512, Math.ceil(minWidth)));
    const reqH = Math.max(32, Math.min(512, Math.ceil(minHeight)));

    if (!typoCtx2d && !typoAttempted) {
      typoAttempted = true;
      if (typeof options.createTypographyCanvas === 'function') {
        typoCanvas = options.createTypographyCanvas(reqW, reqH);
      } else if (typeof OffscreenCanvas === 'function') {
        try {
          typoCanvas = new OffscreenCanvas(reqW, reqH);
        } catch {
          typoCanvas = null;
        }
      }
      if (!typoCanvas && doc && typeof doc.createElement === 'function') {
        const candidate = doc.createElement('canvas');
        if (candidate && typeof candidate.getContext === 'function') {
          candidate.width = reqW;
          candidate.height = reqH;
          typoCanvas = candidate;
        }
      }
      if (typoCanvas && typeof typoCanvas.getContext === 'function') {
        typoCtx2d = typoCanvas.getContext('2d', { willReadFrequently: true }) ?? typoCanvas.getContext('2d') ?? null;
      }
    }

    if (typoCanvas && typoCtx2d) {
      if ((typoCanvas.width || 0) < reqW) typoCanvas.width = reqW;
      if ((typoCanvas.height || 0) < reqH) typoCanvas.height = reqH;
    }
    return typoCtx2d;
  }

  function supportsCanvasTypography() {
    if (disposed) return false;
    const ctx = ensureTypographyContext(64, 64);
    return Boolean(ctx && typeof ctx.measureText === 'function');
  }

  function measureSystemText(text, fontFamily, fontSizePx, fontWeight = 400, italic = false) {
    if (disposed) return -1;
    if (!text) return 0;
    const ctx = ensureTypographyContext(64, 64);
    if (!ctx || typeof ctx.measureText !== 'function') return -1;
    ctx.font = buildSystemCssFont(fontFamily, fontSizePx, fontWeight, italic);
    const m = ctx.measureText(String(text));
    const w = Number(m?.width);
    return Number.isFinite(w) && w >= 0 ? w : -1;
  }

  function rasterizeSystemGlyph(clusterText, fontFamily, fontSizePhysPx, fontWeight = 400, italic = false) {
    if (disposed || !clusterText) return null;
    const sizePx = Math.max(1, Number(fontSizePhysPx) || 14);
    const maxDim = Math.max(32, Math.min(256, Math.ceil(sizePx * 3)));
    const ctx = ensureTypographyContext(maxDim, maxDim);
    if (!ctx || typeof ctx.measureText !== 'function' || typeof ctx.fillText !== 'function' || typeof ctx.getImageData !== 'function') {
      return null;
    }

    const cssFont = buildSystemCssFont(fontFamily, sizePx, fontWeight, italic);
    ctx.font = cssFont;
    ctx.textBaseline = 'alphabetic';
    ctx.textAlign = 'left';

    const m = ctx.measureText(String(clusterText));
    const advanceXPhys = Math.max(0, Number(m?.width) || 0);
    const abbLeft = typeof m?.actualBoundingBoxLeft === 'number' && Number.isFinite(m.actualBoundingBoxLeft)
      ? m.actualBoundingBoxLeft
      : 2;
    const abbRight = typeof m?.actualBoundingBoxRight === 'number' && Number.isFinite(m.actualBoundingBoxRight)
      ? m.actualBoundingBoxRight
      : Math.ceil(advanceXPhys) + 2;
    const abbAscent = typeof m?.actualBoundingBoxAscent === 'number' && Number.isFinite(m.actualBoundingBoxAscent) && m.actualBoundingBoxAscent > 0
      ? m.actualBoundingBoxAscent
      : Math.ceil(sizePx * 0.95);
    const abbDescent = typeof m?.actualBoundingBoxDescent === 'number' && Number.isFinite(m.actualBoundingBoxDescent) && m.actualBoundingBoxDescent >= 0
      ? m.actualBoundingBoxDescent
      : Math.ceil(sizePx * 0.35);

    const padLeft = Math.max(2, Math.ceil(abbLeft) + 2);
    const padRight = Math.max(2, Math.ceil(abbRight) + 2);
    const padTop = Math.max(2, Math.ceil(abbAscent) + 2);
    const padBottom = Math.max(2, Math.ceil(abbDescent) + 2);
    const boxW = Math.min(maxDim, Math.max(4, padLeft + padRight));
    const boxH = Math.min(maxDim, Math.max(4, padTop + padBottom));

    ensureTypographyContext(boxW, boxH);
    ctx.font = cssFont;
    ctx.textBaseline = 'alphabetic';
    ctx.textAlign = 'left';
    ctx.clearRect(0, 0, boxW, boxH);
    ctx.fillStyle = '#FFFFFF';
    const drawX = Math.min(boxW - 2, padLeft);
    const drawY = Math.min(boxH - 2, padTop);
    ctx.fillText(String(clusterText), drawX, drawY);

    const imgData = ctx.getImageData(0, 0, boxW, boxH);
    const data = imgData?.data;
    if (!data || data.length < boxW * boxH * 4) {
      return null;
    }

    let minX = boxW;
    let minY = boxH;
    let maxX = -1;
    let maxY = -1;
    let isColorRgba = false;

    for (let y = 0; y < boxH; y++) {
      const rowOff = y * boxW * 4;
      for (let x = 0; x < boxW; x++) {
        const idx = rowOff + x * 4;
        const a = data[idx + 3];
        if (a === 0) continue;
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
        if (!isColorRgba) {
          const r = data[idx];
          const g = data[idx + 1];
          const b = data[idx + 2];
          if (Math.abs(r - g) > 2 || Math.abs(g - b) > 2 || (a > 32 && r < 245 && g < 245 && b < 245)) {
            isColorRgba = true;
          }
        }
      }
    }

    if (maxX < minX || maxY < minY) {
      return {
        pixelWidth: 0,
        pixelHeight: 0,
        bearingXPhys: 0,
        bearingYPhys: 0,
        advanceXPhys,
        isColorRgba: false,
        pixels: new Uint8Array(0),
      };
    }

    const trimW = maxX - minX + 1;
    const trimH = maxY - minY + 1;
    const bearingXPhys = minX - drawX;
    const bearingYPhys = minY - drawY;

    if (isColorRgba) {
      const outRgba = new Uint8Array(trimW * trimH * 4);
      let dst = 0;
      for (let y = minY; y <= maxY; y++) {
        const rowOff = y * boxW * 4;
        for (let x = minX; x <= maxX; x++) {
          const si = rowOff + x * 4;
          const a = data[si + 3];
          outRgba[dst] = ((data[si] * a + 127) / 255) | 0;
          outRgba[dst + 1] = ((data[si + 1] * a + 127) / 255) | 0;
          outRgba[dst + 2] = ((data[si + 2] * a + 127) / 255) | 0;
          outRgba[dst + 3] = a;
          dst += 4;
        }
      }
      return {
        pixelWidth: trimW,
        pixelHeight: trimH,
        bearingXPhys,
        bearingYPhys,
        advanceXPhys,
        isColorRgba: true,
        pixels: outRgba,
      };
    }

    const outR8 = new Uint8Array(trimW * trimH);
    let dst = 0;
    for (let y = minY; y <= maxY; y++) {
      const rowOff = y * boxW * 4;
      for (let x = minX; x <= maxX; x++) {
        outR8[dst++] = data[rowOff + x * 4 + 3];
      }
    }
    return {
      pixelWidth: trimW,
      pixelHeight: trimH,
      bearingXPhys,
      bearingYPhys,
      advanceXPhys,
      isColorRgba: false,
      pixels: outR8,
    };
  }

  function releaseSdfOffscreenLayers(gl, state) {
    if (!gl || !state) return;
    for (const entry of state.offscreenLayers) {
      if (!entry) continue;
      if (entry.fbo) gl.deleteFramebuffer?.(entry.fbo);
      if (entry.texture) gl.deleteTexture?.(entry.texture);
    }
    state.offscreenLayers.length = 0;
  }

  function teardownGpuSdfPipeline() {
    if (!glSdfState || !glContext) {
      glSdfState = null;
      return;
    }
    const gl = glContext;
    const s = glSdfState;
    releaseSdfOffscreenLayers(gl, s);
    for (const entry of s.textures.values()) {
      if (entry?.texture) gl.deleteTexture?.(entry.texture);
    }
    s.textures.clear();
    if (s.r8Tex) gl.deleteTexture?.(s.r8Tex);
    if (s.rgbaTex) gl.deleteTexture?.(s.rgbaTex);
    if (s.defaultR8Tex) gl.deleteTexture?.(s.defaultR8Tex);
    if (s.defaultRgbaTex) gl.deleteTexture?.(s.defaultRgbaTex);
    if (s.rootVbo) gl.deleteBuffer?.(s.rootVbo);
    if (s.offscreenVbo) gl.deleteBuffer?.(s.offscreenVbo);
    if (s.ubo) gl.deleteBuffer?.(s.ubo);
    if (s.linearSampler) gl.deleteSampler?.(s.linearSampler);
    if (s.nearestSampler) gl.deleteSampler?.(s.nearestSampler);
    if (s.vao) gl.deleteVertexArray?.(s.vao);
    if (s.program) gl.deleteProgram?.(s.program);
    glSdfState = null;
  }

  function initGpuSdfPipeline(vsSource, fsSource) {
    if (disposed || !glContext || !vsSource || !fsSource) return false;
    const gl = glContext;
    if (typeof gl.createShader !== 'function'
      || typeof gl.createProgram !== 'function'
      || typeof gl.createBuffer !== 'function'
      || typeof gl.createTexture !== 'function'
      || typeof gl.drawArraysInstanced !== 'function') {
      return false;
    }

    if (glSdfState && glSdfState.vsSource === vsSource && glSdfState.fsSource === fsSource) {
      return true;
    }
    teardownGpuSdfPipeline();

    const VERTEX_SHADER = gl.VERTEX_SHADER ?? 0x8B31;
    const FRAGMENT_SHADER = gl.FRAGMENT_SHADER ?? 0x8B30;
    const COMPILE_STATUS = gl.COMPILE_STATUS ?? 0x8B81;
    const LINK_STATUS = gl.LINK_STATUS ?? 0x8B82;
    const TEXTURE_2D = gl.TEXTURE_2D ?? 0x0DE1;
    const TEXTURE_MIN_FILTER = gl.TEXTURE_MIN_FILTER ?? 0x2801;
    const TEXTURE_MAG_FILTER = gl.TEXTURE_MAG_FILTER ?? 0x2800;
    const TEXTURE_WRAP_S = gl.TEXTURE_WRAP_S ?? 0x2802;
    const TEXTURE_WRAP_T = gl.TEXTURE_WRAP_T ?? 0x2803;
    const CLAMP_TO_EDGE = gl.CLAMP_TO_EDGE ?? 0x812F;
    const LINEAR = gl.LINEAR ?? 0x2601;
    const NEAREST = gl.NEAREST ?? 0x2600;
    const R8 = gl.R8 ?? 0x8229;
    const RED = gl.RED ?? 0x1903;
    const RGBA8 = gl.RGBA8 ?? 0x8058;
    const RGBA = gl.RGBA ?? 0x1908;
    const UNSIGNED_BYTE = gl.UNSIGNED_BYTE ?? 0x1401;
    const UNIFORM_BUFFER = gl.UNIFORM_BUFFER ?? 0x8A11;
    const DYNAMIC_DRAW = gl.DYNAMIC_DRAW ?? 0x88E8;
    const UNPACK_ALIGNMENT = gl.UNPACK_ALIGNMENT ?? 0x0CF5;
    const UNPACK_ROW_LENGTH = gl.UNPACK_ROW_LENGTH ?? 0x0CF2;
    const UNPACK_FLIP_Y_WEBGL = gl.UNPACK_FLIP_Y_WEBGL ?? 0x9240;
    const UNPACK_PREMULTIPLY_ALPHA_WEBGL = gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL ?? 0x9241;

    const vs = gl.createShader(VERTEX_SHADER);
    gl.shaderSource?.(vs, vsSource);
    gl.compileShader?.(vs);
    if (typeof gl.getShaderParameter === 'function' && !gl.getShaderParameter(vs, COMPILE_STATUS)) {
      const log = typeof gl.getShaderInfoLog === 'function' ? gl.getShaderInfoLog(vs) : '';
      console.error('[WowUI WebGL2 SDF] Vertex shader compile error:', log);
      gl.deleteShader?.(vs);
      return false;
    }

    const fs = gl.createShader(FRAGMENT_SHADER);
    gl.shaderSource?.(fs, fsSource);
    gl.compileShader?.(fs);
    if (typeof gl.getShaderParameter === 'function' && !gl.getShaderParameter(fs, COMPILE_STATUS)) {
      const log = typeof gl.getShaderInfoLog === 'function' ? gl.getShaderInfoLog(fs) : '';
      console.error('[WowUI WebGL2 SDF] Fragment shader compile error:', log);
      gl.deleteShader?.(vs);
      gl.deleteShader?.(fs);
      return false;
    }

    const program = gl.createProgram();
    gl.attachShader?.(program, vs);
    gl.attachShader?.(program, fs);
    gl.linkProgram?.(program);
    gl.deleteShader?.(vs);
    gl.deleteShader?.(fs);

    if (typeof gl.getProgramParameter === 'function' && !gl.getProgramParameter(program, LINK_STATUS)) {
      const log = typeof gl.getProgramInfoLog === 'function' ? gl.getProgramInfoLog(program) : '';
      console.error('[WowUI WebGL2 SDF] Program link error:', log);
      gl.deleteProgram?.(program);
      return false;
    }

    gl.useProgram?.(program);

    let ubo = null;
    let usesUbo = false;
    if (typeof gl.getUniformBlockIndex === 'function' && typeof gl.uniformBlockBinding === 'function') {
      const blockIdx = gl.getUniformBlockIndex(program, 'BatchConstants');
      if (typeof blockIdx === 'number' && blockIdx >= 0 && blockIdx !== 0xFFFFFFFF) {
        gl.uniformBlockBinding(program, blockIdx, 0);
        ubo = gl.createBuffer();
        gl.bindBuffer?.(UNIFORM_BUFFER, ubo);
        gl.bufferData?.(UNIFORM_BUFFER, 96, DYNAMIC_DRAW);
        gl.bindBufferBase?.(UNIFORM_BUFFER, 0, ubo);
        usesUbo = true;
      }
    }

    if (typeof gl.getUniformLocation === 'function' && typeof gl.uniform1i === 'function') {
      const r8Loc = gl.getUniformLocation(program, 'u_r8Atlas');
      if (r8Loc !== null && r8Loc !== undefined) gl.uniform1i(r8Loc, 1);
      const rgbaLoc = gl.getUniformLocation(program, 'u_rgbaAtlas');
      if (rgbaLoc !== null && rgbaLoc !== undefined) gl.uniform1i(rgbaLoc, 2);
      const activeLoc = gl.getUniformLocation(program, 'u_activeTex');
      if (activeLoc !== null && activeLoc !== undefined) gl.uniform1i(activeLoc, 3);
    }

    const vao = typeof gl.createVertexArray === 'function' ? gl.createVertexArray() : null;
    if (vao) gl.bindVertexArray?.(vao);

    for (let loc = 0; loc < 8; loc++) {
      gl.enableVertexAttribArray?.(loc);
      gl.vertexAttribDivisor?.(loc, 1);
    }

    const rootVbo = gl.createBuffer();
    const offscreenVbo = gl.createBuffer();

    let linearSampler = null;
    let nearestSampler = null;
    if (typeof gl.createSampler === 'function' && typeof gl.samplerParameteri === 'function') {
      linearSampler = gl.createSampler();
      gl.samplerParameteri(linearSampler, TEXTURE_MIN_FILTER, LINEAR);
      gl.samplerParameteri(linearSampler, TEXTURE_MAG_FILTER, LINEAR);
      gl.samplerParameteri(linearSampler, TEXTURE_WRAP_S, CLAMP_TO_EDGE);
      gl.samplerParameteri(linearSampler, TEXTURE_WRAP_T, CLAMP_TO_EDGE);

      nearestSampler = gl.createSampler();
      gl.samplerParameteri(nearestSampler, TEXTURE_MIN_FILTER, NEAREST);
      gl.samplerParameteri(nearestSampler, TEXTURE_MAG_FILTER, NEAREST);
      gl.samplerParameteri(nearestSampler, TEXTURE_WRAP_S, CLAMP_TO_EDGE);
      gl.samplerParameteri(nearestSampler, TEXTURE_WRAP_T, CLAMP_TO_EDGE);
    }

    gl.pixelStorei?.(UNPACK_FLIP_Y_WEBGL, 0);
    gl.pixelStorei?.(UNPACK_PREMULTIPLY_ALPHA_WEBGL, 0);
    gl.pixelStorei?.(UNPACK_ROW_LENGTH, 0);

    const defaultR8Tex = gl.createTexture();
    gl.bindTexture?.(TEXTURE_2D, defaultR8Tex);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_MIN_FILTER, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_MAG_FILTER, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_S, CLAMP_TO_EDGE);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_T, CLAMP_TO_EDGE);
    gl.pixelStorei?.(UNPACK_ALIGNMENT, 1);
    gl.texImage2D(TEXTURE_2D, 0, R8, 1, 1, 0, RED, UNSIGNED_BYTE, new Uint8Array([255]));

    const defaultRgbaTex = gl.createTexture();
    gl.bindTexture?.(TEXTURE_2D, defaultRgbaTex);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_MIN_FILTER, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_MAG_FILTER, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_S, CLAMP_TO_EDGE);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_T, CLAMP_TO_EDGE);
    gl.pixelStorei?.(UNPACK_ALIGNMENT, 4);
    gl.texImage2D(TEXTURE_2D, 0, RGBA8, 1, 1, 0, RGBA, UNSIGNED_BYTE, new Uint8Array([255, 255, 255, 255]));

    if (vao) gl.bindVertexArray?.(null);

    glSdfState = {
      vsSource,
      fsSource,
      program,
      vao,
      ubo,
      usesUbo,
      uboFloats: new Float32Array(20),
      rootVbo,
      rootVboByteCap: 0,
      offscreenVbo,
      offscreenVboByteCap: 0,
      linearSampler,
      nearestSampler,
      defaultR8Tex,
      defaultRgbaTex,
      r8Tex: null,
      r8Width: 0,
      r8Height: 0,
      r8Version: 0,
      rgbaTex: null,
      rgbaWidth: 0,
      rgbaHeight: 0,
      rgbaVersion: 0,
      textures: new Map(),
      nextTexHandle: 1,
      offscreenLayers: [],
    };
    return true;
  }

  function resizeWebGl2Viewport(physicalWidth, physicalHeight, nextDpr) {
    if (disposed) return;
    if (Number(nextDpr) > 0) {
      devicePixelRatio = Math.max(0.5, Number(nextDpr));
    }
    const w = Math.max(0, Math.floor(Number(physicalWidth) || 0));
    const h = Math.max(0, Math.floor(Number(physicalHeight) || 0));
    if (w <= 0 || h <= 0) {
      trimGpuSdfResources();
      return;
    }
    if (canvas.width !== w) canvas.width = w;
    if (canvas.height !== h) canvas.height = h;
    if (glContext && typeof glContext.viewport === 'function') {
      glContext.viewport(0, 0, w, h);
    }
  }

  function uploadGpuAtlas(isColorRgba, fullWidth, fullHeight, pixelBytes, dirtyX, dirtyY, dirtyW, dirtyH, version) {
    if (disposed || !glContext || !glSdfState || !pixelBytes || fullWidth <= 0 || fullHeight <= 0) return false;
    const gl = glContext;
    const s = glSdfState;
    const TEXTURE_2D = gl.TEXTURE_2D ?? 0x0DE1;
    const TEXTURE_MIN_FILTER = gl.TEXTURE_MIN_FILTER ?? 0x2801;
    const TEXTURE_MAG_FILTER = gl.TEXTURE_MAG_FILTER ?? 0x2800;
    const TEXTURE_WRAP_S = gl.TEXTURE_WRAP_S ?? 0x2802;
    const TEXTURE_WRAP_T = gl.TEXTURE_WRAP_T ?? 0x2803;
    const CLAMP_TO_EDGE = gl.CLAMP_TO_EDGE ?? 0x812F;
    const LINEAR = gl.LINEAR ?? 0x2601;
    const R8 = gl.R8 ?? 0x8229;
    const RED = gl.RED ?? 0x1903;
    const RGBA8 = gl.RGBA8 ?? 0x8058;
    const RGBA = gl.RGBA ?? 0x1908;
    const UNSIGNED_BYTE = gl.UNSIGNED_BYTE ?? 0x1401;
    const UNPACK_ALIGNMENT = gl.UNPACK_ALIGNMENT ?? 0x0CF5;
    const UNPACK_ROW_LENGTH = gl.UNPACK_ROW_LENGTH ?? 0x0CF2;
    const UNPACK_FLIP_Y_WEBGL = gl.UNPACK_FLIP_Y_WEBGL ?? 0x9240;
    const UNPACK_PREMULTIPLY_ALPHA_WEBGL = gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL ?? 0x9241;

    const bpp = isColorRgba ? 4 : 1;
    const internalFormat = isColorRgba ? RGBA8 : R8;
    const format = isColorRgba ? RGBA : RED;
    const src = pixelBytes instanceof Uint8Array
      ? pixelBytes
      : new Uint8Array(pixelBytes.buffer, pixelBytes.byteOffset, pixelBytes.byteLength);

    gl.pixelStorei?.(UNPACK_FLIP_Y_WEBGL, 0);
    gl.pixelStorei?.(UNPACK_PREMULTIPLY_ALPHA_WEBGL, 0);
    gl.pixelStorei?.(UNPACK_ALIGNMENT, bpp);

    let tex = isColorRgba ? s.rgbaTex : s.r8Tex;
    const curW = isColorRgba ? s.rgbaWidth : s.r8Width;
    const curH = isColorRgba ? s.rgbaHeight : s.r8Height;
    const needsFullRecreate = !tex || curW !== fullWidth || curH !== fullHeight
      || (dirtyX === 0 && dirtyY === 0 && dirtyW === fullWidth && dirtyH === fullHeight && src.byteLength >= fullWidth * fullHeight * bpp);

    if (needsFullRecreate && src.byteLength >= fullWidth * fullHeight * bpp) {
      if (tex && (curW !== fullWidth || curH !== fullHeight)) {
        gl.deleteTexture?.(tex);
        tex = null;
      }
      if (!tex) {
        tex = gl.createTexture();
        gl.bindTexture?.(TEXTURE_2D, tex);
        gl.texParameteri?.(TEXTURE_2D, TEXTURE_MIN_FILTER, LINEAR);
        gl.texParameteri?.(TEXTURE_2D, TEXTURE_MAG_FILTER, LINEAR);
        gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_S, CLAMP_TO_EDGE);
        gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_T, CLAMP_TO_EDGE);
      } else {
        gl.bindTexture?.(TEXTURE_2D, tex);
      }
      gl.pixelStorei?.(UNPACK_ROW_LENGTH, 0);
      gl.texImage2D(TEXTURE_2D, 0, internalFormat, fullWidth, fullHeight, 0, format, UNSIGNED_BYTE, src.subarray(0, fullWidth * fullHeight * bpp));
    } else if (tex && dirtyW > 0 && dirtyH > 0) {
      const x0 = Math.max(0, Math.min(fullWidth, dirtyX));
      const y0 = Math.max(0, Math.min(fullHeight, dirtyY));
      const w = Math.max(0, Math.min(fullWidth - x0, dirtyW));
      const h = Math.max(0, Math.min(fullHeight - y0, dirtyH));
      if (w > 0 && h > 0) {
        gl.bindTexture?.(TEXTURE_2D, tex);
        const packedSubBytes = w * h * bpp;
        if (src.byteLength === packedSubBytes) {
          gl.pixelStorei?.(UNPACK_ROW_LENGTH, 0);
          gl.texSubImage2D(TEXTURE_2D, 0, x0, y0, w, h, format, UNSIGNED_BYTE, src);
        } else if (src.byteLength >= fullWidth * fullHeight * bpp) {
          gl.pixelStorei?.(UNPACK_ROW_LENGTH, fullWidth);
          const srcOffset = (y0 * fullWidth + x0) * bpp;
          gl.texSubImage2D(TEXTURE_2D, 0, x0, y0, w, h, format, UNSIGNED_BYTE, src, srcOffset);
          gl.pixelStorei?.(UNPACK_ROW_LENGTH, 0);
        }
      }
    }

    if (isColorRgba) {
      s.rgbaTex = tex;
      s.rgbaWidth = fullWidth;
      s.rgbaHeight = fullHeight;
      s.rgbaVersion = version >>> 0;
    } else {
      s.r8Tex = tex;
      s.r8Width = fullWidth;
      s.r8Height = fullHeight;
      s.r8Version = version >>> 0;
    }
    return true;
  }

  function uploadGpuTexture(existingHandle, width, height, premulRgbaBytes) {
    if (disposed || !glContext || !glSdfState || !premulRgbaBytes || width <= 0 || height <= 0) return 0;
    const gl = glContext;
    const s = glSdfState;
    const byteLen = width * height * 4;
    if (premulRgbaBytes.byteLength < byteLen) return 0;

    const TEXTURE_2D = gl.TEXTURE_2D ?? 0x0DE1;
    const TEXTURE_MIN_FILTER = gl.TEXTURE_MIN_FILTER ?? 0x2801;
    const TEXTURE_MAG_FILTER = gl.TEXTURE_MAG_FILTER ?? 0x2800;
    const TEXTURE_WRAP_S = gl.TEXTURE_WRAP_S ?? 0x2802;
    const TEXTURE_WRAP_T = gl.TEXTURE_WRAP_T ?? 0x2803;
    const CLAMP_TO_EDGE = gl.CLAMP_TO_EDGE ?? 0x812F;
    const LINEAR = gl.LINEAR ?? 0x2601;
    const RGBA8 = gl.RGBA8 ?? 0x8058;
    const RGBA = gl.RGBA ?? 0x1908;
    const UNSIGNED_BYTE = gl.UNSIGNED_BYTE ?? 0x1401;

    gl.pixelStorei?.(gl.UNPACK_FLIP_Y_WEBGL ?? 0x9240, 0);
    gl.pixelStorei?.(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL ?? 0x9241, 0);
    gl.pixelStorei?.(gl.UNPACK_ROW_LENGTH ?? 0x0CF2, 0);
    gl.pixelStorei?.(gl.UNPACK_ALIGNMENT ?? 0x0CF5, 4);

    const src = premulRgbaBytes instanceof Uint8Array
      ? premulRgbaBytes.subarray(0, byteLen)
      : new Uint8Array(premulRgbaBytes.buffer, premulRgbaBytes.byteOffset, byteLen);

    const handleNum = Number(existingHandle) || 0;
    if (handleNum > 0 && s.textures.has(handleNum)) {
      const existing = s.textures.get(handleNum);
      if (existing.width === width && existing.height === height && existing.texture) {
        gl.bindTexture?.(TEXTURE_2D, existing.texture);
        gl.texSubImage2D(TEXTURE_2D, 0, 0, 0, width, height, RGBA, UNSIGNED_BYTE, src);
        return handleNum;
      }
      if (existing.texture) gl.deleteTexture?.(existing.texture);
      s.textures.delete(handleNum);
    }

    const tex = gl.createTexture();
    if (!tex) return 0;
    gl.bindTexture?.(TEXTURE_2D, tex);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_MIN_FILTER, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_MAG_FILTER, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_S, CLAMP_TO_EDGE);
    gl.texParameteri?.(TEXTURE_2D, TEXTURE_WRAP_T, CLAMP_TO_EDGE);
    gl.texImage2D(TEXTURE_2D, 0, RGBA8, width, height, 0, RGBA, UNSIGNED_BYTE, src);

    const handle = handleNum > 0 ? handleNum : s.nextTexHandle++;
    if (handle >= s.nextTexHandle) s.nextTexHandle = handle + 1;
    s.textures.set(handle, { texture: tex, width, height });
    return handle;
  }

  function releaseGpuTexture(textureHandle) {
    if (!glContext || !glSdfState) return;
    const handle = Number(textureHandle) || 0;
    if (handle <= 0) return;
    const entry = glSdfState.textures.get(handle);
    if (entry) {
      glSdfState.textures.delete(handle);
      if (entry.texture) glContext.deleteTexture?.(entry.texture);
    }
  }

  function ensureOffscreenLayerTarget(gl, state, layerIndex, width, height) {
    while (state.offscreenLayers.length <= layerIndex) {
      state.offscreenLayers.push(null);
    }
    const existing = state.offscreenLayers[layerIndex];
    if (existing && existing.fbo && existing.texture && existing.width === width && existing.height === height) {
      return existing;
    }
    if (existing) {
      if (existing.fbo) gl.deleteFramebuffer?.(existing.fbo);
      if (existing.texture) gl.deleteTexture?.(existing.texture);
      state.offscreenLayers[layerIndex] = null;
    }

    const TEXTURE_2D = gl.TEXTURE_2D ?? 0x0DE1;
    const FRAMEBUFFER = gl.FRAMEBUFFER ?? 0x8D40;
    const COLOR_ATTACHMENT0 = gl.COLOR_ATTACHMENT0 ?? 0x8CE0;
    const FRAMEBUFFER_COMPLETE = gl.FRAMEBUFFER_COMPLETE ?? 0x8CD5;
    const RGBA8 = gl.RGBA8 ?? 0x8058;
    const RGBA = gl.RGBA ?? 0x1908;
    const UNSIGNED_BYTE = gl.UNSIGNED_BYTE ?? 0x1401;
    const LINEAR = gl.LINEAR ?? 0x2601;
    const CLAMP_TO_EDGE = gl.CLAMP_TO_EDGE ?? 0x812F;

    const tex = gl.createTexture();
    if (!tex) return null;
    gl.bindTexture?.(TEXTURE_2D, tex);
    gl.texParameteri?.(TEXTURE_2D, gl.TEXTURE_MIN_FILTER ?? 0x2801, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, gl.TEXTURE_MAG_FILTER ?? 0x2800, LINEAR);
    gl.texParameteri?.(TEXTURE_2D, gl.TEXTURE_WRAP_S ?? 0x2802, CLAMP_TO_EDGE);
    gl.texParameteri?.(TEXTURE_2D, gl.TEXTURE_WRAP_T ?? 0x2803, CLAMP_TO_EDGE);
    gl.texImage2D(TEXTURE_2D, 0, RGBA8, width, height, 0, RGBA, UNSIGNED_BYTE, null);

    const fbo = gl.createFramebuffer?.();
    if (!fbo) {
      gl.deleteTexture?.(tex);
      return null;
    }
    gl.bindFramebuffer?.(FRAMEBUFFER, fbo);
    gl.framebufferTexture2D?.(FRAMEBUFFER, COLOR_ATTACHMENT0, TEXTURE_2D, tex, 0);
    if (typeof gl.checkFramebufferStatus === 'function' && gl.checkFramebufferStatus(FRAMEBUFFER) !== FRAMEBUFFER_COMPLETE) {
      gl.deleteFramebuffer?.(fbo);
      gl.deleteTexture?.(tex);
      return null;
    }

    const created = { fbo, texture: tex, width, height };
    state.offscreenLayers[layerIndex] = created;
    return created;
  }

  function submitGpuSdfFrame(
    rootInstancesBytes,
    rootInstanceCount,
    batchesBytes,
    totalBatchCount,
    rootBatchStart,
    rootBatchCount,
    offscreenInstancesBytes,
    offscreenInstanceCount,
    offscreenPassesBytes,
    offscreenPassCount,
    clearColorRgba,
    viewportPhysicalWidth,
    viewportPhysicalHeight,
    captureFrame = false
  ) {
    if (disposed || !glContext || !glSdfState) {
      return { ok: false, capturedRgba: null };
    }
    const viewW = Math.max(0, Math.floor(Number(viewportPhysicalWidth) || canvas.width || 0));
    const viewH = Math.max(0, Math.floor(Number(viewportPhysicalHeight) || canvas.height || 0));
    if (viewW <= 0 || viewH <= 0) {
      return { ok: false, capturedRgba: null };
    }

    const gl = glContext;
    const s = glSdfState;
    const ARRAY_BUFFER = gl.ARRAY_BUFFER ?? 0x8892;
    const UNIFORM_BUFFER = gl.UNIFORM_BUFFER ?? 0x8A11;
    const DYNAMIC_DRAW = gl.DYNAMIC_DRAW ?? 0x88E8;
    const FRAMEBUFFER = gl.FRAMEBUFFER ?? 0x8D40;
    const COLOR_BUFFER_BIT = gl.COLOR_BUFFER_BIT ?? 0x00004000;
    const TEXTURE_2D = gl.TEXTURE_2D ?? 0x0DE1;
    const TEXTURE0 = gl.TEXTURE0 ?? 0x84C0;
    const FLOAT = gl.FLOAT ?? 0x1406;
    const TRIANGLE_STRIP = gl.TRIANGLE_STRIP ?? 0x0005;
    const ONE = gl.ONE ?? 1;
    const ONE_MINUS_SRC_ALPHA = gl.ONE_MINUS_SRC_ALPHA ?? 0x0303;
    const FUNC_ADD = gl.FUNC_ADD ?? 0x8006;

    gl.disable?.(gl.DEPTH_TEST ?? 0x0B71);
    gl.disable?.(gl.STENCIL_TEST ?? 0x0B90);
    gl.disable?.(gl.CULL_FACE ?? 0x0B44);
    gl.disable?.(gl.SCISSOR_TEST ?? 0x0C11);
    gl.enable?.(gl.BLEND ?? 0x0BE2);
    gl.blendEquationSeparate?.(FUNC_ADD, FUNC_ADD);
    if (typeof gl.blendFuncSeparate === 'function') {
      gl.blendFuncSeparate(ONE, ONE_MINUS_SRC_ALPHA, ONE, ONE_MINUS_SRC_ALPHA);
    } else {
      gl.blendFunc?.(ONE, ONE_MINUS_SRC_ALPHA);
    }

    gl.useProgram?.(s.program);
    if (s.vao) gl.bindVertexArray?.(s.vao);
    if (s.usesUbo && s.ubo) {
      gl.bindBufferBase?.(UNIFORM_BUFFER, 0, s.ubo);
    }

    const r8Tex = s.r8Tex ?? s.defaultR8Tex;
    const rgbaTex = s.rgbaTex ?? s.defaultRgbaTex;

    const bindTexUnit = (unit, tex, sampler) => {
      gl.activeTexture?.(TEXTURE0 + unit);
      gl.bindTexture?.(TEXTURE_2D, tex);
      if (sampler && typeof gl.bindSampler === 'function') {
        gl.bindSampler(unit, sampler);
      }
    };

    bindTexUnit(1, r8Tex, s.linearSampler);
    bindTexUnit(2, rgbaTex, s.linearSampler);

    const uploadVbo = (vbo, curCap, bytes, count) => {
      const needed = count * 128;
      if (needed <= 0 || !bytes || bytes.byteLength < needed) return curCap;
      gl.bindBuffer?.(ARRAY_BUFFER, vbo);
      let nextCap = curCap;
      if (curCap < needed) {
        nextCap = 8192;
        while (nextCap < needed) nextCap *= 2;
        gl.bufferData?.(ARRAY_BUFFER, nextCap, DYNAMIC_DRAW);
      }
      const slice = bytes instanceof Uint8Array
        ? bytes.subarray(0, needed)
        : new Uint8Array(bytes.buffer, bytes.byteOffset, needed);
      gl.bufferSubData?.(ARRAY_BUFFER, 0, slice);
      return nextCap;
    };

    const batchView = batchesBytes && batchesBytes.byteLength >= totalBatchCount * 112
      ? new DataView(batchesBytes.buffer, batchesBytes.byteOffset, totalBatchCount * 112)
      : null;

    let boundVbo = null;
    let boundInstanceStart = -1;

    const executeBatchRange = (vbo, batchStart, batchCount) => {
      if (!batchView || batchCount <= 0 || batchStart < 0 || batchStart + batchCount > totalBatchCount) return;
      gl.bindBuffer?.(ARRAY_BUFFER, vbo);
      if (boundVbo !== vbo) {
        boundVbo = vbo;
        boundInstanceStart = -1;
      }

      const uboFloats = s.uboFloats;
      for (let i = 0; i < batchCount; i++) {
        const off = (batchStart + i) * 112;
        const instanceStart = batchView.getInt32(off, true);
        const instanceCount = batchView.getInt32(off + 4, true);
        if (instanceCount <= 0 || instanceStart < 0) continue;

        const textureKind = batchView.getInt32(off + 8, true);
        const offscreenLayerIndex = batchView.getInt32(off + 12, true);
        const handleLo = batchView.getUint32(off + 16, true);
        const handleHi = batchView.getUint32(off + 20, true);
        const texHandle = handleHi * 4294967296 + handleLo;
        const useNearest = batchView.getInt32(off + 24, true) !== 0;

        for (let f = 0; f < 20; f++) {
          uboFloats[f] = batchView.getFloat32(off + 32 + f * 4, true);
        }
        uboFloats[15] = textureKind === 2 ? 1.0 : 0.0;

        if (s.usesUbo && s.ubo) {
          gl.bindBuffer?.(UNIFORM_BUFFER, s.ubo);
          gl.bufferSubData?.(UNIFORM_BUFFER, 0, uboFloats);
        }

        if (instanceStart !== boundInstanceStart) {
          const baseByteOffset = instanceStart * 128;
          for (let a = 0; a < 8; a++) {
            gl.vertexAttribPointer?.(a, 4, FLOAT, false, 128, baseByteOffset + a * 16);
          }
          boundInstanceStart = instanceStart;
        }

        let activeTex = rgbaTex;
        if (textureKind === 1) {
          if (!(texHandle > 0)) continue;
          const entry = s.textures.get(texHandle);
          if (!entry?.texture) continue;
          activeTex = entry.texture;
        } else if (textureKind === 2) {
          if (offscreenLayerIndex < 0 || offscreenLayerIndex >= s.offscreenLayers.length) continue;
          const layerEntry = s.offscreenLayers[offscreenLayerIndex];
          if (!layerEntry?.texture) continue;
          activeTex = layerEntry.texture;
        }

        bindTexUnit(3, activeTex, useNearest ? s.nearestSampler : s.linearSampler);
        gl.drawArraysInstanced(TRIANGLE_STRIP, 0, 4, instanceCount);
      }
    };

    // 1. Offscreen 1x RGBA8 SaveLayer FBO passes
    if (offscreenPassCount > 0 && offscreenInstanceCount > 0 && offscreenPassesBytes && offscreenPassesBytes.byteLength >= offscreenPassCount * 20) {
      s.offscreenVboByteCap = uploadVbo(s.offscreenVbo, s.offscreenVboByteCap, offscreenInstancesBytes, offscreenInstanceCount);
      const passView = new DataView(offscreenPassesBytes.buffer, offscreenPassesBytes.byteOffset, offscreenPassCount * 20);

      for (let p = 0; p < offscreenPassCount; p++) {
        const pOff = p * 20;
        const layerIndex = passView.getInt32(pOff, true);
        const passW = passView.getInt32(pOff + 4, true);
        const passH = passView.getInt32(pOff + 8, true);
        const bStart = passView.getInt32(pOff + 12, true);
        const bCount = passView.getInt32(pOff + 16, true);
        if (layerIndex < 0 || passW <= 0 || passH <= 0) continue;

        const target = ensureOffscreenLayerTarget(gl, s, layerIndex, passW, passH);
        if (!target) continue;

        bindTexUnit(3, rgbaTex, s.linearSampler);
        gl.bindFramebuffer?.(FRAMEBUFFER, target.fbo);
        gl.viewport?.(0, 0, passW, passH);
        gl.clearColor?.(0, 0, 0, 0);
        gl.clear?.(COLOR_BUFFER_BIT);

        if (bCount > 0) {
          executeBatchRange(s.offscreenVbo, bStart, bCount);
        }
      }
    }

    // 2. Main canvas framebuffer pass
    gl.bindFramebuffer?.(FRAMEBUFFER, null);
    gl.viewport?.(0, 0, viewW, viewH);

    const uClear = clearColorRgba >>> 0;
    const ca = ((uClear >>> 24) & 0xFF) / 255;
    const cr = (((uClear >>> 16) & 0xFF) / 255) * ca;
    const cg = (((uClear >>> 8) & 0xFF) / 255) * ca;
    const cb = ((uClear & 0xFF) / 255) * ca;
    gl.clearColor?.(cr, cg, cb, ca);
    gl.clear?.(COLOR_BUFFER_BIT);

    if (rootBatchCount > 0 && rootInstanceCount > 0) {
      s.rootVboByteCap = uploadVbo(s.rootVbo, s.rootVboByteCap, rootInstancesBytes, rootInstanceCount);
      executeBatchRange(s.rootVbo, rootBatchStart, rootBatchCount);
    }

    let capturedRgba = null;
    if (captureFrame && typeof gl.readPixels === 'function') {
      const rowBytes = viewW * 4;
      const totalBytes = rowBytes * viewH;
      const rawBottomUp = new Uint8Array(totalBytes);
      gl.pixelStorei?.(gl.PACK_ALIGNMENT ?? 0x0D05, 1);
      gl.readPixels(0, 0, viewW, viewH, gl.RGBA ?? 0x1908, gl.UNSIGNED_BYTE ?? 0x1401, rawBottomUp);
      const topDown = new Uint8Array(totalBytes);
      for (let y = 0; y < viewH; y++) {
        const srcOff = (viewH - 1 - y) * rowBytes;
        topDown.set(rawBottomUp.subarray(srcOff, srcOff + rowBytes), y * rowBytes);
      }
      capturedRgba = topDown;
    }

    if (s.vao) gl.bindVertexArray?.(null);
    gl.flush?.();
    presentedFrameCount++;
    callbacks.onFramePresented({ mode: 'webgl2-sdf', physicalWidth: viewW, physicalHeight: viewH, presentedFrameCount });
    return { ok: true, capturedRgba };
  }

  function trimGpuSdfResources() {
    if (!glContext || !glSdfState) return;
    const gl = glContext;
    const s = glSdfState;
    releaseSdfOffscreenLayers(gl, s);
    const TRIM_VBO_BYTES = 512 * 128;
    if (s.rootVboByteCap > TRIM_VBO_BYTES && s.rootVbo) {
      gl.deleteBuffer?.(s.rootVbo);
      s.rootVbo = gl.createBuffer();
      s.rootVboByteCap = 0;
    }
    if (s.offscreenVboByteCap > TRIM_VBO_BYTES && s.offscreenVbo) {
      gl.deleteBuffer?.(s.offscreenVbo);
      s.offscreenVbo = gl.createBuffer();
      s.offscreenVboByteCap = 0;
    }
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
    if (glSdfState && glContext) {
      teardownGpuSdfPipeline();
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
    supportsWebGl2Readback,
    supportsCanvasTypography,
    measureSystemText,
    rasterizeSystemGlyph,
    initGpuSdfPipeline,
    resizeWebGl2Viewport,
    uploadGpuAtlas,
    uploadGpuTexture,
    releaseGpuTexture,
    submitGpuSdfFrame,
    trimGpuSdfResources,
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

export const createWowUiBrowserHost = createWowUiSkwasmHost;

function copyViewToUint8Array(memoryView) {
  if (!memoryView) return new Uint8Array(0);
  if (memoryView instanceof Uint8Array) return memoryView;
  if (typeof memoryView.slice === 'function') {
    const sliced = memoryView.slice();
    return sliced instanceof Uint8Array
      ? sliced
      : new Uint8Array(sliced.buffer ?? sliced, sliced.byteOffset ?? 0, sliced.byteLength ?? sliced.length ?? 0);
  }
  return new Uint8Array(0);
}

/**
 * Registers the ES module exports expected by .NET WASM `[JSImport(..., "wowuiSkwasm")]` bindings.
 */
export function registerWasmImports(setModuleImports, host) {
  const fetchedFontSlots = new Map();
  let lastCapturedGpuFrame = null;
  const glyphMetricsHeaderBytes = new Uint8Array(24);
  const glyphMetricsHeaderView = new DataView(glyphMetricsHeaderBytes.buffer);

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
    supportsWebGl2Readback: () => host.supportsWebGl2Readback(),
    supportsCanvasTypography: () => host.supportsCanvasTypography(),
    measureSystemText: (text, fontFamily, fontSizePx, fontWeight, italic) =>
      host.measureSystemText(text, fontFamily, fontSizePx, fontWeight, italic),
    rasterizeSystemGlyphToSlot: (clusterText, fontFamily, fontSizePhysPx, fontWeight, italic, metricsView, pixelsView) => {
      try {
        const res = host.rasterizeSystemGlyph(clusterText, fontFamily, fontSizePhysPx, fontWeight, italic);
        if (!res) return -1;
        if (res.pixels.byteLength > 0 && (!pixelsView || typeof pixelsView.set !== 'function' || (pixelsView.byteLength ?? pixelsView.length ?? 0) < res.pixels.byteLength)) {
          return -1;
        }
        glyphMetricsHeaderView.setInt32(0, res.pixelWidth | 0, true);
        glyphMetricsHeaderView.setInt32(4, res.pixelHeight | 0, true);
        glyphMetricsHeaderView.setFloat32(8, res.bearingXPhys, true);
        glyphMetricsHeaderView.setFloat32(12, res.bearingYPhys, true);
        glyphMetricsHeaderView.setFloat32(16, res.advanceXPhys, true);
        glyphMetricsHeaderView.setInt32(20, res.isColorRgba ? 1 : 0, true);
        if (typeof metricsView?.set === 'function') {
          metricsView.set(glyphMetricsHeaderBytes, 0);
        }
        if (res.pixels.byteLength > 0) {
          pixelsView.set(res.pixels, 0);
        }
        return res.pixels.byteLength;
      } finally {
        if (typeof metricsView?.dispose === 'function') metricsView.dispose();
        if (typeof pixelsView?.dispose === 'function') pixelsView.dispose();
      }
    },
    initGpuSdfPipeline: (vsSource, fsSource) => host.initGpuSdfPipeline(vsSource, fsSource),
    resizeWebGl2Viewport: (w, h, dpr) => host.resizeWebGl2Viewport(w, h, dpr),
    uploadGpuAtlas: (isColorRgba, fullW, fullH, memoryView, dirtyX, dirtyY, dirtyW, dirtyH, version) => {
      try {
        const bytes = copyViewToUint8Array(memoryView);
        host.uploadGpuAtlas(isColorRgba, fullW, fullH, bytes, dirtyX, dirtyY, dirtyW, dirtyH, version >>> 0);
      } finally {
        if (typeof memoryView?.dispose === 'function') memoryView.dispose();
      }
    },
    uploadGpuTexture: (existingHandle, width, height, memoryView) => {
      try {
        const bytes = copyViewToUint8Array(memoryView);
        return host.uploadGpuTexture(existingHandle, width, height, bytes);
      } finally {
        if (typeof memoryView?.dispose === 'function') memoryView.dispose();
      }
    },
    releaseGpuTexture: (textureHandle) => host.releaseGpuTexture(textureHandle),
    submitGpuSdfFrame: (
      rootInstView,
      rootInstanceCount,
      batchesView,
      totalBatchCount,
      rootBatchStart,
      rootBatchCount,
      offInstView,
      offscreenInstanceCount,
      offPassesView,
      offscreenPassCount,
      clearColorRgba,
      viewportPhysicalWidth,
      viewportPhysicalHeight,
      captureFrame
    ) => {
      try {
        const rootInstBytes = rootInstanceCount > 0 ? copyViewToUint8Array(rootInstView) : new Uint8Array(0);
        const batchesBytes = totalBatchCount > 0 ? copyViewToUint8Array(batchesView) : new Uint8Array(0);
        const offInstBytes = offscreenInstanceCount > 0 ? copyViewToUint8Array(offInstView) : new Uint8Array(0);
        const offPassesBytes = offscreenPassCount > 0 ? copyViewToUint8Array(offPassesView) : new Uint8Array(0);
        const outcome = host.submitGpuSdfFrame(
          rootInstBytes,
          rootInstanceCount,
          batchesBytes,
          totalBatchCount,
          rootBatchStart,
          rootBatchCount,
          offInstBytes,
          offscreenInstanceCount,
          offPassesBytes,
          offscreenPassCount,
          clearColorRgba >>> 0,
          viewportPhysicalWidth,
          viewportPhysicalHeight,
          captureFrame
        );
        if (!outcome.ok) {
          lastCapturedGpuFrame = null;
          return 0;
        }
        if (captureFrame) {
          lastCapturedGpuFrame = outcome.capturedRgba;
          return outcome.capturedRgba ? outcome.capturedRgba.byteLength : 1;
        }
        return 1;
      } finally {
        if (typeof rootInstView?.dispose === 'function') rootInstView.dispose();
        if (typeof batchesView?.dispose === 'function') batchesView.dispose();
        if (typeof offInstView?.dispose === 'function') offInstView.dispose();
        if (typeof offPassesView?.dispose === 'function') offPassesView.dispose();
      }
    },
    copyCapturedGpuFrame: (memoryView) => {
      const captured = lastCapturedGpuFrame;
      lastCapturedGpuFrame = null;
      try {
        if (!captured || typeof memoryView?.set !== 'function') return 0;
        memoryView.set(captured, 0);
        return captured.byteLength;
      } finally {
        if (typeof memoryView?.dispose === 'function') memoryView.dispose();
      }
    },
    trimGpuSdfResources: () => host.trimGpuSdfResources(),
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
