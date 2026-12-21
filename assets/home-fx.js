/* ==========================================================================
   WowUI Homepage Interactive Visual Engines
   1. Cosmic Starfield + Nebula + Meteors (#cosmic-canvas)
   2. 3D Layered Metallic-Glass WowUI W-Prism (#hero-prism-canvas)
   3. Section 2 Live Skwasm Viewport & Interaction Controller
   4. Section 3 Interactive 3D Voxel Signal Heart (#voxel-heart-canvas)
   ========================================================================== */

(function () {
  'use strict';

  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const isLight = () => document.documentElement.getAttribute('data-theme') === 'light';

  /* ------------------------------------------------------------------------
     Scroll Parallax CSS Vars
     ------------------------------------------------------------------------ */
  function initScrollVars() {
    let ticking = false;
    function update() {
      ticking = false;
      const vh = window.innerHeight || 800;
      const y = window.scrollY || 0;
      const heroProgress = Math.max(0, Math.min(1, y / vh));
      document.documentElement.style.setProperty('--hero-scroll', heroProgress.toFixed(4));
      document.body.classList.toggle('past-cosmic', y > vh * 1.65);
    }
    window.addEventListener('scroll', () => {
      if (!ticking) {
        ticking = true;
        requestAnimationFrame(update);
      }
    }, { passive: true });
    update();
  }

  /* ------------------------------------------------------------------------
     1. Cosmic Starfield + Soft Nebula + Diagonal Meteors
     ------------------------------------------------------------------------ */
  function initCosmicCanvas() {
    const canvas = document.getElementById('cosmic-canvas');
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    let w = 0, h = 0, dpr = 1;

    const stars = [];
    const meteors = [];

    function resize() {
      dpr = Math.min(window.devicePixelRatio || 1, 2);
      w = window.innerWidth;
      h = window.innerHeight;
      canvas.width = Math.floor(w * dpr);
      canvas.height = Math.floor(h * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

      stars.length = 0;
      const count = Math.min(200, Math.floor((w * h) / 6800));
      for (let i = 0; i < count; i++) {
        stars.push({
          x: Math.random() * w,
          y: Math.random() * h,
          r: 0.5 + Math.random() * 1.45,
          depth: 0.25 + Math.random() * 0.85,
          phase: Math.random() * Math.PI * 2,
          speed: 0.6 + Math.random() * 1.6,
          tint: Math.random() > 0.72 ? 'mint' : (Math.random() > 0.45 ? 'sky' : 'white')
        });
      }
    }

    function spawnMeteor() {
      meteors.push({
        x: w * (0.25 + Math.random() * 0.8),
        y: -20 + Math.random() * h * 0.32,
        vx: -(7 + Math.random() * 5),
        vy: 3.4 + Math.random() * 2.5,
        len: 90 + Math.random() * 70,
        life: 0,
        maxLife: 55 + Math.random() * 30
      });
    }

    let lastMeteor = 0;
    function draw(now) {
      const t = now * 0.001;
      const light = isLight();
      ctx.clearRect(0, 0, w, h);

      // Soft nebula washes
      const driftX = Math.sin(t * 0.14) * 40;
      const driftY = Math.cos(t * 0.11) * 24;

      const g1 = ctx.createRadialGradient(w * 0.72 + driftX, h * 0.34 + driftY, 10, w * 0.72 + driftX, h * 0.34 + driftY, Math.max(w, h) * 0.52);
      if (light) {
        g1.addColorStop(0, 'rgba(96, 165, 250, 0.20)');
        g1.addColorStop(0.45, 'rgba(45, 212, 191, 0.10)');
        g1.addColorStop(1, 'rgba(237, 245, 255, 0)');
      } else {
        g1.addColorStop(0, 'rgba(79, 134, 255, 0.22)');
        g1.addColorStop(0.42, 'rgba(139, 92, 246, 0.12)');
        g1.addColorStop(1, 'rgba(4, 7, 17, 0)');
      }
      ctx.fillStyle = g1;
      ctx.fillRect(0, 0, w, h);

      const g2 = ctx.createRadialGradient(w * 0.22 - driftX * 0.6, h * 0.66, 10, w * 0.22 - driftX * 0.6, h * 0.66, Math.max(w, h) * 0.45);
      if (light) {
        g2.addColorStop(0, 'rgba(106, 250, 209, 0.16)');
        g2.addColorStop(1, 'rgba(237, 245, 255, 0)');
      } else {
        g2.addColorStop(0, 'rgba(106, 250, 209, 0.11)');
        g2.addColorStop(1, 'rgba(4, 7, 17, 0)');
      }
      ctx.fillStyle = g2;
      ctx.fillRect(0, 0, w, h);

      // Stars / morning specks
      const scrollOff = (window.scrollY || 0) * 0.16;
      for (let i = 0; i < stars.length; i++) {
        const s = stars[i];
        const sy = ((s.y - scrollOff * s.depth) % h + h) % h;
        const tw = 0.48 + 0.52 * Math.sin(t * s.speed + s.phase);
        if (light) {
          const alpha = (0.14 + tw * 0.26) * s.depth;
          ctx.fillStyle = s.tint === 'mint'
            ? `rgba(0, 140, 118, ${alpha})`
            : `rgba(37, 99, 235, ${alpha})`;
        } else {
          const alpha = (0.28 + tw * 0.72) * s.depth;
          ctx.fillStyle = s.tint === 'mint'
            ? `rgba(137, 246, 223, ${alpha})`
            : (s.tint === 'sky' ? `rgba(166, 231, 255, ${alpha})` : `rgba(240, 247, 255, ${alpha})`);
        }
        ctx.beginPath();
        ctx.arc(s.x, sy, s.r, 0, Math.PI * 2);
        ctx.fill();
      }

      // Meteors (dark mode & subtle in light mode)
      if (!reducedMotion && now - lastMeteor > 5200 && Math.random() < 0.03) {
        lastMeteor = now;
        spawnMeteor();
      }
      for (let i = meteors.length - 1; i >= 0; i--) {
        const m = meteors[i];
        m.x += m.vx;
        m.y += m.vy;
        m.life++;
        const p = m.life / m.maxLife;
        const alpha = Math.sin(p * Math.PI) * (light ? 0.35 : 0.85);
        const norm = Math.hypot(m.vx, m.vy) || 1;
        const tx = m.x - (m.vx / norm) * m.len;
        const ty = m.y - (m.vy / norm) * m.len;

        const grad = ctx.createLinearGradient(m.x, m.y, tx, ty);
        if (light) {
          grad.addColorStop(0, `rgba(37, 99, 235, ${alpha})`);
          grad.addColorStop(1, 'rgba(37, 99, 235, 0)');
        } else {
          grad.addColorStop(0, `rgba(200, 248, 255, ${alpha})`);
          grad.addColorStop(0.35, `rgba(106, 250, 209, ${alpha * 0.6})`);
          grad.addColorStop(1, 'rgba(56, 189, 248, 0)');
        }
        ctx.strokeStyle = grad;
        ctx.lineWidth = 1.6;
        ctx.beginPath();
        ctx.moveTo(m.x, m.y);
        ctx.lineTo(tx, ty);
        ctx.stroke();

        if (m.life >= m.maxLife) meteors.splice(i, 1);
      }

      if (!reducedMotion) requestAnimationFrame(draw);
    }

    resize();
    window.addEventListener('resize', resize);
    window.addEventListener('wowui:themechange', () => draw(performance.now()));
    requestAnimationFrame(draw);
  }

  /* ------------------------------------------------------------------------
     2. Hero 3D Metallic-Glass Layered WowUI Prism (#hero-prism-canvas)
     ------------------------------------------------------------------------ */
  function initHeroPrism() {
    const canvas = document.getElementById('hero-prism-canvas');
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    const W = 560, H = 515;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = W * dpr;
    canvas.height = H * dpr;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    let targetRx = 0.28, targetRy = -0.34;
    let rx = targetRx, ry = targetRy;
    let dragging = false, lastX = 0, lastY = 0;

    canvas.addEventListener('pointerdown', (e) => {
      dragging = true;
      lastX = e.clientX;
      lastY = e.clientY;
      canvas.setPointerCapture(e.pointerId);
    });
    canvas.addEventListener('pointermove', (e) => {
      if (dragging) {
        const dx = e.clientX - lastX;
        const dy = e.clientY - lastY;
        lastX = e.clientX;
        lastY = e.clientY;
        targetRy += dx * 0.008;
        targetRx = Math.max(-0.55, Math.min(0.75, targetRx + dy * 0.008));
      } else {
        const rect = canvas.getBoundingClientRect();
        const nx = ((e.clientX - rect.left) / rect.width - 0.5) * 2;
        const ny = ((e.clientY - rect.top) / rect.height - 0.5) * 2;
        targetRy = -0.34 + nx * 0.24;
        targetRx = 0.28 + ny * 0.16;
      }
    });
    canvas.addEventListener('pointerup', () => { dragging = false; });
    canvas.addEventListener('pointerleave', () => {
      dragging = false;
      targetRx = 0.28;
      targetRy = -0.34;
    });

    function project(x, y, z, rotX, rotY) {
      // Rotate Y
      const cy = Math.cos(rotY), sy = Math.sin(rotY);
      const x1 = x * cy - z * sy;
      const z1 = x * sy + z * cy;
      // Rotate X
      const cx = Math.cos(rotX), sx = Math.sin(rotX);
      const y2 = y * cx - z1 * sx;
      const z2 = y * sx + z1 * cx;

      const fov = 720;
      const scale = (fov / (fov + z2 + 240)) * 1.16;
      return {
        x: W * 0.5 + x1 * scale,
        y: H * 0.49 + y2 * scale,
        z: z2,
        scale
      };
    }

    // Build sculptural extruded 3D W-monogram prism + 3 floating architecture slabs
    function makeExtrudedBox(cx, cy, cz, sx, sy, sz, palette) {
      const hx = sx / 2, hy = sy / 2, hz = sz / 2;
      const verts = [
        [cx - hx, cy - hy, cz - hz], [cx + hx, cy - hy, cz - hz],
        [cx + hx, cy + hy, cz - hz], [cx - hx, cy + hy, cz - hz],
        [cx - hx, cy - hy, cz + hz], [cx + hx, cy - hy, cz + hz],
        [cx + hx, cy + hy, cz + hz], [cx - hx, cy + hy, cz + hz]
      ];
      const faces = [
        { idx: [0, 1, 2, 3], n: [0, 0, -1], role: 'front' },
        { idx: [5, 4, 7, 6], n: [0, 0, 1], role: 'back' },
        { idx: [4, 5, 1, 0], n: [0, -1, 0], role: 'top' },
        { idx: [3, 2, 6, 7], n: [0, 1, 0], role: 'bottom' },
        { idx: [4, 0, 3, 7], n: [-1, 0, 0], role: 'left' },
        { idx: [1, 5, 6, 2], n: [1, 0, 0], role: 'right' }
      ];
      return { verts, faces, palette };
    }

    // Build angled 3D prism bars forming an iconic sculptural "W"
    function makeBar(ax, ay, bx, by, thick, depth, cz, palette) {
      const dx = bx - ax, dy = by - ay;
      const len = Math.hypot(dx, dy) || 1;
      const nx = (-dy / len) * (thick / 2);
      const ny = (dx / len) * (thick / 2);
      const hz = depth / 2;
      const verts = [
        [ax + nx, ay + ny, cz - hz], [bx + nx, by + ny, cz - hz],
        [bx - nx, by - ny, cz - hz], [ax - nx, ay - ny, cz - hz],
        [ax + nx, ay + ny, cz + hz], [bx + nx, by + ny, cz + hz],
        [bx - nx, by - ny, cz + hz], [ax - nx, ay - ny, cz + hz]
      ];
      const faces = [
        { idx: [0, 1, 2, 3], role: 'front' },
        { idx: [5, 4, 7, 6], role: 'back' },
        { idx: [4, 5, 1, 0], role: 'top' },
        { idx: [3, 2, 6, 7], role: 'bottom' },
        { idx: [4, 0, 3, 7], role: 'left' },
        { idx: [1, 5, 6, 2], role: 'right' }
      ];
      return { verts, faces, palette };
    }

    const shapes = [
      // Back GPU layer slab
      makeExtrudedBox(0, 10, 68, 224, 152, 16, 'gpu'),
      // Mid Layout/Arena translucent slab
      makeExtrudedBox(0, 6, 20, 212, 142, 14, 'layout'),
      // Sculptural 3D Metallic-Glass "W" Monogram bars in front
      makeBar(-114, -76, -56, 76, 36, 56, -26, 'w1'),
      makeBar(-56, 76, 0, -24, 34, 56, -26, 'w2'),
      makeBar(0, -24, 56, 76, 34, 56, -26, 'w3'),
      makeBar(56, 76, 114, -76, 36, 56, -26, 'w4')
    ];

    function shadeFace(role, palette, lightMode, specBoost) {
      if (palette === 'gpu') {
        if (lightMode) {
          return role === 'front' ? 'rgba(59, 130, 246, 0.22)' : 'rgba(30, 64, 175, 0.26)';
        }
        return role === 'front' ? 'rgba(37, 99, 235, 0.24)' : 'rgba(20, 42, 92, 0.56)';
      }
      if (palette === 'layout') {
        if (lightMode) {
          return role === 'front' ? 'rgba(14, 165, 233, 0.20)' : 'rgba(2, 132, 199, 0.24)';
        }
        return role === 'front' ? 'rgba(56, 189, 248, 0.20)' : 'rgba(14, 74, 110, 0.48)';
      }
      // W Prism metallic chrome-iridescent facets
      const b = Math.round(specBoost * 24);
      if (palette === 'w1' || palette === 'w3') {
        if (role === 'front') return lightMode ? `rgb(${15 + b}, ${45 + b}, ${112 + b})` : `rgb(${44 + b}, ${116 + b}, ${238 + b})`;
        if (role === 'top' || role === 'left') return `rgb(${106 + b}, ${246}, ${212})`;
        return lightMode ? 'rgb(30, 64, 148)' : 'rgb(22, 54, 128)';
      } else {
        if (role === 'front') return lightMode ? `rgb(${28 + b}, ${98 + b}, ${195 + b})` : `rgb(${94 + b}, ${228}, ${216})`;
        if (role === 'top' || role === 'right') return 'rgb(168, 224, 255)';
        return lightMode ? 'rgb(15, 118, 110)' : 'rgb(30, 96, 146)';
      }
    }

    function drawOrbitRing(rotX, rotY, radiusX, radiusZ, tiltZ, t, lightMode, backHalf) {
      const steps = 96;
      ctx.beginPath();
      let started = false;
      for (let i = 0; i <= steps; i++) {
        const a = (i / steps) * Math.PI * 2;
        const ox = Math.cos(a) * radiusX;
        const oz = Math.sin(a) * radiusZ;
        const oy = ox * Math.sin(tiltZ);
        const p = project(ox, oy, oz, rotX, rotY);
        const isBack = p.z > 0;
        if (isBack === backHalf) {
          if (!started) { ctx.moveTo(p.x, p.y); started = true; }
          else ctx.lineTo(p.x, p.y);
        } else {
          started = false;
        }
      }
      ctx.strokeStyle = lightMode
        ? (backHalf ? 'rgba(37, 99, 235, 0.16)' : 'rgba(14, 116, 144, 0.42)')
        : (backHalf ? 'rgba(148, 197, 255, 0.18)' : 'rgba(137, 246, 223, 0.48)');
      ctx.lineWidth = backHalf ? 1.1 : 1.5;
      ctx.stroke();

      // Orbiting satellite node
      const satA = t * 0.7 + (radiusX > 200 ? 0.8 : 3.2);
      const sx = Math.cos(satA) * radiusX;
      const sz = Math.sin(satA) * radiusZ;
      const sy = sx * Math.sin(tiltZ);
      const sp = project(sx, sy, sz, rotX, rotY);
      if ((sp.z > 0) === backHalf) {
        const g = ctx.createRadialGradient(sp.x, sp.y, 1, sp.x, sp.y, 14);
        if (lightMode) {
          g.addColorStop(0, 'rgba(37, 99, 235, 0.95)');
          g.addColorStop(0.4, 'rgba(14, 165, 233, 0.45)');
          g.addColorStop(1, 'rgba(14, 165, 233, 0)');
        } else {
          g.addColorStop(0, 'rgba(230, 255, 248, 1)');
          g.addColorStop(0.35, 'rgba(106, 250, 209, 0.72)');
          g.addColorStop(1, 'rgba(56, 189, 248, 0)');
        }
        ctx.fillStyle = g;
        ctx.beginPath();
        ctx.arc(sp.x, sp.y, 14, 0, Math.PI * 2);
        ctx.fill();
      }
    }

    function render(now) {
      const t = now * 0.001;
      const lightMode = isLight();
      ctx.clearRect(0, 0, W, H);

      const idleRy = reducedMotion ? 0 : Math.sin(t * 0.55) * 0.11;
      const idleRx = reducedMotion ? 0 : Math.cos(t * 0.45) * 0.05;
      const floatY = reducedMotion ? 0 : Math.sin(t * 1.15) * 7;

      rx += (targetRx + idleRx - rx) * 0.08;
      ry += (targetRy + idleRy - ry) * 0.08;

      // Ambient prism glow halo
      const halo = ctx.createRadialGradient(W * 0.5, H * 0.5, 20, W * 0.5, H * 0.5, 240);
      if (lightMode) {
        halo.addColorStop(0, 'rgba(56, 189, 248, 0.22)');
        halo.addColorStop(0.55, 'rgba(106, 250, 209, 0.12)');
        halo.addColorStop(1, 'rgba(237, 245, 255, 0)');
      } else {
        halo.addColorStop(0, 'rgba(80, 150, 255, 0.28)');
        halo.addColorStop(0.5, 'rgba(106, 250, 209, 0.12)');
        halo.addColorStop(1, 'rgba(4, 7, 17, 0)');
      }
      ctx.fillStyle = halo;
      ctx.fillRect(0, 0, W, H);

      // Back halves of orbital rings
      drawOrbitRing(rx, ry, 232, 118, -0.34, t, lightMode, true);
      drawOrbitRing(rx, ry, 188, 165, 0.42, -t * 0.8, lightMode, true);

      // Collect & depth-sort all 3D prism faces
      const drawList = [];
      for (let s = 0; s < shapes.length; s++) {
        const sh = shapes[s];
        const projVerts = sh.verts.map((v) => project(v[0], v[1] + floatY, v[2], rx, ry));
        for (let f = 0; f < sh.faces.length; f++) {
          const face = sh.faces[f];
          const pts = face.idx.map((i) => projVerts[i]);
          const avgZ = (pts[0].z + pts[1].z + pts[2].z + pts[3].z) * 0.25;
          drawList.push({ pts, avgZ, role: face.role, palette: sh.palette });
        }
      }
      drawList.sort((a, b) => b.avgZ - a.avgZ);

      for (let i = 0; i < drawList.length; i++) {
        const item = drawList[i];
        const pts = item.pts;
        const spec = 0.5 + 0.5 * Math.sin(t * 1.4 + i * 0.35);

        ctx.beginPath();
        ctx.moveTo(pts[0].x, pts[0].y);
        ctx.lineTo(pts[1].x, pts[1].y);
        ctx.lineTo(pts[2].x, pts[2].y);
        ctx.lineTo(pts[3].x, pts[3].y);
        ctx.closePath();

        if (item.palette.startsWith('w') && item.role === 'front') {
          const grad = ctx.createLinearGradient(pts[0].x, pts[0].y, pts[2].x, pts[2].y);
          if (lightMode) {
            grad.addColorStop(0, '#1e3a8a');
            grad.addColorStop(0.45, '#2563eb');
            grad.addColorStop(0.78, '#0ea5e9');
            grad.addColorStop(1, '#10b981');
          } else {
            grad.addColorStop(0, '#c7f9ff');
            grad.addColorStop(0.28, '#6afad1');
            grad.addColorStop(0.62, '#4f8cff');
            grad.addColorStop(1, '#7c5cff');
          }
          ctx.fillStyle = grad;
        } else {
          ctx.fillStyle = shadeFace(item.role, item.palette, lightMode, spec);
        }
        ctx.fill();

        ctx.strokeStyle = item.palette.startsWith('w')
          ? (lightMode ? 'rgba(255, 255, 255, 0.52)' : 'rgba(220, 250, 255, 0.42)')
          : (lightMode ? 'rgba(37, 99, 235, 0.38)' : 'rgba(125, 211, 252, 0.36)');
        ctx.lineWidth = item.palette.startsWith('w') ? 1.15 : 1.0;
        ctx.stroke();
      }

      // Glossy orbiting energy core sphere nestled at bottom valley of W
      const coreP = project(0, 34 + floatY, -54, rx, ry);
      const coreR = 26 * coreP.scale;
      const coreGrad = ctx.createRadialGradient(
        coreP.x - coreR * 0.32, coreP.y - coreR * 0.32, coreR * 0.12,
        coreP.x, coreP.y, coreR
      );
      if (lightMode) {
        coreGrad.addColorStop(0, '#ffffff');
        coreGrad.addColorStop(0.35, '#6afad1');
        coreGrad.addColorStop(0.75, '#2563eb');
        coreGrad.addColorStop(1, '#0f172a');
      } else {
        coreGrad.addColorStop(0, '#ffffff');
        coreGrad.addColorStop(0.3, '#89f6df');
        coreGrad.addColorStop(0.68, '#5d8bff');
        coreGrad.addColorStop(1, '#1a1640');
      }
      ctx.fillStyle = coreGrad;
      ctx.beginPath();
      ctx.arc(coreP.x, coreP.y, coreR, 0, Math.PI * 2);
      ctx.fill();

      // Front halves of orbital rings
      drawOrbitRing(rx, ry, 232, 118, -0.34, t, lightMode, false);
      drawOrbitRing(rx, ry, 188, 165, 0.42, -t * 0.8, lightMode, false);

      if (!reducedMotion) requestAnimationFrame(render);
    }

    window.addEventListener('wowui:themechange', () => render(performance.now()));
    requestAnimationFrame(render);
  }

  /* ------------------------------------------------------------------------
     3. Section 2 — Live Embedded Skwasm Playground Controller
     ------------------------------------------------------------------------ */
  function initSkwasmStage() {
    const frame = document.getElementById('skwasm-frame');
    const iframe = document.getElementById('skwasm-iframe');
    const shield = document.getElementById('skwasm-shield');
    const interactBtn = document.getElementById('skwasm-interact-btn');
    const dimLabel = document.getElementById('skwasm-dim');
    const vpBtns = document.querySelectorAll('[data-vp-btn]');
    if (!frame || !iframe) return;

    const dims = {
      desktop: '1240 × 640',
      tablet: '760 × 560',
      phone: '390 × 600'
    };

    let loaded = false;
    function loadPlayground() {
      if (loaded) return;
      loaded = true;
      iframe.src = './playground/';
      iframe.addEventListener('load', () => {
        frame.classList.add('is-loaded');
      }, { once: true });
      // Fallback reveal in case load fires late
      setTimeout(() => frame.classList.add('is-loaded'), 4500);
    }

    function setInteractive(on) {
      if (on) loadPlayground();
      frame.classList.toggle('is-interactive', on);
      if (interactBtn) {
        interactBtn.classList.toggle('is-active', on);
        const span = interactBtn.querySelector('[data-interact-label]');
        const isEn = window.WowUISite && window.WowUISite.getLang() === 'en';
        if (span) {
          span.textContent = on
            ? (isEn ? 'Interactive Active' : '交互中（点击锁定滚动）')
            : (isEn ? 'Interact with App' : '操作应用');
        }
      }
    }

    vpBtns.forEach((btn) => {
      btn.addEventListener('click', () => {
        const vp = btn.getAttribute('data-vp-btn');
        vpBtns.forEach((b) => b.classList.toggle('is-active', b === btn));
        frame.setAttribute('data-vp', vp);
        if (dimLabel && dims[vp]) dimLabel.textContent = dims[vp];
        loadPlayground();
      });
    });

    if (shield) {
      shield.addEventListener('click', () => setInteractive(true));
    }
    if (interactBtn) {
      interactBtn.addEventListener('click', () => {
        setInteractive(!frame.classList.contains('is-interactive'));
      });
    }

    // Lazy load when stage enters viewport
    if ('IntersectionObserver' in window) {
      const obs = new IntersectionObserver((entries) => {
        if (entries.some((e) => e.isIntersecting)) {
          loadPlayground();
          obs.disconnect();
        }
      }, { rootMargin: '220px' });
      obs.observe(frame);
    } else {
      loadPlayground();
    }

    window.addEventListener('wowui:langchange', () => {
      setInteractive(frame.classList.contains('is-interactive'));
    });
  }

  /* ------------------------------------------------------------------------
     4. Section 3 — Interactive 3D Voxel Signal Heart (#voxel-heart-canvas)
     ------------------------------------------------------------------------ */
  function initVoxelHeart() {
    const canvas = document.getElementById('voxel-heart-canvas');
    const triggerBtn = document.getElementById('like-trigger-btn');
    const replayBtn = document.getElementById('voxel-replay-btn');
    const teleDirty = document.getElementById('tele-dirty');
    const teleCount = document.getElementById('tele-count');
    if (!canvas) return;

    const ctx = canvas.getContext('2d');
    const W = 500, H = 460;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = W * dpr;
    canvas.height = H * dpr;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    // Sculptural 11x10 heart grid with 3-layer rounded voxel thickness
    const heartMask = [
      '00110001100',
      '01111011110',
      '11111111111',
      '11111111111',
      '11111111111',
      '01111111110',
      '00111111100',
      '00011111000',
      '00001110000',
      '00000100000'
    ];

    const voxels = [];
    const rows = heartMask.length;
    const cols = heartMask[0].length;
    for (let r = 0; r < rows; r++) {
      for (let c = 0; c < cols; c++) {
        if (heartMask[r][c] !== '1') continue;
        const gx = c - (cols - 1) / 2;
        const gy = r - (rows - 1) / 2;
        const dist = Math.hypot(gx * 0.85, (gy + 0.5));
        // Core layers get 3 depth slices, outer rim gets 1 slice for sculpted 3D bevel
        const isInterior =
          r > 0 && r < rows - 1 && c > 0 && c < cols - 1 &&
          heartMask[r - 1][c] === '1' && heartMask[r + 1][c] === '1' &&
          heartMask[r][c - 1] === '1' && heartMask[r][c + 1] === '1';
        const layers = isInterior ? [-1, 0, 1] : [0];
        for (const gz of layers) {
          voxels.push({ gx, gy, gz, dist, lit: 0, bounce: 0 });
        }
      }
    }

    let liked = false;
    let flipCount = 0;
    let waveStart = -10;
    let rotY = -0.36;
    let rotX = 0.22;
    let targetRotY = -0.36;
    let targetRotX = 0.22;

    canvas.addEventListener('pointermove', (e) => {
      const rect = canvas.getBoundingClientRect();
      const nx = ((e.clientX - rect.left) / rect.width - 0.5) * 2;
      const ny = ((e.clientY - rect.top) / rect.height - 0.5) * 2;
      targetRotY = -0.34 + nx * 0.32;
      targetRotX = 0.22 + ny * 0.18;
    });
    canvas.addEventListener('pointerleave', () => {
      targetRotY = -0.36;
      targetRotX = 0.22;
    });

    function syncCodeUI() {
      const lineBtn = document.getElementById('code-line-btn');
      const lineText = document.getElementById('code-line-text');
      const lineFn = document.getElementById('code-line-fn');
      const isEn = window.WowUISite && window.WowUISite.getLang() === 'en';

      if (lineBtn) lineBtn.classList.toggle('hl-rose', liked);
      if (lineText) lineText.classList.toggle('hl-mint', liked);
      if (lineFn) lineFn.classList.toggle('hl-rose', liked);

      if (triggerBtn) {
        triggerBtn.classList.toggle('is-liked', liked);
        const icon = triggerBtn.querySelector('.heart-glyph');
        const lbl = triggerBtn.querySelector('.heart-label');
        if (icon) icon.textContent = liked ? '♥' : '♡';
        if (lbl) {
          lbl.textContent = liked
            ? (isEn ? 'Liked (_liked = true)' : '已点亮 (_liked = true)')
            : (isEn ? 'Like (_liked = false)' : '点击喜欢 (_liked = false)');
        }
      }

      if (teleDirty) {
        teleDirty.textContent = liked ? 'Dirty Nodes: 1 / 12' : 'Dirty Nodes: 0 / 12';
        teleDirty.classList.add('is-flash');
        setTimeout(() => teleDirty.classList.remove('is-flash'), 650);
      }
      if (teleCount) {
        teleCount.textContent = `Signal Flips: ${flipCount}`;
      }
    }

    function toggleLike(forceState) {
      liked = typeof forceState === 'boolean' ? forceState : !liked;
      flipCount++;
      waveStart = performance.now() * 0.001;
      syncCodeUI();
    }

    canvas.addEventListener('click', () => toggleLike());
    if (triggerBtn) triggerBtn.addEventListener('click', () => toggleLike());
    if (replayBtn) {
      replayBtn.addEventListener('click', () => {
        liked = false;
        waveStart = performance.now() * 0.001;
        syncCodeUI();
        setTimeout(() => toggleLike(true), 260);
      });
    }
    window.addEventListener('wowui:langchange', syncCodeUI);

    function project3D(x, y, z, rx, ry) {
      const cy = Math.cos(ry), sy = Math.sin(ry);
      const x1 = x * cy - z * sy;
      const z1 = x * sy + z * cy;
      const cx = Math.cos(rx), sx = Math.sin(rx);
      const y2 = y * cx - z1 * sx;
      const z2 = y * sx + z1 * cx;
      const fov = 660;
      const sc = fov / (fov + z2 + 230);
      return { x: W * 0.5 + x1 * sc, y: H * 0.5 + y2 * sc, z: z2 };
    }

    function drawCube(cx, cy, cz, size, rx, ry, litAmount, lightMode) {
      const h = size * 0.47;
      const verts = [
        [cx - h, cy - h, cz - h], [cx + h, cy - h, cz - h],
        [cx + h, cy + h, cz - h], [cx - h, cy + h, cz - h],
        [cx - h, cy - h, cz + h], [cx + h, cy - h, cz + h],
        [cx + h, cy + h, cz + h], [cx - h, cy + h, cz + h]
      ].map((v) => project3D(v[0], v[1], v[2], rx, ry));

      // Only draw visible faces (back-face cull via 2D cross product)
      const faces = [
        { idx: [0, 1, 2, 3], shade: 1.00 }, // front
        { idx: [5, 4, 7, 6], shade: 0.62 }, // back
        { idx: [4, 5, 1, 0], shade: 1.18 }, // top highlight
        { idx: [3, 2, 6, 7], shade: 0.48 }, // bottom
        { idx: [4, 0, 3, 7], shade: 0.78 }, // left
        { idx: [1, 5, 6, 2], shade: 0.86 }  // right
      ];

      // Base unlit color vs lit ruby-coral color
      const baseR = lightMode ? 128 : 66;
      const baseG = lightMode ? 142 : 71;
      const baseB = lightMode ? 166 : 82;

      const litR = 244;
      const litG = 52;
      const litB = 88;

      const r0 = baseR + (litR - baseR) * litAmount;
      const g0 = baseG + (litG - baseG) * litAmount;
      const b0 = baseB + (litB - baseB) * litAmount;

      for (let f = 0; f < faces.length; f++) {
        const fc = faces[f];
        const p0 = verts[fc.idx[0]];
        const p1 = verts[fc.idx[1]];
        const p2 = verts[fc.idx[2]];
        const p3 = verts[fc.idx[3]];
        // Winding check
        const cross = (p1.x - p0.x) * (p2.y - p0.y) - (p1.y - p0.y) * (p2.x - p0.x);
        if (cross <= 0) continue;

        const rr = Math.min(255, Math.round(r0 * fc.shade + litAmount * 14));
        const gg = Math.min(255, Math.round(g0 * fc.shade + (fc.shade > 1.1 ? litAmount * 28 : 0)));
        const bb = Math.min(255, Math.round(b0 * fc.shade + (fc.shade > 1.1 ? litAmount * 22 : 0)));

        ctx.beginPath();
        ctx.moveTo(p0.x, p0.y);
        ctx.lineTo(p1.x, p1.y);
        ctx.lineTo(p2.x, p2.y);
        ctx.lineTo(p3.x, p3.y);
        ctx.closePath();
        ctx.fillStyle = `rgb(${rr},${gg},${bb})`;
        ctx.fill();
        ctx.strokeStyle = litAmount > 0.3
          ? `rgba(255, 196, 210, ${0.14 + litAmount * 0.22})`
          : (lightMode ? 'rgba(255,255,255,0.28)' : 'rgba(255,255,255,0.08)');
        ctx.lineWidth = 0.7;
        ctx.stroke();
      }
    }

    function tick(now) {
      const t = now * 0.001;
      const lightMode = isLight();
      ctx.clearRect(0, 0, W, H);

      const idle = reducedMotion ? 0 : Math.sin(t * 0.7) * 0.1;
      rotY += (targetRotY + idle - rotY) * 0.08;
      rotX += (targetRotX - rotX) * 0.08;

      // Soft ambient glow behind heart when liked
      let avgLit = 0;
      const elapsed = t - waveStart;
      for (let i = 0; i < voxels.length; i++) {
        const v = voxels[i];
        const delay = v.dist * 0.045;
        const targetLit = (elapsed >= delay) ? (liked ? 1 : 0) : v.lit;
        v.lit += (targetLit - v.lit) * 0.16;
        avgLit += v.lit;
        if (elapsed >= delay && elapsed < delay + 0.42) {
          v.bounce = Math.sin(((elapsed - delay) / 0.42) * Math.PI) * (liked ? 12 : -5);
        } else {
          v.bounce *= 0.85;
        }
      }
      avgLit /= voxels.length || 1;

      if (avgLit > 0.02) {
        const glow = ctx.createRadialGradient(W * 0.5, H * 0.48, 12, W * 0.5, H * 0.48, 220);
        glow.addColorStop(0, `rgba(244, 63, 94, ${0.28 * avgLit})`);
        glow.addColorStop(0.55, `rgba(251, 113, 133, ${0.1 * avgLit})`);
        glow.addColorStop(1, 'rgba(244, 63, 94, 0)');
        ctx.fillStyle = glow;
        ctx.fillRect(0, 0, W, H);
      }

      const unit = 32;
      const sorted = voxels.map((v) => {
        const x = v.gx * unit;
        const y = v.gy * unit;
        const z = v.gz * unit - v.bounce;
        const p = project3D(x, y, z, rotX, rotY);
        return { v, x, y, z, depth: p.z };
      });
      sorted.sort((a, b) => b.depth - a.depth);

      for (let i = 0; i < sorted.length; i++) {
        const item = sorted[i];
        drawCube(item.x, item.y, item.z, unit, rotX, rotY, item.v.lit, lightMode);
      }

      if (!reducedMotion) requestAnimationFrame(tick);
    }

    syncCodeUI();
    window.addEventListener('wowui:themechange', () => tick(performance.now()));
    requestAnimationFrame(tick);
  }

  function boot() {
    initScrollVars();
    initCosmicCanvas();
    initHeroPrism();
    initSkwasmStage();
    initVoxelHeart();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', boot);
  } else {
    boot();
  }
})();
