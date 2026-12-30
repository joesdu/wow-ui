/* ==========================================================================
   WowUI Site Core Shell
   Shared Navbar, Dropdowns, Theme Toggle, Bilingual Toggle, ⌘K Search, Toast
   ========================================================================== */

(function () {
  'use strict';

  const STORAGE_THEME = 'wowui-theme';
  const STORAGE_LANG = 'wowui-lang';

  const state = {
    theme: document.documentElement.getAttribute('data-theme') || 'dark',
    lang: localStorage.getItem(STORAGE_LANG) || 'zh',
    searchIndex: null,
    cmdSelected: 0,
    cmdFiltered: []
  };

  window.WowUISite = {
    getTheme: () => state.theme,
    getLang: () => state.lang,
    setTheme,
    toggleTheme,
    setLang,
    toggleLang,
    openSearch,
    closeSearch,
    copyText,
    showToast,
    highlightCode
  };

  function setTheme(theme) {
    state.theme = theme === 'light' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-theme', state.theme);
    try { localStorage.setItem(STORAGE_THEME, state.theme); } catch {}
    updateThemeButtons();
    window.dispatchEvent(new CustomEvent('wowui:themechange', { detail: { theme: state.theme } }));
  }

  function toggleTheme() {
    setTheme(state.theme === 'dark' ? 'light' : 'dark');
  }

  function updateThemeButtons() {
    const isLight = state.theme === 'light';
    const isEn = state.lang === 'en';
    document.querySelectorAll('[data-theme-toggle]').forEach((btn) => {
      const label = btn.querySelector('[data-theme-label]');
      const iconSun = btn.querySelector('.ic-sun');
      const iconMoon = btn.querySelector('.ic-moon');
      if (iconSun) iconSun.style.display = isLight ? 'none' : 'block';
      if (iconMoon) iconMoon.style.display = isLight ? 'block' : 'none';
      if (label) {
        label.textContent = isLight
          ? (isEn ? 'Cosmos Dark' : '深空暗色')
          : (isEn ? 'Morning Paper' : '浅色纸面');
      }
      btn.setAttribute('aria-label', isLight ? 'Switch to dark theme' : 'Switch to light theme');
    });
  }

  function setLang(lang) {
    state.lang = lang === 'en' ? 'en' : 'zh';
    document.documentElement.lang = state.lang === 'en' ? 'en' : 'zh-CN';
    try { localStorage.setItem(STORAGE_LANG, state.lang); } catch {}
    applyI18n();
    updateThemeButtons();
    window.dispatchEvent(new CustomEvent('wowui:langchange', { detail: { lang: state.lang } }));
  }

  function toggleLang() {
    setLang(state.lang === 'zh' ? 'en' : 'zh');
  }

  function applyI18n() {
    const isEn = state.lang === 'en';
    document.querySelectorAll('[data-zh][data-en]').forEach((el) => {
      const next = isEn ? el.getAttribute('data-en') : el.getAttribute('data-zh');
      if (el.tagName === 'INPUT' && el.hasAttribute('placeholder')) {
        el.setAttribute('placeholder', next);
      } else {
        el.textContent = next;
      }
    });
    document.querySelectorAll('[data-lang-label]').forEach((el) => {
      el.textContent = isEn ? 'EN' : '中';
    });
  }

  // Toast helper
  let toastTimer = null;
  function showToast(msg) {
    let el = document.getElementById('wowui-toast');
    if (!el) {
      el = document.createElement('div');
      el.id = 'wowui-toast';
      el.className = 'site-toast';
      el.setAttribute('role', 'status');
      el.setAttribute('aria-live', 'polite');
      document.body.appendChild(el);
    }
    el.textContent = msg;
    el.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.remove('show'), 2200);
  }

  async function copyText(text, label) {
    try {
      await navigator.clipboard.writeText(text);
    } catch {
      const ta = document.createElement('textarea');
      ta.value = text;
      ta.style.position = 'fixed';
      ta.style.opacity = '0';
      document.body.appendChild(ta);
      ta.select();
      document.execCommand('copy');
      ta.remove();
    }
    const isEn = state.lang === 'en';
    showToast(label || (isEn ? 'Copied to clipboard' : '已复制到剪贴板'));
  }

  // Lightweight zero-dependency syntax highlighter
  function escapeHtml(s) {
    return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  }

  function encodeTokenId(n) {
    let s = '';
    let x = n;
    do {
      s = String.fromCharCode(65 + (x % 26)) + s;
      x = Math.floor(x / 26) - 1;
    } while (x >= 0);
    return s;
  }

  function decodeTokenId(str) {
    let n = 0;
    for (let i = 0; i < str.length; i++) {
      n = n * 26 + (str.charCodeAt(i) - 64);
    }
    return n - 1;
  }

  function highlightCode(raw, lang) {
    const l = (lang || '').toLowerCase();
    const escaped = escapeHtml(raw);
    if (!l || l === 'text' || l === 'plaintext') return escaped;

    const placeholders = [];
    function stash(cls, text) {
      const id = encodeTokenId(placeholders.length);
      placeholders.push(`<span class="${cls}">${text}</span>`);
      return `\uE000${id}\uE001`;
    }

    let s = escaped;

    // Comments first
    if (l === 'powershell' || l === 'ps1' || l === 'bash' || l === 'sh' || l === 'shell' || l === 'yaml') {
      s = s.replace(/(^|\s)(#[^\n]*)/gm, (_, pre, c) => pre + stash('tok-com', c));
    } else {
      s = s.replace(/(\/\*[\s\S]*?\*\/)/g, (m) => stash('tok-com', m));
      s = s.replace(/(&lt;!--[\s\S]*?--&gt;)/g, (m) => stash('tok-com', m));
      s = s.replace(/(^|[^:])(\/\/[^\n]*)/gm, (_, pre, c) => pre + stash('tok-com', c));
    }

    // Strings
    s = s.replace(/(&quot;(?:\\.|[^&]|&(?!quot;))*?&quot;|"(?:\\.|[^"\\])*")/g, (m) => stash('tok-str', m));

    // Token interpolations {token.X}
    s = s.replace(/(\{token\.[A-Za-z0-9_]+\})/g, (m) => stash('tok-tok', m));

    // Directives (@component, @namespace, @using, @import, @if, @for, @switch, @param, etc.)
    s = s.replace(/(^|[\s(])(@[A-Za-z_][A-Za-z0-9_-]*)/gm, (_, pre, d) => pre + stash('tok-dir', d));

    // HTML/XML/.wowui tags
    if (l === 'wowui' || l === 'xml' || l === 'html') {
      s = s.replace(/(&lt;\/?)([A-Za-z][A-Za-z0-9_.-]*)/g, (_, br, tag) => {
        const cls = /^[A-Z]/.test(tag) ? 'tok-type' : 'tok-tag';
        return br + stash(cls, tag);
      });
      s = s.replace(/\b(bind:[a-zA-Z0-9-]+|style:[a-zA-Z0-9-]+|class:[a-zA-Z0-9-]+|state:[a-zA-Z0-9-]+|on[A-Z][A-Za-z]+|slot|ref|scoped|lang|token)(?==)/g, (m) => stash('tok-attr', m));
    }

    // C# / .wowui keywords
    if (l === 'csharp' || l === 'cs' || l === 'wowui') {
      s = s.replace(/\b(public|private|protected|internal|static|readonly|sealed|partial|class|struct|record|interface|enum|void|return|var|new|using|namespace|async|await|try|catch|finally|if|else|switch|case|default|for|foreach|in|while|true|false|null|string|int|float|double|bool|decimal|override|get|set|ref)\b/g, (m) => stash('tok-kw', m));
      s = s.replace(/\b(Signal|Computed|ReactiveEffect|WowComponent|AliasToken|MapToken|SeedToken|ColorRgba|ConfigProvider|ThemeConfig|AntButton|AntButtonType|AntCard|AntSwitch|AntInput|AntEmpty|AntTable|WowUIDesktopApplication|NodeArena|DisplayList|ResolvedStyleSheet|StyleSheetBuilder|RenderContext|DisposableBag)\b/g, (m) => stash('tok-type', m));
    } else if (l === 'css' || l === 'less') {
      s = s.replace(/\b(display|flex-direction|align-items|justify-content|gap|padding|margin|background|border|border-radius|border-color|color|font-size|font-weight|width|height|transition|transform|opacity|grid-template-columns|overflow|position)\b(?=\s*:)/g, (m) => stash('tok-attr', m));
    } else if (l === 'powershell' || l === 'bash' || l === 'sh' || l === 'shell') {
      s = s.replace(/\b(dotnet|git|cd|code|bun|python)\b/g, (m) => stash('tok-kw', m));
      s = s.replace(/(\s--?[A-Za-z0-9-]+)/g, (m) => stash('tok-attr', m));
    }

    // Numbers (never collides with \uE000[A-Z]+\uE001 sentinels!)
    s = s.replace(/\b(\d+(?:\.\d+)?(?:px|ms|rem|em|%|f)?)\b/g, (m) => stash('tok-num', m));

    // Restore placeholders (iterate twice in case of nested stashes)
    for (let pass = 0; pass < 2; pass++) {
      s = s.replace(/\uE000([A-Z]+)\uE001/g, (_, id) => placeholders[decodeTokenId(id)] || '');
    }
    return s;
  }

  // Dropdown menus
  function initDropdowns() {
    const items = document.querySelectorAll('.nav-item[data-dropdown]');
    items.forEach((item) => {
      const btn = item.querySelector('.nav-drop-btn');
      if (!btn) return;
      btn.addEventListener('click', (e) => {
        e.stopPropagation();
        const isOpen = item.classList.contains('open');
        closeAllDropdowns();
        if (!isOpen) {
          item.classList.add('open');
          btn.setAttribute('aria-expanded', 'true');
        }
      });
    });

    document.addEventListener('click', (e) => {
      if (!e.target.closest('.nav-item[data-dropdown]')) {
        closeAllDropdowns();
      }
    });
  }

  function closeAllDropdowns() {
    document.querySelectorAll('.nav-item[data-dropdown].open').forEach((item) => {
      item.classList.remove('open');
      const btn = item.querySelector('.nav-drop-btn');
      if (btn) btn.setAttribute('aria-expanded', 'false');
    });
  }

  // Mobile Nav Drawer
  function initMobileNav() {
    const btn = document.getElementById('mobile-menu-btn');
    const drawer = document.getElementById('mobile-nav-drawer');
    if (!btn || !drawer) return;
    btn.addEventListener('click', () => {
      const open = drawer.classList.toggle('open');
      btn.setAttribute('aria-expanded', String(open));
    });
    drawer.querySelectorAll('a').forEach((a) => {
      a.addEventListener('click', () => {
        drawer.classList.remove('open');
        btn.setAttribute('aria-expanded', 'false');
      });
    });
  }

  // ⌘K Command Palette
  function ensureSearchModal() {
    if (document.getElementById('wowui-cmd-backdrop')) return;
    const html = `
      <div class="cmd-backdrop" id="wowui-cmd-backdrop" role="dialog" aria-modal="true" aria-labelledby="cmd-title">
        <div class="cmd-dialog">
          <div class="cmd-header">
            <div>
              <h2 id="cmd-title" data-zh="搜索 WowUI" data-en="Search WowUI">搜索 WowUI</h2>
              <p data-zh="快速检索 24 篇文档、10 章教程、组件生态、示例与 AI 索引。" data-en="Search 24 docs, 10 tutorial chapters, components, samples, and AI resources.">快速检索 24 篇文档、10 章教程、组件生态、示例与 AI 索引。</p>
            </div>
            <button type="button" class="cmd-close" id="cmd-close-btn" aria-label="Close">✕</button>
          </div>
          <div class="cmd-input-wrap">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" style="color:var(--ink-3);flex:0 0 auto;">
              <circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/>
            </svg>
            <input type="text" class="cmd-input" id="cmd-input" autocomplete="off" spellcheck="false"
                   data-zh="搜索文档、AntDesign、ArcDesign、Native AOT、Playground..."
                   data-en="Search docs, AntDesign, ArcDesign, Native AOT, Playground..."
                   placeholder="搜索文档、AntDesign、ArcDesign、Native AOT、Playground..." />
            <span class="kbd-pill">Esc</span>
          </div>
          <div class="cmd-results" id="cmd-results"></div>
          <div class="cmd-footer">
            <span>↑↓ <span data-zh="选择" data-en="Navigate">选择</span> · ↵ <span data-zh="打开" data-en="Open">打开</span></span>
            <span id="cmd-count"></span>
          </div>
        </div>
      </div>`;
    document.body.insertAdjacentHTML('beforeend', html);

    const backdrop = document.getElementById('wowui-cmd-backdrop');
    const closeBtn = document.getElementById('cmd-close-btn');
    const input = document.getElementById('cmd-input');

    backdrop.addEventListener('click', (e) => {
      if (e.target === backdrop) closeSearch();
    });
    closeBtn.addEventListener('click', closeSearch);

    input.addEventListener('input', () => {
      state.cmdSelected = 0;
      renderSearchResults(input.value.trim());
    });

    input.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowDown') {
        e.preventDefault();
        if (state.cmdFiltered.length) {
          state.cmdSelected = (state.cmdSelected + 1) % state.cmdFiltered.length;
          updateSelectedCmdRow();
        }
      } else if (e.key === 'ArrowUp') {
        e.preventDefault();
        if (state.cmdFiltered.length) {
          state.cmdSelected = (state.cmdSelected - 1 + state.cmdFiltered.length) % state.cmdFiltered.length;
          updateSelectedCmdRow();
        }
      } else if (e.key === 'Enter') {
        e.preventDefault();
        const target = state.cmdFiltered[state.cmdSelected];
        if (target) {
          closeSearch();
          window.location.href = target.url;
        }
      }
    });
  }

  async function loadSearchIndex() {
    if (state.searchIndex) return state.searchIndex;
    try {
      const res = await fetch('./assets/search-index.json');
      const items = await res.json();
      // Merge extra component/package items if catalog-data.js is loaded
      if (window.WOWUI_CATALOG && Array.isArray(window.WOWUI_CATALOG.quickSearch)) {
        state.searchIndex = items.concat(window.WOWUI_CATALOG.quickSearch);
      } else {
        state.searchIndex = items;
      }
    } catch {
      state.searchIndex = [
        { type: 'experience', group: '在线体验', groupEn: 'Interactive', title: 'Skwasm Playground', titleEn: 'Skwasm Playground', desc: '浏览器实跑 .NET 11 + SkiaSharp WASM', descEn: 'Run .NET 11 + SkiaSharp WASM live', url: './playground/', keywords: 'playground wasm' },
        { type: 'doc', group: '文档', groupEn: 'Docs', title: '文档中心', titleEn: 'Documentation', desc: '阅读完整教程、语法、组件与架构文档', descEn: 'Read tutorials, syntax, components, and architecture', url: 'docs.html', keywords: 'docs' }
      ];
    }
    return state.searchIndex;
  }

  async function openSearch() {
    ensureSearchModal();
    applyI18n();
    const backdrop = document.getElementById('wowui-cmd-backdrop');
    const input = document.getElementById('cmd-input');
    backdrop.classList.add('open');
    state.cmdSelected = 0;
    await loadSearchIndex();
    renderSearchResults(input.value.trim());
    setTimeout(() => input.focus(), 20);
  }

  function closeSearch() {
    const backdrop = document.getElementById('wowui-cmd-backdrop');
    if (backdrop) backdrop.classList.remove('open');
  }

  function renderSearchResults(query) {
    const listEl = document.getElementById('cmd-results');
    const countEl = document.getElementById('cmd-count');
    if (!listEl || !state.searchIndex) return;

    const isEn = state.lang === 'en';
    const q = query.toLowerCase();
    const tokens = q.split(/\s+/).filter(Boolean);

    let matched = state.searchIndex;
    if (tokens.length) {
      matched = state.searchIndex.filter((it) => {
        const hay = `${it.title || ''} ${it.titleEn || ''} ${it.desc || ''} ${it.descEn || ''} ${it.keywords || ''}`.toLowerCase();
        return tokens.every((t) => hay.includes(t));
      });
    }

    state.cmdFiltered = matched.slice(0, 40);
    if (countEl) {
      countEl.textContent = isEn ? `${state.cmdFiltered.length} results` : `${state.cmdFiltered.length} 条结果`;
    }

    if (!state.cmdFiltered.length) {
      listEl.innerHTML = `<div class="cmd-empty">${isEn ? 'No matching results found.' : '未找到匹配内容，换个关键词试试。'}</div>`;
      return;
    }

    // Group results
    const groups = new Map();
    state.cmdFiltered.forEach((item, idx) => {
      const g = isEn ? (item.groupEn || item.group) : item.group;
      if (!groups.has(g)) groups.set(g, []);
      groups.get(g).push({ item, idx });
    });

    const iconMap = { experience: '▶', page: '⌘', ai: '✦', doc: '§', component: '◈' };
    let html = '';
    for (const [gName, rows] of groups.entries()) {
      html += `<div class="cmd-group-title">${escapeHtml(gName)}</div>`;
      for (const { item, idx } of rows) {
        const title = isEn ? (item.titleEn || item.title) : item.title;
        const desc = isEn ? (item.descEn || item.desc) : item.desc;
        const sel = idx === state.cmdSelected ? ' is-selected' : '';
        html += `
          <a class="cmd-item${sel}" href="${item.url}" data-cmd-idx="${idx}">
            <div class="cmd-item-main">
              <span class="cmd-item-icon">${iconMap[item.type] || '§'}</span>
              <div class="cmd-item-text">
                <div class="cmd-item-title">${escapeHtml(title)}</div>
                <div class="cmd-item-desc">${escapeHtml(desc || '')}</div>
              </div>
            </div>
            <span style="color:var(--ink-4);font-size:12px;">↵</span>
          </a>`;
      }
    }
    listEl.innerHTML = html;

    listEl.querySelectorAll('.cmd-item').forEach((row) => {
      row.addEventListener('mouseenter', () => {
        state.cmdSelected = Number(row.getAttribute('data-cmd-idx'));
        updateSelectedCmdRow();
      });
      row.addEventListener('click', () => closeSearch());
    });
  }

  function updateSelectedCmdRow() {
    document.querySelectorAll('#cmd-results .cmd-item').forEach((row) => {
      const isSel = Number(row.getAttribute('data-cmd-idx')) === state.cmdSelected;
      row.classList.toggle('is-selected', isSel);
      if (isSel) row.scrollIntoView({ block: 'nearest' });
    });
  }

  // Global copy buttons
  function initCopyButtons() {
    document.addEventListener('click', (e) => {
      const btn = e.target.closest('[data-copy]');
      if (!btn) return;
      const text = btn.getAttribute('data-copy');
      if (text) copyText(text);
    });
  }

  // Global keyboard shortcuts
  function initShortcuts() {
    document.addEventListener('keydown', (e) => {
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        const backdrop = document.getElementById('wowui-cmd-backdrop');
        if (backdrop && backdrop.classList.contains('open')) closeSearch();
        else openSearch();
      } else if (e.key === 'Escape') {
        closeSearch();
        closeAllDropdowns();
      }
    });
  }

  // Optional live GitHub star badge refresh (gracefully silent if offline/rate-limited)
  function initGitHubBadge() {
    const badges = document.querySelectorAll('[data-gh-stars]');
    if (!badges.length) return;
    try {
      const cached = sessionStorage.getItem('wowui-gh-stars');
      if (cached) {
        badges.forEach((b) => { b.textContent = cached; });
        return;
      }
    } catch {}
    fetch('https://api.github.com/repos/joesdu/wow-ui', { headers: { Accept: 'application/vnd.github+json' } })
      .then((r) => (r.ok ? r.json() : null))
      .then((d) => {
        if (d && typeof d.stargazers_count === 'number') {
          const txt = `★ ${d.stargazers_count}`;
          badges.forEach((b) => { b.textContent = txt; });
          try { sessionStorage.setItem('wowui-gh-stars', txt); } catch {}
        }
      })
      .catch(() => {});
  }

  // Bootstrap on DOMContentLoaded
  function boot() {
    document.documentElement.setAttribute('data-theme', state.theme);
    document.documentElement.lang = state.lang === 'en' ? 'en' : 'zh-CN';

    document.querySelectorAll('[data-theme-toggle]').forEach((btn) => {
      btn.addEventListener('click', toggleTheme);
    });
    document.querySelectorAll('[data-lang-toggle]').forEach((btn) => {
      btn.addEventListener('click', toggleLang);
    });
    document.querySelectorAll('[data-search-open]').forEach((btn) => {
      btn.addEventListener('click', openSearch);
    });

    initDropdowns();
    initMobileNav();
    initCopyButtons();
    initShortcuts();
    applyI18n();
    updateThemeButtons();
    initGitHubBadge();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', boot);
  } else {
    boot();
  }
})();
