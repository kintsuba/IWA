using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private ScenarioDiagnosticsWindow? _diagnosticsWindow;
    private DiagnosticCapture? _lastDiagnostic;
    private readonly JsonArray _diagnosticWarnings=new();
    private void AddDiagnosticWarning(string reason,string? path=null,int count=1)
    {
        if(!_engine.SupportsDebugDiagnostics||_engine.DebugEnvironmentId is null||_diagnosticWarnings.Count>=256)return;
        _diagnosticWarnings.Add(new JsonObject{["reason"]=reason,["path"]=path,["count"]=count});
    }
    private async Task<DiagnosticCapture?> ReadDiagnosticsAsync()
    {
        if(_busy||_closing is not null||_disconnected)return null;
        DiagnosticCapture? result=null;
        await RunCampActionAsync(async token=>{result=await DiagnosticCapture.ReadAsync(_engine,token,_diagnosticWarnings);});
        if(result is not null)_lastDiagnostic=result;
        return result;
    }
    private async Task<JsonNode?> ReadDiagnosticOrdersAsync()
    {
        if(_busy||_closing is not null||_disconnected)return null;
        JsonNode? result=null;
        await RunCampActionAsync(async token=>{result=await _engine.RequestAsync(new(){["command"]="debug_battle",["debug_action"]="read"},token);});
        return result;
    }
    private async Task<bool> SetDiagnosticOrderAsync(JsonObject request)
    {
        if(_busy||_closing is not null||_disconnected)return false;
        bool accepted=false;
        await RunCampActionAsync(async token=>{var r=await _engine.RequestAsync(request,token);accepted=r["accepted"]?.GetValue<bool>()==true;});
        return accepted;
    }
    private async Task OpenDiagnosticsAsync()
    {
        if(_diagnosticsWindow is {} existing){existing.Activate();await existing.RefreshAsync();return;}
        var capture=await ReadDiagnosticsAsync();
        if(_closing is not null)return;
        var window=new ScenarioDiagnosticsWindow(capture,ReadDiagnosticsAsync,_engine.Supports("debug_battle")?ReadDiagnosticOrdersAsync:null,SetDiagnosticOrderAsync,OpenDiagnosticOriginAsync,RestoreDiagnosticRoundAsync);
        _diagnosticsWindow=window;window.Closed+=(_,_)=>{if(ReferenceEquals(_diagnosticsWindow,window))_diagnosticsWindow=null;};
        window.Activate();
    }
    private async Task<bool> OpenDiagnosticOriginAsync(long generation,long seq)
    {
        if(_busy||_closing is not null||_traceRequest||_disconnected||!TraceSupported||!NumericDisplay.Debug)return false;
        bool found=false;
        await RunCampActionAsync(async token=>{
            var window=_traceWindow;
            if(window?.SelectSequence(generation,seq)==true){found=true;return;}
            var result=await _engine.RequestAsync(new(){["command"]="debug_trace_read",["generation"]=generation,["after"]=Math.Max(0,seq-1),["limit"]=64,["details"]=true},token);
            if(result["entries"] is not JsonArray entries||!entries.Any(v=>v?["seq"]?.GetValue<long>()==seq))return;
            if(window is null){
                window=new ScenarioTraceWindow(_scenarioName,DecisionsSupported,_engine.Supports("debug_trace_location")?OpenTraceEditorAsync:null);
                _traceWindow=window;var created=window;window.Closed+=(_,_)=>{if(ReferenceEquals(_traceWindow,created))_traceWindow=null;};
            }
            window.Reset();window.Apply(result);found=window.SelectSequence(generation,seq);
        });
        return found;
    }
    private async Task<bool> RestoreDiagnosticRoundAsync(long instance,int round)
    {
        if(_busy||_closing is not null||_disconnected||XamlRoot is not {} root)return false;
        bool restored=false;
        await RunCampActionAsync(async token=>{
            var point=await _engine.RequestAsync(new(){["command"]="debug_battle",["debug_action"]="round_point",["battle_instance"]=instance,["round"]=round},token);
            if(point["checkpoint"] is not JsonObject checkpoint)return;
            var confirmation=new CenteredActionDialog{XamlRoot=root,Title="検証地点へ戻る",Content=point["exact"]?.GetValue<bool>()==true?"指定したラウンドの検証地点に戻ります。":"直前の検証地点に戻ります。残りのラウンドは通常どおり進めてください。",PrimaryButtonText="戻る",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            if(await confirmation.ShowAsync()!=ContentDialogResult.Primary)return;
            var result=await _engine.RequestAsync(new(){["command"]="debug_checkpoint",["debug_action"]="restore",["checkpoint_id"]=checkpoint["id"]?.DeepClone()},token,TimeSpan.FromMinutes(2));
            CloseTraceWindow();_audio.StopEffects();_audio.StopEffectBoosterSound();_holdCtrl.Stop();_scenarioWaitTimer.Stop();ResetEffectBoosterInput();ClearEffectBoosterBackdrop();ClearEffectBoosterOverlay();
            await _audio.ReleaseScenarioAsync();
            await _audio.ApplyScenarioResponseAsync(result,AssetPath,ReportAudio,_scenarioMaterialIdentity,_packedScenario,(request,t)=>_engine.RequestAsync(request,t),token);
            var message=new AdventureMessage(result);await message.DecodeGlyphsAsync(token);_log.Clear();_log.AddMessage(message);
            if(_panel.Visibility==Visibility.Visible)ClosePanel();
            await DisplayAsync(result,message,token,resumed:true);restored=true;
        });
        return restored;
    }
    private async Task FinishDiagnosticsAsync()
    {
        var window=_diagnosticsWindow;_diagnosticsWindow=null;window?.Close();
        if(!_engine.SupportsDebugDiagnostics||_engine.DebugEnvironmentId is null)return;
        // Use a separate timeout: the adventure lifetime is already cancelled.
        // Never retry a scenario operation to obtain its diagnostics.
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try{
            if(!_disconnected){var capture=await DiagnosticCapture.ReadAsync(_engine,timeout.Token,_diagnosticWarnings);if(capture is not null)_lastDiagnostic=capture;}
        }catch(Exception){if(_lastDiagnostic is not null)_lastDiagnostic.Data["partial"]=true;}
        if(_lastDiagnostic is not null)DiagnosticCapture.Last=_lastDiagnostic;
    }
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
        if(_engine.SupportsDebugDiagnostics){
            var diagnostics=new MenuFlyoutItem{Text="シナリオの診断",FontFamily=UiFonts.For(FontRole.MenuItem)};
            AutomationProperties.SetAutomationId(diagnostics,"AdventureDiagnostics");diagnostics.Click+=async(_,_)=>await OpenDiagnosticsAsync();
            menu.Items.Add(diagnostics);
        }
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