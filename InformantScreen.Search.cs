using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class InformantScreen
{
    internal sealed record ScenarioCriteria(string All="",string Title="",string Author="",string Tags="",string Description="",
        string Card="",string Dialogue="",string Keycode="",int KeyRelation=0,string Coupon="",int CouponRelation=2,
        uint? Min=null,uint? Max=null,bool UnspecifiedLevel=false,int Format=0,int Played=0,bool Favorite=false);
    internal sealed record ScenarioDraft(ScenarioCriteria Values,string MinText,string MaxText);
    internal sealed record CardDraft(string Query,int Kind,int User,Filters Values,string MinText,string MaxText);
    private sealed record ScenarioMatch(string Label,string? Evidence=null,string Query="",bool Exact=false);
    private static readonly string[] KeyRelations=["反応する","カードが持つ","記述あり"];
    private static readonly string[] KeyFields=["react_keycode","card_keycode","keycode"];
    private static readonly string[] CouponRelations=["開始に必要","取得の記述","判定に使用","人物が所持","記述あり"];
    private static readonly string[] CouponFields=["required_coupon","acquired_coupon","judged_coupon","possessed_coupon","coupon"];
    private static readonly string[] FormatLabels=["指定なし","Classic","NEXT","WSN"];
    private static readonly string[] PlayedLabels=["指定なし","履歴あり","履歴なし"];
    private static readonly string[] PhysicalLabels=["指定なし","器用度","敏捷度","知力","筋力","生命力","精神力"];
    private static readonly string[] MentalLabels=["指定なし","好戦性","社交性","勇猛性","慎重性","狡猾性","平和性","内向性","臆病性","大胆性","正直性"];

    private readonly CenteredEntry _scenarioAll=Field("全体検索"), _scenarioTitle=Field("作品名"), _scenarioAuthor=Field("作者"), _scenarioTags=Field("タグ"),
        _scenarioDescription=Field("貼紙の解説"), _scenarioCard=Field("収録カード名"), _scenarioDialogue=Field("会話・選択肢"),
        _scenarioKey=Field("キーコード（完全一致）"), _scenarioCoupon=Field("称号（完全一致）"),
        _scenarioLow=Field("対象レベルの下限"), _scenarioHigh=Field("対象レベルの上限");
    private readonly ComboBox _scenarioKeyRelation=PaperSelector("キーコードの関係",KeyRelations),
        _scenarioCouponRelation=PaperSelector("称号の関係",CouponRelations),
        _scenarioFormat=PaperSelector("形式",FormatLabels), _scenarioPlayed=PaperSelector("プレイ状況",PlayedLabels);
    private readonly CheckBox _scenarioFavorite=Check("お気に入りのみ"), _scenarioUnspecified=Check("レベル未設定");
    private readonly TextBlock _scenarioError=Text("",15,Muted), _scenarioSummary=Text("",15,Muted);
    private readonly TextBlock _scenarioDraftNotice=Text("直前の条件で表示中",15,Muted), _cardDraftNotice=Text("直前の条件で表示中",15,Muted);
    private readonly ScrollViewer _scenarioChipScroll = new() { HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _scenarioChips=new(){Orientation=Orientation.Horizontal,Spacing=4};
    private readonly BoardPadGlyph _scenarioConditionGlyph=new(PadAction.ToggleCamp,24),_detailConditionGlyph=new(PadAction.ToggleCamp,24),_personConditionGlyph=new(PadAction.ToggleCamp,24);
    private readonly TextBlock _cardDetailHeading=Text("詳細条件　適性・対象・収録作品・所有状況",16);
    private readonly Grid _scenarioPanel=new();
    private readonly Border _scenarioFooter=new(){Padding=new Thickness(12,8,12,8),Background=FooterPaper,BorderBrush=Edge,BorderThickness=new Thickness(0,1,0,0)};
    private readonly ScrollViewer _scenarioScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly Button _scenarioResults=Button("作品を表示",ButtonRole.Primary);
    private readonly Button _scenarioClear=Button("すべて解除",ButtonRole.Standard);
    private readonly Button _scenarioChange=Button("検索条件を変更",ButtonRole.Standard);
    private BoardPadPrompt? _scenarioChangePrompt;
    private readonly StackPanel _scenarioSummaryBar=Stack(5);
    private readonly Expander _scenarioInternal=Expand("作品内の検索",true), _scenarioProperties=Expand("作品の条件");

    private readonly CenteredEntry _cardLow=Field("技能レベルの下限"), _cardHigh=Field("技能レベルの上限"),
        _cardKey=Field("キーコード（完全一致）"), _cardWork=Field("収録作品");
    private readonly ComboBox _cardPhysical=PaperSelector("身体的特徴",PhysicalLabels), _cardMental=PaperSelector("精神的特徴",MentalLabels),
        _cardTarget=PaperSelector("対象",["指定なし","対象なし","使用者","味方","敵","双方"]);
    private readonly CheckBox _cardAll=Check("全体対象のみ"), _cardOwned=Check("所有済みを除く");
    private readonly TextBlock _cardError=Text("",15,Muted);
    private readonly Expander _cardDetails=Expand("詳細条件　適性・対象・収録作品・所有状況");
    private readonly StackPanel _cardForm=Stack(8), _personForm=Stack(8), _inlineForms=Stack(6);
    private FrameworkElement? _cardLevelField;
    private readonly CenteredEntry _personWork=Field("登場作品"), _personCoupon=Field("所持称号（完全一致）");
    private readonly CheckBox _personJoin=Check("加入の記述あり");
    private readonly Border _conditionFooter=new(){Padding=new Thickness(12,8,12,8),Background=FooterPaper,BorderBrush=Edge,BorderThickness=new Thickness(0,1,0,0)};
    private readonly TextBlock _conditionHeading=Heading("検索条件",21);
    private readonly ScrollViewer _conditionScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly Button _conditionDone=Button("結果を表示",ButtonRole.Primary);
    private bool _syncInputs, _scenarioCompact, _conditionsNeedPage, _basicNeedPage, _formsReady;
    private double _lastLayoutWidth,_lastLayoutHeight;

    private static double FilterControlHeight=>Math.Max(44,Math.Ceiling(Math.Max(UiFonts.Size(FontRole.Input,16),UiFonts.Size(FontRole.Button,16))*1.7+12));
    private static CenteredEntry Field(string name)
    {
        var e=new CenteredEntry(); StyleEntry(e,16,FilterControlHeight);e.Height=FilterControlHeight;AutomationProperties.SetName(e,name);
        bool numeric=name.Contains("レベル");
        FormSizing.Entry(e,numeric?"4294967295":name.Contains("全体")||name.Contains("解説")||name.Contains("会話")?"作品名・作者名・会話や選択肢の内容を検索":"長い作品名や称号・キーコードを入力",numeric);
        return e;
    }
    private static CheckBox Check(string name)=>new(){Content=name,MinHeight=FilterControlHeight,VerticalAlignment=VerticalAlignment.Center,FontFamily=UiFonts.For(FontRole.Button),FontSize=UiFonts.Size(FontRole.Button,16),Foreground=Ink};
    private static Expander Expand(string name,bool open=false)
    {
        var e=new Expander
        {
            Header=Text(name,16),IsExpanded=open,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Foreground=Ink,FontFamily=UiFonts.For(FontRole.Button),FontSize=UiFonts.Size(FontRole.Button,16)
        };
        AutomationProperties.SetName(e,name);
        if(!UseContrastTheme)
        {
            e.Background=Clear;e.BorderBrush=Edge;
            e.Resources["ExpanderHeaderBackground"]=Clear;e.Resources["ExpanderHeaderBorderBrush"]=Edge;
            e.Resources["ExpanderHeaderBorderPointerOverBrush"]=Edge;e.Resources["ExpanderHeaderBorderPressedBrush"]=AccentText;
            e.Resources["ToggleButtonBackgroundPointerOver"]=PaperHover;e.Resources["ToggleButtonBackgroundPressed"]=PaperPressed;
        }
        return e;
    }
    private static FrameworkElement Labeled(string title,FrameworkElement content)
    {
        content.HorizontalAlignment=HorizontalAlignment.Stretch;
        content.MinWidth=0;
        var caption=Text(title,14,Muted,role:FontRole.Status);
        var group=Stack(3,caption,content);
        double preferred=PreferredWidth(content,180);
        preferred=Math.Max(preferred,FormSizing.TextWidth(title,caption.FontFamily,caption.FontSize));
        // A capped column leaves the unused space to the right rather than
        // centering a short input within the full-width form.
        return new Grid{Tag=preferred,ColumnDefinitions={new ColumnDefinition{MaxWidth=preferred}},Children={group}};
    }
    private static double PreferredWidth(FrameworkElement control,double fallback)=>
        control.Tag is double preferred?preferred:double.IsFinite(control.MaxWidth)?control.MaxWidth:fallback;
    private static Grid AdaptiveFields(int maxColumns,double minimum,params FrameworkElement[] children)
    {
        // Toolkit WrapPanel keeps related controls together and does not distribute
        // surplus width to equal columns. Each group's width comes from its field.
        var wrap=new CommunityToolkit.WinUI.Controls.WrapPanel{HorizontalSpacing=8,VerticalSpacing=6};
        var grid=new Grid{HorizontalAlignment=HorizontalAlignment.Left,Children={wrap}};
        var widths=children.Select(c=>PreferredWidth(c,minimum)).ToArray();
        grid.MaxWidth=widths.Take(maxColumns).Sum()+8*Math.Max(0,Math.Min(maxColumns,widths.Length)-1);
        void Layout(double available)
        {
            for(int i=0;i<children.Length;i++)
                children[i].Width=Math.Min(widths[i],Math.Max(1,available));
        }
        foreach(var child in children){child.HorizontalAlignment=HorizontalAlignment.Left;wrap.Children.Add(child);}
        grid.SizeChanged+=(_,args)=>Layout(args.NewSize.Width);
        Layout(grid.MaxWidth);return grid;
    }
    private static Grid FitPair(FrameworkElement first,FrameworkElement second,bool secondIsSelector=false)
    {
        var row=new Grid{ColumnSpacing=8,RowSpacing=6};
        double firstWidth=PreferredWidth(first,280);
        double secondWidth=PreferredWidth(second,280);
        row.MaxWidth=firstWidth+secondWidth+8;
        row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new());
        row.RowDefinitions.Add(new(){Height=GridLength.Auto});row.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Put(row,first,0,0);Put(row,second,0,1);
        void Layout(double available)
        {
            // Short free-text fields may shrink before separate related controls
            // onto another row. Keep the selector's complete label when possible.
            double minimumText=ResponsiveLayout.TextWidth(FontRole.Input,16)*8;
            bool stacked=available<minimumText+(secondIsSelector?secondWidth:minimumText)+8;
            row.ColumnDefinitions[0].MaxWidth=stacked?row.MaxWidth:firstWidth;
            row.ColumnDefinitions[1].MaxWidth=stacked?0:secondWidth;
            row.ColumnDefinitions[1].Width=stacked?new GridLength(0):secondIsSelector?new GridLength(Math.Min(secondWidth,available)):new GridLength(1,GridUnitType.Star);
            Grid.SetColumnSpan(first,stacked?2:1);Grid.SetColumnSpan(second,stacked?2:1);
            Grid.SetColumn(second,stacked?0:1);Grid.SetRow(second,stacked?1:0);
        }
        row.SizeChanged+=(_,args)=>Layout(args.NewSize.Width);
        Layout(row.MaxWidth);
        return new Grid{Tag=row.MaxWidth,ColumnDefinitions={new ColumnDefinition{MaxWidth=row.MaxWidth}},Children={row}};
    }
    private void BuildSearchForms()
    {
        foreach(var selector in new[]{_scenarioKeyRelation,_scenarioCouponRelation,_scenarioFormat,_scenarioPlayed,_kind,_user,_quickEffect,_cardPhysical,_cardMental,_cardTarget})
        { selector.MinHeight=FilterControlHeight;selector.Height=FilterControlHeight;
          FormSizing.Selector(selector, variableExample:selector==_user?"長い冒険者の名前を選択":null); }
        var sceneHeading=new Grid{ColumnSpacing=8};
        sceneHeading.ColumnDefinitions.Add(new());sceneHeading.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var sceneTitle=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4,Children={_scenarioConditionGlyph,Heading("検索条件",21)}};Put(sceneHeading,sceneTitle,0);Put(sceneHeading,_scenarioClear,0,1);
        _scenarioClear.Click+=(_,_)=>ClearConditions();
        _scenarioResults.Click+=(_,_)=>ShowScenarioResults();
        _scenarioChange.Click+=(_,_)=>OpenConditions();
        _scenarioChangePrompt=new(_scenarioChange,PadAction.ToggleCamp);
        AutomationProperties.SetName(_scenarioResults,"作品を表示");
        AutomationProperties.SetName(_scenarioChange,"検索条件を変更");
        var keyPair=FitPair(_scenarioKey,_scenarioKeyRelation,true);
        var couponPair=FitPair(_scenarioCoupon,_scenarioCouponRelation,true);
        _scenarioInternal.Content=Stack(6,Labeled("キーコード（完全一致）",keyPair),Labeled("称号（完全一致）",couponPair),
            FilterPair("収録カード名",_scenarioCard,"会話・選択肢",_scenarioDialogue));
        _scenarioProperties.Content=Stack(6,Labeled("貼紙の解説",_scenarioDescription),
            FilterPair("形式",_scenarioFormat,"プレイ状況",_scenarioPlayed),_scenarioFavorite,_scenarioUnspecified);
        _scenarioProperties.IsExpanded=_state.WorkConditionsExpanded;
        _scenarioInternal.IsExpanded=_state.ScenarioInternalExpanded;
        _scenarioInternal.RegisterPropertyChangedCallback(Expander.IsExpandedProperty,(_,_)=>{ _state.ScenarioInternalExpanded=_scenarioInternal.IsExpanded; if(_formsReady&&!_switchingTarget)UpdateChips(); });
        _scenarioProperties.RegisterPropertyChangedCallback(Expander.IsExpandedProperty,(_,_)=>{ _state.WorkConditionsExpanded=_scenarioProperties.IsExpanded; if(_formsReady&&!_switchingTarget)UpdateChips(); });
        var scenarioBody=Stack(8,Labeled("全体検索",_scenarioAll),_scenarioInternal,Labeled("作品名",_scenarioTitle),
            FilterPair("作者",_scenarioAuthor,"タグ",_scenarioTags),Labeled("対象レベル",LevelRange(_scenarioLow,_scenarioHigh)),_scenarioError,_scenarioProperties);
        scenarioBody.Padding=new Thickness(12,6,12,10);_scenarioScroll.Content=scenarioBody;
        _scenarioPanel.RowDefinitions.Add(new(){Height=GridLength.Auto});_scenarioPanel.RowDefinitions.Add(new());_scenarioPanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Put(_scenarioPanel,new Border{Padding=new Thickness(12,8,12,6),Child=sceneHeading},0);
        Put(_scenarioPanel,_scenarioScroll,1);
        _scenarioFooter.Child=_scenarioResults;Put(_scenarioPanel,_scenarioFooter,2);
        AutomationProperties.SetAutomationId(_scenarioScroll,"InformantScenarioConditions");
        _scenarioResults.HorizontalAlignment=HorizontalAlignment.Stretch;
        _scenarioSummary.MaxLines=2;_scenarioSummary.TextTrimming=TextTrimming.CharacterEllipsis;
        var summaryRow = new Grid { ColumnSpacing = 8 };
        summaryRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        summaryRow.ColumnDefinitions.Add(new());
        Put(summaryRow, _scenarioChange, 0);
        _scenarioSummary.VerticalAlignment = VerticalAlignment.Center;
        Put(summaryRow, _scenarioSummary, 0, 1);
        _scenarioSummaryBar.Children.Add(summaryRow);
        _scenarioSummaryBar.Children.Add(_scenarioDraftNotice);
        _scenarioChipScroll.Content = _scenarioChips;
        Put(summaryRow, _scenarioChipScroll, 0, 1);
        PadNavigation.Register(_scenarioInternal,()=>_scenarioInternal.IsExpanded=!_scenarioInternal.IsExpanded);
        PadNavigation.Register(_scenarioProperties,()=>_scenarioProperties.IsExpanded=!_scenarioProperties.IsExpanded);

        _cardLevelField=Labeled("技能レベル",LevelRange(_cardLow,_cardHigh));
        var basic=AdaptiveFields(5,Math.Max(180,UiFonts.Size(FontRole.Input,16)*11),
            Labeled("種類",_kind),Labeled("使用者",_user),_cardLevelField,Labeled("効果",_quickEffect),Labeled("キーコード（完全一致）",_cardKey));
        _cardDetails.Header=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4,Children={_detailConditionGlyph,_cardDetailHeading}};
        PadNavigation.Register(_cardDetails,()=>_cardDetails.IsExpanded=!_cardDetails.IsExpanded);
        _cardDetails.Content=Stack(8,AdaptiveFields(3,180,Labeled("身体的特徴",_cardPhysical),Labeled("精神的特徴",_cardMental),Labeled("対象",_cardTarget)),
            AdaptiveFields(3,180,Labeled("収録作品",_cardWork),Labeled("効果範囲",_cardAll),Labeled("所有状況",_cardOwned)));
        _cardDetails.IsExpanded=_state.CardDetailsExpanded;
        _cardDetails.RegisterPropertyChangedCallback(Expander.IsExpandedProperty,(_,_)=>{
            _state.CardDetailsExpanded=_cardDetails.IsExpanded;
            if(_formsReady)DispatcherQueue.TryEnqueue(()=>
            {
                if(_life.IsCancellationRequested)return;
                ArrangePanes();
                UpdateChips();
                if(_cardDetails.IsExpanded&&_conditionsNeedPage&&!_conditionPage&&_state.Target==1)OpenConditions();
            });
        });
        _cardForm.MaxWidth=basic.MaxWidth;
        _cardForm.HorizontalAlignment=HorizontalAlignment.Left;
        _cardDetails.MaxWidth=basic.MaxWidth;
        _cardForm.Children.Add(basic);_cardForm.Children.Add(_cardError);_cardForm.Children.Add(_cardDetails);
        var personLabel=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4,Children={_personConditionGlyph,Text("登場作品",14,Muted,role:FontRole.Status)}};
        var personWork=Stack(3,personLabel,_personWork);personWork.MaxWidth=_personWork.MaxWidth;
        var personFields=AdaptiveFields(3,180,personWork,Labeled("所持称号（完全一致）",_personCoupon),Labeled("加入条件",_personJoin));
        _personForm.MaxWidth=personFields.MaxWidth;_personForm.HorizontalAlignment=HorizontalAlignment.Left;
        _personForm.Children.Add(personFields);
        _conditionHeading.Visibility=Visibility.Collapsed;
        _inlineForms.Children.Add(_conditionHeading);_inlineForms.Children.Add(_cardForm);_inlineForms.Children.Add(_personForm);
        // Controls stay in the same automation tree when switching between inline
        // and full-height conditions; only the allocation of the form row changes.
        _conditionScroll.Content=_inlineForms;
        _conditionDone.Click+=(_,_)=>CloseConditions();_conditionDone.HorizontalAlignment=HorizontalAlignment.Stretch;
        _conditionFooter.Child=_conditionDone;
        _scenarioPanel.Visibility=_conditionFooter.Visibility=Visibility.Collapsed;
        _scenarioFooter.Visibility=Visibility.Collapsed;
        _scenarioError.Visibility=_cardError.Visibility=_scenarioDraftNotice.Visibility=_cardDraftNotice.Visibility=Visibility.Collapsed;
        _scenarioPanel.Transitions=new TransitionCollection{new EntranceThemeTransition{FromHorizontalOffset=-24,FromVerticalOffset=0}};
        _detailPane.Transitions=new TransitionCollection{new EntranceThemeTransition{FromHorizontalOffset=24,FromVerticalOffset=0}};
        AutomationProperties.SetAutomationId(_conditionScroll,"InformantCardPersonConditions");
        AutomationProperties.SetLiveSetting(_scenarioError,AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_cardError,AutomationLiveSetting.Polite);
    }
    private IEnumerable<CenteredEntry> FormEntries()=>new[]{_search,_scenarioAll,_scenarioTitle,_scenarioAuthor,_scenarioTags,_scenarioDescription,_scenarioCard,_scenarioDialogue,_scenarioKey,_scenarioCoupon,_scenarioLow,_scenarioHigh,_cardLow,_cardHigh,_cardWork,_cardKey,_personWork,_personCoupon};
    private void WireSearchForms()
    {
        foreach(var entry in FormEntries())
        {
            entry.TextChanged+=(_,_)=>{if(!_syncInputs&&!_switchingTarget&&!_composing){_timer.Stop();_timer.Start();}};
            entry.TextCompositionStarted+=(_,_)=>{_composing=true;_timer.Stop();};
            entry.TextCompositionEnded+=(_,_)=>{_composing=false;_timer.Stop();_timer.Start();};
        }
        foreach(var combo in new[]{_scenarioKeyRelation,_scenarioCouponRelation,_scenarioFormat,_scenarioPlayed,_kind,_user,_quickEffect,_cardPhysical,_cardMental,_cardTarget})
        {
            combo.SelectionChanged+=(_,_)=>{if(!_syncInputs&&!_switchingTarget&&!_composing){_timer.Stop();ApplyInputs();}};
            PadNavigation.Register(combo,()=>combo.IsDropDownOpen=true);
        }
        foreach(var check in new[]{_scenarioFavorite,_scenarioUnspecified,_cardAll,_cardOwned,_personJoin})
        {
            check.Checked+=(_,_)=>{if(!_syncInputs&&!_switchingTarget&&!_composing){_timer.Stop();ApplyInputs();}};
            check.Unchecked+=(_,_)=>{if(!_syncInputs&&!_switchingTarget&&!_composing){_timer.Stop();ApplyInputs();}};
        }
        LoadInputs();_formsReady=true;ApplyInputs(false);
    }
    private static string Clean(CenteredEntry entry)=>entry.Text.Trim();
    private static bool ReadRange(string low,string high,out uint? lo,out uint? hi)
    {
        lo=uint.TryParse(low,out var a)?a:null;hi=uint.TryParse(high,out var b)?b:null;
        return (lo.HasValue||string.IsNullOrWhiteSpace(low))&&(hi.HasValue||string.IsNullOrWhiteSpace(high))&&!(lo>hi);
    }
    private void LoadInputs()
    {
        bool previous=_syncInputs;_syncInputs=true;
        try
        {
            var c=_state.ScenarioInput?.Values??_state.Scenario;
            _scenarioAll.Text=c.All;_scenarioTitle.Text=c.Title;_scenarioAuthor.Text=c.Author;_scenarioTags.Text=c.Tags;
            _scenarioDescription.Text=c.Description;_scenarioCard.Text=c.Card;_scenarioDialogue.Text=c.Dialogue;_scenarioKey.Text=c.Keycode;_scenarioCoupon.Text=c.Coupon;
            _scenarioLow.Text=_state.ScenarioInput?.MinText??c.Min?.ToString()??"";_scenarioHigh.Text=_state.ScenarioInput?.MaxText??c.Max?.ToString()??"";
            _scenarioKeyRelation.SelectedIndex=c.KeyRelation;_scenarioCouponRelation.SelectedIndex=c.CouponRelation;_scenarioFormat.SelectedIndex=c.Format;
            _scenarioPlayed.SelectedIndex=c.Played;_scenarioFavorite.IsChecked=c.Favorite;_scenarioUnspecified.IsChecked=c.UnspecifiedLevel;
            _scenarioLow.IsEnabled=_scenarioHigh.IsEnabled=!c.UnspecifiedLevel;
            var d=_state.CardInput; var f=d?.Values??_state.Conditions;
            _kind.SelectedIndex=d?.Kind??_state.Kind;_user.SelectedIndex=Math.Min(d?.User??_state.User,_user.Items.Count-1);
            _cardLow.Text=d?.MinText??f.Min?.ToString()??"";_cardHigh.Text=d?.MaxText??f.Max?.ToString()??"";
            _cardKey.Text=f.Keycode;_cardWork.Text=f.Work;_cardPhysical.SelectedIndex=f.Physical+1;_cardMental.SelectedIndex=f.Mental>=0?f.Mental:5-f.Mental;
            _cardTarget.SelectedIndex=f.Target+1;_cardAll.IsChecked=f.All;_cardOwned.IsChecked=f.ExcludeOwned;
            _quickEffect.SelectedIndex=Math.Max(0,Array.FindIndex(EffectOptions,e=>e.Key==f.Motion));
            _personWork.Text=_state.PersonWork;_personCoupon.Text=_state.PersonCoupon;_personJoin.IsChecked=_state.PersonJoin;
            _search.Text=_state.Target==1?d?.Query??_state.Query:_state.Queries[_state.Target];
            _scenarioError.Visibility=_state.ScenarioInput is { } sd&&!sd.Values.UnspecifiedLevel&&!ReadRange(sd.MinText,sd.MaxText,out _,out _)?Visibility.Visible:Visibility.Collapsed;
            _cardError.Visibility=d is not null&&!ReadRange(d.MinText,d.MaxText,out _,out _)?Visibility.Visible:Visibility.Collapsed;
            _applied=_state.Target==1?_state.Query:_state.Queries[_state.Target];
            UpdateLevelVisibility();
        }
        finally{_syncInputs=previous;}
    }
    private void UpdateLevelVisibility()
    {
        if(_cardLevelField is not null)_cardLevelField.Visibility=_kind.SelectedIndex is 0 or 1?Visibility.Visible:Visibility.Collapsed;
        _scenarioLow.IsEnabled=_scenarioHigh.IsEnabled=_scenarioUnspecified.IsChecked!=true;
    }
    private void ApplyInputs(bool refresh=true)
    {
        if(_syncInputs||_switchingTarget||_composing)return;
        if(_state.Target==0)
        {
            UpdateLevelVisibility();
            bool unspecified=_scenarioUnspecified.IsChecked==true;
            var valid=ReadRange(_scenarioLow.Text,_scenarioHigh.Text,out uint? lo,out uint? hi)||unspecified;
            var draft=new ScenarioCriteria(Clean(_scenarioAll),Clean(_scenarioTitle),Clean(_scenarioAuthor),Clean(_scenarioTags),Clean(_scenarioDescription),
                Clean(_scenarioCard),Clean(_scenarioDialogue),Clean(_scenarioKey),Math.Max(0,_scenarioKeyRelation.SelectedIndex),Clean(_scenarioCoupon),Math.Max(0,_scenarioCouponRelation.SelectedIndex),
                unspecified?null:lo,unspecified?null:hi,unspecified,Math.Max(0,_scenarioFormat.SelectedIndex),Math.Max(0,_scenarioPlayed.SelectedIndex),_scenarioFavorite.IsChecked==true);
            _state.ScenarioInput=new(draft,_scenarioLow.Text,_scenarioHigh.Text);
            _scenarioError.Text=valid?"":"レベルの範囲を確認してください。直前の条件で表示中。";
            _scenarioError.Visibility=valid?Visibility.Collapsed:Visibility.Visible;UpdateDraftNotice();
            if(!valid)return;
            _state.Scenario=draft;
        }
        else if(_state.Target==1)
        {
            UpdateLevelVisibility();
            int kind=Math.Max(0,_kind.SelectedIndex),user=Math.Max(0,_user.SelectedIndex);
            bool hasLevel=kind is 0 or 1;
            if(!hasLevel){_syncInputs=true;_cardLow.Text=_cardHigh.Text="";_syncInputs=false;}
            var valid=ReadRange(_cardLow.Text,_cardHigh.Text,out var lo,out var hi)&&!(lo>int.MaxValue||hi>int.MaxValue);
            int m=Math.Max(0,_cardMental.SelectedIndex);if(m>5)m=5-m;
            var draft=new Filters(lo.HasValue&&lo<=int.MaxValue?(int)lo:null,hi.HasValue&&hi<=int.MaxValue?(int)hi:null,
                _cardPhysical.SelectedIndex-1,m,Clean(_cardKey),Clean(_cardWork),EffectOptions[Math.Max(0,_quickEffect.SelectedIndex)].Key,
                _cardTarget.SelectedIndex-1,_cardAll.IsChecked==true,_cardOwned.IsChecked==true);
            _state.CardInput=new(Clean(_search),kind,user,draft,_cardLow.Text,_cardHigh.Text);
            _cardError.Text=valid?"":"レベルの範囲を確認してください。直前の条件で表示中。";
            _cardError.Visibility=valid?Visibility.Collapsed:Visibility.Visible;UpdateDraftNotice();
            if(!valid)return;
            bool userChanged=_state.User!=user;
            _state.Conditions=draft;_state.Kind=kind;_state.User=user;_state.Query=_state.Queries[1]=_applied=Clean(_search);
            bool hasAptitude=(_sort.ItemsSource as IEnumerable<string>)?.Contains("適性順")==true;
            if(userChanged||hasAptitude!=(user>0))UpdateSortChoices(_sort.SelectedIndex);
        }
        else
        {
            _state.PersonWork=Clean(_personWork);_state.PersonCoupon=Clean(_personCoupon);_state.PersonJoin=_personJoin.IsChecked==true;
            _state.Queries[2]=_applied=Clean(_search);
        }
        if(refresh)Refresh();
    }
    private void PlaceConditionForm()
    {
        bool full=_state.Target!=0&&_conditionPage;
        bool show=_state.Target!=0&&(full||!_conditionsNeedPage);
        _cardForm.Visibility=show&&_state.Target==1?Visibility.Visible:Visibility.Collapsed;
        _personForm.Visibility=show&&_state.Target==2?Visibility.Visible:Visibility.Collapsed;
        _conditionHeading.Visibility=full?Visibility.Visible:Visibility.Collapsed;
        _conditionScroll.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        _conditionScroll.VerticalScrollMode=full?ScrollMode.Enabled:ScrollMode.Disabled;
        _conditionScroll.VerticalScrollBarVisibility=full?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
        _searchControls.RowDefinitions[1].Height=full?new GridLength(1,GridUnitType.Star):GridLength.Auto;
        _layoutRoot.RowDefinitions[1].Height=full?new GridLength(1,GridUnitType.Star):GridLength.Auto;
        _layoutRoot.RowDefinitions[2].Height=full?new GridLength(0):new GridLength(1,GridUnitType.Star);
        _panes.Visibility=full?Visibility.Collapsed:Visibility.Visible;
        _conditionFooter.Visibility=full?Visibility.Visible:Visibility.Collapsed;
        UpdateDraftNotice();
    }
    private void UpdateDraftNotice()
    {
        _scenarioDraftNotice.Visibility=_scenarioError.Visibility==Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
        _cardDraftNotice.Visibility=_state.Target==1&&_cardError.Visibility==Visibility.Visible&&_cardForm.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
    }
    private void OpenConditions()
    {
        if(_state.Target==0)
        {
            if(_scenarioCompact){_state.ScenarioShowResults=false;_reading=false;ArrangePanes();}
            QueueFocus(_scenarioAll);return;
        }
        if(!_conditionsNeedPage&&!_conditionPage)
        {
            if(_state.Target==1){_cardDetails.IsExpanded=!_cardDetails.IsExpanded;if(_cardDetails.IsExpanded)QueueFocus(_cardPhysical);}
            else QueueFocus(_personWork);
            return;
        }
        _conditionPage=true;_reading=false;ArrangePanes();QueueFocus(_state.Target==1?_kind:_personWork);
    }
    private void CloseConditions()
    {
        _timer.Stop();ApplyInputs();
        if(_state.Target==1&&!_basicNeedPage&&_conditionsNeedPage&&_cardDetails.IsExpanded)_cardDetails.IsExpanded=false;
        _conditionPage=false;_reading=false;ArrangePanes();QueueFocus(_filter.Visibility==Visibility.Visible?_filter:_search);
    }
    private void ShowScenarioResults()
    {
        _timer.Stop();ApplyInputs();_state.ConditionOffsets[0]=_scenarioScroll.VerticalOffset;_state.ScenarioShowResults=true;_reading=false;ArrangePanes();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{if(!_life.IsCancellationRequested)RestoreListFocus();});
    }
    private void OpenScenarioDetail()
    {
        if(_works.SelectedItem is not WorkResult)return;
        _state.ScenarioShowResults=true;_reading=true;ArrangePanes();ShowScenarioDetail();QueueFocus(_scenarioBackToList??_sourceAction);
    }
    private Button? _scenarioBackToList;
    private void QueueFocus(Control? control)
    {
        if(control is null)return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{if(!_life.IsCancellationRequested&&control.Visibility==Visibility.Visible)control.Focus(FocusState.Programmatic);});
    }
    private void SaveTabView()
    {
        _state.Views[_state.Target]=new(SelectedIdentity,_detail.VerticalOffset,ListOffset,_reading,_conditionPage,_detailExpanded,_revealedMatches.ToArray());
        if(_state.Target==0&&_scenarioPanel.Visibility==Visibility.Visible)_state.ConditionOffsets[0]=_scenarioScroll.VerticalOffset;
        else if(_state.Target!=0&&_conditionPage)_state.ConditionOffsets[_state.Target]=_conditionScroll.VerticalOffset;
    }
    private void RestoreConditionOffset()
    {
        int target=_state.Target;double offset=_state.ConditionOffsets[target];
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
        {
            if(_life.IsCancellationRequested||_state.Target!=target)return;
            var scroll=target==0?_scenarioScroll:_conditionScroll;
            if(scroll.Visibility==Visibility.Visible){scroll.UpdateLayout();scroll.ChangeView(null,offset,null,true);}
        });
    }
    private void RestoreTabView(string identity)
    {
        if(_pendingTabView is not { } view||view.Identity!=identity)return;
        _pendingTabView=null;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
        {
            if(_life.IsCancellationRequested||SelectedIdentity!=identity)return;
            _detail.UpdateLayout();_detail.ChangeView(null,view.DetailOffset,null,true);
            if(view.ListOffset is double offset)
            {
                if(_listPanel.Visibility==Visibility.Visible)CurrentList.FindDescendant<ScrollViewer>()?.ChangeView(null,offset,null,true);
                else _returnListOffset=offset;
            }
        });
    }
    private void UpdateConditionCounts(int count,bool loading)
    {
        string unit=_state.Target==0?"作品":_state.Target==1?"枚":"人";
        string caption=(loading?"暫定 ":"")+count+unit+"を表示";
        _conditionDone.Content=caption;_scenarioResults.Content=caption;
    }

    private static string ScenarioFieldText(WorkResult result,string field)
    {
        var w=result.Work;
        return field switch
        {
            "title"=>w.Name,"author"=>w.Author??"","tags"=>string.Join("\n",result.Bookmark.Tags??[]),"description"=>w.Description??"",
            "cards"=>string.Join("\n",new[]{"skill","item","beast"}.Select(k=>result.Fields.GetValueOrDefault(k)??"")),
            _=>result.Relations.GetValueOrDefault(field)??result.Fields.GetValueOrDefault(field)??""
        };
    }
    private static bool PartMatches(string data,string query)=>query.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).All(word=>data.Contains(word,StringComparison.CurrentCultureIgnoreCase));
    private static bool ExactMatches(string data,string query)=>data.Split('\n').Any(s=>s.Trim()==query);
    private static ScenarioMatch[]? MatchScenario(WorkResult work,ScenarioCriteria c)
    {
        var w=work.Work;
        if(c.Format>0&&w.Format!=FormatLabels[c.Format]||c.Favorite&&!work.Bookmark.Favorite||
            c.Played>0&&(c.Played==1)!=work.Bookmark.LastPlayed.HasValue||c.UnspecifiedLevel&&w.Level is not null||
            !c.UnspecifiedLevel&&c.Min.HasValue&&!(w.LevelMax is uint max&&max>=c.Min)||
            !c.UnspecifiedLevel&&c.Max.HasValue&&!(w.LevelMin is uint min&&min<=c.Max))return null;
        var hits=new List<ScenarioMatch>();
        if(c.All.Length>0)
        {
            var words=c.All.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            var fields=new (string Label,string Value)[]{("作品名",w.Name),("作者",w.Author??""),("タグ",ScenarioFieldText(work,"tags")),("貼紙の解説",w.Description??"")};
            var allFields = fields.Concat(work.Fields.Select(x => (Label: x.Key switch
            {
                "skill" or "item" or "beast" => "収録カード名", "coupon" => "称号",
                "keycode" => "キーコード", "dialogue" => "会話・選択肢", _ => "作品内の記述"
            }, Value: x.Value))).ToArray();
            bool Contains(string data, string word) => data.Contains(word, StringComparison.CurrentCultureIgnoreCase);
            if (!words.All(word => allFields.Any(f => Contains(f.Value, word)))) return null;
            // Keep evidence separate so revealing dialogue does not disclose other matches.
            foreach (var group in allFields.Where(f => words.Any(word => Contains(f.Value, word))).GroupBy(f => f.Label))
            {
                var evidence = group.Count() == 1 ? group.First().Value : string.Join("\n", group.Select(f => f.Value));
                hits.Add(new("全体検索・" + group.Key, evidence, c.All));
            }
        }
        bool Add(string query,string field,string label,bool exact=false,bool evidence=false)
        {
            if(query.Length==0)return true;var data=ScenarioFieldText(work,field);
            if(!(exact?ExactMatches(data,query):PartMatches(data,query)))return false;
            hits.Add(new(label+(exact?"："+query:""),evidence?data:null,query,exact));return true;
        }
        if(!Add(c.Title,"title","作品名")||!Add(c.Author,"author","作者")||!Add(c.Tags,"tags","タグ")||!Add(c.Description,"description","貼紙の解説")||
            !Add(c.Card,"cards","収録カード名",evidence:true)||!Add(c.Dialogue,"dialogue","会話・選択肢",evidence:true)||
            !Add(c.Keycode,KeyFields[c.KeyRelation],"キーコード・"+KeyRelations[c.KeyRelation],true,true)||
            !Add(c.Coupon,CouponFields[c.CouponRelation],"称号・"+CouponRelations[c.CouponRelation],true,true))return null;
        if(c.Min.HasValue||c.Max.HasValue)hits.Add(new("対象レベル"));if(c.UnspecifiedLevel)hits.Add(new("レベル未設定"));
        if(c.Format>0)hits.Add(new(FormatLabels[c.Format]));if(c.Played>0)hits.Add(new(PlayedLabels[c.Played]));if(c.Favorite)hits.Add(new("お気に入り"));
        return hits.ToArray();
    }
}
