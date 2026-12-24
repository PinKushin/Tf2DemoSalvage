using System;
using System.IO;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Tests.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudScope` and `CHudScopeCharge` (tf_hud_scope.cpp), and `ShouldDrawViewModel` (clientmode_tf.cpp:584-599) (B998).</summary>
public sealed class TfHudScopeConformanceTests
{
    private const int Zoomed = 1 << 1;

    [TestCase(true, true, TestName = "ShouldDraw_ZoomedLocalPlayer_Draws")]
    [TestCase(false, false, TestName = "ShouldDraw_UnzoomedLocalPlayer_IsHidden")]
    public void ShouldDraw_ByTheCondition_FollowsIt(bool zoomed, bool drawn) =>
        Scope().ShouldDraw(State(Sniper(1, zoomed))).ShouldBe(drawn);

    /// <remarks>`GetSpectatorTarget() != 0 &amp;&amp; GetSpectatorMode() == OBS_MODE_IN_EYE`: his target's scope, and only through his eyes.</remarks>
    [TestCase(ObserverModes.InEye, true)]
    [TestCase(ObserverModes.Chase, false)]
    public void ShouldDraw_WatchingAZoomedPlayer_DrawsOnlyThroughHisEyes(int mode, bool drawn) =>
        Scope().ShouldDraw(State(Sniper(1, zoomed: false), Sniper(2, zoomed: true)) with { ObserverMode = mode, ObserverTarget = 2 }).ShouldBe(drawn);

    /// <remarks>`SetHiddenBits( HIDEHUD_PLAYERDEAD )`.</remarks>
    [Test]
    public void ShouldDraw_ADeadLocalPlayer_IsHidden() =>
        Scope().ShouldDraw(State(Sniper(1, zoomed: true)) with { Health = 0, Alive = false }).ShouldBeFalse();

    /// <remarks>`SetZPos( -1 )` over the whole screen: the rest of the HUD draws inside it.</remarks>
    [Test]
    public void ApplySchemeSettings_AnyScreen_CoversItBehindTheRest()
    {
        TfHudScope scope = Scope(854, 480);

        (scope.X, scope.Y, scope.Wide, scope.Tall, scope.ZPos).ShouldBe((0, 0, 854, 480, -1));
    }

    [Test]
    public void Paint_AWideScreen_DrawsFourQuartersAndTwoSideBars()
    {
        TextRecorder surface = Painted(854, 480, "CTFSniperRifle");

        // 640 wide about 427: 107 to 747. The upper right quarter overlaps by a pixel.
        surface.Polygons.ShouldBe(
        [
            "107,0/0.002,0.002 427,0/0.998,0.002 427,240/0.998,0.998 107,240/0.002,0.998",
            "426,0/0.002,0.002 747,0/0.998,0.002 747,241/0.998,0.998 426,241/0.002,0.998",
            "427,240/0.002,0.002 747,240/0.998,0.002 747,480/0.998,0.998 427,480/0.002,0.998",
            "107,240/0.002,0.002 427,240/0.998,0.002 427,480/0.998,0.998 107,480/0.002,0.998",
        ]);
        surface.Calls.Where(call => call.StartsWith("texture", StringComparison.Ordinal)).ShouldBe(
            ["texture HUD/scope_sniper_ul", "texture HUD/scope_sniper_ur", "texture HUD/scope_sniper_lr", "texture HUD/scope_sniper_ll"]);
        surface.Calls.Where(call => call.StartsWith("fill", StringComparison.Ordinal)).ShouldBe(["fill 0 0 107 480", "fill 747 0 854 480"]);
        surface.Calls.ShouldContain("color 0 0 0 255");
    }

    [Test]
    public void Paint_ATallScreen_BarsAboveAndBelow()
    {
        TextRecorder surface = Painted(480, 640, "CTFSniperRifle");

        surface.Calls.Where(call => call.StartsWith("fill", StringComparison.Ordinal)).ShouldBe(["fill 0 0 480 140", "fill 0 500 480 640"]);
    }

    /// <remarks>`TF_WEAPON_SNIPERRIFLE_CLASSIC` takes `scope_sniper_alt_…`, whose upper right quarter does not overlap.</remarks>
    [Test]
    public void Paint_TheClassic_TakesItsOwnScope()
    {
        TextRecorder surface = Painted(640, 480, "CTFSniperRifleClassic");

        surface.Calls.Where(call => call.StartsWith("texture", StringComparison.Ordinal)).ShouldBe(
            ["texture HUD/scope_sniper_alt_ul", "texture HUD/scope_sniper_alt_ur", "texture HUD/scope_sniper_alt_lr", "texture HUD/scope_sniper_alt_ll"]);
        surface.Polygons[1].ShouldStartWith("320,0/");
        surface.Polygons[1].ShouldContain("640,240/");
    }

    /// <remarks>`UpdateRefractTexture()` once, before the first quarter.</remarks>
    [Test]
    public void Paint_ItsFrameCopy_IsTakenOnceBeforeTheQuarters()
    {
        VguiContext context = Context(640, 480);
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context };
        TfHudScope scope = new(viewport);
        VguiDrawList list = new(_ => (256, 256));

        scope.PerformApplySchemeSettings(context);
        VguiLayout.InternalSolveTraverse(viewport);
        list.PushMakeCurrent(scope, useInset: false);
        scope.Paint(list, context);

        VguiModelDraw update = list.Models.ShouldHaveSingleItem();
        (update.UpdatesRefract, update.Before).ShouldBe((true, 0));
        list.Quads.Count.ShouldBe(8, "each quarter is a fan of two");
    }

    /// <remarks>
    /// `flCharge = ( 1 - damage / 150 ) * 0.8 + 0.6`, then v' = ( v - 0.5 ) / 4 + 0.5 + flCharge (tf_weapon_sniperrifle.cpp:1346-1366).
    /// </remarks>
    [TestCase(0f, 1.9f)]
    [TestCase(75f, 1.5f)]
    [TestCase(150f, 1.1f)]
    public void ChargeTransform_AtACharge_CentersTheStripsWindow(float damage, float centre)
    {
        TextureTransform transform = TfHudScopeCharge.ChargeTransform(damage);

        transform.Apply(0.25f, 0.5f).S.ShouldBe(0.25f);
        transform.Apply(0.25f, 0.5f).T.ShouldBe(centre, 0.0001f);
        (transform.Apply(0f, 1f).T - transform.Apply(0f, 0f).T).ShouldBe(0.25f, 0.0001f);
    }

    [TestCase(1, 0f, "HUD/sniperscope_numbers")]
    [TestCase(1, 8f, "HUD/sniperscope_numbers_jar")]
    [TestCase(2, 0f, "HUD/sniperscope_numbers")]
    public void PaintCharge_OfAZoomedRifle_DrawsItsNumbers(int viewed, float jarate, string texture)
    {
        VguiQuad quad = Charge(
            State(Sniper(1, zoomed: true), Sniper(2, zoomed: true)) with
            {
                ChargedDamage = 75f, ObserverMode = viewed == 2 ? ObserverModes.InEye : 0, ObserverTarget = viewed == 2 ? 2 : 0,
            },
            jarate).Quads.ShouldHaveSingleItem();

        (quad.Texture, quad.X1 - quad.X0, quad.Y1 - quad.Y0).ShouldBe((texture, 64f, 128f));
        quad.BaseTransform.ShouldBe(TfHudScopeCharge.ChargeTransform(75f));
    }

    [Test]
    public void PaintCharge_Unzoomed_DrawsNothing() =>
        Charge(State(Sniper(1, zoomed: false)), 0f).Quads.ShouldBeEmpty();

    /// <remarks>
    /// `ShouldDrawViewModel`: `r_drawviewmodel`, and the LOCAL player not zoomed. A player watched through his eyes keeps his
    /// rifle in view; whom ours follows instead of a zoomed recorder does too (above Valve).
    /// </remarks>
    [TestCase(true, true, 1, 1, false)]
    [TestCase(true, false, 1, 1, true)]
    [TestCase(false, false, 1, 1, false)]
    [TestCase(true, true, 2, 1, true)]
    [TestCase(true, true, null, 1, true)]
    public void DrawsViewmodel_BySettingAndZoom_IsTheClientModes(bool setting, bool zoomed, int? recorder, int followed, bool drawn) =>
        LocalPlayerVisibility.DrawsViewmodel(setting, [Sniper(1, zoomed)], recorder, followed).ShouldBe(drawn);

    /// <remarks>A recorder his custom model hides from himself is not zoomed, and keeps his hands.</remarks>
    [Test]
    public void DrawsViewmodel_ARecorderHiddenByHisCustomModel_KeepsHisHands()
    {
        ScenePlayer hidden = Sniper(1, zoomed: false) with { CustomModelHiddenFromSelf = true };

        LocalPlayerVisibility.Hidden([hidden], 1).ShouldBe((1, true), "the control");
        LocalPlayerVisibility.DrawsViewmodel(true, [hidden], 1, 1).ShouldBeTrue();
    }

    /// <remarks>`UnregisterForRenderGroup( "global" )` is the scope's alone; both hide with a dead player.</remarks>
    [Test]
    public void Constructors_OfTheTwo_SetTheirGroupsAndHiddenBits()
    {
        HudViewport viewport = new();
        IHudElement scope = new TfHudScope(viewport);
        IHudElement charge = new TfHudScopeCharge(viewport);

        scope.RenderGroups.ShouldBeEmpty();
        charge.RenderGroups.ShouldBe(["global"]);
        (scope.HiddenBits, charge.HiddenBits).ShouldBe((HudVisibility.HidePlayerDead, HudVisibility.HidePlayerDead));
    }

    [Test]
    public void ResolveVguiMaterial_ARefractMaterial_IsItsNormalMapBlendedWithItsTint()
    {
        MapTexture scope = Resolved(
            "\"Refract\" { \"$refractamount\" .1 \"$bluramount\" 1 \"$normalmap\" \"hud\\first\" \"$translucent\" 1 \"$refracttinttexture\" \"hud\\second\" }");

        RefractMaterial refract = scope.Vgui.ShouldNotBeNull().Refract.ShouldNotBeNull();

        (refract.RefractAmount, refract.BlurAmount, scope.IsTranslucent, scope.Width).ShouldBe((0.1f, 1, true, 1));
        refract.RefractTintTexture.ShouldNotBeNull().Width.ShouldBe(2);
    }

    [Test]
    public void ResolveVguiMaterial_AnUnlitTwoTextureMaterial_CarriesItsSecond()
    {
        MapTexture numbers = Resolved(
            "\"UnlitTwoTexture\" { \"$basetexture\" \"hud\\first\" \"$texture2\" \"hud\\second\" \"$translucent\" 1 \"$additive\" 1 }");

        (numbers.Width, numbers.IsAdditive).ShouldBe((1, true));
        numbers.Vgui.ShouldNotBeNull().SecondTexture.ShouldNotBeNull().Width.ShouldBe(2);
    }

    private static MapTexture Resolved(string vmt)
    {
        string root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "scope-" + Guid.NewGuid().ToString("N"));
        string hud = Path.Combine(root, "materials", "hud");
        Directory.CreateDirectory(hud);

        try
        {
            File.WriteAllBytes(Path.Combine(hud, "first.vtf"), VtfFixture.Build(VtfFormat.Bgr888, width: 1, height: 1, mips: 1, images: new byte[3]));
            File.WriteAllBytes(Path.Combine(hud, "second.vtf"), VtfFixture.Build(VtfFormat.Bgr888, width: 2, height: 1, mips: 1, images: new byte[6]));
            File.WriteAllText(Path.Combine(hud, "scope.vmt"), vmt);

            return MapAssets.ResolveVguiMaterial(
                NullLogger.Instance, "HUD/scope", PakFile.Read(ReadOnlyMemory<byte>.Empty), GameArchives.Open(root), 4096).ShouldNotBeNull();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ScenePlayer Sniper(int index, bool zoomed, string rifle = "CTFSniperRifle") =>
        new(index, 0f, 0f, 0f, 2, 125, 2, ActiveWeapon: 30)
        {
            Items = [new SceneItem(30, rifle, 14, new EconAttributeWire([], [], false), IsWeapon: true)],
            Conditions = new PlayerConditions(zoomed ? Zoomed : 0, 0, 0, 0, 0),
        };

    private static HudState State(params ScenePlayer[] players) =>
        new(true, true, 0, 125, true, CurTime: 1f, Team: 2, PlayerClass: 2, LocalIndex: 1, Players: players);

    private static VguiContext Context(int wide, int tall)
    {
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);

        return new VguiContext(colours, VguiBorders.Load(scheme, colours, tall), scheme.Find("Fonts")!, wide, tall, "english");
    }

    private static TfHudScope Scope(int wide = 640, int tall = 480)
    {
        VguiContext context = Context(wide, tall);
        TfHudScope scope = new(new HudViewport { Wide = wide, Tall = tall, Context = context });

        scope.PerformApplySchemeSettings(context);
        return scope;
    }

    private static TextRecorder Painted(int wide, int tall, string rifle)
    {
        TfHudScope scope = Scope(wide, tall);
        TextRecorder surface = new();

        scope.ShouldDraw(State(Sniper(1, zoomed: true, rifle))).ShouldBeTrue("the control");
        scope.Paint(surface, Context(wide, tall));
        return surface;
    }

    private static VguiDrawList Charge(HudState state, float jarate)
    {
        VguiContext context = Context(640, 480);
        HudViewport viewport = new()
        {
            Wide = 640,
            Tall = 480,
            Context = context,
            WeaponAttribute = (_, _, name, value) => name == "jarate_duration" ? jarate : value,
        };
        TfHudScopeCharge charge = new(viewport) { Wide = 64, Tall = 128 };
        VguiDrawList list = new(_ => (32, 256));

        charge.PerformApplySchemeSettings(context);
        viewport.Think(state);
        VguiLayout.InternalSolveTraverse(viewport);
        list.PushMakeCurrent(charge, useInset: false);
        charge.Paint(list, context);
        return list;
    }
}
