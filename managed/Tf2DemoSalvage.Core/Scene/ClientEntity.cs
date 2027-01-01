using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One client entity's interpolation state, as `C_BaseEntity` holds it (`c_baseentity.cpp`, `c_baseentity.h`): the live
/// origin and angles, what the wire last wrote, the "old" copies `PreDataUpdate` keeps, and the var map of
/// <see cref="InterpolatedVar"/>s (D283 subscriber 2).
/// </summary>
/// <remarks>
/// The base class registers two variables, both `LATCH_SIMULATION_VAR`: `m_vecOrigin` and `m_angRotation`
/// (`c_baseentity.cpp:905-906`; velocity is commented out at `:907-912`). A derived class adds its own to
/// <see cref="Vars"/>. Prediction and client-created entities are not ported: a demo plays with neither.
/// </remarks>
public sealed class ClientEntity
{
    /// <summary>`LATCH_ANIMATION_VAR` (`interpolatedvar.h:30`).</summary>
    public const int LatchAnimationVar = 1 << 0;

    /// <summary>`LATCH_SIMULATION_VAR` (`interpolatedvar.h:31`).</summary>
    public const int LatchSimulationVar = 1 << 1;

    /// <summary>No move parent: an invalid `CHandle`.</summary>
    public const int NoParent = -1;

    /// <summary>`MAXSTUDIOPOSEPARAM` (`studio.h`): `m_flPoseParameter`'s length.</summary>
    public const int MaxPoseParameters = 24;

    /// <summary>`MAXSTUDIOBONECTRLS` (`studio.h`): `m_flEncodedController`'s length.</summary>
    public const int MaxBoneControllers = 4;

    internal ClientEntity(int index, bool animating = false)
    {
        Index = index;
        IsAnimating = animating;

        // `c_baseentity.cpp:905-906`: the origin, then the angles, each to the head.
        AddVar(OriginWatcher, Origin, LatchSimulationVar);
        AddVar(new InterpolatedVar(3) { Angles = true }, Angles, LatchSimulationVar);

        if (animating)
        {
            // The `m_iv_*` members `AddBaseAnimatingInterpolatedVars` registers from the constructor
            // (`c_baseanimating.cpp:694`, `:887-897`). The cycle is excluded from automatic interpolation only for
            // client-side animation, which the constructor has not set yet (`:714`).
            _encodedControllers = new InterpolatedVar(MaxBoneControllers);
            _poseParameters = new InterpolatedVar(MaxPoseParameters);
            _cycle = new InterpolatedVar(1);
            AddBaseAnimatingInterpolatedVars();
        }
    }

    private readonly InterpolatedVar? _encodedControllers;
    private readonly InterpolatedVar? _poseParameters;
    private readonly InterpolatedVar? _cycle;

    /// <summary>`EXCLUDE_AUTO_INTERPOLATE` (`interpolatedvar.h:34`).</summary>
    public const int ExcludeAutoInterpolate = 1 << 3;

    /// <summary>`m_VarMap.m_nInterpolatedEntries`: the head of <see cref="Vars"/> `Interp_Interpolate` walks.</summary>
    internal int InterpolatedEntries { get; private set; }

    /// <summary>
    /// `C_BaseEntity::AddVar`'s map half (`c_baseentity.cpp:6371-6412`): a watcher already registered is left alone
    /// unless its `EXCLUDE_AUTO_INTERPOLATE` changed, when it is removed and added again; an excluded one goes to the
    /// tail, any other to the head. A re-added watcher keeps its history, as the engine's member does.
    /// </summary>
    /// <returns>The entry holding the watcher.</returns>
    internal VarMapEntry AddVar(
        InterpolatedVar watcher, float[] data, int type, ReadOnlyMemory<LatchedComponent> kinds = default)
    {
        VarMapEntry? registered = Vars.Find(entry => ReferenceEquals(entry.Watcher, watcher));
        if (registered is not null)
        {
            if (((registered.Type ^ type) & ExcludeAutoInterpolate) == 0)
            {
                return registered;
            }

            RemoveVar(registered.Data);
        }

        VarMapEntry added = new(watcher, data, type) { Kinds = kinds };
        if ((type & ExcludeAutoInterpolate) != 0)
        {
            Vars.Add(added);
        }
        else
        {
            Vars.Insert(0, added);
            InterpolatedEntries++;
        }

        return added;
    }

    /// <summary>`C_BaseEntity::RemoveVar` (`c_baseentity.cpp:6424-6441`): by the live data.</summary>
    internal void RemoveVar(float[] data)
    {
        int index = Vars.FindIndex(entry => ReferenceEquals(entry.Data, data));
        if (index < 0)
        {
            return;
        }

        if ((Vars[index].Type & ExcludeAutoInterpolate) == 0)
        {
            InterpolatedEntries--;
        }

        Vars.RemoveAt(index);
    }

    /// <summary>`AddBaseAnimatingInterpolatedVars` (`c_baseanimating.cpp:887-897`).</summary>
    internal void AddBaseAnimatingInterpolatedVars()
    {
        AddVar(_encodedControllers!, EncodedControllers, LatchAnimationVar);
        AddVar(_poseParameters!, PoseParameters, LatchAnimationVar);
        AddVar(_cycle!, Cycle, LatchAnimationVar | (ClientSideAnimation ? ExcludeAutoInterpolate : 0));
    }

    /// <summary>`RemoveBaseAnimatingInterpolatedVars` (`c_baseanimating.cpp:898-913`; the HL2MP clause is not TF2's).</summary>
    internal void RemoveBaseAnimatingInterpolatedVars()
    {
        RemoveVar(EncodedControllers);
        RemoveVar(PoseParameters);
        RemoveVar(Cycle);
    }

    /// <summary>
    /// `m_flPoseParameter` as `Interpolate( flTime )` leaves it (`ForceSetupBonesAtTime`, `c_baseanimating.cpp:4760-4772`); as it is while it is not
    /// interpolated, the recorder's (`UpdateRelevantInterpolatedVars`).
    /// </summary>
    internal float[] PoseParametersAt(float time, float interpolation)
    {
        float[] at = [.. PoseParameters];
        if (_poseParameters is { } watcher && Vars.Any(entry => ReferenceEquals(entry.Watcher, watcher)))
        {
            watcher.Interpolate(time, interpolation, at, watcher.Looping, default, extrapolation: null);
        }

        return at;
    }

    /// <summary>The entity index.</summary>
    public int Index { get; }

    /// <summary>Whether the client class is a `C_BaseAnimating`: its send table descends from `DT_BaseAnimating`.</summary>
    public bool IsAnimating { get; }

    /// <summary>`m_flCycle`.</summary>
    internal float[] Cycle { get; } = new float[1];

    /// <summary>`m_flPoseParameter`, normalised.</summary>
    internal float[] PoseParameters { get; } = new float[MaxPoseParameters];

    /// <summary>`m_flEncodedController`.</summary>
    internal float[] EncodedControllers { get; } = new float[MaxBoneControllers];

    /// <summary>`m_nSequence`.</summary>
    public int Sequence { get; set; }

    /// <summary>`m_bReceivedSequence` (`SetReceivedSequence`, `c_baseanimating.cpp:6540-6543`).</summary>
    public bool ReceivedSequence { get; set; }

    /// <summary>`m_nNewSequenceParity`.</summary>
    public int NewSequenceParity { get; set; }

    /// <summary>`m_nPrevNewSequenceParity`, -1 from the constructor (`c_baseanimating.cpp:716`).</summary>
    public int PrevNewSequenceParity { get; private set; } = -1;

    /// <summary>`m_nResetEventsParity`.</summary>
    public int ResetEventsParity { get; set; }

    /// <summary>`m_nPrevResetEventsParity`, -1 from the constructor (`c_baseanimating.cpp:717`).</summary>
    internal int PrevResetEventsParity { get; set; } = -1;

    /// <summary>`m_nEventSequence` and `m_flPrevEventCycle`: where `DoAnimationEvents` got to.</summary>
    internal AnimationEventState EventState { get; set; } = AnimationEventState.Fresh;

    /// <summary>`m_flOverlayPrevEventCycle[ MAX_OVERLAYS ]` (`c_baseanimatingoverlay.h:53`), made at the first overlay.</summary>
    internal float[] OverlayEventCycles => _overlayEventCycles ??= new float[SceneAnimationLayers.MaximumOverlays];

    private float[]? _overlayEventCycles;

    /// <summary>Where this entity's `FireEvent` goes: its list's <see cref="ClientEntityList.FiredEvents"/>.</summary>
    internal List<(ClientEntity Entity, StudioEvent Event)> Fired { get; init; } = [];

    /// <summary>The list it is on, whose particles its visibility starts and stops; null for a piece, which is on none.</summary>
    internal ClientEntityList? List { get; init; }

    /// <summary>
    /// `RunGestureSlotAnimEventsToCompletion` (`multiplayer_animstate.cpp:485-521`): the client events of a gesture's sequence
    /// past its previous cycle and up to its cycle. A sequence out of range is sequence 0 (`CStudioHdr::pSeqdesc`,
    /// `studio.cpp:932-949`).
    /// </summary>
    /// <param name="layer">The slot's overlay.</param>
    internal void FireToCompletion(AnimationLayer layer)
    {
        if (Model is not { SequenceEvents: { } eventsOf } model)
        {
            return;
        }

        IReadOnlyList<StudioEvent> events = eventsOf((uint)layer.Sequence < (uint)model.SequenceCount ? layer.Sequence : 0);
        if (events.Count > 0)
        {
            List<StudioEvent> crossed = [];
            AnimationEventFiring.Between(events, layer.PrevCycle, layer.Cycle, crossed);
            Fire(crossed);
        }
    }

    /// <summary>`FireEvent` for each event a walk crossed.</summary>
    /// <param name="crossed">The events, in order.</param>
    internal void Fire(List<StudioEvent> crossed)
    {
        foreach (StudioEvent fired in crossed)
        {
            Fired.Add((this, fired));
        }
    }

    /// <summary>`m_bClientSideAnimation`.</summary>
    public bool ClientSideAnimation { get; set; }

    /// <summary>`m_bClientSideFrameReset`, whose flip resets a client-side cycle (`c_baseanimating.cpp:5022-5029`).</summary>
    public bool ClientSideFrameReset { get; set; }

    /// <summary>`m_bLastClientSideFrameReset`, kept by `OnPreDataChanged` (`c_baseanimating.cpp:4760`).</summary>
    internal bool LastClientSideFrameReset { get; set; }

    /// <summary>`m_flPlaybackRate`, which `FrameAdvance` multiplies each frame's advance by (`c_baseanimating.cpp:5493`).</summary>
    public float PlaybackRate { get; set; } = 1f;

    /// <summary>
    /// Whether the class's `ComputeClientSideAnimationFlags` is `C_DynamicProp`'s (`c_props.cpp:104-117`), which drops
    /// `FCLIENTANIM_SEQUENCE_CYCLE` for no sequence or a zero cycle rate (<see cref="SceneMath.HasDynamicPropFlags"/>).
    /// </summary>
    public bool HasDynamicPropFlags { get; set; }

    /// <summary>
    /// The list entry's `FCLIENTANIM_SEQUENCE_CYCLE`, as `ClientSideAnimationChanged` last computed it
    /// (`c_baseanimating.cpp:5110-5127`).
    /// </summary>
    internal bool AdvancesSequenceCycle { get; set; }

    /// <summary>`m_nOldSequence`, kept by `C_BaseAnimating::PreDataUpdate` before the restore (`c_baseanimating.cpp:4649`).</summary>
    internal int OldSequence { get; set; }

    /// <summary>`m_flOldPoseParameters`, kept with <see cref="OldSequence"/> (`:4657-4660`).</summary>
    internal float[] OldPoseParameters { get; } = new float[MaxPoseParameters];

    /// <summary>`m_flOldEncodedController`, kept with <see cref="OldSequence"/> (`:4652-4655`).</summary>
    internal float[] OldEncodedControllers { get; } = new float[MaxBoneControllers];

    /// <summary>`m_flOldCycle`, kept by `PreDataUpdate` before the restore (`c_baseanimating.cpp:4648`).</summary>
    internal float OldCycle { get; set; }

    /// <summary>The model `m_nModelIndex` names, as the precache table resolves it.</summary>
    /// <remarks>
    /// A TF weapon's is the model its own `UpdateModelIndex` and `OnDataChanged` set (`tf_weaponbase.cpp:3455-3484`,
    /// `c_basecombatweapon.cpp:157-164`), translated by the weapon flags of that update; the wire's only when nothing could
    /// name one (<see cref="TfWeaponModels.BeforeLatch"/>).
    /// </remarks>
    public string? ModelPath { get; set; }

    /// <summary>
    /// What `ValidateModelIndex` chooses among at each draw (`c_baseanimating.cpp:3194-3196`), as the last update left it:
    /// the `m_nModelIndexOverrides`, and a wearable's or ammo pack's translated `m_nWorldModelIndex`; null when no vision flag
    /// changes the model (<see cref="TfWeaponModels.VisionOf"/>).
    /// </summary>
    public VisionModels? Vision { get; internal set; }

    /// <summary>`m_flBarrelRotateBeginTime`, the chamber's clock in seconds (<see cref="ClientStamps.Chamber"/>, B348).</summary>
    public double ChamberStartedSeconds { get; internal set; }

    /// <summary>`m_bCurrentAndGoalTubeEqual`, true until the tubes first differ (B348).</summary>
    internal bool ChamberWasSettled { get; set; } = true;

    /// <summary>A sprite's scale ramp as its think left it (<see cref="ClientStamps.Ramp"/>, B378).</summary>
    internal SpriteRamp? SpriteScaleRamp { get; set; }

    /// <summary>A sprite's brightness ramp as its think left it (B378).</summary>
    internal SpriteRamp? SpriteBrightnessRamp { get; set; }

    /// <summary>What its last prop was built from the wire with (<see cref="ReceivedProp"/>); null until drawn, and in a copied host.</summary>
    [field: StateCopy.NotCopied]
    internal ReceivedProp? Received { get; set; }

    /// <summary>Its last prop and where it stood (<see cref="DrawnProp"/>); null until drawn, and in a copied host.</summary>
    [field: StateCopy.NotCopied]
    internal DrawnProp? Drawn { get; set; }

    /// <summary>What <see cref="Placed(ScenePose)"/> writes over a received pose, but the two arrays.</summary>
    internal PlacedAt Placement
    {
        get
        {
            float? barrel = IsMinigun ? Barrel.Angle : null;
            return new PlacedAt(
                Origin[0], Origin[1], Origin[2], Angles[0], Angles[1], Angles[2],
                IsAnimating ? (Sequence, Cycle[0], PlaybackRate, barrel) : null,
                BodyEdits,
                Vortex?.Root);
        }
    }

    /// <summary>
    /// The body groups its animation events set in `m_nBody` (`c_baseanimating.cpp:4144-4196`) since it was last written whole:
    /// by the server's own, or on a player by his items (`RecalculatePlayerBodygroups`, `tf_player_shared.cpp:13693`). Each
    /// group once; a list replaced, never written.
    /// </summary>
    internal IReadOnlyList<(string Group, int Value)> BodyEdits { get; private set; } = [];

    /// <summary>`SetBodygroup( FindBodygroupByName( group ), value )`.</summary>
    /// <param name="group">The group's name.</param>
    /// <param name="value">Which of its models.</param>
    internal void EditBody(string group, int value) => BodyEdits = Edited(BodyEdits, group, value);

    private static IReadOnlyList<(string Group, int Value)> Edited(IReadOnlyList<(string Group, int Value)> edits, string group, int value)
    {
        foreach ((string held, int at) in edits)
        {
            if (at == value && string.Equals(held, group, System.StringComparison.OrdinalIgnoreCase))
            {
                return edits;
            }
        }

        return [.. edits.Where(edit => !string.Equals(edit.Group, group, System.StringComparison.OrdinalIgnoreCase)), (group, value)];
    }

    /// <summary>`m_nBody` written whole, which takes every edit with it.</summary>
    internal void BodyWritten() => (BodyEdits, BodyDirty) = ([], false);

    /// <summary>
    /// `SetBodygroupsDirty()` (`c_tf_player.cpp:6903-6906`): his items build his body again when he is next drawn, or his
    /// corpse made, whatever is set on it before then (<see cref="ClientEntityList.RecalcBodies"/>).
    /// </summary>
    internal bool BodyDirty { get; set; }

    /// <summary>`m_Shared.m_hDisguiseTarget`, whom a spy is disguised as.</summary>
    internal int? DisguiseTarget { get; set; }

    /// <summary>
    /// A weapon's: the groups set on its model on the hands, `m_hViewmodelAttachment`
    /// (`AE_CL_BODYGROUP_SET_VALUE_CMODEL_WPN`, `econ_entity.cpp:1330-1345`), while a viewmodel shows it.
    /// </summary>
    internal IReadOnlyList<(string Group, int Value)> HandsBodyEdits { get; private set; } = [];

    /// <inheritdoc cref="EditBody"/>
    internal void EditHandsBody(string group, int value) => HandsBodyEdits = Edited(HandsBodyEdits, group, value);

    /// <summary>The attachment released, as its weapon leaves the hands (`UpdateAttachmentModels`, `econ_entity.cpp:1203-1208`).</summary>
    internal void HandsReleased() => HandsBodyEdits = [];

    /// <summary>Whether its model on the hands is the broken one (B1091), as <see cref="StepHands"/> last left it.</summary>
    internal bool HandsBroken { get; private set; }

    private bool _onHands;
    private bool _broken;

    /// <summary>
    /// A breakable weapon's model on the hands over one update of it (`CEconEntity::UpdateAttachmentModels`, `econ_entity.cpp:1138-1208`, from its
    /// `OnDataChanged`): there while it is the active weapon (`tf_weaponbase.h:588`), and made anew, whole, each time it becomes that.
    /// </summary>
    /// <remarks>
    /// `SwitchBodyGroups` breaks it as the news is received, where there is one (`tf_weapon_bottle.cpp:140-167`, `:193-202`, `:294-309`, `:344-353`). The
    /// local player's own is set again with his body groups whenever his hands are drawn after a change (`tf_viewmodel.cpp:237-246`), so his is always as the
    /// weapon stands. That asks the local player and nobody watched: *seen* in TF2, a watched player's spent Caber is whole when he draws it again.
    /// Taken as watched all along: who begins to watch later sees it whole in TF2.
    /// </remarks>
    /// <param name="active">Whether it is the active weapon, and not lent to a taunt: `AttachmentModelsShouldBeVisible()`.</param>
    /// <param name="broken">Whether it is broken.</param>
    /// <param name="local">Whether its owner is the local player.</param>
    internal void StepHands(bool active, bool broken, bool local)
    {
        bool received = _onHands && broken != _broken;
        HandsBroken = active && (local || received ? broken : _onHands && HandsBroken);
        _onHands = active;
        _broken = broken;
    }

    /// <summary>A sent body with the edits in it.</summary>
    private int BodyOver(int body)
    {
        if (Model is { FindBodygroup: { } find, SetBodygroup: { } set })
        {
            foreach ((string group, int value) in BodyEdits)
            {
                body = set(find(group), value, body);
            }
        }

        return body;
    }

    /// <summary>Whether its visibility was worked out since its owner's body was last asked about (<see cref="ClientEntityList"/>).</summary>
    internal bool DirtiesOwnerBody { get; set; }

    /// <summary>An econ item's last update tick, so each update of one is a stamp (B69); null for anything else.</summary>
    internal int? ItemReceived { get; set; }

    /// <summary>The last update that carried `m_fEffects`, or the creation or a PVS re-entry (B69 h).</summary>
    internal int EffectsReceived { get; set; }

    /// <summary>A player's `m_mapOverheadEffects` (B765), made at his first update; null for anything else.</summary>
    internal OverheadEffects? Overhead { get; set; }

    /// <summary>What a player's overhead icons last received, which `ClientThink` reads every frame (B765).</summary>
    internal OverheadInputs OverheadInputs { get; set; }

    /// <summary>
    /// A player's `m_flBurnEffectStartTime` in seconds: `OnAddBurning` stamps `gpGlobals->curtime`, `OnRemoveBurning` clears it
    /// (`tf_player_shared.cpp:7295-7306`, `:6884`); null while he is not burning (B336).
    /// </summary>
    internal double? BurnStartSeconds { get; set; }

    /// <summary>
    /// A TF weapon's client `m_nModelIndex` as a model, apart from the pointer an override sets (<see cref="ModelPath"/>).
    /// </summary>
    internal string? ClientModelIndex { get; set; }

    /// <summary>A TF weapon's `m_iCachedModelIndex` as a model: null while 0, from its constructor; "" for -1.</summary>
    internal string? CachedWorldModel { get; set; }

    /// <summary>
    /// `GetWorldModelIndex()` of a TF weapon its owner sees in first person, "" for -1, as its last `OnDataChanged` asked it
    /// (`tf_weaponbase.cpp:3515`), or the switch back into his eyes since; null while the weapon holds its world model itself, and for anything else (B957).
    /// </summary>
    internal string? FirstPersonWorldModel { get; set; }

    /// <summary>
    /// The model a world view draws it with. The engine never draws a weapon that holds its view model
    /// (`C_BaseCombatWeapon::ShouldDraw`, `c_basecombatweapon.cpp:426-446`), so a camera of the viewer's own outside the
    /// recorder's eyes takes what `ThirdPersonSwitch`'s `UpdateModelIndex` would set, its world model. A weapon left with no model
    /// for want of an index takes <see cref="UnindexedWorldModel"/>.
    /// </summary>
    internal string? WorldViewModelPath
    {
        get
        {
            string? held = FirstPersonWorldModel ?? ModelPath;
            return held is { Length: 0 } ? UnindexedWorldModel ?? held : held;
        }
    }

    /// <summary>
    /// The name a TF weapon's own world model has when the demo indexes no such file, so that `GetModelIndex` is -1; else null. Above
    /// the engine, which then draws none: today's item list names files an old demo's server never precached, and lacks items it had,
    /// for which this is the model that server sent (B957).
    /// </summary>
    internal string? UnindexedWorldModel { get; set; }

    /// <summary>The `m_iViewModelIndex` a builder's creation set, "" for -1; null for none.</summary>
    internal string? CreatedViewModel { get; set; }

    internal string? LoadedModelPath { get; set; }

    /// <summary>The loaded model's studio header facts, or null with no header (`GetModelPtr()` null).</summary>
    public ModelFacts? Model { get; internal set; }

    /// <summary>
    /// `MaintainSequenceTransitions`' parity copy (`c_baseanimating.cpp:1835`), which runs in bone setup
    /// (<see cref="KeepBoneState"/>). Until it does, every update with a new parity resets the cycle's history.
    /// </summary>
    public void MaintainSequenceTransitions() => PrevNewSequenceParity = NewSequenceParity;

    /// <summary>`EF_PARITY_MASK` (`const.h`): `( 1 &lt;&lt; EF_PARITY_BITS ) - 1`, three bits.</summary>
    private const int ParityMask = (1 << 3) - 1;

    /// <summary>
    /// `C_BaseAnimating::ResetSequence` (`c_baseanimating.h:708-712`): `SetSequence`, then `ResetSequenceInfo`
    /// (`c_baseanimating.cpp:5552-5582`) — a −1 becomes 0, the playback rate 1, and the new-sequence parity steps.
    /// </summary>
    /// <param name="sequence">The sequence.</param>
    /// <remarks>
    /// Not held here and so not reset: `m_flGroundSpeed`, `m_bSequenceLoops` (the cycle's looping is asked of the model per
    /// frame), `m_bSequenceFinished` and `m_flLastEventCheck`.
    /// </remarks>
    internal void ResetSequence(int sequence)
    {
        Sequence = sequence == -1 ? 0 : sequence;
        PlaybackRate = 1f;
        NewSequenceParity = (NewSequenceParity + 1) & ParityMask;
        ResetEventsParity = (ResetEventsParity + 1) & ParityMask;
    }

    /// <summary>`VIEWMODEL_ANIMATION_PARITY_BITS` (`baseviewmodel_shared.cpp:33`): three.</summary>
    private const int ViewModelParityMask = (1 << 3) - 1;

    /// <summary>
    /// `CBaseViewModel::SendViewModelMatchingSequence` on the client (`baseviewmodel_shared.cpp:357-379`), which a predicted
    /// weapon's `SendViewModelAnim` calls (B862): the sequence, the animation parity stepped and caught up, `m_flAnimTime`
    /// the curtime so the cycle restarts from it, the cycle 0, then <see cref="ResetSequence"/>.
    /// </summary>
    /// <param name="sequence">The sequence.</param>
    /// <param name="curtime">`gpGlobals->curtime`: the command's.</param>
    public void SendViewModelMatchingSequence(int sequence, float curtime)
    {
        Sequence = sequence;
        AnimationParity = (AnimationParity + 1) & ViewModelParityMask;
        OldAnimationParity = AnimationParity;
        AnimTime = curtime;
        Cycle[0] = 0f;
        ResetSequence(sequence);
    }

    /// <summary>`m_vecOrigin`: what is drawn, written by interpolation.</summary>
    internal float[] Origin { get; } = new float[3];

    /// <summary>`m_angRotation`.</summary>
    internal float[] Angles { get; } = new float[3];

    /// <summary>
    /// A pose moved to where this entity is drawn, its interpolated origin and angles, and for an animating entity posed as
    /// it is drawn: the sequence, the cycle `FrameAdvance` or the interpolation left, the pose parameters and controllers,
    /// and the rate, at the pose's own counts.
    /// </summary>
    /// <param name="pose">The pose, whose other fields are kept.</param>
    /// <returns>The pose at <see cref="Origin"/> and <see cref="Angles"/>.</returns>
    public ScenePose Placed(ScenePose pose)
    {
        ScenePose placed = pose with
        {
            X = Origin[0], Y = Origin[1], Z = Origin[2], Pitch = Angles[0], Yaw = Angles[1], Roll = Angles[2],
        };

        float? barrel = IsMinigun ? Barrel.Angle : null;

        // The server's count, but for a boss, whose client sets more than it was sent.
        int set = Boss is not null && Model is { } model ? model.PoseParameters.Count : pose.PoseParameters.Count;

        // ponytail: two copies a drawn prop a frame; a pooled pose waits until a measurement shows the cost.
        return IsAnimating
            ? placed with
            {
                Sequence = Sequence,
                Cycle = Cycle[0],
                PoseParameters = PoseParameters[..Math.Min(set, MaxPoseParameters)],
                Skin = Boss?.Skin ?? pose.Skin,
                BoneControllers = EncodedControllers[..Math.Min(pose.BoneControllers.Count, MaxBoneControllers)],
                PlaybackRate = PlaybackRate,
                BarrelAngle = barrel,
                Root = Vortex?.Root,
                Body = BodyOver(pose.Body),
            }
            : placed;
    }

    /// <summary>
    /// A player as `UpdateClientSideAnimation` left him (`c_tf_player.cpp:4275-4303`): his sequence, cycle, pose parameters at
    /// the model's count, the anim state's overlays and the render yaw. Null without an anim state or a loaded model.
    /// </summary>
    /// <returns>The pose, or null.</returns>
    public HostPlayerPose? PlayerPose()
    {
        if (AnimState is not { } state || LoadedModelPath is not { } path || Model is not { } model)
        {
            return null;
        }

        // ponytail: two arrays a drawn player a frame; pool them when a measurement shows the cost.
        SceneAnimationLayer[] layers = new SceneAnimationLayer[state.Slots.Layers.Count];
        for (int index = 0; index < layers.Length; index++)
        {
            AnimationLayer layer = state.Slots.Layers[index];
            layers[index] = new SceneAnimationLayer(layer.Order, layer.Sequence, layer.Cycle, layer.Weight, PrevCycle: layer.PrevCycle);
        }

        return new HostPlayerPose(
            path, Sequence, Cycle[0], PoseParameters[..Math.Min(model.PoseParameters.Count, MaxPoseParameters)], layers, state.RenderAngles)
        {
            Bones = Transitions.Fading.Count == 0 && _duckJumpInterp is 0f
                ? PlayerBoneState.None
                : new PlayerBoneState([.. Transitions.Fading], _duckJumpInterp),
            BodyEdits = BodyEdits,
        };
    }

    /// <summary>`m_SequenceTransitioner`.</summary>
    internal SequenceTransitioner Transitions { get; } = new();

    private readonly DuckJump _duckJump = new();

    /// <summary>`m_flDuckJumpInterp`.</summary>
    private float _duckJumpInterp;

    /// <summary>
    /// The state `SetupBones` keeps: `MaintainSequenceTransitions` (`c_baseanimating.cpp:1990`), whose parity copy every
    /// animating entity has, and `C_TFPlayer::BuildTransformations`' duck jump (`c_tf_player.cpp:8758-8790`).
    /// </summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <remarks>
    /// **Once a frame for every entity**, where the engine runs it in a frame that asks for its bones: a drawn one's, and
    /// a bullet's trace. Both are idempotent within one frame time, so an entity set up every frame, which one in view is,
    /// has the engine's state. *Interpolated:* for one out of view it is kept up where the engine's stands at its last
    /// setup, because what a view drew is not the demo's (B878: until its first setup in view, its cycle's history would
    /// restart at each update).
    ///
    /// `StandardBlendingRules` has run `SetSequence( 0 )` on a sequence the model lacks before the transitions
    /// (`:1967-1970`), so they are compared on 0.
    /// </remarks>
    internal void KeepBoneState(double curtime)
    {
        // `MaintainSequenceTransitions` of every animating entity, players or not: no header, no copy (`:1819`).
        if (Model is not null)
        {
            MaintainSequenceTransitions();
        }

        if (AnimState is null || Model is not { SequenceFade: { } fades } model)
        {
            return;
        }

        int playing = Sequence >= 0 && Sequence < model.SequenceCount ? Sequence : 0;
        Transitions.Maintain(
            new SequenceSetup(playing, Cycle[0], curtime, NewSequenceParity, PlaybackRate),
            IsNoInterpolationFrame,
            fades,
            static (of, sequence) => of(sequence));
        _duckJumpInterp = _duckJump.Update((Flags & PlayerActivityState.Ducking) != 0, GroundEntity is null, curtime);
    }

    /// <summary>
    /// `C_TFPlayer::m_angEyeAngles`, written by the receive and then by `m_iv_angEyeAngles`, which the constructor adds as a
    /// `LATCH_SIMULATION_VAR` (`c_tf_player.cpp:3864`, `:3874`; <see cref="AddPlayerVars"/>). Zero for an entity that is no player.
    /// </summary>
    internal float[] EyeAngles { get; } = new float[3];

    /// <summary>A player's `EyeAngles().y`, which a knife asks which way its victim faces (B947).</summary>
    public float EyeYaw => EyeAngles[1];

    /// <summary>
    /// `m_vecViewOffset[2]` and `m_Local.m_vecPunchAngle` as a frame shows them, interpolated (B1106). TF2 has one member for both this and
    /// what was received or predicted, which <see cref="PlayerNetworked"/> is here: prediction and the shots read that one unblended.
    /// </summary>
    internal float[] ShownViewOffset { get; } = new float[1];

    /// <summary>`GetViewOffset().z` as anything outside prediction reads it; null when his was never sent, as nobody else's is.</summary>
    public float? ShownEyeHeight => ViewOffsetZ is null ? null : ShownViewOffset[0];

    /// <inheritdoc cref="ShownViewOffset"/>
    internal float[] ShownPunch { get; } = new float[3];

    /// <summary>A packet, a restore or a command wrote the two: what is shown is that until it is interpolated.</summary>
    internal void ShowPlayerSent()
    {
        ShownViewOffset[0] = _player.ViewOffsetZ ?? 0f;
        (ShownPunch[0], ShownPunch[1], ShownPunch[2]) = (_player.PunchAngle.X, _player.PunchAngle.Y, _player.PunchAngle.Z);
    }

    /// <summary>`C_TFPlayer`'s constructor half of the var map: `m_iv_angEyeAngles` (`c_tf_player.cpp:3874`).</summary>
    internal void AddPlayerVars()
    {
        AddVar(new InterpolatedVar(3) { Angles = true }, EyeAngles, LatchSimulationVar);

        // `C_BasePlayer`'s (`c_baseplayer.cpp:420-422`). *Not kept:* `m_vecPunchAngleVel`'s, which nothing reads interpolated.
        AddVar(new InterpolatedVar(1), ShownViewOffset, LatchSimulationVar);
        AddVar(new InterpolatedVar(3) { Angles = true }, ShownPunch, LatchSimulationVar);

        // `m_PlayerAnimState = CreateTFPlayerAnimState( this )` in the constructor (`c_tf_player.cpp`).
        AnimState = new PlayerAnimState();
        AnimState.Slots.Player = this;
    }

    /// <summary>`m_fFlags` (`DT_BasePlayer`).</summary>
    public int Flags { get; set; }

    /// <summary>`m_nWaterLevel` (`DT_TFPlayer`).</summary>
    public int WaterLevel { get; set; }

    /// <summary>`m_nOldWaterLevel`, as `OnPreDataChanged` kept it (`c_tf_player.cpp:4381`).</summary>
    internal int OldWaterLevel { get; set; }

    /// <summary>`m_nTeamTeleporterUsed` (`DT_TFPlayerShared`); 0, no team's, until sent.</summary>
    internal int TeleporterTeam { get; set; }

    /// <summary>`m_flEnergyDrinkMeter` (`DT_TFPlayerShared`).</summary>
    internal float EnergyDrinkMeter { get; set; }

    /// <summary>`m_bKingRuneBuffActive` (`DT_TFPlayerShared`).</summary>
    internal bool KingRuneBuffActive { get; set; }

    /// <summary>`GetModelScale()`, a player's.</summary>
    public float ModelScale { get; set; } = 1f;

    /// <summary>What his conditions put on him, made at his first update (B987).</summary>
    internal ConditionParticles? ConditionParticles { get; set; }

    /// <summary>What his class puts on him of itself, made at his first update (B1307).</summary>
    internal PlayerEffects? OwnEffects { get; set; }

    /// <summary>`m_bSaveMeParity` (`DT_TFPlayer`), which each call for a medic turns over.</summary>
    internal bool SaveMeParity { get; set; }

    /// <summary>`m_bOldSaveMeParity`, as `OnPreDataChanged` kept it (`c_tf_player.cpp:4380`).</summary>
    internal bool OldSaveMeParity { get; set; }

    /// <summary>A player's eyes on a kill streak, made at his first think (B1056).</summary>
    public KillStreakEyes? KillStreakEyes { get; internal set; }

    /// <summary>A robot's eyes, made at his first think (B1102).</summary>
    internal RobotEyes? RobotEyes { get; set; }

    /// <summary>A TF player's `m_nBotSkill` (`DT_TFPlayer`, `c_tf_player.cpp:3781`), 0 for one who is no bot.</summary>
    public int BotSkill { get; set; }

    /// <summary>`m_PlayerClass.m_iClass` (`DT_TFPlayerClassShared`).</summary>
    public int PlayerClass { get; set; }

    /// <summary>`m_hActiveWeapon.Get()`'s index; null for an invalid handle or an entity the client does not hold.</summary>
    public int? ActiveWeapon { get; set; }

    /// <summary>
    /// `m_Shared`'s conditions, as `InCond` reads them (<see cref="EntityState.Conditions"/>). The local player's are predicted
    /// (<see cref="PlayerSent.Conditions"/>).
    /// </summary>
    public PlayerConditions Conditions
    {
        get => _player.Conditions;
        set => _player.Conditions = value;
    }

    /// <summary>
    /// The conditions the client's copy holds after its last `CTFPlayerShared::OnDataChanged`, which the next one's hooks are
    /// diffed against (`m_nOldConditions`, `tf_player_shared.cpp:1417`): the server's, less one the client removed itself.
    /// </summary>
    internal PlayerConditions SharedConditions { get; set; }

    /// <summary><see cref="Conditions"/> at that call: a word the server has not changed since keeps the client's own.</summary>
    internal PlayerConditions SentConditions { get; set; }

    /// <summary>`m_nOldDisguiseClass` and `m_nOldDisguiseTeam` (`tf_player_shared.cpp:1422-1423`).</summary>
    internal (int Class, int Team) SharedDisguise { get; set; }

    /// <summary>`m_pOverHealedEffect`, made at the player's first `UpdateOverhealEffect`; null before.</summary>
    internal OverhealEffects? Overheal { get; set; }

    /// <summary>`m_pCritBoostEffect` and `m_pCritBoostSoundLoop`, made at the player's first update; null before.</summary>
    internal CritBoostGlow? CritGlow { get; set; }

    /// <summary>The local player's `m_flLastNoChargeTime` and `m_bChargeGlowing`, made at his first update; null for anyone else.</summary>
    internal LocalChargeGlow? ChargeGlow { get; set; }

    /// <summary>`m_Shared.m_flHolsterAnimTime` as received, 0 when unsent (`tf_player_shared.cpp:908`).</summary>
    internal float HolsterAnimTime { get; set; }

    /// <summary>
    /// `gpGlobals->curtime` as the first packet of the frame was read, when `CTFPlayerShared::OnPreDataChanged` runs
    /// `SharedThink` (`tf_player_shared.cpp:1425-1430`); of a player a command ran for, that command's.
    /// </summary>
    internal float SharedThinkTime { get; set; }

    /// <summary>`GetObserverMode() == OBS_MODE_FREEZECAM` as last received.</summary>
    internal bool InFreezeCam { get; set; }

    /// <summary>
    /// `m_flFreezeFrameStartTime`: the clock as the data update that put the local player in his freeze cam arrived
    /// (`c_baseplayer.cpp:885-888`); null outside one.
    /// </summary>
    public float? FreezeFrameStart { get; internal set; }

    /// <summary>`m_Shared.m_iStunFlags`, 0 when unsent.</summary>
    public int StunFlags { get; set; }

    /// <summary>`m_Shared.m_iStunIndex`: −1 until sent (`tf_player_shared.cpp:1025`); `GetActiveStunInfo()` is non-null at zero or above.</summary>
    public int StunIndex
    {
        get => _player.StunIndex;
        set => _player.StunIndex = value;
    }

    /// <summary>`m_flTauntYaw`, 0 when unsent: networked and predicted, so it is <see cref="PlayerNetworked"/>'s.</summary>
    public float TauntYaw { get => _player.TauntYaw; set => _player.TauntYaw = value; }

    /// <summary>`m_bUseClassAnimations`, false when unsent.</summary>
    public bool CustomModelUsesClassAnimations { get; set; }

    /// <summary>`m_bCustomModelRotates`: true when unsent, as `Reset` sets it (`tf_playerclass_shared.cpp:84`).</summary>
    public bool CustomModelRotates { get; set; } = true;

    /// <summary>`m_bCustomModelRotationSet`, false when unsent.</summary>
    public bool CustomModelRotationSet { get; set; }

    /// <summary>`m_angCustomModelRotation`, zero when unsent.</summary>
    public (float Pitch, float Yaw, float Roll) CustomModelRotation { get; set; }

    /// <summary>`m_iClassModelParity`, 0 when unsent.</summary>
    public int ClassModelParity { get; set; }

    /// <summary>`m_iOldClassModelParity`, which `CustomModelHasChanged` moves up to <see cref="ClassModelParity"/>.</summary>
    internal int OldClassModelParity { get; set; }

    /// <summary>
    /// `m_flPrevTauntYaw`: <see cref="TauntYaw"/> as `OnPreDataChanged` found it (`c_tf_player.cpp:4390`), or as the last
    /// `SetTauntYaw` of a predicted command did (`tf_player_shared.cpp:13201-13209`). No prediction slot restores it.
    /// </summary>
    public float PrevTauntYaw { get; internal set; }

    /// <summary>`m_bAllowMoveDuringTaunt`, false when unsent.</summary>
    public bool AllowMoveDuringTaunt { get; set; }

    /// <summary>`m_Shared.GetTauntIndex()`, 0 (`TAUNT_BASE_WEAPON`) when unsent.</summary>
    public int TauntIndex { get; set; }

    /// <summary>`m_IsFootprintOnLeft`: whether his next print in snow is his left foot's (`c_tf_player.cpp:9085-9097`).</summary>
    public bool IsFootprintOnLeft { get; set; }

    /// <summary>`GetObserverMode()` and `GetObserverTarget()` as last received.</summary>
    internal (int Mode, int? Target) Observing { get; set; }

    /// <summary>`GetObserverMode()`, 0 (`OBS_MODE_NONE`) for one who plays.</summary>
    public int ObserverMode => Observing.Mode;

    /// <summary>`m_iOldObserverMode` and `m_hOldObserverTarget`, as `OnPreDataChanged` found them (`c_tf_player.cpp:4397-4398`).</summary>
    internal (int Mode, int? Target) OldObserving { get; set; }

    /// <summary>`m_Shared.GetAirDash()`, 0 when unsent.</summary>
    public int AirDash { get; internal set; }

    /// <summary>`m_nActiveTauntSlot`, 0 when unsent.</summary>
    public int ActiveTauntSlot { get; set; }

    /// <summary>`m_iTauntItemDefIndex`, 0 when unsent.</summary>
    public int TauntItemDefIndex { get; set; }

    /// <summary>`m_flCurrentTauntMoveSpeed`, a moving taunt's speed; null when unsent.</summary>
    public float? CurrentTauntMoveSpeed { get; set; }

    /// <summary>`m_iKartHealth` and `m_iKartState` (`c_tf_player.cpp:3825-3826`), 0 when unsent.</summary>
    public int KartHealth { get; set; }

    /// <inheritdoc cref="KartHealth"/>
    public int KartState { get; set; }

    /// <summary>His Halloween kart and what is on it (B1097), made at the first condition of its two; null before.</summary>
    public HalloweenKart? Kart { get; internal set; }

    /// <summary>`m_flVehicleReverseTime`, when a kart began reversing; null when unsent.</summary>
    public float? VehicleReverseTime { get; set; }

    /// <summary>`m_flMaxspeed`; null when unsent.</summary>
    public float? MaxSpeed { get; set; }

    /// <summary>`m_flGravity`, the gravity scale; 0 when unsent.</summary>
    public float Gravity { get; set; }

    /// <summary>`m_Shared.m_flHypeMeter`; null when unsent.</summary>
    public float? HypeMeter { get; set; }

    /// <summary>`m_Shared.m_nPlayerState`; null when unsent.</summary>
    public int? PlayerState { get; set; }

    /// <summary>`m_vecViewOffset[2]`, the eye height, sent only to the player himself; null when unsent.</summary>
    public float? ViewOffsetZ
    {
        get => _player.ViewOffsetZ;
        set => _player.ViewOffsetZ = value;
    }

    /// <summary>`m_Shared.m_iMovementStunAmount`; null when unsent.</summary>
    public int? MovementStunAmount { get; set; }

    /// <summary>`m_Shared.m_flMovementStunTime`; null when unsent.</summary>
    public float? MovementStunTime { get; set; }

    /// <summary>`m_Shared.m_iMovementStunParity`; null when unsent.</summary>
    public int? MovementStunParity { get; set; }

    /// <summary>`m_iOldMovementStunParity`, latched in `CTFPlayerShared::OnPreDataChanged` (`tf_player_shared.cpp:1424`).</summary>
    internal int? OldMovementStunParity { get; set; }

    /// <summary>
    /// `m_ActiveStunInfo` as `UpdateLegacyStunSystem` last mirrored it (`tf_player_shared.cpp:7458-7463`): `flExpireTime`
    /// (`m_flStunEnd`), `flStunAmount` and `iStunFlags`, which `GetAmountStunned` and `GetStunFlags` read.
    /// </summary>
    public (float ExpireTime, int Amount, int Flags) ActiveStun { get; set; }

    /// <summary>`m_Shared.m_iStunAnimState`, `STUN_ANIM_NONE` from `Init` (`tf_player_shared.cpp:927`); the client's own.</summary>
    internal StunAnimState StunAnim { get; set; }

    /// <summary>`m_Shared.m_flStunFade`: when the stun animation ends its loop.</summary>
    internal float StunFade { get; set; }

    /// <summary>`m_Shared.m_flStunMid`: when the part of the stun animation playing now is over.</summary>
    internal float StunMid { get; set; }

    /// <summary>`m_Shared.m_iPasstimeThrowAnimState` and `m_flPasstimeThrowAnimStateTime`, when the part playing now is over; the client's own.</summary>
    internal (ThrowAnimState State, float Until) ThrowAnim { get; set; }

    /// <summary>`m_flStunLerpTarget`: client state `StunMove` keeps across predictions (`tf_gamemovement.cpp:569-607`).</summary>
    public float StunLerpTarget { get; set; }

    /// <summary>`m_flLastMovementStunChange`, kept by `StunMove` likewise; 0 when no fade runs (`tf_player_shared.cpp:883`).</summary>
    public float LastMovementStunChange { get; set; }

    /// <summary>`m_bStunNeedsFadeOut`, kept by `StunMove` likewise (`tf_player_shared.cpp:884`).</summary>
    public bool StunNeedsFadeOut { get; set; }

    /// <summary>
    /// A weapon's `m_flLastDeployTime`: 0 from the constructor (`tf_weaponbase.cpp:317`), set to curtime by `Deploy`
    /// (`:1319`), which on the client only prediction's weapon switch calls. Not networked and not predicted, so it keeps
    /// the last run's stamp.
    /// </summary>
    public float LastDeployTime { get; set; }

    /// <summary>`m_Shared.GetDisguiseTeam()` (<see cref="EntityState.DisguiseTeam"/>); null when unsent.</summary>
    public int? DisguiseTeam { get; set; }

    /// <summary>`m_hItem.Get()`'s index: the flag or other item he carries; null for none.</summary>
    public int? HeldItem { get; set; }

    /// <summary>`m_hGrapplingHookTarget.Get()`'s index; null for none.</summary>
    public int? GrapplingHookTarget { get; set; }

    /// <summary>His own `DT_Local` movement fields (<see cref="EntityState.LocalMovement"/>); null when never sent.</summary>
    public SceneLocalMovement? Movement { get; set; }

    /// <summary>`m_nPrevTauntSlot` and `m_iPrevTauntItemDefIndex`, taken in `OnPreDataChanged` (`c_tf_player.cpp:4392-4393`).</summary>
    internal (int Slot, int Definition) PrevTauntItem { get; set; }

    /// <summary>Whether his `OnDataChanged` will run `UpdateTauntItem` (`c_tf_player.cpp:4455-4458`): never the one that creates him.</summary>
    internal bool TauntItemChanged => !DataChangeEventCreated && PrevTauntItem != (ActiveTauntSlot, TauntItemDefIndex);

    /// <summary>`m_bIsReadyToHighFive` (`c_tf_player.cpp:3794`), false when unsent.</summary>
    public bool ReadyToHighFive { get; set; }

    /// <summary>`m_nForceTauntCam` (`c_tf_player.cpp:3796`), 0 when unsent.</summary>
    public int ForceTauntCam { get; set; }

    /// <summary>`m_iSpawnCounter`, 0 when unsent: a change runs `ClientPlayerRespawn` (`c_tf_player.cpp:4543`).</summary>
    public int SpawnCounter { get; set; }

    /// <summary>`m_flTauntTurnAccelerationTime`, parsed off the taunt item by `UpdateTauntItem`; 0 until it is.</summary>
    public float TauntTurnAccelerationTime { get; internal set; }

    /// <summary>`m_flTauntMoveAccelerationTime`, parsed with it.</summary>
    public float TauntMoveAccelerationTime { get; internal set; }

    /// <summary>The player's anim state, made with the entity for a player (<see cref="AddPlayerVars"/>); null otherwise.</summary>
    public PlayerAnimState? AnimState { get; private set; }

    /// <summary>`GetGroundEntity()`'s index: `m_hGroundEntity`, sent only to the local player; null for none.</summary>
    public int? GroundEntity { get; set; }

    /// <summary>`m_Shared.GetDisguiseClass()` (<see cref="EntityState.DisguiseClass"/>), 0 when unsent.</summary>
    public int DisguiseClass { get; set; }

    /// <summary>`m_PlayerClass.m_iszCustomModel`, or null for none.</summary>
    public string? CustomModel { get; set; }

    /// <summary>`m_vecNetworkOrigin`: what the wire wrote (`RecvPropVector( RECVINFO_NAME( m_vecNetworkOrigin, m_vecOrigin ) )`).</summary>
    internal float[] NetworkOrigin { get; } = new float[3];

    /// <summary>`m_angNetworkAngles`.</summary>
    internal float[] NetworkAngles { get; } = new float[3];

    /// <summary>`m_iTeamNum`.</summary>
    public int Team { get; set; }

    /// <summary>`GetLocalOrigin()` as it stands now, for a reader outside this assembly (the recorder's movement trace).</summary>
    public (float X, float Y, float Z) LocalOrigin => (Origin[0], Origin[1], Origin[2]);

    /// <summary>`GetLocalAngles()` as they stand now.</summary>
    public (float X, float Y, float Z) LocalAngles => (Angles[0], Angles[1], Angles[2]);

    /// <summary>`m_lifeState`; `LIFE_ALIVE` is 0, which `C_BasePlayer::IsAlive` asks for.</summary>
    public int LifeState { get; set; }

    /// <summary>A player's `pl.deadflag`, what `C_BasePlayer::IsPlayerDead` answers (`c_baseplayer.cpp:765-768`).</summary>
    public bool DeadFlag { get; set; }

    /// <summary>A player's own `m_iHealth`, what `GetHealth` answers; 0 until sent.</summary>
    public int Health { get; internal set; }

    /// <summary>`m_Collision`'s solidity and `m_CollisionGroup`, which a movement trace meets (B450); null when unsent.</summary>
    public SceneCollision? Collision { get; set; }

    /// <summary>`m_MoveType`; `MOVETYPE_NONE`, 0, until one is received (`c_baseentity.cpp:1023`).</summary>
    public int MoveType { get; set; }

    /// <summary>Which arrow class this is, if any (<see cref="ArrowFamily"/>).</summary>
    public ArrowFamily Arrow { get; set; }

    /// <summary>On the client think list at `CLIENT_THINK_ALWAYS`, as the arrow's creating `OnDataChanged` puts it.</summary>
    internal bool ThinksAlways { get; set; }

    /// <summary>The arrow's `m_bNearMiss`: the near-miss check is settled.</summary>
    internal bool NearMiss { get; set; }

    /// <summary>The arrow's `m_nextNearMissCheck`.</summary>
    internal float NextNearMissCheck { get; set; }

    /// <summary>The Dragon's Fury's fireball's `m_flLastNearMissCheck`, which it keeps in place of the next.</summary>
    internal float LastNearMissCheck { get; set; }

    /// <summary>`m_flSimulationTime`, in seconds (`RecvProxy_SimulationTime`, `c_baseentity.cpp:344-370`).</summary>
    public float SimulationTime { get; set; }

    /// <summary>`m_flAnimTime`, in seconds (`RecvProxy_AnimTime`, `:316-342`).</summary>
    public float AnimTime { get; set; }

    /// <summary>`m_hNetworkMoveParent`, as an entity index, or <see cref="NoParent"/>.</summary>
    public int NetworkMoveParent { get; set; } = NoParent;

    /// <summary>`m_iParentAttachment`.</summary>
    public int ParentAttachment { get; set; }

    /// <summary>
    /// Where the parent's attachment stands in the world, twelve floats as `matrix3x4_t`, for a brush hung from one: what
    /// `pMoveParent->GetAttachment( m_iParentAttachment )` answered as this frame was simulated
    /// (<see cref="ClientEntityList.PlaceOnAttachments"/>, B942). Null for none, where the parent's own frame carries it.
    /// </summary>
    internal float[]? AttachmentFrame { get; set; }

    /// <summary>`m_ubInterpolationFrame`, bumped by the server for a frame that must not interpolate (`EF_NOINTERP`).</summary>
    public byte InterpolationFrame { get; set; }

    /// <summary>`m_nRenderFX == kRenderFxRagdoll`: a ragdoll keeps its own position (`MoveToLastReceivedPosition`, `:3020-3027`).</summary>
    public bool IsRagdollRenderFx { get; set; }

    /// <summary>`IsEffectActive( EF_BONEMERGE ) &amp;&amp; GetMoveType() == MOVETYPE_NONE`, the received half of <see cref="IsFollowingEntity"/>.</summary>
    public bool BoneMergedWithoutMoveType { get; set; }

    /// <summary>
    /// `IsFollowingEntity()` (`:3176-3179`): bone-merged, `MOVETYPE_NONE`, and `GetMoveParent()`, asked at the call, so a
    /// parent unlinked or linked since the packet answers as it is now.
    /// </summary>
    public bool IsFollowingEntity => BoneMergedWithoutMoveType && MoveParent is not null;

    /// <summary>Whether the client class is a `C_BasePlayer`: its send table descends from `DT_BasePlayer`.</summary>
    public bool IsPlayer { get; internal set; }

    /// <summary>The server class it was created as (`GetClientClass()`, fixed for the object's life); null when unnamed.</summary>
    public string? ClassName { get; internal set; }

    /// <summary>A `C_BaseViewModel`: the one class whose constructor sets `ENTCLIENTFLAG_ALWAYS_INTERPOLATE` (`baseviewmodel_shared.cpp:44`).</summary>
    public bool IsViewModel => AlwaysInterpolate;

    /// <summary>`m_nAnimationParity` (`DT_BaseViewModel`, three bits).</summary>
    public int AnimationParity { get; set; }

    /// <summary>`m_nOldAnimationParity`, caught up by a draw (`C_BaseViewModel::DrawModel`, `c_baseviewmodel.cpp:364-369`).</summary>
    internal int OldAnimationParity { get; set; }

    /// <summary>
    /// A view model's or a TF weapon's `m_nMuzzleFlashParity` (two bits), which prediction raises with a shot of the local
    /// player's (`C_BaseAnimating::DoMuzzleFlash`, `c_baseanimating.cpp:6282-6285`).
    /// </summary>
    public int MuzzleFlashParity { get; set; }

    /// <summary>`C_BaseAnimating::DoMuzzleFlash`: the next of `EF_MUZZLEFLASH_BITS`' four.</summary>
    public void DoMuzzleFlash() => MuzzleFlashParity = (MuzzleFlashParity + 1) & 3;

    /// <summary>
    /// A TF weapon's `m_iConsecutiveShots` (`tf_weaponbase.cpp:209`), networked and not predicted: written only by an update
    /// that carries it, so the count a predicted shot raises holds until the server's arrives (B945).
    /// </summary>
    public int ConsecutiveShots { get; set; }

    /// <summary>A viewmodel's `m_hOwner.Get()`'s index; null for none.</summary>
    public int? ViewModelOwner { get; set; }

    /// <summary>A `C_TFWeaponBase`: its send table descends from `DT_TFWeaponBase`.</summary>
    public bool IsTfWeapon { get; internal set; }

    /// <summary>A `CTFMinigun`, by its class.</summary>
    public bool IsMinigun { get; internal set; }

    /// <summary>A minigun's barrel (<see cref="MinigunBarrel"/>); zero for anything else.</summary>
    public BarrelSpin Barrel { get; internal set; }

    /// <summary>A viewmodel's `m_BobState` (<see cref="ClientEntityList.BobViewModels"/>); zero for anything else.</summary>
    public ViewModelBob Bob { get; internal set; }

    /// <summary>A minigun's `m_iPrevMinigunState`, its state at its last `OnDataChanged` (`tf_weapon_minigun.cpp:1145`).</summary>
    internal int PrevMinigunState { get; set; }

    /// <summary>A TF weapon's `m_bResetParity` (`tf_weaponbase.cpp:213`), and the one its last `OnDataChanged` saw.</summary>
    internal bool ResetParity { get; set; }

    /// <inheritdoc cref="ResetParity"/>
    internal bool OldResetParity { get; set; }

    /// <summary>A TF weapon's `m_hOwner.Get()`'s index (`DT_BaseCombatWeapon`), `GetOwner()`; null for none.</summary>
    public int? WeaponOwner { get; set; }

    /// <summary>
    /// A TF weapon's `m_nInspectStage`, networked and not predicted (`tf_weaponbase.cpp:208`); `INSPECT_INVALID` (-1) from
    /// its constructor (`:352`) until sent (B862).
    /// </summary>
    public int InspectStage { get; set; } = -1;

    /// <summary>A TF player's `m_hOffHandWeapon.Get()`'s index (`c_tf_player.cpp:3836`); null for none (B862).</summary>
    public int? OffHandWeapon { get; set; }

    /// <summary>A TF player's `m_Shared.GetSpyCloakMeter()`, 0 to 100 (`tf_player_shared.cpp:586`): what his watch shows (<see cref="ClientVguiScreen"/>).</summary>
    public float CloakMeter { get; set; }

    /// <summary>A TF player's `m_Shared.m_nNumHealers` (`tf_player_shared.cpp:361`), 0 until sent (B862).</summary>
    public int NumHealers { get; set; }

    /// <summary>
    /// An econ entity as an item: its class, definition and attributes, which its attribute hooks read
    /// (`CAttributeContainer::ApplyAttributeFloat`, `attribute_manager.cpp:730-745`); null for anything that is none.
    /// </summary>
    public SceneItem? Item { get; set; }

    /// <summary>
    /// A player's `m_Providers` (`CAttributeManager`, `attribute_manager.cpp:224`, `:246`): the items whose attributes his
    /// hooks visit after his own, in the list's own order, as the frame's `OnDataChanged`s left it.
    /// </summary>
    public IReadOnlyList<int> Providers { get; set; } = [];

    /// <summary>A player's own `m_AttributeList` (`DT_AttributeList`), which every hook he owns reads; null for what is no player.</summary>
    public IReadOnlyList<EconAttributeValue>? OwnAttributes { get; set; }

    /// <summary>`MAX_AMMO_SLOTS` (`shareddefs.h`).</summary>
    public const int MaxAmmoSlots = 32;

    private WeaponSent _weapon;
    private WeaponHeld _weaponLocal;
    private PlayerSent _player = new(0f, default);
    private PlayerHeld _playerLocal;

    /// <summary>A TF weapon's networked predicted fields (B862).</summary>
    public ref WeaponSent Weapon => ref _weapon;

    /// <summary>A TF weapon's predicted fields that are not networked (B862).</summary>
    public ref WeaponHeld WeaponLocal => ref _weaponLocal;

    /// <summary>
    /// A TF weapon's fields that prediction writes but neither sends nor restores (B862): on the entity, as the engine's
    /// are, so a host's checkpoint carries them.
    /// </summary>
    public WeaponUnpredicted WeaponUnpredicted { get; set; }

    /// <summary>A TF weapon's crit roll state, the client's own (B862).</summary>
    public WeaponCrits WeaponCrits { get; set; }

    /// <summary>A TF weapon's `m_flObservedCritChance` (`DT_LocalTFWeaponData`, `tf_weaponbase.cpp:175`), 0 until sent.</summary>
    public float ObservedCritChance { get; set; }

    /// <summary>
    /// A medigun's `m_nChargeResistType` (`DT_WeaponMedigun`, `tf_weapon_medigun.cpp:146-170`), networked and not predicted:
    /// the client never cycles it (`CycleResistType` is the server's, `:1618-1622`); 0 until sent.
    /// </summary>
    public int MedigunResistType { get; set; }

    /// <summary>A TF weapon's `m_nKillComboCount` (`DT_TFWeaponBase`), which `ApplyFireDelay` reads.</summary>
    public int KillComboCount { get; set; }

    /// <summary>
    /// A Righteous Bison's or Pomson's `m_bUseNewProjectileCode` (`tf_weapon_raygun.cpp:28-34`): the ring it fires is the server's
    /// entity. False in an old demo, whose client made its own (`tf_projectile_energy_ring.cpp:146-172`).
    /// </summary>
    public bool ServerRing { get; set; }

    /// <summary>A TF player's `m_iCritMult` (`DT_TFPlayerShared`, `tf_player_shared.cpp:362`), 0 until sent.</summary>
    public int CritMult { get; set; }

    /// <summary>A TF player's `m_flStealthNoAttackExpire` (`DT_TFPlayerSharedLocal`, `tf_player_shared.cpp:337`).</summary>
    public float StealthNoAttackExpire { get; set; }

    /// <summary>A TF player's `m_bFeignDeathReady` (`DT_TFPlayerShared`, `tf_player_shared.cpp:406`).</summary>
    public bool FeignDeathReady { get; set; }

    /// <summary>
    /// A TF player's `m_iNextMeleeCrit` (`DT_TFPlayerShared`, `tf_player_shared.cpp:380`): `MELEE_NOCRIT` 0, `MELEE_MINICRIT`
    /// 1, `MELEE_CRIT` 2 (`tf_player_shared.h:51-53`). Written only by an update that carries it, so a predicted smack's
    /// reset holds until the server's arrives.
    /// </summary>
    public int NextMeleeCrit { get; set; }

    /// <summary>A TF player's `m_iDecapitations` (`DT_TFPlayerShared`, `tf_player_shared.cpp:381`), which a kill-grown clip adds.</summary>
    public int Decapitations { get; set; }

    /// <summary>A TF player's `m_nStreaks[ kTFStreak_Kills ]` (`tf_player_shared.cpp:604`).</summary>
    internal int KillStreak { get; set; }

    /// <summary>
    /// A TF player's `m_iRevengeCrits` (`DT_TFPlayerShared`, `tf_player_shared.cpp:382`), not predicted: the Frontier
    /// Justice's shot refuses on it (<c>TfWeaponPrediction</c>).
    /// </summary>
    public int RevengeCrits { get; set; }

    /// <summary>A TF player's `m_bHasPasstimeBall` (`DT_TFPlayerShared`, `tf_player_shared.cpp:430`).</summary>
    public bool HasPasstimeBall { get; set; }

    /// <summary>A TF player's `m_bIsMiniBoss` (`DT_TFPlayer`, `c_tf_player.cpp:3779`): a giant robot.</summary>
    public bool IsMiniBoss { get; set; }

    /// <summary>`m_PlayerClass.m_vecCustomModelOffset`; zero unsent.</summary>
    public (float X, float Y, float Z) CustomModelOffset { get; set; }

    /// <summary>`C_TFPlayer::GetRenderOrigin` of a player at a place, which adds a custom model's offset (`c_tf_player.cpp:10697-10706`).</summary>
    /// <param name="at">The place.</param>
    /// <returns>Where he is drawn.</returns>
    internal (float X, float Y, float Z) RenderOrigin((float X, float Y, float Z) at) => CustomModel is null
        ? at
        : (at.X + CustomModelOffset.X, at.Y + CustomModelOffset.Y, at.Z + CustomModelOffset.Z);

    /// <summary>A TF player's `m_bViewingCYOAPDA` (`DT_TFPlayer`, `c_tf_player.cpp:3834`).</summary>
    public bool ViewingCyoaPda { get; set; }

    /// <summary>Whether this is the game rules proxy, whose rules <see cref="ClientEntityList.GameRules"/> holds.</summary>
    public bool IsGameRules { get; internal set; }

    /// <summary>A player's networked predicted fields the weapons read (B862).</summary>
    public ref PlayerSent PlayerNetworked => ref _player;

    /// <summary>A player's button state (B862).</summary>
    public ref PlayerHeld PlayerLocal => ref _playerLocal;

    /// <summary>A viewmodel's `m_nViewModelIndex`: 0 the weapon's hand, 1 the off hand.</summary>
    public int ViewModelSlot { get; set; }

    /// <summary>A viewmodel's `m_hWeapon.Get()`'s index; null for none.</summary>
    public int? ViewModelWeapon { get; set; }

    /// <summary>A viewmodel's `m_hWeapon` as received, serial and all (B1070).</summary>
    public int? ViewModelWeaponHandle { get; set; }

    /// <summary>
    /// `C_BaseViewModel::DrawModel`'s `STUDIO_RENDER` tail (`c_baseviewmodel.cpp:364-369`): a drawn viewmodel's old parity
    /// catches up, so `UpdateAnimationParity` stops restarting it.
    /// </summary>
    public void ViewModelDrawn() => OldAnimationParity = AnimationParity;

    /// <summary>`m_flCycle` as the frame left it.</summary>
    public float CurrentCycle => Cycle[0];

    /// <summary>
    /// Whether the client class is `C_SpotlightEnd`, whose `ShouldInterpolate` is always true because it has no model
    /// (`c_spotlight_end.cpp:81-90`).
    /// </summary>
    public bool IsSpotlightEnd { get; internal set; }

    /// <summary>The scene a `C_SceneEntity` plays, set on creation; null for every other class.</summary>
    public ClientScene? Scene { get; internal set; }

    /// <summary>A `C_WeaponMedigun`'s sound half, set on creation; null for every other class.</summary>
    public ClientMedigun? Medigun { get; internal set; }

    /// <summary>A `CTFMinigun`'s sounds, set on creation; null for every other class (B1023).</summary>
    public ClientMinigun? Minigun { get; internal set; }

    /// <summary>A `CTFFlameThrower`'s sounds, set on creation; null for every other class (B1023).</summary>
    public ClientFlamethrower? Flamethrower { get; internal set; }

    /// <summary>A `CTFFlameManager`'s points and effect, set on creation; null for every other class (B1023).</summary>
    public ClientFlameManager? FlameManager { get; internal set; }

    /// <summary>A `CTFGasManager`'s points and effects, set by its first packet; null for every other class (B1396).</summary>
    public ClientGas? Gas { get; internal set; }

    /// <summary>A minigun's `m_bCritShot`.</summary>
    public bool CritShot { get; internal set; }

    /// <summary>A minigun's `m_bRageDraining`, which its holder's own `SharedAttack` alone keeps (`tf_weapon_minigun.cpp:239`).</summary>
    public bool FiresOnRage { get; set; }

    /// <summary>A flamethrower's `m_bCritFire`.</summary>
    public bool CritFire { get; internal set; }

    /// <summary>A flamethrower's `m_bHitTarget`, which the client writes too (`StopHitSound`).</summary>
    public bool HitTarget { get; internal set; }

    /// <summary>A flamethrower's `m_iActiveFlames` and `m_iDamagingFlames`, sent to its owner alone.</summary>
    public (int Active, int Damaging) Flames { get; internal set; }

    /// <summary>What a weapon gives off now and then in the local player's hands, set on creation; null for a class with no such think (B1073).</summary>
    public ClientWeaponSparks? Sparks { get; internal set; }

    /// <summary>The menu an Engineer's or a Spy's tool opens, set on creation; null for another (B1309).</summary>
    internal ClientBuilderTool? BuilderTool { get; set; }

    /// <summary>What a weapon makes on itself by what the server sends of it, set on creation; null for a class that makes nothing so (B1310).</summary>
    public ClientHeldEffects? Held { get; internal set; }

    /// <summary>A bow's `m_bArrowAlight`, which the local player's shot puts out (`tf_weapon_compound_bow.cpp:169`).</summary>
    public bool ArrowAlight { get; set; }

    /// <summary>A Cow Mangler's `m_iChargeEffect`, which the local player's charge raises (`tf_weapon_particle_cannon.cpp:239`).</summary>
    public int ChargeEffect { get; set; }

    /// <summary>A Cow Mangler's `m_bChargedShot`, which its holder's prediction alone sets and which names its muzzle flash.</summary>
    public bool ChargedShot { get; set; }

    /// <summary>
    /// A Cow Mangler's or a flare gun's `m_flChargeBeginTime`, in no prediction table (`tf_weapon_particle_cannon.cpp:42-43`,
    /// `tf_weapon_flaregun.cpp:34-35`), so no restore takes back what a command wrote: a command run again finds its charge begun. 0 for none.
    /// </summary>
    public float ChargeBegan { get; set; }

    /// <summary>
    /// A weapon's `m_hExtraWearable.Get()`'s index; null for none. Resolved with its serial by every update of the weapon, which is all that asks for it.
    /// </summary>
    public int? ExtraWearable { get; internal set; }

    /// <summary>
    /// A flamethrower's `m_bHasHalloweenSpell`: sent to its owner alone, and worked out for everyone's by <see cref="ClientEntityList.RecalculateHolidays"/>.
    /// </summary>
    public bool HalloweenFlame { get; internal set; }

    /// <summary>A player's `m_Shared.m_flRageMeter`, 0 to 100, sent to him alone.</summary>
    public float RageMeter { get; internal set; }

    /// <summary>A player's `m_Shared.m_bRageDraining`, sent to him alone.</summary>
    public bool RageDraining { get; internal set; }

    /// <summary>What a `C_ParticleSystem` starts and stops, set on creation; null for every other class (B986).</summary>
    public ClientParticleSystem? ParticleSystem { get; internal set; }

    /// <summary>A `C_LightGlow`'s overlay, set on creation; null for every other class (B988).</summary>
    public ClientLightGlow? LightGlow { get; internal set; }

    /// <summary>A `C_Func_Dust`'s motes, set on creation; null for every other class (B990).</summary>
    public ClientFuncDust? Dust { get; internal set; }

    /// <summary>What a `CClient_Precipitation` was made with, set on creation; null for every other class (B990).</summary>
    public ClientPrecipitation? Precipitation { get; internal set; }

    /// <summary>A `C_SmokeStack`'s smoke, set on creation; null for every other class (B990).</summary>
    public ClientSmokeStackEntity? SmokeStack { get; internal set; }

    /// <summary>A `C_SteamJet`'s steam, set on creation; null for every other class (B990).</summary>
    public ClientSteamJet? SteamJet { get; internal set; }

    /// <summary>A `C_VGuiScreen`'s, set on creation; null for every other class (B1315).</summary>
    public ClientVguiScreen? Screen { get; internal set; }

    /// <summary>A `C_PointWorldText`'s text, set on creation; null for every other class (B1201).</summary>
    public ClientWorldText? WorldText { get; internal set; }

    /// <summary>
    /// Whether a view is handed its text: there, and no `EF_NODRAW`, which is all its `ShouldDraw` asks (`c_point_worldtext.cpp:626-629`), so
    /// `kRenderNone` does not hide it. A blend of 0 does, and `kRenderEnvironmental`, which is in no list a view draws (`c_baseentity.cpp:5661-5701`).
    /// *Not carried*: a render effect that blinks it, and that a `kRenderNone` one is drawn unsorted among what is opaque (`:5663-5665`).
    /// </summary>
    public bool ShowsText => WorldText is not null && !IsDormant && (Effects & NoDrawEffect) == 0 &&
        (RenderMode == RenderModes.Normal || (RenderMode != RenderModes.Environmental && RenderAlpha != 0));

    /// <summary>A `C_FuncSmokeVolume`'s puffs, set on creation; null for every other class (B990).</summary>
    public ClientSmokeVolume? SmokeVolume { get; internal set; }

    /// <summary>A `C_EnvWind`'s wind, set on creation; null for every other class (B990).</summary>
    public ClientWind? Wind { get; internal set; }

    /// <summary>A `CSniperDot`'s own fields, set on creation; null for every other class (B989).</summary>
    public ClientSniperDot? SniperDot { get; internal set; }

    /// <summary>`C_BaseFlex::m_SceneEvents`: each scene event started on this actor, by scene and event.</summary>
    internal List<(ClientScene Scene, int Event)> SceneEvents { get; } = [];

    /// <summary>The TF2 projectile base the client class descends from, set on creation.</summary>
    public ProjectileKind Projectile { get; internal set; }

    /// <summary>`m_vInitialVelocity`, received from <see cref="ProjectileKinds.VelocityTable"/>.</summary>
    internal float[] InitialVelocity { get; } = new float[3];

    /// <summary>`m_iv_vecOrigin`, which `EstimateAbsVelocity` differentiates (`c_baseentity.cpp:5863`).</summary>
    internal InterpolatedVar OriginWatcher { get; } = new(3);

    /// <summary>`m_vecVelocity`, which only the local player receives (`c_baseplayer.cpp:242-244`); zero for the rest.</summary>
    internal float[] Velocity { get; } = new float[3];

    /// <summary>`GetAbsVelocity` and `SetAbsVelocity` of an entity with no move parent: his `m_vecVelocity`.</summary>
    public System.Numerics.Vector3 AbsVelocity
    {
        get => new(Velocity[0], Velocity[1], Velocity[2]);
        set => (Velocity[0], Velocity[1], Velocity[2]) = (value.X, value.Y, value.Z);
    }

    /// <summary>`GetPredictable()`: set by `InitPredictable` from `CheckInitPredictable` (`c_baseentity.cpp:2674-2713`).</summary>
    internal bool Predictable { get; set; }

    /// <summary>
    /// `GetPredictionEligible()` (`c_baseentity.cpp:2686`), for the two that become eligible in their own `OnDataChanged`:
    /// the local player (`c_baseplayer.cpp:1017-1020`) and a view model (`c_baseviewmodel.cpp:484`). A TF weapon is
    /// eligible from its constructor (`tf_weaponbase.cpp:289`), which <see cref="IsTfWeapon"/> already says.
    /// </summary>
    internal bool PredictionEligible { get; set; }

    /// <summary>
    /// `m_nSimulationTick` (`c_baseentity.cpp:943`): the tick his `PhysicsSimulate` last ran at, so he runs at most once a
    /// tick (`c_baseplayer.cpp:2351-2355`); `RunSimulation` resets it only on predictables (`prediction.cpp:1213-1220`).
    /// </summary>
    internal int SimulationTick { get; set; } = -1;

    /// <summary>`GetFinalPredictedTime()` (`c_baseplayer.cpp:2636-2639`); null until prediction has run a command.</summary>
    internal float? FinalPredictedTime { get; set; }

    /// <summary>
    /// The class's own `m_flSpawnTime`, `Spawn`'s curtime, for a rocket or a base projectile (`tf_weaponbase_rocket.cpp:144`,
    /// `tf_projectile_base.cpp:102`); a pipebomb's `m_flCreationTime`, its creating `OnDataChanged`'s curtime
    /// (`tf_weapon_grenade_pipebomb.cpp:246`), null until then.
    /// </summary>
    public float? ProjectileSpawnTime { get; internal set; }

    /// <summary>What the projectile's tables send that its trail is chosen by (B1025).</summary>
    public ProjectileSent Shot { get; internal set; }

    /// <summary>What it keeps of its model's own effects (B1026).</summary>
    internal ModelEffectsState ModelEffects { get; set; }

    /// <summary>
    /// The attachments an effect its class or its model started on it follows, one-based, empty for one at its origin; null for no such effect. Where they are is kept,
    /// as a projectile's place is, for the particles that outlive it and for a seek (B1026).
    /// </summary>
    public IReadOnlyList<int>? EffectPoints { get; internal set; }

    /// <summary>The particles its class started on it; null for no projectile (B1025).</summary>
    internal ProjectileTrails? Trails { get; set; }

    /// <summary>An Engineer building's smoke and fire; null for anything else (B1043).</summary>
    public ClientBuilding? Building { get; internal set; }

    /// <summary>A dispenser's beams; null for anything else (B1308).</summary>
    public ClientDispenser? Dispenser { get; internal set; }

    /// <summary>What a Halloween boss's class adds; null for anything else (B1343).</summary>
    public ClientBoss? Boss { get; internal set; }

    /// <summary>A Halloween boss's portal; null for anything else (B1399).</summary>
    public ClientVortex? Vortex { get; internal set; }

    /// <summary>A duck that fell from someone; null for anything else (B1400).</summary>
    public ClientDuck? Duck { get; internal set; }

    /// <summary>A Halloween gift; null for anything else (B1400).</summary>
    public ClientGift? Gift { get; internal set; }

    /// <summary>A Halloween soul on its way; null for anything else (B1395).</summary>
    public ClientSoul? Soul { get; internal set; }

    /// <summary>`WorldSpaceCenter()` of one whose box is never turned, as a player's and a NextBot's.</summary>
    internal System.Numerics.Vector3 Center
    {
        get
        {
            (float x, float y, float z) = AbsOrigin;
            System.Numerics.Vector3 at = new(x, y, z);
            return Collision is { } box
                ? at + (new System.Numerics.Vector3(box.Mins.X + box.Maxs.X, box.Mins.Y + box.Maxs.Y, box.Mins.Z + box.Maxs.Z) * 0.5f)
                : at;
        }
    }

    /// <summary>A robot destruction robot's fire; null for anything else (B1348).</summary>
    public ClientRobot? Robot { get; internal set; }

    /// <summary>`m_bAnimatedEveryTick` and `m_bSimulatedEveryTick`, which a locally recorded demo's interpolation asks (<see cref="ClientEntityList.InterpolationOf"/>, B861).</summary>
    internal bool AnimatedEveryTick { get; set; }

    /// <inheritdoc cref="AnimatedEveryTick"/>
    internal bool SimulatedEveryTick { get; set; }

    /// <summary>A dropped medigun's draining; null for anything but a weapon on the ground (B1379).</summary>
    public ClientDroppedWeapon? Dropped { get; internal set; }

    /// <summary>The robot destruction logic's last beeps; null for anything else (B1348).</summary>
    public ClientRobotLogic? RobotLogic { get; internal set; }

    /// <summary>The Pass Time logic's beams; null for anything else (B1349).</summary>
    public ClientPasstimeLogic? PasstimeLogic { get; internal set; }

    /// <summary>Whether it is the `C_CaptureFlagReturnIcon` over a dropped flag, its owner; it draws whatever its effects say (`entity_capture_flag.h:165`, B1351).</summary>
    public bool IsFlagReturnIcon { get; internal set; }

    /// <summary>`m_hCarrier` of Pass Time's ball, a handle; null for anything else.</summary>
    internal int? BallCarrier { get; set; }

    /// <summary>A sentry gun's laser and shield; null for anything else (B1310).</summary>
    public ClientSentry? Sentry { get; internal set; }

    /// <summary>
    /// A sentry gun's, dispenser's or teleporter's `m_hBuilder`, resolved: a sentry's `GetOwner()`, and whose attack2 may pick it
    /// up (B947).
    /// </summary>
    public int? Builder { get; internal set; }

    /// <summary>A projectile's `m_hLauncher`; a pipebomb's sticky launcher lists it (`tf_weapon_grenade_pipebomb.cpp:249-254`).</summary>
    public int? Launcher { get; internal set; }

    /// <summary>A sticky launcher's `m_iPipebombCount`: the server's count of its bombs, sent to its owner and not predicted.</summary>
    public int PipebombCount { get; set; }

    /// <summary>
    /// Where and when the client made it, stamped as its creating `OnDataChanged( DATA_UPDATE_CREATED )` runs, which is where
    /// `C_TFBaseRocket` starts its trail (`tf_weaponbase_rocket.cpp`, `CreateTrails`); null until then.
    /// </summary>
    public (float CurTime, float X, float Y, float Z)? Created { get; internal set; }

    /// <summary>
    /// Whether the class's `DrawModel` returns 0 at <paramref name="curtime"/>: a rocket's first 0.2 s
    /// (`tf_weaponbase_rocket.cpp:237-244`), a base projectile's first 0.1 s (`tf_projectile_base.cpp:292-299`, whose comment
    /// says 0.2), a pipebomb's first 0.1 s against a double (`tf_weapon_grenade_pipebomb.cpp:379-385`).
    /// </summary>
    /// <param name="curtime">The drawn frame's `gpGlobals->curtime`.</param>
    /// <returns>Whether nothing is drawn.</returns>
    public bool HidesItsModel(float curtime) => (Projectile, ProjectileSpawnTime) switch
    {
        (ProjectileKind.Rocket, { } spawn) => curtime - spawn < 0.2f,
        (ProjectileKind.BaseProjectile, { } spawn) => curtime - spawn < 0.1f,
        (ProjectileKind.Pipebomb, { } created) => curtime < created + 0.1,
        _ => false,
    };

    /// <summary>`EF_NODRAW` (`const.h`).</summary>
    public const int NoDrawEffect = 0x020;

    /// <summary>`m_nRenderMode`; `SetRenderMode` only stores it (`c_baseentity.cpp:5651-5654`).</summary>
    public int RenderMode { get; set; }

    /// <summary>`m_clrRender->a`; opaque until one is received.</summary>
    public byte RenderAlpha { get; set; } = 255;

    /// <summary>`m_fEffects`, written through <see cref="ClientEntityList.SetEffects"/>.</summary>
    public int Effects { get; internal set; }

    /// <summary>`m_bDormant`: true from the constructor (`c_baseentity.cpp:996`) until `SHOULDTRANSMIT_START`.</summary>
    public bool IsDormant { get; internal set; } = true;

    /// <summary>`IsVisible()`: `m_hRender != INVALID_CLIENT_RENDER_HANDLE`, which `UpdateVisibility` sets (`:1422-1431`).</summary>
    public bool HasRenderHandle { get; internal set; }

    /// <summary>
    /// Whether a view is handed it: `IsVisible()`, and above the engine a weapon that lacks nothing for it but the model the demo never
    /// indexed (<see cref="UnindexedWorldModel"/>, B957).
    /// </summary>
    internal bool IsHandedToAView =>
        HasRenderHandle || (UnindexedWorldModel is not null && !IsDormant && DrawsWithAModel);

    /// <summary>`m_bOldShouldDraw`, kept by `PreDataUpdate` (`:2199`).</summary>
    internal bool OldShouldDraw { get; set; }

    /// <summary>
    /// `ShouldDraw()` (`:1437-1451`): not `kRenderNone`, a model, no `EF_NODRAW`, not the world. The model is the one
    /// `SetModelPointer` took, not the wire's index. A rope's own asks for `ROPE_SIMULATE` and nothing else (`c_rope.cpp:1475-1484`; B1104).
    /// </summary>
    public bool ShouldDraw => RopeFlags is { } rope ? (rope & SimulatesRope) != 0 : !string.IsNullOrEmpty(LoadedModelPath) && DrawsWithAModel && !ForAnother;

    /// <summary>A gift of Halloween's that is not the local player's, whom alone it is drawn to (`CHalloweenGiftPickup::ShouldDraw`, `entity_halloween_pickup.cpp:743-750`, B1400).</summary>
    internal bool ForAnother { get; set; }

    /// <summary>A rope's `m_RopeFlags`; null for anything else.</summary>
    internal int? RopeFlags { get; set; }

    /// <summary>`ROPE_SIMULATE` (`rope_shared.h`).</summary>
    private const int SimulatesRope = 1 << 3;

    /// <summary>`ShouldDraw()`'s other three terms.</summary>
    private bool DrawsWithAModel => RenderMode != RenderModes.None && (Effects & NoDrawEffect) == 0 && Index != 0;

    /// <summary>
    /// `m_hNetworkMoveParent.Get()`: the slot <see cref="NetworkMoveParent"/>'s handle resolves to, serial checked, or null
    /// for none, as the receive resolves it against the entity table.
    /// </summary>
    public int? ResolvedMoveParent { get; set; }

    /// <summary>`m_pMoveParent`: the entity `HierarchySetParent` linked this one under (`:2385-2408`).</summary>
    public ClientEntity? MoveParent { get; internal set; }

    /// <summary>`GetRootMoveParent()`: the topmost of its parents, or itself (`c_baseentity.cpp`); a chain that loops ends.</summary>
    internal ClientEntity RootMoveParent
    {
        get
        {
            ClientEntity root = this;

            for (int parents = 0; parents < MaximumParents && root.MoveParent is { } above; parents++)
            {
                root = above;
            }

            return root;
        }
    }

    /// <summary>`EF_BONEMERGE` (`const.h`).</summary>
    internal const int BoneMergeEffect = 0x001;

    /// <summary>
    /// True while <see cref="EntityToWorld"/> walks this entity's parents: the clear `EFL_DIRTY_ABSTRANSFORM`. Written on a
    /// read, so it holds only while one thread walks an entity at a time. Each host has its own entities (the walk and
    /// recorder hosts too, through `StateCopy`), and its three readers through `LocalEyeAngles` run on the thread that
    /// drives that host: the fog and the anim state inside its frame, and `Placed`, whose only callers
    /// (`DemoHost.PlayersInto`, from `DemoMoments`) run on the frame thread; the walk behind playback binds no playback, so it
    /// never reaches `Placed`.
    /// </summary>
    private bool _calculatingAbsolute;

    /// <summary>
    /// `CalcAbsolutePosition` (`c_baseentity.cpp:4350-4427`) for the rotation: `m_rgflCoordinateFrame`'s 3×3 into
    /// <paramref name="frame"/> and `m_angAbsRotation` returned. No parent: `AngleMatrix( GetLocalAngles() )` and the angles
    /// through `NormalizeAngles`. `EF_BONEMERGE`: `MoveToAimEnt` (`:4294-4301`), the parent's abs angles, through
    /// `SetAbsAngles`. Otherwise `ConcatTransforms( GetParentToWorldTransform(), AngleMatrix( GetLocalAngles() ) )`, and the
    /// parent's abs angles copied when the local angles are zero and no attachment is named, else `MatrixAngles`.
    /// </summary>
    /// <param name="frame">Twelve floats, written; the translation column is not carried and stays zero.</param>
    /// <returns>The absolute angles.</returns>
    /// <remarks>
    /// `GetParentToWorldTransform` (`:4320-4343`) reads an attachment through `GetAttachment`, which needs the parent's
    /// bones. A brush's is kept each frame (<see cref="AttachmentFrame"/>, B942); any other entity's is not asked for here, so
    /// it takes the function's own fall-through to the parent's `EntityToWorldTransform()` (B936). The origin is not carried because no reader of this needs it. `MoveToAimEnt` reads `GetAimEntOrigin`, whose
    /// base gives the parent's abs angles; `C_BaseAnimating`'s override (`c_baseanimating.cpp:5986-6000`) gives
    /// `GetRenderAngles` under `EF_BONEMERGE_FASTCULL` and the bone-merge cache's follow bone otherwise, and is not
    /// ported (B936, open).
    ///
    /// A parent chain that loops (a crafted demo; `HierarchySetParent` refuses nothing) ends where the engine's does:
    /// `EFL_DIRTY_ABSTRANSFORM` is cleared before the recursion (`:4374`), so re-entering an entity returns at once with
    /// its stale frame (`:4360-4365`). The host keeps no frame, so a re-entered entity answers as unparented.
    /// </remarks>
    internal (float Pitch, float Yaw, float Roll) EntityToWorld(Span<float> frame)
    {
        if (MoveParent is not { } parent || _calculatingAbsolute)
        {
            ValveMatrix.AngleMatrix(Angles[0], Angles[1], Angles[2], frame);
            return (Normalized(Angles[0]), Normalized(Angles[1]), Normalized(Angles[2]));
        }

        Span<float> parentFrame = stackalloc float[ValveMatrix.Length];
        (float Pitch, float Yaw, float Roll) parentAngles;
        _calculatingAbsolute = true;
        try
        {
            parentAngles = parent.EntityToWorld(parentFrame);
        }
        finally
        {
            _calculatingAbsolute = false;
        }

        if ((Effects & BoneMergeEffect) != 0)
        {
            ValveMatrix.AngleMatrix(parentAngles.Pitch, parentAngles.Yaw, parentAngles.Roll, frame);
            return parentAngles;
        }

        Span<float> local = stackalloc float[ValveMatrix.Length];
        ValveMatrix.AngleMatrix(Angles[0], Angles[1], Angles[2], local);
        AttachmentFrame?.CopyTo(parentFrame);
        ValveMatrix.ConcatTransforms(parentFrame, local, frame);
        (frame[3], frame[7], frame[11]) = (0f, 0f, 0f);
        return Angles[0] == 0f && Angles[1] == 0f && Angles[2] == 0f && ParentAttachment == 0
            ? parentAngles
            : ValveMatrix.MatrixAngles(frame);
    }

    /// <summary>How many parents <see cref="AbsOrigin"/> walks before a chain is taken for a loop.</summary>
    private const int MaximumParents = 32;

    /// <summary>
    /// `GetAbsOrigin()`: `CalcAbsolutePosition` (`c_baseentity.cpp:4350-4427`) for the place, beside
    /// <see cref="EntityToWorld"/>'s rotation and with its two limits: an attachment is a brush's alone
    /// (<see cref="AttachmentFrame"/>), and a looping chain ends.
    /// </summary>
    public (float X, float Y, float Z) AbsOrigin => AbsOriginWithin(MaximumParents);

    /// <summary><see cref="AbsOrigin"/> as a vector.</summary>
    internal System.Numerics.Vector3 AbsPlace
    {
        get
        {
            (float x, float y, float z) = AbsOrigin;

            return new System.Numerics.Vector3(x, y, z);
        }
    }

    /// <summary>`GetAbsAngles()`, as <see cref="EntityToWorld"/> answers it.</summary>
    public (float Pitch, float Yaw, float Roll) AbsAngles => MoveParent is null
        ? (Normalized(Angles[0]), Normalized(Angles[1]), Normalized(Angles[2]))
        : EntityToWorld(stackalloc float[ValveMatrix.Length]);

    private (float X, float Y, float Z) AbsOriginWithin(int parents)
    {
        if (MoveParent is not { } parent || parents == 0)
        {
            return LocalOrigin;
        }

        (float x, float y, float z) = parent.AbsOriginWithin(parents - 1);
        if ((Effects & BoneMergeEffect) != 0)
        {
            return (x, y, z);
        }

        Span<float> frame = stackalloc float[ValveMatrix.Length];
        if (AttachmentFrame is { } attachment)
        {
            attachment.CopyTo(frame);
            (x, y, z) = (frame[3], frame[7], frame[11]);
        }
        else
        {
            parent.EntityToWorld(frame);
        }

        return (
            x + (frame[0] * Origin[0]) + (frame[1] * Origin[1]) + (frame[2] * Origin[2]),
            y + (frame[4] * Origin[0]) + (frame[5] * Origin[1]) + (frame[6] * Origin[2]),
            z + (frame[8] * Origin[0]) + (frame[9] * Origin[1]) + (frame[10] * Origin[2]));
    }

    /// <summary>`NormalizeAngles` (`cdll_util.cpp:181-197`): one step of 360 toward −180 to 180, in double.</summary>
    private static float Normalized(float angle)
    {
        if (angle > 180.0)
        {
            return (float)(angle - 360.0);
        }

        return angle < -180.0 ? (float)(angle + 360.0) : angle;
    }

    /// <summary>The move children, `FirstMoveChild` then each `NextMovePeer`.</summary>
    internal List<ClientEntity> MoveChildren { get; } = [];

    /// <summary>Whether the entity is on `g_InterpolationList` (`m_InterpolationListEntry != 0xFFFF`).</summary>
    public bool IsOnInterpolationList { get; internal set; }

    /// <summary>Whether the entity is on `g_TeleportList`.</summary>
    public bool IsOnTeleportList { get; internal set; }

    /// <summary>Whether the entity holds a `m_ClientSideAnimationListHandle` (`g_ClientSideAnimationList`).</summary>
    internal bool IsOnClientSideAnimationList { get; set; }

    /// <summary>`m_VarMap.m_Entries`.</summary>
    internal List<VarMapEntry> Vars { get; } = [];

    /// <summary>A layer's floats: `m_nSequence`, `m_flCycle`, `m_flPrevCycle`, `m_flWeight`, `m_nOrder`.</summary>
    /// <remarks>The one layout: <see cref="InterpolatedVar"/>'s layer clamp reads it, so every layer history uses it.</remarks>
    public const int LayerSequence = 0;

    /// <summary>`m_flCycle`'s position in a layer.</summary>
    public const int LayerCycle = 1;

    /// <summary>`m_flPrevCycle`'s position in a layer.</summary>
    public const int LayerPrevCycle = 2;

    /// <summary>`m_flWeight`'s position in a layer.</summary>
    public const int LayerWeight = 3;

    /// <summary>`m_nOrder`'s position in a layer.</summary>
    public const int LayerOrder = 4;

    /// <summary>The floats in a layer.</summary>
    public const int LayerFields = 5;

    /// <summary>
    /// `C_AnimationLayer`'s `Lerp`, `LoopingLerp` and their hermites (`client/animationlayer.h:111-170`): the sequence, the
    /// prev cycle and the order from the newer entry, the cycle on the curve, the weight linear.
    /// </summary>
    public static ReadOnlySpan<LatchedComponent> LayerKinds => LayerKindArray;

    internal static readonly LatchedComponent[] LayerKindArray =
        [LatchedComponent.Newer, LatchedComponent.Curve, LatchedComponent.Newer, LatchedComponent.Linear, LatchedComponent.Newer];

    /// <summary>
    /// `m_AnimOverlay` with `m_iv_AnimOverlay`, element by element: each entry's data is the live `C_AnimationLayer` and its
    /// watcher that element's `CInterpolatedVar&lt; C_AnimationLayer &gt;` (`c_baseanimatingoverlay.cpp:67-111`). Empty for
    /// an entity whose class sends no `overlay_vars`, a player among them (`tf_player.cpp:774`).
    /// </summary>
    internal List<VarMapEntry> Layers { get; } = [];

    /// <summary>`m_VarMap.m_lastInterpolationTime`.</summary>
    internal float LastInterpolationTime { get; set; }

    internal float[] OldOrigin { get; } = new float[3];

    internal float[] OldAngles { get; } = new float[3];

    internal float OldSimulationTime { get; set; }

    internal float OldAnimTime { get; set; }

    /// <summary>
    /// `m_EntClientFlags &amp; ENTCLIENTFLAG_ALWAYS_INTERPOLATE`, which only `C_BaseViewModel`'s constructor sets
    /// (`baseviewmodel_shared.cpp:44`).
    /// </summary>
    internal bool AlwaysInterpolate { get; set; }

    /// <summary>`m_DataChangeEventRef` is set: an event is queued and `OnPreDataChanged` has run this frame.</summary>
    internal bool DataChangeEventQueued { get; set; }

    /// <summary>The queued event's `m_UpdateType` is `DATA_UPDATE_CREATED`, which overrides a change (`cdll_client_int.cpp:2028-2030`).</summary>
    internal bool DataChangeEventCreated { get; set; }

    internal int OldMoveParent { get; set; } = NoParent;

    internal int OldParentAttachment { get; set; }

    internal byte OldInterpolationFrame { get; set; }

    /// <summary>`Teleported()` (`:2962-2970`): the move parent or its attachment changed.</summary>
    public bool Teleported => OldMoveParent != NetworkMoveParent || OldParentAttachment != ParentAttachment;

    /// <summary>`IsNoInterpolationFrame()` (`c_baseentity.h:2164-2167`).</summary>
    public bool IsNoInterpolationFrame => OldInterpolationFrame != InterpolationFrame;

    /// <summary>The interpolation history of a registered variable, for a test or a snapshot.</summary>
    /// <param name="data">The variable's live array, <see cref="Origin"/> or <see cref="Angles"/>.</param>
    /// <returns>
    /// The watcher, registered or not for an animating entity's own arrays (its cycle, poses and controllers), or null for
    /// any other array not registered.
    /// </returns>
    internal InterpolatedVar? WatcherOf(float[] data)
    {
        foreach (VarMapEntry entry in Vars)
        {
            if (ReferenceEquals(entry.Data, data))
            {
                return entry.Watcher;
            }
        }

        // An animating member stays the entity's while unregistered (`m_iv_flCycle` and the rest).
        if (ReferenceEquals(data, Cycle))
        {
            return _cycle;
        }

        if (ReferenceEquals(data, PoseParameters))
        {
            return _poseParameters;
        }

        return ReferenceEquals(data, EncodedControllers) ? _encodedControllers : null;
    }

    /// <summary>`SLOT_ORIGINALDATA`, saved as a packet ends (`c_baseentity.cpp:4675`); null before one.</summary>
    internal PredictedSlot? OriginalPredicted { get; set; }

    /// <summary>
    /// `m_pIntermediateData` (`c_baseentity.h:109`): `MULTIPLAYER_BACKUP` slots, slot `i − 1` filled by the `i`th command a
    /// frame predicts (`StorePredictionResults`, `prediction.cpp:1646`), so counted from the acknowledgement that frame
    /// predicted from, and holding whatever last filled it. Each keeps the copied fields, both origins and the velocity
    /// (`c_baseentity.cpp:498`, `:519`, `:523`). Null until `InitPredictable` fills
    /// them; an entity made predictable without it restores the original from one. These are the buffers; a slot reaches
    /// one through <see cref="_slotBuffers"/>. **Only a predicted entity has them**, as `InitPredictable` allocates them and
    /// `ShutdownPredictable` frees them (`c_baseentity.cpp:4569`, `:4553`): made for every entity they were 40 KB each in
    /// every snapshot, 351 MB on f12 (B968).
    /// </summary>
    private PredictedSlot?[]? _predictedFrames;

    private PredictedSlot?[] AllocatedFrames => _predictedFrames ??= new PredictedSlot?[CommandBuffer.MultiplayerBackup];

    /// <summary>
    /// Which buffer each slot points at: `m_pIntermediateData` is an array of pointers that the shift moves
    /// (`c_baseentity.cpp:5227-5256`), so two slots can share one buffer. Each its own at `AllocateIntermediateData`.
    /// </summary>
    private readonly int[] _slotBuffers = [.. System.Linq.Enumerable.Range(0, CommandBuffer.MultiplayerBackup)];

    /// <summary>The fields prediction copies, as they are now.</summary>
    internal PredictedFields SavePredicted() =>
        new(Sequence, AnimationParity, PlaybackRate, AnimTime, _weapon, _weaponLocal, _player, _playerLocal, NewSequenceParity, ResetEventsParity, MuzzleFlashParity, Cycle[0]);

    /// <summary>
    /// `RestoreData` of one part of <paramref name="from"/> (`predictioncopy.cpp:1050-1056`): a view model's, a TF weapon's
    /// or a player's fields, by what this entity is.
    /// </summary>
    private void RestoreFields(PredictedFields from, PredictionCopy part)
    {
        bool networked = part != PredictionCopy.NonNetworkedOnly;
        bool local = part != PredictionCopy.NetworkedOnly;
        if (IsViewModel)
        {
            if (networked)
            {
                Sequence = from.Sequence;
                AnimationParity = from.AnimationParity;
                PlaybackRate = from.PlaybackRate;
            }

            if (local)
            {
                AnimTime = from.AnimTime;
            }
        }

        // `C_BaseAnimating`'s copied fields, in its send table, for both (`c_baseanimating.cpp`, `BEGIN_PREDICTION_DATA`).
        if ((IsViewModel || IsTfWeapon) && networked)
        {
            NewSequenceParity = from.NewSequenceParity;
            ResetEventsParity = from.ResetEventsParity;
            MuzzleFlashParity = from.MuzzleFlashParity;
        }

        if (IsTfWeapon)
        {
            if (networked)
            {
                Sequence = from.Sequence;
                PlaybackRate = from.PlaybackRate;
                Cycle[0] = from.Cycle;
            }

            _weapon = networked ? from.Weapon : _weapon;
            _weaponLocal = local ? from.WeaponLocal : _weaponLocal;
        }

        if (IsPlayer)
        {
            // The condition list's boost is in no prediction table, so no restore moves it (`tf_player_shared.cpp:445-481`).
            bool boosted = _player.Conditions.Has(PlayerConditions.CritBoosted);
            _player = networked ? from.Player : _player;
            _player.Conditions = _player.Conditions.With(PlayerConditions.CritBoosted, boosted);
            _playerLocal = local ? from.PlayerLocal : _playerLocal;
        }
    }

    /// <summary>
    /// A player's `m_nTickBase` (`DEFINE_PRED_FIELD`, `c_baseplayer.cpp:403`; B949): the packet's until prediction runs a
    /// command, then one past the tick it ran at, or at it when it ran paused (`prediction.cpp:975-978`).
    /// </summary>
    public int TickBase { get; set; }

    /// <summary>`SaveData( PC_EVERYTHING )`: everything a slot holds, as it is now.</summary>
    internal PredictedSlot SavePredictedSlot() =>
        new(
            SavePredicted(),
            (Origin[0], Origin[1], Origin[2]),
            (NetworkOrigin[0], NetworkOrigin[1], NetworkOrigin[2]),
            (Velocity[0], Velocity[1], Velocity[2]),
            (Angles[0], Angles[1], Angles[2]),
            (NetworkAngles[0], NetworkAngles[1], NetworkAngles[2]),
            TickBase,
            GroundEntity);

    /// <summary>
    /// `RestoreData` of one part of <paramref name="from"/> (`predictioncopy.cpp:1050-1056`): its copied fields, its networked
    /// origin, angles and velocity (`FTYPEDESC_INSENDTABLE`) for a networked part, its origin and rotation for a
    /// non-networked one.
    /// </summary>
    internal void RestorePredicted(PredictedSlot from, PredictionCopy part)
    {
        RestoreFields(from.Fields, part);
        if (part != PredictionCopy.NonNetworkedOnly)
        {
            (NetworkOrigin[0], NetworkOrigin[1], NetworkOrigin[2]) = from.NetworkOrigin;
            (NetworkAngles[0], NetworkAngles[1], NetworkAngles[2]) = from.NetworkAngles;
            (Velocity[0], Velocity[1], Velocity[2]) = from.Velocity;
            TickBase = from.TickBase;
            GroundEntity = from.GroundEntity;
        }

        if (part != PredictionCopy.NetworkedOnly)
        {
            (Origin[0], Origin[1], Origin[2]) = from.Origin;
            (Angles[0], Angles[1], Angles[2]) = from.Angles;
        }

        ShowPlayerSent();
    }

    /// <summary>`SaveData( i, PC_EVERYTHING )` (`StorePredictionResults`, `prediction.cpp:1646`): slot <paramref name="slot"/> now.</summary>
    internal void StorePredicted(int slot) => AllocatedFrames[_slotBuffers[slot % CommandBuffer.MultiplayerBackup]] = SavePredictedSlot();

    /// <summary>`GetPredictedFrame` (`c_baseentity.cpp:5262-5272`): the slot at <paramref name="slot"/> modulo the backup.</summary>
    internal PredictedSlot? PredictedFrame(int slot) => _predictedFrames?[_slotBuffers[slot % CommandBuffer.MultiplayerBackup]];

    /// <summary>
    /// `C_BaseEntity::PostNetworkDataReceived`'s compare (`c_baseentity.cpp:4666-4717`) of the copied fields, his motion apart: a
    /// player's and a TF weapon's networked predicted ones, each within its own tolerance, and a weapon's or a view model's
    /// `m_nMuzzleFlashParity`.
    /// </summary>
    /// <param name="acknowledged">The newest acknowledged command's slot.</param>
    /// <returns>Whether what the packet left is what that command was predicted to leave; true for any other entity.</returns>
    internal bool FieldsAgree(int acknowledged)
    {
        if (PredictedFrame(acknowledged)?.Fields is not { } told)
        {
            return true;
        }

        return IsPlayer
            ? told.Player.Agrees(_player)
            : (!IsTfWeapon && !IsViewModel) ||
              (told.MuzzleFlashParity == MuzzleFlashParity && (!IsTfWeapon || told.Weapon.Agrees(_weapon, ClassName)));
    }

    /// <summary>
    /// `InitPredictable`'s copy (`c_baseentity.cpp:4561-4585`): the original saved, then copied into every slot, "so we
    /// don't get an error saying we mispredicted any values which are still at their initial values".
    /// </summary>
    internal void InitPredicted()
    {
        PredictedSlot initial = SavePredictedSlot();
        OriginalPredicted = initial;
        ResetSlotBuffers();
        System.Array.Fill(AllocatedFrames, initial);
    }

    /// <summary>
    /// `ShiftIntermediateDataForward( slots_to_remove, number_of_commands_run )` (`c_baseentity.cpp:5227-5256`), its three
    /// loops as written: the first slots' pointers saved, the rest moved forward, the saved put after them. A negative
    /// <paramref name="remove"/>, from an acknowledgement that went back, saves nothing and copies each pointer up one, so
    /// the slots it passes share slot 0's buffer. A slot past the array, which the engine would write outside it, is not.
    /// </summary>
    internal void ShiftPredicted(int remove, int run)
    {
        System.Span<int> saved = stackalloc int[System.Math.Max(0, remove)];
        int i = 0;
        for (; i < remove; i++)
        {
            saved[i] = _slotBuffers[i];
        }

        for (; i < run; i++)
        {
            if (i - remove < _slotBuffers.Length)
            {
                _slotBuffers[i - remove] = _slotBuffers[i];
            }
        }

        for (i = 0; i < remove; i++)
        {
            _slotBuffers[run - remove + i] = saved[i];
        }
    }

    /// <summary>`DestroyIntermediateData` (`c_baseentity.cpp:4547-4556`): every slot, the original too.</summary>
    internal void DestroyPredicted()
    {
        ResetSlotBuffers();
        _predictedFrames = null;
        OriginalPredicted = null;
    }

    private void ResetSlotBuffers()
    {
        for (int slot = 0; slot < _slotBuffers.Length; slot++)
        {
            _slotBuffers[slot] = slot;
        }
    }

    /// <summary>`MoveToLastReceivedPosition` (`:3020-3027`).</summary>
    internal void MoveToLastReceivedPosition(bool force)
    {
        if (force || !IsRagdollRenderFx)
        {
            NetworkOrigin.CopyTo(Origin, 0);
            NetworkAngles.CopyTo(Angles, 0);
        }
    }
}

/// <summary>`VarMapEntry_t` (`c_baseentity.h`): a watcher, the live data it writes, its latch type and its arming flag.</summary>
/// <param name="watcher">The history.</param>
/// <param name="data">`m_pValue`.</param>
/// <param name="type">`LATCH_*` flags.</param>
internal sealed class VarMapEntry(InterpolatedVar watcher, float[] data, int type)
{
    public InterpolatedVar Watcher { get; } = watcher;

    public float[] Data { get; } = data;

    public int Type { get; } = type;

    /// <summary>How each float blends: empty for a float or vector, a struct's own `Lerp` for a layer.</summary>
    public ReadOnlyMemory<LatchedComponent> Kinds { get; init; }

    /// <summary>`m_bNeedsToInterpolate`, true when added (`c_baseentity.cpp:6404`).</summary>
    public bool NeedsToInterpolate { get; set; } = true;

    /// <summary>
    /// The data's part of `SLOT_ORIGINALDATA`, saved for a predictable when a packet ends (`SaveData`, `c_baseentity.cpp:4675`);
    /// null until then.
    /// </summary>
    public float[]? Original { get; set; }
}
