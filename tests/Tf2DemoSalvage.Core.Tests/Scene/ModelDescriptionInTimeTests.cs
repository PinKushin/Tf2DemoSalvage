using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **What a model says is read at the tick sampled, not as the last update or the last view left it** (D294).
/// </summary>
/// <remarks>
/// The engine reads a variable's looping flags when it interpolates, from the model the entity has then
/// (`C_BaseAnimating::Interpolate`, `c_baseanimating.cpp:4471-4472`, which sets the cycle's flag from `IsSequenceLooping`),
/// and `OnNewModel` sets them when the model changes (`:1124-1178`). A sentry upgrading is one entity changing its model, so
/// one track holds two models' facts. The track kept only the last told: the build's last `OnNewModel` answered for every
/// tick before it, and once two readers shared a timeline (D294) each one's drawn model overwrote the other's.
///
/// The cast is B726's locker cycle: 0.9 at 300 and 0.1 at 310, halfway between them at <c>305 + delay</c>. Under a model
/// whose sequence 4 loops that is the loop's 0; under one that says nothing loops it is `Lerp`'s 0.5.
/// </remarks>
public sealed class ModelDescriptionInTimeTests
{
    private static readonly int Delay = ScenePropTrack.DelayTicksFor(ScenePropTrack.Tf2TickInterval);

    /// <summary>A sentry whose first model loops sequence 4 and whose model changes at 400 to one that loops nothing.</summary>
    private static ScenePropTrack Upgrading()
    {
        ScenePropTrack sentry = new(entityIndex: 7, "models/buildables/sentry1.mdl");

        sentry.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        sentry.OnNewModel([], 300, staticPropModel: false, sequenceLoops: sequence => sequence == 4);
        sentry.Add(310, new ScenePose { Cycle = 0.1f, Sequence = 4 });
        sentry.Add(400, new ScenePose { Cycle = 0.1f, Sequence = 4 });
        sentry.OnNewModel([], 400, staticPropModel: false, sequenceLoops: null);

        return sentry;
    }

    [Test]
    public void At_BeforeALaterModelChange_ReadsTheModelOfThatTick()
    {
        Upgrading().At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0f, 1e-4f, "the first model loops sequence 4");
    }

    /// <summary>
    /// **A model said out of arrival order is placed by its tick** (D294 review 2; decode is total): a brush model said for
    /// 200 after the models of 300 and 400 answers before 300 only, so 305 still reads the first model's loop, 0, and not
    /// the unlooped 0.5 an entry appended last would give.
    /// </summary>
    [Test]
    public void At_AModelSaidOutOfOrder_ReadsTheModelOfThatTick()
    {
        ScenePropTrack sentry = Upgrading();

        sentry.NoStudioHeader(200);

        sentry.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0f, 1e-4f);
    }

    /// <summary>The control: the same cycle under the second model alone is the no-loop answer, so the two can be told apart.</summary>
    [Test]
    public void At_UnderAModelThatLoopsNothing_IsTheLerp()
    {
        ScenePropTrack sentry = new(entityIndex: 7, "models/buildables/sentry2.mdl");

        sentry.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        sentry.OnNewModel([], 300, staticPropModel: false, sequenceLoops: null);
        sentry.Add(310, new ScenePose { Cycle = 0.1f, Sequence = 4 });

        sentry.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0.5f, 1e-4f);
    }

    /// <summary>
    /// **A view drawing the later model does not change an earlier tick** (D294): the pass's reader draws the upgraded
    /// sentry while the window draws the first; the build named both models, so a drawn description restates nothing.
    /// </summary>
    [Test]
    public void Describe_ByAViewDrawingTheLaterModel_LeavesAnEarlierTickItsOwnModel()
    {
        ScenePropTrack sentry = Upgrading();

        sentry.Describe("models/buildables/sentry3.mdl", [], staticPropModel: false, sequenceLoops: null);

        sentry.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0f, 1e-4f);
    }

    /// <summary>
    /// **After the change the later model answers** (D294 review 1): 0.1 at 400, 0.9 at 410 and 0.1 at 420 under the model
    /// that loops nothing, halfway from 410 to 420, is `Hermite_Spline`'s 0.5 × 0.9 + 0.5 × 0.1 + 0.125 × 0.8 − 0.125 × −0.8
    /// = 0.7. The control loops after the change, each difference taken the short way across 1: 0.1 → 0.9 is −0.2 and
    /// 0.9 → 0.1 is +0.2, so the newer is read as 1.1 and 0.45 + 0.55 + 0.125 × −0.2 − 0.125 × 0.2 = 0.95. A record that answered every tick with its first entry, which loops,
    /// gives 0.95 where the later model says 0.7.
    /// </summary>
    /// <param name="loopsAfter">Whether the model at 400 loops sequence 4; the control.</param>
    /// <param name="expected">The cycle at 415 plus the delay.</param>
    [TestCase(false, 0.7f)]
    [TestCase(true, 0.95f)]
    public void At_AfterALaterModelChange_ReadsTheLaterModel(bool loopsAfter, float expected)
    {
        ScenePropTrack sentry = new(entityIndex: 7, "models/buildables/sentry1.mdl");

        sentry.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        sentry.OnNewModel([], 300, staticPropModel: false, sequenceLoops: sequence => sequence == 4);
        sentry.Add(310, new ScenePose { Cycle = 0.1f, Sequence = 4 });
        sentry.Add(400, new ScenePose { Cycle = 0.1f, Sequence = 4 });
        sentry.OnNewModel([], 400, staticPropModel: false, sequenceLoops: loopsAfter ? sequence => sequence == 4 : null);
        sentry.Add(410, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        sentry.Add(420, new ScenePose { Cycle = 0.1f, Sequence = 4 });

        sentry.At(415d + Delay).ShouldNotBeNull().Cycle.ShouldBe(expected, 1e-4f);
    }

    /// <summary>
    /// **A view's description answers for the `.mdl` it drew when the build could not name it, never for a brush model**
    /// (D294 reviews 1-3): the build named the looping door at 300 and at 400 set either one with no studio header or a
    /// second `.mdl` the install lacks. Untold, neither keeps the first model's looping, so the spline through 0.5, 0.9 and
    /// 0.1, halfway, is unlooped: 0.45 + 0.05 + 0.125 × 0.4 − 0.125 × −0.8 = 0.65. A view that drew the first door, and
    /// could say nothing of the second, leaves that 0.65, as a seek straight to 415 would (D270). A view describing the
    /// second as looping then loops its span, 0.1 read as 1.1: 0.45 + 0.55 + 0.125 × 0.4 − 0.125 × 0.2 = 1.025, wrapped
    /// to 0.025; the brush span stays.
    /// </summary>
    /// <param name="brush">Whether the second model has no studio header, rather than facts the install lacks.</param>
    /// <param name="described">The cycle once a view describes the second model as looping.</param>
    [TestCase(true, 0.65f)]
    [TestCase(false, 0.025f)]
    public void Describe_AfterAChangeFromANamedModel_AnswersOnlyForAModelTheBuildCouldNotName(bool brush, float described)
    {
        const string First = "models/props_gameplay/door.mdl";
        const string Second = "models/props_gameplay/door_b.mdl";
        ScenePropTrack door = new(entityIndex: 7, First);

        door.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        door.OnNewModel([], 300, staticPropModel: true, sequenceLoops: sequence => sequence == 4);
        door.Add(400, new ScenePose { Cycle = 0.5f, Sequence = 4 });

        if (brush)
        {
            door.NoStudioHeader(400);
        }
        else
        {
            door.FactsUnknown(400, Second);
        }

        door.Add(410, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        door.Add(420, new ScenePose { Cycle = 0.1f, Sequence = 4 });

        door.At(415d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0.65f, 1e-4f, "untold, the first model's looping is not this one's");
        door.StaticPropModel.ShouldBeFalse("nor its static-prop flag");

        door.Describe(First, [], staticPropModel: true, sequenceLoops: sequence => sequence == 4);

        door.At(415d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0.65f, 1e-4f, "a view of the first door says nothing of the second");

        door.Describe(Second, [], staticPropModel: false, sequenceLoops: sequence => sequence == 4);

        door.At(415d + Delay).ShouldNotBeNull().Cycle.ShouldBe(described, 1e-4f);
    }

    /// <summary>
    /// **Where the build named no model, the view's description stands** (B870): a weapon drawn from its item, whose wire
    /// sends none. The control is the no-model answer before it is told.
    /// </summary>
    [Test]
    public void Describe_OnATrackTheBuildNamedNoModelFor_IsWhatItSamples()
    {
        ScenePropTrack weapon = new(entityIndex: 9, string.Empty);

        weapon.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        weapon.NoStudioHeader(300);
        weapon.Add(310, new ScenePose { Cycle = 0.1f, Sequence = 4 });

        weapon.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0.5f, 1e-4f, "the control: untold, nothing loops");

        weapon.Describe("models/weapons/c_models/c_shotgun/c_shotgun.mdl", [], staticPropModel: false, sequenceLoops: sequence => sequence == 4);

        weapon.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0f, 1e-4f);
    }

    /// <summary>
    /// **A headerless span after a `.mdl` the install lacks is a brush model or a sprite, not the `.mdl`** (D294 review 4,
    /// the lead): with no header `IsSequenceLooping` says no (`game/shared/animation.cpp:572-580`), whatever a view said of
    /// the `.mdl` before it, so that span draws as on a track no view told. The control is the `.mdl`'s own span, which
    /// the view's description changes.
    /// </summary>
    [Test]
    public void Describe_AModelTheInstallLacksThenNoHeader_LeavesTheHeaderlessSpanUnlooped()
    {
        const string Shotgun = "models/weapons/c_models/c_shotgun/c_shotgun.mdl";

        static ScenePropTrack Weapon(bool told)
        {
            ScenePropTrack weapon = new(entityIndex: 9, string.Empty);

            weapon.Add(400, new ScenePose { Cycle = 0.9f, Sequence = 4 });
            weapon.FactsUnknown(400, Shotgun);
            weapon.Add(410, new ScenePose { Cycle = 0.1f, Sequence = 4 });
            weapon.Add(500, new ScenePose { Cycle = 0.9f, Sequence = 4 });
            weapon.NoStudioHeader(500);
            weapon.Add(510, new ScenePose { Cycle = 0.1f, Sequence = 4 });

            if (told)
            {
                weapon.Describe(Shotgun, [], staticPropModel: false, sequenceLoops: sequence => sequence == 4);
            }

            return weapon;
        }

        float Cycle(bool told, double tick) => Weapon(told).At(tick + Delay).ShouldNotBeNull().Cycle;

        System.Math.Abs(Cycle(told: true, 405d) - Cycle(told: false, 405d))
            .ShouldBeGreaterThan(1e-3f, "the control: the .mdl's span reads the view");
        Cycle(told: true, 505d).ShouldBe(Cycle(told: false, 505d), 1e-6f);
    }
}
