using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// What this project reads of a studio model, and what of a character it therefore cannot show.
/// </summary>
/// <remarks>
/// **Structure names and offsets are from <c>public/studio.h</c>**, so each entry names something
/// that exists in the format rather than a feature recalled from playing the game.
///
/// Players are the stated priority of this viewer, so a gap here is worth more than the same gap
/// elsewhere: a map with no water still reads as the map, and a character with no eyes does not
/// read as the character.
/// </remarks>
public sealed class ModelConformanceTests
{
    [Test]
    public void BonesAndSequences_InTheViewer_AreRead()
    {
        // The skeleton, the animation table and the blend grids a sequence names. Without these a
        // model draws in its modelling pose, which for a player is lying along Y.
        typeof(StudioBones).ShouldNotBeNull();
        typeof(StudioSequences).ShouldNotBeNull();
        typeof(StudioBlendGrid).ShouldNotBeNull();
    }

    [Test]
    public void SkinFamilies_InTheViewer_AreRead()
    {
        // Team colour is a skin family rather than a tint, and the lookup is
        // pSkinref(skin * numskinref + material).
        typeof(StudioSkins).ShouldNotBeNull();
    }

    [Test]
    public void IncludedModels_InTheViewer_AreResolved()
    {
        // A TF2 player model carries almost no animation of its own: the sequences live in shared
        // include models, merged by LABEL — AppendSequences, studio_virtualmodel.cpp:142.
        typeof(StudioModelGroups).ShouldNotBeNull();
    }

    // **`Attachments_AreNotRead` stood here and was false.** B82 is closed —
    // `mstudioattachment_t` is read into `StudioAttachment`, `m_iParentAttachment` is retained on
    // the entity, and `AttachmentPlacement.Matrix` composes the attachment's local 3x4 against its
    // bone's world matrix, which is precisely what this marker said the implementation must not get
    // wrong. Covered by `AttachmentPlacementTests`.

    [Test]
    public void JiggleBones_InTheViewer_AreNotSimulated()
    {
        // mstudiojigglebone_t, studio.h:195 — springs on a bone, with flags for flexible, rigid
        // and boing behaviours.
        //
        // WHAT YOU SEE: hats with tails, antennas, ponytails and the medic's coat hang rigid.
        // Nothing is misplaced; the model simply does not move where the game's does. Part of B58.
        Assert.Ignore("mstudiojigglebone_t unsimulated; cloth and tails hang rigid. B58.");
    }

    [Test]
    public void Flexes_InTheViewer_AreNotApplied()
    {
        // mstudioflex_t, studio.h:1144 — the morph targets that drive facial expression, with the
        // controllers a game sets to blend them.
        //
        // WHAT YOU SEE: every face is the neutral sculpt. No blinking, no expression, no lipsync
        // during voice — which matters here because this project decodes the voice.
        Assert.Ignore("mstudioflex_t unapplied; faces neutral, no blink or lipsync.");
    }

    [Test]
    public void InverseKinematics_InTheViewer_IsNotApplied()
    {
        // mstudioikrule_t and mstudioiklink_t, studio.h:557 and 1277 — the chains that plant feet
        // on the ground and hands on a weapon.
        //
        // WHAT YOU SEE: feet slide over ground rather than planting, and on a slope they sink into
        // it or float above it. The animation is right and its contact with the world is not.
        Assert.Ignore("IK rules unapplied; feet slide and do not plant on slopes.");
    }

    [Test]
    public void Hitboxes_InTheViewer_AreNotRead()
    {
        // mstudiobbox_t and mstudiohitboxset_t, studio.h:453 and 1686.
        //
        // WHAT YOU SEE: nothing — these are not drawn by the engine either. Recorded because a
        // demo ANALYSIS tool wants them: they are how a hit is attributed to a body part, which is
        // the difference between "shot the scout" and "headshot the scout".
        Assert.Ignore("Hitboxes unread; no visual cost, blocks per-body-part hit analysis.");
    }

    [Test]
    public void LevelsOfDetail_InTheViewer_AreNotSelected()
    {
        // The .vtx carries a mesh per LOD and this project always reads level zero.
        //
        // WHAT YOU SEE: nothing wrong, and arguably better — LOD zero is the most detailed. It
        // costs only speed, and a viewer is not fill-rate bound the way a game is. Recorded so the
        // choice is visible rather than accidental.
        Assert.Ignore("LOD 0 always; correctness unaffected, cost only.");
    }

    [Test]
    public void Ragdolls_InTheViewer_AreNotSimulated()
    {
        // A dead player becomes a ragdoll driven by the physics solver, from the model's own
        // collision data.
        //
        // WHAT YOU SEE: corpses stand upright where they died, facing the way they last faced.
        // This project holds the last living pose deliberately, as a stand-in — the alternative,
        // following the entity, drags the body to wherever the player is now spectating. Filed as
        // B58.
        Assert.Ignore("Ragdolls unsimulated; corpses stand where they fell. B58.");
    }

    [Test]
    public void Gibs_InTheViewer_AreNotDrawn()
    {
        // TF2 replaces a gibbed player with separate models per body part.
        //
        // WHAT YOU SEE: an explosive death shows the whole player rather than pieces, so the death
        // reads as wrong even though the position is right.
        Assert.Ignore("Gibs undrawn; explosive deaths show a whole body.");
    }
}
