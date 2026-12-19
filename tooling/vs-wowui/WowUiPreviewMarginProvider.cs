using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WowUI.VisualStudio
{
    /// <summary>
    /// Visual Studio MEF editor margin provider attaching the primary right-hand Live Preview split pane
    /// (and collapsed quick-open rail) to every <c>.wowui</c> editor tab.
    /// </summary>
    [Export(typeof(IWpfTextViewMarginProvider))]
    [Name(WowUiPreviewMargin.MarginName)]
    [Order(After = PredefinedMarginNames.RightControl)]
    [MarginContainer(PredefinedMarginNames.Right)]
    [ContentType(WowUiContentTypeDefinitions.ContentTypeName)]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    public sealed class WowUiPreviewMarginProvider : IWpfTextViewMarginProvider
    {
        private readonly ITextDocumentFactoryService _documentFactory;

        [ImportingConstructor]
        public WowUiPreviewMarginProvider(ITextDocumentFactoryService documentFactory)
        {
            _documentFactory = documentFactory;
        }

        public IWpfTextViewMargin? CreateMargin(IWpfTextViewHost wpfTextViewHost, IWpfTextViewMargin marginContainer)
        {
            if (wpfTextViewHost == null) return null;
            var coordinator = WowUiPreviewSplitCoordinator.GetOrCreate(wpfTextViewHost, _documentFactory);
            return coordinator.CreateSlotMargin(WowUiPreviewDock.Right);
        }
    }

    /// <summary>
    /// Visual Studio MEF editor margin provider hosting the WowUI Live Preview split pane below the code editor
    /// when switched to Top-Bottom horizontal split mode.
    /// </summary>
    [Export(typeof(IWpfTextViewMarginProvider))]
    [Name(WowUiPreviewMargin.BottomMarginName)]
    [Order(After = PredefinedMarginNames.BottomControl)]
    [MarginContainer(PredefinedMarginNames.Bottom)]
    [ContentType(WowUiContentTypeDefinitions.ContentTypeName)]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    public sealed class WowUiPreviewBottomMarginProvider : IWpfTextViewMarginProvider
    {
        private readonly ITextDocumentFactoryService _documentFactory;

        [ImportingConstructor]
        public WowUiPreviewBottomMarginProvider(ITextDocumentFactoryService documentFactory)
        {
            _documentFactory = documentFactory;
        }

        public IWpfTextViewMargin? CreateMargin(IWpfTextViewHost wpfTextViewHost, IWpfTextViewMargin marginContainer)
        {
            if (wpfTextViewHost == null) return null;
            var coordinator = WowUiPreviewSplitCoordinator.GetOrCreate(wpfTextViewHost, _documentFactory);
            return coordinator.CreateSlotMargin(WowUiPreviewDock.Bottom);
        }
    }

    /// <summary>
    /// Visual Studio MEF editor margin provider hosting the WowUI Live Preview split pane to the left of the code editor
    /// when panes are swapped in Side-by-Side vertical split mode.
    /// </summary>
    [Export(typeof(IWpfTextViewMarginProvider))]
    [Name(WowUiPreviewMargin.LeftMarginName)]
    [Order(Before = PredefinedMarginNames.LeftSelection)]
    [MarginContainer(PredefinedMarginNames.Left)]
    [ContentType(WowUiContentTypeDefinitions.ContentTypeName)]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    public sealed class WowUiPreviewLeftMarginProvider : IWpfTextViewMarginProvider
    {
        private readonly ITextDocumentFactoryService _documentFactory;

        [ImportingConstructor]
        public WowUiPreviewLeftMarginProvider(ITextDocumentFactoryService documentFactory)
        {
            _documentFactory = documentFactory;
        }

        public IWpfTextViewMargin? CreateMargin(IWpfTextViewHost wpfTextViewHost, IWpfTextViewMargin marginContainer)
        {
            if (wpfTextViewHost == null) return null;
            var coordinator = WowUiPreviewSplitCoordinator.GetOrCreate(wpfTextViewHost, _documentFactory);
            return coordinator.CreateSlotMargin(WowUiPreviewDock.Left);
        }
    }

    /// <summary>
    /// Visual Studio MEF editor margin provider hosting the WowUI Live Preview split pane above the code editor
    /// when panes are swapped in Top-Bottom horizontal split mode.
    /// </summary>
    [Export(typeof(IWpfTextViewMarginProvider))]
    [Name(WowUiPreviewMargin.TopMarginName)]
    [Order(Before = "OuterTextViewTopBoundaryMargin")]
    [MarginContainer(PredefinedMarginNames.Top)]
    [ContentType(WowUiContentTypeDefinitions.ContentTypeName)]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    public sealed class WowUiPreviewTopMarginProvider : IWpfTextViewMarginProvider
    {
        private readonly ITextDocumentFactoryService _documentFactory;

        [ImportingConstructor]
        public WowUiPreviewTopMarginProvider(ITextDocumentFactoryService documentFactory)
        {
            _documentFactory = documentFactory;
        }

        public IWpfTextViewMargin? CreateMargin(IWpfTextViewHost wpfTextViewHost, IWpfTextViewMargin marginContainer)
        {
            if (wpfTextViewHost == null) return null;
            var coordinator = WowUiPreviewSplitCoordinator.GetOrCreate(wpfTextViewHost, _documentFactory);
            return coordinator.CreateSlotMargin(WowUiPreviewDock.Top);
        }
    }

    /// <summary>
    /// Per-editor-tab coordinator that owns a single <see cref="WowUiPreviewControl"/> instance and seamlessly
    /// docks, resizes, swaps, and closes it across the four Visual Studio margin slots (Right, Bottom, Left, Top).
    /// </summary>
    internal sealed class WowUiPreviewSplitCoordinator : IDisposable
    {
        private const double EditorHorizontalChromeAllowance = 72.0;
        private const double EditorVerticalChromeAllowance = 28.0;

        private readonly IWpfTextViewHost _textViewHost;
        private readonly IWpfTextView _textView;
        private readonly FrameworkElement? _hostControl;
        private readonly ITextDocument? _textDocument;
        private readonly ResourceDictionary _marginThemeResources;
        private readonly DispatcherTimer _debounceTimer;
        private readonly Dictionary<WowUiPreviewDock, WowUiPreviewMargin> _slots = new Dictionary<WowUiPreviewDock, WowUiPreviewMargin>();
        private readonly WowUiPreviewLayoutState _layoutState;

        private WowUiPreviewControl? _previewControl;
        private WowUiPreviewUiSnapshot? _savedUiState;
        private WowUiPreviewDock _activeDock;
        private int _lastSentSnapshotVersion = -1;
        private bool _isExpanded;
        private bool _isDragging;
        private bool _disposed;

        private WowUiPreviewSplitCoordinator(IWpfTextViewHost textViewHost, ITextDocumentFactoryService documentFactory)
        {
            _textViewHost = textViewHost;
            _textView = textViewHost.TextView;
            _hostControl = textViewHost.HostControl;
            documentFactory.TryGetTextDocument(_textView.TextDataModel.DocumentBuffer, out _textDocument);

            var isDark = WowUiVsTheme.IsDarkBrush(_textView.Background, out var editorBg);
            _marginThemeResources = WowUiVsTheme.CreateResourceDictionary(isDark, editorBg);

            _layoutState = WowUiPreviewLayoutPreferences.Load();
            _activeDock = _layoutState.Dock;

            _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _debounceTimer.Tick += (_, _) =>
            {
                _debounceTimer.Stop();
                if (_isExpanded && _previewControl != null && !_disposed)
                {
                    var snapshot = _textView.TextBuffer.CurrentSnapshot;
                    if (snapshot.Version.VersionNumber == _lastSentSnapshotVersion) return;
                    _lastSentSnapshotVersion = snapshot.Version.VersionNumber;
                    _ = _previewControl.UpdateDocumentAsync(snapshot.GetText(), triggerRebuild: false);
                }
            };

            _textView.TextBuffer.Changed += OnTextBufferChanged;
            _textView.BackgroundBrushChanged += OnEditorBackgroundBrushChanged;
            if (_textDocument != null)
            {
                _textDocument.FileActionOccurred += OnDocumentFileActionOccurred;
            }
            if (_hostControl != null)
            {
                _hostControl.SizeChanged += OnHostControlSizeChanged;
            }
            _textViewHost.Closed += OnTextViewHostClosed;
        }

        public static WowUiPreviewSplitCoordinator GetOrCreate(
            IWpfTextViewHost textViewHost,
            ITextDocumentFactoryService documentFactory)
        {
            return textViewHost.TextView.Properties.GetOrCreateSingletonProperty(
                typeof(WowUiPreviewSplitCoordinator),
                () => new WowUiPreviewSplitCoordinator(textViewHost, documentFactory));
        }

        public ResourceDictionary MarginThemeResources => _marginThemeResources;
        public bool IsExpanded => _isExpanded;
        public WowUiPreviewDock ActiveDock => _activeDock;
        public WowUiPreviewControl? PreviewControl => _previewControl;

        public WowUiPreviewMargin CreateSlotMargin(WowUiPreviewDock dock)
        {
            var slot = new WowUiPreviewMargin(this, dock);
            _slots[dock] = slot;
            if (dock == WowUiPreviewDock.Right && !_isExpanded)
            {
                slot.ShowCollapsedRail();
            }
            else
            {
                slot.CollapseCompletely();
            }
            return slot;
        }

        public void UnregisterSlot(WowUiPreviewDock dock)
        {
            _slots.Remove(dock);
            if (_slots.Count == 0)
            {
                Dispose();
            }
        }

        public void OpenPreview(WowUiPreviewDock? requestedDock = null)
        {
            if (_disposed) return;

            var targetDock = ResolveAvailableDock(requestedDock ?? _layoutState.Dock);
            if (_isExpanded && _previewControl != null)
            {
                SwitchDock(targetDock);
                return;
            }

            _activeDock = targetDock;
            _layoutState.Dock = targetDock;
            _isExpanded = true;

            if (_previewControl == null)
            {
                var isDark = WowUiVsTheme.IsDarkBrush(_textView.Background, out var editorBg);
                _previewControl = new WowUiPreviewControl(isDark, editorBg);
                _previewControl.ApplyUiState(_savedUiState);
                _previewControl.RevealSourceRequested += OnRevealSourceRequested;
                _previewControl.DockChangeRequested += OnDockChangeRequested;
                _previewControl.SwapPanesRequested += OnSwapPanesRequested;
                _previewControl.CloseRequested += OnCloseRequested;
            }

            ActivateSlot(targetDock, _previewControl);
            _previewControl.SetActiveDock(targetDock);
            WowUiPreviewLayoutPreferences.Save(_layoutState);

            var filePath = _textDocument?.FilePath ?? string.Empty;
            var snapshot = _textView.TextBuffer.CurrentSnapshot;
            _lastSentSnapshotVersion = snapshot.Version.VersionNumber;
            var source = snapshot.GetText();
            if (!string.IsNullOrWhiteSpace(filePath))
            {
                _ = _previewControl.OpenDocumentAsync(filePath, source);
            }
        }

        public void SwitchDock(WowUiPreviewDock targetDock)
        {
            if (_disposed) return;

            var resolved = ResolveAvailableDock(targetDock);
            if (!_isExpanded || _previewControl == null)
            {
                OpenPreview(resolved);
                return;
            }

            if (_activeDock == resolved) return;

            var previousSlot = GetSlot(_activeDock);
            previousSlot?.DetachPreview();
            previousSlot?.CollapseCompletely();

            _activeDock = resolved;
            _layoutState.Dock = resolved;

            ActivateSlot(resolved, _previewControl);
            _previewControl.SetActiveDock(resolved);
            WowUiPreviewLayoutPreferences.Save(_layoutState);
        }

        public void SwapPanes()
        {
            if (_disposed) return;
            SwitchDock(WowUiPreviewLayoutPreferences.SwapDock(_activeDock));
        }

        public void ClosePreview()
        {
            if (_disposed || !_isExpanded) return;

            _isExpanded = false;
            _isDragging = false;
            _debounceTimer.Stop();

            if (_previewControl != null)
            {
                _savedUiState = _previewControl.CaptureUiState();
            }

            foreach (var slot in _slots.Values)
            {
                slot.DetachPreview();
                slot.CollapseCompletely();
            }

            var rightSlot = GetSlot(WowUiPreviewDock.Right);
            rightSlot?.ShowCollapsedRail();

            if (_previewControl != null)
            {
                var toDispose = _previewControl;
                _previewControl = null;
                toDispose.RevealSourceRequested -= OnRevealSourceRequested;
                toDispose.DockChangeRequested -= OnDockChangeRequested;
                toDispose.SwapPanesRequested -= OnSwapPanesRequested;
                toDispose.CloseRequested -= OnCloseRequested;
                toDispose.Dispose();
            }

            try
            {
                _textView.VisualElement.Focus();
            }
            catch
            {
                // Ignore focus restoration failures during host teardown.
            }
        }

        public bool TryGetHostMousePosition(out Point position)
        {
            if (_hostControl != null && _hostControl.IsVisible)
            {
                try
                {
                    position = Mouse.GetPosition(_hostControl);
                    return true;
                }
                catch
                {
                    // Fall back to Thumb delta if input device is unavailable (for example in headless tests).
                }
            }

            position = default;
            return false;
        }

        public void SetDragging(bool isDragging)
        {
            _isDragging = isDragging;
            _previewControl?.SetHostDragging(isDragging);
        }

        public void ApplyDraggedSize(WowUiPreviewDock dock, double startSize, double deltaX, double deltaY)
        {
            if (_disposed || !_isExpanded || dock != _activeDock) return;
            var slot = GetSlot(dock);
            if (slot == null) return;

            var totalHostSize = GetUsableHostDimension(dock);
            var clamped = WowUiPreviewLayoutPreferences.ComputeDraggedSize(
                dock,
                startSize,
                deltaX,
                deltaY,
                totalHostSize);

            slot.SetPreviewSize(clamped);
            WowUiPreviewLayoutPreferences.RecordSize(_layoutState, dock, clamped, totalHostSize);
        }

        public void ResetSplitToHalf(WowUiPreviewDock dock)
        {
            if (_disposed || !_isExpanded || dock != _activeDock) return;
            var slot = GetSlot(dock);
            if (slot == null) return;

            if (WowUiPreviewLayoutPreferences.IsHorizontalSplit(dock))
            {
                _layoutState.VerticalRatio = 0.50;
            }
            else
            {
                _layoutState.HorizontalRatio = 0.50;
            }

            var totalHostSize = GetUsableHostDimension(dock);
            var newSize = WowUiPreviewLayoutPreferences.ComputeSizeFromState(_layoutState, dock, totalHostSize);
            slot.SetPreviewSize(newSize);
            WowUiPreviewLayoutPreferences.RecordSize(_layoutState, dock, newSize, totalHostSize);
            WowUiPreviewLayoutPreferences.Save(_layoutState);
            _previewControl?.NotifyHostResized();
        }

        public void CommitCurrentSize()
        {
            if (_disposed || !_isExpanded) return;
            WowUiPreviewLayoutPreferences.Save(_layoutState);
            _previewControl?.NotifyHostResized();
        }

        private WowUiPreviewDock ResolveAvailableDock(WowUiPreviewDock preferred)
        {
            if (_slots.ContainsKey(preferred)) return preferred;
            if (_slots.ContainsKey(WowUiPreviewDock.Right)) return WowUiPreviewDock.Right;
            foreach (var key in _slots.Keys)
            {
                return key;
            }
            return preferred;
        }

        private WowUiPreviewMargin? GetSlot(WowUiPreviewDock dock)
            => _slots.TryGetValue(dock, out var slot) ? slot : null;

        private void ActivateSlot(WowUiPreviewDock targetDock, WowUiPreviewControl previewControl)
        {
            foreach (var kv in _slots)
            {
                if (kv.Key != targetDock)
                {
                    kv.Value.DetachPreview();
                    kv.Value.CollapseCompletely();
                }
            }

            var targetSlot = GetSlot(targetDock);
            if (targetSlot == null) return;

            var totalHostSize = GetUsableHostDimension(targetDock);
            var size = WowUiPreviewLayoutPreferences.ComputeSizeFromState(_layoutState, targetDock, totalHostSize);
            targetSlot.ActivatePreview(previewControl, size);
        }

        private double GetUsableHostDimension(WowUiPreviewDock dock)
        {
            var activeSlot = GetSlot(_activeDock);
            if (WowUiPreviewLayoutPreferences.IsHorizontalSplit(dock))
            {
                if (_hostControl != null && _hostControl.ActualHeight > 120.0)
                {
                    return Math.Max(160.0, _hostControl.ActualHeight - EditorVerticalChromeAllowance);
                }
                var activeH = activeSlot != null && WowUiPreviewLayoutPreferences.IsHorizontalSplit(_activeDock)
                    ? activeSlot.CurrentPreviewSize
                    : 0.0;
                return Math.Max(0.0, _textView.ViewportHeight + activeH);
            }
            else
            {
                if (_hostControl != null && _hostControl.ActualWidth > 160.0)
                {
                    return Math.Max(240.0, _hostControl.ActualWidth - EditorHorizontalChromeAllowance);
                }
                var activeW = activeSlot != null && WowUiPreviewLayoutPreferences.IsVerticalSplit(_activeDock)
                    ? activeSlot.CurrentPreviewSize
                    : 0.0;
                return Math.Max(0.0, _textView.ViewportWidth + activeW);
            }
        }

        private void OnHostControlSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_disposed || !_isExpanded || _isDragging) return;
            var slot = GetSlot(_activeDock);
            if (slot == null) return;

            var totalHostSize = GetUsableHostDimension(_activeDock);
            if (totalHostSize <= 0.0) return;

            var desired = WowUiPreviewLayoutPreferences.ComputeSizeFromState(_layoutState, _activeDock, totalHostSize);
            if (Math.Abs(desired - slot.CurrentPreviewSize) >= 4.0)
            {
                slot.SetPreviewSize(desired);
            }
        }

        private void OnEditorBackgroundBrushChanged(object? sender, BackgroundBrushChangedEventArgs e)
        {
            if (_disposed) return;
            var isDark = WowUiVsTheme.IsDarkBrush(e.NewBackgroundBrush ?? _textView.Background, out var editorBg);
            WowUiVsTheme.UpdatePalette(_marginThemeResources, isDark, editorBg);
            _previewControl?.ApplyIdeTheme(isDark, editorBg);
        }

        private void OnTextBufferChanged(object sender, TextContentChangedEventArgs e)
        {
            if (!_isExpanded || _disposed) return;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        private void OnDocumentFileActionOccurred(object sender, TextDocumentFileActionEventArgs e)
        {
            if (!_isExpanded || _previewControl == null || _disposed) return;
            if ((e.FileActionType & FileActionTypes.ContentSavedToDisk) != 0)
            {
                _debounceTimer.Stop();
                var snapshot = _textView.TextBuffer.CurrentSnapshot;
                _lastSentSnapshotVersion = snapshot.Version.VersionNumber;
                _ = _previewControl.UpdateDocumentAsync(snapshot.GetText(), triggerRebuild: true);
            }
        }

        private void OnDockChangeRequested(object? sender, WowUiPreviewDock targetDock)
            => SwitchDock(targetDock);

        private void OnSwapPanesRequested(object? sender, EventArgs e)
            => SwapPanes();

        private void OnCloseRequested(object? sender, EventArgs e)
            => ClosePreview();

        private void OnRevealSourceRequested(object? sender, WowUiPreviewSourceLocation location)
        {
            if (_disposed || location == null) return;
            var currentPath = _textDocument?.FilePath;
            if (!string.IsNullOrEmpty(currentPath) &&
                !string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(location.FilePath), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var snapshot = _textView.TextBuffer.CurrentSnapshot;
            var lineIdx = Math.Max(0, Math.Min(snapshot.LineCount - 1, location.Line - 1));
            var line = snapshot.GetLineFromLineNumber(lineIdx);
            var colOffset = Math.Max(0, Math.Min(line.Length, location.Column - 1));
            var startPoint = new SnapshotPoint(snapshot, line.Start.Position + colOffset);

            var endLineIdx = Math.Max(lineIdx, Math.Min(snapshot.LineCount - 1, location.EndLine - 1));
            var endLine = snapshot.GetLineFromLineNumber(endLineIdx);
            var endColOffset = Math.Max(0, Math.Min(endLine.Length, location.EndColumn - 1));
            var endPoint = new SnapshotPoint(snapshot, Math.Max(startPoint.Position, endLine.Start.Position + endColOffset));

            var span = new SnapshotSpan(startPoint, endPoint);
            _textView.Caret.MoveTo(startPoint);
            _textView.Selection.Select(span, isReversed: false);
            _textView.ViewScroller.EnsureSpanVisible(span, EnsureSpanVisibleOptions.AlwaysCenter);
            _textView.VisualElement.Focus();
        }

        private void OnTextViewHostClosed(object? sender, EventArgs e)
            => Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _isExpanded = false;
            _debounceTimer.Stop();

            _textView.TextBuffer.Changed -= OnTextBufferChanged;
            _textView.BackgroundBrushChanged -= OnEditorBackgroundBrushChanged;
            if (_textDocument != null)
            {
                _textDocument.FileActionOccurred -= OnDocumentFileActionOccurred;
            }
            if (_hostControl != null)
            {
                _hostControl.SizeChanged -= OnHostControlSizeChanged;
            }
            _textViewHost.Closed -= OnTextViewHostClosed;

            foreach (var slot in _slots.Values)
            {
                slot.DetachPreview();
            }
            _slots.Clear();

            if (_previewControl != null)
            {
                var toDispose = _previewControl;
                _previewControl = null;
                toDispose.RevealSourceRequested -= OnRevealSourceRequested;
                toDispose.DockChangeRequested -= OnDockChangeRequested;
                toDispose.SwapPanesRequested -= OnSwapPanesRequested;
                toDispose.CloseRequested -= OnCloseRequested;
                toDispose.Dispose();
            }
        }
    }

    /// <summary>
    /// Resizable Visual Studio editor margin slot for one dock side (Right, Bottom, Left, or Top)
    /// coordinated by <see cref="WowUiPreviewSplitCoordinator"/>.
    /// </summary>
    internal sealed class WowUiPreviewMargin : IWpfTextViewMargin
    {
        public const string MarginName = "WowUiLivePreviewMargin";
        public const string BottomMarginName = "WowUiLivePreviewBottomMargin";
        public const string LeftMarginName = "WowUiLivePreviewLeftMargin";
        public const string TopMarginName = "WowUiLivePreviewTopMargin";

        private readonly WowUiPreviewSplitCoordinator _coordinator;
        private readonly WowUiPreviewDock _dock;
        private readonly string _marginName;
        private readonly Grid _rootGrid;
        private readonly Border? _collapsedRail;
        private readonly Thumb _splitterThumb;
        private readonly Border _previewContainer;

        private double _currentPreviewSize;
        private double _dragStartSize;
        private Point _dragStartHostPos;
        private double _dragAccumulatedX;
        private double _dragAccumulatedY;
        private bool _useHostCoordinates;
        private bool _isDragging;
        private bool _disposed;

        public WowUiPreviewMargin(WowUiPreviewSplitCoordinator coordinator, WowUiPreviewDock dock)
        {
            _coordinator = coordinator;
            _dock = dock;
            _marginName = GetMarginNameForDock(dock);

            var isHorizontal = WowUiPreviewLayoutPreferences.IsHorizontalSplit(dock);

            _rootGrid = new Grid
            {
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = isHorizontal ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
                VerticalAlignment = isHorizontal ? VerticalAlignment.Top : VerticalAlignment.Stretch
            };
            _rootGrid.Resources.MergedDictionaries.Add(_coordinator.MarginThemeResources);
            _rootGrid.SetResourceReference(Grid.BackgroundProperty, "WowBgToolbar");

            _splitterThumb = new Thumb
            {
                Visibility = Visibility.Collapsed,
                ToolTip = isHorizontal
                    ? "Drag to resize preview height · Double-click to reset 50/50 (拖动调整高度，双击重置 50/50)"
                    : "Drag to resize preview width · Double-click to reset 50/50 (拖动调整宽度，双击重置 50/50)"
            };
            AutomationProperties.SetAutomationId(_splitterThumb, "WowUiPreviewSplitter" + dock);
            AutomationProperties.SetName(_splitterThumb, isHorizontal ? "WowUI Preview Height Splitter" : "WowUI Preview Width Splitter");
            _splitterThumb.SetResourceReference(
                FrameworkElement.StyleProperty,
                isHorizontal ? "WowHorizontalSplitterThumbStyle" : "WowVerticalSplitterThumbStyle");
            _splitterThumb.PreviewMouseLeftButtonDown += OnSplitterPreviewMouseLeftButtonDown;
            _splitterThumb.DragStarted += OnSplitterDragStarted;
            _splitterThumb.DragDelta += OnSplitterDragDelta;
            _splitterThumb.DragCompleted += OnSplitterDragCompleted;

            _previewContainer = new Border
            {
                Visibility = Visibility.Collapsed,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            _previewContainer.SetResourceReference(Border.BackgroundProperty, "WowBgBase");

            if (dock == WowUiPreviewDock.Right)
            {
                _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                _collapsedRail = BuildCollapsedRail();
                Grid.SetColumn(_collapsedRail, 0);
                _rootGrid.Children.Add(_collapsedRail);

                Grid.SetColumn(_splitterThumb, 1);
                _rootGrid.Children.Add(_splitterThumb);

                Grid.SetColumn(_previewContainer, 2);
                _rootGrid.Children.Add(_previewContainer);
            }
            else if (dock == WowUiPreviewDock.Left)
            {
                _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Grid.SetColumn(_previewContainer, 0);
                _rootGrid.Children.Add(_previewContainer);

                Grid.SetColumn(_splitterThumb, 1);
                _rootGrid.Children.Add(_splitterThumb);
            }
            else if (dock == WowUiPreviewDock.Bottom)
            {
                _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                Grid.SetRow(_splitterThumb, 0);
                _rootGrid.Children.Add(_splitterThumb);

                Grid.SetRow(_previewContainer, 1);
                _rootGrid.Children.Add(_previewContainer);
            }
            else // Top
            {
                _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                Grid.SetRow(_previewContainer, 0);
                _rootGrid.Children.Add(_previewContainer);

                Grid.SetRow(_splitterThumb, 1);
                _rootGrid.Children.Add(_splitterThumb);
            }
        }

        public static string GetMarginNameForDock(WowUiPreviewDock dock)
        {
            return dock switch
            {
                WowUiPreviewDock.Right => MarginName,
                WowUiPreviewDock.Bottom => BottomMarginName,
                WowUiPreviewDock.Left => LeftMarginName,
                WowUiPreviewDock.Top => TopMarginName,
                _ => MarginName
            };
        }

        public FrameworkElement VisualElement => _rootGrid;
        public bool Enabled => !_disposed;
        public double CurrentPreviewSize => _currentPreviewSize;

        public double MarginSize
        {
            get
            {
                if (_rootGrid.Visibility != Visibility.Visible) return 0.0;
                return WowUiPreviewLayoutPreferences.IsHorizontalSplit(_dock)
                    ? _rootGrid.ActualHeight
                    : _rootGrid.ActualWidth;
            }
        }

        public ITextViewMargin? GetTextViewMargin(string marginName)
            => string.Equals(marginName, _marginName, StringComparison.OrdinalIgnoreCase) ? this : null;

        public void ShowCollapsedRail()
        {
            if (_disposed || _collapsedRail == null) return;
            _previewContainer.Child = null;
            _previewContainer.Visibility = Visibility.Collapsed;
            _previewContainer.Width = 0;
            _splitterThumb.Visibility = Visibility.Collapsed;
            _currentPreviewSize = 0;
            _collapsedRail.Visibility = Visibility.Visible;
            _rootGrid.Visibility = Visibility.Visible;
        }

        public void CollapseCompletely()
        {
            if (_disposed) return;
            if (_collapsedRail != null)
            {
                _collapsedRail.Visibility = Visibility.Collapsed;
            }
            _splitterThumb.Visibility = Visibility.Collapsed;
            _previewContainer.Visibility = Visibility.Collapsed;
            if (WowUiPreviewLayoutPreferences.IsHorizontalSplit(_dock))
            {
                _previewContainer.Height = 0;
            }
            else
            {
                _previewContainer.Width = 0;
            }
            _currentPreviewSize = 0;
            _rootGrid.Visibility = Visibility.Collapsed;
        }

        public void ActivatePreview(WowUiPreviewControl previewControl, double size)
        {
            if (_disposed) return;
            if (_collapsedRail != null)
            {
                _collapsedRail.Visibility = Visibility.Collapsed;
            }
            _previewContainer.Child = previewControl;
            SetPreviewSize(size);
            _splitterThumb.Visibility = Visibility.Visible;
            _previewContainer.Visibility = Visibility.Visible;
            _rootGrid.Visibility = Visibility.Visible;
        }

        public void DetachPreview()
        {
            _previewContainer.Child = null;
        }

        public void SetPreviewSize(double size)
        {
            var sanitized = Math.Max(0.0, Math.Round(size));
            _currentPreviewSize = sanitized;
            if (WowUiPreviewLayoutPreferences.IsHorizontalSplit(_dock))
            {
                _previewContainer.Width = double.NaN;
                _previewContainer.Height = sanitized;
            }
            else
            {
                _previewContainer.Height = double.NaN;
                _previewContainer.Width = sanitized;
            }
        }

        private Border BuildCollapsedRail()
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(1, 6, 1, 6)
            };

            var openLabel = new TextBlock
            {
                Text = "Preview",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                LayoutTransform = new RotateTransform(90),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var openBtn = new Button
            {
                Content = openLabel,
                Width = 22,
                Height = 62,
                Padding = new Thickness(0, 4, 0, 4),
                Margin = new Thickness(0, 0, 0, 4),
                ToolTip = "Open WowUI Live Preview (打开实时预览，记住上次分屏位置)"
            };
            AutomationProperties.SetAutomationId(openBtn, "WowUiPreviewOpenButton");
            AutomationProperties.SetName(openBtn, "Open WowUI Live Preview");
            openBtn.SetResourceReference(FrameworkElement.StyleProperty, "WowRailButtonStyle");
            openBtn.Click += (_, _) => _coordinator.OpenPreview();
            stack.Children.Add(openBtn);

            var divider = new Border
            {
                Height = 1,
                Width = 16,
                Margin = new Thickness(0, 2, 0, 4)
            };
            divider.SetResourceReference(Border.BackgroundProperty, "WowBorder");
            stack.Children.Add(divider);

            var rightQuickBtn = new Button
            {
                Content = WowUiVsTheme.CreateSplitVerticalIcon(13),
                Width = 22,
                Height = 22,
                Margin = new Thickness(0, 0, 0, 2),
                ToolTip = "Open Side-by-Side Preview (左右分屏预览)"
            };
            AutomationProperties.SetAutomationId(rightQuickBtn, "WowUiPreviewQuickRightButton");
            AutomationProperties.SetName(rightQuickBtn, "Open Side-by-Side Preview");
            rightQuickBtn.SetResourceReference(FrameworkElement.StyleProperty, "WowIconButtonStyle");
            rightQuickBtn.Click += (_, _) => _coordinator.OpenPreview(WowUiPreviewDock.Right);
            stack.Children.Add(rightQuickBtn);

            var bottomQuickBtn = new Button
            {
                Content = WowUiVsTheme.CreateSplitHorizontalIcon(13),
                Width = 22,
                Height = 22,
                ToolTip = "Open Top-Bottom Preview (上下分屏预览)"
            };
            AutomationProperties.SetAutomationId(bottomQuickBtn, "WowUiPreviewQuickBottomButton");
            AutomationProperties.SetName(bottomQuickBtn, "Open Top-Bottom Preview");
            bottomQuickBtn.SetResourceReference(FrameworkElement.StyleProperty, "WowIconButtonStyle");
            bottomQuickBtn.Click += (_, _) => _coordinator.OpenPreview(WowUiPreviewDock.Bottom);
            stack.Children.Add(bottomQuickBtn);

            var contextMenu = new ContextMenu();
            contextMenu.Items.Add(CreateDockMenuItem("Open Preview on Right (右侧分屏)", WowUiPreviewDock.Right));
            contextMenu.Items.Add(CreateDockMenuItem("Open Preview on Bottom (底部分屏)", WowUiPreviewDock.Bottom));
            contextMenu.Items.Add(CreateDockMenuItem("Open Preview on Left (左侧分屏)", WowUiPreviewDock.Left));
            contextMenu.Items.Add(CreateDockMenuItem("Open Preview on Top (顶部分屏)", WowUiPreviewDock.Top));

            var rail = new Border
            {
                Width = 26,
                BorderThickness = new Thickness(1, 0, 0, 0),
                Child = stack,
                ContextMenu = contextMenu
            };
            rail.SetResourceReference(Border.BackgroundProperty, "WowBgToolbar");
            rail.SetResourceReference(Border.BorderBrushProperty, "WowBorder");
            return rail;
        }

        private MenuItem CreateDockMenuItem(string header, WowUiPreviewDock dock)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => _coordinator.OpenPreview(dock);
            return item;
        }

        private void OnSplitterPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                e.Handled = true;
                _coordinator.ResetSplitToHalf(_dock);
            }
        }

        private void OnSplitterDragStarted(object sender, DragStartedEventArgs e)
        {
            _isDragging = true;
            _dragStartSize = _currentPreviewSize;
            _dragAccumulatedX = 0.0;
            _dragAccumulatedY = 0.0;
            _useHostCoordinates = _coordinator.TryGetHostMousePosition(out _dragStartHostPos);
            _coordinator.SetDragging(true);
        }

        private void OnSplitterDragDelta(object sender, DragDeltaEventArgs e)
        {
            if (!_isDragging) return;

            double dx;
            double dy;
            if (_useHostCoordinates && _coordinator.TryGetHostMousePosition(out var currentPos))
            {
                dx = currentPos.X - _dragStartHostPos.X;
                dy = currentPos.Y - _dragStartHostPos.Y;
            }
            else
            {
                _dragAccumulatedX += e.HorizontalChange;
                _dragAccumulatedY += e.VerticalChange;
                dx = _dragAccumulatedX;
                dy = _dragAccumulatedY;
            }

            _coordinator.ApplyDraggedSize(_dock, _dragStartSize, dx, dy);
        }

        private void OnSplitterDragCompleted(object sender, DragCompletedEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            _coordinator.SetDragging(false);
            _coordinator.CommitCurrentSize();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _splitterThumb.PreviewMouseLeftButtonDown -= OnSplitterPreviewMouseLeftButtonDown;
            _splitterThumb.DragStarted -= OnSplitterDragStarted;
            _splitterThumb.DragDelta -= OnSplitterDragDelta;
            _splitterThumb.DragCompleted -= OnSplitterDragCompleted;
            _previewContainer.Child = null;
            _coordinator.UnregisterSlot(_dock);
        }
    }
}
