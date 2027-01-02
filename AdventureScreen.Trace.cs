using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private readonly ScenarioView _traceWork;
    private ScenarioTraceWindow? _traceWindow;
    private bool DecisionsSupported => _engine.HasCapability("debug_trace_decisions");
    private DispatcherTimer? _traceTimer;
    private bool _traceRequest, _traceModeKnown, _traceModeEnabled;
    private bool TraceSupported => !_skinSystem && _engine.HasCapability("debug_trace") && _engine.Supports("debug_trace_read") && _engine.Supports("debug_trace_set");

    private void AddTraceMenu(MenuFlyout menu)
    {
        if (!TraceSupported) return;
        var item = new MenuFlyoutItem { Text = "イベント実行履歴", FontFamily = UiFonts.For(FontRole.MenuItem) };
        AutomationProperties.SetAutomationId(item,"AdventureTrace");
        menu.Items.Add(item);
        menu.Opening += (_,_) => item.Visibility = NumericDisplay.Debug ? Visibility.Visible : Visibility.Collapsed;
        item.Visibility = NumericDisplay.Debug ? Visibility.Visible : Visibility.Collapsed;
        item.Click += (_,_) => OpenTrace();
    }
    private void StartTraceMonitor()
    {
        if (!TraceSupported || _traceTimer is not null) return;
        _traceModeKnown = true;
        _traceModeEnabled = NumericDisplay.Debug;
        NumericDisplay.OperationModeChanged += TraceModeChanged;
        _traceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _traceTimer.Tick += async (_,_) => await RefreshTraceAsync();
        _traceTimer.Start();
        TraceModeChanged();
    }
    private void StopTraceMonitor()
    {
        NumericDisplay.OperationModeChanged -= TraceModeChanged;
        _traceTimer?.Stop(); _traceTimer = null;
        CloseTraceWindow();
    }
    private void TraceModeChanged()
    {
        _updateTools?.Invoke();
        if (!NumericDisplay.Debug) CloseTraceWindow();
        // Immediately queue a toggle behind any already executing request.
        _ = RefreshTraceAsync(modeChange:true);
    }
    private void CloseTraceWindow()
    {
        var window = _traceWindow; _traceWindow = null;
        window?.Reset();
        window?.Close();
    }
    private void OpenTrace()
    {
        if (!TraceSupported || !NumericDisplay.Debug || _closing is not null) return;
        if (_traceWindow is null)
        {
            var window = new ScenarioTraceWindow(_scenarioName, DecisionsSupported, _engine.Supports("debug_trace_location") ? OpenTraceEditorAsync : null);
            _traceWindow = window;
            window.Closed += (_,_) => { if (ReferenceEquals(_traceWindow,window)) _traceWindow = null; };
        }
        _traceWindow.Activate();
        _ = RefreshTraceAsync();
    }
    private async Task<string> OpenTraceEditorAsync(ScenarioTraceWindow window,long generation,long seq,int? detail,long? candidate)
    {
        if (!ReferenceEquals(window,_traceWindow) || !NumericDisplay.Debug || _closing is not null || _disconnected)
            return "冒険または履歴が切り替わりました。";
        if (_busy || _traceRequest) return "処理中です。終了後にもう一度お試しください。";
        var problem=ScenarioEditor.ScenarioProblem(_traceWork) ?? ScenarioEditor.ExecutableProblem(ClientSettings.Load().ScenarioEditorPath);
        if (problem is not null) return problem;
        var version=NumericDisplay.ModeVersion;
        _traceRequest=true;
        try
        {
            var request=new JsonObject { ["command"]="debug_trace_location", ["generation"]=generation, ["seq"]=seq };
            if (detail is int d && candidate is long c) {request["detail"]=d;request["candidate"]=c;}
            var reply=await _engine.RequestAsync(request,_lifetime.Token);
            if (!ReferenceEquals(window,_traceWindow)||!NumericDisplay.Debug||NumericDisplay.ModeVersion!=version||
                _closing is not null||!window.IsLocationSelected(generation,seq,detail,candidate))
                return "選択が変わったため、起動しませんでした。";
            if (reply["available"]?.GetValue<bool>()!=true) return reply["reason"]?.GetValue<string>() switch
            {
                "source_changed"=>"シナリオの定義が変更されました。",
                "archive"=>"圧縮形式は未対応です。",
                "source_not_verified"=>"読み込み時の定義を確認できません。",
                _=>"元の実行位置を特定できません。"
            };
            string cwxpath=reply["cwxpath"]?.GetValue<string>()??"";
            using var process=System.Diagnostics.Process.Start(ScenarioEditor.BuildStartInfo(_traceWork,ClientSettings.Load().ScenarioEditorPath,cwxpath));
            return $"CWXEditorを起動しました：{cwxpath}";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return "冒険を終了しました。"; }
        catch (Exception error) {return $"エディタを開けませんでした。{error.Message}";}
        finally { _traceRequest=false; }
    }
    private async Task RefreshTraceAsync(bool modeChange = false)
    {
        if (!TraceSupported || _traceTimer is null || _traceRequest || _closing is not null || _disconnected) return;
        bool enabled = NumericDisplay.Debug;
        bool change = !_traceModeKnown || _traceModeEnabled != enabled;
        if (!change && (!enabled || _traceWindow is null || _busy)) return;
        if (_busy && !modeChange) return;
        _traceRequest = true;
        try
        {
            if (change)
            {
                var result = await _engine.RequestAsync(new() { ["command"]="debug_trace_set", ["enabled"]=enabled }, _lifetime.Token);
                _traceModeKnown = true;
                _traceModeEnabled = result["enabled"]?.GetValue<bool>() == true;
            }
            if (NumericDisplay.Debug && enabled && _traceWindow is { } window && _closing is null)
            {
                long epoch = _traceEpoch;
                var request = new JsonObject { ["command"]="debug_trace_read", ["after"]=window.Cursor, ["limit"]=200 };
                if (window.Generation != 0) request["generation"]=window.Generation;
                if (DecisionsSupported) request["details"]=true;
                var result = await _engine.RequestAsync(request,_lifetime.Token);
                if (epoch == _traceEpoch && ReferenceEquals(window,_traceWindow) && NumericDisplay.Debug && _closing is null) window.Apply(result);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            // Optional debugger failure must not block or alter game input.
            _traceWindow?.SetStatus("履歴を取得できませんでした。次の取得で再試行します。");
            _traceWindow?.Reset();
            _traceModeKnown = false;
        }
        finally
        {
            _traceRequest = false;
            if (NumericDisplay.Debug != enabled && _traceTimer is not null)
                DispatcherQueue.TryEnqueue(() => _ = RefreshTraceAsync(modeChange:true));
        }
    }
}
