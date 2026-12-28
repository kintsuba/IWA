using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    private Flyout? _markFlyout;

    private FrameworkElement RowMark(ScenarioView work)
    {
        var entry = _library.Get(work);
        var glyph = ScenarioMarks.Glyph(entry.MarkIcon);
        ScenarioMarks.Render(glyph, entry.MarkIcon, entry.MarkColor);
        // Keep the same leading-icon geometry. The transparent host, not a new
        // button, receives right clicks so left click/double click still select/open rows.
        var host = new Border { Background = Clear, Child = glyph, VerticalAlignment = VerticalAlignment.Stretch,
            MinWidth = 20 };
        AutomationProperties.SetAutomationId(host, "ScenarioRowMark");
        AutomationProperties.SetName(host, work.Name + "のマーク");
        ToolTipService.SetToolTip(host, "右クリックでマークを編集");
        host.AddHandler(RightTappedEvent, new RightTappedEventHandler((_, args) =>
        {
            if (!BoardControlsEnabled || _libraryProblem is not null) return;
            args.Handled = true;
            ShowMarkEditor(work, host);
        }), handledEventsToo: true);
        return host;
    }

    private void UpdateVisibleMark(ScenarioView work)
    {
        // Only the decorated glyph changes. Preserve list selection, scroll position,
        // and the already opened overview/attachment reader (including its scroll).
        foreach (BoardEntry entry in _entries.Items)
        {
            if (entry.Value is not ScenarioView visible ||
                !StringComparer.OrdinalIgnoreCase.Equals(visible.Identity, work.Identity)) continue;
            if (_entries.ContainerFromItem(entry) is ListViewItem item &&
                item.ContentTemplateRoot is ContentPresenter presenter &&
                presenter.Content is Grid row && row.Children[0] is Border { Child: FontIcon glyph })
            {
                var bookmark = _library.Get(work);
                ScenarioMarks.Render(glyph, bookmark.MarkIcon, bookmark.MarkColor);
            }
            break;
        }
    }

    private void ShowMarkEditor(ScenarioView work, FrameworkElement anchor)
    {
        if (!BoardControlsEnabled || _libraryProblem is not null || anchor.XamlRoot is not { } root) return;
        _markFlyout?.Hide();
        var bookmark = _library.Get(work);
        string? shape = ScenarioMarks.GetShape(bookmark.MarkIcon).Id;
        string? color = ScenarioMarks.NormalizeColor(bookmark.MarkColor);
        double width = Math.Clamp(root.Size.Width - 38, 270, 380);

        var flyout = new Flyout();
        _markFlyout = flyout;
        var style = new Style(typeof(FlyoutPresenter));
        if (!UseContrastTheme)
        {
            style.Setters.Add(new Setter(Control.BackgroundProperty, PopupPaper));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Edge));
        }
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12)));
        flyout.FlyoutPresenterStyle = style;
        flyout.Closed += (_, _) => { if (_markFlyout == flyout) _markFlyout = null; };

        var previewIcon = ScenarioMarks.Glyph(shape);
        AutomationProperties.SetAutomationId(previewIcon, "ScenarioMarkPreview");
        var title = Line(work.Name, 19, FontRole.ListItem, Ink);
        var metadata = Line(work.Level ?? "レベル未設定", 15, FontRole.ListDetail);
        // Match the scenario list: the Mincho ink sits above its line-box midpoint.
        CenterScenarioRowLabel(title);
        var preview = new Border
        {
            Background = Selection, Padding = new Thickness(8, 8, 8, 8),
            Child = Row(previewIcon, title, metadata)
        };
        var shapes = new CommunityToolkit.WinUI.Controls.UniformGrid
        {
            Columns = 5, ColumnSpacing = 4, RowSpacing = 4
        };

        var shapeButtons = new List<(Button Button, FontIcon Check, string? Id)>();
        var toneButtons = new List<(Button Button, FontIcon Check, string? Id)>();
        var palette = new Grid { ColumnSpacing = 2 };
        var error = Text("", 14, ErrorText, role: FontRole.Status);
        error.Visibility = Visibility.Collapsed;
        error.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);

        var save = Button("保存", ButtonRole.Primary);
        var cancel = Button("キャンセル", ButtonRole.Subtle);
        var reset = Button("標準に戻す", ButtonRole.Subtle);
        reset.Padding = cancel.Padding = ButtonLabelPadding(4);
        reset.MinHeight = cancel.MinHeight = save.MinHeight;
        var custom = Button("任意色", ButtonRole.Standard, accessibleName: "任意色を指定");
        custom.MinWidth = 0;
        custom.Padding = new Thickness(5, 1, 5, 1);
        var customLabel = Text("任意", 14, Ink, role: FontRole.Button);
        customLabel.RenderTransform = new TranslateTransform { Y = Math.Max(0, customLabel.FontSize * .35 - 3) };
        var customContent = Stack(3, ScenarioMarks.GlyphCode("\uE790", 17), customLabel);
        customContent.Orientation = Orientation.Horizontal;
        custom.Content = customContent;
        custom.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(custom, "任意の色を指定");
        AutomationProperties.SetAutomationId(custom, "ScenarioMarkCustomColor");

        void UpdateDraft()
        {
            ScenarioMarks.Render(previewIcon, shape, color);
            AutomationProperties.SetName(previewIcon, ScenarioMarks.GetShape(shape).Name + "、" +
                (ScenarioMarks.Tones.FirstOrDefault(tone => tone.Id == color)?.Name ?? color));
            foreach (var option in shapeButtons)
            {
                bool selected = option.Id == shape;
                ApplySelectionPalette(option.Button, selected, tab: true);
                option.Check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                AutomationProperties.SetItemStatus(option.Button, selected ? "選択中" : "");
            }
            foreach (var option in toneButtons)
            {
                bool selected = option.Id == color;
                ApplySelectionPalette(option.Button, selected, tab: true);
                option.Check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                AutomationProperties.SetItemStatus(option.Button, selected ? "選択中" : "");
            }
            bool arbitrary = ScenarioMarks.TryHex(color, out _);
            ApplySelectionPalette(custom, arbitrary, paper: true);
            AutomationProperties.SetItemStatus(custom, arbitrary ? color : "");
            error.Visibility = Visibility.Collapsed;
        }

        for (int i = 0; i < ScenarioMarks.Shapes.Length; i++)
        {
            var option = ScenarioMarks.Shapes[i];
            var button = SquareIconButton("アイコン：" + option.Name, ButtonRole.Subtle);
            button.Width = double.NaN;
            button.MinWidth = 0;
            button.MinHeight = 42;
            button.Padding = new Thickness(4);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = new CornerRadius(2);
            var check = ScenarioMarks.GlyphCode("\uE73E", 10);
            check.Foreground = SelectionOutline;
            check.HorizontalAlignment = HorizontalAlignment.Right;
            check.VerticalAlignment = VerticalAlignment.Top;
            var icon = ScenarioMarks.Glyph(option.Id, 24);
            icon.Foreground = Ink;
            var tile = new Grid { Children = { icon, check } };
            button.Content = tile;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
            ToolTipService.SetToolTip(button, option.Name);
            button.Click += (_, _) => { shape = option.Id; UpdateDraft(); };
            shapeButtons.Add((button, check, option.Id));
            shapes.Children.Add(button);
        }
        for (int i = 0; i < ScenarioMarks.Tones.Length; i++)
        {
            var option = ScenarioMarks.Tones[i];
            palette.ColumnDefinitions.Add(new());
            var button = SquareIconButton("色：" + option.Name, ButtonRole.Subtle);
            button.Width = double.NaN;
            button.MinWidth = 0;
            button.Height = button.MinHeight = 30;
            button.Padding = new Thickness(0);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = new CornerRadius(15);
            uint rgb = ScenarioMarks.RawColor(option.Id);
            var swatch = new Ellipse { Width = 18, Height = 18, Fill = Brush(rgb),
                Stroke = Edge, StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var check = ScenarioMarks.GlyphCode("\uE73E", 10);
            // Selective check is a state indicator, not part of the default color.
            check.Foreground = Brush(((rgb >> 16 & 255) * 299 + (rgb >> 8 & 255) * 587 + (rgb & 255) * 114) / 1000 > 145
                ? 0x231E1Bu : 0xFFFFFFu);
            button.Content = new Grid { Children = { swatch, check } };
            ToolTipService.SetToolTip(button, option.Name);
            button.Click += (_, _) => { color = option.Id; UpdateDraft(); };
            toneButtons.Add((button, check, option.Id));
            Put(palette, button, 0, i);
        }
        palette.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(palette, custom, 0, ScenarioMarks.Tones.Length);

        var actions = Stack(5, cancel, save);
        actions.Orientation = Orientation.Horizontal;
        var close = DismissIconButton(() => flyout.Hide(), label: "マーク編集を閉じる");
        var heading = Heading("マークを編集", 20);
        heading.RenderTransform = new TranslateTransform { Y = Math.Max(0, heading.FontSize * .3 - 4.5) };
        var header = Row(heading, new Grid(), close);
        var separator = new Border { Height = 1, Background = Edge };
        var page = Stack(root.Size.Height < 570 ? 2 : 6, header, preview, Text("アイコン", 16, role: FontRole.FieldLabel), shapes,
            Text("色", 16, role: FontRole.FieldLabel), palette, separator, error, Row(reset, new Grid(), actions));
        page.Width = width;
        var host = new Grid();
        host.Children.Add(page);
        var scroll = new ScrollViewer
        {
            Content = host,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(200, root.Size.Height - 64)
        };
        flyout.Content = scroll;

        reset.Click += (_, _) => { shape = color = null; UpdateDraft(); };
        cancel.Click += (_, _) => flyout.Hide();
        save.Click += (_, _) =>
        {
            if (!BoardControlsEnabled || _libraryProblem is not null) return;
            var current = _library.Get(work);
            try
            {
                if (current.MarkIcon != shape || current.MarkColor != color)
                {
                    _library.Save(current with { MarkIcon = shape, MarkColor = color });
                    UpdateVisibleMark(work);
                }
                flyout.Hide();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error.Text = "作品のマークを保存できませんでした。";
                error.Visibility = Visibility.Visible;
            }
        };

        // Keep custom color edit within the same light-dismiss surface. On narrow
        // windows this prevents a second popup or the spectrum from leaving the window.
        // The arbitrary color is committed to the mark draft only by 決定.
        StackPanel? colorPage = null;
        custom.Click += (_, _) =>
        {
            if (colorPage is not null) return;
            var picker = new ColorPicker
            {
                Color = ColorFromRgb(ScenarioMarks.RawColor(color)),
                IsAlphaEnabled = false, IsAlphaSliderVisible = false, IsAlphaTextInputVisible = false,
                IsColorChannelTextInputVisible = false, IsHexInputVisible = false,
                IsMoreButtonVisible = false, IsColorPreviewVisible = false,
                Orientation = Orientation.Vertical, MaxWidth = Math.Max(250, width - 8),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            AutomationProperties.SetName(picker, "任意色のカラーピッカー");
            var hex = new CenteredEntry { Text = ScenarioMarks.Hex(ScenarioMarks.Rgb(picker.Color)), MinWidth = 0 };
            StyleEntry(hex, 16);
            AutomationProperties.SetName(hex, "任意色のカラーコード");
            const string format = "「#」の後に半角の16進数を6桁入力\n例：#52614D";
            var invalid = Text(format, 14, ErrorText, role: FontRole.Status);
            invalid.Visibility = Visibility.Collapsed;
            AutomationProperties.SetLiveSetting(invalid, AutomationLiveSetting.Polite);
            AutomationProperties.SetHelpText(hex, format);
            var decide = Button("決定", ButtonRole.Primary);
            var back = Button("キャンセル", ButtonRole.Subtle);
            back.MinHeight = decide.MinHeight;
            back.Padding = ButtonLabelPadding(9);
            var sample = new Border { Width = 30, Height = 30, Background = Brush(ScenarioMarks.Rgb(picker.Color)),
                BorderBrush = Edge, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            bool updating = false;
            void PickerChanged()
            {
                if (updating) return;
                updating = true;
                hex.Text = ScenarioMarks.Hex(ScenarioMarks.Rgb(picker.Color));
                sample.Background = Brush(ScenarioMarks.Rgb(picker.Color));
                decide.IsEnabled = true;
                invalid.Visibility = Visibility.Collapsed;
                updating = false;
            }
            picker.ColorChanged += (_, _) => PickerChanged();
            hex.TextChanged += (_, _) =>
            {
                if (updating) return;
                decide.IsEnabled = ScenarioMarks.TryHex(hex.Text, out uint rgb);
                invalid.Visibility = decide.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
                if (!decide.IsEnabled) return;
                updating = true;
                picker.Color = ColorFromRgb(rgb);
                sample.Background = Brush(rgb);
                updating = false;
            };
            void LeaveColor(bool apply)
            {
                if (apply)
                {
                    if (!ScenarioMarks.TryHex(hex.Text, out uint rgb)) return;
                    color = ScenarioMarks.Hex(rgb);
                    UpdateDraft();
                }
                if (colorPage is { } old) host.Children.Remove(old);
                colorPage = null;
                page.Visibility = Visibility.Visible;
                scroll.ChangeView(null, 0, null, true);
                custom.Focus(FocusState.Programmatic);
            }
            back.Click += (_, _) => LeaveColor(false);
            decide.Click += (_, _) => LeaveColor(true);
            var colorActions = Stack(5, back, decide);
            colorActions.Orientation = Orientation.Horizontal;
            colorActions.HorizontalAlignment = HorizontalAlignment.Right;
            var field = Row(sample, hex, new Grid());
            // WinUI's vertical spectrum has a roughly 320px natural height. Scale
            // that control only so the hex field and both actions remain on screen.
            var spectrum = new Viewbox { Child = picker, Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                MaxHeight = Math.Clamp(root.Size.Height - 290, 100, 290),
                MaxWidth = width - 8, HorizontalAlignment = HorizontalAlignment.Center };
            colorPage = Stack(6, Heading("任意の色", 20), spectrum, field, invalid, colorActions);
            colorPage.PreviewKeyDown += (_, args) =>
            {
                if (args.Key != Windows.System.VirtualKey.Escape) return;
                args.Handled = true;
                LeaveColor(false);
            };
            colorPage.Width = width;
            page.Visibility = Visibility.Collapsed;
            host.Children.Add(colorPage);
            hex.Focus(FocusState.Programmatic);
            scroll.ChangeView(null, 0, null, true);
        };

        UpdateDraft();
        var bounds = anchor.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(anchor.ActualWidth, 0));
        flyout.Placement = root.Size.Width - bounds.X >= width + 30
            ? FlyoutPlacementMode.RightEdgeAlignedTop
            : bounds.X - anchor.ActualWidth >= width + 30
                ? FlyoutPlacementMode.LeftEdgeAlignedTop : FlyoutPlacementMode.Bottom;
        flyout.ShowAt(anchor);
    }
}
