using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

// Keep WinUI's button roles, keyboard handling, focus and accent template.
// Only the geometry of the action labels is shared here.
internal class CenteredActionDialog : ContentDialog
{
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        SetActionLayout("PrimaryButton", ButtonRole.Primary);
        SetActionLayout("SecondaryButton", ButtonRole.Standard);
        SetActionLayout("CloseButton", ButtonRole.Standard);
    }

    protected virtual void ConfigureAction(Button button, ButtonRole role) { }

    private void SetActionLayout(string part, ButtonRole role)
    {
        if (GetTemplateChild(part) is not Button button) return;
        ConfigureAction(button, role);
        CenterButtonContent(button, ButtonLabelPadding(12));
        button.MinHeight = ButtonHeight(ButtonRole.Primary);
        if (part == "CloseButton" && CloseButtonText == "閉じる")
        {
            SetDismissGlyph(button);
            button.MinWidth = button.Width = 44;
            button.Padding = new Thickness(0);
            button.HorizontalAlignment = HorizontalAlignment.Center;
        }
    }
}
