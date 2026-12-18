using Microsoft.UI.Xaml;

namespace IWA;

internal sealed partial class MainWindow
{
    private async Task ShowInnSnapshotsAsync(Func<bool> closing, Action openInn, Action resetCamp)
    {
        if (_busy || SelectedInn is not { View: { SupportsInnSnapshots: true, HasCheckpoint: false } } source ||
            _screenHost.XamlRoot is not { } root) return;
        var originScreen = _screenHost.Child;
        _busy = true;
        try
        {
            var current = await EngineClient.GetAsync(source.Path);
            if (closing() || _screenHost.Child != originScreen) return;
            ReplaceInn(source, current, -1);
            if (current.HasCheckpoint || !current.SupportsInnSnapshots)
            {
                openInn();
                return;
            }

            bool multiSlot = current.SupportsInnSnapshotSlots;
            Task<InnSnapshot[]> ListAsync() => multiSlot ? EngineClient.ListSnapshotsAsync(source.Path) : LegacySlotAsync();
            async Task<InnSnapshot[]> LegacySlotAsync() => [await EngineClient.SnapshotStatusAsync(source.Path)];
            var snapshots = await ListAsync();
            if (closing() || _screenHost.Child != originScreen) return;

            async Task ExecuteAsync(InnSnapshotScreen screen, InnSnapshot slot, bool load)
            {
                if (_busy || closing() || _screenHost.Child != screen) return;
                _busy = true;
                try
                {
                    if (load)
                    {
                        if (!await screen.ConfirmLoadAsync(root, slot)) return;
                        if (!await FinishEditingForExitAsync(ownedBusy: true)) return;
                        if (closing() || _screenHost.Child != screen) return;
                        var names = await ReadInnNamesAsync();
                        if (closing() || _screenHost.Child != screen) return;
                        string name = $"{current.Name}（復元）";
                        for (int i = 2; names.Contains(name); i++) name = $"{current.Name}（復元 {i}）";
                        string path = Path.Combine(EngineClient.InnDirectory, $"{Guid.NewGuid():N}.json");
                        var restored = slot.IsAutomatic
                            ? await EngineClient.DuplicateAsync(source.Path, path, name, slot.Revision!)
                            : await EngineClient.RestoreSnapshotAsync(source.Path, path, name, slot, multiSlot);
                        if (closing() || _screenHost.Child != screen) return;
                        SetInns(_inns.Append(new InnEntry(path, restored)), path);
                        await RememberInnAsync(path);
                        if (closing() || _screenHost.Child != screen) return;
                        resetCamp();
                        openInn();
                        return;
                    }

                    if (slot.Exists && !await InnSnapshotScreen.ConfirmOverwriteAsync(root, slot)) return;
                    if (closing() || _screenHost.Child != screen) return;
                    bool justCommitted = await _innEditing.CommitForSnapshotAsync(source.Path, slot, ListAsync, committed =>
                    {
                        current = committed;
                        ReplaceInn(source, committed, -1);
                    });
                    if (!justCommitted && !multiSlot && await EngineClient.SnapshotStatusAsync(source.Path) != slot)
                        throw new InnConflictException("別の操作で手動保存点が更新されました。内容を確認してからやり直してください。");

                    InnSnapshot saved;
                    try { saved = await EngineClient.SaveSnapshotAsync(source.Path, current.Revision, slot, multiSlot); }
                    catch (Exception error) when (justCommitted)
                    {
                        string feedback = L.Format("Error.SnapshotPartial", ErrorMessages.Describe(error));
                        try
                        {
                            snapshots = await ListAsync();
                            if (!closing() && _screenHost.Child == screen)
                                screen.Update(snapshots, slot.Slot, feedback, true, AutosaveOf(source.Path, current));
                        }
                        catch (Exception)
                        {
                            if (!closing() && _screenHost.Child == screen) screen.Feedback(feedback, true);
                        }
                        return;
                    }

                    if (!closing() && _screenHost.Child == screen)
                    {
                        snapshots = [.. snapshots.Where(previous => previous.Slot != saved.Slot), saved];
                        screen.Update(snapshots, slot.Slot, $"{InnSnapshotScreen.SlotNumber(slot.Slot)} にセーブしました。", false, AutosaveOf(source.Path, current));
                    }
                }
                catch (Exception error)
                {
                    if (closing() || _screenHost.Child != screen) return;
                    string feedback = InnSnapshotScreen.ErrorText(error);
                    try
                    {
                        var latest = await EngineClient.GetAsync(source.Path);
                        if (closing() || _screenHost.Child != screen) return;
                        current = latest;
                        ReplaceInn(source, EditIdFor(source.Path) is { } editId ? await EngineClient.GetAsync(source.Path, editId) : latest, -1);
                        if (latest.HasCheckpoint || !latest.SupportsInnSnapshots) { openInn(); return; }
                        snapshots = await ListAsync();
                        if (!closing() && _screenHost.Child == screen)
                            screen.Update(snapshots, slot.Slot, feedback, true, AutosaveOf(source.Path, latest));
                    }
                    catch (Exception)
                    {
                        if (!closing() && _screenHost.Child == screen) screen.Feedback(feedback, true);
                    }
                }
                finally { _busy = false; UpdateControls(); }
            }

            Title = $"CardWirth REIWA · {current.Name}のセーブ・ロード";
            ShowScreen(new InnSnapshotScreen(current.Name, snapshots, AutosaveOf(source.Path, current), multiSlot, openInn, ExecuteAsync, _settings.InnAutoSave && !_innEditing.IsActive), SelectedInn?.View);
        }
        catch (Exception error)
        {
            if (!closing() && _screenHost.Child == originScreen)
                await InnSnapshotScreen.ShowErrorAsync(root, error);
        }
        finally
        {
            _busy = false;
            UpdateControls();
        }
    }

    private static InnSnapshot AutosaveOf(string path, InnView current)
    {
        long? savedAt = null;
        try
        {
            var file = new FileInfo(path);
            if (file.Exists) savedAt = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeSeconds();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The engine's successful read and revision still allow loading this record.
        }
        return new(true, savedAt, current.Revision, InnSnapshot.AutomaticSlot, MemberNames: current.Members);
    }

    private async Task<HashSet<string>> ReadInnNamesAsync()
    {
        var known = new HashSet<string>(_inns.Select(entry => entry.View.Name), StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(EngineClient.InnDirectory, "*.json"))
        {
            try { known.Add((await EngineClient.GetAsync(path)).Name); }
            catch (InvalidOperationException) { /* An unreadable record has no confirmed name to compare. */ }
        }
        return known;
    }

}
