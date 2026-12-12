using System;
using System.Collections.Generic;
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
/// is ahead of `curtime` (`GetFogColorTransition`, `GetFogStart`, `GetFogEnd`, `viewrender.cpp:1503-1631`).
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
        (float X, float Y, float Z) Direction = default);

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
    /// `fogparams_t::operator !=` (`baseplayer_shared.cpp:2075-2096`): `dirPrimary` within 0.01 a component is the same, any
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
    /// `Enable3dSkyboxFog` draws the player's own `m_skybox3d.fog`, blended as the world's is (`GetSkyboxFogColor`,
    /// `viewrender.cpp:1729-1787`): a direction of (-2, 0, 0) normalised against the +X forward is the secondary colour.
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
    /// `EnableWorldFog` sets linear fog whenever `enable` is on (`viewrender.cpp:4718-4729`), whatever the range: an end at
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
    /// (`viewrender.cpp:1503-1631`): with his lerp half done (lerp time 10.0625, duration 0.125, at 10) the camera's red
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
    /// `DrawOneMonitor` restores `*pFogParams = oldFogParams` after the draw (`viewrender.cpp:3226-3233`), so the blend's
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
    /// packet carries it, changed or not, starts again from the wire's. (3, 4, 0) normalised once and twice differs in the
    /// last bit of red at yaw 0 (0x3F4CCCCE and 0x3F4CCCCD on the machine this was written on); the third reading is that
    /// control, since `rsqrtss` is the processor's own estimate.
    /// </summary>
    [Test]
    public void Sky_ASecondFrameWithAndWithoutAResend_NormalisesTheHeldOrTheReceivedDirection()
    {
        FogParams sky = Plain with { Blend = true, ColorPrimary = 255u, ColorSecondary = 0u, DirPrimary = (3f, 4f, 0f) };
        PlayerFog held = new();
        SceneFog? first = held.Sky(sky, resent: true, (0f, 0f));
        PlayerFog resent = new();
        resent.Sky(sky, resent: true, (0f, 0f));
        SceneFog? twice = new PlayerFog().Sky(sky with { DirPrimary = VectorMath.Normalized(3f, 4f, 0f) }, resent: true, (0f, 0f));
        Assume.That(twice, Is.Not.EqualTo(first), "a second normalise changes nothing on this processor");

        (held.Sky(sky, resent: false, (0f, 0f)), resent.Sky(sky, resent: true, (0f, 0f))).ShouldBe((twice, first));
    }

    /// <summary>
    /// The host's monitors (`DrawMonitors`, `viewrender.cpp:3240-3287`): a fogged camera's is its own range and colour through
    /// the player's state, an unfogged one's the player's own world fog, and a camera not drawn has none.
    /// </summary>
    [Test]
    public void RunFrame_AFoggedAndAnUnfoggedPointCamera_GiveEachMonitorsFog()
    {
        using DemoHost host = Host(Demo([A], ControllerA, null, cameras: [new Camera(200, FogOn: 1), new Camera(201, FogOn: 0)]));

        Play(host, 3);

        (host.MonitorFog(200), host.MonitorFog(201), host.MonitorFog(202)).ShouldBe(
            (Fog(50f, 500f, 0, 100, 200), Fog(100f, 1100f, 200, 100, 0), (SceneFog?)null));
    }

    /// <summary>A camera's fog fields as <see cref="EntityState.PointCameraFog"/> reads them: red 200, green 100, blue 0, 50 to 500.</summary>
    private static readonly FogParams CameraFog = new(
        default, Amber, 0u, 0u, 0u, 50f, 500f, 500f, 0f, 0f, 0f, 0f, 0f, Enable: true, Blend: false, Radial: false);

    /// <summary>A `point_camera`, active, its fog red 0, green 100, blue 200 from 50 to 500 when on.</summary>
    private sealed record Camera(int Index, int FogOn);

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
    /// A drawn fog whose colour is the engine's `VectorScale( pColor, 1.0f / 255.0f )` (`viewrender.cpp:1577`) of whole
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

    /// <summary>The drawn fog of each frame, by its playback tick.</summary>
    private static Dictionary<int, SceneFog?> Play(DemoHost host, int lastTick)
    {
        Dictionary<int, SceneFog?> drawn = [];
        while (!host.Stopped && host.PlaybackTick < lastTick)
        {
            // The host's own interval, so the frame before `svc_ServerInfo` leaves no remainder.
            host.RunFrame(host.IntervalPerTick);
            drawn[host.PlaybackTick] = host.WorldFog;
        }

        return drawn;
    }

    private static DemoHost Host(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        return new DemoHost(
            commands,
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false));
    }

    /// <summary>
    /// A point-of-view demo whose player (entity 1, the local player) enters at tick 1 naming <paramref name="first"/>
    /// beside <paramref name="controllers"/>, optionally names another on a delta, and optionally carries an
    /// `m_skybox3d.fog` written as a controller's.
    /// </summary>
    private static byte[] Demo(
        Controller[] controllers, int? first, (int Tick, int Index)? change, Controller? sky = null, Camera[]? cameras = null)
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
                    Int("m_PlayerFog.m_hCtrl", 21),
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
                    NoScale("m_flFogStart"), NoScale("m_flFogEnd"), NoScale("m_flFogMaxDensity"),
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

        List<DecodedEntity> entered = [new(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Enter, local)];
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
                Property(lens, "m_bActive", PropertyValue.FromInt(1)),
                Property(lens, "m_bFogEnable", PropertyValue.FromInt(camera.FogOn)),
                Property(lens, "m_FogColor", PropertyValue.FromInt(Azure)),
                Property(lens, "m_flFogStart", PropertyValue.FromFloat(50f)),
                Property(lens, "m_flFogEnd", PropertyValue.FromFloat(500f)),
                Property(lens, "m_flFogMaxDensity", PropertyValue.FromFloat(0f)),
            ]));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticPlayer.ServerInfo(Interval, sourceTv: false)),
            SyntheticDemo.DataTables(schema),
            Entities(decoder, 1, null, entered, new NetTickMessage(640, 0, 0)),
        ];

        if (change is { } changed)
        {
            commands.Add(Entities(
                decoder, changed.Tick, 1,
                [new DecodedEntity(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Delta, [Handle(player, changed.Index)])]));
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
