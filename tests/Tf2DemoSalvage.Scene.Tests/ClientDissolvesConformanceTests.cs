using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The dead a plasma weapon killed and those who burn to ash: `C_TFRagdoll::ClientThink` (`c_tf_player.cpp:1402-1507`) and `C_EntityDissolve`
/// (`c_entitydissolve.cpp`), B1303.
/// </summary>
/// <remarks>
/// Each is played through a host from a demo made here: a red soldier dies at tick 250, sixty inches over a floor, of three jointed boxes of flesh.
/// <code>
/// the frame of the death     its think begins the dissolve; it is drawn as it is
/// the next                   the dissolve's own first think: the controller, and the color
/// over 2 seconds             EF_NODRAW
/// </code>
/// </remarks>
public sealed class ClientDissolvesConformanceTests
{
    private const float Interval = SyntheticEffects.Interval;

    /// <summary>What a red man leaves is blue: `TF_PARTICLE_WEAPON_BLUE_1 * 255`.</summary>
    private static readonly Vector3 _blue = new(87.975f, 132.6f, 161.925f);

    private const int Body = RagdollProps.FirstCorpseEntityIndex;

    /// <summary>
    /// A Cow Mangler's kill: it goes black in a second, rises a little faster than nothing pulls it, fades in the
    /// last tenth of the second second and is gone; and a host resumed in the middle does the same.
    /// </summary>
    [Test]
    public void Frame_APlasmaKill_BlackensRisesAndIsGone()
    {
        Dictionary<int, Seen> seen = [];
        List<string> drawn = [];
        DemoHost? kept = null;
        using DemoHost played = Played(Death(gib: false, SceneRagdoll.PlasmaDamage), LoosePropFixture.JointedBodies(), host =>
        {
            drawn.Add(Drawn(host));
            seen[host.PlaybackTick] = Look(host);
            kept = host.PlaybackTick == LoosePropFixture.Death + 60 ? host.Checkpoint() : kept;
        });

        const int Dies = LoosePropFixture.Death;
        seen.Where(static one => one.Value.Begun).Select(static one => one.Key).ShouldBe([Dies]);
        seen[Dies].Pose.RenderMode.ShouldBe(RenderModes.Normal);

        // Halfway to black at half a second: 33 ticks and a bit.
        float age = 33 * Interval;
        seen[Dies + 33].Pose.RenderMode.ShouldBe(RenderModes.TransColor);
        seen[Dies + 33].Pose.RenderAlpha.ShouldBe((byte)255);
        (byte red, byte green, byte blue) = seen[Dies + 33].Pose.RenderColor;
        (new Vector3(red, green, blue) - (_blue * (1f - age))).Length().ShouldBeLessThan(2f);
        seen[Dies + 80].Pose.RenderColor.ShouldBe(((byte)0, (byte)0, (byte)0));

        // 0.05 seconds into the tenth.
        seen[Dies + 130].Pose.RenderAlpha.ShouldBeInRange((byte)110, (byte)135);

        int gone = seen.First(static one => one.Value.Hidden is not null).Key;
        (gone - Dies).ShouldBe((int)(2f / Interval) + 1);
        (seen[gone].Pose.RenderMode, seen[gone].Pose.NoShadow, seen[gone - 1].Pose.NoShadow).ShouldBe((RenderModes.None, true, false));
        seen[gone].Hidden.ShouldBe((gone, false));

        // Two hundredths of 800 more than its weight, for two seconds from what one step of falling left it: half of 16 t² less some 12 t.
        float rose = seen[gone - 1].Height!.Value - seen[Dies].Height!.Value;
        rose.ShouldBeInRange(0f, 16f);
        seen[gone - 1].Height!.Value.ShouldBeGreaterThan(seen[Dies + 60].Height!.Value, "it goes up");

        using DemoHost falls = Played(Death(gib: false, 0), LoosePropFixture.JointedBodies(), host => seen[host.PlaybackTick] = Look(host));
        seen[gone - 1].Height!.Value.ShouldBeLessThan(20f, "the control: another man is on the floor");
        seen[gone].Hidden.ShouldBeNull();

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        List<string> resumed = [];

        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            resumed.Add(Drawn(again));
        }

        // Where it is, how it looks, and every box its sparks come from, frame by frame.
        resumed.ShouldBe(drawn.Skip(drawn.Count - resumed.Count));
        resumed[0].ShouldNotBe(resumed[1], "the control: it moves");
    }

    /// <summary>All a frame drew of it.</summary>
    private static string Drawn(DemoHost host)
    {
        ClientDissolves dissolves = ClientPhysics.Of(host)!.Dissolves;
        return $"{host.PlaybackTick} {Look(host)} {dissolves.Dropped} {string.Join('|', dissolves.Draws.Select(static draw => $"{draw.Tick} {draw.Age} {string.Join(',', draw.Boxes)}"))}";
    }

    /// <summary>What he wears dissolves with him, each from its own boxes, and is hidden with him (`c_tf_player.cpp:1414-1425`).</summary>
    [Test]
    public void Frame_APlasmaKillInHats_DissolvesThemToo()
    {
        HashSet<int> drawn = [];
        using DemoHost played = Played(
            SyntheticPlayer.DemoOfACorpse(3, string.Empty, gear: true, damageCustom: SceneRagdoll.PlasmaDamage), LoosePropFixture.JointedBodies(),
            host => drawn.UnionWith(ClientPhysics.Of(host)!.Dissolves.Draws.Select(static draw => draw.Entity)));

        IReadOnlyList<SceneProp> worn = ClientPhysics.Of(played)!.Corpses.Outfits[0].Worn;
        worn.Count.ShouldBeGreaterThan(0, "the control: he wears something");
        drawn.Order().ShouldBe(worn.Select(static hat => hat.EntityIndex).Prepend(Body).Order());
        ClientPhysics.Of(played)!.Dissolves.Count.ShouldBe(drawn.Count, "the demo ends before it is over");

        List<SceneProp> props = [.. worn];
        ClientPhysics.Of(played)!.Dissolves.Dress(props);
        props.ShouldAllBe(static hat => hat.Pose.RenderMode == RenderModes.TransColor);
    }

    /// <summary>
    /// Every corpse there is room for has numbers of its own for its pieces and for what it wears, and none of them an arrow's or a shield's: what is
    /// kept by number, a look or a skeleton, is nobody else's.
    /// </summary>
    [Test]
    public void GibEntityIndex_OfTheLastCorpseThereIsRoomFor_IsNobodyElses()
    {
        const int Corpses = ViewmodelScene.ArmsEntityIndex - RagdollProps.FirstCorpseEntityIndex;

        RagdollProps.GibEntityIndex(0, 0).ShouldBeGreaterThanOrEqualTo(BoltImpacts.FirstArrowEntityIndex + 1024);
        RagdollProps.GibEntityIndex(Corpses - 1, RagdollProps.MaximumGibsPerCorpse - 1).ShouldBeLessThan(RagdollProps.FirstWornEntityIndex);
        (RagdollProps.FirstWornEntityIndex + (Corpses * 8)).ShouldBeLessThanOrEqualTo(ResistShields.FirstEntityIndex);
    }

    /// <summary>One sent as in pieces is whole all the same; every frame of it is drawn from its boxes where they stand, what was drawn is kept for as long as a spark lives, and it ends with it.</summary>
    [Test]
    public void Frame_APlasmaKill_IsDrawnFromItsBoxesEachFrame()
    {
        int most = 0;
        List<DissolveDraw> drawn = [];
        using DemoHost played = Played(Death(gib: true, SceneRagdoll.PlasmaDamage), LoosePropFixture.JointedBodies(), host =>
        {
            ClientDissolves dissolves = ClientPhysics.Of(host)!.Dissolves;
            most = Math.Max(most, dissolves.Draws.Count);
            drawn.AddRange(dissolves.Draws.Where(draw => draw.Tick == host.PlaybackTick));

            if (dissolves.Draws.Count > 0 && dissolves.Draws[^1].Tick == host.PlaybackTick)
            {
                ModelHitbox box = dissolves.Draws[^1].Boxes[0];
                (box.Within(new Vector3(0.5f)) - ClientPhysics.Of(host)!.Corpses.Root(Body)!.Value).Length().ShouldBeLessThan(0.01f);
            }
        });

        drawn.Select(static draw => draw.Tick).ShouldBe(Enumerable.Range(LoosePropFixture.Death, (int)(2f / Interval) + 1));
        drawn.ShouldAllBe(static draw => draw.Boxes.Count == 3 && draw.Entity == Body);
        drawn[0].Age.ShouldBe(0f);
        drawn[^1].Age.ShouldBeLessThanOrEqualTo(2f);
        most.ShouldBe((int)(1.1f / Interval) + 1);
        ClientPhysics.Of(played)!.Dissolves.Draws.ShouldBeEmpty();
        ClientPhysics.Of(played)!.Dissolves.Dropped.ShouldBe(drawn.Count);
    }

    /// <summary>One to be ash lies there for half a second and is hidden, and nothing dissolves it, not even plasma.</summary>
    [TestCase(0)]
    [TestCase(SceneRagdoll.PlasmaDamage)]
    public void Frame_OneToBeAsh_IsHiddenInHalfASecond(int damage)
    {
        List<int> begun = [];
        List<int> hidden = [];
        using DemoHost played = Played(Death(gib: false, damage, ash: true), LoosePropFixture.JointedBodies(), host =>
        {
            Seen now = Look(host);

            if (now.Begun)
            {
                begun.Add(host.PlaybackTick);
            }

            if (now.Hidden is { } since)
            {
                hidden.Add(host.PlaybackTick);
                since.ShouldBe((hidden[0], true));
                now.Pose.RenderMode.ShouldBe(RenderModes.None);
            }
        });

        begun.ShouldBeEmpty();

        // Its first think takes the first frame off, so the 34th of 0.015 seconds is past half of one.
        hidden[0].ShouldBe(LoosePropFixture.Death + 33);
        ClientPhysics.Of(played)!.Dissolves.Draws.ShouldBeEmpty();
    }

    /// <summary>The Cow Mangler's charged shot, sent as one left whole: in pieces, which dissolve from three tenths of a second on.</summary>
    [Test]
    public void Frame_AChargedPlasmaKill_DissolvesItsPieces()
    {
        CorpseBodies whole = LoosePropFixture.Bodies();
        PhysicsBreakPiece[] broken = [new("shard", 0f, 10f), new("shard", 0f, 10f)];
        List<DissolveDraw> drawn = [];

        // A piece is one bone, baked where it stands.
        PropModels.ModelFrames rigid = whole.Geometry(string.Empty)! with
        {
            Skinned = null,
            BakedBones = [[1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f]],
            Hitboxes = [[new StudioHitbox(0, 0, new Vector3(-2f), new Vector3(2f), 0x40000000)]],
        };
        CorpseBodies pieces = new() { Geometry = path => path.Contains("shard", StringComparison.Ordinal) ? rigid : whole.Geometry(path), ClassModels = whole.ClassModels, Gibs = _ => broken };
        List<int> begun = [];
        List<(int Tick, int Count)> counts = [];
        using DemoHost played = Played(Death(gib: false, SceneRagdoll.ChargedPlasmaDamage), pieces, host =>
        {
            ClientPhysics physics = ClientPhysics.Of(host)!;
            begun.AddRange(physics.Dissolves.Begun);
            counts.Add((host.PlaybackTick, physics.Dissolves.Count));

            foreach (DissolveDraw draw in physics.Dissolves.Draws.Where(draw => draw.Tick == host.PlaybackTick))
            {
                drawn.Add(draw);
                (draw.Boxes.ShouldHaveSingleItem().Within(new Vector3(0.5f)) - physics.Corpses.Root(draw.Entity)!.Value).Length().ShouldBeLessThan(0.01f);
            }

            if (host.PlaybackTick == LoosePropFixture.Death)
            {
                physics.Corpses.Bodies.Values.Count(static body => body.Gib).ShouldBe(2);
            }
        });

        begun.ShouldBeEmpty("its sound is a whole one's");
        List<int> dissolving = [.. counts.Where(static one => one.Count == 2).Select(static one => one.Tick)];
        (dissolving[0] - LoosePropFixture.Death).ShouldBeInRange(19, 20);
        dissolving.Count.ShouldBe((int)(2f / Interval) + 1);
        counts.ShouldAllBe(static one => one.Count == 0 || one.Count == 2);
        drawn.Count.ShouldBe(2 * dissolving.Count, "each piece from its own box, in each frame of it");
        ClientPhysics.Of(played)!.Dissolves.HiddenAt(ClientPhysics.Of(played)!.Corpses.Bodies.Keys.First()).ShouldBe((dissolving[^1] + 1, false));
    }

    /// <summary>`OnDataChanged` (`c_tf_player.cpp:1202-1222`): what a plasma kill makes of the flag it is sent, and who does not dissolve.</summary>
    [TestCase(SceneRagdoll.PlasmaDamage, true, false)]
    [TestCase(SceneRagdoll.ChargedPlasmaDamage, false, true)]
    [TestCase(null, true, true)]
    [TestCase(20, false, false)]
    public void Gibbed_ByItsDamage_IsTheEngines(int? damage, bool sent, bool expected) => SceneRagdoll.Gibbed(damage, sent).ShouldBe(expected);

    /// <summary>A giant robot and one to be ash do not, nor one killed by anything else.</summary>
    [Test]
    public void Dissolves_ByWhoAndWhat_IsPlasmasOnly()
    {
        SceneRagdoll killed = Corpse(SceneRagdoll.PlasmaDamage);

        killed.Dissolves.ShouldBeTrue();
        (killed with { DamageCustom = SceneRagdoll.ChargedPlasmaDamage }).Dissolves.ShouldBeTrue();
        (killed with { Ash = true }).Dissolves.ShouldBeFalse();
        (killed with { MiniBoss = true }).Dissolves.ShouldBeFalse();
        Corpse(45).Dissolves.ShouldBeFalse();
        Corpse(48).Dissolves.ShouldBeFalse();
    }

    /// <summary>`dieviolent`, one time in four as any other, and in the air too (`c_tf_player.cpp:817-839`); one in pieces plays nothing.</summary>
    [Test]
    public void SequenceFor_OneThatDissolves_IsItsOwnInTheAirToo()
    {
        List<string?> whole = [.. Enumerable.Range(0, 2000).Select(static serial => RagdollDeath.SequenceFor(Corpse(SceneRagdoll.PlasmaDamage) with { Serial = serial }))];

        whole.Where(static name => name is not null).Distinct().ShouldBe([RagdollDeath.DissolveSequence]);
        (whole.Count(static name => name is not null) / 2000f).ShouldBe(0.25f, 0.04f);
        Enumerable.Range(0, 200)
            .Select(static serial => RagdollDeath.SequenceFor(Corpse(SceneRagdoll.ChargedPlasmaDamage) with { Serial = serial, Gib = true, OnGround = true }))
            .Distinct().ShouldBe([null]);
    }

    /// <summary>`GetFadeInPercentage` and the two ways out (`c_entitydissolve.cpp:431-501`), at their edges.</summary>
    [Test]
    public void FadeIn_AndTheWaysOut_AreTheEnginesAtTheirEdges()
    {
        (ClientDissolves.FadeIn(0f), ClientDissolves.FadeIn(0.25f), ClientDissolves.FadeIn(1f), ClientDissolves.FadeIn(1.7f)).ShouldBe((1f, 0.25f, 1f, 1f));
        ClientDissolves.FadeIn(-0.1f).ShouldBe(0f, "the clock can go back");
        ClientDissolves.ModelFadeOut(1.9f).ShouldBe(1f);
        ClientDissolves.ModelFadeOut(1.95f).ShouldBe(0.5f, 1e-4f);
        ClientDissolves.ModelFadeOut(2.01f).ShouldBe(0f);
        (ClientDissolves.Over(2f), ClientDissolves.Over(2.001f)).ShouldBe((false, true));
    }

    /// <summary>`Simulate`: 1.02 of gravity up, and one that would go faster than 50 is slowed to it, by no more than 40 a step.</summary>
    [Test]
    public void Simulate_ByItsSpeed_IsLiftedAndHeldToFifty()
    {
        DissolveMotion motion = new() { Gravity = 800f };

        motion.Simulate(Vector3.Zero, Interval).ShouldBe(new Vector3(0f, 0f, 816f));

        // Going sideways at 500, and up by what this step lifts.
        Vector3 fast = new Vector3(500f, 0f, 0f) + (motion.Simulate(new Vector3(500f, 0f, 0f), Interval) * Interval);
        fast.Length().ShouldBe(MathF.Sqrt((500f * 500f) + (816f * Interval * 816f * Interval)) - 40f, 0.01f);

        Vector3 near = new Vector3(60f, 0f, 0f) + (motion.Simulate(new Vector3(60f, 0f, 0f), Interval) * Interval);
        near.Length().ShouldBe(50f, 0.01f);
    }

    /// <summary>A hitbox seen from along its first axis: its other two sides, twice their half each way, and no side under ten.</summary>
    [Test]
    public void Facing_ABoxFromAlongItsLength_IsItsOtherTwoSides()
    {
        ModelHitbox box = ModelHitbox.At(new Vector3(-10f, -4f, -1f), new Vector3(10f, 4f, 1f), new Vector3(100f, 0f, 50f));

        (Vector3 middle, Vector3 across, Vector3 up) = DissolveEffects.Facing(box, new Vector3(500f, 0f, 50f));

        middle.ShouldBe(new Vector3(100f, 0f, 50f));
        across.ShouldBe(new Vector3(0f, 8f, 0f));
        up.ShouldBe(new Vector3(0f, 0f, 5f));

        // From above, the third is the one that points at the view, and the first two are seen.
        (_, across, up) = DissolveEffects.Facing(box, new Vector3(100f, 0f, 900f));
        across.ShouldBe(new Vector3(20f, 0f, 0f));
        up.ShouldBe(new Vector3(0f, 8f, 0f));
    }

    /// <summary>
    /// What one box throws off by its age: in the first third of a second sparks alone, small and twice as long; once it is black three glows as well; and
    /// all a quarter smaller in the very first frame.
    /// </summary>
    [TestCase(0f, 3, 3, 0.4f, 6)]
    [TestCase(0.2f, 0, 2, 0.8f, 0)]
    [TestCase(0.5f, 1, 4, 0.4f, 8)]
    [TestCase(1.5f, 3, 4, 0.4f, 8)]
    public void Create_OfABoxByItsAge_IsTheEnginesSparksAndGlows(float age, int glows, int spark, float die, int glow)
    {
        DissolveDraw drawn = new(5, Body, age, _blue, new Vector3(1f, 2f, 3f), [ModelHitbox.At(new Vector3(-4f), new Vector3(4f), Vector3.Zero)]);

        ImpactEmitter emitter = DissolveEffects.Create(drawn, new Vector3(100f, 0f, 0f), -Vector3.UnitX, static (least, _) => least)
            .Emitters.ShouldHaveSingleItem();

        emitter.SortOrigin.ShouldBe(new Vector3(1f, 2f, 3f));
        List<ImpactParticle> sparks = [.. emitter.Particles.Where(static one => one.Material == ImpactEffects.Spark)];
        List<ImpactParticle> halos = [.. emitter.Particles.Where(static one => one.Material == DissolveEffects.Glow)];
        sparks.Count.ShouldBe(2, "each of its two tries, with a die that never misses");
        halos.Count.ShouldBe(glows);
        sparks.ShouldAllBe(one => one.StartSize == spark && MathF.Abs(one.DieTime - die) < 1e-5f && one.Velocity == new Vector3(-4f, -4f, 16f));
        sparks.Select(static one => (one.Colour, one.StartAlpha, one.EndAlpha, one.EndSize)).Distinct().ShouldBe([((87, 132, 161), 255, 0, 0)]);
        halos.Select(static one => (one.StartSize, one.DieTime, one.Velocity)).ShouldBe(
            Enumerable.Repeat(((byte)glow, 0.1f, new Vector3(-4f, -4f, -64f)), glows));

        // Its place: three quarters of its half to one side and as much down, and along the view by eight less what it has to come yet of thirty-two.
        float along = age is > 0f and < 1f ? age : 1f;
        Vector3 at = new(-(8f - ((1f - along) * 32f)), 8f * 0.75f * -0.5f, 8f * 0.75f * -0.5f);
        sparks.ShouldAllBe(one => (one.Position - at).Length() < 1e-4f);
    }

    /// <summary>A third of the tries make no spark: `RandomInt( 0, 2 ) != 0` goes on to the next.</summary>
    [Test]
    public void Create_WhereTheDieSaysNot_MakesNoSpark() =>
        DissolveEffects.Create(
            new DissolveDraw(5, Body, 0.2f, _blue, Vector3.Zero, [ModelHitbox.At(-Vector3.One, Vector3.One, Vector3.Zero)]),
            new Vector3(100f, 0f, 0f), -Vector3.UnitX, static (least, most) => (least + most) * 0.5f).Finished.ShouldBeTrue();

    /// <summary>What a frame left of the first corpse.</summary>
    private sealed record Seen(bool Begun, float? Height, ScenePose Pose, (int Tick, bool Ash)? Hidden);

    private static Seen Look(DemoHost host)
    {
        ClientPhysics physics = ClientPhysics.Of(host)!;
        List<SceneProp> props = [new SceneProp(Body, "models/player/soldier.mdl", SceneModelKind.Studio, new ScenePose())];
        physics.Dissolves.Dress(props);
        return new Seen(physics.Dissolves.Begun.Count > 0, physics.Corpses.Root(Body)?.Z, props[0].Pose, physics.Dissolves.HiddenAt(Body));
    }

    private static byte[] Death(bool gib, int damage, bool ash = false) =>
        LoosePropFixture.DemoOfADeath(60f, 0f, gib, [("m_iDamageCustom", damage), ("m_bBecomeAsh", ash ? 1 : 0)]);

    private static DemoHost Played(byte[] demo, CorpseBodies bodies, Action<DemoHost> eachFrame)
    {
        ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent()) with { Corpses = bodies };
        return SyntheticEffects.Played(demo, eachFrame, () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level) });
    }

    private static SceneRagdoll Corpse(int damage) => new(
        90, 1, 3, 2, 0f, 0f, 0f, Gib: false, Burning: false, FeignDeath: false, WasDisguised: false, FirstTick: 100, LastTick: 300, DamageCustom: damage);
}
