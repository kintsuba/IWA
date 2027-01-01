using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private void AddDebugCheckpointBadge()
    {
        if(_engine.DebugEnvironmentId is null)return;
        var badge=new Border{HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(8),Padding=new Thickness(8,4,8,4),Background=StatusBackground,CornerRadius=new CornerRadius(4),
            IsHitTestVisible=false,MaxWidth=300,Child=Text($"検証中 · {_inn.Name}",15,Ivory,role:FontRole.Status)};
        AutomationProperties.SetAutomationId(badge,"DebugEnvironmentBadge");
        Children.Add(badge);
    }
    private void AddDebugCheckpointMenu(MenuFlyout menu)
    {
        if(_engine.DebugEnvironmentId is null)return;
        var item=new MenuFlyoutItem{Text="チェックポイント",FontFamily=UiFonts.For(FontRole.MenuItem)};
        AutomationProperties.SetAutomationId(item,"AdventureDebugCheckpoints");
        item.Click+=async(_,_)=>await OpenDebugCheckpointsAsync();
        menu.Items.Add(item);
        if (_engine.SupportsDebugStepping)
        {
            var stepping=new MenuFlyoutItem{Text="ステップ実行",FontFamily=UiFonts.For(FontRole.MenuItem)};
            AutomationProperties.SetAutomationId(stepping,"AdventureDebugStep");
            stepping.Click+=async(_,_)=>await RunCampActionAsync(cancellation=>_engine.OpenDebugStepperAsync(cancellation));
            menu.Items.Add(stepping);
        }
    }
    private void ApplyDebugSaveAvailability(JsonNode state)
    {
        bool canSave = state["can_save"]?.GetValue<bool>() == true;
        if (_canSave == canSave) return;
        _canSave = canSave;
        if (_inArea && !_skinSystem && !_skinDeparture) FillCampCards();
        RefreshCamp();
    }

    private async Task<bool> RefreshDebugSaveAvailabilityAsync(CancellationToken cancellation)
    {
        var state = await _engine.RequestAsync(new() { ["command"] = "debug_checkpoint", ["debug_action"] = "list" }, cancellation);
        ApplyDebugSaveAvailability(state);
        if (_canSave) return true;
        Report(state["source_tainted"]?.GetValue<bool>() == true
            ? "シナリオが変更されたため、この試行は保存できません。復元または再テストしてください。"
            : "現在の状態では保存できません。", InfoBarSeverity.Warning);
        return false;
    }

    private async Task OpenDebugCheckpointsAsync()
    {
        if(XamlRoot is not { } root || _engine.DebugEnvironmentId is null || _waitingForScenario || _traceRequest)return;
        await RunCampActionAsync(async cancellation=>
        {
            while(!cancellation.IsCancellationRequested)
            {
                var state=await _engine.RequestAsync(new(){["command"]="debug_checkpoint",["debug_action"]="list"},cancellation);
                ApplyDebugSaveAvailability(state);
                var choice=await DebugCheckpointDialogs.CheckpointAsync(root,state,true);
                if(choice is null)return;
                JsonObject request;
                if(choice.Action=="variables")
                {
                    var variables=await _engine.RequestAsync(new(){["command"]="debug_checkpoint",["debug_action"]="variables"},cancellation);
                    var edit=await DebugCheckpointDialogs.VariableAsync(root,variables["variables"]!.AsArray());
                    if(edit is null)continue;
                    request=edit;
                }
                else
                {
                    if(choice.Action!="save" && !await DebugCheckpointDialogs.ConfirmAsync(root,choice))continue;
                    request=DebugCheckpointDialogs.Request(choice);
                }
                var result=await _engine.RequestAsync(request,cancellation,TimeSpan.FromMinutes(2));
                if(choice.Action=="delete")continue;
                if(choice.Action=="save"){Report("チェックポイントを保存しました。",InfoBarSeverity.Success);return;}
                CloseTraceWindow();
                _audio.StopEffects();_audio.StopEffectBoosterSound();
                _holdCtrl.Stop();_scenarioWaitTimer.Stop();ResetEffectBoosterInput();ClearEffectBoosterBackdrop();ClearEffectBoosterOverlay();
                await _audio.ReleaseScenarioAsync();
                await _audio.ApplyScenarioResponseAsync(result,AssetPath,ReportAudio,_scenarioMaterialIdentity,_packedScenario,
                    (request,token)=>_engine.RequestAsync(request,token),cancellation);
                var message=new AdventureMessage(result);await message.DecodeGlyphsAsync(cancellation);
                _log.Clear();_log.AddMessage(message);
                if(_panel.Visibility==Visibility.Visible)ClosePanel();
                await DisplayAsync(result,message,cancellation,resumed:true);
                Report(choice.Action=="variables"?"変数を変更しました。":"チェックポイントを復元しました。",InfoBarSeverity.Success);
                return;
            }
        });
    }
}