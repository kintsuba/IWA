using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    // The engine view owns the card index and target vocabulary. The inspector
    // provides artwork/description only; never infer targets from numeric mode.
    private sealed record FieldUse(int Owner, InventoryCard Card, bool Menu, bool Ally, bool AllyGroup, bool Direct);
    private FieldUse? _fieldTarget;
    private readonly Dictionary<int, Button> _fieldMenuButtons = [];
    private Border? _fieldTargetHint;

    private bool AtFieldTable => _inArea && !_camping && !_skinSystem && !_skinDeparture &&
        !_busy && !_waitingForScenario && !_disconnected && _closing is null && _partyVisible;
    private bool VisibleFieldMember(int slot) => _inspectView is { } view && slot >= 0 && slot < _inn.Members.Length &&
        !FieldCardStatus.At(view, slot).Concealed;
    private bool ActiveFieldMember(int slot) => VisibleFieldMember(slot) &&
        (_inspectView?["skill_members"] as JsonArray)?.ElementAtOrDefault(slot)?["active"]?.GetValue<bool>() == true;

    private FieldUse? GetFieldUse(int slot, InventoryCard card)
    {
        if (!AtFieldTable || !ActiveFieldMember(slot) || InventoryScreen.IsDepleted(card, slot)) return null;
        if (card.Kind is not ("skill" or "item") || !_engine.Supports("use_" + card.Kind)) return null;
        var members = _inspectView?[card.Kind == "skill" ? "skill_members" : "members"] as JsonArray;
        var member = members?.ElementAtOrDefault(slot);
        var metadata = (member?[card.Kind == "skill" ? "skills" : "items"] as JsonArray)?.ElementAtOrDefault(card.Index) as JsonObject;
        if (metadata is null || String(metadata["name"]) != card.Name || (card.Kind == "item" && metadata["usable"]?.GetValue<bool>() != true)) return null;
        bool menu = !_next && _fieldMenuButtons.Count > 0 && _engine.HasCapability("field_card_menu_target") && metadata["menu_target"]?.GetValue<bool>() == true;
        bool ally = String(metadata["target"]) == "ally";
        // No target key means self/no target/all allies. A present null means
        // a card that cannot be used on a character in the field. Both/all
        // allows one menu card OR the whole ally group without a target key.
        bool direct = !metadata.ContainsKey("target");
        bool group = menu && direct;
        return menu || ally || direct ? new(slot, card, menu, ally, group, direct && !menu) : null;
    }

    private void OnFieldMember(int slot)
    {
        if (_busy || _disconnected || _closing is not null) return;
        if (_fieldTarget is { } selection)
        {
            if ((selection.Ally || selection.AllyGroup) && VisibleFieldMember(slot))
                SubmitFieldUse(selection, member: selection.AllyGroup ? null : slot);
            return;
        }
        if (_advanceMessage is { } advance) advance();
        else if (AtFieldTable && VisibleFieldMember(slot)) OpenFieldCards(slot);
    }

    private async Task<InventoryView> ReadFieldInventoryAsync(int slot, CancellationToken token)
    {
        var response = await _engine.RequestAsync(new() { ["command"] = "inspect_member", ["member_slot"] = slot }, token);
        var pockets = _inn.Members.Select((_, index) => index == slot ? EngineClient.ReadCards(response["cards"]) : Array.Empty<InventoryCard>()).ToArray();
        return new(Guid.NewGuid().ToString("N"), false, [], pockets);
    }

    private async void OpenFieldCards(int slot)
    {
        if (!AtFieldTable || _panel.Visibility == Visibility.Visible) return;
        InventoryView? inventory = null;
        await RunCampActionAsync(async token =>
        {
            inventory = await ReadFieldInventoryAsync(slot, token);
        });
        if (inventory is null || !AtFieldTable || _panel.Visibility == Visibility.Visible) return;
        var panel = new InventoryScreen(_inn, () => { ClosePanel(); return Task.CompletedTask; }, inventory,
            fieldMember: slot, canFieldUse: card => GetFieldUse(slot, card) is not null,
            fieldUse: card =>
            {
                if (GetFieldUse(slot, card) is not { } selection) return;
                ClosePanel();
                if (selection.Direct) SubmitFieldUse(selection);
                else BeginFieldTarget(selection);
            });
        ShowPanel(panel, showStatusBar: false);
    }

    private void OnFieldMenu(int id)
    {
        if (_fieldTarget is { } selection)
        {
            if (selection.Menu && _fieldMenuButtons.ContainsKey(id)) SubmitFieldUse(selection, menu: id);
            return; // never turn a target click into an ordinary menu event
        }
        RunInput("click", id);
    }

    private Control[] FieldTargetCandidates() => _fieldTarget is { } s
        ? (s.Menu ? _fieldMenuButtons.Values.Cast<Control>() : Enumerable.Empty<Control>())
            .Concat(s.Ally || s.AllyGroup ? _party.MemberButtons.Where((_, slot) => VisibleFieldMember(slot)) : [])
            .Where(PadNavigation.Available).ToArray() : [];

    private void BeginFieldTarget(FieldUse selection)
    {
        if (!AtFieldTable) return;
        _fieldTarget = selection;
        foreach (var (id, button) in _fieldMenuButtons)
        {
            button.IsEnabled = selection.Menu;
            (button.Content as CardFace)?.SetState(unavailable: !selection.Menu, target: selection.Menu);
            AutomationProperties.SetAutomationId(button, $"FieldMenuTarget{id}");
        }
        foreach (var (button, slot) in _party.MemberButtons.Select((button, slot) => (button, slot)))
        {
            bool eligible = (selection.Ally || selection.AllyGroup) && VisibleFieldMember(slot);
            (button.Content as CardFace)?.SetState(target: eligible);
            button.IsEnabled = eligible;
        }
        string label = selection.Card.Name + "：対象を選択";
        var cancel = Button("取消", ButtonRole.Standard, () => CancelFieldTarget());
        var title = Text(label, 16, Ink, role: FontRole.Status);
        title.TextWrapping = TextWrapping.Wrap;
        title.VerticalAlignment = VerticalAlignment.Center;
        var hint = new Grid { ColumnSpacing = 8, MaxWidth = Math.Max(150, Math.Min(460, ActualWidth - 36)) };
        hint.ColumnDefinitions.Add(new());
        hint.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(cancel, 1); hint.Children.Add(title); hint.Children.Add(cancel);
        _fieldTargetHint = new Border { Child = hint, Background = PopupPaper, BorderBrush = Edge,
            BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
        Children.Add(_fieldTargetHint);
        RefreshCamp();
        if (FieldTargetCandidates().FirstOrDefault() is { } first) first.Focus(FocusState.Programmatic);
        else cancel.Focus(FocusState.Programmatic);
    }

    private bool CancelFieldTarget(bool restoreFocus = true)
    {
        if (_fieldTarget is null) return false;
        _fieldTarget = null;
        if (_fieldTargetHint is { } hint) Children.Remove(hint);
        _fieldTargetHint = null;
        foreach (var (id, button) in _fieldMenuButtons)
        {
            button.IsEnabled = !_waitingForScenario && !_disconnected;
            (button.Content as CardFace)?.SetState();
            AutomationProperties.SetAutomationId(button, "");
        }
        foreach (var button in _party.MemberButtons)
        {
            button.IsEnabled = true;
            (button.Content as CardFace)?.SetState();
        }
        if (restoreFocus) { RefreshCamp(); FocusCurrentAction(); }
        return true;
    }

    private void SubmitFieldUse(FieldUse selection, int? menu = null, int? member = null)
    {
        if (!AtFieldTable || GetFieldUse(selection.Owner, selection.Card) != selection || (menu.HasValue && member.HasValue)) return;
        CancelFieldTarget(restoreFocus: false);
        var request = _engine.FieldCardUseRequest(selection.Card.Kind, selection.Owner, selection.Card.Index,
            menu, member, _next, _settings().SpendNoEffectCard);
        RunInput(request);
    }

    private async Task PlayFieldMenuResultAsync(JsonNode result, CancellationToken token)
    {
        // A menu target is represented in the completed use result, not in
        // combat's visual cue stream. Do not fabricate a damage/heal effect.
        if ((result["item_used"] ?? result["skill_used"]) is not JsonObject use || use["targets"] is not JsonArray targets) return;
        foreach (var entry in targets.OfType<JsonObject>())
        {
            if (String(entry["target"]?["side"]) != "menu" || Integer(entry["target"]?["id"]) is not int id ||
                !_fieldMenuButtons.TryGetValue(id, out var button) ||
                (result["cards"] as JsonArray)?.OfType<JsonObject>().Any(c => Integer(c["id"]) == id && _visibleAreaCards.Contains(AreaCardKey(c))) != true ||
                button.Content is not CardFace face || !button.IsLoaded) continue;
            face.SetState(target: true);
            try { await Task.Delay(180, token); }
            finally { face.SetState(); }
        }
    }
}
