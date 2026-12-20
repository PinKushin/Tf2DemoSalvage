using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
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
/// interpolated; a paused transport interpolates nothing). So every light step reads one view for every caller: **the demo's
/// own camera** where one is given (<see cref="Camera"/>, D272) — culling, setting bones up for what it draws whose setup can write a kept state (B876 fix 8c item 1), and firing
/// what its viewmodel fires, so the draw-dependent state a checkpoint keeps is that camera's — or, with none, <see cref="View"/>:
/// playing, third person, following nobody, drawing nothing. The ticks a target's own window poses
/// (<see cref="SceneCheckpoints.PreRollTicks"/>) go through the window's show as before, under the watcher's view. That the
/// integrated cycles a checkpoint holds do not depend on the view is *measured on one synthetic player*
/// (`CheckpointPassTests.Checkpoint_UnderAWatcherFollowingTheScout_EqualsTheLightStepsView`); a real demo's followed-entity
/// interpolation is not (RISKS B876).
/// </remarks>
internal sealed class LightStep(MomentPresenter moments, MomentScene moment, EntityModelSet models)
{
    private readonly List<FiredAnimationEvent> _fired = [];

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

    /// <summary>What a checkpoint keeps of the two decks: the camera-free one, the demo camera's beside it; null with no deck.</summary>
    /// <param name="deals">The camera-free deck, or null.</param>
    /// <param name="viewDeals">The demo camera's, or null.</param>
    /// <returns>The copy to keep, or null.</returns>
    /// <remarks>The demo camera's deck keeps no window: only an adoption under another camera merges one (L4).</remarks>
    public static Func<object?>? SaveDecks(SoundPresenter? deals, SoundPresenter? viewDeals) =>
        deals is null ? null : () => deals.SaveDeck() with { View = viewDeals is null ? null : viewDeals.SaveDeck() with { Window = null, WindowStart = null } };

    /// <summary>The level's main-view walk the camera's tick collates over, or null for every leaf (B876).</summary>
    public ViewLeaves? Leaves { get; set; }

    /// <summary>
    /// The decal step at a tick, as the played frame steps it (`DecalEffects.Advance`, D270): every tick places its decals,
    /// and under the demo's camera the client bullets' landing sounds it answers are dealt. Null places and hears none.
    /// </summary>
    public Func<int, IReadOnlyList<SceneSound>>? Landings { get; set; }

    /// <summary>
    /// What a host read and made through a tick, for the decks to deal (D283): the checkpoint pass's walk
    /// (`DemoPlayback.WalkedThrough`). Null reads the host its moments landed on the tick, as a seek's pre-roll does.
    /// </summary>
    public Func<int, HostReads?>? Heard { get; set; }

    /// <summary>
    /// The whizzes the tracers made at a tick make, heard from a camera through a deck's whiz decision (`BurstEffects.WhizzesAt`,
    /// B876 fix 11): beside <see cref="Landings"/>, under the demo's camera; null hears none.
    /// </summary>
    public Func<int, FreeCamera, TracerWhizGate, IReadOnlyList<SceneSound>>? Whizzes { get; set; }

    /// <summary>Builds and poses one tick, light, entities only, with every flag the step sets put back afterwards.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="deals">
    /// Deals what a played frame at the tick deals, silently, from the events this pose fired (B876), **the view's own
    /// excepted** — a viewmodel's: the camera-free deck every seek starts from; null deals nothing.
    /// </param>
    /// <param name="viewDeals">
    /// The demo camera's deck (D272; B876 fix 8c item 2): the same deals plus the view's — the viewmodel's events and
    /// <see cref="Landings"/> — which a seek watched with that camera restores; null keeps none.
    /// </param>
    /// <remarks>The caller sets what a pre-roll holds around its ticks (corpses, the skip frames' reading on); this sets the step's own.</remarks>
    public void Step(int tick, SoundPresenter? deals = null, SoundPresenter? viewDeals = null)
    {
        (bool light, bool entities, bool simulates, bool walks, bool paused, bool preRolls) =
            (moment.LightStep, moment.EntitiesOnly, models.SimulatesOnly, models.WalksEvents, models.Paused, moments.PreRolls);

        DemoShot? shot = Camera?.Invoke(tick);

        Shot = shot;

        moment.LightStep = true;
        moment.EntitiesOnly = true;

        // Under the demo's camera what it draws is simulated in full, and set up where a kept state can change (D272).
        models.SimulatesOnly = shot is null;
        models.WalksEvents = true;
        models.Paused = false;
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

            // Walked, so each entity's place in its events moves as playing moves it; dealt silently, never played (B876).
            _fired.Clear();
            models.TakeFiredEvents(_fired);

            // After the pose, as the played frame's decal step: its hitbox traces set up whom they test, deck or none. Every
            // tick, since it places the decals a checkpoint keeps; heard only under the demo's camera, whose deck it is.
            IReadOnlyList<SceneSound> stepped = Landings?.Invoke(tick) ?? [];
            IReadOnlyList<SceneSound> landed = shot is not null ? stepped : [];

            // What a host read and made through the tick, whose sounds the decks deal (D283).
            HostReads? hosted = Heard is { } reads ? reads(tick) : HostReads.Of((moments.Source as TimelineMoments)?.DrawnHost(tick));

            if (viewDeals is not null)
            {
                viewDeals.EmitAnimationSounds(tick, _fired, moments.Source);

                foreach (SceneSound landing in landed)
                {
                    viewDeals.Emit(landing);
                }

                // The tracers' whizzes through the demo camera's own wait, as its played frame hears them (fix 11).
                if (shot is { } heard && Whizzes is { } whizzes)
                {
                    foreach (SceneSound whiz in whizzes(tick, heard.Camera, viewDeals.Whizzes))
                    {
                        viewDeals.Emit(whiz);
                    }
                }

                viewDeals.DealOnly(tick, host: hosted);
            }

            // The camera-free deck: the world's events alone, no viewmodel's (`ViewmodelScene`'s indices).
            _fired.RemoveAll(static fired => fired.EntityIndex >= ViewmodelScene.ArmsEntityIndex);
            deals?.EmitAnimationSounds(tick, _fired, moments.Source);
            deals?.DealOnly(tick, host: hosted);
        }
        finally
        {
            _fired.Clear();
            (moment.LightStep, moment.EntitiesOnly, models.SimulatesOnly, models.WalksEvents, models.Paused, moments.PreRolls) =
                (light, entities, simulates, walks, paused, preRolls);
        }
    }
}
