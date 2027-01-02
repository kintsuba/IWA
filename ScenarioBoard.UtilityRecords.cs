using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    private bool _utilityRecordBusy;
    private InnView? _utilityRecordInn;
    private Func<Task<InnView>>? _readUtilityRecordInn;
    private Func<string, string, bool, Task<InnView>>? _setUtilityStamp;

    internal void ConfigureUtilityRecords(InnView inn, Func<Task<InnView>> read,
        Func<string, string, bool, Task<InnView>> setStamp)
    {
        _utilityRecordInn = inn;
        _readUtilityRecordInn = read;
        _setUtilityStamp = setStamp;
    }

    private bool ValidUtilityStamp(ScenarioView work) =>
        NumericDisplay.UtilityEnabled && _setUtilityStamp is not null &&
        _utilityRecordInn is { SupportsUtilityRecords: true, HasCheckpoint: false } &&
        !work.Missing && !work.Unreadable && !string.IsNullOrWhiteSpace(work.Title) &&
        _shownEntry is ScenarioView current && current == work;

    private void ConfigureUtilityStamp(ScenarioView work, MenuFlyout organize, FrameworkElement anchor)
    {
        if (_utilityRecordInn?.SupportsUtilityRecords != true) return;
        var item = new MenuFlyoutItem
        {
            Text = "済印を編集", Icon = Icon(Symbol.Edit),
            FontFamily = UiFonts.For(FontRole.Button), FontSize = UiFonts.Size(FontRole.Button, 16)
        };
        AutomationProperties.SetAutomationId(item, "ScenarioUtilityStamp");
        bool request = false;
        organize.Opening += (_, _) =>
        {
            bool show = ValidUtilityStamp(work) && BoardControlsEnabled;
            if (show && !organize.Items.Contains(item)) organize.Items.Add(item);
            else if (!show && organize.Items.Contains(item)) organize.Items.Remove(item);
        };
        item.Click += (_, _) => request = true;
        organize.Closed += (_, _) =>
        {
            if (!request) return;
            request = false;
            DispatcherQueue.TryEnqueue(async () => await EditUtilityStampAsync(work));
        };
        void ModeChanged()
        {
            if (organize.IsOpen) organize.Hide();
        }
        anchor.Loaded += (_, _) => NumericDisplay.OperationModeChanged += ModeChanged;
        anchor.Unloaded += (_, _) => NumericDisplay.OperationModeChanged -= ModeChanged;
    }

    private async Task EditUtilityStampAsync(ScenarioView work)
    {
        if (_utilityRecordBusy || !BoardControlsEnabled || !ValidUtilityStamp(work) ||
            _readUtilityRecordInn is null || XamlRoot is not { } root || work.Title is not { } title) return;
        long modeVersion = NumericDisplay.ModeVersion;
        bool Current() => !(_lifetime.IsCancellationRequested) && NumericDisplay.ModeVersion == modeVersion &&
            ValidUtilityStamp(work);
        _utilityRecordBusy = true;
        UpdateImportControls();
        try
        {
            _utilityRecordInn = await _readUtilityRecordInn();
            if (!Current()) return;
            string revision = _utilityRecordInn.Revision;
            bool present = await EngineClient.UtilityStampStatusAsync(_innPath, revision, title, _editId);
            if (!Current()) return;
            var content = new StackPanel { Spacing = 8 };
            void Line(string value, bool heading = false)
            {
                var text = Text(value, heading ? 20 : 16, heading ? Ink : Muted,
                    role: heading ? FontRole.Heading : FontRole.Dialog);
                text.TextWrapping = TextWrapping.Wrap;
                content.Children.Add(text);
            }
            Line(title, heading: true);
            if (work.Author is { Length: > 0 } author) Line(author);
            Line(present ? "この作品名の済印があります。" : "この作品名の済印はありません。");
            Line("済印は作品名で管理されます。同じ名前の別作品にも、この変更が反映されます。");
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root, Title = "済印の編集", Content = new ScrollViewer
                {
                    Content = content, HorizontalScrollMode = ScrollMode.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxHeight = Math.Max(120, root.Size.Height - 200)
                },
                PrimaryButtonText = present ? "済印を削除" : "済印を付与",
                CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, "済印の編集");
            void ModeChanged() { if (!Current()) dialog.Hide(); }
            NumericDisplay.OperationModeChanged += ModeChanged;
            ContentDialogResult chosen;
            try { chosen = await dialog.ShowAsync(); }
            finally { NumericDisplay.OperationModeChanged -= ModeChanged; }
            if (chosen != ContentDialogResult.Primary || !Current()) return;
            _utilityRecordInn = await _setUtilityStamp!(revision, title, !present);
            StopContentSearch(); _termCache = new();
            await LoadAsync();
            if (!_lifetime.IsCancellationRequested)
                NotificationHost.Report(this, present ? "済印を削除しました。" : "済印を付与しました。", InfoBarSeverity.Success);
        }
        catch (Exception error)
        {
            if (!_lifetime.IsCancellationRequested)
                NotificationHost.Report(this, ErrorMessages.Describe(error), InfoBarSeverity.Error, error: error);
        }
        finally
        {
            _utilityRecordBusy = false;
            if (!_lifetime.IsCancellationRequested) UpdateImportControls();
        }
    }
}
