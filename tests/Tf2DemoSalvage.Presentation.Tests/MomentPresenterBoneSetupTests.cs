using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>What a view reports it set bones up for is what its poses built (B878), read through a real scene.</summary>
public sealed class MomentPresenterBoneSetupTests
{
    private static readonly SceneProp Locker =
        new(7, "models/props_gameplay/resupply_locker.mdl", SceneModelKind.Studio, new ScenePose { X = 100f }, null);

    /// <summary>
    /// **A players-only pose between a real one and its report does not take the real one's builds away** (B878 review 3,
    /// Sonnet, the cavecrew reviewer): every pose starts a world pass whose builds alone the scene names. Shown and posed at
    /// 10 with the locker, then the decal replay's players-only show and pose at 9: the report at the next frame names the
    /// locker, for 10. The control: the first frame reports nothing set up.
    /// </summary>
    [Test]
    public void Show_AfterAPlayersOnlyPose_StillReportsTheRealPosesBuilds()
    {
        EntityModelSet models = new();
        models.Add([Locker], path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });
        MomentPresenter presenter = new(new MomentScene(models, new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance);
        Source source = new();
        presenter.Source = source;

        presenter.NextFrame(null);
        presenter.Show(10d, View());
        presenter.PoseNow();

        presenter.PlayersOnly = true;
        presenter.Show(9d, View());
        presenter.PoseNow();
        presenter.PlayersOnly = false;

        presenter.NextFrame(null);
        presenter.Show(11d, View());

        source.Reports.ConvertAll(report => (report.Tick, string.Join(',', report.Entities)))
            .ShouldBe([(10d, string.Empty), (10d, "7")]);
    }

    /// <summary>
    /// **A rewind reports no setup of the frame before it** (D270; B876 review 7 E): shown and posed at 800 with the locker,
    /// then a rewind to 500 through the production frame presenter — every report after the rewind began names a tick of its
    /// window or its landing, never 800, which no frame of the playthrough to 500 posed. The control: before the rewind the
    /// view reported its setup at 800.
    /// </summary>
    [Test]
    public void Rewind_From800To500_ReportsNoSetUpOfTheFrameBeforeIt()
    {
        EntityModelSet models = new();
        models.Add([Locker], path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(moment, new FrameLedger(), NullLogger.Instance);
        Source source = new();
        presenter.Source = source;
        DemoTimeline timeline = DemoTimeline.Build(Core.Tests.SyntheticPlayer.DemoOfGestures(
            0.015f,
            SceneTeams.Red,
            Core.Tests.SyntheticPlayer.ScoutClass,
            rules: null,
            alwaysLoser: false,
            [.. Enumerable.Range(100, 901).Select(static tick => new Core.Tests.SyntheticPlayer.GestureSnapshot(tick, 0f, PlayerActivityState.OnGround))]));
        FramePresenter frames = new(
            models,
            moment,
            presenter,
            new SoundPresenter(new Audio.SoundscapeSystem(new Audio.ActiveLoops(), static _ => null, NullLogger.Instance), new Audio.ActiveLoops(), static _ => null, NullLogger.Instance),
            NullLogger.Instance,
            NullLogger.Instance,
            NullLogger.Instance)
        {
            RewindsAtOnce = true,
        };
        ViewFrame Frame(double shown) =>
            new(timeline, null, null, (int)shown, shown, false, false, null, 1280, 720, 0.016f, timeline.IntervalPerTick, true, true, true, 2048, 50);
        ViewFrame Shows(double shown)
        {
            presenter.Show(shown, View() with { Playing = true });
            return Frame(shown);
        }

        frames.ShowMomentOver(Frame(800d), 800d, null, Shows, 1);
        presenter.PoseNow();
        presenter.NextFrame(null);
        presenter.Show(800d, View() with { Playing = true });
        source.Reports.ShouldContain(report => (int)report.Tick == 800 && report.Entities.Contains(7), "the control: 800 was set up");

        // The frame at 800 posed again, its setups owed to the next show's report — which the rewind's is.
        presenter.NextFrame(null);
        presenter.PoseNow();

        int before = source.Reports.Count;

        frames.ShowMomentOver(Frame(500d), 500d, null, Shows, 2);

        source.Reports.Skip(before).ShouldNotContain(report => report.Tick > 500d);
    }

    private static MomentView View() =>
        new(CurrentTick: 0, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f);

    /// <summary>Answers the locker at every tick and records each bone-setup report's tick and entities.</summary>
    private sealed class Source : IMomentSource
    {
        public List<(double Tick, HashSet<int> Entities)> Reports { get; } = [];

        public float IntervalPerTick => 0.015f;

        public int? Recorder => null;

        public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true) => into.Clear();

        public void PropsAt(double tick, ICollection<SceneProp> into, int? viewEntity = null, bool interpolating = true)
        {
            into.Clear();
            into.Add(Locker);
        }

        public void BonesSetUp(IReadOnlySet<int> entities, double tick) => Reports.Add((tick, [.. entities]));

        public int? RoundStateAt(double tick) => null;

        public void OnNewModel(
            int entityIndex, IReadOnlyList<bool> looping, bool staticProp, System.Func<int, bool>? sequenceLoops = null)
        {
        }
    }
}
