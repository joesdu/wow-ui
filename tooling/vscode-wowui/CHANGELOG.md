# Changelog

All notable changes to the **WowUI VS Code Extension (`wowui-vscode`)** are documented in this file.

## [0.3.2] - 2026-12-19

Aligned with the **WowUI `0.2.0-beta.1`** ecosystem release.

### Added
- VS Code Marketplace & OpenVSX publishing readiness: MIT `LICENSE`, `CHANGELOG.md`, 128x128 RGBA brand `icon.png`, `galleryBanner`, `repository`, `homepage`, `bugs`, `keywords`, and `qna` metadata.
- Platform-specific OPC `.vsix` packaging (`--target <platform>`, e.g., `win32-x64`, `linux-x64`, `darwin-arm64`) with `<Identity TargetPlatform="..." />`, `<Icon>`, `<License>`, and optional `--bundle-preview <dir>` support for self-contained Live Preview binaries.
- Automated multi-platform Marketplace release workflow bundling Native AOT `wowui-lsp` per target OS.

### Improved
- Auto-incrementing strict 3-part SemVer local packaging with explicit `--version` / `--no-auto-version` release stamping without mutating tracked `package.json`.

## [0.3.1] - 2026-12-16

### Added
- Full/range/on-type formatting (`;`, `}`, `\n`), F2 symbol rename, code folding ranges, and document highlights via `wowui-lsp`.
- Auto-`@using` quick fixes and completion imports across `.wowui` and companion `.cs` files.
- Enhanced Live Preview split layouts: Open Preview Below (`wowui.openPreviewBelow`), Toggle Split Layout (`wowui.togglePreviewSplitLayout`), independent Close Preview (`wowui.closePreview`), `Auto (VS Code)` theme sync, and `Auto Fit` `ResizeObserver` viewport sizing.

## [0.3.0] - 2026-12-14

### Added
- Dual-mode Live Preview panel powered by `WowUI.PreviewHost`: live runtime rendering in shadow-copied unloadable `AssemblyLoadContext`, sub-50ms style/template hot-patching, zero-build Static AST fallback, Design Token theme/viewport/`[WowPreview]` scenario switching, and interactive box-model inspect-to-source reveal.

## [0.2.0] - 2026-12-10

### Added
- Shared Native AOT `wowui-lsp` LSP v2 incremental document sync (`textDocumentSync: 2`), live unsaved `.cs`/`.css`/`.less`/`.svg` companion sync, Design Token & LESS IntelliSense, bidirectional C# <-> `.wowui` definition/references, semantic tokens, document outline, and virtual projected C# (`.g.cs`) viewer.
- Canonical TextMate grammar (`source.wowui`), language configuration, code snippets, file nesting defaults, and F12 DevTools entry command.
