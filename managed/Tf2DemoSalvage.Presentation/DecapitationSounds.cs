using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>A decapitated corpse's sound, which no demo carries (B762).</summary>
/// <remarks>
/// `C_TFRagdoll::OnDataChanged` creates a ragdoll rather than gibs, then on `IsDecapitation()` runs `CreateTFHeadGib()` and
/// `EmitSound( "TFPlayer.Decapitated" )` (`c_tf_player.cpp:1239-1245`). That is the ragdoll entity's own sound, in the
/// data-changed phase of the host frame that builds the corpse (<see cref="SceneRagdoll.BuiltTick"/>, D283): a corpse made
/// and released inside one frame is a placeholder, never built, and never sounds. *Interpolated:* it sits where the corpse
/// was made and does not follow it, as <see cref="MedigunSounds"/> does for its loop.
/// </remarks>
public static class DecapitationSounds
{
    /// <summary>The script the ragdoll emits.</summary>
    public const string Name = "TFPlayer.Decapitated";

    /// <summary>The sounds of the decapitated corpses the host frames of (<paramref name="after"/>, <paramref name="through"/>] built.</summary>
    /// <param name="corpses">Every corpse the host built, in frame order (<see cref="CorpseFeed.All"/>).</param>
    /// <param name="after">The last tick already sounded.</param>
    /// <param name="through">The last tick to sound.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="known">How many were already sounded (<see cref="FeedSpan"/>).</param>
    /// <returns>One sound per decapitation built in the span; an empty span allocates nothing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> Between(
        IReadOnlyList<SceneRagdoll> corpses,
        int after,
        int through,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        int known = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(scripts);

        int start = FeedSpan.Start(corpses, after, known, static corpse => corpse.BuiltTick);
        List<SceneSound>? sounds = null;

        for (int index = start; index < corpses.Count && corpses[index].BuiltTick is { } built && built <= through; index++)
        {
            SceneRagdoll corpse = corpses[index];

            // `if ( m_bGib ) CreateTFGibs( … ); else { CreateTFRagdoll(); if ( IsDecapitation() ) … }`; a placeholder, released
            // before its data change, ends before it starts.
            if (corpse.LastTick < corpse.FirstTick || corpse.Gib || !RagdollProps.IsDecapitation(corpse))
            {
                continue;
            }

            if (EntitySounds.Emit(
                    built, corpse.EntityIndex, Name, (corpse.X, corpse.Y, corpse.Z), scripts, emitted: true,
                    ClientSoundPhase.DataChanged) is { } sound)
            {
                (sounds ??= []).Add(sound with { Script = Name });
            }
        }

        return sounds ?? (IReadOnlyList<SceneSound>)[];
    }
}
