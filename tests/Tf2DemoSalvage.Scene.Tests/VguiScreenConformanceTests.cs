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
                _list, static _ => false, animating: static _ => true, protocol: 24, player: static state => state.EntityIndex < Machine);
            _list.LocalPlayer = 1;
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
