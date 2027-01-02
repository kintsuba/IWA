using CommunityToolkit.WinUI;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal static class DebugCheckpointDialogs
{
    internal sealed record Choice(string Action, string? Id = null, string? Name = null);

    private static TextBlock Label(string value) => new()
    {
        Text=value, FontFamily=UiFonts.For(FontRole.Dialog), FontSize=UiFonts.Size(FontRole.Dialog,14), TextWrapping=TextWrapping.Wrap
    };

    private static ListView List(string identifier, JsonArray rows, Func<JsonNode,string> caption, XamlRoot root)
    {
        var list=new ListView { SelectionMode=ListViewSelectionMode.Single, MaxHeight=Math.Clamp(root.Size.Height*0.23,90,260) };
        AutomationProperties.SetAutomationId(list, identifier);
        foreach(var row in rows.OfType<JsonObject>())
        {
            var item=new ListViewItem { Content=Label(caption(row)), Tag=row, Padding=new Thickness(12,6,12,6), VerticalContentAlignment=VerticalAlignment.Center };
            list.Items.Add(item);
        }
        return list;
    }
    internal static string Date(JsonNode row) => DateTimeOffset.FromUnixTimeSeconds(row["created"]?.GetValue<long>()??0).LocalDateTime.ToString("M/d HH:mm:ss");

    internal sealed record EnvironmentChoice(JsonNode Row,bool Delete);
    internal static async Task<EnvironmentChoice?> EnvironmentAsync(XamlRoot root, JsonArray rows)
    {
        var list=List("DebugEnvironmentList",rows,row=>$"{row["name"]?.GetValue<string>()}　{Date(row)}",root);
        var content=new StackPanel { Spacing=8, Children={ Label("通常の宿とは別に保存された検証環境です。"),list } };
        if(rows.Count==0)content.Children.Add(Label("検証用の宿はまだありません。デバッグモードで貼紙からシナリオを開始してください。"));
        var dialog=new CenteredActionDialog {XamlRoot=root,Title="検証用の宿",Content=content,PrimaryButtonText="開く",SecondaryButtonText="削除…",CloseButtonText="閉じる",DefaultButton=ContentDialogButton.Primary,IsPrimaryButtonEnabled=false,IsSecondaryButtonEnabled=false};
        list.SelectionChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=dialog.IsSecondaryButtonEnabled=list.SelectedItem is ListViewItem;
        var result=await dialog.ShowAsync();
        return result!=ContentDialogResult.None && list.SelectedItem is ListViewItem {Tag:JsonNode row} ?new(row,result==ContentDialogResult.Secondary):null;
    }

    internal static async Task<Choice?> SavePointAsync(XamlRoot root)
    {
        var entry = new CenteredEntry { MaxLength = 80, PlaceholderText = "例：宝箱を開ける前" };
        StyleEntry(entry,16);
        AutomationProperties.SetAutomationId(entry,"DebugCheckpointName");
        AutomationProperties.SetName(entry,"保存名");
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, Title = "地点を保存", Content = entry, PrimaryButtonText = "保存",
            CloseButtonText = "キャンセル", IsPrimaryButtonEnabled = false,
            DefaultButton = ContentDialogButton.Primary
        };
        entry.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(entry.Text);
        dialog.Opened += (_, _) => entry.Focus(FocusState.Programmatic);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? new("save",Name:entry.Text.Trim()) : null;
    }

    internal static async Task<Choice?> CheckpointAsync(XamlRoot root, JsonNode state, bool active)
    {
        var rows=new JsonArray();
        foreach(var row in (state["checkpoints"] as JsonArray??new JsonArray()).OfType<JsonObject>().OrderBy(r=>r["automatic"]?.GetValue<bool>()==true))
            rows.Add(row.DeepClone());
        var list=List("DebugCheckpointList",rows,row=>
        {
            string group=row["automatic"]?.GetValue<bool>()==true?"自動":"名前付き";
            string phase=row["phase"]?.GetValue<string>() switch {"message"=>"会話","battle"=>"戦闘","member_selection"=>"冒険者選択",_=>"エリア"};
            string name=row["automatic"]?.GetValue<bool>()==true?phase:row["name"]?.GetValue<string>()??"";
            string reason=row["reason"]?.GetValue<string>() switch {"source_changed"=>"版違い","engine_changed"=>"REの版違い","corrupt"=>"破損",_=>""};
            return $"{group} · {name}　{Date(row)}\n{phase}　エリア {row["location"]?["area"]}"+
                (row["location"]?["round"] is not null?$"　ラウンド {row["location"]?["round"]}":"")+
                (row["intervened"]?.GetValue<bool>()==true?"　介入あり":"")+(reason.Length>0?"　"+reason:"");
        },root);
        bool canSave=active && state["can_save"]?.GetValue<bool>()==true && state["source_verified"]?.GetValue<bool>()==true;
        var content=new StackPanel { Spacing=8 };
        bool tainted = state["source_tainted"]?.GetValue<bool>() == true;
        content.Children.Add(Label(tainted
            ? "この試行中にシナリオが変更されました。保存には復元または再テストが必要です。"
            : state["source_verified"]?.GetValue<bool>() == true
                ? "作品ファイル一致（外部素材は未確認）"
                : "シナリオの版が変わったか、確認できません。復元時に再確認します。"));
        content.Children.Add(list);
        if(rows.Count==0)content.Children.Add(Label("保存地点がありません。"));
        var entry=new CenteredEntry{MaxLength=80,PlaceholderText="例：宝箱を開ける前"};
        StyleEntry(entry,16);AutomationProperties.SetAutomationId(entry,"DebugCheckpointName");AutomationProperties.SetName(entry,"保存名");
        if(active){content.Children.Add(Label("保存名"));content.Children.Add(entry);entry.IsEnabled=canSave;if(!canSave && !tainted)content.Children.Add(Label("現在の状態では保存できません。入力待ちの地点でお試しください。"));}
        var delete=Button("地点を削除…",ButtonRole.Standard);
        AutomationProperties.SetAutomationId(delete,"DebugCheckpointDelete");
        delete.IsEnabled=false;
        Choice? choice=null;
        var variables=Button("変数を編集…",ButtonRole.Standard);
        AutomationProperties.SetAutomationId(variables,"DebugCheckpointVariables");
        variables.IsEnabled=canSave && state["can_edit_variables"]?.GetValue<bool>()==true;
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={delete}};if(active)actions.Children.Add(variables);content.Children.Add(actions);
        var dialog=new CenteredActionDialog {XamlRoot=root,Title="チェックポイント",Content=content,
            PrimaryButtonText="復元",SecondaryButtonText=active?"保存":"再テスト",CloseButtonText="閉じる",DefaultButton=ContentDialogButton.Close,
            IsPrimaryButtonEnabled=false,IsSecondaryButtonEnabled=!active&&state["debug_environment"]?["has_run"]?.GetValue<bool>()==true};
        list.SelectionChanged+=(_,_)=>{delete.IsEnabled=list.SelectedItem is ListViewItem;dialog.IsPrimaryButtonEnabled=list.SelectedItem is ListViewItem{Tag:JsonNode row}&&row["restorable"]?.GetValue<bool>()!=false;dialog.DefaultButton=dialog.IsPrimaryButtonEnabled?ContentDialogButton.Primary:ContentDialogButton.Close;};
        variables.Click+=(_,_)=>{choice=new("variables");dialog.Hide();};
        entry.TextChanged+=(_,_)=>{dialog.IsSecondaryButtonEnabled=canSave&&!string.IsNullOrWhiteSpace(entry.Text);dialog.DefaultButton=dialog.IsSecondaryButtonEnabled?ContentDialogButton.Secondary:dialog.IsPrimaryButtonEnabled?ContentDialogButton.Primary:ContentDialogButton.Close;};
        delete.Click+=(_,_)=>{if(list.SelectedItem is ListViewItem {Tag:JsonNode row}){choice=new("delete",row["id"]?.GetValue<string>(),row["name"]?.GetValue<string>());dialog.Hide();}};
        var result=await dialog.ShowAsync();
        if(choice is not null)return choice;
        if(result==ContentDialogResult.Primary && list.SelectedItem is ListViewItem {Tag:JsonNode selected})
            return new("restore",selected["id"]?.GetValue<string>(),selected["name"]?.GetValue<string>());
        if(result==ContentDialogResult.Secondary)return active?new("save",Name:entry.Text.Trim()):new("restart");
        return null;
    }

    internal static async Task<bool> ConfirmAsync(XamlRoot root,Choice choice)
    {
        string title=choice.Action switch {"restore"=>"保存地点へ戻りますか？","delete"=>"保存地点を削除しますか？",_=>"最初から再テストしますか？"};
        string message=choice.Action switch {"restore"=>$"「{choice.Name}」を復元します。現在の未保存の進行は失われます。復元後はこの試行をテストケースに保存できません。","delete"=>$"「{choice.Name}」は復元できなくなります。",_=>"準備済みの宿から新しい試行を開始します。既存の保存地点は残ります。"};
        return await new CenteredActionDialog{XamlRoot=root,Title=title,Content=Label(message),PrimaryButtonText=choice.Action=="delete"?"削除":choice.Action=="restore"?"復元":"開始",CloseButtonText="キャンセル",DefaultButton=ContentDialogButton.Close}.ShowAsync()==ContentDialogResult.Primary;
    }
    internal static JsonObject Request(Choice choice)
    {
        var request=new JsonObject {["command"]="debug_checkpoint",["debug_action"]=choice.Action};
        if(choice.Id is not null)request["checkpoint_id"]=choice.Id;
        if(choice.Action=="save")request["name"]=choice.Name;
        return request;
    }
    internal static async Task<JsonObject?> VariableAsync(XamlRoot root, JsonArray rows)
    {
        static string KindLabel(JsonNode row) => row["kind"]?.GetValue<string>() switch
        {
            "flags" => "フラグ", "steps" => "ステップ", _ => "コモン変数"
        };
        static JsonNode? DisplayValue(JsonNode row) => row["value"] is JsonObject { Count: 1 } tagged
            ? tagged.First().Value : row["value"];
        var list = List("DebugVariables", rows, row => $"{KindLabel(row)} · {row["name"]}　{DisplayValue(row)}", root);
        var label = Label("新しい値");
        var hint = Label("編集する変数を選択してください。");
        var editor = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var content = new StackPanel { Spacing = 8, Children = {
            Label("編集前の地点を保存します。変更は検証用の宿だけに反映されます。"), list, label, editor, hint } };
        var dialog = new CenteredActionDialog { XamlRoot = root, Title = "シナリオ変数", Content = content,
            PrimaryButtonText = "変更", CloseButtonText = "キャンセル", IsPrimaryButtonEnabled = false,
            DefaultButton = ContentDialogButton.Close };
        Func<JsonNode?>? read = null;
        JsonNode? confirmed = null;
        void Refresh() => dialog.IsPrimaryButtonEnabled = read?.Invoke() is not null;
        JsonNode? Wrap(string? tag, JsonNode? value) => value is null || tag is null
            ? value : new JsonObject { [tag] = value };
        void SetEditor(Control control)
        {
            AutomationProperties.SetAutomationId(control, "DebugVariableValue");
            AutomationProperties.SetName(control, "新しい値");
            control.HorizontalAlignment = HorizontalAlignment.Stretch;
            editor.Content = control;
        }
        void BooleanEditor(bool current, string? tag)
        {
            var combo = PaperSelector("新しい値", ["True", "False"]);
            combo.SelectedIndex = current ? 0 : 1;
            SetEditor(combo);
            read = () => combo.SelectedIndex is 0 or 1 ? Wrap(tag, JsonValue.Create(combo.SelectedIndex == 0)) : null;
            combo.SelectionChanged += (_, _) => Refresh();
            hint.Text = "真偽値（True / False）";
        }
        void TextEditor(string current, string? tag, bool numeric, ulong? maximum = null)
        {
            // WSN uses an arbitrary-precision decimal. A double-based NumberBox would
            // silently round some valid values; retain the exact numeric JSON token.
            var entry = new CenteredEntry { MaxLength = Math.Max(2048, current.Length), Text = current };
            if (numeric)
                entry.InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } };
            else
            {
                entry.AcceptsReturn = true;
                entry.TextWrapping = TextWrapping.Wrap;
                entry.MaxHeight = 96;
            }
            StyleEntry(entry, 16);
            SetEditor(entry);
            read = () =>
            {
                if (!numeric) return Wrap(tag, JsonValue.Create(entry.Text));
                if (maximum is ulong max)
                    return ulong.TryParse(entry.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var step) && step <= max
                        ? JsonValue.Create(step) : null;
                try
                {
                    var value = JsonNode.Parse(entry.Text);
                    return value?.GetValueKind() == JsonValueKind.Number ? Wrap(tag, value) : null;
                }
                catch (JsonException) { return null; }
            };
            entry.TextChanged += (_, _) => Refresh();
            hint.Text = maximum is ulong m ? $"整数（0～{m}）" : numeric
                ? "数値（小数・指数表記も入力できます）" : "文字列";
        }
        void StepEditor(ulong current, ulong maximum)
        {
            // All normal CardWirth step ranges are small integers. For a future
            // engine with wider ranges, use the exact integer editor instead.
            if (maximum > 9_007_199_254_740_991UL)
            { TextEditor(current.ToString(CultureInfo.InvariantCulture), null, true, maximum); return; }
            var box = new NumberBox { Minimum = 0, Maximum = maximum, Value = current, SmallChange = 1,
                LargeChange = 1, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
                ValidationMode = NumberBoxValidationMode.Disabled, MinHeight = Math.Max(44, Math.Ceiling(UiFonts.Size(FontRole.Input, 16) * 1.7 + 12)),
                FontFamily = UiFonts.For(FontRole.Input), FontSize = UiFonts.Size(FontRole.Input, 16) };
            if (!UseContrastTheme)
            {
                box.Foreground = Ink; box.Background = CaptionPaper; box.BorderBrush = Edge;
                box.Resources["TextControlBackground"] = CaptionPaper;
                box.Resources["TextControlBackgroundPointerOver"] = CaptionPaper;
                box.Resources["TextControlBackgroundFocused"] = CaptionPaper;
                box.Resources["TextControlForeground"] = Ink;
                box.Resources["TextControlForegroundPointerOver"] = Ink;
                box.Resources["TextControlForegroundFocused"] = Ink;
                box.Resources["TextControlBorderBrushFocused"] = Seal;
            }
            TextBox? input = null;
            // NumberBox embeds a native TextBox. Center it once the template is loaded,
            // following CenteredEntry without replacing the native numeric control.
            box.Loaded += (_, _) => box.DispatcherQueue.TryEnqueue(() =>
            {
                if (box.FindDescendant("InputBox") is not TextBox entry || !ReferenceEquals(editor.Content, box)) return;
                if (!ReferenceEquals(input, entry))
                {
                    if (input is not null) input.TextChanged -= InputChanged;
                    input = entry;
                    input.TextChanged += InputChanged;
                    input.InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } };
                }
                if (entry.FindDescendant("ContentElement") is FrameworkElement part)
                {
                    part.VerticalAlignment = VerticalAlignment.Center;
                    if (box.FontFamily.Source == "Yu Mincho")
                        part.RenderTransform = new TranslateTransform { Y = Math.Round(box.FontSize * .10, 1) };
                }
                Refresh();
            });
            void InputChanged(object sender, TextChangedEventArgs args) => Refresh();
            SetEditor(box);
            read = () => ulong.TryParse((input?.Text ?? box.Text).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var step) && step <= maximum
                ? JsonValue.Create(step) : null;
            box.RegisterPropertyChangedCallback(NumberBox.TextProperty, (_, _) => Refresh());
            box.ValueChanged += (_, _) => Refresh();
            hint.Text = $"整数（0～{maximum}）";
        }
        list.SelectionChanged += (_, _) =>
        {
            read = null;
            editor.Content = null;
            if (list.SelectedItem is ListViewItem { Tag: JsonNode row })
            {
                var kind = row["kind"]?.GetValue<string>();
                var value = row["value"];
                if (kind == "flags" && value is JsonValue flag && flag.TryGetValue<bool>(out var truth))
                    BooleanEditor(truth, null);
                else if (kind == "steps" && value is JsonValue step && step.TryGetValue<ulong>(out var current) &&
                    row["maximum"] is JsonValue max && max.TryGetValue<ulong>(out var maximum))
                    StepEditor(current, maximum);
                else if (kind == "variants" && value is JsonObject { Count: 1 } variant)
                {
                    var (tag, inner) = variant.First();
                    if (tag == "Boolean" && inner is JsonValue boolean && boolean.TryGetValue<bool>(out var b))
                        BooleanEditor(b, tag);
                    else if (tag == "Number" && inner?.GetValueKind() == JsonValueKind.Number)
                        TextEditor(inner.ToJsonString(), tag, true);
                    else if (tag == "Text" && inner is JsonValue text && text.TryGetValue<string>(out var t))
                        TextEditor(t, tag, false);
                }
                if (read is null) hint.Text = "この型の変数は編集できません。";
            }
            else hint.Text = "編集する変数を選択してください。";
            Refresh();
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            confirmed = read?.Invoke();
            if (confirmed is null) { args.Cancel = true; Refresh(); }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || confirmed is null ||
            list.SelectedItem is not ListViewItem { Tag: JsonNode selected }) return null;
        return new JsonObject { ["command"] = "debug_checkpoint", ["debug_action"] = "intervene",
            ["variable_kind"] = selected["kind"]!.DeepClone(), ["name"] = selected["name"]!.DeepClone(), ["value"] = confirmed };
    }
}
