using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private const string ScriptedWaitStatus = "演出中…";
    private readonly DispatcherTimer _scenarioWaitTimer = new();
    private bool _waitingForScenario;
    private ulong? _scenarioWaitId;
    private ulong _scenarioWaitMilliseconds;
    private long _scenarioWaitStarted;

    private void StartScenarioWait(JsonNode view)
    {
        if (view["wait_id"] is not JsonValue id || !id.TryGetValue<ulong>(out var token) ||
            view["wait_ms"] is not JsonValue duration || !duration.TryGetValue<ulong>(out var milliseconds) ||
            milliseconds == 0)
        {
            SetStatus("演出の待機情報を読み取れませんでした。");
            return;
        }
        _scenarioWaitId = token;
        _scenarioWaitMilliseconds = milliseconds;
        _scenarioWaitStarted = Stopwatch.GetTimestamp();
        _scenarioWaitTimer.Interval = TimeSpan.FromMilliseconds(Math.Min(milliseconds, 100UL));
        SetStatus(ScriptedWaitStatus);
        _scenarioWaitTimer.Start();
    }

    private void PollScenarioWait(object? sender, object args)
    {
        if (_scenarioWaitId is not ulong id || !_waitingForScenario || _disconnected || _closing is not null)
        {
            _scenarioWaitTimer.Stop();
            return;
        }
        // Authored time can elapse when unfocused, but do not advance behind a dialog or other input request.
        if (_busy || GameOverlayOpen ||
            Stopwatch.GetElapsedTime(_scenarioWaitStarted).TotalMilliseconds < _scenarioWaitMilliseconds)
            return;
        _scenarioWaitTimer.Stop();
        _scenarioWaitId = null; // Consume this token before dispatching, even in an input burst.
        RunInput(new JsonObject { ["command"] = "ack_wait", ["wait_id"] = JsonValue.Create(id) },
            scriptedWait: true);
    }
}
