using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The light styles a frame sets and the lightmaps it rebuilds for them — `R_AnimateLight` (`engine.dll`
/// `0x1800d3ec0`) from the `lightstyles` table, then `R_BuildLightMap` for a face whose style changed — as they left the
/// view (D214).
/// </summary>
/// <remarks>
/// The demo is one this file wrote (D38, D213): style 0 is `m`, 1 is `a`, 2 is `z` and 3 alternates `az` every tenth of
/// a second. A style's value is its letter's distance from `a` times 22, and its scale that over 264: `m` is 1. The
/// atlas holds two one-luxel faces, one lit by style 0 alone and one by styles 0 and 3.
///
/// `LevelLighting.StylesChanged` is read through a static prop's handle (`StyledRankings`, B607). **Not here:** the faces
/// a dynamic light reaches, which need a map's nodes; `WorldDynamicLights` and `LightmapAtlas` have their own suites.
/// </remarks>
public sealed class LightStyleEffectsTests
{
    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly (LightStyleFeed Styles, float Interval) Played = StylesOf(SyntheticEffects.DemoWithLightStyles(
        [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
        [],
        [],
        ["m", "a", "z", "az"],
        []));

    /// <summary>What a map holds: two faces, a level with no lights, and a walk that counts how often it is asked for.</summary>
    private sealed class Map
    {
        public LightmapAtlas Atlas { get; } = LightmapAtlas.PackAll([Face(0), Face(0, 3)]);

        public LevelLighting Lighting { get; init; } = LevelLighting.Unlit(new RecordingLogger());

        public int Walked { get; private set; }

        private static BspFaceLighting Face(params byte[] styles) =>
            new(new BspLightmap(1, 1, new byte[] { 1, 2, 3, 255 }), [])
            {
                Styles = [.. Array.ConvertAll(styles, static style => new BspStyleLayer(style, 1, new byte[] { 40, 0, 0, 0 }))],
            };

        public LightStyleMap Data(bool lightmaps = true) => new(
            lightmaps ? Atlas : null,
            Lighting,
            Empty,
            () =>
            {
                Walked++;

                return DecalWorld.Empty;
            });
    }

    /// <summary>The `lightstyles` table a host received playing <paramref name="demo"/>, and its tick interval (D283 group G).</summary>
    private static (LightStyleFeed Styles, float Interval) StylesOf(byte[] demo)
    {
        using DemoHost host = SyntheticEffects.Played(demo);
        return (host.LightStyles, host.IntervalPerTick);
    }

    private static void Step(LightStyleEffects lights, Map map, FakeFrameDevice device, int tick) =>
        lights.StepOver(Played.Styles, Played.Interval, map.Data(), tick, new DynamicLights(), [], device);

    [Test]
    public void StepOver_TheFirstFrame_SetsEveryStyleFromTheDemosTableAndRebuildsNoFaceHeldAtThem()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new();
        FakeFrameDevice device = new();

        Step(lights, map, device, 0);

        lights.Scale(0).ShouldBe(1f, "m: twelve letters past a, times 22, over 264");
        lights.Scale(1).ShouldBe(0f, "a is off");
        lights.Scale(2).ShouldBe(550f / 264f, "z: twenty-five letters past a");
        lights.Scale(3).ShouldBe(0f, "az at time zero is its first letter");
        lights.Scale(10).ShouldBe(256f / 264f, "a style the table gives no pattern is 256");

        (byte[] pixels, int width, AtlasRegion[] regions) = device.Lightmaps.ShouldHaveSingleItem();

        pixels.ShouldBeSameAs(map.Atlas.Pixels);
        width.ShouldBe(map.Atlas.Width);
        regions.ShouldBeEmpty("every style is new, but both faces are packed as they are now: style 0 at full and style 3 off (B514)");
    }

    /// <summary>`R_AnimateLight` counts by `GetTime`, the server's clock, whatever tick of the demo it is (B1267): 1,007 is 15.1 s, step 151 of `az`.</summary>
    [Test]
    public void StepOver_ADemoBegunLateOnTheServer_CountsByTheServersClock()
    {
        LightStyleEffects lights = new(new RecordingLogger());

        lights.StepOver(Played.Styles, Played.Interval, new Map().Data(), 0, new DynamicLights(), [], new FakeFrameDevice(), curTick: 1007d);

        lights.Scale(3).ShouldBe(550f / 264f, "z");
    }

    /// <summary>Tick 7 is style 3's `z`: a first frame there finds the face packed without it.</summary>
    [Test]
    public void StepOver_AFirstFrameWithASwitchedStyleOn_RebuildsTheFaceItLights()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new();
        FakeFrameDevice device = new();

        Step(lights, map, device, 7);

        device.Lightmaps.ShouldHaveSingleItem().Regions.ShouldHaveSingleItem().X.ShouldBe(XOf(map, 1));
    }

    /// <summary>Where a face's lightmap begins in the atlas, in texels, with the border around it (B1084).</summary>
    private static int XOf(Map map, int face) => (int)(map.Atlas.Rectangles[face].U * map.Atlas.Width) - 1;

    [Test]
    public void StepOver_AStyleThatStepsToItsNextLetter_RebuildsOnlyTheFacesItLights()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new();
        FakeFrameDevice device = new();

        Step(lights, map, device, 0);

        // Tick 6 is 0.09 s, still the first tenth; tick 7 is 0.105 s, the second: style 3 goes from a to z.
        Step(lights, map, device, 6);
        device.Lightmaps[1].Regions.ShouldBeEmpty("nothing changed, and the upload is still made with nothing in it");

        Step(lights, map, device, 7);
        lights.Scale(3).ShouldBe(550f / 264f);
        device.Lightmaps[2].Regions.ShouldHaveSingleItem().X.ShouldBe(XOf(map, 1), "the face styles 0 and 3 light");
    }

    [Test]
    public void StepOver_WithNoLightmaps_SetsNothingAndUploadsNothing()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new();
        FakeFrameDevice device = new();

        lights.StepOver(Played.Styles, Played.Interval, map.Data(lightmaps: false), 0, new DynamicLights(), [], device);

        device.Lightmaps.ShouldBeEmpty();
        lights.Scale(0).ShouldBe(0f, "the styles were never advanced");
        map.Walked.ShouldBe(0);
    }

    [Test]
    public void StepOver_TheLevelsLighting_ReadsItsStylesFromTheSameValues()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new();

        Step(lights, map, new FakeFrameDevice(), 7);

        Func<int, float> scale = map.Lighting.StyleScale.ShouldNotBeNull();

        scale(2).ShouldBe(550f / 264f);
        scale(3).ShouldBe(lights.Scale(3));
    }

    /// <summary>A lamp on style 3 twenty units above a static prop's lighting origin, and the level holding only it.</summary>
    private static Map WithAStyleThreeLamp() => new()
    {
        Lighting = new LevelLighting(
            null,
            [],
            [new BspWorldLight((0f, 0f, 120f), (400f, 400f, 400f), (0f, 0f, -1f), WorldLightKind.Point, QuadraticAttenuation: 1f) { Style = 3 }],
            null,
            new RecordingLogger()),
    };

    /// <remarks>
    /// **B607, the production ordering.** Ranked before the first frame, a handle's styled lights are at `Steady` (one);
    /// the first frame's `Advance` reports every style changed, the level answers to style 3, and `LightStyleEffects`
    /// stamps them — so the next draw ranks again, at the demo's `a`, which is off.
    /// </remarks>
    [Test]
    public void StepOver_TheFirstFrame_RanksAStaticPropsStyledLightsAgainAtTheDemosValue()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = WithAStyleThreeLamp();

        map.Lighting.StaticPlusDynamicLights(1000, 0f, 0f, 100f).Locals.Count.ShouldBe(1, "the control: unscaled, the lamp lights it");

        Step(lights, map, new FakeFrameDevice(), 0);

        map.Lighting.StaticPlusDynamicLights(1000, 0f, 0f, 100f).Locals.ShouldBeEmpty("style 3 is a at time zero");
        map.Lighting.StyledRankings.ShouldBe(2);
    }

    /// <summary>Style 3 `az` steps every tenth of a second; style 4 `aazz` every second tenth.</summary>
    private static readonly (LightStyleFeed Styles, float Interval) TwoAnimatedStyles = StylesOf(SyntheticEffects.DemoWithLightStyles(
        [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
        [],
        [],
        ["m", "a", "z", "az", "aazz"],
        []));

    /// <remarks>
    /// **B607, the per-style stamp reaching the handle** (`FUN_1801ba590` bit 4: `+0x88` stands until a LISTED style's
    /// stamp passes `+0xf8`). The prop lists the lamp on style 4; a lamp on style 3 is in the level (so the level answers
    /// to style 3) but out of the prop's reach. Tick 7 (0.105 s) steps style 3 and holds style 4: a stamp, but not one the
    /// handle lists, so nothing ranks. Tick 14 (0.21 s) steps style 4: one ranking, at its new value. A version that
    /// stamped every style on any change would rank at tick 7.
    /// </remarks>
    [Test]
    public void StepOver_AnUnlistedStyleSteppingThenAListedOne_RanksAStaticPropsStyledLightsOnlyForTheListed()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new()
        {
            Lighting = new LevelLighting(
                null,
                [],
                [
                    new BspWorldLight((0f, 0f, 120f), (400f, 400f, 400f), (0f, 0f, -1f), WorldLightKind.Point, QuadraticAttenuation: 1f) { Style = 4 },
                    new BspWorldLight((0f, 0f, 160f), (400f, 400f, 400f), (0f, 0f, -1f), WorldLightKind.Point, QuadraticAttenuation: 1f) { Style = 3, Radius = 10f },
                ],
                null,
                new RecordingLogger()),
        };
        FakeFrameDevice device = new();

        void At(int tick) => lights.StepOver(TwoAnimatedStyles.Styles, TwoAnimatedStyles.Interval, map.Data(), tick, new DynamicLights(), [], device);

        At(0);
        map.Lighting.StaticPlusDynamicLights(1000, 0f, 0f, 100f).Locals.ShouldBeEmpty("style 4 is a at time zero");
        map.Lighting.StyledRankings.ShouldBe(1);

        At(7);
        lights.Scale(3).ShouldBe(550f / 264f, "the control: style 3 stepped to z");
        map.Lighting.StaticPlusDynamicLights(1000, 0f, 0f, 100f).Locals.ShouldBeEmpty();
        map.Lighting.StyledRankings.ShouldBe(1, "style 3 is not the handle's: +0x88 read");

        At(14);
        map.Lighting.StaticPlusDynamicLights(1000, 0f, 0f, 100f).Locals.Count.ShouldBe(1, "style 4 stepped to z: the lamp is on");
        map.Lighting.StyledRankings.ShouldBe(2);
    }

    [Test]
    public void StepOver_OverManyFrames_AsksForTheMapsWalkOnce()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new();
        FakeFrameDevice device = new();

        Step(lights, map, device, 0);
        Step(lights, map, device, 1);

        map.Walked.ShouldBe(1, "the dynamic lights' walk is built with the first frame of a map");
    }

    [Test]
    public void ClearMap_AfterAMap_ForgetsItsStylesAndItsWalk()
    {
        LightStyleEffects lights = new(new RecordingLogger());
        Map map = new();
        FakeFrameDevice device = new();

        Step(lights, map, device, 7);
        lights.ClearMap();

        lights.Scale(0).ShouldBe(0f, "a new map's styles start unset");

        Map next = new();

        Step(lights, next, device, 7);

        next.Walked.ShouldBe(1);
        device.Lightmaps[1].Regions.ShouldHaveSingleItem().X.ShouldBe(XOf(next, 1), "style 3 is where it was, and the new map has not been built at it");
    }
}
