using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

/// <summary>Open only an existing, unpacked scenario with a player-configured .exe.</summary>
internal static class ScenarioEditor
{
    internal static string? ScenarioProblem(ScenarioView work)
    {
        if (work.IsArchive || work.IsPacked)
            return "圧縮形式は未対応";
        if (work.Missing || work.Unreadable)
            return "シナリオを読み込めません";
        if (!Path.IsPathFullyQualified(work.Path) ||
            !new[] { "Summary.wsm", "Summary.xml" }.Contains(Path.GetFileName(work.Path), StringComparer.OrdinalIgnoreCase))
            return "未対応のシナリオ形式";
        string? folder = Path.GetDirectoryName(work.Path);
        if (folder is null || !Directory.Exists(folder) || !File.Exists(work.Path))
            return "シナリオが見つかりません";
        return null;
    }

    internal static string? ExecutableProblem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "エディタ未設定";
        if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return "実行ファイルを指定してください";
        if (!File.Exists(path)) return "エディタが見つかりません";
        return null;
    }

    internal static ProcessStartInfo BuildStartInfo(ScenarioView work, string? executable, string? cwxpath=null)
    {
        if ((ScenarioProblem(work) ?? ExecutableProblem(executable)) is string problem)
            throw new InvalidOperationException(problem);
        // A scenario name is data, not a command line. Pass its real folder as
        // one argument, without a shell or temporary extraction directory.
        string editor = Path.GetFullPath(executable!);
        var start = new ProcessStartInfo(editor)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(editor)!
        };
        start.ArgumentList.Add(Path.GetFullPath(Path.GetDirectoryName(work.Path)!));
        if (cwxpath is not null)
        {
            if (cwxpath.Length>1024 || !System.Text.RegularExpressions.Regex.IsMatch(cwxpath,@"\A(?:area|battle|package):id:-?[0-9]+(?:/(?:menucard|enemycard):[0-9]+)?/event:[0-9]+(?:/:[0-9]+)*\z"))
                throw new InvalidOperationException("確認できないCWXPathです。");
            start.ArgumentList.Add(cwxpath);
        }
        return start;
    }
}

internal sealed partial class ScenarioBoard
{
    private MenuFlyout? _editorMenu;
    private MenuFlyoutItem? _editorAction;
    private ScenarioView? _editorWork;

    private void ConfigureScenarioEditor(ScenarioView work, MenuFlyout menu)
    {
        var item = new MenuFlyoutItem
        {
            Text = "エディタで開く", Icon = Icon(Symbol.Edit),
            FontFamily = UiFonts.For(FontRole.Button), FontSize = UiFonts.Size(FontRole.Button, 16)
        };
        AutomationProperties.SetAutomationId(item, "ScenarioOpenEditor");
        _editorMenu = menu;
        _editorWork = work;
        _editorAction = item;
        menu.Items.Add(item);
        long openedVersion = NumericDisplay.ModeVersion;
        menu.Opening += (_, _) =>
        {
            openedVersion = NumericDisplay.ModeVersion;
            if (ReferenceEquals(_editorMenu, menu)) UpdateScenarioEditorAction();
            else item.Visibility = Visibility.Collapsed;
        };
        item.Click += (_, _) =>
        {
            if (!NumericDisplay.UtilityEnabled || openedVersion != NumericDisplay.ModeVersion ||
                _starting || _importing || _loading || !IsLoaded ||
                _shownEntry is not ScenarioView selected || selected.Identity != work.Identity)
                return;
            try
            {
                // Settings may have changed since the menu was opened.
                string? executable = ClientSettings.Load().ScenarioEditorPath;
                using var process = Process.Start(ScenarioEditor.BuildStartInfo(selected, executable));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or NotSupportedException or Win32Exception)
            {
                NotificationHost.Report(this, $"エディタを起動できませんでした。{error.Message}", InfoBarSeverity.Error, error: error);
            }
        };
        UpdateScenarioEditorAction();
    }

    private void UpdateScenarioEditorMode()
    {
        // Existing open flyouts must not keep actions from a prior mode.
        if (_editorMenu?.IsOpen == true) _editorMenu.Hide();
        UpdateScenarioEditorAction();
    }

    private void UpdateScenarioEditorAction()
    {
        if (_editorAction is not { } item || _editorWork is not { } work) return;
        bool enabled = NumericDisplay.UtilityEnabled;
        item.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled)
        {
            item.IsEnabled = false;
            return;
        }
        string? reason = ScenarioEditor.ScenarioProblem(work) ??
            ScenarioEditor.ExecutableProblem(ClientSettings.Load().ScenarioEditorPath);
        item.Text = reason is null ? "エディタで開く" : $"エディタで開く（{reason}）";
        AutomationProperties.SetName(item, item.Text);
        item.IsEnabled = reason is null && !_starting && !_importing && !_loading;
    }
}
