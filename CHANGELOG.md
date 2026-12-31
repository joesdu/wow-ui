# Changelog

All notable changes to **WowUI** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning 2.0.0](https://semver.org/).

## [0.2.2] - 2027-01-01

Enterprise reporting, 1D/Data Matrix barcodes & scanners, cross-platform OS secure credential storage, printing/WebView/schema-form capabilities, mobile `.wowui` `@liveActivity` Dynamic Island + hardware sensors/zero-GC camera pipeline, and 20+ community bug & pre-release audit fixes.

### Added

- **Banded report engine, runtime `ReportViewer` & visual `ReportDesigner` (`WowUI.Reporting`, `FEAT-53`, #53)** — added standalone Native-AOT-ready `WowUI.Reporting` package with source-generated JSON `ReportDefinition` (7 band kinds and 9 element kinds including scannable 1D/2D `Barcode`, `Table`, `Image`, and cyclic-safe multi-page `Subreport`), zero-reflection `DictionaryReportDataSource` and `TypedReportDataSource<TItem>`, recursive-descent `ReportExpressionEvaluator` (`[Field]`, `@Param`, `[PageNumber]`, `[TotalPages]`, `[GroupKey]`, `[GroupCount]`, `IIf`, `Format`, `Sum`/`Avg`/`Count`/`Min`/`Max`/`Custom`), two-pass `ReportDocumentEngine`, read-only `ReportViewer` (`PDF`/`XLSX`/`HTML`/`CSV`/`PNG` export + `PrintAmbient` OS printing), and 3-column `ReportDesigner` (toolbox, grid-snapped move/resize/align, 64-step Undo/Redo, and Live Preview).
- **Cross-platform encrypted credential storage `ISecureStorage` (`FEAT-54`, #54)** — added `ISecureStorage` across Windows DPAPI (`[LibraryImport("crypt32.dll")]` with SHA-256 envelope & atomic file swap), macOS Keychain (`Security.framework`), and Linux Secret Service (`libsecret` stdin/stdout pipe with zero `argv` leakage), plus authenticated AES-256 + HMAC-SHA256 `AdditionalEntropy` binding and strict refusal of plaintext fallbacks.
- **Pure-managed 1D & Data Matrix ECC 200 barcodes and scanner inputs (`FEAT-55`, #55)** — added zero-dependency `LinearBarcodeEncoder` (`Code 128` Auto A/B/C, `Code 39`, `EAN-13`, `EAN-8`, `UPC-A`, `ITF`, `Codabar`), `DataMatrixEncoder` (ISO/IEC 16022 ECC 200 `10×10`–`44×44` with Latin-1 and UTF-8 ECI `000026`), `BarcodeEncoder` (`VectorPath`, crisp `SVG`, and RFC 2083 `PNG` export), `BarcodeWedgeScannerController` + `IBarcodeCameraProvider`, and `ArcBarcode` / `AntBarcode` / `ArcBarcodeScannerInput` / `AntBarcodeScannerInput`.
- **Enterprise printing, form schema designer, `ArcDataGrid` transactions, `ArcLookup` & `IWebViewService` (`FEAT-48`–`FEAT-52`, #48–#52)** — added `IPrintService` (`Win32PrintService` GDI + `PdfExporter`/`XlsxExporter`/`HtmlExporter`/`CsvExporter`/`PngPageExporter` + `ArcPrintPreview`), JSON-driven `ArcFormSchemaRenderer` & `ArcFormDesigner`, `ArcDataGrid` dirty-row transactions / batch edit / remote pagination / master-detail, multi-column `ArcLookup`, and `Win32WebView2Service` / `ArcWebView` / `AntWebView`.
- **Mobile `.wowui` `@liveActivity` Dynamic Island compiler, hardware sensors, biometrics, GPS & zero-GC camera stream (`MOB-11`)** — added `IMobileSensorService`, `IMobileBiometricService`, `IMobileLocationService`, triple-buffered `VideoFrameBuffer` + `<AdmCameraView />` (`0 B / 0 GC` steady-state GPU texture updates), and dual C# / Swift 5.9+ ActivityKit `@liveActivity` source generation with `<AdmDynamicIsland />` and Android 16+ promoted live capsules.
- **Single-source GitHub Pages documentation & catalog generator (`WEB-04`)** — added `site/` and pure-ASCII `build/build-pages.ps1` dynamically synchronizing all packable NuGet packages, 24 documentation pages, search index, and `llms.txt` / `llms-full.txt`.

### Fixed

- **Popup, picker, form, table, router, scroll, Win32 OLE, Markdown, lexer, pagination & chart issues (`FIX-56`–`FIX-75`, #56–#75)**:
  - Reset `Open`/`Expanded` without auto-reopening on re-enable across all 14 `ArcPopupPortalHost` components (#56), tracked explicit selection state for non-nullable value types in `ArcSelect<TValue>` (#57), enforced `MinDate`/`MaxDate`/`DisabledDate` across `ArcDateRangePicker` (#58) and `ArcDateTimePicker` (#59), migrated mounted `ArcFormItem` fields on runtime `ArcForm.Controller` replacement (#60), and resolved inward precision grid bounds across `ArcNumberField`, `ArcMoneyInput`, and `AdmStepper` (#61).
  - Stepped `AntInputNumber` from uncommitted typed text (#62), reactively refreshed same-`Key` `AntTabs` `ContentText`/`Content` panes (#63) and `ArcTable` column headers (#64), deduplicated duplicate/empty CSV headers in `ArcDataGrid.ImportDelimitedText` (#65), preserved browser `popstate` shadow history index in `BrowserHistoryBridgeAdapter` (#66), added optional-parameter route backtracking (#67) and catch-all URL segment escaping (#68), preserved post-growth animated `VirtualListHost.ScrollToIndex` targets (#69), revoked Win32 `DropTarget` in `WM_DESTROY` before `HWND` destruction (#70), unified `MarkdownStreamingParser` cross-blank-line list/footnote/code reuse (#71), supported `$@"..."` / `$$@"..."` verbatim interpolated strings across `WowUiLexer`/emitter/LSP (#72), subtracted nested scroll offsets in `ScrollView.ScrollIntoView` (#73), upgraded `AntPagination` to 64-bit ceiling arithmetic (#74), and drew `ScatterChart.ShowQuadrantLines` through the visible data centroid (#75).
- **Pre-release full-codebase deep audit (`AUDIT-02`)** — hardened `WowUI.Reporting` (strictly transitive `ReportValue.CompareTo`, preserved row/group context & `FormatString` in two-pass `[TotalPages]`, real scannable `BarcodeEncoder` integration, `VisibleExpression` filtering in XLSX/CSV, WinAnsi PDF typography & inline images, 5×7 bitmap PNG text & 64-bit overflow guards, group-band designer targeting, and cached `ReportViewer` rendering); added 64-bit overflow guards in `ArcPagination`/`ArcDataGrid`/`ArcLookup`/`ArcRulerSlider`/`AdmSlider`/`HistogramChart`; added value-type selection tracking to `ArcRadioGroup<TValue>`/`ArcRadioCards<TValue>`, runtime `Controller` migration to `AntFormItem<TValue>`, inward rounding bounds to `ArcScrubInput`/`AntInputNumber`, untracked dynamic slot mounting in `ArcTabs`/`ArcDock*`/`AntList`/`XBubbleList`, `NaN`/`Infinity` vector guards across 9 chart plots/graphs, `ColorRgba` PNG channel & ECI `000026` Data Matrix fixes in `Barcodes`, length-prefixed `InMemorySecureStorage` keys & macOS `kSecMatchLimitAll`, unified `position: sticky` `HitTest`/`OverlayPositioner` coordinates, strict IID filtering & `ICoreWebView2_3` `QueryInterface` in `Win32WebView2Service`, nested `'/'` child route combination & external history sync in `WowRouter`, nested link-definition prefix reuse in `MarkdownStreamingParser`, and raw/verbatim interpolated string handling across `WowUiCodeEmitter`, `WowUiFormatter`, and `PreviewExpressionEvaluator` (upstream `TD-10` re-checked: `Avalonia.NImpeller 3.50.0.7` remains latest).

## [0.2.1] - 2026-12-30

Component ecosystem usability, top-layer popup overlays, native file-picker integration, Apple CoreText & IME parity, and CI/AOT stability release.

### Added

- **Native macOS & iOS IME composition and commit bridge (`FIX-42`)** — wired `NSTextInputClient` on macOS and `UITextInput` pre-edit / marked-text composition & commit callbacks on iOS directly into `TextEditModel` and `InputServicesAmbient`.
- **Top-layer portal popup hosting for `WowUI.ArcDesign` (`FIX-45`)** — extended `PortalOverlayManager` with `AutoSizeWidth`, `AutoSizeHeight`, `MatchAnchorWidth`, `MinPopupWidth`, `AllowAnchorPointerEvents`, and `AlignToAnchorOrigin`, and introduced zero-reflection `ArcPopupPortalHost` across all 13 select, date/time/color picker, phone, and mention popups.
- **Multi-line caret hit-testing, scoped scroll lookup & pointer-capture template events (`AUDIT-01`)** — added `TextEditModel.HitTestCaretIndexAtPoint` / `MoveCaretToPoint` for soft-wrapped and multi-line inputs, `ScrollViewController` zero-reflection scoped node lookup (`FindNearestForNode` / `FindNearestScrollableNode`), `LayoutStyleTable` scroll-offset listeners, `VirtualListHost.UpdateFixedItemHeight`, and `.wowui` `onGotPointerCapture` / `onLostPointerCapture` template event bindings in `WowUiCodeEmitter` and `WowUiLanguageService`.

### Fixed

- **Full `WowUI.AntDesign` ecosystem & `WowUI.ArcDesign` usability and multi-window safety audit (`AUDIT-01`)** — unified cross-window/cross-scheduler `CheckAccess()` guards, `PostToFrame` theme synchronization, standalone-mount style fallbacks, first-frame multi-window styling, and nested Provider isolation across `AntDesign`, `Charts`, `Mobile`, `Web3`, `X`, and `ArcDesign`; resolved `AntSelect` ambient portal fallback & value-type `default(TValue)` selection, `AntAvatar` / `Web3NftImage` / `AdmAvatar` / `AdmImage` first-mount texture binding, `AntForm` / `ArcFormItem` nested item isolation, `AntTabs` hidden-panel focus & `display: none`, `AntSplitter` slot remount & divider box deduction, `AntMessageHost` modal layering, `ArcLazyValueField` / `ArcCombobox` `RelatedTarget` portal blur handling, `ArcDataGrid` inline editing & string sorting, `ArcCodeEditor` / `ArcDiffEditor` / `ArcTerminalView` active-line reveal & single-line `nowrap`, mobile gesture pointer-capture lifecycles, and UTF-16 grapheme-cluster boundaries.
- **`WowUI.ArcDesign` popup occlusion, container expansion & `ArcDateTimePicker` layout (`FIX-45`)** — hosted select and picker dropdowns in the topmost `PortalOverlayManager` layer so `ArcCard` (`overflow: hidden`) and sibling controls never clip or occlude popups and opening a popup causes zero parent height change; eliminated right-side whitespace and double inner borders in `ArcDateTimePicker` and `VectorPathTable` residue on `ArcColorPicker` close.
- **`ArcAvatarUpload` & `ArcFileDropzone` native file dialog and mobile SAF integration (`FIX-46`)** — wired `ArcAvatarUpload` (`NodeImageBinding` + `ContentBytes` decoding + `Remove()` clearing) and `ArcFileDropzone` directly to `FileDialogAmbient`, normalized bare and wildcard extensions (`png`, `*.json`), added `AndroidFileDialogMimeHelper` custom-extension fallback & SAF `content://` local cache staging, and marshalled off-thread mobile file-picker completions back onto the UI `ReactiveScheduler`.
- **`AntInputNumber` stepper button bounds (`FIX-44`)** — stretched `.ant-input-number-handler-wrap` along the cross axis with rounded `Overflow = Hidden` clipping and single-edge inner borders (`BorderLeft`/`BorderRight` in RTL and `BorderTop`), preventing stepper buttons from overflowing `Small` and `Middle` inputs.
- **Apple `CoreText` CJK scaling, grapheme clusters, narrow-column wrapping & macOS multi-window/Metal readback (`FIX-36`–`FIX-41`, `FIX-43`)** — preserved scaled CJK glyph IDs via `CTFontCreateCopyWithAttributes`, measured and rasterized full grapheme clusters (combining accents, ZWJ, keycaps, skin tones, flags), prevented wide-cluster overflow and isolated-`\r` / zero-width (`ZWSP`/`VS15`/`VS16`/`ZWJ`) line-break drift, routed macOS `NSEvent` input to the owning `NSWindow`, retained Metal drawable textures before submission for synchronous screenshots, and fixed Desktop GPU comparison text contrast.
- **Gallery startup splash & CI / Native AOT gate reliability (`STARTUP-01`, `FIX-47`)** — stabilized `GalleryStartupSplash` reveal timing under 100 ms, updated dual-renderer `demo-desktop` Native AOT deployable budget baseline (`18.26 / 19.00 MB`), serialized `DevToolsRemoteServer` WebSocket close handshakes under `_sendLock` without aborting closing sockets, disabled HTTP Keep-Alive on `>= 400` error responses, hardened `SteadyAllocationMeasure` against one-time CoreCLR Tiered-JIT promotion spikes, and closed `TD-17` deterministic image-decode scheduling.

## [0.2.0] - 2026-12-30

Gallery startup UX and renderer comparison release.

### Added

- **Gallery startup splash (`STARTUP-01`)** — displays an opaque native loading window before synchronous renderer/backend initialization, closes immediately after the first Gallery frame, and reports separate splash-visible and full-page first-frame timings.
- **Runtime renderer selection (`DEMO-01`)** — Desktop and Gallery demos accept `--renderer gpu|impeller` (and `--engine` as an alias), while retaining their existing defaults. Gallery runs the same full ecosystem scene on both backends; Desktop uses a renderer-comparison scene for the default GPU path because its diagnostic suite is Impeller-specific.

### Fixed

- **Transparent cold-start window** — Win32 host and DirectComposition child surfaces now have an opaque dark startup background instead of exposing a transparent/empty client surface while the renderer initializes.
- **Deferred reveal path** — removed duplicate synchronous first-frame work and fixed the custom Desktop demo loop so a deferred window is revealed after the first complete GPU flush.

### Validation

- Desktop `WowUI.Gpu` (Direct3D 11) and NImpeller (Vulkan) smoke runs passed.
- Gallery WowUI.Gpu and NImpeller both rendered/presented 24/24 frames with identical scene metrics (10,000 table rows, 11 mounted virtual rows, 742 active nodes).
- `build/verify.ps1 -Gpu`: 0 warnings, 1,534/1,534 tests passed, GPU 45/45 presented.
- Direct Release Gallery measurements: opaque splash visible in a **93.5–99.7 ms** steady sample range (median about 97 ms across 10 post-build runs; cold OS scheduling can spike); complete GPU first frame remains backend-dependent (about 0.8 s for WowUI.Gpu and 1.2 s for NImpeller).

## [0.1.23] - 2026-12-29

Mobile touch-scroll gesture reliability and desktop `WowUI.Rendering.Gpu` DirectWrite glyph-atlas & hover stability maintenance release, covering GitHub Issues **#35** and **#36**.

### Fixed

- **Mobile mid-scroll swipe rebound & overscroll boundary guards (`FIX-34`, #35)** — `TouchInputRouter` no longer injects `TouchPhase.Ended` (`ACTION_UP`) contact-collapse coordinates into `TouchVelocityTracker` and resets the remaining contact's baseline/axis-lock/velocity history when returning from two-finger `Pinching` to a single contact; `TouchVelocityTracker` tracks zero-allocation per-axis directional runs across ring-buffer wraparound (120–480 Hz), filtering brief lift-off thumb-pad peel recoil (`<= 8 dp` within `<= 28 ms`) while clamping unconfirmed reversals (`< 16 dp`) and post-pause (`> 45 ms`) micro-shifts (`< 8 dp`) to `0` so mid-page upward swipes never launch opposite-direction flings; `WowUIMobileSession` clears stale overscroll immediately whenever `_overscrollNode` leaves the corresponding top/bottom boundary and resets `outermostBoundaryYNode` whenever an outer scrollable ancestor still has vertical scroll room.
- **Stable DirectWrite font-face identity, lossless mid-frame atlas growth & hover text stability (`FIX-35`, #36)** — `Win32DirectWriteTextEngine` replaces transient COM `(nuint)glyphRun->FontFace` pointer hashing with a stable content-addressed 64-bit face identity (`IDWriteFontFace::GetType` / `GetIndex` / `GetSimulations` + `IDWriteFontFile::GetLoader` canonical `IUnknown` + `GetReferenceKey` bytes), eliminating per-frame CJK glyph cache misses and periodic `2048×2048` `R8` atlas saturation flickers during continuous dynamic `VectorPath` repaints; `GpuShelfAtlas` and `GpuBatchCompiler` isolate vector masks onto dedicated `IsVectorShelf` rows (capped at 256 entries / 60% height) and support in-place mid-frame `R8`/`RGBA8` growth with automatic UV rescaling of already-emitted frame instances; `EmitText` and all four GPU text engines eliminate double Banker's Rounding in favor of exact physical float boxes, single monotonic `Floor(y + 0.5)` vertical snapping, and centered `Floor(x * 4 + 0.5)` (`±0.125 px` deadband) quarter-pixel horizontal positioning.

### Validation

- Full rebuild: 0 warnings, 0 errors.
- Full test suite: 1,591/1,591 passed (`WowUI.Tests` 1,524 + `WowUI.ArcDesign.Tests` 55 + `WowUI.PreviewHost.Tests` 12).
- Headless demo, GPU smoke (45/45 presented), Native AOT publish (0 IL warnings), and AOT smoke (45/45 presented) passed.
- NuGet packaging (`build/pack.ps1 -Configuration Release`): all 38 `.nupkg` + 35 `.snupkg` packages and out-of-repo consumer/template smoke checks passed.

## [0.1.22] - 2026-12-29

Desktop GPU typography consistency and mobile render scheduling maintenance release, covering GitHub Issues **#30–#34** and the cross-platform CI configuration fix.

### Fixed

- **Deferred mobile `RequestRender()` scheduling (`FIX-29`, #30)** — Android and iOS now retain `RenderRequested` raised from `OnFrameRendered`, then schedule one follow-up Choreographer/CADisplayLink frame instead of dropping the request while rendering. Desktop and Browser render loops continue to detect pending frames after each pass.
- **Dynamic vector atlas isolation (`FIX-30`, #31)** — `GpuShelfAtlas` reserves 25% of the R8 plane for static glyphs; dynamic vector masks exceeding the 75% vector region fall back to external textures instead of forcing atlas churn that can flicker adjacent text.
- **DirectWrite CJK glyph-cache invalidation (`FIX-31`, #32)** — font registration and lazy CJK/Emoji materialization now clear glyph bearings, atlas pixels, and cached layer instances through the raster-thread barrier; glyph keys include full DirectWrite face identity and typography generation.
- **Windows script-aware font fallback (`FIX-32`, #33)** — DirectWrite now applies `FontFallbackChain` and `FontScriptCoverage` to CJK, Emoji, Symbol/PUA, and Latin UTF-16 ranges using the shared `FontFallbackResolver` policy.
- **Supplementary-plane CJK detection (`FIX-33`, #34)** — shared script routing and backend line-breaking now decode Unicode code points, recognize U+20000–U+2FA1F, and preserve surrogate-pair boundaries.
- **Cross-platform CI configuration (`CI-01`)** — Linux and macOS full test suites now execute the Debug configuration, matching the Windows job and preserving Debug-only DevTools/HotReload contracts while retaining Release builds for AOT and demo validation.
- **ArcDesign allocation-test isolation (`CI-02`)** — `ArcScrollAreaTests` now runs in a non-parallel allocation-test collection so the zero-allocation bounds hook is not perturbed by concurrent test/JIT work.

### Validation

- Full rebuild: 0 warnings, 0 errors.
- Full test suite: 1,519/1,519 passed.
- Headless demo and GPU smoke: 45/45 presented.
- DirectWrite, glyph atlas, fallback-chain, supplementary CJK, and mobile render scheduling regression tests added or extended.

## [0.1.21] - 2026-12-28

Full-stack mobile hardware UX & performance suite (`MOB-10`: GPU `backdrop-filter: blur()`, inertial touch physics & `LongPress` teardrop text selection handles/floating menu, dual-zone `15%/85%` status-bar contrast scrim, 120 FPS IME keyboard lift & nested scroll handoff, interactive predictive back preview, `ImageDiskCache` 128 MiB persistent LRU, `<AdmVirtualList />`, and Android NativeAOT DWARF `.dbg.so` symbol archiving), plus critical NuGet packaging, WebAssembly interop export, and CSS typography rendering fixes (**Issues #27, #28, #29**), synchronized with **Visual Studio & VS Code extensions `v0.4.2`**.

### Added

- **Hardware Frosted-Glass `backdrop-filter: blur(<px>)` Across All 6 Platforms (`MOB-10a`)**:
  - End-to-end CSS `backdrop-filter` / `-webkit-backdrop-filter` (`blur(<px>)` & `none`) support across `WowUI.Compiler.Core`, `WowUI.Style` (`StyleDeclaration` / `ComputedStyle` / `RuleBuilder.BackdropFilterBlur`), `WowUI.LanguageServer`, `WowUI.HotReload`, `DevToolsCssEngine`, `DisplayListCommandKind.DrawBackdropBlurRRect`, `WowUI.Rendering.Gpu` (half-resolution separable 9-tap Gaussian FBO blur across Direct3D 11, Metal, OpenGL ES 3.0, and WebGL 2.0), `ImpellerRenderBackend`, and `SkiaWasmRenderBackend`.
- **Native Touch Physics, GPU Teardrop Selection Handles & `<input>` Keyboard Hints (`MOB-10b`)**:
  - Added 20-sample least-squares `TouchVelocityTracker`, `EventKind.LongPress` (`500 ms` hold timer, `8 dp` slop), `MobileTouchSelectionController` (GPU-rendered left/right teardrop handles, handle drag selection, and `Cut` / `Copy` / `Paste` / `Select All` floating pill bar), and `TextInputOptions` / `MobileKeyboardType` / `MobileImeAction` / `IsPasswordMasked` (`●` visual masking) bridged to Android `EditorInfo` and iOS `UITextInputTraits`.
- **Advanced Mobile Chrome, 120 FPS Keyboard Lift, Nested Scroll & Predictive Back (`MOB-10c`)**:
  - Dual-zone (`15%` left / `85%` right) horizontal header gradient luminance conflict detection with automatic protective top scrim (`AutoTopScrim`), landscape `Left`/`Right` safe-area sampling & `HorizontalImmersive`, Android API 30+ `WindowInsetsAnimation.Callback` frame-accurate IME lift + automatic `EnsureFocusedInputVisible`, innermost-to-outermost nested scroll handoff, Android API 34+ `IOnBackAnimationCallback` / iOS interactive edge-swipe parallax back preview, OS accessibility `FontScale` clamping, foldable `MobileDisplayPosture`, and automatic Android NativeAOT `*.dbg.so` symbol archiving via `buildTransitive/WowUI.Mobile.targets`.
- **Persistent 2-Tier `ImageDiskCache` & Virtualized `<AdmVirtualList />` (`MOB-10d`)**:
  - Zero-reflection SHA-256 atomic-rename persistent LRU disk cache (`128 MiB` default, automatic on mobile) with reference-counted single-flight `CancellationToken` viewport eviction in `AsyncImageLoader`, plus `AdmVirtualList<TItem>` combining pull-to-refresh, `O(visible)` fixed/variable-height slot recycling, and re-entrancy-guarded `OnLoadMoreAsync` infinite scrolling.

### Changed

- **Synchronized Visual Studio (`WowUI.VisualStudio.vsix`) & VS Code (`wowui-vscode`) Extensions to `v0.4.2` (`REL-21`)** — bundled `wowui-lsp` (`0.4.2`) and `wowui-preview-host` (`0.4.2`) include `backdrop-filter: blur()` IntelliSense & Live Preview rendering, `<AdmVirtualList />` metadata, and automatic CSS `font-weight` / `line-height` paragraph preview fidelity.

### Fixed

- **Multi-Target Mobile NuGet Packaging (`lib/net11.0-android*/` & `lib/net11.0-ios*/`) (`FIX-26`, #27)** — `build/pack.ps1`, `.github/workflows/release.yml`, and `.github/workflows/ci.yml` now build and verify multi-target `WowUI.Platform.Mobile` and `WowUI.Mobile` packages with Android & iOS workloads enabled (exporting `WowUiAndroidActivity`, `DefaultConfigurationChanges`, `AndroidSurfaceHost`, `WowUiAndroidSurfaceView`, and `WowUiIosViewController`), backed by an out-of-repo `net11.0-android` NuGet consumer smoke gate.
- **Unconditional WebAssembly `[JSExport]` / `[JSImport]` Interop Exports & Transitive `wowui-skwasm.js` Asset Flow (`FIX-27`, #28)** — replaced compile-time `#if BROWSER` guards in `WowUI.Platform.Browser` and `WowUI.Browser` with `[SupportedOSPlatform("browser")]` + `OperatingSystem.IsBrowser()` so standard `lib/net11.0/WowUI.Platform.Browser.dll` unconditionally exports `WasmBrowserJsHost` and all 13 `BrowserWasmJsNative` callbacks for `dotnet.js` `getAssemblyExports`, and added `buildTransitive/WowUI.Platform.Browser.targets` + out-of-repo `browser-wasm` `AppBundle` publish smoke verification.
- **Automatic CSS `ComputedStyle.FontWeight` & `LineHeight` Propagation to Layout & Paragraph Rendering (`FIX-28`, #29)** — `FlexLayoutEngine.MeasureNodeText` and `RenderFramePipeline` (`RecordNodeContent`, `HitTestCaretIndex`, `TryMeasureNodeText`, `TryMeasureNodeAlphabeticBaseline`) now automatically inherit and apply direct and parent-cascaded CSS `font-weight` (`100..900`) and `line-height` via a zero-allocation `CssFontMetricsStyleKey` snapshot cache whenever `SetNodeTextStyle` has not explicitly overridden them, while preserving natural font metrics on unstyled text.

## [0.1.20] - 2026-12-28

Cross-platform Android & iOS edge-to-edge system-bar adaptation (`MOB-09`: zero-config `Auto` header/gradient color sampling, WCAG 2.1 luminance status/navigation icon contrast switching, custom colors, and full-bleed `BottomImmersive` floating-dock penetration), mobile GPU vector chart rendering & 120 FPS scroll optimizations (`FIX-24`), cross-platform CSS half-leading text & single-line `<input>` vertical centering (`FIX-25`), unified in-repo/template source-generator & DevTools pruning (`PKG-02`), default Release Android NativeAOT showcase configuration (`MOB-05`), and synchronized **Visual Studio & VS Code extensions `v0.4.1`**.

### Added

- **Android & iOS Adaptive System Bars & `<AdmSystemBars />` (`MOB-09`)**:
  - Added `MobileSystemBarColorMode` (`Auto`, `Custom`, `Immersive`), `MobileSystemBarIconBrightness` (`Auto`, `Light`, `Dark`), `MobileSystemBarsStyle`, `ResolvedMobileSystemBars`, `MobileSystemBarLuminance` (WCAG 2.1 linearized sRGB relative luminance & alpha compositing), `IMobileSystemBarsController` (stackable page-scoped handles resilient to out-of-order transition unmounts), and `MobileSystemBarsAmbient` in `WowUI.Platform.Abstractions`, plus `RenderFramePipeline.UnderlayPaintHook`.
  - `WowUIMobileSession` now samples top/bottom full-width chrome background colors and CSS horizontal/edge gradients at zero steady-state allocation in `Auto` mode (reading target `ComputedStyle.Opacity` during `RouterOutlet` enter fades to prevent first-frame tint flash), extends them seamlessly into the OS status-bar/cutout and gesture-bar SafeAreas, automatically flips OS status/navigation icons between light and dark contrast, and zeroes root SafeArea edge padding in `Immersive` mode (while preserving soft-keyboard lift).
  - Updated `WowUiAndroidActivity` (disabling API 29+ forced translucent system-bar contrast scrims and independently driving status/navigation bar icon brightness) and `WowUiIosViewController` (live `PreferredStatusBarStyle` & `SetNeedsStatusBarAppearanceUpdate`), added the zero-footprint `<AdmSystemBars />` component and inner-edge-only `AdmNavBar`/`AdmTabBar` borders in `WowUI.AntDesign.Mobile`, and added the interactive `/immersive` showcase route in `WowUI.Demo.Mobile`.
- **Android Native System Typography Bridge & OpenType `CFF`/`CFF2` Outline Decoder (`FIX-24`)**:
  - Added `INativeSystemTypographyBridge` (`TryGetSystemFontVerticalMetrics`, `MeasureSystemTextAdvance`, `TryRasterizeSystemGlyph`), zero-reflection `AndroidSystemTypographyBridge` (`libjnigraphics.so` `AndroidBitmap_lockPixels` routing monochrome CJK & symbols to `R8` and Color Emoji to `RGBA8`), and pure-C# `CffOutlineDecoder` (`CFF ` v1 & `CFF2` v2 cubic curves, `FDArray`/`FDSelect`, `vstore`/`blend`) in `TrueTypeFontParser`.

### Changed

- **Unified In-Repo & Template Packaging Hygiene & Release Android NativeAOT (`PKG-02` / `MOB-05` / `DOC-01`)**:
  - Mirrored transitive `WowUI.Compiler` source-generator props across all in-repo samples and UI libraries in `Directory.Build.props`/`.targets`, unified cross-platform `DevTools`/`HotReload` `Release` trimming across desktop, mobile, and browser executable targets, removed `global.json`, and enabled default `Release` Android NativeAOT (`5.56 MB` signed single-`.so` APK) on `WowUI.Demo.Mobile`.
  - Synchronized **Visual Studio (`WowUI.VisualStudio.vsix`)** and **VS Code (`wowui-vscode`)** extensions, `wowui-lsp`, and `wowui-preview-host` to **`v0.4.1`**.

### Fixed

- **Mobile GPU Chart Rendering, 120 FPS Scroll Fast-Blit & Stale-Texture Guard (`FIX-24`)** — tight geometric path bounding-box clipping, zero-texture analytical SDF straight-line segments, multi-batch `ExternalImage` `RepaintBoundary` fast scroll translation, `GpuTextureCache` intra-frame eviction pinning, and invalid-texture batch skipping across OpenGL ES 3.0, Direct3D 11, Metal, and WebGL 2.0 (eliminating unrendered mobile charts and solid-green fallback blocks).
- **Cross-Platform GPU Text & Single-Line `<input>` Vertical Baseline Alignment (`FIX-25`)** — unified CSS Inline Layout L3 half-leading (`baseline = ascent + (lineHeight - (ascent + descent)) * 0.5f`) with optical cap-height anchoring for tall-ascent OEM fonts (e.g. Xiaomi `MiSansVF`), and centered single-line `<input>` text, placeholder, selection, and caret vertically.
- **Trailing Wide-Character Line-Wrapping & Cross-Thread OpenGL ES Surface Detach (`MOB-09`)** — fixed an out-of-range cluster index when a trailing CJK/full-width punctuation character triggered line wrapping in `BrowserCanvasTextEngine` and `ManagedFallbackTextEngine`, and ensured `UnixOpenGlesGpuDevice.DetachSurface()` releases the `EGLContext` on the Raster thread before UI-thread `EGLSurface` recreation.

## [0.1.19] - 2026-12-27

Browser-grade F12 DevTools v2 workbench (`DEV-02`–`DEV-04`), dual-IDE Live Preview & Designer v2 (`PRV-02`–`PRV-03`, Visual Studio & VS Code extensions `v0.4.0`) featuring stateful in-process Roslyn incremental hot compilation and interactive Props & Signal control panels, and standard Avalonia-style `<PackageReference>` package convergence (`SDK-04`).

### Added

- **In-Process Stateful Roslyn Incremental Hot Compiler & Interactive Props Control Panel — VS & VS Code `v0.4.0` (`PRV-03`)**:
  - Added `PreviewRoslynHotCompiler` in `WowUI.PreviewHost` integrating `Microsoft.CodeAnalysis.CSharp`, `WowUiSourceGenerator`, and `DesignTokenSourceGenerator` with three execution tiers: a **Single-Component Delta Hot-Compile** fast path (keeping a fixed assembly name to preserve Roslyn's `ReferenceManager` symbol cache and applying `BinderFlags.IgnoreAccessibility` + `[IgnoresAccessChecksTo]` to seamlessly consume project `internal` members and third-party source-generator outputs with zero Windows `bin/*.dll` locks), an incremental full-project fallback, and standalone zero-`.csproj` `.wowui` in-memory `LIVE` compilation. Unsaved `<template>`, `<script>`, `@param`, and `.wowui.cs` edits hot-compile directly in memory (`243.3 ms` median vs. `6,346.8 ms` `dotnet build`, `26.1x` faster) while migrating runtime-modified `Signal<T>` values without clobbering newly edited `<script>` initializers.
  - Added `PreviewPropsInspector`, `preview/setProp`, and `preview/resetProps` JSON-RPC endpoints plus focus-preserving interactive `Props (N · M*)` drawers in both **Visual Studio 2022/2026 (`WowUiPreviewControl` WPF with Fluent Dark/Light `TextBox`/`CheckBox`/`ComboBox` templates)** and **VS Code (`previewPanel.js` Webview)** supporting live `@param` & `Signal<T>` editing (`0.57 ms` median in-place `Signal<T>` update), filter search, per-property & full `↺ Reset`, and click-to-reveal `.wowui` source declaration lines across both `LIVE` and `STATIC AST` modes.
- **Intelligent Design-Time Hydration, Vector Box-Model Overlay & Designer Performance Acceleration (`PRV-02`)**:
  - Full ambient environment wiring (`ThemeAmbient`, `InputServicesAmbient`, `FileDialogAmbient`, `AnimationController` entrance fast-forward, `PortalOverlayManager` anchor layout, and shared worker-thread `ReactiveScheduler`), `PreviewDesignTimeSupport` automatic DI/delegate/R3 synthesis, automatic `Modal`/`Dialog`/`Drawer`/`Popover`/`Tooltip` open-state & sample collection hydration (`444/444` `.wowui` components mount cleanly in `LIVE` mode, `98.2%` visible render coverage), and zero-PNG DOM/WPF vector 4-layer inspect overlays (`preview/inspectHighlight`, `>1,100x` faster hover).
  - 16-slot LRU `LoadedPreviewBundle` pool with shared `StyleSheetCache` & O(1) `BundleMetadataIndex`, persistent `SkiaWasmRenderBackend` (`InvalidateLayerCache()`), and 64-bit pixel hash deduplication (`6.8x` faster 444-component scan, `10.7x–35.4x` faster component switching).
- **OpenDevTools-Grade F12 DevTools v2 Workbench (`DEV-02` / `DEV-03` / `DEV-04`)**:
  - Zero-destroy pooled `InAppDevToolsPanel`, live ephemeral property preview (`Esc` rollback, `Enter`/blur commit, `↑/↓` numeric scrubbing), structured `Properties` table, 14-input `Layout` box-model editor, and 2D HSV + `AliasToken` color picker (`DEV-02`).
  - Detachable standalone native GPU DevTools window (`Win↗` / `DockIn`), virtualized `Hybrid` / `Comp` / `Nodes` tree with clickable ancestor breadcrumbs, and compile-time source-generated zero-reflection `IDevToolsInspectableComponent` `@param` & `Signal<T>` inspection (0 bytes in Release / Native AOT via `WowDevToolsFeature.IsSupported`) (`DEV-03`).
  - Zero-allocation reverse-stacking `LayoutStacking.HitTestStack` overlap picker (mouse-wheel layer penetration `[k/n]`, `Alt` `IgnoreHitTest` inclusion, `Ctrl+Shift` instant pick), `PortalOverlayManager` popup freeze (`Ctrl+Alt+F`), `AnimationController` time-scale & `+16.7ms` single-frame step (`Ctrl+Alt+Space`), and `Changes (N)` ledger with `.wowui:line` IDE jump and one-click AI diagnostic Markdown export (`DEV-04`).

### Removed

- **Removed obsolete `WowUI.Sdk` MSBuild Project SDK (`SDK-04`)** — removed `src/WowUI.Sdk` (reducing packable NuGet packages from 39 to 38, with 35 `.snupkg` symbol packages). Following `PKG-01`, standard `<PackageReference>` projects receive `WowUI.Compiler` and `CommunityToolkit.Mvvm` source generators transitively from `WowUI.Core` / `WowUI`, strip 100% of `WowUI.Desktop.DevTools` / `WowUI.Mobile.DevTools` assemblies automatically in `Release` builds and publishes, and upgrade directly through the Visual Studio / Rider NuGet Package Manager GUI without MSBuild SDK lock-in.

## [0.1.18] - 2026-12-27

Fixes CSS comma-separated `font-family` stack resolution in `WowUI.Rendering.Gpu` (`Win32DirectWriteTextEngine`, `AppleCoreTextEngine`, and `ManagedFallbackTextEngine`) so embedded/custom in-memory fonts (such as `Cascadia Mono` in `VelaShell`) resolve cleanly ahead of system fallback fonts.

### Fixed

- **CSS comma-separated `font-family` stack resolution with custom/embedded fonts (`FIX-23`)** — `Win32DirectWriteTextEngine.ResolveDirectWriteFamilyNameLocked` now walks comma-separated CSS `font-family` stacks against the active merged custom + system `IDWriteFontCollection` (`IDWriteFontCollection::FindFamilyName`) with a bounded stack-resolution cache instead of passing the unsplit comma-separated string directly to `IDWriteFactory::CreateTextFormat`; `AppleCoreTextEngine` and `ManagedFallbackTextEngine` likewise resolve the first available family in comma-separated CSS stacks.

## [0.1.17] - 2026-12-27

Sub-100 MB fundamental GPU memory slimming, new cross-platform `1x` analytical SDF hardware GPU rendering engine (`WowUI.Rendering.Gpu`) as the unified default across all 6 platforms (`Desktop` / `Mobile` / `Browser`), pluggable rendering engine SPI (`builder.UseRenderBackend` / `builder.UseImpeller` / `builder.UseSkiaWasm`), Avalonia-style top-level `WowUI` umbrella package with universal transitive `.wowui` source-generator flow, and `WowUI.LiveMarkdown` streaming & Native AOT optimizations.

### Added

- **Cross-Platform `1x` Analytical SDF Hardware GPU Engine — `WowUI.Rendering.Gpu` (`MEM-04` / `MEM-06` / `MEM-07`, `D-13` / `D-14`)**:
  - Zero external native DLLs, `0 MB` `4x MSAA` offscreen attachments, and `0 MB` depth/stencil buffers across all 19 `DisplayListCommandKind` commands (`GpuBatchCompiler`, lazy `1024x1024` `R8` & `512x256` `RGBA8` `GpuShelfAtlas`, 256-level analytical trapezoid-coverage SVG fill/stroke `GpuAnalyticPathRasterizer`, `RepaintBoundary` batch caching, `SaveLayer` compositing, and LRU `GpuTextureCache`).
  - **Windows**: Hardware Direct3D 11 + 2-buffer DXGI Flip Swapchain (DirectComposition transparent HWND support, staging GPU surface capture, `IDXGIDevice3::Trim()`) + `-O3` precompiled SM 5.0 DXBC bytecode embedded in PE `.rdata` (`GpuShaders.Dxbc.cs`, zero `d3dcompiler_47.dll` load) + native DirectWrite COM vtable typography (`IDWriteFactory5` in-memory font loader & `COLR` emoji).
  - **macOS & iOS**: Native Metal (`AppleMetalGpuDevice`) + pure `[LibraryImport]` CoreText / CoreGraphics typography (`AppleCoreTextEngine` with `CTFontCreateForString` CJK/Apple Color Emoji cascade and zero-LOH `CFDataCreate` custom fonts).
  - **Linux & Android**: OpenGL ES 3.0 (`UnixOpenGlesGpuDevice`) + zero-LOH `MemoryMappedFile` TrueType parser (`TrueTypeFontParser` supporting `ttcf` `.ttc` collections and `COLR`/`CPAL` v0 multi-layer color glyphs).
  - **WebAssembly**: WebGL 2.0 `#version 300 es` SDF batch device (`BrowserWebGl2GpuDevice`) + `OffscreenCanvas`/`Canvas2D` native OS font glyph rasterizer (`BrowserCanvasTextEngine`, `0 KB` `.ttf` network download for CJK & Color Emoji).
- **Pluggable Rendering Engine SPI (`MEM-03` / `MEM-07` / `MEM-08`)** — added `IWowUIRenderBackendFactory`, `NativeRenderSurface`, and `builder.UseRenderBackend(...)` in `WowUI.Rendering.Abstractions` / `WowUI.Hosting`, plus `FontRegistration.FromStream`, `DecodedImage.CreateFromOwnedBuffer` / `Resize` / `TryDecodeDownscaled` / `EvictCpuPixelsAfterGpuUpload`.
- **Top-Level Platform-Neutral `WowUI` Umbrella Package (`PKG-01`)** — added `src/WowUI/WowUI.csproj` (`PackageId=WowUI`, zero empty `lib/` DLLs), aggregating `WowUI.Core`, `WowUI.Reactive`, `WowUI.Mvvm`, `WowUI.Style`, `WowUI.Layout`, `WowUI.Rendering.Abstractions`, `WowUI.Platform.Abstractions`, `WowUI.Controls`, `WowUI.Hosting`, and compile-time `WowUI.Compiler` + `CommunityToolkit.Mvvm` source generators so cross-platform UI libraries, ViewModel assemblies, and dynamic plugins (`ExcludeAssets="runtime"`) compile `.wowui` components with a single `<PackageReference Include="WowUI" />` (just like `Avalonia`).

### Changed

- **Unified Default `WowUI.Rendering.Gpu` & Opt-In `Impeller` / `SkiaWasm` Across All 6 Platforms (`MEM-05` / `MEM-07` / `MEM-08` / `MEM-09`)**:
  - `WowUI.Desktop`, `WowUI.Mobile`, and `WowUI.Browser` now default to `WowUI.Rendering.Gpu` (`0` `Avalonia.NImpeller` and `0` `SkiaSharp` dependencies), cutting Windows GPU desktop Private Working Set to `30–64 MB` (even at `2560x1400` 2K), shrinking Native AOT `Demo.Gallery` (`19.20 -> 13.05 MB`, `126 ms` TTFF) and `Demo.HotReload` (`11.74 -> 5.61 MB`, `108 ms` TTFF), and shrinking Android `arm64-v8a` NativeAOT signed APKs from `8.72 MB` to `5.70 MB`.
  - `WowUI.Rendering.Impeller` (`builder.UseImpeller(...)`) and `WowUI.Rendering.Web` (`builder.UseSkiaWasm(...)`) are now standalone opt-in packages whose `buildTransitive/*.targets` statically trim away the unused default GPU renderer (`WowUI.Rendering.DefaultGpu.IsSupported=false`) under Native AOT / ILLink.
- **Style & Design-System Memory Slimming (`MEM-01`)** — split `StyleDeclaration` into hot/cold fields (`1,696 B -> ~208 B`), replaced dense `PendingLengthValues[]` with a sparse map, added bounded MRU theme eviction to `StyleSheetCache`, and switched `UseArcDesign()`, `UseAntDesign()`, `UseAntDesignMobile()`, `UseAntDesignX()`, and `UseAntDesignWeb3()` to lazy on-demand component stylesheet registration (`EagerRegisterAllStyleSheets` remains available as an opt-in flag).
- **`WowUI.LiveMarkdown` Streaming & Native AOT Optimization (`CTRL-05`)** — accelerated streaming parse & incremental Arena sync by `52x–116x` (`-99%` allocations), cut standalone `win-x64` Native AOT size by `35.7%`, and added zero-boilerplate ambient discovery, cross-block text selection, interactive task-list toggling, and hardened inline `data:image/svg+xml` handling.
- **Universal Transitive Source-Generator Flow & Standard NuGet Templates (`PKG-01`)**:
  - `WowUI.Core` now flows `WowUI.Compiler` (`include="All"`, pure analyzer + `buildTransitive/WowUI.Compiler.props`) from the root of the dependency graph, and `Directory.Build.targets` preserves `Build`/`Analyzers` propagation across runtime/UI packages (`PrivateAssets="none"`), enabling **any** single `WowUI` / `WowUI.*` package (`WowUI`, `WowUI.Desktop`, `WowUI.Mobile`, `WowUI.Browser`, `WowUI.ArcDesign`, `WowUI.AntDesign`, etc.) to compile `.wowui`, `[DesignToken]`, and `[ObservableProperty]`/`[RelayCommand]` out of the box without `WowUI.Sdk` or separate `WowUI.Compiler` / `WowUI.Mvvm` references.
  - Upgraded the `wowui-desktop`, `wowui-antd`, `wowui-arc`, and `wowui-wasm` (now zero-`SkiaSharp` and zero-`WasmBuildNative`) `dotnet new` templates to clean standard `<PackageReference>` projects for one-click upgrades in Visual Studio / Rider NuGet Package Manager (`WowUI.Sdk` remains fully supported as an optional MSBuild SDK).

### Fixed

- **`Impeller` Texture Upload & Blur Filter Retention (`MEM-02`)** — replaced `Marshal.AllocHGlobal` intermediate texture copies in `ImpellerTextureCache` with pinned pointer uploads and replaced unbounded single-slot blur filter replacement with a 32-entry bounded `_blurImageFilterCache` that explicitly disposes evicted `ImpellerImageFilterHandle`s.
- **Zero Compiler, Analyzer, Roslyn, or DevTools DLL Leaks in Non-SDK & In-Repo Builds (`PKG-01`)**:
  - Marked `WowUI.Compiler`, `WowUI.Desktop.DevTools`, and `WowUI.Mobile.DevTools` with `<DevelopmentDependency>true</DevelopmentDependency>` and added `ExcludeAssets="runtime;native"` on `Microsoft.CodeAnalysis.*` in `WowUI.Compiler`.
  - `buildTransitive/WowUI.Desktop.DevTools.targets` and `buildTransitive/WowUI.Mobile.DevTools.targets` now skip `Bootstrap.cs` injection in `Release` builds (unless explicitly opted in via `WowUIEnableDevTools=true` / `WowUIEnableHotReload=true`) and automatically prune `WowUI.Desktop.DevTools.dll`, `WowUI.Mobile.DevTools.dll`, `WowUI.DevTools.dll`, `WowUI.DevTools.Protocol.dll`, `WowUI.HotReload.dll`, and `WowUI.Compiler.Core.dll` from `bin/Release/`, `publish/`, and `*.deps.json` even when installed as an unconditional `<PackageReference>` without `WowUI.Sdk`.
  - `Directory.Build.targets` now isolates `WowUI.Compiler.dll` from in-repo transitive `ProjectReference` compilation and runtime copy-local outputs.

## [0.1.16] - 2026-12-26

Fixes for `position: fixed` portals inside scrolled overflow containers, live anchor synchronization across scrolling, and anchor-facing tooltip alignment with `OverlayOpened` typography re-measurement.

### Added

- **`PortalOverlayManager.SyncActiveAnchors` (`FIX-22`)** — zero-idle-overhead live anchor synchronization wired into `WowUIDesktopInputRouter.OnMouseWheel` and `WowUIDesktopSession.RenderFrame` so open anchored popovers, dropdowns, and tooltips track ancestor scroll-container offsets and layout shifts on the same frame.

### Fixed

- **Positive `z-index` `position: fixed` nodes inside `overflow: auto/scroll/hidden` containers (`FIX-22`)** — `RenderFramePipeline.RecordChildrenInStackingOrder` and `FlushPromotedZNodes` no longer flush promoted `PositionType.Fixed` subtrees inside an enclosing scroll container's active clip and `-scrollX`/`-scrollY` transform, ensuring nested fixed portals render unclipped in true viewport coordinates.
- **`ArcTooltip` and `AntTooltip` anchor-facing alignment & `OverlayOpened` style re-measurement (`FIX-22`)** — `PortalOverlayManager` now aligns `OverlayKind.Tooltip` portal containers toward the resolved anchor edge along the column flex main/cross axes (`Top*`/`Bottom*`/`Left*`/`Right*`), and `ArcTooltip` re-evaluates live `_textNode` `ComputedStyle` typography overrides applied during `OverlayOpened` before the first rendered frame so multi-line tooltips hug their trigger button without floating gaps.

## [0.1.15] - 2026-12-26

Desktop input-to-photon responsiveness, Vulkan `MAILBOX_KHR` low-latency VSync presentation, top-down stacking-order hit-test pruning, and zero-allocation rich-text measurement caching.

### Added

- **Monitor refresh-rate query on Win32 (`PERF-02`)** — added `Win32NativeWindow.GetDisplayRefreshRateHz()` backed by `MonitorFromWindow` / `GetMonitorInfoW` / `EnumDisplaySettingsW` with automatic cache invalidation on `WM_MOVE`, `WM_SIZE`, `WM_DPICHANGED`, and `WM_DISPLAYCHANGE`.
- **`TextParagraphStyle.Default` and `TextParagraphStyle.ValueEquals` (`PERF-02`)** — added structural value equality on `TextParagraphStyle` so `RenderFramePipeline.SetNodeTextStyle`, `SetNodeClip`, and `SetNodeTransform` short-circuit unchanged values without marking repaint boundaries dirty.

### Changed

- **Input-responsive Windows VSync pacing & Vulkan `MAILBOX_KHR` (`PERF-02`)** — `WowUIDesktopSession.RunLoop` now paces default Windows VSync via `WaitUntilTimestampOrInput` synced to the monitor's refresh rate instead of blocking the UI message pump inside `DwmFlush()`, cutting inter-frame input wakeup latency from `5.44–8.55 ms` to `0.064–0.094 ms` while coalescing high-frequency events cleanly per frame. `Win32VulkanLoader` now negotiates `VK_PRESENT_MODE_MAILBOX_KHR` (3 buffers, tear-free latest-frame VBlank replacement) in VSync mode with automatic fallback to `VK_PRESENT_MODE_FIFO_KHR`.
- **Top-down reverse-stacking-order `LayoutStacking.HitTest` pruning (`PERF-02`)** — `HitTest` now prunes `NodeBoundaryFlags.IgnoreHitTest` and `LayoutDisplayMode.None` subtrees top-down, propagates scroll/translate offsets and rounded clip bounds incrementally without heap allocations, and short-circuits on the topmost painted hit (`103.06 µs` → `20.93 µs` on a 2,375-node window, `0 B/hit`).
- **Zero-allocation `_richTextMetricsCache` & pre-paint `RequestFrame` guard (`PERF-02`)** — `ImpellerRenderBackend.MeasureRichText` now caches shaped metrics via `RichParagraphLookupKey` `AlternateLookup` ahead of deferred font fallback scans (`2.893 ms / 50,304 B` → `0.058 ms / 0 B` across 48 multi-span rows), and `RenderFramePipeline` suppresses re-entrant `_frameRequested` re-arming during `StyleRecalcHook` / `BeforeLayoutHook` pre-paint callbacks to eliminate redundant follow-up empty frames.

## [0.1.14] - 2026-12-26

Layout & text-wrapping fixes across ArcDesign controls, dynamic `style:*` layout bindings with `WOW033` diagnostics in `WowUI.Compiler`, deferred main-window reveal in `WowUI.Desktop`, and W3C-aligned pointer-capture routing for `Click`/`DoubleClick`.

### Added

- **Dynamic inline layout bindings & `WOW033` diagnostic (`FIX-21`, Issue #24)** — `WowUiCodeEmitter` now emits static, reactive, and INPC bindings for `style:flexGrow` (`StyleDeclaration.FlexGrow`) and `style:left`/`top`/`right`/`bottom`/`flexShrink`/`minWidth`/`maxWidth`/`minHeight`/`maxHeight` (via `LayoutStyleTable.Edit` with an on-demand per-component `__InlineExtLayout` override map reapplied during `__RefreshExtendedLayout` so `ApplyTheme` and `class:` toggles preserve inline positions). `WowUiParser` now calls `WowUiCodeEmitter.ValidateInlineStyleBindings` and reports `WOW033` warnings for unsupported `style:*` keys instead of silently dropping them.
- **Deferred main-window show option (`FIX-21`, Issue #25)** — added `WowUIDesktopOptions.DeferShow` (with `ApplyConfiguration` and `Clone` support). `Run<TRoot>()` / `CreateSession<TRoot>()` now automatically warm-render and flush the first frame before calling `window.Show()` (eliminating transparent Borderless + DirectComposition cold-start flashes), and custom `Run(session => ...)` hosts can opt in via `DeferShow = true` to reveal automatically after the first rendered frame.

### Fixed

- **`ArcSlider` Compact endpoint clipping (`FIX-21`, Issue #20)** — added computed `ThumbOffsetLeft` (`-ThumbSize * 0.5f`), `HorizontalPadding` (`MathF.Max(Global.Space2, ThumbSize * 0.5f)`), and `ThumbTop` (`(22f - ThumbSize) * 0.5f`) properties on `ArcSliderToken` (preserving positional constructor compatibility) and switched `ArcSlider.wowui` to them so thumbs stay centered and unclipped at 0% and 100% in Compact density.
- **`ArcSegmentedControl`, `ArcButton`, `ArcDiffEditor`, and `ArcMetricCard` wrapping/clipping (`FIX-21`, Issues #21–#23)** — enforced `min-width: 0px; overflow: hidden;` on `.arc-segmented-item` / `.arc-diff-cell` / `.arc-diff-code`, `white-space: nowrap; overflow: hidden; text-overflow: ellipsis;` on `.arc-segmented-label` and `.arc-metric-label`, and `white-space: nowrap;` on `.arc-btn-label` and `.arc-diff-span`.
- **Pointer capture swallowing child double-clicks (`FIX-21`, Issue #26)** — aligned `RoutedEvent.IsCaptureRedirectedPointerEvent` with W3C Pointer Events Level 3 §10.2 by removing `EventKind.Click` and `EventKind.DoubleClick` so only `pointer*` events (`PointerMove`/`PointerDown`/`PointerUp`/`PointerCancel`) redirect to the capture owner.

## [0.1.13] - 2026-12-26

Tooltip dynamic text-measured sizing, `ArcAvatar` image binding without initials overlap, and `ArcPasswordField` toggle button tooltip, accessibility, and cursor support.

### Added

- **Toggle tooltip, accessibility label, and cursor states on `ArcPasswordField` (`FIX-20`, Issue #19)** — added optional `ToggleTooltip`, `ShowPasswordTooltip`, `HidePasswordTooltip`, and `ToggleAriaLabel` parameters (plus `ToggleNode` and `EffectiveToggleTooltip`). When a tooltip string is provided, the toggle button is wrapped in `ArcTooltip` (suppressed while `Disabled`); `SemanticsTree` now exposes a non-anonymous `SemanticsRole.Button` label (`ToggleAriaLabel` → `EffectiveToggleTooltip` → `"Show password"`/`"Hide password"`), and `.arc-password-toggle` sets `cursor: pointer` (`cursor: not-allowed` when disabled).
- **Optional `MaxWidth` override on `AntTooltip` (`FIX-19`, Issue #17)** — preserves Ant Design v5 `TooltipToken.MaxWidth` (`250f`) by default while allowing callers to override `MaxWidth` per instance, and triggers live re-measurement/repositioning on `MaxWidth`, `PopupWidth`, and `PopupHeight` updates.

### Fixed

- **Dynamic text-measured sizing for `ArcTooltip` and `AntTooltip` (`FIX-19`, Issue #17)** — replaced fixed character-count width estimates (`52px`/`64px` floors and narrow Latin assumptions) with real `ITextMeasurer` shaping (`RenderFramePipeline.TextMeasurer` → `InputServicesAmbient` → `EstimatedTextMeasurer`) using font size, weight, line height, and inherited font family plus `+2px` anti-wrap headroom (including inside the wrap cap). Added `white-space: pre-wrap` and `align-self: flex-start`, dynamic `Text`/`Title` re-measurement/repositioning and semantics updates, theme/token refresh sizing (preserving custom `MaxWidth` on `ArcTooltip`), empty-text close/reopen on `ArcTooltip`, and fixed `AntTooltip` mounted initially with `Open = true` (previously skipped in `OnBuilt` because `RootNode` was still `NodeId.None`).
- **`ArcAvatar.ImageUrl` image binding and fallback layering (`FIX-20`, Issue #18)** — replaced the no-op `arena.SetText(_imageNode, ...)` with `NodeImageBinding.BindSource(arena, imageNode, src, ImageFit.Cover, onLoaded: ..., onError: ...)` supporting registered `ImageKey` entries, async URI loading, and deferred pipeline attachment; unbinds on clear/node swap/unmount, clears stale image pixels when switching to a new uncached URL, and hides `Icon`/`ResolvedInitials` fallback content once `IsImageLoaded` becomes true.

## [0.1.12] - 2026-12-25

Rich-text layout measurement, LiveMarkdown style persistence, geometric list bullets, and native Markdown syntax highlighting for `ArcTextarea`.

### Added

- **Native syntax highlighting & custom inline decorator on `ArcTextarea` (`CTRL-04`)** — added `ArcTextHighlightSpan`, `ArcTextHighlightDecorator`, and `ArcTextSyntaxStyler` in `WowUI.ArcDesign`, plus optional `SyntaxLanguage` and `HighlightDecorator` parameters on `ArcTextarea`. Supports stateful multi-line Markdown (fenced code blocks, ATX headings without hijacking `#/path` prefixes, blockquotes, ordered/unordered lists, bold/italic/strikethrough, inline-code chips, and links), all 10 `ArcSyntaxLanguage` presets, automatic Dark/Light theme updates, and composable custom token overlays while preserving exact caret and selection metrics.
- **Node-aware rich-text layout hook (`INodeTextMeasurer`)** — `FlexLayoutEngine.NodeTextMeasurer` wired automatically by `RenderFramePipeline` so nodes with per-node `TextParagraphStyle` (`SetNodeTextStyle`) are measured through `IRichTextMeasurer.MeasureRichText` (and per-span wrapped headless `TextBaselineAligner.EstimateRichText`), eliminating vertical overlap on multi-line paragraphs containing inline code spans while keeping plain text on the zero-allocation fast path.

### Fixed

- **`WowUI.LiveMarkdown` style persistence across `StyleResolver.ResolveTree`** — migrated all built-in block, inline, table, math, and Mermaid nodes to `StyleResolver.SetInlineStyle` so global stylesheet updates and theme switches preserve code-block borders/headers, quote/alert accent bars, list layouts, and table rows; also synced `CodeBlock.ContentTextBlock` foreground/font size cleanly across renderer refreshes.
- **Unordered list bullet alignment** — `ListItemBlockNode` now renders unordered bullets as crisp font-scaled geometric circles centered vertically on line 1 (while keeping `ListItemBlockNode.Marker == "•"` for API compatibility).

## [0.1.11] - 2026-12-25

LiveMarkdown rendering and Mermaid parity release, alongside the language-server fixes accumulated after 0.1.10.

### Added

- **Native Mermaid diagrams in `WowUI.LiveMarkdown` (`CTRL-03`)** — flowchart `subgraph` groups, `style`, `classDef`, `class`, and `linkStyle` directives (including edge colors/widths), plus structured `classDiagram` and `erDiagram` rendering. Mermaid labels use the mounted pipeline text measurer, and an unfinished streaming fence remains a readable source fallback until closed.

### Fixed

- **LiveMarkdown visual parity** — dark code-block syntax highlighting is now preserved in light documents and across renderer synchronization, while search, selection, and streaming overlays continue to work.

- **Language server: inherited framework base-class parameters** — `.wowui` diagnostics and completions now recognize public writable properties inherited from framework component bases (`ArcComponentBase`, `AntComponentBase`, `AdmComponentBase`/`AdmWowComponentBase`, `XComponentBase`/`XDeclarativeComponentBase`, `ChartCanvasBase`, `Web3DeclarativeComponentBase`, `LucideIconBase`), such as `AriaLabel`, `AriaHelpText`, `AriaHidden`, and `Config`, instead of reporting false `WOW029` errors. Framework-internal and get-only properties remain rejected, and named-slot `WOW030` checks are unchanged.
- **Language server: base-type resolution** — namespace-qualified base types resolve only within that namespace, a base reached by both its simple and qualified name contributes its members once, and PE metadata keeps base-type namespaces.
- **Language server: referenced assembly discovery** — `WowUI.*` assemblies are kept ahead of third-party DLLs under the per-project cap, and satellite `*.resources.dll` files are skipped.

## [0.1.10] - 2026-12-25

SDK developer-experience release extending `WowUI.Sdk` automatic compile-time `WowUI.Compiler` injection to class libraries, dynamic plugins, and test projects.

### Changed

- **Automatic `WowUI.Compiler` Injection for Libraries & Plugins in `WowUI.Sdk` (`SDK-03`)**:
  - Decoupled compile-time `WowUI.Compiler` (`PrivateAssets="all"`) injection in `WowUI.Sdk/Sdk/WowUI.Sdk.Core.targets` from the `Exe`/`WinExe`-only host auto-reference guard: any project using `WowUI.Sdk` that is an app, explicitly references any `WowUI.*` package, or contains `*.wowui` files now automatically receives `WowUI.Compiler` (`PrivateAssets="all"`) without needing an explicit `<PackageReference Include="WowUI.Compiler" ... />` line, while non-UI libraries under a shared `Directory.Build.props` remain untouched and dynamic plugins (`EnableDynamicLoading=true` + `ExcludeAssets="runtime"`) continue shipping 0 `WowUI.*.dll` and 0 `WowUI.*` entries in `deps.json`.
  - Expanded `build/pack.ps1` `SDK smoke test` and `PackagingVerificationTests` to cover zero-boilerplate CPM UI libraries, CPM dynamic plugins, standalone non-CPM dynamic plugins, and non-UI library compiler isolation, and synchronized all 37 NuGet packages, 5 templates, bilingual READMEs, mobile manifests, `WowUI.Demo.Browser` banner, and `.github/workflows/release.yml` to `0.1.10` (`REL-10`).

## [0.1.9] - 2026-12-25

SDK refinement release scoping `WowUI.Sdk` strictly to core framework & development tooling (`WowUI.Desktop`/`Mobile`/`Browser`, `WowUI.Compiler`, and Debug-only `WowUI.Desktop.DevTools`/`WowUI.Mobile.DevTools`), leaving UI component libraries, icon packs, and optional ecosystem packages cleanly as standalone consumer-managed NuGet references.

### Changed

- **Scoped `WowUI.Sdk` to Core Framework & Dev Tooling Only (`SDK-02`)**:
  - Removed `<WowUIDesignSystem>`, `<WowUIFeatures>`, and individual `<WowUIEnable*>` feature flags from `WowUI.Sdk/Sdk/WowUI.Sdk.Core.targets`; narrowed automatic CPM `<PackageVersion>` injection strictly to the 22 core framework, platform host, and development-tooling packages (`WowUI.Core`, `WowUI.Reactive`, `WowUI.Style`, `WowUI.Layout`, `WowUI.Controls`, `WowUI.Hosting`, `WowUI.Rendering.Abstractions`, `WowUI.Rendering.Impeller`, `WowUI.Platform.*`, `WowUI.Desktop`, `WowUI.Mobile`, `WowUI.Browser`, `WowUI.Compiler*`, `WowUI.DevTools*`, `WowUI.HotReload`, `WowUI.Desktop.DevTools`, `WowUI.Mobile.DevTools`).
  - Standalone UI component libraries (`WowUI.ArcDesign`, `WowUI.AntDesign*`, `WowUI.LiveMarkdown`), icon libraries (`WowUI.Lucide.Icons`), and optional libraries (`WowUI.Mvvm`, `WowUI.Router`, `WowUI.Reactive.R3/Rx`, `WowUI.Rendering.Web`) are now always referenced and versioned explicitly by consumers via standard `<PackageReference>` / `<PackageVersion>`.
  - Updated `wowui-antd` and `wowui-arc` templates, `build/pack.ps1` SDK smoke tests, `PackagingVerificationTests`, and bilingual READMEs accordingly, and synchronized all 37 NuGet packages, 5 templates, mobile manifests, `WowUI.Demo.Browser` banner, and `.github/workflows/release.yml` to `0.1.9` (`REL-09`).

## [0.1.8] - 2026-12-24

Desktop multi-window reliability release resolving GitHub Issue #15: guarantees newly opened windows receive activation/focus by default, hands off focus cleanly before destroying closed tool/modal windows so the thread never loses its active window, and adds cross-platform native window activation tracking and MRU focus handoff APIs.

### Added

- **Cross-Platform Native Window Activation Tracking & Focus Handoff API (`FIX-16`, #15)**:
  - Added `ActivateOnShow = true` on `WindowCreateOptions` and `WowUIWindowOpenOptions`, plus backwards-compatible members `IsActive`, `IsVisible`, `SupportsActivation`, `ActivatedChanged`, and `TryActivate()` on `INativeDesktopWindow` and `WowUIDesktopSession`.
  - Implemented native activation tracking and foreground-safe activation across all desktop backends: Windows (`Win32NativeWindow` initial-hidden creation ensuring `_windows` registration precedes the first `WM_ACTIVATE`, `Win32ActivationDecoder`, `Show()` activation & keyboard focus, and foreground-guarded `TryActivate()`), macOS (`MacOsNativeWindow` `DeferShow`/`ActivateOnShow`, `isKeyWindow`/`isVisible`, and `NSApp.isActive`-guarded `makeKeyAndOrderFront:`), Linux X11 (`LinuxX11Window` `FocusIn`/`FocusOut`/`MapNotify`/`UnmapNotify` and foreground-guarded `_NET_ACTIVE_WINDOW` + `XRaiseWindow`), Linux Wayland (`LinuxWaylandWindow` decoding `XDG_TOPLEVEL_STATE_ACTIVATED (4)` while reporting `SupportsActivation = false`), and `HeadlessDesktopWindow` (full visibility, activation, and `IsHostProcessInForeground` simulation).
  - Extended `IWowUIWindowManager` with `ActiveWindow`, `ActivationHistory`, `CloseActivationPolicy` (`OwnerForModalElseMostRecentlyActive` default, `MostRecentlyActive`, `None`), `ActiveWindowChanged`, `CanActivate`, and `TryActivate`.

### Fixed

- **Multi-Window Focus Loss on Close & Immediate Keyboard Focus on Newly Opened Windows (`FIX-16`, #15)**:
  - Handed off activation to the target window *before* `DestroyWindow` when closing the active window (re-enabling a modal owner before activating it), skipping closed/hidden/minimized/modal-blocked windows without stealing focus from external applications and ignoring cancelled/background/cascade closes.
  - Released pointer capture on previously active windows when opening a new window and added root-level keyboard fallback dispatch in `WowUIDesktopInputRouter` when `FocusedNode` is empty so newly opened windows respond immediately to window-level shortcuts.
  - Replaced internal multi-window tracking collections with zero-generic `DesktopSessionList` and removed strong constructor factory rooting in `WowUIDesktopApplication`, trimming single-window Native AOT output further (`demo-hotreload` reduced to `11.74 MB`).

### Changed

- Synchronized all 37 NuGet packages, all 5 `dotnet new` templates, bilingual READMEs, mobile app manifests, `WowUI.Demo.Browser` version banner, and `.github/workflows/release.yml` default tag to `0.1.8` (`REL-08`).

## [0.1.7] - 2026-12-24

Developer-experience and ArcDesign menu release introducing the dual-mode `WowUI.Sdk` MSBuild Project SDK, physically decoupling development-only DevTools/HotReload assemblies from runtime hosts (`WowUI.Desktop` / `WowUI.Mobile`), and resolving GitHub Issues #13 and #14 (`ArcContextMenu` cascading submenus, leading color swatches, checkmarks, and automatic icon-column alignment).

### Added

- **Dual-Mode MSBuild Project SDK `WowUI.Sdk` (`SDK-01`)**:
  - Added the `WowUI.Sdk` NuGet MSBuild SDK (`<PackageType>MSBuildSdk</PackageType>`) supporting **additive mode** (`<Project Sdk="Microsoft.NET.Sdk">` + `<Sdk Name="WowUI.Sdk" Version="0.1.7" />`), **root mode** (`<Project Sdk="WowUI.Sdk/0.1.7">`), and **repo-wide `global.json` + `Directory.Build.props`**.
  - Native Central Package Management (CPM) support: automatically supplies lockstep `<PackageVersion>` entries for all 35 `WowUI.*` packages when `ManagePackageVersionsCentrally=true` while honoring explicit user overrides in `Directory.Packages.props` with zero `NU1008`/`NU1009` conflicts.
  - Declarative opt-in composition via `WowUIPlatform` (`Desktop` / `Mobile` / `Browser` / `Library` / `None`), `WowUIDesignSystem` (`ArcDesign`, `AntDesign`, `AntDesign.Charts`, `AntDesign.Mobile`, `AntDesign.X`, `AntDesign.Web3`), and `WowUIFeatures` (`Mvvm`, `Router`, `R3`, `Rx`, `Icons`, `LiveMarkdown`, `WebRendering`), while keeping non-UI libraries and test projects free of unwanted references.
  - Strict compile-time & Debug-only isolation: injects `WowUI.Compiler` with `PrivateAssets="all"` and includes `WowUI.Desktop.DevTools` / `WowUI.Mobile.DevTools` only in non-Release builds (or when explicitly opted in via `WowUIEnableDevTools` / `WowUIEnableHotReload`).
- **Physical Decoupling of Development-Only Host Packages (`SDK-01`)**:
  - Added `WowUI.Desktop.DevTools` and `WowUI.Mobile.DevTools` with zero-reflection `buildTransitive` `[ModuleInitializer]` bootstrap hooks; removed `WowUI.DevTools`, `WowUI.DevTools.Protocol`, `WowUI.HotReload`, and `WowUI.Compiler.Core` from the runtime dependency graphs of `WowUI.Desktop` and `WowUI.Mobile`.
  - Retained zero-dependency `builder.UseDeveloperTools(...)` entry points on `WowUI.Desktop` and `WowUI.Mobile` so applications compile cleanly in Debug and Release without `#if DEBUG` while shipping **0 dev-only DLLs** in Release JIT, ReadyToRun, TrimmedJit, and Native AOT outputs.
- **`ArcContextMenu` Cascading Submenus, Leading Color Swatches & Checkmarks (`FIX-14`, #13)**:
  - Extended `ArcMenuItem` with optional `Children`, `LeadingColor`, `LeadingContent` (`WowSlot`), `Checked`, `HasChildren`, and `ArcMenuItem.Submenu(...)`; updated `ArcMenuNavigationHelper.PopulateMenuRows` to render leading slots/10×10 color swatches/icons/checkmarks (falling back to trailing checkmarks when leading slot is occupied and syncing `SemanticsTree.IsChecked`) plus submenu `ChevronRight` indicators.
  - Upgraded `ArcContextMenu` with multi-level `MenuLevelState` stack inside a single `OverlayEntry` (hover opening with gap tolerance, `.arc-context-menu-item-open` parent state, full cross-level keyboard navigation, `RightTop↔LeftTop` viewport edge flipping, low-viewport height clamping/scrolling, and single-click/`Esc` atomic teardown with zero node/vector leaks).

### Fixed

- **Mixed Icon / Plain Menu Item Label Alignment Across `ArcContextMenu`, `ArcDropdownMenu`, and `ArcUserMenu` (`FIX-15`, #14)**:
  - Added automatic per-level leading-column detection (`ArcMenuNavigationHelper.HasAnyLeadingVisual`) and optional `ReserveIconColumn` (`null` auto / `true` force / `false` disable) across `ArcContextMenu`, `ArcDropdownMenu`, and `ArcUserMenu`, inserting a hidden-semantics, hit-test-transparent `15×15` spacer slot on plain rows when mixed with icon/swatch/checkmark rows while keeping plain-only menus compact.

### Changed

- Upgraded the three desktop `dotnet new` templates (`wowui-desktop`, `wowui-antd`, `wowui-arc`) to use `WowUI.Sdk`; expanded `build/pack.ps1` with a 6th `SDK smoke test` step covering root, additive, and 4-project CPM solutions; synchronized all 37 NuGet packages, all 5 templates, bilingual READMEs, mobile manifests, `WowUI.Demo.Browser` version banner, and `.github/workflows/release.yml` to `0.1.7` (`REL-07`).

## [0.1.6] - 2026-12-24

Maintenance and desktop interaction release resolving GitHub Issues #10, #11, and #12: non-breaking cross-platform desktop clipboard image read/write with paste fallback, overflow-aware `ArcScrollArea` scrollbar auto-hiding with pointer-captured thumb dragging, and `ArcContextMenu` pointer-anchor preservation with accurate menu height clamping and scrolling.

### Added

- **Cross-Platform Desktop Clipboard Image Read/Write & Paste Integration (`FIX-12`, #10)**:
  - Added `ClipboardImageFormat`, `ClipboardImageStatus` (`Success`, `Unsupported`, `NoImage`, `Cancelled`, `Failed`), immutable defensively copied `ClipboardImage` (with lightweight PNG/BMP/GIF dimension probing and canonical MIME helpers), `ClipboardImageReadResult`, and `ClipboardImageWriteResult` in `WowUI.Platform.Abstractions`, along with non-breaking default interface members on `IClipboard` (`IsImageSupported`, `HasImageAsync`, `GetImageAsync`, `SetImageAsync`) so existing implementations (`BrowserClipboard`, `AndroidClipboard`, `IosClipboard`, and custom mocks) compile unchanged and gracefully report `Unsupported`.
  - Upgraded `InMemoryClipboard` with lock-free atomic text/image mutual exclusion, full async image read/write support, and deterministic fault/unsupported injection for headless testing.
  - Added lean zero-new-dependency codecs (`ClipboardPngCodec` via BCL `ZLibStream` + IEEE CRC32 and direct `PngImageDecoder`, plus `Win32DibCodec` for 16/24/32bpp `CF_DIB`, `CF_DIBV5`, and BMP) and native desktop implementations: Windows `Win32Clipboard` (`[LibraryImport]` priority read `"PNG"` → `"image/png"` → `CF_DIBV5` → `CF_DIB` and multi-format write `"PNG"` + `CF_DIBV5` + 24bpp `CF_DIB` for `mspaint`/browser compatibility), macOS `MacOsClipboard` (`NSPasteboard` `public.png` read/write and `public.tiff` → PNG via `NSBitmapImageRep`), and Linux `LinuxClipboard` (Wayland `wl-clipboard` & X11 `xclip` raw binary `image/png` with `image/bmp` read fallback and clean `Unsupported` degradation on `xsel`).
  - Added pay-for-play `OnPasteImage`, `ClipboardPasteOutcome`, `PasteAsync`, and macOS `Cmd` shortcut support to `TextEditModel` and exposed `OnPasteImage` (with `evt.IsDefaultPrevented` guards) on `AntInput`, `AntTextArea`, `ArcInput`, and `ArcTextarea`: reads clipboard only on explicit user paste, prevents duplicate text paste when an image is consumed, and falls back smoothly to plain text without affecting normal text or CJK IME input.
- **Zero-Allocation On-Demand Layout Scroll Bounds Notifications (`FIX-13`, #11)**:
  - Added `ScrollBoundsChangedCallback`, `LayoutStyleTable.AddScrollBoundsListener` / `RemoveScrollBoundsListener` (with pay-for-play `ScrollBoundsHooks` trimmed to 0 bytes in Native AOT apps with no listeners and up to 2 bounded incremental stabilization passes in `FlexLayoutEngine.ComputeLayout`), and `ScrollViewController.BoundsChanged`.

### Fixed

- **`ArcScrollArea` Overflow Visibility, Dynamic Layout Sync & Interactive Thumb Dragging (`FIX-13`, #11)**:
  - Added `ArcScrollbarVisibility` (`Auto` default, `Always`, `Never`, preserving `ShowScrollbar = false` precedence): under default `Auto`, non-overflowing axes hide both track and thumb (`Display = None` + `IgnoreHitTest`) and automatically synchronize after filtering, expanding/collapsing, container resizing, orientation changes, and theme switches without requiring wheel events.
  - Enabled hit-testing and pointer-captured vertical/horizontal thumb dragging (`SetPointerCapture`) using `ScrollViewController.ComputeScrollbarMetrics` (with bottom-right corner gutter avoidance for `Orientation.Both`), exact `[0, MaxScroll]` bottom/right clamping, `.is-dragging` / `ElementStateFlags.Dragging` / `data-dragging` states, track click-to-jump with continued dragging, and leak-free cancellation on `PointerUp`, `PointerCancel`, `LostPointerCapture`, overflow loss, or unmount.
- **`ArcContextMenu` Pointer Anchor Preservation & Long-Menu / Low-Viewport Overflow Scrolling (`FIX-11`, #12)**:
  - Fixed `ArcContextMenu.OpenAt` clearing `_pointerAnchorX`/`_pointerAnchorY` before recording the new pointer coordinates (and controlled `SetOpen(true)` clearing the anchor before invoking `OnOpenChange`), while preserving fallback to `(AnchorX, AnchorY)` after closing.
  - Fixed `ArcMenuNavigationHelper.EstimateMenuHeight` to include panel `gap`, actual row height, separator heights, and padding/border; added `ScrollRowIntoView` keyboard scroll tracking, enabled `overflow-y: auto` with `flex-shrink: 0` items on `.arc-context-menu-panel`, and clamped menu height inside short viewports while preserving `_panelMaxHeight` across theme switches.

### Changed

- Synchronized all 34 NuGet packages, all 5 `dotnet new` templates, bilingual READMEs, mobile app manifests, `WowUI.Demo.Browser` version banner, and `.github/workflows/release.yml` default tag to `0.1.6` (`REL-06`).

## [0.1.5] - 2026-12-24

Maintenance and desktop reliability release resolving GitHub Issues #7, #8, and #9 with full Windows, macOS, and Linux parity: direct occlusion-immune GPU swapchain framebuffer readback, cross-platform runtime native window opacity, and atomic single-frame theme synchronization across single and multi-window sessions.

### Added

- **Direct GPU Render-Surface Frame Capture (`FIX-08`, `FIX-09`, #7)**:
  - Added cross-platform, zero-GDI `CapturedFrame`, `FrameCaptureResult`, `CapturedPixelFormat`, and `TrySaveBmp24` in `WowUI.Rendering.Abstractions`, plus backwards-compatible surface-capture members on `IRenderBackend` (`SupportsSurfaceCapture`, `RequestNextFrameCapture`, `TryConsumeCapturedFrame`, `TryCapturePresentedFrame`) and `WowUIDesktopSession` (`TryCaptureRenderedFrame`, `TryCaptureRenderedFrameBmp`, wired into `--screenshot`).
  - Added direct Vulkan swapchain GPU readback (`VK_IMAGE_USAGE_TRANSFER_SRC_BIT` + `vkCmdCopyImageToBuffer` inside `vkQueuePresentKHR` with a 1-load zero-allocation idle fast path and never hooking `[SuppressGCTransition]` teardown calls) in both `Win32VulkanLoader` (Windows) and `UnixVulkanLoader` / `LinuxVulkanSurfaceProvider` (Linux Wayland & X11 via `IVulkanSwapchainCaptureHost`), decoding `BGRA8`, `RGBA8`, `A2B10G10R10`, and `A2R10G10B10` directly from the target window's Impeller GPU surface regardless of overlapping windows, off-screen clipping, or window opacity.
  - Enhanced `MacOsMetalDrawableSource` and `ImpellerRenderBackend` on macOS Metal to automatically relax and restore `CAMetalLayer.framebufferOnly` for one-shot captures (supporting pinned continuous readback via `SetFramebufferReadbackEnabled`), guard `isFramebufferOnly` textures with `LastCaptureFailureReason`, and support synchronous `TryCapturePresentedFrame()`.
- **Runtime Native Window Opacity Across Desktop Backends (`FIX-08`, `FIX-09`, #8)**:
  - Added backwards-compatible `SupportsWindowOpacity`, `WindowOpacity`, `WindowOpacityChanged`, and `TrySetWindowOpacity(float)` on `IWindowChromeController` (inherited by `INativeDesktopWindow`), initial `Opacity` on `WindowCreateOptions` / `WowUIDesktopOptions` (`WowUI:Opacity`) / `WowUIWindowOpenOptions`, and shared `WindowOpacityMath`.
  - Implemented native opacity on Windows (`Win32NativeWindow` via `WS_EX_LAYERED` + `SetLayeredWindowAttributes(LWA_ALPHA)`, clearing `WS_EX_LAYERED` at `1.0` and preserving opacity across resize/maximize), macOS (`MacOsNativeWindow` via `NSWindow setAlphaValue:`), Linux X11 (`LinuxX11Window` via `_NET_WM_WINDOW_OPACITY` with dynamic `_NET_WM_CM_S<screen>` compositor probing), and Linux Wayland (`LinuxWaylandWindow` via staging `wp_alpha_modifier_v1` / `wp_alpha_modifier_surface_v1` when advertised by the compositor, returning unsupported otherwise); `HeadlessDesktopWindow` defaults to unsupported (`false`) and is toggleable for tests.

### Fixed

- **Occlusion-Safe `Win32NativeWindow.CaptureClientAreaBmp` Fallback (`FIX-08`, #7)**: `Win32NativeWindow.CaptureClientAreaBmp` / `TryCaptureClientArea` / `TryCaptureClientAreaBmp` now capture directly from the attached Impeller GPU render surface first; when no GPU surface capture is available, `Win32ScreenCaptureValidator` strictly enforces visibility, non-minimized, non-DWM-cloaked, `1.0` opacity, exact multi-monitor containment, and zero higher Z-order intersecting windows, returning `false` with a clear `LastCaptureFailureReason` and writing no file rather than capturing foreign pixels.
- **First-Frame Mixed Theme Colors & Secondary-Window 1-Frame Lag (`FIX-10`, #9)**: Added `ReactiveScheduler.HasPendingWork`, atomic `WowUIContext` theme invalidation flags, and `RenderFramePipeline.AfterReactiveFlushHook` executed inside `TickFrameCore` immediately after `_reactive.FlushFrame()` and before style/layout/paint; unified Desktop, Mobile, and Browser sessions to apply theme once per window before the first `DisplayList` is recorded, and flushed pending primary-scheduler provider updates in `WowUIDesktopWindowManager.TickSecondaryWindows` (and minimized primary `RunLoop`) so primary and secondary windows switch themes atomically on the very first frame in both directions while preserving per-window scheduler isolation.

### Changed

- Synchronized all 34 NuGet packages, all 5 `dotnet new` templates, bilingual READMEs, mobile app manifests, `WowUI.Demo.Browser` version banner, and `.github/workflows/release.yml` default tag to `0.1.5` (`REL-05`).

## [0.1.4] - 2026-12-24

Maintenance and polish release completing full-stack CSS runtime variable coverage, W3C transform composition, native GPU/Skia typography rendering (`letter-spacing`, `text-shadow`, `word-break`, `overflow-wrap`), Flexbox/Grid baseline alignment, unified dynamic CSS length units, Native AOT binary size reductions, `.NET 11 iOS` / Xcode 26–27 compatibility fixes, and battery-friendly on-demand mobile input caret blinking.

### Added

- **Full 135-Property CSS `var()` & Zero-Reflection Extended Layout Application (`CSS-07`)**: Expanded `CssVariableResolver.ApplyExpandedDeclaration` across all 92 visual/box/typography/animation properties and added zero-reflection `ExtendedLayoutCssApplier` covering all 54 extended layout properties across Compiler, Runtime, and `PreviewHost`; unused `var()` string parsers are statically trimmed in Native AOT when a project does not reference custom properties.
- **Native GPU/Skia Typography Rendering & True Baseline Alignment (`CSS-07`)**: Wired `letter-spacing`, `text-shadow` (including Gaussian blur layers), `word-break` (`break-all` / `keep-all`), and `overflow-wrap` (`break-word` / `anywhere`) end-to-end through `RenderFramePipeline`, `FlexLayoutEngine`, `EstimatedTextMeasurer`, `ImpellerRenderBackend`, `SkiaWasmRenderBackend`, `HotReloadStyleEvaluator`, and `DevToolsCssEngine`; implemented true `align-items: baseline` and `align-self: baseline` alignment in `FlexLayoutEngine` and `GridLayoutEngine`.
- **Unified Dynamic `LayoutLength` Units & Responsive `@media` Layout Re-evaluation (`CSS-07`)**: Unified `LayoutLength` with full CSS relative/viewport/math units via an 8-byte pooled handle (`ArenaLayoutCache` invalidated on viewport/root font-size changes), removed hardcoded `16f`/`14f` unit assumptions in `WowUiCodeEmitter`, and added `StyleResolver.RegisterResponsiveLayoutCallback` for automatic responsive layout re-evaluation.
- **Battery-Friendly On-Demand Mobile Input Caret Blinking (`MOB-08`)**: Added zero-allocation `RenderFramePipeline.GetNextCaretBlinkDelayMs()` and `WowUIMobileSession.NextCaretBlinkDelayMs` / `RenderCaretBlinkFrame()`, wired to a reusable main-thread `Handler` + `Java.Lang.Runnable` in `WowUiAndroidActivity` and reusable single-shot `Timer` + `NSRunLoop.Main` in `WowUiIosViewController` (530 ms cadence, 1 frame per blink with zero continuous 120 Hz VSync burn, and immediate cancellation on blur/pause/destroy).

### Fixed

- **W3C `transform` Composition Order (`CSS-07`)**: Updated `CssTransformParser` and `CssPropertyCatalog.TryParseTransform` to compose multi-function transforms in W3C declaration order with QR decomposition and preserved `TransformMatrix` for exact rendering and inverse-matrix hit-testing (`translateX(100px) rotate(90deg)` vs `rotate(90deg) translateX(100px)`).
- **`.NET 11 iOS` / Xcode 26–27 Build & Binding Warnings (`CSS-07`)**: Replaced non-virtual `AccessibilityActivate()` override in `WowUiIosMetalView.WowUiVoiceOverElement` with Static Registrar-safe `[Export("accessibilityActivate")]`, switched `AppDelegate` to `Window.Bounds` (replacing iOS 26 deprecated `UIWindowScene.CoordinateSpace`), resolved `IosMobileDeviceService` / `IosMobileHapticsService` binding warnings, and updated VS Code E2E `cursor` test assertions.
- **Native AOT Binary Size Budget Regressions (`CSS-07`)**: Removed `Regex` from `LessBuiltInFunctions`, enabled `<OptimizationPreference>Size</OptimizationPreference>` on `WowUI.LanguageServer` (`wowui-lsp.exe` reduced from `6.39 MB` to `4.82 MB`), removed `Enum.TryParse` reflection from `CssVariableResolver`, and added concise `ToString()` overrides on `SeedToken` / `MapToken` / `AliasToken` (`demo-hotreload` reduced to `11.71 MB`).

### Changed

- Synchronized all 34 NuGet packages, all 5 `dotnet new` templates, bilingual READMEs, mobile app manifests, `WowUI.Demo.Browser` version banner, and `.github/workflows/release.yml` default tag to `0.1.4`; split Linux/macOS/VS Code Extension CI jobs cleanly (`REL-04`).

## [0.1.3] - 2026-12-22

Mobile & CSS/LESS milestone release lifting 90%+ Android/iOS host boilerplate into framework base classes (`WowUiAndroidActivity` & `WowUiIosApplicationDelegate`/`SceneDelegate`/`ViewController`), adding real-device hardware Vulkan 1.3 Android rendering, adaptive Edge-to-Edge `WindowInsets`, native soft-keyboard IME, exponential-decay fling momentum + auto-fading overlay scrollbars, live touch `AdmPullToRefresh`, framework DI for permissions/clipboard/device capabilities, decoupled `WowUI.Router` mobile back integration, R3 reactive integration, and a comprehensive CSS & LESS full-stack upgrade (`CSS-01`~`CSS-06`).

### Added

- **Symmetric Android & iOS Framework Base Hosts (`MOB-06`)**: Added `WowUiAndroidActivity` (`WowUI.Mobile.Android`) and `WowUiIosApplicationDelegate` / `WowUiIosSceneDelegate` / `WowUiIosViewController` (`WowUI.Mobile.Ios`), eliminating ~90% of platform boilerplate from user apps and `dotnet new wowui-mobile` templates (`MainActivity.cs` 506→22 lines, `AppDelegate.cs` 219→30 lines).
- **Native Soft-Keyboard IME & Input UX (`MOB-05`, `MOB-06`)**: Added `WowUiAndroidSurfaceView` (`OnCreateInputConnection` + `InputMethodManager` + `CursorAnchorInfo`) and `WowUiIosMetalView` (`CAMetalLayer` + `IUIKeyInput` + `UIScreenEdgePanGestureRecognizer`), live CJK Pinyin composing preview and vertical text/caret centering in `AdmInput`, automatic `AdmConfigContext` SafeArea/keyboard sync in `UseAntDesignMobile()`, and built-in `AdmTabBar.HideOnKeyboard = true`.
- **Fling Momentum, Auto-Fading Scrollbars & Live Touch Pull-to-Refresh (`MOB-07a`)**: Added zero-allocation exponential-decay fling momentum in `WowUIMobileSession` pumped on-demand via `AChoreographer` / `CADisplayLink` VSync (zero idle frames), opt-in auto-fading 3dp overlay scrollbars in `RenderFramePipeline`, and live rubber-band touch drag gestures in `AdmPullToRefresh`.
- **Framework Mobile Permissions, Clipboard & Device Services DI (`MOB-06`, `MOB-07b`)**: Lifted `IMobilePermissionService` and `IMobileDeviceFeatureService` into `WowUI.Platform.Abstractions` with Android/iOS implementations (`AndroidMobilePermissionService`, `AndroidPlatformNotificationAdapter`, `AndroidPlatformClipboardAdapter`, `AndroidMobileDeviceService`, `IosMobilePermissionService`, `IosPlatformNotificationAdapter`, `IosMobileDeviceService`) registered in `WowUIMobileApplication` DI.
- **Decoupled Mobile Router & Page Transitions (`MOB-07c`)**: Added `WowUIContext.RegisterBackNavigationHandler` so `RouterDesignSystem` automatically connects `WowRouter` to Android 13+ Predictive Back (`OnBackInvokedDispatcher`) and iOS left-edge swipe back, plus optional compositor `TransitionDurationMs` in `RouterOutlet` and a pushable `/detail/:topic` page in `WowUI.Demo.Mobile`.
- **Mobile Production Suite — iOS Parity, Gestures/Overscroll/Pinch/Haptics, File Picker/Share/Deep Links, TalkBack/VoiceOver, Remote F12 & Android NativeAOT (`MOB-08a..e`)**:
  - Shared zero-allocation 44.1 kHz PCM synthesizer (`MobileSynthAudioGenerator`), `IosPlatformClipboardAdapter` (`UIPasteboard.General`), native iOS `AVAudioEngine`/`AVAudioPlayerNode` audio & `UIImagePickerController` camera capture, and Xcode 27 / `.NET 11 iOS` CI fixes.
  - `TouchInputRouter` axis-locked panning (`TouchPanAxisLock`) and bubbling `EventKind.PinchZoom` wired into `AdmImageViewer` & `ChartCanvasBase`, zero-allocation pixel-snapped edge overscroll rubber-band bounce in `WowUIMobileSession`/`RenderFramePipeline`, and `IMobileHapticsService` (`AndroidMobileHapticsService` / `IosMobileHapticsService` / `MobileHapticsAmbient`) wired into `AdmSwitch`, `AdmStepper`, `AdmSlider`, and `AdmPullToRefresh`.
  - Native mobile `IFileDialogService` (`AndroidFileDialogService` SAF / `IosFileDialogService` `UIDocumentPickerViewController`), `IMobileShareService` (`AndroidMobileShareService` / `IosMobileShareService`), decoupled Deep Link / App Link / Universal Link routing (`WowUIContext.RegisterDeepLinkHandler` + `MobileDeepLinkNormalizer` + `RouterDesignSystem`), and Android `OnSaveInstanceState` route restoration.
  - Lazy zero-idle-cost TalkBack (`WowUiAndroidSurfaceView.AccessibilityNodeProvider`) and VoiceOver (`WowUiIosMetalView` `[Export("accessibilityElements")]` `UIAccessibilityElement`) live screen-reader projection.
  - Mobile Debug remote Chrome F12 DevTools (`WowUIMobileDeveloperToolsExtensions.UseDeveloperTools`, 0-byte trimmed in Release APKs) and verified `.NET 11` Android NativeAOT (`-p:WowUIAndroidAot=true`, 8.72 MB pure native `arm64-v8a` APK, 191 ms real-device cold start).
- **R3 Reactive Adapter & ArcDesign Demo (`R3-01`)**: Expanded `WowUI.Reactive.R3` integration across Desktop/Mobile/Browser hosts and added `WowUI.Demo.R3Arc`.
- **Comprehensive CSS & LESS Full-Stack Upgrade (`CSS-01`~`CSS-06`)**:
  - **Core CSS & Zero Silent-Zero Fallback (`CSS-01`)**: Enabled `display: none` / `inline-flex` / `inline-grid`, individual `padding-*` / `margin-*` (with single-side `auto`), `flex` / `flex-flow` shorthands, W3C 148 named colors + `currentColor` + `line-height: normal`, full static property validation (`WOW011`, eliminating silent zero fallback), and zero-allocation GPU/Skia rendering for `border-style` (`solid`/`dashed`/`dotted`/`double`/`none`).
  - **CSS Transforms, Transitions & `@keyframes` (`CSS-02`)**: Wired `transform` (`translate*`/`scale*`/`rotate`/`skew*`/`matrix`), `transform-origin`, `transition*`, `@keyframes` (auto-registered on stylesheet attachment), and `animation*` (including `animation-play-state: paused`), plus inverse-transform hit-testing in `LayoutStacking`.
  - **Modern Layout, Viewport Units, Math & `@media` (`CSS-03`)**: Added `box-sizing: border-box | content-box`, `aspect-ratio`, viewport units (`vw`/`vh`/`vmin`/`vmax`), nested `min()`/`max()`/`clamp()`/`calc()` via unmanaged handle registry (`CssMathExpressionRegistry`), and `@media` queries (including Media Queries Level 4 range syntax, `prefers-color-scheme`/`prefers-reduced-motion`, LESS `@media` bubbling, and automatic viewport sync in `RenderFramePipeline`).
  - **Custom Properties, Advanced Grid & Visual/Typography Polish (`CSS-04`)**: Added inherited runtime `--*` custom properties & `var(--name, fallback)`, Grid `grid-template-areas` / `grid-area` / `repeat(auto-fit|auto-fill, ...)` / `grid-auto-flow: dense` / `place-*` / `align-items: baseline` / `position: sticky`, and `font-style` / `text-decoration*` / `text-transform` / `letter-spacing` / `word-break` / `overflow-wrap` / `text-shadow` / `visibility` / `pointer-events` / `cursor` / `outline*` / per-corner `border-*-radius`.
  - **Advanced Selectors & `!important` Cascade (`CSS-05`)**: Added template `id="..."` & `#id` selectors with ID specificity, sibling combinators (`+` / `~`), structural/state pseudo-classes (`:first-child`/`:last-child`/`:only-child`/`:nth-child()`/`:nth-last-child()`/`:empty`/`:enabled`/`:focus-within`), functional pseudo-classes (`:not()`/`:is()`/`:where()`), and `!important` priority.
  - **Full LESS Preprocessor Upgrade & Tooling Sync (`CSS-06`)**: Added cross-file LESS `@import` (with `(reference)` / `(multiple)` and component-to-inline `<style lang="less">` scope sharing), Mixin Guards (`when`/`and`/`not`/`default()`), pattern-matching mixins, variadic `@arguments`/`@rest...`, `.mixin() !important`, Detached Rulesets, Namespaces (`#ns > .btn()`), Maps (`#colors[primary]`/`@map[key]`), property merging (`+:`/`+_:` ), `@@var` indirection, `~""`/`e()` escaping, and standard LESS color/blend/math/logic/list/string/type built-in functions; synchronized HotReload, DevTools, PreviewHost, LSP, and VS Code/VS TextMate grammars.

### Fixed

- **Android Real-Device Vulkan `1×1` Swapchain Collapse (`FIX-07`)**: Added `AndroidVulkanSurfaceExtentPatcher` in `LiveAndroidNativeDriver` pinning `[minImageExtent, maxImageExtent]` to native `currentExtent` without hooking `[SuppressGCTransition]` `vkDestroySurfaceKHR`.
- **Scrolled & Stacked Mobile Touch Hit-Testing & Toast Click-Through / Auto-Dismiss (`MOB-06`, `MOB-07a`)**: Wired `TouchInputRouter` in `WowUIMobileSession` to `FlexLayoutEngine.HitTest` (`LayoutStacking.HitTest`) so touch events honor ancestor `ScrollOffset`, `overflow` clip rects, and `z-index`/`fixed` stacking contexts; added `MaskClickable = true` (default) on `AdmToast` setting `NodeBoundaryFlags.IgnoreHitTest`, added declarative `Visible`/`Duration` auto-dismiss timers marshaled safely via `ReactiveScheduler.PostToFrame`, and subscribed `WowUIMobileSession` to `Scheduler.FrameWorkEnqueued` for automatic mobile frame wakeups.
- **Mobile 120Hz Scroll Jitter & Chart Hover Thrashing (`MOB-07a`)**: Coalesced Android/iOS `TouchMove` events onto `AChoreographer` / `CADisplayLink` VSync with non-blocking `DualThread` GPU pipelining (skipping redundant frames during the 600ms constant-opacity scrollbar hold), snapped scroll `PushTransform` offsets in `RenderFramePipeline` to the physical pixel grid, suppressed hover `PointerMove` during uncaptured touch panning and chart drag/scroll, positioned `.wow-chart-tooltip` `Absolute` immediately on mount, and cleared `AdmPullToRefresh` tracking when scrolling away from top.
- **Overflow-Page `AdmNavBar` / `AdmTabBar` Flex Shrink (`MOB-04`)**: Added `flex-shrink: 0` on `AdmNavBar` and `AdmTabBar` plus `flex-basis: 0px; min-height: 0px;` on mobile scroll containers.
- **iOS Parity & Real-Device Crash Guards (`MOB-06`)**: Wrapped Impeller Metal Raster-thread frames in zero-allocation `AppleAutoreleasePoolScope`, wired `IosImeBridge` (`BackwardDeleteRequested` / `SpecialKeyPressed` / `\n` → `Enter`) to `WowUIMobileSession`, prevented 34pt Home Indicator + keyboard double-counting in `IosSafeAreaObserver`, guarded `<= 0` surface sizes and background Metal submissions, added `Info.plist` TCC privacy keys, and synced `IosSurfaceHost` resize flush/rollback.
- **Visual Studio LSP Transient Diff File Isolation (`MOB-05`)**: Filtered VS `vctmp*` / `.00000000.` and non-`file://` (`git:`/`tfvc:`) snapshots in `WorkspaceSymbolIndex` so Git Diff views no longer emit false `WOW026`/`WOW027` diagnostics.
- **Single-Line Input Horizontal Overflow & Caret Following (`MOB-08`)**: Fixed long text wrapping/overflow in single-line inputs by clipping to the input viewport and horizontally scrolling to follow the active caret.

### Changed

- Synchronized all 34 NuGet packages, all 5 `dotnet new` templates, bilingual READMEs, mobile manifests, and `.github/workflows/release.yml` default tag to `0.1.3`; restored `System.Reactive` to stable `7.0.0` for clean stable NuGet packaging (`MOB-07d`).

## [0.1.2] - 2026-12-21

Maintenance patch release fixing horizontal/vertical `linear-gradient` backgrounds drawing nothing on Vulkan NImpeller, cutting Windows desktop idle memory by 80–120 MB, adding a CPU-side LRU to `ImageSourceRegistry`, and landing zero-allocation hot paths, pixel-snapped crisp text, CSS-standard default font weight `400`, and minimize/tray memory trimming.

### Added

- **`ImageSourceRegistry` CPU LRU (#6)**: O(1) doubly-linked LRU with a default `64 MiB` budget (`<= 0` disables the cap), `SetMaxDecodedBytes` / `TryPeek` / `EvictionCount`, and `MaxImageCacheBytes` / `MaxTextureCacheBytes` on `WowUIDesktopOptions` / `WowUIDesktopSession`. GPU-resident textures are reused via `ImpellerTextureCache.TryGetResident` when the CPU copy has been evicted, avoiding blank images.
- **Memory Trimming on Minimize / Tray**: `ImpellerRenderBackend.TrimCachesOnMinimize` (on by default) clears native paragraph/layer/path/blur-filter caches and snapshot pools when the swapchain is released at `0×0`; added `RenderFramePipeline.TrimMemory()`, `WowUIDesktopOptions.TrimMemoryOnMinimize`, and `WowUIDesktopSession.TrimMemory(clearGpuTextures, trimOsWorkingSet)`.
- **Responsive Skwasm Workspace Demo**: `WowUI.Demo.Browser` gains a three-breakpoint responsive workspace demo with an embeddable host mode.

### Changed

- **Default Font Weight `400`**: Unspecified font weight fallbacks in `TextMeasureRequest`, `TextParagraphStyle`, `Typography`, `ImpellerRenderBackend`, and `SkiaWasmRenderBackend` changed from `500` to the CSS-standard `400`, so Windows DirectWrite no longer resolves body text to `Segoe UI Semibold`. Explicit `font-weight: 500/600` is unaffected.
- **Windows DirectComposition Without D3D11 (#6)**: `Win32DirectCompositionSurface` now uses `DCompositionCreateDevice2` without creating an unused D3D11 device, sizes swapchains to the actual physical size, and only grows to 256 px buckets during interactive resizing (reclaimed on `WM_EXITSIZEMOVE`).
- **Font Registration Without Duplicate Copies (#6)**: Removed the permanent `s_sharedFontBuffers` copy in `ImpellerFontRegistry`; custom fonts are registered from read-only memory-mapped files and built-in Windows system fonts resolve through Impeller's DirectWrite path.

### Fixed

- **Zero-Pixel Horizontal/Vertical Linear Gradients on Vulkan (#5)**: `LinearGradientBrush` now uses exact endpoints for `0°/90°/180°/270°`, and `ImpellerRenderBackend` snaps near-axis-aligned endpoints (`<= 1.5e-3`) to exact equality, avoiding an Impeller fast-path mismatch that produced degenerate sub-pixel geometry.
- **Blurry Text at Fractional Coordinates**: Axis-aligned `DrawText` / `DrawLayer` are snapped to the physical pixel grid (layer cache keyed by scale).

### Performance

- Zero-allocation rich-paragraph cache hits, `MeasureTextCached` / `BuildFallbackChain`, and span-based `FontFallbackResolver.NormalizeFamilyName`; tighter native paragraph cache sweeping with `TrimMemory()`.
- `NodeArena` inline `SmallClassAtomSet`, `SmallLegacyEventSlot`, `SmallRoutedListenerSlot`, and `SmallDataAttrSlot`; span-based `CssAtomRegistry` / `StyleSelector` attribute lookups; `ArenaStyleState` releases per-node style state on `NodeDestroyed`.
- Measured Native AOT idle PrivateBytes on Windows 11: `Demo.Desktop` 279.0 → 195.9 MB, `Demo.Gallery` 293.0 → 171.4 MB.

## [0.1.1] - 2026-12-21

Maintenance patch release fixing scoped stylesheet propagation for nested/dynamic `.wowui` child components, asynchronous image loading & preview textures in `AntImage` / `<img>`, automatic OS clipboard/IME/text-measurer ambient injection for desktop/mobile/browser inputs, and declarative CSS single-side borders, single-line ellipsis, gradients, and adaptive-width `AntSlider`.

### Added

- **Arena-Scoped Ambient Theme Propagation (`ThemeAmbient`, #1)**: Added `NodeArena.MountedComponents` and `ComponentMounted` / `ComponentUnmounting` lifecycle hooks plus `ThemeAmbient.Publish` / `CascadeChildren` so statically nested, slot-projected, and dynamically mounted (`@if` / `@switch` / `@for`) child `.wowui` components automatically receive `<style scoped>` styles on mount and refresh live on theme switches across `WowUI.Desktop`, `WowUI.Mobile`, `WowUI.Browser`, `UseAntDesign()`, `UseArcDesign()`, `UseAntDesignMobile()`, and standalone `ApplyTheme(...)`.
- **Declarative `<img src=... fit=... />` & `NodeImageBinding` (#2)**: Added `AsyncImageLoader.LoadFromSourceAsync` / `LoadFromUriAsync` (supporting local paths, `file://`, `http(s)://`, `data:` URIs, and synchronous registry cache hits), `NodeImageBinding` arena-scoped pipeline resolution, and `.wowui` compiler support for declarative `src` and `fit` bindings on built-in `<img>` elements.
- **Arena-Scoped Ambient Input Services (`InputServicesAmbient`, #3)**: Automatically registers platform `IClipboard`, `IImeBridge`, and `ITextMeasurer` on `NodeArena` in `WowUIDesktopSession`, `WowUIMobileSession`, and `WowUIBrowserSession`, and added focus-aware `isActive` filtering on `TextEditModel.AttachImeBridge` so multiple inputs sharing a window IME bridge never cross-receive composition commits.
- **CSS Single-Side Borders, Text Overflow/Alignment, Gradients & Adaptive `AntSlider` (#4)**:
  - Added `border-top` / `border-right` / `border-bottom` / `border-left` (plus `border-*-width`, `border-*-color`, and multi-value `border-width`) across `WowUI.Style`, `WowUI.Compiler.Core`, `WowUI.LanguageServer`, and `RenderFramePipeline` (preserving the uniform 4-side `DrawBorderRRect` fast path).
  - Added CSS `text-overflow: ellipsis`, `white-space: nowrap`, and `text-align` (`left` / `center` / `right` / `start` / `end` / `justify`) wired into `FlexLayoutEngine` single-line measurement and cached immutable `TextParagraphStyle` rendering.
  - Added CSS `background` / `background-image` `linear-gradient(...)` & `radial-gradient(...)` support (including `{token.*}` color interpolations via `CssValueFormatter.FormatColor`) with zero-allocation parsed brush caching in `RenderFramePipeline`.
  - Upgraded `AntSlider.TrackLengthPx` to `float?` (`240f` default); passing `TrackLengthPx = null` enables parent-container adaptive width/height (`width: 100%` / `flex-grow: 1`) with automatic resize tracking and full-width dragging.

### Fixed

- **Nested & Dynamic `.wowui` Scoped Stylesheets (#1)**: Cascaded `IThemeableComponent.ApplyTheme` in compiler-generated `ApplyTheme`, `AntComponentBase.CascadeChildTheme`, `ArcComponentBase.CascadeChildTheme`, and `AdmThemeRegistry.ApplyThemeTree`, and automatically initialized newly mounted components from `ThemeAmbient`.
- **`AntImage` Image Loading, Placeholder Occlusion & Lightbox Preview (#2)**: Wired `AntImage` (`Src`, `Fallback`, `Fit`, `OnError`) to `NodeImageBinding.BindSource`, conditionally unmounted `.ant-image-placeholder` once decoded so it no longer occludes `<img>`, and rendered real decoded GPU textures inside both `AntImage.OpenPreview()` and `AntImagePreviewGroup.OpenPreviewAt()` lightboxes.
- **Ant Design / Arc Design / AntDesign.X Input Clipboard & IME Wiring (#3)**: Updated `AntInput`, `AntInputSearch`, `AntTextArea`, `AntInputPassword`, `AntAutoComplete`, `AntMentions`, `AntInputOtp`, `AntInputNumber`, `XSender`, `ArcInput`, and `ArcTextarea` to automatically resolve ambient `IClipboard`, `IImeBridge`, and `ITextMeasurer` while still honoring explicit per-control overrides.

### Changed

- Synchronized all 34 NuGet packages, all 5 `dotnet new` templates, bilingual READMEs, and `.github/workflows/release.yml` default tag to `0.1.1`.

## [0.1.0] - 2026-12-20

First public NuGet.org release of **WowUI** (34 lockstep packages including 32 `.snupkg` symbol packages, Roslyn incremental source generator `WowUI.Compiler`, and 5 official `dotnet new` project templates in `WowUI.Templates`), accompanied by refreshed bilingual documentation (`README.md` + `README.en.md`) and automated GitHub Release + NuGet Trusted Publishing CI.

### Added

- **Bilingual Documentation (`README.md` & `README.en.md`)**: Reworked the Chinese README and added a full English README covering IDE extension installation (Visual Studio & VS Code), `dotnet new` project templates, `.wowui` syntax highlights, NImpeller / Skwasm rendering architecture, Design Token styling, and Mermaid architecture diagrams.
- **Automated Release Packaging & NuGet Trusted Publishing (`.github/workflows/release.yml` & `build/set-version.ps1`)**: Triggered on GitHub `release: published` (plus `workflow_dispatch`), automatically stamps the Release tag version across `Directory.Build.props` and all 5 templates, packs and smoke-tests all 34 NuGet packages, publishes to NuGet.org via OIDC Trusted Publishing (`NuGet/login@v1`), bundles both `wowui-lsp` and `wowui-preview-host` into VS / VS Code `.vsix` extensions, and attaches all compiled VSIXs plus `SHA256SUMS.txt` directly to the GitHub Release asset list.
- **Browser-Grade F12 DevTools & Enhanced Live Preview (`DEV-01`, `PRV-01`)**: Included the upgraded Chrome-F12-style in-app & remote DevTools workspace (65+ CSS/layout properties, live Copy-on-Write stylesheet editing, node manipulation, 64-step Undo/Redo, 0-byte Release/AOT trimming) and enhanced `.wowui` design-time Live Preview engine.

### Changed

- Reset the lockstep NuGet package & template baseline version to `0.1.0` for the inaugural public NuGet.org release (previous `0.2.0-beta.*` builds were internal BaGetter pre-release milestones).

## [0.2.0-beta.7] - 2026-12-20

Feature & polish Beta release introducing the new `WowUI.LiveMarkdown` package (bringing the lockstep NuGet surface to 34 packages / 32 `.snupkg`), adding hover data tooltips across all 25 `WowUI.ArcDesign` charts, and hardening desktop pointer/keyboard hit-testing and component interactivity.

### Added

- **`WowUI.LiveMarkdown` Package (`CTRL-01` / `CTRL-02`)**: Added a zero-reflection, zero-third-party-dependency, Native AOT-friendly streaming Markdown renderer and editor library aligned with `LiveMarkdown.Avalonia`, featuring `ObservableStringBuilder`, incremental finalized-prefix parsing with UTF-16 `MarkdownSourceSpan`, extensible `MarkdownNode` visual tree (`BlockNode<T>`/`ContainerBlockNode<T>`/`InlineNode<T>`), `MarkdownRenderer`, `MarkdownTextBlock`, `CodeBlock` with 17 languages & 16 syntax themes (`.xhsd` JSON), streaming reveal modes, text search highlighting, cross-block selection/copy, `MarkdownAsyncImageLoader` (RAM/File cache + SIMD bitmap/SVG decoding), pure C# LaTeX math nodes, and a native GPU vector Mermaid engine (`flowchart`/`sequenceDiagram`/`stateDiagram`/`pie`).
- **ArcDesign Chart Hover Tooltips (`ArcChartHoverTooltipHost`)**: Added hover region data tooltips and pointer-exit dismissal across all 25 basic/advanced charts and segmented visualization components in `WowUI.ArcDesign`.
- **Sample Showcases**: Upgraded `Demo.ArcGallery` to showcase all 276/276 interactive components across 18 categories with live search, interaction logging, and `--click-smoke`; expanded `Demo.Gallery` to cover the full Ant Design ecosystem (Core, Charts, Web3, X) with synced top tabs; added live runtime option switcher bars to `Demo.Desktop` and `Demo.ArcGallery`.

### Fixed

- **Desktop Input, Hit-Testing & Overlay Positioning**: Fixed DirectComposition child-window pointer pass-through, transformed hit-test offsets, and floating overlay coordinates; completed `PointerExited` and `VirtualKeyUp` event routing and theme-switch refresh.
- **Chart Hover & Viewport Coordinates**: Fixed scroll-viewport hover coordinates and polar, Sankey, and curved-line chart tooltip hit-testing, plus `ChartCanvasBase` initial stage sizing and `VectorPathTable` disposal cleanup.
- **ArcDesign Interactivity & Portal Overlays**: Fixed pointer, keyboard, focus, drag, scroll, and disabled-state interactions across 70+ `WowUI.ArcDesign` components and wired popups, menus, drawers, tooltips, and mobile sheets to ambient `PortalOverlayManager` discovery.

### Changed

- Synchronized all 34 NuGet packages (32 `.snupkg`), all 5 `dotnet new` templates, `README.md`, `docs/ROADMAP.md`, and `.github/workflows/release.yml` default version and package count to `0.2.0-beta.7`.

## [0.2.0-beta.6] - 2026-12-20

Maintenance Beta release republishing the latest `main` multi-window Vulkan concurrency/teardown and static modal dialog presentation fixes with full repository, template, and documentation version parity.

### Changed

- Synchronized all 33 NuGet packages, all 5 `dotnet new` templates, `README.md`, `docs/ROADMAP.md`, and `.github/workflows/release.yml` default version to `0.2.0-beta.6`.

## [0.2.0-beta.5] - 2026-12-20

Maintenance Beta release hardening multi-window Win32 Vulkan stability and deferred-show static modal dialog presentation.

### Fixed

- **Multi-Window Shared Vulkan Context Thread Safety**: Synchronized `ImpellerRenderBackend` swapchain draw/present (`TryDrawAndPresent`), texture uploads/clears, minimize teardown, and `DetachSurfaceKeepContextCore` under the shared Win32 Vulkan context lock, eliminating concurrent-window `0xC0000005` access violations when multiple windows share one `ImpellerContext`.
- **Vulkan Surface Teardown Order on Window Close**: Subscribed `DesktopPlatformHost` to `INativeDesktopWindow.Destroying` (now also raised right before `DestroyWindow` on `WM_CLOSE` in `Win32NativeWindow`) so `ImpellerRenderBackend.DetachSurfaceKeepContext()` synchronously drains the raster thread and destroys `VkSwapchainKHR`/`VkSurfaceKHR` before Win32 destroys the backing DirectComposition surface HWND.
- **Static Modal Dialog Presentation Under `DeferShow` + `WS_CLIPCHILDREN`**: Raised `PaintRequested` from `Win32NativeWindow.Show()` and queued a post-show DWM flip frame in `WowUIDesktopApplication.CreateSecondarySessionCore`, fixing 100%-static modal dialogs (such as confirmation/message dialogs) appearing transparent or blank on first open.

### Changed

- Synchronized all 33 NuGet packages and all 5 `dotnet new` templates to `0.2.0-beta.5`.

## [0.2.0-beta.4] - 2026-12-20

Maintenance Beta release fixing Arc Design dynamic-component theming, scroll container flexbox sizing & default wheel scrolling, desktop right/middle/double-click pointer routing, ambient portal overlays, and Impeller paragraph cache performance.

### Added

- **Desktop Pointer Buttons, Double-Click & Modifiers**: Added `DesktopPointerEvent` in `WowUI.Platform.Abstractions`, `PointerButtonDown` / `PointerButtonUp` / `PointerButtonDoubleClick` / `CurrentModifiers` on `INativeDesktopWindow`, Win32 `WM_RBUTTON*` / `WM_MBUTTON*` handling, and full routing in `WowUIDesktopInputRouter` (including `EventKind.DoubleClick` and `KeyModifiers` propagation).
- **Ambient `PortalOverlayManager.TryGetForArena`**: Registered top-level overlay layers per `NodeArena` so Arc Design popups, tooltips, selects, and context menus mount on the window's top-level overlay layer automatically (avoiding `overflow: hidden` clipping and enabling Escape / click-outside light-dismiss).

### Fixed

- **Arc Design Dynamic Theme Context & `GlobalTokenOverride`**: Always register `ArcThemeContext` in `ArcDesignSystem.Attach` (even without explicit `Locale`/`Direction`), propagate `GlobalTokenOverride` across `ArcDesignSystem.ApplyTheme` / `ArcComponentBase.CurrentArcToken` / overlay components, and marshal cross-window theme updates safely across secondary-window `ReactiveScheduler`s.
- **Scroll Container Flexbox Sizing & Default Mouse-Wheel Scrolling**: Preserve natural content size for children without explicit `flex-shrink` inside scrollable flex containers in `FlexLayoutEngine`, mark consumed scroll events with `PreventDefault()` in `ScrollViewController`, and add default ancestor wheel-scroll fallback in `WowUIDesktopInputRouter`.
- **Arc Design Polish (`ArcTooltip`, `ArcIcon`, `ArcSelect`)**: Use dark elevated `SurfaceRaised` surface with crisp border and light `Foreground` text for `ArcTooltip` in Dark mode (dismissing immediately on `PointerDown`), allow nested `ArcIcon`s to inherit parent button `currentColor` while preserving standalone dark-mode visibility, and let `ArcSelect` fit narrow flex columns without right-edge overflow.
- **Instant Secondary Window Open & Zero Blank Flash**: Share the process-wide Win32 Vulkan `ImpellerContext` across desktop windows (eliminating redundant Vulkan device & shader pipeline compilation per secondary/modal window), center owned dialogs over their owner window, and defer `ShowWindow(SW_SHOW)` until after Frame 1 is rendered and flushed via `WindowCreateOptions.DeferShow`.
- **Impeller Paragraph Cache Thrashing & Hover Pacing**: Raised paragraph/metrics cache limits and prevented mid-frame full cache wipes when >48 styled texts appear on screen, coalesced consecutive `WM_MOUSEMOVE` messages in `Win32NativeWindow.PollEvents()`, and skipped unnecessary frame requests in `WowUIDesktopInputRouter.OnPointerMoved` when `:hover` produces `StyleChangeImpact.None`.

### Changed

- Synchronized all 33 NuGet packages and all 5 `dotnet new` templates to `0.2.0-beta.4`.

## [0.2.0-beta.3] - 2026-12-20

Maintenance Beta release adding cross-assembly named-slot PE metadata so external NuGet consumers get accurate named-slot completions, hover docs, and typo diagnostics without false `WOW030` errors.

### Added

- **Cross-Assembly Slot Metadata (`WowDeclaredSlotsAttribute`)**: Added `[WowDeclaredSlots]` in `WowUI.Core` and automatic emission in `WowUiCodeEmitter` for `.wowui` components declaring default or named `<slot>` outlets (e.g. `ArcWindow`'s `leading`, `center`, `actions`, `toolbar`, `statusbar` slots).

### Fixed

- **LSP False-Positive `WOW030` on External NuGet Components**: Upgraded `AssemblyMetadataScanner` and `WorkspaceSymbolIndex` in `WowUI.LanguageServer` to decode `[WowDeclaredSlots]` directly from PE metadata (zero-reflection Native AOT safe), merge conventional `WowSlot? *Slot` properties for pre-attribute assemblies and portal-backed components, prevent unannotated base classes from polluting derived slot contracts, and suppress false `WOW030` errors on unannotated external DLLs.

### Changed

- Synchronized all 33 NuGet packages and all 5 `dotnet new` templates to `0.2.0-beta.3`.

## [0.2.0-beta.2] - 2026-12-20

Maintenance Beta release hardening Roslyn 5.13+ source-generator compatibility and GitHub Pages Skwasm Playground publishing.

### Fixed

- **Roslyn 5.13+ Source Generator Compatibility**: Retained `Microsoft.CodeAnalysis.CSharp 5.13.0` and `Microsoft.CodeAnalysis.Analyzers 5.13.0` in central package management while pinning `WowUI.Compiler` via `$(RoslynGeneratorVersion)` (`5.12.0`), preventing `CS9057` on `.NET SDK 11.0.101` and downstream NuGet consumers while verifying live forward compatibility inside Roslyn `5.13.0` and Visual Studio 2026 (`5.14.0`).

### Changed

- **GitHub Pages Automated `gh-pages` Publishing**: Updated `.github/workflows/pages.yml` to build and publish `/` + `/playground/` directly to the `gh-pages` branch, and aligned `.github/workflows/pages.yml` and `.github/workflows/release.yml` to the latest Node 24 official Actions (`checkout@v7`, `setup-dotnet@v6`, `upload-artifact@v7`, `download-artifact@v8`, `setup-node@v7`).
- Synchronized all 33 NuGet packages and all 5 `dotnet new` templates to `0.2.0-beta.2`.

## [0.2.0-beta.1] - 2026-12-20

First public Beta pre-release freezing the core `.NET 11` / Native AOT runtime, `.wowui` compiler syntax, 33-package lockstep NuGet topology, 6-platform CI gate, interactive Skwasm Playground, and IDE Marketplace release pipelines.

### Added

- **Official `dotnet new` Templates (`WowUI.Templates`, M25-04)**:
  - Published 5 project templates (`wowui-desktop`, `wowui-antd`, `wowui-arc`, `wowui-mobile`, `wowui-wasm`) with out-of-repo isolated custom-hive build & headless verification in `build/pack.ps1`.
  - Added `--fps` frame-rate preset scaffolding (`vsync`, positive FPS cap such as `60`/`120`/`144`/`240`, or `uncapped`) across desktop templates and host options.
- **Declarative Zero-Reflection Router (`WowUI.Router`, M25-01)**:
  - Typed static route tables, constrained path & query parameter extraction, nested layouts (`<RouterOutlet />`), `<RouterLink />`, sync/async `CanActivate`/`CanDeactivate` navigation guards, history adapters (in-memory, browser history bridge, mobile back stack), and `IWowUIBuilder.UseRouter(...)`.
- **Multi-Window Management & Native OS File Dialogs (M25-02)**:
  - `IWowUIWindowManager` for independent and parent-owned modal secondary windows with isolated `NodeArena` / `ReactiveScheduler` / swapchain lifecycles and cancelable cascading `Closing`.
  - Native AOT `IFileDialogService` across Windows (`IFileOpenDialog`/`IFileSaveDialog`), macOS (`NSOpenPanel`/`NSSavePanel`), Linux (`zenity`/`kdialog`), and Browser (`<input type="file">` / download), integrated into `AntUpload`, `AntUploadDragger`, and `ArcAvatarUpload`.
- **Turnkey Developer Tools Integration (M25-03)**:
  - One-line `builder.UseDeveloperTools()` in `WowUI.Desktop` wiring Debug dual-path Hot Reload, in-app `F12` DevTools panel, and `Ctrl+Shift+C` element picker with zero-byte Release/Native AOT trimming via `WowUI.DevTools.IsSupported`.
- **Unified 6-Platform One-Package Hosting (M26-01)**:
  - Added `WowUI.Mobile` (Android / iOS) and `WowUI.Browser` (WebAssembly Skwasm) symmetrical to `WowUI.Desktop`, bringing the lockstep NuGet surface to **33 packages** (31 `.snupkg` symbol packages; `WowUI.Compiler` and `WowUI.Templates` ship without `.snupkg`).
  - Migrated `Demo.Mobile` and `Demo.Browser` onto the unified `IWowUIBuilder` application model.
- **Full 6-Platform CI & Deterministic Visual Regression Gate (M26-02)**:
  - Expanded `.github/workflows/ci.yml` to 8 jobs covering all 6 target platforms (`windows-x64`, `linux-x64`, `macos-arm64` AOT + Metal screenshot, `android-apk`, `ios-simulator` AOT + Metal screenshot, `wasm-publish`, `vscode-extension`, and `commit-attribution-guard`).
  - Added `build/check-visual-regression.ps1` with compressed golden Light/Dark baselines and pixel-diff negative regression probing.
- **System-Level Drag & Drop (M27-01)**:
  - Cross-node pointer drag-and-drop reorder (`DragDropCoordinator`, `DragDataTransfer`, `:dragging`/`:drag-over` pseudo-classes, `draggable` & `onDragStart`..`onDrop` template events).
  - Native AOT OS external file drop on Windows (`IDropTarget`), macOS (`NSDraggingDestination`), Linux (Wayland `wl_data_device` v3 & X11 `XdndAware` v5), and Browser (`drop`), powering `AntUploadDragger`, `ArcDock`, `ArcWorkflowCanvas`, and `ArcDataGrid`.
- **Unified Zero-Reflection i18n, Flex/Grid RTL & Color Emoji Fallback (M27-02)**:
  - `WowLocalizationService`, `ILocalizationCatalog`, `DictionaryLocalizationCatalog` (source-generated `LocalizationJsonContext`), `CultureDirectionHelper`, `LocalizationFormatter`, and `builder.UseLocalization()` with Arabic (`ArSA`) locale support.
  - Complete `direction: rtl` mirroring across `FlexLayoutEngine`, `GridLayoutEngine`, `RenderFramePipeline`, `WowUI.Compiler.Core`, `WowUI.LanguageServer`, and component themes.
  - Lazy Color Emoji fallback (`FontScriptCoverage.Emoji`, `LazyLoadEmojiFonts = true`, zero-allocation UTF-16 emoji cluster segmentation for surrogate pairs, ZWJ sequences, skin tones, flags, keycaps, and VS16/VS15) across both `ImpellerRenderBackend` and `SkiaWasmRenderBackend`.
- **Full-Library `SemanticsTree` Accessibility Coverage (M27-02)**:
  - Extended responsive `SemanticsTree` accessibility roles, states, labels, and closed-overlay pruning across `WowUI.ArcDesign`, `WowUI.AntDesign.Mobile`, `WowUI.AntDesign.X`, and `WowUI.AntDesign.Web3` (joining `WowUI.AntDesign`).
- **Online Skwasm Playground & Marketplace Release Pipelines (M27-03)**:
  - Added `.github/workflows/pages.yml` publishing the interactive WebAssembly Skwasm Playground to GitHub Pages (`https://joesdu.github.io/wow-ui/playground/`).
  - Added `.github/workflows/release.yml` and Marketplace metadata/assets for automated NuGet, VS Code Marketplace, and Visual Studio Marketplace releases.
  - Added repository root `LICENSE` (MIT), `CHANGELOG.md`, and NuGet repository/project/release-notes metadata in `Directory.Build.props`.

### Changed

- Upgraded central dependencies to align with `.NET SDK 11.0.101`: `Microsoft.CodeAnalysis.CSharp` / `Analyzers` `5.12.0`, `SkiaSharp` `4.159.0` (including `SkiaSharp.NativeAssets.WebAssembly` & `Linux`), and `xunit.v3` `4.0.4` on Microsoft.Testing.Platform.
- Bumped all 33 NuGet packages and all 5 `dotnet new` templates to `0.2.0-beta.1`.
- Synchronized `README.md`, `docs/VERSIONING.md`, `docs/GETTING_STARTED.md`, and `docs/tutorial/` to `0.2.0-beta.1`, 33 packages, and confirmed `Skwasm / SkiaSharp` (`D-01`) WASM architecture.

### Governance & Known Upstream Limitations

- **Upstream `TD-10` (`Avalonia.NImpeller`)**: Verified via NuGet.org (`3.50.0.7` remains the latest published release). Retained the process-shared `ImpellerTypographyContext` singleton guard (never calling `Dispose()`) and added automated version-lock and multi-lifecycle regression tests in `M12AccessibilityAndGovernanceTests`.

---

## [0.1.0-alpha.2] - 2026-12-19

Toolchain hardening, complete UI library hosting extensions, and second BaGetter staging release (M24).

### Added

- Unified `WowUI.Hosting` `.Use*()` extensions for all remaining component libraries: `.UseAntDesignCharts()`, `.UseAntDesignX()`, `.UseAntDesignWeb3()`, and `.UseAntDesignMobile()`, plus shared `WowUIContext.ActiveTheme` / `ActiveStyleCache` slots (`M24-02a`).
- Published 29 NuGet packages (`0.1.0-alpha.2`, 28 `.snupkg`) to the BaGetter staging feed with automated remote restore smoke validation (`M24-02b`).

### Changed

- Upgraded all `.github/workflows/ci.yml` actions to native Node 24 releases (`actions/checkout@v7`, `actions/setup-dotnet@v6`, `actions/upload-artifact@v7`, `actions/download-artifact@v8`) (`M24-01`).

### Fixed

- Resolved `TD-16`: added `-prerelease` to `vswhere` detection and `link.exe` fallback in `build/verify.ps1` and `build/check-aot-budget.ps1` so Visual Studio 2026 Insiders C++ toolchains are discovered automatically (`M24-01`).

---

## [0.1.0-alpha.1] - 2026-12-19

Initial Alpha foundation across Milestones M0–M23.

### Added

- **Core, Reactive, Style & Layout Engines (M0–M3)**:
  - Compact SoA `NodeArena` with generational `NodeId`, component lifecycle & `DisposableBag`, Glitch-Free push-pull `Signal<T>` / `Computed<T>` / `ReactiveEffect` / `Batch`, `WowUI.Reactive.R3` (primary) and `WowUI.Reactive.Rx` (compatibility), and zero-reflection `CommunityToolkit.Mvvm` binding (`WowUI.Mvvm`).
  - Ant Design v5 3-layer Design Token system (`Seed -> Algorithm -> Map -> Alias -> Component`), `[DesignToken]` incremental source generator, scoped CSS-in-C# with bitmask selectors, `transition` / `@keyframes`, and pure C# W3C Flexbox L1 + CSS Grid L1 + Positioned L3 layout engine.
- **Native GPU & WebAssembly Rendering (M4, M5, M9)**:
  - Unified `DisplayList IR` and 6-stage `RenderFramePipeline` with `DualThreadPipelined` rasterization, `RepaintBoundary` caching, `Sdcb.SimdCodecs 2.1.0` pure-managed image decoding, and LRU texture cache.
  - Native GPU backend (`WowUI.Rendering.Impeller`) via `Avalonia.NImpeller` across Windows (Win32/Vulkan), macOS (Cocoa/Metal), Linux (Wayland/X11/Vulkan), Android (Vulkan/GLES), and iOS (Metal `impeller.framework`).
  - WebAssembly backend (`WowUI.Rendering.Web`, `D-01`) powered by `Skwasm / SkiaSharp` with backward-compatible `WebGpuRenderBackend` (`WOW2`) binary codec.
  - Full pointer/keyboard/IME/clipboard/accessibility (`SemanticsTree` + Win32 UIA) input & platform abstractions.
- **`.wowui` Compiler, LSP, Live Preview, Hot Reload & F12 DevTools (M6, M8, HR, M19–M21)**:
  - Roslyn incremental source generator (`WowUI.Compiler` + `WowUI.Compiler.Core`) supporting `<script>` / `<template>` / `<style lang="less">`, `@component`, `@import` (`.wowui`/`.css`/`.less`/`.svg`), `<slot>`, `@if`/`@for`/`@switch`, `bind:value`, `command=`, and `style:*` compositor fast path.
  - Native AOT LSP v2 server (`wowui-lsp`), dual-mode interactive split-pane preview (`WowUI.PreviewHost`), VS Code extension (`tooling/vscode-wowui`), and Visual Studio 2026 VSIX (`tooling/vs-wowui`).
  - Debug dual-path Hot Reload (`WowUI.HotReload`) and native GPU in-app `F12` DevTools inspector (`WowUI.DevTools`).
- **8 Native GPU Component & Icon Libraries (M7, M11–M18, M20)**:
  - `WowUI.Controls`, `WowUI.AntDesign` (70 components / 102 `.wowui` files / 57 `[DesignToken]` groups), `WowUI.ArcDesign` (276 components), `WowUI.AntDesign.Mobile` (69 components), `WowUI.AntDesign.Charts` (42 chart classes), `WowUI.AntDesign.X` (16 AI components + streaming SDK), `WowUI.AntDesign.Web3` (12 multichain dApp components), and `WowUI.Lucide.Icons` (2,199 icons + 325 aliases with 3-tier AOT tree-shaking).
- **One-Package Desktop Hosting, Packaging & Documentation (M10, M22–M23)**:
  - Introduced `WowUI.Hosting` and `WowUI.Desktop` (`WowUIDesktopApplication.CreateBuilder` / `CreateSlimBuilder`) and migrated all desktop demos.
  - Established `build/verify.ps1`, `build/check-aot-budget.ps1`, `build/pack.ps1`, `build/push.ps1`, developer reference docs, and the 10-chapter `docs/tutorial/` series.
