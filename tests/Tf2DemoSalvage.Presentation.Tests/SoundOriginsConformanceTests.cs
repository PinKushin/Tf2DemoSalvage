using System;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// Where an entity's sounds are: `C_BaseEntity::GetSoundSpatialization` (`c_baseentity.cpp:1864`), the abs origin, and
/// for a brush model the middle of its bounds added (`:1891-1899`), B724.
/// </summary>
public sealed class SoundOriginsConformanceTests
{
    private static readonly BspModel[] Brushes =
    [
        new((-8f, -8f, -8f), (8f, 8f, 8f), default, 0, 0, 0),
        new((0f, -20f, 10f), (40f, 20f, 50f), default, 0, 0, 0),
    ];

    private static readonly ScenePose At = new() { X = 100f, Y = 200f, Z = 300f };

    [Test]
    public void Of_ABrushModel_IsItsOriginPlusTheMiddleOfItsBounds()
    {
        SoundOrigins.Of(At, "*1", Brushes).ShouldBe((120f, 200f, 330f));
    }

    [TestCase("models/props/door.mdl")]
    [TestCase(null)]
    [TestCase("*9")]
    public void Of_AStudioModelNoModelOrABrushTheMapDoesNotHave_IsItsOrigin(string? model)
    {
        SoundOrigins.Of(At, model, Brushes).ShouldBe((100f, 200f, 300f));
    }

    /// <summary>
    /// The host's entity as it stands now (B945): a rocket's sound goes with the rocket, 15 units a tick here, and an entity the
    /// client does not hold, or no client at all, answers nothing, so its channel keeps the origin its message carried.
    /// </summary>
    [Test]
    public void For_AnEntityOfTheHost_IsWhereItStandsNow()
    {
        DemoMoments moments = Hosted.Build(SyntheticRocket.DemoOverTicks(
            0.015f, (100, 0f, 0f, 64f), (110, 150f, 0f, 64f), (120, 300f, 0f, 64f), (130, 450f, 0f, 64f), (140, 600f, 0f, 64f)));
        bool open = true;
        Func<int, double, (float X, float Y, float Z, float Radius)?> lookup =
            SoundOrigins.For(() => open ? moments.Host : null, static () => default, null, static _ => null);

        // Past the spline's first span, which eases in from the spawn.
        Play(100, 131);
        (float X, float Y, float Z, float Radius) early = lookup(SyntheticRocket.RocketEntityIndex, 0d).ShouldNotBeNull();
        Play(132, 137);
        (float X, float Y, float Z, float Radius) late = lookup(SyntheticRocket.RocketEntityIndex, 0d).ShouldNotBeNull();

        (late.X - early.X).ShouldBe(90f, 0.5f);
        (late.Y, late.Z).ShouldBe((0f, 64f));
        lookup(2000, 0d).ShouldBeNull("an entity the client does not hold");
        open = false;
        lookup(SyntheticRocket.RocketEntityIndex, 0d).ShouldBeNull("no demo open");

        void Play(int from, int to)
        {
            for (int tick = from; tick <= to; tick++)
            {
                moments.Run(tick, playing: true);
                moments.Playback.Render(ViewGates.Drawn);
            }
        }
    }

    /// <summary>
    /// A train is heard from the point of its long axis nearest the listener, with half its cross-section's diagonal as the radius
    /// (`c_func_tracktrain.cpp:48-119`, B1028): a cart 100 by 30 by 40 with its middle at (1000, 0, 20), turned a quarter left so
    /// its length runs along Y.
    /// </summary>
    /// <param name="listenerY">How far along the cart the listener is, 500 units to its side.</param>
    /// <param name="y">Where along it the sound is.</param>
    [TestCase(0f, 0f)]
    [TestCase(30f, 30f)]
    [TestCase(400f, 50f)]
    [TestCase(-400f, -50f)]
    public void OfTrain_AListenerBesideATurnedCart_IsTheNearestPointOfItsLongAxis(float listenerY, float y)
    {
        ClientEntity cart = Train(yaw: 90f, (-50f, -15f, 0f), (50f, 15f, 40f));

        (float atX, float atY, float atZ, float radius) = SoundOrigins.OfTrain(cart, (1500f, listenerY, 90f));

        atX.ShouldBe(1000f, 1e-3f);
        atY.ShouldBe(y, 1e-3f);
        atZ.ShouldBe(20f, 1e-3f);
        radius.ShouldBe(25f, 1e-4f, "half of the 30 by 40 cross-section's diagonal of 50");
    }

    /// <summary>The axis is the longest side's, a tie going to the later one (`c_func_tracktrain.cpp:57-73`).</summary>
    /// <param name="x">The box's size along X.</param>
    /// <param name="y">The box's size along Y.</param>
    /// <param name="z">The box's size along Z.</param>
    /// <param name="atX">Where the sound is for a listener far out along all three axes.</param>
    /// <param name="atY">The same.</param>
    /// <param name="atZ">The same.</param>
    /// <param name="radius">Half the diagonal of the other two sides.</param>
    [TestCase(80f, 6f, 8f, 1040f, 0f, 0f, 5f)]
    [TestCase(6f, 80f, 8f, 1000f, 40f, 0f, 5f)]
    [TestCase(6f, 8f, 80f, 1000f, 0f, 40f, 5f)]
    [TestCase(80f, 80f, 60f, 1000f, 40f, 0f, 50f)]
    [TestCase(80f, 60f, 80f, 1000f, 0f, 40f, 50f)]
    public void OfTrain_EachLongestSide_IsTheAxisTheSoundRunsAlong(float x, float y, float z, float atX, float atY, float atZ, float radius)
    {
        ClientEntity cart = Train(yaw: 0f, (x * -0.5f, y * -0.5f, z * -0.5f), (x * 0.5f, y * 0.5f, z * 0.5f));

        (float foundX, float foundY, float foundZ, float found) = SoundOrigins.OfTrain(cart, (9000f, 9000f, 9000f));

        foundX.ShouldBe(atX, 1e-3f);
        foundY.ShouldBe(atY, 1e-3f);
        foundZ.ShouldBe(atZ, 1e-3f);
        found.ShouldBe(radius, 1e-4f);
    }

    /// <summary>A `CFuncTrackTrain` at (1000, 0, 0), its box in its own space (`SOLID_BSP`).</summary>
    private static ClientEntity Train(float yaw, (float X, float Y, float Z) mins, (float X, float Y, float Z) maxs)
    {
        ClientEntity cart = new(7)
        {
            ClassName = "CFuncTrackTrain",
            Collision = new SceneCollision(1, 0, 0) { Mins = mins, Maxs = maxs },
        };

        cart.Origin[0] = 1000f;
        cart.Angles[1] = yaw;

        return cart;
    }

    [Test]
    public void Of_NoBrushModelsRead_IsItsOrigin()
    {
        SoundOrigins.Of(At, "*1", null).ShouldBe((100f, 200f, 300f));
    }
}
