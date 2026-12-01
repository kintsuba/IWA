using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace IWA;

internal sealed class BookScreen : Grid
{
    private readonly ListView _roster = new();
    private readonly StackPanel _detail = new() { Spacing = 12 };
    private readonly TextBlock _message = Note("");
    private readonly Button _back = LedgerButton("戻る");
    private readonly Button _new = LedgerButton("新規登録");
    private bool _busy;

    public BookScreen(InnView inn, long? selectedId, Action back, Action<long?> create, Func<AdventurerView, Task> enlist, string? confirmation)
    {
        Background = Ink(52, 39, 28);
        Children.Add(TitleScreen.Picture("MapOfWirth", CompositionStretch.UniformToFill));
        Children.Add(new Grid { Background = new SolidColorBrush(Color.FromArgb(138, 36, 27, 19)) });
        RequestedTheme = ElementTheme.Light;

        var cover = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Ink(234, 221, 183)
        };
        AutomationProperties.SetAutomationId(cover, "LedgerCover");
        cover.Children.Add(TitleScreen.Picture("Book", CompositionStretch.Uniform));
        Children.Add(cover);

        var paper = new Grid { RowSpacing = 8 };
        paper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        paper.RowDefinitions.Add(new RowDefinition());
        paper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        paper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cover.Children.Add(paper);
        paper.Children.Add(Heading("宿帳", 23));

        var spread = new Grid { ColumnSpacing = 12 };
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        spread.RowDefinitions.Add(new RowDefinition());
        spread.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        Grid.SetRow(spread, 1);
        paper.Children.Add(spread);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        Grid.SetRow(actions, 3);
        paper.Children.Add(actions);
        _back.Click += (_, _) => back();
        _new.Click += (_, _) => create(Selected?.Id);
        _new.IsEnabled = inn.SupportsRoster && !inn.HasCheckpoint;

        string? status = !inn.SupportsRoster ? "宿帳を使うには、CardWirthRE を冒険者登録に対応した版に更新してください。" :
            inn.HasCheckpoint ? "中断中の冒険があります。帰宿後に登録や編入ができます。" :
            inn.Adventurers.Length > 0 && inn.Members.Length >= 6 ? "隊列は6人でいっぱいです。" : null;
        _message.Text = string.Join("　", new[] { confirmation, status }.Where(x => !string.IsNullOrEmpty(x)));
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        _message.Visibility = _message.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(_message, 2);
        paper.Children.Add(_message);

        bool hasEntries = inn.SupportsRoster && inn.Adventurers.Length > 0;
        if (!hasEntries)
        {
            _new.VerticalAlignment = VerticalAlignment.Top;
            _new.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumnSpan(_new, 2);
            if (inn.SupportsRoster) spread.Children.Add(_new);
            var firstAction = _new.IsEnabled ? _new : _back;
            Loaded += (_, _) => firstAction.Focus(FocusState.Programmatic);
        }
        else
        {
            AutomationProperties.SetName(_roster, "待機中の冒険者");
            spread.Children.Add(_roster);
            var details = new ScrollViewer { Content = _detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            spread.Children.Add(details);
            void ArrangeDetails(double width)
            {
                bool stacked = width < 420;
                spread.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(1.3, GridUnitType.Star);
                spread.RowDefinitions[1].Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                Grid.SetColumn(details, stacked ? 0 : 1);
                Grid.SetRow(details, stacked ? 1 : 0);
            }
            spread.SizeChanged += (_, e) => ArrangeDetails(e.NewSize.Width);
            var join = LedgerButton("編入");
            join.IsEnabled = !inn.HasCheckpoint && inn.Members.Length < 6;
            join.Click += async (_, _) =>
            {
                if (Selected is { } adventurer) await EnlistAsync(join, adventurer, enlist);
            };
            actions.Children.Add(join);
            actions.Children.Add(_new);

            ListViewItem? selected = null;
            foreach (AdventurerView adventurer in inn.Adventurers)
            {
                var thumbnail = RegistrationScreen.PortraitPicture(adventurer.Profile.Portrait);
                thumbnail.Width = 32;
                thumbnail.Height = 38;
                var item = new ListViewItem
                {
                    Tag = adventurer,
                    Content = Columns(thumbnail, Note(adventurer.Name)),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                AutomationProperties.SetName(item, adventurer.Name);
                _roster.Items.Add(item);
                if (adventurer.Id == selectedId) selected = item;
            }

            _roster.SelectionChanged += (_, _) => ShowDetail();
            _roster.SelectedItem = selected ?? _roster.Items[0];
            _roster.Loaded += (_, _) => _roster.Focus(FocusState.Programmatic);
        }

        actions.Children.Add(_back);
        void SizeBook(double width, double height)
        {
            const double aspect = 460.0 / 280.0;
            double w = Math.Max(0, Math.Min(820, Math.Min(width - 16, (height - 16) * aspect)));
            cover.Width = w;
            cover.Height = w / aspect;
            paper.Margin = new Thickness(w * 0.115, w * 0.047, w * 0.065, w * 0.045);
        }
        SizeChanged += (_, e) => SizeBook(e.NewSize.Width, e.NewSize.Height);
        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (!_busy) back();
        };
        KeyboardAccelerators.Add(escape);
    }

    private AdventurerView? Selected => (_roster.SelectedItem as ListViewItem)?.Tag as AdventurerView;

    private void ShowDetail()
    {
        _detail.Children.Clear();
        if (Selected is not { } adventurer) return;

        var profile = adventurer.Profile;
        var portrait = RegistrationScreen.PortraitPicture(profile.Portrait);
        portrait.Width = 72;
        portrait.Height = 88;
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        identity.Children.Add(Heading(adventurer.Name, 27));
        identity.Children.Add(Note($"レベル {adventurer.Level}　{profile.Sex}　{profile.Age}"));
        _detail.Children.Add(Columns(portrait, identity));

        _detail.Children.Add(Note(profile.Aptitude));
        if (profile.Traits.Length > 0) _detail.Children.Add(Note(string.Join("、", profile.Traits)));
    }

    private async Task EnlistAsync(Button button, AdventurerView adventurer, Func<AdventurerView, Task> enlist)
    {
        if (_busy) return;

        _busy = true;
        _roster.IsEnabled = _back.IsEnabled = _new.IsEnabled = button.IsEnabled = false;
        _message.Visibility = Visibility.Collapsed;
        try
        {
            await enlist(adventurer);
        }
        catch (Exception error)
        {
            _message.Text = $"編入できませんでした。{error.Message}";
            _message.Visibility = Visibility.Visible;
        }
        finally
        {
            _busy = false;
            _roster.IsEnabled = _back.IsEnabled = _new.IsEnabled = button.IsEnabled = true;
        }
    }

    private static Grid Columns(FrameworkElement first, FrameworkElement body)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(first);
        grid.Children.Add(body);
        Grid.SetColumn(body, 1);
        return grid;
    }

    private sealed class HandButton : Button
    {
        public HandButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    private static Button LedgerButton(string label) => new HandButton
    {
        Content = label,
        MinHeight = 36,
        VerticalAlignment = VerticalAlignment.Center,
        Background = Ink(238, 224, 191),
        Foreground = Ink(52, 40, 28),
        BorderBrush = Ink(151, 128, 91),
        BorderThickness = new Thickness(1, 1, 1, 2),
        CornerRadius = new CornerRadius(3),
        Padding = new Thickness(12, 5, 12, 5),
        UseSystemFocusVisuals = true,
    };

    private static TextBlock Heading(string text, double size)
    {
        var heading = Note(text);
        heading.FontSize = size;
        heading.FontFamily = new FontFamily("Yu Mincho");
        heading.FontWeight = FontWeights.SemiBold;
        return heading;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        Foreground = Ink(52, 40, 28),
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static SolidColorBrush Ink(byte red, byte green, byte blue) =>
        new(Color.FromArgb(255, red, green, blue));
}
