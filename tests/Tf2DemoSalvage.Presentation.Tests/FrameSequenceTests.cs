using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The order the stages of a frame run in.</summary>
/// <remarks>
/// **These exist because the order was wrong for as long as it lived in the form** (B203). Every
/// stage had its own tests and all of them passed; nothing could ask what order they ran in,
/// because the answer was a sequence of statements inside a window.
///
/// **The prediction is Valve's, written down before ours was measured** — `view.cpp:778-796` for
/// camera-then-listener, `cdll_client_int.cpp:1308` for simulate-before-render.
/// </remarks>
public sealed class FrameSequenceTests
{
    [Test]
    public void Run_OverAFrame_FollowsTheEnginesStageOrder()
    {
        // The whole claim in one assertion. Valve simulates in `HudUpdate`, before the view exists;
        // then builds the camera; then sets the audio state from that same eye; then vis; then
        // draws. `TakeShot` comes FIRST because it can seek (the opening state, B431), and the
        // engine takes new state in FRAME_NET_UPDATE_* before FRAME_RENDER_START
        // (`public/cdll_int.h:134-152`).
        RecordingSteps steps = new();

        FrameSequence.Run(steps);

        // Every stage inside one host frame (B873 review 10, items 1-2): a reprojection in `ProjectWorld` is the frame its
        // skip landed in.
        steps.Ran.ShouldBe(
        [
            "HostFrame open",
            "TakeShot",
            "Simulate",
            "PlaceCamera",
            "UpdateListener",
            "ProjectWorld",
            "BuildOverlay",
            "Draw",
            "HostFrame close",
        ]);
    }

    /// <summary>
    /// `Sound_ExtraUpdate` runs between the parts of a frame (`viewrender.cpp:1456` to `:5613`), so a long one leaves no gap in the sound but where one
    /// stage alone outlasts what is painted. Not before the listener's own step, which paints.
    /// </summary>
    [Test]
    public void Run_OverAFrame_PaintsTheSoundOnBetweenTheStages()
    {
        RecordingSteps steps = new();

        FrameSequence.Run(steps);

        steps.SoundAfter.ShouldBe(["TakeShot", "Simulate", "ProjectWorld", "BuildOverlay", "Draw"]);
    }

    [Test]
    public void Run_WhenTheShotStageSeeks_DrawsThePoseOfTheSoughtTickAtItsCamera()
    {
        // **B431.** The opening state is applied inside the shot stage. It ran after the camera and
        // the projection, so the frame drawn right after the seek showed a pose made BEFORE it:
        // three cobwebs at the pre-seek camera on z1800 at tick 20000. A frame must never be drawn
        // from a pose older than the state it claims to show.
        SeekingSteps steps = new(soughtTick: 20000, soughtCamera: 7);

        FrameSequence.Run(steps);

        steps.Drawn.ShouldBe((20000, 7));
    }

    /// <summary>A shot stage that seeks, and a camera and draw that carry what they were built from.</summary>
    private sealed class SeekingSteps(int soughtTick, int soughtCamera) : IFrameSteps
    {
        private (int Tick, int Camera) _state = (0, 0);

        private (int Tick, int Camera) _posed = (-1, -1);

        /// <summary>The tick and camera of the pose the draw was handed.</summary>
        public (int Tick, int Camera) Drawn { get; private set; } = (-1, -1);

        public void HostFrame(bool open)
        {
            // No moment is shown: no frame identity to keep.
        }

        public void TakeShot() => _state = (soughtTick, soughtCamera);

        public void Simulate()
        {
            // Nothing advances: the viewer is paused at the opening tick.
        }

        public void PlaceCamera() => _posed = _state;

        public void UpdateListener()
        {
            // No sound in this frame's question.
        }

        public void ProjectWorld()
        {
            // The pose was taken with the camera; projecting adds nothing this test reads.
        }

        public FrameOverlay BuildOverlay() => default;

        public void Draw(FrameOverlay overlay) => Drawn = _posed;
    }

    [Test]
    public void Run_OverAFrame_HearsFromTheEyeItJustPlaced()
    {
        // **The narrow claim, stated on its own so a failure names the cause.** `SetAudioState` is
        // four statements after `ComputeCameraVariables` and reads the same `viewEye`. Ours ran
        // sound FIRST, so the listener sat where the eye had been on the previous frame — audible
        // as sound lagging the view during a fast turn, and indistinguishable from a wrong
        // panning law.
        RecordingSteps steps = new();

        FrameSequence.Run(steps);

        steps.Ran.IndexOf("UpdateListener")
            .ShouldBeGreaterThan(steps.Ran.IndexOf("PlaceCamera"));
    }

    [Test]
    public void Run_OverAFrame_SimulatesBeforePlacingTheCamera()
    {
        // The other half, also stated alone. `UpdateAllSystems` runs in `HudUpdate` — before the
        // render, not inside it. Ours advanced the demo AFTER uploading the camera, so the frame
        // drew tick T+1's entities through tick T's eye, and the viewmodel camera (rebuilt during
        // the advance) through T+1's.
        RecordingSteps steps = new();

        FrameSequence.Run(steps);

        steps.Ran.IndexOf("Simulate")
            .ShouldBeLessThan(steps.Ran.IndexOf("PlaceCamera"));
    }

    [TestCase("Simulate", nameof(FramePhases.Advance))]
    [TestCase("PlaceCamera", nameof(FramePhases.Camera))]
    [TestCase("UpdateListener", nameof(FramePhases.Sound))]
    [TestCase("ProjectWorld", nameof(FramePhases.Project))]
    [TestCase("TakeShot", nameof(FramePhases.Capture))]
    [TestCase("BuildOverlay", nameof(FramePhases.Hud))]
    [TestCase("Draw", nameof(FramePhases.Draw))]
    public void Run_WithOneSlowStageOfSeven_ChargesTheTimeToThatStagesColumn(
        string stage, string column)
    {
        // **This replaces the pairing test that guarded `FramePhases.Between`** (B203), and is
        // strictly stronger: rather than checking one arithmetic chain it walks EVERY stage and
        // pins it to its column. A stage wired to the wrong field — the mislabelling the old
        // positional shape made easy — fails here whichever pair got swapped.
        //
        // One slow stage at a time, because a single expensive stage is the only condition where
        // correct and mislabelled predict different columns. With every stage equally fast, every
        // possible mapping agrees.
        RecordingSteps steps = new() { SlowStage = stage };

        FramePhases phases = FrameSequence.Run(steps);

        long charged = Column(phases, column);

        foreach (string other in Columns)
        {
            if (other == column)
            {
                continue;
            }

            charged.ShouldBeGreaterThan(
                Column(phases, other),
                $"{stage} was the only slow stage, so {column} should exceed {other}");
        }
    }

    [Test]
    public void Run_OverAFrame_HandsTheOverlayItBuiltToTheDraw()
    {
        // The overlay travels as an argument rather than through a field on the view — the shape
        // that produced B193 and B196, where a moved assignment became a property nobody set.
        RecordingSteps steps = new();

        FrameSequence.Run(steps);

        steps.Drawn.List.ShouldNotBeNull().ShouldBeSameAs(steps.Built.List);
    }

    /// <remarks>
    /// **The queued frame's contract (B581, D228 rung 2)**: the previous frame's draw overlaps the shot and simulate stages
    /// of the next and the camera stage up to its pose, and nothing after it — the particles, the HUD, which write what
    /// the draw reads. The sequence itself no longer waits: the wait is the pose's own, inside `PlaceCamera`
    /// (`ViewerPresenter.PoseOver`, held by `ViewerPresenterTests.UploadCameraOver_InModeTwoWithAFrameInFlight_…`), which
    /// these steps stand in for by draining at the end of theirs. Deterministic: the in-flight draw is held on a gate that
    /// only the drain itself opens, so a stage that ran before the drain sees the frame in flight however fast the machine is.
    /// </remarks>
    [Test]
    public void Run_InModeTwo_OverlapsTheStagesUpToTheCamerasPose()
    {
        using QueuedSteps steps = new(Render.MaterialThreadMode.QueuedThreaded);

        FrameSequence.Run(steps);
        steps.InFlightAt.Clear();
        FrameSequence.Run(steps);
        steps.Queue.Lock();

        steps.InFlightAt.ShouldBe(
        [
            ("TakeShot", true),
            ("Simulate", true),
            ("PlaceCamera", true),
            ("UpdateListener", false),
            ("ProjectWorld", false),
            ("BuildOverlay", false),
        ]);
    }

    /// <remarks>Mode 0 is today's serial path: the draw runs on the thread that ran the frame (`MATERIAL_SINGLE_THREADED`).</remarks>
    [Test]
    public void Run_InModeZero_DrawsOnTheCallingThread()
    {
        using QueuedSteps steps = new(Render.MaterialThreadMode.SingleThreaded);

        FrameSequence.Run(steps);

        steps.DrewOn.ShouldBe(Environment.CurrentManagedThreadId);
    }

    /// <summary>Steps whose draw goes through a real render queue and is held until a drain opens the gate.</summary>
    private sealed class QueuedSteps : IFrameSteps, IDisposable
    {
        private readonly System.Threading.ManualResetEventSlim _gate = new();

        public QueuedSteps(Render.MaterialThreadMode mode)
        {
            Queue = new Render.QueuedRenderThread { Mode = mode };
            Queue.Waiting = _ => _gate.Set();
        }

        public Render.QueuedRenderThread Queue { get; }

        /// <summary>Each stage, and whether a draw was in flight when it ran.</summary>
        public List<(string Stage, bool InFlight)> InFlightAt { get; } = [];

        /// <summary>The thread the last draw ran on.</summary>
        public int DrewOn { get; private set; } = -1;

        public void HostFrame(bool open)
        {
            // No moment is shown: no frame identity to keep.
        }

        public void TakeShot() => Note("TakeShot");

        public void Simulate() => Note("Simulate");

        /// <summary>The cull, then the pose's drain, as `UploadCameraOver` runs them.</summary>
        public void PlaceCamera()
        {
            Note("PlaceCamera");
            Queue.FinishPreviousDraw();
        }

        public void UpdateListener() => Note("UpdateListener");

        public void ProjectWorld() => Note("ProjectWorld");

        public FrameOverlay BuildOverlay()
        {
            Note("BuildOverlay");
            return default;
        }

        public void Draw(FrameOverlay overlay) =>
            Queue.Submit(() =>
            {
                DrewOn = Environment.CurrentManagedThreadId;

                if (Queue.Mode == Render.MaterialThreadMode.QueuedThreaded)
                {
                    _gate.Wait();
                }
            });

        public void Dispose()
        {
            _gate.Set();
            Queue.Dispose();
            _gate.Dispose();
        }

        private void Note(string stage) => InFlightAt.Add((stage, Queue.InFlight));
    }

    [Test]
    public void Run_WithNoSteps_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => FrameSequence.Run(steps: null!));
    }

    /// <summary>Every per-stage column of <see cref="FramePhases"/>, excluding the total.</summary>
    private static readonly string[] Columns =
    [
        nameof(FramePhases.Sound),
        nameof(FramePhases.Camera),
        nameof(FramePhases.Project),
        nameof(FramePhases.Advance),
        nameof(FramePhases.Capture),
        nameof(FramePhases.Hud),
        nameof(FramePhases.Draw),
    ];

    /// <summary>Reads one named column, so the mapping can be asserted from a table.</summary>
    private static long Column(FramePhases phases, string column) => column switch
    {
        nameof(FramePhases.Sound) => phases.Sound,
        nameof(FramePhases.Camera) => phases.Camera,
        nameof(FramePhases.Project) => phases.Project,
        nameof(FramePhases.Advance) => phases.Advance,
        nameof(FramePhases.Capture) => phases.Capture,
        nameof(FramePhases.Hud) => phases.Hud,
        nameof(FramePhases.Draw) => phases.Draw,
        _ => throw new ArgumentOutOfRangeException(nameof(column), column, "not a phase column"),
    };

    /// <summary>Records which stage ran when, and can make one of them slow.</summary>
    private sealed class RecordingSteps : IFrameSteps
    {
        private readonly FrameOverlay _overlay = new(new VguiDrawList(_ => (0, 0)));

        /// <summary>The stages that ran, in order.</summary>
        public List<string> Ran { get; } = [];

        /// <summary>A stage to burn time in, or null for none.</summary>
        public string? SlowStage { get; init; }

        /// <summary>What <see cref="BuildOverlay"/> returned.</summary>
        public FrameOverlay Built { get; private set; }

        /// <summary>What <see cref="Draw"/> was given.</summary>
        public FrameOverlay Drawn { get; private set; }

        public void Simulate() => Mark("Simulate");

        public void PlaceCamera() => Mark("PlaceCamera");

        public void UpdateListener() => Mark("UpdateListener");

        public void ProjectWorld() => Mark("ProjectWorld");

        public void TakeShot() => Mark("TakeShot");

        /// <summary>The stage each <see cref="MoreSound"/> came after.</summary>
        public List<string> SoundAfter { get; } = [];

        public void MoreSound(string part) => SoundAfter.Add(Ran[^1]);

        public void HostFrame(bool open) => Ran.Add(open ? "HostFrame open" : "HostFrame close");

        public FrameOverlay BuildOverlay()
        {
            Mark("BuildOverlay");
            Built = _overlay;
            return _overlay;
        }

        public void Draw(FrameOverlay overlay)
        {
            Mark("Draw");
            Drawn = overlay;
        }

        /// <summary>Notes that a stage ran, spinning if it is the one chosen to be slow.</summary>
        /// <remarks>
        /// **A spin rather than a sleep**, because the ban on `Thread.Sleep` is about
        /// synchronisation and this is neither waiting for nor racing anything — it is making a
        /// measurable amount of work happen. Spinning on the same clock the code under test reads
        /// is also the only way to guarantee the tick count actually moves.
        /// </remarks>
        private void Mark(string stage)
        {
            Ran.Add(stage);

            if (stage != SlowStage)
            {
                return;
            }

            long until = System.Diagnostics.Stopwatch.GetTimestamp()
                + (System.Diagnostics.Stopwatch.Frequency / 200);

            System.Threading.SpinWait.SpinUntil(
                () => System.Diagnostics.Stopwatch.GetTimestamp() >= until);
        }
    }
}
