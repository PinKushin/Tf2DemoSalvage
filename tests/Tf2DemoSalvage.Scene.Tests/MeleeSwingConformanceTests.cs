using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `CTFWeaponBaseMelee::DoSwingTraceInternal` (`tf_weaponbase_melee.cpp:488-533`) and its `FindHullIntersection`
/// (`tf_weaponbase.cpp:113-153`) (B945).
/// </summary>
public sealed class MeleeSwingConformanceTests
{
    private static readonly Vector3 End = new(48f, 0f, 0f);

    private static MeleeHit World(Vector3 at) => new(at, End, null, null, default, default);

    private static MeleeHit Player(Vector3 at) => new(at, End, 2, null, default, default);

    /// <summary>The line's answer stands, and nothing else is asked.</summary>
    [Test]
    public void Strike_ALineThatMeets_IsTheAnswer()
    {
        MeleeHit wall = World(new Vector3(20f, 0f, 0f));

        MeleeSwing.Strike(default, End, 18f, (_, _, extents) => extents == default ? wall : throw new InvalidOperationException(), static (_, _, _) => throw new InvalidOperationException())
            .ShouldBeSameAs(wall);
    }

    /// <summary>A cube a player stopped is the answer; only the world's looks for its surface.</summary>
    [Test]
    public void Strike_ACubeAPlayerStopped_IsTheAnswer()
    {
        MeleeHit man = Player(new Vector3(20f, 0f, 0f));

        MeleeSwing.Strike(default, End, 18f, (_, _, extents) => extents == new Vector3(18f) ? man : null, static (_, _, _) => throw new InvalidOperationException())
            .ShouldBeSameAs(man);
    }

    /// <summary>Twice as far as the cube got, straight on: 20 becomes 40.</summary>
    [Test]
    public void Strike_ACubeTheWorldStopped_LooksTwiceAsFarStraightOn()
    {
        MeleeHit surface = World(new Vector3(31f, 0f, 0f));
        List<Vector3> asked = [];

        MeleeSwing.Strike(
            default, End, 18f,
            static (_, _, extents) => extents == default ? null : World(new Vector3(20f, 0f, 0f)),
            (_, to, _) =>
            {
                asked.Add(to);
                return surface;
            }).ShouldBeSameAs(surface);

        asked.ShouldBe([new Vector3(40f, 0f, 0f)]);
    }

    /// <summary>
    /// Else the nearest of the eight corners of a ducked player's box about that end, low first on every axis: the last two both
    /// meet something, and the nearer wins though it is asked first.
    /// </summary>
    [Test]
    public void Strike_ACubeWhoseCentreLineIsClear_TakesTheNearestCorner()
    {
        List<Vector3> asked = [];
        MeleeHit near = World(new Vector3(10f, 0f, 0f));
        MeleeHit far = World(new Vector3(30f, 0f, 0f));

        MeleeHit? hit = MeleeSwing.Strike(
            default, End, 18f,
            static (_, _, extents) => extents == default ? null : World(new Vector3(20f, 0f, 0f)),
            (_, to, _) =>
            {
                asked.Add(to);
                return asked.Count switch { 8 => near, 9 => far, _ => null };
            });

        hit.ShouldBeSameAs(near);
        asked.ShouldBe(
        [
            new Vector3(40f, 0f, 0f),
            new Vector3(16f, -24f, 0f), new Vector3(16f, -24f, 62f), new Vector3(16f, 24f, 0f), new Vector3(16f, 24f, 62f),
            new Vector3(64f, -24f, 0f), new Vector3(64f, -24f, 62f), new Vector3(64f, 24f, 0f), new Vector3(64f, 24f, 62f),
        ]);
    }

    /// <summary>And the cube's own where no line meets anything; nothing at all where the cube met nothing.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Strike_NoLineMeetsAnything_IsTheCubes(bool met)
    {
        MeleeHit box = World(new Vector3(20f, 0f, 0f));

        MeleeSwing.Strike(default, End, 18f, (_, _, extents) => met && extents != default ? box : null, static (_, _, _) => null)
            .ShouldBe(met ? box : null);
    }
}
