using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What `DT_ObjectSentrygun` sends of a Wrangler.</summary>
/// <param name="Controlled">`m_bPlayerControlled`.</param>
/// <param name="ShieldLevel">`m_nShieldLevel`, or an old demo's `m_bShielded` as 1 (`c_obj_sentrygun.cpp:24-28`, `:46`).</param>
/// <param name="UpgradeLevel">`m_iUpgradeLevel`.</param>
/// <param name="Enemy">`m_hEnemy`, the handle: under a Wrangler the dot of its laser.</param>
/// <param name="AutoAim">`m_hAutoAimTarget`, the handle.</param>
public readonly record struct SentrySent(bool Controlled, int ShieldLevel, int UpgradeLevel, int? Enemy, int? AutoAim);

/// <summary>`C_ObjectSentrygun`'s laser and shield while a Wrangler has it (`c_obj_sentrygun.cpp:145-369`, `:408-456`, B1310).</summary>
/// <remarks>
/// <code>
/// OnDataChanged   the base's, another level → CreateLaserBeam (:126)
///                 m_bPlayerControlled changed, or woken → CreateLaserBeam or DestroyLaserBeam
///                 m_nShieldLevel changed, or woken → CreateShield or DestroyShield
/// laser           laser_sight_beam at laser_origin, point 2 its team's color;  destroyed with its particles
/// shield          the model (<see cref="SentryShields"/>), and turret_shield 30 over its origin, point 1 its team's color;  stopped
/// ClientThink     an enemy and a builder there → a line from the muzzle to the enemy's middle, or to three quarters of the auto-aimed one's eyes,
///                 past the builder's team;  point 1 goes 25 · frametime of the way from where it was to where that ends
/// SetDormant      woken with a shield → both made again
/// </code>
/// **Point 1 starts from the world's origin** the first time a sentry is wrangled, as `m_vecLaserBeamPos` is never set before, and a beam with no enemy
/// yet ends there. *Not here*: the near miss, whose call is commented out (:452).
/// </remarks>
public sealed class ClientSentry
{
    /// <summary>`PATTACH_ABSORIGIN_FOLLOW` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOriginFollow = 1, PointFollow = 4;

    /// <summary>`Vector( 0, 0, 30 )`.</summary>
    private const float ShieldRaised = 30f;

    /// <summary>`gpGlobals->frametime * 25.f`.</summary>
    private const float BeamRate = 25f;

    private const string Laser = "laser_sight_beam", Glow = "turret_shield";

    /// <summary>Both, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } = [Laser, Glow];

    /// <summary>What its last packet sent.</summary>
    public SentrySent Sent { get; internal set; }

    /// <summary>Control point 1 of its beam.</summary>
    public Vector3 LaserEnd { get; private set; }

    /// <summary>Whether it holds a beam, drawn or not: `m_hLaserBeamEffect`, and with it `CLIENT_THINK_ALWAYS` (:279, :301).</summary>
    internal bool Aims { get; private set; }

    /// <summary>`m_vecLaserBeamPos`.</summary>
    private Vector3 _beam;

    /// <summary>`m_hLaserBeamEffect` and `m_hShieldEffect`, by their places in the feed.</summary>
    private int? _laser, _glow;

    private bool _oldControlled, _recreate;
    private int _oldShield, _oldLevel;

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state) => Sent = new SentrySent(
        state.Integer("DT_ObjectSentrygun.m_bPlayerControlled") is > 0,
        state.Integer("DT_ObjectSentrygun.m_nShieldLevel") ?? (state.Integer("DT_ObjectSentrygun.m_bShielded") is > 0 ? 1 : 0),
        state.Integer("DT_BaseObject.m_iUpgradeLevel") ?? 0,
        state.Integer("DT_ObjectSentrygun.m_hEnemy"),
        state.Integer("DT_ObjectSentrygun.m_hAutoAimTarget"));

    /// <summary>`SetDormant( false )` (:310).</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sentry">The sentry.</param>
    internal void Awake(ClientEntityList list, ClientEntity sentry) => _recreate |= list.SentryShields.Holds(sentry.Index);

    /// <summary>`OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sentry">The sentry.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity sentry, float curtime)
    {
        if (Sent.UpgradeLevel != _oldLevel)
        {
            _oldLevel = Sent.UpgradeLevel;
            CreateLaser(list, sentry);
        }

        if (Sent.Controlled != _oldControlled || _recreate)
        {
            _oldControlled = Sent.Controlled;

            if (Sent.Controlled)
            {
                CreateLaser(list, sentry);
            }
            else
            {
                DestroyLaser(list, sentry);
            }
        }

        if (Sent.ShieldLevel != _oldShield || _recreate)
        {
            _oldShield = Sent.ShieldLevel;

            if (Sent.ShieldLevel > 0)
            {
                CreateShield(list, sentry, curtime);
            }
            else
            {
                DestroyShield(list, sentry, curtime);
            }
        }

        _recreate = false;
    }

    /// <summary>`ClientThink`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sentry">The sentry.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="resolve">`CHandle::Get`.</param>
    /// <param name="ends">Where a sentry's line to its enemy, or to the player it aims itself at, ends; null for no map.</param>
    internal void Think(
        ClientEntityList list, ClientEntity sentry, float frameTime, Func<int?, int?> resolve, Func<ClientEntity, ClientEntity, ClientEntity?, Vector3?>? ends)
    {
        if (!Aims || Held(Sent.Enemy) is not { } enemy || sentry.Builder is not { } builder || list.Get(builder) is null ||
            ends?.Invoke(sentry, enemy, Held(Sent.AutoAim)) is not { } end)
        {
            return;
        }

        _beam += frameTime * BeamRate * (end - _beam);
        LaserEnd = _beam;

        ClientEntity? Held(int? handle) => resolve(handle) is { } index ? list.Get(index) : null;
    }

    /// <summary>`UpdateOnRemove` (:76-83).</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sentry">The sentry.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Removed(ClientEntityList list, ClientEntity sentry, float curtime)
    {
        DestroyLaser(list, sentry);
        DestroyShield(list, sentry, curtime);
        list.SentryShields.Unlink(sentry);
    }

    private void CreateLaser(ClientEntityList list, ClientEntity sentry)
    {
        if (!Sent.Controlled)
        {
            return;
        }

        DestroyLaser(list, sentry);
        (Aims, LaserEnd) = (true, Vector3.Zero);

        // `LookupAttachment` answers 0 for none, at which `Create` answers an effect that is never drawn: the sentry thinks all the same (:273-279).
        if (sentry.Model?.LookupAttachment?.Invoke("laser_origin") is > 0 and int at)
        {
            _laser = list.Particles.Create(
                sentry.Index, Laser, PointFollow, at, list.FrameTick, whoeverWatches: true, laser: sentry.Team == SceneTeams.Blu ? (0f, 0f, 255f) : (255f, 0f, 0f));
        }
    }

    private void DestroyLaser(ClientEntityList list, ClientEntity sentry)
    {
        Aims = false;

        if (_laser is { } beam)
        {
            list.Particles.DestroyCreated(sentry.Index, beam, list.FrameTick);
            _laser = null;
        }
    }

    private void CreateShield(ClientEntityList list, ClientEntity sentry, float curtime)
    {
        DestroyShield(list, sentry, curtime);
        list.SentryShields.Create(list, sentry);
        _glow = list.Particles.Create(
            sentry.Index, Glow, AbsOriginFollow, -1, list.FrameTick, whoeverWatches: true, raised: ShieldRaised,
            color: sentry.Team == SceneTeams.Blu ? (50f, 150f, 255f) : (255f, 50f, 50f));
    }

    private void DestroyShield(ClientEntityList list, ClientEntity sentry, float curtime)
    {
        list.SentryShields.Destroy(sentry, curtime);

        if (_glow is { } glow)
        {
            list.Particles.StopCreated(sentry.Index, glow, list.FrameTick);
            _glow = null;
        }
    }
}
