using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Halloween's dead (B1305): who wears the Bombinomicon blows up where he lies (`c_tf_player.cpp:947-950`, `:1088-1107`, `:1402-1492`), and a zombie is
/// never in pieces (`:1224-1230`).
/// </summary>
public sealed class HalloweenDeadConformanceTests
{
    private const int Body = RagdollProps.FirstCorpseEntityIndex;
    private const int Pieces = 2;

    /// <summary>
    /// A whole one blows up when 1.2 seconds are gone, to be ash or not, and one that dissolves a frame later, for its first think only sets the time. Its
    /// pieces fly from where the player is, sixty inches up, and its blast is where the body fell to.
    /// </summary>
    [TestCase(0, false, 80)]
    [TestCase(0, true, 80)]
    [TestCase(SceneRagdoll.PlasmaDamage, false, 81)]
    public void Frame_AWholeWearerOfTheBombinomicon_BlowsUpWhereHeLies(int damage, bool ash, int thinks)
    {
        Dictionary<int, Seen> seen = [];
        DemoHost? kept = null;
        using DemoHost played = Played(damage, ash, wears: true, host =>
        {
            seen[host.PlaybackTick] = Look(host);
            kept = host.PlaybackTick == LoosePropFixture.Death + 40 ? host.Checkpoint() : kept;
        });

        int blown = seen.First(static one => one.Value.Corpses == 2).Key;

        // Its first think takes the first frame off; a sum of floats can need one more.
        (blown - LoosePropFixture.Death + 1).ShouldBeInRange(thinks, thinks + 1);
        (seen[blown - 1].Whole, seen[blown - 1].Gibs).ShouldBe((true, 0));
        (seen[blown].Whole, seen[blown].Gibs).ShouldBe((false, Pieces));

        SceneRagdoll lay = played.Corpses.All[0];
        SceneRagdoll pieces = played.Corpses.All[1];
        (lay.LastTick, pieces.FirstTick, pieces.BlownFrom, pieces.Gib, pieces.Dissolves, pieces.Z).ShouldBe((blown - 1, blown, 0, true, false, 60f));

        Vector3 blast = ClientPhysics.Of(played)!.Corpses.Blasts.ShouldHaveSingleItem().Value;
        (blast - seen[blown - 1].Root!.Value).Length().ShouldBeLessThan(3f);
        ClientPhysics.Of(played)!.Dissolves.HiddenAt(Body).ShouldBeNull("neither dissolved to the end nor turned to ash");
        ClientPhysics.Of(played)!.Dissolves.Count.ShouldBe(0);

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());

        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            Look(again).ShouldBe(seen[again.PlaybackTick]);
        }
    }

    /// <summary>
    /// One whose entity is deleted in the very tick his time is up does not, for the packet is read before the think; one only out of sight does, as the
    /// think list asks nothing of sight (`client_thinklist.cpp:266`), and his pieces are made.
    /// </summary>
    [TestCase(EntityUpdateType.Delete, 0, 1, 0)]
    [TestCase(EntityUpdateType.Delete, 1, 2, Pieces)]
    [TestCase(EntityUpdateType.Leave, -20, 2, Pieces)]
    public void Frame_AWearerWhoseEntityGoes_BlowsUpUnlessItIsDeletedFirst(EntityUpdateType how, int after, int corpses, int gibs)
    {
        int blown = 0;
        using DemoHost whole = Played(0, ash: false, wears: true, host => blown = blown == 0 && host.Corpses.All.Count == 2 ? host.PlaybackTick : blown);
        int made = 0;
        using DemoHost played = Played(
            0, ash: false, wears: true, host => made = host.PlaybackTick == blown + 2 ? ClientPhysics.Of(host)!.Corpses.Pieces : made, (blown + after, how));

        blown.ShouldBeGreaterThan(LoosePropFixture.Death, "the control");
        (played.Corpses.All.Count, made).ShouldBe((corpses, gibs));
    }

    /// <summary>The control: with nothing in the install the same man lies there.</summary>
    [Test]
    public void Frame_ADeadManWithoutIt_LiesThere()
    {
        using DemoHost played = Played(0, ash: false, wears: false, static _ => { });

        played.Corpses.All.Count.ShouldBe(1);
        ClientPhysics.Of(played)!.Corpses.Blasts.ShouldBeEmpty();
    }

    /// <summary>
    /// The Cow Mangler's charged shot blows him to pieces at once, with a blast, and 0.3 seconds later there is another instead of a dissolve: his first
    /// piece is there yet, so no more are made (`:1102`, `:1478-1492`).
    /// </summary>
    [Test]
    public void Frame_AWearerInPiecesThatWereToDissolve_BlastsTwiceAndDissolvesNone()
    {
        Dictionary<int, Seen> seen = [];
        int dissolving = 0;
        using DemoHost played = Played(SceneRagdoll.ChargedPlasmaDamage, ash: false, wears: true, host =>
        {
            seen[host.PlaybackTick] = Look(host);
            dissolving = Math.Max(dissolving, ClientPhysics.Of(host)!.Dissolves.Count);
        });

        int again = seen.First(static one => one.Value.Corpses == 2).Key;
        (again - LoosePropFixture.Death + 1).ShouldBeInRange(20, 21);
        seen[LoosePropFixture.Death].Gibs.ShouldBe(Pieces);
        seen[again].Gibs.ShouldBe(Pieces);
        dissolving.ShouldBe(0);
        IReadOnlyDictionary<int, Vector3> blasts = ClientPhysics.Of(played)!.Corpses.Blasts;
        (blasts.Count, blasts[0].Z, blasts[1]).ShouldBe((2, 60f, Vector3.Zero), "the second is at the map's origin: its entity was never put anywhere");
    }

    /// <summary>
    /// `m_vecForce *= 2.0f; m_vecForce.z *= 3.0f;` (`:1094-1095`): 100 along and 10 up is 200 along and 60 up, for one in pieces at once and for one that
    /// lay whole first, whose own force is gone where he played a death animation.
    /// </summary>
    [Test]
    public void Throw_OfAWearer_IsHarderAndHigher()
    {
        SceneRagdoll plain = new SceneRagdoll(7, 1, 3, 2, 0f, 0f, 0f, Gib: true, false, false, false, 1, 2) with { Force = (100f, 0f, 10f) };
        (float X, float Y, float Z) higher = PlayerGibs.Throw(plain with { Force = (200f, 0f, 60f) });

        PlayerGibs.Throw(plain with { Bombinomicon = true }).ShouldBe(higher);
        PlayerGibs.Throw(plain with { Bombinomicon = true, BlownFrom = 0 }).ShouldBe(higher);
        PlayerGibs.Throw(plain).ShouldNotBe(higher, "the control");

        SceneRagdoll animated = Enumerable.Range(0, 200)
            .Select(serial => plain with { Serial = serial, Bombinomicon = true, BlownFrom = 0, DamageCustom = 2, OnGround = true })
            .First(static corpse => RagdollDeath.SequenceFor(corpse with { Gib = false, BlownFrom = null }) is not null);
        PlayerGibs.Throw(animated).ShouldBe(PlayerGibs.Throw(plain with { Force = null }));
    }

    /// <summary>A zombie is left whole whatever was sent, in a zombie's skin: 4 on, or 22 for a spy's (`:723-726`, `:7731-7748`).</summary>
    [TestCase(3, SceneTeams.Red, 4)]
    [TestCase(3, SceneTeams.Blu, 5)]
    [TestCase(8, SceneTeams.Red, 22)]
    public void AtHalloween_AZombie_IsWholeAndInAZombiesSkin(int playerClass, int team, int skin)
    {
        SceneRagdoll sent = new(7, 1, playerClass, team, 0f, 0f, 0f, Gib: true, false, false, false, 1, 2);

        SceneRagdoll zombie = sent.AtHalloween(zombie: true, bombinomicon: false);

        (zombie.Gib, sent.AtHalloween(zombie: false, bombinomicon: false).Gib).ShouldBe((false, true));
        RagdollAppearance.Of(zombie, static _ => "models/player/any.mdl").Skin.ShouldBe(skin);
    }

    /// <summary>What there is of him in one frame.</summary>
    private readonly record struct Seen(int Corpses, bool Whole, int Gibs, Vector3? Root);

    private static Seen Look(DemoHost host)
    {
        ClientCorpses corpses = ClientPhysics.Of(host)!.Corpses;
        return new Seen(host.Corpses.All.Count, corpses.Bodies.ContainsKey(Body), corpses.Pieces, corpses.Root(Body));
    }

    private static DemoHost Played(int damage, bool ash, bool wears, Action<DemoHost> eachFrame, (int Tick, EntityUpdateType How)? goes = null)
    {
        CorpseBodies whole = LoosePropFixture.Bodies();
        PhysicsBreakPiece[] broken = [.. Enumerable.Repeat(new PhysicsBreakPiece("shard", 0f, 10f), Pieces)];
        CorpseBodies bodies = new() { Geometry = whole.Geometry, ClassModels = whole.ClassModels, Gibs = _ => broken };
        ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent()) with { Corpses = bodies };
        SyntheticInstall install = new() { Hooked = wears ? "bombinomicon_effect_on_death" : null };

        return SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(60f, 0f, gib: false, [("m_iDamageCustom", damage), ("m_bBecomeAsh", ash ? 1 : 0)], goes ?? (LoosePropFixture.Gone, EntityUpdateType.Delete)),
            eachFrame,
            () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level), Install = () => install });
    }
}
