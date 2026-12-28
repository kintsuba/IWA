using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private const string EffectBoosterPlaybackPhase = "effect_booster_playback";
    private readonly Canvas _effectBoosterTop = new()
    {
        Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false,
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, SceneWidth, SceneHeight) }
    };
    private readonly Image _effectBoosterBackdrop = new()
    {
        Width = SceneWidth, Height = SceneHeight, Stretch = Stretch.Fill,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed
    };
    private readonly Border _effectBoosterScreenTint = new()
    { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private ImageSource? _capturedEffectBoosterBackdrop;
    private readonly Button _effectBoosterContinue = CreateEffectBoosterContinueSurface();

    private static Button CreateEffectBoosterContinueSurface()
    {
        // Like the original click wait, the scene itself is the action. An
        // accessible, focusable transparent surface also preserves keyboard input.
        var surface = new PointerButton
        {
            Template = (ControlTemplate)XamlReader.Load("""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    TargetType="Button"><Grid Background="Transparent" /></ControlTemplate>
                """),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            UseSystemFocusVisuals = false,
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(surface, "演出を続ける");
        AutomationProperties.SetHelpText(surface, "画面をクリックするか、EnterまたはSpaceを押すと進みます。");
        return surface;
    }
    private readonly DispatcherTimer _effectBoosterWaitTimer = new();
    private FrozenEffectBoosterOverlay? _frozenEffectBoosterOverlay;
    private FrozenEffectBoosterOverlay? _displayEffectBoosterOverlay;
    private ulong? _effectBoosterFrameId;
    private ulong? _lastEffectBoosterSoundFrame;
    private JsonNode? _effectBoosterSceneView;
    private bool _effectBoosterRequiresClick;
    private ulong _effectBoosterWaitMilliseconds;
    private long _effectBoosterWaitStarted;

    private sealed record FrozenEffectBoosterOverlay(BitmapImage Source, string Encoded, double X, double Y,
        double Width, double Height)
    {
        internal void AddTo(Canvas canvas)
        {
            var image = new Image { Source = Source, Width = Width, Height = Height, Stretch = Stretch.Fill,
                IsHitTestVisible = false };
            Canvas.SetLeft(image, X);
            Canvas.SetTop(image, Y);
            canvas.Children.Add(image);
        }
    }

    private void ResetEffectBoosterInput()
    {
        _effectBoosterFrameId = null;
        _effectBoosterRequiresClick = false;
        _effectBoosterContinue.Visibility = Visibility.Collapsed;
        _effectBoosterWaitTimer.Stop();
    }

    private void ClearEffectBoosterOverlay()
    {
        _frozenEffectBoosterOverlay = _displayEffectBoosterOverlay = null;
        _effectBoosterScreenTint.Visibility = Visibility.Collapsed;
        _effectBoosterTop.Children.Clear();
    }

    private static bool UsesEffectBoosterBackdrop(JsonNode view) =>
        String(view["phase"]) == EffectBoosterPlaybackPhase &&
        view["effect_booster_backdrop"]?.GetValue<bool>() == true;

    private async Task<bool> ShowEffectBoosterBackdropAsync(JsonNode view, CancellationToken cancellation)
    {
        if (!UsesEffectBoosterBackdrop(view)) return true;
        if (UsesLiveEffectBoosterDisplay(view) || UsesScreenEffectBoosterDisplay(view)) return true; // Capture is still logical; keep the live cards visible.
        if (String(view["effect_booster_resume_backdrop_png_b64"]) is string saved)
        {
            try
            {
                if (saved.Length > 4 * 1024 * 1024 || !ReadFrozenOverlayPng(saved, out byte[] png) ||
                    BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)) != (uint)SceneWidth ||
                    BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)) != (uint)SceneHeight)
                    return false;
                using var file = new MemoryStream(png, writable: false);
                using var stream = file.AsRandomAccessStream();
                var image = new BitmapImage();
                await image.SetSourceAsync(stream);
                cancellation.ThrowIfCancellationRequested();
                _capturedEffectBoosterBackdrop = image;
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or
                FormatException or System.Runtime.InteropServices.COMException)
            {
                Trace.TraceWarning("EffectBooster resumed backdrop could not be rendered: {0}", error.Message);
                return false;
            }
        }
        if (_capturedEffectBoosterBackdrop is null) return false;
        if (_effectBoosterBackdrop.Source == _capturedEffectBoosterBackdrop) return true;
        EndNextMenuPlayback();
        if (_partyMotion is { } partyMotion)
        {
            _partyMotion = null;
            partyMotion.Stop();
            _party.Visibility = _partyVisible ? Visibility.Visible : Visibility.Collapsed;
        }
        _effectBoosterBackdrop.Source = _capturedEffectBoosterBackdrop;
        _effectBoosterBackdrop.Visibility = Visibility.Visible;
        // Delta colors are calculated using this exact raster. The live flow layout may
        // use different card sizes, so don't leave those controls visible underneath it.
        _party.Opacity = _area.Opacity = _frontHost.Opacity = _positionedHost.Opacity = _battle.Opacity = _foreground.Opacity = 0;
        return true;
    }

    private void ClearEffectBoosterBackdrop()
    {
        _capturedEffectBoosterBackdrop = null;
        if (_effectBoosterBackdrop.Source is null) return;
        _effectBoosterBackdrop.Source = null;
        _effectBoosterBackdrop.Visibility = Visibility.Collapsed;
        _party.Opacity = _area.Opacity = _frontHost.Opacity = _positionedHost.Opacity = _battle.Opacity = _foreground.Opacity = 1;
    }

    private bool UsesLiveEffectBoosterDisplay(JsonNode view) =>
        _engine.HasCapability("effect_booster_live_overlay") && view["effect_booster_live_display"] is JsonObject;

    private bool UsesScreenEffectBoosterDisplay(JsonNode view) =>
        _engine.HasCapability("effect_booster_screen_overlay") && view["effect_booster_screen_display"] is JsonObject;

    private async Task<bool> ShowEffectBoosterFrameAsync(JsonNode view, CancellationToken cancellation)
    {
        try
        {
            // The logical raster remains available to JPDC mode 2 even while
            // the display uses a different, source-over transparent layer.
            var previousDisplay = _displayEffectBoosterOverlay;
            if (view["effect_booster_clear_overlay"]?.GetValue<bool>() == true) _frozenEffectBoosterOverlay = null;
            if (view["effect_booster_overlay"] is JsonObject logical)
                _frozenEffectBoosterOverlay = await ReadEffectBoosterOverlayAsync(logical, _frozenEffectBoosterOverlay, cancellation);
            if (UsesScreenEffectBoosterDisplay(view) && view["effect_booster_screen_display"] is JsonObject screen)
            {
                _displayEffectBoosterOverlay = null;
                if (screen["clear"]?.GetValue<bool>() == true) _effectBoosterScreenTint.Visibility = Visibility.Collapsed;
                if (screen["rgba"] is JsonArray { Count: 4 } rgba)
                {
                    byte[] channels = rgba.Select(c => c!.GetValue<byte>()).ToArray();
                    _effectBoosterScreenTint.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(channels[3], channels[0], channels[1], channels[2]));
                    _effectBoosterScreenTint.Visibility = channels[3] == 0 ? Visibility.Collapsed : Visibility.Visible;
                }
            }
            else if (UsesLiveEffectBoosterDisplay(view) && view["effect_booster_live_display"] is JsonObject live)
            {
                _effectBoosterScreenTint.Visibility = Visibility.Collapsed;
                if (live["clear"]?.GetValue<bool>() == true) _displayEffectBoosterOverlay = null;
                if (live["image"] is JsonObject image)
                    _displayEffectBoosterOverlay = await ReadEffectBoosterOverlayAsync(image, _displayEffectBoosterOverlay, cancellation);
            }
            else
            {
                _effectBoosterScreenTint.Visibility = Visibility.Collapsed;
                _displayEffectBoosterOverlay = _frozenEffectBoosterOverlay;
            }
            if (!ReferenceEquals(previousDisplay, _displayEffectBoosterOverlay))
            {
                _effectBoosterTop.Children.Clear();
                _displayEffectBoosterOverlay?.AddTo(_effectBoosterTop);
            }
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or
            FormatException or System.Runtime.InteropServices.COMException)
        {
            Trace.TraceWarning("EffectBooster overlay could not be rendered: {0}", error.Message);
            return false;
        }
    }

    private static async Task<FrozenEffectBoosterOverlay> ReadEffectBoosterOverlayAsync(JsonObject overlay,
        FrozenEffectBoosterOverlay? previous, CancellationToken cancellation)
    {
        if (Number(overlay["x"]) is not double x || Number(overlay["y"]) is not double y ||
            Number(overlay["width"]) is not double width || Number(overlay["height"]) is not double height ||
            width is < 1 or > 2048 || height is < 1 or > 2048 ||
            String(overlay["png_b64"]) is not string encoded || encoded.Length > 4 * 1024 * 1024)
            throw new InvalidOperationException("Invalid EffectBooster overlay geometry.");
        BitmapImage image;
        if (previous is not null && previous.Encoded == encoded)
            image = previous.Source; // Pure movement often reuses the same PNG at a new position.
        else
        {
            if (!ReadFrozenOverlayPng(encoded, out byte[] pixels)) throw new InvalidOperationException("Invalid EffectBooster overlay PNG.");
            using var file = new MemoryStream(pixels, writable: false);
            using var stream = file.AsRandomAccessStream();
            image = new BitmapImage();
            await image.SetSourceAsync(stream);
        }
        cancellation.ThrowIfCancellationRequested();
        return new(image, encoded, x, y, width, height);
    }

    private static bool ReadFrozenOverlayPng(string encoded, out byte[] png)
    {
        png = Convert.FromBase64String(encoded);
        if (png.Length is < 33 or > 2 * 1024 * 1024 ||
            !png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !png.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return false;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
        return width is > 0 and <= 2048 && height is > 0 and <= 2048 && (ulong)width * height <= 1024 * 1024;
    }

    private static readonly string[] EffectBoosterSceneFields =
    [
        "background_layers", "background", "scene_cards", "cards", "party_visible",
        "battle", "battle_round", "battle_result", "battle_actions", "battle_escape", "skill_members",
        "money", "restrictions", "effect_booster_epoch"
    ];

    private static bool SameEffectBoosterScene(JsonNode before, JsonNode after) =>
        EffectBoosterSceneFields.All(key => JsonNode.DeepEquals(before[key], after[key]));

    private void StartEffectBoosterPlayback(JsonNode view, bool overlayReady)
    {
        ulong duration = 0;
        if (!overlayReady || view["effect_booster_frame_id"] is not JsonValue frameId ||
            !frameId.TryGetValue<ulong>(out ulong id) ||
            (view["effect_booster_wait_ms"] is { } wait &&
             (wait is not JsonValue waitMs || !waitMs.TryGetValue(out duration))))
        {
            Report("演出を表示できませんでした。冒険を中止できます。", InfoBarSeverity.Warning);
            return;
        }
        _effectBoosterFrameId = id;
        _effectBoosterRequiresClick = view["effect_booster_wait_requires_click"]?.GetValue<bool>() == true;
        _effectBoosterWaitMilliseconds = duration;
        _effectBoosterWaitStarted = Stopwatch.GetTimestamp();
        // Engine frame IDs increase within this adventure; a duplicate or stale render
        // must not restart its cue, including after a newer silent frame.
        if (_lastEffectBoosterSoundFrame is null || id > _lastEffectBoosterSoundFrame)
        {
            _lastEffectBoosterSoundFrame = id;
            if (view["effect_booster_sound"] is JsonObject sound)
                _audio.PlayEffectBoosterWave(String(sound["wav_b64"]));
        }
        if (_effectBoosterRequiresClick)
        {
            _effectBoosterContinue.Visibility = Visibility.Visible;
        }
        else
        {
            // Yield to the dispatcher for a zero-delay draw, without adding a frame's
            // worth of artificial wait to short authored movement steps.
            _effectBoosterWaitTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(duration, 1UL, 100UL));
            _effectBoosterWaitTimer.Start();
        }
    }

    private bool AcknowledgeEffectBoosterFrame(bool userClick)
    {
        if (_effectBoosterFrameId is not ulong id || _effectBoosterRequiresClick != userClick ||
            _busy || _disconnected || _closing is not null || GameOverlayOpen)
            return false;

        _effectBoosterFrameId = null; // Consume the frame token before dispatching.
        _effectBoosterWaitTimer.Stop();
        _effectBoosterContinue.IsEnabled = false;
        RunInput(new JsonObject
        {
            ["command"] = "ack_effect_booster_frame",
            ["effect_booster_frame_id"] = JsonValue.Create(id),
            ["effect_booster_clicked"] = userClick
        }, scriptedWait: true);
        return true;
    }

    private void PollEffectBoosterPlayback(object? sender, object args)
    {
        if (_effectBoosterFrameId is null || _disconnected || _closing is not null)
        {
            _effectBoosterWaitTimer.Stop();
            return;
        }
        if (Stopwatch.GetElapsedTime(_effectBoosterWaitStarted).TotalMilliseconds >= _effectBoosterWaitMilliseconds)
            AcknowledgeEffectBoosterFrame(userClick: false);
    }
}
