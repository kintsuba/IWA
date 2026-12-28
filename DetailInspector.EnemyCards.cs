using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class DetailInspector
{
    private readonly Grid _enemyOwnedOverlay = new() { Visibility = Visibility.Collapsed };
    private FrameworkElement? _enemyOwnedSource;
    private Action<bool>? _enemyOwnedHighlight;
    private Button? _enemyOwnedClose;
    private FrameworkElement? _enemyOwnedHandShelf;
    private Border? _enemyOwnedShelf;
    private Viewbox? _enemyOwnedView;
    private double _enemyOwnedPreviousOpacity;
    private (double Left, double Width, double Bottom, double LogicalWidth, double LogicalHeight)? _enemyOwnedPosition;
    private bool EnemyOwnedOpen => _enemyOwnedOverlay.Visibility == Visibility.Visible;

    private void InitializeEnemyOwnedCards()
    {
        var backdrop = new Border { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(110, 22, 21, 20)) };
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
        LayoutUpdated += (_, _) => PlaceEnemyOwnedShelf();
    }

    internal static bool ShowEnemyOwnedCards(FrameworkElement anchor, FrameworkElement handShelf, string name,
        FrameworkElement row, FrameworkElement? statusArt = null, Action? inspectStats = null, Action<bool>? inspectionHighlight = null)
    {
        if (Find(anchor) is not { } host || host._overlay.Visibility == Visibility.Visible) return false;
        host.OpenEnemyOwnedCards(anchor, handShelf, name, row, statusArt, inspectStats, inspectionHighlight);
        return true;
    }

    internal static void CloseEnemyOwnedCards(FrameworkElement source) =>
        Find(source)?.DismissEnemyOwnedCards(restoreFocus: false);

    private void OpenEnemyOwnedCards(FrameworkElement anchor, FrameworkElement handShelf, string name,
        FrameworkElement row, FrameworkElement? statusArt, Action? inspectStats, Action<bool>? inspectionHighlight)
    {
        DismissEnemyOwnedCards(restoreFocus: false);
        DismissCardTooltip(restoreFocus: false);
        _enemyOwnedHighlight = inspectionHighlight;
        _enemyOwnedHighlight?.Invoke(true);
        _enemyOwnedSource = FocusManager.GetFocusedElement(anchor.XamlRoot) as FrameworkElement ?? anchor;
        var heading = Text($"{name}の所有カード（閲覧のみ）", 16, Ink, role: FontRole.Status, preferMincho: true);
        heading.VerticalAlignment = VerticalAlignment.Center;
        heading.MaxLines = 2;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(heading, "EnemyOwnedShelf");
        _enemyOwnedClose = DismissIconButton(() => DismissEnemyOwnedCards(), ButtonRole.Standard);
        _enemyOwnedClose.Foreground = Ink;
        AutomationProperties.SetAutomationId(_enemyOwnedClose, "EnemyOwnedClose");
        var body = new Grid { ColumnSpacing = 8, RowSpacing = 5 };
        body.ColumnDefinitions.Add(new ColumnDefinition());
        if (statusArt is not null)
        {
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 187 });
            SetColumn(statusArt, 1);
            body.Children.Add(statusArt);
        }
        if (inspectStats is not null)
        {
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var stats = Button(NumericDisplay.ShowNumbers ? "能力値" : "詳細", ButtonRole.Standard, inspectStats);
            stats.Foreground = Ink;
            AutomationProperties.SetAutomationId(stats, "EnemyNumericDetails");
            SetColumn(stats, body.ColumnDefinitions.Count - 1);
            body.Children.Add(stats);
        }
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SetColumn(_enemyOwnedClose, body.ColumnDefinitions.Count - 1);
        SetColumnSpan(row, body.ColumnDefinitions.Count);
        SetRow(row, 1);
        body.Children.Add(heading);
        body.Children.Add(_enemyOwnedClose);
        body.Children.Add(row);
        _enemyOwnedShelf = new Border
        {
            Background = InspectorPaper,
            BorderBrush = Edge, BorderThickness = new Thickness(0, 2, 0, 0),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 1320, Padding = handShelf is Border hand ? hand.Padding : new Thickness(10, 7, 10, 7), Child = body,
        };
        // Retain the hand's layout, selected cards and scroll position while its view is replaced.
        _enemyOwnedHandShelf = handShelf;
        _enemyOwnedPreviousOpacity = handShelf.Opacity;
        handShelf.Opacity = 0;
        // The inspector lives outside the scaled game surface. Match that
        // scale so the replacement shelf doesn't grow over the fighters.
        _enemyOwnedView = new Viewbox
        {
            Child = _enemyOwnedShelf, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom
        };
        _enemyOwnedOverlay.Children.Add(_enemyOwnedView);
        _enemyOwnedOverlay.Visibility = Visibility.Visible;
        _game.IsHitTestVisible = false;
        PlaceEnemyOwnedShelf();
        _enemyOwnedClose.Focus(FocusState.Programmatic);
    }

    private void PlaceEnemyOwnedShelf()
    {
        if (_enemyOwnedShelf is not { } shelf || _enemyOwnedView is not { } view ||
            _enemyOwnedHandShelf is not { IsLoaded: true } hand ||
            hand.XamlRoot != XamlRoot || ActualWidth <= 0 || ActualHeight <= 0) return;
        var bounds = hand.TransformToVisual(this).TransformBounds(new Rect(0, 0, hand.ActualWidth, hand.ActualHeight));
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        double left = Math.Clamp(bounds.Left, 0, ActualWidth - 1);
        double width = Math.Clamp(bounds.Right - left, 1, ActualWidth - left);
        // If the real hand is scrolled below the viewport, keep its replacement within view.
        double bottom = Math.Clamp(ActualHeight - bounds.Bottom, 0, Math.Max(0, ActualHeight - 200));
        var position = (left, width, bottom, hand.ActualWidth, hand.ActualHeight);
        if (_enemyOwnedPosition == position) return;
        _enemyOwnedPosition = position;
        shelf.Width = hand.ActualWidth;
        shelf.MinHeight = hand.ActualHeight;
        view.Width = width;
        view.Margin = new Thickness(left, 0, 0, bottom);
    }

    private void DismissEnemyOwnedCards(bool restoreFocus = true)
    {
        if (!EnemyOwnedOpen) return;
        DismissCardTooltip(restoreFocus: false);
        _enemyOwnedOverlay.Visibility = Visibility.Collapsed;
        _enemyOwnedHighlight?.Invoke(false);
        _enemyOwnedHighlight = null;
        if (_enemyOwnedView is { } view) _enemyOwnedOverlay.Children.Remove(view);
        if (_enemyOwnedHandShelf is { } hand) hand.Opacity = _enemyOwnedPreviousOpacity;
        _enemyOwnedHandShelf = null;
        _enemyOwnedShelf = null;
        _enemyOwnedView = null;
        _enemyOwnedPosition = null;
        _enemyOwnedClose = null;
        if (_overlay.Visibility != Visibility.Visible) _game.IsHitTestVisible = true;
        if (restoreFocus && _enemyOwnedSource is Control { IsLoaded: true } target) target.Focus(FocusState.Programmatic);
        _enemyOwnedSource = null;
    }
}
