using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class BattlePanel
{
    internal object PadState => (_view, _pendingCard, _confirmEscape, _member, SelectionLocked, _padField);

    private bool _padDispatch, _padField, _padFocusPending;
    private int _padHandIndex;
    private PadButtonProfile? _padProfile;
    private BoardPadPrompt _roundPrompt = null!, _escapePrompt = null!, _cancelPrompt = null!;
    private Grid _padLogContent = null!;
    private readonly BoardPadGlyph _padLogGlyph = new(PadAction.Log, 29);
    private string _padEscapeLabel = "逃げる";
    private readonly StackPanel _padHints = new()
    {
        Orientation = Orientation.Horizontal, Spacing = 8, MinHeight = 29,
        HorizontalAlignment = HorizontalAlignment.Center,
        Visibility = Visibility.Collapsed
    };
    private readonly List<BoardPadGlyph> _padGlyphs = [];
    private StackPanel _padMembers = null!, _padInspect = null!, _padBoard = null!, _padAccept = null!;
    private TextBlock _padBoardLabel = null!;
    private FocusState ActionFocus => _padDispatch ? FocusState.Keyboard : FocusState.Programmatic;

    private void InitializePadPrompts()
    {
        _roundPrompt = new BoardPadPrompt(_round, PadAction.ToggleCamp);
        _escapePrompt = new BoardPadPrompt(_escape, PadAction.Back);
        _cancelPrompt = new BoardPadPrompt(_cancel, PadAction.Back);
        // The compact recent-results button has a maximum width. Give its
        // text the remaining space so the leading View icon cannot be clipped.
        _recentBattleLog.Content = null;
        _padLogContent = new Grid { VerticalAlignment = VerticalAlignment.Center };
        _padLogContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _padLogContent.ColumnDefinitions.Add(new ColumnDefinition());
        SetColumn(_recentBattleLines, 1);
        _padLogContent.Children.Add(_padLogGlyph);
        _padLogContent.Children.Add(_recentBattleLines);
        _recentBattleLog.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _recentBattleLog.Content = _padLogContent;

        StackPanel Hint(string label, out TextBlock caption, params PadAction[] actions)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            foreach (var action in actions)
            {
                var glyph = new BoardPadGlyph(action, 29);
                panel.Children.Add(glyph);
                _padGlyphs.Add(glyph);
            }
            caption = Text(label, 13, Ink, role: FontRole.Status, preferMincho: true);
            caption.VerticalAlignment = VerticalAlignment.Center;
            caption.RenderTransform = new TranslateTransform { Y = Math.Round(caption.FontSize * (caption.FontFamily.Source == "Yu Mincho" ? .15 : -.10), 1) };
            panel.Children.Add(caption);
            return panel;
        }
        _padAccept = Hint("決定", out _, PadAction.Accept);
        _padInspect = Hint("詳細", out _, PadAction.Inspect);
        _padMembers = Hint("冒険者", out _, PadAction.Previous, PadAction.Next);
        _padBoard = Hint("盤面確認", out _padBoardLabel, PadAction.Search);
        _padHints.Children.Add(_padMembers);
        _padHints.Children.Add(_padAccept);
        _padHints.Children.Add(_padInspect);
        _padHints.Children.Add(_padBoard);
        AutomationProperties.SetAutomationId(_padHints, "BattlePadHints");
        _handControls.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SetRow(_padHints, 1);
        SetColumnSpan(_padHints, 2);
        SetRow(_handScroll, 2);
        _handControls.Children.Add(_padHints);
        LayoutUpdated += (_, _) => TryPendingPadFocus();
    }

    internal void SetPadProfile(PadButtonProfile? profile)
    {
        if (_padProfile == profile) return;
        bool entering = _padProfile is null && profile is not null;
        _padProfile = profile;
        foreach (var prompt in new[] { _roundPrompt, _escapePrompt, _cancelPrompt })
            prompt.SetProfile(profile);
        foreach (var glyph in _padGlyphs) glyph.Show(profile, Ink);
        _padLogGlyph.Show(profile, Ivory);
        _padLogContent.ColumnSpacing = profile is null ? 0 : 3;
        _roundBadge.SetPadProfile(profile);
        if (profile is null)
        {
            _padFocusPending = false;
            if (_padField) EndPadField(restoreHand: false);
        }
        UpdatePadPrompts();
        FitHand();
        if (entering && Ready && _pendingCard is null && !_confirmEscape && !SelectionLocked && _content.IsEnabled &&
            XamlRoot is { } root && !PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject, _hand))
            FocusCurrentAction();
    }

    private void UpdatePadPrompts()
    {
        _padHints.Visibility = _padProfile is not null && Ready ? Visibility.Visible : Visibility.Collapsed;
        bool normal = _pendingCard is null && !_confirmEscape && !_padField;
        _round.Visibility = _pendingCard is null && !(_padProfile is not null && _confirmEscape) ? Visibility.Visible : Visibility.Collapsed;
        _roundPrompt.SetAvailable(normal);
        _escapePrompt.SetAvailable(!_padField);
        _padMembers.Visibility = normal ? Visibility.Visible : Visibility.Collapsed;
        _padInspect.Visibility = _pendingCard is null && !_confirmEscape ? Visibility.Visible : Visibility.Collapsed;
        _padBoard.Visibility = _pendingCard is null && !_confirmEscape ? Visibility.Visible : Visibility.Collapsed;
        _padAccept.Visibility = _confirmEscape ? Visibility.Collapsed : Visibility.Visible;
        _padBoardLabel.Text = _padField ? "手札へ戻る" : "盤面確認";
    }

    private Control[] HandCandidates() => _handCards.OrderBy(pair => pair.Key)
        .Select(pair => pair.Value.Element).OfType<Control>().Where(PadNavigation.Available).ToArray();

    private void RememberHandFocus(Control? focused)
    {
        foreach (var (index, card) in _handCards)
            if (card.Element == focused) { _padHandIndex = index; return; }
    }

    private void TryPendingPadFocus()
    {
        if (!_padFocusPending || _padProfile is null || !Ready || SelectionLocked || !_content.IsEnabled ||
            _pendingCard is not null || _confirmEscape || _padField || XamlRoot is null) return;
        if (FocusPadHand()) _padFocusPending = false;
    }

    private bool FocusPadHand()
    {
        var cards = HandCandidates();
        var preferred = _handCards.GetValueOrDefault(_padHandIndex)?.Element as Control;
        // An incapacitated actor can have no selectable card. Keep actions
        // available through their shortcuts instead of jumping to another row.
        return PadNavigation.Restore(cards, null, preferred);
    }

    private Control[] FieldCandidates() => Buttons(_enemyCards).Concat(AllyButtons())
        .Where(PadNavigation.Available).Cast<Control>().ToArray();

    private void StartPadField()
    {
        _padField = true;
        // Enemies without an incoming order are normally not tab stops.
        // Explicit field inspection makes visible, non-reversed enemies reachable.
        foreach (var enemy in Enemies.OfType<System.Text.Json.Nodes.JsonObject>())
            if (enemy["id"]?.GetValue<int>() is int id && enemy["reversed"]?.GetValue<bool>() != true &&
                _enemyCards.GetValueOrDefault(id)?.Element is Control control)
                control.IsTabStop = true;
        var field = FieldCandidates();
        if (!PadNavigation.Restore(field, null, _memberCards.GetValueOrDefault(_member)?.Element as Control))
            EndPadField();
        UpdatePadPrompts();
    }

    private void EndPadField(bool restoreHand = true)
    {
        _padField = false;
        RefreshSelection();
        if (restoreHand) FocusPadHand();
    }

    internal void HandlePad(PadAction action)
    {
        _padDispatch = true;
        try { HandlePadCore(action); }
        finally { _padDispatch = false; }
    }

    private void HandlePadCore(PadAction action)
    {
        if (!Ready || SelectionLocked || !_content.IsEnabled || XamlRoot is not { } root) return;
        _padFocusPending = false;
        if (action == PadAction.ScrollUp) { _roundBadge.ToggleFromPad(); return; }
        if (_confirmEscape)
        {
            if (action == PadAction.Back) CancelTarget();
            else if (action == PadAction.Accept) Escape();
            return;
        }
        if (_pendingCard is not null)
        {
            if (action == PadAction.Back) { CancelTarget(); return; }
            var targets = FieldCandidates();
            PadNavigation.Route(action, root, this, targets, preferred: targets.FirstOrDefault());
            return;
        }
        if (_padField)
        {
            if (action is PadAction.Search or PadAction.Back) { EndPadField(); return; }
            var field = FieldCandidates();
            var focused = PadNavigation.Focused(root, field);
            if (action is PadAction.Inspect or PadAction.Accept)
            {
                if (focused is not null) DetailInspector.TryInspect(focused);
            }
            else PadNavigation.Route(action, root, this, field);
            return;
        }

        var hand = HandCandidates();
        var current = PadNavigation.Focused(root, hand);
        RememberHandFocus(current);
        switch (action)
        {
            case PadAction.ToggleCamp:
                if (PadNavigation.Available(_round)) StartRound();
                return;
            case PadAction.Back:
                if (PadNavigation.Available(_escape)) Escape();
                return;
            case PadAction.Search:
                StartPadField();
                return;
            case PadAction.Inspect:
                if (current is not null) DetailInspector.TryInspect(current);
                else FocusPadHand();
                return;
            case PadAction.Previous:
            case PadAction.Next:
                var slots = _memberCards.Keys.Where(slot => Hand(slot).Length > 0 &&
                    Members.ElementAtOrDefault(slot)?["active"]?.GetValue<bool>() != false).Order().ToArray();
                if (slots.Length == 0) return;
                int index = Array.IndexOf(slots, _member);
                int next = index < 0 ? 0 : index + (action == PadAction.Previous ? -1 : 1);
                if (next >= 0 && next < slots.Length)
                {
                    OpenHand(slots[next]);
                    if (!FocusPadHand()) _padFocusPending = true;
                }
                return;
            case PadAction.Left:
            case PadAction.Right:
                if (current is null) { FocusPadHand(); return; }
                int offset = Array.IndexOf(hand, current) + (action == PadAction.Left ? -1 : 1);
                if (offset >= 0 && offset < hand.Length && PadNavigation.Focus(hand[offset]))
                    RememberHandFocus(hand[offset]);
                return;
            case PadAction.Up:
            case PadAction.Down:
                if (current is null) FocusPadHand();
                return;
            case PadAction.Accept:
                if (current is null) FocusPadHand();
                else PadNavigation.Activate(current);
                return;
        }
    }
}
