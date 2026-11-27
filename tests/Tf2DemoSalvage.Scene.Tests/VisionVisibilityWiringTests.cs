using System.Collections.Generic;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The vision filter reaches the drawn list, not just its own unit tests (B354).
/// </summary>
/// <remarks>
/// **A rule nobody applies is a rule that does nothing**, and this project has shipped three of
/// those with a green suite — a kill annotation matching the wrong type, a numeric lookup fed
/// strings, and a decoded `m_flPlaybackRate` no production code ever read. Each was found by looking
/// at the output rather than by the tests that covered the code.
///
/// So `VisionVisibilityConformanceTests` says the rule is right and this says `MomentScene` runs it:
/// a real scene, a real schema, and an assertion on `Drawn`.
///
/// **The schema is synthetic and supplied through the read function `WeaponModels` already takes**,
/// which is what makes this a unit test rather than a corpus one — no install, no 8 MB parse, and
/// the item numbers are the shipped ones so the fixture reads as what it stands for.
/// </remarks>
public sealed class VisionVisibilityWiringTests
{
    [Test]
    public void Build_APyrolandItemWithNoRecorder_IsNotDrawn()
    {
        // A SourceTV recording: the viewer is a spectator, carries nothing, and sees no Pyroland —
        // which is what `tf_spectate_pyrovision` at its default of 0 gives a live spectator.
        MomentScene scene = Scene();

        scene.Build([], [Worn(Balloonicorn)], Info() with { Recorder = null });

        scene.Drawn.ShouldBeEmpty();
    }

    /// <remarks>
    /// **One value a frame: item hiding, the drawn models and the holiday lights all read `g_nLocalPlayerVisionFlags`**
    /// (B873 review 7, item 2; `cdll_util.cpp:94-125`). A SourceTV frame whose flags carry Pyro (its spectator with
    /// `tf_spectate_pyrovision` on) draws the Balloonicorn, swaps the pickup to its Pyro override, and reports Pyro to the
    /// rope lights; Rome likewise draws the robot skin and the Rome override. Review 6 hid the Balloonicorn here — the
    /// scene recomputed the flags from the recorder's items and answered 0 for SourceTV. The control: flags 0.
    /// </remarks>
    /// <param name="vision">The frame's flags.</param>
    /// <param name="filtered">The filtered item that should draw, or null for none.</param>
    /// <param name="pickup">The pickup's drawn model.</param>
    [TestCase(Pyro, Balloonicorn, PyroModel)]
    [TestCase(Rome, RobotSkin, RomeModel)]
    [TestCase(0, null, PickupModel)]
    public void Build_ASourceTvFrameWithVisionFlags_DrawsByTheOneValue(int vision, int? filtered, string pickup)
    {
        MomentScene scene = Scene();
        SceneProp ammo = new(
            30, PickupModel, SceneModelKind.Studio, new ScenePose(),
            Vision: new VisionModels(null, PyroModel, RomeModel, null, null, null));

        scene.Build(
            [],
            [Worn(Balloonicorn, entity: 20, wearer: 4), Worn(RobotSkin, entity: 21, wearer: 4), ammo],
            Info() with { Recorder = null, Vision = new VisionFrame(vision, vision, new ConVarPlayback()) });

        scene.ShouldSatisfyAllConditions(
            () => scene.Drawn.Where(prop => prop.ItemDefinitionIndex is not null).Select(prop => prop.ItemDefinitionIndex)
                .ShouldBe(filtered is null ? [] : [filtered]),
            () => scene.Drawn.Single(prop => prop.EntityIndex == 30).ModelPath.ShouldBe(pickup),
            () => scene.ViewerVisionFlags.ShouldBe(vision));
    }

    /// <remarks>
    /// **The bystander, and the one that would catch a filter applied to everything.** An ordinary
    /// hat declares no vision at all — as all but 23 shipped items do — so it survives a viewer with
    /// no vision whatsoever.
    /// </remarks>
    [Test]
    public void Build_AnOrdinaryItemWithNoRecorder_IsStillDrawn()
    {
        MomentScene scene = Scene();

        scene.Build([], [Worn(PlainHat)], Info() with { Recorder = null });

        scene.Drawn.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **The scene computes no flags of its own** (B873 review 7, item 2): a recorder holding the Rainblower, whose grant
    /// the frame's flags do not carry, does not see the Balloonicorn — the timeline decides who provides, not the drawn
    /// list. Review 6's scene ORed the recorder's worn grants and drew it.
    /// </remarks>
    [Test]
    public void Build_ARecorderHoldingAGrantTheFrameLacks_DoesNotSeeTheItem()
    {
        MomentScene scene = Scene();

        scene.Build(
            [],
            [Worn(Balloonicorn, entity: 20, wearer: 4), Worn(Rainblower, entity: 21, wearer: 3)],
            Info() with { Recorder = 3, Vision = new VisionFrame(0, 0, new ConVarPlayback()) });

        // The Rainblower has no filter of its own, so it stays; the Balloonicorn goes.
        scene.Drawn.Select(prop => prop.EntityIndex).ShouldBe([21]);
    }

    /// <remarks>
    /// **A weapon the vision filter removes takes the wearable it controls** (B770): `CEconEntity::ShouldDraw` is the
    /// weapon's `ShouldDraw` too, so `!pWeapon->ShouldDraw()` holds (`tf_item_wearable.cpp:389-396`) — which the wearable
    /// rule can only see if it runs after this filter. A weapon with no filter is the control: both draw.
    /// </remarks>
    [TestCase(Balloonicorn, false, TestName = "Build_ATiedWearableOfAVisionFilteredWeapon_IsNotDrawn")]
    [TestCase(PlainHat, true, TestName = "Build_ATiedWearableOfAnUnfilteredWeapon_IsDrawn")]
    public void Build_ATiedWearable_FollowsItsWeaponThroughTheVisionFilter(int weaponItem, bool drawn)
    {
        MomentScene scene = Scene();
        ScenePlayer holder = new(3, 0f, 0f, 0f, Team: 2, Health: 125, PlayerClass: 7) { ActiveWeapon = 20 };
        SceneProp weapon = Worn(weaponItem) with { WeaponState = EntityState.WeaponActive, OwnedBy = 3 };
        SceneProp lights = Worn(PlainHat, entity: 22) with { OwnedBy = 3, ClassName = "CTFWearable", WeaponAssociatedWith = (20, 0) };

        scene.Build([holder], [weapon, lights], Info() with { Recorder = null });

        (scene.Drawn.Any(prop => prop.EntityIndex == 20), scene.Drawn.Any(prop => prop.EntityIndex == 22))
            .ShouldBe((drawn, drawn));
    }

    private const int Balloonicorn = 738;
    private const int Rainblower = 741;
    private const int RobotSkin = 30143;
    private const int PlainHat = 100;
    private const int Pyro = VisionModels.PyroFlag;
    private const int Rome = VisionModels.RomeFlag;
    private const string PickupModel = "models/items/ammopack_large.mdl";
    private const string PyroModel = "models/items/ammopack_large_bday.mdl";
    private const string RomeModel = "models/items/ammopack_large_rome.mdl";

    private static MomentScene Scene()
    {
        EntityModelSet models = new();

        return new MomentScene(models, new ViewmodelScene(), NullLogger.Instance)
        {
            Weapons = new WeaponModels(Read, NullLogger.Instance),
        };
    }

    private static byte[]? Read(string path) =>
        path == "scripts/items/items_game.txt" ? Encoding.UTF8.GetBytes(Schema) : null;

    private static MomentInfo Info() =>
        new(
            Tick: 1d,
            CurrentTick: 1,
            FirstPerson: false,
            Followed: null,
            EyeCamera: null,
            IntervalPerTick: 0.015f,
            ViewmodelFieldOfView: 54f);

    private static SceneProp Worn(int item, int entity = 20, int wearer = 3) =>
        new(
            EntityIndex: entity,
            ModelPath: "models/player/items/pyro/balloonicorn.mdl",
            Kind: SceneModelKind.Studio,
            Pose: new ScenePose(),
            AttachedTo: wearer,
            BoneMerged: true,
            ItemDefinitionIndex: item);

    /// <summary>The two shipped items this is about, with their real numbers and keys.</summary>
    private const string Schema = """
        "items_game"
        {
            "attributes"
            {
                "406"
                {
                    "name" "vision opt in flags"
                    "attribute_class" "vision_opt_in_flags"
                    "description_format" "value_is_or"
                    "stored_as_integer" "0"
                }
            }
            "items"
            {
                "738"
                {
                    "name" "Pet Balloonicorn"
                    "vision_filter_flags" "1"
                    "attributes"
                    {
                        "vision opt in flags"
                        {
                            "attribute_class" "vision_opt_in_flags"
                            "value" "1"
                        }
                    }
                }
                "741"
                {
                    "name" "The Rainblower"
                    "attributes"
                    {
                        "vision opt in flags"
                        {
                            "attribute_class" "vision_opt_in_flags"
                            "value" "1"
                        }
                    }
                }
                "30143"
                {
                    "name" "a robot skin"
                    "vision_filter_flags" "4"
                }
                "100"
                {
                    "name" "an ordinary hat"
                }
            }
        }
        """;
}
