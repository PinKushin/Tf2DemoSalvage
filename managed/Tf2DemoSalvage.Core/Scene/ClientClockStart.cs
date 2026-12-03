namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What started a client-side-animated entity's clock (B876 session 5e); see <see cref="ScenePose.ClockStart"/>.</summary>
public enum ClientClockStart
{
    /// <summary>Not a client-side clock, or one the track did not stamp.</summary>
    None,

    /// <summary>The update that created the entity: its first `FrameAdvance` advances nothing.</summary>
    Creation,

    /// <summary>`m_bClientSideFrameReset` toggled: `ResetClientsideFrame` zeroes the cycle and nothing else.</summary>
    FrameReset,

    /// <summary>A server-animated entity flipped to client-side animation.</summary>
    Flip,
}
