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
            SoundOrigins.For(() => open ? moments.Host : null, null, static _ => null);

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

    [Test]
    public void Of_NoBrushModelsRead_IsItsOrigin()
    {
        SoundOrigins.Of(At, "*1", null).ShouldBe((100f, 200f, 300f));
    }
}
