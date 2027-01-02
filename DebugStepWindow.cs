using System.Text;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;
using static IWA.LedgerTheme;

namespace IWA;

// The protocol exchange owns progression. This window only supplies the
// next debugger action; closing it is an explicit request to disable stepping.
internal sealed class DebugStepWindow : WindowEx
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly Button _pause, _resume, _into, _over, _return, _disable, _add, _toggle, _delete;
    private readonly ComboBox _kind = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CenteredEntry _name = new() { PlaceholderText = "変数名", MaxLength = 512 };
    private readonly ListView _conditions = new() { MaxHeight = 126, SelectionMode = ListViewSelectionMode.Single };
    private readonly object _conditionLock = new();
    private readonly JsonArray _rows = new();
    private TaskCompletionSource<string>? _next;
    private JsonNode? _stop;
    private string _stopStatus = "";
    private int _pauseRequested, _disableRequested;
    private volatile bool _closed;

    internal bool ClosedForStepping => _closed;
    internal bool TakePause() => Interlocked.Exchange(ref _pauseRequested, 0) != 0;
    internal bool DisableRequested => Volatile.Read(ref _disableRequested) != 0;
    internal JsonArray Conditions() { lock (_conditionLock) return (JsonArray)_rows.DeepClone(); }

    internal DebugStepWindow()
    {
        Title = "シナリオのステップ実行";
        Width = 650; Height = 650; MinWidth = 420; MinHeight = 420;
        this.CenterOnScreen();
        var outer = new Grid { Padding = new Thickness(16), RowSpacing = 12, RequestedTheme = LedgerTheme.DisplayTheme };
        outer.RowDefinitions.Add(new() { Height=GridLength.Auto });
        outer.RowDefinitions.Add(new() { Height=new GridLength(1,GridUnitType.Star) });
        var top = new StackPanel { Spacing=8 };
        var root = new StackPanel { Spacing=8 };
        if (!LedgerTheme.UseContrastTheme) { outer.Background = LedgerTheme.PlainSurface; _status.Foreground = _details.Foreground = LedgerTheme.Ink; LedgerTheme.StyleList(_conditions); }
        foreach (var label in new[] { _status, _details })
        {
            label.FontFamily = UiFonts.For(FontRole.Body);
            label.FontSize = UiFonts.Size(FontRole.Body, 14);
        }
        Button Make(string text, string id, Action action)
        {
            var b = LedgerTheme.Button(text, LedgerTheme.ButtonRole.Standard);
            AutomationProperties.SetAutomationId(b,id);
            b.Click += (_,_) => action();
            return b;
        }
        _pause=Make("一時停止","DebugStepPause",()=>{Interlocked.Exchange(ref _pauseRequested,1);_status.Text="次の命令境界で停止します。";});
        _resume=Make("再開","DebugStepResume",()=>Choose("resume"));
        _into=Make("イン","DebugStepInto",()=>Choose("in"));
        _over=Make("オーバー","DebugStepOver",()=>Choose("over"));
        _return=Make("リターン","DebugStepReturn",()=>Choose("return"));
        _disable=Make("解除","DebugStepDisable",()=>{Interlocked.Exchange(ref _disableRequested,1);Choose("disable");Close();});
        // F7 is intercepted before XAML by DebugStepF7Shortcut.
        // The other debugger shortcuts can use ordinary routed events.
        outer.PreviewKeyDown += (_, args) =>
        {
            bool Down(Windows.System.VirtualKey key) =>
                (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key) &
                 Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
            if (Down(Windows.System.VirtualKey.Control) || Down(Windows.System.VirtualKey.Menu) ||
                Down(Windows.System.VirtualKey.LeftWindows) || Down(Windows.System.VirtualKey.RightWindows)) return;
            bool shift = Down(Windows.System.VirtualKey.Shift);
            var command = args.Key switch
            {
                Windows.System.VirtualKey.F6 when !shift => (_resume, "resume"),
                Windows.System.VirtualKey.F8 when !shift => (_over, "over"),
                Windows.System.VirtualKey.F8 when shift => (_return, "return"),
                _ => ((Button?)null, "")
            };
            if (command.Item1 is null) return;
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown && command.Item1.IsEnabled) Choose(command.Item2);
        };
        _add=Make("追加","DebugStepConditionAdd",AddCondition);
        _toggle=Make("有効・無効","DebugStepConditionToggle",()=>EditCondition(false));
        _delete=Make("削除","DebugStepConditionDelete",()=>EditCondition(true));
        var row1=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={_pause,_resume,_disable}};
        var row2=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={_into,_over,_return}};
        top.Children.Add(_status);top.Children.Add(row1);top.Children.Add(row2);
        var detailScroll=new ScrollViewer { Height=152, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Content=_details };
        root.Children.Add(detailScroll);
        root.Children.Add(LedgerTheme.Text("停止条件",16,LedgerTheme.Ink,role:FontRole.Heading));
        foreach(var kind in new[]{"現在の位置","フラグ","ステップ","コモン変数","選択中メンバ","キーコード発火","カード入手"})_kind.Items.Add(kind);
        _kind.SelectedIndex=0;LedgerTheme.StylePaperComboBox(_kind,standardSize:true,flat:true);
        AutomationProperties.SetName(_kind,"停止条件の種類");AutomationProperties.SetAutomationId(_kind,"DebugStepConditionKind");
        LedgerTheme.StyleEntry(_name,16);AutomationProperties.SetName(_name,"変数名");AutomationProperties.SetAutomationId(_name,"DebugStepConditionName");
        _kind.SelectionChanged+=(_,_)=>UpdateControls();
        root.Children.Add(_kind);root.Children.Add(_name);root.Children.Add(_add);
        AutomationProperties.SetAutomationId(_conditions,"DebugStepConditions");
        _conditions.SelectionChanged+=(_,_)=>UpdateControls();
        root.Children.Add(_conditions);
        root.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={_toggle,_delete}});
        outer.Children.Add(top);
        var scroll=new ScrollViewer { Content=root, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        Grid.SetRow(scroll,1);outer.Children.Add(scroll);Content=outer;
        WindowAppearance.Apply(this, outer);
        AutomationProperties.SetAutomationId(_status,"DebugStepStatus");
        AutomationProperties.SetAutomationId(_details,"DebugStepDetails");
        var f7 = DebugStepF7Shortcut.Register(WinRT.Interop.WindowNative.GetWindowHandle(this),
            () => _dispatcher.TryEnqueue(() =>
            {
                if (!_closed && _into.IsEnabled) Choose("in");
            }));
        if (f7.IsRegistered) AutomationProperties.SetAcceleratorKey(_into, "F7");
        else AutomationProperties.SetHelpText(_into, "F7を登録できませんでした。ボタンから操作してください。");
        Closed += (_,_)=>{_closed=true;f7.Dispose();Interlocked.Exchange(ref _disableRequested,1);_next?.TrySetResult("disable");};
        SetRunning();
    }
    private void UpdateControls()
    {
        bool stopped=_stop is not null;
        _pause.IsEnabled=!stopped&&!DisableRequested;
        _resume.IsEnabled=stopped;
        _into.IsEnabled=_over.IsEnabled=stopped&&_stop?["at_operation_end"]?.GetValue<bool>()!=true;
        _return.IsEnabled=stopped&&_stop?["can_step_return"]?.GetValue<bool>()==true;
        _name.IsEnabled=stopped&&_kind.SelectedIndex is >=1 and <=3;
        _add.IsEnabled=stopped&&(_kind.SelectedIndex!=0||(_stop?["source_verified"]?.GetValue<bool>()==true&&_stop?["at_operation_end"]?.GetValue<bool>()!=true));
        _toggle.IsEnabled=_delete.IsEnabled=stopped&&_conditions.SelectedIndex>=0;
        _kind.IsEnabled=stopped;
    }
    private void SetRunning()
    {
        _stop=null;_status.Text="実行中・ゲームの入力待ち";UpdateControls();
    }
    private void Choose(string mode)
    {
        if(_next?.TrySetResult(mode)==true)SetRunning();
    }
    private void AddCondition()
    {
        if(_stop is null)return;
        var i=_kind.SelectedIndex;
        var v=new JsonObject{["id"]=Guid.NewGuid().ToString("N"),["enabled"]=true};
        if(i==0)
        {
            if(_stop["source_verified"]?.GetValue<bool>()!=true||_stop["at_operation_end"]?.GetValue<bool>()==true)return;
            v["kind"]="position";v["location"]=_stop["position"]?.DeepClone();v["fingerprint"]=_stop["source_fingerprint"]?.DeepClone();
        }
        else if(i is >=1 and <=3)
        {
            var name=_name.Text.Trim();
            if (name.Length==0 || Encoding.UTF8.GetByteCount(name)>512)
            {
                _status.Text=name.Length==0?"停止中：変数名を入力してください。":"停止中：変数名が長すぎます（UTF-8で512バイトまで）。";
                return;
            }
            v["kind"]="variable";v["variable_kind"]=i==1?"flag":i==2?"step":"variant";v["scope"]="scenario";v["name"]=name;
        }
        else v["kind"]=i==4?"selection":i==5?"keycode":"card_gain";
        lock(_conditionLock){if(_rows.Count>=64)return;_rows.Add(v);}
        _status.Text=_stopStatus;
        Rebuild();
    }
    private void EditCondition(bool delete)
    {
        int index=_conditions.SelectedIndex;if(index<0)return;
        lock(_conditionLock)
        {
            if(index>=_rows.Count)return;
            if(delete)_rows.RemoveAt(index);
            else if(_rows[index] is JsonObject row)row["enabled"]=row["enabled"]?.GetValue<bool>()!=true;
        }
        _status.Text=_stopStatus;
        Rebuild();
    }
    private void Rebuild()
    {
        _conditions.Items.Clear();
        foreach(var row in Conditions())
        {
            var kind=row?["kind"]?.GetValue<string>() switch{"position"=>"位置","variable"=>"変数","selection"=>"メンバ選択","keycode"=>"キーコード","card_gain"=>"カード入手",_=>""};
            var target=row?["kind"]?.GetValue<string>()=="position"?Location(row["location"]):row?["name"]?.GetValue<string>()??"";
            var label=kind+" "+target+(row?["enabled"]?.GetValue<bool>()==true?"":"（無効）");
            var item = new ListViewItem { HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontFamily = UiFonts.For(FontRole.Body), FontSize = UiFonts.Size(FontRole.Body, 14) } };
            AutomationProperties.SetName(item, label);
            _conditions.Items.Add(item);
        }
        UpdateControls();
    }
    private static string Location(JsonNode? location)
    {
        if(location is null)return "位置不明";
        string source="イベント";
        if(location["source"] is JsonObject original && original.FirstOrDefault() is var pair)
        {
            var id=pair.Value is JsonArray a?a.FirstOrDefault()?.ToString():pair.Value?.ToString();
            source=pair.Key switch
            {
                "Entry" or "Area"=>"エリアのイベント",
                "Menu" or "FieldMenu"=>$"メニューカード {id}",
                "Package" or "ClassicPackage"=>$"パッケージ {id}",
                "Battle"=>$"戦闘 {id}",
                "Enemy"=>$"敵カード {id}",
                _=>pair.Key??"イベント"
            };
        }
        var path=location["path"] as JsonArray??location["return_path"] as JsonArray;
        string indices=path is null?"":string.Join(".",path.Select(x=>x?.GetValue<int>()+1));
        string area=location["area_id"] is null?"":$"エリア {location["area_id"]} / ";
        return $"{area}{source}"+(indices.Length>0?$" / コンテント {indices}":"");
    }
    private static string Reason(JsonNode? reason)
    {
        if(reason?["event"] is JsonNode observed)
        {
            var cause=reason["cause"]?["command"]?.GetValue<string>()??"";
            return observed["kind"]?.GetValue<string>() switch
            {
                "variable"=>$"変数 {observed["name"]}：{observed["before"]} → {observed["after"]} ({cause})",
                "selection"=>$"選択中メンバ：{observed["before"]} → {observed["after"]}",
                "keycode"=>$"採用されたキーコード：{observed["conditions"]}",
                "card_gain"=>$"カード入手：{observed["gains"]}",
                _=>"停止条件に一致"
            };
        }
        return reason?["kind"]?.GetValue<string>() switch{"position"=>"登録した位置","pause"=>"手動停止","step"=>"ステップ実行",_=>"停止条件に一致"};
    }
    internal void RequestPause(){Interlocked.Exchange(ref _pauseRequested,1);}
    internal void CloseOnDispatcher()
    {
        _dispatcher.TryEnqueue(()=>{if(!_closed)Close();});
    }
    internal async Task<string> WaitForActionAsync(JsonNode stop,JsonNode? history,CancellationToken cancellation,string? conditionError=null)
    {
        if(_closed||DisableRequested)return "disable";
        var completion=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!_dispatcher.TryEnqueue(()=>
        {
            if(_closed||DisableRequested){completion.TrySetResult("disable");return;}
            _next=completion;_stop=stop.DeepClone();
            var command=stop["command"]?.GetValue<string>();
            var caption=command switch{"OperationEnd"=>"イベント処理終了","Start"=>"スタート","Message"=>"メッセージ","ChangeFlag" or "SetFlag"=>"フラグ変更","ChangeStep" or "SetStep"=>"ステップ変更","PackageCall" or "ClassicPackageCall"=>"パッケージ呼び出し","LocalCall"=>"スタート呼び出し",_=>command};
            _stopStatus="停止中："+caption+(caption==command?"":$" ({command})");
            _status.Text=_stopStatus;
            if(conditionError is not null) _status.Text+="\n停止条件を登録できませんでした。編集・削除して再試行してください。";
            var lines=new List<string>();
            if(stop["source_verified"]?.GetValue<bool>()==false)lines.Add("作品が変更されたため、この試行は保存できません。");
            lines.Add((stop["at_operation_end"]?.GetValue<bool>()==true?"最後の実行位置：":"現在の位置：")+Location(stop["position"]));
            if(stop["reasons"] is JsonArray reasons)foreach(var reason in reasons)lines.Add("停止理由："+Reason(reason));
            if(stop["frames"] is JsonArray frames)
            {
                lines.Add("呼び出し履歴");
                for(int i=0;i<frames.Count;i++)lines.Add($"  {i+1}. {Location(frames[i]?["location"])}");
            }
            if(history?["pending_entries"] is JsonArray rows)foreach(var row in rows.TakeLast(8))lines.Add("実行中（未確定）："+row?["kind"]+" "+row?["command"]);
            _details.Text=string.Join("\n",lines);UpdateControls();Activate();
        }))return "disable";
        return await completion.Task.WaitAsync(cancellation);
    }
}
