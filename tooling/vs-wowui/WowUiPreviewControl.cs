using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WowUI.VisualStudio
{
    /// <summary>
    /// Snapshot of toolbar selections preserved when the user closes and later reopens the Live Preview panel
    /// within the same editor tab.
    /// </summary>
    public sealed class WowUiPreviewUiSnapshot
    {
        public string ThemeSelection { get; set; } = "auto (VS)";
        public string PrimarySelection { get; set; } = "Default (#1677FF)";
        public string ViewportSelection { get; set; } = "Auto Fit";
        public bool InspectEnabled { get; set; }
        public bool StaticOnly { get; set; }
    }

    /// <summary>
    /// Native WPF interactive preview surface hosted inside the Visual Studio <c>.wowui</c> editor split margin.
    /// Zero external UI runtime dependencies; renders lossless frames from <see cref="WowUiPreviewHostClient"/>
    /// and forwards pointer, wheel, keyboard, theme, viewport, scenario, layout split, and inspect interactions.
    /// </summary>
    public sealed class WowUiPreviewControl : UserControl, IDisposable
    {
        private readonly string _sessionId = "vs-" + Guid.NewGuid().ToString("N");
        private readonly WowUiPreviewHostClient _client = new WowUiPreviewHostClient();
        private readonly WowUiPreviewOptions _options = new WowUiPreviewOptions();

        private readonly ResourceDictionary _themeResources;
        private readonly Border _modeBadge;
        private readonly TextBlock _modeBadgeText;
        private readonly ComboBox _themeCombo;
        private readonly ComboBox _primaryCombo;
        private readonly ComboBox _viewportCombo;
        private readonly ComboBox _scenarioCombo;
        private readonly ToggleButton _inspectToggle;
        private readonly ToggleButton _modeToggle;
        private readonly Button _rebuildButton;
        private readonly TextBlock _metricsText;
        private readonly ToggleButton _splitVerticalButton;
        private readonly ToggleButton _splitHorizontalButton;
        private readonly Button _swapPanesButton;
        private readonly Button _closeButton;
        private readonly ScrollViewer _scroller;
        private readonly Image _frameImage;
        private readonly Border _inspectHud;
        private readonly TextBlock _inspectHudText;
        private readonly ListBox _diagnosticsList;
        private readonly TextBlock _statusText;
        private readonly System.Windows.Threading.DispatcherTimer _resizeDebounce;

        private string _filePath = string.Empty;
        private string _latestSource = string.Empty;
        private int _logicalWidth = 960;
        private int _logicalHeight = 640;
        private bool _autoFitViewport = true;
        private bool _ideIsDark = true;
        private bool _followIdeTheme = true;
        private bool _updatingControls;
        private bool _started;
        private bool _disposed;
        private WowUiPreviewDock _activeDock = WowUiPreviewDock.Right;
        private DateTime _lastMoveSentUtc = DateTime.MinValue;

        public event EventHandler<WowUiPreviewSourceLocation>? RevealSourceRequested;
        public event EventHandler<WowUiPreviewDock>? DockChangeRequested;
        public event EventHandler? SwapPanesRequested;
        public event EventHandler? CloseRequested;

        public WowUiPreviewControl(bool initialIdeIsDark = true, Color? editorBackground = null)
        {
            _ideIsDark = initialIdeIsDark;
            _options.Theme = initialIdeIsDark ? "dark" : "light";
            _themeResources = WowUiVsTheme.CreateResourceDictionary(initialIdeIsDark, editorBackground);
            Resources.MergedDictionaries.Add(_themeResources);

            SetResourceReference(BackgroundProperty, "WowBgBase");
            SetResourceReference(ForegroundProperty, "WowFgPrimary");
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetAutomationId(this, "WowUiPreviewControlRoot");
            AutomationProperties.SetName(this, "WowUI Live Preview");

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top toolbar: left wrapping preview options + right always-pinned split layout & close controls
            var toolbarGrid = new Grid();
            toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var toolbar = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(8, 4, 4, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(toolbar, 0);
            toolbarGrid.Children.Add(toolbar);

            var layoutCluster = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(4, 6, 8, 6)
            };

            var clusterSepLeft = new Border
            {
                Width = 1,
                Height = 16,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            clusterSepLeft.SetResourceReference(Border.BackgroundProperty, "WowBorder");
            layoutCluster.Children.Add(clusterSepLeft);

            _splitVerticalButton = new ToggleButton
            {
                Content = WowUiVsTheme.CreateSplitVerticalIcon(14),
                Margin = new Thickness(0, 0, 2, 0),
                ToolTip = "Side-by-Side Split (左右分屏)",
                IsChecked = true
            };
            AutomationProperties.SetAutomationId(_splitVerticalButton, "WowUiSplitVerticalButton");
            AutomationProperties.SetName(_splitVerticalButton, "Side-by-Side Split");
            _splitVerticalButton.SetResourceReference(FrameworkElement.StyleProperty, "WowIconToggleButtonStyle");
            layoutCluster.Children.Add(_splitVerticalButton);

            _splitHorizontalButton = new ToggleButton
            {
                Content = WowUiVsTheme.CreateSplitHorizontalIcon(14),
                Margin = new Thickness(0, 0, 2, 0),
                ToolTip = "Top-Bottom Split (上下分屏)",
                IsChecked = false
            };
            AutomationProperties.SetAutomationId(_splitHorizontalButton, "WowUiSplitHorizontalButton");
            AutomationProperties.SetName(_splitHorizontalButton, "Top-Bottom Split");
            _splitHorizontalButton.SetResourceReference(FrameworkElement.StyleProperty, "WowIconToggleButtonStyle");
            layoutCluster.Children.Add(_splitHorizontalButton);

            _splitVerticalButton.Click += (_, _) =>
            {
                if (_updatingControls || _disposed) return;
                _splitVerticalButton.IsChecked = true;
                _splitHorizontalButton.IsChecked = false;
                DockChangeRequested?.Invoke(this, WowUiPreviewLayoutPreferences.ToVerticalSplit(_activeDock));
            };
            _splitHorizontalButton.Click += (_, _) =>
            {
                if (_updatingControls || _disposed) return;
                _splitHorizontalButton.IsChecked = true;
                _splitVerticalButton.IsChecked = false;
                DockChangeRequested?.Invoke(this, WowUiPreviewLayoutPreferences.ToHorizontalSplit(_activeDock));
            };

            _swapPanesButton = new Button
            {
                Content = WowUiVsTheme.CreateSwapPanesIcon(verticalAxis: false, size: 14),
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Swap Left / Right Panes (左右互换视图)"
            };
            AutomationProperties.SetAutomationId(_swapPanesButton, "WowUiSwapPanesButton");
            AutomationProperties.SetName(_swapPanesButton, "Swap Code and Preview Panes");
            _swapPanesButton.SetResourceReference(FrameworkElement.StyleProperty, "WowIconButtonStyle");
            _swapPanesButton.Click += (_, _) =>
            {
                if (_disposed) return;
                SwapPanesRequested?.Invoke(this, EventArgs.Empty);
            };
            layoutCluster.Children.Add(_swapPanesButton);

            var clusterSepRight = new Border
            {
                Width = 1,
                Height = 16,
                Margin = new Thickness(2, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            clusterSepRight.SetResourceReference(Border.BackgroundProperty, "WowBorder");
            layoutCluster.Children.Add(clusterSepRight);

            _closeButton = new Button
            {
                Content = WowUiVsTheme.CreateCloseIcon(12),
                ToolTip = "Close Live Preview (关闭预览视图)"
            };
            AutomationProperties.SetAutomationId(_closeButton, "WowUiClosePreviewButton");
            AutomationProperties.SetName(_closeButton, "Close Live Preview");
            _closeButton.SetResourceReference(FrameworkElement.StyleProperty, "WowCloseButtonStyle");
            _closeButton.Click += (_, _) =>
            {
                if (_disposed) return;
                CloseRequested?.Invoke(this, EventArgs.Empty);
            };
            layoutCluster.Children.Add(_closeButton);

            Grid.SetColumn(layoutCluster, 1);
            toolbarGrid.Children.Add(layoutCluster);

            var toolbarBorder = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = toolbarGrid
            };
            toolbarBorder.SetResourceReference(Border.BackgroundProperty, "WowBgToolbar");
            toolbarBorder.SetResourceReference(Border.BorderBrushProperty, "WowBorder");

            _modeBadgeText = new TextBlock
            {
                Text = "INIT",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(105, 177, 255))
            };
            _modeBadge = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(48, 22, 119, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(128, 22, 119, 255)),
                BorderThickness = new Thickness(1),
                Child = _modeBadgeText
            };
            toolbar.Children.Add(_modeBadge);

            _themeCombo = CreateCombo(new[] { "auto (VS)", "light", "dark", "compact", "dark-compact" }, 104);
            _themeCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_themeCombo);

            _primaryCombo = CreateCombo(new[] { "Default (#1677FF)", "#722ED1", "#52C41A", "#FA541C", "#EB2F96" }, 128);
            _primaryCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_primaryCombo);

            _viewportCombo = CreateCombo(new[] { "Auto Fit", "960x640", "1280x800", "768x1024", "390x844" }, 96);
            _viewportCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_viewportCombo);

            _scenarioCombo = CreateCombo(Array.Empty<string>(), 144);
            _scenarioCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_scenarioCombo);

            _inspectToggle = new ToggleButton
            {
                Content = "Inspect",
                Margin = new Thickness(2, 2, 4, 2),
                Height = 24
            };
            _inspectToggle.Checked += (_, _) => OnToolbarOptionsChanged();
            _inspectToggle.Unchecked += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_inspectToggle);

            _modeToggle = new ToggleButton
            {
                Content = "Static Only",
                Margin = new Thickness(0, 2, 4, 2),
                Height = 24
            };
            _modeToggle.Checked += (_, _) => OnToolbarOptionsChanged();
            _modeToggle.Unchecked += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_modeToggle);

            _rebuildButton = new Button
            {
                Content = "Rebuild",
                Margin = new Thickness(0, 2, 8, 2),
                Height = 24
            };
            _rebuildButton.Click += (_, _) => _ = TriggerRebuildAsync();
            toolbar.Children.Add(_rebuildButton);

            _metricsText = new TextBlock
            {
                Text = "--",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 4, 2),
                FontSize = 11
            };
            _metricsText.SetResourceReference(TextBlock.ForegroundProperty, "WowFgSecondary");
            toolbar.Children.Add(_metricsText);

            Grid.SetRow(toolbarBorder, 0);
            root.Children.Add(toolbarBorder);

            // Interactive preview stage
            var canvasOverlay = new Canvas();
            _frameImage = new Image
            {
                Stretch = Stretch.Fill,
                Focusable = true
            };
            RenderOptions.SetBitmapScalingMode(_frameImage, BitmapScalingMode.HighQuality);
            _frameImage.MouseMove += OnImageMouseMove;
            _frameImage.MouseLeftButtonDown += OnImageMouseDown;
            _frameImage.MouseLeftButtonUp += OnImageMouseUp;
            _frameImage.MouseLeave += (_, _) => _ = SendPointerAsync("leave", -1, -1);
            _frameImage.MouseWheel += OnImageMouseWheel;
            _frameImage.KeyDown += OnImageKeyDown;
            _frameImage.TextInput += OnImageTextInput;

            _inspectHudText = new TextBlock
            {
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11
            };
            _inspectHud = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(232, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(22, 119, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                Child = _inspectHudText
            };

            var surfaceHost = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(14)
            };
            var frameBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = _frameImage
            };
            frameBorder.SetResourceReference(Border.BorderBrushProperty, "WowBorder");
            surfaceHost.Children.Add(frameBorder);
            canvasOverlay.Children.Add(_inspectHud);
            surfaceHost.Children.Add(canvasOverlay);

            _scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = surfaceHost
            };
            _scroller.SetResourceReference(ScrollViewer.BackgroundProperty, "WowBgStage");
            _resizeDebounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _resizeDebounce.Tick += (_, _) =>
            {
                _resizeDebounce.Stop();
                if (_autoFitViewport && _started && !_disposed && SyncAutoFitViewportSize())
                {
                    _ = ApplyOptionsAsync();
                }
            };
            _scroller.SizeChanged += (_, _) =>
            {
                if (_autoFitViewport && _started && !_disposed)
                {
                    _resizeDebounce.Stop();
                    _resizeDebounce.Start();
                }
            };
            Grid.SetRow(_scroller, 1);
            root.Children.Add(_scroller);

            // Diagnostics list
            _diagnosticsList = new ListBox
            {
                MaxHeight = 110,
                Visibility = Visibility.Collapsed,
                BorderThickness = new Thickness(0, 1, 0, 0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11
            };
            _diagnosticsList.SetResourceReference(ListBox.BackgroundProperty, "WowDiagBg");
            _diagnosticsList.SetResourceReference(ListBox.ForegroundProperty, "WowDiagFg");
            _diagnosticsList.SetResourceReference(ListBox.BorderBrushProperty, "WowBorder");
            _diagnosticsList.SelectionChanged += (_, _) =>
            {
                if (_diagnosticsList.SelectedItem is WowUiPreviewDiagnostic diag && !string.IsNullOrEmpty(diag.FilePath))
                {
                    RevealSourceRequested?.Invoke(this, new WowUiPreviewSourceLocation
                    {
                        FilePath = diag.FilePath!,
                        Line = Math.Max(1, diag.Line),
                        Column = Math.Max(1, diag.Column),
                        EndLine = Math.Max(1, diag.Line),
                        EndColumn = Math.Max(1, diag.Column),
                        ElementSummary = diag.Code
                    });
                }
            };
            Grid.SetRow(_diagnosticsList, 2);
            root.Children.Add(_diagnosticsList);

            // Status bar
            _statusText = new TextBlock
            {
                Text = "Click Preview to start WowUI Live Preview",
                FontSize = 11,
                Margin = new Thickness(8, 3, 8, 3)
            };
            _statusText.SetResourceReference(TextBlock.ForegroundProperty, "WowStatusFg");
            var statusBorder = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Child = _statusText
            };
            statusBorder.SetResourceReference(Border.BackgroundProperty, "WowStatusBg");
            statusBorder.SetResourceReference(Border.BorderBrushProperty, "WowBorder");
            Grid.SetRow(statusBorder, 3);
            root.Children.Add(statusBorder);

            Content = root;

            _client.FrameReceived += OnClientFrameReceived;
            _client.StatusChanged += OnClientStatusChanged;
            _client.SourceRevealed += OnClientSourceRevealed;
        }

        private void OnClientFrameReceived(object? sender, WowUiPreviewFrame frame)
        {
            if (_disposed) return;
            _ = Dispatcher.BeginInvoke(new Action(() => ApplyFrame(frame)));
        }

        private void OnClientStatusChanged(object? sender, WowUiPreviewStatus status)
        {
            if (_disposed) return;
            _ = Dispatcher.BeginInvoke(new Action(() => ApplyStatus(status)));
        }

        private void OnClientSourceRevealed(object? sender, WowUiPreviewSourceLocation loc)
        {
            if (_disposed) return;
            _ = Dispatcher.BeginInvoke(new Action(() => RevealSourceRequested?.Invoke(this, loc)));
        }

        /// <summary>
        /// Synchronizes the toolbar split layout toggle indicators and swap arrow orientation with the active dock side.
        /// </summary>
        public void SetActiveDock(WowUiPreviewDock dock)
        {
            if (_disposed) return;
            _activeDock = dock;
            var isHorizontal = WowUiPreviewLayoutPreferences.IsHorizontalSplit(dock);

            _updatingControls = true;
            try
            {
                _splitVerticalButton.IsChecked = !isHorizontal;
                _splitHorizontalButton.IsChecked = isHorizontal;
                _swapPanesButton.Content = WowUiVsTheme.CreateSwapPanesIcon(verticalAxis: isHorizontal, size: 14);
                _swapPanesButton.ToolTip = isHorizontal
                    ? (dock == WowUiPreviewDock.Bottom
                        ? "Move Preview Above Code (上下互换：预览移至上方)"
                        : "Move Preview Below Code (上下互换：预览移至下方)")
                    : (dock == WowUiPreviewDock.Right
                        ? "Move Preview to Left of Code (左右互换：预览移至左侧)"
                        : "Move Preview to Right of Code (左右互换：预览移至右侧)");
            }
            finally
            {
                _updatingControls = false;
            }

            NotifyHostResized();
        }

        /// <summary>
        /// Schedules a debounced viewport measurement so <c>Auto Fit</c> tracks splitter drags and dock switches cleanly.
        /// </summary>
        public void NotifyHostResized()
        {
            if (!_autoFitViewport || !_started || _disposed) return;
            _resizeDebounce.Stop();
            _resizeDebounce.Start();
        }

        /// <summary>Captures current toolbar selections so reopening preview preserves user choices.</summary>
        public WowUiPreviewUiSnapshot CaptureUiState()
        {
            return new WowUiPreviewUiSnapshot
            {
                ThemeSelection = (_themeCombo.SelectedItem as string) ?? "auto (VS)",
                PrimarySelection = (_primaryCombo.SelectedItem as string) ?? "Default (#1677FF)",
                ViewportSelection = (_viewportCombo.SelectedItem as string) ?? "Auto Fit",
                InspectEnabled = _inspectToggle.IsChecked == true,
                StaticOnly = _modeToggle.IsChecked == true
            };
        }

        /// <summary>Restores toolbar selections before opening a document session.</summary>
        public void ApplyUiState(WowUiPreviewUiSnapshot? snapshot)
        {
            if (snapshot == null || _disposed) return;
            _updatingControls = true;
            try
            {
                SelectComboString(_themeCombo, snapshot.ThemeSelection);
                SelectComboString(_primaryCombo, snapshot.PrimarySelection);
                SelectComboString(_viewportCombo, snapshot.ViewportSelection);
                _inspectToggle.IsChecked = snapshot.InspectEnabled;
                _modeToggle.IsChecked = snapshot.StaticOnly;

                var themeSel = (_themeCombo.SelectedItem as string) ?? "auto (VS)";
                if (string.Equals(themeSel, "auto (VS)", StringComparison.OrdinalIgnoreCase))
                {
                    _followIdeTheme = true;
                    _options.Theme = _ideIsDark ? "dark" : "light";
                }
                else
                {
                    _followIdeTheme = false;
                    _options.Theme = themeSel;
                }

                var primarySel = (_primaryCombo.SelectedItem as string) ?? string.Empty;
                _options.PrimaryColor = primarySel.StartsWith("#", StringComparison.Ordinal) ? primarySel : null;

                var vpSel = (_viewportCombo.SelectedItem as string) ?? "Auto Fit";
                if (string.Equals(vpSel, "Auto Fit", StringComparison.OrdinalIgnoreCase))
                {
                    _autoFitViewport = true;
                }
                else
                {
                    _autoFitViewport = false;
                    var parts = vpSel.Split('x');
                    if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
                    {
                        _options.Width = w;
                        _options.Height = h;
                    }
                }

                _options.InspectEnabled = snapshot.InspectEnabled;
                _options.Mode = snapshot.StaticOnly ? "static" : "auto";
            }
            finally
            {
                _updatingControls = false;
            }
        }

        private static void SelectComboString(ComboBox combo, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            for (var i = 0; i < combo.Items.Count; i++)
            {
                if (string.Equals(combo.Items[i] as string, value, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
        }

        /// <summary>
        /// Updates the WPF chrome palette to match Visual Studio's active Dark / Light theme, and when
        /// <c>auto (VS)</c> is selected in the theme dropdown also updates the rendered WowUI component theme.
        /// </summary>
        public void ApplyIdeTheme(bool isDark, Color? editorBackground = null)
        {
            if (_disposed) return;
            _ideIsDark = isDark;
            WowUiVsTheme.UpdatePalette(_themeResources, isDark, editorBackground);

            if (_followIdeTheme)
            {
                var nextTheme = isDark ? "dark" : "light";
                if (!string.Equals(_options.Theme, nextTheme, StringComparison.Ordinal))
                {
                    _options.Theme = nextTheme;
                    if (_started)
                    {
                        _ = ApplyOptionsAsync();
                    }
                }
            }
        }

        private static ComboBox CreateCombo(string[] items, double width)
        {
            var cb = new ComboBox
            {
                Width = width,
                Height = 24,
                Margin = new Thickness(0, 2, 4, 2),
                FontSize = 11
            };
            for (var i = 0; i < items.Length; i++)
            {
                cb.Items.Add(items[i]);
            }
            if (items.Length > 0) cb.SelectedIndex = 0;
            return cb;
        }

        private float ResolveDpiScale()
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                var s = (float)dpi.DpiScaleX;
                if (s >= 1f && s <= 2.5f) return s;
            }
            catch
            {
                // Fallback to 1x when not yet attached to a Visual presentation source.
            }
            return 1f;
        }

        private bool SyncAutoFitViewportSize()
        {
            var availW = _scroller.ActualWidth > 48 ? (int)Math.Floor(_scroller.ActualWidth - 32) : 0;
            var availH = _scroller.ActualHeight > 48 ? (int)Math.Floor(_scroller.ActualHeight - 32) : 0;
            if (availW <= 0 || availH <= 0) return false;
            var targetW = Math.Max(220, Math.Min(2560, availW));
            var targetH = Math.Max(140, Math.Min(1600, availH));
            if (Math.Abs(targetW - _options.Width) < 4 && Math.Abs(targetH - _options.Height) < 4)
            {
                return false;
            }
            _options.Width = targetW;
            _options.Height = targetH;
            return true;
        }

        public async Task OpenDocumentAsync(string filePath, string source)
        {
            if (_disposed || string.IsNullOrWhiteSpace(filePath)) return;
            _filePath = filePath;
            _latestSource = source ?? string.Empty;
            _options.Scale = ResolveDpiScale();
            var syncedBeforeOpen = false;
            if (_autoFitViewport)
            {
                syncedBeforeOpen = SyncAutoFitViewportSize();
            }

            if (!_started)
            {
                _started = true;
                _statusText.Text = "Starting WowUI PreviewHost...";
                var init = await _client.StartAsync(filePath).ConfigureAwait(true);
                if (_disposed) return;
                if (init == null)
                {
                    _statusText.Text = "Unable to launch wowui-preview-host. Build tooling/WowUI.PreviewHost first.";
                    _started = false;
                    return;
                }
            }

            if (_autoFitViewport && !syncedBeforeOpen)
            {
                SyncAutoFitViewportSize();
            }

            var frame = await _client.OpenAsync(
                _sessionId,
                _filePath,
                _latestSource,
                Path.GetDirectoryName(_filePath),
                _options).ConfigureAwait(true);
            if (_disposed) return;
            if (frame != null)
            {
                ApplyFrame(frame);
            }

            if (_autoFitViewport && _scroller.ActualWidth <= 48)
            {
                _ = Dispatcher.BeginInvoke(
                    new Action(NotifyHostResized),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        public async Task UpdateDocumentAsync(string source, bool triggerRebuild)
        {
            if (_disposed || !_started || string.IsNullOrWhiteSpace(_filePath)) return;
            _latestSource = source ?? string.Empty;
            var frame = await _client.UpdateDocumentAsync(_sessionId, _filePath, _latestSource, triggerRebuild).ConfigureAwait(true);
            if (frame != null)
            {
                ApplyFrame(frame);
            }
        }

        private void OnToolbarOptionsChanged()
        {
            if (_updatingControls || !_started || _disposed) return;

            var themeSel = (_themeCombo.SelectedItem as string) ?? "auto (VS)";
            if (string.Equals(themeSel, "auto (VS)", StringComparison.OrdinalIgnoreCase))
            {
                _followIdeTheme = true;
                _options.Theme = _ideIsDark ? "dark" : "light";
            }
            else
            {
                _followIdeTheme = false;
                _options.Theme = themeSel;
            }
            var primarySel = (_primaryCombo.SelectedItem as string) ?? string.Empty;
            _options.PrimaryColor = primarySel.StartsWith("#", StringComparison.Ordinal) ? primarySel : null;

            var vpSel = (_viewportCombo.SelectedItem as string) ?? "Auto Fit";
            if (string.Equals(vpSel, "Auto Fit", StringComparison.OrdinalIgnoreCase))
            {
                _autoFitViewport = true;
                SyncAutoFitViewportSize();
            }
            else
            {
                _autoFitViewport = false;
                var parts = vpSel.Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
                {
                    _options.Width = w;
                    _options.Height = h;
                }
            }

            if (_scenarioCombo.SelectedItem is ScenarioItem item)
            {
                _options.ScenarioId = item.Id;
            }

            _options.InspectEnabled = _inspectToggle.IsChecked == true;
            _options.Mode = _modeToggle.IsChecked == true ? "static" : "auto";
            _options.Scale = ResolveDpiScale();
            if (!_options.InspectEnabled)
            {
                _inspectHud.Visibility = Visibility.Collapsed;
            }

            _ = ApplyOptionsAsync();
        }

        private async Task ApplyOptionsAsync()
        {
            var frame = await _client.SetOptionsAsync(_sessionId, _options).ConfigureAwait(true);
            if (frame != null)
            {
                ApplyFrame(frame);
            }
        }

        private async Task TriggerRebuildAsync()
        {
            if (!_started || _disposed) return;
            var frame = await _client.RebuildAsync(_sessionId).ConfigureAwait(true);
            if (frame != null)
            {
                ApplyFrame(frame);
            }
        }

        private void ApplyStatus(WowUiPreviewStatus status)
        {
            if (_disposed) return;
            _statusText.Text = status.Message;
            if (string.Equals(status.State, "building", StringComparison.OrdinalIgnoreCase))
            {
                _modeBadgeText.Text = "BUILDING";
                _modeBadge.Background = new SolidColorBrush(Color.FromArgb(48, 22, 119, 255));
                _modeBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(128, 22, 119, 255));
                _modeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(105, 177, 255));
            }
        }

        private void ApplyFrame(WowUiPreviewFrame frame)
        {
            if (_disposed) return;

            _logicalWidth = Math.Max(1, frame.LogicalWidth);
            _logicalHeight = Math.Max(1, frame.LogicalHeight);
            _frameImage.Width = _logicalWidth;
            _frameImage.Height = _logicalHeight;

            if (!string.IsNullOrEmpty(frame.PngBase64))
            {
                try
                {
                    var bytes = Convert.FromBase64String(frame.PngBase64);
                    using (var ms = new MemoryStream(bytes))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        _frameImage.Source = bmp;
                    }
                }
                catch
                {
                    // Ignore transient decode errors.
                }
            }

            if (string.Equals(frame.Mode, "live", StringComparison.OrdinalIgnoreCase))
            {
                _modeBadgeText.Text = "LIVE";
                _modeBadge.Background = new SolidColorBrush(Color.FromArgb(48, 82, 196, 26));
                _modeBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(128, 82, 196, 26));
                _modeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(115, 209, 61));
            }
            else if (string.Equals(frame.Mode, "hot-patched", StringComparison.OrdinalIgnoreCase))
            {
                _modeBadgeText.Text = "HOT PATCH";
                _modeBadge.Background = new SolidColorBrush(Color.FromArgb(48, 19, 194, 194));
                _modeBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(128, 19, 194, 194));
                _modeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(54, 207, 201));
            }
            else
            {
                _modeBadgeText.Text = "STATIC AST";
                _modeBadge.Background = new SolidColorBrush(Color.FromArgb(48, 250, 173, 20));
                _modeBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(128, 250, 173, 20));
                _modeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(255, 197, 61));
            }

            _metricsText.Text = $"{frame.RenderMs:0.0} ms · {frame.NodeCount} nodes";
            _statusText.Text = string.IsNullOrEmpty(frame.StatusMessage) ? frame.ComponentName : frame.StatusMessage;

            _frameImage.Cursor = frame.Cursor switch
            {
                "pointer" => Cursors.Hand,
                "text" => Cursors.IBeam,
                "crosshair" => Cursors.Cross,
                _ => Cursors.Arrow
            };

            if (frame.Scenarios != null)
            {
                _updatingControls = true;
                try
                {
                    _scenarioCombo.Items.Clear();
                    var selectedIdx = 0;
                    for (var i = 0; i < frame.Scenarios.Length; i++)
                    {
                        var sc = frame.Scenarios[i];
                        _scenarioCombo.Items.Add(new ScenarioItem(sc.Id, sc.Name));
                        if (string.Equals(sc.Id, frame.ActiveScenarioId, StringComparison.Ordinal))
                        {
                            selectedIdx = i;
                        }
                    }
                    if (_scenarioCombo.Items.Count > 0)
                    {
                        _scenarioCombo.SelectedIndex = selectedIdx;
                    }
                }
                finally
                {
                    _updatingControls = false;
                }
            }

            if (frame.InspectHighlight?.Box != null)
            {
                var b = frame.InspectHighlight.Box;
                var shortFile = Path.GetFileName(frame.InspectHighlight.FilePath ?? string.Empty);
                _inspectHudText.Text = $"{frame.InspectHighlight.ElementSummary}  {b.Width:0}x{b.Height:0}  {shortFile}:{frame.InspectHighlight.Line}";
                Canvas.SetLeft(_inspectHud, Math.Max(4, Math.Min(_logicalWidth - 200, b.X)));
                Canvas.SetTop(_inspectHud, b.Y > 28 ? b.Y - 26 : b.Y + b.Height + 6);
                _inspectHud.Visibility = Visibility.Visible;
            }
            else
            {
                _inspectHud.Visibility = Visibility.Collapsed;
            }

            _diagnosticsList.Items.Clear();
            if (frame.Diagnostics != null && frame.Diagnostics.Length > 0)
            {
                for (var i = 0; i < frame.Diagnostics.Length; i++)
                {
                    _diagnosticsList.Items.Add(frame.Diagnostics[i]);
                }
                _diagnosticsList.Visibility = Visibility.Visible;
            }
            else
            {
                _diagnosticsList.Visibility = Visibility.Collapsed;
            }
        }

        private void OnImageMouseMove(object sender, MouseEventArgs e)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastMoveSentUtc).TotalMilliseconds < 28) return;
            _lastMoveSentUtc = now;
            var pt = e.GetPosition(_frameImage);
            _ = SendPointerAsync("move", (float)pt.X, (float)pt.Y);
        }

        private void OnImageMouseDown(object sender, MouseButtonEventArgs e)
        {
            _frameImage.Focus();
            var pt = e.GetPosition(_frameImage);
            _ = SendPointerAsync("down", (float)pt.X, (float)pt.Y);
        }

        private void OnImageMouseUp(object sender, MouseButtonEventArgs e)
        {
            var pt = e.GetPosition(_frameImage);
            _ = SendPointerAsync("up", (float)pt.X, (float)pt.Y);
        }

        private void OnImageMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var pt = e.GetPosition(_frameImage);
            _ = _client.SendPointerEventAsync(_sessionId, "wheel", (float)pt.X, (float)pt.Y, 0f, -e.Delta / 2f);
            e.Handled = true;
        }

        private void OnImageKeyDown(object sender, KeyEventArgs e)
        {
            if (!_started || _disposed) return;
            var mods = Keyboard.Modifiers;
            _ = _client.SendKeyEventAsync(
                _sessionId,
                "keydown",
                e.Key.ToString(),
                null,
                (mods & ModifierKeys.Control) != 0,
                (mods & ModifierKeys.Shift) != 0,
                (mods & ModifierKeys.Alt) != 0,
                (mods & ModifierKeys.Windows) != 0);
        }

        private void OnImageTextInput(object sender, TextCompositionEventArgs e)
        {
            if (!_started || _disposed || string.IsNullOrEmpty(e.Text)) return;
            _ = _client.SendKeyEventAsync(_sessionId, "text", null, e.Text, false, false, false, false);
        }

        private Task SendPointerAsync(string kind, float x, float y)
        {
            if (!_started || _disposed) return Task.CompletedTask;
            return _client.SendPointerEventAsync(_sessionId, kind, x, y);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _resizeDebounce.Stop();
            _client.FrameReceived -= OnClientFrameReceived;
            _client.StatusChanged -= OnClientStatusChanged;
            _client.SourceRevealed -= OnClientSourceRevealed;

            var clientToShutdown = _client;
            var sessionId = _sessionId;
            var wasStarted = _started;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (wasStarted && clientToShutdown.IsRunning)
                    {
                        using (var cts = new System.Threading.CancellationTokenSource(300))
                        {
                            await clientToShutdown.CloseSessionAsync(sessionId, cts.Token).ConfigureAwait(false);
                        }
                        await clientToShutdown.ShutdownAsync().ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Best-effort non-blocking shutdown.
                }
                finally
                {
                    clientToShutdown.Dispose();
                }
            });
        }

        private sealed class ScenarioItem
        {
            public ScenarioItem(string id, string name)
            {
                Id = id;
                Name = name;
            }

            public string Id { get; }
            public string Name { get; }
            public override string ToString() => Name;
        }
    }
}
