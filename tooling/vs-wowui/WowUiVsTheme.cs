using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WowUI.VisualStudio
{
    /// <summary>
    /// Dynamic Fluent-styled WPF theme resource dictionary that tracks Visual Studio's active Dark / Light
    /// editor theme (detected from <c>IWpfTextView.Background</c> and <c>BackgroundBrushChanged</c>) with zero
    /// external VS Shell runtime dependencies.
    /// </summary>
    internal static class WowUiVsTheme
    {
        private const string ControlStylesXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

  <Style TargetType=""Button"">
    <Setter Property=""Background"" Value=""{DynamicResource WowBgControl}"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""BorderBrush"" Value=""{DynamicResource WowBorder}"" />
    <Setter Property=""BorderThickness"" Value=""1"" />
    <Setter Property=""Padding"" Value=""8,2,8,2"" />
    <Setter Property=""FontSize"" Value=""12"" />
    <Setter Property=""Cursor"" Value=""Hand"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Border x:Name=""bd""
                  Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""4""
                  Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""True"" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowBorderHover}"" />
            </Trigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlPressed}"" />
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter Property=""Opacity"" Value=""0.5"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ToggleButton"">
    <Setter Property=""Background"" Value=""{DynamicResource WowBgControl}"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""BorderBrush"" Value=""{DynamicResource WowBorder}"" />
    <Setter Property=""BorderThickness"" Value=""1"" />
    <Setter Property=""Padding"" Value=""8,2,8,2"" />
    <Setter Property=""FontSize"" Value=""12"" />
    <Setter Property=""Cursor"" Value=""Hand"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ToggleButton"">
          <Border x:Name=""bd""
                  Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""4""
                  Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowBorderHover}"" />
            </Trigger>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowAccent}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowAccent}"" />
              <Setter Property=""Foreground"" Value=""#FFFFFF"" />
            </Trigger>
            <MultiTrigger>
              <MultiTrigger.Conditions>
                <Condition Property=""IsChecked"" Value=""True"" />
                <Condition Property=""IsMouseOver"" Value=""True"" />
              </MultiTrigger.Conditions>
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowAccentHover}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowAccentHover}"" />
            </MultiTrigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ComboBoxItem"">
    <Setter Property=""Background"" Value=""Transparent"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""Padding"" Value=""8,4,8,4"" />
    <Setter Property=""FontSize"" Value=""12"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ComboBoxItem"">
          <Border x:Name=""bd""
                  Background=""{TemplateBinding Background}""
                  Padding=""{TemplateBinding Padding}""
                  CornerRadius=""3""
                  Margin=""2,1,2,1"">
            <ContentPresenter VerticalAlignment=""Center"" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsHighlighted"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
            </Trigger>
            <Trigger Property=""IsSelected"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ComboBox"">
    <Setter Property=""Background"" Value=""{DynamicResource WowBgControl}"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""BorderBrush"" Value=""{DynamicResource WowBorder}"" />
    <Setter Property=""BorderThickness"" Value=""1"" />
    <Setter Property=""Padding"" Value=""7,2,6,2"" />
    <Setter Property=""FontSize"" Value=""12"" />
    <Setter Property=""Cursor"" Value=""Hand"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ComboBox"">
          <Grid>
            <ToggleButton x:Name=""ToggleButton""
                          Grid.Column=""0""
                          Focusable=""False""
                          IsChecked=""{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}""
                          ClickMode=""Press""
                          Background=""{TemplateBinding Background}""
                          BorderBrush=""{TemplateBinding BorderBrush}""
                          BorderThickness=""{TemplateBinding BorderThickness}"">
              <ToggleButton.Template>
                <ControlTemplate TargetType=""ToggleButton"">
                  <Border x:Name=""tbBd""
                          Background=""{TemplateBinding Background}""
                          BorderBrush=""{TemplateBinding BorderBrush}""
                          BorderThickness=""{TemplateBinding BorderThickness}""
                          CornerRadius=""4"">
                    <Grid>
                      <Grid.ColumnDefinitions>
                        <ColumnDefinition Width=""*"" />
                        <ColumnDefinition Width=""18"" />
                      </Grid.ColumnDefinitions>
                      <Path Grid.Column=""1""
                            HorizontalAlignment=""Center""
                            VerticalAlignment=""Center""
                            Fill=""{DynamicResource WowFgSecondary}""
                            Data=""M 0 0 L 4 4 L 8 0 Z"" />
                    </Grid>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                      <Setter TargetName=""tbBd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
                      <Setter TargetName=""tbBd"" Property=""BorderBrush"" Value=""{DynamicResource WowBorderHover}"" />
                    </Trigger>
                    <Trigger Property=""IsChecked"" Value=""True"">
                      <Setter TargetName=""tbBd"" Property=""BorderBrush"" Value=""{DynamicResource WowAccent}"" />
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter x:Name=""ContentSite""
                              IsHitTestVisible=""False""
                              Content=""{TemplateBinding SelectionBoxItem}""
                              ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                              ContentTemplateSelector=""{TemplateBinding ItemTemplateSelector}""
                              Margin=""8,2,20,2""
                              VerticalAlignment=""Center""
                              HorizontalAlignment=""Left"" />
            <Popup x:Name=""Popup""
                   Placement=""Bottom""
                   IsOpen=""{TemplateBinding IsDropDownOpen}""
                   AllowsTransparency=""True""
                   Focusable=""False""
                   PopupAnimation=""Slide"">
              <Border x:Name=""DropDownBorder""
                      MinWidth=""{TemplateBinding ActualWidth}""
                      MaxHeight=""{TemplateBinding MaxDropDownHeight}""
                      Margin=""0,2,0,0""
                      Background=""{DynamicResource WowBgPopup}""
                      BorderBrush=""{DynamicResource WowBorder}""
                      BorderThickness=""1""
                      CornerRadius=""4""
                      Padding=""2"">
                <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                  <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Contained"" />
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""WowIconButtonStyle"" TargetType=""Button"">
    <Setter Property=""Background"" Value=""Transparent"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""BorderBrush"" Value=""Transparent"" />
    <Setter Property=""BorderThickness"" Value=""1"" />
    <Setter Property=""Width"" Value=""24"" />
    <Setter Property=""Height"" Value=""24"" />
    <Setter Property=""Padding"" Value=""0"" />
    <Setter Property=""Cursor"" Value=""Hand"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Border x:Name=""bd""
                  Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""4""
                  Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowBorder}"" />
            </Trigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlPressed}"" />
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter Property=""Opacity"" Value=""0.45"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""WowIconToggleButtonStyle"" TargetType=""ToggleButton"">
    <Setter Property=""Background"" Value=""Transparent"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""BorderBrush"" Value=""Transparent"" />
    <Setter Property=""BorderThickness"" Value=""1"" />
    <Setter Property=""Width"" Value=""24"" />
    <Setter Property=""Height"" Value=""24"" />
    <Setter Property=""Padding"" Value=""0"" />
    <Setter Property=""Cursor"" Value=""Hand"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ToggleButton"">
          <Border x:Name=""bd""
                  Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""4""
                  Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowBorder}"" />
            </Trigger>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowAccent}"" />
            </Trigger>
            <MultiTrigger>
              <MultiTrigger.Conditions>
                <Condition Property=""IsChecked"" Value=""True"" />
                <Condition Property=""IsMouseOver"" Value=""True"" />
              </MultiTrigger.Conditions>
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowAccentHover}"" />
            </MultiTrigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""WowCloseButtonStyle"" TargetType=""Button"">
    <Setter Property=""Background"" Value=""Transparent"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""BorderBrush"" Value=""Transparent"" />
    <Setter Property=""BorderThickness"" Value=""1"" />
    <Setter Property=""Width"" Value=""24"" />
    <Setter Property=""Height"" Value=""24"" />
    <Setter Property=""Padding"" Value=""0"" />
    <Setter Property=""Cursor"" Value=""Hand"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Border x:Name=""bd""
                  Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""4"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowCloseHoverBg}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowCloseHoverBg}"" />
              <Setter Property=""Foreground"" Value=""#FFFFFF"" />
            </Trigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowClosePressedBg}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowClosePressedBg}"" />
              <Setter Property=""Foreground"" Value=""#FFFFFF"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""WowRailButtonStyle"" TargetType=""Button"">
    <Setter Property=""Background"" Value=""Transparent"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""BorderBrush"" Value=""Transparent"" />
    <Setter Property=""BorderThickness"" Value=""1"" />
    <Setter Property=""Padding"" Value=""6,3,6,3"" />
    <Setter Property=""FontSize"" Value=""11"" />
    <Setter Property=""Cursor"" Value=""Hand"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Border x:Name=""bd""
                  Background=""{TemplateBinding Background}""
                  BorderBrush=""{TemplateBinding BorderBrush}""
                  BorderThickness=""{TemplateBinding BorderThickness}""
                  CornerRadius=""3""
                  Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowBorder}"" />
            </Trigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource WowAccent}"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""WowVerticalSplitterThumbStyle"" TargetType=""Thumb"">
    <Setter Property=""Width"" Value=""6"" />
    <Setter Property=""Cursor"" Value=""SizeWE"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Thumb"">
          <Grid x:Name=""root"" Background=""{DynamicResource WowSplitterBg}"">
            <Border x:Name=""line"" Width=""1"" HorizontalAlignment=""Center"" Background=""{DynamicResource WowBorder}"" />
            <Border x:Name=""grip""
                    Width=""2""
                    Height=""36""
                    CornerRadius=""1""
                    HorizontalAlignment=""Center""
                    VerticalAlignment=""Center""
                    Background=""{DynamicResource WowSplitterGrip}"" />
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""root"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
              <Setter TargetName=""line"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Height"" Value=""52"" />
            </Trigger>
            <Trigger Property=""IsDragging"" Value=""True"">
              <Setter TargetName=""root"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
              <Setter TargetName=""line"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Height"" Value=""64"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""WowHorizontalSplitterThumbStyle"" TargetType=""Thumb"">
    <Setter Property=""Height"" Value=""6"" />
    <Setter Property=""Cursor"" Value=""SizeNS"" />
    <Setter Property=""SnapsToDevicePixels"" Value=""True"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Thumb"">
          <Grid x:Name=""root"" Background=""{DynamicResource WowSplitterBg}"">
            <Border x:Name=""line"" Height=""1"" VerticalAlignment=""Center"" Background=""{DynamicResource WowBorder}"" />
            <Border x:Name=""grip""
                    Width=""36""
                    Height=""2""
                    CornerRadius=""1""
                    HorizontalAlignment=""Center""
                    VerticalAlignment=""Center""
                    Background=""{DynamicResource WowSplitterGrip}"" />
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""root"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
              <Setter TargetName=""line"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Width"" Value=""52"" />
            </Trigger>
            <Trigger Property=""IsDragging"" Value=""True"">
              <Setter TargetName=""root"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
              <Setter TargetName=""line"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Background"" Value=""{DynamicResource WowSplitterHover}"" />
              <Setter TargetName=""grip"" Property=""Width"" Value=""64"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ListBoxItem"">
    <Setter Property=""Background"" Value=""Transparent"" />
    <Setter Property=""Foreground"" Value=""{DynamicResource WowFgPrimary}"" />
    <Setter Property=""Padding"" Value=""8,4,8,4"" />
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ListBoxItem"">
          <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" Padding=""{TemplateBinding Padding}"">
            <ContentPresenter />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowBgControlHover}"" />
            </Trigger>
            <Trigger Property=""IsSelected"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource WowAccentSubtle}"" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        public static bool IsDarkBrush(Brush? brush, out Color backgroundColor)
        {
            if (brush is SolidColorBrush scb)
            {
                backgroundColor = scb.Color;
                var luma = (0.299 * backgroundColor.R + 0.587 * backgroundColor.G + 0.114 * backgroundColor.B) / 255.0;
                return luma < 0.5;
            }

            backgroundColor = Color.FromRgb(31, 31, 31);
            return true;
        }

        public static ResourceDictionary CreateResourceDictionary(bool isDark, Color? editorBackground = null)
        {
            var dict = (ResourceDictionary)XamlReader.Parse(ControlStylesXaml);
            UpdatePalette(dict, isDark, editorBackground);
            return dict;
        }

        public static void UpdatePalette(ResourceDictionary dict, bool isDark, Color? editorBackground = null)
        {
            if (isDark)
            {
                var bgBase = editorBackground ?? Color.FromRgb(31, 31, 31);
                var bgStage = Color.FromRgb(
                    (byte)Math.Max(0, bgBase.R - 6),
                    (byte)Math.Max(0, bgBase.G - 6),
                    (byte)Math.Max(0, bgBase.B - 6));

                dict["WowBgBase"] = Freeze(bgBase);
                dict["WowBgToolbar"] = Freeze(Color.FromRgb(40, 40, 40));
                dict["WowBgStage"] = Freeze(bgStage);
                dict["WowBgControl"] = Freeze(Color.FromRgb(51, 51, 55));
                dict["WowBgControlHover"] = Freeze(Color.FromRgb(64, 64, 70));
                dict["WowBgControlPressed"] = Freeze(Color.FromRgb(76, 76, 84));
                dict["WowBgPopup"] = Freeze(Color.FromRgb(37, 37, 38));
                dict["WowBorder"] = Freeze(Color.FromRgb(68, 68, 72));
                dict["WowBorderHover"] = Freeze(Color.FromRgb(105, 105, 114));
                dict["WowFgPrimary"] = Freeze(Color.FromRgb(232, 232, 232));
                dict["WowFgSecondary"] = Freeze(Color.FromRgb(166, 166, 174));
                dict["WowAccent"] = Freeze(Color.FromRgb(22, 119, 255));
                dict["WowAccentHover"] = Freeze(Color.FromRgb(64, 150, 255));
                dict["WowAccentSubtle"] = Freeze(Color.FromArgb(64, 22, 119, 255));
                dict["WowStatusBg"] = Freeze(Color.FromRgb(40, 40, 42));
                dict["WowStatusFg"] = Freeze(Color.FromRgb(204, 204, 204));
                dict["WowDiagBg"] = Freeze(Color.FromRgb(30, 30, 32));
                dict["WowDiagFg"] = Freeze(Color.FromRgb(250, 197, 61));
                dict["WowCloseHoverBg"] = Freeze(Color.FromRgb(196, 43, 28));
                dict["WowClosePressedBg"] = Freeze(Color.FromRgb(166, 29, 20));
                dict["WowSplitterBg"] = Freeze(Color.FromRgb(36, 36, 38));
                dict["WowSplitterGrip"] = Freeze(Color.FromRgb(116, 116, 126));
                dict["WowSplitterHover"] = Freeze(Color.FromRgb(22, 119, 255));
            }
            else
            {
                var bgBase = editorBackground ?? Color.FromRgb(255, 255, 255);
                dict["WowBgBase"] = Freeze(bgBase);
                dict["WowBgToolbar"] = Freeze(Color.FromRgb(243, 243, 246));
                dict["WowBgStage"] = Freeze(Color.FromRgb(236, 236, 240));
                dict["WowBgControl"] = Freeze(Color.FromRgb(255, 255, 255));
                dict["WowBgControlHover"] = Freeze(Color.FromRgb(229, 233, 240));
                dict["WowBgControlPressed"] = Freeze(Color.FromRgb(212, 218, 228));
                dict["WowBgPopup"] = Freeze(Color.FromRgb(255, 255, 255));
                dict["WowBorder"] = Freeze(Color.FromRgb(204, 206, 219));
                dict["WowBorderHover"] = Freeze(Color.FromRgb(140, 146, 164));
                dict["WowFgPrimary"] = Freeze(Color.FromRgb(30, 30, 30));
                dict["WowFgSecondary"] = Freeze(Color.FromRgb(96, 96, 104));
                dict["WowAccent"] = Freeze(Color.FromRgb(22, 119, 255));
                dict["WowAccentHover"] = Freeze(Color.FromRgb(64, 150, 255));
                dict["WowAccentSubtle"] = Freeze(Color.FromArgb(44, 22, 119, 255));
                dict["WowStatusBg"] = Freeze(Color.FromRgb(238, 238, 242));
                dict["WowStatusFg"] = Freeze(Color.FromRgb(48, 48, 52));
                dict["WowDiagBg"] = Freeze(Color.FromRgb(250, 250, 252));
                dict["WowDiagFg"] = Freeze(Color.FromRgb(180, 83, 9));
                dict["WowCloseHoverBg"] = Freeze(Color.FromRgb(232, 17, 35));
                dict["WowClosePressedBg"] = Freeze(Color.FromRgb(196, 43, 28));
                dict["WowSplitterBg"] = Freeze(Color.FromRgb(236, 237, 242));
                dict["WowSplitterGrip"] = Freeze(Color.FromRgb(148, 152, 168));
                dict["WowSplitterHover"] = Freeze(Color.FromRgb(22, 119, 255));
            }
        }

        private static SolidColorBrush Freeze(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Binding CreateForegroundBinding()
            => new Binding("Foreground")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1)
            };

        /// <summary>Creates a crisp 14x14 side-by-side (vertical split) vector icon.</summary>
        public static UIElement CreateSplitVerticalIcon(double size = 14)
        {
            var canvas = new Canvas
            {
                Width = 14,
                Height = 14,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            var outline = new Path
            {
                Data = Geometry.Parse("M 1.5,2.5 H 12.5 V 11.5 H 1.5 Z M 7,2.5 V 11.5"),
                StrokeThickness = 1.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            outline.SetBinding(Shape.StrokeProperty, CreateForegroundBinding());

            var fillPane = new Rectangle
            {
                Width = 4.5,
                Height = 7.8,
                Opacity = 0.28
            };
            fillPane.SetBinding(Shape.FillProperty, CreateForegroundBinding());
            Canvas.SetLeft(fillPane, 7.5);
            Canvas.SetTop(fillPane, 3.1);

            canvas.Children.Add(fillPane);
            canvas.Children.Add(outline);
            return WrapIcon(canvas, size);
        }

        /// <summary>Creates a crisp 14x14 top-bottom (horizontal split) vector icon.</summary>
        public static UIElement CreateSplitHorizontalIcon(double size = 14)
        {
            var canvas = new Canvas
            {
                Width = 14,
                Height = 14,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            var outline = new Path
            {
                Data = Geometry.Parse("M 1.5,2.5 H 12.5 V 11.5 H 1.5 Z M 1.5,7 H 12.5"),
                StrokeThickness = 1.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            outline.SetBinding(Shape.StrokeProperty, CreateForegroundBinding());

            var fillPane = new Rectangle
            {
                Width = 9.8,
                Height = 3.5,
                Opacity = 0.28
            };
            fillPane.SetBinding(Shape.FillProperty, CreateForegroundBinding());
            Canvas.SetLeft(fillPane, 2.1);
            Canvas.SetTop(fillPane, 7.5);

            canvas.Children.Add(fillPane);
            canvas.Children.Add(outline);
            return WrapIcon(canvas, size);
        }

        /// <summary>Creates a crisp 14x14 swap-panes vector icon (horizontal arrows or vertical arrows).</summary>
        public static UIElement CreateSwapPanesIcon(bool verticalAxis, double size = 14)
        {
            var path = new Path
            {
                Width = 14,
                Height = 14,
                Data = Geometry.Parse(verticalAxis
                    ? "M 4.5,11.5 V 2.5 M 2.5,4.5 L 4.5,2.5 L 6.5,4.5 M 9.5,2.5 V 11.5 M 7.5,9.5 L 9.5,11.5 L 11.5,9.5"
                    : "M 2.5,4.5 H 11.5 M 9.5,2.5 L 11.5,4.5 L 9.5,6.5 M 11.5,9.5 H 2.5 M 4.5,7.5 L 2.5,9.5 L 4.5,11.5"),
                StrokeThickness = 1.25,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            path.SetBinding(Shape.StrokeProperty, CreateForegroundBinding());
            return WrapIcon(path, size);
        }

        /// <summary>Creates a crisp 14x14 close (X) vector icon.</summary>
        public static UIElement CreateCloseIcon(double size = 12)
        {
            var path = new Path
            {
                Width = 14,
                Height = 14,
                Data = Geometry.Parse("M 3.5,3.5 L 10.5,10.5 M 10.5,3.5 L 3.5,10.5"),
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            path.SetBinding(Shape.StrokeProperty, CreateForegroundBinding());
            return WrapIcon(path, size);
        }

        private static UIElement WrapIcon(FrameworkElement icon, double size)
        {
            if (Math.Abs(size - 14.0) < 0.01)
            {
                return icon;
            }
            return new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Child = icon
            };
        }
    }
}
