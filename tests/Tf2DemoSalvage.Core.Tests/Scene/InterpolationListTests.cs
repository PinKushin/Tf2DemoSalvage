using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Only the entities that need it are interpolated — <c>g_InterpolationList</c>.
/// </summary>
/// <remarks>
/// **`C_BaseEntity::ProcessInterpolatedList` walks a LIST, not the entity array**
/// (`c_baseentity.cpp:3123`), and its own comment says why: *"Interpolate the minimal set of
/// entities that need it."* Membership is `ShouldInterpolate` (`c_baseentity.cpp:3029`):
///
/// <code>
/// if ( render->GetViewEntity() == index ) return true;
/// if ( index == 0 || !GetModel() )        return false;
/// if ( IsVisible() )                      return true;   // always interpolate if visible
/// // if any movement child needs interpolation, we have to interpolate too
/// C_BaseEntity *pChild = FirstMoveChild();
/// while( pChild )
/// {
///     if ( pChild->ShouldInterpolate() )
///         return true;
///     pChild = pChild->NextMovePeer();
/// }
/// return false;                                          // don't interpolate
/// </code>
///
/// **The list was a SET the renderer passed in, and every clause of it was wrong** (B385). The
/// presenter handed `MomentScene.PosedEntities` — the entities that had reached `SetupBones` on the
/// previous frame — on the strength of a claim written into this very file: *"`IsVisible()` is the
/// LAST render's answer, so the engine gates this frame's interpolation on the previous frame's
/// visibility."* It is not. `IsVisible()` is
/// <c>m_hRender != INVALID_CLIENT_RENDER_HANDLE</c> (`c_baseentity.h:691`), which
/// <c>UpdateVisibility</c> sets from <c>ShouldDraw() &amp;&amp; !IsDormant()</c>
/// (`c_baseentity.cpp:1421`) — the render mode, the model, `EF_NODRAW` and the index, and nothing
/// else. No frame, no frustum, no skeleton.
///
/// Three populations were therefore excluded from a list the engine has them on:
///
/// - **every brush entity**, because the set was filled inside the skinned branch of `Instances` and
///   brushwork has no bones — so no door in any map was ever interpolated;
/// - **everything the frustum rejected**, which the engine keeps on the list;
/// - **the whole world on any frame with a viewmodel**, because that pass calls `Instances` again and
///   `Instances` clears the set.
///
/// So the timeline answers it, and only `render->GetViewEntity()` still arrives from the window.
///
/// **What an ungated entity gets is its last STATED pose**, not a wrong one — the engine leaves a
/// non-member at whatever its variables last held. Position, not extrapolation.
/// </remarks>
public sealed class InterpolationListTests
{
    /// <summary>A track that moves 200 units between two keyframes, drawn normally.</summary>
    private static ScenePropTrack Moving(int entity)
    {
        ScenePropTrack track = new(entity, "models/props/crate.mdl");

        track.Add(0, new ScenePose { X = 0f, Y = 0f, Z = 0f });
        track.Add(14, new ScenePose { X = 200f, Y = 0f, Z = 0f });

        return track;
    }

    /// <summary>The same mover, declaring <c>kRenderNone</c> — which is granary's own doors.</summary>
    /// <remarks>
    /// **The manipulation is the CAUSE now, not the list.** The old fixture passed a set naming who
    /// blends, which tests the parameter rather than the rule; a mover that declares
    /// <c>kRenderNone</c> is what `ShouldDraw` actually refuses (`c_baseentity.cpp:1444`), and it is
    /// what eighteen `func_door`s on `cp_fulgur` declare.
    /// </remarks>
    private static ScenePropTrack Invisible(int entity)
    {
        ScenePropTrack track = new(entity, "*40");

        track.Add(0, new ScenePose { X = 0f, RenderMode = RenderModes.None });
        track.Add(14, new ScenePose { X = 200f, RenderMode = RenderModes.None });

        return track;
    }

    /// <summary>A prop hung on <paramref name="parent"/> that moves nowhere of its own accord.</summary>
    /// <remarks>
    /// **Flat on purpose, and that is the granary door.** The visible leaf of every one of these
    /// pairings has a local offset it keeps for the whole map — <c>door_slide_door.mdl</c> measured at
    /// <c>(0 -1 5)</c> against its `func_door`, entity 207 on 205 — so all of its motion is its
    /// parent's, and a child that moved on its own could not tell the two apart.
    /// </remarks>
    private static ScenePropTrack Hanging(int entity, int parent, int mode = RenderModes.Normal)
    {
        ScenePropTrack track =
            new(entity, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = parent };

        track.Add(0, new ScenePose { X = 0f, Y = -1f, Z = 5f, RenderMode = mode });

        return track;
    }

    /// <summary>What one entity's pose is at a tick, through the production sampler.</summary>
    private static float DrawnX(
        int entity, IEnumerable<ScenePropTrack> tracks, int? viewEntity = null)
    {
        List<SceneProp> props = [];

        DemoTimeline.ForTracks([.. tracks]).PropsAt(14d, props, viewEntity);

        return props.Single(prop => prop.EntityIndex == entity).Pose.X;
    }

    /// <remarks>
    /// The control, and it has to come first: without it a test showing the gated case is flat cannot
    /// tell "not interpolated" from "this fixture never interpolates".
    ///
    /// **85.714 exactly.** The delay is `(int)( 0.5 + 0.1/0.015 ) + 1` = 8 ticks (`shareddefs.h:17`),
    /// so tick 14 samples target 6 and the pair is the keyframes at 0 and 14: a fraction of 6/14 of
    /// 200 units. A range assertion here would pass against a wrong spline as readily as the right
    /// one.
    /// </remarks>
    [Test]
    public void PropsAt_ForAVisibleEntity_BlendsBetweenKeyframes() =>
        DrawnX(3, [Moving(3)]).ShouldBe(85.71429f);

    /// <remarks>
    /// **`ShouldDraw`'s first test, which is the only clause a door mover ever fails**
    /// (`c_baseentity.cpp:1444`, *"Some rendermodes prevent rendering"*). With nothing hanging off it
    /// the fourth clause has nowhere to go, so this holds — and it is the counterpart that stops the
    /// test below passing against an implementation that simply blends everything.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleEntityWithNoChildren_HoldsItsLastStatedPose() =>
        DrawnX(3, [Invisible(3)]).ShouldBe(200f);

    /// <remarks>
    /// **The fourth clause, and it is `cp_fulgur`'s gates exactly** (B385): a `kRenderNone`
    /// `func_door` carrying a `prop_dynamic` that draws. The oracle is EQUALITY with the mover
    /// interpolated on its own account, not a range — the engine's clause returns plain <c>true</c>,
    /// so a mover forced onto the list by its child is on it in the same sense a visible one is, and
    /// any answer between held and blended would be a third behaviour Valve does not have.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhoseChildDraws_InterpolatesTheParentToo() =>
        DrawnX(3, [Invisible(3), Hanging(4, 3)]).ShouldBe(85.71429f);

    /// <remarks>
    /// **The clause's own `return false`.** A child that does not draw either forces nothing, so the
    /// mover holds — without this, "interpolate any parent that has children" would pass the test
    /// above and put every mover in the map back on the list.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhoseChildIsAlsoInvisible_HoldsItsLastStatedPose() =>
        DrawnX(3, [Invisible(3), Hanging(4, 3, RenderModes.None)]).ShouldBe(200f);

    /// <remarks>
    /// **Clause TWO, asked of the child** — <c>if ( index == 0 || !GetModel() ) return false;</c>
    /// (`c_baseentity.cpp:3034`). The fourth clause calls `ShouldInterpolate` on the child, so the
    /// child's own model decides; a wearable whose model index has not arrived yet forces nothing.
    ///
    /// **This test exists because a sabotage reddened nothing.** Swapping the walk's
    /// <c>Visible(child, …)</c> for <c>Visible(parent, …)</c> left all five tests green — both tracks
    /// in every other fixture carry a model and a non-zero index, so the only field that discriminated
    /// was the render mode, and that comes off the pose either way. A sabotage that reddens nothing
    /// names the missing input (`docs/memory/most-of-a-decoder-is-untested.md`), and the missing input
    /// was a child whose TRACK differs from its parent's rather than whose pose does.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhoseChildHasNoModel_HoldsItsLastStatedPose()
    {
        ScenePropTrack nameless = new(entityIndex: 4, string.Empty) { AttachedTo = 3 };

        nameless.Add(0, new ScenePose { X = 0f, Y = -1f, Z = 5f });

        DrawnX(3, [Invisible(3), nameless]).ShouldBe(200f);
    }

    /// <remarks>
    /// **No model returns before the child walk** (`c_baseentity.cpp:3034`; B876 review 5, Fable 5): a mover holding no model
    /// is never listed, whatever draws beneath it — and a modelless CHILD's own `ShouldInterpolate` returns there too, so a
    /// drawing grandchild beneath it lists nothing. Both hold at 200.
    /// </remarks>
    [Test]
    public void PropsAt_ForAModellessParentOrChildAboveADrawingProp_HoldsItsLastStatedPose()
    {
        ScenePropTrack modelless = new(entityIndex: 3, string.Empty);
        modelless.Add(0, new ScenePose { X = 0f });
        modelless.Add(14, new ScenePose { X = 200f });

        DrawnX(3, [modelless, Hanging(4, 3)]).ShouldBe(200f, "a modelless parent");

        ScenePropTrack nameless = new(entityIndex: 4, string.Empty) { AttachedTo = 3 };
        nameless.Add(0, new ScenePose { X = 0f, Y = -1f, Z = 5f });

        DrawnX(3, [Invisible(3), nameless, Hanging(5, 4)]).ShouldBe(200f, "a modelless child above a drawing grandchild");
    }

    /// <remarks>
    /// **The child is asked about the parent it has AT the tick** (B548). It hangs on 9 until tick 20 and on the
    /// invisible mover 3 from then — the demo's end — so at tick 14 it forces nothing on 3. Keyed by the last parent,
    /// the walk visited it under 3 at every tick.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentAChildJoinsOnlyLater_HoldsItsLastStatedPose()
    {
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 9 };

        child.Add(0, new ScenePose { X = 0f, Y = -1f, Z = 5f });
        child.Stamp(0);
        child.Add(20, new ScenePose { X = 0f, Y = -1f, Z = 6f });
        child.AttachedTo = 3;
        child.Stamp(20);

        DrawnX(3, [Invisible(3), child]).ShouldBe(200f);
    }

    /// <remarks>The counterpart: on 3 until tick 20, then elsewhere — at tick 14 it still forces 3 onto the list.</remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentAChildLeavesOnlyLater_InterpolatesTheParent()
    {
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };

        child.Add(0, new ScenePose { X = 0f, Y = -1f, Z = 5f });
        child.Stamp(0);
        child.Add(20, new ScenePose { X = 0f, Y = -1f, Z = 6f });
        child.AttachedTo = 9;
        child.Stamp(20);

        DrawnX(3, [Invisible(3), child]).ShouldBe(85.71429f);
    }

    /// <remarks>
    /// **A child that no longer exists hangs from nothing** (B548): on 3 and visible, but ended at tick 10, so at
    /// tick 14 it forces nothing — and nothing reaches 3 THROUGH it: the visible grandchild 5 hangs on the dead 4.
    /// The slot's last occupant used to stand in for a dead child, and its children were walked.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhoseChildHasDied_HoldsItsLastStatedPose()
    {
        ScenePropTrack child = Hanging(4, 3);
        child.End(10);

        DrawnX(3, [Invisible(3), child, Hanging(5, 4)]).ShouldBe(200f);
    }

    /// <remarks>A child not born until tick 20 hangs from nothing at tick 14 either, nor carries its grandchild to 3.</remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhoseChildIsNotYetBorn_HoldsItsLastStatedPose()
    {
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        child.Add(20, new ScenePose { X = 0f, Y = -1f, Z = 5f });

        DrawnX(3, [Invisible(3), child, Hanging(5, 4)]).ShouldBe(200f);
    }

    /// <remarks>
    /// **A reused child slot is two entities** (B548): the first occupant hung on 3 and ended at tick 10, the second
    /// hangs elsewhere — so at tick 14 the slot's occupant is no child of 3.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhoseChildSlotWasReused_HoldsItsLastStatedPose()
    {
        ScenePropTrack first = Hanging(4, 3);
        first.End(10);
        ScenePropTrack second = Hanging(4, 9);
        second.Add(12, new ScenePose { X = 0f, Y = -1f, Z = 6f });

        DrawnX(3, [Invisible(3), first, second]).ShouldBe(200f);
    }

    /// <remarks>
    /// **A parent change between two stepped samples wakes the parent** (B548). The child moves onto the invisible
    /// mover at tick 20 with no keyframe of the mover's in between, so only the child's own wake can bring the
    /// mover back onto the list. At tick 45 the target, 37, lies between the mover's keyframes at 14 and 40, so a
    /// blending mover is below 400 (held, it is 400); the stepped sample must equal the cold one.
    /// </remarks>
    [Test]
    public void PropsAt_SteppedAcrossAChildJoining_InterpolatesTheParentAfter()
    {
        static DemoTimeline Scene()
        {
            ScenePropTrack mover = Invisible(3);
            mover.Add(40, new ScenePose { X = 400f, RenderMode = RenderModes.None });
            ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 9 };
            child.Add(0, new ScenePose { X = 0f, Y = -1f, Z = 5f });
            child.Stamp(0);
            child.Add(20, new ScenePose { X = 0f, Y = -1f, Z = 5f });
            child.AttachedTo = 3;
            child.Stamp(20);

            return DemoTimeline.ForTracks([mover, child]);
        }

        List<SceneProp> props = [];

        Scene().PropsAt(45d, props);
        float cold = props.Single(prop => prop.EntityIndex == 3).Pose.X;

        DemoTimeline stepped = Scene();
        props.Clear();
        stepped.PropsAt(16d, props);
        props.Single(prop => prop.EntityIndex == 3).Pose.X.ShouldBe(200f, "before the child joins, the mover holds");
        props.Clear();
        stepped.PropsAt(45d, props);

        props.Single(prop => prop.EntityIndex == 3).Pose.X.ShouldBe(cold, "stepped matches a cold sample");
        // The oracle is the equality above; this only shows the cold sample is a blend, not the held 400.
        cold.ShouldBeLessThan(400f);
    }

    /// <summary>
    /// The invisible mover 3, moving 0 → 300 between keyframes 0 and 30, sampled stepped at 10, 31 and 34 beside a
    /// cold sample at 34 — the shape in which a CHILD event between the mover's latches would show.
    /// </summary>
    /// <remarks>
    /// **It shows nothing** (B876 item 7, reversing B548's reading): the mover is listed only at its own latches and model
    /// changes (`c_baseentity.cpp:2834`, `c_baseanimating.cpp:1158`), so a child that hangs on it from 32 lists nothing
    /// before the mover's next update — both samples hold 300, and stepping still matches cold.
    /// </remarks>
    private static (float Stepped, float Cold) SteppedAndCold(Func<ScenePropTrack[]> children)
    {
        DemoTimeline Scene()
        {
            ScenePropTrack mover = new(3, "*40");
            mover.Add(0, new ScenePose { X = 0f, RenderMode = RenderModes.None });
            mover.Add(30, new ScenePose { X = 300f, RenderMode = RenderModes.None });

            return DemoTimeline.ForTracks([mover, .. children()]);
        }

        List<SceneProp> props = [];
        Scene().PropsAt(34d, props);
        float cold = props.Single(prop => prop.EntityIndex == 3).Pose.X;

        DemoTimeline stepped = Scene();

        foreach (double tick in (double[])[10d, 31d, 34d])
        {
            props.Clear();
            stepped.PropsAt(tick, props);
        }

        return (props.Single(prop => prop.EntityIndex == 3).Pose.X, cold);
    }

    /// <remarks>
    /// **A slot reused three times** (B548): A died at 5, B is born at 32 on 3, C is born at 60 elsewhere. B's birth
    /// between the mover's latches lists nothing, so the mover holds.
    /// </remarks>
    [Test]
    public void PropsAt_SteppedAcrossTheNextOccupantOfAReusedSlot_HoldsLikeACold()
    {
        (float stepped, float cold) = SteppedAndCold(() =>
        {
            ScenePropTrack first = Hanging(4, 3);
            first.End(5);
            ScenePropTrack second = new(4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
            second.Add(32, new ScenePose { X = 0f, Y = -1f, Z = 5f });
            ScenePropTrack third = new(4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 9 };
            third.Add(60, new ScenePose { X = 0f, Y = -1f, Z = 5f });

            return [first, second, third];
        });

        cold.ShouldBe(300f, "B's birth lists nothing");
        stepped.ShouldBe(cold);
    }

    /// <remarks>**A FORMER child rejoining between the mover's latches** (B548): on 9 until 32, then on 3; it lists nothing.</remarks>
    [Test]
    public void PropsAt_SteppedAcrossAFormerChildRejoining_HoldsLikeACold()
    {
        (float stepped, float cold) = SteppedAndCold(() =>
        {
            ScenePropTrack child = new(4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 9 };
            child.Add(0, new ScenePose { X = 0f, Y = -1f, Z = 5f });
            child.Stamp(0);
            child.Add(32, new ScenePose { X = 0f, Y = -1f, Z = 5f });
            child.AttachedTo = 3;
            child.Stamp(32);

            return [child];
        });

        cold.ShouldBe(300f, "the rejoin lists nothing");
        stepped.ShouldBe(cold);
    }

    /// <remarks>
    /// **The view entity counts as a child only while it IS one.** `ShouldInterpolate`'s fourth clause walks
    /// `FirstMoveChild`/`NextMovePeer` and asks each child's `ShouldInterpolate`, whose first clause is
    /// `render->GetViewEntity() == index` (`c_baseentity.cpp:3031`); an entity hung elsewhere is not on that list.
    /// </remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhenTheViewEntityHangsElsewhere_HoldsItsLastStatedPose()
    {
        // On 3 until tick 10, on 9 from then: still under 3 in the every-parent map, no longer its child at 14.
        ScenePropTrack view = Hanging(4, 3, RenderModes.None);
        view.Stamp(0);
        view.Add(10, new ScenePose { X = 0f, Y = -1f, Z = 6f, RenderMode = RenderModes.None });
        view.AttachedTo = 9;
        view.Stamp(10);

        DrawnX(3, [Invisible(3), view], viewEntity: 4).ShouldBe(200f);
    }

    /// <remarks>The counterpart: an invisible view entity that DOES hang on the mover forces it onto the list.</remarks>
    [Test]
    public void PropsAt_ForAnInvisibleParentWhoseChildIsTheViewEntity_InterpolatesTheParent() =>
        DrawnX(3, [Invisible(3), Hanging(4, 3, RenderModes.None)], viewEntity: 4).ShouldBe(85.71429f);

    /// <remarks>
    /// **Clause one, <c>render-&gt;GetViewEntity() == index</c>** (`c_baseentity.cpp:3031`). It is
    /// tested BEFORE the model and the render mode, so it outranks every reason not to interpolate —
    /// the entity the view is attached to is interpolated even while it is invisible, which is what a
    /// first-person camera on a dead or hidden entity needs.
    /// </remarks>
    [Test]
    public void PropsAt_ForTheViewEntity_BlendsEvenWhileInvisible() =>
        DrawnX(3, [Invisible(3)], viewEntity: 3).ShouldBe(85.71429f);

    /// <remarks>
    /// **A TF weapon's model is set before its latch** (B876 item 7): `CTFWeaponBase::PostDataUpdate` calls
    /// `UpdateModelIndex` first (`tf_weaponbase.cpp:3455-3484`), and its `SetModelPointer` ends in `UpdateVisibility`
    /// (`c_baseentity.cpp:1782-1790`). So the weapon's creating update is listed — where any other entity's is not
    /// (`PropsAt_TheUpdateBringingTheFirstModel_HoldsItsStatedPose`) — and the frame at 14 blends: 6/14 of 200.
    /// </remarks>
    /// <remarks>
    /// The control (review 5, Sonnet 1): `UpdateModelIndex` sets the pointer only when the wanted index differs from the
    /// client's `m_nModelIndex` (`tf_weaponbase.cpp:3480`) — another player's weapon, whose wire names the world model it
    /// wants, sets none before the latch and is asked as any entity: no model yet, so it holds its stated 200.
    /// </remarks>
    [TestCase(true, 85.71429f)]
    [TestCase(false, 200f)]
    public void PropsAt_AWeaponTakingItsFirstModel_IsListedAtThatLatchOnlyIfSetBeforeIt(bool setBeforeLatch, float drawn)
    {
        ScenePropTrack weapon = new(3, string.Empty);
        weapon.Add(0, new ScenePose { X = 0f, WeaponState = 2 });
        weapon.Stamp(0);
        weapon.Follow("models/weapons/w_models/w_rocketlauncher.mdl");

        if (setBeforeLatch)
        {
            weapon.ModelSetBeforeLatch(14);
        }

        weapon.Add(14, new ScenePose { X = 200f, WeaponState = 2 });
        weapon.Stamp(14);

        DrawnX(3, [weapon]).ShouldBe(drawn);
    }

    /// <summary>A mover drawn under <paramref name="before"/> at tick 0 and <paramref name="after"/> at tick 14.</summary>
    /// <remarks>`EF_NODRAW`, which reaches the leaf system during decode, is held by `PropsAt_ALatchOnAnUpdateThatHidTheEntity_ListsNothing`.</remarks>
    private static ScenePropTrack Flipping(int entity, int before, int after, int effectsAfter = 0)
    {
        ScenePropTrack track = new(entity, "models/props/crate.mdl");

        track.Add(0, new ScenePose { X = 0f, RenderMode = before });
        track.Add(14, new ScenePose { X = 200f, RenderMode = after, Effects = effectsAfter });

        return track;
    }

    /// <remarks>
    /// **An effect bit changing with the render mode refreshes membership before the latch** (B876 item 7c): `m_nRenderMode`
    /// decodes before `m_fEffects` (the server's `DT_BaseEntity` order), and `SetEffects` on any changed flag calls
    /// `UpdateVisibility` (`baseentity_shared.cpp:219-225`) — so the mover made drawable, with `EF_NOSHADOW` (0x10) set in
    /// the same update, is in the leaf system when it latches, and blends: 6/14 of 200. The same flip without the bit holds
    /// (`PropsAt_AnUpdateTurningAMoverVisible_HoldsUnderThePreviousVisibility`).
    /// </remarks>
    [Test]
    public void PropsAt_AnUpdateTurningAMoverVisibleWithAnEffectBit_Blends() =>
        DrawnX(3, [Flipping(3, RenderModes.None, RenderModes.Normal, effectsAfter: 0x10)]).ShouldBe(85.71429f);

    /// <remarks>
    /// **The latch asks `IsVisible()` before the update's render mode reaches it** (B876 item 7). `PostDataUpdate` latches
    /// (`c_baseentity.cpp:2579-2587`, `OnLatchInterpolatedVariables` → `ShouldInterpolate` `:2829`) and only at its end
    /// calls `UpdateVisibility` for a changed `ShouldDraw` (`:2653-2656`); `SetRenderMode` only stores the mode
    /// (`:5651-5654`). So an update that turns a mover `kRenderNone` and carries a time is listed under the
    /// membership the PREVIOUS update left — visible — and the frame blends: 6/14 of 200.
    /// </remarks>
    [Test]
    public void PropsAt_AnUpdateTurningAMoverInvisible_BlendsUnderThePreviousVisibility() =>
        DrawnX(3, [Flipping(3, RenderModes.Normal, RenderModes.None)]).ShouldBe(85.71429f);

    /// <remarks>The reverse: an update that makes a `kRenderNone` mover drawable is latched while it is still out of the leaf system, so it holds.</remarks>
    [Test]
    public void PropsAt_AnUpdateTurningAMoverVisible_HoldsUnderThePreviousVisibility() =>
        DrawnX(3, [Flipping(3, RenderModes.None, RenderModes.Normal)]).ShouldBe(200f);


    /// <remarks>
    /// **The first model is set after the latch** (B876 item 7). `ValidateModelIndex` (`c_baseentity.cpp:2609`) runs after
    /// `OnLatchInterpolatedVariables`, and `SetModelPointer` calls `OnNewModel` then `UpdateVisibility` (`:1787-1790`); until
    /// then `GetModel()` is null and `ShouldInterpolate`'s second clause refuses (`:3034`). So the update that brings the
    /// mover its first model is not listed and holds.
    /// </remarks>
    [Test]
    public void PropsAt_TheUpdateBringingTheFirstModel_HoldsItsStatedPose()
    {
        ScenePropTrack track = new(3, string.Empty);
        track.Add(0, new ScenePose { X = 0f });
        track.Stamp(0);
        track.Follow("models/props/crate.mdl");
        track.Add(14, new ScenePose { X = 200f });
        track.Stamp(14);

        DrawnX(3, [track]).ShouldBe(200f);
    }
}
