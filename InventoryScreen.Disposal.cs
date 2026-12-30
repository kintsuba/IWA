using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json.Nodes;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record DisposalOffer(bool Allowed, long? Amount, string? Account, string? Reason);
internal sealed record CardDisposal(DisposalOffer Sell, DisposalOffer Discard)
{
    internal static CardDisposal? Read(JsonNode? value)
    {
        if (value is not JsonObject || value["sell"] is not JsonObject sell || value["discard"] is not JsonObject discard)
            return null; // Old engine: do not display unsupported actions.
        static DisposalOffer Offer(JsonObject item) => new(item["allowed"]?.GetValue<bool>() == true,
            item["amount"]?.GetValue<long>(), item["account"]?.GetValue<string>(), item["reason"]?.GetValue<string>());
        return new(Offer(sell), Offer(discard));
    }

    internal static string Reason(string? reason) => reason switch
    {
        "premium" => "プレミアカードのため",
        "starred" => "保護されたカードのため",
        "learned" => "習得した技能のため",
        "temporary_beast" => "一時召喚獣のため",
        "unknown_metadata" => "カードの保護情報が不明",
        "unknown_price" => "売却額が不明",
        "money_limit" => "資金の上限を超えるため",
        "suspended" => "冒険を中断しているため",
        "no_party" => "パーティがいないため",
        _ => "現在は処分できません。",
    };
}

internal sealed partial class InventoryScreen
{
    private PadFlyoutMenu? _disposalPadMenu;

    private bool OffersDisposal(DraggedCard source) => _dispose is not null && source.Card.Disposal is not null;

    private bool CanDispose(DraggedCard source, DisposalOffer offer) =>
        OffersDisposal(source) && offer.Allowed && !_busy && _batch.Count == 0 &&
        _inventory is { HasCheckpoint: false } inventory && source.Revision == inventory.Revision;

    private void AddDisposalMenu(MenuFlyout menu, DraggedCard source, Button anchor, bool separator, PadFlyoutMenu? padMenu = null)
    {
        if (!OffersDisposal(source) || source.Card.Disposal is not { } actions) return;
        var entries = new[] { (Title: "売却", Action: "sell", Offer: actions.Sell),
            (Title: "破棄", Action: "discard", Offer: actions.Discard) };
        var divider = new MenuFlyoutSeparator();
        if (separator) menu.Items.Add(divider);
        var items = entries.Select(entry =>
        {
            string reason = CardDisposal.Reason(entry.Offer.Reason);
            var item = new MenuFlyoutItem
            {
                FontFamily = UiFonts.For(FontRole.MenuItem),
                Text = entry.Offer.Allowed ? entry.Title : $"{entry.Title}（{reason}）",
                IsEnabled = CanDispose(source, entry.Offer),
            };
            AutomationProperties.SetAutomationId(item, "InventoryDisposal-" + entry.Action);
            AutomationProperties.SetName(item, item.Text);
            if (padMenu is null)
                item.Click += async (_, _) => await DisposeAsync(source, entry.Action, entry.Offer, anchor);
            else
                padMenu.Bind(item, async () => await DisposeAsync(source, entry.Action, entry.Offer, anchor));
            menu.Items.Add(item);
            return item;
        }).ToArray();
        menu.Opening += (_, _) =>
        {
            var visible = _batch.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            divider.Visibility = visible;
            for (int i = 0; i < items.Length; i++)
            {
                items[i].Visibility = visible;
                items[i].IsEnabled = CanDispose(source, entries[i].Offer);
            }
        };
    }

    private async Task DisposeAsync(DraggedCard source, string action, DisposalOffer offer, Button anchor)
    {
        CancelClick();
        DismissDetail();
        if (!CanDispose(source, offer) || XamlRoot is not { } root) return;
        bool selling = action == "sell";
        if (selling && (offer.Amount is not long || offer.Account is not ("money" or "shared_money"))) return;
        var pane = source.FromStorage ? _storage : source.Owner.HasValue ? _pocket : _bag;
        int position = Math.Max(0, pane.BatchCards.FindIndex(entry => entry.Source == source));
        double scroll = pane.Scroll.VerticalOffset;
        _busy = true; UpdateInformantAvailability();
        _back.IsEnabled = false;
        bool succeeded = false;
        try
        {
            string location = source.FromStorage ? "カード置場" : source.Owner is int slot ?
                $"{_inn.Members.ElementAtOrDefault(slot) ?? "冒険者"}の所有カード" : "荷物袋";
            var lines = new StackPanel { Spacing = 8 };
            void Add(string value, bool heading = false)
            {
                var text = Text(value, heading ? 20 : 16, heading ? Ink : Muted, role: heading ? FontRole.Heading : FontRole.Dialog);
                text.TextWrapping = TextWrapping.Wrap;
                lines.Children.Add(text);
            }
            Add(source.Card.Name, true);
            Add(location + (source.Card.Quantity > 1 ? $"　{source.Card.Quantity}枚のうち1枚" : "　1枚"));
            if (!string.IsNullOrWhiteSpace(source.Card.Uses.Description)) Add(source.Card.Uses.Description);
            if (selling)
            {
                long amount = offer.Amount!.Value;
                bool shared = offer.Account == "shared_money";
                long balance = shared ? _inn.SharedMoney : _inn.PartyMoney;
                Add($"{amount:N0} SPで売却します。");
                Add($"{(shared ? "共有資金" : "パーティ所持金")} {balance:N0} → {balance + amount:N0} SP");
            }
            else Add("代金は受け取れません。");
            Add("この操作は取り消せません。");
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root, Title = selling ? "カードを売却" : "カードを破棄",
                Content = new ScrollViewer { Content = lines, MaxHeight = Math.Max(120, ActualHeight - 220),
                    HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                PrimaryButtonText = selling ? "売却" : "破棄", CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, selling ? "カードを売却" : "カードを破棄");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            // The exact quote and card revision are captured before the dialog.
            // Never submit a different quote or automatically retry a mutation.
            if (_inventory?.Revision != source.Revision) throw new InnConflictException("カードの情報が更新されました。");
            var inventory = await _dispose!(source, action);
            if (inventory.Money is not int money || inventory.SharedMoney is not int sharedMoney)
                throw new LocalizedException("処分後の残高を確認できませんでした。");
            _inn = _inn with { Revision = inventory.Revision, PartyMoney = money, SharedMoney = sharedMoney };
            Apply(inventory);
            succeeded = true;
            Feedback(selling ? $"「{source.Card.Name}」を{offer.Amount:N0} SPで売却しました。"
                : $"「{source.Card.Name}」を破棄しました。", InfoBarSeverity.Success);
        }
        catch (Exception error)
        {
            // A lost response may have committed, so invalidate all stale
            // positions, reload, and leave mutations disabled if reload fails.
            _inventory = null; UpdateInformantAvailability();
            DrawCards(_bag, null); DrawCards(_pocket, _member); DrawCards(_storage, null);
            Feedback(ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
            await ReloadAsync(resetMember: false);
        }
        finally
        {
            void ReleaseMutationGate()
            {
                _busy = false; UpdateInformantAvailability(); _back.IsEnabled = true;
            }
            if (succeeded)
            {
                // The new card controls are realized after Apply. Finish scroll
                // and focus restoration before allowing another card action;
                // a queued restore must never override the next user choice.
                if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    try
                    {
                        if (!IsLoaded) return;
                        pane.Scroll.ChangeView(null,scroll,null,disableAnimation:true);
                        if (pane.BatchCards.Count > 0)
                            pane.BatchCards[Math.Min(position,pane.BatchCards.Count-1)].Button.Focus(FocusState.Programmatic);
                        else pane.Search.Focus(FocusState.Programmatic);
                    }
                    finally { ReleaseMutationGate(); }
                })) ReleaseMutationGate();
            }
            else
            {
                try { if (_inventory?.Revision == source.Revision && anchor.IsLoaded) anchor.Focus(FocusState.Programmatic); }
                finally { ReleaseMutationGate(); }
            }
        }
    }
}
