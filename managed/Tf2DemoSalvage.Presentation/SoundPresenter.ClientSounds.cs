using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the corpse pass holds that its sounds read, as data (D214).</summary>
/// <param name="Surfaces">The surface properties it simulates with.</param>
/// <param name="Roots">Where each simulated corpse's root body is.</param>
internal sealed record CorpseSoundWorld(VphysicsSurfaceProps Surfaces, IReadOnlyDictionary<int, Vector3> Roots);

/// <summary>
/// The sounds a corpse makes as it is simulated, which no demo carries (B172): its impacts and scrapes. An entity's own,
/// an animation event's or a footstep, are the host's (<see cref="EntityFrameSounds"/>).
/// </summary>
/// <remarks>
/// **In the sound presenter rather than beside it**: each of these ends in <see cref="Emit"/>, and a second presenter
/// calling this one would be the sideways reach D92 forbids.
/// </remarks>
public sealed partial class SoundPresenter
{
    /// <summary>Where the corpse lines are logged: the render log.</summary>
    public ILogger ClientSoundLog { get; set; } = NullLogger.Instance;

    /// <summary>The sounds emitted and not yet started, for a test of what a frame emitted.</summary>
    internal IReadOnlyList<SceneSound> Emitted => [.. _emitted.Select(static emitted => emitted.Sound)];

    /// <summary>What the stepped frame's corpses hold.</summary>
    private CorpseSoundWorld _corpses = new(new VphysicsSurfaceProps([]), new Dictionary<int, Vector3>());

    /// <summary>The posed entities, for a sound that plays from one's attachment (<see cref="SceneSound.FromAttachment"/>).</summary>
    private IPosedEntities? _models;

    /// <summary>This frame's corpse sounds.</summary>
    /// <param name="tick">The whole tick being shown.</param>
    /// <param name="demoFrameSeconds">The demo time this frame covered: zero while paused.</param>
    /// <param name="models">The view's model set, whose corpses these are.</param>
    /// <exception cref="ArgumentNullException"><paramref name="models"/> is null.</exception>
    public void StepClientSounds(int tick, double demoFrameSeconds, EntityModelSet models)
    {
        ArgumentNullException.ThrowIfNull(models);

        if (!ReferenceEquals(models.Corpses.Surfaces, _corpses.Surfaces) || !ReferenceEquals(models.Corpses.Roots, _corpses.Roots))
        {
            _corpses = new CorpseSoundWorld(models.Corpses.Surfaces, models.Corpses.Roots);
        }

        StepClientSoundsOver(tick, demoFrameSeconds, _corpses, models);
    }

    /// <summary>The same, over what the corpses hold as data and any posed entities (D214).</summary>
    /// <param name="tick">The whole tick being shown.</param>
    /// <param name="demoFrameSeconds">The demo time this frame covered.</param>
    /// <param name="corpses">What the corpses hold.</param>
    /// <param name="models">The posed entities.</param>
    internal void StepClientSoundsOver(int tick, double demoFrameSeconds, CorpseSoundWorld corpses, IPosedEntities models)
    {
        _corpses = corpses;
        _models = models;

        StepCorpseSounds(tick, demoFrameSeconds);
    }

    /// <summary>What the corpse pass heard collide, for the frame that reaches its tick.</summary>
    /// <param name="tick">When.</param>
    /// <param name="sound">The impact.</param>
    public void CorpseImpactHeard(int tick, PhysicsImpactSound sound)
    {
        if (!_heardCorpseSounds.TryGetValue(tick, out List<PhysicsImpactSound>? heard))
        {
            _heardCorpseSounds[tick] = heard = [];
        }

        heard.Add(sound);
    }

    /// <summary>What the corpse pass reported scraping, for the frame that reaches its tick.</summary>
    /// <param name="tick">When.</param>
    /// <param name="friction">The report.</param>
    public void CorpseFrictionHeard(int tick, CorpseFriction friction) => _heardCorpseFrictions.Add((tick, friction));

    /// <summary>Forgets what the corpse pass has said and nobody has played: a new record is a new death list.</summary>
    public void ForgetCorpseSounds()
    {
        _heardCorpseSounds.Clear();
        _heardCorpseFrictions.Clear();
    }

    /// <summary>Impacts the corpse pass raised this frame, by tick — from the record or the live replay, whichever posed them.</summary>
    private readonly Dictionary<int, List<PhysicsImpactSound>> _heardCorpseSounds = [];

    /// <summary>`CPhysicsSystem::m_impactSounds`: this frame's merged list; reused.</summary>
    private readonly List<PhysicsImpactSound> _corpseFrameSounds = [];

    /// <summary>`Friction` reports the corpse pass raised this frame, in order.</summary>
    private readonly List<(int Tick, CorpseFriction Friction)> _heardCorpseFrictions = [];

    /// <summary>The corpses' scrape loops (`friction_t`).</summary>
    private readonly PhysicsFrictionSounds _frictionSounds = new();

    /// <summary>The corpses' scrape loops, for a test to drive without a corpse pass.</summary>
    internal PhysicsFrictionSounds FrictionSounds => _frictionSounds;

    /// <summary>`gpGlobals->curtime` for the scrape loops: the demo time the frames have covered.</summary>
    private double _frictionClock;

    /// <summary>The tick the scrape loops last stepped at; a step back is a seek, which forgets them.</summary>
    private int _frictionTick = int.MinValue;

    /// <summary>A corpse's physics impacts — `CCollisionEvent::PostCollision` and `PlayImpactSounds`, per tick (B172).</summary>
    /// <remarks>
    /// **One source: what <see cref="CorpsePhysics.ImpactHeard"/> raised**, from whichever path posed the corpse. Reading the
    /// record here as well lost every impact of f12's 26990 death after a seek, where playback crosses from the live replay to the
    /// record mid-death (2026-09-23). Only the last <see cref="CorpsePhysics.HearingCatchUp"/> ticks play — a rebuild replays
    /// from the death, and those are older than any frame.
    /// </remarks>
    private void StepCorpseSounds(int tick, double demoFrameSeconds)
    {
        if (Scripts is { } scripts)
        {
            // **One list for the frame**, as `CPhysicsSystem::PhysicsSimulate` keeps `m_impactSounds` across every tick its
            // `Simulate( frametime )` crosses and plays it once — merged per tick instead, f12 played 29 impacts to TF2's 12.
            _corpseFrameSounds.Clear();

            foreach (int at in _heardCorpseSounds.Keys.Order())
            {
                if (at <= tick && at > tick - CorpsePhysics.HearingCatchUp)
                {
                    foreach (PhysicsImpactSound impact in _heardCorpseSounds[at])
                    {
                        PhysicsImpactSoundList.Add(_corpseFrameSounds, impact);
                    }
                }
            }

            // `PlayImpactSounds` walks the list from the back.
            for (int index = _corpseFrameSounds.Count - 1; index >= 0; index--)
            {
                if (PhysicsImpactSounds.For(tick, _corpseFrameSounds[index], _corpses.Surfaces, scripts.Entries) is { } sound)
                {
                    Emit(sound);
                }
            }
        }

        // Consumed; a seek backwards leaves nothing ahead of it to play.
        _heardCorpseSounds.Clear();
        StepCorpseScrapes(tick, demoFrameSeconds);
    }

    /// <summary>The corpses' scrape loops for this frame — `Friction` reports in, stale loops out (<see cref="PhysicsFrictionSounds"/>).</summary>
    private void StepCorpseScrapes(int tick, double demoFrameSeconds)
    {
        if (tick < _frictionTick)
        {
            _frictionSounds.Clear();
        }

        _frictionTick = tick;
        _frictionClock += demoFrameSeconds;

        List<CorpseFriction> frictions = [];

        foreach ((int at, CorpseFriction friction) in _heardCorpseFrictions)
        {
            if (at <= tick && at > tick - CorpsePhysics.HearingCatchUp)
            {
                frictions.Add(friction);
            }
        }

        _heardCorpseFrictions.Clear();

        if (frictions.Count > 0 && ClientSoundLog.IsEnabled(LogLevel.Debug))
        {
            // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
            ClientSoundLog.LogDebug(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"corpse friction at {tick} (clock {_frictionClock:0.###}): {string.Join(", ", frictions.Select(static friction => $"{friction.Entity} {friction.Energy:0.#} {friction.SurfaceProps}/{friction.SurfacePropsHit}"))}"));
        }

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (Scripts is not { } scripts)
        {
            return;
        }

        foreach (SceneSound sound in _frictionSounds.Step(tick, _frictionClock, frictions, CorpseAt, _corpses.Surfaces, scripts.Entries))
        {
            if (ClientSoundLog.IsEnabled(LogLevel.Debug))
            {
                // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                ClientSoundLog.LogDebug(
                    "{Message}",
                    string.Create(CultureInfo.InvariantCulture, $"corpse scrape {(sound.IsStop ? "stop" : "start")} at {tick}: {sound.EntityIndex} {sound.Name} volume {sound.Volume:0.###}"));
            }

            Emit(sound);
        }
    }

    /// <summary>Where a corpse's root body is, for a sound it starts; the origin when it is not simulated.</summary>
    private (float X, float Y, float Z) CorpseAt(int entity, int tick) =>
        _corpses.Roots.TryGetValue(entity, out Vector3 root) ? (root.X, root.Y, root.Z) : default;
}
