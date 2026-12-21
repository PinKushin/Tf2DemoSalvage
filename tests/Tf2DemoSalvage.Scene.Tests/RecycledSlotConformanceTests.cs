using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A NEW entity in a reused slot, with the same model, starts with a new entity's state (B727).
/// </summary>
/// <remarks>
/// **A new serial is a new C++ object** — `C_BaseEntity::Init( entnum, iSerialNum )` (<c>c_baseentity.cpp:1088-1125</c>) —
/// so nothing the old occupant accumulated survives: `C_BaseAnimating`'s constructor sets the parities to −1, holds no IK,
/// jiggle or bone cache, and its transitioner member is empty (<c>c_baseanimating.cpp:673-748</c>); `CTFMinigun`'s `WeaponReset` zeroes the barrel
/// (<c>tf_weapon_minigun.cpp:144-147</c>). Every test plays an occupant, then a second one with the same index and model,
/// and its control keeps the SAME serial — one entity going on, which keeps everything.
/// </remarks>
public sealed class RecycledSlotConformanceTests
{
    /// <remarks>
    /// The skeleton is rebuilt for the newcomer: two entities built. The control (serial kept) builds one.
    /// </remarks>
    [TestCase(0, 1)]
    [TestCase(1, 2)]
    public void Instances_ASecondOccupantWithTheSameModel_IsBuiltAfresh(int secondSerial, int expected)
    {
        SceneProp first = new(7, "models/props_gameplay/resupply_locker.mdl", SceneModelKind.Studio, new ScenePose { X = 100f }, null);
        EntityModelSet models = new();

        models.Add([first], path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });
        models.Instances([first], [], seconds: 0d);
        models.Instances([first with { SerialNumber = secondSerial }], [], seconds: 0.1d);

        models.EntitiesBuilt.ShouldBe(expected);
    }

    /// <remarks>
    /// The newcomer plays sequence 1 where the old occupant played 0. Its transitioner is empty, so nothing fades; the
    /// control — one entity changing sequence — fades the 0 it left (`SequenceTransitionTests`).
    /// </remarks>
    [TestCase(0, new[] { 0 })]
    [TestCase(1, new int[0])]
    public void Instances_ASecondOccupantOnAnotherSequence_FadesNothingOfTheFirst(int secondSerial, int[] fading)
    {
        EntityModelSet models = new() { Geometry = _ => SequenceTransitionTests.Frames() };
        List<SceneProp> drawn = [SequenceTransitionTests.Playing(sequence: 0)];

        models.Add(drawn, _ => SequenceTransitionTests.Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = SequenceTransitionTests.Playing(sequence: 1) with { SerialNumber = secondSerial };
        models.Instances(drawn, [], seconds: 0.05d);

        models.TransitionsOf(4).ShouldNotBeNull().Select(static root => root.Sequence).ShouldBe(fading);
    }

    /// <remarks>
    /// **The old occupant fading 0 into 1 is not the newcomer's** (B727): its queue is forgotten, not only its last
    /// sequence. The old prop left sequence 0 at 0 s; the newcomer plays 1 at 0.1 s and 0.12 s, still inside the 0.2 s
    /// window, and fades nothing. The control, one entity, still fades 0.
    /// </remarks>
    [TestCase(0, new[] { 0 })]
    [TestCase(1, new int[0])]
    public void Instances_ASecondOccupantWhileTheFirstWasFading_FadesNothingOfIt(int secondSerial, int[] fading)
    {
        EntityModelSet models = new() { Geometry = _ => SequenceTransitionTests.Frames() };
        List<SceneProp> drawn = [SequenceTransitionTests.Playing(sequence: 0)];

        models.Add(drawn, _ => SequenceTransitionTests.Frames());
        models.Instances(drawn, [], seconds: 0d);
        drawn[0] = SequenceTransitionTests.Playing(sequence: 1);
        models.Instances(drawn, [], seconds: 0.05d);
        models.TransitionsOf(4).ShouldNotBeNull().Single().Sequence.ShouldBe(0, "the control: the first occupant is fading 0");

        drawn[0] = SequenceTransitionTests.Playing(sequence: 1) with { SerialNumber = secondSerial };
        models.Instances(drawn, [], seconds: 0.1d);
        models.Instances(drawn, [], seconds: 0.12d);

        models.TransitionsOf(4).ShouldNotBeNull().Select(static root => root.Sequence).ShouldBe(fading);
    }

    /// <remarks>
    /// **In production `Occupy` is the frame's first per-entity pass** (`MomentScene` runs it before `Instances`), so the
    /// newcomer is settled there: after it alone the old skeleton is gone. The control, the same entity, keeps it.
    /// </remarks>
    [TestCase(0, true)]
    [TestCase(1, false)]
    public void Occupy_ASecondOccupant_ForgetsTheSlotBeforeInstances(int secondSerial, bool posed)
    {
        SceneProp first = new(7, "models/props_gameplay/resupply_locker.mdl", SceneModelKind.Studio, new ScenePose { X = 100f }, null);
        EntityModelSet models = new();

        models.Add([first], path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });
        models.Instances([first], [], seconds: 0d);
        models.IsPosed(7).ShouldBeTrue("the control: the first occupant is posed");

        models.Occupy([first with { SerialNumber = secondSerial }]);

        models.IsPosed(7).ShouldBe(posed);
    }

    /// <remarks>
    /// **A child listed before its parent never borrows the old occupant's skeleton** (B727): the child asks for the
    /// parent's attachment from inside the simulate loop (`PlacementOf` → `PosedAttachmentMatrix`), so every slot is
    /// settled before any entity is simulated. The parent moves from X = 100 to 150; its muzzle is one unit along, the
    /// child two more and its own muzzle one more.
    ///
    /// **Both rows are the engine's 154 since B729**: a move child is placed only after every entity of the pass has its
    /// state, so the parent's skeleton is this frame's whichever occupant it is (151 + 3). Before B729 the kept parent lent
    /// last frame's skeleton (104) and the forgotten one had none yet (153); the sweep inside the loop read 104 for both.
    /// </remarks>
    [TestCase(0, 154f)]
    [TestCase(1, 154f)]
    public void Instances_AChildListedBeforeARecycledParent_NeverBorrowsTheOldSkeleton(int secondSerial, float x)
    {
        const string ChildModel = "models/props_test/child.mdl";
        const string ParentModel = "models/props_test/parent.mdl";
        SceneProp child = new(2, ChildModel, SceneModelKind.Studio, new ScenePose { X = 2f }, AttachedTo: 1, AttachmentPoint: 1);
        SceneProp parent = new(1, ParentModel, SceneModelKind.Studio, new ScenePose { X = 100f });

        EntityModelSet models = new();
        models.Add([child, parent], _ => MoveChildPlacementConformanceTests.WithMuzzle());
        models.Instances([child, parent], [], seconds: 1d);

        SceneProp moved = parent with { Pose = parent.Pose with { X = 150f }, SerialNumber = secondSerial };
        models.Instances([child, moved], [], seconds: 2d);

        models.AttachmentPosition(2, "muzzle").ShouldNotBeNull().X.ShouldBe(x, 1e-3f);
    }
}
