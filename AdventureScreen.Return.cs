using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private bool _returnPlaying;
    private bool _returnPlayed;
    private TaskCompletionSource<bool>? _returnAcknowledgement;
    private void AcknowledgeReturn() => _returnAcknowledgement?.TrySetResult(true);

    // The successful RE response already committed growth and recovery. This
    // sequence is purely presentation and never sends another engine request.
    private async Task<bool> PlayReturnAsync(JsonNode result, CancellationToken cancellation)
    {
        if (_skinSystem || _skinDeparture || result["inn_saved"]?.GetValue<bool>() != true ||
            result["return_members"] is not JsonArray rows ||
            result["finished"]?.GetValue<bool>() != true ||
            result["phase"]?.GetValue<string>() is "game_over" or "battle_defeat") return false;
        if (_returnPlayed) return true;
        _returnPlayed = _returnPlaying = true;
        try
        {
            var returned = rows.OfType<JsonObject>().Where(row => Integer(row["id"]) is int slot &&
                slot >= 0 && slot < _inn.Members.Length && Integer(row["level_before"]) is > 0 &&
                Integer(row["origin_before"]) is > 0 && Integer(row["origin_after"]) is > 0 &&
                Integer(row["level_after"]) is > 0).ToArray();
            // Keep the field's original slot positions even when the final
            // roster was compacted. Return metadata references those positions.
            var presentation = result.DeepClone();
            presentation["party_visible"] = true;
            if (presentation is JsonObject original)
            {
                original.Remove("battle");
                original.Remove("portrait");
                original.Remove("portrait_image");
                original.Remove("portrait_layers");
            }
            await DisplayAsync(presentation, new AdventureMessage(new JsonObject()), cancellation,
                resumed: true, returnPresentation: true);
            _party.PrepareReturn(returned.ToDictionary(row => Integer(row["id"])!.Value, row => Integer(row["level_before"])!.Value));
            SetPartyVisible(true, immediate: true);
            foreach (var row in returned)
            {
                cancellation.ThrowIfCancellationRequested();
                int slot = Integer(row["id"])!.Value;
                int before = Integer(row["origin_before"])!.Value;
                int after = Integer(row["origin_after"])!.Value;
                int final = Integer(row["level_after"])!.Value;
                int count = Math.Clamp(after - before, 0, 254);
                for (int step = 1; step <= Math.Max(1, count); step++)
                {
                    bool recovery = step == Math.Max(1, count);
                    if (recovery) _audio.PlaySystemEffect("Harvest");
                    int level = count == 0 ? final : before + step;
                    await ReturnFlipAsync(slot, () =>
                    {
                        _party.SetReturnLevel(slot, level);
                        if (recovery && row["card_status"] is JsonObject status) _party.ApplyCueStatus(slot, status);
                    }, cancellation);
                }
                if (count > 0)
                {
                    await ShowReturnMessageAsync(slot, after, cancellation);
                    if (after != final) await ReturnFlipAsync(slot, () => _party.SetReturnLevel(slot, final), cancellation);
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A presentation failure must not strand the already-saved inn.
            Report("帰宿時の演出を表示できませんでした。保存結果は宿で確認できます。", InfoBarSeverity.Warning, error);
        }
        finally
        {
            _returnPlaying = false;
            _returnAcknowledgement = null;
            _dialog.Visibility = Visibility.Collapsed;
            _choices.Children.Clear();
        }
        return true;
    }

    private async Task ReturnFlipAsync(int slot, Action change, CancellationToken cancellation)
    {
        var card = _party.CardForEffect(slot);
        if (card is null || CtrlDown() || !CardMotion.Enabled) { change(); return; }
        const int duration = 200;
        var oldTransform = card.RenderTransform;
        var oldOrigin = card.RenderTransformOrigin;
        var transform = new CompositeTransform();
        card.RenderTransform = transform;
        card.RenderTransformOrigin = new(.5, .5);
        var animation = CardMotion.Effect(transform, "reverse", card.ActualWidth, duration);
        try
        {
            animation.Begin();
            await Task.Delay(duration / 2, cancellation);
            change();
            await Task.Delay(duration / 2, cancellation);
        }
        finally
        {
            animation.Stop();
            card.RenderTransform = oldTransform;
            card.RenderTransformOrigin = oldOrigin;
        }
    }

    private async Task ShowReturnMessageAsync(int slot, int level, CancellationToken cancellation)
    {
        if (CtrlDown()) return;
        var message = new AdventureMessage(new JsonObject
        {
            ["message"] = $"{_inn.Members[slot]}はレベル{level}になった！",
            ["message_layout"] = new JsonObject { ["centering_y"] = true, ["boundary_check"] = true }
        });
        ImageSource? portrait = _inn.MemberPortraits.ElementAtOrDefault(slot) is { Length: > 0 }
            ? await ReadSpeakerPortraitAsync(new JsonObject { ["speaker_slot"] = slot }) : null;
        _messageBody.ColumnDefinitions[0].Width = new GridLength(portrait is null ? 0 : DialogueLines.PortraitInset);
        ScenarioDensityArt.SetSource(_speakerPortrait, portrait);
        _speakerPortrait.Visibility = portrait is null ? Visibility.Collapsed : Visibility.Visible;
        _displayedMessage = message;
        _useWsnMessageLayout = true;
        ApplyMessageFont();
        _log.AddMessage(message);
        _messageScrollTarget = 0;
        _messageScroll.ChangeView(null, 0, null, disableAnimation: true);
        _choices.Children.Clear();
        _choices.SetPreferredColumns(null);
        _choices.AddChoice("OK", AcknowledgeReturn, "ReturnLevelupOK");
        _choiceHost.Visibility = Visibility.Visible;
        _dialog.Visibility = Visibility.Visible;
        UpdateDialogueFrame();
        FitSceneLayers(_scene.ActualWidth, _sceneViewportHeight);
        // The click/Space/pad action which ended the adventure is not an
        // acknowledgement. Enable the new standalone OK after a short turn.
        var ok = _choices.Children.OfType<Button>().FirstOrDefault();
        if (ok is not null) ok.IsEnabled = false;
        await Task.Delay(120, cancellation);
        var acknowledgement = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _returnAcknowledgement = acknowledgement;
        try
        {
            if (ok is not null) { ok.IsEnabled = true; ok.Focus(FocusState.Programmatic); }
            if (CtrlDown()) acknowledgement.TrySetResult(true);
            await acknowledgement.Task.WaitAsync(cancellation);
        }
        finally
        {
            _returnAcknowledgement = null;
            _dialog.Visibility = Visibility.Collapsed;
            _choices.Children.Clear();
        }
    }
}
