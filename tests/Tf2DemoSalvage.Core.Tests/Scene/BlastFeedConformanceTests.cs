using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CTEExplosion` as its client reads it (`c_te_explosion.cpp:125-155`, `:249-281`) and the water over it (`fx_explosion.cpp:922-963`; B1074).</summary>
public sealed class BlastFeedConformanceTests
{
    [Test]
    public void Record_ABlast_CarriesWhatItsEffectAsks()
    {
        BlastFeed feed = new();

        feed.Record(
            "CTEExplosion",
            Effect(
                Float("m_vecOrigin[0]", 1f), Float("m_vecOrigin[1]", 2f), Float("m_vecOrigin[2]", 3f), Int("m_nRadius", 128), Int("m_nMagnitude", 50),
                Float("m_fScale", 1.6f), Int("m_nFlags", 0x2 | 0x4 | 0x40)),
            5,
            tempEntity: 9).ShouldBeTrue();

        SceneBlast blast = feed.All.ShouldHaveSingleItem();
        (blast.Tick, blast.Position, blast.Radius, blast.Magnitude, blast.Scale, blast.TempEntity, blast.Water)
            .ShouldBe((5, (1f, 2f, 3f), 128, 50, 1.6f, 9, null));
        (blast.Flags & BlastLimits.NoSound, blast.Flags & BlastLimits.NoFireball, blast.Flags & BlastLimits.NoParticles)
            .ShouldBe((BlastLimits.NoSound, BlastLimits.NoFireball, BlastLimits.None));
    }

    /// <summary>Fired on a host, it knows when its own frame began and is drawn, and is told which way it goes; one read off the host has its tick.</summary>
    /// <remarks>Frames of two and a half ticks, so that frame begins before the tick it fired on or in the middle of one.</remarks>
    [Test]
    public void Record_InAFrame_KeepsWhenThatFrameBegan()
    {
        byte[] demo = SyntheticEffects.Demo(
            [], [], [], [],
            new SyntheticEffects.Effect(100, SceneBlast.EventClassName, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)),

            // Only so the demo goes on.
            new SyntheticEffects.Effect(200, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)));
        List<double> drawn = [0d];
        using DemoHost host = SyntheticEffects.Played(demo);
        SceneBlast whole = host.Effects.Blasts.All.ShouldHaveSingleItem();
        (whole.Frame.Drawn - whole.Frame.From).ShouldBe(1d, 1e-3);
        whole.Tick.ShouldBeInRange((int)Math.Floor(whole.Frame.From + 1e-3), (int)Math.Floor(whole.Frame.Drawn + 1e-3));

        using DemoHost slow = new(
            [.. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes))], SyntheticDemo.DefaultProtocol, new ClientInterp(), static _ => new ClientEntityList(static _ => false));

        while (!slow.Stopped)
        {
            slow.RunFrame(slow.IntervalPerTick * 2.5);
            drawn.Add(slow.DrawnTick);

            if (slow.Effects.Blasts.All.Count > 0)
            {
                break;
            }
        }

        slow.Effects.Blasts.All.ShouldHaveSingleItem().Frame.ShouldBe((drawn[^2], drawn[^1]));

        BlastFeed feed = new();
        feed.Record(SceneBlast.EventClassName, Effect(), 5);
        feed.Turn((0f, 1f, 0f));
        (feed.All[0].Frame, feed.All[0].Away).ShouldBe(((5d, 6d), (0f, 1f, 0f)));
    }

    [Test]
    public void Record_AnotherClass_IsNotOne() => new BlastFeed().Record("CTETFExplosion", Effect(), 1).ShouldBeFalse();

    /// <summary>
    /// The surface straight over it, up to 512 units; water with none that near is taken for 512 deep, at the blast itself. Water that
    /// begins above it is not asked: the blast is dry.
    /// </summary>
    [TestCase(-1000f, 140f, 140f, 140f)]
    [TestCase(-1000f, 0.25f, 0.25f, 0.25f)]
    [TestCase(-1000f, 600f, 0f, 512f)]
    [TestCase(10f, 140f, null, null)]
    public void Record_InWater_IsUnderItsSurface(float from, float to, float? surface, float? depth)
    {
        BlastFeed feed = new();

        feed.Record("CTEExplosion", Effect(Float("m_vecOrigin[0]", 7f)), 5, inWater: (x, y, z) => (x, y) == (7f, 0f) && z >= from && z < to);

        ((float X, float Y, float Z) Surface, float Depth)? water = feed.All.ShouldHaveSingleItem().Water;

        if (surface is not { } z || depth is not { } deep)
        {
            water.ShouldBeNull();
            return;
        }

        water.ShouldNotBeNull();
        (water.Value.Surface.X, water.Value.Surface.Y).ShouldBe((7f, 0f));
        water.Value.Surface.Z.ShouldBe(z, 0.02f);
        water.Value.Depth.ShouldBe(deep, 0.02f);
    }

    private static DecodedTempEntity Effect(params DecodedProperty[] properties) => new(ClassId: 150, DelaySeconds: 0f, Properties: properties);

    private static DecodedProperty Int(string name, int value) => Declared(name, SendPropType.Int, PropertyValue.FromInt(value));

    private static DecodedProperty Float(string name, float value) => Declared(name, SendPropType.Float, PropertyValue.FromFloat(value));

    private static DecodedProperty Declared(string name, SendPropType type, PropertyValue value) =>
        new(
            Index: 0,
            Definition: new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_TE", null),
            Value: value);
}
