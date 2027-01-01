using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the client's own sounds are made from: the level's scripts, its ground and the game's surfaces.</summary>
/// <param name="Scripts">The level's sound scripts, by name.</param>
/// <param name="Level">The map's geometry, or null with no map: no footstep finds ground.</param>
/// <param name="ImpactDecals">The map's surfaces by trace, or null when its content would not load: no bullet's landing sounds.</param>
/// <param name="Surfaces">The install's surface properties, or null with no install.</param>
public sealed record ClientSoundWorld(
    IReadOnlyDictionary<string, SoundScriptEntry> Scripts, MapLevel? Level, ImpactDecals? ImpactDecals, VphysicsSurfaceProps? Surfaces)
{
    /// <summary>
    /// The script a blast plays (`ExplosionEffects.SoundFor` with its item's replacement for the local team it fired under,
    /// `tf_fx_explosions.cpp:127-157`), or null to sound no blast.
    /// </summary>
    public Func<SceneExplosion, string>? ExplosionSound { get; init; }

    /// <summary>An item's `set_weapon_mode`, which picks a medigun's loop (`GetMedigunType`), or null for the stock type.</summary>
    public Func<int, int>? MedigunMode { get; init; }

    /// <summary>A weapon's sound by its slot's name: its item, class, holder's class and team (`GameContent.WeaponSound`); null without an install.</summary>
    public Func<int?, string?, int?, int, string, string?>? WeaponSound { get; init; }

    /// <summary>The item schema, which says whose steps leave Halloween's prints; null without an install.</summary>
    public ItemSchema? Items { get; init; }

    /// <summary>The watcher's own ConVars by name, null where unset; null for none set.</summary>
    public Func<string, string?>? ConVars { get; init; }
}

/// <summary>
/// The sounds the client makes as its frame runs, which no demo carries (B172, B415, D283 group G), each with the wave its
/// script's deck deals it: its mediguns' patches, a decapitated corpse's, an animation event's (`C_BaseAnimating::FireEvent`,
/// `C_BaseViewModel::FireEvent`), TF2's footstep (`C_TFPlayer::FireEvent`), the recorder's predicted landing and his own
/// guns and swings (`WeaponSound`), a blast's
/// (`TFExplosionCallback`) and a bullet's where it lands (`ImpactCallback`).
/// </summary>
/// <remarks>
/// **On the host, not beside the drawing**: TF2 fires them in the frame, whether or not a view holds the entity. The viewer
/// walked them as it posed models, so a pass that posed nothing walked nothing, and a seek had to pose the window before it to
/// step each foot. Each host has its own, copied with it, so a seek resumes the playthrough's feet with the entities they
/// belong to.
///
/// **And so is the deck** (B503, D270): a script's `available` flags are what every wave dealt since the level loaded left, so
/// no window before a seek rebuilds them, and a sound's wave is settled here, as `EmitSoundByHandle` settles it before the
/// engine asks who hears it. What only a view decides (a tracer's whiz, a HUD line) is the sound
/// presenter's.
///
/// *Not here:* an event that is no sound, which the entity list and <see cref="ClientDecals"/> take (B963).
/// </remarks>
/// <param name="world">The loaded level's, asked each frame: null before one, when nothing sounds.</param>
public sealed class ClientFrameSounds(Func<ClientSoundWorld?> world) : IClientSounds
{
    private readonly EffectLog<SceneSound> _made = new();
    private readonly Footsteps _footsteps = new();

    /// <summary>The shot whose pellets are landing now, and the impact sounds it has played.</summary>
    private readonly ShotSoundGroup _shotSounds = new();

    /// <summary>The scrape loops of the client's physics (`friction_t`).</summary>
    private readonly PhysicsFrictionSounds _scrapes = new();

    /// <summary>The frame's sounds before they are dealt; empty between frames.</summary>
    private readonly List<SceneSound> _frame = [];

    /// <summary>Each medigun's heal and disrupt patch playing now, as it was dealt, by its draw.</summary>
    private readonly Dictionary<ScriptWaveDraw, SceneSound> _loops = [];

    /// <summary>How much of each of the host's lists earlier frames sounded.</summary>
    private int _blasts;
    private int _acts;
    private int _corpses;
    private int _impacts;
    private int _dispatches;
    private int _sparks;
    private int _mapBlasts;

    /// <inheritdoc />
    public IReadOnlyList<SceneSound> Made => _made;

    /// <summary>
    /// The mediguns' loops playing now, for a landing to match (D270: a loop is state, and a seek lands on the playthrough's).
    /// A detach is a patch too, but one wave that ends by itself, so it is not among them.
    /// </summary>
    public IReadOnlyCollection<SceneSound> Loops => _loops.Values;

    /// <summary>
    /// How far each of <see cref="Loops"/> has come at each `master_vol`, 0 to 255, by its draw, in hundredths of a tick of its wave (ticks
    /// times pitch): a loop too quiet to hear stands on its sample (`AudioOutput.ListChannels`, B1023) and a pitch hurries it, so its age
    /// does not say where in its wave it is.
    /// </summary>
    public IReadOnlyDictionary<ScriptWaveDraw, long[]> LoopProgress => _progress;

    private readonly Dictionary<ScriptWaveDraw, long[]> _progress = [];

    /// <summary>The tick <see cref="_progress"/> counts to.</summary>
    private int _countedTo;

    /// <summary>The ticks since the last frame, each loop at the volume and pitch it was left at.</summary>
    private void CountProgress(int tick)
    {
        int passed = Math.Max(0, tick - _countedTo);
        _countedTo = tick;

        foreach ((ScriptWaveDraw draw, SceneSound loop) in _loops)
        {
            _progress[draw][Math.Clamp((int)MathF.Round(SpeakerVolume.Master(loop.Volume) * 255f), 0, 255)] += (long)passed * loop.Pitch;
        }
    }

    /// <summary>Every script's wave flags as this client's sounds left them.</summary>
    public ScriptWaveDeck Deck { get; } = new();

    /// <inheritdoc />
    public void Frame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.Entities is not { } list)
        {
            return;
        }

        IReadOnlyList<SceneExplosion> blasts = host.Effects.Explosions.All;
        IReadOnlyList<SceneMedigunSound> acts = host.MedigunSounds.All;
        IReadOnlyList<SceneRagdoll> corpses = host.Corpses.All;
        IReadOnlyList<ShotImpact> impacts = DemoMoments.ShotsOf(host)?.Impacts ?? [];
        EffectDispatchFeed dispatches = host.Effects.Dispatches;

        (int blast, int act, int corpse, int impact, int dispatch) = (_blasts, _acts, _corpses, _impacts, _dispatches);
        (_blasts, _acts, _corpses, _impacts, _dispatches) = (blasts.Count, acts.Count, corpses.Count, impacts.Count, dispatches.All.Count);

        IReadOnlyList<SceneSpark> sparks = host.Effects.Sparks.All;
        int spark = _sparks;
        _sparks = sparks.Count;
        IReadOnlyList<SceneBlast> mapBlasts = host.Effects.Blasts.All;
        int mapBlast = _mapBlasts;
        _mapBlasts = mapBlasts.Count;

        // A silent frame, the usual one, asks nothing and allocates nothing.
        SoundPatches weapons = list.WeaponSounds;
        CountProgress(host.PlaybackTick);
        Ramp(weapons);
        bool silent = weapons.Acts.Count == 0 && spark == _sparks && mapBlast == _mapBlasts && blast == _blasts && act == _acts && corpse == _corpses && impact == _impacts && dispatch == _dispatches &&
            list.Landings.Count == 0 && list.OwnSounds.Count == 0 && list.FiredEvents.Count == 0 &&
            _scrapes.Playing == 0 && ClientPhysics.Of(host) is null or { Impacts.Count: 0, Frictions.Count: 0, Splashes.Now: 0 };
        if (silent || world() is not { } at)
        {
            return;
        }

        if (at.ExplosionSound is { } soundFor)
        {
            _frame.AddRange(ExplosionSounds.For(blasts, soundFor, at.Scripts, blast));
        }

        _frame.AddRange(MedigunSounds.For(acts, at.Scripts, at.MedigunMode, act));
        Weapons(host, list, weapons.Acts, at);
        _frame.AddRange(DecapitationSounds.For(corpses, at.Scripts, corpse, ClientPhysics.Of(host)?.Corpses.Blasts));

        if (ClientPhysics.Of(host) is { } physics)
        {
            _frame.AddRange(DissolveSounds.For(host.PlaybackTick, corpses, physics.Dissolves.Begun, at.Scripts));
        }

        Simulated(host, list, at);
        Tumbled(host, at);
        Landed(host, list, at, impacts, impact, dispatches, dispatch);
        _frame.AddRange(ImpactSounds.OfRicochets(sparks, spark, at.Scripts));
        _frame.AddRange(ImpactSounds.OfBlasts(mapBlasts, mapBlast, at.Scripts));

        // The order the frame makes them in: its phases, then — for the packets a long frame read — the tick, and for the temp
        // entities the queue's own order, which no tick of theirs outranks. Stable, so a tie keeps the order above.
        foreach (SceneSound sound in _frame.OrderBy(static one => (
                     one.Order.Phase, one.Order.Phase == ClientSoundPhase.TempEntities ? 0 : one.Tick, one.Order.TempEntity, one.Order.Within)))
        {
            // On the frame's tick, which is when it starts. **One with a camera gate is not dealt here**: `ImpactCallback` asks the camera before it
            // emits anything (`tf_fx_impacts.cpp:75-92`), and only the view has one, so the sound presenter deals it, once near enough (B783).
            if ((sound.AudibleWithin > 0f ? sound : Deck.Dealt(sound, at.Scripts)) is not { } dealt)
            {
                continue;
            }

            SceneSound made = dealt with { Tick = host.PlaybackTick };
            _made.Add(made);

            // Of what this client makes only a medigun's, a weapon's and a scrape's patches are named again; a stop is its start's draw.
            if (made.WaveDraw is { Kept: true } patch && !MedigunSounds.IsDetach(patch.Script))
            {
                if (made.IsStop)
                {
                    _loops.Remove(patch);
                    _progress.Remove(patch);
                }
                else if (made.ChangesVolume && _loops.TryGetValue(patch, out SceneSound playing))
                {
                    // A scrape's change, heard already: the same loop, as far in as it was.
                    _loops[patch] = playing with { Volume = made.Volume, Pitch = made.Pitch };
                }
                else
                {
                    _loops[patch] = made;
                    _progress[patch] = new long[256];
                }
            }
        }

        _frame.Clear();
    }

    /// <summary>
    /// `UpdateFrictionSounds`, then `PlayImpactSounds` from the back of the frame's list (`physics.cpp:465-476`, `vphysics_sound.h:40`): what the
    /// corpses, the gibs and the map's loose props are heard to do (B172, B1037).
    /// </summary>
    private void Tumbled(DemoHost host, ClientSoundWorld at)
    {
        if (at.Surfaces is not { } surfaces || ClientPhysics.Of(host) is not { } physics)
        {
            return;
        }

        // `FX_GunshotSplash` and its slime twin end with a sound each, from the world (`fx_water.cpp:237-248`), and a hard splash is five of them (B1074).
        UniformRandomStream? splashing = null;

        for (int index = physics.Splashes.All.Count - physics.Splashes.Now; index < physics.Splashes.All.Count; index++)
        {
            BodySplash splash = physics.Splashes.All[index];

            for (int one = 0; splash.Hard && ImpactEffects.ShowSplashes(host.Entities) && one < BodySplash.HardSplashes; one++)
            {
                if (EntitySounds.Emit(
                    host.PlaybackTick, ExplosionSounds.FromWorld, ImpactSounds.WaterSplash, (splash.Center.X, splash.Center.Y, splash.Center.Z),
                    at.Scripts, emitted: false, ClientSoundPhase.Physics,

                    // Each draws its own volume and pitch, one after another (B1306).
                    splashing ??= EntitySounds.Stream(host.PlaybackTick, ExplosionSounds.FromWorld)) is { } heard)
                {
                    _frame.Add(heard);
                }
            }
        }

        IReadOnlyList<PhysicsImpactSound> struck = physics.Impacts;
        _frame.AddRange(_scrapes.Step(host.PlaybackTick, host.CurTime, physics.Frictions, physics.PlaceOf, surfaces, at.Scripts));

        for (int index = struck.Count - 1; index >= 0; index--)
        {
            if (PhysicsImpactSounds.For(host.PlaybackTick, struck[index], surfaces, at.Scripts) is { } sound)
            {
                _frame.Add(sound);
            }
        }
    }

    /// <summary>
    /// Each weapon patch playing (<see cref="SoundPatches"/>, B1023), by its number: its start as made, before the deal, and the volume and
    /// pitch its loop was last given.
    /// </summary>
    private readonly Dictionary<int, (SceneSound Start, float Volume, int Pitch)> _patches = [];

    /// <summary>The ramps of the patches playing since before this frame, on their loops: what the listener hears them at.</summary>
    private void Ramp(SoundPatches weapons)
    {
        // By index: an interface's enumerator is garbage every frame.
        for (int index = 0; index < weapons.Playing.Count; index++)
        {
            SoundPatch patch = weapons.Playing[index];
            if (_patches.TryGetValue(patch.Id, out (SceneSound Start, float Volume, int Pitch) held) &&
                (held.Volume, held.Pitch) != (patch.Volume, patch.Pitch) &&
                held.Start.WaveDraw is { } draw && _loops.TryGetValue(draw, out SceneSound loop))
            {
                _patches[patch.Id] = (held.Start, patch.Volume, patch.Pitch);
                _loops[draw] = Deck.Named(loop with { Volume = patch.Volume, Pitch = patch.Pitch, ChangesVolume = true, ChangesPitch = true });
            }
        }
    }

    /// <summary>What the miniguns and flamethrowers started, ended and emitted, each from the weapon.</summary>
    private void Weapons(DemoHost host, ClientEntityList list, IReadOnlyList<WeaponSoundAct> acts, ClientSoundWorld at)
    {
        foreach (WeaponSoundAct act in acts)
        {
            if (act is { Stops: true, Patch: { } ended })
            {
                if (_patches.Remove(ended.Id, out (SceneSound Start, float Volume, int Pitch) held))
                {
                    _frame.Add(held.Start with { Tick = host.PlaybackTick, IsStop = true, Order = new ClientSoundOrder(act.Phase, 0, 0) });
                }

                continue;
            }

            // Deleted in the frame it sounded in: `EntIndex()` is −1 and nothing plays (`soundenvelope.cpp:453-457`).
            if (list.Get(act.Weapon) is not { } weapon ||
                (act.Patch?.Script ?? NameOf(host, list.Get(weapon.WeaponOwner ?? ClientEntity.NoParent), weapon, act.Patch?.Slot ?? act.Slot!, at)) is not { } name)
            {
                continue;
            }

            if (act.Patch is not { } patch)
            {
                Emit(host, weapon, name, fromAttachment: false, at, act.Phase);
            }
            else if (EntitySounds.PlayedPatch(
                EntitySounds.Emit(host.PlaybackTick, weapon.Index, name, RootOf(weapon).LocalOrigin, at.Scripts, emitted: false, act.Phase), kept: true) is { } played)
            {
                SceneSound start = played with { Volume = patch.StartVolume, Pitch = patch.StartPitch };
                _patches[patch.Id] = (start, start.Volume, start.Pitch);
                _frame.Add(start);
            }
        }
    }

    /// <summary>The entity whose place a parented one's sounds are from; see <see cref="Emit"/>.</summary>
    private static ClientEntity RootOf(ClientEntity entity)
    {
        ClientEntity root = entity;
        while (root.MoveParent is { } parent)
        {
            root = parent;
        }

        return root;
    }

    /// <summary>What the frame's prediction and `Simulate`s played.</summary>
    private void Simulated(DemoHost host, ClientEntityList list, ClientSoundWorld at)
    {
        int tick = host.PlaybackTick;

        // `CheckFalling` -> `PlayStepSound` (`gamemovement.cpp:3995`): only the recorder's, as no client runs movement for
        // anyone else and the server sends their landings beyond the PVS (`baseplayer_shared.cpp:717-722`). First, as
        // `CL_RunPrediction` runs before the frame renders. None while he is seen from outside: "animevents will take care of that"
        // (`CTFPlayer::PlayStepSound`, `tf_player_shared.cpp:12826-12832`).
        foreach (PredictedCommand landed in host.ThirdPersonView is null ? list.Landings : [])
        {
            (float volume, string? name) = landed.Landing!.Value;
            SceneSound? sound = _footsteps.Land(tick, list.LocalPlayer, landed.Origin, name is null ? null : Named(at, name), volume, at.Scripts);
            Keep(sound);
            if (sound is not null && list.Get(list.LocalPlayer) is { } local && host.PlayerOf(local) is { } recorder)
            {
                PrintInHisEyes(host, recorder, at);
            }
        }

        // His own guns and swings (`WeaponSound`, B945): the server's sound leaves him out, whatever weapon he holds by now.
        foreach (OwnSound own in list.OwnSounds)
        {
            if (list.Get(list.LocalPlayer) is not { } shooter || list.Get(own.Weapon) is not { } weapon ||
                (own.Switch is { } turned && !new HudConVars(null, at.ConVars).GetBool(turned)))
            {
                continue;
            }

            if (own is { Script: { } ended, Stops: true })
            {
                _frame.AddRange(EntitySounds.Stops(tick, weapon.Index, ended, at.Scripts, ClientSoundPhase.Prediction));
            }
            else if (own.Script is { } script)
            {
                Emit(host, own.FromWeapon ? weapon : shooter, script, fromAttachment: false, at, own.Phase, own.Changed);
            }
            else if (!own.FromWeapon)
            {
                WeaponSound(host, shooter, weapon, own.Slot, ClientSoundPhase.Prediction, at);
            }
            else if (NameOf(host, shooter, weapon, own.Slot, at) is { } blast)
            {
                // `StartFlame`'s `EmitSound( filter, entindex(), … )` (`tf_weapon_flamethrower.cpp:2307-2314`).
                Emit(host, weapon, blast, fromAttachment: false, at, ClientSoundPhase.Prediction);
            }
        }

        foreach ((ClientEntity entity, StudioEvent fired) in list.FiredEvents)
        {
            // The Horsemann's and Monoculus's `FireEvent` never reach the base's (B1343); what they play is with the own sounds above.
            if (entity.Boss is { KeepsEvents: true })
            {
                continue;
            }

            if (fired.PlaysSound)
            {
                // "We override sound requests so that we can play them locally on the owning player"
                // (`c_baseviewmodel.cpp:138-147`): the engine then follows its source, the owner.
                ClientEntity? owner = entity.IsViewModel && entity.ViewModelOwner is { } index ? list.Get(index) : null;
                Emit(host, owner ?? entity, fired.Options, fromAttachment: owner is null, at);
            }
            else if (fired.Id == AnimationEventList.ExcludePlayerSound && entity.IsPlayer)
            {
                // `if ( !IsLocalPlayer() ) EmitSound( options )` (`c_tf_player.cpp:9194-9200`); nothing else handles it.
                if (entity.Index != list.LocalPlayer)
                {
                    Emit(host, entity, fired.Options, fromAttachment: false, at);
                }
            }
            else if (fired.Id == StudioEvent.FootstepId && host.PlayerOf(entity) is { } stepper)
            {
                Keep(_footsteps.Step(tick, stepper, Ground(host, stepper, at), name => Named(at, name), at.Scripts, list.FlagLayout));
            }
            else if (fired.Id == AnimationEventList.PlayWeaponSound && entity.IsPlayer &&
                list.Get(entity.ActiveWeapon ?? ClientEntity.NoParent) is { } held)
            {
                // `AE_WPN_PLAYWPNSOUND` (`c_tf_player.cpp:9154-9164`): `WeaponSound( slot )` on what he holds.
                WeaponSound(host, entity, held, fired.Options, ClientSoundPhase.Simulate, at);
            }
        }
    }

    /// <summary>
    /// `OnEmitFootstepSound`'s "Halloween-specific bonus footsteps for viewmodel-rendering only" (`tf_player_shared.cpp:12157-12190`):
    /// with each step that sounds, for a player not drawn because the view is in his eyes. An undrawn player's animation walks
    /// no event (`c_baseanimating.cpp:3568-3572`), so the steps it sounds are the recorder's predicted landings.
    /// </summary>
    private static void PrintInHisEyes(DemoHost host, ScenePlayer player, ClientSoundWorld at)
    {
        if (!player.Conditions.IsStealthed && !player.Conditions.Has(PlayerConditions.Disguised) &&
            HalloweenFootsteps.Of(host, at.Items, player) is { } print)
        {
            // `PATTACH_CUSTOMORIGIN` and control point 0 at his origin, unturned.
            host.Effects.Dispatches.CreateStep(
                player.EntityIndex, print.System, host.PlaybackTick, ((player.X, player.Y, player.Z), default), print.Colour, inHisEyes: true);
        }
    }

    /// <summary>`CBaseCombatWeapon::WeaponSound( slot )` (`basecombatweapon_shared.cpp:1902-1959`): the weapon's sound, from its owner.</summary>
    private void WeaponSound(DemoHost host, ClientEntity player, ClientEntity weapon, string slot, ClientSoundPhase phase, ClientSoundWorld at)
    {
        if (NameOf(host, player, weapon, slot, at) is { } sound)
        {
            Emit(host, player, sound, fromAttachment: false, at, phase);
        }
    }

    /// <summary>`CTFWeaponBase::GetShootSound` (`tf_weaponbase.cpp:4669-4691`) of a weapon somebody holds, or nobody; null for none.</summary>
    private static string? NameOf(DemoHost host, ClientEntity? player, ClientEntity weapon, string slot, ClientSoundWorld at)
    {
        // "a define used in replacing visuals via itemdefs" (`tf_weaponbase.cpp:4676-4684`).
        const int Invaders = 3, InvadingGiants = 4;

        bool giant = weapon.Team == Invaders && host.Frame?.Rules.MannVsMachine is true && player is not null &&
            host.PlayerOf(player) is { IsMiniBoss: true };

        return at.WeaponSound?.Invoke(
            weapon.Item?.DefinitionIndex, weapon.ClassName, player?.PlayerClass, giant ? InvadingGiants : weapon.Team, slot);
    }

    /// <summary>
    /// The sounds of the bullets and server impacts that landed this frame (`ImpactCallback`, `tf_fx_impacts.cpp:30-133`),
    /// each against whom it struck as the frame left him.
    /// </summary>
    private void Landed(
        DemoHost host,
        ClientEntityList list,
        ClientSoundWorld at,
        IReadOnlyList<ShotImpact> impacts,
        int firstImpact,
        EffectDispatchFeed dispatches,
        int firstDispatch)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (at.ImpactDecals is not { } surfaces)
        {
            return;
        }

        for (int index = firstImpact; index < impacts.Count; index++)
        {
            ShotImpact bullet = impacts[index];

            // Into water: a splash and nothing else (`BulletWater`).
            if (bullet.WaterEntry is null && LandingOf(host, list, at, surfaces, bullet) is { } landing)
            {
                Land(OnMetal(host, list, (bullet.Struck ?? bullet.Solid?.Entity) is { } struck ? list.Get(struck) : null, landing), bullet, at);
            }
        }

        // **A shot's group closes with its landing** (`EndGroupingSounds`, `tf_fx_shared.cpp:99`): its pellets all land in the
        // frame that fired it.
        _shotSounds.End();

        if (firstDispatch == dispatches.All.Count)
        {
            return;
        }

        // One on the world that the client's own trace missed, a grate's say, is on no surface: `Impact` answers false, and `PlayImpactSound`
        // takes the server's origin and surfaceprop (`fx_impact.cpp:378-390`, B795, B802).
        for (int index = firstDispatch; index < dispatches.All.Count; index++)
        {
            SceneEffectDispatch missed = dispatches.All[index];

            // `SplashCallback`: what the server saw fall into water, a weapon say (B1074).
            if (ImpactEffects.IsSplash(dispatches.Names.Name(missed.Name)) && ImpactEffects.ShowSplashes(host.Entities) &&
                EntitySounds.Emit(
                    missed.Tick, ExplosionSounds.FromWorld, ImpactSounds.WaterSplash, missed.Origin, at.Scripts, emitted: false, ClientSoundPhase.TempEntities) is { } splash)
            {
                _frame.Add(splash with { Order = BulletStrikes.ShotOrder(missed.TempEntity, 0) });
                continue;
            }

            if (missed.Entity == 0 && string.Equals(dispatches.Names.Name(missed.Name), ServerImpacts.ImpactEffect, StringComparison.Ordinal) &&
                !MetTheWorld(impacts, firstImpact, missed.TempEntity))
            {
                BulletLanding landing = new(missed.Tick, missed.Origin, at.Surfaces?.GetSurfaceData(missed.SurfaceProp)?.BulletImpactSound, Ricochets: false)
                {
                    Order = BulletStrikes.ShotOrder(missed.TempEntity, 0),
                    Refused = true,
                };

                _frame.AddRange(ImpactSounds.For(landing, ImpactSounds.SeedFor((-1 - index) * 32), at.Scripts));
            }
        }

        List<(int Index, SceneEffectDispatch Dispatch)> onEntities = [];
        ServerImpacts.CollectOnEntities(dispatches.All, dispatches.Names.Name, firstDispatch, onEntities);

        // The server's `Impact` on an entity (B415): `PlayImpactSound` takes the server's origin and surfaceprop whenever the
        // client's trace hit the same entity, and that trace's end is the hitbox a few units away. Outside any shot's group.
        foreach ((int index, SceneEffectDispatch impact) in onEntities)
        {
            if (ServerImpacts.Impacts(impact))
            {
                BulletLanding landing = new(
                    impact.Tick,
                    impact.Origin,
                    at.Surfaces?.GetSurfaceData(impact.SurfaceProp)?.BulletImpactSound,
                    impact.DamageType == ImpactSounds.DamageBullet)
                {
                    Order = BulletStrikes.ShotOrder(impact.TempEntity, 0),
                    Refused = !ClientDecals.Marks(host, surfaces, impact.SurfaceProp, impact.DamageType, list.Get(impact.Entity)),
                };

                // The dispatch's number among every dispatch fired, as a server impact on the world draws by (`ShotImpact.Shot`).
                _frame.AddRange(ImpactSounds.For(OnMetal(host, list, list.Get(impact.Entity), landing), ImpactSounds.SeedFor((-1 - index) * 32), at.Scripts));
            }
        }
    }

    private const string TankClass = "CTFTankBoss";
    private const string RobotScript = "MVM_Robot.BulletImpact";
    private const string GiantScript = "MVM_Giant.BulletImpact";
    private const string TankScript = "MVM_Tank.BulletImpact";

    /// <summary>What a bullet on a robot or a tank plays, for the level's precache.</summary>
    public static IReadOnlyList<string> MetalScripts { get; } = [RobotScript, GiantScript, TankScript];

    /// <summary>
    /// What a landing on one of Mann vs. Machine's robots or on a tank sounds as instead of its surface (`ImpactCallback`, `tf_fx_impacts.cpp:55-131`,
    /// B1338): "every other one of the mvm impacts are emitted from the world to allow for ~2 impacts playing at a time", which is three of four, and the
    /// fourth its own, a giant's its own script.
    /// </summary>
    /// <remarks>*Interpolated:* a tank's is counted however far the camera is, where the engine counts those within 1024 units.</remarks>
    /// <param name="host">The host.</param>
    /// <param name="list">The client's entities, which keep both counts.</param>
    /// <param name="struck">What it landed on, or null for the world.</param>
    /// <param name="landing">The landing as any other's.</param>
    /// <returns>The landing as it sounds.</returns>
    private static BulletLanding OnMetal(DemoHost host, ClientEntityList list, ClientEntity? struck, BulletLanding landing)
    {
        if (struck is null || host.Frame?.Rules.MannVsMachine != true)
        {
            return landing;
        }

        // `nApparentTeam`: a robot disguised as a defender sounds as one.
        if (host.PlayerOf(struck) is { } man)
        {
            if ((man.Conditions.Has(PlayerConditions.Disguised) ? man.DisguiseTeam : man.Team) != SceneTeams.Blu)
            {
                return landing;
            }

            bool own = list.RobotImpacts++ % 4 == 0;

            return landing with
            {
                ImpactSound = own && man.IsMiniBoss ? GiantScript : RobotScript,
                Source = own ? struck.Index : ExplosionSounds.FromWorld,
                AtAnyDistance = true,
                Ungrouped = true,
            };
        }

        if (struck.ClassName != TankClass)
        {
            return landing;
        }

        return landing with
        {
            ImpactSound = TankScript,
            Source = list.TankImpacts++ % 4 == 0 ? struck.Index : ExplosionSounds.FromWorld,
            Ungrouped = true,
        };
    }

    /// <summary>Whether the client's trace of a server's impact met the world: one of this frame's impacts is it. By index, as the list is the whole demo's.</summary>
    private static bool MetTheWorld(IReadOnlyList<ShotImpact> impacts, int first, int place)
    {
        for (int index = first; index < impacts.Count; index++)
        {
            if (impacts[index].FromServer && impacts[index].Place == place)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What one bullet sounds as where it landed, or null for nothing: `UTIL_ImpactTrace` is only for an entity off the
    /// shooter's team (`tf_player_shared.cpp:10510-10527`), so a bullet a teammate stopped is silent, an enemy's sounds on him,
    /// and a miss on the world behind.
    /// </summary>
    private static BulletLanding? LandingOf(
        DemoHost host, ClientEntityList list, ClientSoundWorld at, ImpactDecals surfaces, ShotImpact bullet)
    {
        if (bullet.Solid is { } solid && !solid.Takes(bullet))
        {
            return null;
        }

        if (bullet.Struck is not { } who)
        {
            // No decal on the surface, or a skipped one, and `Impact` traced nothing (B795).
            return at.Surfaces is { } props && ImpactSounds.OnWorld(bullet, surfaces, props) is { } landing
                ? landing with { Refused = bullet.MetRagdoll || !surfaces.Takes(bullet, ClientDecals.IsBloodless(host)) }
                : null;
        }

        // `FireBullet`'s teammate rule, then `ImpactCallback`'s gate on what `UTIL_ImpactTrace` dispatched (B796).
        // *Interpolated:* the surface is `flesh`, what TF2's player bones declare, not read from the struck hitbox's bone.
        int flesh = at.Surfaces?.GetSurfaceIndex("flesh") ?? -1;
        return list.Get(who) is { } entity && host.PlayerOf(entity) is { } victim &&
            victim.Team != bullet.Team && ServerImpacts.Impacts(bullet.DamageType, victim)
                ? new BulletLanding(
                    bullet.Tick,
                    bullet.End,
                    at.Surfaces?.GetSurfaceData(flesh)?.BulletImpactSound,
                    bullet.DamageType == ImpactSounds.DamageBullet)
                {
                    Refused = bullet.MetRagdoll || !ClientDecals.Marks(host, surfaces, flesh, bullet.DamageType, entity),
                }
                : null;
    }

    /// <summary>
    /// A bullet's landing, but for a repeat in its shot's sound group (`ImpactSoundGroup`, `tf_fx_shared.cpp:40`): the same
    /// impact sound within 300 units of one the shot already played. The server's impacts are not a shot's:
    /// `StartGroupingSounds` brackets `FX_FireBullets` alone.
    /// </summary>
    private void Land(BulletLanding landing, ShotImpact bullet, ClientSoundWorld at)
    {
        if (!bullet.FromServer)
        {
            _shotSounds.Start(bullet.Shot);

            if (!landing.Ungrouped && landing.ImpactSound is { } name && !_shotSounds.Allows(name, new Vector3(landing.At.X, landing.At.Y, landing.At.Z)))
            {
                return;
            }
        }

        _frame.AddRange(ImpactSounds.For(
            landing with { Order = BulletStrikes.ShotOrder(bullet.Place, bullet.Bullet) },
            ImpactSounds.SeedFor((bullet.Shot * 32) + bullet.Bullet),
            at.Scripts));
    }

    private void Emit(
        DemoHost host,
        ClientEntity entity,
        string script,
        bool fromAttachment,
        ClientSoundWorld at,
        ClientSoundPhase phase = ClientSoundPhase.Simulate,
        (float? Volume, int Pitch)? changed = null)
    {
        // `GetAbsOrigin()`. ponytail: a parented entity's is its root parent's, whose offset and turn are not applied; the
        // channel follows the entity wherever the drawn scene has it.
        if (EntitySounds.Emit(
                host.PlaybackTick, entity.Index, Modified(host, entity, script, at), RootOf(entity).LocalOrigin, at.Scripts, emitted: true, phase) is { } sound)
        {
            sound = sound with { FromAttachment = fromAttachment };
            Keep(changed is { } to ? sound with { Volume = to.Volume ?? sound.Volume, Pitch = to.Pitch } : sound);
        }
    }

    /// <summary>
    /// `CTFPlayer::ModifyEmitSoundParams` (`tf_player_shared.cpp:12193-12202`): what is emitted from a player goes through the
    /// weapon he holds, and what a weapon emits itself goes through its own; a rocket launcher with `centerfire_projectile` (the
    /// Original) reloads with Quake's sound (`tf_weapon_rocketlauncher.cpp:222-225`). *Not here:* the Beggar's Bazooka's own reload and its rising pitch
    /// (`:198-221`), whose step is the loading that prediction refuses (B947).
    /// </summary>
    private static string Modified(DemoHost host, ClientEntity entity, string script, ClientSoundWorld at)
    {
        const string Stock = "Weapon_RPG.Reload";

        if (script != Stock || at.Items is not { } items || host.Entities is not { } list)
        {
            return script;
        }

        ClientEntity? held = entity.IsPlayer ? list.Get(entity.ActiveWeapon ?? ClientEntity.NoParent) : entity;
        return held is { Item: { } weapon } && held.ClassName?.StartsWith("CTFRocketLauncher", StringComparison.Ordinal) is true &&
            AttributeHooks.RoundFloatToInt(new AttributeHooks(items).OnOwnedItem(
                list.Get(held.WeaponOwner ?? ClientEntity.NoParent)?.OwnAttributes, weapon, "centerfire_projectile", 0f)) != 0
                ? "Weapon_QuakeRPG.Reload"
                : script;
    }

    private void Keep(SceneSound? sound)
    {
        if (sound is { } made)
        {
            _frame.Add(made);
        }
    }

    /// <summary>
    /// `C_BasePlayer::GetGroundSurface`: the surface a hull trace 64 units down finds, or null for none. *Interpolated:* the
    /// level's own mask stands in for `MASK_PLAYERSOLID_BRUSHONLY`, which keeps brush entities, so a door underfoot is ground.
    /// </summary>
    private static StepSurface? Ground(DemoHost host, ScenePlayer player, ClientSoundWorld at)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (at is not { Level: { } level, ImpactDecals: { } decals })
        {
            return null;
        }

        BspTrace trace = level.GroundTrace(
            (player.X, player.Y, player.Z), DemoMoments.DoorsOf(host, level.BrushModels).Standing);

        return trace.Fraction >= 1f ? null : Surface(at, decals.SurfacePropOfTrace(trace));
    }

    private static StepSurface? Named(ClientSoundWorld at, string name) =>
        at.Surfaces is { } surfaces && surfaces.GetSurfaceIndex(name) is >= 0 and int index ? Surface(at, index) : null;

    private static StepSurface? Surface(ClientSoundWorld at, int index) =>
        at.Surfaces?.GetSurfaceData(index) is { } surface
            ? new StepSurface(surface.GameMaterial, surface.Sounds.StepLeft, surface.Sounds.StepRight)
            : null;
}
