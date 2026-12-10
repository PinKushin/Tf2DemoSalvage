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
}
