using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What falls off a dying player (B1008): `C_TFRagdoll::CreateWearableGibs`, `C_TFPlayer::DropWearable`, `C_EconWearableGib`.</summary>
/// <remarks>
/// <code>
/// c_tf_player.cpp:7424-7426      no pieces, no hats
/// c_tf_player.cpp:7510-7535      GetWearable( i ) up; GetDropType() == ITEM_DROP_TYPE_DROP
/// c_tf_player.cpp:7544-7575      at the root bone; not outside the world, not in a wall
/// c_tf_player.cpp:7577-7620      thrown at 400 with a scatter, up to 2.5 % either way; one spin for all; the player's m_nSkin
/// econ_wearable.cpp:714-740      15 seconds, then one more fading
/// </code>
/// </remarks>
public sealed class FallenHatsConformanceTests
{
    private const int Falls = 30, Stays = 31, FallsToo = 32, Killed = 100, Wearer = 2;

    private const string Man = "models/player/soldier.mdl", Hat = SyntheticPlayer.CorpseHat;

    private const float HeadHeight = 70f;

    /// <summary>At the head of the man as he stood, turned as he was: his bone that the hat's first shared bone pairs with, and not the hat's own first.</summary>
    [Test]
    public void Thrown_AHatThatFalls_StartsAtTheHeadItWasOn()
    {
        SceneProp hat = Thrown(Corpse(Worn(Falls))).ShouldHaveSingleItem();

        (hat.Pose.X, hat.Pose.Y).ShouldBe((10f, 20f));
        hat.Pose.Z.ShouldBe(30f + HeadHeight, 0.01f);
        (hat.Pose.Pitch, hat.Pose.Yaw, hat.Pose.Roll).ShouldBe((0f, 90f, 0f));
        Thrown(Corpse(Worn(Falls)) with { Stood = (110f, 20f, 30f) }).ShouldHaveSingleItem().Pose.X.ShouldBe(110f, "where he was drawn (B1094)");
    }

    /// <summary>The player's own skin and team, the item for its paint, and no body group.</summary>
    [Test]
    public void Thrown_AHatThatFalls_HasThePlayersSkinAndItsItem()
    {
        SceneProp hat = Thrown(Corpse(Worn(Falls)) with { PlayerSkin = 1 }).ShouldHaveSingleItem();

        (hat.ModelPath, hat.ClassName, hat.Pose.Skin, hat.Pose.Body).ShouldBe((Hat, "C_EconWearableGib", 1, 0));
        (hat.TeamNumber, hat.OwnedBy, hat.GibItem?.DefinitionIndex, hat.ItemDefinitionIndex).ShouldBe((SceneTeams.Blu, Wearer, (int?)Falls, null));
    }

    /// <summary>The first he was given is the first made, and the list is kept from the last.</summary>
    [Test]
    public void Thrown_OfSeveral_AreTheOnesWhoseItemsFallInHisOwnOrder() =>
        Thrown(Corpse(Worn(FallsToo), Worn(Stays), Worn(Falls))).Select(static hat => hat.GibItem?.DefinitionIndex).ShouldBe([Falls, FallsToo]);

    [Test]
    public void Thrown_FromAManWhoseModelHasNoPieces_IsNothing() => Bodies(pieces: 0).Thrown(Corpse(Worn(Falls)), 0, Interval, ClientClock.None, null).ShouldBeEmpty();

    [Test]
    public void Thrown_OutsideTheWorld_IsNothing() => Thrown(Corpse(Worn(Falls)) with { Z = 16384f }).ShouldBeEmpty();

    /// <summary>The model's box where it would stand is asked about, past its owner.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Thrown_WhereItWouldStandInAWall_IsNothing(bool wall)
    {
        (int, Vector3, Vector3, Vector3) asked = default;
        int count = Bodies().Thrown(Corpse(Worn(Falls)), 0, Interval, ClientClock.None, (owner, at, mins, maxs) =>
        {
            asked = (owner, at, mins, maxs);
            return wall;
        }).Count;

        count.ShouldBe(wall ? 0 : 1);
        asked.Item1.ShouldBe(Wearer);
        asked.Item2.Z.ShouldBe(30f + HeadHeight, 0.01f);
        (asked.Item3, asked.Item4).ShouldBe((new Vector3(-30f), new Vector3(30f)));
    }

    /// <summary>A hull that goes nowhere is in an entity's box (`SOLID_BBOX`, 2) as long as the two overlap: the box is ten units off and ten either way.</summary>
    [TestCase(5f, false)]
    [TestCase(15f, true)]
    public void InSolid_ByAnEntitysBox_IsWhereTheTwoOverlap(float reach, bool met)
    {
        ShotWorld nowhere = new(
            new MapLevel(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], [])),
            new HitscanTracers(static _ => null), []);
        SceneProp box = new(9, "models/box.mdl", SceneModelKind.Studio, new ScenePose { X = 20f }, Collision: new SceneCollision(2, 0, 0));

        FlameTraces.InSolid(nowhere, [], [(box, new Vector3(10f, -10f, -10f), new Vector3(30f, 10f, 10f))], Vector3.Zero, new Vector3(-reach), new Vector3(reach))
            .ShouldBe(met);
    }

    /// <summary>And in a door as long as the two overlap: the slab is four units either way of the middle, and the hull twenty off. Nothing else is there.</summary>
    [TestCase(15f, true, false)]
    [TestCase(17f, true, true)]
    [TestCase(17f, false, false)]
    public void InSolid_ByADoor_IsWhereTheTwoOverlap(float reach, bool door, bool met)
    {
        ShotWorld world = new(RotatedBrushTraceConformanceTests.Level(), new HitscanTracers(static _ => null), []);
        SolidBrush[] doors = door ? [RotatedBrushTraceConformanceTests.Slab(0f, 0f, 0f)] : [];

        FlameTraces.InSolid(world, doors, [], new Vector3(20f, 0f, 0f), new Vector3(-reach), new Vector3(reach)).ShouldBe(met);
    }

    /// <summary>`Normalize( force + velocity )`, one up,500 capped at 400, each its own scatter; one spin, which is not the pieces'.</summary>
    [Test]
    public void Thrown_TwoHats_FlyApartAtOneSpeedWithOneSpin()
    {
        SceneRagdoll corpse = Corpse(Worn(FallsToo), Worn(Falls)) with { Force = (300f, -200f, 50f) };
        IReadOnlyList<SceneProp> hats = Thrown(corpse);

        hats.Count.ShouldBe(2);
        foreach (SceneProp hat in hats)
        {
            (float x, float y, float z) = hat.Force.ShouldNotBeNull();
            new Vector3(x, y, z).Length().ShouldBeInRange(399.99f * 0.975f, 400.01f * 1.025f);
            z.ShouldBeGreaterThan(0f);
        }

        hats[0].Force.ShouldNotBe(hats[1].Force);
        hats[0].RagdollVelocity.ShouldBe(hats[1].RagdollVelocity);
        hats[0].RagdollVelocity.ShouldNotBe(PlayerGibs.Spin(corpse), "CreatePlayerGibs runs, and draws, a second time");
    }

    /// <summary>
    /// It falls in the client's physics, is drawn where it is, whole for 15 seconds, fades through the next and is gone; and it is no
    /// `C_PhysPropClientside`, so it takes no room from one.
    /// </summary>
    [Test]
    public void Fill_AHatThatFell_IsDrawnWhereItIsUntilItHasFaded()
    {
        CorpseBodies bodies = Bodies();
        SceneProp hat = Thrown(Corpse(Worn(Falls))).ShouldHaveSingleItem();
        ClientPhysics physics = new(static () => null);
        IvpRagdollWorld world = ClientPhysicsLevel.Bare(new VphysicsSurfaceProps([])).Environment(Interval);
        Dictionary<int, ScenePose> seen = [];

        for (int tick = Killed; tick < Killed + 1100; tick++)
        {
            PhysicsFrame frame = new(tick, tick * Interval, Interval, Interval, ClientClock.None);
            if (tick == Killed)
            {
                physics.Corpses.Join(frame, bodies, hat, corpse: -1, RagdollProps.WearableFadeTime);
            }

            physics.Corpses.Begin(frame, bodies, world);
            physics.Corpses.Leave(frame, []);
            physics.Simulate(frame, world);
            physics.Corpses.Pieces.ShouldBe(0);

            List<SceneProp> drawn = [];
            physics.Corpses.Fill(drawn, frame);
            if (drawn.Count > 0)
            {
                seen[tick - Killed] = drawn.ShouldHaveSingleItem().Pose;
            }
        }

        seen[0].Z.ShouldBeGreaterThan(100f, "thrown up");
        seen[400].Z.ShouldBeLessThan(seen[200].Z, "and fell");
        (seen[999].RenderMode, seen[999].RenderAlpha).ShouldBe((0, (byte)255));

        // 15.51 seconds on: 0.49 of a second left, `alpha * 256`.
        (seen[1034].RenderMode, seen[1034].RenderAlpha).ShouldBe((2, (byte)125));
        seen.Keys.Max().ShouldBe(1066, "the last frame before 16 seconds");
        physics.Corpses.Bodies.ShouldBeEmpty();
    }

    /// <summary>One whose model has no physics is released as it is made (`c_tf_player.cpp:7610-7615`).</summary>
    [Test]
    public void Fill_AHatWithNoPhysics_IsNotDrawn()
    {
        CorpseBodies bodies = Bodies(solid: false);
        ClientPhysics physics = new(static () => null);
        PhysicsFrame frame = new(Killed, Killed * Interval, Interval, Interval, ClientClock.None);
        physics.Corpses.Join(frame, bodies, bodies.Thrown(Corpse(Worn(Falls)), 0, Interval, ClientClock.None, null).ShouldHaveSingleItem(), -1, RagdollProps.WearableFadeTime);
        physics.Corpses.Begin(frame, bodies, ClientPhysicsLevel.Bare(new VphysicsSurfaceProps([])).Environment(Interval));

        List<SceneProp> drawn = [];
        physics.Corpses.Fill(drawn, frame);
        drawn.ShouldBeEmpty();
    }

    /// <summary>Through a demo: a man dies in the hat of item 30, which falls, and the helmet of item 31, which stays; the drawn moment holds each once.</summary>
    [Test]
    public void PropsInto_AfterADeathInAHatThatFalls_HoldsTheHatApartFromTheCorpse()
    {
        List<ClientPhysics> clients = [];
        DemoMoments moments = Opened(110, clients);
        using DemoPlayback playback = moments.Playback;

        for (int tick = 1; tick <= 108; tick++)
        {
            moments.Run(tick, playing: true);
            playback.Render(ViewGates.Drawn);
        }

        List<SceneProp> props = [];
        moments.PropsInto(props);

        props.Where(static prop => prop.ClassName == RagdollProps.WearableGibClassName).Select(static prop => prop.ModelPath).ShouldBe([SyntheticPlayer.CorpseHat]);
        props.Where(static prop => prop.AttachedTo == RagdollProps.FirstCorpseEntityIndex).Select(static prop => prop.ModelPath)
            .ShouldBe([SyntheticPlayer.CorpseSecondHat], "the control: what stays on");
        clients.SelectMany(static client => client.Corpses.Bodies.Values).Where(static body => body.Wearable).Select(static body => body.FadeTime).Distinct()
            .ShouldBe([15f], "StartFadeOut( 15.0f )");
    }

    /// <summary>D270: after a jump back to while it falls it is where playing had it, and falls on through the same places.</summary>
    [Test]
    public void PropsInto_AfterAJumpBackToAHatThatFalls_HasItWherePlayingHadIt()
    {
        DemoMoments moments = Opened(200, []);
        using DemoPlayback playback = moments.Playback;
        Dictionary<int, ScenePose> played = [];
        int jumps = 0;
        moments.Jumps = () => jumps;
        for (int tick = 1; tick <= 180; tick++)
        {
            Keep(played, tick);
        }

        Dictionary<int, ScenePose> again = [];
        jumps++;
        for (int tick = 130; tick <= 150; tick++)
        {
            Keep(again, tick);
        }

        again.Count.ShouldBe(21, "the control: it is drawn at each");
        again.Values.Distinct().Count().ShouldBe(21, "the control: it is falling");
        foreach ((int tick, ScenePose pose) in again)
        {
            (pose.X, pose.Y, pose.Z, pose.Pitch, pose.Yaw, pose.Roll).ShouldBe(
                (played[tick].X, played[tick].Y, played[tick].Z, played[tick].Pitch, played[tick].Yaw, played[tick].Roll), $"at {tick}");
        }

        void Keep(Dictionary<int, ScenePose> into, int tick)
        {
            moments.Run(tick, playing: true);
            playback.Render(ViewGates.Drawn);
            List<SceneProp> props = [];
            moments.PropsInto(props);
            foreach (SceneProp hat in props.Where(static prop => prop.ClassName == RagdollProps.WearableGibClassName))
            {
                into[tick] = hat.Pose;
            }
        }
    }

    /// <summary>The demo of a man who dies in a hat that falls and a helmet that stays, open, with its physics.</summary>
    private static DemoMoments Opened(int last, List<ClientPhysics> clients)
    {
        CorpseBodies bodies = Bodies();
        ClientPhysicsLevel level = ClientPhysicsLevel.Bare(new VphysicsSurfaceProps([])) with { Corpses = bodies };
        DemoMoments moments = OpenedDemo.Moments(
            SyntheticPlayer.DemoOfACorpse(3, string.Empty, gear: true, turnsLater: [(last, 0f)]),
            () =>
            {
                clients.Add(new ClientPhysics(() => level));
                return new ClientEntityList(_ => false) { Physics = clients[^1] };
            });
        moments.ClassModels = bodies.ClassModels;
        moments.Items = bodies.Items;
        return moments;
    }

    /// <summary>
    /// It starts tilted as the wearable was, `pEntity->SetAbsAngles( pItem->GetAbsAngles() )` (`c_tf_player.cpp:7595`), and not only turned: a player
    /// pitched straight down has its forward axis pointing at the ground.
    /// </summary>
    [Test]
    public void Seed_AHatOfAManPitchedDown_IsPitchedAsHeWas()
    {
        CorpseBodies bodies = Bodies();
        SceneProp hat = Thrown(Corpse(Worn(Falls))).ShouldHaveSingleItem();

        CorpseSeed seed = bodies.Seed(hat with { Pose = hat.Pose with { Pitch = 90f, Yaw = 0f } }, Killed, Interval, ClientClock.None).ShouldNotBeNull();

        Vector3.Distance(Vector3.Transform(Vector3.UnitX, seed.Start[0].Orientation), -Vector3.UnitZ).ShouldBeLessThan(1e-3f);
    }

    /// <summary>
    /// It is still the player's (`SetOwnerEntity( this )`, `c_tf_player.cpp:7596`), so it is lit at his middle, wherever he now is (`econ_entity.cpp:1949-1962`),
    /// and without him where it lies.
    /// </summary>
    [TestCase(true, 500f, 341f)]
    [TestCase(false, 10f, 100f)]
    public void IlluminationPoint_AFallenHat_IsItsOwnersMiddle(bool present, float x, float z)
    {
        SceneProp hat = Thrown(Corpse(Worn(Falls))).ShouldHaveSingleItem();
        SceneProp owner = new(Wearer, Man, SceneModelKind.Studio, new ScenePose { X = 500f, Y = 20f, Z = 300f }, Collision: PlayerHull.Collision(0));
        SceneProp[] props = present ? [owner, hat] : [hat];
        EntityModelSet models = new();
        models.Add(props, Bodies().Geometry);
        models.Instances(props, [], seconds: 0d);

        (float atX, float _, float atZ) = models.IlluminationPoint(hat, hat.Pose);
        (atX, atZ).ShouldBe((x, z));
    }

    private const float Interval = 0.015f;

    private static IReadOnlyList<SceneProp> Thrown(SceneRagdoll corpse) => Bodies().Thrown(corpse, 0, Interval, ClientClock.None, null);

    /// <summary>A soldier of BLU's who died at (10, 20, 30) facing 90 degrees, in what the engine walks from the last.</summary>
    private static SceneRagdoll Corpse(params SceneWornItem[] gear) =>
        new(
            20, Serial: 1, PlayerClass: 3, Team: SceneTeams.Blu, 10f, 20f, 30f, Gib: false, Burning: false, FeignDeath: false, WasDisguised: false,
            FirstTick: Killed, LastTick: 5000, Yaw: 90f, PlayerIndex: Wearer)
        {
            Gear = gear,
        };

    private static SceneWornItem Worn(int item) =>
        new(Hat, item, Item: new SceneItem(7, "CTFWearable", item, new EconAttributeWire([], [], HasValidItemId: true), IsWeapon: false));

    /// <summary>A man whose head is over his pelvis, and hats of two bones, the second of them his head's.</summary>
    private static CorpseBodies Bodies(int pieces = 1, bool solid = true)
    {
        PropModels.ModelFrames boxed = LoosePropFixture.Bodies().Geometry(Man).ShouldNotBeNull();
        PropModels.SkinnedModel standing = SyntheticSkinnedModel.WithBones("bip_pelvis", "bip_head");
        PropModels.ModelFrames man = boxed with { Skinned = standing with { Bones = [standing.Bones[0], Up(standing.Bones[1], HeadHeight)] } };
        PropModels.ModelFrames hat = boxed with { Skinned = SyntheticSkinnedModel.WithBones("prp_hat", "bip_head"), Ragdoll = solid ? boxed.Ragdoll : null };
        PhysicsBreakPiece[] broken = [.. Enumerable.Repeat(new PhysicsBreakPiece("shard", 0f, 10f), pieces)];
        ItemSchema items = ItemSchema.Read(Encoding.UTF8.GetBytes(Schema));

        return new CorpseBodies
        {
            Geometry = path => path == Man ? man : hat,
            ClassModels = static () => static _ => Man,
            Items = () => items,
            Gibs = _ => broken,
        };

        static StudioBone Up(StudioBone bone, float up) =>
            bone with { Position = (0f, 0f, up), PoseToBone = new float[] { 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, -up } };
    }

    private const string Schema = """
        "items_game"
        {
            "items"
            {
                "30" { "name" "Falls" "drop_type" "drop" }
                "31" { "name" "Stays" "drop_type" "none" }
                "32" { "name" "Falls too" "drop_type" "drop" }
            }
        }
        """;
}
