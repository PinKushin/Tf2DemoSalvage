using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the client's entities' sounds are made from: the level's scripts, its ground and the game's surfaces.</summary>
/// <param name="Scripts">The level's sound scripts, by name.</param>
/// <param name="Level">The map's geometry, or null with no map: no footstep finds ground.</param>
/// <param name="ImpactDecals">The map's surfaces by trace, or null when its content would not load.</param>
/// <param name="Surfaces">The install's surface properties, or null with no install.</param>
public sealed record EntitySoundWorld(
    IReadOnlyDictionary<string, SoundScriptEntry> Scripts, MapLevel? Level, ImpactDecals? ImpactDecals, VphysicsSurfaceProps? Surfaces);

/// <summary>
/// The sounds the client's entities make as its frame runs, which no demo carries (B172, D283 group G): an animation
/// event's (`C_BaseAnimating::FireEvent`, `C_BaseViewModel::FireEvent`), TF2's footstep (`C_TFPlayer::FireEvent`) and the
/// recorder's predicted landing.
/// </summary>
/// <remarks>
/// **On the host, not beside the drawing**: TF2 fires them in `C_BaseAnimating::Simulate`, for every entity in the PVS
/// whether or not a view holds it. The viewer walked them as it posed models, so a pass that posed nothing walked nothing,
/// and a seek had to pose the window before it to step each foot. Each host has its own, copied with it, so a seek resumes
/// the playthrough's feet with the entities they belong to.
///
/// The predicted landing's sound comes first: `CL_RunPrediction` runs before the frame renders.
///
/// *Not ported here:* an event that is no sound (a weapon hidden, a particle, a body group), the snow puff and the
/// Halloween footprints of 7001 (B963).
/// </remarks>
/// <param name="world">The loaded level's, asked each frame: null before one, when nothing sounds.</param>
public sealed class EntityFrameSounds(Func<EntitySoundWorld?> world) : IClientSounds
{
    private readonly EffectLog<SceneSound> _made = new();
    private readonly Footsteps _footsteps = new();

    /// <inheritdoc />
    public IReadOnlyList<SceneSound> Made => _made;

    /// <inheritdoc />
    public void Frame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.Entities is not { } list || (list.Landings.Count == 0 && list.FiredEvents.Count == 0) || world() is not { } at)
        {
            return;
        }

        int tick = host.PlaybackTick;

        // `CheckFalling` -> `PlayStepSound` (`gamemovement.cpp:3995`): only the recorder's, as no client runs movement for
        // anyone else and the server sends their landings beyond the PVS (`baseplayer_shared.cpp:717-722`).
        foreach (PredictedCommand landed in list.Landings)
        {
            (float volume, string? name) = landed.Landing!.Value;
            Keep(_footsteps.Land(tick, list.LocalPlayer, landed.Origin, name is null ? null : Named(at, name), volume, at.Scripts));
        }

        foreach ((ClientEntity entity, StudioEvent fired) in list.FiredEvents)
        {
            if (fired.PlaysSound)
            {
                // "We override sound requests so that we can play them locally on the owning player"
                // (`c_baseviewmodel.cpp:138-147`): the engine then follows its source, the owner.
                ClientEntity? owner = entity.IsViewModel && entity.ViewModelOwner is { } index ? list.Get(index) : null;
                Emit(tick, owner ?? entity, fired.Options, fromAttachment: owner is null, at);
            }
            else if (fired.Id == AnimationEventList.ExcludePlayerSound && entity.IsPlayer)
            {
                // `if ( !IsLocalPlayer() ) EmitSound( options )` (`c_tf_player.cpp:9194-9200`); nothing else handles it.
                if (entity.Index != list.LocalPlayer)
                {
                    Emit(tick, entity, fired.Options, fromAttachment: false, at);
                }
            }
            else if (fired.Id == StudioEvent.FootstepId && host.PlayerOf(entity) is { } stepper)
            {
                Keep(_footsteps.Step(tick, stepper, Ground(host, stepper, at), name => Named(at, name), at.Scripts, list.FlagLayout));
            }
        }
    }

    private void Emit(int tick, ClientEntity entity, string script, bool fromAttachment, EntitySoundWorld at)
    {
        // `GetAbsOrigin()`. ponytail: a parented entity's is its root parent's, whose offset and turn are not applied; the
        // channel follows the entity wherever the drawn scene has it.
        ClientEntity root = entity;
        while (root.MoveParent is { } parent)
        {
            root = parent;
        }

        if (EntitySounds.Emit(
                tick, entity.Index, script, root.LocalOrigin, at.Scripts, emitted: true,
                ClientSoundPhase.Simulate) is { } sound)
        {
            Keep(sound with { FromAttachment = fromAttachment });
        }
    }

    private void Keep(SceneSound? sound)
    {
        if (sound is { } made)
        {
            _made.Add(made);
        }
    }

    /// <summary>
    /// `C_BasePlayer::GetGroundSurface`: the surface a hull trace 64 units down finds, or null for none. *Interpolated:* the
    /// level's own mask stands in for `MASK_PLAYERSOLID_BRUSHONLY`, which keeps brush entities, so a door underfoot is ground.
    /// </summary>
    private static StepSurface? Ground(DemoHost host, ScenePlayer player, EntitySoundWorld at)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (at is not { Level: { } level, ImpactDecals: { } decals })
        {
            return null;
        }

        BspTrace trace = level.GroundTrace(
            (player.X, player.Y, player.Z), TimelineMoments.DoorsOf(host, level.BrushModels).Standing);

        return trace.Fraction >= 1f ? null : Surface(at, decals.SurfacePropOfTrace(trace));
    }

    private static StepSurface? Named(EntitySoundWorld at, string name) =>
        at.Surfaces is { } surfaces && surfaces.GetSurfaceIndex(name) is >= 0 and int index ? Surface(at, index) : null;

    private static StepSurface? Surface(EntitySoundWorld at, int index) =>
        at.Surfaces?.GetSurfaceData(index) is { } surface
            ? new StepSurface(surface.GameMaterial, surface.Sounds.StepLeft, surface.Sounds.StepRight)
            : null;
}
