using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.ProjectedShadows;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The drawn props as the client shadow manager reads them: <c>C_BaseEntity::ShadowCastType</c>
/// (`c_baseentity.cpp:1502-1509`) and <c>C_TFPlayer</c>'s overrides (`c_tf_player.cpp:9255-9303`) (B702, finding 107).
/// </summary>
/// <remarks>Every prop's render bounds are (−10, −10, 0)–(10, 10, 72) here, so a change is the gather's.</remarks>
public sealed class ShadowEntitiesConformanceTests
{
    private static readonly (Vector3 Min, Vector3 Max) Bounds = (new Vector3(-10f, -10f, 0f), new Vector3(10f, 10f, 72f));

    private static SceneProp Prop(int index, SceneModelKind kind = SceneModelKind.Studio, int? attachedTo = null, int? firstTick = null) =>
        new(index, "models/x.mdl", kind, new ScenePose { X = 1f, Y = 2f, Z = 3f, Yaw = 90f, Sequence = 4, Cycle = 0.25f },
            AttachedTo: attachedTo, FirstTick: firstTick);

    /// <summary>A prop's wire sequence and cycle, for a gather with no posed model set.</summary>
    private static (int Sequence, float Cycle) Wire(SceneProp prop) => (prop.Pose.Sequence, prop.Pose.Cycle);

    private static List<ShadowEntity> Gather(IReadOnlyList<SceneProp> drawn, params int[] players) =>
        Gather(drawn, _ => false, players);

    private static List<ShadowEntity> Gather(IReadOnlyList<SceneProp> drawn, Func<SceneProp, bool> animates, params int[] players) =>
        Gather(drawn, animates, _ => null, players);

    private static List<ShadowEntity> Gather(
        IReadOnlyList<SceneProp> drawn, Func<SceneProp, bool> animates, Func<SceneProp, ShadowPhysics?> physics, params int[] players)
    {
        List<ShadowEntity> into = [];
        new ShadowEntities().Gather(
            drawn, players.Contains, _ => Bounds, animates, prop => (byte)prop.EntityIndex, physics, Wire, Place(drawn), Held(drawn), default, into);
        return into;
    }

    /// <summary>The frame's props by entity.</summary>
    private static Func<int, SceneProp?> Held(IReadOnlyList<SceneProp> held) =>
        index => held.FirstOrDefault(prop => prop.EntityIndex == index);

    /// <summary>Where a prop stands among the props held: null when a parent of it is not one.</summary>
    private static Func<SceneProp, ScenePose?> Place(IReadOnlyList<SceneProp> held)
    {
        EntityModelSet models = new();
        models.PlaceFrame(held);
        return models.PlaceOf;
    }

    /// <remarks>
    /// **The blob for a player** — `cl_blobbyshadows` (`c_tf_player.cpp:9274`), or `r_shadowrendertotexture 0`, which makes
    /// every render-to-texture shadow simple (`GetActualShadowCastType`, `clientshadowmgr.cpp:2217-2236`): its bounds are
    /// the collision box, TF2's hull (−24, −24, 0)–(24, 24, 82), 62 high ducked (`:9281-9289`, `tf_gamerules.cpp:1310-1324`),
    /// not the fattened render bounds, and it is cast straight down (`:9317-9324`). With render-to-texture off a prop is
    /// simple too, on its own bounds and the shared direction.
    /// </remarks>
    [Test]
    public void Gather_ABlobbyPlayerAndRenderToTextureOff_CastSimpleOnTheHullStraightDown()
    {
        SceneProp standing = Prop(1);
        SceneProp ducked = Prop(2) with { Collision = PlayerHull.Collision(PlayerHull.DuckingFlag) };

        // The hull carries his scale already, so a pose's is not put on it again.
        ducked = ducked with { Pose = ducked.Pose with { Scale = 1.75f } };

        List<ShadowEntity> Run(ShadowGatherContext context)
        {
            List<ShadowEntity> into = [];
            new ShadowEntities().Gather(
                [standing, ducked, Prop(40)], index => index < 3, _ => Bounds, _ => false, _ => 0, _ => null, Wire, Place([]), Held([]), context, into);
            return into;
        }

        List<ShadowEntity> blobby = Run(new ShadowGatherContext(null, 0d, Blobby: true));

        blobby.Select(entity => entity.Cast).ShouldBe([ShadowCast.Simple, ShadowCast.Simple, ShadowCast.RenderToTexture]);
        (blobby[0].Mins, blobby[0].Maxs).ShouldBe((new Vector3(-24f, -24f, 0f), new Vector3(24f, 24f, 82f)));
        blobby[1].Maxs.ShouldBe(new Vector3(24f, 24f, 62f));
        blobby[0].CastDirection.ShouldBe(-Vector3.UnitZ);
        blobby[2].CastDirection.ShouldBeNull();

        List<ShadowEntity> off = Run(new ShadowGatherContext(null, 0d, RenderToTextureOff: true));

        off.Select(entity => entity.Cast).ShouldAllBe(cast => cast == ShadowCast.Simple);
        off[0].Maxs.ShouldBe(new Vector3(24f, 24f, 82f));
        (off[2].Mins, off[2].Maxs).ShouldBe(Bounds);
    }

    /// <remarks>`cl_blobbyshadows`, off by default as TF2 registers it (`c_tf_player.cpp:9254`), read as `GetBool`.</remarks>
    [TestCase("", false)]
    [TestCase("cl_blobbyshadows 1\n", true)]
    [TestCase("cl_blobbyshadows 0\n", false)]
    public void Parse_BlobbyShadows_IsReadAsTheClientsGetBool(string config, bool expected) =>
        ViewerSettings.Parse(config).BlobbyShadows.ShouldBe(expected);

    /// <remarks>`r_shadows`, on by default (`clientshadowmgr.cpp:684`), read as `GetInt() == 0` (`:4005`).</remarks>
    [TestCase("", true)]
    [TestCase("r_shadows 0\n", false)]
    [TestCase("r_shadows 1\n", true)]
    public void Parse_Shadows_IsOffOnlyAtZero(string config, bool expected) =>
        ViewerSettings.Parse(config).Shadows.ShouldBe(expected);

    /// <remarks>`r_shadowmaxrendered`, 32 by default (`clientshadowmgr.cpp:685`); the owner's TF2 runs 160 from its config.</remarks>
    [TestCase("", 32)]
    [TestCase("r_shadowmaxrendered 160\n", 160)]
    public void Parse_ShadowMaxRendered_IsReadAsGetInt(string config, int expected) =>
        ViewerSettings.Parse(config).ShadowMaxRendered.ShouldBe(expected);

    /// <remarks>
    /// **A NextBot's shadow by its distance** (`C_NextBotCombatCharacter::UpdateShadowLOD`, `C_NextBot.cpp:66-124`):
    /// render-to-texture dynamic within <c>nb_shadow_dist</c> 400 of the local player, simple beyond it, simple with no local
    /// player — and it tests no <c>EF_NOSHADOW</c>. Decided again only once 0.15 seconds have passed: the Headless Horseman
    /// stepping to 399 units at 0.1 seconds keeps the simple shadow, and at 0.2 takes the dynamic one. The tank
    /// (<c>C_TFBaseBoss</c>) is always dynamic.
    /// </remarks>
    [Test]
    public void Gather_ANextBotAndATank_CastByTheNextBotsDistanceOnItsTimerAndTheTankAlwaysDynamic()
    {
        ShadowEntities gather = new();
        SceneProp horseman = Prop(5) with { ClassName = "CHeadlessHatman" };
        SceneProp tank = Prop(6) with { ClassName = "CTFTankBoss" };
        Vector3 local = new(1f + 401f, 2f, 3f);

        ShadowCast CastAt(SceneProp bot, Vector3? player, double seconds)
        {
            List<ShadowEntity> into = [];
            gather.Gather(
                [bot, tank], _ => false, _ => Bounds, _ => false, _ => 0, _ => null, Wire, Place([]), Held([]), new ShadowGatherContext(player, seconds), into);
            into[1].Cast.ShouldBe(ShadowCast.Dynamic, "the tank");
            return into[0].Cast;
        }

        CastAt(horseman, local, 0d).ShouldBe(ShadowCast.Simple, "401 units away");
        CastAt(horseman with { Pose = horseman.Pose with { X = 3f } }, local, 0.1d).ShouldBe(ShadowCast.Simple, "the timer has not run out");
        CastAt(horseman with { Pose = horseman.Pose with { X = 3f, NoShadow = true } }, local, 0.2d).ShouldBe(ShadowCast.Dynamic);
        CastAt(horseman, null, 0.4d).ShouldBe(ShadowCast.Simple, "no local player");
    }

    /// <remarks>
    /// **A new NextBot in the slot decides at once** (B727): its <c>m_shadowTimer</c> is a new <c>CountdownTimer</c>, whose
    /// <c>m_timestamp</c> of −1 is elapsed (`C_NextBot.cpp:118-122`). The horseman decided simple at 401 units at 0 s; a
    /// newcomer at 399 units at 0.1 s is dynamic, where the same bot (the control, above) keeps simple until 0.15 s.
    /// </remarks>
    [TestCase(0, ShadowCast.Simple)]
    [TestCase(1, ShadowCast.Dynamic)]
    public void Gather_ANewNextBotInTheSlot_DecidesItsShadowAtOnce(int secondSerial, ShadowCast expected)
    {
        ShadowEntities gather = new();
        SceneProp horseman = Prop(5) with { ClassName = "CHeadlessHatman" };
        Vector3 local = new(1f + 401f, 2f, 3f);
        List<ShadowEntity> into = [];

        gather.Gather(
            [horseman], _ => false, _ => Bounds, _ => false, _ => 0, _ => null, Wire, Place([]), Held([]), new ShadowGatherContext(local, 0d), into);
        into[0].Cast.ShouldBe(ShadowCast.Simple, "the control: decided simple at 401 units");

        into.Clear();
        SceneProp next = horseman with { Pose = horseman.Pose with { X = 3f }, SerialNumber = secondSerial };
        gather.Gather(
            [next], _ => false, _ => Bounds, _ => false, _ => 0, _ => null, Wire, Place([]), Held([]), new ShadowGatherContext(local, 0.1d), into);

        into[0].Cast.ShouldBe(expected);
    }

    /// <remarks>
    /// **A simulated corpse** (`C_BaseAnimating`, `IsRagdoll()`): `ShadowCastType` skips the pose-parameter test for a ragdoll,
    /// so even a model that animates is plain render-to-texture (`c_baseanimating.cpp:820-851`); `GetRenderOrigin` is the
    /// first physics object's position and `GetRenderAngles` is `vec3_angle` (`:4581-4604`, `ragdoll.cpp:177-181`); the
    /// bounds are `CRagdoll`'s cube of ±`m_radius` (`ragdoll.cpp:81-90`, `:205-208`), scaled by the model scale
    /// (`c_baseanimating.cpp:4570-4574`). The pose's own position, the death spot, is not used.
    /// </remarks>
    [Test]
    public void Gather_ASimulatedCorpseWhoseModelAnimates_IsRenderToTextureAtItsRootWithItsRadiusCube()
    {
        SceneProp corpse = Prop(7, firstTick: 100);

        ShadowEntity entity = Gather([corpse], _ => true, _ => new ShadowPhysics(new Vector3(50f, 60f, 70f), (10f, 20f, 30f), 53f)).Single();

        entity.ShouldBe(new ShadowEntity(
            7, null, ShadowCast.RenderToTexture, new Vector3(50f, 60f, 70f), (0f, 0f, 0f), new Vector3(-53f), new Vector3(53f),
            "models/x.mdl", (4, 0.25f), FalloffBias: 7, Ragdoll: true));
    }

    /// <remarks>`theMaxs *= flScale; theMins *= flScale;` applies to a ragdoll's cube as to any render bounds.</remarks>
    [Test]
    public void Gather_ACorpseAtModelScaleTwo_DoublesItsRadiusCube()
    {
        SceneProp corpse = Prop(7, firstTick: 100) with { Pose = Prop(7).Pose with { Scale = 2f } };

        ShadowEntity entity = Gather([corpse], _ => false, _ => new ShadowPhysics(Vector3.Zero, default, 10f)).Single();

        (entity.Mins, entity.Maxs).ShouldBe((new Vector3(-20f), new Vector3(20f)));
    }

    /// <remarks>
    /// **An update that found every body asleep leaves the exact physics box** (`CRagdoll::VPhysicsUpdate`, `ragdoll.cpp:194-204`),
    /// and `GetRenderBounds` scales it as it scales the cube (`c_baseanimating.cpp:4535-4538`, `:4571-4574`). The update count
    /// rides along for the dirty rule.
    /// </remarks>
    [Test]
    public void Gather_ACorpseWhoseLastUpdateFoundItAsleep_IsBoundedByItsExactBoxScaled()
    {
        SceneProp corpse = Prop(7, firstTick: 100) with { Pose = Prop(7).Pose with { Scale = 2f } };
        ShadowPhysics asleep = new(Vector3.Zero, default, 10f, 12, (new Vector3(-3f, -40f, -1f), new Vector3(5f, 2f, 7f)));

        ShadowEntity entity = Gather([corpse], _ => false, _ => asleep).Single();

        (entity.Mins, entity.Maxs, entity.PhysicsUpdates).ShouldBe((new Vector3(-6f, -80f, -2f), new Vector3(10f, 4f, 14f), 12));
    }

    /// <remarks>
    /// **A gib** (`C_PhysPropClientside` → `C_BreakableProp` → `C_BaseAnimating`, no `ShadowCastType` override; it has no
    /// `CRagdoll`, so `IsRagdoll()` is false): cast by its model's own rule, from where its physics object put it, origin and
    /// angles, bounded by its render bounds.
    /// </remarks>
    [Test]
    public void Gather_AGib_CastsByItsModelsRuleFromItsPhysicsPlacementWithItsRenderBounds()
    {
        SceneProp gib = Prop(9, firstTick: 100);

        ShadowEntity entity = Gather([gib], _ => false, _ => new ShadowPhysics(new Vector3(5f, 6f, 7f), (10f, 20f, 30f), null)).Single();

        (entity.Cast, entity.RenderOrigin, entity.RenderAngles, entity.Mins, entity.Maxs, entity.Ragdoll)
            .ShouldBe((ShadowCast.RenderToTexture, new Vector3(5f, 6f, 7f), (10f, 20f, 30f), Bounds.Min, Bounds.Max, false));
    }

    /// <remarks><c>EF_NOSHADOW</c> still casts none for a simulated corpse (`c_baseanimating.cpp:824-825`).</remarks>
    [Test]
    public void Gather_ASimulatedCorpseWithNoShadow_CastsNothing()
    {
        SceneProp corpse = Prop(7, firstTick: 100) with { Pose = Prop(7).Pose with { NoShadow = true } };

        Gather([corpse], _ => false, _ => new ShadowPhysics(Vector3.Zero, default, 10f)).Single().Cast.ShouldBe(ShadowCast.None);
    }

    /// <remarks>
    /// **`CRagdoll::BuildRagdollBounds`** (`ragdoll.cpp:81-90`): `m_radius = |(maxs − mins) · 0.5|` of
    /// `modelinfo-&gt;GetModelBounds`, which is the model's `model_t` box — the header's `hull_min`/`hull_max`
    /// (`engine.dll` `FUN_1801060b0`, `studiohdr_t + 0x68`/`+ 0x74`) with the first collision solid's `CollideGetAABB` at the
    /// origin added once the `.phy` loads (`FUN_1800fca70`, `MDLCACHE_VCOLLIDE`). Hull (−24, −24, 0)–(24, 24, 82). A solid
    /// past its three lower faces, (−30, −28, −5)–(10, 5, 8), makes (−30, −28, −5)–(24, 24, 82): half (27, 26, 43.5),
    /// √3297.25 = 57.421686. One past its three upper faces, (−10, −5, 1)–(26, 30, 90), makes (−24, −24, 0)–(26, 30, 90):
    /// half (25, 27, 45), √3379 = 58.129167. So every corner of both boxes decides one of the two. The hull alone: half
    /// (24, 24, 41), √2833 = 53.225934.
    /// </remarks>
    [Test]
    public void RagdollRadius_AHullAndAFirstSolid_IsTheirUnionsHalfDiagonalAndTheHullAloneWithout()
    {
        StudioBox hull = new(-24f, -24f, 0f, 24f, 24f, 82f);

        ShadowEntities.RagdollRadius(hull, ((-30f, -28f, -5f), (10f, 5f, 8f))).ShouldBe(57.421686f, 1e-4f);
        ShadowEntities.RagdollRadius(hull, ((-10f, -5f, 1f), (26f, 30f, 90f))).ShouldBe(58.129167f, 1e-4f);
        ShadowEntities.RagdollRadius(hull, null).ShouldBe(53.225934f, 1e-4f);
    }

    /// <remarks>Each entity carries its own falloff bias, as `ComputeFxBlend` left it on its shadow.</remarks>
    [Test]
    public void Gather_EachEntity_CarriesItsFalloffBias() =>
        Gather([Prop(7), Prop(9)]).Select(entity => entity.FalloffBias).ShouldBe([(byte)7, (byte)9]);

    /// <remarks>
    /// `C_BaseAnimating::ShadowCastType` (`c_baseanimating.cpp:820-851`): a prop whose model animates — pose parameters,
    /// bone controllers or IK chains — is dynamic; one whose model does not is plain render-to-texture.
    /// </remarks>
    [Test]
    public void Gather_APropWhoseModelAnimates_IsDynamicAndOneThatDoesNotIsRenderToTexture()
    {
        SceneProp sentry = Prop(5) with { ModelPath = "models/buildables/sentry1.mdl" };

        Gather([sentry, Prop(6)], prop => prop.ModelPath == sentry.ModelPath).Select(entity => entity.Cast)
            .ShouldBe([ShadowCast.Dynamic, ShadowCast.RenderToTexture]);
    }

    /// <remarks>A player is dynamic and its bounds grow 36 in x and y only; anything else studio is render-to-texture.</remarks>
    [Test]
    public void Gather_APlayerAndAProp_AreDynamicFattenedAndRenderToTexture()
    {
        List<ShadowEntity> entities = Gather([Prop(1), Prop(40)], 1);

        entities[0].ShouldBe(new ShadowEntity(
            1, null, ShadowCast.Dynamic, new Vector3(1f, 2f, 3f), (0f, 90f, 0f), new Vector3(-46f, -46f, 0f), new Vector3(46f, 46f, 72f),
            "models/x.mdl", (4, 0.25f), FalloffBias: 1));
        entities[1].Cast.ShouldBe(ShadowCast.RenderToTexture);
        (entities[1].Mins, entities[1].Maxs).ShouldBe(Bounds);
    }

    /// <remarks>
    /// A brush or sprite model casts none (<c>mod_studio</c> only), nor a corpse with no simulation to place it — a stuck
    /// arrow, or a corpse whose model has no ragdoll — which has no origin of its own here.
    /// </remarks>
    [Test]
    public void Gather_ABrushASpriteAndAnUnsimulatedCorpse_CastNothing() =>
        Gather([Prop(5, SceneModelKind.Brush), Prop(6, SceneModelKind.Sprite), Prop(7, firstTick: 100)])
            .ShouldAllBe(entity => entity.Cast == ShadowCast.None);

    /// <remarks>
    /// <c>EF_NOSHADOW</c> casts none for a prop and a player alike (`c_baseentity.cpp:1504`, `c_tf_player.cpp:9264`);
    /// <c>EF_NORECEIVESHADOW</c> alone does not stop a caster.
    /// </remarks>
    [Test]
    public void Gather_APropAndAPlayerWithNoShadow_CastNothingAndNoReceiveShadowStillCasts()
    {
        SceneProp hidden = Prop(1) with { Pose = Prop(1).Pose with { NoShadow = true } };
        SceneProp player = Prop(2) with { Pose = Prop(2).Pose with { NoShadow = true } };
        SceneProp receivesNone = Prop(3) with { Pose = Prop(3).Pose with { NoReceiveShadow = true } };

        Gather([hidden, player, receivesNone], 2).Select(entity => entity.Cast)
            .ShouldBe([ShadowCast.None, ShadowCast.None, ShadowCast.RenderToTexture]);
    }

    /// <remarks>
    /// **An undrawn parent is passed through** (B1254): <c>RemoveFromLeafSystem</c> destroyed its shadow
    /// (`c_baseentity.cpp:3997-4006`), so <c>GetActualShadowCastType</c> of its handle is <c>SHADOWS_NONE</c> and
    /// <c>ShouldUseParentShadow</c> goes on to its own parent (`clientshadowmgr.cpp:2845-2865`). The grate on a door that hangs from
    /// nothing casts for itself; the one on a door that hangs from a drawn train goes into the train's. Each stands at its parents'
    /// place: every prop here is (1, 2, 3) turned 90 from what it hangs from, so (1, 2, 3) + (−2, 1, 3) once and
    /// (−1, 3, 6) + (−1, −2, 3) twice.
    /// </remarks>
    [Test]
    public void Gather_AGrateOnAnUndrawnDoor_CastsFromItsPlaceIntoTheNearestDrawnParent()
    {
        SceneProp train = Prop(10);
        SceneProp door = Prop(20);
        SceneProp hung = Prop(30, attachedTo: 10);
        IReadOnlyList<SceneProp> held = [train, door, hung, Prop(21, attachedTo: 20), Prop(31, attachedTo: 30)];
        List<ShadowEntity> into = [];

        new ShadowEntities().Gather(
            [train, held[3], held[4]], _ => false, _ => Bounds, _ => false, _ => 0, _ => null, Wire, Place(held), Held(held), default, into);

        into.Select(entity => (entity.EntityIndex, entity.ShadowParent)).ShouldBe([(10, null), (21, null), (31, 10)]);
        Vector3.Distance(into[1].RenderOrigin, new Vector3(-1f, 3f, 6f)).ShouldBeLessThan(1e-4f, $"{into[1].RenderOrigin}");
        Vector3.Distance(into[2].RenderOrigin, new Vector3(-2f, 1f, 9f)).ShouldBeLessThan(1e-4f, $"{into[2].RenderOrigin}");
        System.Math.Abs(into[1].RenderAngles.Yaw).ShouldBe(180f, 1e-3f);
    }

    /// <remarks>A hat keeps its wearer as its shadow parent; one whose wearer the frame does not hold has no origin, so it is left out.</remarks>
    [Test]
    public void Gather_AHatOnADrawnAndOnAnUnheldWearer_KeepsTheFirstAndDropsTheSecond()
    {
        List<ShadowEntity> entities = Gather([Prop(1), Prop(40, attachedTo: 1), Prop(41, attachedTo: 2)], 1);

        entities.Select(entity => entity.EntityIndex).ShouldBe([1, 40]);
        entities[1].ShadowParent.ShouldBe(1);
    }
}
