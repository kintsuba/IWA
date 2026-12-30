using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

// Keep the separator's slot even when the scan ends so result rows never jump.
internal sealed class ScanProgress : Grid
{
    private readonly ProgressBar _bar = new() { Height = 4, Visibility = Visibility.Collapsed };
    private readonly Border _rule = new() { Height = 1, Background = Edge, VerticalAlignment = VerticalAlignment.Center };

    internal ScanProgress(string id)
    {
        Height = 4;
        IsHitTestVisible = false;
        if (!UseContrastTheme) _bar.Foreground = AccentText;
        AutomationProperties.SetAutomationId(_bar, id);
        Children.Add(_rule);
        Children.Add(_bar);
    }

    internal void Show(string operation, int processed = 0, int total = 0)
    {
        AutomationProperties.SetName(_bar, operation);
        _bar.IsIndeterminate = total <= 0;
        if (total > 0)
        {
            _bar.Maximum = total;
            _bar.Value = Math.Clamp(processed, 0, total);
        }
        _rule.Visibility = Visibility.Collapsed;
        _bar.Visibility = Visibility.Visible;
    }

    internal void Finish()
    {
        _bar.Visibility = Visibility.Collapsed;
        _bar.IsIndeterminate = false;
        _bar.Value = 0;
        _rule.Visibility = Visibility.Visible;
    }
}
