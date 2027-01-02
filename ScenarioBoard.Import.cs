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
    private readonly Button _importButton = Button("シナリオを追加", ButtonRole.Standard, accessibleName: "シナリオを追加");
    private bool _importing;
    private bool CanImport => !_starting && !_importing && !_loading && !_utilityRecordBusy && !_lifetime.IsCancellationRequested && XamlRoot is not null;

    private void ConfigureImport()
    {
        AllowDrop = true;
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        const string help = "ZIPなどの書庫や、展開済みのシナリオの Summary.wsm / Summary.xml を選択します。\n"
            + "フォルダーや書庫を貼紙にドラッグしても追加できます。Webのリンクは、先にブラウザーでファイルを入手してください。";
        AutomationProperties.SetHelpText(_importButton, help);
        PadNavigation.Bind(_importButton, async () => await ChooseImportAsync());
        DragOver += (_, args) =>
        {
            args.Handled = true;
            args.AcceptedOperation = DataPackageOperation.None;
            if (!CanImport) return;
            string? rejection = ScenarioImportPolicy.DropRejection(args.DataView);
            if (rejection is not null)
            {
                ShowDropRejection(rejection);
                args.DragUIOverride.Caption = L.Get(rejection);
                return;
            }
            args.AcceptedOperation = DataPackageOperation.Copy;
            args.DragUIOverride.Caption = "シナリオを追加";
        };
        Drop += async (_, args) =>
        {
            args.Handled = true;
            args.AcceptedOperation = DataPackageOperation.None;
            if (!CanImport) return;
            string? rejection = ScenarioImportPolicy.DropRejection(args.DataView);
            if (rejection is not null)
            {
                ShowDropRejection(rejection);
                return;
            }

            args.AcceptedOperation = DataPackageOperation.Copy;
            var deferral = args.GetDeferral();
            bool completed = false;
            void CompleteDrop()
            {
                if (completed) return;
                completed = true;
                deferral.Complete();
            }
            // Reserve the board before awaiting the shell's items, and complete
            // the drag as soon as they are received (not after confirmation).
            try
            {
                await RunImportAsync(async () =>
                {
                    try { return await args.DataView.GetStorageItemsAsync(); }
                    finally { CompleteDrop(); }
                }, "Error.ImportReceive", fromPicker: false);
            }
            finally { CompleteDrop(); }
        };
    }

    private void ShowDropRejection(string key)
    {
        // Rejected drag payloads may never raise Drop; announce once per page.
        string explanation = L.Get(key);
        NotificationHost.Report(this, explanation, InfoBarSeverity.Warning, onceKey: "drop:" + key);
    }

    private async Task ChooseImportAsync()
    {
        if (!CanImport || XamlRoot is not { } root) return;
        await RunImportAsync(async () =>
        {
            var window = Microsoft.UI.Win32Interop.GetWindowFromWindowId(root.ContentIslandEnvironment.AppWindowId);
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            foreach (string extension in new[] { ".zip", ".wsn", ".wsm", ".xml", ".cab", ".lzh", ".lha", ".7z" })
                picker.FileTypeFilter.Add(extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
            return await picker.PickMultipleFilesAsync();
        }, "Error.ImportPick", fromPicker: true);
    }

    private async Task RunImportAsync(Func<Task<IReadOnlyList<IStorageItem>>> receive, string receiveError, bool fromPicker)
    {
        // Only called after CanImport on the UI thread, before any await.
        _importing = true;
        try
        {
            UpdateImportControls();
            IReadOnlyList<IStorageItem> items;
            try { items = await receive(); }
            catch (Exception error)
            {
                if (!_lifetime.IsCancellationRequested) NotificationHost.Report(this, L.Format(receiveError, ErrorMessages.Describe(error)), InfoBarSeverity.Error, error: error);
                return;
            }
            if (_lifetime.IsCancellationRequested) return;
            if (items.Count == 0)
            {
                if (fromPicker) NotificationHost.Report(this, L.Get("Error.ImportCancelled"), InfoBarSeverity.Informational);
                else NotificationHost.Report(this, L.Get("Error.ImportDropUnsupported"), InfoBarSeverity.Warning);
                return;
            }
            await ImportItemsAsync(items);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!_lifetime.IsCancellationRequested)
            {
                NotificationHost.Report(this, L.Format("Error.ImportFailed", ErrorMessages.Import(error)), InfoBarSeverity.Error, error: error);
            }
        }
        finally
        {
            _importing = false;
            if (!_lifetime.IsCancellationRequested) UpdateImportControls();
        }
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
        if (items.Count == 0 || _starting || _lifetime.IsCancellationRequested || XamlRoot is not { } root) return;
        string? destination = _scope == 0 ? _folder?.DirectoryPath : _directory;
        if (destination is null || !IsLocalImport(destination) || !Directory.Exists(destination))
        {
            NotificationHost.Report(this, L.Get("Error.ImportDestination"), InfoBarSeverity.Warning);
            return;
        }
        if (items.Count > ScenarioImportPolicy.BatchLimit)
        {
            NotificationHost.Report(this, L.Format("Error.ImportLimit", ScenarioImportPolicy.BatchLimit), InfoBarSeverity.Warning);
            return;
        }

        const string inspecting = "取り込めるシナリオを確認しています…";
        const string importing = "シナリオを取り込んでいます…";
        string? previousStatus = null;
        void ShowProgress(string message)
        {
            previousStatus = _status.Text;
            _status.Text = message;
        }
        void EndProgress()
        {
            if (previousStatus is not null && (_status.Text == inspecting || _status.Text == importing))
                _status.Text = previousStatus;
            previousStatus = null;
        }

        var cancellation = _lifetime.Token;
        try
        {
            ShowProgress(inspecting);
            var failures = new List<string>();
            var candidates = new List<(string Name, string Path, ScenarioImportInspection Inspection)>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                cancellation.ThrowIfCancellationRequested();
                string? rejection = ScenarioImportPolicy.ItemRejection(item.Path, item is StorageFolder, IsLocalImport(item.Path));
                if (rejection is not null)
                {
                    failures.Add(L.Format("Error.ImportItem", item.Name, L.Get(rejection)));
                    continue;
                }
                if (!visited.Add(item.Path)) continue;
                try
                {
                    var inspected = await EngineClient.InspectScenarioImportAsync(item.Path, cancellation);
                    if (inspected.Titles.Length == 0)
                    {
                        failures.Add(L.Format("Error.ImportItem", item.Name, L.Get("Error.ImportUnreadable")));
                        continue;
                    }
                    candidates.Add((item.Name, item.Path, inspected));
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    failures.Add(L.Format("Error.ImportItem", item.Name, ErrorMessages.Import(error)));
                }
            }
            EndProgress();
            if (candidates.Count == 0)
            {
                await ShowImportResultAsync(root, L.Get("Error.ImportEmpty"), failures);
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
            // Only advertise this choice after the negotiated engine validated
            // the original archive bytes. Old engines retain the old dialog.
            var keepArchiveLabel = Text("書庫は展開せずに追加する", 16, Ink, role: FontRole.Button);
            keepArchiveLabel.TextWrapping = TextWrapping.Wrap;
            var keepArchive = new PointerCheckBox { Content = keepArchiveLabel, IsChecked = false,
                VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 0,
                MaxWidth = Math.Max(200, root.Size.Width - 120),
                Visibility = candidates.Any(entry => entry.Inspection.ArchiveRevision is not null)
                    ? Visibility.Visible : Visibility.Collapsed };
            AutomationProperties.SetName(keepArchive, "書庫は展開せずに追加する");
            AutomationProperties.SetAutomationId(keepArchive, "ScenarioImportKeepArchive");
            var confirmation = ImportDialog(root, $"{total}作品を取り込みますか？",
                Stack(10, Text("取り込み先", NoteSize, AccentText, role: FontRole.Dialog),
                    new Border
                    {
                        Background = CaptionPaper, BorderBrush = Edge, BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(2), Padding = new Thickness(10, 7, 10, 7),
                        Child = Text(destination, NoteSize, Ink, role: FontRole.Dialog)
                    },
                    Text("元のファイルは変更せず、同名のファイルやフォルダーには上書きしません。",
                        NoteSize, Muted, role: FontRole.Dialog),
                    keepArchive,
                    ImportScroll(preview, root, "取り込む作品と除外項目")),
                close: "キャンセル", primary: "取り込む");
            if (await confirmation.ShowAsync() != ContentDialogResult.Primary)
            {
                NotificationHost.Report(this, L.Get("Error.ImportCancelled"), InfoBarSeverity.Informational);
                return;
            }

            ShowProgress(importing);
            int imported = 0;
            bool resultUnknown = false;
            foreach (var entry in candidates)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    imported += await EngineClient.ImportScenarioAsync(
                        entry.Path, entry.Inspection.Revision, destination, cancellation,
                        keepArchive.IsChecked == true ? entry.Inspection.ArchiveRevision : null);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    resultUnknown |= error is EngineDisconnectedException;
                    failures.Add(L.Format("Error.ImportItem", entry.Name, ErrorMessages.Import(error)));
                }
            }

            EndProgress();
            if (imported > 0 || resultUnknown) await LoadAsync(preserveFolder: true);
            UpdateScanStatus();
            if (cancellation.IsCancellationRequested) return;
            string result = imported > 0
                ? _folder is null ? L.Format("Error.ImportReload", imported)
                    : $"{imported}作品を取り込みました。"
                : resultUnknown ? L.Get("Error.ImportUnknown") : L.Get("Error.ImportNone");
            if (imported > 0 && failures.Count == 0 && !resultUnknown && _folder is not null)
                NotificationHost.Report(this, result, InfoBarSeverity.Success);
            else
            {
                if (failures.Count > 0) await ShowImportResultAsync(root, result, failures);
                else NotificationHost.Report(this, result, imported > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Error);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally { EndProgress(); }
    }

    private void UpdateImportControls()
    {
        _importButton.IsEnabled = !_importing && !_starting && !_loading && !_utilityRecordBusy;
        UpdateBoardControls();
        UpdateEntryAction();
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

    private static CenteredActionDialog ImportDialog(XamlRoot root, string title, UIElement content,
        string close, string primary = "")
    {
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text(title, 22, AccentText, role: FontRole.Heading), Content = content,
            PrimaryButtonText = primary, CloseButtonText = close, DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, title);
        return dialog;
    }

    private static async Task ShowImportResultAsync(XamlRoot root, string summary, List<string> lines)
    {
        await ImportDialog(root, summary,
            ImportScroll(ImportSkippedSection(lines, separate: false), root, "取り込まなかった項目"),
            close: "OK").ShowAsync();
    }
}


internal sealed record ScenarioImportInspection(string Revision, string[] Titles, string? ArchiveRevision = null);
