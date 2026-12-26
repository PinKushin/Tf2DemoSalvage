using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Animation.Tests;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

using static Tf2DemoSalvage.Scene.Tests.LoosePropFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What a loose prop breaks into, and how many of them the client has room for (B1037).</summary>
/// <remarks>
/// <code>
/// physpropclientside.cpp:44-53    CreateNew: none past cl_phys_props_max, counted over every one there is; the map's own are forced
/// physpropclientside.cpp:437-480  Break: PropBreakableCreateAll, and then Release
/// physpropclientside.cpp:707-805  BreakModelCreateSingle: the maker's fade, then the piece's own; its health; COLLISION_GROUP_DEBRIS
/// props_shared.cpp:899-1220       PropBreakableCreateAll: the two limits, the precache, placementOrigin, the skin, the burst
/// </code>
/// </remarks>
[TestFixture]
public sealed class ClientPropsBreakConformanceTests
{
    private const int Struck = 250;

    private const string Two = "break { \"model\" \"shard\" \"health\" \"0\" \"fadetime\" \"1\" \"offset\" \"0 0 9\" } break { \"model\" \"shard\" \"health\" \"0\" \"fadetime\" \"1\" \"offset\" \"9 0 0\" } ";

    /// <summary>`CopyFadeFrom( pBreakableOwner )`, then `SetFadeMinMax` where the piece has one that is a range.</summary>
    [TestCase("", 100f, 200f)]
    [TestCase("\"fademindist\" \"300\" \"fademaxdist\" \"400\"", 300f, 400f)]
    [TestCase("\"fademindist\" \"300\" \"fademaxdist\" \"299\"", 100f, 200f)]
    [TestCase("\"fademindist\" \"0\" \"fademaxdist\" \"400\"", 100f, 200f)]
    public void Break_APieceOfAPropThatFades_FadesAsItsMakerDoesOrItself(string own, float near, float far)
    {
        LooseProp piece = Pieces(
            Model($"break {{ \"model\" \"shard\" \"health\" \"0\" {own} }}"), Model(string.Empty),
            Breaking() with { FadeMinDist = 100f, FadeMaxDist = 200f, FadeScale = 1.5f }).ShouldHaveSingleItem();

        (piece.Spawn.FadeMinDist, piece.Spawn.FadeMaxDist, piece.Spawn.FadeScale).ShouldBe((near, far, 1.5f));
    }

    /// <summary>`if ( nActualSkin > studioHdrModel.numskinfamilies() ) nActualSkin = 0`.</summary>
    [TestCase(1, 1)]
    [TestCase(2, 0)]
    public void Break_APieceWithFewerSkinsThanItsMaker_WearsItsFirst(int skin, int worn) =>
        Pieces(Model(Two), Model(string.Empty), Breaking() with { Skin = skin }).ShouldAllBe(piece => piece.Skin == worn);

    /// <summary>`m_iHealth = pModel->health` is a whole number and `pModel->health == 0` is not asked of it.</summary>
    [TestCase("0", 0, false)]
    [TestCase("0.5", 0, true)]
    [TestCase("7", 7, true)]
    public void Break_APieceOfHalfAHealth_HasNoneAndCanBeHurt(string declared, int health, bool hurt)
    {
        ClientPropModel shard = Model(string.Empty) with { KeyValues = Encoding.ASCII.GetBytes("mdlkeyvalue { prop_data { health 5 } }") };
        LooseProp piece = Pieces(Model($"break {{ \"model\" \"shard\" \"health\" \"{declared}\" }}"), shard, Breaking()).ShouldHaveSingleItem();

        (piece.Health, piece.TakesDamage).ShouldBe((health, hurt));
    }

    /// <summary>`offset - placementOrigin`: the piece's own attachment less its maker's, or its maker's alone (`:966-977`, `:1050-1061`).</summary>
    [TestCase(0f, null, 9f)]
    [TestCase(2f, null, 7f)]
    [TestCase(2f, 5f, 6f)]
    [TestCase(null, 5f, 4f)]
    public void Break_APieceWithAPlacementOrigin_IsSetDownByIt(float? makers, float? own, float up)
    {
        LooseProp[] pieces = Pieces(
            Model("break { \"model\" \"shard\" \"offset\" \"0 0 9\" }") with { PlacementOrigin = makers is { } at ? new Vector3(0f, 0f, at) : null },
            Model(string.Empty) with { PlacementOrigin = own is { } mine ? new Vector3(0f, 0f, mine) : null },
            Breaking(), out LooseProp maker);

        LooseProp piece = pieces.ShouldHaveSingleItem();
        Vector3.Transform(piece.Origin - maker.Origin, Quaternion.Inverse(maker.Orientation)).Z.ShouldBe(up, 0.001f);
    }

    /// <summary>
    /// `CreateNew` counts what breaks too, for it is released after its pieces are made: at a most of 2, one that breaks beside no other makes one piece.
    /// </summary>
    [TestCase("3", 2)]
    [TestCase("2", 1)]
    [TestCase("1", 0)]
    public void Break_WithTheirMostNearlyReached_MakesWhatThereIsRoomFor(string most, int made) =>
        Pieces(Model(Two), Model(string.Empty), Breaking(), conVar: ("cl_phys_props_max", most)).Length.ShouldBe(made);

    /// <summary>The watcher's own limit is of a list, and the server's of a frame, which lets one past it be made and starts none at it.</summary>
    [TestCase("props_break_max_pieces", "-1", false, 4)]
    [TestCase("props_break_max_pieces", "3", false, 3)]
    [TestCase("props_break_max_pieces", "0", false, 0)]
    [TestCase("props_break_max_pieces_perframe", "1", true, 2)]
    [TestCase("props_break_max_pieces_perframe", "0", true, 0)]
    public void Break_WithALimitOnPieces_StopsAtIt(string name, string value, bool servers, int made) =>
        Pieces(
            Model(Two + Two), Model(string.Empty), Breaking(), conVar: servers ? null : (name, value), says: servers ? [Sets(name, value)] : []).Length.ShouldBe(made);

    /// <summary>`GetModelIndex( … ) &lt;= 0`: the client makes nothing of a model the server has not precached.</summary>
    [TestCase(new[] { Can, "models/shard.mdl" }, 1, 2)]
    [TestCase(new[] { Can, "models/other.mdl" }, 1, 0)]
    [TestCase(new[] { "models/shard.mdl" }, 0, 0)]
    public void Precached_AModelTheServerNeverNamed_IsNotMade(string[] precached, int props, int pieces)
    {
        INetMessage table = SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, .. precached], maxEntries: 64);
        int stood = -1;
        LooseProp[] made = Pieces(Model(Two), Model(string.Empty), Breaking(), says: [table], before: now => stood = now.Count);

        (stood, made.Length).ShouldBe((props, pieces));
    }

    /// <summary>A `breakable_count` of two thousand million, of pieces that are not there, comes to an end; and of ones that are, at the most there can be.</summary>
    [TestCase("models/none.mdl", 0)]
    [TestCase(Sliver, 299)]
    public void Break_WithMorePiecesThanAnyoneCouldCount_Ends(string piece, int made)
    {
        PropData data = PropData.Read(path => path == "scripts/propdata.txt" ? Encoding.ASCII.GetBytes($"\"p\" {{ \"BreakableModels\" {{ \"Glass\" {{ \"{piece}\" \"1\" }} }} }}") : null);
        ClientPropSpawn spawn = Breaking() with
        {
            Settings = new PropSettings { Health = 1, PhysicsMode = 3, BreakableModel = "Glass", BreakableCount = 2_000_000_000 },
        };

        Pieces(Model(string.Empty), Model(string.Empty), spawn, data: data).Length.ShouldBe(made);
    }

    /// <summary>`AlignBoxes`: the piece's longest side lies along what was its maker's, and its next along the next.</summary>
    [TestCase(9f, 5f, 1f, 9f, 5f, 1f)]
    [TestCase(9f, 5f, 1f, 5f, 9f, 1f)]
    [TestCase(9f, 5f, 1f, 1f, 5f, 9f)]
    [TestCase(9f, 5f, 1f, 5f, 1f, 9f)]
    [TestCase(1f, 5f, 9f, 9f, 5f, 1f)]
    [TestCase(5f, 1f, 9f, 9f, 5f, 1f)]
    public void AlignBoxes_APieceOfAnotherShape_LiesAlongItsMaker(float x, float y, float z, float pieceX, float pieceY, float pieceZ)
    {
        Vector3 whole = new(x, y, z), piece = new(pieceX, pieceY, pieceZ);
        Quaternion turned = ClientProps.AlignBoxes(Quaternion.Identity, whole, piece);

        turned.Length().ShouldBe(1f, 1e-5f);
        foreach (float length in new[] { 9f, 5f, 1f })
        {
            MathF.Abs(Vector3.Dot(Vector3.Transform(Side(piece, length), turned), Side(whole, length))).ShouldBe(1f, 1e-5f, $"{length}");
        }

        static Vector3 Side(Vector3 box, float length) =>
            new(box.X.CompareTo(length) == 0 ? 1f : 0f, box.Y.CompareTo(length) == 0 ? 1f : 0f, box.Z.CompareTo(length) == 0 ? 1f : 0f);
    }

    /// <summary>`MatrixRot90` by hand: a quarter about the third axis, the piece's second side taken to the first, and the first to the second's back.</summary>
    [Test]
    public void AlignBoxes_OneQuarter_TurnsTheWayTheEngineDoes()
    {
        Quaternion turned = ClientProps.AlignBoxes(Quaternion.Identity, new Vector3(9f, 5f, 1f), new Vector3(5f, 9f, 1f));

        Vector3.Distance(Vector3.Transform(Vector3.UnitX, turned), Vector3.UnitY).ShouldBeLessThan(1e-5f);
        Vector3.Distance(Vector3.Transform(Vector3.UnitY, turned), -Vector3.UnitX).ShouldBeLessThan(1e-5f);
    }

    /// <summary>`if ( list[i].burstScale != 0.0 )`: 100 a second away from the middle where the block says nothing, over what the piece takes from its maker.</summary>
    [Test]
    public void Break_APieceWithNoBurstOfItsOwn_LeavesAtAHundred()
    {
        Vector3[] went = [.. new[] { string.Empty, "\"burst\" \"0\"", "\"burst\" \"250\"" }.Select(static burst =>
        {
            List<Vector3> places = [];
            Pieces(
                Model($"break {{ \"model\" \"shard\" \"health\" \"0\" \"offset\" \"0 0 9\" {burst} }}"), Model(string.Empty), Breaking(),
                after: now => places.AddRange(now.Select(static piece => piece.Origin)));
            return places[1] - places[0];
        })];

        // The next frame's one step, less a little for the drag.
        ((went[0] - went[1]).Length() / SyntheticEffects.Interval).ShouldBe(100f, 1f);
        ((went[2] - went[1]).Length() / SyntheticEffects.Interval).ShouldBe(250f, 2.5f);
    }

    /// <summary>`COLLISION_GROUP_DEBRIS`, where a prop of the map's is in `COLLISION_GROUP_PUSHAWAY`.</summary>
    [Test]
    public void SolidsInto_APiece_IsDebris()
    {
        List<int> groups = [];
        _ = Pieces(Model(Two), Model(string.Empty), Breaking(), after: null, solids: groups);

        groups.ShouldBe([1, 1]);
    }

    /// <summary>
    /// A gibbed man's pieces are `C_PhysPropClientside` too (`CreateGibsFromList`, `props_shared.cpp:1299-1460`): counted beside the map's own, held to the same
    /// two limits, and one there is no room for is neither simulated nor drawn.
    /// </summary>
    [TestCase("cl_phys_props_max", "300", false, 1, 4)]
    [TestCase("cl_phys_props_max", "3", false, 0, 3)]
    [TestCase("cl_phys_props_max", "3", false, 1, 2)]
    [TestCase("cl_phys_props_max", "0", false, 0, 0)]
    [TestCase("props_break_max_pieces", "1", false, 0, 1)]
    [TestCase("props_break_max_pieces_perframe", "2", true, 0, 3)]
    [TestCase("props_break_max_pieces_perframe", "0", true, 0, 0)]
    public void Arrive_AGibbedCorpse_ThrowsWhatThereIsRoomFor(string name, string value, bool servers, int props, int made)
    {
        CorpseBodies bodies = Bodies();
        PhysicsBreakPiece[] broken = [.. Enumerable.Repeat(new PhysicsBreakPiece("shard", 0f, 10f), 4)];
        CorpseBodies gibbed = new() { Geometry = bodies.Geometry, ClassModels = bodies.ClassModels, Gibs = _ => broken };
        ClientPhysicsLevel level = World(Silent(), [.. Enumerable.Range(0, props).Select(static at => Spawn(200f + (20f * at), 10f))]) with { Corpses = gibbed };
        int held = -1, drawn = -1;

        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Saying(DemoOfADeath(60f, 0f, gib: true), servers ? Sets(name, value) : Sets("sv_gravity", "800")),
            now =>
            {
                if (now.PlaybackTick == Death + 2)
                {
                    ClientCorpses corpses = ClientPhysics.Of(now)!.Corpses;
                    held = corpses.Bodies.Values.Count(static body => body.Ragdoll is not null);
                    List<SceneProp> scene = [];
                    RagdollProps.Fill(now.Corpses.All, now.PlaybackTick, gibbed.ClassModels()!, scene, gibsOf: gibbed.Gibs, intervalPerTick: SyntheticEffects.Interval);
                    scene.Count.ShouldBe(4, "the control: what he was blown into");
                    corpses.LeaveOutRefused(scene);
                    drawn = scene.Count;
                }
            },
            () => new ClientEntityList(static _ => false)
            {
                ClientConVars = asked => !servers && asked == name ? value : null,
                Physics = new ClientPhysics(() => level),
            });

        (held, drawn).ShouldBe((made, made));
    }

    /// <summary>
    /// `physenv->SetGravity( Vector( 0, 0, -GetCurrentGravity() ) )` at the level's start (`physics.cpp:177`), the server's; and
    /// `Simulate( frametime * cl_phys_timescale.GetFloat() )` (`:447`), the watcher's.
    /// </summary>
    [TestCase("800", null, 800f, 1f)]
    [TestCase("400", null, 400f, 1f)]
    [TestCase("800", "0.5", 800f, 0.5f)]
    [TestCase("inf", null, 800f, 1f)]
    public void Frame_AFallingProp_FallsByTheServersGravityAndTheWatchersClock(string server, string? watcher, float gravity, float scale)
    {
        List<float> heights = [];
        ClientPhysicsLevel level = World(Silent(), Spawn(0f, 400f));
        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Saying(Demo(60, []), Sets("sv_gravity", server)),
            now =>
            {
                if (ClientProps.Of(now) is { Count: > 0 } props)
                {
                    heights.Add(props.Props[0].Origin.Z);
                }
            },
            () => new ClientEntityList(static _ => false)
            {
                ClientConVars = name => name == "cl_phys_timescale" ? watcher : null,
                Physics = new ClientPhysics(() => level),
            });

        float seconds = 30 * SyntheticEffects.Interval * scale;
        (heights[0] - heights[30]).ShouldBe((gravity / 2f * seconds * seconds) + (gravity * seconds * SyntheticEffects.Interval), 12f);
    }

    /// <summary>A watcher's scale that is no number, or more than a second a frame, steps nothing, as `CPhysicsEnvironment::Simulate` refuses it: the can hangs.</summary>
    [TestCase("nan", false)]
    [TestCase("inf", false)]
    [TestCase("1000000000", true)]
    [TestCase("-1", false)]
    public void Frame_AScaleThatIsNoStep_LeavesThePropWhereItIs(string scale, bool counted)
    {
        ClientPhysicsLevel level = World(Silent(), Spawn(0f, 400f));
        using DemoHost host = SyntheticEffects.Played(Demo(60, []), null, () => new ClientEntityList(static _ => false)
        {
            ClientConVars = name => name == "cl_phys_timescale" ? scale : null,
            Physics = new ClientPhysics(() => level),
        });

        ClientProps.Of(host)!.Props.ShouldHaveSingleItem().Origin.Z.ShouldBe(400f);
        (ClientPhysics.Of(host)!.Steps > 0).ShouldBe(counted, "what is no number is no step");
    }

    /// <summary>With no install there is no surface to make anything of, and a prop falls like any other.</summary>
    [Test]
    public void Frame_APropWithNoSurfaces_Falls()
    {
        ClientPhysicsLevel fixture = World(Silent(), Spawn(0f, 400f));
        ClientPhysicsLevel level = ClientPhysicsLevel.Bare(new Tf2DemoSalvage.Animation.Animating.VphysicsSurfaceProps([])) with { Spawns = fixture.Spawns, Model = fixture.Model };
        using DemoHost host = SyntheticEffects.Played(Demo(60, []), null, () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level) });

        ClientProps.Of(host)!.Props.ShouldHaveSingleItem().Origin.Z.ShouldBeLessThan(200f);
    }

    /// <summary>A model whose solid has no size, beside a can, is no physics object, and the can falls and lies as if it were not there.</summary>
    [Test]
    public void Frame_APropOfNoSize_LeavesTheOthersAlone()
    {
        ClientPhysicsLevel fixture = World(Silent(), Spawn(0f, 60f), Spawn(4f, 70f) with { Model = Shard });
        ClientPropModel nothing = Model(string.Empty, half: 0f);
        ClientPhysicsLevel level = fixture with { Model = path => path == Shard ? nothing : fixture.Model(path) };
        using DemoHost host = SyntheticEffects.Played(Demo(), null, () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level) });

        LooseProp can = ClientProps.Of(host)!.Props[0];
        can.Model.ShouldBe(Can);
        can.Origin.Z.ShouldBeInRange(LoosePropFixture.Half, LoosePropFixture.Half + 0.6f);
        ClientProps.Of(host)!.Props.ShouldAllBe(static prop => float.IsFinite(prop.Origin.X + prop.Origin.Y + prop.Origin.Z + prop.Orientation.W));
    }

    /// <summary>
    /// "guess avg damage" (`physpropclientside.cpp:557-565`): 30 where the shot's type is `DMG_BULLET` and nothing more, 50 for any other. Of 60, one of the first
    /// leaves 30.
    /// </summary>
    [TestCase(2, 30)]
    [TestCase(2 | 4096, 10)]
    [TestCase(128, 10)]
    public void Impact_PastAPropWithHealth_TakesTheEnginesGuess(int damage, int left)
    {
        ClientPhysicsLevel level = World(Silent(), Spawn(40f, 60f, MapClientProps.StartAsleep) with { Settings = new PropSettings { Health = 60, PhysicsMode = 3 } });
        SyntheticEffects.Effect shot = new(100, "CTEEffectDispatch", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_vStart[0]"] = PropertyValue.FromFloat(20f), ["m_vStart[2]"] = PropertyValue.FromFloat(60f),
            ["m_vOrigin[0]"] = PropertyValue.FromFloat(60f), ["m_vOrigin[2]"] = PropertyValue.FromFloat(60f),
            ["m_iEffectName"] = PropertyValue.FromInt(1), ["entindex"] = PropertyValue.FromInt(0), ["m_nDamageType"] = PropertyValue.FromInt(damage),
        });
        ShotWorld shots = Shots();
        using DemoHost host = SyntheticEffects.Played(Demo(shot), null, () => new ClientEntityList(static _ => false)
        {
            TempEntities = new ClientShots(() => shots, static () => DemoAppearance.None),
            Physics = new ClientPhysics(() => level),
        });

        ClientProps.Of(host)!.Props.ShouldHaveSingleItem().Health.ShouldBe(left);
    }

    /// <summary>
    /// A blast's damage is the length of its trace, cut to a whole number, and its push 500 times it (`:541-550`): 20 away and 32 up is 37.7, and a thousand and
    /// sixteen hundred a second for ten kilograms.
    /// </summary>
    [TestCase(38, 1)]
    [TestCase(37, 0)]
    public void Blast_AtItsEdge_HurtsAndThrowsByItsTrace(int health, int left)
    {
        ClientPhysicsLevel level = World(Silent(), Spawn(0f, 60f, MapClientProps.StartAsleep) with { Settings = new PropSettings { Health = health, PhysicsMode = 3 } }) with
        {
            Model = static _ => Model(string.Empty),
        };
        List<Vector3> places = [];
        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Saying(Demo(), Sets("sv_gravity", "0")),
            now =>
            {
                ClientProps props = ClientProps.Of(now)!;
                if (now.PlaybackTick == Struck)
                {
                    props.Blast(now, props.Props[0].Origin - new Vector3(100f, 0f, 0f), 200, 40, static (_, _) => true);
                    props.Count.ShouldBe(left);
                }

                if (now.PlaybackTick is Struck or Struck + 1 && props.Count > 0)
                {
                    places.Add(props.Props[0].Origin);
                }
            },
            () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level) });

        if (left > 0)
        {
            Vector3 went = (places[1] - places[0]) / SyntheticEffects.Interval;
            went.X.ShouldBe(1000f, 10f);
            went.Z.ShouldBe(1600f, 16f);
        }
    }

    private static ShotWorld Shots() => new(
        new MapLevel(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], [])),
        new HitscanTracers(static _ => null), [])
    {
        Collide = static _ => new Animation.Animating.IvpStaticPropCollide(IvpTestSurface.Boxes((Vector3.Zero, new Vector3(0.1f))), "default"),
    };

    /// <summary>One that breaks at the first blow, beside where the shot goes.</summary>
    private static ClientPropSpawn Breaking() => Spawn(0f, 60f, MapClientProps.StartAsleep) with { Settings = new PropSettings { Health = 1, PhysicsMode = MapClientProps.Clientside } };

    private static LooseProp[] Pieces(
        ClientPropModel can, ClientPropModel shard, ClientPropSpawn spawn, (string Name, string Value)? conVar = null, INetMessage[]? says = null,
        PropData? data = null, Action<IReadOnlyList<LooseProp>>? before = null, Action<IReadOnlyList<LooseProp>>? after = null, List<int>? solids = null) =>
        Pieces(can, shard, spawn, out _, conVar, says, data, before, after, solids);

    /// <summary>What is left of a prop that hangs in the air, once it is shot through.</summary>
    private static LooseProp[] Pieces(
        ClientPropModel can, ClientPropModel shard, ClientPropSpawn spawn, out LooseProp maker, (string Name, string Value)? conVar = null, INetMessage[]? says = null,
        PropData? data = null, Action<IReadOnlyList<LooseProp>>? before = null, Action<IReadOnlyList<LooseProp>>? after = null, List<int>? solids = null)
    {
        ClientPhysicsLevel fixture = World(Silent(), spawn);
        ClientPhysicsLevel level = fixture with
        {
            Model = path => path switch { Can => can, Shard or Sliver => shard, _ => null },
            Data = data ?? fixture.Data,
        };
        ShotWorld shots = Shots();
        LooseProp? broken = null;
        LooseProp[] left = [];

        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Saying(Demo(Struck + 5, []), says is { Length: > 0 } ? says : [Sets("sv_gravity", "0")]),
            now =>
            {
                ClientProps props = ClientProps.Of(now)!;
                if (now.PlaybackTick == Struck - 1)
                {
                    before?.Invoke(props.Props);
                }

                if (now.PlaybackTick == Struck && props.Count > 0)
                {
                    broken = props.Props[0];
                    Vector3 end = broken.Origin + new Vector3(30f, 0f, 0f);
                    now.Entities!.TempEntities.ShouldBeOfType<ClientShots>().Strike(
                        now, 1, 0, 0, broken.Origin - new Vector3(30f, 0f, 0f), new MeleeHit(end, end, null, null, new BspTrace(1f, -1, default, false), -Vector3.UnitX));
                    left = [.. props.Props];
                    left.ShouldNotContain(prop => prop.Number == broken.Number, "the control: it broke");
                    List<SceneProp> met = [];
                    props.SolidsInto(met);
                    solids?.AddRange(met.Select(static prop => prop.Collision!.Value.CollisionGroup));
                }

                if (now.PlaybackTick is >= Struck and < Struck + 2)
                {
                    after?.Invoke(props.Props);
                }
            },
            () => new ClientEntityList(static _ => false)
            {
                TempEntities = new ClientShots(() => shots, static () => DemoAppearance.None),
                ClientConVars = name => conVar is { } set && set.Name == name ? set.Value : null,
                Physics = new ClientPhysics(() => level),
            });

        maker = broken ?? new LooseProp { Number = -1, Model = Can, Origin = default, Orientation = Quaternion.Identity, Spawn = spawn };
        return left;
    }
}
