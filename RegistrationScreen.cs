using System.Security.Cryptography;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record AdventurerDraft(string Name, string Sex, string Age, string Aptitude,
    string[] Traits, string? Portrait);

internal sealed class RegistrationScreen : Grid
{
    private static readonly string[] Steps = ["基本情報", "素質", "特性"];
    private static readonly string[] Sexes = ["男性", "女性"];
    private static readonly string[] Ages = ["子供", "若者", "大人", "老人"];
    private static readonly string[] AgeFolders = ["CHD", "YNG", "ADT", "OLD"];
    private static readonly string[][] Names =
    [
        ["アルノ", "エルン", "カイ", "セオ", "ベルン", "リュカ", "レオン", "ロアン"],
        ["アニカ", "エルナ", "コレット", "セリア", "ノア", "フィーア", "ミラ", "ローネ"]
    ];
    private static readonly (string Name, string Description)[] Aptitudes =
    [
        ("標準型", "能力に大きな偏りがなく、意志が強い。"),
        ("万能型", "さまざまな場面に柔軟に対応できる。"),
        ("勇将型", "攻めにも守りにも強く、前線を支えられる。"),
        ("豪傑型", "腕力と頑丈さを生かし、力押しを得意とする。"),
        ("知将型", "知識と冷静な判断で仲間を支える。"),
        ("策士型", "鋭い知性を頼りに、策を練って切り抜ける。")
    ];
    private static readonly (string Left, string Right)[] Traits =
    [
        ("秀麗", "醜悪"), ("高貴の出", "下賎の出"), ("都会育ち", "田舎育ち"), ("裕福", "貧乏"),
        ("厚き信仰", "不心得者"), ("誠実", "不実"), ("冷静沈着", "猪突猛進"), ("貪欲", "無欲"),
        ("献身的", "利己的"), ("秩序派", "混沌派"), ("進取派", "保守派"), ("神経質", "鈍感"),
        ("好奇心旺盛", "無頓着"), ("過激", "穏健"), ("楽観的", "悲観的"), ("勤勉", "遊び人"),
        ("陽気", "内気"), ("派手", "地味"), ("高慢", "謙虚"), ("上品", "粗野"),
        ("武骨", "繊細"), ("硬派", "軟派"), ("お人好し", "ひねくれ者"), ("名誉こそ命", "愛に生きる")
    ];

    private static string PortraitDirectory => Path.GetFullPath(Path.Combine(EngineClient.InnDirectory, "..", "Portraits"));
    private static string ClassicPortraitDirectory => Path.Combine(AppContext.BaseDirectory, "ClassicTitle", "Face");

    private readonly Func<AdventurerDraft, Task> _register;
    private readonly TextBox _nameBox = new() { MaxLength = 80 };
    private readonly TextBlock _error = Text("", 17, ErrorText, role: FontRole.Status);
    private readonly Grid _steps = new() { ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left,
        MaxWidth = 75 + UiFonts.Size(FontRole.Tab, 200) };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ScrollViewer _compactScroll = new() { HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _portraitActions = new() { Orientation = Orientation.Horizontal, Spacing = 5 };
    private readonly StackPanel _compactPortraitActions = new();
    private readonly StackPanel _previewPortraitActions = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _portraitHost = new() { Width = 110, Height = 123 };
    private readonly TextBlock _previewName = Text("", 28, display: true, role: FontRole.ProfileName);
    private readonly TextBlock _previewProfile = Text("", 17, Muted, role: FontRole.ProfileDetail);
    private readonly TextBlock _previewAptitude = Text("", 21, AccentText, display: true, role: FontRole.ProfileAptitude);
    private readonly TextBlock _previewTraits = Text("", 18, role: FontRole.ProfileDetail);
    private readonly StackPanel _previewDetails;
    private readonly Button _previousPortrait;
    private readonly Button _nextPortrait;
    private readonly Button _clearPortrait;
    private readonly Button _portraitList;
    private readonly Button _compactPortraitList;
    private readonly Button _compactClearPortrait;
    private readonly Button _pickPortrait;
    private readonly Button _back;
    private readonly Button _next;
    private readonly Button _cancel;
    private readonly string?[] _traits = new string?[Traits.Length];
    private readonly FrameworkElement?[] _pages = new FrameworkElement?[Steps.Length];
    private List<string> _portraits = [];
    private int _step;
    private int _sex;
    private int _age = 1;
    private int _aptitude;
    private string? _portrait;
    private bool _saving;

    internal RegistrationScreen(Action cancel, Func<AdventurerDraft, Task> register, FrameworkElement statusBar)
    {
        _register = register;
        _previousPortrait = SquareIconButton("前の顔画像", ButtonRole.Subtle, () => ChangePortrait(-1));
        _nextPortrait = SquareIconButton("次の顔画像", ButtonRole.Subtle, () => ChangePortrait(1));
        _previousPortrait.Content = Chevron("\uE76B");
        _nextPortrait.Content = Chevron("\uE76C");
        _clearPortrait = CompactIconButton(Symbol.Cancel, "顔画像を解除", () => SetPortrait(null));
        _portraitList = LabeledIcon(Symbol.ViewAll, "一覧", "顔画像の一覧");
        _portraitList.Click += (_, _) => ShowPortraitList(_portraitList);
        _compactPortraitList = LabeledIcon(Symbol.ViewAll, "一覧", "顔画像の一覧");
        _compactPortraitList.Click += (_, _) => ShowPortraitList(_compactPortraitList);
        _compactClearPortrait = CompactIconButton(Symbol.Cancel, "顔画像を解除", () => SetPortrait(null));
        var compactPick = LabeledIcon(Symbol.Folder, "参照", "画像を選ぶ…");
        compactPick.Click += async (_, _) => await PickPortraitAsync();
        var compactButtons = Stack(5, _compactPortraitList, compactPick, _compactClearPortrait);
        compactButtons.Orientation = Orientation.Horizontal;
        _compactPortraitActions.Children.Add(compactButtons);
        _compactPortraitActions.Visibility = Visibility.Collapsed;
        _pickPortrait = LabeledIcon(Symbol.Folder, "参照", "画像を選ぶ…");
        _portraitActions.Children.Add(_portraitList);
        _portraitActions.Children.Add(_pickPortrait);
        _portraitActions.Children.Add(_clearPortrait);
        _previewPortraitActions.Children.Add(_portraitActions);
        _pickPortrait.Click += async (_, _) => await PickPortraitAsync();
        _previewDetails = Stack(4, _previewProfile, ProfileDetails(_previewAptitude, _previewTraits));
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
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);

        for (int i = 0; i < Steps.Length; i++)
            _steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? 1.75 : 1, GridUnitType.Star) });
        var heading = Heading("冒険者の登録", 22);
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
        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Add(actions, _cancel, 0, 0);
        Add(actions, _back, 0, 1);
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
        var reader = new ScrollViewer { Content = BuildPreview(), HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var cardPage = Page(reader, right: true);
        var footer = Footer(Stack(6, _error, actions));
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
            bool showSpread = args.NewSize.Width >= splitWidth;
            if (showSpread == wide) return;
            wide = showSpread;
            _previewPortraitActions.Visibility = showSpread ? Visibility.Visible : Visibility.Collapsed;
            _compactPortraitActions.Visibility = showSpread ? Visibility.Collapsed : Visibility.Visible;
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
        Children.Add(new PageViewport(Cover(spread), statusBar));
        ReloadPortraits();
        SetPortrait(_portraits.FirstOrDefault());
        ShowStep(0);
    }

    private void ShowStep(int step)
    {
        _step = step;
        _steps.Children.Clear();
        for (int i = 0; i < Steps.Length; i++)
        {
            var label = Text(Steps[i], 15, i == step ? Ivory : Ink, role: FontRole.Tab);
            label.TextAlignment = TextAlignment.Center;
            label.CharacterSpacing = 30;
            label.FontWeight = FontWeights.SemiBold;
            Add(_steps, new Border { Child = label, BorderBrush = i == step ? Seal : Edge,
                Background = i == step ? Seal : null, BorderThickness = new Thickness(0, 0, 0, 1),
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
        Add(nameRow, _nameBox, 0, 0);
        var randomize = IconButton(Dice(), "名前を自動で選ぶ", () =>
        {
            var alternatives = Names[_sex].Where(name => name != _nameBox.Text).ToArray();
            _nameBox.Text = alternatives[Random.Shared.Next(alternatives.Length)];
        });
        Add(nameRow, randomize, 0, 1);
        var age = Options(Ages, _age, index => { _age = index; RefreshPortraitForProfile(); }, out var selectAge);
        var sex = Options(Sexes, _sex, index => { _sex = index; RefreshPortraitForProfile(); }, out var selectSex);
        var randomDraft = Button("おまかせ", ButtonRole.Subtle, () =>
        {
            var random = Random.Shared;
            _age = random.Next(Ages.Length);
            _sex = random.Next(Sexes.Length);
            _aptitude = random.Next(Aptitudes.Length);
            for (int group = 0; group < Traits.Length; group++)
                _traits[group] = random.Next(3) switch { 0 => Traits[group].Left, 1 => Traits[group].Right, _ => null };
            _pages[1] = _pages[2] = null;
            selectAge(_age);
            selectSex(_sex);
            _nameBox.Text = Names[_sex][random.Next(Names[_sex].Length)];
            ReloadPortraits();
            SetPortrait(_portraits.Count == 0 ? null : _portraits[random.Next(_portraits.Count)]);
        });
        var draftContent = Stack(6, Dice(), Text("おまかせ", 15, role: FontRole.Button));
        draftContent.Orientation = Orientation.Horizontal;
        randomDraft.Content = draftContent;
        AutomationProperties.SetName(randomDraft, "おまかせ");
        const string draftHint = "名前・性別・年代・顔画像・素質・特性の下書きをまとめて作ります。";
        AutomationProperties.SetHelpText(randomDraft, draftHint);
        ToolTipService.SetToolTip(randomDraft, draftHint);
        var draftRow = Columns(GridLength.Auto, 8);
        Add(draftRow, randomDraft, 0, 1);
        var portraitRow = IdentityRow("顔画像", _compactPortraitActions);
        _compactPortraitActions.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            portraitRow.Visibility = _compactPortraitActions.Visibility);
        portraitRow.Visibility = _compactPortraitActions.Visibility;
        return Stack(2, draftRow, IdentityRow("名前", nameRow), portraitRow, IdentityRow("性別", sex), IdentityRow("年代", age));
    }

    private static Border IdentityRow(string label, FrameworkElement entry)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(58, UiFonts.Size(FontRole.FieldLabel, 40))) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = Text(label, 18, role: FontRole.FieldLabel);
        caption.FontWeight = FontWeights.SemiBold;
        Add(row, caption, 0, 0);
        Add(row, entry, 0, 1);
        return new Border
        {
            Child = row, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 5, 0, 5)
        };
    }

    private FrameworkElement AptitudePage()
    {
        var choices = new List<ChoiceButton>();
        for (int index = 0; index < Aptitudes.Length; index++)
        {
            int value = index;
            var aptitude = Aptitudes[index];
            var choice = new ChoiceButton(aptitude.Name, aptitude.Description);
            choice.SetSelected(index == _aptitude);
            choice.Click += (_, _) =>
            {
                _aptitude = value;
                SelectOnly(choices, value);
                UpdatePreview();
            };
            choices.Add(choice);
        }
        return ResponsiveGrid(choices, 375, rowSpacing: 3);
    }

    private FrameworkElement TraitPage()
    {
        var pairs = new List<FrameworkElement>();
        for (int index = 0; index < Traits.Length; index++)
        {
            int group = index;
            var pair = Traits[index];
            var left = new ChoiceButton(pair.Left);
            var right = new ChoiceButton(pair.Right);
            left.SetSelected(_traits[index] == pair.Left);
            right.SetSelected(_traits[index] == pair.Right);
            void Choose(string name)
            {
                _traits[group] = _traits[group] == name ? null : name;
                left.SetSelected(_traits[group] == pair.Left);
                right.SetSelected(_traits[group] == pair.Right);
                UpdatePreview();
            }
            left.Click += (_, _) => Choose(pair.Left);
            right.Click += (_, _) => Choose(pair.Right);
            var buttons = Columns(new GridLength(1, GridUnitType.Star), 3);
            Add(buttons, left, 0, 0);
            Add(buttons, right, 0, 1);
            var frame = new Border { Child = buttons, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1) };
            pairs.Add(frame);
        }
        return ResponsiveGrid(pairs, 385, rowSpacing: 0);
    }

    private FrameworkElement BuildPreview()
    {
        _previewName.TextWrapping = TextWrapping.NoWrap;
        _previewName.TextTrimming = TextTrimming.CharacterEllipsis;
        _previewProfile.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetAutomationId(_previewName, "PreviewName");
        AutomationProperties.SetAutomationId(_previewProfile, "PreviewProfile");
        AutomationProperties.SetAutomationId(_previewAptitude, "PreviewAptitude");
        AutomationProperties.SetAutomationId(_previewTraits, "PreviewTraits");

        var controls = new Grid { ColumnSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < 3; i++)
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Add(controls, _previousPortrait, 0, 0);
        Add(controls, PortraitFrame(_portraitHost), 0, 1);
        Add(controls, _nextPortrait, 0, 2);
        return ProfileCard(_previewName, Stack(5, controls, _previewPortraitActions), _previewDetails);
    }

    private static FontIcon Chevron(string glyph) => new()
    {
        Glyph = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 16,
        IsHitTestVisible = false
    };

    private static Button LabeledIcon(Symbol symbol, string label, string name, Action? action = null)
    {
        var button = Button(label, ButtonRole.Standard, action, accessibleName: name);
        var content = Stack(5, new Viewbox { Width = 16, Height = 16, Child = Icon(symbol) },
            Text(label, 15, role: FontRole.Button));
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
        _previewProfile.Text = $"{Sexes[_sex]}　・　{Ages[_age]}";
        _previewAptitude.Text = Aptitudes[_aptitude].Name;
        _previewTraits.Text = string.Join("、", _traits.OfType<string>());
        if (_previewTraits.Text.Length == 0) _previewTraits.Text = "なし";
    }

    private void UpdateActions()
    {
        _back.Visibility = _step == 0 ? Visibility.Collapsed : Visibility.Visible;
        _next.Content = _step < Steps.Length - 1 ? "次へ" : "登録";
        _next.IsEnabled = !_saving && !string.IsNullOrWhiteSpace(_nameBox.Text);
        _back.IsEnabled = !_saving;
        _cancel.IsEnabled = !_saving;
        _error.Visibility = _error.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RegisterAsync()
    {
        _saving = true;
        _scroll.IsEnabled = false;
        _error.Text = "";
        UpdateActions();
        try
        {
            string? portrait = _portrait is null ? null : await SavePortraitAsync(_portrait);
            await _register(new AdventurerDraft(_nameBox.Text.Trim(), Sexes[_sex], Ages[_age],
                Aptitudes[_aptitude].Name, _traits.OfType<string>().ToArray(), portrait));
        }
        catch (Exception exception)
        {
            _error.Text = $"登録できませんでした。{exception.Message}";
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
        var sex = _sex == 0 ? "Male" : "Female";
        var folders = new[] { $"{sex}-{AgeFolders[_age]}", "Common" };
        var roots = new[] { PortraitDirectory, ClassicPortraitDirectory };
        _portraits = roots.SelectMany(root => folders.Select(folder => Path.Combine(root, folder)))
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateFiles)
            .Where(path => IsPortraitExtension(Path.GetExtension(path)))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsPortraitExtension(string extension) =>
        extension.ToLowerInvariant() is ".png" or ".bmp" or ".jpg" or ".jpeg";

    private void RefreshPortraitForProfile()
    {
        bool selectedFromCatalog = _portrait is null || _portraits.Contains(_portrait);
        ReloadPortraits();
        SetPortrait(selectedFromCatalog ? _portraits.FirstOrDefault() : _portrait);
    }

    private void ChangePortrait(int direction)
    {
        int index = _portrait is null ? -1 : _portraits.IndexOf(_portrait);
        int next = index < 0 ? (direction < 0 ? _portraits.Count - 1 : 0)
            : (index + direction + _portraits.Count) % _portraits.Count;
        SetPortrait(_portraits[next]);
    }

    private void SetPortrait(string? path)
    {
        _portrait = path;
        _portraitHost.Children.Clear();
        _portraitHost.Children.Add(PortraitPicture(path));
        bool canChange = _portraits.Count > 1 || (_portraits.Count == 1 && !_portraits.Contains(path ?? ""));
        _previousPortrait.IsEnabled = canChange;
        _nextPortrait.IsEnabled = canChange;
        _clearPortrait.IsEnabled = _compactClearPortrait.IsEnabled = path is not null;
        _portraitList.IsEnabled = _compactPortraitList.IsEnabled = _portraits.Count > 0;
        UpdatePreview();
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
            var button = Button(name, () => { SetPortrait(path); picker.Hide(); }, primary: path == _portrait, accessibleName: name);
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
            _ = await LoadPortraitAsync(file.Path);
            SetPortrait(file.Path);
            _error.Text = "";
        }
        catch (Exception)
        {
            _error.Text = "顔画像を読み込めませんでした。PNG、BMP、JPEGの画像を選んでください。";
        }
        UpdateActions();
    }

    internal static FrameworkElement PortraitPicture(string? portrait, Stretch stretch = Stretch.Uniform)
    {
        var placeholder = Icon(Symbol.Contact);
        placeholder.Foreground = Muted;
        var picture = new Grid { Background = CardPaper };
        picture.Children.Add(placeholder);
        if (string.IsNullOrEmpty(portrait)) return picture;
        picture.Loaded += async (_, _) =>
        {
            try
            {
                var source = await LoadPortraitAsync(PortraitFile(portrait));
                picture.Children.Clear();
                picture.Children.Add(new Image { Source = source, Stretch = stretch });
            }
            catch (Exception)
            {
                // A missing or unreadable portrait leaves the generic image visible.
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

    private static async Task<BitmapImage> LoadPortraitAsync(string path)
    {
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    private static FrameworkElement Options(string[] names, int selected, Action<int> changed, out Action<int> select)
    {
        var buttons = new List<ChoiceButton>();
        for (int index = 0; index < names.Length; index++)
        {
            int value = index;
            var button = new ChoiceButton(names[index]);
            button.SetSelected(index == selected);
            button.Click += (_, _) => { SelectOnly(buttons, value); changed(value); };
            buttons.Add(button);
        }
        select = value => SelectOnly(buttons, value);
        return ResponsiveGrid(buttons, 0);
    }

    private static void SelectOnly(List<ChoiceButton> choices, int selected)
    {
        for (int i = 0; i < choices.Count; i++) choices[i].SetSelected(i == selected);
    }

    private static Grid ResponsiveGrid(IReadOnlyList<FrameworkElement> elements, double twoColumnWidth, double rowSpacing = 7)
    {
        var grid = Columns(new GridLength(0), 8);
        grid.RowSpacing = rowSpacing;
        void Layout(int columns)
        {
            int rows = (elements.Count + columns - 1) / columns;
            grid.ColumnDefinitions[1].Width = columns == 2 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            grid.RowDefinitions.Clear();
            for (int row = 0; row < rows; row++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < elements.Count; i++)
            {
                Grid.SetRow(elements[i], i / columns);
                Grid.SetColumn(elements[i], i % columns);
            }
        }
        foreach (var element in elements) grid.Children.Add(element);
        int currentColumns = twoColumnWidth == 0 ? 2 : 1;
        Layout(currentColumns);
        grid.SizeChanged += (_, args) =>
        {
            int columns = args.NewSize.Width >= twoColumnWidth ? 2 : 1;
            if (columns == currentColumns) return;
            currentColumns = columns;
            Layout(columns);
        };
        return grid;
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

    private sealed class ChoiceButton : PointerToggleButton
    {
        private readonly SymbolIcon _mark = Icon(Symbol.Accept);

        public ChoiceButton(string label, string? description = null)
        {
            HorizontalAlignment = HorizontalAlignment.Stretch;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;
            MinHeight = 36;
            Padding = new Thickness(6, 3, 6, 3);
            CornerRadius = new CornerRadius(0);
            BorderThickness = new Thickness(0);
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            UseSystemFocusVisuals = true;
            IsThreeState = false;
            var content = Columns(new GridLength(1, GridUnitType.Star), 6);
            content.ColumnDefinitions[0].Width = GridLength.Auto;
            _mark.Width = 20;
            _mark.Foreground = AccentText;
            var title = Text(label, 18, role: FontRole.Choice);
            title.FontWeight = FontWeights.SemiBold;
            Add(content, _mark, 0, 0);
            Add(content, description is null ? title : Stack(3, title, Text(description, 16, Muted)), 0, 1);
            Content = content;
            AutomationProperties.SetName(this, label);
            if (description is not null) AutomationProperties.SetHelpText(this, description);
            Resources["ToggleButtonBackgroundPointerOver"] = PaperHover;
            Resources["ToggleButtonBackgroundPressed"] = PaperPressed;
            Resources["ToggleButtonBackgroundChecked"] = Selection;
            Resources["ToggleButtonBackgroundCheckedPointerOver"] = SelectionHover;
            Resources["ToggleButtonBackgroundCheckedPressed"] = SelectionPressed;
        }

        public void SetSelected(bool isSelected)
        {
            IsChecked = isSelected;
            _mark.Opacity = isSelected ? 1 : 0;
        }
    }
}
