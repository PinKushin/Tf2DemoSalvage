using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFMedicCallerPanel` (tf_hud_mediccallers.cpp), B1342. How long one stands is the client's list's (`ClientOwnEffectsConformanceTests`).</summary>
/// <remarks>
/// <code>
/// PerformLayout    each picture × RemapValClamped( distance squared, 0, 2000 squared, 1, 0.5 ), about the sign's middle   :75-172
/// OnTick           CallerBurning, CallerBleeding by his conditions; CallerHealth's alpha 255 × ( 1 - share ) + 75          :294-325
/// PaintBackground  off the screen, or within half a sign of its side → on a circle of YRES( 100 ), alpha 255, an arrow     :352-378
///                  on it → in sight: nothing; behind something: over him, alpha 92, no arrow                               :379-395
/// </code>
/// </remarks>
public sealed class TfMedicCallersConformanceTests
{
    private const int Medic = 1, Mate = 2;

    /// <summary>Half a sign, 56 by 48 at 640 by 480.</summary>
    private const int HalfWide = 28, HalfTall = 24;

    /// <summary>Everything within 100 units of the origin is on the screen: x to the right, z up. <c>w</c> is y, so that one behind is off it.</summary>
    private static readonly float[] WorldToScreen =
    [
        0.01f, 0f, 0f, 0f,
        0f, 0f, 0f, 0.01f,
        0f, 0.01f, 0f, 0f,
        0f, 0f, 0f, 0f,
    ];

    /// <summary>Looking along +Y from the origin: ahead is up the circle, to his right is right on it.</summary>
    [TestCase(1000f, 1f, 420, 240, 1, TestName = "OnTick_OneToTheRight_IsRightOnTheCircle")]
    [TestCase(-1000f, 1f, 220, 240, -1, TestName = "OnTick_OneToTheLeft_IsLeftOnTheCircle")]
    [TestCase(1f, -1000f, 320, 340, 1, TestName = "OnTick_OneBehind_IsUnderTheMiddle")]
    [TestCase(96f, 100f, 389, 167, 1, TestName = "OnTick_OneWithinHalfASignOfTheSide_IsOnTheCircle")]
    public void OnTick_OneOffTheScreen_IsOnTheCircleWithAnArrow(float x, float y, int middleX, int middleY, int arrow)
    {
        TfMedicCallerPanel sign = Shown(State(new Vector3(x, y, 0f), inSight: true));

        sign.Shown.ShouldBeTrue();
        ((float)(sign.X + HalfWide)).ShouldBe(middleX, 1.01f);
        ((float)(sign.Y + HalfTall)).ShouldBe(middleY, 1.01f);
        (sign.Arrow, Alpha(sign)).ShouldBe((arrow, 255f));
    }

    /// <summary>On the screen behind a wall it is over his head, seen through, with no arrow; the head 68 up and the bubble 18 above it.</summary>
    [Test]
    public void OnTick_OneBehindAWall_IsOverHisHead()
    {
        TfMedicCallerPanel sign = Shown(State(new Vector3(0f, 200f, 0f), inSight: false));

        // 86 up at 200 ahead: 0.43 of half the screen above its middle.
        (sign.Shown, sign.X, sign.Y, sign.Arrow, Alpha(sign)).ShouldBe((true, 320 - HalfWide, 136 - HalfTall, 0, 92f));
    }

    /// <summary>`m_vecOffset` is his head's place as he called and 18 above, and moves with his feet alone.</summary>
    [Test]
    public void OnTick_OneWhoseHeadIsKnown_IsOverItAsItWas()
    {
        Vector3 head = new(20f, 200f, 60f);
        HudState state = State(new Vector3(0f, 200f, 0f), inSight: false) with { HeadOf = _ => head };
        HudViewport viewport = Viewport();
        viewport.SetState(state);
        TfMedicCallers signs = new(viewport);
        signs.Update([new MedicCaller(Mate, 15f)]);
        TfMedicCallerPanel sign = signs.Panels.ShouldHaveSingleItem();

        // 20 right and 78 up at 200 ahead.
        (sign.X, sign.Y).ShouldBe((352 - HalfWide, 146 - HalfTall));

        head = new Vector3(-20f, 200f, 10f);
        sign.OnTick();
        (sign.X, sign.Y).ShouldBe((352 - HalfWide, 146 - HalfTall));
    }

    [Test]
    public void OnTick_OneInSight_ShowsNothing()
    {
        TfMedicCallerPanel sign = Shown(State(new Vector3(0f, 200f, 0f), inSight: true));

        (sign.Shown, Alpha(sign)).ShouldBe((false, 0f));
        Painted(sign).Calls.ShouldBeEmpty();
    }

    /// <summary>One whose packets have stopped is nowhere to point at (:339).</summary>
    [Test]
    public void OnTick_ADormantOne_ShowsNothing()
    {
        HudState state = State(new Vector3(1000f, 1f, 0f), inSight: true);
        Shown(state).Shown.ShouldBeTrue("the control");

        Shown(state with { Players = [.. state.Players!.Where(static player => player.EntityIndex != Mate)] }).Shown.ShouldBeFalse();
    }

    /// <summary>The picture of his hurt is the plainer the less he has, never quite away.</summary>
    [TestCase(200, 75)]
    [TestCase(100, 202)]
    [TestCase(20, 255)]
    public void OnTick_ByHisHealth_TintsTheSign(int health, int alpha)
    {
        TfMedicCallerPanel sign = Shown(State(new Vector3(1000f, 1f, 0f), inSight: true, health));

        Alpha(sign.FindChildByName("CallerHealth")!).ShouldBe(alpha);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void OnTick_OneWhoBurnsOrBleeds_SaysSo(bool burns, bool bleeds)
    {
        PlayerConditions conditions = new() { Cond = (burns ? 1 << PlayerConditions.Burning : 0) | (bleeds ? 1 << PlayerConditions.Bleeding : 0) };
        TfMedicCallerPanel sign = Shown(State(new Vector3(1000f, 1f, 0f), inSight: true, conditions: conditions));

        (sign.FindChildByName("CallerBurning")!.Visible, sign.FindChildByName("CallerBleeding")!.Visible).ShouldBe((burns, bleeds));
        sign.FindChildByName("CallerBG")!.Visible.ShouldBeTrue();
        sign.FindChildByName("CallerAuto")!.Visible.ShouldBeFalse("whatever its file says");
    }

    /// <summary>The sign of one who is hurt and did not call is a picture of its own, and says nothing of how he is (:79-105, :294-325, B1372).</summary>
    [Test]
    public void OnTick_AnAutomaticCaller_HasItsOwnPictureAlone()
    {
        PlayerConditions conditions = new() { Cond = (1 << PlayerConditions.Burning) | (1 << PlayerConditions.Bleeding) };
        TfMedicCallerPanel sign = Shown(State(new Vector3(1000f, 1f, 0f), inSight: true, conditions: conditions), auto: true);

        string.Join(' ', new[] { "CallerAuto", "CallerBG", "CallerBurning", "CallerBleeding", "CallerHealth" }.Where(name => sign.FindChildByName(name)!.Visible))
            .ShouldBe("CallerAuto");
        sign.Shown.ShouldBeTrue();
    }

    /// <summary>Half as large at 2000 units and past it, about the middle of the sign.</summary>
    [TestCase(0f, 30)]
    [TestCase(0.5f, 29, Description = "whole pixels, cut")]
    [TestCase(1414.2136f, 22)]
    [TestCase(5000f, 15)]
    public void PerformLayout_ByHowFarHeIs_IsSmaller(float away, int side)
    {
        VguiPanel picture = Shown(State(new Vector3(away, 0f, 0f), inSight: true)).FindChildByName("CallerBG")!;

        (picture.Wide, picture.Tall).ShouldBe((side, side));
        (picture.X, picture.Y).ShouldBe(((56 - side) / 2, (48 - side) / 2));
    }

    /// <summary>Its arrow is a picture that points right, turned about for one to the left (:415-432).</summary>
    [TestCase(1000f, "40 12 56 36 uv 0 0 1 1")]
    [TestCase(-1000f, "0 12 16 36 uv 1 0 0 1")]
    public void Paint_OneOffTheScreen_DrawsTheArrowAtHisSide(float x, string arrow)
    {
        TextRecorder surface = Painted(Shown(State(new Vector3(x, 1f, 0f), inSight: true)));

        surface.Calls.ShouldContain("texture HUD/medic_arrow");
        surface.SubRects.ShouldBe([arrow]);
    }

    /// <summary>The signs are the client's: one it holds no more goes, one it holds again at a seek back is back.</summary>
    [Test]
    public void Update_ByWhatTheClientHolds_KeepsThoseSigns()
    {
        HudViewport viewport = Viewport();
        viewport.SetState(State(new Vector3(1000f, 1f, 0f), inSight: true));
        TfMedicCallers signs = new(viewport);
        MedicCaller first = new(Mate, 5f), second = new(Mate, 7f);

        signs.Update([first, second]);
        TfMedicCallerPanel kept = signs.Panels[1];
        signs.Panels.Select(static panel => panel.Sign).ShouldBe([first, second]);

        signs.Update([second]);
        signs.Panels.ShouldHaveSingleItem().ShouldBeSameAs(kept);
        viewport.Children.OfType<TfMedicCallerPanel>().ShouldHaveSingleItem();

        signs.Update([first, second]);
        signs.Panels.Select(static panel => panel.Sign).ShouldBe([first, second], ignoreOrder: true);

        signs.Update([]);
        signs.Panels.ShouldBeEmpty();
        viewport.Children.OfType<TfMedicCallerPanel>().ShouldBeEmpty();
    }

    private static HudState State(Vector3 his, bool inSight, int health = 200, PlayerConditions conditions = default) =>
        new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 150, Alive: true, CurTime: 10f, Team: 2, LocalIndex: Medic, PlayerClass: 5,
            View: new FreeCamera { Angles = (0f, 90f, 0f) }, WorldToScreen: WorldToScreen,
            Players:
            [
                new(Medic, 0f, 0f, 0f, 2, 150, 5),
                new(Mate, his.X, his.Y, his.Z, 2, health, 3) { EntityHealth = health, MaxHealth = 200, ViewOffsetZ = 68f, Conditions = conditions },
            ])
        {
            PlaceOf = index => new HudEntityPlace(index == Mate ? his : default, index == Mate ? his : default, 1f, FeignDeathReady: false),
            NothingOpaqueTo = _ => inSight,
        };

    private static TfMedicCallerPanel Shown(HudState state, bool auto = false)
    {
        HudViewport viewport = Viewport();
        viewport.SetState(state);
        TfMedicCallers signs = new(viewport);
        signs.Update([new MedicCaller(Mate, 15f, auto)]);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        TfMedicCallerPanel sign = signs.Panels.ShouldHaveSingleItem();
        sign.OnTick();
        return sign;
    }

    private static float Alpha(VguiPanel panel) => panel.GetFloat("alpha");

    private static TextRecorder Painted(TfMedicCallerPanel sign)
    {
        TextRecorder surface = new();
        sign.Paint(surface, HudViewport.Of(sign)!.Context!);
        return surface;
    }

    private static HudViewport Viewport()
    {
        string Picture(string name, int side) => string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"\"{name}\" {{ \"ControlName\" \"CTFImagePanel\" \"fieldName\" \"{name}\" \"wide\" \"{side}\" \"tall\" \"{side}\" \"visible\" \"0\" }} ");
        byte[] layout = Encoding.UTF8.GetBytes(
            "R { " + Picture("CallerBG", 30) + Picture("CallerBurning", 45) + Picture("CallerHealth", 30) + Picture("CallerBleeding", 45)
            + Picture("CallerAuto", 30).Replace("\"visible\" \"0\"", "\"visible\" \"1\"", StringComparison.Ordinal) + "}");
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(),
                Read = path => string.Equals(path, "resource/UI/MedicCallerPanel.res", StringComparison.OrdinalIgnoreCase) ? layout : null,
            },
        };
    }
}
