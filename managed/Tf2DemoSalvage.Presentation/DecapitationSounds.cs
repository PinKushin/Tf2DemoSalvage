using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a corpse sounds as it is made, which no demo carries: turned to gold or to ice, shocked (B1338), decapitated (B762), blown up by the Bombinomicon (B1305).</summary>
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

    private const string Exploded = "Bombinomicon.Explode";

    /// <summary>Every script a corpse can emit.</summary>
    public static IReadOnlyList<string> Precached { get; } = [Gold, Ice, Shocked, Name, Exploded];

    /// <summary>What one corpse emits, in `CreateTFRagdoll`'s order and then `OnDataChanged`'s.</summary>
    private static IEnumerable<string> Of(SceneRagdoll corpse)
    {
        // `if ( m_bGib ) CreateTFGibs( … ); else { CreateTFRagdoll(); if ( IsDecapitation() ) … }`, and of the pieces' only the Bombinomicon's blast
        // is heard (`c_tf_player.cpp:1099`, B1305).
        if (corpse.Gib)
        {
            if (corpse.Bombinomicon)
            {
                yield return Exploded;
            }

            yield break;
        }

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
    /// <param name="blasts">Where those that lay whole blew up (<see cref="ClientCorpses.Blasts"/>).</param>
    /// <returns>Their sounds, in order.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> For(
        IReadOnlyList<SceneRagdoll> corpses,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        int from = 0,
        IReadOnlyDictionary<int, Vector3>? blasts = null)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(scripts);

        List<SceneSound>? sounds = null;

        for (int index = from; index < corpses.Count; index++)
        {
            SceneRagdoll corpse = corpses[index];

            // A placeholder, released before its data change, was never built and ends before it starts.
            if (corpse.BuiltTick is not { } built || corpse.LastTick < corpse.FirstTick)
            {
                continue;
            }

            // `EmitSound` is the entity's, and one in pieces at once has stood nowhere but at the map's origin (<see cref="ClientCorpses.Blasts"/>).
            (float X, float Y, float Z) at = (corpse.Gib, corpse.BlownFrom) switch
            {
                (false, _) => corpse.Start,
                (true, not null) when blasts?.TryGetValue(index, out Vector3 blast) == true => (blast.X, blast.Y, blast.Z),
                _ => default,
            };
            ClientSoundPhase phase = corpse.BlownFrom is null ? ClientSoundPhase.DataChanged : ClientSoundPhase.Simulate;

            foreach (string script in Of(corpse))
            {
                if (EntitySounds.Emit(built, corpse.EntityIndex, script, at, scripts, emitted: true, phase) is { } sound)
                {
                    (sounds ??= []).Add(sound with { Script = script });
                }
            }
        }

        return sounds ?? (IReadOnlyList<SceneSound>)[];
    }
}
