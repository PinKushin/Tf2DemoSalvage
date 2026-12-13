using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>A decapitated corpse's sound, which no demo carries (B762).</summary>
/// <remarks>
/// `C_TFRagdoll::OnDataChanged` creates a ragdoll rather than gibs, then on `IsDecapitation()` runs `CreateTFHeadGib()` and
/// `EmitSound( "TFPlayer.Decapitated" )` (`c_tf_player.cpp:1239-1245`). That is the ragdoll entity's own sound, in the
/// data-changed phase of the frame the corpse arrives. *Interpolated:* it sits where the corpse was made and does not
/// follow it, as <see cref="MedigunSounds"/> does for its loop.
/// </remarks>
public static class DecapitationSounds
{
    /// <summary>The script the ragdoll emits.</summary>
    public const string Name = "TFPlayer.Decapitated";

    /// <summary>Every decapitated corpse's sound, in tick order.</summary>
    /// <param name="corpses">The demo's corpses.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <returns>The sounds.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> For(IReadOnlyList<SceneRagdoll> corpses, IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(scripts);

        List<SceneSound> sounds = [];

        foreach (SceneRagdoll corpse in corpses)
        {
            // `if ( m_bGib ) CreateTFGibs( … ); else { CreateTFRagdoll(); if ( IsDecapitation() ) … }`.
            if (corpse.Gib || !RagdollProps.IsDecapitation(corpse))
            {
                continue;
            }

            if (EntitySounds.Emit(
                    corpse.FirstTick, corpse.EntityIndex, Name, (corpse.X, corpse.Y, corpse.Z), scripts, emitted: true,
                    ClientSoundPhase.DataChanged) is { } sound)
            {
                sounds.Add(sound with { Script = Name });
            }
        }

        return [.. sounds.OrderBy(static sound => sound.Tick)];
    }

    /// <summary>What an entity list did with a scheduled sound's corpse (<see cref="BuildOf"/>).</summary>
    public enum CorpseBuild
    {
        /// <summary>Built, or not a decapitation at all: the sound plays.</summary>
        Built,

        /// <summary>Released before its data change, a placeholder: the sound is never made.</summary>
        NeverBuilt,

        /// <summary>Not read yet: the list stands before the corpse's packet, and the sound waits for it.</summary>
        Unread,
    }

    /// <summary>What a list of corpses did with a scheduled sound's corpse.</summary>
    /// <param name="corpses">The drawn corpses (<c>TimelineMoments.CorpsesAt</c>).</param>
    /// <param name="sound">A scheduled sound.</param>
    /// <returns>Whether the corpse was built, never built, or not read yet.</returns>
    /// <remarks>
    /// The schedule's decapitations come from the timeline's corpses, built one read tick at a time. `TFPlayer.Decapitated`
    /// is emitted only from `C_TFRagdoll::OnDataChanged` (`c_tf_player.cpp:1239-1245`), which runs once a frame for what the
    /// entity list holds at its end (`cdll_client_int.cpp:2020-2041`). So the sound is the host's frame that builds the
    /// corpse, not the frame the schedule crosses its tick: a host still before the corpse's packet holds nothing for it,
    /// and a corpse made and deleted inside one host frame is a placeholder, ending before it starts. A slot made, released
    /// and made again in one frame holds a placeholder and a built corpse at the same tick; the built one emits
    /// (`c_tf_player.cpp:1245`).
    /// </remarks>
    public static CorpseBuild BuildOf(IReadOnlyList<SceneRagdoll> corpses, SceneSound sound)
    {
        ArgumentNullException.ThrowIfNull(corpses);

        if (sound.Script != Name)
        {
            return CorpseBuild.Built;
        }

        bool placeholder = false;
        foreach (SceneRagdoll corpse in corpses)
        {
            if (corpse.EntityIndex != sound.EntityIndex || corpse.FirstTick != sound.Tick)
            {
                continue;
            }

            if (corpse.LastTick >= corpse.FirstTick)
            {
                return CorpseBuild.Built;
            }

            placeholder = true;
        }

        return placeholder ? CorpseBuild.NeverBuilt : CorpseBuild.Unread;
    }

    /// <summary>
    /// A frame's sounds as the drawn list builds their corpses (<see cref="BuildOf"/>): first the waiting decapitations whose
    /// corpse is now built, then the frame's scheduled sounds less those whose corpse was never built; a decapitation whose
    /// corpse is not read yet waits in <paramref name="unread"/> for the frame that builds it.
    /// </summary>
    /// <param name="corpses">The drawn corpses, or null for none, which keeps every sound.</param>
    /// <param name="sounds">The frame's scheduled sounds.</param>
    /// <param name="unread">The decapitations still waiting, kept by the caller across frames.</param>
    /// <param name="repositioned">Whether the frame is a skip's: nothing queued before one waits across it (a seek's landing then takes its pre-roll's, `SoundPresenter.DealRebuiltLanding`).</param>
    /// <returns>The sounds, the same list when none is added or dropped.</returns>
    public static IReadOnlyList<SceneSound> Kept(
        IReadOnlyList<SceneRagdoll>? corpses, IReadOnlyList<SceneSound> sounds, IList<SceneSound> unread, bool repositioned)
    {
        ArgumentNullException.ThrowIfNull(sounds);
        ArgumentNullException.ThrowIfNull(unread);

        // A skip's frame plays none of the schedule (`SoundSchedule.Advance` answers none), so all this does there is forget.
        if (repositioned)
        {
            unread.Clear();
        }

        // Only a source other than `TimelineMoments` has no list, and it never queues one.
        if (corpses is null)
        {
            return sounds;
        }

        // Loops, not LINQ: this runs every played frame, and a lambda over `corpses` allocates its closure each call.
        List<SceneSound>? kept = null;
        for (int i = 0; i < unread.Count;)
        {
            CorpseBuild build = BuildOf(corpses, unread[i]);
            if (build == CorpseBuild.Built)
            {
                (kept ??= new List<SceneSound>(sounds.Count + 1)).Add(unread[i]);
            }

            if (build == CorpseBuild.Unread)
            {
                i++;
            }
            else
            {
                unread.RemoveAt(i);
            }
        }

        for (int i = 0; i < sounds.Count; i++)
        {
            CorpseBuild build = BuildOf(corpses, sounds[i]);
            if (build == CorpseBuild.Built)
            {
                kept?.Add(sounds[i]);
                continue;
            }

            if (build == CorpseBuild.Unread)
            {
                unread.Add(sounds[i]);
            }

            if (kept is null)
            {
                kept = new List<SceneSound>(sounds.Count);
                for (int before = 0; before < i; before++)
                {
                    kept.Add(sounds[before]);
                }
            }
        }

        return kept ?? sounds;
    }
}
