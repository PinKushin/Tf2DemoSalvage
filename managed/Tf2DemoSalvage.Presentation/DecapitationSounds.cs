using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a corpse sounds as it is made, which no demo carries: turned to gold or to ice, shocked (B1338), decapitated (B762).</summary>
/// <remarks>
/// `C_TFRagdoll::OnDataChanged` creates a ragdoll rather than gibs, whose `CreateTFRagdoll` has the first three
/// (`c_tf_player.cpp:730-740`, `:934-939`), then on `IsDecapitation()` runs `CreateTFHeadGib()` and
/// `EmitSound( "TFPlayer.Decapitated" )` (`:1239-1245`). Each is the ragdoll entity's own sound, in the
/// data-changed phase of the host frame that builds the corpse (<see cref="SceneRagdoll.BuiltTick"/>, D283): a corpse made
/// and released inside one frame is a placeholder, never built, and never sounds. *Interpolated:* it sits where the corpse
/// was made and does not follow it, as <see cref="MedigunSounds"/> does for its loop.
/// </remarks>
public static class DecapitationSounds
{
    /// <summary>The script a decapitated ragdoll emits.</summary>
    public const string Name = "TFPlayer.Decapitated";

    private const string Gold = "Saxxy.TurnGold";
    private const string Ice = "Icicle.TurnToIce";
    private const string Shocked = "TFPlayer.MedicChargedDeath";

    /// <summary>Every script a corpse can emit.</summary>
    public static IReadOnlyList<string> Precached { get; } = [Gold, Ice, Shocked, Name];

    /// <summary>What one corpse emits, in `CreateTFRagdoll`'s order and then `OnDataChanged`'s.</summary>
    private static IEnumerable<string> Of(SceneRagdoll corpse)
    {
        if (RagdollProps.TurnsToGold(corpse))
        {
            yield return Gold;
        }

        if (corpse.Ice)
        {
            yield return Ice;
        }

        if (corpse.Electrocuted)
        {
            yield return Shocked;
        }

        if (RagdollProps.IsDecapitation(corpse))
        {
            yield return Name;
        }
    }

    /// <summary>The sounds of the corpses the host built, from <paramref name="from"/> on.</summary>
    /// <param name="corpses">Every corpse the host built, in frame order (<see cref="CorpseFeed.All"/>).</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="from">How many were already sounded.</param>
    /// <returns>Their sounds, in order.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> For(
        IReadOnlyList<SceneRagdoll> corpses, IReadOnlyDictionary<string, SoundScriptEntry> scripts, int from = 0)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(scripts);

        List<SceneSound>? sounds = null;

        for (int index = from; index < corpses.Count; index++)
        {
            SceneRagdoll corpse = corpses[index];

            // `if ( m_bGib ) CreateTFGibs( … ); else { CreateTFRagdoll(); if ( IsDecapitation() ) … }`; a placeholder, released
            // before its data change, was never built and ends before it starts.
            if (corpse.BuiltTick is not { } built || corpse.LastTick < corpse.FirstTick || corpse.Gib)
            {
                continue;
            }

            foreach (string script in Of(corpse))
            {
                if (EntitySounds.Emit(built, corpse.EntityIndex, script, corpse.Start, scripts, emitted: true, ClientSoundPhase.DataChanged) is { } sound)
                {
                    (sounds ??= []).Add(sound with { Script = script });
                }
            }
        }

        return sounds ?? (IReadOnlyList<SceneSound>)[];
    }
}
