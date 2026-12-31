using System;

using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>The work one frame is made of, as the frame sequencer sees it.</summary>
/// <remarks>
/// **Events out, methods in**, matching <see cref="IPlaybackView"/>. Each member is one stage of
/// Valve's client frame; none of them decides when it runs.
///
/// **Named for Valve's stages rather than for our methods**, so the parity claim is checkable by
/// reading. `Simulate` is `IGameSystem::UpdateAllSystems`, `PlaceCamera` is `CalcView` plus
/// `ComputeCameraVariables`, `UpdateListener` is `engine->SetAudioState`, and `ProjectWorld` is
/// `SetupVis`.
/// </remarks>
/// <summary>A frame's VGUI on its way from the stage that builds it to the stage that draws it.</summary>
/// <remarks>
/// **Opaque to whatever carries it** (D214): a window implements <see cref="IFrameSteps"/> and passes this through
/// without naming what is inside, which is the draw list. It still travels as an ARGUMENT — a field between the two
/// stages is the shape that produced B193 and B196.
/// </remarks>
public readonly record struct FrameOverlay
{
    /// <summary>Wraps a draw list, or none.</summary>
    /// <param name="list">The draw list, or null when there is no surface yet.</param>
    internal FrameOverlay(VguiDrawList? list) => List = list;

    /// <summary>The draw list, or null when there is no surface yet.</summary>
    internal VguiDrawList? List { get; }
}

public interface IFrameSteps
{
    /// <summary>Advance the world to the moment this frame shows.</summary>
    /// <remarks>Valve: `IGameSystem::UpdateAllSystems( frametime )`, `cdll_client_int.cpp:1308`.</remarks>
    public void Simulate();

    /// <summary>Work out where the eye is and hand the camera to the GPU.</summary>
    /// <remarks>
    /// Valve: `ComputeCameraVariables( viewEye.origin, viewEye.angles, ... )`, `view.cpp:779`.
    ///
    /// **In `mat_queue_mode 2` this is where the previous frame's draw is waited for, at the pose inside it** (B581,
    /// finding 98 §9 step 5): the cull before the pose writes only its own view half and overlaps the draw. Not where the
    /// engine waits: `CMaterialSystem::EndFrame` waits for frame N-1 only at the hand-off of frame N (finding 99 section
    /// 2); the pose, the particles and the HUD are not yet double-buffered.
    /// </remarks>
    public void PlaceCamera();

    /// <summary>Put the ears where the eye is, and play what is due.</summary>
    /// <remarks>Valve: `engine->SetAudioState( audioState )`, `view.cpp:796`.</remarks>
    public void UpdateListener();

    /// <summary>Rebuild the projected world, if anything invalidated it.</summary>
    /// <remarks>Valve: `SetupVis( viewRender, visFlags, pCustomVisibility )`, `viewrender.cpp:1415`.</remarks>
    public void ProjectWorld();

    /// <summary>Apply the opening state, or take a screenshot, if either is due.</summary>
    /// <remarks>
    /// Ours, not Valve's — there is no automatic capture in the engine's frame. **Runs first**,
    /// because applying the opening state seeks (B431).
    ///
    /// **Named `TakeShot` rather than `Capture` because the view is a `Control`**, and
    /// `Control.Capture` is WinForms' mouse capture. Implementing the obvious name would have hidden
    /// a base member that decides where mouse input goes — the compiler refuses it (CS0108), and
    /// `new` would have silenced the refusal rather than the hazard.
    /// </remarks>
    public void TakeShot();

    /// <summary>Lay out and paint this frame's VGUI.</summary>
    /// <returns>The frame's VGUI, to hand to <see cref="Draw"/>.</returns>
    public FrameOverlay BuildOverlay();

    /// <summary>Draw the frame.</summary>
    /// <param name="overlay">What <see cref="BuildOverlay"/> returned.</param>
    public void Draw(FrameOverlay overlay);

    /// <summary>Paint the sound on if this frame is running long, between its stages.</summary>
    /// <param name="part">The stage that has just ended, for the log of a gap.</param>
    /// <remarks>
    /// Valve: `engine->Sound_ExtraUpdate()`, called from seven places inside its render (`viewrender.cpp:1456` to `:5613`). These are between the
    /// frame's stages instead, so a long stage is not broken up as TF2's render is. Nothing where the paint has its own thread, or there is no sound.
    /// </remarks>
    public void MoreSound(string part)
    {
        // No sound to paint on.
    }

    /// <summary>Opens or closes the host frame every other step runs in (B873 review 10, items 1-2).</summary>
    /// <param name="open">True before the first step, false after the last.</param>
    /// <remarks>Valve: `_Host_RunFrame`, which renders once after all its read loops.</remarks>
    public void HostFrame(bool open);
}

/// <summary>Runs one frame's stages in the engine's order, and times each of them.</summary>
/// <remarks>
/// **This was the body of <c>MainForm.RenderFrame</c>** (B188, D90), and moving it is not
/// housekeeping — **the order was wrong, and it was wrong because it lived somewhere no test could
/// reach** (B203). A window cannot be asked what order it does things in; this can.
///
/// **Valve computes the camera and the listener from the same eye, in adjacent statements**
/// (`game/client/view.cpp:778-796`):
///
/// <code>
/// ComputeCameraVariables( viewEye.origin, viewEye.angles, &amp;g_vecVForward, ... );
///
/// // set up the hearing origin...
/// AudioState_t audioState;
/// audioState.m_Origin = viewEye.origin;
/// audioState.m_Angles = viewEye.angles;
/// engine->SetAudioState( audioState );
/// </code>
///
/// and simulates strictly before rendering: `UpdateAllSystems` is called from
/// `CHLClient::HudUpdate` (`cdll_client_int.cpp:1308`), which runs before the view is built at all.
///
/// **We did neither.** Sound ran first, so the listener sat at the previous frame's eye; and the
/// world advanced *after* the camera was uploaded, so every drawn entity was one tick ahead of the
/// view looking at it — and the viewmodel, whose camera is rebuilt during the advance, was a tick
/// ahead of the world it is drawn over.
///
/// **Each phase is named where it is timed, not by position.** The previous shape passed eight
/// timestamps positionally into `FramePhases.Between`, so its parameter names encoded the order a
/// second time: reordering the stages without reordering that argument list would have relabelled
/// every column and reported the fix as a regression somewhere else.
/// </remarks>
public static class FrameSequence
{
    /// <summary>Run one frame.</summary>
    /// <param name="steps">The stages to run.</param>
    /// <param name="clock">What the stages are timed by; null is the stopwatch.</param>
    /// <returns>How long each stage took.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="steps"/> is null.</exception>
    public static FramePhases Run(IFrameSteps steps, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(steps);

        clock ??= TimeProvider.System;
        long start = clock.GetTimestamp();

        steps.HostFrame(open: true);

        try
        {
            return RunSteps(steps, clock, start);
        }
        finally
        {
            steps.HostFrame(open: false);
        }
    }

    private static FramePhases RunSteps(IFrameSteps steps, TimeProvider clock, long start)
    {
        // **The shot stage FIRST, because it can seek** (B431). It applies the opening state, and
        // run after the camera and the projection it left this frame drawing a pose made before
        // the seek — three cobwebs at the wrong camera on z1800 at tick 20000. The engine takes new
        // state in FRAME_NET_UPDATE_START..END, before FRAME_RENDER_START (`cdll_int.h:134-152`).
        // A capture it asks for is still of THIS frame's draw: `CaptureNextFrame` fires on present.
        // Between the stages `MoreSound`, but before the listener, whose own step paints.
        long capture = Time(clock, steps.TakeShot);
        steps.MoreSound("the seek or the shot");
        long advance = Time(clock, steps.Simulate);
        steps.MoreSound("the demo's step");

        // A queued draw's wait is inside the camera stage, at its pose, and has its own `camera wait` part (B581 rung 2).
        long camera = Time(clock, steps.PlaceCamera);
        long sound = Time(clock, steps.UpdateListener);
        long project = Time(clock, steps.ProjectWorld);
        steps.MoreSound("the world");

        long hudAt = clock.GetTimestamp();
        FrameOverlay overlay = steps.BuildOverlay();
        long hud = clock.GetTimestamp() - hudAt;
        steps.MoreSound("the HUD");

        long draw = Time(clock, () => steps.Draw(overlay));
        steps.MoreSound("the draw");

        return new FramePhases(
            Sound: sound,
            Camera: camera,
            Project: project,
            Advance: advance,
            Capture: capture,
            Hud: hud,
            Draw: draw,
            Total: clock.GetTimestamp() - start);
    }

    /// <summary>How long a stage took, in stopwatch ticks.</summary>
    private static long Time(TimeProvider clock, Action stage)
    {
        long at = clock.GetTimestamp();
        stage();
        return clock.GetTimestamp() - at;
    }
}
