using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class InnEditing(string path, string id, FileStream lease) : IDisposable
{
    internal string Path { get; } = path;
    internal string Id { get; } = id;
    public void Dispose() => lease.Dispose();

    private static string Marker(string path) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "." + System.IO.Path.GetFileName(path) + ".iwa-edit-id");

    internal static async Task<(InnEditing? Editing, InnView Inn)> OpenAsync(string path, InnView committed, bool autoSave)
    {
        if (!committed.SupportsInnEditSessions) return (null, committed);

        string marker = Marker(path);
        if (!File.Exists(marker) && (autoSave || committed.HasCheckpoint)) return (null, committed);
        FileStream lease;
        try { lease = new FileStream(marker + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error)
        {
            throw new InvalidOperationException("この宿の作業は別のIWAで開かれているか、作業ロックを取得できません。", error);
        }
        bool keepLease = false;
        try
        {
            if (File.Exists(marker))
            {
                string existingId = File.ReadAllText(marker).Trim();
                if (!Guid.TryParseExact(existingId, "N", out _) || existingId != existingId.ToLowerInvariant())
                    throw new InvalidOperationException("前回の作業記録を識別できませんでした。確定済みの宿はそのままです。");
                var existing = new InnEditing(path, existingId, lease);
                try
                {
                    var view = (await existing.StatusAsync()).Inn!;
                    keepLease = true;
                    return (existing, view);
                }
                catch (InvalidOperationException error) when (
                    error.Message.EndsWith("inn editing session does not exist", StringComparison.Ordinal))
                {
                    existing.Forget();
                }
            }

            // Do not move checkpoints created in auto mode into a new editing session.
            if (autoSave || committed.HasCheckpoint) return (null, committed);
            var editing = new InnEditing(path, Guid.NewGuid().ToString("N"), lease);
            using (var stream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream))
                writer.Write(editing.Id);
            var initial = await EngineClient.EditAsync("inn_edit_begin", path, editing.Id, committed.Revision);
            keepLease = true;
            return (editing, initial.Inn!);
        }
        finally { if (!keepLease) lease.Dispose(); }
    }

    internal Task<InnEditStatus> StatusAsync() => EngineClient.EditAsync("inn_edit_status", Path, Id);
    internal Task<InnEditStatus> CommitAsync(string revision) => EngineClient.EditAsync("inn_edit_commit", Path, Id, revision);
    internal Task<InnEditStatus> DiscardAsync(string revision) => EngineClient.EditAsync("inn_edit_discard", Path, Id, revision);

    internal void Forget()
    {
        string marker = Marker(Path);
        if (File.Exists(marker) && File.ReadAllText(marker).Trim() == Id) File.Delete(marker);
    }

    internal static async Task NotifyAsync(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text(title, 22, AccentText, role: FontRole.Heading),
            Content = Text(message, 16, Ink, role: FontRole.Dialog), CloseButtonText = "閉じる"
        };
        dialog.Resources["ContentDialogTopOverlay"] = PopupPaper;
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = Edge;
        await dialog.ShowAsync();
    }

    internal static async Task<ContentDialogResult> AskToCloseAsync(XamlRoot root)
    {
        var dialog = new PartyFundsDialog.LedgerConfirmationDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text("宿の変更を保存しますか？", 22, AccentText, role: FontRole.Heading),
            Content = Text("オートセーブがオフのため、まだ保存していない変更があります。", 16, Ink, role: FontRole.Dialog),
            PrimaryButtonText = "保存する", SecondaryButtonText = "保存せずに閉じる",
            CloseButtonText = "戻る", DefaultButton = ContentDialogButton.Close
        };
        dialog.Resources["ContentDialogTopOverlay"] = PopupPaper;
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = Edge;
        AutomationProperties.SetName(dialog, "宿の変更を保存しますか？");
        return await dialog.ShowAsync();
    }
}