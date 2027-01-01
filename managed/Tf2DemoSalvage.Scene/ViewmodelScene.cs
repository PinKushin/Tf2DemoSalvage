using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What the first-person view contains at one tick.</summary>
/// <param name="Props">The models to draw, the arms first.</param>
/// <param name="Changed">
/// Whether the weapon or its sequence differs from the last tick asked about, so a caller can log
/// once per weapon rather than once per frame.
/// </param>
/// <remarks>
/// **Empty means draw nothing, and that is a state rather than a failure.** First person is off, the
/// demo has no camera, or the followed player is holding nothing — each leaves the pass with no
/// props, and the caller drops its camera to say so.
/// </remarks>
public readonly record struct ViewmodelSceneResult(
    IReadOnlyList<SceneProp> Props,
    bool Changed);

/// <summary>Where a player's two viewmodels come from.</summary>
/// <remarks>An interface so a fake answers in two lines (D54).</remarks>
public interface IViewmodelSource
{
    /// <summary>The model in a player's main hand this frame, or null when they carry none.</summary>
    /// <param name="player">The player whose view is being shown.</param>
    /// <returns>Their viewmodel, or null.</returns>
    public SceneViewmodel? MainHandAt(int player);

    /// <summary>The model in their other hand, which for TF2 is the spy's watch.</summary>
    /// <param name="player">The player whose view is being shown.</param>
    /// <returns>Their off-hand viewmodel, or null.</returns>
    /// <remarks>
    /// **Drawn as well as the main hand, not instead of it.** A cloaking spy has both on screen, so
    /// a viewer answering only with the main hand is one model short of what that player saw.
    /// </remarks>
    public SceneViewmodel? OffHandAt(int player);
}

/// <summary>The drawn host's viewmodels (<see cref="DemoHost.Viewmodel"/>).</summary>
/// <param name="playback">The demo player.</param>
public sealed class HostViewmodels(DemoPlayback playback) : IViewmodelSource
{
    /// <inheritdoc/>
    public SceneViewmodel? MainHandAt(int player) => playback.Host.Viewmodel(player, mainHand: true);

    /// <inheritdoc/>
    public SceneViewmodel? OffHandAt(int player) => playback.Host.Viewmodel(player, mainHand: false);
}

/// <summary>
/// Decides which models the first-person view draws at a tick.
/// </summary>
/// <remarks>
/// **Extracted from <c>MainForm.AddViewmodel</c> on 2026-08-24** (B188). That method was 319 lines
/// inside a 7,263-line form, and it is what B170, B186 and B187 all have to change — so the owner's
/// call was to split it before fixing them rather than after: *"theres no need doing double work"*.
///
/// **It lives in Scene rather than in the viewer, and that is B184's half of the same job.** Nothing
/// here needs WinForms: it reads the demo, names models and builds <c>SceneProp</c>s. Putting it
/// here means its tests are a plain <c>net10.0</c> project — which runs on the Linux measurement
/// boxes and under Stryker, neither of which the viewer's suite can do.
///
/// **What is NOT here is what genuinely needs a window**: which entity the camera follows, where
/// that camera is, packing geometry, and the render pass itself. Those stay in the form and their
/// results are passed in.
/// </remarks>
public sealed class ViewmodelScene
{
    /// <summary>The arms, or the weapon itself when the weapon is its own viewmodel.</summary>
    /// <remarks>
    /// Well past any real entity index, so it cannot collide with one the demo carries. The engine
    /// has no equivalent — a viewmodel there is a real networked entity — so these are this
    /// project's own numbering and are kept together for that reason.
    /// </remarks>
    public const int ArmsEntityIndex = CritBoostGlow.ViewModelEntity;

    /// <summary>The viewmodel's collision box: <c>SetSize( (-8,-4,-2), (8,4,2) )</c>, <c>SOLID_NONE</c> (<c>baseviewmodel_shared.cpp:84-87</c>).</summary>
    internal static readonly SceneCollision ViewmodelBox =
        new(SolidType: 0, SolidFlags: 0, CollisionGroup: 0) { Mins = (-8f, -4f, -2f), Maxs = (8f, 4f, 2f) };

    /// <summary>The weapon, when it is a second model attached to the arms.</summary>
    public const int WeaponEntityIndex = 4097;

    /// <summary>The off hand, which is a separate viewmodel slot the engine also carries.</summary>
    public const int OffHandEntityIndex = 4098;

    /// <summary>The sequence a weapon attached to the hands plays: its own first, never the arms'.</summary>
    /// <remarks>
    /// **Zero because the engine never sets one** — see the citation where this is used.
    /// `C_ViewmodelAttachmentModel` is created, parented and skinned, and no code path calls
    /// `SetSequence` on it; its pose comes from merging onto the viewmodel's bones. A named constant
    /// rather than a bare `0` so the next reader finds the reasoning instead of assuming a
    /// placeholder.
    /// </remarks>
    public const int AttachmentSequence = 0;

    private (string Model, int Demo, int Played) _reported = (string.Empty, -1, -1);

    /// <summary>Builds the first-person scene for this frame.</summary>
    /// <param name="viewmodels">Where the player's two viewmodels come from.</param>
    /// <param name="follower">The player whose eyes the camera is at.</param>
    /// <param name="at">Where that camera is, which every viewmodel prop is placed at.</param>
    /// <param name="hands">
    /// The class's hand model, or null when it has none. When the networked viewmodel IS this
    /// model, the weapon is a second model and <paramref name="heldWeapon"/> supplies it.
    /// </param>
    /// <param name="heldWeapon">The weapon's own viewmodel, for the two-model scheme.</param>
    /// <returns>The props to draw, and whether this differs from the last tick asked about.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="viewmodels"/> is null.</exception>
    /// <remarks>
    /// **Two schemes, and they are exclusive — this is the whole of the doubled weapon.**
    /// <c>CTFWeaponBase::GetViewModel</c> (<c>tf_weaponbase.cpp:651</c>) asks the item whether it
    /// <c>ShouldAttachToHands()</c>: if it does, the networked viewmodel is the player's ARMS and
    /// the gun is a separate <c>C_ViewmodelAttachmentModel</c> the client creates and parents to
    /// them (<c>econ_entity.cpp:1153</c>); if it does not, the networked viewmodel is the weapon
    /// itself and there is no second model. Drawing both is how one weapon becomes two on screen.
    ///
    /// **The demo's sequence is played, never one chosen here.** The recording says what the weapon
    /// was doing, and overriding it is this viewer inventing motion — the one thing it exists not to
    /// do. The owner's rule: *"we shouldnt be forcing any sequence only stuff from the demo or how
    /// valve does it"*. The engine agrees; nothing in its viewmodel path picks an idle.
    /// </remarks>
    /// <param name="seconds">Demo time now, which the attached weapon's own clock is measured back from.</param>
    /// <param name="skinOf">
    /// The skin of a view model (<see cref="ItemSkin.ViewModel"/>), or with true of the weapon attached to it
    /// (<see cref="ItemSkin.Attachment"/>). Null leaves each its networked one.
    /// </param>
    /// <param name="watcherFlips">The watcher's own <c>cl_flipviewmodels</c> (B515).</param>
    /// <param name="itemFlips">Whether an item's viewmodel is built left-handed — <c>flip_viewmodel</c>.</param>
    /// <param name="wearables">
    /// The moment's viewmodel wearables that survived their own rules (B771); those hanging from this viewmodel are drawn
    /// on it. Null for none.
    /// </param>
    /// <param name="bodygroups">The models' body groups, for what an animation set on the weapon (B963); null sets none.</param>
    /// <param name="shake">The frame's view shake, which each viewmodel takes after its own bob (B1106).</param>
    /// <param name="middleOf">An entity's `WorldSpaceCenter()` (<see cref="EntityModelSet.MiddleOf"/>); null leaves each viewmodel lit where it is.</param>
    public ViewmodelSceneResult Build(
        IViewmodelSource viewmodels,
        int follower,
        ViewmodelPlacement at,
        string? hands,
        string? heldWeapon,
        double seconds = 0d,
        Func<SceneViewmodel, bool, int>? skinOf = null,
        bool watcherFlips = false,
        Func<int, bool>? itemFlips = null,
        IReadOnlyList<SceneProp>? wearables = null,
        IModelBodygroups? bodygroups = null,
        (System.Numerics.Vector3 Offset, float Angle) shake = default,
        Func<int, (float X, float Y, float Z)?>? middleOf = null)
    {
        ArgumentNullException.ThrowIfNull(viewmodels);
        ViewmodelPlacement eye = at;

        // `CTFViewModel::OnInternalDrawModel`: lit at its owner's `WorldSpaceCenter()`, where it has one (`tf_viewmodel.cpp:279-288`, B1389).
        (float X, float Y, float Z)? LitAt(SceneViewmodel held) => held.OwnerEntityIndex is { } owner ? middleOf?.Invoke(owner) : null;

        // **B515: `ShouldFlipViewModel`, per viewmodel** — its weapon's item against the owner's preference, or the
        // watcher's `cl_flipviewmodels` when the viewmodel names no owner. The attached `c_` weapon takes its
        // viewmodel's answer: same item, and `C_ViewmodelAttachmentModel::InternalDrawModel` tests the same pair
        // (`econ_entity.cpp:860`).
        bool Flips(SceneViewmodel held) => ViewmodelFlip.ShouldFlip(
            held.WeaponItem is { } item && (itemFlips?.Invoke(item) ?? false),
            held.OwnerFlipsViewModels,
            watcherFlips);

        // Each view model's own skin, the hands' included, and the attached weapon's (B242, B1002).
        int SkinOf(SceneViewmodel held, bool attached) => skinOf?.Invoke(held, attached) ?? held.Skin;

        if (viewmodels.MainHandAt(follower) is not { } weapon)
        {
            return new ViewmodelSceneResult([], Changed(string.Empty, -1, -1));
        }

        at = eye.Bobbed(weapon).Shaken(shake);

        // **Whether the networked viewmodel IS the weapon** decides where the item lives. Under
        // attach-to-hands the first prop is the ARMS — no item, no attributes — and the weapon is
        // the second prop below; otherwise this one model is the weapon itself and the pilot light
        // hangs off IT (B252).
        bool isHands = AttachesToHands(weapon.ModelPath, hands);

        // A weapon's body as made, 0, or broken (B1091), on what `GetAppropriateWorldOrViewModel()` answers: the model on the hands, by its first
        // group (`TF_BREAKABLE_MELEE_BREAK_BODYGROUP`, `LUNCHBOX_BREAK_BODYGROUP`, both 0), or a view model that is the weapon, by its second:
        // `v_bottle_demoman.mdl` has the arms in the first, with one model.
        bodygroups ??= NoBodygroups.Instance;
        int BodyOf(string model, int breakGroup) => weapon.HandsBroken ? bodygroups.SetBodygroup(model, breakGroup, 1, 0) : 0;

        List<SceneProp> props =
        [
            new SceneProp(
                ArmsEntityIndex,
                weapon.ModelPath,
                SceneModelKind.Studio,
                at.PoseFor(weapon.Sequence, weapon.PlaybackRate, SkinOf(weapon, false), weapon.NewSequenceParity) with
                {
                    Cycle = weapon.Cycle,
                    Body = isHands ? 0 : BodyOf(weapon.ModelPath, 1),
                },
                ItemDefinitionIndex: isHands ? null : weapon.WeaponItem,
                Econ: isHands ? null : weapon.WeaponEcon,
                ItemTeam: isHands ? null : weapon.WeaponItemTeam,
                FirstPerson: true,
                FlipViewModel: Flips(weapon),

                // `CBaseViewModel::Spawn`: `SetSize( (-8,-4,-2), (8,4,2) )`, `SOLID_NONE` (`baseviewmodel_shared.cpp:84-87`) —
                // world-aligned and centred, so a fast-cull item merged onto the arms stands at their origin (B69).
                Collision: ViewmodelBox,
                LightingOrigin: LitAt(weapon)),
        ];

        // **The comparison is a PATH comparison and the separators differ.** A model named in the
        // class schema and one that arrived over the wire disagree on slashes, so comparing them
        // raw answers "these are different models" for the same file — which silently selects the
        // one-model scheme and leaves the weapon undrawn.
        // **The model comes from the ITEM SCHEMA, and that is Valve's own source.** The attachment
        // is built as
        //
        //     pEnt->InitializeAsClientEntity(
        //         pItem->GetPlayerDisplayModel( iClass, pOwner->GetTeamNumber() ), … )
        //
        // (`econ_entity.cpp:1167`), and `GetPlayerDisplayModel` is `model_player` out of
        // `items_game.txt` — exactly what `WeaponModels.For` resolves. An attempt on 2026-08-28 to
        // "fix parity" by taking the weapon entity's own `m_nModelIndex` through
        // `DT_BaseViewModel.m_hWeapon` was WRONG and stopped the weapon drawing at all: `m_hWeapon`
        // names which weapon, and the model still comes from the item. Reverted the same evening.
        //
        // The lesson is the one the owner had already given: check the SDK before swapping a hop,
        // rather than inferring the hop from a memory and measuring afterwards.
        if (isHands && heldWeapon is { Length: > 0 } item)
        {
            string held = weapon.HandsModel ?? item;

            // With what the reload's events set on it (B963).
            int body = BodyOf(held, 0);
            foreach ((string group, int value) in weapon.HandsBodyEdits ?? [])
            {
                body = bodygroups.SetBodygroup(held, bodygroups.FindBodygroup(held, group), value, body);
            }

            // **The weapon does NOT take the arms' sequence, and TF2 is explicit about it** (B222).
            // A `c_` weapon is a `C_ViewmodelAttachmentModel` parented to the viewmodel, and nothing
            // in the engine ever calls `SetSequence` on it: it is created, parented, skinned, and
            // then posed entirely through the bone merge. Its own blending is
            //
            //   BaseClass::StandardBlendingRules( ... );          // its OWN default animation
            //   m_hOuter->ViewModelAttachmentBlending( ... );     // empty for all but two weapons
            //
            // (`econ_entity.cpp:890`, and the hook is `{}` at `econ_entity.h:125` — only the grenade
            // launcher's barrel and the minigun's spin override it).
            //
            // **Handing it the ARMS' sequence index is meaningless and sometimes harmful.** The two
            // models have unrelated sequence tables: `c_demo_arms` merges 74 sequences while
            // `c_stickybomb_launcher` carries exactly one, `idle`. So the moment the arms move to
            // anything but sequence 0 — which is what charging a sticky does, via
            // `SendWeaponAnim( ACT_VM_PULLBACK )` at `tf_weapon_pipebomblauncher.cpp:209` — the
            // weapon is asked for a sequence it does not have. Sequence zero is what the engine
            // leaves it on, and the merge is what actually places it.
            //
            // **Re-applied as parity, and now judged on its own** (B222). Handing the weapon the
            // ARMS' sequence index is wrong under any reading: the two models have unrelated
            // sequence tables — `c_demo_arms` merges 74, `c_stickybomb_launcher` carries one — so
            // every index above zero asks the weapon for something it does not have. The engine
            // never does this; the attachment keeps its own sequence and the merge places it.
            //
            // It matters most during a sticky charge, which is the one action that moves the arms
            // off sequence zero for a sustained period: `SendWeaponAnim( ACT_VM_PULLBACK )` →
            // `SendViewModelMatchingSequence` → `SetSequence`, `SetCycle(0)`
            // (`baseviewmodel_shared.cpp:357`). That is exactly when the weapon disappears.
            props.Add(new SceneProp(
                WeaponEntityIndex,
                held,
                SceneModelKind.Studio,

                // Cycle 0 for good: nothing puts a `C_ViewmodelAttachmentModel` on the client-side animation list (its
                // constructor leaves `m_bClientSideAnimation` false, `c_baseanimating.cpp:714`), so nothing advances it.
                // The two `ViewModelAttachmentBlending` overrides, a minigun's barrel and a grenade launcher's chamber (B965).
                at.PoseFor(AttachmentSequence, 1f, SkinOf(weapon, true)) with { Body = body, BarrelAngle = weapon.BarrelAngle, Chamber = weapon.Chamber },
                AttachedTo: ArmsEntityIndex,

                // **Bone-merged onto the arms, and saying so is not optional** (B231). The comment
                // above already states it — *"the attachment keeps its own sequence and the merge
                // places it"* — but `SceneProp.BoneMerged` defaults to FALSE, so a construction
                // site that stays silent claims the opposite.
                //
                // That default is what broke the viewmodel: the held weapon fell into the
                // transform branch and was composed onto the arms' origin instead of merged onto
                // their skeleton. The decode was updated when the field was added and this site
                // was not, which is the shape `docs/memory/output-level-assertion-or-it-is-not-done.md#a-moves-regressions-are-wiring`
                // records — the field arrived, one caller set it, and the rest silently took a
                // default that is also a legitimate value.
                BoneMerged: true,

                // `C_ViewmodelAttachmentModel::InitializeAsClientEntity` adds `EF_BONEMERGE_FASTCULL` beside the merge
                // (`econ_entity.cpp:848-849`), so its aim-ent origin is the arms' `WorldSpaceCenter`, not an aligned bone (B69).
                BoneMergeFastCull: true,

                // **The weapon's identity and attributes, so its attachments draw in first person
                // exactly as they do on the world weapon** (B252) — the pilot light and the
                // festivizer both key on these through the same delegate.
                ItemDefinitionIndex: weapon.WeaponItem,
                Econ: weapon.WeaponEcon,
                ItemTeam: weapon.WeaponItemTeam,
                FirstPerson: true,
                FlipViewModel: Flips(weapon))
            {
                // Merged and `SetParent( vm )` (`econ_entity.cpp:848`, `:1171`), of no move type.
                Follows = true,
            });
        }

        // **A player has two viewmodels, and the second is not a duplicate of the first.** Slot 1 is
        // the off hand — a spy's watch, a demoman's shield — and the engine draws it alongside the
        // weapon rather than instead of it.
        if (viewmodels.OffHandAt(follower) is { } offHand)
        {
            // Its own cycle, not the main hand's: a spy's watch restarts when the watch restarts.
            props.Add(new SceneProp(
                OffHandEntityIndex,
                offHand.ModelPath,
                SceneModelKind.Studio,
                eye.Bobbed(offHand).Shaken(shake).PoseFor(offHand.Sequence, offHand.PlaybackRate, SkinOf(offHand, false), offHand.NewSequenceParity) with { Cycle = offHand.Cycle },
                ItemDefinitionIndex: offHand.WeaponItem,
                Econ: offHand.WeaponEcon,
                ItemTeam: offHand.WeaponItemTeam,
                FirstPerson: true,
                FlipViewModel: Flips(offHand),
                LightingOrigin: LitAt(offHand)));
        }

        // **The wearables that follow this viewmodel** (B771): `CEconWearable::Equip` has a `CTFWearableVM` follow
        // `pOwner->GetViewModel()` — slot 0, the main hand — bone-merged (`econ_wearable.cpp:185-192`), and draws it in
        // `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (`:454-460`), after the opaque viewmodels, so last here. Its own pose —
        // sequence, skin, body groups — as the networked entity holds it, placed at the eye. It flips with its viewmodel,
        // since `C_BaseAnimating::ShouldFlipViewModel` asks the move parent (`c_baseanimating.cpp:2097-2107`). It keeps its
        // real entity index, which no world list holds the same frame: `MomentScene.Build` took it out of them.
        if (wearables is not null && weapon.EntityIndex is { } viewmodelEntity)
        {
            foreach (SceneProp wearable in wearables)
            {
                if (wearable.AttachedTo != viewmodelEntity)
                {
                    continue;
                }

                // **The entity as networked, re-parented only**: it is a `C_BaseAnimating`, not a viewmodel, so it keeps its
                // own cycle rule (`FirstPerson` stays false, `FrameAdvance` or the wire's `m_flCycle`) and the world-model
                // attachment mask `CEconEntity::DrawModel` asks for.
                props.Add(wearable with
                {
                    Pose = wearable.Pose with { X = at.X, Y = at.Y, Z = at.Z, Pitch = at.Pitch, Yaw = at.Yaw, Roll = at.Roll },
                    AttachedTo = ArmsEntityIndex,
                    BoneMerged = true,
                    Follows = true,
                    FlipViewModel = Flips(weapon),
                });
            }
        }

        return new ViewmodelSceneResult(
            props,
            Changed(weapon.ModelPath, weapon.Sequence, weapon.Sequence));
    }

    /// <summary>Whether the networked viewmodel is the class's hands rather than a weapon.</summary>
    /// <param name="viewmodel">What the demo says the viewmodel model is.</param>
    /// <param name="hands">The class's hand model, or null.</param>
    /// <returns>Whether the weapon is a second model.</returns>
    /// <remarks>
    /// Separators normalised because the two names come from different places — one from the wire,
    /// one from the class schema — and a backslash against a forward slash reads as two different
    /// models. That comparison decides which of two exclusive schemes applies, so getting it wrong
    /// does not throw: it draws the wrong number of models.
    /// </remarks>
    public static bool AttachesToHands(string viewmodel, string? hands)
    {
        ArgumentNullException.ThrowIfNull(viewmodel);

        return hands is { Length: > 0 } &&
            string.Equals(
                viewmodel.Replace('\\', '/'),
                hands.Replace('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether this differs from the last tick asked about.</summary>
    /// <remarks>
    /// **Once per weapon and sequence, not once per frame.** Measured 2026-08-24: the viewmodel
    /// lines printed 6,588 times each in two minutes — one set per frame — and the log reached
    /// 64,425 lines and 8.2 MB at roughly 1,280 writes a second (B163). What they answer is "which
    /// model, playing what", which is a question about a WEAPON and changes when the player
    /// switches. So holding one weapon for a minute is one line rather than nine thousand.
    /// </remarks>
    private bool Changed(string model, int demo, int played)
    {
        if (_reported == (model, demo, played))
        {
            return false;
        }

        _reported = (model, demo, played);
        return true;
    }
}

/// <summary>Where the first-person camera is, which every viewmodel prop is placed at.</summary>
/// <param name="X">Camera origin.</param>
/// <param name="Y">Camera origin.</param>
/// <param name="Z">Camera origin.</param>
/// <param name="Pitch">Camera angles.</param>
/// <param name="Yaw">Camera angles.</param>
/// <param name="Roll">Camera angles.</param>
/// <remarks>
/// **At the eye, which is where <c>CalcViewModelView</c> puts it.** Two offsets were tried while
/// chasing B160 and neither helped — pushing it 24 units forward, and rotating its yaw by −90 — so
/// it stays at the eye until the reason it is not visible is understood rather than guessed at.
///
/// A record of six floats rather than the viewer's camera type, so this assembly needs nothing from
/// the renderer.
/// </remarks>
public readonly record struct ViewmodelPlacement(
    float X, float Y, float Z, float Pitch, float Yaw, float Roll)
{
    /// <summary>
    /// `CBaseViewModel::CalcViewModelView`'s two bobs (`baseviewmodel_shared.cpp:393-409`, B525): the weapon's own where it holds
    /// one (`CTFWeaponBase::AddViewmodelBob`, `tf_weaponbase.cpp:4845-4854`), then the off hand's viewmodel's, the same state
    /// again (`CTFViewModel::AddViewModelBob`, `tf_viewmodel.cpp:72-83`).
    /// </summary>
    /// <param name="held">The viewmodel, with the bob the host left it.</param>
    /// <returns>The placement after them.</returns>
    public ViewmodelPlacement Bobbed(in SceneViewmodel held)
    {
        ViewmodelPlacement placed = held.WeaponClassName is null ? this : Bobbed(held.Bob);

        return held.Slot is null or SceneViewmodel.MainHand ? placed : placed.Bobbed(held.Bob);
    }

    /// <summary>`AddViewModelBobHelper` (`tf_weaponbase.cpp:4801-4822`).</summary>
    private ViewmodelPlacement Bobbed(in ViewModelBob bob)
    {
        (float fx, float fy, float fz) = AngleVectors.Forward(Pitch, Yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(Pitch, Yaw, Roll);

        float forward = bob.Vertical * 0.4f;
        float sideways = bob.Lateral * 0.2f;

        return new ViewmodelPlacement(
            X + (fx * forward) + (rx * sideways),
            Y + (fy * forward) + (ry * sideways),
            Z + (fz * forward) + (bob.Vertical * 0.1f) + (rz * sideways),
            Pitch - (bob.Vertical * 0.4f),
            Yaw - (bob.Lateral * 0.3f),
            Roll + (bob.Vertical * 0.5f));
    }

    /// <summary>`vieweffects->ApplyShake( vmorigin, vmangles, 0.1 )` (`baseviewmodel_shared.cpp:413-414`), over what the eye itself took.</summary>
    /// <param name="shake">The frame's shake.</param>
    /// <returns>The placement after it.</returns>
    public ViewmodelPlacement Shaken((System.Numerics.Vector3 Offset, float Angle) shake) => this with
    {
        X = X + (shake.Offset.X * 0.1f), Y = Y + (shake.Offset.Y * 0.1f), Z = Z + (shake.Offset.Z * 0.1f), Roll = Roll + (shake.Angle * 0.1f),
    };

    /// <summary>The pose a viewmodel prop gets: this placement, playing that sequence.</summary>
    /// <param name="sequence">What the demo says the weapon is playing.</param>
    /// <param name="playbackRate">How fast, as the wire sent it.</param>
    /// <returns>The pose.</returns>
    /// <param name="skin">
    /// Which skin family, from the owner's team — <c>CEconItemView::GetSkin( iTeam, bViewmodel )</c>.
    /// </param>
    /// <param name="newSequenceParity">`m_nNewSequenceParity`, which the transitions key on (B880).</param>
    public ScenePose PoseFor(
        int sequence, float playbackRate, int skin = 0, int newSequenceParity = 0) =>
        new()
        {
            NewSequenceParity = newSequenceParity,
            Skin = skin,
            X = X,
            Y = Y,
            Z = Z,
            Pitch = Pitch,
            Yaw = Yaw,
            Roll = Roll,
            Sequence = sequence,
            PlaybackRate = playbackRate,
        };
}
