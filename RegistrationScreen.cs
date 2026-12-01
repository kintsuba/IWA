using System.Security.Cryptography;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using Windows.UI;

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

    private static readonly SolidColorBrush Ink = Brush(0x3F2C21);
    private static readonly SolidColorBrush Muted = Brush(0x6F543B);
    private static readonly SolidColorBrush Ivory = Brush(0xF7E7C6);
    private static readonly SolidColorBrush Edge = Brush(0x9D784F);
    private static readonly SolidColorBrush Olive = Brush(0x38472E);
    private static readonly SolidColorBrush Seal = Brush(0x873D32);
    private static string PortraitDirectory => Path.GetFullPath(Path.Combine(EngineClient.InnDirectory, "..", "Portraits"));
    private static string ClassicPortraitDirectory => Path.Combine(AppContext.BaseDirectory, "ClassicTitle", "Face");

    private readonly Func<AdventurerDraft, Task> _register;
    private readonly TextBox _nameBox = new() { MaxLength = 80, MinHeight = 38, Foreground = Ink,
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderBrush = Edge,
        BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0),
        FontFamily = new FontFamily("Yu Mincho"), FontSize = 20, Padding = new Thickness(4, 4, 4, 3) };
    private readonly TextBlock _error = Text("", 13, Brush(0x852E26));
    private readonly StackPanel _steps = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ScrollViewer _compactScroll = new() { HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Grid _portraitHost = new() { Width = 122, Height = 140 };
    private readonly TextBlock _previewName = Text("", 23, display: true);
    private readonly TextBlock _previewProfile = Text("", 14, Muted);
    private readonly TextBlock _previewAptitude = Text("", 18, Olive, display: true);
    private readonly TextBlock _previewTraits = Text("", 14);
    private readonly StackPanel _portraitControls = new() { Spacing = 8 };
    private readonly Button _previousPortrait;
    private readonly Button _nextPortrait;
    private readonly Button _clearPortrait;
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

    internal RegistrationScreen(Action cancel, Func<AdventurerDraft, Task> register)
    {
        _register = register;
        RequestedTheme = ElementTheme.Light;
        Background = Gradient(0x492D21, 0x201510, new Windows.Foundation.Point(0.8, 1));

        _previousPortrait = Button("‹", () => ChangePortrait(-1), accessibleName: "前の顔画像");
        _nextPortrait = Button("›", () => ChangePortrait(1), accessibleName: "次の顔画像");
        _clearPortrait = Button("解除", () => SetPortrait(null), accessibleName: "顔画像を解除");
        _cancel = Button("中止", cancel);
        _back = Button("戻る", () => ShowStep(_step - 1));
        _next = Button("次へ", null, primary: true);
        _next.MinWidth = 88;
        _next.Click += async (_, _) =>
        {
            if (_step < Steps.Length - 1) ShowStep(_step + 1);
            else await RegisterAsync();
        };
        AutomationProperties.SetName(_nameBox, "名前");
        _nameBox.TextChanged += (_, _) => { UpdatePreview(); UpdateActions(); };
        _nameBox.Resources["TextControlBackgroundPointerOver"] = _nameBox.Background;
        _nameBox.Resources["TextControlBackgroundFocused"] = _nameBox.Background;
        _nameBox.Resources["TextControlBorderBrushFocused"] = Seal;
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);

        var header = Stack(12, Text("冒険者の登録", 32, display: true), _steps);
        header.Margin = new Thickness(0, 0, 0, 14);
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
        var grain = PaperGrain();
        var writingPage = PagePaper(page, 0xF4E4C0, 0xDDC095, grain);
        var reader = new ScrollViewer { Content = BuildPreview(), HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var cardPage = PagePaper(reader, 0xD3AE7E, 0xF1DFB9, grain);
        var footer = new Border { Child = Stack(6, _error, actions), Background = Brush(0xDDC299),
            BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 8, 16, 8) };
        Add(panes, writingPage, 0, 0);
        Add(panes, cardPage, 0, 1);
        _compactScroll.Content = panes;
        var spread = new Grid();
        spread.RowDefinitions.Add(new RowDefinition());
        spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Add(spread, _compactScroll, 0, 0);
        Add(spread, footer, 1, 0);
        bool? wide = null;
        spread.SizeChanged += (_, args) =>
        {
            bool showSpread = args.NewSize.Width >= 570;
            if (showSpread == wide) return;
            wide = showSpread;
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
        Children.Add(new Border
        {
            Child = spread, Background = Brush(0x583623), BorderBrush = Brush(0x9A7051),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6),
            Margin = new Thickness(14), MaxWidth = 1140, MaxHeight = 650
        });
        ReloadPortraits();
        SetPortrait(_portraits.FirstOrDefault());
        ShowStep(0);
    }

    private static Grid PagePaper(UIElement child, uint start, uint end, ImageSource grain)
    {
        var page = new Grid { Background = Gradient(start, end, new Windows.Foundation.Point(1, 0)),
            BorderBrush = Edge, BorderThickness = new Thickness(1) };
        page.Children.Add(new Image { Source = grain, Stretch = Stretch.Fill, IsHitTestVisible = false });
        page.Children.Add(new Border { Child = child, BorderBrush = Edge, BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 14, 16, 12), Margin = new Thickness(5) });
        return page;
    }

    private static WriteableBitmap PaperGrain()
    {
        const int size = 384;
        var grain = new WriteableBitmap(size, size);
        var random = new Random(2619);
        byte[] pixels = new byte[size * size * 4];
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            byte alpha = (byte)random.Next(12);
            // WinUI uses premultiplied BGRA. Alternate light and dark flecks.
            byte tone = random.Next(2) == 0 ? alpha : (byte)0;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = tone;
            pixels[offset + 3] = alpha;
        }
        using var buffer = grain.PixelBuffer.AsStream();
        buffer.Write(pixels);
        grain.Invalidate();
        return grain;
    }

    private void ShowStep(int step)
    {
        _step = step;
        _steps.Children.Clear();
        for (int i = 0; i < Steps.Length; i++)
        {
            var label = Text(Steps[i], 14, i == step ? Seal : Muted, display: true);
            if (i == step) label.FontWeight = FontWeights.Bold;
            _steps.Children.Add(new Border { Child = label, BorderBrush = i == step ? Seal : Edge,
                Background = i == step ? Ivory : null, BorderThickness = new Thickness(0, 0, 0, i == step ? 2 : 1),
                Padding = new Thickness(11, 5, 11, 4) });
        }
        var content = _pages[step] ??= step switch { 0 => BasicInformation(), 1 => AptitudePage(), _ => TraitPage() };
        content.Margin = new Thickness(0, 0, 10, 4);
        _scroll.Content = content;
        _scroll.ChangeView(null, 0, null, true);
        _compactScroll.ChangeView(null, 0, null, true);
        _portraitControls.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        _error.Text = "";
        UpdateActions();
    }

    private FrameworkElement BasicInformation()
    {
        var nameRow = Columns(GridLength.Auto, 8);
        Add(nameRow, _nameBox, 0, 0);
        Add(nameRow, Button("⚄", () =>
        {
            var alternatives = Names[_sex].Where(name => name != _nameBox.Text).ToArray();
            _nameBox.Text = alternatives[Random.Shared.Next(alternatives.Length)];
        }, accessibleName: "名前を自動で選ぶ", toolTip: "名前を自動で選ぶ"), 0, 1);
        var age = Options(Ages, _age, index => { _age = index; RefreshPortraitForProfile(); });
        var sex = Options(Sexes, _sex, index => { _sex = index; RefreshPortraitForProfile(); });
        return Stack(20, Stack(4, Text("名前", 15, Muted, display: true), nameRow), Stack(4, FieldLabel("性別"), sex),
            Stack(4, FieldLabel("年代"), age));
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
        return Stack(10, Text("冒険者の得意分野を1つ選びます。", 14, Muted), ResponsiveGrid(choices, 470));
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
        return Stack(10, Text("各組から1つまで選べます。選んだ項目をもう一度押すと解除します。", 14, Muted),
            ResponsiveGrid(pairs, 460));
    }

    private FrameworkElement BuildPreview()
    {
        _previewName.TextAlignment = TextAlignment.Center;
        _previewName.TextWrapping = TextWrapping.NoWrap;
        _previewName.TextTrimming = TextTrimming.CharacterEllipsis;
        _previewProfile.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetAutomationId(_previewName, "PreviewName");
        AutomationProperties.SetAutomationId(_previewProfile, "PreviewProfile");
        AutomationProperties.SetAutomationId(_previewAptitude, "PreviewAptitude");
        AutomationProperties.SetAutomationId(_previewTraits, "PreviewTraits");

        var frame = new Border { Child = _portraitHost, Background = Brush(0x66472F), BorderBrush = Edge,
            BorderThickness = new Thickness(2), Padding = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Center };
        var pick = Button("画像を選ぶ…", null);
        pick.Click += async (_, _) => await PickPortraitAsync();
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center };
        arrows.Children.Add(_previousPortrait);
        arrows.Children.Add(pick);
        arrows.Children.Add(_nextPortrait);
        _clearPortrait.HorizontalAlignment = HorizontalAlignment.Center;
        _portraitControls.Children.Add(arrows);
        _portraitControls.Children.Add(_clearPortrait);
        var details = Stack(10, Stack(3, FieldLabel("素質"), _previewAptitude),
            Stack(3, FieldLabel("特性"), _previewTraits));
        var card = Stack(10, _previewName, frame, _previewProfile, details);
        var slip = new Border
        {
            Child = new Border { Child = card, BorderBrush = Edge, BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 12), Margin = new Thickness(4) },
            Background = Gradient(0xF9EDD3, 0xE0BF88, new Windows.Foundation.Point(1, 1)),
            BorderBrush = Brush(0x6B4932), BorderThickness = new Thickness(2),
            MaxWidth = 264, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var preview = Stack(12, slip, _portraitControls);
        preview.Margin = new Thickness(0, 6, 0, 8);
        return preview;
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

    private static Border FieldLabel(string label) => new()
    {
        Child = Text(label, 15, Muted, display: true),
        BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(0, 0, 0, 4)
    };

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
        _clearPortrait.IsEnabled = path is not null;
        UpdatePreview();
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

    internal static FrameworkElement PortraitPicture(string? portrait)
    {
        var placeholder = new SymbolIcon(Symbol.Contact) { Foreground = Muted };
        var picture = new Grid { Background = Brush(0xE9DBB9) };
        picture.Children.Add(placeholder);
        if (string.IsNullOrEmpty(portrait)) return picture;
        picture.Loaded += async (_, _) =>
        {
            try
            {
                string[] parts = portrait.Split('/');
                string path = parts is ["classic", var folder, var file] && Path.GetFileName(folder) == folder && folder != ".."
                    ? Path.Combine(ClassicPortraitDirectory, folder, Path.GetFileName(file))
                    : Path.IsPathFullyQualified(portrait) ? portrait : Path.Combine(PortraitDirectory, Path.GetFileName(portrait));
                var source = await LoadPortraitAsync(path);
                picture.Children.Clear();
                picture.Children.Add(new Image { Source = source, Stretch = Stretch.Uniform });
            }
            catch (Exception)
            {
                // A missing or unreadable portrait leaves the generic image visible.
            }
        };
        return picture;
    }

    private static async Task<BitmapImage> LoadPortraitAsync(string path)
    {
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    private static FrameworkElement Options(string[] names, int selected, Action<int> changed)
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
        return ResponsiveGrid(buttons, 0);
    }

    private static void SelectOnly(List<ChoiceButton> choices, int selected)
    {
        for (int i = 0; i < choices.Count; i++) choices[i].SetSelected(i == selected);
    }

    private static Grid ResponsiveGrid(IReadOnlyList<FrameworkElement> elements, double twoColumnWidth)
    {
        var grid = Columns(new GridLength(0), 8);
        grid.RowSpacing = 7;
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

    private static StackPanel Stack(double spacing, params UIElement[] elements)
    {
        var stack = new StackPanel { Spacing = spacing };
        foreach (var element in elements) stack.Children.Add(element);
        return stack;
    }

    private static TextBlock Text(string value, double size, SolidColorBrush? foreground = null, bool display = false) => new()
    {
        Text = value, FontSize = size, Foreground = foreground ?? Ink, TextWrapping = TextWrapping.Wrap,
        FontFamily = new FontFamily(display ? "Yu Mincho" : "Yu Gothic UI"),
        FontWeight = display ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Color ColorFromRgb(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static SolidColorBrush Brush(uint rgb) => new(ColorFromRgb(rgb));

    private static LinearGradientBrush Gradient(uint start, uint end, Windows.Foundation.Point direction) => new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0),
        EndPoint = direction,
        GradientStops =
        [
            new GradientStop { Color = ColorFromRgb(start), Offset = 0 },
            new GradientStop { Color = ColorFromRgb(end), Offset = 1 }
        ]
    };

    private static Button Button(string label, Action? action, bool primary = false, string? accessibleName = null,
        string? toolTip = null)
    {
        var button = new BookButton
        {
            Content = label, Background = primary ? Olive : Brush(0xEBD1A5), Foreground = primary ? Ivory : Ink,
            BorderBrush = primary ? Olive : Edge, BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 5, 11, 6), MinHeight = 36, CornerRadius = new CornerRadius(2),
            FontSize = label == "⚄" ? 20 : 14,
            FontFamily = new FontFamily("Yu Gothic UI"), UseSystemFocusVisuals = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Resources["ButtonBackgroundPointerOver"] = primary ? Brush(0x56623B) : Brush(0xEFE4C8);
        button.Resources["ButtonBackgroundPressed"] = primary ? Brush(0x3A4527) : Brush(0xDFD0AD);
        button.Resources["ButtonForegroundPointerOver"] = button.Foreground;
        button.Resources["ButtonForegroundPressed"] = button.Foreground;
        button.Resources["ButtonBackgroundDisabled"] = Brush(0xD5C3A0);
        button.Resources["ButtonForegroundDisabled"] = Brush(0x564233);
        button.Resources["ButtonBorderBrushDisabled"] = Edge;
        if (accessibleName is not null) AutomationProperties.SetName(button, accessibleName);
        if (toolTip is not null) ToolTipService.SetToolTip(button, toolTip);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private sealed class BookButton : Button
    {
        public BookButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    private sealed class ChoiceButton : ToggleButton
    {
        private readonly TextBlock _mark = Text("✓", 15, Seal);

        public ChoiceButton(string label, string? description = null)
        {
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
            HorizontalAlignment = HorizontalAlignment.Stretch;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;
            MinHeight = 35;
            Padding = new Thickness(8, 4, 8, 4);
            CornerRadius = new CornerRadius(0);
            BorderThickness = new Thickness(0);
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            UseSystemFocusVisuals = true;
            IsThreeState = false;
            var content = Columns(new GridLength(1, GridUnitType.Star), 6);
            content.ColumnDefinitions[0].Width = GridLength.Auto;
            _mark.Width = 16;
            var title = Text(label, 14, display: description is not null);
            Add(content, _mark, 0, 0);
            Add(content, description is null ? title : Stack(3, title, Text(description, 13, Muted)), 0, 1);
            Content = content;
            AutomationProperties.SetName(this, label);
            if (description is not null) AutomationProperties.SetHelpText(this, description);
            Resources["ToggleButtonBackgroundPointerOver"] = Brush(0xEFE4C8);
            Resources["ToggleButtonBackgroundPressed"] = Brush(0xDFD0AD);
            Resources["ToggleButtonBackgroundChecked"] = Brush(0xE5CAA1);
            Resources["ToggleButtonBackgroundCheckedPointerOver"] = Brush(0xDFC193);
            Resources["ToggleButtonBackgroundCheckedPressed"] = Brush(0xD9B788);
        }

        public void SetSelected(bool isSelected)
        {
            IsChecked = isSelected;
            _mark.Opacity = isSelected ? 1 : 0;
        }
    }
}
