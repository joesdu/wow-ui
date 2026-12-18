using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WowUI.VisualStudio
{
    /// <summary>
    /// Native WPF interactive preview surface hosted inside the Visual Studio <c>.wowui</c> editor split margin.
    /// Zero external UI runtime dependencies; renders lossless frames from <see cref="WowUiPreviewHostClient"/>
    /// and forwards pointer, wheel, keyboard, theme, viewport, scenario, and inspect interactions.
    /// </summary>
    public sealed class WowUiPreviewControl : UserControl, IDisposable
    {
        private readonly string _sessionId = "vs-" + Guid.NewGuid().ToString("N");
        private readonly WowUiPreviewHostClient _client = new WowUiPreviewHostClient();
        private readonly WowUiPreviewOptions _options = new WowUiPreviewOptions();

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
        private readonly Image _frameImage;
        private readonly Border _inspectHud;
        private readonly TextBlock _inspectHudText;
        private readonly ListBox _diagnosticsList;
        private readonly TextBlock _statusText;

        private string _filePath = string.Empty;
        private string _latestSource = string.Empty;
        private int _logicalWidth = 960;
        private int _logicalHeight = 640;
        private bool _updatingControls;
        private bool _started;
        private bool _disposed;
        private DateTime _lastMoveSentUtc = DateTime.MinValue;

        public event EventHandler<WowUiPreviewSourceLocation>? RevealSourceRequested;

        public WowUiPreviewControl()
        {
            Background = new SolidColorBrush(Color.FromRgb(30, 30, 30));
            Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 220));

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top toolbar
            var toolbar = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(6, 5, 6, 5)
            };
            var toolbarBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(37, 37, 38)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = toolbar
            };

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
                Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(Color.FromArgb(48, 22, 119, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(128, 22, 119, 255)),
                BorderThickness = new Thickness(1),
                Child = _modeBadgeText
            };
            toolbar.Children.Add(_modeBadge);

            _themeCombo = CreateCombo(new[] { "light", "dark", "compact", "dark-compact" }, 98);
            _themeCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_themeCombo);

            _primaryCombo = CreateCombo(new[] { "Default (#1677FF)", "#722ED1", "#52C41A", "#FA541C", "#EB2F96" }, 122);
            _primaryCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_primaryCombo);

            _viewportCombo = CreateCombo(new[] { "960x640", "1280x800", "768x1024", "390x844" }, 92);
            _viewportCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_viewportCombo);

            _scenarioCombo = CreateCombo(Array.Empty<string>(), 140);
            _scenarioCombo.SelectionChanged += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_scenarioCombo);

            _inspectToggle = new ToggleButton
            {
                Content = "Inspect",
                Margin = new Thickness(4, 0, 4, 0),
                Padding = new Thickness(8, 2, 8, 2),
                Height = 24
            };
            _inspectToggle.Checked += (_, _) => OnToolbarOptionsChanged();
            _inspectToggle.Unchecked += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_inspectToggle);

            _modeToggle = new ToggleButton
            {
                Content = "Static Only",
                Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(8, 2, 8, 2),
                Height = 24
            };
            _modeToggle.Checked += (_, _) => OnToolbarOptionsChanged();
            _modeToggle.Unchecked += (_, _) => OnToolbarOptionsChanged();
            toolbar.Children.Add(_modeToggle);

            _rebuildButton = new Button
            {
                Content = "Rebuild",
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(8, 2, 8, 2),
                Height = 24
            };
            _rebuildButton.Click += (_, _) => _ = TriggerRebuildAsync();
            toolbar.Children.Add(_rebuildButton);

            _metricsText = new TextBlock
            {
                Text = "--",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170))
            };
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
                BorderBrush = new SolidColorBrush(Color.FromRgb(70, 70, 70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = _frameImage
            };
            surfaceHost.Children.Add(frameBorder);
            canvasOverlay.Children.Add(_inspectHud);
            surfaceHost.Children.Add(canvasOverlay);

            var scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(24, 24, 24)),
                Content = surfaceHost
            };
            Grid.SetRow(scroller, 1);
            root.Children.Add(scroller);

            // Diagnostics list
            _diagnosticsList = new ListBox
            {
                MaxHeight = 110,
                Visibility = Visibility.Collapsed,
                Background = new SolidColorBrush(Color.FromRgb(30, 30, 30)),
                Foreground = new SolidColorBrush(Color.FromRgb(245, 194, 17)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11
            };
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
                Foreground = Brushes.White,
                Margin = new Thickness(8, 3, 8, 3)
            };
            var statusBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0, 122, 204)),
                Child = _statusText
            };
            Grid.SetRow(statusBorder, 3);
            root.Children.Add(statusBorder);

            Content = root;

            _client.FrameReceived += (_, frame) => { _ = Dispatcher.BeginInvoke(new Action(() => ApplyFrame(frame))); };
            _client.StatusChanged += (_, status) => { _ = Dispatcher.BeginInvoke(new Action(() => ApplyStatus(status))); };
            _client.SourceRevealed += (_, loc) => { _ = Dispatcher.BeginInvoke(new Action(() => RevealSourceRequested?.Invoke(this, loc))); };
        }

        private static ComboBox CreateCombo(string[] items, double width)
        {
            var cb = new ComboBox
            {
                Width = width,
                Height = 24,
                Margin = new Thickness(0, 0, 4, 0),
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

        public async Task OpenDocumentAsync(string filePath, string source)
        {
            if (_disposed || string.IsNullOrWhiteSpace(filePath)) return;
            _filePath = filePath;
            _latestSource = source ?? string.Empty;
            _options.Scale = ResolveDpiScale();

            if (!_started)
            {
                _started = true;
                _statusText.Text = "Starting WowUI PreviewHost...";
                var init = await _client.StartAsync(filePath).ConfigureAwait(true);
                if (init == null)
                {
                    _statusText.Text = "Unable to launch wowui-preview-host. Build tooling/WowUI.PreviewHost first.";
                    _started = false;
                    return;
                }
            }

            var frame = await _client.OpenAsync(
                _sessionId,
                _filePath,
                _latestSource,
                Path.GetDirectoryName(_filePath),
                _options).ConfigureAwait(true);
            if (frame != null)
            {
                ApplyFrame(frame);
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

            _options.Theme = (_themeCombo.SelectedItem as string) ?? "light";
            var primarySel = (_primaryCombo.SelectedItem as string) ?? string.Empty;
            _options.PrimaryColor = primarySel.StartsWith("#", StringComparison.Ordinal) ? primarySel : null;

            var vpSel = (_viewportCombo.SelectedItem as string) ?? "960x640";
            var parts = vpSel.Split('x');
            if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
            {
                _options.Width = w;
                _options.Height = h;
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
            _client.Dispose();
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
