using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WowUI.VisualStudio
{
    /// <summary>
    /// Visual Studio MEF editor margin provider attaching a collapsible right-hand Live Preview split pane
    /// to every <c>.wowui</c> editor tab.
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
            return new WowUiPreviewMargin(wpfTextViewHost.TextView, _documentFactory);
        }
    }

    /// <summary>
    /// Collapsible right-hand split preview margin synchronizing live unsaved <see cref="ITextBuffer"/> changes
    /// with <see cref="WowUiPreviewControl"/> and jumping the editor caret on Inspect clicks.
    /// </summary>
    internal sealed class WowUiPreviewMargin : IWpfTextViewMargin
    {
        public const string MarginName = "WowUiLivePreviewMargin";

        private readonly IWpfTextView _textView;
        private readonly ITextDocument? _textDocument;
        private readonly ResourceDictionary _marginThemeResources;
        private readonly Grid _rootGrid;
        private readonly ColumnDefinition _previewColumn;
        private readonly GridSplitter _splitter;
        private readonly Border _previewContainer;
        private readonly Button _toggleButton;
        private readonly DispatcherTimer _debounceTimer;

        private WowUiPreviewControl? _previewControl;
        private bool _isExpanded;
        private bool _disposed;

        public WowUiPreviewMargin(IWpfTextView textView, ITextDocumentFactoryService documentFactory)
        {
            _textView = textView;
            documentFactory.TryGetTextDocument(textView.TextDataModel.DocumentBuffer, out _textDocument);

            var isDark = WowUiVsTheme.IsDarkBrush(_textView.Background, out var editorBg);
            _marginThemeResources = WowUiVsTheme.CreateResourceDictionary(isDark, editorBg);

            _rootGrid = new Grid();
            _rootGrid.Resources.MergedDictionaries.Add(_marginThemeResources);
            _rootGrid.SetResourceReference(Grid.BackgroundProperty, "WowBgToolbar");
            _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _previewColumn = new ColumnDefinition { Width = new GridLength(0) };
            _rootGrid.ColumnDefinitions.Add(_previewColumn);

            _toggleButton = new Button
            {
                Content = "Preview",
                LayoutTransform = new RotateTransform(90),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0),
                BorderThickness = new Thickness(1, 0, 0, 0),
                ToolTip = "Toggle WowUI Live Interactive Preview Split Pane"
            };
            _toggleButton.Click += (_, _) => ToggleExpanded();
            Grid.SetColumn(_toggleButton, 0);
            _rootGrid.Children.Add(_toggleButton);

            _splitter = new GridSplitter
            {
                Width = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Collapsed
            };
            _splitter.SetResourceReference(GridSplitter.BackgroundProperty, "WowBorder");
            Grid.SetColumn(_splitter, 1);
            _rootGrid.Children.Add(_splitter);

            _previewContainer = new Border
            {
                Visibility = Visibility.Collapsed,
                BorderThickness = new Thickness(1, 0, 0, 0)
            };
            _previewContainer.SetResourceReference(Border.BorderBrushProperty, "WowBorder");
            Grid.SetColumn(_previewContainer, 2);
            _rootGrid.Children.Add(_previewContainer);

            _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            _debounceTimer.Tick += (_, _) =>
            {
                _debounceTimer.Stop();
                if (_isExpanded && _previewControl != null && !_disposed)
                {
                    _ = _previewControl.UpdateDocumentAsync(_textView.TextBuffer.CurrentSnapshot.GetText(), triggerRebuild: false);
                }
            };

            _textView.TextBuffer.Changed += OnTextBufferChanged;
            _textView.BackgroundBrushChanged += OnEditorBackgroundBrushChanged;
            if (_textDocument != null)
            {
                _textDocument.FileActionOccurred += OnDocumentFileActionOccurred;
            }
        }

        private void OnEditorBackgroundBrushChanged(object? sender, BackgroundBrushChangedEventArgs e)
        {
            if (_disposed) return;
            var isDark = WowUiVsTheme.IsDarkBrush(e.NewBackgroundBrush ?? _textView.Background, out var editorBg);
            WowUiVsTheme.UpdatePalette(_marginThemeResources, isDark, editorBg);
            _previewControl?.ApplyIdeTheme(isDark, editorBg);
        }

        public FrameworkElement VisualElement => _rootGrid;
        public double MarginSize => _rootGrid.ActualWidth;
        public bool Enabled => !_disposed;

        public ITextViewMargin? GetTextViewMargin(string marginName)
            => string.Equals(marginName, MarginName, StringComparison.OrdinalIgnoreCase) ? this : null;

        private void ToggleExpanded()
        {
            if (_disposed) return;
            _isExpanded = !_isExpanded;

            if (_isExpanded)
            {
                if (_previewControl == null)
                {
                    var isDark = WowUiVsTheme.IsDarkBrush(_textView.Background, out var editorBg);
                    _previewControl = new WowUiPreviewControl(isDark, editorBg);
                    _previewControl.RevealSourceRequested += OnRevealSourceRequested;
                    _previewContainer.Child = _previewControl;
                }

                _splitter.Visibility = Visibility.Visible;
                _previewContainer.Visibility = Visibility.Visible;
                var preferredWidth = _textView.ViewportWidth > 400
                    ? Math.Max(560.0, Math.Min(960.0, Math.Round(_textView.ViewportWidth * 0.46)))
                    : 640.0;
                _previewColumn.Width = new GridLength(preferredWidth);
                _toggleButton.Content = "Hide Preview";

                var filePath = _textDocument?.FilePath ?? string.Empty;
                var source = _textView.TextBuffer.CurrentSnapshot.GetText();
                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    _ = _previewControl.OpenDocumentAsync(filePath, source);
                }
            }
            else
            {
                _splitter.Visibility = Visibility.Collapsed;
                _previewContainer.Visibility = Visibility.Collapsed;
                _previewColumn.Width = new GridLength(0);
                _toggleButton.Content = "Preview";
            }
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
                _ = _previewControl.UpdateDocumentAsync(_textView.TextBuffer.CurrentSnapshot.GetText(), triggerRebuild: true);
            }
        }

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

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer.Stop();
            _textView.TextBuffer.Changed -= OnTextBufferChanged;
            _textView.BackgroundBrushChanged -= OnEditorBackgroundBrushChanged;
            if (_textDocument != null)
            {
                _textDocument.FileActionOccurred -= OnDocumentFileActionOccurred;
            }
            if (_previewControl != null)
            {
                _previewControl.RevealSourceRequested -= OnRevealSourceRequested;
                _previewControl.Dispose();
                _previewControl = null;
            }
        }
    }
}
