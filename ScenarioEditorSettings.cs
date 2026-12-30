using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal static class ScenarioEditorSettings
{
    internal static UIElement Control(FrameworkElement screen, string? original, Action<string?> changed,
        ContentDialog? dialog = null)
    {
        string? path = original;
        const string label = "シナリオエディタ";
        var selected = new CenteredEntry
        {
            IsReadOnly = true, Text = path ?? "未設定", TextWrapping = TextWrapping.Wrap,
            MinWidth = 0
        };
        StyleEntry(selected, NoteSize, FieldHeight);
        AutomationProperties.SetName(selected, "シナリオエディタの実行ファイル");
        AutomationProperties.SetAutomationId(selected, "ScenarioEditorPath");
        var choose = Button("変更…", ButtonRole.Standard, accessibleName: "シナリオエディタを選択");
        var reset = Button("設定を解除", ButtonRole.Subtle, accessibleName: "シナリオエディタの設定を解除");
        AutomationProperties.SetAutomationId(choose, "ScenarioEditorChoose");
        AutomationProperties.SetAutomationId(reset, "ScenarioEditorReset");
        var hint = Text("ユーティリティ・デバッグモードの貼紙から、展開済みのシナリオを開けます。", NoteSize, Muted, role: FontRole.Status);
        hint.TextWrapping = TextWrapping.Wrap;
        var errorText = Text("", NoteSize, Muted, role: FontRole.Status);
        errorText.TextWrapping = TextWrapping.Wrap;
        errorText.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(errorText, AutomationLiveSetting.Polite);
        void Refresh()
        {
            selected.Text = path ?? "未設定";
            reset.IsEnabled = path is not null;
        }
        void SetPath(string? value)
        {
            path = value;
            changed(value);
            errorText.Visibility = Visibility.Collapsed;
            Refresh();
        }
        reset.Click += (_, _) => SetPath(null);
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = reset.IsEnabled = false;
            if (dialog is not null) dialog.IsPrimaryButtonEnabled = false;
            try
            {
                errorText.Visibility = Visibility.Collapsed;
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".exe");
                WinRT.Interop.InitializeWithWindow.Initialize(picker,
                    Microsoft.UI.Win32Interop.GetWindowFromWindowId(screen.XamlRoot.ContentIslandEnvironment.AppWindowId));
                if (await picker.PickSingleFileAsync() is { Path.Length: > 0 } file)
                {
                    if (ScenarioEditor.ExecutableProblem(file.Path) is string problem)
                    {
                        errorText.Text = problem;
                        errorText.Visibility = Visibility.Visible;
                    }
                    else SetPath(file.Path);
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not select scenario editor: {0}", error);
                errorText.Text = "エディタを選択できませんでした。";
                errorText.Visibility = Visibility.Visible;
            }
            finally
            {
                choose.IsEnabled = true;
                if (dialog is not null) dialog.IsPrimaryButtonEnabled = true;
                Refresh();
            }
        };
        Refresh();
        var actions = Stack(8, choose, reset);
        actions.Orientation = Orientation.Horizontal;
        var card = new SettingsCard
        {
            Header = Text(label, BodySize, role: FontRole.FieldLabel),
            Content = Stack(4, selected, actions, hint, errorText),
            ContentAlignment = ContentAlignment.Vertical,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 10, 8)
        };
        if (!UseContrastTheme)
        {
            card.Background = PopupPaper;
            card.BorderBrush = Edge;
        }
        return card;
    }
}
