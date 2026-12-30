using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class ScenarioAttachmentReader : Grid
{
    private readonly ComboBox _files = new() { HorizontalAlignment = HorizontalAlignment.Stretch };

    internal ScenarioAttachmentReader(ScenarioView work, string[] paths, CancellationToken cancellation, ScenarioArchiveDetails? session = null)
    {
        RowSpacing = 8;
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new());
        var text = Text(paths.Length == 0 ? "このシナリオに添付文書はありません。" : "", 18);
        text.IsTextSelectionEnabled = true;
        AutomationProperties.SetAutomationId(text, "ScenarioDocument");
        var scroll = new ScrollViewer { Content = text, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AutomationProperties.SetAutomationId(scroll, "ScenarioDocumentReader");
        AutomationProperties.SetName(scroll, "添付文書の本文");
        SetRow(scroll, 1);
        Children.Add(scroll);
        if (paths.Length == 0) return;

        StylePaperComboBox(_files);
        AutomationProperties.SetName(_files, "添付文書を選ぶ");
        var fileNames=paths.Select(path=>Path.GetFileName(path)).ToArray();
        _files.ItemsSource=fileNames;
        FormSizing.Selector(_files,fileNames,"長めの添付文書のファイル名を確認する.txt");
        Children.Add(FormSizing.LeftField(_files));
        int generation = 0;
        _files.SelectionChanged += async (_, _) =>
        {
            int selected = _files.SelectedIndex;
            if (selected < 0 || cancellation.IsCancellationRequested) return;
            int request = ++generation;
            text.Text = "読み込んでいます…";
            string content;
            try { content = await ScenarioFiles.ReadAttachmentAsync(work, paths[selected], cancellation, session); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or EngineFailure or EngineDisconnectedException or LocalizedException)
            {
                content = "添付文書を読み込めませんでした。";
            }
            if (cancellation.IsCancellationRequested || request != generation) return;
            text.Text = content;
            scroll.ChangeView(null, 0, null, disableAnimation: true);
        };
        Loaded += (_, _) => { if (_files.SelectedIndex < 0) _files.SelectedIndex = 0; };
    }
}
