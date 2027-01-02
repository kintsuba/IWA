#if !REIWA_DISTRIBUTION
using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace IWA;

internal sealed partial class MainWindow
{
    // One setup request per isolated launch. Normal navigation stays in the UI.
    private async Task InspectStartupAsync(Func<Task> enter, Action board, Action inventory)
    {
        if (EngineClient.InnOverride is not { } directory ||
            !Path.GetFullPath(directory).Equals(Path.GetFullPath(EngineClient.InnDirectory), StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(Environment.GetEnvironmentVariable("IWA_INSPECT_SESSION"), "N", out var session)) return;
        try
        {
            using var pipe = new NamedPipeServerStream($"iwa-{session:N}", PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync();
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
            var reply = new JsonObject();
            try
            {
                var request = JsonNode.Parse(await reader.ReadLineAsync() ?? "")!;
                string screen = (string?)request["screen"] ?? "";
                string name = (string?)request["inn"] ?? "";
                if (screen is not ("inn" or "board" or "inventory") || string.IsNullOrWhiteSpace(name))
                    throw new InvalidOperationException("Specify a screen and inn name.");
                if (_screenHost.Child is not TitleScreen title || _settingsOpen || _busy)
                    throw new InvalidOperationException("Start from the title screen.");
                await LoadInnsAsync();
                if (_screenHost.Child != title || _settingsOpen || _busy)
                    throw new InvalidOperationException("The title screen changed.");
                var matches = _inns.Where(i => i.View.Name == name).ToArray();
                if (matches.Length != 1)
                    throw new InvalidOperationException($"Expected one matching inn, found {matches.Length}.");
                _innList.SelectedItem = matches[0];
                await enter();
                if (_screenHost.Child is not InnScreen || SelectedInn?.Path != matches[0].Path)
                    throw new InvalidOperationException("Could not enter the specified inn.");
                if (screen == "board") board();
                if (screen == "inventory") inventory();
                reply["screen"] = screen;
                reply["inn"] = name;
            }
            catch (Exception error) { reply["error"] = error.Message; }
            await writer.WriteLineAsync(reply.ToJsonString());
        }
        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Inspector: {0}", error); }
    }
}
#endif
