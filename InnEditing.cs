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
        if (!committed.SupportsInnEditSessions)
        {
            if (File.Exists(Marker(path))) throw new LocalizedException(L.Get("Error.InnRecovery"));
            return (null, committed);
        }

        string marker = Marker(path);
        if (!File.Exists(marker) && (autoSave || committed.HasCheckpoint)) return (null, committed);
        // No recovery marker or lock is created before compatibility checks.
        if (File.Exists(marker))
        {
            string savedId = File.ReadAllText(marker).Trim();
            if (!Guid.TryParseExact(savedId, "N", out _) || savedId != savedId.ToLowerInvariant())
                throw new LocalizedException(L.Get("Error.InnRecovery"));
            // A stale marker with no working session is recovered below.
            try { await EngineClient.PreflightAsync(path, savedId); }
            catch (EngineFailure e) when (e.Code == "inn.edit_missing") { await EngineClient.PreflightAsync(path); }
        }
        else await EngineClient.PreflightAsync(path);
        FileStream lease;
        try { lease = new FileStream(marker + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error)
        {
            throw new LocalizedException(L.Get("Error.InnLocked"), error);
        }
        bool keepLease = false;
        try
        {
            if (File.Exists(marker))
            {
                string existingId = File.ReadAllText(marker).Trim();
                if (!Guid.TryParseExact(existingId, "N", out _) || existingId != existingId.ToLowerInvariant())
                    throw new LocalizedException(L.Get("Error.InnRecovery"));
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

    internal enum ExitChoice { Cancel, Save, Discard }

    internal sealed class Coordinator : IDisposable
    {
        private InnEditing? _active;
        internal bool IsActive => _active is not null;
        internal string? IdFor(string path) => _active is { } edit && edit.Path == path ? edit.Id : null;

        internal async Task<InnView?> PrepareAsync(string path, InnView committed, bool autoSave)
        {
            if (_active is { } active)
            {
                if (active.Path == path) return null;
                throw new LocalizedException(L.Get("Error.InnCloseFirst"));
            }
            if (!committed.SupportsInnEditSessions)
            {
                if (File.Exists(Marker(path))) throw new LocalizedException(L.Get("Error.InnRecovery"));
                return null;
            }
            var (editing, working) = await OpenAsync(path, committed, autoSave);
            _active = editing;
            return editing is null ? null : working;
        }

        internal async Task<bool> FinishAsync(Func<Task<ExitChoice>> confirm,
            Func<string, InnView?, Task> closed)
        {
            if (_active is not { } active) return true;
            var status = await active.StatusAsync();
            var working = status.Inn!;
            if (working.HasCheckpoint)
            {
                // Keep the recovery marker for the explicitly suspended adventure.
                Release(active, forget: false);
                return true;
            }
            var choice = status.Dirty ? await confirm() : ExitChoice.Discard;
            if (choice == ExitChoice.Cancel) return false;
            var result = choice == ExitChoice.Save ? await active.CommitAsync(working.Revision)
                : await active.DiscardAsync(working.Revision);
            if (!result.Closed)
                throw new LocalizedException(result.Committed ? L.Get("Error.InnSavedOpen")
                    : L.Get("Error.InnCloseFailed"));
            Release(active, forget: true);
            await closed(active.Path, result.Inn);
            return true;
        }

        internal async Task<bool> CommitForSnapshotAsync(string path, InnSnapshot slot,
            Func<Task<InnSnapshot[]>> list, Action<InnView> committed)
        {
            if (_active is not { } active || active.Path != path) return false;
            var work = await active.StatusAsync();
            var preflight = (await list()).FirstOrDefault(item => item.Slot == slot.Slot && item.Exists);
            if (preflight?.Revision != slot.Revision || (preflight is not null) != slot.Exists)
                throw new InnConflictException(L.Get("Error.SnapshotUpdated"));
            var result = await active.CommitAsync(work.Inn!.Revision);
            if (!result.Committed || result.Inn is not { } view)
                throw new LocalizedException(L.Get("Error.InnSaveFailed"));
            // Publish the committed view even when the edit could not close.
            committed(view);
            if (!result.Closed)
                throw new LocalizedException(L.Get("Error.InnNotRecorded"));
            Release(active, forget: true);
            return true;
        }

        private void Release(InnEditing active, bool forget)
        {
            if (forget) active.Forget();
            active.Dispose();
            _active = null;
        }

        public void Dispose() => _active?.Dispose();
    }

    internal static async Task NotifyAsync(XamlRoot root, string title, string message)
    {
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text(title, 22, AccentText, role: FontRole.Heading),
            Content = Text(message, 16, Ink, role: FontRole.Dialog), CloseButtonText = "OK",
            DefaultButton = ContentDialogButton.Close
        };
        await dialog.ShowAsync();
    }

    internal static async Task<ContentDialogResult> AskToCloseAsync(XamlRoot root)
    {
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text("宿の変更を保存しますか？", 22, AccentText, role: FontRole.Heading),
            Content = Text("オートセーブがオフのため、まだ保存していない変更があります。", 16, Ink, role: FontRole.Dialog),
            PrimaryButtonText = "保存する", SecondaryButtonText = "保存しない",
            CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, "宿の変更を保存しますか？");
        return await dialog.ShowAsync();
    }
}
