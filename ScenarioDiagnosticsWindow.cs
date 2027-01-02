using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;
using static IWA.LedgerTheme;

namespace IWA;

// The captured view belongs to a single verification trial. The report is
// constructed by RE from an explicit allow-list, never from raw display rows.
internal sealed record DiagnosticCapture(JsonObject Data, JsonObject Report)
{
    internal static DiagnosticCapture? Last { get; set; }
    internal static async Task<DiagnosticCapture?> ReadAsync(EngineConnection engine,CancellationToken token,JsonArray? localWarnings=null)
    {
        JsonObject? result=null;
        var rows=new JsonArray();var reward=new JsonArray();var saved=new JsonArray();
        long after=0,latest=-1;int offset=0;
        for(int i=0;i<32;i++)
        {
            var page=await engine.RequestAsync(new(){["command"]="debug_diagnostics",["debug_action"]="read",["after"]=after,["limit"]=100,["reward_offset"]=offset,["include_origins"]=true},token);
            if(page["available"]?.GetValue<bool>()!=true)return null;
            long pageLatest=page["latest"]?.GetValue<long>()??0;
            if(result is null){result=(JsonObject)page.DeepClone();latest=pageLatest;}
            else if(pageLatest!=latest)throw new InvalidOperationException("診断中に試行が進みました。もう一度取得してください。");
            static void Append(JsonArray dst,JsonNode? src){if(src is JsonArray a)foreach(var item in a)dst.Add(item?.DeepClone());}
            Append(rows,page["rows"]);Append(reward,page["rewards"]);Append(saved,page["saved_rewards"]);
            after=page["cursor"]?.GetValue<long>()??after;offset+=100;
            if(page["has_more"]?.GetValue<bool>()!=true&&offset>=(page["reward_count"]?.GetValue<int>()??0)&&offset>=(page["saved_reward_count"]?.GetValue<int>()??0))break;
        }
        if(result is null)return null;
        result["rows"]=rows;result["rewards"]=reward;result["saved_rewards"]=saved;
        var sections=new JsonArray("battle","reward","comparison","warning","operations");
        var report=await engine.RequestAsync(new(){["command"]="debug_diagnostics",["debug_action"]="report",["sections"]=sections},token);
        if(localWarnings is not null){result["client_warnings"]=localWarnings.DeepClone();report["client_warning_count"]=localWarnings.Count;}
        return new(result,(JsonObject)report);
    }
}

internal sealed class ScenarioDiagnosticsWindow : WindowEx
{
    private readonly Grid _root=new(){Padding=new Thickness(16),RowSpacing=8};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox _category=new(),_battle=new(),_round=new(),_actor=new();
    private readonly ListView _list=new(){SelectionMode=ListViewSelectionMode.Single};
    private readonly TextBlock _detail=new(){TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};
    private readonly Button _refresh,_report,_intervene,_origin,_gotoRound;
    private readonly Func<Task<DiagnosticCapture?>>? _load;
    private readonly Func<Task<JsonNode?>>? _loadOrders;
    private readonly Func<JsonObject,Task<bool>>? _setOrder;
    private ScenarioTraceWindow? _sourceWindow;
    private readonly Func<long,int,Task<bool>>? _restoreRound;
    private DiagnosticCapture? _capture;
    private readonly List<JsonNode> _shown=new();
    private bool _rendering,_closed,_working;
    private static readonly (string Code,string Label)[] Kinds=
    [
        ("event","イベント"),("battle_start","戦闘開始"),("battle_end","戦闘終了"),("round","ラウンド"),("hand","手札"),
        ("queued_action","行動順"),("action","行動"),("check_roll","判定ダイス"),("effect_check","回避・抵抗"),
        ("card_activation","カード使用"),("target_start","効果対象"),("target_effect","効果結果"),
        ("action_cancel","行動取消"),("motion","効果計算"),("action_result","行動結果"),("death_event","死亡イベント"),
        ("battle_result","勝敗判定"),("reward","報酬・所持品変更"),("inn_saved","宿への保存"),
        ("warning","素材・互換処理"),("escape","逃走判定"),("override_cleared","行動指定を解除"),("outcome","終了状態"),("override_applied","指定行動を適用"),("intervention","介入")
    ];
    internal ScenarioDiagnosticsWindow(DiagnosticCapture? capture,Func<Task<DiagnosticCapture?>>? load=null,
        Func<Task<JsonNode?>>? loadOrders=null,Func<JsonObject,Task<bool>>? setOrder=null,Func<long,int,Task<bool>>? restoreRound=null)
    {
        _capture=capture;_load=load;_loadOrders=loadOrders;_setOrder=setOrder;_restoreRound=restoreRound;
        Title="シナリオの診断";Width=850;Height=720;MinWidth=460;MinHeight=450;this.CenterOnScreen();
        _root.RequestedTheme=LedgerTheme.DisplayTheme;
        if(!LedgerTheme.UseContrastTheme){_root.Background=PlainSurface;_status.Foreground=_detail.Foreground=Ink;StyleList(_list);}
        foreach(var label in new[]{_status,_detail}){label.FontFamily=UiFonts.For(FontRole.Body);label.FontSize=UiFonts.Size(FontRole.Body,14);}
        Button Make(string title,string id,Func<Task> run){
            var b=LedgerTheme.Button(title,ButtonRole.Standard);AutomationProperties.SetAutomationId(b,id);
            b.Click+=async(_,_)=>{if(!_working)await run();};return b;
        }
        _refresh=Make("更新","DiagnosticRefresh",RefreshAsync);
        _report=Make("報告書","DiagnosticReport",ReportAsync);
        _intervene=Make("行動指定","DiagnosticIntervene",InterveneAsync);
        _origin=Make("履歴へ","DiagnosticOrigin",()=>{OpenSource();return Task.CompletedTask;});
        _gotoRound=Make("ラウンドへ","DiagnosticRoundRestore",async()=>{if(_restoreRound is not null&&long.TryParse(_battle.SelectedItem?.ToString(),out long b)&&int.TryParse(_round.SelectedItem?.ToString(),out int r)){if(await _restoreRound(b,r))await RefreshAsync();}});
        _origin.IsEnabled=_gotoRound.IsEnabled=false;
        _refresh.IsEnabled=load is not null;_intervene.IsEnabled=loadOrders is not null;
        var actions = new CommunityToolkit.WinUI.Controls.WrapPanel
        {
            HorizontalSpacing = 8, VerticalSpacing = 6,
            Children = { _refresh, _intervene, _gotoRound, _origin, _report }
        };
        _intervene.Visibility = loadOrders is null ? Visibility.Collapsed : Visibility.Visible;
        _gotoRound.Visibility = _restoreRound is null ? Visibility.Collapsed : Visibility.Visible;
        var top=new StackPanel{Spacing=8,Children={_status,actions}};
        var filter=new Grid{ColumnSpacing=8};
        for(int i=0;i<3;i++)filter.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        void Style(ComboBox box,string name,string id){box.HorizontalAlignment=HorizontalAlignment.Stretch;StylePaperComboBox(box,standardSize:true,flat:true);AutomationProperties.SetName(box,name);AutomationProperties.SetAutomationId(box,id);box.SelectionChanged+=(_,_)=>{if(!_rendering)RenderRows();};}
        Style(_category,"診断の種類","DiagnosticCategory");Style(_battle,"戦闘","DiagnosticBattle");Style(_round,"ラウンド","DiagnosticRound");Style(_actor,"行動者","DiagnosticActor");
        foreach(var name in new[]{"戦闘と変更の履歴","報酬の純増減","宿に残った変更","復元の比較","素材・互換処理"})_category.Items.Add(name);
        _category.SelectedIndex=0;top.Children.Add(_category);
        Grid.SetColumn(_round,1);Grid.SetColumn(_actor,2);filter.Children.Add(_battle);filter.Children.Add(_round);filter.Children.Add(_actor);top.Children.Add(filter);
        _root.RowDefinitions.Add(new(){Height=GridLength.Auto});_root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});_root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        _root.Children.Add(top);AutomationProperties.SetAutomationId(_status,"DiagnosticStatus");
        AutomationProperties.SetAutomationId(_list,"DiagnosticRows");Grid.SetRow(_list,1);_root.Children.Add(_list);
        _list.SelectionChanged+=(_,_)=>{int i=_list.SelectedIndex;var row=i>=0&&i<_shown.Count?_shown[i]:null;_detail.Text=row?.ToJsonString(new JsonSerializerOptions{WriteIndented=true})??"";_origin.IsEnabled=row?["source_trace"] is JsonObject;};
        var detailScroll=new ScrollViewer{Content=_detail,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetRow(detailScroll,2);_root.Children.Add(detailScroll);AutomationProperties.SetAutomationId(_detail,"DiagnosticDetails");
        Content=_root;WindowAppearance.Apply(this, _root);Closed+=(_,_)=>{_closed=true;_sourceWindow?.Close();_sourceWindow=null;};Apply();
    }
    private void OpenSource()
    {
        if(_list.SelectedIndex<0||_list.SelectedIndex>=_shown.Count||_shown[_list.SelectedIndex]["source_trace"] is not JsonObject trace)return;
        if(trace["generation"]?.GetValue<long>() is not long generation||trace["selected_seq"]?.GetValue<long>() is not long seq)return;
        _sourceWindow?.Close();
        var window=new ScenarioTraceWindow("保存された実行履歴",true);
        _sourceWindow=window;window.Closed+=(_,_)=>{if(ReferenceEquals(_sourceWindow,window))_sourceWindow=null;};
        window.Activate();window.Apply(trace);window.SelectSequence(generation,seq);
        window.SetStatus(trace["truncated"]?.GetValue<bool>()==true?"保存された出典（一部の呼び出し元を省略）":"保存された出典（復元前の履歴も参照可能）");
    }
    private static string Actor(JsonNode? actor)=>(actor?["kind"]?.GetValue<string>()??actor?["side"]?.GetValue<string>()) switch
    {"party"=>$"冒険者 {actor?["slot"]??actor?["id"]}", "enemy"=>$"敵 {actor?["slot"]??actor?["id"]}", "companion"=>$"同行者 {actor?["id"]}",_=>"不明"};
    private string RowActor(JsonNode row)
    {
        if(row["actor"] is JsonObject canonical&&Actor(canonical)!="不明")return Actor(canonical);
        if(row["data"]?["actor"] is JsonObject direct&&Actor(direct)!="不明")return Actor(direct);
        if(row["action"]?.GetValue<long>() is not long action||action==0||_capture?.Data["rows"] is not JsonArray rows)return "不明";
        var start=rows.FirstOrDefault(r=>r?["kind"]?.ToString()=="action"&&JsonNode.DeepEquals(r["battle_instance"],row["battle_instance"])
            &&JsonNode.DeepEquals(r["round"],row["round"])&&JsonNode.DeepEquals(r["action"],row["action"]));
        return Actor(start?["data"]?["actor"]);
    }
    private static string RewardLabel(JsonNode value)
    {
        var key=value["key"];
        string name=key?["name"]?.ToString()??"";
        string kind=key?["kind"]?.ToString()??"";
        var owner=key?["owner"];string place=owner is JsonObject obj
            ? obj["member_id"] is {} id?$"冒険者 #{id}":$"冒険者 {obj["slot"]??obj["waiting_slot"]}"
            : owner?.ToString() switch{"party"=>"パーティ所持金","shared"=>"共有資金","backpack"=>"荷物袋","storage"=>"カード置場",_=>""};
        string label=kind switch{"money"=>place,"card"=>name,"card_uses"=>name+"（使用回数）","title"=>"称号 "+name,"gossip"=>"ゴシップ "+name,"stamp"=>"終了印 "+name,"member"=>"冒険者","waiting_member"=>"待機冒険者",_=>kind};
        string prefix=kind!="money"&&place.Length>0?place+" / ":"";
        return $"{prefix}{label}　{value["before"]?.ToString()??"なし"} → {value["after"]?.ToString()??"なし"}";
    }
    private static string Kind(JsonNode row)=>Kinds.FirstOrDefault(x=>x.Code==row["kind"]?.ToString()).Label??row["kind"]?.ToString()??"";
    private void Apply()
    {
        _rendering=true;
        try{
            _battle.Items.Clear();_battle.Items.Add("全戦闘");
            _round.Items.Clear();_round.Items.Add("全ラウンド");_actor.Items.Clear();_actor.Items.Add("全行動者");
            if(_capture?.Data["rows"] is JsonArray rows){
                foreach(var id in rows.Select(r=>r?["battle_instance"]?.GetValue<long>()??0).Where(i=>i>0).Distinct())_battle.Items.Add(id.ToString());
                foreach(var n in rows.Select(r=>r?["round"]?.GetValue<int>()??0).Where(i=>i>0).Distinct())_round.Items.Add(n.ToString());
                foreach(var a in rows.OfType<JsonObject>().Select(RowActor).Where(a=>a!="不明").Distinct())_actor.Items.Add(a);
            }
            _battle.SelectedIndex=_round.SelectedIndex=_actor.SelectedIndex=0;
            _status.Text=_capture is null?"診断データを取得できませんでした。":$"記録 {_capture.Data["latest"]} 件・省略 {_capture.Data["dropped"]} 件"+
                (_capture.Data["partial"]?.GetValue<bool>()==true?"（一部のみ）":"")+
                (_capture.Data["reward_incomplete"]?.GetValue<bool>()==true?" / 所持品の一部は集計不可":"")+
                (_capture.Data["saved_reward_count"] is not null?" / 宿への保存確認済み":" / 宿への保存未確認");
            _report.IsEnabled=_capture is not null;
        }finally{_rendering=false;}
        RenderRows();
    }
    private void RenderRows()
    {
        _list.Items.Clear();_shown.Clear();_detail.Text="";
        if(_capture is null)return;
        var data=_capture.Data;int c=Math.Max(0,_category.SelectedIndex);
        IEnumerable<JsonNode?> rows=c switch{
            0=>data["rows"]?.AsArray()??new JsonArray(),1=>data["rewards"]?.AsArray()??new JsonArray(),
            2=>data["saved_rewards"]?.AsArray()??new JsonArray(),3=>data["comparison"]?["fields"]?.AsArray()??new JsonArray(),
            _=>(data["warnings"]?.AsArray()??new JsonArray()).Concat(data["client_warnings"]?.AsArray()??new JsonArray())};
        _battle.IsEnabled=_round.IsEnabled=_actor.IsEnabled=c==0;
        _gotoRound.IsEnabled=_restoreRound is not null&&c==0&&_battle.SelectedIndex>0&&_round.SelectedIndex>0;
        foreach(var row in rows.Where(r=>r is not null)){
            var value=row!;
            if(c==0&&(_battle.SelectedIndex>0&&_battle.SelectedItem?.ToString()!=value["battle_instance"]?.ToString()||
                _round.SelectedIndex>0&&_round.SelectedItem?.ToString()!=value["round"]?.ToString()||
                _actor.SelectedIndex>0&&_actor.SelectedItem?.ToString()!=RowActor(value)))continue;
            string line=c switch{
                0=>$"{value["seq"]}  {Kind(value)}"+(value["battle_instance"]?.GetValue<long>()>0?$"  戦闘 {value["battle_instance"]} R{value["round"]}":"")+(RowActor(value)!="不明"?$"  {RowActor(value)}":"")+(value["kind"]?.ToString()=="reward"&&value["data"]?["change"] is {} change?$"  {RewardLabel(change)}":""),
                1 or 2=>RewardLabel(value),
                3=>$"{value["field"]}：{value["status"]?.ToString() switch{"equal"=>"一致","different"=>"差あり",_=>"比較不可"}}",
                _=>$"{value["reason"]?.ToString() switch{"missing"=>"素材なし","read_failed"=>"読み込み失敗","shared_fallback"=>"共通素材で代替","legacy_rule"=>"互換処理",_=>value["reason"]?.ToString()}}  {value["path"]}  ×{value["count"]}"};
            _shown.Add(value);var item=new ListViewItem{Content=new TextBlock{Text=line,TextWrapping=TextWrapping.Wrap,FontFamily=UiFonts.For(FontRole.Body),FontSize=UiFonts.Size(FontRole.Body,14)}};
            AutomationProperties.SetName(item,line);_list.Items.Add(item);
        }
        if(_shown.Count>0)_list.SelectedIndex=0;else _detail.Text="該当する記録がありません。";
    }
    internal async Task RefreshAsync()
    {
        if(_load is null||_working||_closed)return;_working=true;
        try{_status.Text="診断を取得中…";var capture=await _load();if(capture is not null){_capture=capture;DiagnosticCapture.Last=capture;}if(!_closed)Apply();}
        catch(Exception){if(!_closed)_status.Text="診断を取得できませんでした。";}finally{_working=false;}
    }
    private async Task ReportAsync()
    {
        if(_capture is null||_root.XamlRoot is null)return;_working=true;
        try{
            var selected=new[]{("battle","戦闘"),("reward","報酬"),("comparison","復元比較"),("warning_count","警告"),("operations","再現操作")};
            var stack=new StackPanel{Spacing=8};
            if(_capture.Report["intervention"]?["performed"]?.GetValue<bool>()==true)stack.Children.Add(Text("手動介入あり（報告書に必ず記載）",14));
            var boxes=selected.Select(v=>new CheckBox{Content=v.Item2,IsChecked=true}).ToArray();
            var preview=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=260,FontFamily=UiFonts.For(FontRole.Body),FontSize=UiFonts.Size(FontRole.Body,14)};
            AutomationProperties.SetAutomationId(preview,"DiagnosticReportPreview");
            void Update(){var copy=(JsonObject)_capture.Report.DeepClone();for(int i=0;i<boxes.Length;i++)if(boxes[i].IsChecked!=true){copy.Remove(selected[i].Item1);if(i==3){copy.Remove("client_warning_count");copy.Remove("warning_counts_by_reason");}}preview.Text=copy.ToJsonString(new JsonSerializerOptions{WriteIndented=true});}
            foreach(var b in boxes){b.Checked+=(_,_)=>Update();b.Unchecked+=(_,_)=>Update();stack.Children.Add(b);}
            stack.Children.Add(preview);Update();
            var dialog=new CenteredActionDialog{XamlRoot=_root.XamlRoot,Title="報告書のプレビュー",Content=new ScrollViewer{Content=stack,MaxHeight=420},PrimaryButtonText="保存先を選ぶ",CloseButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            string text=preview.Text;
            var picker=new Windows.Storage.Pickers.FileSavePicker{SuggestedFileName="scenario-diagnostics"};
            picker.FileTypeChoices.Add("JSON",new List<string>{".json"});
            WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            if(await picker.PickSaveFileAsync() is {} file)await Windows.Storage.FileIO.WriteTextAsync(file,text);
        }catch(Exception){if(!_closed)_status.Text="報告書を保存できませんでした。";}finally{_working=false;}
    }
    private async Task InterveneAsync()
    {
        if(_loadOrders is null||_setOrder is null||_root.XamlRoot is null)return;_working=true;
        try{
            var value=await _loadOrders();
            if(value?["options"] is not JsonArray options||options.Count==0){_status.Text="現在指定できる敵・同行者の手札はありません。";return;}
            var card=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};var target=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
            StylePaperComboBox(card,standardSize:true,flat:true);StylePaperComboBox(target,standardSize:true,flat:true);
            AutomationProperties.SetAutomationId(card,"DiagnosticOrderCard");AutomationProperties.SetAutomationId(target,"DiagnosticOrderTarget");
            foreach(var o in options)card.Items.Add($"{Actor(o?["actor"])} / {o?["card"]?["name"]}（{o?["hand_index"]}）");
            void Target(){target.Items.Clear();if(card.SelectedIndex>=0&&options[card.SelectedIndex]?["targets"] is JsonArray ts){foreach(var t in ts)target.Items.Add(t is null?"対象指定なし":Actor(t));target.SelectedIndex=0;}}
            card.SelectionChanged+=(_,_)=>Target();card.SelectedIndex=0;
            var dialog=new CenteredActionDialog{XamlRoot=_root.XamlRoot,Title="次の行動を指定",Content=new StackPanel{Spacing=8,Children={Text("戦闘・ラウンドが変わると指定は解除されます。",14),card,target}},PrimaryButtonText="指定",CloseButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary||target.SelectedIndex<0)return;
            var option=options[card.SelectedIndex]!;
            var request=new JsonObject{["command"]="debug_battle",["debug_action"]="set",["order_generation"]=value["order_generation"]?.DeepClone(),["debug_generation"]=value["order_generation"]?.DeepClone(),["battle_instance"]=value["battle_instance"]?.DeepClone(),["battle_id"]=value["battle_id"]?.DeepClone(),["round"]=value["round"]?.DeepClone(),["actor"]=option["actor"]?.DeepClone(),["hand_index"]=option["hand_index"]?.DeepClone(),["card"]=option["card"]?.DeepClone(),["target"]=option["targets"]?[target.SelectedIndex]?.DeepClone()};
            _status.Text=await _setOrder(request)?"次の行動を指定しました。":"指定できませんでした。";
        }catch(Exception){if(!_closed)_status.Text="行動を指定できませんでした。";}finally{_working=false;}
    }
}
