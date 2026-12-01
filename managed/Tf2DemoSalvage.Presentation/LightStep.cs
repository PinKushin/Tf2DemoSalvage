using System.Collections.Generic;

using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// One tick of a pre-roll's light step (D271, above Valve): the moment built and posed for what a checkpoint keeps
/// (<see cref="SavedEntityState"/>, the feet) and nothing else, through one fixed view. Shared by a seek's pre-roll
/// (`FramePresenter`) and the background checkpoint pass (`CheckpointPass`), so the two keep the same state.
/// </summary>
/// <remarks>
/// **Its own view, not the window's**: the pass has no window, and a checkpoint kept under the watcher's camera of the
/// moment would differ from the pass's at the same tick wherever the sample depends on the view (the followed entity is not
/// interpolated; a paused transport interpolates nothing). So every light step reads <see cref="View"/>: playing, third
/// person, following nobody — a playthrough. The ticks a target's own window poses (<see cref="SceneCheckpoints.PreRollTicks"/>)
/// go through the window's show as before, so its bounded state is rebuilt under the watcher's view. That the integrated
/// cycles a checkpoint holds do not depend on the view is *measured on one synthetic player*
/// (`CheckpointPassTests.Checkpoint_UnderAWatcherFollowingTheScout_EqualsTheLightStepsView`); a real demo's followed-entity
/// interpolation is not (RISKS B876).
/// </remarks>
internal sealed class LightStep(MomentPresenter moments, MomentScene moment, EntityModelSet models)
{
    private readonly List<FiredAnimationEvent> _fired = [];

    /// <summary>The view every light step reads: a playthrough's, third person, following nobody.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The view.</returns>
    public static MomentView View(int tick) => new(tick, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f, Playing: true);

    /// <summary>Builds and poses one tick, light, entities only, with every flag the step sets put back afterwards.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="deals">Deals what a played frame at the tick deals, silently, from the events this pose fired (B876); null deals nothing.</param>
    /// <remarks>The caller sets what a pre-roll holds around its ticks (corpses, the skip frames' reading on); this sets the step's own.</remarks>
    public void Step(int tick, SoundPresenter? deals = null)
    {
        (bool light, bool entities, bool simulates, bool walks, bool paused, bool preRolls) =
            (moment.LightStep, moment.EntitiesOnly, models.SimulatesOnly, models.WalksEvents, models.Paused, moments.PreRolls);

        moment.LightStep = true;
        moment.EntitiesOnly = true;
        models.SimulatesOnly = true;
        models.WalksEvents = true;
        models.Paused = false;
        moments.PreRolls = true;

        try
        {
            moments.Show(tick, View(tick));
            moments.PoseNow(ViewFrustum.Nothing);

            // Walked, so each entity's place in its events moves as playing moves it; dealt silently, never played (B876).
            _fired.Clear();
            models.TakeFiredEvents(_fired);
            deals?.EmitAnimationSounds(tick, _fired, moments.Source);
            deals?.DealOnly(tick);
        }
        finally
        {
            _fired.Clear();
            (moment.LightStep, moment.EntitiesOnly, models.SimulatesOnly, models.WalksEvents, models.Paused, moments.PreRolls) =
                (light, entities, simulates, walks, paused, preRolls);
        }
    }
}
