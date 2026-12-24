using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`C_LightGlow` and its overlay (`c_lightglow.cpp:18-255`, `glow_overlay.cpp:322-440`), from the packet to the quad (B988); the engine is quoted in <see cref="LightGlows"/>.</summary>
public sealed class LightGlowsConformanceTests
{
    private const int Lamp = 249;
    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    /// <summary>In from `MinDist` to `MaxDist`, out again to `OuterMaxDist`; with no outer distance it stays (Upward's lamps: 16, 256, 800).</summary>
    [TestCase(16f, 800, 0f)]
    [TestCase(136f, 800, 0.5f)]
    [TestCase(256f, 800, 1f)]
    [TestCase(528f, 800, 0.5f)]
    [TestCase(900f, 800, 0f)]
    [TestCase(900f, 0, 1f)]
    public void Fade_ADistance_RisesThenFalls(float distance, int outer, float fade) =>
        LightGlows.Fade(distance, (16, 256, outer)).ShouldBe(fade, 0.0001f);

    /// <summary>One bound for both: `RemapValClamped` answers its end value from it on.</summary>
    [TestCase(9f, 0f)]
    [TestCase(10f, 1f)]
    public void Fade_OneDistanceForBoth_IsAStep(float distance, float fade) => LightGlows.Fade(distance, (10, 10, 0)).ShouldBe(fade);

    /// <summary>
    /// A quad 100 units from the eye toward the lamp, its half sizes the entity's own at any distance, its color the sent one by the fade and what
    /// is seen of it, taken as a gamma color by UnlitGeneric (B995).
    /// </summary>
    [Test]
    public void Build_ALamp_IsItsOwnSizeAHundredUnitsOut()
    {
        GlowQuery asked = default;
        ParticleBatch drawn = Built(Entities(), new Vector3(-136f, 0f, 0f), query =>
        {
            asked = query;

            return 0.5f;
        }).ShouldHaveSingleItem();

        (asked.Entity, asked.Position, asked.ProxySize, asked.ProxyAspect, asked.SizeInScreenspace).ShouldBe((Lamp, Vector3.Zero, 8f, 2f, false));
        drawn.Corners.Max(static corner => corner.X).ShouldBe(-36f, 0.001f);
        drawn.Corners.Max(static corner => corner.Y).ShouldBe(30f, 0.001f);
        drawn.Corners.Max(static corner => corner.Z).ShouldBe(15f, 0.001f);
        drawn.Corners[0].Red.ShouldBe(0.047366f, 0.00001f, "0.25 to the power 2.2");
        drawn.Corners[0].Green.ShouldBe(0.0013731f, 0.00001f, "0.05 to the power 2.2");
    }

    /// <summary>`pow( gamma, 2.2f )` of the vertex shader (`common_fxc.h:189-202`), not the processor's table, which answers 1 from 0.95.</summary>
    [Test]
    public void Build_NearlyWhole_IsNotRoundedToWhole() =>
        Built(Entities(), new Vector3(-256f, 0f, 0f), static _ => 0.96f).Single().Corners[0].Red.ShouldBe(0.914106f, 0.0001f);

    /// <summary>
    /// After creation the color alone follows a packet (`c_lightglow.cpp:156-190`): the size, and the place its distances are measured from, stay.
    /// </summary>
    [Test]
    public void Build_AfterAnotherPacket_KeepsWhatCreationFixed()
    {
        ClientEntityList list = Entities(later:
        [
            Int(0, "m_clrRender", unchecked((int)0xFF0000FF)),
            Int(1, "m_nHorizontalSize", 90),
            Int(4, "m_nMaxDist", 2000),
            Of(9, "m_vecOrigin", PropertyValue.FromVector(0f, 0f, 50f), SendPropType.Vector),
        ]);
        ParticleBatch drawn = Built(list, new Vector3(-256f, 0f, 50f), static _ => 1f).Single();

        list.Get(Lamp)!.AbsOrigin.ShouldBe((0f, 0f, 50f), "the control: it moved");
        drawn.Corners[0].Green.ShouldBe(0f, "its new color");
        drawn.Corners.Max(static corner => corner.Y).ShouldBe(30f, 0.001f, "its first size");
        drawn.Corners[0].Red.ShouldBe(MathF.Pow(1f - ((MathF.Sqrt((256f * 256f) + (50f * 50f)) - 256f) / 544f), 2.2f), 0.0001f, "its first place and distances");
    }

    /// <summary>
    /// `$color` reaches UnlitGeneric's pixel shader linear, once (`BaseVSShader.cpp:652-661`), its alpha as it is; a shader that sends it raw keeps
    /// it (B995).
    /// </summary>
    [TestCase("UnlitGeneric", 0.133208f)]
    [TestCase("UnlitTwoTexture", 0.133208f)]
    [TestCase("SpriteCard", 0.4f)]
    public void ShaderInput_AMaterialsColor_IsLinearWhereItsShaderConverts(string shader, float red)
    {
        EngineSprite sprite = EngineSprite.Init(
            new MapTexture(4, 4, 4, 4, TextureImage.Rgba(new byte[64]), IsTransparent: false), [], SpriteBlend.Additive, SpriteOrientation.ParallelUpright, null,
            (1f, 1f, 1f, 1f), ignoresVertexColors: false, shader, modulation: (0.4f, 0f, 1f, 0.4f));

        (Vector3 color, float alpha) = EntitySprites.ShaderInput(sprite, 0, Vector3.One, 1f);

        color.X.ShouldBe(red, 0.00001f);
        (color.Y, color.Z, alpha).ShouldBe((0f, 1f, 0.4f));
    }

    /// <summary>`moveparent` is `DT_LightGlow`'s own (`c_lightglow.cpp:128`): its place is its parent's by it.</summary>
    [Test]
    public void AbsOrigin_OnAParent_IsWhereTheParentPutsIt() =>
        Entities(parent: true).Get(Lamp)!.AbsOrigin.ShouldBe((0f, 200f, 0f));

    /// <summary>`SF_LIGHTGLOW_DIRECTIONAL`: none from behind the way it faces.</summary>
    [TestCase(0, -136f, 1)]
    [TestCase(1, -136f, 0)]
    [TestCase(1, 136f, 1)]
    public void Build_OneSided_IsNotSeenFromBehind(int flags, float x, int quads) =>
        Built(Entities(flags), new Vector3(x, 0f, 0f), static _ => 1f).Count.ShouldBe(quads);

    /// <summary>`$hdrcolorscale` scales the linear color, in HDR alone (`vertexlitgeneric_dx9_helper.cpp:1450-1457`).</summary>
    [TestCase(false, 1f)]
    [TestCase(true, 0.5f)]
    public void Build_WithAnHdrColorScale_ScalesInHdrAlone(bool hdr, float scale) =>
        Built(Entities(), new Vector3(-256f, 0f, 0f), static _ => 1f, hdr: hdr).Single().Corners[0].Red.ShouldBe(scale, 0.0001f);

    /// <summary>`ClientThink`: out of the view's PVS it is off, and it learns of the view only when it thinks again, within 3 seconds and not before 1.</summary>
    [Test]
    public void Build_TheViewComesIntoItsPvs_LightsItAtItsNextThink()
    {
        LightGlows glows = new();
        ClientEntityList entities = Entities();
        bool inPvs = false;

        int At(double seconds) =>
            glows.Build(entities.All, seconds, new Vector3(-256f, 0f, 0f), Sprite(), _ => inPvs, static _ => 1f).Count;

        At(10d).ShouldBe(0);
        inPvs = true;
        At(10.9d).ShouldBe(0, "no think for a second");
        At(13d).ShouldBe(1, "and one within three");
        inPvs = false;
        At(13.9d).ShouldBe(1);
        At(5d).ShouldBe(0, "a jump back asks at once");
    }

    /// <summary>`SetNextClientThink( curtime + RandomFloat(0,3.0) )` on creation, the overlay not active before (`glow_overlay.cpp:90`); another glow in the slot starts over.</summary>
    [Test]
    public void Build_JustMade_IsDarkUntilItsFirstThink()
    {
        LightGlows glows = new();

        int At(ClientEntityList entities, double seconds) =>
            glows.Build(entities.All, seconds, new Vector3(-256f, 0f, 0f), Sprite(), static _ => true, static _ => 1f).Count;

        ClientEntityList first = Entities();

        At(first, 1d).ShouldBe(0);
        At(first, 4d).ShouldBe(1);
        At(Entities(made: 4.5f), 4.5d).ShouldBe(0, "another in its slot");
        At(Entities(made: 4.5f), 7.5d).ShouldBe(1);
    }

    private static IReadOnlyList<ParticleBatch> Built(ClientEntityList entities, Vector3 eye, Func<GlowQuery, float> visible, bool hdr = false) =>
        new LightGlows().Build(entities.All, 10d, eye, Sprite(), static _ => true, visible, hdr);

    private static EngineSprite Sprite() => EngineSprite.Init(
        new MapTexture(4, 4, 4, 4, TextureImage.Rgba(new byte[64]), IsTransparent: false), [], SpriteBlend.Additive, SpriteOrientation.ParallelUpright, null,
        (1f, 1f, 1f, 1f), ignoresVertexColors: false, shader: "UnlitGeneric", vertexColour: true);

    /// <summary>A lamp at the map's origin facing +X, 30 by 15, from 16 to 256 units and out by 800; on a parent 200 along Y where asked.</summary>
    private static ClientEntityList Entities(int flags = 0, DecodedProperty[]? later = null, bool parent = false, float made = 1f)
    {
        const int Holder = 40;
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, animating: _ => false, player: _ => false);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity lamp = new(Lamp, 79, 1, EntityUpdateType.Enter,
        [
            Int(0, "m_clrRender", unchecked((int)0xFF3300FF)),
            Int(1, "m_nHorizontalSize", 30),
            Int(2, "m_nVerticalSize", 15),
            Int(3, "m_nMinDist", 16),
            Int(4, "m_nMaxDist", 256),
            Int(5, "m_nOuterMaxDist", 800),
            Int(6, "m_spawnflags", flags),
            Of(7, "m_flGlowProxySize", PropertyValue.FromFloat(8f), SendPropType.Float),
            Of(8, "HDRColorScale", PropertyValue.FromFloat(0.5f), SendPropType.Float),
            .. parent ? new[] { Int(10, "moveparent", Holder | (1 << 11)) } : [],
        ]);
        DecodedEntity holder = new(Holder, 80, 1, EntityUpdateType.Enter,
        [
            new DecodedProperty(0, new FlatProperty(new SendProperty(SendPropType.Vector, "m_vecOrigin", 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseEntity", null),
                PropertyValue.FromVector(0f, 200f, 0f)),
        ]);

        table.SetClassName(79, ClientLightGlow.ClassName);
        table.SetClassName(80, "CFuncMoveLinear");
        Receive(holder, lamp);

        if (later is not null)
        {
            Receive(new DecodedEntity(Lamp, 79, 0, EntityUpdateType.Delta, later));
        }

        return list;

        void Receive(params DecodedEntity[] entities)
        {
            foreach (DecodedEntity entity in entities)
            {
                table.Apply(entity);
            }

            packets.Apply(entities, table, Clock);
            list.ProcessOnDataChangedEvents(made);
        }
    }

    private static DecodedProperty Int(int index, string name, int value) => Of(index, name, PropertyValue.FromInt(value), SendPropType.Int);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), ClientLightGlow.Table, null), value);
}
