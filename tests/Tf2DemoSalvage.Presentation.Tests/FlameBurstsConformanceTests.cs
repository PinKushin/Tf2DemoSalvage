using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// What a flame manager sets on its effect each frame (`UpdateWeaponParticleControlPoint` and `UpdateFlameParticleControlPoint`,
/// `tf_flame.cpp:893-953`), as the burst offered for it carries it (B1023).
/// </summary>
public sealed class FlameBurstsConformanceTests
{
    private const int Holder = 2, Gun = 60, Manager = 61;
    private const float Interval = 0.015f;

    private static readonly FlameSent Firing = new(
        Gun, Holder, Firing: true, Seed: 7, Next: 1, Spread: 0f, RedirectedSize: 1f, StartSize: 1f, EndSize: 1f, IgnorePlayerVelocity: 0f,
        ReflectionLife: 0f, MaxReflections: 0, Reflects: 0, Speed: 1000f, Life: 0.6f, LifeOffset: 0f, Gravity: 0f, Drag: 0f, Up: 0f);

    [Test]
    public void StepOver_AFlame_IsAtItsGunsMuzzleWithItsPointsOfEachTick()
    {
        Fire fire = new();
        fire.Models.Named[(Gun, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));

        fire.Packet(100, Firing, 100);
        fire.Shown(100).ShouldHaveSingleItem();
        fire.Models.Named[(Gun, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(80f, 0f, 0f));
        ParticleBurst burst = fire.Shown(110).ShouldHaveSingleItem();

        burst.At.At.X.ShouldBe(80f);
        burst.Undrawn.ShouldBeFalse();
        burst.History.ShouldNotBeNull()(100).At.At.X.ShouldBe(70f, "a landing's replay has it where that tick did");
        Func<int?, ParticlePoints?> points = burst.PointsAt.ShouldNotBeNull();

        ParticlePoints now = points(null).ShouldNotBeNull(), then = points(100).ShouldNotBeNull();
        now.Points.Select(static point => point.Point).ShouldBe([0, 1], "the muzzle, and the flame's point 0 one on");
        (now.Points[1].At.X - then.Points[1].At.X).ShouldBe(150f, 0.01f, "ten ticks at 1000");
        now.Points[1].Carried.ShouldBe(new CarriedPoint(new Vector3(1000f, 0f, 0f), 12f, now.Points[1].Carried.Density, 0.6f));
        now.Points[0].Carried.ShouldBe(new CarriedPoint(new Vector3(1000f, 0f, 0f), 3f, 1f), "flStartRadius, and the newest point's velocity");
        points(105).ShouldBeNull("a tick no frame drew leaves them as they are");
    }

    /// <remarks>`RemoveAllParticles` (`:1000-1010`): the last point gone and the gun let go, the effect goes at once. Let go of and fired again
    /// before that, the first effect lives on with its points where they last were.</remarks>
    [Test]
    public void StepOver_AFlameFiredAgain_LeavesTheFirstsPointsAndEndsTheSecondAtOnce()
    {
        Fire fire = new();
        fire.Models.Named[(Gun, "muzzle")] = ParticleControlPoint.Unoriented(Vector3.Zero);
        fire.Packet(100, Firing, 100);
        fire.Shown(100);
        fire.Packet(101, Firing with { Firing = false }, 100);
        fire.Shown(101).ShouldHaveSingleItem().PointsAt.ShouldNotBeNull()(null).ShouldNotBeNull("stopped, it is still the manager's");

        fire.Packet(102, Firing, 100);
        IReadOnlyList<ParticleBurst> both = [.. fire.Shown(102)];

        both.Count.ShouldBe(2);
        both[0].PointsAt.ShouldNotBeNull()(null).ShouldBeNull();
        both[0].PointsAt.ShouldNotBeNull()(100).ShouldNotBeNull("while it was the manager's, they moved");
        both[1].PointsAt.ShouldNotBeNull()(null).ShouldNotBeNull();

        fire.Packet(103, Firing with { Firing = false }, 100);
        fire.Shown(145).ShouldHaveSingleItem().Key.ShouldBe(both[0].Key, "the first is not the manager's to destroy");
    }

    /// <remarks>An index used again is another manager, whose points are not this flame's.</remarks>
    [Test]
    public void StepOver_AFlameOfAManagerGone_IsNotDrawnFromTheNextAtItsIndex()
    {
        Fire fire = new();
        fire.Models.Named[(Gun, "muzzle")] = ParticleControlPoint.Unoriented(Vector3.Zero);
        fire.Packet(100, Firing, 100);
        fire.Shown(100).ShouldHaveSingleItem("the control");

        fire.Entity.FlameManager = new ClientFlameManager(101 * Interval);

        fire.Shown(101).ShouldBeEmpty();
    }

    /// <summary>A flamethrower fired in a host's entities, with the bursts offered for it.</summary>
    private sealed class Fire
    {
        private readonly DemoMoments _demo = Hosted.OnePlayer();
        private readonly DemoHost _host;
        private readonly ClientEntityList _entities;
        private readonly BurstEffects _bursts;

        private static readonly Dictionary<string, ParticleSystem> Systems = new(StringComparer.Ordinal)
        {
            ["new_flame"] = new ParticleSystem(
                "new_flame",
                [new ParticleFunction("emit_continuously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new DmxValue(DmxAttributeType.Real, 10f),
                })],
                [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
        };

        public Fire()
        {
            _demo.Run(_demo.StopTick, playing: true);
            _host = _demo.Host.ShouldNotBeNull();
            _entities = _host.Entities.ShouldNotBeNull();
            _bursts = new BurstEffects(new ParticleEffects(), Models, new RecordingLogger());
            ClientEntity holder = _entities.Create(Holder);
            holder.IsPlayer = true;
            holder.IsDormant = false;
            holder.PlayerClass = 7;
            holder.ModelScale = 1f;
            ClientEntity gun = _entities.Create(Gun);
            gun.WeaponOwner = Holder;
            Entity = _entities.Create(Manager);
            Entity.FlameManager = new ClientFlameManager(100 * Interval);
        }

        public FakePosedEntities Models { get; } = new();

        public ClientEntity Entity { get; }

        public void Packet(int tick, FlameSent sent, int spawned)
        {
            int[] ticks = new int[30];
            ticks[0] = spawned;
            _entities.IntervalPerTick = Interval;
            _entities.FrameTick = tick;
            Entity.FlameManager!.PostDataUpdate(_entities, sent, ticks, tick * Interval);
            Entity.FlameManager.DataChanged(_entities, Entity);
        }

        public IReadOnlyList<ParticleBurst> Shown(int tick)
        {
            _entities.FrameTick = tick;
            Entity.FlameManager!.Think(_entities, Entity, tick * Interval);
            _bursts.StepOver(
                new BurstFrame(null, null, tick, new FreeCamera(), [], _demo, tick, Playing: true, false, null, true, false, null, Effects: _host.Effects, Entities: _entities),
                new BurstWorld(Systems, null, null, null, static _ => null, null, null));

            return _bursts.Bursts;
        }
    }
}
