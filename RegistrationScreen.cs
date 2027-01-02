using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record AdventurerDraft(string Name, string Sex, string Age, string Aptitude,
    string[] Traits, string? Portrait, string? Race = null, JsonObject? Father = null, JsonObject? Mother = null);

internal sealed class RegistrationScreen : Grid
{
    private static readonly string[] Steps = ["基本情報", "素質", "特性"];
    private static readonly string[] DefaultSexes = ["男性", "女性"];
    private static readonly string[] DefaultAges = ["子供", "若者", "大人", "老人"];
    private static readonly string[] DefaultAgeFolders = ["CHD", "YNG", "ADT", "OLD"];
    private static readonly string[][] Names =
    [
        ["アルノ", "エルン", "カイ", "セオ", "ベルン", "リュカ", "レオン", "ロアン"],
        ["アニカ", "エルナ", "コレット", "セリア", "ノア", "フィーア", "ミラ", "ローネ"]
    ];
    private static readonly (string Name, string Description)[] DefaultAptitudes =
    [
        ("標準型", "能力に大きな偏りがなく、意志が強い。"),
        ("万能型", "さまざまな場面に柔軟に対応できる。"),
        ("勇将型", "攻めにも守りにも強く、前線を支えられる。"),
        ("豪傑型", "腕力と頑丈さを生かし、力押しを得意とする。"),
        ("知将型", "知識と冷静な判断で仲間を支える。"),
        ("策士型", "鋭い知性を頼りに、策を練って切り抜ける。")
    ];
    private static readonly (string Left, string? Right)[] DefaultTraits =
    [
        ("秀麗", "醜悪"), ("高貴の出", "下賎の出"), ("都会育ち", "田舎育ち"), ("裕福", "貧乏"),
        ("厚き信仰", "不心得者"), ("誠実", "不実"), ("冷静沈着", "猪突猛進"), ("貪欲", "無欲"),
        ("献身的", "利己的"), ("秩序派", "混沌派"), ("進取派", "保守派"), ("神経質", "鈍感"),
        ("好奇心旺盛", "無頓着"), ("過激", "穏健"), ("楽観的", "悲観的"), ("勤勉", "遊び人"),
        ("陽気", "内気"), ("派手", "地味"), ("高慢", "謙虚"), ("上品", "粗野"),
        ("武骨", "繊細"), ("硬派", "軟派"), ("お人好し", "ひねくれ者"), ("名誉こそ命", "愛に生きる")
    ];

    private static string PortraitDirectory => DataFolders.Current.Portraits;
    private static string ClassicPortraitDirectory => Path.Combine(AppContext.BaseDirectory, "ClassicTitle", "Face");

    internal FrameworkElement NotificationFooter { get; }
    private readonly string[] Sexes;
    private readonly string[] Ages;
    private readonly string[] AgeFolders;
    private readonly string[] SexFolders;
    private readonly string[] Races;
    private readonly (string Name, string Description)[] Aptitudes;
    private readonly (string Left, string? Right)[] Traits;
    private readonly SkinDefinition? _skin;
    private readonly SkinParents? _parents;
    private SkinParent? _father, _mother;
    private int _race;
    private readonly Func<AdventurerDraft, Task> _register;
    private readonly CenteredEntry _nameBox = new() { MaxLength = 80 };
    private readonly TextBlock _error = Text("", 17, ErrorText, role: FontRole.Status);
    private readonly Grid _steps = new() { ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left,
        MaxWidth = 75 + UiFonts.Size(FontRole.Tab, 200) };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ScrollViewer _compactScroll = new() { HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _portraitActions = new() { Orientation = Orientation.Horizontal, Spacing = 5 };
    private Border? _compactPortraitJump;
    private FrameworkElement? _portraitPreview;
    private bool _wideLayout;
    private readonly StackPanel _previewPortraitActions = new() { HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 15, 0, 0) };
    private readonly Grid _portraitHost = new() { Width = 110, Height = 123 };
    private readonly TextBlock _previewName = Text("", 28, display: true, role: FontRole.ProfileName);
    private readonly TextBlock _previewProfile = new()
    {
        Language = "ja-JP",
        FontFamily = UiFonts.For(FontRole.ProfileDetail),
        FontSize = UiFonts.Size(FontRole.ProfileDetail, NoteSize),
        FontWeight = FontWeights.Normal,
        Foreground = Muted,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center
    };
    private readonly TextBlock _previewTraits = Text("", 18, role: FontRole.ProfileDetail);
    private readonly StackPanel _previewDetails;
    private readonly Button _previousPortrait;
    private readonly Button _nextPortrait;
    private readonly Button _clearPortrait;
    private readonly Button _portraitList;
    private readonly Button _pickPortrait;
    private readonly Button _back;
    private readonly Button _next;
    private readonly Button _cancel;
    private readonly string?[] _traits;
    private readonly FrameworkElement?[] _pages = new FrameworkElement?[Steps.Length];
    private List<string> _portraits = [];
    private int _step;
    private int _sex;
    private int _age = 1;
    private int _aptitude;
    private string? _portrait;
    private bool _saving;

    internal RegistrationScreen(Action cancel, Func<AdventurerDraft, Task> register, FrameworkElement statusBar,
        SkinDefinition? skin = null, SkinParents? parents = null)
    {
        _skin = skin?.RegistrationAvailable == true ? skin : null;
        _parents = _skin is null ? null : parents;
        Sexes = _skin?.Sexes.Select(s => s.Name).ToArray() ?? DefaultSexes;
        SexFolders = _skin?.Sexes.Select(s => s.SubName).ToArray() ?? ["Male", "Female"];
        Ages = _skin?.Periods.Select(p => p.Name).ToArray() ?? DefaultAges;
        AgeFolders = _skin?.Periods.Select(p => p.Abbr).ToArray() ?? DefaultAgeFolders;
        Races = _skin?.Races ?? [];
        Aptitudes = _skin?.Natures.Where(n => !n.Special).Select(n => (n.Name, n.Description)).ToArray() ?? DefaultAptitudes;
        Traits = _skin?.Makings.Chunk(2).Select(t => (t[0].Name, t.Length == 2 ? t[1].Name : null)).ToArray() ?? DefaultTraits;
        _traits = new string?[Traits.Length];
        _age = _skin is null ? 1 : Math.Max(0, Array.FindIndex(_skin.Periods, p => p.FirstSelect));
        _register = register;
        _previousPortrait = StepIconButton(false, "前の顔画像", () => ChangePortrait(-1));
        _nextPortrait = StepIconButton(true, "次の顔画像", () => ChangePortrait(1));
        _clearPortrait = CompactIconButton(Symbol.Cancel, "顔画像を解除", () => SetPortrait(null));
        _portraitList = LabeledIcon(Symbol.ViewAll, "一覧", "顔画像の一覧");
        _portraitList.Click += (_, _) => ShowPortraitList(_portraitList);
        _pickPortrait = LabeledIcon(Symbol.Folder, "参照", "画像を選ぶ…");
        _portraitActions.Children.Add(_portraitList);
        _portraitActions.Children.Add(_pickPortrait);
        _previewPortraitActions.Children.Add(_portraitActions);
        _pickPortrait.Click += async (_, _) => await PickPortraitAsync();
        _previewDetails = Stack(5, _previewProfile, Stack(0, FieldLabel("特性"), _previewTraits));
        _cancel = Button("中止", ButtonRole.Subtle, cancel);
        _back = CompactIconButton(Symbol.Back, "前のステップに戻る", () => ShowStep(_step - 1));
        _next = Button("次へ", ButtonRole.Primary);
        _next.MinWidth = 88;
        _next.Click += async (_, _) =>
        {
            if (_step < Steps.Length - 1) ShowStep(_step + 1);
            else await RegisterAsync();
        };
        AutomationProperties.SetName(_nameBox, "名前");
        _nameBox.TextChanged += (_, _) => { UpdatePreview(); UpdateActions(); };
        StyleEntry(_nameBox, 22);
        FormSizing.Entry(_nameBox,"長い冒険者の名前を入力する");
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);

        for (int i = 0; i < Steps.Length; i++)
            _steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? 1.75 : 1, GridUnitType.Star) });
        var heading = Heading("冒険者の登録", PageTitleSize);
        heading.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(heading, "冒険者の登録");
        var header = Columns(new GridLength(1, GridUnitType.Star), 10);
        header.RowSpacing = 4;
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        header.ColumnDefinitions[0].Width = GridLength.Auto;
        Add(header, heading, 0, 0);
        Add(header, _steps, 0, 1);
        header.SizeChanged += (_, args) =>
        {
            bool stacked = args.NewSize.Width < heading.DesiredSize.Width + Math.Max(185, UiFonts.Size(FontRole.Tab, 185));
            Grid.SetColumnSpan(heading, stacked ? 2 : 1);
            Grid.SetRow(_steps, stacked ? 1 : 0);
            Grid.SetColumn(_steps, stacked ? 0 : 1);
            Grid.SetColumnSpan(_steps, stacked ? 2 : 1);
        };
        header.Margin = new Thickness(0, 0, 0, 9);
        var actions = new Grid();
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _cancel.Margin = new Thickness(0, 0, 28, 0);
        Add(actions, _back, 0, 0);
        Add(actions, _cancel, 0, 2);
        Add(actions, _next, 0, 3);
        var page = new Grid();
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition());
        Add(page, header, 0, 0);
        Add(page, _scroll, 1, 0);

        var panes = new Grid();
        panes.RowDefinitions.Add(new RowDefinition());
        panes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panes.ColumnDefinitions.Add(new ColumnDefinition());
        panes.ColumnDefinitions.Add(new ColumnDefinition());
        var writingPage = Page(page);
        _portraitPreview = BuildPreview();
        var reader = new ScrollViewer { Content = _portraitPreview, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var cardPage = Page(reader, right: true);
        writingPage.QuietFrame(); cardPage.QuietFrame();
        var footer = Footer(Stack(6, _error, actions));
        NotificationFooter = footer;
        Add(panes, writingPage, 0, 0);
        Add(panes, cardPage, 0, 1);
        _compactScroll.Content = panes;
        var spread = new Grid();
        spread.RowDefinitions.Add(new RowDefinition());
        spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Add(spread, _compactScroll, 0, 0);
        Add(spread, footer, 1, 0);
        bool? wide = null;
        double splitWidth = 700 + Math.Max(0, UiFonts.Size(FontRole.Button, 170) - 170);
        spread.SizeChanged += (_, args) =>
        {
            bool showSpread = ResponsiveLayout.CanSplit(this, args.NewSize.Width, splitWidth - 300, 300);
            if (showSpread == wide) return;
            wide = showSpread;
            _wideLayout = showSpread;
            if (_compactPortraitJump is not null)
                _compactPortraitJump.Visibility = showSpread ? Visibility.Collapsed : Visibility.Visible;
            cardPage.SetGutter(stacked: !showSpread);
            panes.ColumnDefinitions[0].Width = new GridLength(showSpread ? 1.24 : 1, GridUnitType.Star);
            panes.ColumnDefinitions[1].Width = showSpread ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            panes.RowDefinitions[0].Height = showSpread ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            _compactScroll.VerticalScrollMode = showSpread ? ScrollMode.Disabled : ScrollMode.Enabled;
            _compactScroll.VerticalScrollBarVisibility = showSpread ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            _scroll.VerticalScrollMode = reader.VerticalScrollMode = showSpread ? ScrollMode.Enabled : ScrollMode.Disabled;
            _scroll.VerticalScrollBarVisibility = reader.VerticalScrollBarVisibility =
                showSpread ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            Grid.SetColumn(cardPage, showSpread ? 1 : 0);
            Grid.SetRow(cardPage, showSpread ? 0 : 1);
        };
        Children.Add(new PageViewport(Cover(spread, width: 1440, height: double.PositiveInfinity), statusBar));
        ReloadPortraits();
        SetPortrait(null);
        if (_portraits.FirstOrDefault() is { } first) _ = ChoosePortraitAsync(first);
        ShowStep(0);
    }

    private void ShowStep(int step)
    {
        _step = step;
        _steps.Children.Clear();
        for (int i = 0; i < Steps.Length; i++)
        {
            var label = Text(Steps[i], 15, Ink, role: FontRole.Tab);
            label.TextAlignment = TextAlignment.Center;
            label.CharacterSpacing = 30;
            label.FontWeight = FontWeights.SemiBold;
            Add(_steps, new Border { Child = label, BorderBrush = i == step ? SelectionOutline : Edge,
                Background = i == step ? Selection : null, BorderThickness = new Thickness(0, 0, 0, 2),
                Padding = new Thickness(5, 5, 5, 4) }, 0, i);
        }
        var content = _pages[step] ??= step switch { 0 => BasicInformation(), 1 => AptitudePage(), _ => TraitPage() };
        content.Margin = new Thickness(0, 0, 10, 4);
        _scroll.Content = content;
        _scroll.ChangeView(null, 0, null, true);
        _compactScroll.ChangeView(null, 0, null, true);
        _previousPortrait.Visibility = _nextPortrait.Visibility = _clearPortrait.Visibility = _portraitList.Visibility = _pickPortrait.Visibility =
            step == 0 ? Visibility.Visible : Visibility.Collapsed;
        _previewDetails.Visibility = step == 0 ? Visibility.Collapsed : Visibility.Visible;
        _error.Text = "";
        UpdateActions();
    }

    private FrameworkElement BasicInformation()
    {
        var nameRow = Columns(GridLength.Auto, 8);
        nameRow.ColumnDefinitions[0].MaxWidth=_nameBox.MaxWidth;
        Add(nameRow, _nameBox, 0, 0);
        var randomize = IconButton(Dice(), "名前を自動で選ぶ", () =>
        {
            var alternatives = NameCandidates().Where(name => name != _nameBox.Text).ToArray();
            if (alternatives.Length > 0) _nameBox.Text = alternatives[Random.Shared.Next(alternatives.Length)];
        });
        randomize.VerticalAlignment = VerticalAlignment.Center;
        Add(nameRow, randomize, 0, 1);
        var age = Options("年代", Ages.Select(name => Option(name)), _age,
            index => { _age = index; RefreshPortraitForProfile(); });
        var sex = Options("性別", Sexes.Select(name => Option(name)), _sex,
            index => { _sex = index; RefreshPortraitForProfile(); });
        var jump = Button("顔画像の選択・プレビュー ↓", ButtonRole.Standard, () =>
        {
            // Bring the complete preview into view before choosing, not only the picker button.
            (_portraitList.IsEnabled ? _portraitList : _pickPortrait).Focus(FocusState.Programmatic);
            _portraitPreview?.StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = false,
                VerticalAlignmentRatio = 1
            });
        });
        jump.HorizontalAlignment = HorizontalAlignment.Left;
        _compactPortraitJump = IdentityRow("顔画像", jump);
        _compactPortraitJump.Visibility = _wideLayout ? Visibility.Collapsed : Visibility.Visible;
        var fields = Stack(2, IdentityRow("名前（必須）", nameRow), _compactPortraitJump, IdentityRow("性別", sex), IdentityRow("年代", age));
        if (Races.Length > 0)
        {
            var races = Races.Append("未指定").ToArray();
            var list = new ComboBox { ItemsSource = races, SelectedIndex = _race, HorizontalAlignment = HorizontalAlignment.Stretch };
            FormSizing.Selector(list,races,"長い種族名を指定する");
            AutomationProperties.SetName(list, "種族");
            list.SelectionChanged += (_, _) => { if (list.SelectedIndex >= 0) { _race = list.SelectedIndex; UpdatePreview(); } };
            fields.Children.Add(IdentityRow("種族", list));
        }
        if (_parents is { } parents && (parents.Fathers.Length > 0 || parents.Mothers.Length > 0))
        {
            void AddParent(string caption, SkinParent[] candidates, Action<SkinParent?> set)
            {
                if (candidates.Length == 0) return;
                var list = new ComboBox { ItemsSource = new[] { "親なし" }.Concat(candidates.Select(p => p.Label)).ToArray(),
                    SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
                FormSizing.Selector(list,variableExample:"長い冒険者の名前と能力・特性を指定する");
                AutomationProperties.SetName(list, caption);
                list.SelectionChanged += (_, _) => set(list.SelectedIndex > 0 ? candidates[list.SelectedIndex - 1] : null);
                fields.Children.Add(IdentityRow(caption, list));
            }
            AddParent("父親", parents.Fathers, parent => _father = parent);
            AddParent("母親", parents.Mothers, parent => _mother = parent);
            fields.Children.Add(Text("親を選ぶとEPを消費し、遺伝によって特殊型になる場合があります。同じ親を両方に選んだ場合は1回分の消費です。", 15, Muted, role: FontRole.Status));
        }
        return fields;
    }

    private static Border IdentityRow(string label, FrameworkElement entry)
    {
        entry=FormSizing.LeftField(entry);
        var row = new Grid { ColumnSpacing = 10 };
        var caption = Text(label, 18, role: FontRole.FieldLabel);
        caption.FontWeight = FontWeights.SemiBold;
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double labelWidth = Math.Max(Math.Max(58, UiFonts.Size(FontRole.FieldLabel, 58)), caption.DesiredSize.Width + 4);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Add(row, caption, 0, 0);
        Add(row, entry, 0, 1);
        row.SizeChanged += (_, args) =>
        {
            bool compact = args.NewSize.Width < labelWidth + 230;
            Grid.SetColumnSpan(caption, compact ? 2 : 1);
            Grid.SetColumn(entry, compact ? 0 : 1);
            Grid.SetColumnSpan(entry, compact ? 2 : 1);
            Grid.SetRow(entry, compact ? 1 : 0);
            row.RowSpacing = compact ? 4 : 0;
        };
        return new Border
        {
            Child = row, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 5, 0, 5)
        };
    }

    private FrameworkElement AptitudePage() =>
        Options("素質", Aptitudes.Select(a => Option(a.Name, a.Description)), _aptitude,
            index => { _aptitude = index; UpdatePreview(); }, descriptions: true);

    private FrameworkElement TraitPage()
    {
        // A second click clears a trait, so these pairs must allow no selection.
        var pairs = new CommunityToolkit.WinUI.Controls.UniformGrid { Columns = 1, ColumnSpacing = 8 };
        pairs.SizeChanged += (_, args) => pairs.Columns = args.NewSize.Width >= 385 ? 2 : 1;
        for (int index = 0; index < Traits.Length; index++)
        {
            int group = index;
            var pair = Traits[index];
            var left = TraitButton(pair.Left);
            var right = pair.Right is null ? null : TraitButton(pair.Right);
            left.IsChecked = _traits[index] == pair.Left;
            if (right is not null) right.IsChecked = _traits[index] == pair.Right;
            void Choose(string name)
            {
                _traits[group] = _traits[group] == name ? null : name;
                left.IsChecked = _traits[group] == pair.Left;
                if (right is not null) right.IsChecked = _traits[group] == pair.Right;
                UpdatePreview();
            }
            left.Click += (_, _) => Choose(pair.Left);
            if (right is not null && pair.Right is { } rightName) right.Click += (_, _) => Choose(rightName);
            var buttons = Columns(new GridLength(1, GridUnitType.Star), 3);
            Add(buttons, left, 0, 0);
            if (right is not null) Add(buttons, right, 0, 1);
            var frame = new Border { Child = buttons, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1) };
            pairs.Children.Add(frame);
        }
        return pairs;
    }

    private FrameworkElement BuildPreview()
    {
        _previewName.TextWrapping = TextWrapping.NoWrap;
        _previewName.TextTrimming = TextTrimming.CharacterEllipsis;
        _previewProfile.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetAutomationId(_previewName, "PreviewName");
        AutomationProperties.SetAutomationId(_previewProfile, "PreviewProfile");
        AutomationProperties.SetAutomationId(_previewTraits, "PreviewTraits");

        var controls = new Grid { ColumnSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < 3; i++)
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Add(controls, _previousPortrait, 0, 0);
        Add(controls, PortraitFrame(_portraitHost), 0, 1);
        Add(controls, _nextPortrait, 0, 2);
        _clearPortrait.VerticalAlignment = VerticalAlignment.Top;
        Add(controls, _clearPortrait, 0, 2);
        return ProfileCard(_previewName, Stack(5, controls, _previewPortraitActions), _previewDetails);
    }

    private static Button LabeledIcon(Symbol symbol, string label, string name, Action? action = null)
    {
        var button = Button(label, ButtonRole.Standard, action, accessibleName: name);
        var glyph = ActionGlyph(symbol);
        glyph.VerticalAlignment = VerticalAlignment.Center;
        // The icon typeface sits below the optical center of the Japanese label.
        glyph.RenderTransform = new TranslateTransform { Y = -3 };
        var content = Stack(5, glyph, Text(label, 15, role: FontRole.Button));
        content.Orientation = Orientation.Horizontal;
        button.Content = content;
        return button;
    }

    private static Border Dice()
    {
        var pips = new Grid();
        for (int i = 0; i < 3; i++)
        {
            pips.RowDefinitions.Add(new RowDefinition());
            pips.ColumnDefinitions.Add(new ColumnDefinition());
        }
        foreach (var (row, column) in new[] { (0, 0), (0, 2), (1, 1), (2, 0), (2, 2) })
            Add(pips, new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 3, Height = 3, Fill = Ink }, row, column);
        return new Border { Child = pips, BorderBrush = Ink, BorderThickness = new Thickness(1.5),
            Padding = new Thickness(2), CornerRadius = new CornerRadius(3), Width = 20, Height = 20 };
    }

    private void UpdatePreview()
    {
        string name = _nameBox.Text.Trim();
        _previewName.Text = name.Length == 0 ? "名前未記入" : name;
        _previewProfile.Text = $"{Sexes[_sex]}　{Ages[_age]}　{Aptitudes[_aptitude].Name}";
        if (_race < Races.Length) _previewProfile.Text += $"　{Races[_race]}";
        _previewTraits.Text = string.Join("、", _traits.OfType<string>());
        if (_previewTraits.Text.Length == 0) _previewTraits.Text = "なし";
    }

    private void UpdateActions()
    {
        _back.Visibility = _step == 0 ? Visibility.Collapsed : Visibility.Visible;
        _next.Content = _step < Steps.Length - 1 ? "次へ" : "登録";
        _next.IsEnabled = !_saving && !_portraitLoading && !string.IsNullOrWhiteSpace(_nameBox.Text);
        _back.IsEnabled = !_saving;
        _cancel.IsEnabled = !_saving;
        _error.Visibility = _error.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RegisterAsync()
    {
        ++_portraitSelection;
        _saving = true;
        _scroll.IsEnabled = false;
        _error.Text = "";
        UpdateActions();
        try
        {
            string? selectedPortrait = _portrait;
            if (selectedPortrait is not null) _ = await LoadPortraitAsync(selectedPortrait);
            string? portrait = selectedPortrait is null ? null : await SavePortraitAsync(selectedPortrait);
            await _register(new AdventurerDraft(_nameBox.Text.Trim(), Sexes[_sex], Ages[_age],
                Aptitudes[_aptitude].Name, _traits.OfType<string>().ToArray(), portrait,
                _race < Races.Length ? Races[_race] : null, _father?.Reference, _mother?.Reference));
        }
        catch (Exception exception)
        {
            NotificationHost.Report(this, L.Format("Error.Register", ErrorMessages.Describe(exception)), InfoBarSeverity.Error, error: exception);
        }
        finally
        {
            _saving = false;
            _scroll.IsEnabled = true;
            UpdateActions();
        }
    }

    private static async Task<string> SavePortraitAsync(string path)
    {
        string relative = Path.GetRelativePath(ClassicPortraitDirectory, path);
        string[] parts = relative.Split(Path.DirectorySeparatorChar);
        if (parts.Length == 2 && parts[0] != ".." && !Path.IsPathRooted(relative))
            return $"classic/{parts[0]}/{parts[1]}";
        var bytes = await File.ReadAllBytesAsync(path);
        string name = Convert.ToHexString(SHA256.HashData(bytes)) + Path.GetExtension(path).ToLowerInvariant();
        string destination = Path.Combine(PortraitDirectory, name);
        Directory.CreateDirectory(PortraitDirectory);
        if (!File.Exists(destination))
        {
            string temporary = Path.Combine(PortraitDirectory, $"{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes);
                File.Move(temporary, destination, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        return name;
    }

    private void ReloadPortraits()
    {
        var sex = SexFolders[_sex];
        var age = AgeFolders[_age];
        // Skin assets are optional; do not let XML folder labels escape their root.
        var folders = _skin is null ? new[] { $"{sex}-{age}", "Common" }
            : new[] { $"{sex}-{age}", sex, $"Common-{age}", "Common" };
        var roots = _skin is null ? new[] { PortraitDirectory, ClassicPortraitDirectory }
            : new[] { SkinFolder("Face"), PortraitDirectory }.OfType<string>().ToArray();
        _portraits = roots.SelectMany(root => folders.Where(SafeComponent).Select(folder => Path.Combine(root, folder)))
            .Where(SafeDirectory)
            .SelectMany(Directory.EnumerateFiles)
            .Where(SafeFile)
            .Where(path => IsPortraitExtension(Path.GetExtension(path)))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool SafeComponent(string name) => !string.IsNullOrWhiteSpace(name)
        && name != "." && name != ".." && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static bool SafeDirectory(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false;
            for (var d = new DirectoryInfo(path); d is not null; d = d.Parent)
                if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool SafeFile(string path)
    {
        try { return File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)
                && new FileInfo(path).Length <= 16 * 1024 * 1024; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private string? SkinFolder(string folder)
    {
        if (_skin is null || !SafeComponent(_skin.Id)) return null;
        string path = Path.Combine(DataFolders.Current.Skins, _skin.Id, folder);
        return SafeDirectory(path) ? path : null;
    }

    private string[] NameCandidates()
    {
        if (_skin is null) return Names[_sex];
        var folder = SkinFolder("Name");
        var files = new[] { "CommonNames.txt", SexFolders[_sex] + "Names.txt" }.Where(SafeComponent).ToArray();
        var names = new HashSet<string>(StringComparer.Ordinal);
        void Read(string path)
        {
            if (!SafeFile(path) || new FileInfo(path).Length > 1024 * 1024) return;
            byte[] bytes = File.ReadAllBytes(path);
            string text;
            try { text = new System.Text.UTF8Encoding(false, true).GetString(bytes); }
            catch (System.Text.DecoderFallbackException)
            {
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                text = System.Text.Encoding.GetEncoding(932).GetString(bytes);
            }
            foreach (var line in text.TrimStart('\ufeff').Split('\n'))
            {
                string value = line.Trim();
                if (value.Length is > 0 and <= 80 && !value.StartsWith('#')) names.Add(value);
            }
        }
        if (folder is not null)
            foreach (string name in files) Read(Path.Combine(folder, name));
        if (names.Count == 0 && Path.GetDirectoryName(DataFolders.Current.Skins) is { } parent)
        {
            string examples = Path.Combine(parent, "SkinBase", "Name", "Example");
            if (SafeDirectory(examples))
                foreach (string path in Directory.EnumerateFiles(examples).Take(512))
                {
                    string stem = Path.GetFileNameWithoutExtension(path);
                    foreach (string name in files)
                    {
                        string prefix = Path.GetFileNameWithoutExtension(name) + "_";
                        if (stem.StartsWith(prefix, StringComparison.Ordinal)
                            && stem[prefix.Length..].Split('+').Contains(_skin.Type, StringComparer.OrdinalIgnoreCase))
                        { Read(path); break; }
                    }
                }
        }
        return names.ToArray();
    }

    private static bool IsPortraitExtension(string extension) =>
        extension.ToLowerInvariant() is ".png" or ".bmp" or ".jpg" or ".jpeg";

    private void RefreshPortraitForProfile()
    {
        bool selectedFromCatalog = _portrait is null || _portraits.Contains(_portrait);
        ReloadPortraits();
        if (!selectedFromCatalog) return;
        if (_portraits.FirstOrDefault() is { } first) _ = ChoosePortraitAsync(first);
        else SetPortrait(null);
    }

    private void ChangePortrait(int direction)
    {
        if (_portraits.Count == 0) return;
        int index = _portrait is null ? -1 : _portraits.IndexOf(_portrait);
        int next = index < 0 ? (direction < 0 ? _portraits.Count - 1 : 0)
            : (index + direction + _portraits.Count) % _portraits.Count;
        _ = ChoosePortraitAsync(_portraits[next]);
    }

    private int _portraitSelection;
    private bool _portraitLoading;

    // Validate catalog choices as well as file-picker choices. Only the latest
    // completed request can replace the previous preview/selection.
    private async Task ChoosePortraitAsync(string path)
    {
        int request = ++_portraitSelection;
        _portraitLoading = true;
        UpdateActions();
        try
        {
            var image = await LoadPortraitAsync(path);
            if (request != _portraitSelection) return;
            SetPortrait(path, image);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            if (request != _portraitSelection) return;
            _error.Text = "顔画像を読み込めませんでした。PNG、BMP、JPEGの画像を選んでください。";
        }
        _portraitLoading = false;
        UpdateActions();
    }

    private void SetPortrait(string? path, ImageSource? decoded = null)
    {
        ++_portraitSelection;
        _portraitLoading = false;
        _error.Text = "";
        _portrait = path;
        _portraitHost.Children.Clear();
        _portraitHost.Children.Add(decoded is null ? PortraitPicture(path) : new Image { Source = decoded, Stretch = Stretch.Uniform });
        AutomationProperties.SetName(_portraitHost, path is null ? "顔画像未設定" : "顔画像設定済み");
        bool canChange = _portraits.Count > 1 || (_portraits.Count == 1 && !_portraits.Contains(path ?? ""));
        _previousPortrait.IsEnabled = canChange;
        _nextPortrait.IsEnabled = canChange;
        _clearPortrait.IsEnabled = path is not null;
        _portraitList.IsEnabled = _portraits.Count > 0;
        UpdatePreview();
        UpdateActions();
    }

    private void ShowPortraitList(Button anchor)
    {
        int columns = Math.Clamp((int)((ActualWidth - 64) / 66), 2, 5);
        var pictures = new Grid { ColumnSpacing = 5, RowSpacing = 5 };
        var scroll = new ScrollViewer { Content = pictures, MaxHeight = Math.Max(120, Math.Min(350, ActualHeight - 86)),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled };
        var picker = new Flyout { Content = scroll };
        for (int column = 0; column < columns; column++)
            pictures.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int index = 0; index < _portraits.Count; index++)
        {
            string path = _portraits[index];
            string name = Path.GetFileNameWithoutExtension(path);
            var picture = PortraitPicture(path);
            picture.Width = 48;
            picture.Height = 56;
            picture.IsHitTestVisible = false;
            var button = Button(name, () => { picker.Hide(); _ = ChoosePortraitAsync(path); }, primary: path == _portrait, accessibleName: name);
            button.Content = picture;
            button.Padding = new Thickness(5);
            if (index % columns == 0) pictures.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Add(pictures, button, index / columns, index % columns);
        }
        picker.ShowAt(anchor);
    }

    private async Task PickPortraitAsync()
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker,
                Microsoft.UI.Win32Interop.GetWindowFromWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId));
            foreach (string extension in new[] { ".png", ".bmp", ".jpg", ".jpeg" }) picker.FileTypeFilter.Add(extension);
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            await ChoosePortraitAsync(file.Path);
        }
        catch (Exception)
        {
            _error.Text = "顔画像を読み込めませんでした。PNG、BMP、JPEGの画像を選んでください。";
        }
        UpdateActions();
    }

    internal static FrameworkElement PortraitPicture(string? portrait, Stretch stretch = Stretch.Uniform)
    {
        // The underlying card/frame supplies its own paper. No placeholder
        // or opaque rectangle should cover that texture, even during loading.
        var picture = new Grid();
        if (string.IsNullOrEmpty(portrait)) return picture;
        picture.Loaded += async (_, _) =>
        {
            try
            {
                var source = await LoadPortraitAsync(PortraitFile(portrait));
                picture.Children.Clear();
                picture.Children.Add(new Image { Source = source, Stretch = stretch });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not load a referenced portrait: {0}", error.Message);
            }
        };
        return picture;
    }

    internal static string PortraitFile(string portrait)
    {
        string[] parts = portrait.Split('/');
        return parts is ["classic", var folder, var file] && Path.GetFileName(folder) == folder && folder != ".."
            ? Path.Combine(ClassicPortraitDirectory, folder, Path.GetFileName(file))
            : Path.IsPathFullyQualified(portrait) ? portrait : Path.Combine(PortraitDirectory, Path.GetFileName(portrait));
    }

    private static async Task<ImageSource> LoadPortraitAsync(string path)
    {
        using var file = File.OpenRead(path);
        return await PortraitImages.ReadAsync(file);
    }

    private static Grid Options(string label, IEnumerable<RadioButton> items, int selected, Action<int> changed,
        bool descriptions = false)
    {
        var buttons = items.ToArray();
        var grid = descriptions ? AptitudeGrid(buttons) :
            new CommunityToolkit.WinUI.Controls.UniformGrid { Columns = 2, ColumnSpacing = 8, RowSpacing = 7 };
        AutomationProperties.SetName(grid, label);
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = buttons[i];
            grid.Children.Add(button);
            button.IsChecked = index == selected;
            button.Checked += (_, _) => changed(index);
        }
        return grid;
    }

    // Description lengths vary by skin. Keep each row only as tall as its longer description.
    private static Grid AptitudeGrid(RadioButton[] buttons)
    {
        var grid = Columns(new GridLength(0), 8);
        grid.RowSpacing = 3;
        int columns = 0;
        void Arrange(int count)
        {
            if (columns == count) return;
            columns = count;
            grid.ColumnDefinitions[1].Width = count == 2 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            grid.RowDefinitions.Clear();
            for (int i = 0; i < buttons.Length; i++)
            {
                if (i % count == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(buttons[i], i / count);
                Grid.SetColumn(buttons[i], i % count);
            }
        }
        Arrange(1);
        grid.SizeChanged += (_, args) => Arrange(args.NewSize.Width >= 375 ? 2 : 1);
        return grid;
    }

    // RadioButton handles mutual exclusion among siblings. Use the same paper surface as traits.
    private sealed class PaperRadioButton : RadioButton
    {
        internal PaperRadioButton()
        {
            Style = (Style)Application.Current.Resources["DefaultToggleButtonStyle"];
            ProtectedCursor = ClickableCursor.For(IsEnabled);
            IsEnabledChanged += (_, _) => ProtectedCursor = ClickableCursor.For(IsEnabled);
        }
    }

    private static RadioButton Option(string label, string? description = null)
    {
        var button = new PaperRadioButton();
        StyleChoice(button, label, description);
        return button;
    }

    private static ToggleButton TraitButton(string label)
    {
        var button = new PointerToggleButton();
        StyleChoice(button, label, null);
        return button;
    }

    private static Grid Columns(GridLength second, double spacing)
    {
        var grid = new Grid { ColumnSpacing = spacing };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = second });
        return grid;
    }

    private static void Add(Grid parent, FrameworkElement child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        parent.Children.Add(child);
    }

    private static void StyleChoice(ToggleButton button, string label, string? description)
    {
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.MinWidth = 0;
        button.MinHeight = 36;
        button.Padding = new Thickness(6, 3, 6, 3);
        button.CornerRadius = new CornerRadius(0);
        button.BorderThickness = new Thickness(0);
        button.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        button.UseSystemFocusVisuals = true;
        ApplyFocusPalette(button);
        var content = Columns(new GridLength(1, GridUnitType.Star), 6);
        content.ColumnDefinitions[0].Width = GridLength.Auto;
        var mark = Icon(Symbol.Accept);
        mark.Width = 20;
        mark.Foreground = AccentText;
        mark.Opacity = 0;
        button.Checked += (_, _) => mark.Opacity = 1;
        button.Unchecked += (_, _) => mark.Opacity = 0;
        var title = Text(label, 18, role: FontRole.Choice);
        title.FontWeight = FontWeights.SemiBold;
        Add(content, mark, 0, 0);
        Add(content, description is null ? title : Stack(3, title, Text(description, 16, Muted)), 0, 1);
        button.Content = content;
        AutomationProperties.SetName(button, label);
        if (description is not null) AutomationProperties.SetHelpText(button, description);
        button.Resources["ToggleButtonBackgroundPointerOver"] = PaperHover;
        button.Resources["ToggleButtonBackgroundPressed"] = PaperPressed;
        button.Resources["ToggleButtonBackgroundChecked"] = Selection;
        button.Resources["ToggleButtonBackgroundCheckedPointerOver"] = SelectionHover;
        button.Resources["ToggleButtonBackgroundCheckedPressed"] = SelectionPressed;
    }
}
