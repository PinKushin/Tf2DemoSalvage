using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The client's physics and the set that draws its corpses, over corpses a test makes, without a demo: a frame a tick from the first death, as a host
/// runs them (<see cref="ClientPhysics.Frame"/>), then the draw.
/// </summary>
internal sealed class CorpseStage
{
    private readonly Func<float, IvpRagdollWorld> _environment;
    private readonly CorpseBodies _bodies;
    private IvpRagdollWorld? _world;
    private int _at;

    /// <summary>One over these corpses.</summary>
    /// <param name="frames">Every model's frames.</param>
    /// <param name="corpses">The corpses and gibs, each there from its first tick.</param>
    public CorpseStage(Func<string, PropModels.ModelFrames?> frames, params SceneProp[] corpses)
    {
        _environment = ClientPhysicsLevel.Bare(new VphysicsSurfaceProps([])).Environment;
        _bodies = new CorpseBodies { Geometry = frames, ClassModels = static () => null };
        Drawn = [.. corpses];
        Models = new EntityModelSet { Geometry = frames };
        Models.Add(Drawn, frames);
        Models.Corpses.Source = () => Physics;
    }

    /// <summary>What the moment carries.</summary>
    public List<SceneProp> Drawn { get; set; }

    /// <summary>What draws it.</summary>
    public EntityModelSet Models { get; }

    /// <summary>The physics.</summary>
    public ClientPhysics Physics { get; private set; } = new(static () => null);

    /// <summary>The client's clock.</summary>
    public ClientClock Clock { get; init; } = ClientClock.None;

    /// <summary>`sv_gravity`; 0 to float.</summary>
    public bool Weightless { get; init; }

    /// <summary>Every body's `fadetime`; 0 for ones that stay.</summary>
    public float FadeTime { get; init; }

    /// <summary>The environment's own units, which hold every body in it.</summary>
    public int HeldUnits => _world?.Simulation.HeldUnits ?? 0;

    /// <summary>The first corpse's body.</summary>
    public CorpseBody Body => Physics.Corpses.Bodies[Drawn[0].EntityIndex];

    /// <summary>Runs to a tick, from the first death again for one behind, and draws it.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="frustum">The view; the default sees all.</param>
    /// <returns>What was drawn.</returns>
    public List<ModelInstance> Show(int tick, ViewFrustum frustum = default)
    {
        float interval = Models.IntervalPerTick;
        int first = Drawn.Select(corpse => corpse.FirstTick ?? tick).DefaultIfEmpty(tick).Min();

        if (_world is null || tick < _at)
        {
            Physics = new ClientPhysics(static () => null);
            _world = Weightless ? new IvpRagdollWorld(interval, default, new VphysicsSurfaceProps([])) : _environment(interval);
            _at = first - 1;
        }

        while (_at < tick)
        {
            _at++;
            PhysicsFrame frame = new(_at, (float)Clock.CurTickAt(_at) * interval, Clock.ServerPausedAt(_at - 1) ? 0f : interval, interval, Clock);

            foreach (int gone in Physics.Corpses.Bodies.Keys.Where(entity => Drawn.TrueForAll(corpse => corpse.EntityIndex != entity)).ToList())
            {
                Physics.Corpses.Remove(gone);
            }

            foreach (SceneProp corpse in Drawn.Where(corpse => (corpse.FirstTick ?? first) == _at))
            {
                Physics.Corpses.Join(frame, _bodies, corpse, corpse: -1, FadeTime);
            }

            Physics.Corpses.Begin(frame, _bodies, _world);
            Physics.Corpses.Leave(frame, []);
            Physics.Simulate(frame, _world);
        }

        List<ModelInstance> instances = [];
        Models.Corpses.Clock = Clock;
        Models.CurrentTick = tick;
        Models.Occupy(Drawn);
        Models.Instances(Drawn, instances, seconds: Clock.CurTickAt(tick) * (double)interval, frustum: frustum);
        return instances;
    }
}
