using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>`C_BaseEntity::EmitSound( filter, entindex, name, &amp;origin )` — a script sound from an entity.</summary>
public static class EntitySounds
{
    /// <summary>The sound a script entry makes from an entity, drawn from a stream seeded by tick and entity.</summary>
    /// <param name="tick">When.</param>
    /// <param name="entity">`GetSoundSourceIndex()`.</param>
    /// <param name="name">The script name.</param>
    /// <param name="at">Where.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="emitted">
    /// True for `EmitSound` by script name, which deals the wave; false for a plain `GetParametersForSound` — a footstep,
    /// a physics impact, a sound patch — which only reads the deck (B503).
    /// </param>
    /// <param name="phase">Where on the client's frame it is made (B505).</param>
    /// <param name="stream">What draws it, for one of several an entity makes in a tick (B1306); null for its own (<see cref="Stream"/>).</param>
    /// <returns>
    /// The sound, or null when no script declares the name — `GetParametersForSound` fails and nothing plays. An emitted
    /// raw name plays as itself (<see cref="PlaysDirectly"/>, B569).
    /// </returns>
    public static SceneSound? Emit(
        int tick,
        int entity,
        string name,
        (float X, float Y, float Z) at,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        bool emitted,
        ClientSoundPhase phase,
        UniformRandomStream? stream = null)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (emitted && PlaysDirectly(name))
        {
            return Direct(tick, entity, name, at, new ClientSoundOrder(phase, 0, 0));
        }

        if (scripts is null || !scripts.TryGetValue(name, out SoundScriptEntry entry) || entry.Waves.Count == 0)
        {
            return null;
        }

        return ExplosionSounds.FromWorldAt(entry, stream ?? Stream(tick, entity), tick, at, emitted) with
        {
            EntityIndex = entity,
            Order = new ClientSoundOrder(phase, 0, 0),
        };
    }

    /// <summary>`StopSound( entindex, name )`: every wave the script names, on its channel (`SoundEmitterSystem.cpp:865-879`).</summary>
    /// <param name="tick">When.</param>
    /// <param name="entity">The entity it was emitted from.</param>
    /// <param name="name">The script name.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="phase">Where on the client's frame it is made.</param>
    /// <param name="at">Where a listener would place it; a stop is heard nowhere.</param>
    /// <returns>The stops; none for a name no script declares.</returns>
    public static IEnumerable<SceneSound> Stops(
        int tick, int entity, string name, IReadOnlyDictionary<string, SoundScriptEntry> scripts, ClientSoundPhase phase, (float X, float Y, float Z) at = default)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        if (!scripts.TryGetValue(name, out SoundScriptEntry entry))
        {
            return [];
        }

        return entry.Waves.Select(wave => new SceneSound(tick, wave, ExplosionSounds.NotPrecached, entity, entry.Channel, 0f, 0, 0, 0f, at.X, at.Y, at.Z)
        {
            IsStop = true,
            Order = new ClientSoundOrder(phase, 0, 0),
        });
    }

    /// <summary>Whether `CSoundEmitterSystem::EmitSound` plays a name as itself rather than as a script.</summary>
    /// <param name="name">The emitted name.</param>
    /// <returns>True for a name containing `.wav` or `.mp3` in either case, or starting with `!` (a sentence).</returns>
    /// <remarks>`SoundEmitterSystem.cpp:556-559`: both extensions by `Q_stristr`, before the script lookup.</remarks>
    internal static bool PlaysDirectly(string name) =>
        name.Contains(".wav", StringComparison.OrdinalIgnoreCase) ||
        name.Contains(".mp3", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith('!');

    /// <summary>A raw name played as itself: `enginesound->EmitSound` with `CBaseEntity::EmitSound`'s `EmitSound_t`.</summary>
    /// <param name="tick">When.</param>
    /// <param name="entity">The source entity.</param>
    /// <param name="name">The raw name, as emitted.</param>
    /// <param name="at">Where.</param>
    /// <param name="order">Where on the client's frame it is made.</param>
    /// <returns>The sound.</returns>
    /// <remarks>
    /// `CBaseEntity::EmitSound` sets only the name, time and origin (`SoundEmitterSystem.cpp:1190-1206`); the rest are
    /// the constructor's (`shareddefs.h:832-848`): channel 0 (`CHAN_AUTO`), `VOL_NORM`, `SNDLVL_NONE`, `PITCH_NORM`.
    /// No script, so no deck is dealt.
    /// </remarks>
    internal static SceneSound Direct(int tick, int entity, string name, (float X, float Y, float Z) at, ClientSoundOrder order) =>
        new(tick, name, ExplosionSounds.NotPrecached, entity, Channel: 0, Volume: 1f, SoundLevel: 0, Pitch: 100,
            DelaySeconds: 0f, at.X, at.Y, at.Z)
        {
            Order = order,
        };

    /// <summary>
    /// `SoundCreate` then `controller.Play( patch, 1.f, 100.f )`: `CSoundPatch::Init` (`soundenvelope.cpp:353-381`) keeps the
    /// script's wave, volume, soundlevel and channel, and the patch plays at pitch 100 and at volume 1 times the script volume
    /// it kept — a SCALED draw, whose script volume the deal supplies.
    /// </summary>
    /// <param name="drawn">The patch's `Init` draw (<see cref="Emit"/> with `emitted` false), or null when no script declares the name.</param>
    /// <param name="kept">Whether a later stop names it (a loop), so its deal is kept (<see cref="ScriptWaveDraw.Kept"/>).</param>
    /// <returns>The patch as played, or null.</returns>
    internal static SceneSound? PlayedPatch(SceneSound? drawn, bool kept) =>
        drawn is { } sound
            ? sound with { Pitch = PatchPitch, Volume = PatchVolume, WaveDraw = sound.WaveDraw! with { Scaled = true, Kept = kept } }
            : null;

    /// <summary>The volume `Play( patch, 1.f, 100.f )` plays a patch at.</summary>
    private const float PatchVolume = 1f;

    /// <summary>The pitch `Play( patch, 1.f, 100.f )` plays a patch at.</summary>
    private const int PatchPitch = 100;

    /// <summary>The stream an entity's sounds at a tick draw from.</summary>
    /// <param name="tick">When.</param>
    /// <param name="entity">The entity.</param>
    /// <returns>A stream seeded by both.</returns>
    /// <remarks>The engine draws from its global stream, which no demo records; seeded so a seek hears the same wave.</remarks>
    public static UniformRandomStream Stream(int tick, int entity)
    {
        UniformRandomStream random = new();
        random.SetSeed(SeedFor(tick, entity));
        return random;
    }

    /// <summary>The seed <see cref="Stream"/> gives an entity's sounds at a tick, for a caller that reuses its own stream.</summary>
    /// <param name="tick">When.</param>
    /// <param name="entity">The entity.</param>
    /// <returns>The seed.</returns>
    /// <remarks>
    /// Both whole in one 64-bit key, hashed (<see cref="Scene.ParticleEffects.SeedFor"/>): `tick · 64 + entity` gave
    /// `( t, e )` and `( t + k, e − 64k )` one stream, and edicts run to 2047 (B787).
    /// </remarks>
    public static int SeedFor(int tick, int entity) => Scene.ParticleEffects.SeedFor(((long)tick << 32) | (uint)entity);
}
