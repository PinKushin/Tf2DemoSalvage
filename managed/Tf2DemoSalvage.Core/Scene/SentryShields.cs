using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One shield round a sentry under a Wrangler: a `C_SentrygunShield` (`c_obj_sentrygun.h:33`, B1310).</summary>
/// <param name="Index">The entity index it is drawn under.</param>
/// <param name="Sentry">The sentry it follows.</param>
/// <param name="Made">The tick it was made.</param>
/// <param name="Skin">`m_nSkin`: 0 for RED, 1 for any other team.</param>
/// <param name="FadesFrom">`m_flFadeOutStartTime`, or null for one that does not fade.</param>
/// <param name="Left">Where it stood when it was unlinked from the sentry, and its angles; null while it follows.</param>
public readonly record struct SentryShield(
    int Index,
    int Sentry,
    int Made,
    int Skin,
    float? FadesFrom = null,
    ((float X, float Y, float Z) Origin, (float Pitch, float Yaw, float Roll) Angles)? Left = null);

/// <summary>The shields the client puts round wrangled sentries, and those that fade (`c_obj_sentrygun.cpp:328-369`, `:761-803`, B1310).</summary>
/// <remarks>
/// <code>
/// CreateShield    sentry_shield.mdl, FollowEntity( the sentry, no bone merge ), its team, EF_NORECEIVESHADOW | EF_NOSHADOW
/// DestroyShield   StartFadeOut( 1 ): translucent, from curtime;  and let go of
/// ClientThink     a second on → Release;  else 255 · ( 1 − seconds since )
/// </code>
/// A sentry that leaves the PVS is unlinked from it (`NotifyShouldTransmit`, `c_baseentity.cpp:2073`), and its shield stays drawn where it stood.
/// </remarks>
public sealed class SentryShields
{
    /// <summary>The shield's model.</summary>
    public const string Model = "models/buildables/sentry_shield.mdl";

    /// <summary>Where their entity indices start, after the karts' and their cages' (<see cref="HalloweenKart.FirstEntityIndex"/>).</summary>
    public const int FirstEntityIndex = HalloweenKart.FirstEntityIndex + 1024;

    /// <summary>How many indices they take in turn, all below the shells' first, so that no two at a time have one.</summary>
    internal const int Slots = 1 << 16;

    /// <summary>`StartFadeOut( 1.0f )`.</summary>
    private const float FadeSeconds = 1f;

    /// <summary>`kRenderTransTexture`.</summary>
    private const int TransTexture = 2;

    private readonly Dictionary<int, SentryShield> _held = [];
    private readonly List<SentryShield> _fading = [];
    private int _made;

    /// <summary>How many there are, those that fade among them.</summary>
    internal int Count => _held.Count + _fading.Count;

    /// <summary>`m_hShieldModel` is not null.</summary>
    /// <param name="sentry">The sentry's index.</param>
    /// <returns>Whether it has one.</returns>
    internal bool Holds(int sentry) => _held.ContainsKey(sentry);

    /// <summary>`CreateShield`'s model.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sentry">The sentry, which has none.</param>
    internal void Create(ClientEntityList list, ClientEntity sentry) => _held[sentry.Index] = new SentryShield(
        FirstEntityIndex + (_made++ % Slots), sentry.Index, list.FrameTick, sentry.Team == SceneTeams.Red ? 0 : 1);

    /// <summary>`DestroyShield`'s: `StartFadeOut( 1.0f )`.</summary>
    /// <param name="sentry">The sentry.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Destroy(ClientEntity sentry, float curtime)
    {
        if (_held.Remove(sentry.Index, out SentryShield held))
        {
            _fading.Add(held with { FadesFrom = curtime });
        }
    }

    /// <summary>`UnlinkFromHierarchy` (`c_baseentity.cpp:2460`), as the sentry goes dormant or is deleted: what followed it stays where it was.</summary>
    /// <param name="sentry">The sentry.</param>
    internal void Unlink(ClientEntity sentry)
    {
        if (_held.TryGetValue(sentry.Index, out SentryShield held))
        {
            _held[sentry.Index] = Leave(held);
        }

        for (int at = 0; at < _fading.Count; at++)
        {
            if (_fading[at].Sentry == sentry.Index)
            {
                _fading[at] = Leave(_fading[at]);
            }
        }

        SentryShield Leave(SentryShield shield) => shield with { Left = shield.Left ?? (sentry.AbsOrigin, sentry.AbsAngles) };
    }

    /// <summary>`C_SentrygunShield::ClientThink`'s `Release` (:782-786).</summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Think(float curtime)
    {
        for (int at = _fading.Count - 1; at >= 0; at--)
        {
            if (_fading[at].FadesFrom + FadeSeconds <= curtime)
            {
                _fading.RemoveAt(at);
            }
        }
    }

    /// <summary>Adds every shield to a frame's props.</summary>
    /// <param name="list">The client's entities, for where each sentry is.</param>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    /// <param name="into">The frame's props.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Fill(ClientEntityList list, float curtime, ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(into);

        foreach (SentryShield held in _held.Values)
        {
            Put(held, byte.MaxValue);
        }

        foreach (SentryShield fading in _fading)
        {
            float gone = Math.Max(curtime - fading.FadesFrom!.Value, 0f) / FadeSeconds;

            if (gone < 1f)
            {
                Put(fading, (byte)(byte.MaxValue * (1f - gone)));
            }
        }

        void Put(SentryShield shield, byte alpha)
        {
            ((float X, float Y, float Z) origin, (float Pitch, float Yaw, float Roll) angles) =
                shield.Left ?? (list.Get(shield.Sentry) is { } sentry ? (sentry.AbsOrigin, sentry.AbsAngles) : default);

            into.Add(new SceneProp(
                shield.Index,
                Model,
                SceneModelKind.Studio,
                new ScenePose
                {
                    X = origin.X,
                    Y = origin.Y,
                    Z = origin.Z,
                    Pitch = angles.Pitch,
                    Yaw = angles.Yaw,
                    Roll = angles.Roll,
                    Scale = 1f,
                    Skin = shield.Skin,
                    RenderAlpha = alpha,
                    RenderMode = shield.FadesFrom is null ? 0 : TransTexture,
                    NoShadow = true,
                    NoReceiveShadow = true,
                },
                FirstTick: shield.Made));
        }
    }
}
