using System;

using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// One tick of a pre-roll's light step (D271, above Valve): the moment built and posed for what a checkpoint keeps
/// (<see cref="SavedEntityState"/>) and nothing else, through one fixed view. Shared by a seek's pre-roll
/// (`FramePresenter`) and the background checkpoint pass (`CheckpointPass`), so the two keep the same state.
/// </summary>
/// <remarks>
/// **Its own view, not the window's**: the pass has no window, and a checkpoint kept under the watcher's camera of the
/// moment would differ from the pass's at the same tick wherever the sample depends on the view (the followed entity is not
/// interpolated; a paused transport interpolates nothing). So every light step reads one view for every caller: **the demo's
/// own camera** where one is given (<see cref="Camera"/>, D272) — culling, and setting bones up for what it draws whose setup can write a kept state (B876 fix 8c item 1), so the draw-dependent state a checkpoint keeps is that camera's — or, with none, <see cref="View"/>:
/// playing, third person, following nobody, drawing nothing. The ticks a target's own window poses
/// (<see cref="SceneCheckpoints.PreRollTicks"/>) go through the window's show as before, under the watcher's view. That the
/// integrated cycles a checkpoint holds do not depend on the view is *measured on one synthetic player*
/// (`CheckpointPassTests.Checkpoint_UnderAWatcherFollowingTheScout_EqualsTheLightStepsView`); a real demo's followed-entity
/// interpolation is not (RISKS B876).
/// </remarks>
internal sealed class LightStep(MomentPresenter moments, MomentScene moment, EntityModelSet models)
{
    /// <summary>The view every light step reads with no camera: a playthrough's, third person, following nobody.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The view.</returns>
    public static MomentView View(int tick) => new(tick, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f, Playing: true);

    /// <summary>
    /// The demo's own camera at a tick (D272), or null — the function, or its answer — to draw nothing: the pass's own
    /// `DemoCamera`, played once a tick from the first, or for a seek's light ticks what that rig answered (`CheckpointPass.ShotAt`).
    /// </summary>
    public Func<double, DemoShot?>? Camera { get; set; }

    /// <summary>The shot the last <see cref="Step"/> culled by, or null when it drew nothing: what the pass records.</summary>
    public DemoShot? Shot { get; private set; }

    /// <summary>The level's main-view walk the camera's tick collates over, or null for every leaf (B876).</summary>
    public ViewLeaves? Leaves { get; set; }

    /// <summary>
    /// Places the decals of a tick, as the played frame steps them (`DecalEffects.Advance`, D270); null places none.
    /// </summary>
    public Action<int>? Decals { get; set; }

    /// <summary>Builds and poses one tick, light, entities only, with every flag the step sets put back afterwards.</summary>
    /// <param name="tick">The tick.</param>
    /// <remarks>The caller sets what a pre-roll holds around its ticks (corpses, the skip frames' reading on); this sets the step's own.</remarks>
    public void Step(int tick)
    {
        (bool light, bool entities, bool simulates, bool preRolls) =
            (moment.LightStep, moment.EntitiesOnly, models.SimulatesOnly, moments.PreRolls);

        DemoShot? shot = Camera?.Invoke(tick);

        Shot = shot;

        moment.LightStep = true;
        moment.EntitiesOnly = true;

        // Under the demo's camera what it draws is simulated in full, and set up where a kept state can change (D272).
        models.SimulatesOnly = shot is null;
        moments.PreRolls = true;

        // The jump count the models were last given (D279 review 7): an unheld build records it, and 0 would read as a jump.
        MomentView view = View(tick) with { Jumps = models.JiggleJumps };

        try
        {
            if (shot is { } demo)
            {
                moments.Show(tick, view with { FirstPerson = demo.FirstPerson, Followed = demo.Followed, Eye = demo.FirstPerson ? demo.Camera : null });
                moments.PoseNow(demo.Camera.Frustum(), Leaves?.From(demo.Camera) ?? default, eye: demo.Camera.Origin);
            }
            else
            {
                moments.Show(tick, view);
                moments.PoseNow(ViewFrustum.Nothing);
            }

            // After the pose, as the played frame's decal step: its hitbox traces set up whom they test.
            Decals?.Invoke(tick);
        }
        finally
        {
            (moment.LightStep, moment.EntitiesOnly, models.SimulatesOnly, moments.PreRolls) = (light, entities, simulates, preRolls);
        }
    }
}
