using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;

namespace IWA;

// An independent, non-modal debugger window. It never owns the game input
// routing or sends any scenario progression request.
internal sealed class ScenarioTraceWindow : WindowEx
{
    private readonly Grid _root = new() { Padding = new Thickness(16), RowSpacing = 10 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _kind = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _search = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly ObservableCollection<string> _lines = new();
    private readonly List<JsonObject> _rows = new();
    private readonly List<JsonObject> _visible = new();
    private readonly Button _caller = new() { Content = "呼び出し元へ", IsEnabled = false };
    private readonly Button _latest = new() { Content = "最後の変更へ" };
    private long _generation, _cursor;
    private string? _gap;
    private bool _updating;

    internal ScenarioTraceWindow(string scenario)
    {
        Title = $"イベント実行履歴 — {scenario}";
        Width = 780; Height = 650; MinWidth = 420; MinHeight = 360;
        this.CenterOnScreen();
        _root.RequestedTheme = LedgerTheme.DisplayTheme;
        if (LedgerTheme.UseContrastTheme)
        {
            var colors = new Windows.UI.ViewManagement.UISettings();
            _root.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(colors.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background));
        }
        else
        {
            _root.Background = LedgerTheme.PlainSurface;
            _status.Foreground = _details.Foreground = LedgerTheme.Ink;
            LedgerTheme.StyleList(_list);
        }
        LedgerTheme.StylePaperComboBox(_kind, standardSize:true, flat:true);
        LedgerTheme.StyleEntry(_search,15);
        LedgerTheme.StyleButton(_caller,LedgerTheme.ButtonRole.Standard);
        LedgerTheme.StyleButton(_latest,LedgerTheme.ButtonRole.Standard);
        _caller.FontFamily = _latest.FontFamily = UiFonts.For(FontRole.Button);
        _status.FontFamily = _details.FontFamily = UiFonts.For(FontRole.Body);
        _status.FontSize = UiFonts.Size(FontRole.Body, 14);
        _details.FontSize = UiFonts.Size(FontRole.Body, 14);
        _kind.FontFamily = _search.FontFamily = _list.FontFamily = UiFonts.For(FontRole.Body);
        _list.FontSize = UiFonts.Size(FontRole.Body, 16);
        _list.ItemContainerStyle = new Style(typeof(ListViewItem))
        {
            Setters =
            {
                new Setter(FrameworkElement.MinHeightProperty, 38d),
                new Setter(Control.FontFamilyProperty, _list.FontFamily),
                new Setter(Control.FontSizeProperty, _list.FontSize),
                new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(Control.PaddingProperty, new Thickness(10, 5, 10, 5)),
            }
        };
        if (!LedgerTheme.UseContrastTheme) _list.Background = LedgerTheme.CaptionPaper;
        foreach (string item in new[] { "すべて", "フラグ・ステップの変更", "選択中メンバの変更", "会話", "失敗・省略" })
            _kind.Items.Add(item);
        _kind.SelectedIndex = 0;
        _list.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="{Binding}" TextWrapping="Wrap" />
            </DataTemplate>
            """);
        double fieldHeight = Math.Max(44, UiFonts.Size(FontRole.Input,15)+20);
        _kind.Height = _search.Height = fieldHeight;
        _kind.VerticalAlignment = _search.VerticalAlignment = VerticalAlignment.Center;
        if (!LedgerTheme.UseContrastTheme) { _search.BorderThickness = new Thickness(1); _search.BorderBrush = LedgerTheme.Edge; _search.CornerRadius = new CornerRadius(2); }
        var fields = new Grid { ColumnSpacing = 12, RowSpacing=4 };
        fields.RowDefinitions.Add(new() { Height=GridLength.Auto });
        fields.RowDefinitions.Add(new() { Height=GridLength.Auto });
        fields.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        fields.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var filterLabel = new TextBlock { Text="表示", FontFamily=UiFonts.For(FontRole.FieldLabel), FontSize=UiFonts.Size(FontRole.FieldLabel,14) };
        var searchLabel = new TextBlock { Text="変数名・命令を検索", FontFamily=UiFonts.For(FontRole.FieldLabel), FontSize=UiFonts.Size(FontRole.FieldLabel,14) };
        if (!LedgerTheme.UseContrastTheme) filterLabel.Foreground = searchLabel.Foreground = LedgerTheme.Ink;
        fields.Children.Add(filterLabel); Grid.SetColumn(searchLabel,1); fields.Children.Add(searchLabel);
        Grid.SetRow(_kind,1); fields.Children.Add(_kind); Grid.SetRow(_search,1); Grid.SetColumn(_search, 1); fields.Children.Add(_search);
        AutomationProperties.SetName(_kind,"表示する履歴の種類");
        AutomationProperties.SetName(_search,"変数名・命令を検索");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _latest, _caller } };
        var detailScroll = new ScrollViewer { Content = _details, MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var detailsExpander = new Expander
        {
            Header="実行位置・詳細", Content=detailScroll, IsExpanded=true,
            HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch
        };
        if (!LedgerTheme.UseContrastTheme) { detailsExpander.Background=LedgerTheme.CaptionPaper; detailsExpander.Foreground=LedgerTheme.Ink; }
        bool narrow = false;
        _root.SizeChanged += (_,e) =>
        {
            bool compact = e.NewSize.Height < 540 || e.NewSize.Width < 560;
            if (compact != narrow) { narrow=compact; detailsExpander.IsExpanded=!compact; }
        };
        _root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        void Add(FrameworkElement element, int row) { Grid.SetRow(element, row); _root.Children.Add(element); }
        Add(_status,0); Add(fields,1); Add(actions,2); Add(_list,3); Add(detailsExpander,4);
        AutomationProperties.SetAutomationId(_status,"TraceStatus");
        AutomationProperties.SetAutomationId(_kind,"TraceKind");
        AutomationProperties.SetAutomationId(_search,"TraceSearch");
        AutomationProperties.SetAutomationId(_latest,"TraceLatest");
        AutomationProperties.SetAutomationId(_caller,"TraceCaller");
        AutomationProperties.SetAutomationId(detailsExpander,"TraceDetail");
        AutomationProperties.SetAutomationId(_list,"TraceHistory");
        AutomationProperties.SetName(_list,"イベント実行履歴");
        _list.ItemsSource = _lines;
        _kind.SelectionChanged += (_,_) => Rebuild();
        _search.TextChanged += (_,_) => Rebuild();
        _list.SelectionChanged += (_,_) => ShowDetail();
        _latest.Click += (_,_) => {
            int index = _visible.FindLastIndex(r => Text(r,"kind") is "variable" or "selection");
            if (index >= 0) Select(index);
        };
        _caller.Click += (_,_) => {
            int i = _list.SelectedIndex;
            if (i < 0 || i >= _visible.Count) return;
            long parent = Number(_visible[i],"parent");
            if (parent == 0) return;
            int target = _rows.FindIndex(r => Number(r,"seq") == parent);
            if (target < 0) { _details.Text = $"呼び出し元 #{parent} は保持期間外です。"; return; }
            _kind.SelectedIndex = 0; _search.Text = "";
            Select(_visible.FindIndex(r => Number(r,"seq")==parent));
        };
        Content = _root;
        _status.Text = "履歴を取得しています…";
    }

    internal long Generation => _generation;
    internal long Cursor => _cursor;
    internal void SetStatus(string message) => _status.Text = message;
    internal void Apply(JsonNode result)
    {
        _root.RequestedTheme = LedgerTheme.DisplayTheme;
        if (result["enabled"]?.GetValue<bool>() != true)
        {
            Reset();
            _status.Text = "記録されていません。";
            return;
        }
        long generation = Number(result,"generation");
        if (_generation != generation) Reset();
        _generation = generation;
        if (result["gap"] is JsonArray gap && gap.Count == 2)
            _gap = $"履歴 #{gap[0]}～#{gap[1]} は保持上限により省略されました。";
        long oldest = Number(result,"oldest");
        bool evicted = _rows.RemoveAll(r => Number(r,"seq") < oldest) != 0;
        if (evicted) _gap = "古い履歴は保持上限により省略されました。";
        var added = new List<JsonObject>();
        if (result["entries"] is JsonArray entries)
            foreach (var row in entries.OfType<JsonObject>())
                if (Number(row,"seq") > _cursor) { _rows.Add(row); added.Add(row); }
        _cursor = Number(result,"cursor");
        if (evicted) Rebuild();
        else foreach (var row in added.Where(Matches)) { _visible.Add(row); _lines.Add(Label(row)); }
        _status.Text = $"記録中 · {_rows.Count:N0}件（開始前は未記録）" + (_gap is null ? "" : $"\n{_gap}") +
            (result["has_more"]?.GetValue<bool>() == true ? "\n残りの履歴を取得中…" : "");
    }
    internal void Reset()
    {
        _rows.Clear(); _cursor = _generation = 0; _gap = null; Rebuild();
    }
    private bool Matches(JsonObject row)
    {
        string kind = Text(row,"kind");
        bool type = _kind.SelectedIndex switch
        {
            1 => kind == "variable", 2 => kind == "selection", 3 => kind == "message",
            4 => kind is "failure" or "omitted", _ => true
        };
        return type && (string.IsNullOrWhiteSpace(_search.Text) || (Label(row).Contains(_search.Text.Trim(),StringComparison.OrdinalIgnoreCase) || Text(row,"command").Contains(_search.Text.Trim(),StringComparison.OrdinalIgnoreCase)));
    }
    private void Rebuild()
    {
        long selected = _list.SelectedIndex >= 0 && _list.SelectedIndex < _visible.Count ? Number(_visible[_list.SelectedIndex],"seq") : 0;
        _updating = true;
        _visible.Clear(); _lines.Clear();
        foreach (var row in _rows.Where(Matches)) { _visible.Add(row); _lines.Add(Label(row)); }
        _updating = false;
        if (selected != 0) Select(_visible.FindIndex(r => Number(r,"seq")==selected));
        ShowDetail();
    }
    private void Select(int index)
    {
        if (index < 0 || index >= _visible.Count) return;
        _list.SelectedIndex = index;
        var item = _list.SelectedItem;
        _list.UpdateLayout();
        _list.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);
        _list.DispatcherQueue.TryEnqueue(() =>
        {
            if (Equals(_list.SelectedItem,item)) _list.ScrollIntoView(item,ScrollIntoViewAlignment.Leading);
        });
    }
    private void ShowDetail()
    {
        if (_updating) return;
        int i = _list.SelectedIndex;
        if (i < 0 || i >= _visible.Count) { _details.Text = "履歴の行を選択すると実行位置を表示します。"; _caller.IsEnabled = false; return; }
        var row = _visible[i];
        long parent = Number(row,"parent");
        var source = row["location"] ?? _rows.Find(r => Number(r,"seq") == parent)?["location"];
        _details.Text = Label(row) + (row["command"] is null ? "" : $" ({Text(row,"command")})") + "\n" + (source is null ? "実行位置：不明または操作情報" :
            $"形式：{Text(source,"format")}  エリア：{Text(source,"area_id")}  リソース：{LocationName(source["source"])}  位置：{(source["path"] is JsonArray path ? string.Join(" / ",path.Select(n=>n?.ToString())) : "不明")}  ノード：{Text(source,"node_index")}") +
            (parent == 0 ? "" : $"\n関連する実行番号：#{parent}");
        _caller.IsEnabled = parent != 0;
    }
    private static long Number(JsonNode? node,string key) => node?[key]?.GetValue<long>() ?? 0;
    private static string Text(JsonNode? node,string key) => node?[key]?.ToString() ?? "—";
    private static string Person(JsonNode? node)
    {
        if (node is null) return "未選択";
        return Text(node,"kind") switch
        {
            "party" => $"{Text(node,"name")}（{Number(node,"slot")+1}人目）",
            "enemy" => $"敵 {Number(node,"slot")+1}", "companion" => $"同行者 #{Text(node,"id")}", _ => "不明"
        };
    }
    private static string LocationName(JsonNode? source)
    {
        if (source is not JsonObject obj) return source?.ToString() ?? "位置不明";
        var part = obj.FirstOrDefault();
        return part.Key switch
        {
            "Entry" => "エリア開始イベント", "Area" => $"エリアイベント #{part.Value}",
            "Package" or "ClassicPackage" => $"パッケージ {((part.Value is JsonArray a && a.Count > 0) ? a[0] : part.Value)}",
            "Menu" => $"メニューカード {((part.Value is JsonArray m && m.Count > 0) ? m[0] : part.Value)}",
            "Battle" => "戦闘イベント", "Enemy" => "敵カードイベント",
            _ => obj.ToJsonString()
        };
    }
    private static string CommandName(string command) => command switch
    {
        "Start" => "スタート", "Message" => "メッセージ", "Dialogue" => "台詞",
        "PackageCall" or "ClassicPackageCall" => "パッケージのコール",
        "PackageLink" or "ClassicPackageLink" => "パッケージへのリンク",
        "LocalCall" => "スタートのコール", "LocalLink" => "スタートへのリンク",
        "ChangeFlag" or "ChangeClassicFlag" or "SetFlag" or "ToggleFlag" => "フラグ変更",
        "ChangeStep" or "ChangeClassicStep" or "SetStep" or "StepUp" or "StepDown" => "ステップ変更",
        "BranchFlag" => "フラグ分岐", "BranchStep" or "BranchClassicStep" => "ステップ分岐",
        "SelectMember" or "SelectRatedMember" => "メンバ選択", "End" => "終了",
        "CheckFlag" => "フラグ判定", "CheckStep" or "CheckClassicStep" => "ステップ判定",
        _ => command
    };
    private static string Label(JsonObject row)
    {
        string kind = Text(row,"kind");
        string message = kind switch
        {
            "operation" => $"操作：{Text(row,"command")}",
            "content" => new string(' ', Math.Clamp((int)Number(row,"depth"),0,8)*2) + $"{CommandName(Text(row,"command"))} · {LocationName(row["location"]?["source"])}",
            "variable" => $"{(Text(row,"variable_kind")=="flag"?"フラグ":"ステップ")} [{(Text(row,"scope")=="card"?"カード内":"シナリオ")}] {Text(row,"name")}：{Text(row,"before")} → {Text(row,"after")}",
            "selection" => $"選択中メンバ：{Person(row["before"])} → {Person(row["after"])}",
            "message" => "台詞・入力待ち · 話者：" + (row["speaker_name"] is not null ? Text(row,"speaker_name") : row["speaker_slot"] is not null ? $"{Number(row,"speaker_slot")+1}人目" : row["speaker_enemy_id"] is not null ? $"敵 {Number(row,"speaker_enemy_id")+1}" : row["speaker_companion_id"] is not null ? $"同行者 #{Text(row,"speaker_companion_id")}" : "不明") + $" / 選択中：{Person(row["selected"])}",
            "choice" => $"選択肢：{Text(row,"choice")}",
            "route" => $"進行先：{(row["child"] is null?"該当なし":(Number(row,"child")+1).ToString()+"番目の子")}",
            "return" => "呼び出し元へ復帰",
            "outcome" => $"実行結果：{Text(row,"result")}",
            "failure" => "要求が失敗しました（未確定の履歴は破棄）",
            "omitted" => "記録できない大きさのため省略",
            _ => kind
        };
        return $"#{Number(row,"seq")}  [{Number(row,"operation")}]  {message}";
    }
}
