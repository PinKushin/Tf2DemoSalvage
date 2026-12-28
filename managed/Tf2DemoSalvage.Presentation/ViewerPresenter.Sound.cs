using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;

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
    /// vanish when it is scrubbed. The movie's while one records, as `SetSoundFrametime` is (`0x180018eb0`).
    /// </remarks>
    internal FrameTime Time { get; init; } = new();

    /// <summary>What a movie records: <see cref="_audio"/>, or one made for it where the machine has none; null while no movie does.</summary>
    private AudioOutput? _movieAudio;

    /// <summary>The movie's output, for a test of what it was told.</summary>
    internal AudioOutput? MovieAudio => _movieAudio;

    /// <summary>Whether this movie has asked for its output, which is asked for once.</summary>
    private bool _movieAudioAsked;

    /// <summary>Opens the output a movie is mixed on, once, which takes over what is playing: before the frame's own sounds start.</summary>
    internal void BeginMovieSound()
    {
        if (_movieAudioAsked)
        {
            return;
        }

        _movieAudioAsked = true;
        _sounds.InFrame = true;
        _movieAudio = AudioOutput.OpenMovie(_audio, _audioLog);
    }

    /// <summary>The mix of a movie's frame.</summary>
    /// <param name="frames">How many samples a side the frame is due.</param>
    /// <returns>Interleaved stereo, silent before a movie's sound has begun.</returns>
    internal float[] MovieSound(int frames) => _movieAudio?.Render(frames) ?? new float[frames * 2];

    /// <summary>The movie is over: what plays goes on out of the speakers.</summary>
    internal void EndMovieSound()
    {
        _sounds.InFrame = false;
        _movieAudio?.EndMovie();
        _movieAudio = null;
        _movieAudioAsked = false;
    }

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

    /// <summary>Paints the sound on where a frame runs long (<see cref="AudioOutput.ExtraUpdate"/>): cheap, and nothing on most calls.</summary>
    /// <param name="part">The part of the frame that has just ended, for the log of a gap.</param>
    public void MoreSound(string part) => _audio?.ExtraUpdate(part);

    /// <summary>The speakers' output, for a test of what reaches it.</summary>
    internal AudioOutput? Speakers => _audio;

    /// <summary>Steps the sound for this frame, with the ears wherever the camera is and in whoever's eyes it is (B483).</summary>
    /// <param name="tick">The transport's tick.</param>
    /// <param name="focused">Whether the window has focus, for `snd_mute_losefocus`.</param>
    public void PlaySounds(int tick, bool focused) => PlaySounds(_camera.Ears, _camera.EarsIn, tick, focused);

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
        if ((_movieAudio ?? _audio) is not { } output)
        {
            if (!Skipping)
            {
                // A landing sat out leaves nothing for a later pass (B550), nor do the frame's emits (B918).
                _sound.SitOut(_effects.Skip);
            }

            return;
        }

        // A clip exported behind other windows is not a silent one (docs/ABOVE-VALVE.md).
        PlaySoundsOver(output, listener, listenerEyes, tick, focused || _movieAudio is not null);
    }

    /// <summary><see cref="PlaySounds(int, bool)"/> over a sink a test can read.</summary>
    /// <remarks>
    /// Not under the paint's mutex as a whole, which each call to the output takes for itself: a sound decoded in here, for 172 ms once
    /// (docs/measurements/2026-12-26-room-echo-beside-tf2.md), would keep the paint waiting and the speaker dry.
    /// </remarks>
    internal void PlaySoundsOver(IAudioSink output, Func<FreeCamera?> listener, Func<int?> listenerEyes, int tick, bool focused = true)
    {
        output.PaintBy(_settingsOwner.SoundPainting);

        // The master gain first, so a change reaches what is already playing and a lost focus silences even a paused frame.
        output.MasterGain = _settingsOwner.MasterGain(focused);

        // Before the frame's starts, which are mixed as they start (B1019).
        if (_levels.SoundMixer is { } mixer)
        {
            mixer.DuckingOff = _settingsOwner.DisableMixerDuck;
            mixer.HostTime = _client?.Host?.HostTime ?? mixer.HostTime;
        }

        output.MixBy(_levels.SoundMixer);

        StepSounds(output, listener, listenerEyes, tick);

        // **`S_Update` last, every frame, over what this frame started**: each channel's volume ramp (B724), then the speech
        // ducker (B719), after the frame's sounds have started, paused or not, by the frame's own length. Wall clock, as the
        // engine's sound frame time is (`SetSoundFrametime`, engine.dll 0x180018eb0, real time unless a movie records).
        double now = Time.Now;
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
        _sound.LocalPlayer = _client?.Recorder;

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
            HearRoom(output, ears, _sound.ViewEntity);
            _sound.FollowListener(output, ears.Origin, ears.Right);

            return;
        }

        long soundAt = Stopwatch.GetTimestamp();

        // In the recorder's eyes, its networked soundscape rather than a simulation (B483).
        int? eyes = listenerEyes();
        DemoHost? host = _client?.Host;
        SceneSoundscape? recorded = SoundPresenter.RecordedSoundscape(host, eyes);

        // `snd_soundmixer` as the local player's client left it, in his eyes; a free camera and another player's eyes are in no
        // freeze cam of his. Where no soundscape of his is heard, the one simulated here is what sets it, but for his freeze cam.
        // Before the frame's starts, so a landing's play under the mix it lands in (B1019, D270).
        if (_levels.SoundMixer is { } mixer)
        {
            SoundMixerChoice? his = eyes is { } watched && watched == host?.LocalPlayer ? host.Entities?.SoundMixer : null;
            bool simulated = recorded is null && his is not { Setter: SoundMixerSetter.FreezeCam };
            mixer.Asked = TypedMixer(host, tick, inHisEyes: his is not null, recorded is null) ?? _soundscape.MixerName(simulated ? null : his);
        }

        // The view entity's own sounds play ahead and in both ears (B724) while the ears are its own, which is where TF2
        // hears a POV demo from. Outside its eyes they come from where it stands, as any other entity's do.
        _sound.ViewEntity = eyes is { } viewer && viewer == _client?.Recorder ? viewer : null;

        // Before the frame's starts, which keep the limits of the room they start in (B1020). A skip ahead stops nothing, but the loops of
        // a soundscape it lands in start as a skip back's do, some time after they began (B1051).
        if (_levels.Room is { } room)
        {
            room.Landing = _effects.Skip?.Take(ref _roomMoves) ?? false;
        }

        HearRoom(output, ears, _sound.ViewEntity);

        // What was heard is what the host read, through the tick it stands at: what it has yet to read is the next frame's.
        HostReads? read = HostReads.Of(host);
        SoundPhases phases = _sound.Update(
            output,
            tick,
            ears.Origin,
            ears.Right,
            Time.Now,
            recorded,
            _effects.Skip,
            read);

        // What a soundscape that started just now asks for is this frame's paint's, as a ConVar set in it is.
        AskRoom();

        // Voice steps by what the host read, too: a frame standing a tick short reads the rest of its span next frame, where
        // stepping by the frame's tick would pass it unread, and the frame after would land again (`VoicePresenter.Update`).
        long voiceAt = Stopwatch.GetTimestamp();
        PlayVoice(output, HostReads.HeardThrough(read, tick), ears.Origin, ears.Right, host?.HudHeard);
        long voiced = Stopwatch.GetTimestamp();

        StallReport.Sounds(phases with { Voice = voiced - voiceAt }, voiced - soundAt, _audioLog);
    }

    /// <summary>
    /// The demo and tick <see cref="TypedMixer"/> was last asked at, and the watcher's sets it had seen by then. The tick and not the sound side's
    /// reload count, which this pass has yet to move and a landing already plays under this mix.
    /// </summary>
    private (DemoMoments? Client, int Tick, int Sets) _mixerAsked;

    /// <summary>How often each writer had written `snd_soundmixer` when the watcher set it, or null once one has written since.</summary>
    private (int Client, int Soundscapes)? _mixerTyped;

    /// <summary>
    /// `snd_soundmixer` as the watcher typed it while this demo plays, until the client next writes it (B1022): a plain ConVar, whose
    /// writers are the soundscapes, the freeze cam and the local player's creation (<see cref="SoundMixerChoice"/>).
    /// </summary>
    /// <param name="host">The client, or null.</param>
    /// <param name="tick">The tick.</param>
    /// <param name="inHisEyes">Whether the ears are the recorder's own, whose client's writes count.</param>
    /// <param name="simulated">Whether the soundscape is simulated here, whose starts count.</param>
    /// <returns>The mixer's name, or null where the last write was not the watcher's.</returns>
    /// <remarks>
    /// A demo opened, or gone back in, is a demo started again in TF2, which makes the local player and so reverts it: a config's line
    /// never reaches the mix, and a set does not survive a seek back. One ahead passes the writes in between.
    /// </remarks>
    private string? TypedMixer(DemoHost? host, int tick, bool inHisEyes, bool simulated)
    {
        (int Client, int Soundscapes) writes = (host?.Entities?.SoundMixerWrites ?? 0, _soundscape.Dsp.Started);
        int sets = _settingsOwner.SoundMixerSets;

        if (!ReferenceEquals(_client, _mixerAsked.Client) || tick < _mixerAsked.Tick)
        {
            _mixerTyped = null;
        }
        else if (sets != _mixerAsked.Sets)
        {
            _mixerTyped = writes;
        }

        _mixerAsked = (_client, tick, sets);

        if (_mixerTyped is { } typed &&
            ((inHisEyes && typed.Client != writes.Client) || (simulated && typed.Soundscapes != writes.Soundscapes)))
        {
            _mixerTyped = null;
        }

        return _mixerTyped is null ? null : _settingsOwner.ConVar(SettingsPresenter.SoundMixerCommand);
    }

    /// <summary>The last <see cref="FrameSkip"/> the room took.</summary>
    private (int Generation, int Skips) _roomMoves;

    /// <summary>Hands the output the room the ears are in, with what the client and the settings say of it now (B1020).</summary>
    private void HearRoom(IAudioSink output, Ears ears, int? viewEntity)
    {
        // The room is the paint's too.
        using Lock.Scope held = AudioOutput.Mutex.EnterScope();

        if (_levels.Room is { } room)
        {
            DemoHost? host = _client?.Host;
            ClientEntity? his = viewEntity is { } player ? host?.Entities?.Get(player) : null;
            room.Right = ears.Right;
            room.Began = (his is not null && host?.Soundscape is not null, host?.SoundscapeFrom);
            room.Set = host?.RoomSet;
            room.HostTime = host?.HostTime ?? room.HostTime;
            room.Underwater = RoomTraces.Underwater(
                new Vector3(ears.Origin.X, ears.Origin.Y, ears.Origin.Z), his is { ObserverMode: 0 } ? his : null, _loaded?.Level, host?.Entities);
            AskRoom();
        }

        output.HearIn(_levels.Room, ears.Origin, viewEntity);
    }

    /// <summary>The room's ConVars as the watcher, the recording and the soundscapes have left them.</summary>
    private void AskRoom()
    {
        using Lock.Scope held = AudioOutput.Mutex.EnterScope();
        _levels.Room?.Obey(_settingsOwner.RoomEffect, _client?.Host?.RoomConVars ?? default, _soundscape.Dsp);
    }

    /// <summary>The demo's voice, through the engine's voice channels (<see cref="VoicePresenter"/>).</summary>
    private readonly VoicePresenter _voice;

    /// <summary>The client class of an entity of the open demo now, for a sound's mix groups (B1019); null for none.</summary>
    private string? ClassOf(int entity) => _client?.Host?.Entities?.Get(entity)?.ClassName;

    /// <summary>The voice presenter, for a test of what each pass hands it.</summary>
    internal VoicePresenter Voice => _voice;

    /// <summary>The soundscape system, for a test to start one the mix is then asked of.</summary>
    internal SoundscapeSystem Soundscapes => _soundscape;

    /// <summary>The demo <see cref="_voice"/>'s channels play.</summary>
    private DemoMoments? _voiceClient;

    private void PlayVoice(IAudioSink output, int tick, (float X, float Y, float Z) listener, (float X, float Y, float Z) right, HudHeard? heard)
    {
        // `cl_voice_filter` as the client has it now (B549 item 4): `ProcessVoiceData` asks it of each packet as it arrives,
        // which the channels do, so a change cuts nothing: what is buffered drains, as the engine's does.
        // No window attached (a sound-only caller) is the default "", which keeps everyone.
        string filter = _viewerWindow?.ClientConVars("cl_voice_filter") ?? string.Empty;

        if (!ReferenceEquals(_client, _voiceClient))
        {
            // A new demo: what the old one's channels play is silenced.
            _voice.Withdraw(output);
            _voiceRejected = 0;
            _voiceClient = _client;
        }

        // Before its first packet's entities the client has heard nothing.
        if (_client is not { } client || heard is null)
        {
            return;
        }

        // The paint is the client build's, which its `svc_VoiceInit` names: read in the signon, before any voice.
        _voice.OldClient = VoicePresenter.IsOldClientsDemo(_demo?.NetworkProtocol ?? 0, heard.VoiceInits);

        // The demo's own tick, on the played path: the pads and a landing's replay step by it.
        _voice.Interval = client.IntervalPerTick;
        _voice.FirstTick = client.FirstTick;

        // A paused frame is frozen (D279): who is drawn speaking holds, though the voice plays on.
        // A sound-only caller has no window, and so no pause.
        _voice.Frozen = _viewerWindow is { } window && window.Frame().ViewerPaused;
        _voice.MixAhead = _settingsOwner.SoundPainting.MixAhead;
        _voice.Scale = _settingsOwner.VoiceScale;
        _voice.Headphones = _settingsOwner.Headphones;
        _voice.LocalPlayer = client.Recorder;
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
            Time.Now,

            // The view entity is the recorder's: `svc_ServerInfo`'s player slot + 1, which a demo views from.
            client.Recorder ?? 0,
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
