namespace Tf2DemoSalvage.Audio;

/// <summary>Somewhere to send sound, so a system that schedules it needs no device.</summary>
/// <remarks>
/// **Three methods, because three is all the soundscape system uses.** Narrow on purpose per the
/// interface-segregation rule: <see cref="AudioOutput"/> also opens a device, reclaims finished
/// voices, stops everything and disposes, and none of that is any business of a caller deciding
/// which loop should be playing.
///
/// **Why it exists at all: <see cref="SoundscapeSystem"/> could be moved out of the window and
/// still not be testable.** The move made it a game system; this makes it an ASSERTABLE one. A
/// concrete <see cref="AudioOutput"/> needs OpenAL and a real device, so a test of "does a fade
/// that finished get stopped" would have needed a sound card — which is how logic ends up untested
/// while looking extracted (B188, B184).
///
/// The engine's own split is the same shape: <c>C_SoundscapeSystem</c> decides what should be
/// playing and calls through <c>enginesound</c>, which is an interface
/// (<c>IEngineSound</c>) rather than the mixer itself.
///
/// **One thread.** Every call comes from the viewer's frame loop (<c>ViewerSession</c>'s frame calls
/// <c>PlaySounds</c>, which steps <c>SoundPresenter</c> and the soundscape), and the settings a pass reads are set
/// from that same UI thread, so no implementation locks. A caller on another thread would need one.
/// </remarks>
public interface IAudioSink
{
    /// <summary>Starts a sound on an entity's channel.</summary>
    /// <param name="sample">The decoded samples.</param>
    /// <param name="leftPan">Left channel scale.</param>
    /// <param name="rightPan">Right channel scale.</param>
    /// <param name="gain">Volume.</param>
    /// <param name="pitch">Playback rate.</param>
    /// <param name="entity">Which entity it belongs to.</param>
    /// <param name="channel">Which channel of that entity.</param>
    /// <returns>The voice's own handle, for <see cref="SetVoiceGain"/>; 0 when nothing was started.</returns>
    /// <remarks>
    /// From a sink whose <see cref="HandsOutVoices"/> is true, 0 means the start was refused and nothing plays; from one
    /// that never hands them out, 0 is all it ever answers and the sound is addressed by entity and channel.
    /// </remarks>
    public int Play(
        SoundSample sample,
        float leftPan,
        float rightPan,
        float gain,
        float pitch,
        int entity,
        int channel);

    /// <summary>Starts a sound heard from a place, which the channel steal weighs (B730).</summary>
    /// <param name="sample">The decoded samples.</param>
    /// <param name="leftPan">Left channel scale.</param>
    /// <param name="rightPan">Right channel scale.</param>
    /// <param name="gain">Volume, without the walls' share where <see cref="SoundPlace.Walls"/> says it.</param>
    /// <param name="pitch">Playback rate.</param>
    /// <param name="entity">Which entity it belongs to.</param>
    /// <param name="channel">Which channel of that entity.</param>
    /// <param name="place">Its origin, the listener and whether it is the local player's.</param>
    /// <returns>As <see cref="Play"/>, which a sink that steals no channel is asked instead.</returns>
    public int PlayAt(
        SoundSample sample,
        float leftPan,
        float rightPan,
        float gain,
        float pitch,
        int entity,
        int channel,
        SoundPlace place) =>
        Play(sample, leftPan, rightPan, gain * (place.Walls ?? 1f), pitch, entity, channel);

    /// <summary>
    /// Starts a voice channel's sound, which streams: <c>VoiceSE_StartChannel</c> (engine.dll x64 FUN_18005a670) starts a
    /// sound whose source, <c>CAudioSourceVoice</c>, pulls the channel's ring through <c>Voice_GetOutputData</c>
    /// (<c>0x180057dc0</c>) as the mixer paints. The first samples are those the first paint reads; the rest arrive by
    /// <see cref="Feed"/>. Picked, stolen and spatialised as <see cref="PlayAt"/>; it ends only when silenced.
    /// </summary>
    /// <param name="first">The first read's samples, a mono 16-bit voice source.</param>
    /// <param name="leftPan">Left channel scale.</param>
    /// <param name="rightPan">Right channel scale.</param>
    /// <param name="gain">Volume.</param>
    /// <param name="entity">Which entity it belongs to.</param>
    /// <param name="channel">Which channel of that entity.</param>
    /// <param name="place">Its origin, the listener and whether it is the local player's.</param>
    /// <returns>As <see cref="PlayAt"/>, which a sink that does not stream is asked instead.</returns>
    public int PlayStream(
        SoundSample first,
        float leftPan,
        float rightPan,
        float gain,
        int entity,
        int channel,
        SoundPlace place) =>
        PlayAt(first, leftPan, rightPan, gain, 1f, entity, channel, place);

    /// <summary>Hands a streaming voice what the voice mixer read since the last pass, after what it already holds.</summary>
    /// <param name="voice">The handle <see cref="PlayStream"/> returned.</param>
    /// <param name="samples">Mono 16-bit samples at the voice's rate; may be empty.</param>
    /// <returns>Whether that voice still plays; never, from a sink that does not stream.</returns>
    public bool Feed(int voice, System.ReadOnlyMemory<short> samples) => false;

    /// <summary>
    /// The first output sample of the mixer's clock the feeds that follow cover, for a sink that keeps that clock itself; a
    /// device that plays as it is fed needs none.
    /// </summary>
    /// <param name="first">The paint's first output sample.</param>
    public void Painting(long first)
    {
        // A device that plays as it is fed keeps no clock of the mixer's.
    }

    /// <summary>Why the last start that answered 0 played nothing; <see cref="StartRefusal.None"/> from a sink that does not say.</summary>
    public StartRefusal Refusal => StartRefusal.None;

    /// <summary>
    /// `CL_DispatchSound`'s delay for a `SND_DELAY` start: its server time mapped onto this sink's mixer clock, at least
    /// 1e-6 (B732). Asked once, when the sound is dispatched.
    /// </summary>
    /// <param name="time">The start's server time.</param>
    /// <returns>The delay in seconds; 0 from a sink with no mixer clock, which starts it at once.</returns>
    public float DelayFor(ServerSoundTime time) => 0f;

    /// <summary>Moves a voice's channel to where its entity now is, for the channel steal (B730).</summary>
    /// <param name="voice">The handle <see cref="PlayAt"/> returned.</param>
    /// <param name="origin">Where its entity is.</param>
    public void MoveVoice(int voice, (float X, float Y, float Z) origin)
    {
        // A sink that steals no channel has no use for where one is.
    }

    /// <summary>Changes a playing sound's volume, for a fade.</summary>
    /// <param name="entity">Which entity.</param>
    /// <param name="channel">Which channel.</param>
    /// <param name="gain">The new volume.</param>
    /// <returns>Whether anything was playing there to change.</returns>
    public bool SetGain(int entity, int channel, float gain);

    /// <summary>Whether <see cref="Play"/> hands out voice handles, so that 0 from it means "refused".</summary>
    public bool HandsOutVoices => false;

    /// <summary>Changes one voice's volume — one engine channel, so overlapping CHAN_AUTO sounds stay apart (B545).</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="gain">The new volume.</param>
    /// <returns>Whether that voice is still playing.</returns>
    public bool SetVoiceGain(int voice, float gain);

    /// <summary>Changes one voice's playback rate, as `S_AlterChannel` changes the one channel it matched.</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="pitch">The new rate, 1 unshifted.</param>
    /// <returns>Whether that voice is still playing.</returns>
    public bool SetVoicePitch(int voice, float pitch);

    /// <summary>Re-pans one voice, as each frame's spatialisation re-pans every channel (B724).</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="leftPan">The left ear's share, from <see cref="SpeakerPan"/>.</param>
    /// <param name="rightPan">The right ear's share.</param>
    /// <returns>Whether that voice is still playing; a sink with no ears to move answers false.</returns>
    public bool SetVoicePan(int voice, float leftPan, float rightPan) => false;

    /// <summary>Changes a playing sound's playback rate — `SND_CHANGE_PITCH`.</summary>
    /// <param name="entity">Which entity.</param>
    /// <param name="channel">Which channel.</param>
    /// <param name="pitch">The new rate, 1 unshifted.</param>
    /// <returns>Whether anything was playing there to change.</returns>
    public bool SetPitch(int entity, int channel, float pitch);

    /// <summary>Silences everything at once, for a seek.</summary>
    /// <remarks>
    /// **A seek silences the world rather than fading it.** Sounds are scheduled from the demo
    /// by tick, so after a jump the ones in flight belong to a moment the viewer has left, and
    /// letting them finish plays the old place over the new one.
    /// </remarks>
    public void SilenceAll();

    /// <summary>Releases voices that have finished, and says how many.</summary>
    /// <returns>How many were freed.</returns>
    public int Reclaim();

    /// <summary>Silences one channel.</summary>
    /// <param name="entity">Which entity.</param>
    /// <param name="channel">Which channel.</param>
    /// <remarks>
    /// Not <c>Stop</c>: CA1716 refuses a reserved keyword on an interface member, because it makes
    /// the member awkward to implement from other languages. <see cref="AudioOutput"/> keeps its own
    /// <c>Stop</c> and implements this explicitly.
    /// </remarks>
    public void Silence(int entity, int channel);

    /// <summary>Silences the first voice playing one sound on a channel — `SND_STOP` through `S_AlterChannel` (B416).</summary>
    /// <param name="entity">Which entity.</param>
    /// <param name="channel">Which channel.</param>
    /// <param name="sample">The sound, matched as the engine matches `ch->sfx`: the cached sample for its name.</param>
    /// <returns>The handle of the voice it stopped, so a caller following it forgets that one; 0 when none.</returns>
    public int Silence(int entity, int channel, SoundSample sample);

    /// <summary>The gain over the whole mix — `volume`, or 0 under `snd_mute_losefocus` — applied after every sound's own.</summary>
    public float MasterGain { get; set; }

    /// <summary>Hands over TF2's mix groups (B1019), before each frame's starts: one mixer for every output.</summary>
    /// <param name="mixer">The mixer, or null to play everything at 1.</param>
    public void MixBy(SoundMixer? mixer)
    {
        // A sink that mixes nothing has no channel to mix.
    }

    /// <summary>Hands over the watcher's settings of the paint, before each frame's starts.</summary>
    /// <param name="painting">The settings.</param>
    public void PaintBy(SoundPainting painting)
    {
        // A sink that mixes nothing paints nothing.
    }

    /// <summary>Hands over TF2's room effect (B1020), before each frame's starts: one for every output.</summary>
    /// <param name="room">The effect, or null for none.</param>
    /// <param name="listener">Where the ears are, which decides how much of each sound goes through it.</param>
    /// <param name="viewEntity">Whose eyes they are in, whose own sounds are at the ears; null for nobody's.</param>
    public void HearIn(RoomEffect? room, (float X, float Y, float Z) listener, int? viewEntity)
    {
        // A sink that mixes nothing has no room to put it through.
    }

    /// <summary>
    /// One frame of <c>S_Update</c> over what this sink plays: each channel's volume ramp (B724; <see cref="SpeakerVolume"/>)
    /// and the speech ducker (B719; <see cref="SpeechDucker"/>).
    /// </summary>
    /// <param name="ducking">The ConVars.</param>
    /// <param name="frameTime">The frame's length in seconds.</param>
    public void Update(SpeechDucking ducking, float frameTime)
    {
        // A sink that mixes nothing has no channel to ramp, measure or duck.
    }

    /// <summary>One frame of <c>Voice_Idle</c>'s overdrive duck (B549; <see cref="VoiceOverdrive"/>).</summary>
    /// <param name="overdriving">The ConVars.</param>
    /// <param name="assigned">How many voice channels are in use, their pad included.</param>
    /// <param name="frameTime">The host frame time: demo time, nothing while paused.</param>
    /// <param name="enabled"><c>voice_enable</c>.</param>
    public void VoiceIdle(VoiceOverdriving overdriving, int assigned, float frameTime, bool enabled = true)
    {
        // A sink that mixes nothing has no channel to duck.
    }

    /// <summary>Fades one voice in its samples, outside its channel's volume ramp — the voice mixer's fade.</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="fade">The fade, 1 for none.</param>
    /// <returns>Whether that voice is still playing; never, from a sink that mixes nothing.</returns>
    public bool SetVoiceFade(int voice, float fade) => false;
}
