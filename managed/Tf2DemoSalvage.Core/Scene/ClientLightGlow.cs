namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`C_LightGlow` (`c_lightglow.cpp:79-215`): a map's `env_lightglow`, one glow overlay whose sprite is its own size at any distance (B988).</summary>
/// <remarks>
/// <code>
/// OnDataChanged:  m_Glow.m_vPos = GetAbsOrigin()
///   created:      one sprite: size, color; SetOrigin, SetFadeDistances, m_flProxyRadius; SF_LIGHTGLOW_DIRECTIONAL → SetOneSided
///   changed:      the color alone;     both: SetDirection( forward )
/// Simulate:       m_Glow.m_vPos = GetAbsOrigin()
/// ClientThink:    engine->IsBoxVisible( origin, origin ) → Activate, else Deactivate; at random 0-3 s, then every 1-3 s
/// </code>
/// What is fixed at creation is kept as created. The think asks the view, so it is the watcher's (`LightGlows`).
/// </remarks>
public sealed class ClientLightGlow
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CLightGlow";

    internal const string Table = "DT_LightGlow";

    /// <summary>`SF_LIGHTGLOW_DIRECTIONAL` (`sun_shared.h:17`).</summary>
    private const int Directional = 1;

    private bool _received;

    /// <summary>`m_flHorzSize` and `m_flVertSize`.</summary>
    public (float Horizontal, float Vertical) Size { get; private set; }

    /// <summary>`m_nMinDist`, `m_nMaxDist` and `m_nOuterMaxDist`.</summary>
    public (int Min, int Max, int OuterMax) Distances { get; private set; }

    /// <summary>`m_bOneSided`: not drawn from behind.</summary>
    public bool OneSided { get; private set; }

    /// <summary>`m_flProxyRadius`.</summary>
    public float ProxyRadius { get; private set; }

    /// <summary>The sprite's `m_vColor`, as sent.</summary>
    public (byte Red, byte Green, byte Blue) Color { get; private set; }

    /// <summary>`m_flHDRColorScale`, received straight into the overlay (`RecvProxy_HDRColorScale`).</summary>
    public float HdrColorScale { get; private set; } = 1f;

    /// <summary>`m_vecOrigin` of the overlay, where the entity stood as it was made: what its distances are measured from. Null until `OnDataChanged`.</summary>
    public (float X, float Y, float Z)? Origin { get; private set; }

    /// <summary>The angles `m_vDirection` is the forward of, as they stood at its last data change.</summary>
    public (float Pitch, float Yaw) Facing { get; private set; }

    /// <summary>The receive, and `OnDataChanged` but for where it is.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        Color = SunFeed.Color32(state.Integer($"{Table}.m_clrRender"));
        HdrColorScale = state.Number($"{Table}.HDRColorScale") ?? 1f;

        if (_received)
        {
            return;
        }

        _received = true;
        Size = (state.Integer($"{Table}.m_nHorizontalSize") ?? 0, state.Integer($"{Table}.m_nVerticalSize") ?? 0);
        Distances = (
            state.Integer($"{Table}.m_nMinDist") ?? 0, state.Integer($"{Table}.m_nMaxDist") ?? 0, state.Integer($"{Table}.m_nOuterMaxDist") ?? 0);
        OneSided = ((state.Integer($"{Table}.m_spawnflags") ?? 0) & Directional) != 0;
        ProxyRadius = state.Number($"{Table}.m_flGlowProxySize") ?? 0f;
    }

    /// <summary>The rest of `OnDataChanged`: `SetOrigin( GetAbsOrigin() )` on creation, `SetDirection( forward )` on every one.</summary>
    /// <param name="entity">The entity this is.</param>
    internal void DataChanged(ClientEntity entity)
    {
        (float pitch, float yaw, _) = entity.AbsAngles;

        Origin ??= entity.AbsOrigin;
        Facing = (pitch, yaw);
    }
}
