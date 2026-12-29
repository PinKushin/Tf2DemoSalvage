using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A player as the host's `C_TFPlayer::UpdateClientSideAnimation` left him this frame (`c_tf_player.cpp:4275-4303`; D283
/// step 6, group A players, step 4): what bone setup reads off him.
/// </summary>
/// <param name="ModelPath">The model the host posed him on, whose numbering <paramref name="Sequence"/> and the layers use.</param>
/// <param name="Sequence">`m_nSequence`.</param>
/// <param name="Cycle">`m_flCycle`.</param>
/// <param name="PoseParameters">`m_flPoseParameter`, normalized, at the model's count.</param>
/// <param name="Layers">`m_AnimOverlay`, which only his anim state's gesture slots write.</param>
/// <param name="RenderAngles">
/// `m_angRender`: the feet's yaw (`multiplayer_animstate.cpp:1766`), or a custom model's own (`tf_playeranimstate.cpp:340-366`).
/// </param>
public sealed record HostPlayerPose(
    string ModelPath,
    int Sequence,
    float Cycle,
    IReadOnlyList<float> PoseParameters,
    IReadOnlyList<SceneAnimationLayer> Layers,
    (float Pitch, float Yaw, float Roll) RenderAngles)
{
    /// <summary>`m_angRender[YAW]`.</summary>
    public float Yaw => RenderAngles.Yaw;

    /// <summary>This pose for a player drawn as a model: null on another, which numbers its sequences differently.</summary>
    /// <param name="model">The model drawn.</param>
    /// <returns>This, or null.</returns>
    public HostPlayerPose? On(string model) =>
        string.Equals(ModelPath, model, StringComparison.OrdinalIgnoreCase) ? this : null;

    /// <summary>The body groups his animation events set since his items last built his body (<see cref="ClientEntity.BodyEdits"/>).</summary>
    public IReadOnlyList<(string Group, int Value)> BodyEdits { get; init; } = [];

    /// <summary>What bone setup keeps on him between frames.</summary>
    public PlayerBoneState Bones { get; init; } = PlayerBoneState.None;
}

/// <summary>
/// What a player's bone setup keeps on the entity between frames: `m_SequenceTransitioner`'s queue and
/// `m_flDuckJumpInterp`, as this frame left them.
/// </summary>
/// <param name="Fading">The sequences still fading out, oldest first.</param>
/// <param name="DuckJump">`m_flDuckJumpInterp` (`c_tf_player.cpp:8764-8790`): the share of the hull difference taken off every bone.</param>
public sealed record PlayerBoneState(IReadOnlyList<FadingSequence> Fading, float DuckJump)
{
    /// <summary>Nothing fading and no duck jump.</summary>
    public static PlayerBoneState None { get; } = new([], 0f);

    /// <summary>How his limbs were moving as he died (<see cref="ClientEntityList.PoseOfTheDead"/>); null for the living.</summary>
    public LimbSwing? Swing { get; init; }
}

/// <summary>
/// What of a dead player's pose is another in the two `GetRagdollInitBoneArrays` takes, <see cref="Seconds"/> before he died and as he did, whose
/// difference is his limbs' motion (B1227). His own pose keeps the drawn values: a death animation goes on from them (`c_tf_player.cpp:759`).
/// </summary>
/// <param name="Before">`m_flPoseParameter` as interpolated for the first.</param>
/// <param name="Now">And for the second, which his corpse starts in.</param>
/// <param name="Cycle">`m_flCycle` in the first: the recorder's own set back, anyone else's as it is (`EXCLUDE_AUTO_INTERPOLATE`).</param>
public sealed record LimbSwing(IReadOnlyList<float> Before, IReadOnlyList<float> Now, float Cycle)
{
    /// <summary>`boneDt` (`c_tf_player.cpp:890`).</summary>
    public const float Seconds = 0.05f;
}
