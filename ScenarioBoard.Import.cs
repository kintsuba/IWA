using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    private const int ImportBatchLimit = 10;
    private readonly Button _importButton = Button("＋ シナリオを追加", ButtonRole.Standard, accessibleName: "シナリオを追加");
    private readonly TextBlock _importStatus = Text("", 16, Muted, role: FontRole.Status);
    private bool _importing;

    private void ConfigureImport()
    {
        _importStatus.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_importStatus, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _importStatus.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            _importStatus.Visibility = _importStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible);
        AllowDrop = true;
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        const string help = "ZIPなどの書庫や、展開済みのシナリオの Summary.wsm / Summary.xml を選択します。\n"
            + "フォルダーや書庫を貼り紙にドラッグしても追加できます。";
        AutomationProperties.SetHelpText(_importButton, help);
        ToolTipService.SetToolTip(_importButton, help);
        _importButton.Click += async (_, _) => await ChooseImportAsync();
        DragOver += (_, args) =>
        {
            if (_starting || _importing || !args.DataView.Contains(StandardDataFormats.StorageItems))
                return;
            args.AcceptedOperation = DataPackageOperation.Copy;
            args.DragUIOverride.Caption = "シナリオを追加";
            args.Handled = true;
        };
        Drop += async (_, args) =>
        {
            if (_starting || _importing || !args.DataView.Contains(StandardDataFormats.StorageItems))
                return;
            var deferral = args.GetDeferral();
            args.AcceptedOperation = DataPackageOperation.Copy;
            args.Handled = true;
            IReadOnlyList<IStorageItem>? items = null;
            try { items = await args.DataView.GetStorageItemsAsync(); }
            catch (Exception error)
            {
                if (!_lifetime.IsCancellationRequested) _status.Text = $"受け取った項目を開けませんでした。{error.Message}";
            }
            finally { deferral.Complete(); }
            if (items is not null)
            {
                try { await ImportItemsAsync(items); }
                catch (Exception error)
                {
                    if (!_lifetime.IsCancellationRequested) _status.Text = $"取り込めませんでした。{error.Message}";
                }
            }
        };
    }

    private async Task ChooseImportAsync()
    {
        if (_starting || _importing || XamlRoot is not { } root) return;
        var window = Microsoft.UI.Win32Interop.GetWindowFromWindowId(root.ContentIslandEnvironment.AppWindowId);
        _importButton.IsEnabled = false;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            foreach (string extension in new[] { ".zip", ".wsn", ".wsm", ".xml", ".cab", ".lzh", ".lha" })
                picker.FileTypeFilter.Add(extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
            await ImportItemsAsync(await picker.PickMultipleFilesAsync());
        }
        catch (Exception error)
        {
            if (!_lifetime.IsCancellationRequested) _status.Text = $"取り込む項目を選べませんでした。{error.Message}";
        }
        finally { _importButton.IsEnabled = !_importing && !_starting; }
    }

    private static bool IsLocalImport(string path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try
        {
            return Path.GetPathRoot(path) is { } drive &&
                new DriveInfo(drive).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram or DriveType.CDRom;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }

    private async Task ImportItemsAsync(IReadOnlyList<IStorageItem> items)
    {
        if (items.Count == 0 || _starting || _importing || _lifetime.IsCancellationRequested || XamlRoot is not { } root) return;
        string? destination = _collection.SelectedIndex == 0 ? _folder?.DirectoryPath : _directory;
        if (destination is null || !IsLocalImport(destination) || !Directory.Exists(destination))
        {
            _status.Text = "取り込み先には既存のローカルフォルダーを指定してください。";
            return;
        }
        if (items.Count > ImportBatchLimit)
        {
            _status.Text = $"一度に取り込める項目は{ImportBatchLimit}個までです。";
            return;
        }

        var cancellation = _lifetime.Token;
        _importing = true;
        _importStatus.Text = "";
        UpdateImportControls();
        try
        {
            _status.Text = "取り込めるシナリオを確認しています…";
            var failures = new List<string>();
            var candidates = new List<(string Name, string Path, ScenarioImportInspection Inspection)>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!IsLocalImport(item.Path) || Path.GetExtension(item.Path).Equals(".url", StringComparison.OrdinalIgnoreCase))
                {
                    failures.Add($"{item.Name}：ローカルのシナリオファイルではありません。");
                    continue;
                }
                if (!visited.Add(item.Path)) continue;
                try
                {
                    var inspected = await EngineClient.InspectScenarioImportAsync(item.Path, cancellation);
                    if (inspected.Titles.Length == 0)
                    {
                        failures.Add($"{item.Name}：読み取れるシナリオがありません。");
                        continue;
                    }
                    candidates.Add((item.Name, item.Path, inspected));
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    failures.Add($"{item.Name}：{ImportReason(error)}");
                }
            }
            if (candidates.Count == 0)
            {
                _status.Text = "取り込めるシナリオはありませんでした。";
                await ShowImportResultAsync(root, _status.Text, failures);
                return;
            }
            int total = candidates.Sum(candidate => candidate.Inspection.Titles.Length);
            var lines = new List<string>();
            foreach (var entry in candidates)
            {
                lines.Add($"{entry.Name}（{entry.Inspection.Titles.Length}作品）");
                lines.AddRange(entry.Inspection.Titles.Take(3).Select(title => $"　{title}"));
                if (entry.Inspection.Titles.Length > 3)
                    lines.Add($"　ほか{entry.Inspection.Titles.Length - 3}作品");
            }
            var preview = Stack(0, Text(string.Join(Environment.NewLine, lines), BodySize, Ink, role: FontRole.Dialog));
            if (failures.Count > 0)
                preview.Children.Add(ImportSkippedSection(failures, separate: true));
            var confirmation = ImportDialog(root, $"{total}作品を取り込みますか？",
                Stack(10, Text("取り込み先", NoteSize, AccentText, role: FontRole.Dialog),
                    new Border
                    {
                        Background = CaptionPaper, BorderBrush = Edge, BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(2), Padding = new Thickness(10, 7, 10, 7),
                        Child = Text(destination, NoteSize, Ink, role: FontRole.Dialog)
                    },
                    Text("元のファイルは変更せず、同名のフォルダーには上書きしません。",
                        NoteSize, Muted, role: FontRole.Dialog),
                    ImportScroll(preview, root, "取り込む作品と除外項目")),
                close: "キャンセル", primary: "取り込む");
            if (await confirmation.ShowAsync() != ContentDialogResult.Primary)
            {
                _status.Text = "";
                _importStatus.Text = "取り込みをキャンセルしました。";
                return;
            }

            _status.Text = "シナリオを取り込んでいます…";
            int imported = 0;
            bool resultUnknown = false;
            foreach (var entry in candidates)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    imported += await EngineClient.ImportScenarioAsync(
                        entry.Path, entry.Inspection.Revision, destination, cancellation);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    resultUnknown |= error is EngineDisconnectedException;
                    failures.Add($"{entry.Name}：{ImportReason(error)}");
                }
            }

            if (imported > 0 || resultUnknown) await LoadAsync(preserveFolder: true);
            _status.Text = "";
            _importStatus.Text = imported > 0
                ? _folder is null ? $"{imported}作品を取り込みましたが、貼り紙を読み直せませんでした。"
                    : $"{imported}作品を取り込みました。"
                : resultUnknown ? "取り込み結果を確認できませんでした。貼り紙を確認してください。": "取り込めませんでした。";
            if (failures.Count > 0) await ShowImportResultAsync(root, _importStatus.Text, failures);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            _importing = false;
            if (!cancellation.IsCancellationRequested) UpdateImportControls();
        }
    }

    private static string ImportReason(Exception error)
    {
        string message = error.Message;
        if (message.Contains("unknown command", StringComparison.OrdinalIgnoreCase))
            return "このエンジンはシナリオの取り込みに対応していません。";
        if (message.Contains("unsupported scenario input", StringComparison.OrdinalIgnoreCase))
            return "対象外の形式です。フォルダー、Summary.wsm / Summary.xml、WSN、ZIP、CAB、LZH / LHAを選んでください。";
        if (message.Contains("source changed after inspection", StringComparison.OrdinalIgnoreCase))
            return "確認後に元の内容が変わりました。もう一度選んでください。";
        return message;
    }

    private void UpdateImportControls()
    {
        _importButton.IsEnabled = !_importing && !_starting;
        _chooseDirectory.IsEnabled = _entries.IsEnabled = _search.IsEnabled = _sort.IsEnabled =
            _collection.IsEnabled = _level.IsEnabled = _targetLevel.IsEnabled = _filterButton.IsEnabled = !_importing;
        if (_importing) _up.IsEnabled = false;
        else if (_collection.SelectedIndex == 0) _up.IsEnabled = _folder?.Parent is not null;
    }

    private static Border ImportSkippedSection(IReadOnlyList<string> lines, bool separate)
    {
        var heading = Text($"取り込まない項目（{lines.Count}件）", NoteSize, Muted, role: FontRole.Dialog);
        heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        var content = Stack(5, heading);
        foreach (string line in lines)
            content.Children.Add(Text(line, NoteSize, Muted, role: FontRole.Dialog));
        return new Border
        {
            Margin = new Thickness(0, separate ? 12 : 0, 0, 0),
            Padding = new Thickness(10, 8, 10, 8),
            Background = CaptionPaper, BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0),
            Child = content
        };
    }

    private static StackPanel ImportScroll(UIElement content, XamlRoot root, string name)
    {
        var hint = Text("スクロールしてすべて表示", NoteSize, Muted, role: FontRole.Dialog);
        hint.HorizontalAlignment = HorizontalAlignment.Right;
        hint.Visibility = Visibility.Collapsed;
        var scroll = new ScrollViewer
        {
            Content = content, Padding = new Thickness(0, 0, 6, 0),
            IsTabStop = true,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            MaxHeight = Math.Clamp(root.Size.Height * 0.29, 90, 230)
        };
        AutomationProperties.SetName(scroll, name);
        AutomationProperties.SetAutomationId(scroll, "ScenarioImportList");
        void UpdateHint() => hint.Visibility = scroll.ScrollableHeight > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        scroll.RegisterPropertyChangedCallback(ScrollViewer.ScrollableHeightProperty, (_, _) => UpdateHint());
        scroll.Loaded += (_, _) => UpdateHint();
        return Stack(3, hint, scroll);
    }

    private static ContentDialog ImportDialog(XamlRoot root, string title, UIElement content,
        string close, string primary = "")
    {
        var dialog = new PartyFundsDialog.LedgerConfirmationDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text(title, 22, AccentText, role: FontRole.Heading), Content = content,
            PrimaryButtonText = primary, CloseButtonText = close, DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, title);
        dialog.Resources["ContentDialogTopOverlay"] = PopupPaper;
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = Edge;
        // Keep Cancel as the keyboard default without giving it WinUI's accent colors.
        dialog.Resources["AccentButtonBackgroundPointerOver"] = PaperHover;
        dialog.Resources["AccentButtonBackgroundPressed"] = PaperPressed;
        dialog.Resources["AccentButtonForegroundPointerOver"] = Ink;
        dialog.Resources["AccentButtonForegroundPressed"] = Ink;
        return dialog;
    }

    private static async Task ShowImportResultAsync(XamlRoot root, string summary, List<string> lines)
    {
        await ImportDialog(root, summary,
            ImportScroll(ImportSkippedSection(lines, separate: false), root, "取り込まなかった項目"),
            close: "閉じる").ShowAsync();
    }
}


internal sealed record ScenarioImportInspection(string Revision, string[] Titles);
