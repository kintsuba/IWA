using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class CenteredActionDialog : ContentDialog
{
    internal CenteredActionDialog()
    {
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
        Resources["AccentButtonForeground"] = Ivory;
        Resources["AccentButtonForegroundPointerOver"] = Ivory;
        Resources["AccentButtonForegroundPressed"] = Ivory;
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
        if (DefaultButton != action) StyleButton(button, ButtonRole.Standard);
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
