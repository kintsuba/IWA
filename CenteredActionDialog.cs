using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class CenteredActionDialog : ContentDialog
{
    private bool _opened, _submitting;
    private ContentDialogResult? _padResult;
    internal Func<Task<bool>>? BeforePrimaryAsync { get; set; }
    internal ButtonRole? PrimaryActionRole { get; set; }
    internal bool PadCancelFromEmptyText { get; set; }
    // Opt in only for a text editor whose pad needs to reach the dialog footer.
    internal bool PadActionsFromText { get; set; }
    internal Func<PadAction, bool>? PadShortcut { get; set; }

    internal CenteredActionDialog()
    {
        Opened += (_, _) => _opened = true;
        Closed += (_, _) => _opened = false;
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(PadModalScope.SuppressNativePadKey), true);
        AddHandler(PreviewKeyUpEvent, new KeyEventHandler(PadModalScope.SuppressNativePadKey), true);
        PrimaryButtonClick += async (_, args) =>
        {
            if (BeforePrimaryAsync is null) return;
            var deferral = args.GetDeferral();
            try { args.Cancel = !await ValidatePrimaryAsync(); }
            finally { deferral.Complete(); }
        };
        RequestedTheme = DisplayTheme;
        FontFamily = UiFonts.For(FontRole.Dialog);
        if (UseContrastTheme) return;
        Background = FooterPaper;
        Foreground = Ink;
        BorderBrush = Edge;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(3);
        Resources["ContentDialogTopOverlay"] = PopupPaper;
        Resources["ContentDialogSeparatorBorderBrush"] = Edge;
        Resources["ContentDialogContentForegroundBrush"] = Ink;
        // WinUI chooses the accent button from DefaultButton and handles Enter/Esc.
        Resources["AccentButtonBackground"] = PrimaryFill;
        Resources["AccentButtonBackgroundPointerOver"] = PrimaryFillHover;
        Resources["AccentButtonBackgroundPressed"] = PrimaryFillPressed;
        if (DisplayTheme == ElementTheme.Dark)
        {
            Resources["AccentButtonBorderBrush"] = PrimaryEdge;
            Resources["AccentButtonBorderBrushPointerOver"] = PrimaryEdge;
            Resources["AccentButtonBorderBrushPressed"] = PrimaryEdge;
        }
        Resources["AccentButtonForeground"] = Ivory;
        Resources["AccentButtonForegroundPointerOver"] = Ivory;
        Resources["AccentButtonForegroundPressed"] = Ivory;
    }

    // Preserve the native dialog, including its mouse, keyboard, focus and
    // accessibility behavior. The pad uses the same result and validation path
    // without manufacturing a click or a keyboard event.
    internal new async Task<ContentDialogResult> ShowAsync()
    {
        var root = XamlRoot ?? throw new InvalidOperationException("The dialog must have a XamlRoot.");
        _padResult = null;
        void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
        {
            if (args.Cancel) _padResult = null;
        }
        Closing += OnClosing;
        PadModalScope.Push(root, this);
        try
        {
            var result = await base.ShowAsync();
            return _padResult ?? result;
        }
        finally
        {
            _opened = false;
            _padResult = null;
            Closing -= OnClosing;
            PadModalScope.Remove(root, this);
        }
    }

    private async Task<bool> ValidatePrimaryAsync()
    {
        if (_submitting) return false;
        _submitting = true;
        try { return BeforePrimaryAsync is null || await BeforePrimaryAsync(); }
        finally { _submitting = false; }
    }

    private Button? ActionButton(string name) => GetTemplateChild(name) is Button
        { IsEnabled: true, Visibility: Visibility.Visible, IsTabStop: true, ActualWidth: > 0 } button ? button : null;

    private (ContentDialogResult Result, Button Button)[] AvailableActions() =>
        new (ContentDialogResult, Button?)[]
        {
            (ContentDialogResult.Primary, string.IsNullOrEmpty(PrimaryButtonText) ? null : ActionButton("PrimaryButton")),
            (ContentDialogResult.Secondary, string.IsNullOrEmpty(SecondaryButtonText) ? null : ActionButton("SecondaryButton")),
            (ContentDialogResult.None, string.IsNullOrEmpty(CloseButtonText) ? null : ActionButton("CloseButton"))
        }.Where(entry => entry.Item2 is not null).Select(entry => (entry.Item1, entry.Item2!)).ToArray();

    internal async void HandlePad(PadAction action)
    {
        if (!_opened || _submitting || XamlRoot is not { } root) return;
        var focus = FocusManager.GetFocusedElement(root);
        // Native text editing and open ComboBox lists stay with their owner.
        // A pad action must not close a dialog behind an open selector.
        for (var parent = focus as DependencyObject; parent is not null;
             parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
        {
            if (parent is TextBox && (PadActionsFromText ||
                PadCancelFromEmptyText && action == PadAction.Back && parent is TextBox { Text.Length: 0 })) break;
            if (parent is TextBox or RichEditBox or PasswordBox or ComboBoxItem ||
                parent is ComboBox { IsDropDownOpen: true }) return;
        }
        if (PadShortcut?.Invoke(action) == true) return;
        var candidates = AvailableActions();
        if (candidates.Length == 0) return;
        int index = Array.FindIndex(candidates, entry => ReferenceEquals(entry.Button, focus));
        switch (action)
        {
            case PadAction.Left:
            case PadAction.Up:
            case PadAction.Right:
            case PadAction.Down:
                int delta = action is PadAction.Left or PadAction.Up ? -1 : 1;
                int next = index < 0 ? (delta > 0 ? 0 : candidates.Length - 1) : Math.Clamp(index + delta, 0, candidates.Length - 1);
                candidates[next].Button.Focus(FocusState.Keyboard);
                return;
            case PadAction.Accept:
                if (index < 0) { candidates[0].Button.Focus(FocusState.Keyboard); return; }
                break;
            case PadAction.Back:
                index = Array.FindIndex(candidates, entry => entry.Result == ContentDialogResult.None);
                if (index < 0) return;
                break;
            default: return;
        }
        var selected = candidates[index].Result;
        if (selected == ContentDialogResult.Primary && !await ValidatePrimaryAsync()) return;
        if (!_opened) return;
        _padResult = selected;
        Hide();
    }
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        SetActionLayout("PrimaryButton", ContentDialogButton.Primary);
        SetActionLayout("SecondaryButton", ContentDialogButton.Secondary);
        SetActionLayout("CloseButton", ContentDialogButton.Close);
    }

    private void SetActionLayout(string part, ContentDialogButton action)
    {
        if (GetTemplateChild(part) is not Button button) return;
        if (action == ContentDialogButton.Primary && PrimaryActionRole is { } role) StyleButton(button, role);
        else if (DefaultButton != action || PrimaryActionRole == ButtonRole.Danger)
        {
            StyleButton(button, ButtonRole.Standard);
            // Keep Cancel the safe default, but not a second red-accented
            // button alongside the explicit destructive action.
            if (DefaultButton == action && !UseContrastTheme)
            {
                button.Resources["AccentButtonBackgroundPointerOver"] = PaperHover;
                button.Resources["AccentButtonBackgroundPressed"] = PaperPressed;
                button.Resources["AccentButtonForegroundPointerOver"] = Ink;
                button.Resources["AccentButtonForegroundPressed"] = Ink;
                button.Resources["AccentButtonBorderBrushPointerOver"] = SelectionOutline;
                button.Resources["AccentButtonBorderBrushPressed"] = AccentText;
            }
        }
        button.FontFamily = UiFonts.For(FontRole.Button);
        button.FontSize = ButtonFontSize(ButtonRole.Standard);
        button.BorderThickness = new Thickness(1);
        button.CornerRadius = new CornerRadius(2);
        CenterButtonContent(button, ButtonLabelPadding(12));
        button.MinHeight = ButtonHeight(ButtonRole.Primary);
        // WinUI reserves the right half of the footer for Close even when it is the only action.
        if (action == ContentDialogButton.Close && string.IsNullOrEmpty(PrimaryButtonText) &&
            string.IsNullOrEmpty(SecondaryButtonText) && button.Parent is Grid actions)
        {
            Grid.SetColumn(button, 0);
            Grid.SetColumnSpan(button, Math.Max(1, actions.ColumnDefinitions.Count));
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.MinWidth = 160;
        }
    }
}
