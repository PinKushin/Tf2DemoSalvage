using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// Resolves a HUD element's `game_sounds.txt` name — announcer lines, chat pings — into a playable sound, on the
/// far side of <see cref="Scene.Hud.HudSoundEmitter"/> so <c>Tf2DemoSalvage.Scene</c> never references audio.
/// </summary>
/// <remarks>
/// **`C_BaseEntity::EmitSound` with `SOUND_FROM_LOCAL_PLAYER` and a `CLocalPlayerFilter`**
/// (`tf_hud_deathnotice.cpp:751`, `hud_basechat.cpp:793`) — always the local listener's own 2D sound, from no
/// particular place in the world. `EmitSoundByHandle` resolves the script exactly as <see cref="ExplosionSounds"/>
/// does for a world sound: one wave, a volume and a pitch drawn from the entry's ranges.
/// </remarks>
public static class HudSounds
{
    /// <summary>`SOUND_FROM_LOCAL_PLAYER`: at the ears, whatever soundlevel its script names (<see cref="SpeakerPan.FromLocalPlayer"/>, B1341).</summary>
    public const int FromLocalPlayer = SpeakerPan.FromLocalPlayer;

    /// <summary>Resolves one script name, drawing its wave, volume and pitch from a stream seeded by the tick and name.</summary>
    /// <param name="tick">When it was asked for.</param>
    /// <param name="scriptName">The `game_sounds.txt` entry — <c>"Game.Domination"</c>, <c>"HudChat.Message"</c>, and so on.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <returns>The sound, or null when no script declares the name — `GetParametersForSound` fails and nothing plays.</returns>
    public static SceneSound? Emit(int tick, string scriptName, IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        ArgumentNullException.ThrowIfNull(scriptName);

        // A game event's handler runs while the packet is parsed, before the frame's `OnRenderStart` (B505).
        ClientSoundOrder order = new(ClientSoundPhase.Network, 0, 0);

        // `EmitSound` plays a raw name as itself, before any script lookup (`SoundEmitterSystem.cpp:556-602`, B569).
        if (EntitySounds.PlaysDirectly(scriptName))
        {
            return EntitySounds.Direct(tick, FromLocalPlayer, scriptName, (0f, 0f, 0f), order);
        }

        if (scripts is null || !scripts.TryGetValue(scriptName, out SoundScriptEntry entry) || entry.Waves.Count == 0)
        {
            return null;
        }

        // The engine draws from its global stream, which no demo records; seeded so a seek hears the same wave.
        UniformRandomStream random = new();
        random.SetSeed(SeedFor(tick, scriptName));

        return ExplosionSounds.FromWorldAt(entry, random, tick, (0f, 0f, 0f), emitted: true) with
        {
            EntityIndex = FromLocalPlayer,
            SoundLevel = 0,
            Order = order,
        };
    }

    /// <summary>The seed <see cref="Emit"/> gives a script's stream at a tick.</summary>
    /// <param name="tick">When.</param>
    /// <param name="scriptName">The script's name.</param>
    /// <returns>The seed.</returns>
    /// <remarks>
    /// The name's FNV-1a (<see cref="SequenceHash"/>), not <c>string.GetHashCode</c>, which .NET randomizes per process, so a
    /// run, and the next one, hear the same draws (B784).
    /// </remarks>
    public static int SeedFor(int tick, string scriptName)
    {
        ArgumentNullException.ThrowIfNull(scriptName);

        return ImpactSounds.SeedFor(unchecked((tick * 131) + (int)SequenceHash.Add(SequenceHash.Empty, scriptName)));
    }
}
