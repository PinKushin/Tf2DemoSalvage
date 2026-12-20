using System;
using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <content>
/// The sound device and the frame's sound step: opened beside what plays through it, and stepped with the listener a
/// window supplies (D214). The engine's split is the same — `CSoundEmitterSystem : CBaseGameSystem`
/// (`SoundEmitterSystem.cpp:134`) decides what to emit and calls through `enginesound`; the device is not game code's.
/// </content>
public sealed partial class ViewerPresenter
{
    /// <summary>The audio device, or null when the machine has none.</summary>
    private AudioOutput? _audio;

    /// <summary>A clock that runs for the life of the window.</summary>
    /// <remarks>
    /// **Its own, because the flight clock is restarted every frame** and so can only report a
    /// frame's duration, never a running time. A crossfade needs both: when the choice was last made
    /// and how long since the last advance.
    ///
    /// Real time rather than demo time, deliberately. `soundscape_fadetime` is three seconds of
    /// wall clock in the engine, so a fade tied to demo ticks would stretch when playback slows and
    /// vanish when it is scrubbed.
    /// </remarks>
    private readonly Stopwatch _audioClock = Stopwatch.StartNew();

    /// <summary>Opens the sound device, and says in the log whether there is one.</summary>
    /// <remarks>
    /// **A call and not part of the constructor**, so the line it logs stays where the window logged it: after the
    /// launch options and the player's configs have said their piece.
    /// </remarks>
    public void OpenAudio()
    {
        // **Opened once, here, and null is a normal answer.** The measurement boxes and CI have no
        // sound card, and neither does a machine with audio disabled — a viewer that refused to
        // start over that would be worse than one that draws in silence. Reported either way, so
        // "there is no sound" and "the sound is not working" are distinguishable in the log.
        _audio = AudioOutput.TryCreate(_audioLog);

        _audioLog.LogInformation(
            "{Message}",
            _audio is null
                ? "no audio device could be opened; playback will be silent"
                : "audio output opened");
    }

    /// <summary>Steps the sound for this frame, with the ears wherever the camera is and in whoever's eyes it is (B483).</summary>
    /// <param name="tick">The transport's tick.</param>
    /// <param name="focused">Whether the window has focus, for `snd_mute_losefocus`.</param>
    public void PlaySounds(int tick, bool focused) =>
        PlaySounds(
            () => _camera.FirstPerson ? _camera.FirstPersonCamera() : _camera.FreeLookCamera(),
            () => _camera.FirstPerson ? _camera.FollowedEntity() : null,
            tick,
            focused);

    /// <summary>Starts whatever the recording plays at this tick.</summary>
    /// <remarks>
    /// **The spatialisation is Valve's and stays Valve's (D80).** The gain comes from
    /// <c>SoundGain.AtDistance</c> against the sound's own <c>SNDLVL</c>, and the pan from
    /// <c>SpeakerPan</c>, by the device `snd_surround_speakers` names — the sink applies no distance model of
    /// its own. Anything else would replace a curve this project can compare against the engine
    /// with one it cannot.
    /// </remarks>
    /// <param name="listener">The camera the ears are at, asked for only when there is a device; null for none.</param>
    /// <param name="listenerEyes">Whose eyes the listener is in, or null outside first person; asked for after the camera.</param>
    /// <param name="focused">Whether the window has focus, for `snd_mute_losefocus`.</param>
    /// <param name="tick">The transport's tick.</param>
    internal void PlaySounds(Func<FreeCamera?> listener, Func<int?> listenerEyes, int tick, bool focused = true)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(listenerEyes);

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_audio is not { } output)
        {
            if (!Skipping)
            {
                // A landing sat out leaves nothing for a later pass (B550), nor do the frame's emits (B918).
                _sound.SitOut(_effects.Skip);
            }

            return;
        }

        PlaySoundsOver(output, listener, listenerEyes, tick, focused);
    }

    /// <summary><see cref="PlaySounds(int, bool)"/> over a sink a test can read.</summary>
    internal void PlaySoundsOver(IAudioSink output, Func<FreeCamera?> listener, Func<int?> listenerEyes, int tick, bool focused = true)
    {
        // The master gain first, so a change reaches what is already playing and a lost focus silences even a paused frame.
        output.MasterGain = _settingsOwner.MasterGain(focused);

        StepSounds(output, listener, listenerEyes, tick);

        // **`S_Update` last, every frame, over what this frame started**: each channel's volume ramp (B724), then the speech
        // ducker (B719), after the frame's sounds have started, paused or not, by the frame's own length. Wall clock, as the
        // engine's sound frame time is (`SetSoundFrametime`, engine.dll 0x180018eb0, real time unless a movie records).
        double now = _audioClock.Elapsed.TotalSeconds;
        output.Update(_settingsOwner.SpeechDucking, (float)(now - (_duckedAt ?? now)));
        _duckedAt = now;
    }

    /// <summary>When <see cref="PlaySoundsOver"/> last stepped the ducker; null before the first frame.</summary>
    private double? _duckedAt;

    /// <summary>The frame's sound and voice, with the ears wherever the camera is.</summary>
    private void StepSounds(IAudioSink output, Func<FreeCamera?> listener, Func<int?> listenerEyes, int tick)
    {
        // **What is left here is the LISTENER and nothing else** (B188). Deciding what should be
        // audible moved to SoundPresenter; a window's remaining business is that the ears are
        // wherever the camera is, which is view state and cannot come from anywhere else.
        // The local player before any start, a skip's frames included: the steal spares its channels (B730).
        _sound.LocalPlayer = _timeline?.RecorderEntityIndex;

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (SoundListener.From(listener())
            is not { } ears)
        {
            // A seek's move is its landing's to take (B550); a seek's emits are its landing's to drop.
            if (!Skipping)
            {
                _sound.SitOut(_effects.Skip);
            }

            return;
        }

        // A seek's pre-roll starts nothing: what is playing follows the ears until the landing (B708). Nor does a seek held
        // before it begins (D292), whose transport tick is already the target (Fable, Sonnet, Gemini, step 2a review 2).
        if (Skipping)
        {
            _sound.FollowListener(output, ears.Origin, ears.Right);

            return;
        }

        long soundAt = Stopwatch.GetTimestamp();

        // In the recorder's eyes, its networked soundscape rather than a simulation (B483).
        int? eyes = listenerEyes();
        TimelineMoments? moments = _moments.Source as TimelineMoments;
        DemoHost? landed = moments?.LandedHost(tick);
        SceneSoundscape? recorded = _timeline is { } timeline
            ? SoundPresenter.RecordedSoundscape(timeline, tick, eyes, landed)
            : null;

        // The view entity's own sounds play ahead and in both ears (B724) while the ears are its own, which is where TF2
        // hears a POV demo from. Outside its eyes they come from where it stands, as any other entity's do.
        _sound.ViewEntity = eyes is { } viewer && viewer == _timeline?.RecorderEntityIndex ? viewer : null;

        // What was heard is what the host read, through the tick it drew this frame at; a frame it did not draw hears
        // nothing, and leaves what it has yet to read to the next. The soundscape falls back to the timeline's record of the
        // same wire data until that reader goes (D283).
        DemoHost? drawn = moments?.DrawnHost(tick);
        HostReads? read = HostReads.Of(drawn);
        SoundPhases phases = _sound.Update(
            output,
            tick,
            ears.Origin,
            ears.Right,
            _audioClock.Elapsed.TotalSeconds,
            recorded,
            _effects.Skip,
            read);

        // Voice steps by what the host read, too: a frame standing a tick short reads the rest of its span next frame, where
        // stepping by the frame's tick would pass it unread, and the frame after would land again (`VoicePresenter.Update`).
        long voiceAt = Stopwatch.GetTimestamp();
        PlayVoice(output, HostReads.HeardThrough(read, tick), ears.Origin, ears.Right, drawn?.HudHeard);
        long voiced = Stopwatch.GetTimestamp();

        StallReport.Sounds(phases with { Voice = voiced - voiceAt }, voiced - soundAt, _audioLog);
    }

    /// <summary>The demo's voice, through the engine's voice channels (<see cref="VoicePresenter"/>).</summary>
    private readonly VoicePresenter _voice = new();

    /// <summary>The voice presenter, for a test of what each pass hands it.</summary>
    internal VoicePresenter Voice => _voice;

    /// <summary>Nobody speaking: the answer for a demo whose voice plan is not laid out yet.</summary>
    private static readonly System.Collections.Generic.IReadOnlySet<int> NoSpeakers = new System.Collections.Generic.HashSet<int>();

    /// <summary>The timeline <see cref="_voice"/>'s plan was laid out from.</summary>
    private DemoTimeline? _voiceTimeline;

    /// <summary>The `cl_voice_filter` that plan was laid out under.</summary>
    private string _voiceFilter = string.Empty;

    /// <summary>The plan being laid out off the frame, or null once it has landed.</summary>
    private System.Threading.Tasks.Task<VoiceSpeakers>? _voicePlan;

    /// <summary>Cancels <see cref="_voicePlan"/> when its demo is replaced or the window closes.</summary>
    private System.Threading.CancellationTokenSource? _voicePlanCancel;

    /// <summary>Abandons the plan in flight, for a demo replaced or a window closing.</summary>
    private void CancelVoicePlan()
    {
        _voicePlanCancel?.Cancel();
        _voicePlanCancel?.Dispose();
        _voicePlanCancel = null;
    }

    /// <summary>Stops voice work for a closing window: the plan in flight, and the channels with their decoders.</summary>
    private void ReleaseVoice()
    {
        CancelVoicePlan();
        _voice.Dispose();
    }

    private void PlayVoice(IAudioSink output, int tick, (float X, float Y, float Z) listener, (float X, float Y, float Z) right, HudHeard? heard)
    {
        // `cl_voice_filter` as the client has it now (B549 item 4): `ProcessVoiceData` asks it of each packet as it arrives,
        // which the channels do; a change lays the seek HUD's plan out again, as every packet would have been judged under it.
        // No window attached (a sound-only caller) is the default "", which keeps everyone.
        string filter = _viewerWindow?.ClientConVars("cl_voice_filter") ?? string.Empty;

        if (!ReferenceEquals(_timeline, _voiceTimeline) || !string.Equals(filter, _voiceFilter, StringComparison.Ordinal))
        {
            _voiceFilter = filter;
            // Laid out once per demo off the frame, by the presenter's own passes over every packet with decoders that write
            // silence (`VoicePresenter.LaySpeakers`). Read only by the seek HUD's speaker list; what plays is the channels'.
            //
            // `Voice` and `VoiceInits` are the builder's lists handed out whole (`TailList.HandOut`), not streamed
            // (B449), and nothing writes them after the build, so a pool thread may read them.
            if (!ReferenceEquals(_timeline, _voiceTimeline))
            {
                // A new demo: what the old one's channels play is silenced. A filter change cuts nothing: the channels
                // judge each packet as it arrives, and what is buffered drains, as the engine's does.
                _voice.Withdraw(output);
                _voiceRejected = 0;
            }

            _voiceTimeline = _timeline;
            CancelVoicePlan();

            if (_timeline is { } demo)
            {
                // The paint is the client build's, so it is decided once a demo.
                _voice.OldClient = VoicePresenter.IsOldClientsDemo(demo.NetworkProtocol, demo.VoiceInits);
                _voicePlanCancel = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(_shutdown);
                System.Threading.CancellationToken token = _voicePlanCancel.Token;
                _voicePlan = System.Threading.Tasks.Task.Run(
                    () => VoicePresenter.LaySpeakers(demo.VoiceInits, demo.Voice, VoiceInterval(demo), demo.FirstTick, demo.NetworkProtocol, filter, cancel: token), token);
            }
        }

        if (_voicePlan is { IsCompleted: true } laid)
        {
            _voicePlan = null;

            // A cancelled plan is a demo that closed or was replaced: nothing to report.
            if (laid.IsCompletedSuccessfully)
            {
                VoiceSpeakers plan = laid.Result;
                _voice.Plan = plan.Speech;
                _audioLog.LogInformation(
                    "{Message}",
                    $"voice: the seek HUD's speaker plan, {plan.Speech.Count} spans from {_timeline?.Voice.Count ?? 0} packets" +
                    (plan.Refusal is { } refusal ? "; " + refusal : string.Empty));
            }
            else if (laid.IsFaulted)
            {
                _audioLog.LogWarning("{Message}", "voice: the plan could not be laid out: " + laid.Exception?.GetBaseException().Message);
            }
        }

        if (_timeline is not { } timeline)
        {
            return;
        }

        // The demo's own tick, on the played path: the pads and a landing's replay step by it, the plan landed or not.
        _voice.Interval = VoiceInterval(timeline);
        _voice.FirstTick = timeline.FirstTick;

        // A paused frame is frozen (D279): who is drawn speaking holds, though the voice plays on.
        // A sound-only caller has no window, and so no pause.
        _voice.Frozen = _viewerWindow is { } window && window.Frame().ViewerPaused;
        _voice.Scale = _settingsOwner.VoiceScale;
        _voice.Headphones = _settingsOwner.Headphones;
        _voice.LocalPlayer = _timeline?.RecorderEntityIndex;
        _voice.VoiceSteal = _settingsOwner.VoiceSteal;
        _voice.Enabled = _settingsOwner.VoiceEnable;
        _voice.Filter = filter;
        _voiceTick = tick;
        _voice.Update(
            output,
            tick,
            _sound.Jumped,
            listener,
            right,
            _audioClock.Elapsed.TotalSeconds,

            // The view entity is the recorder's: `svc_ServerInfo`'s player slot + 1, which a demo views from.
            timeline.RecorderEntityIndex ?? 0,
            _speakerAt ??= SpeakerAt,

            // What the landed host heard drives the channels as it arrives (D283 group C, voice step 3).
            heard: heard);

        if (_voice.Failure is { } failure && !string.Equals(failure, _voiceFailure, StringComparison.Ordinal))
        {
            _voiceFailure = failure;
            _audioLog.LogWarning("{Message}", "voice: a packet could not be decoded: " + failure);
        }

        // Once a demo: the first rejection says the stream has them; the count is the presenter's to read.
        if (_voiceRejected == 0 && _voice.RejectedFrames > 0)
        {
            _voiceRejected = _voice.RejectedFrames;
            _audioLog.LogWarning("{Message}", $"voice: a decoder rejected {_voiceRejected} frames, each played as silence; later rejections are not logged");
        }
    }

    /// <summary>
    /// The interval the voice plan and the channels both step by: the demo's, or for a demo with no accepted
    /// `svc_ServerInfo` the host's `DEFAULT_TICK_INTERVAL` (`const.h:31`), as the clock does.
    /// </summary>
    private static float VoiceInterval(DemoTimeline timeline) =>
        timeline.IntervalPerTick > 0f ? timeline.IntervalPerTick : PlaybackClock.DefaultIntervalPerTick;

    /// <summary>The last decode failure logged, so each is logged once.</summary>
    private string? _voiceFailure;

    /// <summary>The rejected-frame count logged for this demo, 0 until its first rejection.</summary>
    private int _voiceRejected;

    /// <summary>The tick <see cref="SpeakerAt"/> answers for.</summary>
    private int _voiceTick;

    /// <summary>Made once, so a frame allocates no delegate.</summary>
    private Func<int, (float X, float Y, float Z, float Radius)?>? _speakerAt;

    /// <summary>
    /// Where the client puts a speaker's sound at the voice tick, and its model radius: the sound's own lookup, which every
    /// later pass follows the channel by (B731), asked only when a proximity voice starts.
    /// </summary>
    private (float X, float Y, float Z, float Radius)? SpeakerAt(int entity) => _sound.EntityOrigin(entity, _voiceTick);
}
