using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One shield round a sentry under a Wrangler: a `C_SentrygunShield` (`c_obj_sentrygun.h:33`, B1310).</summary>
/// <param name="Sentry">The sentry it follows.</param>
/// <param name="Made">The tick it was made.</param>
/// <param name="Skin">`m_nSkin`: 0 for RED, 1 for any other team.</param>
/// <param name="Faded">The tick it began to fade, or null.</param>
/// <param name="Left">Where it stood when it was unlinked from the sentry, and its angles; null while it follows.</param>
public readonly record struct SentryShield(
    int Sentry,
    int Made,
    int Skin,
    int? Faded = null,
    ((float X, float Y, float Z) Origin, (float Pitch, float Yaw, float Roll) Angles)? Left = null);

/// <summary>The shields the client puts round wrangled sentries, and those that fade (`c_obj_sentrygun.cpp:328-369`, `:761-803`, B1310).</summary>
/// <remarks>
/// <code>
/// CreateShield    sentry_shield.mdl, FollowEntity( the sentry, no bone merge ), its team, EF_NORECEIVESHADOW | EF_NOSHADOW
/// DestroyShield   StartFadeOut( 1 ): translucent, 255 · ( 1 − seconds since ), released at nothing; and let go of
/// </code>
/// A sentry that leaves the PVS is unlinked from it (`NotifyShouldTransmit`, `c_baseentity.cpp:2073`), and its shield stays drawn where it stood.
/// </remarks>
public sealed class SentryShields
{
    /// <summary>The shield's model.</summary>
    public const string Model = "models/buildables/sentry_shield.mdl";

    /// <summary>Where their entity indices start, after the karts' and their cages' (<see cref="HalloweenKart.FirstEntityIndex"/>).</summary>
    public const int FirstEntityIndex = HalloweenKart.FirstEntityIndex + 1024;

    /// <summary>Entities in a slot of made ticks, so a shield made while the last fades is another entity; all below the shells' first index.</summary>
    private const int EntitySlots = 2048, MadeSlots = 60;

    /// <summary>`kRenderTransTexture`.</summary>
    private const int TransTexture = 2;

    private readonly Dictionary<int, SentryShield> _held = [];
    private readonly List<SentryShield> _fading = [];

    /// <summary>`m_hShieldModel` is not null.</summary>
    /// <param name="sentry">The sentry's index.</param>
    /// <returns>Whether it has one.</returns>
    internal bool Holds(int sentry) => _held.ContainsKey(sentry);

    /// <summary>`CreateShield`'s model.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sentry">The sentry.</param>
    internal void Create(ClientEntityList list, ClientEntity sentry)
    {
        Destroy(list, sentry);
        _held[sentry.Index] = new SentryShield(sentry.Index, list.FrameTick, sentry.Team == SceneTeams.Red ? 0 : 1);
    }

    /// <summary>`DestroyShield`'s: `StartFadeOut( 1.0f )`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sentry">The sentry.</param>
    internal void Destroy(ClientEntityList list, ClientEntity sentry)
    {
        if (_held.Remove(sentry.Index, out SentryShield held))
        {
            // What faded long before is nothing now; a second is under a thousand ticks on any server.
            _fading.RemoveAll(old => old.Faded + 1000 < list.FrameTick);
            _fading.Add(held with { Faded = list.FrameTick });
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

    /// <summary>Adds every shield to a frame's props.</summary>
    /// <param name="list">The client's entities, for where each sentry is.</param>
    /// <param name="tick">The tick drawn.</param>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <param name="clock">The client's clock.</param>
    /// <param name="into">The frame's props.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Fill(ClientEntityList list, double tick, float intervalPerTick, ClientClock clock, ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(into);

        foreach (SentryShield held in _held.Values)
        {
            Put(held, byte.MaxValue);
        }

        foreach (SentryShield fading in _fading)
        {
            double gone = (clock.CurTickAt(tick) - clock.CurTickAt(fading.Faded!.Value)) * intervalPerTick;

            if (gone < 1d)
            {
                Put(fading, (byte)(byte.MaxValue * (1d - Math.Max(gone, 0d))));
            }
        }

        void Put(SentryShield shield, byte alpha)
        {
            if (shield.Left is null && list.Get(shield.Sentry) is null)
            {
                return;
            }

            ((float X, float Y, float Z) origin, (float Pitch, float Yaw, float Roll) angles) =
                shield.Left ?? (list.Get(shield.Sentry)!.AbsOrigin, list.Get(shield.Sentry)!.AbsAngles);

            into.Add(new SceneProp(
                FirstEntityIndex + shield.Sentry + (EntitySlots * (shield.Made % MadeSlots)),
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
                    RenderMode = shield.Faded is null ? 0 : TransTexture,
                    NoShadow = true,
                    NoReceiveShadow = true,
                },
                FirstTick: shield.Made));
        }
    }
}
