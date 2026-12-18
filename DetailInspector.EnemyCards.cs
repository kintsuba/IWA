using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class DetailInspector
{
    private readonly Grid _enemyOwnedOverlay = new() { Visibility = Visibility.Collapsed };
    private FrameworkElement? _enemyOwnedSource;
    private Button? _enemyOwnedClose;
    private bool EnemyOwnedOpen => _enemyOwnedOverlay.Visibility == Visibility.Visible;

    private void InitializeEnemyOwnedCards()
    {
        var backdrop = new Border { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(110, 22, 16, 23)) };
        backdrop.Tapped += (_, args) => { args.Handled = true; DismissEnemyOwnedCards(); };
        backdrop.RightTapped += (_, args) => { args.Handled = true; DismissEnemyOwnedCards(); };
        _enemyOwnedOverlay.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Escape) return;
            args.Handled = true;
            DismissEnemyOwnedCards();
        };
        _enemyOwnedOverlay.TabFocusNavigation = KeyboardNavigationMode.Cycle;
        _enemyOwnedOverlay.Children.Add(backdrop);
        Children.Add(_enemyOwnedOverlay);
    }

    internal static bool ShowEnemyOwnedCards(FrameworkElement anchor, string name, FrameworkElement row)
    {
        if (Find(anchor) is not { } host || host._overlay.Visibility == Visibility.Visible) return false;
        host.OpenEnemyOwnedCards(anchor, name, row);
        return true;
    }

    internal static void CloseEnemyOwnedCards(FrameworkElement source) =>
        Find(source)?.DismissEnemyOwnedCards(restoreFocus: false);

    private void OpenEnemyOwnedCards(FrameworkElement anchor, string name, FrameworkElement row)
    {
        DismissEnemyOwnedCards(restoreFocus: false);
        DismissCardTooltip(restoreFocus: false);
        _enemyOwnedSource = FocusManager.GetFocusedElement(anchor.XamlRoot) as FrameworkElement ?? anchor;
        var heading = Text($"{name}の所持札", 16, Ivory, role: FontRole.Status);
        heading.VerticalAlignment = VerticalAlignment.Center;
        heading.MaxLines = 2;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(heading, "EnemyOwnedShelf");
        _enemyOwnedClose = Button("閉じる", ButtonRole.Standard, () => DismissEnemyOwnedCards());
        _enemyOwnedClose.Foreground = Ivory;
        AutomationProperties.SetAutomationId(_enemyOwnedClose, "EnemyOwnedClose");
        var body = new Grid { ColumnSpacing = 8, RowSpacing = 5 };
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SetColumn(_enemyOwnedClose, 1);
        SetColumnSpan(row, 2);
        SetRow(row, 1);
        body.Children.Add(heading);
        body.Children.Add(_enemyOwnedClose);
        body.Children.Add(row);
        var shelf = new Border
        {
            Background = Brush(0x2D263A), BorderBrush = Brush(0xAF8C61), BorderThickness = new Thickness(0, 2, 0, 0),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 1320, Padding = new Thickness(10, 7, 10, 7), Child = body,
        };
        _enemyOwnedOverlay.Children.Add(shelf);
        _enemyOwnedOverlay.Visibility = Visibility.Visible;
        _game.IsHitTestVisible = false;
        _enemyOwnedClose.Focus(FocusState.Programmatic);
    }

    private void DismissEnemyOwnedCards(bool restoreFocus = true)
    {
        if (!EnemyOwnedOpen) return;
        DismissCardTooltip(restoreFocus: false);
        _enemyOwnedOverlay.Visibility = Visibility.Collapsed;
        _enemyOwnedOverlay.Children.RemoveAt(1);
        _enemyOwnedClose = null;
        if (_overlay.Visibility != Visibility.Visible) _game.IsHitTestVisible = true;
        if (restoreFocus && _enemyOwnedSource is Control { IsLoaded: true } target) target.Focus(FocusState.Programmatic);
        _enemyOwnedSource = null;
    }
}
