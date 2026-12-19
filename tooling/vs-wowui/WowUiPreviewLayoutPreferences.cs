using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace WowUI.VisualStudio
{
    /// <summary>
    /// Dock side of the WowUI Live Preview split pane relative to the Visual Studio code editor.
    /// </summary>
    public enum WowUiPreviewDock
    {
        /// <summary>Side-by-side split with code on the left and preview on the right (default).</summary>
        Right = 0,

        /// <summary>Top-bottom split with code on top and preview on the bottom.</summary>
        Bottom = 1,

        /// <summary>Side-by-side split with preview on the left and code on the right.</summary>
        Left = 2,

        /// <summary>Top-bottom split with preview on top and code on the bottom.</summary>
        Top = 3
    }

    /// <summary>
    /// Persisted user layout preferences for the Visual Studio WowUI Live Preview split pane.
    /// Serialized with BCL <see cref="DataContractJsonSerializer"/> to stay zero-dependency.
    /// </summary>
    [DataContract]
    public sealed class WowUiPreviewLayoutState
    {
        public const double DefaultHorizontalRatio = 0.46;
        public const double DefaultVerticalRatio = 0.44;
        public const double DefaultPreferredWidth = 640.0;
        public const double DefaultPreferredHeight = 380.0;
        public const double MinRatio = 0.16;
        public const double MaxRatio = 0.84;

        [DataMember(Name = "dock")]
        public string DockName { get; set; } = nameof(WowUiPreviewDock.Right);

        [DataMember(Name = "horizontalRatio")]
        public double HorizontalRatio { get; set; } = DefaultHorizontalRatio;

        [DataMember(Name = "verticalRatio")]
        public double VerticalRatio { get; set; } = DefaultVerticalRatio;

        [DataMember(Name = "preferredWidth")]
        public double PreferredWidth { get; set; } = DefaultPreferredWidth;

        [DataMember(Name = "preferredHeight")]
        public double PreferredHeight { get; set; } = DefaultPreferredHeight;

        public WowUiPreviewDock Dock
        {
            get => Enum.TryParse<WowUiPreviewDock>(DockName, ignoreCase: true, out var parsed)
                ? parsed
                : WowUiPreviewDock.Right;
            set => DockName = value.ToString();
        }

        public void Normalize()
        {
            DockName = Dock.ToString();
            HorizontalRatio = ClampRatio(HorizontalRatio, DefaultHorizontalRatio);
            VerticalRatio = ClampRatio(VerticalRatio, DefaultVerticalRatio);
            if (double.IsNaN(PreferredWidth) || double.IsInfinity(PreferredWidth) || PreferredWidth < 160.0)
            {
                PreferredWidth = DefaultPreferredWidth;
            }
            if (double.IsNaN(PreferredHeight) || double.IsInfinity(PreferredHeight) || PreferredHeight < 120.0)
            {
                PreferredHeight = DefaultPreferredHeight;
            }
        }

        private static double ClampRatio(double value, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
            {
                return fallback;
            }
            return Math.Max(MinRatio, Math.Min(MaxRatio, value));
        }
    }

    /// <summary>
    /// Pure layout geometry, split orientation switching, clamping, and preference persistence helpers
    /// shared by the 4 Visual Studio preview margin slots.
    /// </summary>
    public static class WowUiPreviewLayoutPreferences
    {
        public const double SplitterThickness = 6.0;
        public const double MinPreviewWidth = 240.0;
        public const double MinEditorWidth = 180.0;
        public const double MinPreviewHeight = 160.0;
        public const double MinEditorHeight = 120.0;

        public static bool IsHorizontalSplit(WowUiPreviewDock dock)
            => dock == WowUiPreviewDock.Bottom || dock == WowUiPreviewDock.Top;

        public static bool IsVerticalSplit(WowUiPreviewDock dock)
            => dock == WowUiPreviewDock.Right || dock == WowUiPreviewDock.Left;

        /// <summary>
        /// Toggles between side-by-side (vertical split) and top-bottom (horizontal split),
        /// preserving whether the preview is on the primary (Right/Bottom) or swapped (Left/Top) side.
        /// </summary>
        public static WowUiPreviewDock ToggleOrientation(WowUiPreviewDock current)
        {
            return current switch
            {
                WowUiPreviewDock.Right => WowUiPreviewDock.Bottom,
                WowUiPreviewDock.Left => WowUiPreviewDock.Top,
                WowUiPreviewDock.Bottom => WowUiPreviewDock.Right,
                WowUiPreviewDock.Top => WowUiPreviewDock.Left,
                _ => WowUiPreviewDock.Right
            };
        }

        /// <summary>
        /// Switches to side-by-side split (Right/Left) while keeping swapped side preference.
        /// </summary>
        public static WowUiPreviewDock ToVerticalSplit(WowUiPreviewDock current)
        {
            return current switch
            {
                WowUiPreviewDock.Left => WowUiPreviewDock.Left,
                WowUiPreviewDock.Top => WowUiPreviewDock.Left,
                _ => WowUiPreviewDock.Right
            };
        }

        /// <summary>
        /// Switches to top-bottom split (Bottom/Top) while keeping swapped side preference.
        /// </summary>
        public static WowUiPreviewDock ToHorizontalSplit(WowUiPreviewDock current)
        {
            return current switch
            {
                WowUiPreviewDock.Top => WowUiPreviewDock.Top,
                WowUiPreviewDock.Left => WowUiPreviewDock.Top,
                _ => WowUiPreviewDock.Bottom
            };
        }

        /// <summary>
        /// Swaps the preview and code panes along the active split axis (Right &lt;-&gt; Left or Bottom &lt;-&gt; Top).
        /// </summary>
        public static WowUiPreviewDock SwapDock(WowUiPreviewDock current)
        {
            return current switch
            {
                WowUiPreviewDock.Right => WowUiPreviewDock.Left,
                WowUiPreviewDock.Left => WowUiPreviewDock.Right,
                WowUiPreviewDock.Bottom => WowUiPreviewDock.Top,
                WowUiPreviewDock.Top => WowUiPreviewDock.Bottom,
                _ => WowUiPreviewDock.Right
            };
        }

        /// <summary>
        /// Clamps a desired preview width or height against the host container dimension so neither
        /// the preview surface nor the code editor can ever collapse to zero pixels.
        /// </summary>
        public static double ClampPreviewSize(
            double desiredSize,
            double totalHostSize,
            double minPreviewSize,
            double minEditorSize,
            double splitterThickness = SplitterThickness)
        {
            if (double.IsNaN(desiredSize) || double.IsInfinity(desiredSize))
            {
                desiredSize = minPreviewSize;
            }

            if (double.IsNaN(totalHostSize) || double.IsInfinity(totalHostSize) || totalHostSize <= splitterThickness + 1.0)
            {
                return Math.Round(Math.Max(minPreviewSize, desiredSize));
            }

            var available = totalHostSize - splitterThickness;
            var effectiveMinPreview = Math.Min(minPreviewSize, Math.Max(100.0, Math.Floor(available * 0.45)));
            double maxPreview;
            if (available < minPreviewSize + minEditorSize)
            {
                maxPreview = Math.Max(effectiveMinPreview, Math.Floor(available * 0.65));
            }
            else
            {
                maxPreview = Math.Max(effectiveMinPreview, available - minEditorSize);
            }

            var clamped = Math.Max(effectiveMinPreview, Math.Min(maxPreview, desiredSize));
            return Math.Round(clamped);
        }

        /// <summary>
        /// Computes the new clamped preview size from a splitter drag gesture measured in stationary host coordinates.
        /// </summary>
        public static double ComputeDraggedSize(
            WowUiPreviewDock dock,
            double startSize,
            double deltaX,
            double deltaY,
            double totalHostSize,
            double splitterThickness = SplitterThickness)
        {
            var raw = dock switch
            {
                WowUiPreviewDock.Right => startSize - deltaX,
                WowUiPreviewDock.Left => startSize + deltaX,
                WowUiPreviewDock.Bottom => startSize - deltaY,
                WowUiPreviewDock.Top => startSize + deltaY,
                _ => startSize
            };

            return IsHorizontalSplit(dock)
                ? ClampPreviewSize(raw, totalHostSize, MinPreviewHeight, MinEditorHeight, splitterThickness)
                : ClampPreviewSize(raw, totalHostSize, MinPreviewWidth, MinEditorWidth, splitterThickness);
        }

        /// <summary>
        /// Computes the clamped preview size from the saved split ratio for the active dock orientation.
        /// </summary>
        public static double ComputeSizeFromState(
            WowUiPreviewLayoutState state,
            WowUiPreviewDock dock,
            double totalHostSize,
            double splitterThickness = SplitterThickness)
        {
            state.Normalize();
            if (IsHorizontalSplit(dock))
            {
                var desired = totalHostSize > splitterThickness + 1.0
                    ? (totalHostSize - splitterThickness) * state.VerticalRatio
                    : state.PreferredHeight;
                return ClampPreviewSize(desired, totalHostSize, MinPreviewHeight, MinEditorHeight, splitterThickness);
            }
            else
            {
                var desired = totalHostSize > splitterThickness + 1.0
                    ? (totalHostSize - splitterThickness) * state.HorizontalRatio
                    : state.PreferredWidth;
                return ClampPreviewSize(desired, totalHostSize, MinPreviewWidth, MinEditorWidth, splitterThickness);
            }
        }

        /// <summary>
        /// Updates the persisted ratio and pixel fallback inside <paramref name="state"/> after a manual resize.
        /// </summary>
        public static void RecordSize(
            WowUiPreviewLayoutState state,
            WowUiPreviewDock dock,
            double actualSize,
            double totalHostSize,
            double splitterThickness = SplitterThickness)
        {
            if (IsHorizontalSplit(dock))
            {
                state.PreferredHeight = Math.Round(Math.Max(MinPreviewHeight, actualSize));
                if (totalHostSize > splitterThickness + 1.0)
                {
                    state.VerticalRatio = actualSize / (totalHostSize - splitterThickness);
                }
            }
            else
            {
                state.PreferredWidth = Math.Round(Math.Max(MinPreviewWidth, actualSize));
                if (totalHostSize > splitterThickness + 1.0)
                {
                    state.HorizontalRatio = actualSize / (totalHostSize - splitterThickness);
                }
            }
            state.Normalize();
        }

        public static string GetDefaultPreferencesPath()
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "WowUI", "vs-preview-layout.json");
        }

        public static WowUiPreviewLayoutState Load(string? filePath = null)
        {
            var path = string.IsNullOrWhiteSpace(filePath) ? GetDefaultPreferencesPath() : filePath!;
            try
            {
                if (File.Exists(path))
                {
                    using (var fs = File.OpenRead(path))
                    {
                        var serializer = new DataContractJsonSerializer(typeof(WowUiPreviewLayoutState));
                        if (serializer.ReadObject(fs) is WowUiPreviewLayoutState loaded)
                        {
                            loaded.Normalize();
                            return loaded;
                        }
                    }
                }
            }
            catch
            {
                // Fall back cleanly to defaults if preferences file is unreadable or corrupt.
            }

            return new WowUiPreviewLayoutState();
        }

        public static void Save(WowUiPreviewLayoutState state, string? filePath = null)
        {
            if (state == null) return;
            state.Normalize();
            var path = string.IsNullOrWhiteSpace(filePath) ? GetDefaultPreferencesPath() : filePath!;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                using (var ms = new MemoryStream())
                {
                    var serializer = new DataContractJsonSerializer(typeof(WowUiPreviewLayoutState));
                    serializer.WriteObject(ms, state);
                    File.WriteAllBytes(path, ms.ToArray());
                }
            }
            catch
            {
                // Best-effort persistence: never fail editor interaction on I/O errors.
            }
        }
    }
}
