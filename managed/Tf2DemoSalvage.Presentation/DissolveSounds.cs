using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>`EmitSound( "TFPlayer.Dissolve" )`: a corpse that dissolves whole, at its first think (`c_tf_player.cpp:1404-1412`, B1303).</summary>
/// <remarks>*Interpolated:* it sits where the corpse was made and does not follow it, as <see cref="DecapitationSounds"/>'.</remarks>
public static class DissolveSounds
{
    /// <summary>The script the ragdoll emits.</summary>
    public const string Name = "TFPlayer.Dissolve";

    /// <summary>This frame's.</summary>
    /// <param name="tick">The frame.</param>
    /// <param name="corpses">The host's dead.</param>
    /// <param name="begun">Those that began, by their place among them (<see cref="ClientDissolves.Begun"/>).</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <returns>One each.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> For(
        int tick, IReadOnlyList<SceneRagdoll> corpses, IReadOnlyList<int> begun, IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(begun);
        ArgumentNullException.ThrowIfNull(scripts);

        List<SceneSound>? sounds = null;

        for (int index = 0; index < begun.Count; index++)
        {
            SceneRagdoll corpse = corpses[begun[index]];

            if (EntitySounds.Emit(tick, corpse.EntityIndex, Name, corpse.Start, scripts, emitted: true, ClientSoundPhase.Simulate) is { } sound)
            {
                (sounds ??= []).Add(sound with { Script = Name });
            }
        }

        return sounds ?? (IReadOnlyList<SceneSound>)[];
    }
}
