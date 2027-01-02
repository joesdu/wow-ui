/* ==========================================================================
   WowUI Documentation Portal Engine
   Manifest Loader, Sidebar Filter & Channel Pills, Full GFM/Alert/Mermaid
   Markdown Renderer, Copy & AI Menu, Right-Rail Scroll-Spy TOC
   ========================================================================== */

(function () {
  'use strict';

  const CAT_ICONS = {
    rocket: '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z"/><path d="m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z"/></svg>',
    book: '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M4 19.5v-15A2.5 2.5 0 0 1 6.5 2H20v20H6.5a2.5 2.5 0 0 1 0-5H20"/></svg>',
    code: '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><polyline points="16 18 22 12 16 6"/><polyline points="8 6 2 12 8 18"/></svg>',
    grid: '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="3" y="3" width="7" height="7" rx="1.5"/><rect x="14" y="3" width="7" height="7" rx="1.5"/><rect x="3" y="14" width="7" height="7" rx="1.5"/><rect x="14" y="14" width="7" height="7" rx="1.5"/></svg>',
    cpu: '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="4" y="4" width="16" height="16" rx="2"/><rect x="9" y="9" width="6" height="6"/><path d="M9 1v3m6-3v3M9 20v3m6-3v3M20 9h3m-3 5h3M1 9h3m-3 5h3"/></svg>',
    history: '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5"/><path d="M12 7v5l3 2"/></svg>'
  };

  let manifest = null;
  let activeSlug = '';
  let activeChannel = 'all';
  let filterQuery = '';
  let currentRawMd = '';
  let tocObserver = null;
  let mermaidLoader = null;
  const openCats = new Set(['start', 'tutorial', 'syntax', 'components', 'arch', 'release']);
  const mdCache = new Map();

  const shellEl = document.getElementById('docs-shell');
  const sidebarEl = document.getElementById('docs-sidebar');
  const treeEl = document.getElementById('docs-sidebar-tree');
  const mainEl = document.getElementById('docs-main');
  const tocEl = document.getElementById('docs-toc');
  const tocListEl = document.getElementById('docs-toc-list');
  const filterInput = document.getElementById('docs-sidebar-filter');
  const sbHomeLink = document.getElementById('sb-home-link');
  const mobileTitleEl = document.getElementById('docs-mobile-current');

  const isEn = () => window.WowUISite && window.WowUISite.getLang() === 'en';

  function esc(s) {
    return String(s || '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;');
  }

  function slugifyHeading(text, used) {
    const base = text
      .toLowerCase()
      .replace(/<[^>]+>/g, '')
      .replace(/[^\w\u4e00-\u9fa5\s-]/g, '')
      .trim()
      .replace(/\s+/g, '-') || 'section';
    let id = base;
    let n = 2;
    while (used.has(id)) {
      id = `${base}-${n++}`;
    }
    used.add(id);
    return id;
  }

  function resolveDocHref(rawHref) {
    if (!rawHref) return '#';
    if (/^(https?:|mailto:|#)/i.test(rawHref)) return rawHref;
    const [pathPart, hashPart] = rawHref.split('#');
    const clean = pathPart.replace(/^(\.\.\/)+/, '').replace(/^\.\//, '');
    const fileName = clean.split('/').pop();
    const map = (manifest && manifest.linkMap) || {};

    if (map[clean]) return `#/${map[clean]}${hashPart ? '' : ''}`;
    if (map[fileName]) return `#/${map[fileName]}`;
    if (clean.startsWith('docs/')) {
      const sub = clean.slice(5);
      if (map[sub]) return `#/${map[sub]}`;
    }
    // External repository file fallback
    return `https://github.com/joesdu/wow-ui/blob/main/${clean}`;
  }

  function resolveDocImageSrc(rawHref) {
    if (!rawHref) return '';
    if (/^(https?:|data:)/i.test(rawHref)) return rawHref;
    const clean = rawHref.split('#')[0].replace(/^(\.\.\/)+/, '').replace(/^\.\//, '');
    if (clean.startsWith('docs/assets/readme/')) {
      return `./assets/readme/${clean.slice('docs/assets/readme/'.length)}`;
    }
    return `https://raw.githubusercontent.com/joesdu/wow-ui/main/${clean}`;
  }

  /* ------------------------------------------------------------------------
     Bespoke Zero-Dependency GFM Markdown -> HTML Renderer
     ------------------------------------------------------------------------ */
  function renderInline(text) {
    const codeTokens = [];
    let s = esc(text);

    // Inline code first
    s = s.replace(/`([^`]+)`/g, (_, code) => {
      const idx = codeTokens.length;
      codeTokens.push(`<code>${code}</code>`);
      return `\u0001${idx}\u0001`;
    });

    // Images
    s = s.replace(/!\[([^\]]*)\]\(([^)]+)\)/g, (_, alt, url) => {
      const src = resolveDocImageSrc(url);
      return `<img src="${esc(src)}" alt="${alt}" style="max-width:100%;border-radius:10px;border:1px solid var(--line);" loading="lazy" />`;
    });

    // Links
    s = s.replace(/\[([^\]]+)\]\(([^)]+)\)/g, (_, label, url) => {
      const href = resolveDocHref(url);
      const ext = /^https?:/i.test(href) ? ' target="_blank" rel="noopener"' : '';
      return `<a href="${esc(href)}"${ext}>${label}</a>`;
    });

    // Auto-links <https://...>
    s = s.replace(/&lt;(https?:\/\/[^&\s]+)&gt;/g, (_, url) => `<a href="${url}" target="_blank" rel="noopener">${url}</a>`);

    // Bold, italic, strikethrough
    s = s.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
    s = s.replace(/~~([^~]+)~~/g, '<del>$1</del>');
    s = s.replace(/(^|[\s(])\*([^*\n]+)\*(?=[\s).,;:!?]|$)/g, '$1<em>$2</em>');

    // Restore inline code
    s = s.replace(/\u0001(\d+)\u0001/g, (_, idx) => codeTokens[Number(idx)]);
    return s;
  }

  function renderMarkdown(md) {
    const lines = md.replace(/\r\n/g, '\n').split('\n');
    const out = [];
    const headings = [];
    const usedIds = new Set();
    let i = 0;

    function isTableStart(idx) {
      if (idx + 1 >= lines.length) return false;
      const a = lines[idx].trim();
      const b = lines[idx + 1].trim();
      return a.includes('|') && /^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)+\|?$/.test(b);
    }

    function splitTableRow(row) {
      let r = row.trim();
      if (r.startsWith('|')) r = r.slice(1);
      if (r.endsWith('|')) r = r.slice(0, -1);
      // Respect escaped pipes
      return r.split(/(?<!\\)\|/).map((c) => c.replace(/\\\|/g, '|').trim());
    }

    while (i < lines.length) {
      const line = lines[i];
      const trimmed = line.trim();

      if (!trimmed) {
        i++;
        continue;
      }

      // Fenced code blocks
      const fenceMatch = trimmed.match(/^(`{3,}|~{3,})\s*([A-Za-z0-9_+.-]*)/);
      if (fenceMatch) {
        const marker = fenceMatch[1][0];
        const minLen = fenceMatch[1].length;
        const lang = (fenceMatch[2] || '').toLowerCase();
        const codeLines = [];
        i++;
        while (i < lines.length) {
          const endM = lines[i].trim().match(new RegExp(`^${marker}{${minLen},}\\s*$`));
          if (endM) {
            i++;
            break;
          }
          codeLines.push(lines[i]);
          i++;
        }
        const rawCode = codeLines.join('\n');
        if (lang === 'mermaid') {
          out.push(`
            <div class="md-mermaid-box">
              <div class="md-mermaid-head">
                <span>MERMAID DIAGRAM</span>
                <button type="button" class="md-copy-btn" data-copy="${esc(rawCode)}">${isEn() ? 'Copy source' : '复制源码'}</button>
              </div>
              <div class="md-mermaid-body"><div class="mermaid">${esc(rawCode)}</div></div>
            </div>`);
        } else {
          const highlighted = window.WowUISite
            ? window.WowUISite.highlightCode(rawCode, lang)
            : esc(rawCode);
          const langBadge = lang || 'text';
          out.push(`
            <div class="md-code-block">
              <div class="md-code-head">
                <span>${esc(langBadge)}</span>
                <button type="button" class="md-copy-btn" data-copy="${esc(rawCode)}">${isEn() ? 'Copy' : '复制代码'}</button>
              </div>
              <pre><code>${highlighted}</code></pre>
            </div>`);
        }
        continue;
      }

      // Headings
      const hMatch = trimmed.match(/^(#{1,4})\s+(.+?)\s*#*$/);
      if (hMatch) {
        const level = hMatch[1].length;
        const rawH = hMatch[2];
        const plainH = rawH.replace(/`([^`]+)`/g, '$1').replace(/\[([^\]]+)\]\([^)]+\)/g, '$1').replace(/\*\*([^*]+)\*\*/g, '$1');
        const id = slugifyHeading(plainH, usedIds);
        if (level === 2 || level === 3) {
          headings.push({ level, id, text: plainH });
        }
        out.push(`<h${level} id="${id}">${renderInline(rawH)}</h${level}>`);
        i++;
        continue;
      }

      // Horizontal rule
      if (/^([-*_])\1{2,}\s*$/.test(trimmed)) {
        out.push('<hr />');
        i++;
        continue;
      }

      // Blockquote & GitHub Alerts
      if (trimmed.startsWith('>')) {
        const bqLines = [];
        while (i < lines.length && lines[i].trim().startsWith('>')) {
          bqLines.push(lines[i].replace(/^\s*>\s?/, ''));
          i++;
        }
        const first = (bqLines[0] || '').trim();
        const alertM = first.match(/^\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]$/i);
        if (alertM) {
          const kind = alertM[1].toLowerCase();
          const labelMap = { note: 'NOTE', tip: 'TIP', important: 'IMPORTANT', warning: 'WARNING', caution: 'CAUTION' };
          const bodyHtml = renderMarkdown(bqLines.slice(1).join('\n')).html;
          out.push(`<div class="md-alert ${kind}"><div class="md-alert-title">${labelMap[kind]}</div>${bodyHtml}</div>`);
        } else {
          const bodyHtml = renderMarkdown(bqLines.join('\n')).html;
          out.push(`<blockquote>${bodyHtml}</blockquote>`);
        }
        continue;
      }

      // GFM Tables
      if (isTableStart(i)) {
        const headers = splitTableRow(lines[i]);
        const alignRaw = splitTableRow(lines[i + 1]);
        const aligns = alignRaw.map((cell) => {
          if (cell.startsWith(':') && cell.endsWith(':')) return 'center';
          if (cell.endsWith(':')) return 'right';
          return 'left';
        });
        i += 2;
        const rows = [];
        while (i < lines.length && lines[i].trim().includes('|') && !lines[i].trim().startsWith('#')) {
          rows.push(splitTableRow(lines[i]));
          i++;
        }
        let tbl = '<div class="md-table-wrap"><table><thead><tr>';
        headers.forEach((h, idx) => {
          tbl += `<th style="text-align:${aligns[idx] || 'left'}">${renderInline(h)}</th>`;
        });
        tbl += '</tr></thead><tbody>';
        rows.forEach((r) => {
          tbl += '<tr>';
          headers.forEach((_, idx) => {
            tbl += `<td style="text-align:${aligns[idx] || 'left'}">${renderInline(r[idx] || '')}</td>`;
          });
          tbl += '</tr>';
        });
        tbl += '</tbody></table></div>';
        out.push(tbl);
        continue;
      }

      // Unordered / Ordered Lists (supporting indented fenced code blocks inside list items)
      const ulM = line.match(/^(\s*)[-*+]\s+(.*)$/);
      const olM = line.match(/^(\s*)\d+\.\s+(.*)$/);
      if (ulM || olM) {
        const isOl = Boolean(olM);
        const items = [];
        while (i < lines.length) {
          const cur = lines[i];
          const m = isOl ? cur.match(/^\s*\d+\.\s+(.*)$/) : cur.match(/^\s*[-*+]\s+(.*)$/);
          if (m) {
            items.push({ text: m[1], extras: [] });
            i++;
          } else if (items.length && /^\s{2,}(`{3,}|~{3,})\s*([A-Za-z0-9_+.-]*)/.test(cur)) {
            const fm = cur.trim().match(/^(`{3,}|~{3,})\s*([A-Za-z0-9_+.-]*)/);
            const fMark = fm[1][0];
            const fLen = fm[1].length;
            const fLang = (fm[2] || '').toLowerCase();
            const indentMatch = cur.match(/^(\s+)/);
            const stripLen = indentMatch ? indentMatch[1].length : 0;
            const fLines = [];
            i++;
            while (i < lines.length) {
              if (lines[i].trim().match(new RegExp(`^${fMark}{${fLen},}\\s*$`))) {
                i++;
                break;
              }
              fLines.push(lines[i].length >= stripLen && lines[i].slice(0, stripLen).trim() === '' ? lines[i].slice(stripLen) : lines[i]);
              i++;
            }
            const rawCode = fLines.join('\n');
            const highlighted = window.WowUISite ? window.WowUISite.highlightCode(rawCode, fLang) : esc(rawCode);
            items[items.length - 1].extras.push(`
              <div class="md-code-block" style="margin:10px 0;">
                <div class="md-code-head">
                  <span>${esc(fLang || 'text')}</span>
                  <button type="button" class="md-copy-btn" data-copy="${esc(rawCode)}">${isEn() ? 'Copy' : '复制代码'}</button>
                </div>
                <pre><code>${highlighted}</code></pre>
              </div>`);
          } else if (/^\s{2,}\S/.test(cur) && items.length) {
            items[items.length - 1].text += ' ' + cur.trim();
            i++;
          } else if (cur.trim() === '' && i + 1 < lines.length && /^\s{2,}(`{3,}|~{3,})/.test(lines[i + 1])) {
            i++;
          } else {
            break;
          }
        }
        const tag = isOl ? 'ol' : 'ul';
        out.push(`<${tag}>${items.map((it) => `<li>${renderInline(it.text)}${it.extras.join('')}</li>`).join('')}</${tag}>`);
        continue;
      }

      // Paragraph
      const pLines = [];
      while (i < lines.length) {
        const cur = lines[i];
        const t = cur.trim();
        if (!t || /^(#{1,4}\s|```|~~~|>|[-*+]\s|\d+\.\s|[-*_]{3,}$)/.test(t) || isTableStart(i)) {
          break;
        }
        pLines.push(t);
        i++;
      }
      if (pLines.length) {
        out.push(`<p>${renderInline(pLines.join(' '))}</p>`);
      } else {
        i++;
      }
    }

    return { html: out.join('\n'), headings };
  }

  /* ------------------------------------------------------------------------
     Progressive Mermaid Renderer (loads cleanly from CDN when online)
     ------------------------------------------------------------------------ */
  function renderMermaidDiagrams() {
    const blocks = mainEl.querySelectorAll('.mermaid');
    if (!blocks.length) return;
    if (!mermaidLoader) {
      mermaidLoader = import('https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.esm.min.mjs')
        .then((m) => m.default || m)
        .catch(() => null);
    }
    mermaidLoader.then((mermaid) => {
      if (!mermaid) return;
      const theme = document.documentElement.getAttribute('data-theme') === 'light' ? 'default' : 'dark';
      try {
        mermaid.initialize({
          startOnLoad: false,
          theme,
          securityLevel: 'loose',
          fontFamily: 'Inter, system-ui, sans-serif'
        });
        mermaid.run({ nodes: blocks });
      } catch {}
    });
  }

  /* ------------------------------------------------------------------------
     Sidebar Rendering
     ------------------------------------------------------------------------ */
  function renderSidebar() {
    if (!manifest || !treeEl) return;
    const en = isEn();
    const q = filterQuery.toLowerCase();

    if (sbHomeLink) sbHomeLink.classList.toggle('is-active', !activeSlug);

    let html = '';
    for (const cat of manifest.categories) {
      if (activeChannel !== 'all' && cat.channel !== activeChannel) continue;
      const docsInCat = manifest.docs.filter((d) => {
        if (d.category !== cat.id) return false;
        if (!q) return true;
        const hay = `${d.title} ${d.titleEn} ${d.slug} ${d.summary} ${d.summaryEn}`.toLowerCase();
        return hay.includes(q);
      });
      if (!docsInCat.length) continue;

      const isOpen = q.length > 0 || openCats.has(cat.id) || docsInCat.some((d) => d.slug === activeSlug);
      const catTitle = en ? (cat.titleEn || cat.title) : cat.title;

      html += `
        <div class="docs-cat${isOpen ? ' is-open' : ''}" data-cat="${cat.id}">
          <button type="button" class="docs-cat-btn" data-cat-toggle="${cat.id}">
            <span class="docs-cat-left">
              <span class="docs-cat-icon">${CAT_ICONS[cat.icon] || ''}</span>
              <span>${esc(catTitle)}</span>
            </span>
            <span class="docs-cat-meta">
              <span>${docsInCat.length}</span>
              <svg class="docs-cat-chev" width="12" height="12" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8"><path d="m6 4 4 4-4 4"/></svg>
            </span>
          </button>
          <div class="docs-cat-items">
            ${docsInCat.map((d) => {
              const t = en ? (d.titleEn || d.title) : d.title;
              const act = d.slug === activeSlug ? ' is-active' : '';
              const badge = d.badge ? `<span class="docs-nav-badge">${esc(d.badge)}</span>` : '';
              return `<a class="docs-nav-link${act}" href="#/${d.slug}"><span>${esc(t)}</span>${badge}</a>`;
            }).join('')}
          </div>
        </div>`;
    }

    if (!html) {
      html = `<div style="padding:20px 12px;font-size:13px;color:var(--ink-4);">${en ? 'No matching documents.' : '没有匹配的文档。'}</div>`;
    }
    treeEl.innerHTML = html;

    treeEl.querySelectorAll('[data-cat-toggle]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const id = btn.getAttribute('data-cat-toggle');
        if (openCats.has(id)) openCats.delete(id);
        else openCats.add(id);
        btn.closest('.docs-cat').classList.toggle('is-open');
      });
    });

    treeEl.querySelectorAll('.docs-nav-link').forEach((link) => {
      link.addEventListener('click', () => {
        if (sidebarEl) sidebarEl.classList.remove('open');
      });
    });
  }

  /* ------------------------------------------------------------------------
     Docs Landing Page (#/)
     ------------------------------------------------------------------------ */
  function renderLanding() {
    const en = isEn();
    shellEl.classList.add('is-landing');
    tocEl.style.display = 'none';
    if (mobileTitleEl) mobileTitleEl.textContent = en ? 'WowUI Docs' : 'WowUI 文档首页';
    document.title = en ? 'WowUI Docs — Guides, Tutorials & API Reference' : 'WowUI 文档中心 — 教程、语法、组件与架构参考';

    const topicCards = manifest.categories.map((cat) => {
      const list = manifest.docs.filter((d) => d.category === cat.id);
      const title = en ? (cat.titleEn || cat.title) : cat.title;
      return `
        <div class="docs-topic-box">
          <div class="docs-topic-box-head">
            <strong><span style="color:var(--link);">${CAT_ICONS[cat.icon] || ''}</span> ${esc(title)}</strong>
            <span>${list.length} ${en ? 'docs' : '篇'}</span>
          </div>
          <ul class="docs-topic-list">
            ${list.slice(0, 6).map((d) => `
              <li>
                <a href="#/${d.slug}">
                  <span>${esc(en ? (d.titleEn || d.title) : d.title)}</span>
                  <span style="font-family:var(--font-mono);font-size:11px;color:var(--ink-4);">→</span>
                </a>
              </li>`).join('')}
            ${list.length > 6 ? `<li><a href="#/${list[0].slug}" style="color:var(--link);font-weight:600;">${en ? `View all ${list.length} chapters →` : `查看全部 ${list.length} 篇章节 →`}</a></li>` : ''}
          </ul>
        </div>`;
    }).join('');

    mainEl.innerHTML = `
      <section class="docs-landing-hero">
        <div>
          <h1>${en ? 'WowUI Documentation' : 'WowUI 文档'}</h1>
          <p>${en
            ? 'Build six-platform native GPU apps with .wowui components or pure C# 15. Start with your first desktop window, master Design Tokens, and ship zero-warning Native AOT.'
            : '用 .wowui 单文件组件或纯 C# 15 构建六端原生 GPU 应用。从第一个窗口出发，系统掌握响应式内核、Design Token、布局引擎与 Native AOT 发布。'}</p>
          <div class="docs-landing-actions">
            <a class="btn btn-cobalt" href="#/getting-started">${en ? 'Get Started' : '快速开始'} →</a>
            <a class="btn btn-secondary" style="height:40px;padding:0 16px;font-size:14px;" href="#/tutorial-readme">${en ? '10-Chapter Tutorial' : '10 章中文实战教程'}</a>
            <a class="btn btn-secondary" style="height:40px;padding:0 16px;font-size:14px;" href="samples.html">${en ? 'Browse Samples' : '浏览示例工程'}</a>
          </div>
        </div>
        <div style="display:flex;justify-content:center;">
          <img src="assets/hero-engine.png" width="170" height="170" alt="WowUI Layered Engine Architecture" style="filter:drop-shadow(0 16px 32px rgba(56,189,248,0.22));" />
        </div>
      </section>

      <section class="docs-entry-cards">
        <div class="docs-entry-card">
          <div class="docs-entry-top">
            <span class="docs-entry-icon">${CAT_ICONS.grid}</span>
            <span style="color:var(--ink-4);">↗</span>
          </div>
          <h3>${en ? 'Component & Token Reference' : '组件与 Token 参考'}</h3>
          <p>${en ? 'Explore AntDesign (70), ArcDesign (276), Mobile, Charts, AI X, Web3, LiveMarkdown, and 2,199 Lucide icons.' : '查阅 8 大原生组件库、57 组 Design Token 补丁与 2,199 个 Lucide 矢量图标。'}</p>
          <div class="docs-entry-links">
            <a href="components.html">${en ? 'Directory' : '组件目录'}</a>
            <a href="#/components">AntDesign</a>
            <a href="#/lucide-icons">Lucide</a>
          </div>
        </div>

        <div class="docs-entry-card">
          <div class="docs-entry-top">
            <span class="docs-entry-icon" style="color:var(--syn-dir);background:rgba(167,139,250,0.14);">✦</span>
            <span style="color:var(--ink-4);">↗</span>
          </div>
          <h3>${en ? 'AI-First Development' : 'AI 辅助开发'}</h3>
          <p>${en ? 'Provide llms.txt, llms-full.txt, and strict Native AOT rules directly to coding agents.' : '为编程助手一键注入 llms.txt、全量上下文包与无头验证规则。'}</p>
          <div class="docs-entry-links">
            <a href="#/ai-guide">${en ? 'AI Guide' : 'AI 指南'}</a>
            <a href="llms.txt" target="_blank" rel="noopener">llms.txt</a>
            <a href="llms-full.txt" target="_blank" rel="noopener">llms-full.txt</a>
          </div>
        </div>

        <div class="docs-entry-card">
          <div class="docs-entry-top">
            <span class="docs-entry-icon" style="color:var(--brand);background:var(--brand-soft);">${CAT_ICONS.cpu}</span>
            <span style="color:var(--ink-4);">↗</span>
          </div>
          <h3>${en ? 'Architecture & Native AOT' : '架构原理与 Native AOT'}</h3>
          <p>${en ? 'Dive into NodeArena (SoA), NImpeller / Skwasm backends, benchmarks, and 6-platform CI.' : '深入 NodeArena、6 阶段 GPU 管线、六端实现矩阵与 0 B 稳态基准。'}</p>
          <div class="docs-entry-links">
            <a href="#/architecture">${en ? 'Architecture' : '架构'}</a>
            <a href="#/cross-platform">${en ? '6 Platforms' : '六端'}</a>
            <a href="#/benchmarks-aot">AOT</a>
          </div>
        </div>
      </section>

      <div class="docs-topics-head">
        <h2>${en ? 'Browse by Topic' : '按主题浏览'}</h2>
        <span>${manifest.categories.length} ${en ? 'Topics' : '个主题'} · ${manifest.docs.length} ${en ? 'Docs' : '篇文档'} · v${manifest.version}</span>
      </div>

      <section class="docs-topics-grid">${topicCards}</section>
    `;
  }

  /* ------------------------------------------------------------------------
     Article View (#/<slug>)
     ------------------------------------------------------------------------ */
  async function renderArticle(slug) {
    const idx = manifest.docs.findIndex((d) => d.slug === slug);
    if (idx === -1) {
      renderLanding();
      return;
    }

    const doc = manifest.docs[idx];
    const cat = manifest.categories.find((c) => c.id === doc.category);
    const prevDoc = idx > 0 ? manifest.docs[idx - 1] : null;
    const nextDoc = idx < manifest.docs.length - 1 ? manifest.docs[idx + 1] : null;
    const en = isEn();

    shellEl.classList.remove('is-landing');
    tocEl.style.display = '';
    const titleText = en ? (doc.titleEn || doc.title) : doc.title;
    const catTitle = cat ? (en ? (cat.titleEn || cat.title) : cat.title) : '';
    document.title = `${titleText} — WowUI Docs`;
    if (mobileTitleEl) mobileTitleEl.textContent = titleText;

    mainEl.innerHTML = `<div style="padding:40px 0;color:var(--ink-3);">${en ? 'Loading document...' : '正在加载文档...'}</div>`;

    let md = mdCache.get(slug);
    if (!md) {
      try {
        const res = await fetch(`./${doc.file}`);
        if (!res.ok) throw new Error(`HTTP ${res.status}`);
        md = await res.text();
        mdCache.set(slug, md);
      } catch (err) {
        mainEl.innerHTML = `<div class="md-alert warning"><div class="md-alert-title">LOAD ERROR</div><p>${esc(err.message)}</p></div>`;
        return;
      }
    }
    currentRawMd = md;

    const { html, headings } = renderMarkdown(md);
    const ghUrl = `${manifest.repo}/blob/main/${doc.github}`;

    mainEl.innerHTML = `
      <div class="doc-head-bar">
        <nav class="doc-breadcrumb" aria-label="Breadcrumb">
          <a href="#/">${en ? 'Docs' : '文档'}</a>
          <span>›</span>
          <span>${esc(catTitle)}</span>
        </nav>

        <div class="doc-ai-menu-wrap" id="doc-ai-menu">
          <button type="button" class="doc-ai-btn" id="doc-ai-toggle">
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/></svg>
            <span>${en ? 'Copy & AI' : '复制与 AI'}</span>
            <span style="font-size:10px;opacity:0.7;">▾</span>
          </button>
          <div class="doc-ai-dropdown">
            <button type="button" id="ai-copy-md">📋 ${en ? 'Copy Raw Markdown' : '复制 Markdown 原文'}</button>
            <button type="button" id="ai-copy-url">🔗 ${en ? 'Copy Page Link' : '复制当前页面链接'}</button>
            <a href="llms.txt" target="_blank" rel="noopener">✦ ${en ? 'Open llms.txt' : '打开 llms.txt (AI 索引)'}</a>
            <a href="llms-full.txt" target="_blank" rel="noopener">📚 ${en ? 'Open llms-full.txt' : '打开 llms-full.txt'}</a>
            <a href="${esc(ghUrl)}" target="_blank" rel="noopener">↗ ${en ? 'View Source on GitHub' : '在 GitHub 查看源码'}</a>
          </div>
        </div>
      </div>

      <h1 class="doc-article-title">${esc(titleText)}</h1>
      <p class="doc-article-lead">${esc(en ? (doc.summaryEn || doc.summary) : doc.summary)}</p>

      <div class="doc-meta-strip">
        <span class="doc-status-pill">${esc(doc.status || '稳定')}</span>
        <span>v${esc(manifest.version)} · ${esc(manifest.updatedAt)}</span>
        <span>${en ? `~${doc.readMin} min read` : `约 ${doc.readMin} 分钟阅读`}</span>
        <span style="font-family:var(--font-mono);font-size:11.5px;color:var(--ink-4);">${esc(doc.github)}</span>
      </div>

      <article class="doc-prose">${html}</article>

      <nav class="doc-pager" aria-label="Document Navigation">
        ${prevDoc ? `
          <a class="doc-pager-card" href="#/${prevDoc.slug}">
            <span class="doc-pager-dir">← ${en ? 'Previous' : '上一篇'}</span>
            <span class="doc-pager-title">${esc(en ? (prevDoc.titleEn || prevDoc.title) : prevDoc.title)}</span>
          </a>` : '<div></div>'}
        ${nextDoc ? `
          <a class="doc-pager-card next" href="#/${nextDoc.slug}">
            <span class="doc-pager-dir">${en ? 'Next' : '下一篇'} →</span>
            <span class="doc-pager-title">${esc(en ? (nextDoc.titleEn || nextDoc.title) : nextDoc.title)}</span>
          </a>` : '<div></div>'}
      </nav>
    `;

    // Wire Copy & AI dropdown
    const aiWrap = document.getElementById('doc-ai-menu');
    const aiToggle = document.getElementById('doc-ai-toggle');
    if (aiToggle && aiWrap) {
      aiToggle.addEventListener('click', (e) => {
        e.stopPropagation();
        aiWrap.classList.toggle('open');
      });
      document.addEventListener('click', (e) => {
        if (!e.target.closest('#doc-ai-menu')) aiWrap.classList.remove('open');
      });
    }
    const copyMdBtn = document.getElementById('ai-copy-md');
    if (copyMdBtn) {
      copyMdBtn.addEventListener('click', () => {
        window.WowUISite.copyText(currentRawMd, en ? 'Markdown copied for AI!' : '已复制整篇 Markdown 原文（可直接粘贴给 AI）');
        aiWrap.classList.remove('open');
      });
    }
    const copyUrlBtn = document.getElementById('ai-copy-url');
    if (copyUrlBtn) {
      copyUrlBtn.addEventListener('click', () => {
        window.WowUISite.copyText(window.location.href, en ? 'Page link copied' : '已复制页面链接');
        aiWrap.classList.remove('open');
      });
    }

    renderToc(headings);
    renderMermaidDiagrams();
    window.scrollTo({ top: 0, behavior: 'instant' });
  }

  function renderToc(headings) {
    if (tocObserver) {
      tocObserver.disconnect();
      tocObserver = null;
    }
    if (!headings.length) {
      tocListEl.innerHTML = '';
      tocEl.style.display = 'none';
      return;
    }
    tocEl.style.display = '';
    tocListEl.innerHTML = headings.map((h, idx) => `
      <li>
        <a class="docs-toc-link lvl-${h.level}${idx === 0 ? ' is-active' : ''}" href="#${esc(h.id)}" data-toc-id="${esc(h.id)}">${esc(h.text)}</a>
      </li>`).join('');

    tocListEl.querySelectorAll('.docs-toc-link').forEach((a) => {
      a.addEventListener('click', (e) => {
        e.preventDefault();
        const id = a.getAttribute('data-toc-id');
        const target = document.getElementById(id);
        if (target) target.scrollIntoView({ behavior: 'smooth', block: 'start' });
      });
    });

    if ('IntersectionObserver' in window) {
      tocObserver = new IntersectionObserver((entries) => {
        const visible = entries.filter((e) => e.isIntersecting);
        if (!visible.length) return;
        const id = visible[0].target.id;
        tocListEl.querySelectorAll('.docs-toc-link').forEach((link) => {
          link.classList.toggle('is-active', link.getAttribute('data-toc-id') === id);
        });
      }, { rootMargin: '-76px 0px -70% 0px' });

      headings.forEach((h) => {
        const el = document.getElementById(h.id);
        if (el) tocObserver.observe(el);
      });
    }
  }

  function parseRoute() {
    const hash = (window.location.hash || '').replace(/^#\/?/, '').trim();
    if (!hash || hash === '/') return '';
    return hash.split('?')[0];
  }

  async function onRouteChange() {
    if (!manifest) return;
    activeSlug = parseRoute();
    renderSidebar();
    if (!activeSlug) {
      renderLanding();
    } else {
      await renderArticle(activeSlug);
    }
  }

  async function init() {
    try {
      const res = await fetch('./assets/docs-manifest.json');
      manifest = await res.json();
    } catch (err) {
      mainEl.innerHTML = `<div class="md-alert warning"><div class="md-alert-title">ERROR</div><p>Failed to load docs manifest: ${esc(err.message)}</p></div>`;
      return;
    }

    if (filterInput) {
      filterInput.addEventListener('input', () => {
        filterQuery = filterInput.value.trim();
        renderSidebar();
      });
    }

    document.querySelectorAll('.docs-ch-pill').forEach((btn) => {
      btn.addEventListener('click', () => {
        activeChannel = btn.getAttribute('data-channel');
        document.querySelectorAll('.docs-ch-pill').forEach((b) => b.classList.toggle('is-active', b === btn));
        renderSidebar();
      });
    });

    const mobileToggle = document.getElementById('docs-mobile-toggle');
    if (mobileToggle && sidebarEl) {
      mobileToggle.addEventListener('click', () => sidebarEl.classList.toggle('open'));
    }

    const topBtn = document.getElementById('docs-scroll-top');
    if (topBtn) {
      topBtn.addEventListener('click', () => window.scrollTo({ top: 0, behavior: 'smooth' }));
    }

    window.addEventListener('hashchange', onRouteChange);
    window.addEventListener('wowui:langchange', onRouteChange);
    window.addEventListener('wowui:themechange', () => {
      if (activeSlug) renderArticle(activeSlug);
    });

    await onRouteChange();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
