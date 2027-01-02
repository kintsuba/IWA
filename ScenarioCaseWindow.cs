using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;
using static IWA.LedgerTheme;

namespace IWA;

// Each replay uses a fresh RE connection, separate from the normal inn and
// from the connection used to browse saved cases.
internal sealed class ScenarioCaseWindow : WindowEx
{
    private static ScenarioCaseWindow? _instance;
    internal static string? LastSaveMessage;
    private readonly Grid _root=new(){Padding=new Thickness(16),RowSpacing=8};
    private readonly ListView _list=new(){SelectionMode=ListViewSelectionMode.Single};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock _capacity=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock _details=new(){TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};
    private readonly ComboBox _mode=new(),_samples=new();
    private readonly ComboBox _coverageState=new(),_coverageKind=new();
    private readonly ListView _coverageList=new();
    private readonly Grid _coveragePanel=new(){RowSpacing=8,Visibility=Visibility.Collapsed};
    private readonly TextBlock _coverageSummary=new(){TextWrapping=TextWrapping.Wrap};
    private ScrollViewer? _detailScroll;
    private JsonArray _coverageRows=new();
    private readonly Button _run,_cancel,_coverage,_history,_read,_refresh,_originButton;
    private readonly MenuFlyoutItem _duplicate,_delete,_expect,_manageResults;
    private int? _remainingResults;
    private JsonNode? _lastOrigin;
    private string? _lastFingerprint;
    private ScenarioTraceWindow? _originWindow;
    private readonly CancellationTokenSource _life=new();
    private EngineConnection? _manager;
    private JsonArray _cases=new();
    private bool _working,_closed,_cancelRequested;
    private JsonNode? Selected=>_list.SelectedItem is ListViewItem {Tag:JsonNode row}?row:null;

    internal static async Task OpenAsync()
    {
        if(_instance is {} existing){existing.Activate();return;}
        var window=new ScenarioCaseWindow();_instance=window;
        window.Closed+=(_,_)=>{if(ReferenceEquals(_instance,window))_instance=null;};
        window.Activate();await window.LoadAsync();
    }
    private ScenarioCaseWindow()
    {
        Title="シナリオテスト";Width=840;Height=750;MinWidth=480;MinHeight=550;this.CenterOnScreen();
        _root.RequestedTheme=DisplayTheme;
        if(!UseContrastTheme){_root.Background=PlainSurface;_status.Foreground=_capacity.Foreground=_details.Foreground=Ink;StyleList(_list);}
        foreach(var label in new[]{_status,_capacity,_details}){label.FontFamily=UiFonts.For(FontRole.Body);label.FontSize=UiFonts.Size(FontRole.Body,14);}
        AutomationProperties.SetAutomationId(_status,"CaseStatus");AutomationProperties.SetAutomationId(_capacity,"CaseResultCapacity");AutomationProperties.SetAutomationId(_list,"CaseList");AutomationProperties.SetAutomationId(_details,"CaseDetails");
        Button Make(string label,string id,Func<Task> work){
            var b=Button(label,id=="CaseRun"?ButtonRole.Primary:ButtonRole.Standard);AutomationProperties.SetAutomationId(b,id);
            b.Click+=async(_,_)=>{if(!_working){await ExecuteAsync(work);}};return b;
        }
        var management = new MenuFlyout();
        MenuFlyoutItem Manage(string label, string id, Func<Task> work)
        {
            var item = new MenuFlyoutItem { Text = label, FontFamily = UiFonts.For(FontRole.MenuItem) };
            AutomationProperties.SetAutomationId(item, id);
            item.Click += async (_, _) => { if (!_working) await ExecuteAsync(work); };
            management.Items.Add(item);
            return item;
        }
        _refresh=Make("更新","CaseRefresh",RefreshAsync);
        _manageResults=Manage("結果管理","CaseManageResults",ManageResultsAsync);
        _run=Make("実行","CaseRun",RunAsync);
        _cancel=Button("取消",ButtonRole.Standard);AutomationProperties.SetAutomationId(_cancel,"CaseCancel");_cancel.Click+=(_,_)=>{_cancelRequested=true;_status.Text="取消を待っています…";};
        _coverage=Make("通過状況","CaseCoverage",CoverageAsync);_history=Make("実行結果","CaseHistory",HistoryAsync);
        _read=Make("操作と期待値","CaseRead",ReadAsync);_originButton=Make("出典へ","CaseOrigin",OpenOriginAsync);_duplicate=Manage("複製","CaseDuplicate",DuplicateAsync);_delete=Manage("削除…","CaseDelete",DeleteAsync);_expect=Manage("期待値を変更…","CaseExpect",ExpectAsync);
        _mode.Items.Add("再現試験");_mode.Items.Add("修正版との比較");_mode.Items.Add("統計用の試行");_mode.Items.Add("初期条件の比較");_mode.Items.Add("統計結果を再現");_mode.SelectedIndex=0;
        _samples.Items.Add("1回");_samples.Items.Add("5回");_samples.Items.Add("10回");_samples.SelectedIndex=0;
        foreach(var (box,id,label) in new[]{(_mode,"CaseMode","試験の種類"),(_samples,"CaseSamples","試行数")}){
            StylePaperComboBox(box,standardSize:true,flat:true);box.HorizontalAlignment=HorizontalAlignment.Stretch;AutomationProperties.SetAutomationId(box,id);AutomationProperties.SetName(box,label);
        }
        _mode.SelectionChanged+=(_,_)=>Enable();
        var modes=new Grid{ColumnSpacing=8};modes.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});modes.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});modes.Children.Add(_mode);Grid.SetColumn(_samples,1);modes.Children.Add(_samples);
        var manage = Button("管理 ▾", ButtonRole.Standard);
        AutomationProperties.SetAutomationId(manage, "CaseManagement");
        manage.Flyout = management;
        var commands = new CommunityToolkit.WinUI.Controls.WrapPanel
        {
            HorizontalSpacing = 8, VerticalSpacing = 6,
            Children = { _run, _cancel, _coverage, _history, _originButton, _read, _refresh, manage }
        };
        var top = new StackPanel { Spacing = 8, Children = { _status, _capacity, modes, commands } };
        _root.RowDefinitions.Add(new(){Height=GridLength.Auto});_root.RowDefinitions.Add(new(){Height=new GridLength(130)});_root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        _root.SizeChanged+=(_,e)=>_root.RowDefinitions[1].Height=new GridLength(e.NewSize.Width<640?Math.Clamp(e.NewSize.Height*0.13,70,105):Math.Clamp(e.NewSize.Height*0.20,100,170));
        _root.Children.Add(top);Grid.SetRow(_list,1);_root.Children.Add(_list);
        _detailScroll=new ScrollViewer{Content=_details,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetRow(_detailScroll,2);_root.Children.Add(_detailScroll);
        _coverageSummary.FontFamily=UiFonts.For(FontRole.Body);_coverageSummary.FontSize=UiFonts.Size(FontRole.Body,14);
        if(!UseContrastTheme){_coverageSummary.Foreground=Ink;StyleList(_coverageList);}
        _coverageList.FontFamily=UiFonts.For(FontRole.Body);_coverageList.FontSize=UiFonts.Size(FontRole.Body,14);AutomationProperties.SetAutomationId(_coverageList,"CaseCoverageRows");
        _coverageList.ItemContainerStyle=new Style(typeof(ListViewItem)){BasedOn=_coverageList.ItemContainerStyle,Setters={
            new Setter(Control.FontFamilyProperty,_coverageList.FontFamily),new Setter(Control.FontSizeProperty,_coverageList.FontSize),
            new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch),new Setter(FrameworkElement.MinHeightProperty,40d),
            new Setter(Control.PaddingProperty,new Thickness(10,5,10,5))}};
        _coverageList.ItemTemplate=(DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding}" TextWrapping="Wrap" /></DataTemplate>
            """);
        foreach(string label in new[]{"すべて","未通過","通過","不明"})_coverageState.Items.Add(label);
        foreach(string label in new[]{"すべての種類","エリア","戦闘","パッケージ","イベント","命令","ランダム判定"})_coverageKind.Items.Add(label);
        foreach(var (box,id,label) in new[]{(_coverageState,"CaseCoverageState","通過状態"),(_coverageKind,"CaseCoverageKind","経路の種類")}){
            box.HorizontalAlignment=HorizontalAlignment.Stretch;StylePaperComboBox(box,standardSize:true,flat:true);AutomationProperties.SetAutomationId(box,id);AutomationProperties.SetName(box,label);box.SelectionChanged+=(_,_)=>FilterCoverage();
        }
        _coverageState.SelectedIndex=_coverageKind.SelectedIndex=0;
        var filters=new Grid{ColumnSpacing=8};filters.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});filters.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});filters.Children.Add(_coverageState);Grid.SetColumn(_coverageKind,1);filters.Children.Add(_coverageKind);
        _coveragePanel.RowDefinitions.Add(new(){Height=GridLength.Auto});_coveragePanel.RowDefinitions.Add(new(){Height=GridLength.Auto});_coveragePanel.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        _coveragePanel.Children.Add(_coverageSummary);Grid.SetRow(filters,1);_coveragePanel.Children.Add(filters);Grid.SetRow(_coverageList,2);_coveragePanel.Children.Add(_coverageList);Grid.SetRow(_coveragePanel,2);_root.Children.Add(_coveragePanel);
        _list.SelectionChanged+=(_,_)=>{_lastOrigin=null;_lastFingerprint=null;Enable();ShowText();if(Selected is {} row)_details.Text=$"{row["name"]}\n{row["steps"]} 件の操作\n作品：{ScenarioName(row["path"]?.ToString())}\n作品の版：{Short(row["fingerprint"]?.ToString())}\n外部素材・環境は未検証";};
        Content=_root;WindowAppearance.Apply(this, _root);Closed+=async(_,_)=>{_closed=true;_originWindow?.Close();_originWindow=null;_life.Cancel();if(_manager is {} manager)await manager.DisposeAsync();_life.Dispose();};
        Enable();
    }
    private void Enable()
    {
        bool selected=Selected is not null&&!_working&&_manager is not null;
        _run.IsEnabled=_coverage.IsEnabled=_history.IsEnabled=_read.IsEnabled=_duplicate.IsEnabled=_delete.IsEnabled=_expect.IsEnabled=selected;
        _originButton.IsEnabled=selected&&_lastOrigin?["trace"] is JsonObject;_refresh.IsEnabled=!_working&&_manager is not null;_mode.IsEnabled=!_working;_samples.IsEnabled=!_working&&_mode.SelectedIndex==2;
        _manageResults.IsEnabled=!_working&&_manager is not null&&_remainingResults.HasValue;
        _cancel.Visibility = _running ? Visibility.Visible : Visibility.Collapsed;
        _run.Visibility = _running ? Visibility.Collapsed : Visibility.Visible;
        _originButton.Visibility = _lastOrigin?["trace"] is JsonObject ? Visibility.Visible : Visibility.Collapsed;
        _cancel.IsEnabled=_working&&_running;_list.IsEnabled=!_working;
    }
    private bool _running;
    private async Task LoadAsync()
    {
        try{
            _status.Text="読み込み中…";_manager=await EngineConnection.StartAsync(_life.Token);
            if(_closed)return;
            if(!_manager.SupportsDebugCases){_status.Text="このエンジンはシナリオテストに対応していません。";await _manager.DisposeAsync();_manager=null;Enable();return;}
            await ExecuteAsync(RefreshAsync);
        }catch(Exception){if(!_closed)_status.Text="シナリオテストを開けませんでした。";}
    }
    private async Task ExecuteAsync(Func<Task> action)
    {
        if(_closed||_working)return;_working=true;Enable();
        try{await action();}
        catch(OperationCanceledException){if(!_closed)_status.Text="取消しました。";}
        catch(Exception e){if(!_closed){_status.Text="操作を完了できませんでした。";_details.Text=e.Message;}}
        finally{_working=false;_running=false;if(!_closed)Enable();}
    }
    private Task<JsonNode> Ask(string command,string action,JsonObject? extra=null)
    {
        var q=extra??new JsonObject();q["command"]=command;if(action.Length>0)q["debug_action"]=action;
        return _manager!.RequestAsync(q,_life.Token,TimeSpan.FromSeconds(30));
    }
    private JsonObject CaseKey()=>new(){["case_id"]=Selected?["id"]?.DeepClone()};
    private async Task RefreshAsync()
    {
        string? id=Selected?["id"]?.ToString();
        var reply=await Ask("debug_case","list");if(_closed)return;
        UpdateCapacity(reply);
        _cases=reply["cases"]?.AsArray()??new();_list.Items.Clear();
        foreach(var row in _cases.OfType<JsonObject>()){
            string text=$"{row["name"]}　（{row["steps"]} 操作）";
            var item=new ListViewItem{Tag=row,Content=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontFamily=UiFonts.For(FontRole.Body),FontSize=UiFonts.Size(FontRole.Body,14)}};
            AutomationProperties.SetName(item,text);_list.Items.Add(item);
            if(row["id"]?.ToString()==id)_list.SelectedItem=item;
        }
        if(_list.SelectedItem is null&&_list.Items.Count>0)_list.SelectedIndex=0;
        _status.Text=LastSaveMessage??$"登録済み {_cases.Count} 件";
        LastSaveMessage=null;
        if(_cases.Count==0)_details.Text="検証用の宿でシナリオを開始し、冒険メニューからテストケースを保存してください。";
    }
    private void UpdateCapacity(JsonNode reply)
    {
        var cap=reply["result_capacity"];
        _remainingResults=cap?["remaining"]?.GetValue<int>();
        _capacity.Text=_remainingResults is int remaining?$"実行結果の保存枠：残り {remaining} / {cap?["limit"]} 件":"";
    }
    private async Task RefreshCapacityAsync()
    {
        if(!_closed)UpdateCapacity(await Ask("debug_case","list"));
    }
    private async Task RunAsync()
    {
        if(Selected is not {} selected)return;
        string id=selected["id"]!.ToString();
        string mode=_mode.SelectedIndex switch{1=>"compare",2=>"statistics",3=>"condition",4=>"sample_replay",_=>"replay"};
        int total=mode=="statistics"?(_samples.SelectedIndex switch{1=>5,2=>10,_=>1}):1;
        if(_root.XamlRoot is not {} root)return;
        if((mode is "replay" or "compare") && selected["requires_rerecord"]?.GetValue<bool>()==true){
            _status.Text="旧形式では比較に必要な情報が不足しています。テストケースを記録し直してください。";return;
        }
        await RefreshCapacityAsync();
        if(_remainingResults is int remaining&&remaining<total){
            _status.Text=$"保存枠が不足しています。結果管理から不要な結果を削除してください（必要 {total} 件）。";return;
        }
        string? alternate=null;
        if(mode is "condition" or "sample_replay"){
            var options=mode=="condition"?_cases.OfType<JsonObject>().Where(x=>x["id"]?.ToString()!=id).ToArray():(await Ask("debug_run","list",CaseKey()))["runs"]!.AsArray().OfType<JsonObject>().Where(x=>x["mode"]?.ToString() is "statistics" or "condition").ToArray();
            if(options.Length==0){_status.Text=mode=="condition"?"別の準備済みパーティのケースを保存してください。":"再現できる統計結果がありません。";return;}
            var list=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};StylePaperComboBox(list,standardSize:true,flat:true);AutomationProperties.SetAutomationId(list,"CaseRunSource");
            foreach(var row in options)list.Items.Add(mode=="condition"?row["name"]?.ToString():$"{Status(row["status"]?.ToString()??"")} · {row["seed"]?["seed"]}");
            list.SelectedIndex=0;
            var source=new CenteredActionDialog{XamlRoot=root,Title=mode=="condition"?"比較する初期条件":"再現する試行",Content=list,PrimaryButtonText="選択",CloseButtonText="取消"};
            if(await source.ShowAsync()!=ContentDialogResult.Primary)return;
            alternate=options[list.SelectedIndex][mode=="condition"?"id":"run_id"]?.ToString();
        }
        var confirm=new CenteredActionDialog{XamlRoot=root,Title="テストの実行",Content=Text($"{selected["name"]}：{total} 回。検証用の作業データから実行し、通常の宿は更新しません。",14),PrimaryButtonText="開始",CloseButtonText="取消"};
        if(await confirm.ShowAsync()!=ContentDialogResult.Primary)return;
        _running=true;_cancelRequested=false;Enable();var results=new JsonArray();
        string? statisticsVersion=null;
        bool statisticsStopped=false;
        for(int sample=0;sample<total&&!_cancelRequested&&!statisticsStopped;sample++){
            EngineConnection? engine=null;
            JsonNode result;
            try{
                engine=await EngineConnection.StartAsync(_life.Token);
                var request=new JsonObject{["command"]="debug_run",["debug_action"]="start",["case_id"]=id,["mode"]=mode};
                if(alternate is not null)request[mode=="condition"?"condition_case_id":"sample_run_id"]=alternate;
                result=await engine.RequestAsync(request,_life.Token,TimeSpan.FromSeconds(30));
                // The RE start response identifies the version actually opened. Stop
                // before replaying inputs if another version was opened between trials.
                if(mode=="statistics"&&!statisticsStopped&&!ScenarioCaseStatistics.CheckVersion(ref statisticsVersion,result))statisticsStopped=true;
                while(result["status"]?.ToString() is "running" or "reconnect"){
                    if(_closed)return;
                    _status.Text=$"{sample+1}/{total} 回：操作 {result["step"]}/{result["total"]}";
                    if(result["status"]?.ToString()=="reconnect"&&!_cancelRequested&&!statisticsStopped){
                        await engine.DisposeAsync();engine=null;
                        engine=await EngineConnection.StartAsync(_life.Token);
                        result=await engine.RequestAsync(new(){["command"]="debug_run",["debug_action"]="reconnect",["run_id"]=result["run_id"]?.DeepClone()},_life.Token,TimeSpan.FromSeconds(30));
                    }else{
                        result=await engine.RequestAsync(new(){["command"]="debug_run",["debug_action"]=_cancelRequested||statisticsStopped?"cancel":"step",["run_id"]=result["run_id"]?.DeepClone()},_life.Token,TimeSpan.FromSeconds(30));
                    }
                    if(mode=="statistics"&&!statisticsStopped&&!ScenarioCaseStatistics.CheckVersion(ref statisticsVersion,result))statisticsStopped=true;
                    await Task.Yield();
                }
            }finally{if(engine is not null)await engine.DisposeAsync();}
            results.Add(result.DeepClone());
            _lastOrigin=result["first_difference"]?["origin"]?.DeepClone();_lastFingerprint=result["fingerprint"]?.ToString();
            if(!_closed){ShowText();_details.Text=ResultText(results);}
        }
        if(_closed)return;
        var counts=results.OfType<JsonObject>().GroupBy(v=>v["status"]?.ToString()??"unknown").Select(g=>$"{Status(g.Key)} {g.Count()} 件");
        string completion=statisticsStopped?"作品変更のため中止":_cancelRequested?"取消":"終了";
        _status.Text=$"{completion}：{results.Count}/{total} 回"+(statisticsStopped?"":"　"+string.Join(" / ",counts));
        if(mode=="statistics"){
            _details.Text=ScenarioCaseStatistics.Format(results,statisticsVersion)
                +(statisticsStopped?"\n変更前の試行のみ集計（結果は保存済み）":"")
                +"\n\n"+ResultText(results);
        }
        await RefreshCapacityAsync();
    }
    private static string Short(string? text)=>text is {Length:>12}?text[..12]:text??"";
    private static string ScenarioName(string? path)=>path is null?"不明":Path.GetFileName(path).StartsWith("Summary.",StringComparison.OrdinalIgnoreCase)?Path.GetFileName(Path.GetDirectoryName(path))??"不明":Path.GetFileName(path);
    private static string Status(string value)=>value switch{"passed"=>"一致","passed_prefix"=>"記録範囲で一致","different"=>"差あり","sample_completed"=>"統計試行完了","input_mismatch"=>"入力不一致","cancelled"=>"取消","timeout"=>"時間切れ","source_changed"=>"作品変更","indeterminate"=>"判定不能","error"=>"エラー",_=>value};
    private static string ResultText(JsonArray results)
    {
        return string.Join("\n\n",results.OfType<JsonObject>().Select(r=>{
            var diff=r["first_difference"];string text=$"{Status(r["status"]?.ToString()??"")}　操作 {r["step"]}\n版：{Short(r["fingerprint"]?.ToString())}";
            if(diff is JsonObject discrepancy)text+="\n最初の相違点：\n"+DifferenceText(discrepancy);
            if(r["outcome"] is JsonObject outcome){
                text+=$"\n{(outcome["finished"]?.GetValue<bool>()==true?"帰還":"途中")}・戦闘ラウンド {outcome["rounds"]}";
                if(outcome["battle_outcomes"] is JsonObject battles&&battles.Count>0)text+=$"\n勝利 {battles["victory"]??JsonValue.Create(0)} / 敗北 {battles["defeat"]??JsonValue.Create(0)} / 逃走 {battles["escape"]??JsonValue.Create(0)}";
                if(outcome["random_checks"] is JsonArray random&&random.Count>0)text+=$"\nランダム判定 {random.Sum(x=>x?["count"]?.GetValue<long>()??0)} 回";
                text+="\n報酬・結果の詳細：\n"+Pretty(outcome["rewards"]);
            }
            return text+$"\n乱数開始値：{r["seed"]?["seed"]}";
        }));
    }
    private static string DifferenceText(JsonObject diff)
    {
        var lines=new List<string>();
        if(diff["fields"] is JsonArray fields){
            foreach(var row in fields.OfType<JsonObject>()){
                string field=row["field"]?.ToString()??"";
                lines.Add(field switch{"rewards"=>"所持品・報酬","variables"=>"変数","rng"=>"乱数位置","resume_check"=>"中断・再開の比較","choices"=>"選択肢","phase"=>"画面の状態","message"=>"会話","money"=>"所持金","members"=>"冒険者の状態","speaker"=>"話者","selected"=>"選択中のキャラクター",_=>field});
                if(field is "speaker" or "selected"){
                    lines.Add($"期待 {IdentityText(row["expected"])} / 実測 {IdentityText(row["actual"])}");
                    continue;
                }
                if(field=="rewards"&&row["expected"]?["gains"] is JsonObject expected&&row["actual"]?["gains"] is JsonObject actual){
                    foreach(string key in expected.Select(v=>v.Key).Concat(actual.Select(v=>v.Key)).Distinct()){
                        long a=expected[key]?.GetValue<long>()??0,b=actual[key]?.GetValue<long>()??0;if(a==b)continue;
                        string name;try{name=JsonNode.Parse(key)?["name"]?.ToString()??key;}catch(JsonException){name=key;}
                        lines.Add($"　{name} の累計取得：期待 {a} / 実測 {b}");
                    }
                }
                lines.Add("期待値："+Pretty(row["expected"]));lines.Add("実測値："+Pretty(row["actual"]));
            }
        }else{
            lines.Add(diff["reason"]?.ToString()??"入力または実行結果が異なります。");
            if(diff["expected"] is {} expected)lines.Add("期待値："+Pretty(expected));
        }
        return string.Join("\n",lines);
    }
    private static string IdentityText(JsonNode? node)
    {
        if(node is null)return "なし";
        if(node is not JsonObject row)return Pretty(node);
        var kind=row["kind"]?.ToString();
        if(row["slot"] is JsonValue slot&&slot.TryGetValue<long>(out long number)&&number>=0&&number<long.MaxValue){
            if(kind=="party")return $"冒険者{number+1}人目";
            if(kind=="enemy")return $"敵（スロット {number}）";
        }
        if(kind=="companion"&&row["id"] is JsonValue id&&id.TryGetValue<long>(out long castId))
            return $"同行キャスト ID {castId}";
        if(kind=="card")return row["name"] is JsonValue name&&name.TryGetValue<string>(out var text)?$"カード「{text}」":"選択カード";
        return Pretty(node);
    }
    private Task OpenOriginAsync()
    {
        if(_lastOrigin?["trace"] is not JsonObject trace)return Task.CompletedTask;
        if(trace["generation"]?.GetValue<long>() is not long generation||trace["selected_seq"]?.GetValue<long>() is not long seq)return Task.CompletedTask;
        _originWindow?.Close();var window=new ScenarioTraceWindow("保存されたテスト出典",true);_originWindow=window;
        window.Closed+=(_,_)=>{if(ReferenceEquals(_originWindow,window))_originWindow=null;};
        window.Activate();window.Apply(trace);window.SelectSequence(generation,seq);window.SetStatus("テスト実行時に保存された出典");
        return Task.CompletedTask;
    }
    private static string Pretty(JsonNode? node)=>node?.ToJsonString(new JsonSerializerOptions{WriteIndented=true})??"";
    private async Task ReadAsync(){ShowText();_details.Text=Pretty(await Ask("debug_case","read",CaseKey()));}
    private async Task HistoryAsync(){
        var result=await Ask("debug_run","list",CaseKey());UpdateCapacity(result);var rows=result["runs"]?.AsArray()??new JsonArray();
        var last=rows.OfType<JsonObject>().LastOrDefault(r=>r["first_difference"]?["origin"]?["trace"] is JsonObject);
        if(last is not null){_lastOrigin=last["first_difference"]?["origin"]?.DeepClone();_lastFingerprint=last["fingerprint"]?.ToString();}
        ShowText();_details.Text=ResultText(rows);
    }
    private async Task ManageResultsAsync()
    {
        if(_root.XamlRoot is not {} root)return;
        // Include orphaned historical results; global capacity is shared across cases.
        var reply=await Ask("debug_run","list",new(){["all"]=true});UpdateCapacity(reply);
        if(_remainingResults is null)return;
        var rows=reply["runs"]?.AsArray().OfType<JsonObject>().Reverse().ToArray()??Array.Empty<JsonObject>();
        var picker=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};StylePaperComboBox(picker,standardSize:true,flat:true);
        AutomationProperties.SetAutomationId(picker,"CaseResultSelection");AutomationProperties.SetName(picker,"削除する実行結果");
        var targets=new List<(string Label,JsonObject Request)>();
        foreach(var row in rows){
            string? caseId=row["case_id"]?.ToString(),runId=row["run_id"]?.ToString();
            if(caseId is null||runId is null)continue;
            string name=_cases.OfType<JsonObject>().FirstOrDefault(x=>x["id"]?.ToString()==caseId)?["name"]?.ToString()??"削除済みケース";
            string date=row["created"]?.GetValue<long>() is long ms&&ms>0?DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("MM/dd HH:mm:ss"):"日時不明";
            targets.Add(($"{name}・{Status(row["status"]?.ToString()??"")}・{date}・{Short(runId)}",new(){["case_id"]=caseId,["run_id"]=runId}));
        }
        if(Selected?["id"]?.ToString() is string id)
            targets.Add(("選択中のケースの全結果",new(){["case_id"]=id}));
        targets.Add(("すべてのケースの全結果",new(){["all"]=true}));
        foreach(var item in targets)picker.Items.Add(item.Label);
        picker.SelectedIndex=0;
        var d=new CenteredActionDialog{XamlRoot=root,Title="実行結果の管理",Content=new StackPanel{Spacing=8,Children={Text(_capacity.Text,14),Text("削除する結果を選んでください。",14),picker}},PrimaryButtonText="確認",CloseButtonText="取消"};
        if(await d.ShowAsync()!=ContentDialogResult.Primary||picker.SelectedIndex<0)return;
        var target=targets[picker.SelectedIndex];
        var confirm=new CenteredActionDialog{XamlRoot=root,Title="実行結果を削除",Content=Text($"{target.Label}\n削除した結果は通過実績・統計の再現に使えなくなります。テストケース自体は残ります。",14),PrimaryButtonText="削除",PrimaryActionRole=ButtonRole.Danger,CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        if(await confirm.ShowAsync()!=ContentDialogResult.Primary)return;
        var answer=await Ask("debug_run",target.Request.ContainsKey("run_id")?"delete":"delete_all",target.Request);
        UpdateCapacity(answer);_lastOrigin=null;_lastFingerprint=null;ShowText();_details.Text="";
        _status.Text=$"実行結果を {answer["deleted_results"]} 件削除しました。";
    }
    private async Task CoverageAsync()
    {
        var collected=new JsonArray();JsonNode? first=null;string? fingerprint=null;
        if(_lastFingerprint is {} fp&&Selected?["fingerprint"]?.ToString()!=fp&&_root.XamlRoot is {} root){
            var d=new CenteredActionDialog{XamlRoot=root,Title="通過状況を表示する版",Content=Text("記録時の版と最後に実行した版が異なります。",14),PrimaryButtonText="最後の実行版",SecondaryButtonText="記録時の版",CloseButtonText="取消"};
            var choice=await d.ShowAsync();if(choice==ContentDialogResult.None)return;if(choice==ContentDialogResult.Primary)fingerprint=fp;
        }
        for(int offset=0;offset<8192;offset+=200){
            var q=CaseKey();q["offset"]=offset;q["limit"]=200;if(fingerprint is not null)q["fingerprint"]=fingerprint;var result=await Ask("debug_coverage","",q);first??=result;
            if(result["rows"] is JsonArray rows)foreach(var r in rows.OfType<JsonObject>())collected.Add(r.DeepClone());
            if(result["has_more"]?.GetValue<bool>()!=true)break;
        }
        _coverageRows=collected;
        string unknownTrials=(first?["unknown_trials"]?.GetValue<int>()??0)>0?$"・完走不明 {first?["unknown_trials"]} 回":"";
        _coverageSummary.Text=$"通過 {first?["visited"]}/{first?["known"]}　不明 {first?["unknown"]}　完走 {first?["complete_trials"]} 回・途中 {first?["partial_trials"]} 回{unknownTrials}\n未通過は不具合・到達不能を意味しません。";
        if(_detailScroll is not null)_detailScroll.Visibility=Visibility.Collapsed;
        _coveragePanel.Visibility=Visibility.Visible;FilterCoverage();
    }
    private void ShowText(){_coveragePanel.Visibility=Visibility.Collapsed;if(_detailScroll is not null)_detailScroll.Visibility=Visibility.Visible;}
    private void FilterCoverage()
    {
        string? state=_coverageState.SelectedIndex switch{1=>"unvisited",2=>"visited",3=>"unknown",_=>null};
        string? kind=_coverageKind.SelectedIndex switch{1=>"area",2=>"battle",3=>"package",4=>"event",5=>"content",6=>"random",_=>null};
        _coverageList.ItemsSource=_coverageRows.OfType<JsonObject>().Where(r=>(state is null||r["state"]?.ToString()==state)&&(kind is null||r["key"]?[0]?.ToString()==kind))
            .Select(r=>$"{(r["state"]?.ToString() switch{"visited"=>"通過","unvisited"=>"未通過",_=>"不明"})} ×{r["count"]}　{CoverageLabel(r["key"])}").ToArray();
    }
    private static string CoverageLabel(JsonNode? key)
    {
        if(key is not JsonArray row||row.Count==0)return key?.ToString()??"不明";
        string kind=row[0]?.ToString()??"";
        return kind switch{
            "area"=>$"エリア {row[1]}","battle"=>$"戦闘 {row[1]}","package"=>$"パッケージ {row[1]}",
            "menu"=>$"エリア {row[1]} / メニューカード {(row[2]?.GetValue<int>()??0)+1}",
            "enemy"=>$"戦闘 {row[1]} / 敵 {(row[2]?.GetValue<int>()??0)+1}",
            "round"=>$"戦闘 {row[1]} / ラウンド {row[2]}",
            "event"=>$"{CoverageLabel(row[1])} / イベント {(row[2]?.GetValue<int>()??0)+1}",
            "content"=>$"{CoverageLabel(row[1])} / 命令 {string.Join(" > ",(row[2] as JsonArray??new()).Select(v=>(v?.GetValue<int>()??0)+1))}",
            "random"=>$"{CoverageLabel(row[1])} / ランダム判定 {(row[2]?.GetValue<bool>()==true?"成立":"不成立")}",
            _=>key.ToJsonString()
        };
    }
    private async Task DuplicateAsync()
    {
        if(_root.XamlRoot is not {} root||Selected is not {} selected)return;
        var entry=new CenteredEntry{MaxLength=80,Text=$"{selected["name"]} の複製"};AutomationProperties.SetAutomationId(entry,"CaseDuplicateName");
        var d=new CenteredActionDialog{XamlRoot=root,Title="テストケースを複製",Content=new StackPanel{Spacing=8,Children={Text("ケース名",14),entry}},PrimaryButtonText="複製",CloseButtonText="取消"};
        if(await d.ShowAsync()!=ContentDialogResult.Primary)return;
        var q=CaseKey();q["name"]=entry.Text.Trim();await Ask("debug_case","duplicate",q);await RefreshAsync();
    }
    private async Task DeleteAsync()
    {
        if(_root.XamlRoot is not {} root||Selected is not {} selected)return;
        var d=new CenteredActionDialog{XamlRoot=root,Title="テストケースを削除",Content=Text($"{selected["name"]} を削除します。"+(_remainingResults.HasValue?"このケースの実行結果も削除されます。":"実行結果は残ります。"),14),PrimaryButtonText="削除",PrimaryActionRole=ButtonRole.Danger,CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        if(await d.ShowAsync()!=ContentDialogResult.Primary)return;
        var q=CaseKey();q["name"]=selected["name"]?.DeepClone();await Ask("debug_case","delete",q);await RefreshAsync();
    }
    private async Task ExpectAsync()
    {
        if(_root.XamlRoot is not {} root)return;
        var answer=await Ask("debug_case","read",CaseKey());
        if(answer["case"]?["initial"] is not JsonObject initial||answer["operations"] is not JsonArray steps)return;
        var operations=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};var fields=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var pair in new[]{(operations,"CaseExpectStep","操作"),(fields,"CaseExpectField","項目")}){AutomationProperties.SetAutomationId(pair.Item1,pair.Item2);AutomationProperties.SetName(pair.Item1,pair.Item3);StylePaperComboBox(pair.Item1,standardSize:true,flat:true);}
        operations.Items.Add("開始直後");for(int i=0;i<steps.Count;i++)operations.Items.Add($"{i+1}：{steps[i]?["command"]}");
        var value=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=130};AutomationProperties.SetAutomationId(value,"CaseExpectValue");
        JsonObject? Current()=>operations.SelectedIndex==0?initial:steps[operations.SelectedIndex-1]?["expected"] as JsonObject;
        operations.SelectionChanged+=(_,_)=>{fields.Items.Clear();if(Current() is {} cur)foreach(var k in cur.Select(kv=>kv.Key))fields.Items.Add(k);fields.SelectedIndex=0;};
        fields.SelectionChanged+=(_,_)=>{if(fields.SelectedItem is string k&&Current() is {} cur)value.Text=Pretty(cur[k]);};
        operations.SelectedIndex=0;
        var d=new CenteredActionDialog{XamlRoot=root,Title="期待値を変更",Content=new StackPanel{Spacing=8,Children={Text("操作・項目を選択し、期待するJSON値を入力してください。",14),operations,fields,value}},PrimaryButtonText="保存",CloseButtonText="取消"};
        if(await d.ShowAsync()!=ContentDialogResult.Primary||fields.SelectedItem is not string field||Current() is not {} expected)return;
        var q=CaseKey();q["step"]=operations.SelectedIndex;q["field"]=field;q["previous"]=expected[field]?.DeepClone();q["value"]=JsonNode.Parse(value.Text);await Ask("debug_case","expect",q);await ReadAsync();
    }
}
