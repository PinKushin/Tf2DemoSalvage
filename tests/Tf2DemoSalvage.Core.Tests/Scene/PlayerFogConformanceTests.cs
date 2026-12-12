using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The local player's view fog as the client runs it on the host (D283 group B): `C_BasePlayer::OnDataChanged` calls
/// `FogControllerChanged( updateType == DATA_UPDATE_CREATED )` when `m_PlayerFog.m_hCtrl` differs from the handle
/// `OnPreDataChanged` saved (`c_baseplayer.cpp:799`, `:1051-1056`); `Simulate` runs `UpdateFogController` each frame
/// (`:2174-2180`), which fades the old colour, start and end into the new controller's over its `duration` from the
/// change's `curtime` (`UpdateFogBlend`, `:2840-2873`); and the draw lerps toward the `*LerpTo` values while `lerptime`
/// is ahead of `curtime` (`GetFogColorTransition`, `GetFogStart`, `GetFogEnd`, `viewrender.cpp:1503-1655`).
/// </summary>
/// <remarks>
/// One tick a frame at 1/64 s, so every clock reads exactly. The first packet's `net_Tick` 640 slams the client tick, so
/// the frame reading it draws at `curtime` 10.
/// </remarks>
public sealed class PlayerFogConformanceTests
{
    private const float Interval = 1f / 64f;

    private const int PlayerIndex = 1;

    private const int ControllerA = 100;

    private const int ControllerB = 101;

    private const int Serial = 5;

    private const int PlayerClass = 0;

    private const int ControllerClass = 1;

    private const int CameraClass = 2;

    private const int Unsigned = 1 << 0;

    private const int NoScaleFlag = 1 << 2;

    /// <summary>`MAX_EDICT_BITS`.</summary>
    private const int EdictBits = 11;

    /// <summary>Red 200, green 100, blue 0, red in the low byte.</summary>
    private const int Amber = 200 | (100 << 8);

    /// <summary>Red 0, green 100, blue 200.</summary>
    private const int Azure = (100 << 8) | (200 << 16);

    /// <summary>A controller's `m_fog` as sent.</summary>
    private sealed record Controller(
        int Index, int Colour, float Start, float End, float Duration = 0f, int Enable = 1, float StartLerpTo = 0f,
        float EndLerpTo = 0f, int ColourLerpTo = 0, float LerpTime = 0f, int Blend = 0, int Secondary = 0,
        (float X, float Y, float Z) Direction = default, float FarZ = 0f);

    private static readonly Controller A = new(ControllerA, Amber, 100f, 1100f);

    /// <summary>A second controller whose fade takes four ticks.</summary>
    private static readonly Controller B = new(ControllerB, Azure, 1000f, 3000f, Duration: 4 * Interval);

    /// <summary>
    /// A handle change on a delta fades from what was drawn to the new controller over its duration on the host's clock:
    /// the frame reading it draws the old values (`flScale` 0), each frame after a quarter more, the fourth the new
    /// controller's slammed. The colour is a `color32`, so each blend truncates to a byte (`SetR`).
    /// </summary>
    [Test]
    public void RunFrame_AHandleChangeOnADelta_FadesOverTheNewControllersDuration()
    {
        using DemoHost host = Host(Demo([A, B], ControllerA, (3, ControllerB)));

        Dictionary<int, SceneFog?> drawn = Play(host, 8);

        (drawn[3], drawn[4], drawn[5], drawn[6], drawn[7]).ShouldBe((
            Fog(100f, 1100f, 200, 100, 0),
            Fog(325f, 1575f, 150, 100, 50),
            Fog(550f, 2050f, 100, 100, 100),
            Fog(775f, 2525f, 50, 100, 150),
            Fog(1000f, 3000f, 0, 100, 200)));
    }

    /// <summary>
    /// The player's creation snaps (`bSnap`, `m_flTransitionTime = -1`): the first frame draws the controller's own values,
    /// not a fade from the zeroed `m_CurrentFog` a new entity starts with (`C_BaseEntity::operator new` clears it), which
    /// even a controller with a duration would otherwise give.
    /// </summary>
    [Test]
    public void RunFrame_ThePlayersCreation_SnapsToTheController()
    {
        using DemoHost host = Host(Demo([B], ControllerB, null));

        Play(host, 3)[1].ShouldBe(Fog(1000f, 3000f, 0, 100, 200));
    }

    /// <summary>
    /// With no controller the handle names, `UpdateFogController` sets `enable` false and the view draws none
    /// (`c_baseplayer.cpp:2824-2832`, `GetFogEnable`), however many controllers the map has: the invalid handle, or a valid
    /// one naming a slot with no entity (B). The same demo with A's handle is the control.
    /// </summary>
    [TestCase(null, false)]
    [TestCase(ControllerB, false)]
    [TestCase(ControllerA, true)]
    public void RunFrame_AHandleNamingNoController_DrawsNoFog(int? handle, bool fogged)
    {
        using DemoHost host = Host(Demo([A], handle, null));

        (Play(host, 3)[2] is not null).ShouldBe(fogged);
    }

    /// <summary>
    /// The draw lerps toward `startLerpTo` while `lerptime > curtime` and the colour toward `colorPrimaryLerpTo` while
    /// `lerptime >= curtime`, by `1 - (lerptime - curtime) / duration`. Lerp time 10.0625, duration 0.125: at 10 the
    /// percent is a half, at 10.015625 five eighths; at 10.0625 the start is back to `start` while the colour reaches the
    /// target; past it both are the controller's own. The end equals its target and never moves.
    /// </summary>
    [Test]
    public void RunFrame_ALerpTimeAhead_LerpsTheDrawnStartAndColour()
    {
        Controller lerping = A with
        {
            Duration = 8 * Interval, StartLerpTo = 900f, EndLerpTo = 1100f, ColourLerpTo = Azure, LerpTime = 10.0625f,
        };
        using DemoHost host = Host(Demo([lerping], ControllerA, null));

        Dictionary<int, SceneFog?> drawn = Play(host, 7);

        (drawn[1], drawn[2], drawn[5], drawn[6]).ShouldBe((
            Fog(500f, 1100f, 100, 100, 100),
            Fog(600f, 1100f, 75, 100, 125),
            Fog(100f, 1100f, 0, 100, 200),
            Fog(100f, 1100f, 200, 100, 0)));
    }

    /// <summary>
    /// `blend` mixes the two colours by the eye's angle to the normalised `dirPrimary`: no view sets the local player's
    /// angles here, so his forward is +X, and a direction of (-2, 0, 0) normalises to -X, a blend factor of 0, the
    /// secondary colour. Unnormalised it would be -0.5 and draw red at -100.
    /// </summary>
    [Test]
    public void RunFrame_ABlendingController_MixesByTheEyesAngle()
    {
        Controller blending = A with { Blend = 1, Secondary = Azure, Direction = (-2f, 0f, 0f) };
        using DemoHost host = Host(Demo([blending], ControllerA, null));

        ShouldMatch(Play(host, 3)[2], Fog(100f, 1100f, 0, 100, 200));
    }

    /// <summary>
    /// `UpdateFogController`'s copy (`c_baseplayer.cpp:2807-2822`): with the handle unchanged since `OnPreDataChanged` and no
    /// transition running, a controller whose `m_fog` changed is copied into `m_CurrentFog`. Mid-transition it is not (the
    /// blend's start, 325, a quarter of the way from 100 to 1000), nor while `m_hOldFogController` still names the old
    /// controller, which only the player's next data change replaces (the slammed 1000, not 9999).
    /// </summary>
    [Test]
    public void Update_AChangedControllerUnderTheSameHandle_IsCopiedOnlyWhenSettled()
    {
        PlayerFog copied = new();
        copied.DataChanged(ControllerA, Plain, created: true, 10f);
        copied.Update(ControllerA, Plain, 10f);
        copied.DataChanged(ControllerA, Plain, created: false, 10.25f);
        copied.Update(ControllerA, Plain with { Start = 500f }, 10.25f);

        PlayerFog fading = new();
        fading.DataChanged(ControllerA, Plain, created: true, 10f);
        fading.DataChanged(ControllerB, Plain with { Start = 1000f, Duration = 1f }, created: false, 10f);
        fading.DataChanged(ControllerB, Plain with { Start = 1000f, Duration = 1f }, created: false, 10.25f);
        fading.Update(ControllerB, Plain with { Start = 9999f, Duration = 1f }, 10.25f);

        PlayerFog stale = new();
        stale.DataChanged(ControllerA, Plain, created: true, 10f);
        stale.DataChanged(ControllerB, Plain with { Start = 1000f }, created: false, 10f);
        stale.Update(ControllerB, Plain with { Start = 9999f }, 10.25f);

        (copied.Current.Start, fading.Current.Start, stale.Current.Start).ShouldBe((500f, 325f, 1000f));
    }

    /// <summary>
    /// `fogparams_t::operator !=` (`baseplayer_shared.cpp:2077-2097`): `dirPrimary` within 0.01 a component is the same, any
    /// other field differs exactly.
    /// </summary>
    [TestCaseSource(nameof(Changes))]
    public void Differs_OneFieldChanged_IsTheEnginesInequality(FogParams other, bool differs)
    {
        Plain.Differs(other).ShouldBe(differs);
    }

    /// <summary>
    /// `SetR` takes an `unsigned char`, so `UpdateFogBlend`'s float truncates (`c_baseplayer.cpp:2850-2852`): red 201 fading
    /// to 0, a quarter of the way, is 150.75, stored 150.
    /// </summary>
    [Test]
    public void Update_AQuarterOfAFadeFrom201To0_TruncatesTo150()
    {
        PlayerFog fog = new();
        fog.DataChanged(ControllerA, Plain with { ColorPrimary = 201u }, created: true, 10f);
        fog.DataChanged(ControllerB, Plain with { ColorPrimary = 0u, Duration = 1f }, created: false, 10f);
        fog.Update(ControllerB, Plain with { ColorPrimary = 0u, Duration = 1f }, 10.25f);

        FogParams.Channel(fog.Current.ColorPrimary, 0).ShouldBe(150f);
    }

    /// <summary>
    /// `SetR( byte )` (`networkvar.h:388`) takes `UpdateFogBlend`'s float through MSVC x64's float to `unsigned char`,
    /// `cvttss2si` to an int and its low byte (`c_baseplayer.cpp:2850-2852`). A curtime a quarter second before the
    /// transition time leaves `flScale` at -0.25, so red fading from 0 to 22 is 22 · -0.25 + 0 · 1.25 = -5.5, truncated
    /// toward zero to -5, whose low byte is 251; a saturating conversion would store 0, a floor 250.
    /// </summary>
    [Test]
    public void Update_ACurtimeBeforeTheTransition_StoresTheTruncatedIntsLowByte()
    {
        PlayerFog fog = new();
        fog.DataChanged(ControllerA, Plain with { ColorPrimary = 0u }, created: true, 10f);
        fog.DataChanged(ControllerB, Plain with { ColorPrimary = 22u, Duration = 1f }, created: false, 10f);
        fog.Update(ControllerB, Plain with { ColorPrimary = 22u, Duration = 1f }, 9.75f);

        FogParams.Channel(fog.Current.ColorPrimary, 0).ShouldBe(251f);
    }

    /// <summary>
    /// `Enable3dSkyboxFog` draws the player's own `m_skybox3d.fog`, blended as the world's is (`GetSkyboxFogColor`,
    /// `viewrender.cpp:1729-1786`): a direction of (-2, 0, 0) normalised against the +X forward is the secondary colour.
    /// </summary>
    [Test]
    public void RunFrame_ABlendingSkyboxFog_IsTheSkyFogMixedByTheEye()
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, sky: A with { Start = 50f, End = 500f, Blend = 1, Secondary = Azure, Direction = (-2f, 0f, 0f) }));

        Play(host, 3);

        ShouldMatch(host.SkyFog, Fog(50f, 500f, 0, 100, 200));
    }

    /// <summary>
    /// The blend factor is `0.5 * forward · dirPrimary + 0.5` with `AngleVectors`' forward (cp·cy, cp·sy, −sp): yaw 90 faces
    /// +Y and pitch 90 faces −Z, each the primary colour; yaw 60 against +X is cos 60, a factor of three quarters, red
    /// 150 and blue 50.
    /// </summary>
    [TestCase(0f, 90f, 0f, 1f, 0f, 200, 0)]
    [TestCase(90f, 0f, 0f, 0f, -1f, 200, 0)]
    [TestCase(0f, 60f, 1f, 0f, 0f, 150, 50)]
    public void World_ABlendAtAnEyeAngle_MixesByTheForwardVector(
        float pitch, float yaw, float x, float y, float z, int red, int blue)
    {
        PlayerFog fog = Fogged(Plain with { Blend = true, ColorSecondary = Azure, DirPrimary = (x, y, z) });

        ShouldMatch(fog.World(10f, (pitch, yaw)), Fog(100f, 1100f, red, 100, blue));
    }

    /// <summary>
    /// A handle that names no entity draws none (`if ( m_hCtrl )` false); and a controller deleted mid-play sets `farz` −1
    /// and `enable` false (`c_baseplayer.cpp:2824-2832`), so the view draws no fog.
    /// </summary>
    [Test]
    public void Update_TheControllerDeletedMidPlay_SwitchesTheFogOff()
    {
        PlayerFog fog = Fogged(Plain);
        fog.Update(ControllerA, null, 11f);

        (fog.Current.FarZ, fog.Current.Enable, fog.World(11f, (0f, 0f))).ShouldBe((-1f, false, (SceneFog?)null));
    }

    /// <summary>
    /// The live `VectorNormalize` (`vector.h:2239-2252`) leaves a zero vector zero, so a zero `dirPrimary` blends half and
    /// half: red and blue 100. The commented-out reading (`:1258-1276`) made it (0, 0, 1), which against a pitch-90 eye is
    /// the secondary colour.
    /// </summary>
    [Test]
    public void World_AZeroDirectionWithBlend_MixesHalfAndHalf()
    {
        PlayerFog fog = Fogged(Plain with { Blend = true, ColorSecondary = Azure });

        fog.World(10f, (90f, 0f)).ShouldBe(Fog(100f, 1100f, 100, 100, 100));
    }

    /// <summary>
    /// `EnableWorldFog` sets linear fog whenever `enable` is on (`viewrender.cpp:4720-4729`), whatever the range: an end at
    /// or before the start is drawn, and shaderapi handles it (`FogConstants`).
    /// </summary>
    [TestCase(100f)]
    [TestCase(50f)]
    public void World_AnEndAtOrBeforeTheStart_IsDrawn(float end)
    {
        Fogged(Plain with { End = end }).World(10f, (0f, 0f)).ShouldBe(Fog(100f, end, 200, 100, 0));
    }

    /// <summary>
    /// `DrawOneMonitor` writes only the camera's `start`, `end`, `farz`, `maxdensity`, `radial` and colour into the player's
    /// `m_CurrentFog` (`viewrender.cpp:3194-3205`), so `GetFogColor` still blends with his `colorSecondary` by his
    /// `dirPrimary`: the camera's red 200, green 100, blue 0 against his secondary 0, 100, 200 at yaw 60 to +X, a factor of
    /// three quarters, is 150, 100, 50 from the camera's 50 to 500. His own world fog is his primary, 0, 100, 200.
    /// </summary>
    [Test]
    public void Monitor_ABlendingPlayerAndAFoggedCamera_MixesTheCamerasColourByTheEye()
    {
        PlayerFog fog = Fogged(Plain with { Blend = true, ColorPrimary = Azure, ColorSecondary = Azure, DirPrimary = (1f, 0f, 0f) });

        ShouldMatch(fog.Monitor(CameraFog, 10f, (0f, 60f)), Fog(50f, 500f, 150, 100, 50));
        ShouldMatch(fog.World(10f, (0f, 60f)), Fog(100f, 1100f, 0, 100, 200));
    }

    /// <summary>
    /// The monitor's colour and range go through the player's `GetFogColorTransition` and `GetFogStart`/`GetFogEnd`
    /// (`viewrender.cpp:1503-1655`): with his lerp half done (lerp time 10.0625, duration 0.125, at 10) the camera's red
    /// 200, green 100, blue 0 is half way to his `colorPrimaryLerpTo` 0, 100, 200, and its 200 to 900 half way to his
    /// `startLerpTo` and `endLerpTo` of 0.
    /// </summary>
    [Test]
    public void Monitor_ALerpingPlayer_LerpsTheCamerasFogTowardHisTargets()
    {
        PlayerFog fog = Fogged(Plain with { ColorPrimary = 0u, ColorPrimaryLerpTo = Azure, LerpTime = 10.0625f, Duration = 0.125f });

        fog.Monitor(CameraFog with { Start = 200f, End = 900f }, 10f, (0f, 0f)).ShouldBe(Fog(100f, 450f, 100, 100, 100));
    }

    /// <summary>
    /// `DrawOneMonitor` restores `*pFogParams = oldFogParams` after the draw (`viewrender.cpp:3228-3235`), so the blend's
    /// normalised `dirPrimary` written back during it (`:1562-1564`) does not persist: (-2, 0, 0) is still (-2, 0, 0).
    /// </summary>
    [Test]
    public void Monitor_ABlendingPlayer_LeavesHisFogAsItWas()
    {
        PlayerFog fog = Fogged(Plain with { Blend = true, ColorSecondary = Azure, DirPrimary = (-2f, 0f, 0f) });
        FogParams before = fog.Current;

        fog.Monitor(CameraFog, 10f, (0f, 0f));

        fog.Current.ShouldBe(before);
    }

    /// <summary>
    /// The sky's blend writes the normalised `dirPrimary` back into the player's `m_skybox3d.fog` (`viewrender.cpp:1766-1768`),
    /// so a frame with no packet writing the property normalises the held, already normalised, vector again, and one whose
    /// packet carries it, changed or not, starts again from the wire's. One millionth along +X normalised once meets
    /// `VectorNormalize`'s added `1.0e-10f` and gives about 0.0995, a blend factor near 0.55; twice gives 1, red 255, on any
    /// processor. A different direction on the wire that was not received, (-3, 0, 0), is not read.
    /// </summary>
    [Test]
    public void Sky_ASecondFrameWithAndWithoutAResend_NormalisesTheHeldOrTheReceivedDirection()
    {
        FogParams sky = Plain with { Blend = true, ColorPrimary = 255u, ColorSecondary = 0u, DirPrimary = (0.000001f, 0f, 0f) };
        PlayerFog held = new();
        held.SkyReceived(sky.DirPrimary);
        SceneFog? first = held.Sky(sky, (0f, 0f));
        PlayerFog resent = new();
        resent.SkyReceived(sky.DirPrimary);
        resent.Sky(sky, (0f, 0f));
        resent.SkyReceived(sky.DirPrimary);

        // A different direction on the wire, not received, is not read: the held one is, normalised a second time.
        ShouldMatch(held.Sky(sky with { DirPrimary = (-3f, 0f, 0f) }, (0f, 0f)), Fog(100f, 1100f, 255, 0, 0));
        resent.Sky(sky, (0f, 0f)).ShouldBe(first);
        first.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
    }

    /// <summary>
    /// The host's resend rule (`NoteReceived`): a delta that carries `DT_Local`'s `m_skybox3d.fog.dirPrimary`, unchanged,
    /// starts the hold again from the wire's one millionth along +X, so the frame reading it is normalised once, as the
    /// first frame was, a blend factor near 0.55; a delta without it normalises the held, already normalised, vector a
    /// second time, a factor of 1, red 255 (as <see cref="RunFrame_FourPointCameras_DrawTheActiveAwakeOnesNewestFirstThroughThePlayersFog"/>).
    /// </summary>
    [Test]
    public void RunFrame_ADeltaWithOrWithoutTheSkyDirection_NormalisesTheReceivedOrTheHeldOne()
    {
        Controller sky = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        using DemoHost resent = Host(Demo([A], ControllerA, (2, ControllerA), sky: sky, resendSky: true));
        using DemoHost held = Host(Demo([A], ControllerA, (2, ControllerA), sky: sky, resendSky: false));

        SceneFog? again = Play(resent, 2, static played => played.SkyFog)[2];
        SceneFog? twice = Play(held, 2, static played => played.SkyFog)[2];

        again.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        ShouldMatch(twice, Fog(100f, 1100f, 255, 0, 0));
    }

    /// <summary>
    /// A freeze frame draws only the saved texture (`viewrender.cpp:2059-2067`): no `DrawMonitors`, no main view, no 3D sky,
    /// so no `EnableWorldFog` or `Enable3dSkyboxFog` and no blend write-back. The next drawn frame is the first to
    /// normalise: its monitor (an unfogged camera, the first `EnableWorldFog` of the frame) and its sky both draw the one
    /// millionth along +X normalised once, a factor near 0.55, where a write-back on the frozen frame would leave 1. A
    /// freeze after that drawn frame clears all three it had drawn, and the clear colour, as it draws no main view.
    /// </summary>
    [Test]
    public void RenderView_AFreezeFrame_DrawsNoFogAndWritesNothingBack()
    {
        Controller blending = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        using DemoHost host = Host(Demo([blending], ControllerA, null, sky: blending, cameras: [new Camera(200, FogOn: 0)]));
        static ViewGates FrozenAt1And3(int tick) => tick is 1 or 3 ? Drawn with { Frozen = true } : Drawn;

        Play(host, 2, gates: FrozenAt1And3);
        host.MonitorsDrawn.ShouldHaveSingleItem().DrawnFog.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        host.SkyFog.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        host.WorldFog.ShouldNotBeNull();
        Play(host, 3, gates: FrozenAt1And3);

        (host.MonitorsDrawn.Count, host.WorldFog, host.SkyFog, host.ClearFogColor)
            .ShouldBe((0, (SceneFog?)null, (SceneFog?)null, ((float, float, float)?)null));
    }

    /// <summary>`cl_drawmonitors 0` skips `DrawMonitors` only (`viewrender.cpp:2074-2081`): the world fog is still drawn.</summary>
    [Test]
    public void RenderView_MonitorsOff_DrawsNoMonitorButTheWorldFog()
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, cameras: [new Camera(200, FogOn: 0)]));

        Play(host, 2, gates: static _ => Drawn with { DrawMonitors = false });

        (host.MonitorsDrawn.Count, host.WorldFog).ShouldBe((0, (SceneFog?)Fog(100f, 1100f, 200, 100, 0)));
    }

    /// <summary>
    /// `DrawWorldAndEntities`' `EnableWorldFog` calls, one case per branch (<see cref="ViewGates.WorldFogCallsFor"/>): cheap
    /// water calls through each `CSimpleWorldView` with the eye out of a volume, three with the glass views; above expensive
    /// water the reflection adds one to the world's; under it only the refraction calls.
    /// </summary>
    [TestCase(false, true, false, false, false, 1, TestName = "WorldFogCallsFor_CheapWaterEyeOut_IsOne")]
    [TestCase(false, true, false, false, true, 3, TestName = "WorldFogCallsFor_CheapWaterEyeOutWithReflectiveGlass_IsThree")]
    [TestCase(true, true, false, false, true, 0, TestName = "WorldFogCallsFor_CheapWaterEyeInAVolume_IsZero")]
    [TestCase(false, false, true, true, false, 2, TestName = "WorldFogCallsFor_AboveReflectingWater_IsTwo")]
    [TestCase(false, false, false, true, false, 1, TestName = "WorldFogCallsFor_AboveRefractOnlyWater_IsOne")]
    [TestCase(true, false, true, true, false, 1, TestName = "WorldFogCallsFor_UnderRefractingWater_IsOne")]
    [TestCase(true, false, true, false, false, 0, TestName = "WorldFogCallsFor_UnderReflectOnlyWater_IsZero")]
    public void WorldFogCallsFor_EachView_IsTheEnginesCount(bool eyeInVolume, bool cheapWater, bool reflect, bool refract, bool glass, int calls) =>
        ViewGates.WorldFogCallsFor(eyeInVolume, cheapWater, reflect, refract, glass).ShouldBe(calls);

    /// <summary>
    /// Each `EnableWorldFog` normalises the one millionth along +X in place (`viewrender.cpp:1562-1564`), and the main pass's is
    /// the last: no call publishes nothing and writes nothing back, so tick 2's one call is the first (0.55); one call draws
    /// 0.55 and tick 2 draws 1; two (reflecting water) draw 1 already at tick 1, the second normalisation's. A normalised
    /// direction normalises to itself within this test's 0.01 tolerance (the rsqrt step can still move its last bit, finding
    /// 118), so a third call or more is not observable here.
    /// </summary>
    [TestCase(0, null, 0.55f)]
    [TestCase(1, 0.55f, 1f)]
    [TestCase(2, 1f, 1f)]
    public void RenderView_ZeroOneOrTwoWorldFogCalls_DrawNoneTheFirstOrTheSecondNormalisation(int calls, float? redAt1, float redAt2)
    {
        Controller blending = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        using DemoHost host = Host(Demo([blending], ControllerA, null));

        Dictionary<int, SceneFog?> drawn = Play(host, 2, gates: tick => tick == 1 ? Drawn with { WorldFogCalls = calls } : Drawn);

        if (redAt1 is { } red)
        {
            drawn[1].ShouldNotBeNull().Red.ShouldBe(red, 0.01f);
        }
        else
        {
            drawn[1].ShouldBeNull();
        }

        drawn[2].ShouldNotBeNull().Red.ShouldBe(redAt2, 0.01f);
    }

    /// <summary>A monitor runs its own view, so the main view's world fog not drawn leaves it drawn through `EnableWorldFog`.</summary>
    [Test]
    public void RenderView_TheMainViewsWorldFogNotDrawn_StillDrawsTheMonitorsFog()
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, cameras: [new Camera(200, FogOn: 0)]));

        Play(host, 1, gates: static _ => Drawn with { WorldFogCalls = 0 });

        (host.MonitorsDrawn.ShouldHaveSingleItem().DrawnFog, host.WorldFog).ShouldBe(((SceneFog?)Fog(100f, 1100f, 200, 100, 0), (SceneFog?)null));
    }

    /// <summary>
    /// `GetZFar` (`view.cpp:598-622`) reads `m_CurrentFog.farz` from `SetUpViews` at `OnRenderStart` (`cdll_client_int.cpp:2184`,
    /// `view.cpp:503`, `:633`), before the frame's data changes and `UpdateFogController`, and takes it only above 0
    /// (`:609-615`): so the player's first frame reads the zeroed 0, which it does not take; the next the controller's 500,
    /// or -1 with no controller (`c_baseplayer.cpp:2824-2832`), which it does not take either; with no local player, nothing.
    /// </summary>
    [TestCase(ControllerA, true, null, 500f)]
    [TestCase(null, true, null, null)]
    [TestCase(ControllerA, false, null, null)]
    public void RunFrame_TheFogsFarZ_IsWhatTheRenderStartRead(int? handle, bool withPlayer, float? first, float? second)
    {
        using DemoHost host = Host(Demo([A with { FarZ = 500f }], handle, null, withPlayer: withPlayer));

        Play(host, 1);
        float? atFirst = host.FogFarZ;
        Play(host, 2);

        (atFirst, host.FogFarZ).ShouldBe((first, second));
    }

    /// <summary>
    /// A player re-created at tick 2 is a new, zeroed entity at that frame's render start, before its `DataChanged(created)`:
    /// its farz is 0, not the old player's 500, so `GetZFar` takes none; tick 3 reads the controller's 500 again.
    /// </summary>
    [Test]
    public void RunFrame_ThePlayerRecreated_ReadsNoFarZThatFrame()
    {
        using DemoHost host = Host(Demo([A with { FarZ = 500f }], ControllerA, (2, ControllerA), recreated: true));

        Dictionary<int, float?> farZ = [];
        for (int tick = 1; tick <= 3; tick++)
        {
            Play(host, tick);
            farZ[tick] = host.FogFarZ;
        }

        (farZ[1], farZ[2], farZ[3]).ShouldBe(((float?)null, (float?)null, (float?)500f));
    }

    /// <summary>
    /// `ViewDrawScene`'s clear to the fog colour (`viewrender.cpp:1417-1424`, `SetClearColorToFogColor` `:754-768`) reads the
    /// render context's last fog colour, which the main view has not set yet: a fogged monitor's this frame (the camera's
    /// red 0, green 100, blue 200), else the last frame's world (the controller's 200, 100, 0). Nothing before the first fog.
    /// </summary>
    [TestCase(true, 0, 100, 200)]
    [TestCase(false, 200, 100, 0)]
    public void RenderView_TheClearToFogColour_IsTheLastFogColourSetBeforeTheMainView(bool monitorsAt2, int red, int green, int blue)
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, cameras: [new Camera(200, FogOn: 1)]));

        Play(host, 1, gates: static _ => Drawn with { DrawMonitors = false });
        (float Red, float Green, float Blue)? first = host.ClearFogColor;
        Play(host, 2, gates: _ => Drawn with { DrawMonitors = monitorsAt2 });

        (first, host.ClearFogColor).ShouldBe((null, (Scaled(red), Scaled(green), Scaled(blue))));
    }

    /// <summary>
    /// The 3D sky's view runs `Enable3dSkyboxFog` (`viewrender.cpp:4894`, its `FogColor3fv` at `:4817-4827`) before
    /// `ViewDrawScene` clears: on the first frame, with no monitor and no world fog drawn, the clear colour is the sky's.
    /// </summary>
    [Test]
    public void RenderView_OnlyTheSkysFogDrawn_ClearsToTheSkysColour()
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, sky: A with { Colour = Azure }));

        Play(host, 1, gates: static _ => Drawn with { WorldFogCalls = 0 });

        SceneFog sky = host.SkyFog.ShouldNotBeNull();
        host.ClearFogColor.ShouldBe((sky.Red, sky.Green, sky.Blue));
    }

    /// <summary>
    /// A paused viewer asks again for the tick drawn: the engine would render it, D279 holds it still. With other gates the
    /// published fog follows them, drawn on a copy: the sky hidden through tick 1 leaves the one millionth along +X held
    /// un-normalised, the held frame shown with the sky draws it once (0.55), hidden again draws none, and the next real
    /// frame still normalises it once (0.55), not a second time (1), since nothing was written back.
    /// </summary>
    [Test]
    public void AdvanceTo_TheTickDrawnWithOtherGates_FollowsThemAndWritesNothingBack()
    {
        Controller sky = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        List<DemoCommand> demo = SyntheticDemo.Synced(Demo([A], ControllerA, null, sky: sky));
        using DemoPlayback playback = new(
            demo, SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false), snapshotSeconds: double.PositiveInfinity);
        ViewGates hidden = Drawn with { Skybox3dVisible = false };
        while (playback.Host.PlaybackTick < 1)
        {
            playback.RunFrame(playback.Host.IntervalPerTick, hidden);
        }

        double tick = playback.Host.DrawnTick;
        SceneFog? before = playback.Host.SkyFog;
        playback.AdvanceTo(tick, jumped: false, Drawn).ShouldBeTrue();
        SceneFog? shown = playback.Host.SkyFog;
        playback.AdvanceTo(tick, jumped: false, hidden).ShouldBeTrue();
        SceneFog? hiddenAgain = playback.Host.SkyFog;
        playback.RunFrame(playback.Host.IntervalPerTick, Drawn);

        before.ShouldBeNull();
        shown.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        hiddenAgain.ShouldBeNull();
        playback.Host.SkyFog.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
    }

    /// <summary>
    /// A held frame draws from the fog as it stood before that frame's own render (D279): held with gates B it shows what a
    /// real frame with B would have, and held again with the frame's own gates A it shows exactly the first A, not a second
    /// normalisation of the one millionth along +X. B hides the sky and the monitors, so its clear colour is the one before
    /// the frame's render, none at tick 1.
    /// </summary>
    [Test]
    public void RenderHeld_AThenBThenA_DrawsEachAsTheFramesOwnRenderWould()
    {
        Controller blending = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        byte[] demo = Demo([blending], ControllerA, null, sky: blending);
        ViewGates b = Drawn with { Skybox3dVisible = false, DrawMonitors = false };
        using DemoHost held = Host(demo);
        using DemoHost real = Host(demo);
        Play(held, 1);
        Play(real, 1, gates: tick => tick == 1 ? b : Drawn);
        (SceneFog?, SceneFog?, (float, float, float)?) first = (held.SkyFog, held.WorldFog, held.ClearFogColor);

        held.RenderHeld(b);
        (SceneFog?, SceneFog?, (float, float, float)?) shownB = (held.SkyFog, held.WorldFog, held.ClearFogColor);
        held.RenderHeld(Drawn);

        first.Item1.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        shownB.ShouldBe((real.SkyFog, real.WorldFog, real.ClearFogColor));
        (held.SkyFog, held.WorldFog, held.ClearFogColor).ShouldBe(first);
    }

    /// <summary>
    /// A frozen frame records its gates (D279): held after it with the gates of the frame before, the fog is drawn, where a
    /// freeze that left the earlier gates recorded would hold the frozen frame's nothing.
    /// </summary>
    [Test]
    public void AdvanceTo_AfterAFrozenFrameWithTheEarlierGates_DrawsTheFog()
    {
        List<DemoCommand> demo = SyntheticDemo.Synced(Demo([A], ControllerA, null, sky: A));
        using DemoPlayback playback = new(
            demo, SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false), snapshotSeconds: double.PositiveInfinity);
        while (playback.Host.PlaybackTick < 1)
        {
            playback.RunFrame(playback.Host.IntervalPerTick, Drawn);
        }

        playback.RunFrame(playback.Host.IntervalPerTick, Drawn with { Frozen = true });
        SceneFog? frozen = playback.Host.WorldFog;
        playback.AdvanceTo(playback.Host.DrawnTick, jumped: false, Drawn).ShouldBeTrue();

        frozen.ShouldBeNull();
        (playback.Host.WorldFog, playback.Host.SkyFog).ShouldBe(((SceneFog?)Fog(100f, 1100f, 200, 100, 0), (SceneFog?)Fog(100f, 1100f, 200, 100, 0)));
    }

    /// <summary>
    /// Returns that run no frame hold the viewer's gates (D279): a seek past `dem_stop` replays the frames recorded with
    /// their own gates and lands on the stopped host, held with the seek's sky hidden; a frame asked of the stopped host
    /// holds it with the sky shown again.
    /// </summary>
    [Test]
    public void Seek_PastDemStopWithOtherGates_HoldsTheLandedFrameWithThem()
    {
        List<DemoCommand> demo = SyntheticDemo.Synced(Demo([A], ControllerA, null, sky: A));
        using DemoPlayback playback = new(
            demo, SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false), snapshotSeconds: double.PositiveInfinity);
        while (!playback.Host.Stopped)
        {
            playback.RunFrame(playback.Host.IntervalPerTick, Drawn);
        }

        SceneFog? played = playback.Host.SkyFog;
        playback.Seek(100, playback.Host.IntervalPerTick, Drawn with { Skybox3dVisible = false }).ShouldBeTrue();
        SceneFog? sought = playback.Host.SkyFog;
        playback.RunFrame(playback.Host.IntervalPerTick, Drawn);

        (played, sought, playback.Host.SkyFog).ShouldBe(((SceneFog?)Fog(100f, 1100f, 200, 100, 0), (SceneFog?)null, (SceneFog?)Fog(100f, 1100f, 200, 100, 0)));
    }

    /// <summary>
    /// `fogparams_t` has no constructor (`playernet_vars.h:20-48`) and a client entity is zeroed, so the player's unsent
    /// `m_skybox3d.fog.maxdensity` is 0; only `C_FogController`'s constructor sets its `m_fog.maxdensity` to 1
    /// (`c_env_fog_controller.cpp:46`).
    /// </summary>
    [Test]
    public void FogParams_AnUnsentMaxDensity_IsZeroForTheSkyAndOneForAController()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(new DecodedEntity(1, ClassId: 0, SerialNumber: 1, EntityUpdateType.Enter, []));
        table.TryGet(1, out EntityState? entity).ShouldBeTrue();

        (entity.SkyboxFogParams().MaxDensity, entity.ControllerFog().MaxDensity).ShouldBe((0f, 1f));
    }

    /// <summary>
    /// A seek lands on the state playing reached (D270): the replay renders each frame as it was rendered
    /// (<see cref="DemoPlayback.RunFrame"/>), so the blend's write-back is the playthrough's. A direction of one millionth
    /// along +X separates the first normalisation from the rest. With `dem_synctick` first, the player's packet is read in the
    /// synctick's frame at playback tick 0, before the client is fully connected (finding 118), so that frame's render is the
    /// first normalisation; a snapshot every frame lands the seek to tick 1 from the snapshot after it, which must hold its
    /// write-back.
    /// </summary>
    [Test]
    public void Seek_ABlendingPlayer_LandsOnThePlaythroughsFog()
    {
        Controller blending = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        List<DemoCommand> demo = SyntheticDemo.Synced(Demo([blending], ControllerA, null, sky: blending, cameras: [new Camera(200, FogOn: 0)]));
        using DemoHost straight = Host(demo);
        Play(straight, 1);
        using DemoPlayback playback = new(
            demo, SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false), snapshotSeconds: 0d);
        while (playback.Host.PlaybackTick < 4)
        {
            playback.RunFrame(playback.Host.IntervalPerTick, Drawn);
        }

        playback.Seek(1, playback.Host.IntervalPerTick, Drawn).ShouldBeTrue();

        (playback.Host.PlaybackTick, playback.Host.WorldFog, playback.Host.SkyFog, playback.Host.MonitorsDrawn.Single().DrawnFog)
            .ShouldBe((1, straight.WorldFog, straight.SkyFog, straight.MonitorsDrawn.Single().DrawnFog));
    }

    /// <summary>
    /// A replayed frame renders through the gates it was played with, not the seek's: tick 2 resends the one millionth
    /// along +X with the sky hidden, so tick 3 normalises it once, red near 0.55. Replayed with the sky drawn at tick 2 it
    /// would be normalised there and tick 3 would draw 1. Only the first synced frame is snapshotted, so the seek replays
    /// ticks 1 to 3.
    /// </summary>
    [Test]
    public void Seek_OverAFrameWithTheSkyHidden_ReplaysItWithItsOwnGates()
    {
        Controller sky = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        List<DemoCommand> demo = SyntheticDemo.Synced(Demo([A], ControllerA, (2, ControllerA), sky: sky, resendSky: true));
        using DemoPlayback playback = new(
            demo, SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false), snapshotSeconds: double.PositiveInfinity);
        while (playback.Host.PlaybackTick < 5)
        {
            playback.RunFrame(playback.Host.IntervalPerTick, playback.Host.PlaybackTick == 1 ? Drawn with { Skybox3dVisible = false } : Drawn);
        }

        playback.Seek(3, playback.Host.IntervalPerTick, Drawn).ShouldBeTrue();

        playback.Host.PlaybackTick.ShouldBe(3);
        playback.Host.SkyFog.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
    }

    /// <summary>
    /// A jump into ground never drawn lands from the walk's snapshot and plays one frame to tick 18 (D284). The walk
    /// renders its frames, so its sky has normalised the one millionth along +X many times: the landing frame draws red 1,
    /// where a walk that rendered nothing would leave that frame the first normalisation, near 0.55.
    /// </summary>
    [Test]
    public void Seek_LandingFromTheWalk_HoldsTheWalksRenders()
    {
        using DemoPlayback playback = LandedFromTheWalk(Drawn);

        playback.Host.SkyFog.ShouldNotBeNull().Red.ShouldBe(1f, 0.01f);
    }

    /// <summary>
    /// The walk renders whole, so a landing does not depend on when its thread ran; the landed frame follows the seek's
    /// gates. The sky hidden: the landing draws no sky fog, and the next frame drawn with the sky
    /// normalises the walk's already normalised direction again, 1, where a playthrough with the sky hidden would draw
    /// 0.55 (finding 118 files that as a D270 divergence).
    /// </summary>
    [Test]
    public void Seek_LandingFromTheWalk_RendersTheWalkWholeAndFollowsTheSeeksGates()
    {
        using DemoPlayback playback = LandedFromTheWalk(Drawn with { Skybox3dVisible = false });
        SceneFog? landed = playback.Host.SkyFog;

        playback.RunFrame(playback.Host.IntervalPerTick, Drawn);

        landed.ShouldBeNull();
        playback.Host.SkyFog.ShouldNotBeNull().Red.ShouldBe(1f, 0.01f);
    }

    /// <summary>
    /// A seek to the landing's own tick restores the walk's snapshot and runs no frame: held with other gates it draws what
    /// a real frame at that tick with them would, from the fog before the walk's render. The landing tick resends the one
    /// millionth along +X, so before that render the sky's direction is the wire's, red near 0.55, and after it 1. The other
    /// gates call no world fog, so with them the world fog is null where the walk's own gates drew it.
    /// </summary>
    [Test]
    public void Seek_ToTheLandingsTickWithOtherGates_DrawsAsARealFrameWithThem()
    {
        const int landingTick = 17;
        ViewGates other = Drawn with { WorldFogCalls = 0 };
        using DemoPlayback playback = LandedFromTheWalk(Drawn, landingTick);
        using DemoHost real = Host(SkyDemo(landingTick));
        Play(real, landingTick, gates: tick => tick == landingTick ? other : Drawn);

        playback.Seek(landingTick, playback.Host.IntervalPerTick, other).ShouldBeTrue();

        (playback.Host.PlaybackTick, playback.RecordedFrames).ShouldBe((landingTick, 2));
        real.SkyFog.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        real.WorldFog.ShouldBeNull();
        (playback.Host.SkyFog, playback.Host.WorldFog, playback.Host.ClearFogColor).ShouldBe((real.SkyFog, real.WorldFog, real.ClearFogColor));
    }

    /// <summary>
    /// A frame run and not rendered has nothing written back: held, it draws from the state it ran to, as its own render
    /// would, not the frame before's. The one millionth along +X: tick 1's render normalises it once, so tick 2's draws 1.
    /// </summary>
    [Test]
    public void RenderHeld_AfterAFrameRunWithoutARender_DrawsFromThatFrame()
    {
        Controller blending = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        byte[] demo = Demo([blending], ControllerA, null, sky: blending);
        using DemoHost held = Host(demo);
        using DemoHost real = Host(demo);
        Play(held, 1);
        Play(real, 2);

        held.RunFrame(held.IntervalPerTick);
        held.RenderHeld(Drawn);

        (held.PlaybackTick, real.PlaybackTick).ShouldBe((2, 2));
        held.SkyFog.ShouldNotBeNull().Red.ShouldBe(1f, 0.01f);
        (held.SkyFog, held.WorldFog, held.ClearFogColor).ShouldBe((real.SkyFog, real.WorldFog, real.ClearFogColor));
    }

    /// <summary>
    /// A playback whose walk ran to `dem_stop`, then a seek through <paramref name="gates"/> to tick 18, more than a quarter
    /// second from the host and so landed from the walk,
    /// played to with frames of two ticks so that one frame reaches it, before `dem_stop` at tick 20.
    /// </summary>
    /// <param name="gates">The seek's gates.</param>
    /// <param name="resendAt">A tick whose delta resends the sky's direction, or null.</param>
    private static DemoPlayback LandedFromTheWalk(ViewGates gates, int? resendAt = null)
    {
        DemoPlayback playback = new(
            SkyDemo(resendAt), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false), snapshotSeconds: 0d);
        while (playback.WalkFrame())
        {
            // The walk plays to `dem_stop`.
        }

        playback.Seek(18, 2 * playback.Host.IntervalPerTick, gates).ShouldBeTrue();
        playback.Host.PlaybackTick.ShouldBe(18);
        playback.RecordedFrames.ShouldBe(2, "the opening frame and one landing frame");
        return playback;
    }

    /// <summary>
    /// A synced demo whose sky blends the one millionth along +X, resent by a delta at <paramref name="resendAt"/> if any.
    /// </summary>
    private static List<DemoCommand> SkyDemo(int? resendAt)
    {
        Controller sky = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        return SyntheticDemo.Synced(Demo([A], ControllerA, resendAt is { } tick ? (tick, ControllerA) : null, sky: sky, resendSky: resendAt is not null));
    }

    /// <summary>
    /// `PreRender3dSkyboxWorld` (`viewrender.cpp:4843-4863`) returns NULL when the 3D sky is not visible (and `r_3dsky` is
    /// not 2), so `CSkyboxView::Setup` adds no view (`:4964-4973`) and `Enable3dSkyboxFog` (`:4894`) does not run: no sky
    /// fog, and the held direction is not normalised, so the first visible frame normalises it once, a factor near 0.55.
    /// </summary>
    [Test]
    public void RenderView_TheSkyNotVisible_DrawsNoSkyFogAndLeavesTheHeldDirection()
    {
        Controller sky = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        using DemoHost host = Host(Demo([A], ControllerA, null, sky: sky));

        SceneFog? hidden = Play(host, 1, static played => played.SkyFog, static _ => Drawn with { Skybox3dVisible = false })[1];
        SceneFog? shown = Play(host, 2, static played => played.SkyFog)[2];

        hidden.ShouldBeNull();
        shown.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
    }

    /// <summary>
    /// `m_skybox3d.area == 255` (`viewrender.cpp:4859-4860`) is a map with no 3D sky: as not visible, whatever the
    /// presenter answers. A delta at tick 2 sends area 8, and that frame is the first to normalise.
    /// </summary>
    [Test]
    public void RenderView_SkyArea255_DrawsNoSkyFogAndLeavesTheHeldDirection()
    {
        Controller sky = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        using DemoHost host = Host(Demo([A], ControllerA, (2, ControllerA), sky: sky, skyArea: (255, 8)));

        Dictionary<int, SceneFog?> drawn = Play(host, 2, static played => played.SkyFog);

        drawn[1].ShouldBeNull();
        drawn[2].ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
    }

    /// <summary>
    /// The resend is the wire's write (`RecvPropVector`, `c_baseplayer.cpp:193`), not a render step: a delta carrying the
    /// direction on a frame whose sky is not drawn still replaces the held, already normalised one, so the next drawn frame
    /// normalises the wire's once, a factor near 0.55, not the held a second time, 1.
    /// </summary>
    [Test]
    public void RunFrame_AResendOnAFrameWithoutTheSky_ReplacesTheHeldDirection()
    {
        Controller sky = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        using DemoHost host = Host(Demo([A], ControllerA, (2, ControllerA), sky: sky, resendSky: true));

        Dictionary<int, SceneFog?> drawn = Play(host, 3, static played => played.SkyFog, static tick => tick == 2 ? Drawn with { Skybox3dVisible = false } : Drawn);

        drawn[1].ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        drawn[2].ShouldBeNull();
        drawn[3].ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
    }

    /// <summary>
    /// `DrawMonitors` (`viewrender.cpp:3240-3293`) walks the list newest-constructed first and skips a camera that is
    /// inactive or dormant (`:3276-3277`): of four cameras entered 200 to 203, 202 is inactive, so the first frame draws
    /// 203, 201 and 200, and once 203 leaves the PVS at tick 2 only 201 then 200.
    ///
    /// An unfogged camera draws through `EnableWorldFog` on the player's own fog, whose blend normalises his `dirPrimary`
    /// in place (`:1562-1564`) with nothing to restore it; a fogged one saves that already normalised copy, draws and
    /// restores it (`:3191`, `:3232`); the main view normalises it again. A direction of one millionth along +X makes the
    /// count visible on any processor: the first normalise meets `VectorNormalize`'s added `1.0e-10f` and gives about
    /// 0.0995, a blend factor of about 0.55, and the second gives 1, a factor of 1. So on the first frame 203 draws red near
    /// 0.55, while 201, the fogged 200 (the camera's red 0, green 100, blue 200 against black) and the world draw at a
    /// factor of 1 only because 203's write-back persisted. Each is also predicted exactly by the same calls on
    /// <see cref="PlayerFog"/>.
    /// </summary>
    [Test]
    public void RunFrame_FourPointCameras_DrawTheActiveAwakeOnesNewestFirstThroughThePlayersFog()
    {
        Controller blending = A with { Colour = 255, Blend = 1, Direction = (0.000001f, 0f, 0f) };
        using DemoHost host = Host(Demo([blending], ControllerA, null, cameras:
        [
            new Camera(200, FogOn: 1), new Camera(201, FogOn: 0), new Camera(202, FogOn: 1, Active: 0),
            new Camera(203, FogOn: 0, Leaves: true),
        ]));
        PlayerFog predicted = Fogged(Plain with { Blend = true, ColorPrimary = 255u, ColorSecondary = 0u, DirPrimary = (0.000001f, 0f, 0f) });
        SceneFog? first = predicted.World(10f, (0f, 0f));
        SceneFog? second = predicted.World(10f, (0f, 0f));
        SceneFog fogged = predicted.Monitor(CameraFog with { ColorPrimary = Azure }, 10f, (0f, 0f));
        SceneFog? world = predicted.World(10f, (0f, 0f));

        Play(host, 1);

        IReadOnlyList<ScenePointCamera> monitors = host.MonitorsDrawn;
        monitors.Count.ShouldBe(3);
        ((monitors[0].EntityIndex, monitors[0].DrawnFog), (monitors[1].EntityIndex, monitors[1].DrawnFog), (monitors[2].EntityIndex, monitors[2].DrawnFog), host.WorldFog)
            .ShouldBe(((203, first), (201, second), (200, (SceneFog?)fogged), world));
        monitors[0].DrawnFog.ShouldNotBeNull().Red.ShouldBe(0.55f, 0.01f);
        ShouldMatch(monitors[1].DrawnFog, Fog(100f, 1100f, 255, 0, 0));
        ShouldMatch(monitors[2].DrawnFog, Fog(50f, 500f, 0, 100, 200));
        ShouldMatch(host.WorldFog, Fog(100f, 1100f, 255, 0, 0));

        Play(host, 3);

        ((host.MonitorsDrawn[0].EntityIndex, host.MonitorsDrawn[0].HasDrawnFog), (host.MonitorsDrawn[1].EntityIndex, host.MonitorsDrawn[1].HasDrawnFog), host.MonitorsDrawn.Count)
            .ShouldBe(((201, true), (200, true), 2));
    }

    /// <summary>
    /// With no local player `DrawOneMonitor` returns false for a fogged camera before drawing anything (`viewrender.cpp:3183-3186`),
    /// so it is not drawn; an unfogged one is, and `EnableWorldFog` with no player draws no fog (`:4713-4734`, `GetFogEnable`).
    /// </summary>
    [Test]
    public void RunFrame_NoLocalPlayer_DrawsOnlyTheUnfoggedCameraWithNoFog()
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, cameras: [new Camera(200, FogOn: 0), new Camera(201, FogOn: 1)], withPlayer: false));

        Play(host, 3);

        ScenePointCamera drawn = host.MonitorsDrawn.ShouldHaveSingleItem();
        (drawn.EntityIndex, drawn.HasDrawnFog, drawn.DrawnFog).ShouldBe((200, true, (SceneFog?)null));
    }

    /// <summary>
    /// `DrawOneMonitor` copies the camera's `maxdensity` and `radial` over the player's (`viewrender.cpp:3198-3199`): the
    /// camera's 0.5 and radial on, the player's 0 and off.
    /// </summary>
    [Test]
    public void RunFrame_AFoggedCameraWithItsOwnDensityAndRadial_DrawsTheMonitorWithBoth()
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, cameras: [new Camera(200, FogOn: 1, MaxDensity: 0.5f, Radial: 1)]));

        Play(host, 3);

        SceneFog drawn = host.MonitorsDrawn.ShouldHaveSingleItem().DrawnFog.ShouldNotBeNull();
        SceneFog own = host.WorldFog.ShouldNotBeNull();
        (drawn.MaxDensity, drawn.Radial, own.MaxDensity, own.Radial).ShouldBe((0.5f, true, 0f, false));
    }

    /// <summary>A camera's fog fields as <see cref="EntityState.PointCameraFog"/> reads them: red 200, green 100, blue 0, 50 to 500.</summary>
    private static readonly FogParams CameraFog = new(
        default, Amber, 0u, 0u, 0u, 50f, 500f, 500f, 0f, 0f, 0f, 0f, 0f, Enable: true, Blend: false, Radial: false);

    /// <summary>
    /// A `point_camera`, its fog red 0, green 100, blue 200 from 50 to 500 when on; <paramref name="Leaves"/> leaves the PVS
    /// at tick 2, which makes it dormant.
    /// </summary>
    private sealed record Camera(int Index, int FogOn, int Active = 1, bool Leaves = false, float MaxDensity = 0f, int Radial = 0);

    /// <summary>The controller's fog with no blend, red 200, green 100, blue 0, from 100 to 1100.</summary>
    private static readonly FogParams Plain = new(
        default, Amber, 0u, 0u, 0u, 100f, 1100f, 0f, 0f, 0f, 0f, 0f, 0f, Enable: true, Blend: false, Radial: false);

    private static IEnumerable<TestCaseData> Changes()
    {
        yield return new TestCaseData(Plain with { DirPrimary = (0.009f, 0f, 0f) }, false).SetArgDisplayNames("dirPrimary.x 0.009");
        yield return new TestCaseData(Plain with { DirPrimary = (0f, 0.011f, 0f) }, true).SetArgDisplayNames("dirPrimary.y 0.011");
        yield return new TestCaseData(Plain with { DirPrimary = (0f, 0f, -0.011f) }, true).SetArgDisplayNames("dirPrimary.z -0.011");

        // `VectorsAreEqual` (`vector.h:1303-1310`) asks x and y `> tolerance` and z `<= tolerance`, so NaN compares equal in
        // x and y and unequal in z.
        yield return new TestCaseData(Plain with { DirPrimary = (float.NaN, 0f, 0f) }, false).SetArgDisplayNames("dirPrimary.x NaN");
        yield return new TestCaseData(Plain with { DirPrimary = (0f, float.NaN, 0f) }, false).SetArgDisplayNames("dirPrimary.y NaN");
        yield return new TestCaseData(Plain with { DirPrimary = (0f, 0f, float.NaN) }, true).SetArgDisplayNames("dirPrimary.z NaN");
        yield return new TestCaseData(Plain with { ColorPrimary = Azure }, true).SetArgDisplayNames("colorPrimary");
        yield return new TestCaseData(Plain with { ColorSecondary = 1u }, true).SetArgDisplayNames("colorSecondary");
        yield return new TestCaseData(Plain with { ColorPrimaryLerpTo = 1u }, true).SetArgDisplayNames("colorPrimaryLerpTo");
        yield return new TestCaseData(Plain with { ColorSecondaryLerpTo = 1u }, true).SetArgDisplayNames("colorSecondaryLerpTo");
        yield return new TestCaseData(Plain with { Start = 101f }, true).SetArgDisplayNames("start");
        yield return new TestCaseData(Plain with { End = 1101f }, true).SetArgDisplayNames("end");
        yield return new TestCaseData(Plain with { FarZ = 1f }, true).SetArgDisplayNames("farz");
        yield return new TestCaseData(Plain with { MaxDensity = 1f }, true).SetArgDisplayNames("maxdensity");
        yield return new TestCaseData(Plain with { StartLerpTo = 1f }, true).SetArgDisplayNames("startLerpTo");
        yield return new TestCaseData(Plain with { EndLerpTo = 1f }, true).SetArgDisplayNames("endLerpTo");
        yield return new TestCaseData(Plain with { LerpTime = 1f }, true).SetArgDisplayNames("lerptime");
        yield return new TestCaseData(Plain with { Duration = 1f }, true).SetArgDisplayNames("duration");
        yield return new TestCaseData(Plain with { Enable = false }, true).SetArgDisplayNames("enable");
        yield return new TestCaseData(Plain with { Blend = true }, true).SetArgDisplayNames("blend");
        yield return new TestCaseData(Plain with { Radial = true }, true).SetArgDisplayNames("radial");
        yield return new TestCaseData(Plain, false).SetArgDisplayNames("nothing");
    }

    /// <summary>A player created under controller A at curtime 10, run one frame.</summary>
    private static PlayerFog Fogged(FogParams controller)
    {
        PlayerFog fog = new();
        fog.DataChanged(ControllerA, controller, created: true, 10f);
        fog.Update(ControllerA, controller, 10f);
        return fog;
    }

    /// <summary>
    /// A drawn fog whose colour is the engine's `VectorScale( pColor, 1.0f / 255.0f )` (`viewrender.cpp:1581`) of whole
    /// bytes, given as each product's float bits rather than by repeating the multiply.
    /// </summary>
    private static SceneFog Fog(float start, float end, int red, int green, int blue) =>
        new(start, end, Scaled(red), Scaled(green), Scaled(blue), 0f);

    /// <summary>`byte * (1.0f / 255.0f)` as float bits; a division misses 50, 100, 125 and 200 by an ulp.</summary>
    private static float Scaled(int value) => BitConverter.Int32BitsToSingle(value switch
    {
        0 => 0,
        50 => 0x3E48C8CA,
        75 => 0x3E969697,
        100 => 0x3EC8C8CA,
        125 => 0x3EFAFAFC,
        150 => 0x3F169697,
        200 => 0x3F48C8CA,
        255 => 0x3F800000,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "no literal for this byte"),
    });

    /// <summary>
    /// A blended fog against its prediction: the distances exact, each colour channel within a millionth. The blend runs
    /// through `VectorNormalize`'s reciprocal-root estimate, which leaves a unit direction a few parts in a hundred million
    /// off; one byte of colour is 0.0039, so the tolerance still tells every byte apart.
    /// </summary>
    private static void ShouldMatch(SceneFog? actual, SceneFog expected)
    {
        actual.HasValue.ShouldBeTrue();
        SceneFog drawn = actual.GetValueOrDefault();
        (drawn.Start, drawn.End, drawn.MaxDensity, drawn.Radial).ShouldBe((expected.Start, expected.End, expected.MaxDensity, expected.Radial));
        drawn.Red.ShouldBe(expected.Red, 0.000001f);
        drawn.Green.ShouldBe(expected.Green, 0.000001f);
        drawn.Blue.ShouldBe(expected.Blue, 0.000001f);
    }

    /// <summary>A drawn frame: not frozen, `cl_drawmonitors 1`, the 3D sky visible, the world fog drawn.</summary>
    private static readonly ViewGates Drawn = ViewGates.Drawn;

    /// <summary>
    /// The drawn world fog, or what <paramref name="read"/> answers, of each frame, by its playback tick: each frame run and
    /// then rendered through <paramref name="gates"/> at its tick, <see cref="Drawn"/> by default.
    /// </summary>
    private static Dictionary<int, SceneFog?> Play(
        DemoHost host, int lastTick, Func<DemoHost, SceneFog?>? read = null, Func<int, ViewGates>? gates = null)
    {
        Dictionary<int, SceneFog?> drawn = [];
        while (!host.Stopped && host.PlaybackTick < lastTick)
        {
            // The host's own interval, so the frame before `svc_ServerInfo` leaves no remainder.
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(gates is null ? Drawn : gates(host.PlaybackTick));
            drawn[host.PlaybackTick] = read is null ? host.WorldFog : read(host);
        }

        return drawn;
    }

    private static DemoHost Host(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        return Host([.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])]);
    }

    private static DemoHost Host(List<DemoCommand> commands)
    {
        return new DemoHost(
            commands,
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false));
    }

    /// <summary>
    /// A point-of-view demo whose player (entity 1, the local player) enters at tick 1 naming <paramref name="first"/>
    /// beside <paramref name="controllers"/>, optionally names another on a delta, and optionally carries an
    /// `m_skybox3d.fog` written as a controller's, which the change's delta can carry again; the player can be left out.
    /// <paramref name="skyArea"/> sends `m_skybox3d.area` on the enter and again on the change's delta; unsent it reads 0.
    /// <paramref name="recreated"/> sends the change as a new player, an enter with the next serial.
    /// </summary>
    private static byte[] Demo(
        Controller[] controllers, int? first, (int Tick, int Index)? change, Controller? sky = null, Camera[]? cameras = null,
        bool resendSky = false, bool withPlayer = true, (int Entered, int Changed)? skyArea = null, bool recreated = false)
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_FogController", NeedsDecoder: true,
                [
                    Int("m_fog.enable", 1), Int("m_fog.blend", 1), Int("m_fog.radial", 1),
                    new SendProperty(SendPropType.Vector, "m_fog.dirPrimary", NoScaleFlag, string.Empty, 0f, 0f, 0, 0),
                    Int("m_fog.colorPrimary", 32), Int("m_fog.colorSecondary", 32),
                    NoScale("m_fog.start"), NoScale("m_fog.end"), NoScale("m_fog.farz"), NoScale("m_fog.maxdensity"),
                    Int("m_fog.colorPrimaryLerpTo", 32), Int("m_fog.colorSecondaryLerpTo", 32),
                    NoScale("m_fog.startLerpTo"), NoScale("m_fog.endLerpTo"), NoScale("m_fog.lerptime"),
                    NoScale("m_fog.duration"),
                ]),
                new SendTable("DT_Local", NeedsDecoder: true,
                [
                    Int("m_PlayerFog.m_hCtrl", 21), Int("m_skybox3d.area", 8),
                    Int("m_skybox3d.fog.enable", 1), Int("m_skybox3d.fog.blend", 1),
                    new SendProperty(SendPropType.Vector, "m_skybox3d.fog.dirPrimary", NoScaleFlag, string.Empty, 0f, 0f, 0, 0),
                    Int("m_skybox3d.fog.colorPrimary", 32), Int("m_skybox3d.fog.colorSecondary", 32),
                    NoScale("m_skybox3d.fog.start"), NoScale("m_skybox3d.fog.end"), NoScale("m_skybox3d.fog.maxdensity"),
                ]),
                new SendTable("DT_TFPlayer", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.DataTable, "localdata", 0, "DT_Local", 0f, 0f, 0, 0),
                ]),
                new SendTable(PointCameraFeed.Table, NeedsDecoder: true,
                [
                    NoScale("m_FOV"), Int("m_bActive", 1), Int("m_bFogEnable", 1), Int("m_FogColor", 32),
                    NoScale("m_flFogStart"), NoScale("m_flFogEnd"), NoScale("m_flFogMaxDensity"), Int("m_bFogRadial", 1),
                ]),
            ],
            [
                new ServerClass(PlayerClass, "CTFPlayer", "DT_TFPlayer"),
                new ServerClass(ControllerClass, "CFogController", "DT_FogController"),
                new ServerClass(CameraClass, PointCameraFeed.ClassName, PointCameraFeed.Table),
            ]);

        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> player = decoder.FlattenedFor(PlayerClass);
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ControllerClass);
        IReadOnlyList<FlatProperty> lens = decoder.FlattenedFor(CameraClass);

        List<DecodedProperty> local = [Handle(player, first)];
        if (skyArea is { } areas)
        {
            local.Add(Property(player, "m_skybox3d.area", PropertyValue.FromInt(areas.Entered)));
        }

        if (sky is not null)
        {
            local.AddRange(
            [
                Property(player, "m_skybox3d.fog.enable", PropertyValue.FromInt(sky.Enable)),
                Property(player, "m_skybox3d.fog.blend", PropertyValue.FromInt(sky.Blend)),
                Property(player, "m_skybox3d.fog.dirPrimary", PropertyValue.FromVector(sky.Direction.X, sky.Direction.Y, sky.Direction.Z)),
                Property(player, "m_skybox3d.fog.colorPrimary", PropertyValue.FromInt(sky.Colour)),
                Property(player, "m_skybox3d.fog.colorSecondary", PropertyValue.FromInt(sky.Secondary)),
                Property(player, "m_skybox3d.fog.start", PropertyValue.FromFloat(sky.Start)),
                Property(player, "m_skybox3d.fog.end", PropertyValue.FromFloat(sky.End)),
                Property(player, "m_skybox3d.fog.maxdensity", PropertyValue.FromFloat(0f)),
            ]);
        }

        List<DecodedEntity> entered = withPlayer ? [new(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Enter, local)] : [];
        foreach (Controller controller in controllers)
        {
            entered.Add(new DecodedEntity(controller.Index, ControllerClass, Serial, EntityUpdateType.Enter,
            [
                Property(flat, "m_fog.enable", PropertyValue.FromInt(controller.Enable)),
                Property(flat, "m_fog.blend", PropertyValue.FromInt(controller.Blend)),
                Property(flat, "m_fog.dirPrimary", PropertyValue.FromVector(controller.Direction.X, controller.Direction.Y, controller.Direction.Z)),
                Property(flat, "m_fog.colorPrimary", PropertyValue.FromInt(controller.Colour)),
                Property(flat, "m_fog.colorSecondary", PropertyValue.FromInt(controller.Secondary)),
                Property(flat, "m_fog.start", PropertyValue.FromFloat(controller.Start)),
                Property(flat, "m_fog.end", PropertyValue.FromFloat(controller.End)),
                Property(flat, "m_fog.maxdensity", PropertyValue.FromFloat(0f)),
                Property(flat, "m_fog.farz", PropertyValue.FromFloat(controller.FarZ)),
                Property(flat, "m_fog.colorPrimaryLerpTo", PropertyValue.FromInt(controller.ColourLerpTo)),
                Property(flat, "m_fog.startLerpTo", PropertyValue.FromFloat(controller.StartLerpTo)),
                Property(flat, "m_fog.endLerpTo", PropertyValue.FromFloat(controller.EndLerpTo)),
                Property(flat, "m_fog.lerptime", PropertyValue.FromFloat(controller.LerpTime)),
                Property(flat, "m_fog.duration", PropertyValue.FromFloat(controller.Duration)),
            ]));
        }

        foreach (Camera camera in cameras ?? [])
        {
            entered.Add(new DecodedEntity(camera.Index, CameraClass, Serial, EntityUpdateType.Enter,
            [
                Property(lens, "m_FOV", PropertyValue.FromFloat(90f)),
                Property(lens, "m_bActive", PropertyValue.FromInt(camera.Active)),
                Property(lens, "m_bFogEnable", PropertyValue.FromInt(camera.FogOn)),
                Property(lens, "m_FogColor", PropertyValue.FromInt(Azure)),
                Property(lens, "m_flFogStart", PropertyValue.FromFloat(50f)),
                Property(lens, "m_flFogEnd", PropertyValue.FromFloat(500f)),
                Property(lens, "m_flFogMaxDensity", PropertyValue.FromFloat(camera.MaxDensity)),
                Property(lens, "m_bFogRadial", PropertyValue.FromInt(camera.Radial)),
            ]));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticPlayer.ServerInfo(Interval, sourceTv: false)),
            SyntheticDemo.DataTables(schema),
            Entities(decoder, 1, null, entered, new NetTickMessage(640, 0, 0)),
        ];

        int last = 1;
        List<DecodedEntity> leaving = [];
        foreach (Camera camera in cameras ?? [])
        {
            if (camera.Leaves)
            {
                leaving.Add(new DecodedEntity(camera.Index, CameraClass, Serial, EntityUpdateType.Leave, []));
            }
        }

        if (leaving.Count > 0)
        {
            commands.Add(Entities(decoder, 2, last, leaving));
            last = 2;
        }

        if (change is { } changed)
        {
            List<DecodedProperty> delta = [Handle(player, changed.Index)];
            if (skyArea is { } later)
            {
                delta.Add(Property(player, "m_skybox3d.area", PropertyValue.FromInt(later.Changed)));
            }

            if (resendSky && sky is not null)
            {
                delta.Add(Property(player, "m_skybox3d.fog.dirPrimary", PropertyValue.FromVector(sky.Direction.X, sky.Direction.Y, sky.Direction.Z)));
            }

            commands.Add(Entities(
                decoder, changed.Tick, last,
                [recreated
                    ? new DecodedEntity(PlayerIndex, PlayerClass, Serial + 1, EntityUpdateType.Enter, delta)
                    : new DecodedEntity(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Delta, delta)]));
        }

        // A last packet past every tick read, so `dem_stop` comes after them.
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 20));
        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    private static DemoCommand Entities(
        EntityDecoder decoder, int tick, int? deltaFrom, List<DecodedEntity> entities, params INetMessage[] before)
    {
        byte[] body = decoder.EncodeEntities(entities, [], isDelta: deltaFrom is not null, 0, out int bits);
        return SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            tick,
            [
                .. before,
                new PacketEntitiesMessage(
                    MaxEntries: 256,
                    IsDelta: deltaFrom is not null,
                    DeltaFromTick: deltaFrom,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body),
            ]);
    }

    /// <summary>`m_PlayerFog.m_hCtrl`: the slot in the low eleven bits, the serial above; none sends the invalid value.</summary>
    private static DecodedProperty Handle(IReadOnlyList<FlatProperty> player, int? index) =>
        Property(player, "m_PlayerFog.m_hCtrl", PropertyValue.FromInt(index is { } slot ? slot | (Serial << EdictBits) : (1 << 21) - 1));

    private static SendProperty Int(string name, int bits) =>
        new(SendPropType.Int, name, Unsigned, string.Empty, 0f, 0f, bits, 0);

    private static SendProperty NoScale(string name) => new(SendPropType.Float, name, NoScaleFlag, string.Empty, 0f, 0f, 0, 0);

    private static DecodedProperty Property(IReadOnlyList<FlatProperty> flat, string name, PropertyValue value)
    {
        for (int index = 0; index < flat.Count; index++)
        {
            if (string.Equals(flat[index].Property.Name, name, StringComparison.Ordinal))
            {
                return new DecodedProperty(index, flat[index], value);
            }
        }

        throw new InvalidOperationException($"the fixture schema declares no {name}");
    }
}
