using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class AdventureScreen : Grid
{
    private const double SceneWidth = 632;
    private const double SceneHeight = 420;
    private readonly EngineConnection _engine;
    private readonly Func<Task> _returnToInn;
    private readonly string _assetDirectory;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly AdventureMusic _music;
    private readonly Canvas _background = new() { Width = SceneWidth, Height = SceneHeight };
    private readonly Canvas _foreground = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly PartyRow _party;
    private readonly StackPanel _dialog = new() { Spacing = 8, MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(16, 10, 16, 6) };
    private readonly TextBlock _message = Text("", 24, Ivory, role: FontRole.Dialog);
    private readonly ScrollViewer _messageScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel _choices = new() { Orientation = Orientation.Horizontal, Spacing = 8,
        HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _status = Text("", 16, Ivory, role: FontRole.Status);
    private readonly TextBlock _money = Text("", 18, Ivory, role: FontRole.Status);
    private readonly Button _leave = Button("宿へ戻る");
    private Task _pending = Task.CompletedTask;
    private Task? _closing;

    internal AdventureScreen(ScenarioView work, InnView inn, EngineConnection engine, JsonNode arrival, Func<Task> returnToInn)
    {
        _engine = engine;
        _returnToInn = returnToInn;
        _assetDirectory = Path.GetDirectoryName(work.Path)!;
        _music = new AdventureMusic(DispatcherQueue, () => SetStatus("BGMを再生できませんでした。"));
        Background = Brush(0x211A22);
        RequestedTheme = ElementTheme.Light;
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void AddLayers(Canvas layers)
        {
            layers.HorizontalAlignment = HorizontalAlignment.Left;
            layers.VerticalAlignment = VerticalAlignment.Top;
            layers.IsHitTestVisible = false;
            // The host measures to the viewport even when the logical canvas is wider.
            var host = new Canvas { IsHitTestVisible = false };
            host.Children.Add(layers);
            Grid.SetRowSpan(host, 3);
            Children.Add(host);
        }
        AddLayers(_background);
        const double innInset = CoverContentInset + PageContentInset;
        _party = new PartyRow(inn)
        {
            MaxWidth = PartyCoverWidth - 2 * innInset,
            Margin = new Thickness(CoverMargin + innInset, 0, CoverMargin + innInset, 10)
        };
        Grid.SetRow(_party, 1);
        Children.Add(_party);
        AddLayers(_foreground);

        _message.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetAutomationId(_message, "AdventureMessage");
        _messageScroll.Content = _message;
        var narration = new Border
        {
            Child = _messageScroll, Padding = new Thickness(20, 15, 20, 15),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(234, 35, 29, 46)),
            BorderBrush = Brush(0xB39063), BorderThickness = new Thickness(1, 1, 1, 2)
        };
        _dialog.Children.Add(WithShadow(narration, blur: 16, depth: 5));
        _dialog.Children.Add(_choices);
        var dialogueArea = new Grid();
        dialogueArea.Children.Add(_dialog);
        Children.Add(dialogueArea);
        void FitMessage() => _messageScroll.MaxHeight =
            Math.Max(32, dialogueArea.ActualHeight - _choices.ActualHeight - 60);
        dialogueArea.SizeChanged += (_, _) => FitMessage();
        _choices.SizeChanged += (_, _) => FitMessage();
        _dialog.Visibility = Visibility.Collapsed;
        _party.Visibility = Visibility.Collapsed;

        var bar = new Grid { ColumnSpacing = 12, Padding = new Thickness(12, 6, 12, 6) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(_leave);
        bar.Children.Add(_status);
        bar.Children.Add(_money);
        Grid.SetColumn(_status, 1);
        Grid.SetColumn(_money, 2);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        var footer = new Border { Child = bar, Background = Brush(0x34242D),
            BorderBrush = Brush(0x997952), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(footer, 2);
        Children.Add(footer);
        SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width, height = args.NewSize.Height;
            double scale = Math.Max(width / SceneWidth, height / SceneHeight);
            foreach (var layer in new[] { _background, _foreground })
            {
                layer.RenderTransform = new CompositeTransform
                {
                    ScaleX = scale, ScaleY = scale,
                    TranslateX = (width - SceneWidth * scale) / 2,
                    TranslateY = (height - SceneHeight * scale) / 2
                };
            }
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
        };

        _leave.Click += async (_, _) =>
        {
            _leave.IsEnabled = false;
            await CloseAsync();
            await _returnToInn();
        };
        Loaded += (_, _) => _pending = DisplayArrivalAsync(arrival, _lifetime.Token);
        Unloaded += async (_, _) => await CloseAsync();
    }

    internal Task CloseAsync() => _closing ??= ReleaseAsync();

    private async Task ReleaseAsync()
    {
        _lifetime.Cancel();
        _music.Dispose();
        await _pending;
        await _engine.DisposeAsync();
        _lifetime.Dispose();
    }

    private async Task DisplayArrivalAsync(JsonNode result, CancellationToken cancellation)
    {
        _leave.IsEnabled = false;
        try { await DisplayAsync(result, cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { SetStatus($"冒険の画面を表示できませんでした。{error.Message}"); }
        finally { _leave.IsEnabled = true; }
    }

    private async Task ChooseAsync(int id, CancellationToken cancellation)
    {
        _leave.IsEnabled = false;
        foreach (var choice in _choices.Children.OfType<Button>()) choice.IsEnabled = false;
        SetStatus("");
        try
        {
            var result = await _engine.RequestAsync(new() { ["command"] = "choose", ["id"] = id }, cancellation);
            await DisplayAsync(result, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { SetStatus($"選択を進められませんでした。{error.Message}"); }
        finally
        {
            _leave.IsEnabled = true;
            foreach (var choice in _choices.Children.OfType<Button>()) choice.IsEnabled = true;
            if (_choices.Children.FirstOrDefault() is Button first)
                first.Focus(FocusState.Programmatic);
        }
    }

    private async Task DisplayAsync(JsonNode result, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var scenes = result["background_layers"] is JsonArray layers
            ? layers.ToArray() : [result["background"]];
        await LoadLayersAsync(scenes, cancellation);

        _party.Visibility = result["party_visible"]?.GetValue<bool>() == false ? Visibility.Collapsed : Visibility.Visible;
        _money.Text = result["money"]?.GetValue<int>() is int money ? $"{money:N0} SP" : "";
        string? phase = result["phase"]?.GetValue<string>();
        bool finished = result["finished"]?.GetValue<bool>() == true;
        _message.Text = (result["message"]?.GetValue<string>() ?? "").Trim();
        _choices.Children.Clear();
        if (!finished && result["choices"] is JsonArray choices)
        {
            foreach (var item in choices)
            {
                if (item is null) continue;
                int id = item["id"]!.GetValue<int>();
                string label = item["label"]!.GetValue<string>();
                var button = Button(label is "ＯＫ" ? "OK" : label, primary: true);
                button.MinWidth = 104;
                button.Click += (_, _) => _pending = ChooseAsync(id, _lifetime.Token);
                _choices.Children.Add(button);
            }
        }
        _dialog.Visibility = _message.Text.Length > 0 || _choices.Children.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        if (finished) SetStatus("冒険が終了しました。");
        else if (phase == "area") SetStatus("この先の操作は準備中です。");
        else if (phase != "message") SetStatus("この場面の操作は準備中です。");
        if (_choices.Children.FirstOrDefault() is Button first)
            first.Focus(FocusState.Programmatic);
        if (result["bgm"] is JsonArray { Count: > 0 } music)
        {
            string? name = music.Last()?.GetValue<string>();
            string? path = AssetPath(name);
            _music.Play(path);
            if (!string.IsNullOrWhiteSpace(name) && path is null) SetStatus("BGMのファイルが見つかりません。");
        }
    }

    private async Task LoadLayersAsync(JsonNode?[] layers, CancellationToken cancellation)
    {
        var pictures = new List<(Image Image, bool Foreground)>();
        foreach (var layer in layers)
        {
            if (layer is null) continue;
            string? asset = layer["image_path"]?.GetValue<string>();
            string? path = AssetPath(asset);
            double width = layer["width"]?.GetValue<double>() ?? SceneWidth;
            double height = layer["height"]?.GetValue<double>() ?? SceneHeight;
            if (width <= 0 || height <= 0 || string.IsNullOrWhiteSpace(asset)) continue;
            if (path is null)
            {
                SetStatus("背景画像のファイルが見つかりません。");
                continue;
            }
            try
            {
                using var file = File.OpenRead(path);
                using var stream = file.AsRandomAccessStream();
                var source = new BitmapImage();
                await source.SetSourceAsync(stream);
                cancellation.ThrowIfCancellationRequested();
                var image = new Image { Source = source, Width = width, Height = height, Stretch = Stretch.Fill };
                Canvas.SetLeft(image, layer["x"]?.GetValue<double>() ?? 0);
                Canvas.SetTop(image, layer["y"]?.GetValue<double>() ?? 0);
                pictures.Add((image, layer["foreground"]?.GetValue<bool>() ?? false));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not load adventure background: {0}", error.Message);
                SetStatus("背景画像を表示できませんでした。");
            }
        }
        cancellation.ThrowIfCancellationRequested();
        _background.Children.Clear();
        _foreground.Children.Clear();
        foreach (var (image, foreground) in pictures)
            (foreground ? _foreground : _background).Children.Add(image);
    }

    private string? AssetPath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)) return null;
        string path = Path.GetFullPath(relativePath, _assetDirectory);
        if (Path.GetRelativePath(_assetDirectory, path).Split(Path.DirectorySeparatorChar)[0] == "..") return null;
        return File.Exists(path) ? path : null;
    }

    private void SetStatus(string text) => _status.Text = text;
}
