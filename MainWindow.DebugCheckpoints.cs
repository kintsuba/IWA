using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IWA;

internal sealed partial class MainWindow
{
    private bool _openingDebugEnvironment;
    private async Task OpenDebugEnvironmentsAsync(Action returnToInn)
    {
        if(_openingDebugEnvironment || !NumericDisplay.Debug || _layout.XamlRoot is not { } root)return;
        _openingDebugEnvironment=true;
        EngineConnection? engine=null;
        try
        {
            var preceding=_screenHost.Child;
            engine=await EngineConnection.StartAsync(CancellationToken.None);
            if(!engine.SupportsDebugCheckpoints){ShowNotice("このエンジンは検証用の宿に対応していません。",InfoBarSeverity.Warning);return;}
            JsonNode opened;
            while(true)
            {
                var environments=await engine.RequestAsync(new(){["command"]="debug_environment",["debug_action"]="list"},CancellationToken.None);
                var selection=await DebugCheckpointDialogs.EnvironmentAsync(root,environments["environments"]!.AsArray());
                if(selection is null || _screenHost.Child!=preceding)return;
                var id=selection.Row["environment_id"]!.GetValue<string>();
                if(selection.Delete)
                {
                    string name=selection.Row["name"]!.GetValue<string>();long count=selection.Row["point_count"]!.GetValue<long>();
                    var answer=await new CenteredActionDialog{XamlRoot=root,Title="検証用の宿を削除しますか？",Content=$"「{name}」と保存地点 {count} 件を削除します。通常の宿は変更しません。",
                        PrimaryButtonText="削除",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close}.ShowAsync();
                    if(answer==ContentDialogResult.Primary)await engine.RequestAsync(new(){["command"]="debug_environment",["debug_action"]="delete",["environment_id"]=id,["name"]=name,["point_count"]=count},CancellationToken.None);
                    continue;
                }
                opened=await engine.RequestAsync(new(){["command"]="debug_environment",["debug_action"]="open",["environment_id"]=id},CancellationToken.None);
                break;
            }
            var inn=EngineClient.ReadInn("",opened["prepared_inn"]!);
            while(_screenHost.Child==preceding)
            {
                var state=await engine.RequestAsync(new(){["command"]="debug_checkpoint",["debug_action"]="list"},CancellationToken.None);
                var choice=await DebugCheckpointDialogs.CheckpointAsync(root,state,false);
                if(choice is null)return;
                if(!await DebugCheckpointDialogs.ConfirmAsync(root,choice))continue;
                var result=await engine.RequestAsync(DebugCheckpointDialogs.Request(choice),CancellationToken.None,TimeSpan.FromMinutes(2));
                if(choice.Action=="delete")continue;
                string path=result["scenario_path"]?.GetValue<string>()??throw new LocalizedException("シナリオの場所を確認できません。");
                string format=result["scenario_format"]?.GetValue<string>()??(Path.GetExtension(path).ToLowerInvariant() is ".xml" or ".wsn"?"WSN":"NEXT");
                var work=new ScenarioView(path,result["title"]?.GetValue<string>(),null,null,format,null,null,false,false,
                    ArchiveMember:result["archive_member"]?.GetValue<string>(),ArchiveRevision:result["archive_revision"]?.GetValue<string>());
                if(_screenHost.Child!=preceding)return;
                NumericDisplay.ExitUtility();_audio.StopEffects();
                var adventure=new AdventureScreen(work,inn,engine,result,_audio,ToggleFullScreen,ShowSettingsAsync,()=>_settings,SaveBattleRoundPreference,
                    _=>{returnToInn();return Task.CompletedTask;},this,resumed:choice.Action=="restore",saveTrialToolbarPosition:SaveTrialToolbarPosition);
                Title="CardWirth REIWA · 検証中 · "+work.Name;
                ShowScreen(adventure,showStatusBar:false);
                engine=null;return;
            }
        }
        catch(Exception error){ShowNotice("検証用の宿",ErrorMessages.Describe(error),InfoBarSeverity.Error,error);}
        finally{if(engine is not null)await engine.DisposeAsync();_openingDebugEnvironment=false;}
    }
}