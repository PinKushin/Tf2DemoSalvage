using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Microsoft.Extensions.Logging;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>The running simulation behind every corpse being drawn.</summary>
    /// <remarks>
    /// **Public so a probe or a test can ask what it did** — how many corpses are live, how many
    /// steps have run, and how many rebuilds a seek cost. Those are the only numbers that say the
    /// physics is running at all, because a corpse that is simulating and one that is not both draw.
    /// </remarks>
    public CorpsePhysics Corpses { get; } = new();

    /// <summary>Seconds per demo tick, which is the physics timestep.</summary>
    /// <remarks>
    /// **`PhysicsLevelInit` sets the solver's step to `gpGlobals-&gt;interval_per_tick`** under
    /// Valve's own comment — *"Always run client physics at this rate - helps keep ragdolls
    /// stable"* (`physics.cpp:177-180`). A viewer drawing at three hundred frames a second must not
    /// step physics three hundred times a second, so the corpse clock is derived from this and
    /// never from how often a frame was built.
    ///
    /// **Default 1/66 is TF2's**, and a demo carrying a different rate should set it — a wrong
    /// value does not fail, it makes corpses fall at the wrong speed.
    /// </remarks>
    public float IntervalPerTick { get; set; } = 1f / 66f;

    /// <summary>The DEMO's tick being drawn — absolute, not an offset into playback.</summary>
    /// <remarks>
    /// **The distinction is load-bearing and it cost two wrong corpses.** A demo's ticks do not
    /// start at zero (`docs/memory/demo-ticks-do-not-start-at-zero.md`), so `seconds / interval` is
    /// how far into PLAYBACK a frame is, while a corpse's `FirstTick` is an absolute tick from the
    /// file. Comparing the two froze every corpse whose death tick was numerically past the offset
    /// — it seeded at the drawn tick and stepped nothing — and made every earlier one simulate
    /// hundreds of ticks that never happened.
    ///
    /// **Set by the caller each frame** rather than derived here, because only the caller knows
    /// which tick it asked the timeline for.
    /// </remarks>
    public double CurrentTick { get; set; }

    /// <summary>`gpGlobals->realtime`: the wall clock in seconds, which jiggle bones step on (B615).</summary>
    /// <remarks>Set by the caller each frame, as <see cref="CurrentTick"/> is; pause and demo speed do not stop it.</remarks>
    public double RealTime { get; set; }

    /// <summary>Whether the viewer is paused, which holds every jiggle bone (D279, above Valve; B912).</summary>
    /// <remarks>Set by the caller each frame, as <see cref="RealTime"/> is; a pause recorded in the demo never sets it.</remarks>
    public bool HoldsJiggle
    {
        get => _holdsJiggle;
        set
        {
            if (value && !_holdsJiggle)
            {
                JigglePauses++;
            }

            _holdsJiggle = value;
        }
    }

    private bool _holdsJiggle;

    /// <summary>How many pauses <see cref="HoldsJiggle"/> has begun: which pause a held build is in (D279 review 4).</summary>
    /// <remarks>
    /// A bone held in one pause and not built while playing — culled — knows the next pause is a new one by this, where its
    /// own flag still says held (Fable).
    /// </remarks>
    public int JigglePauses { get; private set; }

    /// <summary>The transport's count of jumps, set beside <see cref="HoldsJiggle"/> (D279 review 3).</summary>
    public int JiggleJumps { get; set; }

    /// <summary>
    /// The `m_flAnimTime` `FrameAdvance` has restamped an entity to, in seconds, from the tick it joined the client-side
    /// animation list: the highest `gpGlobals->curtime` drawn since (<c>ClientClock.HighestCurTickBetween</c>, B880 review
    /// 14 item 5, review 15 item 4); null runs a client-animated cycle on the pass's own time.
    /// </summary>
    /// <remarks>
    /// Set by the caller each frame, as <see cref="RealTime"/> is. `FrameAdvance` returns without restamping while curtime
    /// is at or below the stamp (<c>c_baseanimating.cpp:5480-5485</c>), so a back-step holds the cycle and a fall adds its
    /// span; a new entity's stamp begins at its own curtime. A viewmodel's `C_BaseViewModel::Interpolate`
    /// (<c>c_baseviewmodel.cpp:175-195</c>) keeps no such stamp and runs on curtime itself.
    /// </remarks>
    public Func<int, double>? CycleSecondsFrom { get; set; }

    /// <summary>
    /// The client's run time in seconds, the sum of `gpGlobals->frametime` (<c>ClientClock.ClientTickAt</c>): what a gesture
    /// or scene layer steps on (multiplayer_animstate.cpp:1289, c_sceneentity.cpp:992), which a slam does not move (B880
    /// review 14, item 5); null runs them on the pass's own time.
    /// </summary>
    /// <remarks>Set by the caller each frame, as <see cref="RealTime"/> is.</remarks>
    public double? RunSeconds { get; set; }

    /// <summary>The bone-clock frame the last world pass ran on (finding 102).</summary>
    private long _worldBoneFrame;

    /// <summary>The passes run on the current bone-clock frame — a second run of one is the next frame.</summary>
    private readonly HashSet<string> _passesThisFrame = new(StringComparer.Ordinal);

    /// <summary>Each instance list's matrices, rewritten in place when that list is rebuilt (B585, <see cref="InstanceMatrices"/>).</summary>
    private readonly Dictionary<ICollection<ModelInstance>, InstanceMatrices> _matrices =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Where each model stands at this moment.</summary>
    /// <param name="props">What exists at this tick.</param>
    /// <param name="into">Filled with one entry per drawable entity; cleared first.</param>
    /// <param name="lightAt">The ambient cube at a world position, or null to leave models unlit.</param>
    /// <param name="sunAt">The sun at a world position, or null to apply no direct light.</param>
    /// <param name="seconds">Demo time, for advancing animation cycles.</param>
    /// <param name="frustum">
    /// The view being drawn, so a prop off screen is rejected before it is posed — the engine's
    /// order (B254). The default culls nothing.
    /// </param>
    /// <param name="views">
    /// The views' leaf lists collation walks (B262): only what a view collates is posed. The default — no
    /// view walk at all — collates every leaf, so the frustum alone decides.
    /// </param>
    /// <param name="pass">
    /// Which pass is drawing, for the tally's report — <c>world</c> or <c>viewmodel</c>. One
    /// <see cref="DrawTally"/> serves both and its line could not say which it counted, so a
    /// viewmodel pass (which is given no frustum, and therefore always reports nothing culled)
    /// read as evidence about the world cull.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// One matrix per entity, which is all that changes between frames. The geometry it points at
    /// was uploaded once and stays where it is.
    /// </remarks>
    public void Instances(
        IReadOnlyList<SceneProp> props,
        ICollection<ModelInstance> into,
        Func<float, float, float, PointLighting>? lightAt = null,
        Func<float, float, float, SunLight?>? sunAt = null,
        double seconds = 0d,
        ViewFrustum frustum = default,
        RenderableViews views = default,
        string pass = WorldPass)
    {
        ArgumentNullException.ThrowIfNull(props);
        ArgumentNullException.ThrowIfNull(into);

        into.Clear();

        if (!_matrices.TryGetValue(into, out InstanceMatrices? matrices))
        {
            matrices = new InstanceMatrices();
            _matrices[into] = matrices;
        }

        matrices.Reset();
        _reports.BeginPass();

        // The players an eye may look at, gathered at the first looker of this pass (B725 review).
        _lookableGathered = false;
        Culled = 0;
        CulledByVisibility = 0;
        Unjudgeable = 0;
        Posed = 0;
        Simulated = 0;
        MaxRootTicks = 0;

        // **Only the world pass clears it, and that is a defect this rename exposed** (B385). The
        // viewmodel pass calls straight back into here with its own two props, so an unconditional
        // clear left the set holding the arms and the gun and NOTHING ELSE — every corpse in the match
        // reported unseen on any frame with a viewmodel drawn, expiring each on the long timer. The
        // set the interpolation list used to read had the same hole, which is most of why first person
        // and SourceTV behaved differently.
        if (string.Equals(pass, WorldPass, StringComparison.Ordinal))
        {
            _inView.Clear();
        }

        // **There is no ordering here any more, and that is the change** (D88, B181). The engine has
        // none either: a merged entity asks its parent for bones where it stands
        // (`bone_merge_cache.cpp:130`) and `SetupBones` being idempotent within a frame makes a
        // repeat an integer comparison. What this replaced was six fields and a depth sort solving a
        // problem Valve's structure never creates.
        //
        // Two phases instead, which is the engine's own split
        // (`cdll_client_int.cpp:2206-2210`): bring every entity's state up to date, then build
        // bones on demand while drawing. State first is what lets a merge reach an entity the draw
        // loop has not got to yet.
        //
        // **Once a frame, at the world pass** — `InvalidateBoneCaches` is called once, from `OnRenderStart`
        // (cdll_client_int.cpp:2163), before any view draws; the viewmodel and undrawn passes are draws inside that frame.
        // Advancing on every pass made each attachment query after them a first touch: it rebuilt a skeleton the world had
        // just built and rolled its mask down to the attachment bit (finding 105 D). A pass run twice with no world pass
        // between — a caller driving only the viewmodel — is a new frame each time.
        if (string.Equals(pass, WorldPass, StringComparison.Ordinal) || !_passesThisFrame.Add(pass))
        {
            _boneFrames.Advance();
            _passesThisFrame.Clear();
            _passesThisFrame.Add(pass);
        }

        // The world pass's bone frame, for an instrument read after the later passes.
        if (string.Equals(pass, WorldPass, StringComparison.Ordinal))
        {
            _worldBoneFrame = _boneFrames.Frame;
        }

        // **Timed as a phase because it IS one** — Valve's first of two
        // (`cdll_client_int.cpp:2206-2210`) — and because everything else in the pose path has now
        // been measured flat while the total swings 3 ms to 136 ms. Splitting SetupBones (1 ms) and
        // Skinning (0.2 ms) out left 127 ms in the remainder, and this is the larger half of it: a
        // pass over EVERY prop, not just the animated ones (B189).
        long simulatedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        int buildsBefore = SkeletonPose.PoseBuilds;

        Simulate(props, seconds);

        if (string.Equals(pass, WorldPass, StringComparison.Ordinal) && !LightStep)
        {
            BeginFaces(props, seconds);
        }

        SimulateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - simulatedAt;
        BuildsSimulating += SkeletonPose.PoseBuilds - buildsBefore;

        long advancedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        int corpseBuildsBefore = SkeletonPose.PoseBuilds;

        // **The world pass only**: `physenv` is stepped once a frame (`CPhysicsSystem::PhysicsSimulate`) whatever is drawn, and
        // the undrawn and viewmodel passes carry no corpse — advancing on their empty lists retired every corpse, and the next
        // frame rebuilt the world and replayed from the death (~220 steps a frame on gullywash_f9).
        if (string.Equals(pass, WorldPass, StringComparison.Ordinal))
        {
            AdvanceCorpses(props, seconds);
        }

        AdvanceTicks += System.Diagnostics.Stopwatch.GetTimestamp() - advancedAt;
        BuildsCorpses += SkeletonPose.PoseBuilds - corpseBuildsBefore;

        // **What exists, per pass, kept past the next pass** (B415). `_propsByEntity` is the pass in flight, and the viewmodel
        // pass replaces the world's; a question asked between frames — a decal's bones, an effect's attachment — must still
        // find a world entity after the viewmodel pass, and must not find one that has left the scene.
        if (!_scenes.TryGetValue(pass, out Dictionary<int, SceneProp>? scene))
        {
            scene = [];
            _scenes[pass] = scene;
        }

        scene.Clear();

        foreach (SceneProp prop in props)
        {
            scene[prop.EntityIndex] = prop;
        }

        // **Simulated and in the scene, but not posed, when nothing will draw him** — `C_BasePlayer::ShouldDraw` is false for
        // the local player in first person, so the engine reaches his `SetupBones` only from a monitor's `ForceTempForceDraw`
        // (`viewrender.cpp:3266-3287`) or `CModelRender::AddDecal`; our decal queries call `SetupBones` themselves.
        // **Attachments resolved while the pass was simulated are resolved again for the draw** (B551): a parent's bones
        // asked for then may predate its own update. Defensive like `_simulating` — no test reaches a stale one.
        _attachments.Clear();

        if (PosesNothing(pass))
        {
            // Counted, with the reason, like every other prop that does not draw: `ShouldDraw` refused it.
            _tally.Begin(props.Count, pass);

            for (int at = 0; at < props.Count; at++)
            {
                _tally.NotDrawn();
            }

            _tally.Report();
            return;
        }

        // **Every prop that does not draw is counted with its reason.** A silent `continue` here is
        // how "all the props went away" became a guessing game: the scene said 14 models, the map
        // showed one, and nothing in between reported which test rejected the other thirteen.
        //
        // Four categories, per the project's rule: asked for, what we have, what was produced, what
        // is missing and why.
        bool world = string.Equals(pass, WorldPass, StringComparison.Ordinal);

        // **A light step's world pass ends with its simulation** (D271): it draws nothing, so nothing is collated or posed. The
        // resolutions are swept as the collation would, or every prop object of every light tick stays held. **Under the
        // demo's own camera it collates as a drawn frame does** (D272) and sets bones up only where a checkpoint's draw-dependent
        // state can change (below); faces, lights and particles stay unbuilt.
        if (world && LightStep && frustum.SeesNothing)
        {
            SweepResolved();
            return;
        }

        _tally.Begin(props.Count + (world && GathersStaticProps ? _drawableStatics : 0), pass);

        // **Collated before anything is posed, in collation order** (B254, B262): `BuildRenderablesList` over each
        // view's leaves, the frustum test inside it, and only what a view collates reaches `DrawModel` and so
        // `SetupBones`. The box needs no bones — `WorldBoxFor` is `CalcRenderableWorldSpaceAABB`.
        long collatedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        Collate(props, frustum, views, pass);

        CollateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - collatedAt;

        // **Under the demo's camera a light step sets up only what can write a checkpoint's draw-dependent state** (B876 fix 8c
        // item 1, the lead's call: setting up all it drew made the z1800 pass four times longer). Culled exactly as the draw
        // below culls — collated, drawn, with geometry — so what is kept equals a full setup's.
        if (world && LightStep)
        {
            SetUpWhatACheckpointKeeps(seconds);
            return;
        }

        // The static props the gather reached, and no others (finding 83 item 1).
        if (world)
        {
            long staticsAt = System.Diagnostics.Stopwatch.GetTimestamp();

            SimulateStaticsInView(seconds, scene);

            SimulateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - staticsAt;

            // **After every entity's state and before the first draw** — the engine's place for it, after `SimulateEntities`
            // and before `FireEvents` (`cdll_client_int.cpp:2210`); a build before the state would pose last frame's.
            if (ThreadedBoneSetup)
            {
                PrePoseRoots(seconds);
            }
        }

        _emittedFrom.Clear();
        _fadeOrigins.Clear();

        // The sky view's origin, which the props it collated fade from (B711).
        (float X, float Y, float Z)? skyOrigin = WorldView?.Views.SkyOrigin;

        foreach ((SceneProp prop, int place, int? bucket, bool inSky, (float, float, float, float, float, float)? collatedBox, bool outsideMain) in _ordered)
        {
            // Where this prop's instances start, whatever it emits, for the water views' entries (B711).
            _emittedFrom.Add(into.Count);
            _fadeOrigins.Add(null);

            // **The model is read by object, once** (B583), as the engine reads `GetModelPtr`: this loop probed
            // `_frames` and `_byModel` on the path six times per prop, and the resolution already holds both.
            ResolvedModel resolved = ResolvedFor(prop);
            PropModels.ModelFrames? frames = resolved.Frames;

            (int frame, int _, float blend) = SelectWith(frames, prop, seconds);

            int skin = prop.Pose.Skin;

            // **Recorded HERE, where the main view's collation answered, and not at bone setup** (B385). The
            // corpse fade asks `IsBoxInViewCluster` and then `CullBox` (`c_tf_player.cpp:1350`).
            if (!inSky && !outsideMain && !string.Equals(pass, ShadowPass, StringComparison.Ordinal))
            {
                _inView.Add(prop.EntityIndex);
            }

            // **`C_BaseEntity::ShouldDraw`'s first test** (`c_baseentity.cpp:1447`): *"Some
            // rendermodes prevent rendering"*, and `kRenderNone` is the one. Eighteen `func_door`s
            // on `cp_fulgur` declare it, their brushwork is painted `METAL/CHICKEN_WIRE001`, and
            // drawing it stood a coarse wire panel in the doorway in front of the grate props.
            //
            // **HERE and not in `EntityState.IsDrawn`, which is where it went first and broke the
            // gates completely** (B240). That property decides whether an entity is in the scene at
            // all; this decides whether it is drawn. Valve keeps them apart for a reason the gates
            // demonstrate: every grate prop is PARENTED to one of those invisible doors, and
            // `CalcAbsolutePosition` composes a child onto its parent's transform without asking
            // whether the parent renders. Remove the parent from the scene and the child has
            // nothing to hang off.
            //
            // Only this mode refuses. Every other value is a blend that still draws.
            if (prop.Pose.RenderMode == RenderModes.None)
            {
                _tally.NotDrawn();
                continue;
            }

            if (!HasGeometry(resolved, frame))
            {
                // A rig that declares no meshes (B158) has nothing to draw by design; "no geometry" is a load failure.
                if (frames is not { DeclaresNoMeshes: true })
                {
                    _tally.NoGeometry(prop.ModelPath);
                }

                continue;
            }

            int packedFrames = resolved.Batches!.Count;

            _tally.Drawn();

            // **A parented prop is placed by its PARENT's transform, and this loop never asked**
            // (B241). `Simulate` above composes the chain for a SKINNED model — `posed.
            // EntityTransform = PlacementOf(prop)` — and every BAKED prop came through here and was
            // placed at its own pose, which for a parented entity is its LOCAL offset. Every setup
            // gate's grate is a `CDynamicProp` on a `func_door` with a local origin of (0,0,0), so
            // all six drew at the map origin. The door's brushwork stood where they should have
            // been, which is why nobody could see it until `kRenderNone` stopped drawing that.
            ScenePose pose = prop.Pose;

            // **The pose here is the wire's, and for a move child that is LOCAL** — `SendProxy_Origin`
            // sends `GetLocalOrigin()` (`server/baseentity.cpp:199`). B241 once read
            // `door_grate003_top draws at (5416, -2168, 552)` as proof the pose was already world; it was
            // a child of a `func_door`, and a brush door with no origin brush sits at (0, 0, 0), where local and
            // world coincide (interpolated: that door's origin was not re-measured). A
            // parented, non-bone-merged prop is composed below through `Absolute` (B551), not here.
            //
            // **A gib is drawn where its physics object is** (B409): `C_PhysPropClientside`'s origin and angles follow the object,
            // and a gib model is baked, so its entity transform is the whole of its pose — read through `SimulatedShadow`, the
            // placement its shadow and cull box read too.
            if (RagdollProps.IsGib(prop.ClassName) && SimulatedShadow(prop) is { } placed)
            {
                pose = pose with
                {
                    X = placed.Origin.X,
                    Y = placed.Origin.Y,
                    Z = placed.Origin.Z,
                    Pitch = placed.Angles.Pitch,
                    Yaw = placed.Angles.Yaw,
                    Roll = placed.Angles.Roll,
                };
            }

            PropTransform transform = new(
                pose.X, pose.Y, pose.Z, pose.Pitch, pose.Yaw, pose.Roll, pose.Scale);

            // **Lit, logged and counted by collaborators rather than here** (B181). Each of these
            // was sixty to eighty lines inside this loop, and none of them is about posing a model —
            // which is how the body reached two hundred lines of code with five jobs in it and the
            // engine's stage boundaries invisible.
            //
            // **A static prop has a handle, and the handle is all it asks** (B674): with `param_4` set, `engine.dll` `0x1800f1bd0`
            // has no call to `LightcacheGet`, so this takes only the point, which spends no `lightcache_maxmiss` and evicts no entry.
            // Every static prop: `0x180205b20` makes each one a handle, so there is no static prop that takes the cache to fall back to.
            bool isStatic = prop.EntityIndex >= PropModels.FirstStaticPropEntityIndex;
            ModelLight lit;

            if (isStatic)
            {
                (float pointX, float pointY, float pointZ) = IlluminationPoint(prop, pose);
                lit = new ModelLight(null, null, pointX, pointY, pointZ, []);
            }
            else
            {
                lit = _lighting.For(prop, lightAt, sunAt);
            }

            AmbientCube? light = lit.Light;
            SunLight? sun = lit.Sun;
            IReadOnlyList<LocalLight> locals = lit.Locals;

            // **A static prop with a colour mesh draws its colours PLUS its styled and dynamic lights** (B426, B424,
            // B425): `engine.dll` `0x1800f1bd0` on DX9 keeps the mesh and lights it with `FUN_1801ba590` flags 6 or 7 —
            // no static state, so no leaf cube, no sun and no style-0 light, since the colours hold those; what the slots
            // lost is in the cube. With nothing at all, the colours alone.
            //
            // **Unless its model is flagged bump mapped — any material with `$phong` on or a `$bumpmap`** (B514):
            // `engine.dll FUN_1800eb1a0` then refuses static lighting, no colour mesh is drawn (the phong shader could
            // not read one: `skin_ps20b.fxc:220-222` passes a zero static colour), and the state is the handle's full
            // one, flags 7. **So is a prop with no colour mesh for any other reason** (B674): `*param_7` is 0, `LAB_1800f1f3b`.
            long bakedAt = System.Diagnostics.Stopwatch.GetTimestamp();

            bool fullyLit =
                isStatic &&
                frames is not null &&
                StaticPropVertexLighting.RefusesColourMesh(frames.StudioFlagsUnder(MaterialSwitches));

            float[]? baked = fullyLit ? null : BakedColoursOf(prop, pose, lit.X, lit.Y, lit.Z);

            if (isStatic && baked is null && StaticPropFullLighting is { } fullLighting)
            {
                (PointLighting state, sun) = fullLighting(prop.EntityIndex, lit.X, lit.Y, lit.Z);
                light = state.Cube;
                locals = state.Locals;
                _lighting.Report(prop, lightAt, light);
            }

            DecalLighting? decalLight = null;

            if (baked is not null)
            {
                // Flags 6: no static state, so the cube is only what fell out of the slots (`FUN_1801ba590`), whatever the slot count:
                // a light under `r_worldlightmin` takes no slot and is still in it. Nothing at all is the colours alone.
                PointLighting added = StaticPlusDynamicLights?.Invoke(prop.EntityIndex, lit.X, lit.Y, lit.Z) ?? PointLighting.None;
                locals = added.Locals;
                light = locals.Count > 0 || added.Cube != LevelLighting.NoStaticState ? added.Cube : null;
                sun = null;
                decalLight = DecalLightOf(prop.EntityIndex, lit.X, lit.Y, lit.Z);
            }

            BakedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - bakedAt;

            // **The point the cube was sampled at, carried so the RENDERER can choose a cubemap
            // from it** (B170). `ModelLighting.For` already resolved where this model is — via the
            // model's own `illumposition` — and the reflection needs the same answer. Taking it
            // from here rather than recomputing is what keeps lighting and reflection agreeing
            // about a model's position instead of drifting apart.
            (float X, float Y, float Z) origin = (lit.X, lit.Y, lit.Z);

            // The point its distance fade is measured from, kept for the views that fade it from their own eye (B716).
            _fadeOrigins[^1] = origin;

            // **The last unmeasured thing in this loop, and it runs three times per prop per
            // frame.** Everything else has been split and come back at a millisecond or less while
            // the total holds a deterministic ~130 ms (B189). Reporting is the remaining candidate
            // and it is the one that builds strings.
            long reportedAt = System.Diagnostics.Stopwatch.GetTimestamp();

            _reports.BrushMoved(prop, seconds);
            _reports.Animating(prop, frame, packedFrames, blend);

            ReportTicks += System.Diagnostics.Stopwatch.GetTimestamp() - reportedAt;

            // **A skinned model is posed here, per instance.** Its geometry was uploaded once and
            // unposed, so the matrices are what puts it in a pose at all - without them it draws
            // in whatever position the artist modelled it, which for a player is lying on its
            // side.
            IReadOnlyList<float[]>? bones = null;

            // Bone-to-world itself, which the eyes and the mouth are placed by (B725); `bones` is that times the bind pose.
            Animation.Animating.BoneAccessor? posedBones = null;

            if (frames?.Skinned is { } skinned &&
                _entities.TryGetValue(prop.EntityIndex, out AnimatingEntity? animating))
            {
                // **One call, and it builds this entity's parents too if it merges onto any.**
                // Everything the old code did with a sort happens inside here now.
                //
                // BONE_USED_BY_ANYTHING because this project draws one level of detail and asks for
                // everything; a narrower mask is the optimisation the accessor exists to allow and
                // is not worth guessing at before something measures it.
                // A corpse's simulation was brought up to this tick by `AdvanceCorpses`, before the
                // cull, which is what attached the ragdoll hook this `SetupBones` runs.
                SetupMark mark = MarkSetup();

                bool setUp = animating.SetupBones(StudioBoneFlags.UsedByAnything, seconds);

                _ = ChargeSetup(mark, movesFreely: prop is not { AttachedTo: not null, BoneMerged: false });
                Posed++;

                if (!setUp)
                {
                    // The wearer is not being drawn — dead, out of the visible set, or a model that
                    // failed to load. Valve's `if ( baseDrawn )`: drawing the item anyway leaves it
                    // hanging at the map origin, which is worse than not drawing it.
                    continue;
                }

                long skinAt = System.Diagnostics.Stopwatch.GetTimestamp();

                bones = Skinning(prop.EntityIndex, skinned.Bones, animating.Bones);
                posedBones = animating.Bones;

                SkinTicks += System.Diagnostics.Stopwatch.GetTimestamp() - skinAt;

                // **Only the viewmodel, because only it is measured every frame** (B222). The
                // viewmodel entities carry their own indices, so this cannot pick up a world prop
                // and pay for two hundred of them (a viewmodel wearable there keeps its real one, B771, and
                // is not measured).
                // **Guarded on the WORK, not just the write.** This walks a sixteenth of the model's
                // corners every frame and applies three matrices to each; a production run must not
                // pay for a diagnostic. Same rule as B191/CA1873 elsewhere in this file — and the
                // owner's, stated plainly: *"logs cannot live in the production app or it will slow
                // it down too much"*.
                if (prop.EntityIndex >= ViewmodelScene.ArmsEntityIndex &&
                    _props.IsEnabled(LogLevel.Debug))
                {
                    ReportPosedSize(prop.ModelPath, bones, prop.Pose.Body);
                }

                // **The bones are already in world space**, so the model matrix must not place the
                // model a second time (finding 35 section 7a). This is where the merged item's
                // `transform = worn.Where` used to be, and it is gone rather than moved: an item
                // takes its wearer's bones and those already carry the wearer's placement.
                transform = PropTransform.Identity;
            }

            long placingAt = System.Diagnostics.Stopwatch.GetTimestamp();
            int placeBuildsBefore = SkeletonPose.PoseBuilds;

            // **Applies the matrices the GPU is about to use, on the processor, and reports the
            // result.** A skinned model that draws wrong could be a bad pose or a bad shader, and
            // an overhead camera cannot tell them apart. If these extents stand the model up, the
            // pose is right and the fault is in the drawing; if they do not, the pose is the
            // fault and the shader is innocent.
            // **The IsEnabled guard covers the WORK, not just the write** (B191, CA1873). Below
            // this, extents are walked over every corner and a SECOND full skeleton is built for
            // the corner comparison — both purely to produce a diagnostic line. A production run
            // was paying for both and then discarding the result.
            if (bones is { Count: > 0 } &&
                _props.IsEnabled(LogLevel.Debug) &&
                !_reportedPoses.Contains(prop.ModelPath))
            {
                _reportedPoses.Add(prop.ModelPath);
                ReportPosedExtents(prop.ModelPath, bones);

                // **The same frame posed WITHOUT the blend, side by side.** Resolving the blend
                // grid was this project's change and taking the grid's corner is what came before
                // it. Three animations mixed at wrong weights crumple a skeleton - a run forward
                // blended halfway against a run backward is not a stand, it is a heap - and that
                // is indistinguishable from a broken decode unless both are measured together.
                if (_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? both) &&
                    both.Skinned is { } plain)
                {
                    ReportPosedExtents(
                        prop.ModelPath,
                        plain.Skeleton(Math.Max(0, prop.Pose.Sequence), 0).Matrices,
                        prop.ModelPath + " CORNER, no pose parameters");
                }
            }

            // **A merged entity takes its wearer's matrices, not its own pose.** This is what
            // EF_BONEMERGE means: the client walks the child's bones, finds the parent's bone of
            // the same name, and uses that matrix outright. A hat has a `bip_head` bone and no
            // animation of its own — posing it from its own rest skeleton puts it at the player's
            // feet facing north, which is what "cosmetics do not work" looked like.
            //
            // Bones the parent does not have keep the child's own, which is the same fallback
            // Remap's −1 already means: an item with a part the player has no bone for keeps the
            // shape the artist gave it rather than collapsing to the origin.
            // **Valve's third branch, and it had no home here until B231**
            // (`c_baseentity.cpp:4393`). An entity with a parent that is NOT bone-merged builds an
            // entity-to-parent matrix from its own local angles and origin and concatenates its
            // parent's transform onto it. Everything with a parent used to take the bone path
            // below, so a `prop_dynamic` hung on a `func_door` searched for a skeleton brushwork
            // does not have and was dropped — every gate on `cp_fulgur` is exactly that pairing.
            //
            // Placed BEFORE the bone-merge branch reads `_drawnPlacements`, because the two are
            // alternatives rather than stages: the engine returns from whichever one applies.
            if (prop is { AttachedTo: { } parent, BoneMerged: false } && ParentOf(parent) is not null)
            {
                // `GetParentToWorldTransform` prefers the parent's ATTACHMENT when one is named and
                // resolvable, and falls back to the parent's own transform otherwise
                // (`c_baseentity.cpp:4330`) — both inside `Absolute` (B551). Brushwork has no
                // attachments, so the fallback is the path every gate takes.
                //
                // **The whole chain, not one level** (B551): the parent's transform is its own
                // `EntityToWorldTransform`, composed by the same function (`:4342`). Concatenating onto
                // the parent's raw pose put a grandchild at its parent's LOCAL offset. And the parent is
                // looked up in the FRAME, not this pass, so an undrawn parent still carries its child.
                ScenePose placedAt = Absolute(prop, AnimatingEntity.MaximumFollowDepth);
                transform = new PropTransform(
                    placedAt.X, placedAt.Y, placedAt.Z,
                    placedAt.Pitch, placedAt.Yaw, placedAt.Roll,
                    prop.Pose.Scale);

                // **Says where the composition actually PUT it, once per model.** Every input to
                // this was measured and correct — the parent is the right `func_door`, at the right
                // world position, and it moves — while the prop stayed invisible. The one thing
                // never measured was the output, which is the shape this project keeps meeting:
                // three correct measurements locating the fourth
                // (`docs/memory/nothing-is-closed.md#measure-every-hop-before-blaming-one`).
                // **Keyed on the composed POSITION, not on the model, so it says whether the child
                // FOLLOWS.** Deduped per model it fired once and proved only that the composition ran —
                // which is what it was written for (B231, a prop dropped for want of a parent placement).
                // The owner's report is a door that never opens while its parent demonstrably moves, and
                // that is a question about the second, third and hundredth frame. One line per distinct
                // height answers it and still cannot flood: a door has about thirty of them.
                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler
                // (CS1620), and Safe Mode then drops every mutation in this method — B410.
                if (_render.IsEnabled(LogLevel.Debug) &&
                    _reportedFrames.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{prop.ModelPath}#{prop.EntityIndex}#placed#{transform.OriginZ:0}")))
                {
                    _render.LogDebug(
                        "{Message}",
                        $"{prop.ModelPath} composed onto {parent}"
                        + $"{(prop.AttachmentPoint is { } point ? $" attachment {point}" : string.Empty)}: local "
                        + $"({prop.Pose.X:0} {prop.Pose.Y:0} {prop.Pose.Z:0}) = "
                        + $"({transform.OriginX:0} {transform.OriginY:0} {transform.OriginZ:0})");
                }

                // Stryker restore all
            }
            else if (prop.AttachedTo is { } wearer)
            {
                // **Says WHY a parented prop was dropped, which nothing did** (B231). A prop that
                // is not bone-merged and whose parent is not in `_parentPlacements` falls to this
                // branch, fails the same lookup against the drawn set, and `continue`s — leaving no
                // census line, no warning, and a model missing from the map with nothing to read.
                // The gates and the spawn locker are exactly that, and three rebuilds were spent
                // guessing at it.
                if (!prop.BoneMerged && _render.IsEnabled(LogLevel.Debug) &&
                    _reportedFrames.Add(prop.ModelPath + "#parent"))
                {
                    _render.LogDebug(
                        "{Message}",
                        $"{prop.ModelPath} is parented to {wearer} and not bone-merged, and that "
                        + $"entity has no placement this frame "
                        + $"(parents known: {_parentPlacements.Count}, drawn: {_drawnPlacements.Count})");
                }

                if (!_drawnPlacements.TryGetValue(wearer, out PropTransform stands) &&
                    !(prop.BoneMerged && HiddenWearerPlacement(wearer, out stands)))
                {
                    // The wearer is not being drawn — dead, out of the visible set, or a model that
                    // failed to load. Valve's `if ( baseDrawn )`: drawing the item anyway leaves it
                    // at the map origin, which is worse than not drawing it. A SKINNED item is
                    // already refused by SetupBones returning false; this is the same rule for one
                    // with no skeleton to refuse with.
                    PlaceTicks += System.Diagnostics.Stopwatch.GetTimestamp() - placingAt;
                    BuildsPlacing += SkeletonPose.PoseBuilds - placeBuildsBefore;
                    continue;
                }

                if (bones is null)
                {
                    // A model this project baked rather than skinned has no bones to carry a
                    // placement, so it takes its wearer's outright — which is what every worn item
                    // did before D88, and is still correct for one that cannot be merged onto
                    // anything.
                    transform = stands;

                    // **At the wearer's hull centre when it fast-culls** (B69): its abs origin is `GetAimEntOrigin`'s
                    // (`c_baseanimating.cpp:5986-5999`), as a skinned item's unmerged bones take through `PlacementOf`.
                    if (prop.BoneMerged && ParentOf(wearer) is { } worn)
                    {
                        (float pitch, float yaw, float roll) = stands.Angles();
                        Vector3 offset = ParentChain.AimEntOffset(
                            prop,
                            worn,
                            new ScenePose { X = stands.OriginX, Y = stands.OriginY, Z = stands.OriginZ, Pitch = pitch, Yaw = yaw, Roll = roll });

                        transform = new PropTransform(offset.X, offset.Y, offset.Z, 0f, 0f, 0f, 1f).Concat(stands);
                    }
                }

                // **Lit where its wearer stands — and no longer patched HERE** (B189; the outside
                // audit's finding 6). A merged item's own pose is (0,0,0) by construction, so an
                // override in this loop used to replace the cube, the lamps and the reflection
                // origin with wearer-point samples. It went past `ModelLighting.For`'s cache — so
                // every worn item re-traced its lighting every frame — and it missed the SUN,
                // which stayed sampled at the map origin, leaving every cosmetic without direct
                // light while its wearer stood in it. `IlluminationPoint` now answers the wearer's
                // point for a bone-merged prop, so the `For` call above samples cube, lamps, sun
                // and reflection origin at the right place through the one exact-point cache.
                // `WornLightTicks` still exists and now stays zero, which is the truth: the work
                // moved into the `lighting` column with every other sample.

                // Guarded before `FirstTime`, so a production run does not even build the
                // `path + "#worn"` key — a string allocated per worn prop per frame (B191).
                if (bones is { Count: > 0 } &&
                    _props.IsEnabled(LogLevel.Debug) &&
                    _reports.FirstTime(prop.ModelPath + "#worn"))
                {
                    ReportPosedExtents(prop.ModelPath, bones, prop.ModelPath + " WORN");
                }
            }

            // **A model posed by BONES is placed by those bones, and its matrix is identity**
            // (B241). `IStudioRender::DrawModel` takes bone-to-world matrices and nothing else
            // (`istudiorender.h:329`); Valve has no separate entity transform for a studio model,
            // because `SetupBones` folds the placement into every bone before the draw. So a
            // non-identity matrix beside real bones applies the placement TWICE.
            //
            // **This project already wrote the rule down and did not enforce it.**
            // `WorldRenderer.DrawModel`: *"A baked model is put in the world by its matrix … a
            // SKINNED model is put there by its bones and its matrix stays at identity."* It held
            // only by accident — a player's pose is (0,0,0) and a merged item's is (0,0,0) by
            // construction — so nothing broke until a skinned prop arrived carrying a real origin.
            //
            // A setup gate's grate is exactly that: `CDynamicProp`, one bone, and a networked origin
            // of (5416 −2168 552). Bone and matrix each placed it there, so it drew about ten
            // thousand units off the map, and the doorway you could see straight through was the
            // only symptom. Measured before this line existed:
            //
            //   demo               draws at (0, 0, 0)          bones 84
            //   windowed_door      draws at (0, 0, 0)          bones 1
            //   door_grate003_top  draws at (5416, -2168, 552) bones 1
            //
            // Two props of the same kind parented the same way, placed by two mechanisms.
            if (bones is { Count: > 0 })
            {
                transform = PropTransform.Identity;
            }

            // **Hoisted out of the argument list**, because two arguments now want it: the body
            // parts and the two-pass flag are both facts about the MODEL rather than the entity.
            // Looking it up twice would be two dictionary probes per model per frame for one answer.
            PropModels.ModelFrames? parts = frames;

            // **`C_BaseEntity::ComputeFxBlend`, the main view's** (B221, B716). The engine computes it
            // per view, stamped by frame count and view id (`clientleafsystem.cpp:1403-1436`); this is
            // the main view's, from its eye, and each sub-view's own is its entry's
            // (`EntityAlphaFrom`).
            //
            // `seconds` is demo time, which is `gpGlobals->curtime` for a viewer — the pulses,
            // strobes and flickers are functions of it, and the entity index de-syncs them.
            // **The distance fade, which `Compute` has always taken and nobody ever supplied**
            // (B268). `GetClientSideFade` on `C_BaseAnimating` is `UTIL_ComputeEntityFade`, and
            // `ComputeFxBlend` multiplies its answer into the blend — so leaving it at the default
            // 255 drew every entity at full alpha however far away it was, with the multiply
            // sitting there correct and unreached.
            //
            // Measured at the prop's illumination point, which is where this loop already decided
            // the model IS — the same point the cubemap and the lighting use, so all three agree
            // about its position rather than each deriving one.
            //
            // **A static prop takes its own entry instead** (B430): `engine.dll` `FUN_180202c60` writes
            // the prop's alpha from the entry `UnserializeModels` built, measured from its render
            // origin — the placement, not the illumination point. The factor is 1 for the reason
            // `EntityFade.DistanceAlpha` gives: no local player's zoom to look through. Its screen fades —
            // the 0x20 branch and the level fade — come with it through `StaticPropFade.Opacity` (B432).
            long fadingAt = System.Diagnostics.Stopwatch.GetTimestamp();
            PlaceComposeTicks += fadingAt - placingAt;

            byte fade = 255;

            // A static prop the sky view collated fades from the sky view's own origin (`UpdateRenderablesOpacity` runs in
            // `CSkyboxView::DrawInternal` too, `viewrender.cpp:4920`, B711).
            (float X, float Y, float Z)? skyEye = inSky ? skyOrigin : null;
            ScreenFadeView? lens = skyEye is { } seenFrom && ScreenView is { } main ? main with { Eye = seenFrom } : ScreenView;

            if (ViewOrigin is { } eye)
            {
                // An entity the sky view collated fades from the sky eye too: `ComputeDistanceFade` reads
                // `CurrentViewOrigin()` while that view collates (B717).
                fade = prop.StaticFade is not null || prop.StaticScreen is not null
                    ? StaticPropFade.Opacity(
                        prop.StaticFade, prop.StaticScreen ?? default, (prop.Pose.X, prop.Pose.Y, prop.Pose.Z), skyEye ?? eye, 1f,
                        lens, LevelScreenFade, ViewScreenFade)
                    : EntityFadeFrom(prop, skyEye ?? eye, origin, lens);
            }

            FxBlendResult fx = FxBlend.Compute(
                prop.Pose.RenderFx,
                prop.Pose.RenderMode,
                prop.Pose.RenderAlpha,
                prop.EntityIndex,
                (float)seconds,
                clientSideFade: fade);

            // **An areaportal window ignores all of that and uses its distance blend** (B358).
            // `C_FuncAreaPortalWindow::ComputeFxBlend` sets `m_nRenderFXBlend = 255` with the
            // comment *"We reset our blend down below"*, and `DrawModel` then calls
            // `render->SetBlend( GetDistanceBlend() )` — so the entity's renderamt, rendermode and
            // renderfx decide nothing. Harvest's windows say `rendermode 0` and `renderamt 255`,
            // which is exactly why they drew as solid black panels.
            //
            // **Overwritten rather than multiplied in**, because the engine replaces the blend
            // rather than modulating it; a multiply would keep whatever `ComputeFxBlend` returned
            // and reintroduce the renderamt this class exists to ignore.
            if (prop.Pose.PortalWindow is { } window && ViewOrigin is { } watching)
            {
                (float minX, float minY, float minZ, float maxX, float maxY, float maxZ) =
                    collatedBox ?? WorldBoxFor(prop);

                float portalBlend = AreaPortalWindow.Blend(
                    AreaPortalWindow.Distance(
                        watching, (minX, minY, minZ), (maxX, maxY, maxZ)),
                    window.FadeStart,
                    window.FadeEnd,
                    window.TranslucencyLimit);

                // 255 rather than `RenderGroups.FullyOpaque`, which lives in the render layer this
                // one is beneath. `render->SetBlend` takes 0..1 and the byte is ours.
                fx = fx with { Blend = (int)MathF.Round(portalBlend * FullyOpaqueAlpha) };

                PortalWindowsFaded++;
            }

            long buildingAt = System.Diagnostics.Stopwatch.GetTimestamp();
            PlaceFadeTicks += buildingAt - fadingAt;

            CloakBind cloak = Cloak?.Invoke(prop) ?? default;

            // **The shadow's falloff bias, from the same blend** (B702): `ComputeFxBlend` ends with
            // `SetFalloffBias( m_ShadowHandle, 255 - m_nRenderFXBlend )` (`c_baseentity.cpp:3548-3552`), and
            // `C_TFPlayer::ComputeFxBlend` replaces it with `GetPercentInvisible() * 255` when that is not zero
            // (`c_tf_player.cpp:9567-9580`). Kept here, before the cloak's early return, which skips only the draw.
            _shadowBias[prop.EntityIndex] = (prop.ModelPath, cloak.PlayerPercent != 0f
                ? (byte)(cloak.PlayerPercent * 255f)
                : (byte)(FullyOpaqueAlpha - Math.Clamp(fx.Blend, 0, FullyOpaqueAlpha)));

            // `C_TFPlayer::DrawModel` returns before drawing anything once `GetEffectiveInvisibilityLevel() >= 1`
            // (c_tf_player.cpp:6938) — eyes and all, which carry no cloak pass of their own.
            if (cloak.Undrawn)
            {
                PlaceTicks += System.Diagnostics.Stopwatch.GetTimestamp() - placingAt;
                BuildsPlacing += SkeletonPose.PoseBuilds - placeBuildsBefore;
                continue;
            }

            (float Red, float Green, float Blue)? paint = Paint?.Invoke(prop);
            WeaponSkin? weaponSkin = WeaponSkin?.Invoke(prop);
            float burn = BurnLevel?.Invoke(prop) ?? 0f;
            (float Red, float Green, float Blue) urine = UrineTint?.Invoke(prop) ?? (1f, 1f, 1f);
            GlowTint? glow = GlowColor?.Invoke(prop);
            long boundAt = System.Diagnostics.Stopwatch.GetTimestamp();
            PlaceBindsTicks += boundAt - buildingAt;

            float[] matrix = matrices.Next(transform);
            long matrixAt = System.Diagnostics.Stopwatch.GetTimestamp();
            PlaceMatrixTicks += matrixAt - boundAt;
            IReadOnlyDictionary<int, int>? swap = SkinSwap(prop.ModelPath, skin);
            (float Red, float Green, float Blue)? tint = EntityTint(prop.ModelPath);
            (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ) bounds = collatedBox ?? WorldBoxFor(prop);
            long swappedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            PlaceSwapTicks += swappedAt - matrixAt;
            (float[]? flex, FlexSlots? flexRange) = FlexFor(prop, parts, seconds);
            StudioFace? face = FaceShading(prop, parts, posedBones);
            PlaceLookupsTicks += System.Diagnostics.Stopwatch.GetTimestamp() - boundAt;
            PlaceFlexTicks += System.Diagnostics.Stopwatch.GetTimestamp() - swappedAt;

            // **What a moving model draws is not its state but the state averaged over time** (B676). `CModelRender`'s draw reaches
            // `FUN_1800f2dd0` (from `FUN_1800ec3a0`) only from a `DrawModel` that was not refused, so this stands after every refusal above:
            // a wearer not drawn, `C_TFPlayer::DrawModel`'s cloak. **Not a static prop's**: it has a handle, `param_4` (B674). A caller's own
            // list with no state behind it has no raw colours to blend, and only a test hands one over. Clocked to the lighting column and out
            // of the placing one it sits inside. ponytail: the undrawn pass is posed when a monitor CAN draw, which is not that one did, so it stamps
            // nothing, and a first-person recorder seen in a monitor draws his raw state where TF2's would ease; ask the device if a monitor shows it.
            //
            // **And a model with no instance draws its state**, the gate's third test, `param_2 != 0xffff`. Logged from the running engine, every such
            // model on f12 was a stuck arrow's `C_LocalTempEntity` (`c_te_legacytempents.cpp:178`) or an econ attachment (`econ_entity.cpp:129`), so
            // those keep what was sampled (`measurements/2026-11-04-b676-no-instance.md`).
            //
            // **And never a shadow draw's** (B735). A render-to-texture shadow is `DrawModelShadow` (`clientshadowmgr.cpp:3678-3681`),
            // and neither caller of `FUN_1800f2dd0` reaches the average for a shadow (`FUN_1800ec3a0` gates on draw flag bit 30;
            // `FUN_1800ee0e0` on bits 30 and 27). The shadow pass samples no light, so it stamped a zero cube first. The draw that
            // followed at the same paused time kept it with `f = 1`, and the player stood black until the clock moved. Keyed on
            // the cause, a pass that samples no light (Sonnet review), so no unlit caller can stamp a history.
            AmbientCube? rawLight = light;
            SunLight? rawSun = sun;
            IReadOnlyList<LocalLight> rawLocals = locals;

            if (!isStatic && pass != UndrawnPass && lightAt is not null && !BoltImpacts.IsArrow(prop.EntityIndex) && light is { } sampledCube && (lit.Sampled.State is not null || locals.Count == 0))
            {
                long averagedAt = System.Diagnostics.Stopwatch.GetTimestamp();

                ModelLightAverage.Averaged averaged = LightAverage.Draw(
                    prop.EntityIndex, prop.ModelPath, lit.Sampled.State, sampledCube, sun, locals, lit.X, lit.Y, lit.Z, seconds, PoseHalf, lit.Sampled.Style);

                (light, sun, locals) = (averaged.Cube, averaged.Sun, averaged.Locals);

                long averagedFor = System.Diagnostics.Stopwatch.GetTimestamp() - averagedAt;

                _lighting.Ticks += averagedFor;
                placingAt += averagedFor;
                buildingAt += averagedFor;
            }

            // **`r_ambientboost`, on the cube the render takes and nothing else** (B672): after the average, which stores the state's.
            if (light is { } drawnCube && frames is not null)
            {
                light = AmbientBoost.Apply(frames.StudioFlags, drawnCube, sun, locals, lit.X, lit.Y, lit.Z);
            }

            if (lightAt is not null)
            {
                // What is drawn, not what was asked for first, which for a static prop asked nothing (B674, B243). In the report column, as it was
                // when it ran above, and so out of the placing ones it now sits inside.
                long litAt = System.Diagnostics.Stopwatch.GetTimestamp();

                _reports.Lit(prop, lit with { Light = light, Sun = sun, Locals = locals }, skin);

                long litFor = System.Diagnostics.Stopwatch.GetTimestamp() - litAt;

                ReportTicks += litFor;
                placingAt += litFor;
                buildingAt += litFor;
            }

            into.Add(new ModelInstance(
                prop.ModelPath,
                matrix,
                light,

                // Cached alongside the cube, because the sun costs more than it looks: it traces a
                // ray through the BSP to ask whether the sky is visible from here. It was also
                // being asked TWICE per model — once here and once for the wearer record — and
                // neither answer could differ.
                sun,
                frame,
                blend,
                bones,
                swap,
                parts?.BodyParts,
                prop.Pose.Body,

                // **`ForcedMaterialOverride` — gold or ice, or the item's own** (B325, B754).
                // `C_TFRagdoll::InternalDrawModel` forces it around the base call
                // (`c_tf_player.cpp:1281-1290`), and each wearable applies its own copy through
                // `GetEconWeaponMaterialOverride` (`econ_entity.cpp:1793`): the corpse's when it set one, else the
                // paint kit's or definition's `CEconEntity::OnDataChanged` filled (`:1046-1056`).
                MaterialOverride: prop.MaterialOverride ?? ItemMaterial?.Invoke(prop),

                // **TF2's paint, per entity** (B330). Asked here rather than carried on the prop
                // because it needs the econ resolution and the item schema, which this layer
                // reaches through a delegate exactly as it does for attached models.
                Paint: paint,

                // **How alight the wearer is** (B336). Zero rather than null, because
                // `CProxyBurnLevel` has no absent state — it answers 0 for a player who is not
                // burning, and a nullable here would invite a caller to treat "no scene" as
                // different from "not on fire" when the engine does not.
                Burn: burn,
                Urine: urine,
                Glow: glow,

                // `CullMode( MATERIAL_CULLMODE_CW )` around a flipped viewmodel's draw (`c_baseviewmodel.cpp:374`), B515.
                Mirrored: prop.FlipViewModel,
                Origin: origin,

                // Only a brush entity has one; everything else answers null (B219).
                Tint: tint,

                // The lamps near this model, which its cube no longer carries (B170).
                Locals: locals,

                // The placed box the engine culls and buckets by — CalcRenderableWorldSpaceAABB.
                WorldBounds: bounds,

                // **$mostlyopaque, off the model's own header.** A model this side never loaded
                // answers false, which is the engine's answer for a model with no flag — and the
                // conservative one, since it draws the model in one pass rather than two.
                TwoPass: parts?.TwoPass ?? false,

                // **`GetFxBlend()` and `m_nRenderMode`, the two inputs `RenderGroups.For` has taken
                // since D114 and never been given** (B221). Until now every caller passed
                // `FullyOpaque` and `Normal`, so a cloaked spy drew solid and nothing could fade.
                Alpha: fx.Blend,
                RenderMode: prop.Pose.RenderMode,
                EntityIndex: prop.EntityIndex,
                BakedColours: baked,
                LeafPlace: place,
                SizeBucket: bucket,
                InSky: inSky,
                OutsideMainView: outsideMain,
                Cloak: cloak,
                Flex: flex,
                FlexRange: flexRange,
                DecalLight: decalLight,
                Decals: Decals?.For(ModelDecals.KeyOf(prop.EntityIndex)),
                Face: face,
                WeaponSkin: weaponSkin));

            long instancedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            PlaceBuildTicks += instancedAt - buildingAt;
            PlaceTicks += instancedAt - placingAt;
            BuildsPlacing += SkeletonPose.PoseBuilds - placeBuildsBefore;

            // **The item's `attached_models`, drawn on the item's own transform and bones.**
            // `DrawEconEntityAttachedModels` (`econ_entity.cpp:103`) copies the parent's
            // `ClientModelRenderInfo_t` whole and swaps only `pModel`:
            //
            //     infoAttached = *pInfo;
            //     infoAttached.pRenderable = pEnt;
            //     infoAttached.pModel      = attachedModel.m_pModel;
            //     modelrender->DrawModelSetup( infoAttached, &state, NULL, &pBoneToWorld );
            //
            // So an attachment is NOT a separate entity and names no attachment point — it is
            // another mesh posed by the item's skeleton, which is why the Degreaser's pilot light
            // sits where the Degreaser does without the schema saying where.
            //
            // Everything else is copied for the same reason the engine copies it: same light, same
            // blend, same render mode, same skin. A pilot light on a cloaked spy's flamethrower
            // fades with the flamethrower.
            //
            // **The one thing NOT copied is the material override, and that is the engine's rule
            // rather than an omission** (B325). An econ entity that applies its own override sets a
            // flag with it —
            //
            //     modelrender->ForcedMaterialOverride( pOverrideMaterial );
            //     flags |= STUDIO_NO_OVERRIDE_FOR_ATTACH; // Don't apply override materials to attachments.
            //
            // `c_baseanimating.cpp:3438-3439` — and `DrawEconEntityAttachedModels` reads it back,
            // clearing the override for the duration of the loop and restoring it afterwards
            // (`econ_entity.cpp:110-117`, `146-147`). So a hat on a golden corpse turns gold and the
            // extra mesh bolted to that hat does not. Read-from-source. Both sites that raise the
            // flag are econ overrides, which is exactly what a corpse's wearables carry.
            // Stryker disable once : a mutant that empties the guard body leaves 'attachmentsFor'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (Attachments is not { } attachmentsFor)
            {
                continue;
            }

            // Forces a list built on demand, here on the main thread at this moment's styles: the render thread reads what it is handed (B581).
            _ = rawLocals.Count;

            foreach (string attachment in attachmentsFor(prop))
            {
                _ = _frames.TryGetValue(attachment, out PropModels.ModelFrames? attachedParts);

                // **Says that an attachment was EMITTED, and whether it had geometry to emit** —
                // the two failures look identical on screen and neither is an error. An attachment
                // the schema does not declare draws nothing; one declared but never packed also
                // draws nothing, and that second case shipped for an hour because the packing set
                // and the asset loader are different lists (B195).
                //
                // Reports what this draw USED rather than re-deriving it (B243): the parent it
                // rides, and whether frames were found for the attachment itself.
                if (_props.IsEnabled(LogLevel.Debug) &&
                    _reports.FirstTime(attachment + "#attached"))
                {
                    _props.LogDebug(
                        "{Message}",
                        $"{attachment} attached to {prop.ModelPath} (entity {prop.EntityIndex}, "
                        + $"item {prop.ItemDefinitionIndex}), "
                        + $"{(attachedParts is null ? "NO FRAMES — it was never packed" : "posed on its bones")}");
                }

                into.Add(new ModelInstance(
                    attachment,
                    matrices.Next(transform),

                    // The same `FUN_1800f2dd0` with no instance, so its state, and `r_ambientboost` by the ATTACHMENT's own model flag (B672).
                    rawLight is { } attachedCube && attachedParts is not null
                        ? AmbientBoost.Apply(attachedParts.StudioFlags, attachedCube, rawSun, rawLocals, lit.X, lit.Y, lit.Z)
                        : rawLight,
                    rawSun,
                    frame,
                    blend,
                    bones,
                    SkinSwap(attachment, skin),
                    attachedParts?.BodyParts,
                    prop.Pose.Body,

                    // Drawn from the item's `OnPostInternalDrawModel`, inside the cull its item set (B515).
                    Mirrored: prop.FlipViewModel,
                    Origin: origin,
                    Tint: EntityTint(attachment),
                    Locals: rawLocals,
                    WorldBounds: bounds,
                    TwoPass: attachedParts?.TwoPass ?? false,
                    Alpha: fx.Blend,
                    RenderMode: prop.Pose.RenderMode,

                    // **The WEARER's index, because an attached model is not an entity** — it is an
                    // extra model drawn on the item's own transform and bones
                    // (`econ_entity.cpp:103`), so it has no index of its own. That still separates
                    // two players in the same hat, which is what B356 needs: they are two props.
                    EntityIndex: prop.EntityIndex,

                    // Drawn with its item, so collated where the item was (`DrawEconEntityAttachedModels`).
                    LeafPlace: place,
                    SizeBucket: bucket,
                    InSky: inSky,
                    OutsideMainView: outsideMain,

                    // The item's own bind, as the engine binds the attached mesh with the item's renderable.
                    Cloak: cloak,

                    // Its proxies' entity is the item (`infoAttached.pRenderable = pEnt`, econ_entity.cpp:131), so its paint too.
                    WeaponSkin: weaponSkin));
            }
        }

        _emittedFrom.Add(into.Count);

        if (world)
        {
            FileWaterEntries(into, seconds);
        }

        _tally.Report();
    }

    /// <summary>`cl_threaded_bone_setup`: pose this frame's eligible roots ahead of the draw loop (finding 105 A7). Off is the engine's default.</summary>
    /// <remarks>
    /// **The engine's pre-pass, on this frame's list rather than last frame's** — an addition above Valve (finding 105 A2):
    /// `ThreadedBoneSetup` poses `g_PreviousBoneSetups`, last frame's roots, speculatively (`c_baseanimating.cpp:2777-2794`);
    /// the collation has already said which roots draw now, so nothing is built that the frame will not use. Off, there is
    /// no pre-pass at all, as the engine's `if ( g_bDoThreadedBoneSetup )` has none.
    /// </remarks>
    public bool ThreadedBoneSetup { get; set; }

    /// <summary>The pre-pass's fork over the shared pool — `ParallelProcess( "C_BaseAnimating::ThreadedBoneSetup", … )`.</summary>
    /// <remarks>
    /// Its `Threaded` is not the cvar (<see cref="ThreadedBoneSetup"/> is): the engine forks whenever the pre-pass runs and the
    /// list holds two or more (`nCount &gt; 1`, c_baseanimating.cpp:2783), which the lane's threshold of 1 is. The default lane
    /// is one thread of its own, so a scene the viewer did not wire runs the pre-pass serially.
    /// </remarks>
    public WorkerLane BoneWorkers { get; set; } = new();

    /// <summary>The roots the pre-pass poses this frame, reused between frames.</summary>
    private readonly List<(SceneProp Prop, AnimatingEntity Entity)> _roots = [];

    /// <summary>Each root's own ticks in the fork, by its index — written only by the body for that index.</summary>
    private long[] _rootTicks = [];

    /// <summary>The demo time the fork's bodies pose at, set before the fork.</summary>
    private double _prePoseSeconds;

    /// <summary>One root's pre-pose, made once so the fork allocates no delegate a frame.</summary>
    private Action<int>? _prePoseOne;

    /// <summary>The fork's body: one root's `SetupBones` with the engine's -1 mask, timed into its own slot.</summary>
    private void PrePoseOne(int index)
    {
        long at = System.Diagnostics.Stopwatch.GetTimestamp();

        _ = _roots[index].Entity.SetupBonesFromPreviousMask(_prePoseSeconds);

        _rootTicks[index] = System.Diagnostics.Stopwatch.GetTimestamp() - at;
    }

    /// <summary>
    /// A light step's draw under the demo's camera (D272; B876 fix 8c item 1): `SetupBones` for each collated entity whose setup
    /// can write what a checkpoint keeps (<see cref="WritesDrawnState"/>), with the draw loop's own refusals, and nothing else —
    /// no lighting, skinning or instance. A bone merge builds its parent here as it does there.
    /// </summary>
    private void SetUpWhatACheckpointKeeps(double seconds)
    {
        foreach ((SceneProp prop, _, _, _, _, _) in _ordered)
        {
            // The draw loop's own refusals, in its order: `kRenderNone`, no animating entity, no geometry at its frame.
            if (prop.Pose.RenderMode == RenderModes.None ||
                !_pendingBlends.TryGetValue(prop.EntityIndex, out PendingBlend? pending) ||
                !WritesDrawnState(pending) ||
                !_entities.TryGetValue(prop.EntityIndex, out AnimatingEntity? animating))
            {
                continue;
            }

            ResolvedModel resolved = ResolvedFor(prop);

            if (resolved.Frames?.Skinned is not null && HasGeometry(resolved, SelectWith(resolved.Frames, prop, seconds).Frame))
            {
                _ = animating.SetupBones(StudioBoneFlags.UsedByAnything, seconds);
            }
        }
    }

    /// <summary>Poses every eligible root the draw loop is about to reach, before it does (finding 105 A7.2).</summary>
    /// <remarks>
    /// **Only what the draw loop would build**: the same `kRenderNone` and geometry refusals it makes before it reaches
    /// `SetupBones`, so no skeleton is built and no mask accumulated for a prop it skips. Then `SetupBonesOnBaseAnimating`'s
    /// `SetupBones( NULL, -1, -1, gpGlobals->curtime )` for each (`c_baseanimating.cpp:2753`). The draw loop's own call then
    /// finds its bones readable, the cache hit at `:2911`, so the bones it draws are these.
    /// </remarks>
    private void PrePoseRoots(double seconds)
    {
        _roots.Clear();

        foreach ((SceneProp prop, _, _, _, _, _) in _ordered)
        {
            // The engine's `!GetMoveParent()`: a parent that is not a merge is a move parent too.
            if (prop.Pose.RenderMode == RenderModes.None || prop is { AttachedTo: not null, BoneMerged: false })
            {
                continue;
            }

            ResolvedModel resolved = ResolvedFor(prop);

            if (resolved.Frames?.Skinned is not null &&
                HasGeometry(resolved, SelectWith(resolved.Frames, prop, seconds).Frame) &&
                _entities.TryGetValue(prop.EntityIndex, out AnimatingEntity? animating) &&
                animating.PrePoseEligible)
            {
                _roots.Add((prop, animating));
            }
        }

        // **The blend inputs first, every root, on this thread** (finding 105 D): `BeforeBuild` reaches this set's shared
        // state (`LayersFor`'s counter, the models' lazy caches) and is idempotent within a frame, so the worker's own call
        // finds it done. Charged to setup and to `PrePoseBlendTicks`, ahead of the meter's mark, so the split is the build.
        long blendAt = System.Diagnostics.Stopwatch.GetTimestamp();

        foreach ((SceneProp _, AnimatingEntity animating) in _roots)
        {
            animating.BeforeBuild?.Invoke();
        }

        long blend = System.Diagnostics.Stopwatch.GetTimestamp() - blendAt;

        SetupTicks += blend;
        PrePoseBlendTicks += blend;

        if (_rootTicks.Length < _roots.Count)
        {
            _rootTicks = new long[_roots.Count];
        }

        _prePoseSeconds = seconds;

        // **One mark across the whole fork**: the meter and the build count are added to atomically, so their deltas after
        // the join are the fork's exact sums (finding 105 A7.4). The slowest root is its own slot's, carried.
        SetupMark mark = MarkSetup();

        BoneWorkers.For(_roots.Count, _prePoseOne ??= PrePoseOne);

        PrePoseTicks += blend + ChargeSetup(mark, movesFreely: true, oneRoot: false);
        PrePosed += SkeletonPose.PoseBuilds - mark.PoseBuilds;

        for (int at = 0; at < _roots.Count; at++)
        {
            MaxRootTicks = Math.Max(MaxRootTicks, _rootTicks[at]);
        }
    }

    /// <summary>Whether a resolved model has geometry at a frame — `Batches(path, frame)`'s clamp, on the resolved frames.</summary>
    private static bool HasGeometry(ResolvedModel resolved, int frame) =>
        resolved.Batches is { Count: > 0 } packed && packed[Math.Clamp(frame, 0, packed.Count - 1)].Count > 0;

    /// <summary>The setup counters and the meter at one instant, for <see cref="ChargeSetup"/>.</summary>
    private readonly record struct SetupMark(
        long At, int PoseBuilds, long Root, long Child, int RootBuilds, int ChildBuilds, long Eligible, int EligibleBuilds,
        RootSetupParts RootParts);

    private SetupMark MarkSetup()
    {
        BoneSetupMeter meter = _boneFrames.Meter;

        return new SetupMark(
            System.Diagnostics.Stopwatch.GetTimestamp(), SkeletonPose.PoseBuilds, meter.RootTicks, meter.ChildTicks,
            meter.RootBuilds, meter.ChildBuilds, meter.EligibleTicks, meter.EligibleBuilds, meter.RootParts);
    }

    /// <summary>Charges the `SetupBones` work since <paramref name="mark"/> to setup and its split, and returns its ticks.</summary>
    /// <param name="mark">Where the work began.</param>
    /// <param name="movesFreely">False for a prop with a move parent that is not a merge, whose call is not eligible.</param>
    /// <param name="oneRoot">True when the span is one call, so its eligible ticks are one root's and may be the slowest.</param>
    /// <remarks>
    /// **The split finding 105 A6 decides on, carried from the meter at the call** (B243). One call reaches at most one root —
    /// the prop itself or the top of its chain — so a root built here is one root's whole cost. Eligible is the engine's
    /// `!GetMoveParent()`, and only the caller sees a parent that is not a merge: a prop hung on a door is a root to the
    /// meter, so its own call is taken out here (`c_baseanimating.cpp:2897`).
    /// </remarks>
    private long ChargeSetup(SetupMark mark, bool movesFreely, bool oneRoot = true)
    {
        BoneSetupMeter meter = _boneFrames.Meter;
        long spent = System.Diagnostics.Stopwatch.GetTimestamp() - mark.At;

        SetupTicks += spent;
        BuildsDrawing += SkeletonPose.PoseBuilds - mark.PoseBuilds;
        SetupRootTicks += meter.RootTicks - mark.Root;
        SetupRootParts = SetupRootParts.Add(meter.RootParts.Since(mark.RootParts));
        SetupChildTicks += meter.ChildTicks - mark.Child;
        SetupRootBuilds += meter.RootBuilds - mark.RootBuilds;
        SetupChildBuilds += meter.ChildBuilds - mark.ChildBuilds;

        if (movesFreely)
        {
            long eligibleSpent = meter.EligibleTicks - mark.Eligible;

            SetupEligibleTicks += eligibleSpent;
            SetupEligibleBuilds += meter.EligibleBuilds - mark.EligibleBuilds;

            if (oneRoot && meter.EligibleBuilds > mark.EligibleBuilds)
            {
                MaxRootTicks = Math.Max(MaxRootTicks, eligibleSpent);
            }
        }

        return spent;
    }
}
