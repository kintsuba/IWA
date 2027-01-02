using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private ScenarioDiagnosticsWindow? _diagnosticsWindow;
    private string? _caseName;
    private async Task RecordCaseAsync()
    {
        if(XamlRoot is not {} root)return;
        await RunCampActionAsync(async token=>{
            var state=await _engine.RequestAsync(new(){["command"]="debug_case",["debug_action"]="status"},token);
            if(state["available"]?.GetValue<bool>()!=true){Report("この試行は再実行用に記録できません。再テストからやり直してください。",InfoBarSeverity.Warning);return;}
            bool hasSteps=(state["steps"]?.GetValue<int>()??0)>0;
            var entry=new CenteredEntry{MaxLength=80,Text=_caseName??"",PlaceholderText="例：宝箱の二重取得"};
            AutomationProperties.SetAutomationId(entry,"DebugCaseName");
            var dialog=new CenteredActionDialog{XamlRoot=root,Title="テストケースの保存",Content=new StackPanel{Spacing=8,Children={Text($"開始から {state["steps"]} 件の操作を記録しています。",14),Text("ケース名",14),entry}},PrimaryButtonText="帰還時に保存",SecondaryButtonText="途中保存",CloseButtonText="取消",IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(entry.Text),IsSecondaryButtonEnabled=hasSteps&&!string.IsNullOrWhiteSpace(entry.Text)};
            entry.TextChanged+=(_,_)=>{dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(entry.Text);dialog.IsSecondaryButtonEnabled=hasSteps&&dialog.IsPrimaryButtonEnabled;};
            var result=await dialog.ShowAsync();
            if(result==ContentDialogResult.Primary){_caseName=entry.Text.Trim();Report("帰還時にテストケースを保存します。",InfoBarSeverity.Informational);}
            else if(result==ContentDialogResult.Secondary){
                await _engine.RequestAsync(new(){["command"]="debug_case",["debug_action"]="save",["name"]=entry.Text.Trim()},token);
                Report("テストケースを保存しました。",InfoBarSeverity.Success);
            }
        });
    }
    private async Task DebugCaseCycleAsync()
    {
        if(XamlRoot is not {} root||!_canSave)return;
        await RunCampActionAsync(async token=>{
            var confirm=new CenteredActionDialog{XamlRoot=root,Title="通常の中断・再開を検証",Content=Text("検証用の宿に通常の中断データを保存し、そこから再開します。通常の宿には影響しません。",14),PrimaryButtonText="中断・再開",CloseButtonText="取消"};
            if(await confirm.ShowAsync()!=ContentDialogResult.Primary)return;
            var result=await _engine.RequestAsync(new(){["command"]="debug_case",["debug_action"]="cycle"},token,TimeSpan.FromMinutes(2));
            ResetTrialTrace();_audio.StopEffects();_audio.StopEffectBoosterSound();_holdCtrl.Stop();_scenarioWaitTimer.Stop();ResetEffectBoosterInput();ClearEffectBoosterBackdrop();ClearEffectBoosterOverlay();
            await _audio.ReleaseScenarioAsync();
            await _audio.ApplyScenarioResponseAsync(result,AssetPath,ReportAudio,_scenarioMaterialIdentity,_packedScenario,(request,t)=>_engine.RequestAsync(request,t),token);
            var message=new AdventureMessage(result);await message.DecodeGlyphsAsync(token);_log.Clear();_log.AddMessage(message);
            if(_panel.Visibility==Visibility.Visible)ClosePanel();
            await DisplayAsync(result,message,token,resumed:true);
            Report(result["case_resume_check"]?["equal"]?.GetValue<bool>()==true?"中断・再開前後の状態が一致しました。":"中断・再開前後に差があります。",result["case_resume_check"]?["equal"]?.GetValue<bool>()==true?InfoBarSeverity.Success:InfoBarSeverity.Warning);
        });
    }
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
        if(_busy||_closing is not null||_disconnected||request["order_generation"]?.GetValue<long>()!=_engine.DebugGeneration)return false;
        bool accepted=false;
        await RunCampActionAsync(async token=>{var r=await _engine.RequestAsync(request,token);accepted=r["accepted"]?.GetValue<bool>()==true;});
        return accepted;
    }
    private async Task OpenDiagnosticsAsync()
    {
        if(_diagnosticsWindow is {} existing){existing.Activate();await existing.RefreshAsync();return;}
        var capture=await ReadDiagnosticsAsync();
        if(_closing is not null)return;
        var window=new ScenarioDiagnosticsWindow(capture,ReadDiagnosticsAsync,_engine.Supports("debug_battle")?ReadDiagnosticOrdersAsync:null,SetDiagnosticOrderAsync,RestoreDiagnosticRoundAsync);
        _diagnosticsWindow=window;window.Closed+=(_,_)=>{if(ReferenceEquals(_diagnosticsWindow,window))_diagnosticsWindow=null;};
        window.Activate();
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
            ResetTrialTrace();_audio.StopEffects();_audio.StopEffectBoosterSound();_holdCtrl.Stop();_scenarioWaitTimer.Stop();ResetEffectBoosterInput();ClearEffectBoosterBackdrop();ClearEffectBoosterOverlay();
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
        if(_engine.SupportsDebugCases&&_caseName is {} name&&_engine.DebugEnvironmentId is not null&&!_disconnected){
            using var caseTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try{await _engine.RequestAsync(new(){["command"]="debug_case",["debug_action"]="save",["name"]=name},caseTimeout.Token);ScenarioCaseWindow.LastSaveMessage="テストケースを保存しました。";}
            catch(Exception){ScenarioCaseWindow.LastSaveMessage="テストケースを保存できませんでした。";}
            _caseName=null;
        }
        if(!_engine.SupportsDebugDiagnostics||_engine.DebugEnvironmentId is null)return;
        // Use a separate timeout: the adventure lifetime is already cancelled.
        // Never retry a scenario operation to obtain its diagnostics.
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try{
            if(!_disconnected){var capture=await DiagnosticCapture.ReadAsync(_engine,timeout.Token,_diagnosticWarnings);if(capture is not null)_lastDiagnostic=capture;}
        }catch(Exception){if(_lastDiagnostic is not null)_lastDiagnostic.Data["partial"]=true;}
        if(_lastDiagnostic is not null)DiagnosticCapture.Last=_lastDiagnostic;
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
        if(_engine.SupportsDebugCases){
            var record=new MenuFlyoutItem{Text="テストケースの保存",FontFamily=UiFonts.For(FontRole.MenuItem)};
            AutomationProperties.SetAutomationId(record,"AdventureDebugCase");record.Click+=async(_,_)=>await RecordCaseAsync();menu.Items.Add(record);
            var cycle=new MenuFlyoutItem{Text="通常の中断・再開を検証",FontFamily=UiFonts.For(FontRole.MenuItem)};
            AutomationProperties.SetAutomationId(cycle,"AdventureDebugCaseCycle");cycle.Click+=async(_,_)=>await DebugCaseCycleAsync();menu.Items.Add(cycle);
            menu.Opening+=(_,_)=>cycle.IsEnabled=_canSave;
        }
        if (_engine.SupportsDebugStepping)
        {
            var stepping=new MenuFlyoutItem{Text="ステップ実行",FontFamily=UiFonts.For(FontRole.MenuItem)};
            AutomationProperties.SetAutomationId(stepping,"AdventureDebugStep");
            stepping.Click+=async(_,_)=>await OpenTrialStepAsync();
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

    private async Task OpenDebugCheckpointsAsync(string? shortcut = null)
    {
        if(XamlRoot is not { } root || _engine.DebugEnvironmentId is null || _waitingForScenario)return;
        await RunCampActionAsync(async cancellation=>
        {
            while(!cancellation.IsCancellationRequested)
            {
                var state=await _engine.RequestAsync(new(){["command"]="debug_checkpoint",["debug_action"]="list"},cancellation);
                ApplyDebugSaveAvailability(state);
                // Check the selected point against the current list, not only the cached name.
                // A changed scenario or a deleted point must not bypass the list's restore guard.
                if (_returnPoint is { } remembered &&
                    !(state["checkpoints"] is JsonArray points && points.OfType<JsonObject>().Any(row =>
                        row["id"]?.GetValue<string>() == remembered.Id &&
                        row["restorable"]?.GetValue<bool>() != false)))
                {
                    _returnPoint = null;
                    if (shortcut == "restore")
                    {
                        Report("復元先を利用できません。地点一覧を確認してください。", InfoBarSeverity.Warning);
                        return;
                    }
                }
                if (shortcut == "save" && !_canSave)
                {
                    Report(state["source_tainted"]?.GetValue<bool>() == true
                        ? "シナリオが変更されたため、この試行は保存できません。"
                        : "現在の状態では保存できません。", InfoBarSeverity.Warning);
                    return;
                }
                if (shortcut == "variables" && state["can_edit_variables"]?.GetValue<bool>() != true)
                {
                    Report("現在の状態では変数を変更できません。", InfoBarSeverity.Warning);
                    return;
                }
                bool direct = shortcut is not null;
                var choice = shortcut switch
                {
                    "save" when _canSave => await DebugCheckpointDialogs.SavePointAsync(root),
                    "restore" when _returnPoint is not null => _returnPoint,
                    "variables" when state["can_edit_variables"]?.GetValue<bool>() == true => new DebugCheckpointDialogs.Choice("variables"),
                    null => await DebugCheckpointDialogs.CheckpointAsync(root,state,true),
                    _ => null
                };
                shortcut = null;
                if(choice is null)return;
                JsonObject request;
                if(choice.Action=="variables")
                {
                    var variables=await _engine.RequestAsync(new(){["command"]="debug_checkpoint",["debug_action"]="variables"},cancellation);
                    var edit=await DebugCheckpointDialogs.VariableAsync(root,variables["variables"]!.AsArray());
                    if(edit is null){if(direct)return;continue;}
                    request=edit;
                }
                else
                {
                    if(choice.Action!="save" && !await DebugCheckpointDialogs.ConfirmAsync(root,choice)){if(direct)return;continue;}
                    request=DebugCheckpointDialogs.Request(choice);
                }
                var result=await _engine.RequestAsync(request,cancellation,TimeSpan.FromMinutes(2));
                if(choice.Action=="delete")
                {
                    if (_returnPoint?.Id == choice.Id) _returnPoint = null;
                    continue;
                }
                if(choice.Action=="save"){
                    if (result["checkpoint"]?["id"]?.GetValue<string>() is string id)
                        _returnPoint = new("restore",id,choice.Name);
                    Report("チェックポイントを保存しました。",InfoBarSeverity.Success);return;}
                if (choice.Action == "restore") _returnPoint = choice;
                ResetTrialTrace();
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