using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A dispenser's gauge (B1315): `C_VGuiScreen` (`c_vguiscreen.cpp`), `CDispenserControlPanel` (`c_obj_dispenser.cpp:330-372`) and `RotatingProgressBar`.</summary>
/// <remarks>The recorder is entity 1; the dispenser, 40, has the screen, 41, on its first attachment.</remarks>
public sealed class VguiScreenConformanceTests
{
    private const int Red = 2, Blue = 3, Machine = 40;
    private const int Active = 1, ToTeammates = 2, OnViewModel = 4;

    [TestCase(Blue, Blue, Active | ToTeammates, true)]
    [TestCase(Red, Blue, Active | ToTeammates, false)]
    [TestCase(0, Blue, Active | ToTeammates, true)]
    [TestCase(Red, Blue, Active, true)]
    [TestCase(Blue, Blue, ToTeammates, false)]
    [TestCase(Blue, Blue, Active | OnViewModel, false)]
    public void Think_AScreen_IsDrawnForWhomItIsFor(int own, int team, int flags, bool drawn)
    {
        Client client = new(own);

        client.Send(100, team, metal: 200, flags);

        (client.Screen.On is not null, client.Screen.Red).ShouldBe((drawn, team == Red));
        client.Screen.Size.ShouldBe((20f, 11f));
    }

    /// <summary>Not `EF_NODRAW` (`ShouldDraw`, `:576`), and not of a building the client does not have; its needle goes on to the metal it last heard.</summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Think_AScreenHiddenOrOfABuildingGone_IsNotDrawn(bool hidden, bool gone)
    {
        Client client = new(Blue);
        client.Send(100, Blue, metal: 400, Active);
        client.Screen.On.ShouldBe(Machine, "the control");

        client.Send(110, Blue, metal: 400, Active, hidden ? 0x20 : 0, gone);

        client.Screen.On.ShouldBeNull();
        client.Frames(111, 400);
        client.Screen.Needle.ShouldBe(85f, 0.001f);
    }

    /// <summary>The view is handed a screen's two pictures, and none from behind it; the level loads them.</summary>
    [Test]
    public void Add_AScreen_IsABatchOfEachPictureFromInFront()
    {
        Client client = new(Red);
        client.Send(100, Red, metal: 200, Active);
        ParticleControlPoint at = new(Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);
        Dictionary<string, ParticleMaterial> loaded = LoadedMap.EffectMaterials.ToDictionary(
            static name => name, static _ => new ParticleMaterial(null, [], SpriteBlend.Translucent), StringComparer.OrdinalIgnoreCase);
        ImpactRenderables view = new();

        view.Begin();
        view.Add(client.Screen, at, new Vector3(0f, 0f, 100f), null, null);
        view.Batches(loaded).Count.ShouldBe(2);

        view.Begin();
        view.Add(client.Screen, at, new Vector3(0f, 0f, -100f), null, null);
        view.Batches(loaded).ShouldBeEmpty();

        Built(client.Screen, at).Keys.First().ShouldBe("vgui/dispenser_meter_bg_red");
    }

    /// <summary>From -85 degrees by 2.4 each 0.03 seconds, to where the metal of 400 has it.</summary>
    [Test]
    public void Think_TheNeedle_SwingsToTheMetalAtEightyDegreesASecond()
    {
        Client client = new(Blue);
        client.Send(100, Blue, metal: 200, Active);
        client.Screen.Needle.ShouldBe(-82.6f, 0.001f, "one tick from where it starts");

        client.Frames(101, 20);
        client.Screen.Needle.ShouldBe(-58.6f, 0.001f, "ten more in twenty frames of 0.015");

        client.Frames(121, 100);
        client.Screen.Needle.ShouldBe(0f, 0.001f, "half full");

        client.Send(300, Blue, metal: 400, Active);
        client.Frames(301, 100);
        client.Screen.Needle.ShouldBe(85f, 0.001f);
    }

    /// <summary>The attachment is the lower left corner; its x axis goes along, its y axis, the left, up (`ComputeEdges`, `:432-444`).</summary>
    [Test]
    public void Build_AScreen_IsUpAndAlongFromItsAttachment()
    {
        Client client = new(Blue);
        client.Send(100, Blue, metal: 200, Active);
        ParticleControlPoint at = new(new Vector3(100f, 0f, 50f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);

        Dictionary<string, List<DetailSpriteVertex>> drawn = Built(client.Screen, at);

        drawn.Keys.ShouldBe(["vgui/dispenser_meter_bg_blue", "vgui/dispenser_meter_arrow"]);
        List<DetailSpriteVertex> back = drawn["vgui/dispenser_meter_bg_blue"];
        back.Select(static corner => (corner.X, corner.Y, corner.Z, corner.U, corner.V)).Distinct().ShouldBe(
            [(100f, 11f, 50f, 0f, 0f), (100f, 0f, 50f, 0f, 1f), (120f, 0f, 50f, 1f, 1f), (120f, 11f, 50f, 1f, 0f)], ignoreOrder: true);
        (VguiScreenDraw.FacesAway(at, new Vector3(100f, 0f, 90f)), VguiScreenDraw.FacesAway(at, Vector3.Zero)).ShouldBe((false, true));
    }

    /// <summary>The needle turns clockwise about its foot, `rot_origin` ( 0.5, 0.90625 ) of its rectangle: full, its tip is to the right.</summary>
    [TestCase(0, -1)]
    [TestCase(400, 1)]
    public void Build_TheNeedle_PointsByTheMetal(int metal, int side)
    {
        Client client = new(Blue);
        client.Send(100, Blue, metal, Active);
        client.Frames(101, 400);
        ParticleControlPoint at = new(Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);

        List<DetailSpriteVertex> needle = Built(client.Screen, at)["vgui/dispenser_meter_arrow"];

        Vector2 foot = new(240f * 20f / 480f, 11f - (221.25f * 11f / 240f));
        DetailSpriteVertex tip = needle.First(static corner => corner.V == 0f);
        MathF.Sign(tip.X - foot.X).ShouldBe(side);
        MathF.Abs(tip.X - foot.X).ShouldBeGreaterThan(7f, "181 pixels of 480, most of it sideways at 85 degrees");
    }

    /// <summary>`CTFWeaponInvis::GetControlPanelInfo` (`tf_weapon_invis.cpp:351-370`), and what `ShouldDraw` and `IsActive` leave (B1318).</summary>
    [TestCase("models/weapons/v_models/v_watch_spy.mdl", ClientVguiScreen.Face.Bars)]
    [TestCase("models/weapons/v_models/v_watch_leather_spy.mdl", ClientVguiScreen.Face.Bars)]
    [TestCase("models/weapons/v_models/v_watch_pocket_spy.mdl", ClientVguiScreen.Face.Pocket)]
    [TestCase("models/weapons/v_models/v_ttg_watch_spy.mdl", ClientVguiScreen.Face.Timepiece)]
    [TestCase("models/workshop_partner/weapons/v_models/v_hm_watch/v_hm_watch.mdl", ClientVguiScreen.Face.Quackenbirdt)]
    public void Think_AWatch_HasTheFaceOfItsModel(string model, ClientVguiScreen.Face face)
    {
        Client client = new(Blue);

        client.Wear(100, model, cloak: 60f, Active | OnViewModel);

        (client.Screen.On, client.Screen.Watch, client.Screen.Cloak).ShouldBe((Machine, face, 60f));
    }

    [TestCase("CTFWeaponInvis", Active | OnViewModel, true)]
    [TestCase("CTFWeaponInvis", OnViewModel, false)]
    [TestCase("CTFWeaponPDA_Spy", Active | OnViewModel, false)]
    public void Think_AScreenInTheHand_IsDrawnForAWatchThatIsOut(string weapon, int flags, bool drawn)
    {
        Client client = new(Blue);

        client.Wear(100, "models/weapons/v_models/v_watch_spy.mdl", cloak: 60f, flags, weapon);

        (client.Screen.On is not null).ShouldBe(drawn);
    }

    /// <summary>21 bars fit in 260 pixels at 12 each (`ProgressBar.cpp:111-160`): the teal *seen* in TF2, the first from pixel 16 to 24 of 280, its border's inset among them.</summary>
    [TestCase(100f, 21)]
    [TestCase(60f, 12)]
    [TestCase(4f, 0)]
    public void Build_AWatch_IsARowOfTealBars(float cloak, int bars)
    {
        Client client = new(Blue);
        client.Wear(100, "models/weapons/v_models/v_watch_spy.mdl", cloak, Active | OnViewModel);

        Dictionary<string, List<DetailSpriteVertex>> drawn = Built(client.Screen, new(Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ));

        List<DetailSpriteVertex> row = drawn.GetValueOrDefault("vgui/white") ?? [];
        row.Count.ShouldBe(bars * 6);

        if (bars > 0)
        {
            row.Take(6).Select(static corner => (MathF.Round(corner.X * 14f), MathF.Round(corner.Y * 100f / 11f), MathF.Round(corner.Red * 255f), MathF.Round(corner.Blue * 255f))).Distinct().ShouldBe(
                [(16f, 85f, 64f, 224f), (24f, 85f, 64f, 224f), (24f, 13f, 64f, 224f), (16f, 13f, 64f, 224f)], ignoreOrder: true);
        }
    }

    /// <summary>
    /// `CPDAPanel_Spy_Invis_Pocket::OnTick`'s colors, over what is spent (`SetReverseProgress`); the Timepiece's first wedge is the second
    /// (`SetStartSegment( 7 )`), which "does the pellet first".
    /// </summary>
    [TestCase("v_watch_pocket_spy", 75f, 2, 255, 178, 0, 1f)]
    [TestCase("v_watch_pocket_spy", 40f, 5, 255, 178, 0, 1f)]
    [TestCase("v_watch_pocket_spy", 25f, 6, 255, 64, 64, 1f)]
    [TestCase("v_watch_pocket_spy", 85f, 2, 255, 178, 0, 1f)]
    [TestCase("v_ttg_watch_spy", 87.5f, 1, 255, 178, 0, 2f)]
    [TestCase("v_hm_watch", 20f, 7, 255, 64, 64, 1f)]
    [TestCase("v_watch_pocket_spy", 100f, 0, 0, 0, 0, 0f)]
    public void Build_APocketWatch_IsAPieOfWhatIsSpent(string model, float cloak, int wedges, int red, int green, int blue, float side)
    {
        Client client = new(Blue);
        client.Wear(100, $"models/weapons/v_models/{model}.mdl", cloak, Active | OnViewModel);

        Dictionary<string, List<DetailSpriteVertex>> drawn = Built(client.Screen, new(Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ));

        string art = model switch { "v_ttg_watch_spy" => "ttg", "v_hm_watch" => "workshop_partner/hm_watch/hm", _ => "pocket" };
        drawn[$"vgui/{art}_watch_bg"].Count.ShouldBe(6);
        drawn.ContainsKey($"vgui/{art}_watch_fg").ShouldBe(wedges > 0);

        if (wedges > 0)
        {
            List<DetailSpriteVertex> pie = drawn[$"vgui/{art}_watch_fg"];
            pie.Count.ShouldBeGreaterThanOrEqualTo(wedges * 3);

            // Cut to the bar, 260 by 80 from (10, 10) of 280 by 100, though its wedges are a square's.
            pie.Min(static corner => corner.Y).ShouldBeGreaterThanOrEqualTo(1.0999f);
            pie.Max(static corner => corner.Y).ShouldBeLessThanOrEqualTo(9.9001f);
            pie.ShouldAllBe(static corner => corner.X > 10f / 14f - 0.001f && corner.X < (270f / 14f) + 0.001f);
            (MathF.Round(pie[0].Red * 255f), MathF.Round(pie[0].Green * 255f), MathF.Round(pie[0].Blue * 255f)).ShouldBe((red, green, blue));

            // The first wedge starts at the top's middle, the second at the top right corner.
            pie.Any(corner => MathF.Abs(corner.U - (side * 0.5f)) < 0.001f && corner.V < 0.001f).ShouldBeTrue();
            pie.Any(static corner => corner.U < 0.501f && corner.V < 0.001f).ShouldBe(side < 2f, "the top's middle");
        }
    }

    /// <summary>A spy the client no longer hears of leaves the meter where it was (`!pPlayer->IsDormant()`), and a watch is shown where there is no local player, as to SourceTV's.</summary>
    [Test]
    public void Think_AWatchOfASpyGone_KeepsItsMeter()
    {
        Client client = new(Blue);
        client.Wear(100, "models/weapons/v_models/v_watch_spy.mdl", cloak: 60f, Active | OnViewModel);

        client.Forget(110);
        client.Screen.Cloak.ShouldBe(60f);
        client.Screen.On.ShouldBe(Machine);
    }

    /// <summary>
    /// `GetAttachment`'s three angles hold no mirror image: of a view model `cl_flipviewmodels` turned over, forward stays and the rest is what `MatrixAngles`
    /// and `AngleVectors` make of its left and its up; one not turned over stays as it is.
    /// </summary>
    [Test]
    public void ThroughAngles_AMirroredAttachment_ComesOutRightHanded()
    {
        Vector3 forward = Vector3.Normalize(new Vector3(0.6f, 0.7f, 0.3f)), left = Vector3.Normalize(Vector3.Cross(new Vector3(0.2f, -0.1f, 1f), forward));
        ParticleControlPoint straight = new(Vector3.One, forward, -left, Vector3.Cross(forward, left));
        ParticleControlPoint mirrored = straight with { Up = -straight.Up };

        ParticleControlPoint same = VguiScreenDraw.ThroughAngles(straight), turned = VguiScreenDraw.ThroughAngles(mirrored);

        (same.Right - straight.Right).Length().ShouldBeLessThan(0.0001f);
        (same.Up - straight.Up).Length().ShouldBeLessThan(0.0001f);
        (turned.At, turned.Forward).ShouldBe((straight.At, straight.Forward));
        (Vector3.Cross(turned.Forward, -turned.Right) - turned.Up).Length().ShouldBeLessThan(0.0001f);

        // `roll = atan2( left.z, up.z )`, so both keep their height.
        turned.Right.Z.ShouldBe(mirrored.Right.Z, 0.0001f);
        turned.Up.Z.ShouldBe(mirrored.Up.Z, 0.0001f);
    }

    /// <summary>`RENDER_GROUP_VIEW_MODEL_TRANSLUCENT`, its colors taken though its material states no `$vertexcolor`.</summary>
    [Test]
    public void AddToViewModel_AWatch_IsDrawnWithTheViewModels()
    {
        Client client = new(Blue);
        client.Wear(100, "models/weapons/v_models/v_watch_pocket_spy.mdl", 20f, Active | OnViewModel);
        ParticleControlPoint at = new(Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);
        Dictionary<string, ParticleMaterial> loaded = LoadedMap.EffectMaterials.ToDictionary(
            static name => name, static _ => new ParticleMaterial(null, [], SpriteBlend.Translucent) { Unlit = (false, false) }, StringComparer.OrdinalIgnoreCase);
        ImpactRenderables view = new();

        view.Begin();
        view.AddToViewModel(client.Screen, at, new Vector3(0f, 0f, 100f));
        IReadOnlyList<ParticleBatch> batches = view.Batches(loaded);
        batches.Select(static batch => batch.Pass).ShouldBe([ParticlePass.ViewModel, ParticlePass.ViewModel]);
        batches[1].Corners[0].Green.ShouldBeLessThan(0.1f, "64 of 255 in linear light");

        view.Begin();
        view.AddToViewModel(client.Screen, at, new Vector3(0f, 0f, -100f));
        view.Batches(loaded).ShouldBeEmpty();
    }

    private static Dictionary<string, List<DetailSpriteVertex>> Built(ClientVguiScreen screen, ParticleControlPoint at)
    {
        Dictionary<string, List<DetailSpriteVertex>> drawn = [];
        VguiScreenDraw.Build(screen, at, material => drawn[material] = []);
        return drawn;
    }

    private sealed class Client
    {
        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly HashSet<int> _made = [];
        private readonly ClientEntityList _list = new(static _ => true);

        public Client(int own)
        {
            _packets = new ClientEntityPackets(
                _list, static _ => false, animating: static _ => true, protocol: 24, player: static state => state.EntityIndex < Machine,
                viewModel: static state => state.ClassName == "CTFViewModel");
            _list.LocalPlayer = 1;
            _table.SetClassName(11, "CTFViewModel");
            _table.SetClassName(9, "CObjectDispenser");
            _table.SetClassName(10, ClientVguiScreen.ClassName);
            Apply(50, 1, 5, [Of("DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(own), SendPropType.Int)]);
        }

        public ClientVguiScreen Screen => _list.Get(Machine + 1)!.Screen!;

        public void Send(int tick, int team, int metal, int flags, int effects = 0, bool gone = false)
        {
            const int EdictBits = 11;

            Apply(tick, Machine, 9,
            [
                Of("DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(team), SendPropType.Int),
                Of("DT_ObjectDispenser", "m_iAmmoMetal", PropertyValue.FromInt(metal), SendPropType.Int),
            ]);
            Apply(tick, Machine + 1, 10,
            [
                Of("DT_BaseEntity", "moveparent", PropertyValue.FromInt(Machine | (6 << EdictBits)), SendPropType.Int),
                Of("DT_VGuiScreen", "m_fScreenFlags", PropertyValue.FromInt(flags), SendPropType.Int),
                Of("DT_VGuiScreen", "m_nAttachmentIndex", PropertyValue.FromInt(1), SendPropType.Int),
                Of("DT_VGuiScreen", "m_flWidth", PropertyValue.FromFloat(20f), SendPropType.Float),
                Of("DT_VGuiScreen", "m_flHeight", PropertyValue.FromFloat(11f), SendPropType.Float),
                Of("DT_BaseEntity", "m_fEffects", PropertyValue.FromInt(effects), SendPropType.Int),
            ]);

            if (gone)
            {
                Apply(tick, Machine, 9, [], EntityUpdateType.Leave);
            }

            Frames(tick, 1);
        }

        /// <summary>The view model, 40, of the recorder with a weapon, 42, in it.</summary>
        public void Wear(int tick, string model, float cloak, int flags, string weapon = "CTFWeaponInvis")
        {
            const int EdictBits = 11;

            _table.SetClassName(12, weapon);
            Apply(tick, 1, 5, [Of("DT_TFPlayerShared", "m_flCloakMeter", PropertyValue.FromFloat(cloak), SendPropType.Float)]);
            Apply(tick, Machine + 2, 12, []);
            Apply(tick, Machine, 11,
            [
                Of("DT_BaseViewModel", "m_hOwner", PropertyValue.FromInt(1 | (6 << EdictBits)), SendPropType.Int),
                Of("DT_BaseViewModel", "m_hWeapon", PropertyValue.FromInt((Machine + 2) | (6 << EdictBits)), SendPropType.Int),
            ]);
            Apply(tick, Machine + 1, 10,
            [
                Of("DT_BaseEntity", "moveparent", PropertyValue.FromInt(Machine | (6 << EdictBits)), SendPropType.Int),
                Of("DT_VGuiScreen", "m_fScreenFlags", PropertyValue.FromInt(flags), SendPropType.Int),
                Of("DT_VGuiScreen", "m_nAttachmentIndex", PropertyValue.FromInt(1), SendPropType.Int),
                Of("DT_VGuiScreen", "m_flWidth", PropertyValue.FromFloat(20f), SendPropType.Float),
                Of("DT_VGuiScreen", "m_flHeight", PropertyValue.FromFloat(11f), SendPropType.Float),
            ]);
            _list.Get(Machine)!.ModelPath = model;
            Frames(tick, 1);
        }

        /// <summary>The recorder's entity leaves, his meter changed first.</summary>
        public void Forget(int tick)
        {
            _list.Get(1)!.CloakMeter = 10f;
            Apply(tick, 1, 5, [], EntityUpdateType.Leave);
            _list.LocalPlayer = 7;
            Frames(tick, 1);
        }

        public void Frames(int tick, int count)
        {
            for (int at = 0; at < count; at++)
            {
                _list.PerformThinkFunctions((tick + at) * 0.015f, 0.015f, tick + at);
            }
        }

        private void Apply(int tick, int entity, int classId, IReadOnlyList<DecodedProperty> properties, EntityUpdateType? update = null)
        {
            DecodedEntity sent = new(entity, classId, 6, update ?? (_made.Add(entity) ? EntityUpdateType.Enter : EntityUpdateType.Delta), [.. properties]);

            _table.Apply(sent);
            _list.FrameTick = tick;
            _packets.Apply([sent], _table, new ClientFrameClock(1f, 0.1f, 1f));
        }

        private static DecodedProperty Of(string table, string name, PropertyValue value, SendPropType type) =>
            new(0, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
    }
}
