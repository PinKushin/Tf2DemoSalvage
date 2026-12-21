using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One sound the recording plays, and when.</summary>
/// <param name="Tick">The tick the server sent it on.</param>
/// <param name="Name">
/// The resolved <c>soundprecache</c> entry, or empty when the number named nothing. Empty rather
/// than null because an unresolved sound is still a sound that happened — dropping it would make
/// "we cannot name it" indistinguishable from "the demo was silent here".
/// </param>
/// <param name="SoundNumber">The index as it arrived, kept so an unresolved one can be reported.</param>
/// <param name="EntityIndex">Which entity made it, which is where it is heard from.</param>
/// <param name="Channel">
/// <c>CHAN_*</c> — a channel plays one sound at a time, so a new one on a busy channel replaces
/// what was there. That is how a player's voice line cuts off their previous one.
/// </param>
/// <param name="Volume">0..1 as the server sent it, before attenuation.</param>
/// <param name="SoundLevel">
/// <c>SNDLVL_*</c> in decibels, which is what decides how far it carries. Valve's own falloff reads
/// this rather than a radius.
/// </param>
/// <param name="Pitch">100 is unshifted; the engine sends a percentage.</param>
/// <param name="DelaySeconds">
/// How long after the tick it should start. Sent for sounds the server schedules ahead, and
/// negative for one already in progress when the listener arrived.
/// </param>
/// <param name="OriginX">Where it is in the world, when the sound carries its own position.</param>
/// <param name="OriginY">Where it is in the world.</param>
/// <param name="OriginZ">Where it is in the world.</param>
/// <param name="IsAmbient">Whether it plays at a fixed volume regardless of distance.</param>
/// <param name="IsStop">Whether this stops a playing sound rather than starting one.</param>
/// <param name="FromSignon">
/// Whether it arrived in the signon block rather than in a packet — the map's ambience, already
/// looping when the recording began.
/// <para>
/// **Its stated tick is not when it should be heard, and that is measured.** On
/// <c>movement-test-pov-cp_process</c> six <c>)ambient/machine_hum.wav</c> arrive from the signon
/// stamped tick 4654, while every packet sound runs from tick 30 upward — so the signon carries the
/// SERVER's clock at the moment recording started and the packets carry the recording's own. Played
/// at 4654 the map's hum would begin seventy seconds in, and sorting by the stated tick would put
/// the whole opening minute after it.
/// </para>
/// </param>
/// <remarks>
/// **A flat record per sound rather than a track per entity**, which is the opposite of how props
/// are carried and deliberately so. A prop persists and is interpolated between keyframes; a sound
/// is an instant — it happens at a tick and is then the player's business, not the timeline's.
/// Modelling it as state to be sampled would mean asking "what sound is entity 12 at tick 4000",
/// which is not a question the format can answer.
///
/// **Ordered by tick across the whole recording**, so playback walks forward with a cursor rather
/// than searching. Seeking backwards is a binary search on the same list.
/// </remarks>
public readonly record struct SceneSound(
    int Tick,
    string Name,
    int SoundNumber,
    int EntityIndex,
    int Channel,
    float Volume,
    int SoundLevel,
    int Pitch,
    float DelaySeconds,
    float OriginX,
    float OriginY,
    float OriginZ,
    bool IsAmbient = false,
    bool IsStop = false,
    bool FromSignon = false)
{
    /// <summary>
    /// The sounds of a tick-ordered list in the half-open span (<paramref name="after"/>, <paramref name="through"/>], as
    /// the index range [Start, End): found from the end, since a played frame's span is at the tail of what the host has
    /// read (`SoundPresenter.Heard`, <see cref="DemoHost.Sounds"/>).
    /// </summary>
    /// <param name="sounds">The sounds, in tick order.</param>
    /// <param name="after">The last tick already taken.</param>
    /// <param name="through">The tick now played.</param>
    /// <returns>The range; Start equals End when the span holds nothing.</returns>
    public static (int Start, int End) Span(IReadOnlyList<SceneSound> sounds, int after, int through)
    {
        ArgumentNullException.ThrowIfNull(sounds);

        int start = sounds.Count;
        while (start > 0 && sounds[start - 1].Tick > after)
        {
            start--;
        }

        int end = start;
        while (end < sounds.Count && sounds[end].Tick <= through)
        {
            end++;
        }

        return (start, end);
    }

    /// <summary>
    /// How near the camera it must start to be played at all, or 0 for anywhere — a gate the CLIENT puts on a sound it
    /// emits, such as `ImpactCallback`'s `( MainViewOrigin() − vecOrigin ).LengthSqr() &lt; 1024²` (B415).
    /// </summary>
    public float AudibleWithin { get; init; }

    /// <summary>`SND_CHANGE_VOL`: changes the volume of this sound where it already plays, rather than starting it again.</summary>
    public bool ChangesVolume { get; init; }

    /// <summary>`SND_CHANGE_PITCH`: changes the pitch of this sound where it already plays.</summary>
    public bool ChangesPitch { get; init; }

    /// <summary>
    /// `SND_DELAY` (soundflags.h:123): <see cref="DelaySeconds"/> is a time on the server's clock, which the client maps
    /// onto its mixer's (`CL_DispatchSound`, engine.dll FUN_18008caf0; B732).
    /// </summary>
    public bool ServerTimed { get; init; }

    /// <summary>
    /// Whether the server sent it (`svc_Sounds`), not the client: `params.fromserver`, which `CL_DispatchSound` sets
    /// (engine.dll FUN_18008caf0) and the channel keeps as flag 0x40 at +0x13c (B732).
    /// </summary>
    public bool FromServer { get; init; }

    /// <summary>The script a client-made sound was emitted as, where its maker names it; null otherwise.</summary>
    public string? Script { get; init; }

    /// <summary>`SND_IGNORE_PHONEMES`: a voice source the mouth must not lip-sync to (B513).</summary>
    public bool IgnoresPhonemes { get; init; }

    /// <summary>
    /// `nSpeakerEntity` (soundinfo.h:366), -1 for none: the entity whose mouth this sound moves when it is not the one
    /// that made it — a speaker playing a player's line (B513).
    /// </summary>
    public int SpeakerEntity { get; init; } = -1;

    /// <summary>
    /// `SND_SPEAKER` (soundflags.h:125): a sound an `env_microphone` heard, played again from its speaker
    /// (envmicrophone.cpp:479). The engine keeps the bit on the channel (bit 3 of `+0x13c`), never sums such a channel
    /// into both ears, and does not play it at all when its wave loops (B724).
    /// </summary>
    public bool ThroughSpeaker { get; init; }

    /// <summary>
    /// For a sound the client resolved from a soundscript: which script, and the stream its `GetParametersForSound` draws
    /// from — so the wave is chosen when it plays, from the script's availability flags at that moment (B503), and the draws
    /// after it with it (B782). Null for the demo's own sounds, which name a wave already. <see cref="Name"/> and the drawn
    /// values are then what a full deck would give.
    /// </summary>
    public ScriptWaveDraw? WaveDraw { get; init; }

    /// <summary>
    /// Whether it plays from attachment 1 of its entity's model where the model has any (`AE_CL_PLAYSOUND`,
    /// `c_baseanimating.cpp:3988-4005`): a place only a posed model knows, so the listener's side puts it there, and the
    /// origin here is the entity's, which a model with none uses.
    /// </summary>
    public bool FromAttachment { get; init; }

    /// <summary>For a sound the client emits itself, where on its tick's frame it is made (B505); default for the demo's own.</summary>
    public ClientSoundOrder Order { get; init; }

    /// <summary>
    /// Whether a demo skip over its tick still makes it: a reliable temp entity's sound. An unreliable one is never queued
    /// while the demo player skips (engine.dll FUN_1801f9bc0), so it never deals (B504).
    /// </summary>
    public bool DealtBySkip { get; init; }
}
