using System.Runtime.InteropServices.WindowsRuntime;
using System.Numerics;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace IWA;

internal static class LedgerTheme
{
    // Keep native control colors when Windows supplies a contrast theme.
    private static readonly Windows.UI.ViewManagement.AccessibilitySettings Accessibility = new();
    internal static bool UseContrastTheme => Accessibility.HighContrast;

    internal const uint DefaultThemeColor = 0xFF52614D;
    internal const uint PreviousDefaultRed = 0xFF792D3A;
    internal const uint PreviousBlue = 0xFF355578;
    internal const uint PreviousGreen = 0xFF385F4B;
    // The approved scenario-board palette is the shared theme for system UI.
    // Physical scenario art, notice paper, card faces, and gameplay colors are separate.
    internal const uint WarmSurfaceLight = 0xEEE7DC, WarmSurfaceDark = 0x37312D;
    internal const uint WarmControlLight = 0xF7F0E4, WarmControlDark = 0x443A33;
    internal const uint WarmFooterLight = 0xE6DACA, WarmFooterDark = 0x312B27;
    internal const uint DefaultSelectionLight = 0xE6D5B8;
    internal const uint OverlayCharcoal = 0x312B27;
    internal static readonly SolidColorBrush Ink = Brush(0x231E1B);
    internal static readonly SolidColorBrush Muted = Brush(0x534942);
    internal static readonly SolidColorBrush Ivory = Brush(0xFFF5DF);
    internal static readonly SolidColorBrush Edge = Brush(0x997D61);
    internal static readonly SolidColorBrush Seal = Brush(0x792D3A);
    internal static readonly SolidColorBrush AccentText = Brush(0x792D3A);
    // Selection and keyboard focus are different roles, even when both are present.
    internal static readonly SolidColorBrush SelectionOutline = Brush(0x87683E);
    // Selection emphasis is scoped to the revised lists and battle/informant cards.
    // Keep the paper backgrounds, old mode selectors and focus colours independent.
    internal static readonly SolidColorBrush ActiveSelection = Brush(0x52614D);
    internal static readonly SolidColorBrush CardSelectionEdge = Brush(0x41523D);
    internal static readonly SolidColorBrush ActiveSelectionBand = Brush(0x52614D);
    internal static readonly SolidColorBrush ActiveSelectionBandInk = Brush(0xFFF5DF);
    internal static readonly SolidColorBrush FocusOutline = Brush(0x365D91);
    internal static readonly SolidColorBrush DisabledOutline = Brush(0xA49A8D);
    internal static readonly SolidColorBrush ModeSelectionOutline = Brush(0x87683E);
    internal static readonly SolidColorBrush Selection = Brush(0xEBD3CB);
    internal static readonly SolidColorBrush SelectionHover = Brush(0xE7C7BF);
    internal static readonly SolidColorBrush SelectionPressed = Brush(0xDDB8AE);
    // The status bar stays dark in both themes, so its active mode always uses the light palette.
    internal static readonly SolidColorBrush ModeSelection = Brush(0xEBD3CB);
    internal static readonly SolidColorBrush ModeSelectionHover = Brush(0xE7C7BF);
    internal static readonly SolidColorBrush ModeSelectionPressed = Brush(0xDDB8AE);
    internal static readonly SolidColorBrush ModeInk = Brush(0x231E1B);
    internal static readonly SolidColorBrush Binding = Brush(0x34212A);
    internal static readonly SolidColorBrush StatusBackground = Brush(0x3D2932);
    internal static readonly SolidColorBrush PopupPaper = Brush(0xF8ECD6);
    internal const double InspectorBackgroundOpacity = 0.95;
    internal static readonly SolidColorBrush InspectorPaper = new(ColorFromRgb(0xF8ECD6)) { Opacity = InspectorBackgroundOpacity };
    internal static readonly SolidColorBrush InjuryPaper = Brush(0x48AEAA);
    internal static readonly SolidColorBrush DangerPaper = Brush(0xFC6960);
    internal static readonly SolidColorBrush FaintPaper = Brush(0x5050AE);
    internal static readonly SolidColorBrush CardPaper = Brush(0xD2D1CB);
    // Card stock stays light enough for the original artwork even in dark mode.
    internal static readonly SolidColorBrush CharacterCardPaper = Brush(0xE2D8C7);
    internal static readonly SolidColorBrush PlainSurface = Brush(WarmSurfaceLight);
    internal static readonly SolidColorBrush RoundBadgePaper = new(ColorFromRgb(WarmControlLight)) { Opacity = .96 };
    internal static readonly SolidColorBrush BattleIntent = Brush(WarmControlLight);
    internal static readonly SolidColorBrush IntentSelected = Brush(DefaultSelectionLight);
    internal static readonly SolidColorBrush BoardBack = Brush(0x554539);
    internal static readonly SolidColorBrush QuestInk = Brush(0x352D22);
    internal static readonly SolidColorBrush QuestMuted = Brush(0x615440);
    internal static readonly SolidColorBrush CaptionPaper = Brush(WarmControlLight);
    internal static readonly SolidColorBrush FooterPaper = Brush(WarmFooterLight);
    internal static readonly SolidColorBrush PaperHover = Brush(0xEFE4C8);
    internal static readonly SolidColorBrush PaperPressed = Brush(0xDFD0AD);
    internal static readonly SolidColorBrush ErrorText = Brush(0x852E26);
    internal static ElementTheme DisplayTheme { get; private set; } = ElementTheme.Light;
    private static readonly SolidColorBrush PrimaryEdge = Brush(0x45202A);
    internal static readonly SolidColorBrush Clear = new(Microsoft.UI.Colors.Transparent);
    internal static readonly SolidColorBrush ActionHover = Brush(0x904353);
    internal static readonly SolidColorBrush ActionPressed = Brush(0x542936);
    internal static readonly SolidColorBrush PrimaryInk = Brush(0xFFF5DF);
    internal static readonly SolidColorBrush ChoiceFill = Brush(0xDFE7D9);
    internal static readonly SolidColorBrush ChoiceHover = Brush(0xD3DFCD);
    internal static readonly SolidColorBrush ChoicePressed = Brush(0xC7D7BF);
    internal static readonly SolidColorBrush PrimaryFill = Brush(0x792D3A);
    internal static readonly SolidColorBrush PrimaryFillHover = Brush(0x913D4C);
    internal static readonly SolidColorBrush PrimaryFillPressed = Brush(0x5D222E);
    private static readonly SolidColorBrush DisabledInk = Brush(0x837665);
    private static readonly LinearGradientBrush Primary = Bevel(0x65323E, 0xC69283, 0x3A1823);
    private static readonly LinearGradientBrush PrimaryHover = Bevel(0x7C3C4D, 0xD4A095, 0x4C2330);
    private static readonly LinearGradientBrush PrimaryPressed = Bevel(0x542936, 0x391A24, 0xA56964);

    private readonly record struct BevelColors(uint Face, uint Upper, uint Lower);
    private readonly record struct Palette(uint Cover, uint Accent, uint Outline, uint Selected, uint Hover, uint Pressed,
        BevelColors Button, BevelColors ButtonHover, BevelColors ButtonPressed);

    internal static void ApplyTheme(uint color, bool dark)
    {
        Palette palette = color switch
        {
            PreviousBlue => new(0x202C42, 0x355578, 0x243A56, 0xD7E3EF, 0xCADCEC, 0xB9CEE1,
                new(0x2F4C6A, 0x95AFCC, 0x1B2B43), new(0x3B5B7B, 0xACC2D7, 0x233958), new(0x2B415E, 0x20324C, 0x6E8DAF)),
            PreviousGreen => new(0x24332B, 0x385F4B, 0x233F32, 0xDCE8D9, 0xCEDECB, 0xBACFBA,
                new(0x315843, 0x97B69A, 0x1E3429), new(0x3B6650, 0xAECAAC, 0x244334), new(0x284A38, 0x21382D, 0x739B7D)),
            DefaultThemeColor => new(0x343230, 0x52614D, 0x45202A, DefaultSelectionLight, 0xE2CDAA, 0xD5BE98,
                new(0x792D3A, 0xC69283, 0x3A1823), new(0x913D4C, 0xD4A095, 0x4C2330), new(0x5D222E, 0x391A24, 0xA56964)),
            PreviousDefaultRed => new(0x343230, 0x792D3A, 0x45202A, 0xEBD3CB, 0xE7C7BF, 0xDDB8AE,
                new(0x65323E, 0xC69283, 0x3A1823), new(0x7C3C4D, 0xD4A095, 0x4C2330), new(0x542936, 0x391A24, 0xA56964)),
            _ => new(Mix(0x16161C, color, .16), Mix(0x202024, color, .30), Mix(0x16161C, color, .22),
                Mix(0xF6EDDB, color, .16), Mix(0xF6EDDB, color, .21), Mix(0xF6EDDB, color, .28),
                new(Mix(0x202024, color, .28), Mix(0xAFADB0, color, .32), Mix(0x141418, color, .18)),
                new(Mix(0x272727, color, .29), Mix(0xC6C3C6, color, .30), Mix(0x16161B, color, .24)),
                new(Mix(0x18181C, color, .25), Mix(0x101014, color, .20), Mix(0x8D898D, color, .40)))
        };
        // Dark paper needs a light button face. Keep custom hues and danger buttons independent.
        if (dark)
        {
            uint face = color == DefaultThemeColor ? 0xECA4AFu : Mix(palette.Accent, 0xFFFFFF, .60);
            uint hover = Mix(face, 0xFFFFFF, .19), pressed = Mix(face, 0x202024, .12);
            palette = palette with
            {
                Outline = pressed,
                Button = new(face, hover, pressed),
                ButtonHover = new(hover, Mix(hover, 0xFFFFFF, .20), face),
                ButtonPressed = new(pressed, pressed, face)
            };
        }
        Set(PrimaryInk, 0xFFF5DF, 0x2B1B20);
        bool custom = color != DefaultThemeColor;
        uint choicePaper = dark ? WarmSurfaceDark : WarmControlLight;
        ChoiceFill.Color = ColorFromRgb(Mix(choicePaper, palette.Accent, dark ? .52 : .15));
        ChoiceHover.Color = ColorFromRgb(Mix(choicePaper, palette.Accent, dark ? .66 : .20));
        ChoicePressed.Color = ColorFromRgb(Mix(choicePaper, palette.Accent, dark ? .79 : .25));
        DisplayTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        Seal.Color = ColorFromRgb(palette.Accent);
        ActionHover.Color = ColorFromRgb(Mix(palette.Accent, 0xFFFFFF, .10));
        ActionPressed.Color = ColorFromRgb(Mix(palette.Accent, 0x000000, .24));
        // Only the default theme uses the icon's burgundy independently of the UI accent.
        PrimaryFill.Color = dark || !custom ? ColorFromRgb(palette.Button.Face) : Seal.Color;
        PrimaryFillHover.Color = dark || !custom ? ColorFromRgb(palette.ButtonHover.Face) : ActionHover.Color;
        PrimaryFillPressed.Color = dark || !custom ? ColorFromRgb(palette.ButtonPressed.Face) : ActionPressed.Color;
        Set(DisabledInk, 0x746A5E, 0xB5AA9E);
        Set(DisabledOutline, 0xA49A8D, 0x796D63);
        Set(FocusOutline, 0x365D91, 0xA2BBF1);
        SelectionOutline.Color = ColorFromRgb(color == DefaultThemeColor
            ? (dark ? 0xC2A675u : 0x87683Eu) : (dark ? Mix(0xFFFFFF, color, .37) : palette.Accent));
        ModeSelectionOutline.Color = ColorFromRgb(color == DefaultThemeColor ? 0x87683Eu : palette.Accent);
        ActiveSelection.Color = ColorFromRgb(dark ? (color == DefaultThemeColor ? 0xA9C29Bu : Mix(palette.Accent, 0xFFFFFF, .55)) : palette.Accent);
        CardSelectionEdge.Color = ColorFromRgb(Mix(palette.Accent, 0x202024, .17));
        ActiveSelectionBand.Color = ActiveSelection.Color;
        Set(ActiveSelectionBandInk, 0xFFF5DF, 0x292721);
        AccentText.Color = ColorFromRgb(dark ? Mix(0xFFFFFF, color, .37) : palette.Accent);
        Binding.Color = ColorFromRgb(palette.Cover);
        StatusBackground.Color = ColorFromRgb(0x242527);
        PrimaryEdge.Color = ColorFromRgb(palette.Outline);
        ModeSelection.Color = IntentSelected.Color = ColorFromRgb(palette.Selected);
        ModeSelectionHover.Color = ColorFromRgb(palette.Hover);
        ModeSelectionPressed.Color = ColorFromRgb(palette.Pressed);
        Selection.Color = ColorFromRgb(dark ? (color == DefaultThemeColor ? 0x514A3Fu : Mix(0x343230, color, .20)) : palette.Selected);
        SelectionHover.Color = ColorFromRgb(dark ? (color == DefaultThemeColor ? 0x575044u : Mix(0x343230, color, .25)) : palette.Hover);
        SelectionPressed.Color = ColorFromRgb(dark ? (color == DefaultThemeColor ? 0x494337u : Mix(0x343230, color, .30)) : palette.Pressed);
        foreach (var (brush, selection) in new[] { (SelectedPaperButton, Selection), (SelectedPaperButtonHover, SelectionHover), (SelectedPaperButtonPressed, SelectionPressed) })
            foreach (var stop in brush.GradientStops) stop.Color = selection.Color;
        Recolor(Primary, palette.Button);
        Recolor(PrimaryHover, palette.ButtonHover);
        Recolor(PrimaryPressed, palette.ButtonPressed);
        Set(Ink, 0x292721, 0xF1EEE7);
        Set(Muted, 0x514D46, 0xC9C4B9);
        Set(PopupPaper, WarmControlLight, WarmSurfaceDark);
        Set(InspectorPaper, WarmSurfaceLight, WarmSurfaceDark);
        Set(InjuryPaper, 0x48AEAA, 0x155856);
        Set(DangerPaper, 0xFC6960, 0x8D302E);
        Set(FaintPaper, 0x5050AE, 0x323477);
        Set(CardPaper, 0xD2D1CB, 0x383532);
        Set(CharacterCardPaper, 0xE2D8C7, 0xD0C4B1);
        Set(PlainSurface, WarmSurfaceLight, WarmSurfaceDark);
        Set(RoundBadgePaper, WarmControlLight, WarmFooterDark);
        Set(BattleIntent, WarmControlLight, WarmControlDark);
        Set(CaptionPaper, WarmControlLight, WarmControlDark);
        Set(FooterPaper, WarmFooterLight, WarmFooterDark);
        Set(PaperHover, 0xF1E5D3, 0x4B4037);
        Set(PaperPressed, WarmFooterLight, 0x514A3F);
        Set(ErrorText, 0x852E26, 0xFFADA3);
        Set(ButtonDisabled, WarmFooterLight, 0x403833);
        Recolor(PaperButton, dark ? new(WarmControlDark, 0x73665B, WarmFooterDark) : new(WarmSurfaceLight, WarmControlLight, 0xB5A18A));
        Recolor(PaperButtonHover, dark ? new(0x514A3F, 0x8B8175, WarmSurfaceDark) : new(0xF1E5D3, 0xFFFAF0, 0xB7A68F));
        Recolor(PaperButtonPressed, dark ? new(WarmFooterDark, 0x27221F, 0x71695F) : new(WarmFooterLight, 0xB5A18A, WarmControlLight));
        if (Paper.IsValueCreated) Paper.Value.ImageSource = dark ? DarkPaper.Value : LightPaper.Value;

        void Set(SolidColorBrush brush, uint light, uint shadow) => brush.Color = ColorFromRgb(dark ? shadow : light);

        static void Recolor(LinearGradientBrush brush, BevelColors colors)
        {
            brush.GradientStops[0].Color = ColorFromRgb(colors.Upper);
            brush.GradientStops[1].Color = brush.GradientStops[2].Color = ColorFromRgb(colors.Face);
            brush.GradientStops[3].Color = ColorFromRgb(colors.Lower);
        }
    }

    private static uint Mix(uint baseColor, uint tint, double amount)
    {
        uint Channel(int shift) => (uint)Math.Round(((baseColor >> shift) & 255) * (1 - amount) + ((tint >> shift) & 255) * amount);
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    private static readonly SolidColorBrush Brass = Brush(0x9D764B);
    private static readonly SolidColorBrush BrassLight = Brush(0xE6C48E);
    // Raised member selectors use the same brush type for every visual state.
    private static readonly LinearGradientBrush SelectedPaperButton = Bevel(DefaultSelectionLight, DefaultSelectionLight, DefaultSelectionLight);
    private static readonly LinearGradientBrush SelectedPaperButtonHover = Bevel(DefaultSelectionLight, DefaultSelectionLight, DefaultSelectionLight);
    private static readonly LinearGradientBrush SelectedPaperButtonPressed = Bevel(DefaultSelectionLight, DefaultSelectionLight, DefaultSelectionLight);
    private static readonly LinearGradientBrush PaperButton = Bevel(0xE8D7BB, 0xFFF5DC, 0xB49976);
    private static readonly LinearGradientBrush PaperButtonHover = Bevel(0xF3E4CB, 0xFFF9E9, 0xBA9B75);
    private static readonly LinearGradientBrush PaperButtonPressed = Bevel(0xDFC7A8, 0xAE916D, 0xFAEAD2);
    private static readonly SolidColorBrush ButtonDisabled = Brush(0xD8CBB6);

    private static readonly Lazy<WriteableBitmap> LightPaper = new(() => CreatePaper(dark: false));
    private static readonly Lazy<WriteableBitmap> DarkPaper = new(() => CreatePaper(dark: true));
    private static readonly Lazy<ImageBrush> Paper = new(() => new ImageBrush
    {
        ImageSource = DisplayTheme == ElementTheme.Dark ? DarkPaper.Value : LightPaper.Value,
        Stretch = Stretch.Fill
    });
    internal const double PartyCoverWidth = 1440;
    internal const double CoverMargin = 14;
    private const double CoverEdge = 2, CoverPadding = 3, CoverInnerMargin = 5;
    private const double PageInnerMargin = 6, PageHorizontalPadding = 19, FrameRule = 1;
    internal const double CoverContentInset = CoverEdge + CoverPadding + CoverInnerMargin + FrameRule;
    internal const double PageContentInset = 2 * FrameRule + PageInnerMargin + PageHorizontalPadding;

    internal static Border Cover(UIElement child, double width = 1140, double height = 650)
    {
        var binding = new Grid();
        binding.Children.Add(new Border { Child = child, BorderBrush = Brass,
            BorderThickness = new Thickness(FrameRule), Margin = new Thickness(CoverInnerMargin) });
        foreach (var horizontal in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
        foreach (var vertical in new[] { VerticalAlignment.Top, VerticalAlignment.Bottom })
        {
            bool left = horizontal == HorizontalAlignment.Left;
            bool top = vertical == VerticalAlignment.Top;
            binding.Children.Add(new Border
            {
                IsHitTestVisible = false, Width = 24, Height = 24,
                HorizontalAlignment = horizontal, VerticalAlignment = vertical,
                BorderBrush = BrassLight,
                BorderThickness = new Thickness(left ? 2 : 0, top ? 2 : 0, left ? 0 : 2, top ? 0 : 2)
            });
            binding.Children.Add(new Border
            {
                IsHitTestVisible = false, Width = 3, Height = 3, Background = BrassLight,
                HorizontalAlignment = horizontal, VerticalAlignment = vertical, Margin = new Thickness(2)
            });
        }
        return new Border
        {
            Child = binding, Background = Binding, BorderBrush = Brush(0x201616),
            BorderThickness = new Thickness(CoverEdge), Padding = new Thickness(CoverPadding),
            Margin = new Thickness(CoverMargin), MaxWidth = width, MaxHeight = height
        };
    }

    // Index pages use the same binding and corner marks as the inn, but only
    // one frame and a quiet paper texture behind the lists. No nested page inset.
    internal static Border IndexPage(UIElement child, double width = double.PositiveInfinity, double height = double.PositiveInfinity)
    {
        var page = new Grid { Background = PlainSurface };
        if (!UseContrastTheme)
            page.Children.Add(new Canvas { IsHitTestVisible = false, Background = Paper.Value, Opacity = .24 });
        page.Children.Add(child);
        var cover = Cover(page, width + 12, height);
        cover.Margin = new Thickness(6);
        return cover;
    }

    // SelectorBar keeps its native selection, keyboard and automation behavior.
    // This resource is the WinUI 2.7 SelectorBarItemPill fill, not a focus color.
    internal static void StyleIndexTabs(SelectorBar tabs, bool emphasized = false)
    {
        if (!UseContrastTheme) tabs.Resources["SelectorBarItemPillFill"] = emphasized ? ActiveSelection : SelectionOutline;
        if (emphasized)
        {
            if (!UseContrastTheme) tabs.Resources["SelectorBarItemForegroundSelected"] = ActiveSelection;
            void Update()
            {
                foreach (var item in tabs.Items)
                    item.FontWeight = item == tabs.SelectedItem ? FontWeights.SemiBold : FontWeights.Normal;
            }
            tabs.SelectionChanged += (_, _) => Update();
            tabs.Loaded += (_, _) => Update();
        }
    }

    internal static Border IndexHeader(UIElement child) => new()
    {
        Child = child, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(16, 4, 16, 4)
    };

    internal static SolidColorBrush FooterRule => Brass;

    internal static Border Footer(UIElement child) => new()
    {
        Child = child, Background = FooterPaper, BorderBrush = FooterRule,
        BorderThickness = new Thickness(0, 2, 0, 0), Padding = new Thickness(18, 8, 18, 8)
    };

    internal static ScrollViewer ScrollPage(FrameworkElement child)
    {
        child.VerticalAlignment = VerticalAlignment.Center;
        // Let the viewport stretch the host. The Grid centers its width-capped cover in that full width.
        var viewportContent = new Grid();
        viewportContent.Children.Add(child);
        return new ScrollViewer
        {
            Content = viewportContent, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    internal static SymbolIcon Icon(Symbol symbol) => new(symbol)
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false
    };

    internal static Button IconButton(Symbol symbol, string label, Action? action = null) =>
        IconButton(Icon(symbol), label, action);

    internal static Button IconButton(FrameworkElement icon, string label, Action? action = null)
    {
        var button = Button(label, action, accessibleName: label);
        button.Content = icon;
        button.MinWidth = 44;
        button.Padding = new Thickness(8);
        return button;
    }

    internal const double ActionGlyphSize = 20;

    internal static Viewbox ActionGlyph(Symbol symbol, double size = ActionGlyphSize) =>
        new() { Width = size, Height = size, Child = Icon(symbol), IsHitTestVisible = false };

    internal static Button DismissIconButton(Action? action = null, ButtonRole role = ButtonRole.Subtle,
        string label = "閉じる")
    {
        var button = SquareIconButton(label, role, action);
        SetDismissGlyph(button, label);
        return button;
    }

    internal static void SetDismissGlyph(Button button, string label = "閉じる")
    {
        button.Content = ActionGlyph(Symbol.Cancel);
        AutomationProperties.SetName(button, label);
    }

    internal static Button StepIconButton(bool forward, string label, Action action, ButtonRole role = ButtonRole.Subtle)
    {
        var button = SquareIconButton(label, role, action);
        var font = Application.Current.Resources.TryGetValue("SymbolThemeFontFamily", out var current) && current is FontFamily family
            ? family : new FontFamily(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? "Segoe Fluent Icons" : "Segoe MDL2 Assets");
        button.Content = new FontIcon
        {
            Glyph = forward ? "\uE76C" : "\uE76B", FontFamily = font, FontSize = ActionGlyphSize,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        return button;
    }

    internal static void SetHeaderActionContent(Button button, Symbol symbol, string label)
    {
        var text = new TextBlock { Text = label, FontFamily = button.FontFamily, FontSize = button.FontSize,
            TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
        var glyph = ActionGlyph(symbol, 18);
        glyph.VerticalAlignment = VerticalAlignment.Center;
        // The button's label padding compensates for the Mincho line box; the symbol uses its own centered metrics.
        glyph.RenderTransform = new TranslateTransform { Y = -2 };
        button.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center, Children = { glyph, text }
        };
    }

    internal static Button CompactIconButton(Symbol symbol, string label, Action? action = null)
    {
        var button = SquareIconButton(label, ButtonRole.Subtle, action);
        SetIconState(button, symbol, label, false, "");
        return button;
    }

    internal static Button SquareIconButton(string label, ButtonRole role, Action? action = null)
    {
        var button = Button(label, role, action, accessibleName: label);
        button.MinWidth = button.Width = IconSize;
        button.MinHeight = IconSize;
        button.Padding = new Thickness(0);
        return button;
    }

    // Keep the button and its automation identity when a toggle changes its glyph.
    internal static void SetIconState(Button button, Symbol symbol, string label, bool selected, string status)
    {
        button.Content = ActionGlyph(symbol);
        ApplySelectionPalette(button, selected, tab: true);
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetItemStatus(button, status);
    }

    // The native indicator is not visible on all of our custom list item layouts.
    // A stripe in the existing left padding is independent of the focus border.
    private sealed class RowSelectionState { internal Border? Mark; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListViewItem, RowSelectionState> RowSelectionStates = new();

    internal static void AccentRow(Grid row, ListViewItem item)
    {
        if (UseContrastTheme) return;
        var mark = new Border
        {
            Width = 4, Height = 24, CornerRadius = new CornerRadius(2),
            Background = ActiveSelection, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-8,0,0,0),
            IsHitTestVisible = false,
        };
        if (row.ColumnDefinitions.Count > 1) Grid.SetColumnSpan(mark,row.ColumnDefinitions.Count);
        if (row.RowDefinitions.Count > 1) Grid.SetRowSpan(mark,row.RowDefinitions.Count);
        AutomationProperties.SetAccessibilityView(mark,Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        row.Children.Add(mark);
        var state = RowSelectionStates.GetValue(item, container =>
        {
            var created = new RowSelectionState();
            void Update(DependencyObject sender, DependencyProperty _)
            {
                if (created.Mark is { } stripe)
                    stripe.Visibility = container.IsSelected && container.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            }
            container.RegisterPropertyChangedCallback(ListViewItem.IsSelectedProperty,Update);
            container.RegisterPropertyChangedCallback(Control.IsEnabledProperty,Update);
            return created;
        });
        state.Mark = mark;
        mark.Visibility = item.IsSelected && item.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static void StyleList(ListView list, bool emphasizedSelection = false)
    {
        if (!UseContrastTheme || !emphasizedSelection)
        {
            list.Resources["ListViewItemBackgroundPointerOver"] = PaperHover;
            list.Resources["ListViewItemBackgroundPressed"] = PaperPressed;
            list.Resources["ListViewItemBackgroundSelected"] = Selection;
            list.Resources["ListViewItemBackgroundSelectedPointerOver"] = SelectionHover;
            list.Resources["ListViewItemBackgroundSelectedPressed"] = SelectionPressed;
            if (!UseContrastTheme)
            {
                list.Resources["ListViewItemSelectionIndicatorBrush"] = emphasizedSelection ? ActiveSelection : SelectionOutline;
                if (emphasizedSelection)
                    list.Resources["ListViewItemSelectionIndicatorVisualEnabled"] = false; // AccentRow supplies it.
            }
            list.Resources["ListViewItemForegroundDisabled"] = DisabledInk;
            list.Resources["ListViewItemBackgroundDisabled"] = ButtonDisabled;
            list.Foreground = Ink;
        }
        list.FontFamily = UiFonts.For(FontRole.ListItem);
        list.FontSize = UiFonts.Size(FontRole.ListItem, 19);
        list.ItemContainerStyle = new Style(typeof(ListViewItem))
        {
            Setters =
            {
                new Setter(FrameworkElement.MinHeightProperty, 50d),
                new Setter(Control.FontFamilyProperty, list.FontFamily),
                new Setter(Control.FontSizeProperty, list.FontSize),
                new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(Control.PaddingProperty, new Thickness(12, 6, 12, 6)),
                new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1))
            }
        };
        if (!UseContrastTheme || !emphasizedSelection)
        {
            list.ItemContainerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Edge));
            list.ItemContainerStyle.Setters.Add(new Setter(FrameworkElement.FocusVisualPrimaryBrushProperty, FocusOutline));
            list.ItemContainerStyle.Setters.Add(new Setter(FrameworkElement.FocusVisualSecondaryBrushProperty, PopupPaper));
        }
    }

    internal static void StyleEntry(TextBox entry, double size, double minHeight = 44)
    {
        entry.MinHeight = minHeight;
        ApplyEntryPalette(entry);
        entry.BorderThickness = new Thickness(0, 0, 0, 1);
        entry.CornerRadius = new CornerRadius(0);
        entry.FontFamily = UiFonts.For(FontRole.Input);
        entry.FontSize = UiFonts.Size(FontRole.Input, size);
        if (entry is CenteredEntry centered) centered.AlignMinchoEntry = true;
        entry.Padding = minHeight == FieldHeight ? new Thickness(4, 2, 4, 2) : new Thickness(4, 4, 4, 4);
    }

    internal static void ApplyEntryPalette(TextBox entry)
    {
        if (UseContrastTheme) return;
        entry.Foreground = Ink;
        entry.Background = CaptionPaper;
        entry.BorderBrush = Edge;
        entry.SelectionHighlightColor = Seal;
        entry.Resources["TextControlBackgroundPointerOver"] = CaptionPaper;
        entry.Resources["TextControlBackgroundFocused"] = CaptionPaper;
        entry.Resources["TextControlBorderBrushFocused"] = Seal;
        entry.Resources["TextControlForegroundPointerOver"] = Ink;
        entry.Resources["TextControlForegroundFocused"] = Ink;
        entry.Resources["TextControlPlaceholderForeground"] = Muted;
        entry.Resources["TextControlPlaceholderForegroundPointerOver"] = Muted;
        entry.Resources["TextControlPlaceholderForegroundFocused"] = Muted;
    }

    internal sealed class CenteredEntry : TextBox
    {
        // WinUI paints the editable text and the placeholder using different template parts.
        internal double EditorOpticalOffset { get; init; }
        internal double PlaceholderOpticalOffset { get; init; }
        internal bool AlignMinchoEntry { get; set; }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            // The WinUI TextBox template doesn't bind these parts to VerticalContentAlignment.
            bool mincho = AlignMinchoEntry && FontFamily.Source == "Yu Mincho";
            if (mincho)
            {
                // The placeholder and editor have different native desired
                // heights. Fix the single-line field's height independently
                // of its value so typing never moves the rest of the screen.
                if (!AcceptsReturn && double.IsNaN(Height))
                    Height = Math.Max(MinHeight, Math.Ceiling(FontSize * 1.7 + Padding.Top + Padding.Bottom + 4));
            }
            CenterPart("ContentElement", EditorOpticalOffset + (mincho ? Math.Round(FontSize * .10, 1) : 0));
            CenterPart("PlaceholderTextContentPresenter", PlaceholderOpticalOffset + (mincho ? Math.Round(FontSize * .24, 1) : 0));
        }

        private void CenterPart(string name, double opticalOffset)
        {
            if (GetTemplateChild(name) is not FrameworkElement part) return;
            part.VerticalAlignment = VerticalAlignment.Center;
            if (opticalOffset != 0) part.RenderTransform = new TranslateTransform { Y = opticalOffset };
        }
    }

    internal static void StylePaperComboBox(ComboBox combo, bool standardSize = false, bool flat = false)
    {
        if (standardSize)
        {
            combo.MinHeight = FieldHeight;
            combo.Padding = new Thickness(8, 2, 0, 2);
            combo.FontFamily = UiFonts.For(FontRole.Input);
            combo.FontSize = UiFonts.Size(FontRole.Input, 15);
            combo.UseSystemFocusVisuals = true;
        }
        if (UseContrastTheme) return;
        combo.Background = flat ? CaptionPaper : PaperButton;
        combo.Foreground = Ink;
        combo.BorderBrush = flat ? Edge : Brass;
        combo.BorderThickness = new Thickness(1);
        combo.CornerRadius = new CornerRadius(2);
        var resources = combo.Resources;
        resources["ComboBoxBackgroundPointerOver"] = flat ? PaperHover : PaperButtonHover;
        resources["ComboBoxBackgroundPressed"] = flat ? PaperPressed : PaperButtonPressed;
        resources["ComboBoxBackgroundDisabled"] = ButtonDisabled;
        resources["ComboBoxBorderBrushPointerOver"] = Brass;
        resources["ComboBoxBorderBrushPressed"] = Brass;
        resources["ComboBoxBorderBrushDisabled"] = DisabledOutline;
        resources["ComboBoxForegroundDisabled"] = DisabledInk;
        ApplyFocusPalette(combo);
        resources["ComboBoxDropDownGlyphForeground"] = Muted;
        combo.ItemContainerStyle = new Style(typeof(ComboBoxItem))
        {
            BasedOn = combo.ItemContainerStyle,
            Setters =
            {
                new Setter(Control.TemplateProperty, Application.Current.Resources["PaperOption"]),
                new Setter(FrameworkElement.FocusVisualPrimaryBrushProperty, FocusOutline),
                new Setter(FrameworkElement.FocusVisualSecondaryBrushProperty, PopupPaper),
                new Setter(Control.ForegroundProperty, Ink),
                new Setter(Control.FontFamilyProperty, UiFonts.For(FontRole.MenuItem)),
                new Setter(Control.FontSizeProperty, combo.FontSize)
            }
        };
    }

    // Popups have their own visual root. Share the live theme brushes with their templates,
    // including submenus and item containers created after the screen has loaded.
    internal static void InstallPopupResources(ResourceDictionary resources)
    {
        // Install after XAML has initialized, alongside the other live theme
        // resources. SymbolThemeFontFamily remains the system icon font.
        resources["ContentControlThemeFontFamily"] = UiFonts.For(FontRole.Body);
        resources["ComboBoxDropDownBackground"] = PopupPaper;
        resources["ComboBoxDropDownBorderBrush"] = Brass;
        resources["MenuFlyoutPresenterBackground"] = PopupPaper;
        resources["MenuFlyoutPresenterBorderBrush"] = Brass;
        resources["FlyoutPresenterBackground"] = PopupPaper;
        resources["OverlayCornerRadius"] = new CornerRadius(3);
        foreach (string item in new[] { "MenuFlyoutItem", "MenuFlyoutSubItem" })
        {
            resources[item + "Foreground"] = Ink;
            resources[item + "ForegroundPointerOver"] = Ink;
            resources[item + "ForegroundPressed"] = Ink;
            resources[item + "ForegroundDisabled"] = DisabledInk;
            resources[item + "BackgroundPointerOver"] = PaperHover;
            resources[item + "BackgroundPressed"] = PaperPressed;
        }
        resources["MenuFlyoutSubItemBackgroundSubMenuOpened"] = Selection;
        resources["MenuFlyoutSubItemForegroundSubMenuOpened"] = Ink;
        resources["PaperOptionHover"] = PaperHover;
        resources["PaperOptionPressed"] = PaperPressed;
        resources["PaperOptionSelected"] = Selection;
        resources["PaperOptionSelectedHover"] = SelectionHover;
        resources["PaperOptionSelectedPressed"] = SelectionPressed;
        resources["PaperOptionSelectionOutline"] = SelectionOutline;
        resources["PaperOptionDisabledInk"] = DisabledInk;
        resources["PaperOptionDisabledBackground"] = ButtonDisabled;
    }

    internal static ComboBox PaperSelector(string accessibleName, string[]? options = null,
        bool compact = false, double controlHeight = 44, double fontSize = 16)
    {
        var combo = new AnchoredPaperComboBox
        {
            MinHeight = controlHeight,
            Padding = new Thickness(12, 5, 0, 1),
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = UiFonts.For(FontRole.Button),
            FontSize = UiFonts.Size(FontRole.Button, fontSize),
            VerticalAlignment = VerticalAlignment.Center,
            ItemContainerStyle = new Style(typeof(ComboBoxItem))
            {
                Setters =
                {
                    new Setter(FrameworkElement.MinHeightProperty, Math.Max(36, controlHeight)),
                    new Setter(Control.PaddingProperty, new Thickness(6, 3, 12, 1)),
                    new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                    new Setter(Control.CornerRadiusProperty, new CornerRadius(2))
                }
            }
        };
        StylePaperComboBox(combo, flat: true);
        AutomationProperties.SetName(combo, accessibleName);
        if (options is { Length: > 0 })
        {
            combo.ItemsSource = options;
            combo.SelectedIndex = 0;
        }
        if (compact && options is not null) ReserveCompactSelectorWidth(combo, options);
        return combo;
    }

    // Preserve native selection, keyboard and accessibility behavior with a separate popup.
    private sealed class AnchoredPaperComboBox : ComboBox
    {
        public AnchoredPaperComboBox()
        {
            // WinUI clears the field when the selected row would normally cover it.
            // Only repeat plain strings. A visual item must stay in its native parent.
            DropDownOpened += (_, _) =>
            {
                if (SelectedItem is string label && GetTemplateChild("ContentPresenter") is ContentPresenter presenter)
                    presenter.Content = label;
            };
        }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            if (GetTemplateChild("Popup") is not Popup popup) return;
            // The control bounds include the focus highlight outside the visible border.
            popup.PlacementTarget = GetTemplateChild("Background") as FrameworkElement ?? this;
            popup.DesiredPlacement = PopupPlacementMode.BottomEdgeAlignedLeft;
            // ComboBox rewrites the offsets after DropDownOpened to put the selected
            // row over the field. Let Popup placement alone handle screen edges.
            popup.RegisterPropertyChangedCallback(Popup.VerticalOffsetProperty, ResetOffset);
            popup.RegisterPropertyChangedCallback(Popup.HorizontalOffsetProperty, ResetOffset);
        }

        private static void ResetOffset(DependencyObject sender, DependencyProperty property)
        {
            if ((double)sender.GetValue(property) != 0)
                sender.SetValue(property, 0d);
        }
    }

    internal static void ReserveCompactSelectorWidth(ComboBox combo, IEnumerable<string>? options = null)
    {
        // The compact field must keep its width while WinUI moves the selected label into the popup.
        const double chevronColumn = 38; // WinUI ComboBox template.
        combo.MinWidth = (options ?? combo.Items.OfType<string>()).Select(option =>
        {
            var label = new TextBlock { Text = option, FontFamily = combo.FontFamily, FontSize = combo.FontSize };
            label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(label.DesiredSize.Width + combo.Padding.Left + combo.Padding.Right + chevronColumn);
        }).DefaultIfEmpty(chevronColumn).Max();
    }

    internal static void AlignNavigationTitle(TextBlock title)
    {
        title.VerticalAlignment = VerticalAlignment.Center;
        // Yu Mincho's visible glyphs sit above the line-box center; align them to the arrow, not the box.
        title.RenderTransform = new TranslateTransform { Y = Math.Clamp(Math.Round(title.FontSize / 5), 3, 8) };
    }

    internal static Grid NavigationHeader(Button back, TextBlock title, FrameworkElement? accessory = null,
        double spacing = 8)
    {
        back.VerticalAlignment = VerticalAlignment.Center;
        AlignNavigationTitle(title);
        var header = new Grid { ColumnSpacing = spacing };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(title, 1);
        header.Children.Add(back);
        header.Children.Add(title);
        if (accessory is not null)
        {
            accessory.VerticalAlignment = VerticalAlignment.Center;
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(accessory, 2);
            header.Children.Add(accessory);
        }
        return header;
    }

    internal static LedgerPage Page(UIElement child, bool right = false, bool compact = false) => new(child, right, compact);

    internal sealed class LedgerPage : Grid
    {
        private readonly Border _inset;
        private readonly Border? _gutter;
        private readonly LinearGradientBrush? _gutterShade;

        internal double VerticalInsets => BorderThickness.Top + BorderThickness.Bottom +
            _inset.BorderThickness.Top + _inset.BorderThickness.Bottom +
            _inset.Margin.Top + _inset.Margin.Bottom + _inset.Padding.Top + _inset.Padding.Bottom;

        internal LedgerPage(UIElement child, bool right, bool compact)
        {
            Background = Brush(0xF0E5D0);
            BorderBrush = Edge;
            BorderThickness = new Thickness(FrameRule);
            AddPaper(this);
            _inset = new Border { Child = child, BorderBrush = Edge, BorderThickness = new Thickness(FrameRule),
                Padding = new Thickness(PageHorizontalPadding, compact ? 6 : 14, PageHorizontalPadding, compact ? 6 : 12),
                Margin = new Thickness(PageInnerMargin) };
            if (right)
            {
                _gutterShade = new LinearGradientBrush
                {
                    GradientStops =
                    [
                        new GradientStop { Color = Color.FromArgb(110, 53, 34, 32), Offset = 0 },
                        new GradientStop { Color = Color.FromArgb(0, 53, 34, 32), Offset = 1 }
                    ]
                };
                _gutter = new Border { Background = _gutterShade, IsHitTestVisible = false };
                Children.Add(_gutter);
                SetGutter(stacked: false);
            }
            Children.Add(_inset);
        }

        // In a spread, the cover already supplies the decorative perimeter.
        // Retain the inset geometry and the binding shadow, but paint only the page boundary.
        internal void QuietFrame() => _inset.BorderBrush = Clear;

        internal void SetGutter(bool stacked)
        {
            if (_gutter is null || _gutterShade is null) return;
            if (stacked)
            {
                _gutter.Width = double.NaN;
                _gutter.Height = 15;
                _gutter.HorizontalAlignment = HorizontalAlignment.Stretch;
                _gutter.VerticalAlignment = VerticalAlignment.Top;
                _gutterShade.StartPoint = new Windows.Foundation.Point(0.5, 0);
                _gutterShade.EndPoint = new Windows.Foundation.Point(0.5, 1);
                _inset.BorderThickness = new Thickness(1, 0, 1, 1);
                _inset.Margin = new Thickness(6, 0, 6, 6);
                _inset.Padding = new Thickness(19, 20, 19, 12);
            }
            else
            {
                _gutter.Width = 15;
                _gutter.Height = double.NaN;
                _gutter.HorizontalAlignment = HorizontalAlignment.Left;
                _gutter.VerticalAlignment = VerticalAlignment.Stretch;
                _gutterShade.StartPoint = new Windows.Foundation.Point(0, 0.5);
                _gutterShade.EndPoint = new Windows.Foundation.Point(1, 0.5);
                _inset.BorderThickness = new Thickness(0, 1, 1, 1);
                _inset.Margin = new Thickness(0, 6, 6, 6);
                _inset.Padding = new Thickness(20, 14, 19, 12);
            }
        }
    }

    private static void AddPaper(Grid page)
    {
        page.Children.Add(new Canvas { IsHitTestVisible = false, Background = Paper.Value });
    }

    private static WriteableBitmap CreatePaper(bool dark)
    {
        const int size = 512;
        var paper = new WriteableBitmap(size, size);
        var random = new Random(2619);
        byte[] pixels = new byte[size * size * 4];
        var mottling = new double[18, 18];
        for (int y = 0; y < 18; y++)
        for (int x = 0; x < 18; x++)
            mottling[x, y] = random.NextDouble();
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double u = x / (double)size;
            double v = y / (double)size;
            int column = (int)(u * 17);
            int row = (int)(v * 17);
            double h = u * 17 - column;
            double k = v * 17 - row;
            double cloud = (mottling[column, row] * (1 - h) + mottling[column + 1, row] * h) * (1 - k)
                + (mottling[column, row + 1] * (1 - h) + mottling[column + 1, row + 1] * h) * k;
            double edge = Math.Min(Math.Min(u, 1 - u), Math.Min(v, 1 - v));
            double wear = Math.Max(0, 1 - edge * (13 + cloud * 8));
            double light = Math.Max(0, 1 - Math.Pow((u - 0.43) * 1.48, 2) - Math.Pow((v - 0.37) * 1.33, 2));
            double tone = 7 * light + 11 * (cloud - 0.5) + random.Next(-4, 5) - 27 * wear * wear;
            int offset = (y * size + x) * 4;
            pixels[offset] = (byte)Math.Clamp(dark ? 45 + tone * .25 : 220 + tone - wear * 8, 0, 255);
            pixels[offset + 1] = (byte)Math.Clamp(dark ? 49 + tone * .25 : 231 + tone - wear * 4, 0, 255);
            pixels[offset + 2] = (byte)Math.Clamp(dark ? 55 + tone * .25 : 238 + tone, 0, 255);
            pixels[offset + 3] = 255;
        }
        using var buffer = paper.PixelBuffer.AsStream();
        buffer.Write(pixels);
        paper.Invalidate();
        return paper;
    }

    // The notice is a physical sheet even in dark mode. This original texture
    // is generated locally and contains no scenario or third-party assets.
    private static readonly Lazy<WriteableBitmap> NoticePaper = new(CreateNoticePaper);
    internal static ImageBrush NoticeSheet() => new() { ImageSource = NoticePaper.Value, Stretch = Stretch.Fill };

    private static WriteableBitmap CreateNoticePaper()
    {
        const int size = 512;
        var image = new WriteableBitmap(size, size);
        var random = new Random(2905);
        var coarse = new double[19, 19];
        for (int y = 0; y < 19; y++)
        for (int x = 0; x < 19; x++) coarse[x, y] = random.NextDouble();
        byte[] pixels = new byte[size * size * 4];
        double EdgeAt(double v, double seed) => 2.8 + Math.Sin(v * 31 + seed) * 1.15 +
            Math.Sin(v * 147 + seed * 3) * .48 + Math.Sin(v * 397 + seed) * .35;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double u = x / (double)size, v = y / (double)size;
            double edge = Math.Min(Math.Min(x - EdgeAt(v, 1), size - 1 - x - EdgeAt(v, 3)),
                Math.Min(y - EdgeAt(u, 8), size - 1 - y - EdgeAt(u, 9)));
            if (edge < 0) continue;
            int col = (int)(u * 18), row = (int)(v * 18);
            double fx = u * 18 - col, fy = v * 18 - row;
            double cloud = (coarse[col,row] * (1-fx) + coarse[col+1,row]*fx)*(1-fy)
                + (coarse[col,row+1]*(1-fx)+coarse[col+1,row+1]*fx)*fy;
            double wear = Math.Exp(-edge / (14 + cloud * 11));
            double tone = 20 * (cloud - .5) - 22 * wear + random.Next(-7, 8);
            // Sparse, irregular fibres and warm undertones rather than yellow stains.
            if (random.Next(16) == 0) tone -= 9;
            int i = (y * size + x) * 4;
            pixels[i] = (byte)Math.Clamp(184 + tone, 0, 255);
            pixels[i + 1] = (byte)Math.Clamp(203 + tone, 0, 255);
            pixels[i + 2] = (byte)Math.Clamp(217 + tone, 0, 255);
            pixels[i + 3] = 255;
            // Small dull tacks, with an uneven highlight, at the top corners.
            double tack = Math.Min(Math.Pow(x - 20, 2), Math.Pow(x - (size - 21), 2)) + Math.Pow(y - 13, 2);
            if (tack < 10)
            {
                int metal = tack < 3 && y < 13 ? 121 : 75;
                pixels[i] = (byte)(metal - 16); pixels[i + 1] = (byte)(metal - 7); pixels[i + 2] = (byte)metal;
            }
        }
        using var buffer = image.PixelBuffer.AsStream();
        buffer.Write(pixels); image.Invalidate();
        return image;
    }

    internal static Grid ProfileCard(TextBlock name, FrameworkElement portrait, TextBlock profile,
        TextBlock aptitude, FrameworkElement traits)
    {
        profile.TextAlignment = TextAlignment.Center;
        var framedPortrait = PortraitFrame(portrait);
        framedPortrait.Padding = new Thickness(3);
        return ProfileCard(name, framedPortrait, Stack(2, profile, ProfileDetails(aptitude, traits)), compact: true);
    }

    internal static Border PortraitFrame(FrameworkElement portrait) => new()
    {
        Child = portrait, Background = Clear, BorderBrush = Brass,
        BorderThickness = new Thickness(2), Padding = new Thickness(5),
        HorizontalAlignment = HorizontalAlignment.Center
    };

    internal static StackPanel ProfileDetails(TextBlock aptitude, FrameworkElement traits) =>
        Stack(6, Stack(0, FieldLabel("素質"), aptitude), Stack(0, FieldLabel("特性"), traits));

    internal static Grid ProfileCard(TextBlock name, FrameworkElement portrait, FrameworkElement details, bool compact = false)
    {
        name.TextAlignment = TextAlignment.Center;
        var card = Stack(compact ? 2 : 4, name, portrait, details);
        var face = new Grid { Background = PlainSurface, BorderBrush = Edge, BorderThickness = new Thickness(1) };
        if (!UseContrastTheme)
            face.Children.Add(new Canvas { IsHitTestVisible = false, Background = Paper.Value, Opacity = .35 });
        face.Children.Add(new Border
        {
            Child = card,
            Padding = new Thickness(19, compact ? 12 : 18, 19, compact ? 14 : 20)
        });
        var raised = WithShadow(face, blur: 8, depth: 3);
        raised.MinWidth = 220;
        raised.MaxWidth = 300;
        raised.VerticalAlignment = VerticalAlignment.Top;
        return new Grid { Padding = new Thickness(10, 4, 10, compact ? 8 : 15), Children = { raised } };
    }

    internal static Grid WithShadow(FrameworkElement face, float blur, float depth)
    {
        var layer = new Grid { IsHitTestVisible = false };
        var compositor = ElementCompositionPreview.GetElementVisual(layer).Compositor;
        var shadow = compositor.CreateDropShadow();
        shadow.Color = ColorFromRgb(0x27241F);
        shadow.Opacity = 0.58f;
        shadow.BlurRadius = blur;
        shadow.Offset = new Vector3(1, depth, 0);
        var caster = compositor.CreateSpriteVisual();
        caster.RelativeSizeAdjustment = Vector2.One;
        caster.Brush = compositor.CreateColorBrush(shadow.Color);
        caster.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(layer, caster);
        var frame = new Grid();
        frame.Children.Add(layer);
        frame.Children.Add(face);
        return frame;
    }

    internal static StackPanel Stack(double spacing, params UIElement[] elements)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (UIElement element in elements) panel.Children.Add(element);
        return panel;
    }

    internal sealed class LoadingIndicator : StackPanel
    {
        private readonly TextBlock _message = Text("", 18, Muted, role: FontRole.Status);
        private readonly ProgressRing _ring = new() { Width = 28, Height = 28, Foreground = AccentText };

        internal LoadingIndicator()
        {
            Spacing = 10;
            Visibility = Visibility.Collapsed;
            _ring.HorizontalAlignment = HorizontalAlignment.Center;
            _message.TextAlignment = TextAlignment.Center;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(_message,
                Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            Children.Add(_ring);
            Children.Add(_message);
        }

        internal void SetMessage(string? message)
        {
            _message.Text = message ?? "";
            _ring.IsActive = message is not null;
            Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    internal static Border FieldLabel(string label) => new()
    {
        Child = Text(label, 17, Muted, role: FontRole.FieldLabel),
        BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(0, 0, 0, 4)
    };

    internal static TextBlock Heading(string value, double size = 36) =>
        Text(value, size, display: true, role: FontRole.Heading);

    internal static TextBlock Text(string value, double size, SolidColorBrush? foreground = null, bool display = false,
        FontRole role = FontRole.Body, bool compactFont = false) => new()
    {
        Text = value, FontSize = UiFonts.Size(role, size), Foreground = foreground ?? Ink, TextWrapping = TextWrapping.Wrap,
        FontFamily = UiFonts.For(role, compactFont),
        FontWeight = display ? FontWeights.Bold : FontWeights.Normal,
        CharacterSpacing = display ? 45 : 0,
        VerticalAlignment = VerticalAlignment.Center
    };

    internal static Color ColorFromRgb(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    internal static SolidColorBrush Brush(uint rgb) => new(ColorFromRgb(rgb));

    private static LinearGradientBrush Bevel(uint face, uint upper, uint lower) => new()
    {
        StartPoint = new Windows.Foundation.Point(0.5, 0),
        EndPoint = new Windows.Foundation.Point(0.5, 1),
        GradientStops =
        [
            new GradientStop { Color = ColorFromRgb(upper), Offset = 0.02 },
            new GradientStop { Color = ColorFromRgb(face), Offset = 0.07 },
            new GradientStop { Color = ColorFromRgb(face), Offset = 0.9 },
            new GradientStop { Color = ColorFromRgb(lower), Offset = 0.97 }
        ]
    };

    internal const double PageTitleSize = 26;
    internal const double SectionTitleSize = 19;
    internal const double BodySize = 16;
    internal const double NoteSize = 14;
    internal const double FieldHeight = 36;
    internal const double IconSize = 36;

    internal enum ButtonRole { Primary, Standard, Subtle, Danger }

    internal static double ButtonHeight(ButtonRole role) => role switch
    {
        ButtonRole.Primary => 40,
        ButtonRole.Subtle => 32,
        _ => 36
    };

    // The line box is centered; a small downward offset balances the visible glyphs.
    internal static Thickness ButtonLabelPadding(double horizontal) => new(horizontal, 6, horizontal, 2);

    internal static void CenterButtonContent(Control button, Thickness padding)
    {
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Padding = padding;
    }

    internal static double ButtonFontSize(ButtonRole role) =>
        UiFonts.Size(FontRole.Button, role == ButtonRole.Primary ? BodySize : 15);

    internal static Button Button(string label, ButtonRole role, Action? action = null, string? accessibleName = null)
    {
        var button = CreateButton(label, action, accessibleName);
        StyleButton(button, role);
        return button;
    }

    internal static void StyleButton(Button button, ButtonRole role)
    {
        bool primary = role == ButtonRole.Primary;
        bool subtle = role == ButtonRole.Subtle;
        bool danger = role == ButtonRole.Danger;
        button.MinHeight = ButtonHeight(role);
        button.MinWidth = IconSize;
        CenterButtonContent(button, subtle ? new Thickness(9, 3, 9, 2) : ButtonLabelPadding(primary ? 14 : 9));
        button.FontSize = ButtonFontSize(role);
        button.FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal;
        if (UseContrastTheme) return;
        button.Background = primary ? PrimaryFill : Clear;
        button.Foreground = primary ? PrimaryInk : Ink;
        button.BorderBrush = primary ? PrimaryEdge : subtle ? Clear : Edge;
        button.Resources["ButtonBackgroundPointerOver"] = primary ? PrimaryFillHover : PaperHover;
        button.Resources["ButtonBackgroundPressed"] = primary ? PrimaryFillPressed : PaperPressed;
        button.Resources["ButtonBorderBrushPointerOver"] = primary ? PrimaryEdge : SelectionOutline;
        button.Resources["ButtonBorderBrushPressed"] = primary ? PrimaryEdge : AccentText;
        button.Resources["ButtonForegroundPointerOver"] = primary ? PrimaryInk : Ink;
        button.Resources["ButtonForegroundPressed"] = primary ? PrimaryInk : Ink;
        button.Resources["ButtonBackgroundDisabled"] = primary ? ButtonDisabled : Clear;
        button.Resources["ButtonForegroundDisabled"] = DisabledInk;
        button.Resources["ButtonBorderBrushDisabled"] = subtle ? Clear : DisabledOutline;
        if (danger)
        {
            // A destructive action must remain red even when the player changes the accent.
            var dangerFill = Brush(0xAD3934);
            var dangerEdge = Brush(DisplayTheme == ElementTheme.Dark ? 0xD4776Du : 0x892C27u);
            button.Background = dangerFill;
            button.Foreground = Ivory;
            button.BorderBrush = dangerEdge;
            button.Resources["ButtonBackgroundPointerOver"] = Brush(0x9B302C);
            button.Resources["ButtonBackgroundPressed"] = Brush(0x802924);
            button.Resources["ButtonBorderBrushPointerOver"] = dangerEdge;
            button.Resources["ButtonBorderBrushPressed"] = dangerEdge;
            button.Resources["ButtonForegroundPointerOver"] = Ivory;
            button.Resources["ButtonForegroundPressed"] = Ivory;
            button.Resources["ButtonBackgroundDisabled"] = ButtonDisabled;
        }
        ApplyFocusPalette(button);
    }

    // Change emphasis without changing type, padding, text size, focus or geometry.
    private sealed class ActionEmphasisState { internal bool? Primary; internal bool Contrast; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, ActionEmphasisState> ActionEmphasisStates = new();
    internal static void EmphasizeAction(Button button, bool primary)
    {
        primary &= button.IsEnabled;
        var state=ActionEmphasisStates.GetValue(button,_=>new ActionEmphasisState());
        if(state.Primary==primary && state.Contrast==UseContrastTheme) return;
        state.Primary=primary;state.Contrast=UseContrastTheme;
        if (UseContrastTheme)
        {
            button.FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal;
            return;
        }
        button.Background = primary ? PrimaryFill : Clear;
        button.Foreground = primary ? PrimaryInk : Ink;
        button.BorderBrush = primary ? PrimaryEdge : Edge;
        button.Resources["ButtonBackgroundPointerOver"] = primary ? PrimaryFillHover : PaperHover;
        button.Resources["ButtonBackgroundPressed"] = primary ? PrimaryFillPressed : PaperPressed;
        button.Resources["ButtonBorderBrushPointerOver"] = primary ? PrimaryEdge : ActiveSelection;
        button.Resources["ButtonBorderBrushPressed"] = primary ? PrimaryEdge : ActiveSelection;
        button.Resources["ButtonForegroundPointerOver"] = primary ? PrimaryInk : Ink;
        button.Resources["ButtonForegroundPressed"] = primary ? PrimaryInk : Ink;
        button.Resources["ButtonBackgroundDisabled"] = Clear;
    }

    internal static void OutlineMove(Button button)
    {
        if (UseContrastTheme) return;
        button.BorderBrush = ActiveSelection;
        button.Resources["ButtonBorderBrushPointerOver"] = ActiveSelection;
        button.Resources["ButtonBorderBrushPressed"] = ActiveSelection;
        button.Resources["ButtonBackgroundPointerOver"] = ChoiceHover;
        button.Resources["ButtonBackgroundPressed"] = ChoicePressed;
    }

    internal static void OutlineDanger(Button button)
    {
        if (UseContrastTheme) return;
        button.Background = Clear;
        button.Foreground = ErrorText;
        button.BorderBrush = ErrorText;
        button.Resources["ButtonBackgroundPointerOver"] = PaperHover;
        button.Resources["ButtonBackgroundPressed"] = PaperPressed;
        button.Resources["ButtonForegroundPointerOver"] = ErrorText;
        button.Resources["ButtonForegroundPressed"] = ErrorText;
        button.Resources["ButtonBorderBrushPointerOver"] = ErrorText;
        button.Resources["ButtonBorderBrushPressed"] = ErrorText;
        button.Resources["ButtonBackgroundDisabled"] = Clear;
    }

    // Existing screens retain the raised paper style until they opt into a role.
    internal static Button Button(string label, Action? action = null, bool primary = false, string? accessibleName = null)
    {
        var button = CreateButton(label, action, accessibleName);
        CenterButtonContent(button, new Thickness(14, 9, 14, 5));
        button.MinHeight = 44;
        button.FontSize = UiFonts.Size(FontRole.Button, 18);
        button.FontWeight = FontWeights.SemiBold;
        button.CharacterSpacing = 30;
        ApplyRaisedButtonPalette(button, primary);
        return button;
    }

    internal static void MarkIndexTab(Button button, bool selected)
    {
        if (UseContrastTheme) { ApplySelectionPalette(button, selected, tab: true); return; }
        ApplySelectionPalette(button, selected, tab: true);
        button.BorderThickness = new Thickness(0, 0, 0, 2);
    }

    internal static void ApplyFocusPalette(FrameworkElement element)
    {
        element.FocusVisualPrimaryBrush = FocusOutline;
        element.FocusVisualSecondaryBrush = PopupPaper;
    }

    internal static void ApplySelectionPalette(Button button, bool selected, bool paper = false, bool tab = false)
    {
        button.Background = selected ? Selection : paper ? CaptionPaper : Clear;
        button.Foreground = Ink;
        button.BorderBrush = selected ? SelectionOutline : tab ? Clear : Edge;
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        button.Resources["ButtonBackgroundPointerOver"] = selected ? SelectionHover : PaperHover;
        button.Resources["ButtonBackgroundPressed"] = selected ? SelectionPressed : PaperPressed;
        button.Resources["ButtonForegroundPointerOver"] = Ink;
        button.Resources["ButtonForegroundPressed"] = Ink;
        button.Resources["ButtonBorderBrushPointerOver"] = selected ? SelectionOutline : tab ? Clear : Edge;
        button.Resources["ButtonBorderBrushPressed"] = SelectionOutline;
        button.Resources["ButtonBackgroundDisabled"] = paper ? ButtonDisabled : Clear;
        button.Resources["ButtonForegroundDisabled"] = DisabledInk;
        button.Resources["ButtonBorderBrushDisabled"] = tab ? Clear : DisabledOutline;
        ApplyFocusPalette(button);
    }

    // Change selection colors without replacing the button, its content, or its input handlers.
    internal static void ApplyRaisedButtonPalette(Button button, bool primary, bool selected = false)
    {
        button.Background = selected ? SelectedPaperButton : primary ? Primary : PaperButton;
        button.Foreground = primary && !selected ? PrimaryInk : Ink;
        button.BorderBrush = selected ? SelectionOutline : primary ? PrimaryEdge : Brass;
        button.Resources["ButtonBackgroundPointerOver"] = selected ? SelectedPaperButtonHover : primary ? PrimaryHover : PaperButtonHover;
        button.Resources["ButtonBackgroundPressed"] = selected ? SelectedPaperButtonPressed : primary ? PrimaryPressed : PaperButtonPressed;
        button.Resources["ButtonBorderBrushPointerOver"] = selected ? SelectionOutline : primary ? BrassLight : Brass;
        button.Resources["ButtonBorderBrushPressed"] = button.BorderBrush;
        button.Resources["ButtonForegroundPointerOver"] = button.Foreground;
        button.Resources["ButtonForegroundPressed"] = button.Foreground;
        button.Resources["ButtonBackgroundDisabled"] = ButtonDisabled;
        button.Resources["ButtonForegroundDisabled"] = DisabledInk;
        button.Resources["ButtonBorderBrushDisabled"] = DisabledOutline;
        ApplyFocusPalette(button);
    }

    private static Button CreateButton(string label, Action? action, string? accessibleName)
    {
        var button = new PointerButton
        {
            Content = label, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
            FontFamily = UiFonts.For(FontRole.Button), UseSystemFocusVisuals = true,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (accessibleName is not null) AutomationProperties.SetName(button, accessibleName);
        if (action is not null) PadNavigation.Bind(button, action);
        return button;
    }
}
