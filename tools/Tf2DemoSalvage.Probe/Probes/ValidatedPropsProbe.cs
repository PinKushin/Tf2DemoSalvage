using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How often the scene's `ValidateModelIndex` copies are reused across played frames under forced Pyro (B873 review 8,
/// item 9): the scene's own counts (<see cref="ValidatedProps.Made"/>, <see cref="ValidatedProps.Reused"/>), through the
/// production presenter, the item resolve included.
/// </summary>
/// <remarks>
/// **Forced Pyro** is a source that answers the recording's own moments but Pyro flags for every frame, so every prop with
/// a Pyro override or a translation is redrawn — the most copies there can be. Frames are played one tick apart from the
/// tick given. **The control**: the made count is above zero, or nothing was redrawn and a reuse rate means nothing.
/// <code>
///   validated-props &lt;demo&gt; [from-tick] [frames]
/// </code>
/// It asserts nothing — a measurement is not a test (D38).
/// </remarks>
public sealed class ValidatedPropsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "validated-props";

    /// <inheritdoc/>
    public string Summary => "reuse of the scene's ValidateModelIndex copies over played frames under forced Pyro (B873): validated-props <demo> [from] [frames]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0
            || DemoCorpus.Find(arguments[0], output) is not { } path
            || new MapLocator(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder).FindGameFolder() is not { } folder)
        {
            output.WriteLine(Summary);
            return;
        }

        GameContent game = GameContent.Open(folder, NullLoggerFactory.Instance);
        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path), models: game.ModelFacts);
        int from = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : timeline.FirstTick + 1000;
        int frames = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 600;

        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance) { Weapons = game.Weapons };
        MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance)
        {
            Source = new ForcedPyro(new TimelineMoments(timeline)),
        };

        for (int frame = 0; frame < frames; frame++)
        {
            moments.Show(from + frame, new MomentView(from + frame, false, null, null, 54f, Playing: true));
        }

        ValidatedProps validated = moment.Validated;
        long total = validated.Made + validated.Reused;
        output.WriteLine(
            $"{Path.GetFileName(path)}: {frames} frames from {from}; copies made {validated.Made:N0}, reused {validated.Reused:N0} " +
            $"({(total == 0 ? 0d : 100d * validated.Reused / total):F1}% reused); held after the last frame {validated.Held}");

        if (validated.Made == 0)
        {
            output.WriteLine("CONTROL FAILED: nothing was redrawn, so the reuse rate measures nothing.");
        }
    }

    /// <summary>The recording's moments with Pyro flags for every frame.</summary>
    private sealed class ForcedPyro(TimelineMoments inner) : IMomentSource
    {
        private readonly ConVarPlayback _playback = new();

        public float IntervalPerTick => inner.IntervalPerTick;

        public int? Recorder => inner.Recorder;

        public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true) => inner.PlayersAt(tick, into, interpolating);

        public ScenePlayer? ActivityPlayerAt(double tick, int entityIndex) => inner.ActivityPlayerAt(tick, entityIndex);

        public void FrameStart(double lastRead, double frameTick) => inner.FrameStart(lastRead, frameTick);

        public void PropsAt(double tick, ICollection<SceneProp> into, int? viewEntity = null, bool interpolating = true) =>
            inner.PropsAt(tick, into, viewEntity, interpolating);

        public void BonesSetUp(IReadOnlySet<int> entities, double tick) => inner.BonesSetUp(entities, tick);

        public int? RoundStateAt(double tick) => inner.RoundStateAt(tick);

        public int HolidayVisionFlagsAt(double tick) => inner.HolidayVisionFlagsAt(tick);

        public VisionFrame? VisionFrameAt(double frameRead, double tick) =>
            new(VisionModels.PyroFlag, VisionModels.PyroFlag, _playback);

        public int HalloweenScenarioAt(double tick) => inner.HalloweenScenarioAt(tick);

        public float ServerTimeAt(double tick) => inner.ServerTimeAt(tick);

        public IReadOnlyList<SceneDormantPlayer> DormantPlayersAt(double tick) => inner.DormantPlayersAt(tick);

        public bool IsDormantAt(int entity, double tick) => inner.IsDormantAt(entity, tick);

        public int? DormantSinceAt(int entity, double tick) => inner.DormantSinceAt(entity, tick);

        public void OnNewModel(int entityIndex, IReadOnlyList<bool> looping, bool staticProp, Func<int, bool>? sequenceLoops = null) =>
            inner.OnNewModel(entityIndex, looping, staticProp, sequenceLoops);
    }
}
