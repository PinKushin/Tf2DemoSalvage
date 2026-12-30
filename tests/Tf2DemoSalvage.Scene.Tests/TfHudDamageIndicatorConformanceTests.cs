using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudDamageIndicator` (tf_hud_damageindicator.cpp) and `CHudDemomanPipes` (tf_hud_demomanpipes.cpp), B1309.</summary>
/// <remarks>At 640 by 480, so that one of the `.res` is one pixel.</remarks>
public sealed class TfHudDamageIndicatorConformanceTests
{
    private const int Demoman = 4;

    /// <summary>A mark on the circle toward who did it, its foot to the middle of the screen: over it for one ahead, right for one to the right (:150-202).</summary>
    [TestCase(1f, 0f, 0f, 320, 120)]
    [TestCase(0f, -1f, 0f, 440, 240)]
    [TestCase(-1f, 0f, 0f, 320, 360)]
    [TestCase(0f, 1f, 0f, 200, 240)]
    [TestCase(0f, 1f, 90f, 320, 120, Description = "by where he looks")]
    public void Mark_ByWhereItCameFrom_IsOnThatSide(float x, float y, float yaw, int middleX, int middleY)
    {
        VguiVertex[] mark = TfHudDamageIndicator.Mark(new Vector3(x, y, 0.5f), yaw, 120f, 10, 20, 640, 480);

        ((mark[0].X + mark[2].X) / 2f).ShouldBe(middleX, 1.01f);
        ((mark[0].Y + mark[2].Y) / 2f).ShouldBe(middleY, 1.01f);

        // The picture's top is the side away from the middle.
        Vector2 top = new((mark[0].X + mark[1].X) / 2f, (mark[0].Y + mark[1].Y) / 2f), bottom = new((mark[2].X + mark[3].X) / 2f, (mark[2].Y + mark[3].Y) / 2f);
        (Vector2.Distance(top, new Vector2(320f, 240f)) - Vector2.Distance(bottom, new Vector2(320f, 240f))).ShouldBe(40f, 0.1f);
        Vector2.Distance(top, bottom).ShouldBe(40f, 0.01f);
    }

    /// <summary>The harder the hit the longer it stays, from 1 second to 2, whole for seven tenths of it (:256-274, :297).</summary>
    [TestCase(50, 10.5f, 255)]
    [TestCase(50, 11.04f, 255)]
    [TestCase(50, 11.275f, 127)]
    [TestCase(50, 11.5f, null)]
    [TestCase(400, 11.39f, 255)]
    [TestCase(400, 12f, null)]
    public void Paint_AMark_FadesByHowHardItWas(int amount, float now, int? alpha)
    {
        (TfHudDamageIndicator marks, HudViewport viewport) = Marks();
        HudState state = State();
        marks.HandleUserMessage(Told(amount, new Vector3(100f, 0f, 0f)), state);
        marks.ShouldDraw(state).ShouldBeTrue();
        TextRecorder surface = Painted(marks, viewport, state with { CurTime = now });

        surface.Polygons.Count.ShouldBe(alpha is null ? 0 : 1);
        surface.Calls.LastOrDefault(static call => call.StartsWith("color", StringComparison.Ordinal))
            .ShouldBe(alpha is { } shown ? string.Create(CultureInfo.InvariantCulture, $"color 255 255 255 {shown}") : null);
        marks.ShouldDraw(state).ShouldBe(alpha is not null);
    }

    /// <summary>The marks are drawn where the screen says (:184-230), so a HUD that puts the panel lower does not move them.</summary>
    [Test]
    public void ApplySchemeSettings_WhereverItsFilePutsIt_IsTheWholeScreen()
    {
        HudViewport viewport = Viewport();
        TfHudDamageIndicator marks = new(viewport) { X = 30, Y = 100 };
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        (marks.X, marks.Y, marks.Wide, marks.Tall).ShouldBe((0, 0, 640, 480));
    }

    /// <summary>One that names no place makes no mark; it is hidden with his health (:96, :286).</summary>
    [Test]
    public void HandleUserMessage_WithNoPlace_MakesNone()
    {
        (TfHudDamageIndicator marks, _) = Marks();
        marks.HandleUserMessage(Told(50, null), State());
        marks.ShouldDraw(State()).ShouldBeFalse();
        marks.HandleUserMessage(Told(50, default(Vector3)), State());
        marks.ShouldDraw(State()).ShouldBeTrue();
        marks.ShouldDraw(State() with { HideHud = HudVisibility.HideHealth }).ShouldBeFalse();
        marks.Reset();
        marks.ShouldDraw(State()).ShouldBeFalse();
    }

    /// <summary>How many bombs are out, on one panel or the other (:137-146).</summary>
    [Test]
    public void OnTick_TheBombs_AreCounted()
    {
        (TfHudDemomanPipes pipes, HudViewport viewport) = Pipes();
        Ticked(pipes, viewport, State()).ShouldBe("none 0");
        Ticked(pipes, viewport, State() with { Pipebombs = 3 }).ShouldBe("present 3");
        Ticked(pipes, viewport, State()).ShouldBe("none 0");
    }

    /// <summary>With a shield his charge in their place, from the second tick; red as it runs out, and a sound as it is full anew (:150-204).</summary>
    [Test]
    public void OnTick_WithAShield_IsHisCharge()
    {
        (TfHudDemomanPipes pipes, HudViewport viewport) = Pipes();
        List<string> sounds = [];
        viewport.SoundEmitter = sounds.Add;
        HudState shield = State() with { ShieldEquipped = true };

        Ticked(pipes, viewport, shield).ShouldBe("none 0");
        Ticked(pipes, viewport, Charge(shield, 100f)).ShouldBe("charge 1 255 255 255");
        sounds.ShouldBeEmpty();
        PlayerConditions charging = new(1 << PlayerConditions.ShieldCharge, 0, 0, 0, 0);
        Ticked(pipes, viewport, Charge(shield, 80f) with { Conditions = charging }).ShouldBe("charge 0.8 153 255 153");
        Ticked(pipes, viewport, Charge(shield, 75f) with { Conditions = charging }).ShouldBe("charge 0.75 255 178 0");
        Ticked(pipes, viewport, Charge(shield, 33f) with { Conditions = charging }).ShouldBe("charge 0.33 255 0 0");
        Ticked(pipes, viewport, Charge(shield, 50f)).ShouldBe("charge 0.5 255 255 255");
        Ticked(pipes, viewport, Charge(shield, 100f)).ShouldBe("charge 1 255 255 255");
        Ticked(pipes, viewport, Charge(shield, 100f));
        sounds.ShouldBe(["TFPlayer.ReCharged"]);
    }

    /// <summary>A living Demoman's alone (:102-122).</summary>
    [Test]
    public void ShouldDraw_ThePipes_AreALivingDemomansAlone()
    {
        (TfHudDemomanPipes pipes, _) = Pipes();
        HudState state = State();

        pipes.ShouldDraw(state).ShouldBeTrue();
        pipes.ShouldDraw(state with { PlayerClass = 3 }).ShouldBeFalse();
        pipes.ShouldDraw(state with { Alive = false }).ShouldBeFalse();
        pipes.ShouldDraw(state with { HideHud = HudVisibility.HidePipesAndCharge }).ShouldBeFalse();
        pipes.ShouldDraw(state with { Rules = default(SceneGameRules) with { ShowMatchSummary = true } }).ShouldBeFalse();
    }

    private static HudState Charge(HudState state, float charge) =>
        state with { Players = [new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 175, Demoman) { ChargeMeter = charge }] };

    private static string Ticked(TfHudDemomanPipes pipes, HudViewport viewport, HudState state)
    {
        viewport.SetState(state);
        pipes.OnTick();

        VguiEditablePanel present = (VguiEditablePanel)pipes.FindChildByName("PipesPresentPanel")!, none = (VguiEditablePanel)pipes.FindChildByName("NoPipesPresentPanel")!;
        VguiContinuousProgressBar meter = (VguiContinuousProgressBar)pipes.FindChildByName("ChargeMeter")!;
        List<string> shown = [];

        if (present.Visible)
        {
            shown.Add("present " + ((TfExLabel)present.FindChildByName("NumPipesLabel")!).Text);
        }

        if (none.Visible)
        {
            shown.Add("none " + ((TfExLabel)none.FindChildByName("NumPipesLabel")!).Text);
        }

        if (meter.Visible)
        {
            shown.Add(string.Create(CultureInfo.InvariantCulture, $"charge {meter.Progress:0.##} {meter.FgColor.Red} {meter.FgColor.Green} {meter.FgColor.Blue}"));
        }

        return string.Join(", ", shown);
    }

    private static SceneUserMessage Told(int amount, Vector3? from) =>
        new(0, 0, default) { Name = SceneUserMessage.DamageName, Damage = new SceneDamage(amount, from, 10f) };

    private static HudState State() =>
        new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1, PlayerClass: Demoman, View: new FreeCamera());

    private static (TfHudDamageIndicator Marks, HudViewport Viewport) Marks()
    {
        HudViewport viewport = Viewport();
        TfHudDamageIndicator marks = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        return (marks, viewport);
    }

    private static (TfHudDemomanPipes Pipes, HudViewport Viewport) Pipes()
    {
        HudViewport viewport = Viewport();
        TfHudDemomanPipes pipes = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        return (pipes, viewport);
    }

    private static TextRecorder Painted(TfHudDamageIndicator marks, HudViewport viewport, HudState state)
    {
        TextRecorder surface = new();
        viewport.SetState(state);
        marks.Paint(surface, viewport.Context!);
        return surface;
    }

    private static HudViewport Viewport()
    {
        const string Label = "\"NumPipesLabel\" { \"ControlName\" \"CExLabel\" \"fieldName\" \"NumPipesLabel\" \"labelText\" \"%activepipes%\" \"wide\" \"35\" \"tall\" \"20\" }";
        byte[] pipes = Encoding.UTF8.GetBytes(
            "R { \"PipesPresentPanel\" { \"ControlName\" \"EditablePanel\" \"wide\" \"100\" \"tall\" \"50\" \"visible\" \"1\" " + Label
            + " } \"NoPipesPresentPanel\" { \"ControlName\" \"EditablePanel\" \"wide\" \"100\" \"tall\" \"50\" \"visible\" \"1\" " + Label
            + " } \"ChargeMeter\" { \"ControlName\" \"ContinuousProgressBar\" \"wide\" \"40\" \"tall\" \"6\" \"visible\" \"1\" } }");
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = path => path == "resource/UI/HudDemomanPipes.res" ? pipes : null,
            },
        };
    }
}
