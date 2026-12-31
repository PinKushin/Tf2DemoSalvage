using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What TF2's client gives a Halloween boss by itself (`tf/halloween/c_*.cpp`, B1343).</summary>
/// <remarks>
/// <code>
/// C_HeadlessHatman   a second after Spawn, once: halloween_boss_eye_glow at lefteye and at righteye, ghost_pumpkin on him   (c_headless_hatman.cpp:51-80)
///                    event 7001 → Halloween.HeadlessBossFootfalls, halloween_boss_foot_impact where he is; any other: nothing        (:92-101)
/// C_EyeballBoss      created: eyeboss_team_red, _blue, or for the map's own ghost_pumpkin and eyeboss_aura_calm            (c_eyeball_boss.cpp:83-124)
///                    the map's own, m_attitude moved → the aura stopped, eyeboss_aura_calm, _grumpy or _angry                       (:125-153)
///                    always: m_myAngles' forward += to m_lookAtSpot × 3 × frametime; that is his angles, drawn and absolute         (:157-188, :225)
///                    left_right and up_down = (int)( -50 × the target's share of his old right and up)                              (:191-207)
///                    FireEvent: nothing                                                                                             (:219-222)
/// C_Merasmus         m_bRevealed moved → merasmus_ambient_body or its end;  m_bIsDoingAOEAttack → merasmus_book_attack 16 off
///                    effect_hand_R;  m_bStunned → merasmus_dazed at head;  each stopped without                                (c_merasmus.cpp:86-142)
///                    GetSkin: 0 in the last two, else 1                                                                             (:145-148)
/// destructors        StopEmission of each
/// </code>
/// </remarks>
public sealed class ClientBoss
{
    /// <summary>`PATTACH_ABSORIGIN`, `PATTACH_ABSORIGIN_FOLLOW` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOrigin = 0, AbsOriginFollow = 1, PointFollow = 4;

    /// <summary>"footstep event", and `TF_TEAM_HALLOWEEN` (`tf_shareddefs.h`).</summary>
    private const int Footstep = 7001, TeamHalloween = 5;

    private const string EyeGlow = "halloween_boss_eye_glow", Ghost = "ghost_pumpkin", Impact = "halloween_boss_foot_impact";
    private const string TeamRed = "eyeboss_team_red", TeamBlue = "eyeboss_team_blue";
    private const string Ambient = "merasmus_ambient_body", Book = "merasmus_book_attack", Dazed = "merasmus_dazed";

    /// <summary>By `m_attitude`: `EYEBALL_CALM`, `EYEBALL_GRUMPY`, `EYEBALL_ANGRY`.</summary>
    private static readonly string[] Auras = ["eyeboss_aura_calm", "eyeboss_aura_grumpy", "eyeboss_aura_angry"];

    private readonly Kind _kind;

    /// <summary>`SetNextClientThink( gpGlobals->curtime + 1.0f )`; null once he has thought.</summary>
    private float? _nextThink;

    /// <summary>The effects that run, by which it is.</summary>
    private readonly Dictionary<string, int> _running = new(StringComparer.Ordinal);

    /// <summary>`m_myAngles`.</summary>
    private (float Pitch, float Yaw, float Roll) _angles;

    private Vector3 _lookAt;
    private int _attitude, _priorAttitude;
    private bool _attacks, _stunned, _revealed;

    private ClientBoss(Kind kind, float curtime)
    {
        _kind = kind;
        _nextThink = kind == Kind.Horsemann ? curtime + 1f : null;
    }

    private enum Kind
    {
        Horsemann,
        Monoculus,
        Merasmus,
    }

    /// <summary>The Horsemann's step, for the level's precache.</summary>
    public const string Footfalls = "Halloween.HeadlessBossFootfalls";

    /// <summary>The systems they make, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } = [EyeGlow, Ghost, Impact, TeamRed, TeamBlue, .. Auras, Ambient, Book, Dazed];

    /// <summary>`GetSkin()` where the class has its own, else null.</summary>
    public int? Skin => (_kind, _attacks || _stunned) switch
    {
        (Kind.Merasmus, true) => 0,
        (Kind.Merasmus, false) => 1,
        _ => null,
    };

    /// <summary>Whether the class's `FireEvent` leaves an event to nobody else.</summary>
    public bool KeepsEvents => _kind != Kind.Merasmus;

    /// <summary>One for a boss's class, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <param name="curtime">`gpGlobals->curtime`, at which it spawns.</param>
    /// <returns>It.</returns>
    internal static ClientBoss? For(string? className, float curtime) => className switch
    {
        "CHeadlessHatman" => new ClientBoss(Kind.Horsemann, curtime),
        "CEyeballBoss" => new ClientBoss(Kind.Monoculus, curtime),
        "CMerasmus" => new ClientBoss(Kind.Merasmus, curtime),
        _ => null,
    };

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        switch (_kind)
        {
            case Kind.Monoculus:
                if (state.Vector("DT_EyeballBoss.m_lookAtSpot") is { } spot)
                {
                    _lookAt = new Vector3(spot.X, spot.Y, spot.Z);
                }

                _attitude = state.Integer("DT_EyeballBoss.m_attitude") ?? 0;
                break;

            case Kind.Merasmus:
                _revealed = state.Integer("DT_Merasmus.m_bRevealed") is > 0;
                _attacks = state.Integer("DT_Merasmus.m_bIsDoingAOEAttack") is > 0;
                _stunned = state.Integer("DT_Merasmus.m_bStunned") is > 0;
                break;

            case Kind.Horsemann:
            default:
                break;
        }
    }

    /// <summary>`OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="boss">The boss.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity boss, bool created)
    {
        switch (_kind)
        {
            case Kind.Monoculus:
                Aura(list, boss, created);
                break;

            case Kind.Merasmus:
                Keep(list, boss, Ambient, _revealed, null);
                Keep(list, boss, Book, _attacks, "effect_hand_R");
                Keep(list, boss, Dazed, _stunned, "head");
                break;

            case Kind.Horsemann:
            default:
                break;
        }
    }

    /// <summary>His own facing again after a pause's `MoveToLastReceivedPosition`: his think runs on in it, with no frame time (`c_eyeball_boss.cpp:180-187`).</summary>
    /// <param name="boss">The boss.</param>
    internal void HoldPaused(ClientEntity boss)
    {
        if (_kind == Kind.Monoculus)
        {
            (boss.Angles[0], boss.Angles[1], boss.Angles[2]) = _angles;
        }
    }

    /// <summary>`ClientThink`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="boss">The boss.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    internal void Think(ClientEntityList list, ClientEntity boss, float curtime, float frameTime)
    {
        if (_kind == Kind.Monoculus)
        {
            Look(boss, frameTime);
        }
        else if (_nextThink is { } due && curtime >= due)
        {
            _nextThink = null;
            Start(list, boss, EyeGlow, "lefteye", EyeGlow);
            Start(list, boss, EyeGlow, "righteye", EyeGlow + "2");
            Start(list, boss, Ghost, null, Ghost);
        }
    }

    /// <summary>`FireEvent`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="boss">The boss.</param>
    /// <param name="fired">The event's number.</param>
    internal void FireEvent(ClientEntityList list, ClientEntity boss, int fired)
    {
        if (_kind == Kind.Horsemann && fired == Footstep)
        {
            list.AddOwnSound(new OwnSound(boss.Index, string.Empty, Footfalls) { FromWeapon = true });
            (float X, float Y, float Z) at = boss.AbsOrigin;
            list.Particles.Create(boss.Index, Impact, AbsOrigin, -1, list.FrameTick, at: (at, boss.AbsAngles), whoeverWatches: true);
        }
    }

    /// <summary>The destructor.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="boss">The boss.</param>
    internal void Removed(ClientEntityList list, ClientEntity boss)
    {
        foreach (int effect in _running.Values)
        {
            list.Particles.StopCreated(boss.Index, effect, list.FrameTick);
        }

        _running.Clear();
    }

    private void Aura(ClientEntityList list, ClientEntity boss, bool created)
    {
        if (created)
        {
            if (boss.Team is SceneTeams.Red or SceneTeams.Blu)
            {
                Start(list, boss, boss.Team == SceneTeams.Red ? TeamRed : TeamBlue, null, "aura");
            }
            else
            {
                Start(list, boss, Ghost, null, Ghost);
                Start(list, boss, Auras[0], null, "aura");
            }
        }
        else if (boss.Team == TeamHalloween && _attitude != _priorAttitude)
        {
            Stop(list, boss, "aura");

            if (_attitude >= 0 && _attitude < Auras.Length)
            {
                Start(list, boss, Auras[_attitude], null, "aura");
            }
        }

        // `OnPreDataChanged` of the next update.
        _priorAttitude = _attitude;
    }

    private void Look(ClientEntity boss, float frameTime)
    {
        (Vector3 forward, Vector3 right, Vector3 up) = Vectors(_angles);
        (float x, float y, float z) = boss.AbsOrigin;
        Vector3 center = new(x, y, z);

        // `WorldSpaceCenter()` of a NextBot, whose box is `SOLID_BBOX` and so never turned.
        if (boss.Collision is { } box)
        {
            center += new Vector3(box.Mins.X + box.Maxs.X, box.Mins.Y + box.Maxs.Y, box.Mins.Z + box.Maxs.Z) * 0.5f;
        }

        Vector3 toTarget = Unit(_lookAt - center);
        Vector3 ahead = Unit(forward + (toTarget * 3f * frameTime));

        // `VectorAngles( forward )` (`mathlib_base.cpp:1000-1028`), whose turns of 360 say the same.
        float straight = ahead.Z > 0f ? 270f : 90f;
        _angles = ahead is { X: 0f, Y: 0f }
            ? (straight, 0f, 0f)
            : (MathF.Atan2(-ahead.Z, MathF.Sqrt((ahead.X * ahead.X) + (ahead.Y * ahead.Y))) * (180f / MathF.PI), MathF.Atan2(ahead.Y, ahead.X) * (180f / MathF.PI), 0f);

        // `SetAbsAngles`: he hangs from nothing.
        (boss.Angles[0], boss.Angles[1], boss.Angles[2]) = _angles;

        if (boss.Model is { } model)
        {
            // `int angle`.
            PlayerAnimState.SetPoseParameter(boss, model, PlayerAnimState.LookupPoseParameter(model, "left_right"), (int)(-50f * Vector3.Dot(right, toTarget)));
            PlayerAnimState.SetPoseParameter(boss, model, PlayerAnimState.LookupPoseParameter(model, "up_down"), (int)(-50f * Vector3.Dot(up, toTarget)));
        }
    }

    /// <summary>`VectorNormalize`, which leaves zero.</summary>
    private static Vector3 Unit(Vector3 of) => of == Vector3.Zero ? of : Vector3.Normalize(of);

    /// <summary>`AngleVectors` (`mathlib_base.cpp`), at no roll, which `VectorAngles( forward )` gives none.</summary>
    private static (Vector3 Forward, Vector3 Right, Vector3 Up) Vectors((float Pitch, float Yaw, float Roll) angles)
    {
        (float sp, float cp) = MathF.SinCos(angles.Pitch * (MathF.PI / 180f));
        (float sy, float cy) = MathF.SinCos(angles.Yaw * (MathF.PI / 180f));

        return (new Vector3(cp * cy, cp * sy, -sp), new Vector3(sy, -cy, 0f), new Vector3(sp * cy, sp * sy, cp));
    }

    private void Keep(ClientEntityList list, ClientEntity boss, string system, bool wanted, string? attachment)
    {
        if (!wanted)
        {
            Stop(list, boss, system);
        }
        else if (!_running.ContainsKey(system))
        {
            Start(list, boss, system, attachment, system);
        }
    }

    private void Stop(ClientEntityList list, ClientEntity boss, string slot)
    {
        if (_running.Remove(slot, out int effect))
        {
            list.Particles.StopCreated(boss.Index, effect, list.FrameTick);
        }
    }

    /// <summary>`ParticleProp()->Create`, on him or at an attachment, without which there is none.</summary>
    private void Start(ClientEntityList list, ClientEntity boss, string system, string? attachment, string slot)
    {
        int at = attachment is null ? -1 : boss.Model?.LookupAttachment?.Invoke(attachment) ?? 0;

        if (at != 0)
        {
            _running[slot] = list.Particles.Create(
                boss.Index, system, attachment is null ? AbsOriginFollow : PointFollow, at, list.FrameTick, whoeverWatches: true,
                ahead: system == Book ? 16f : 0f);
        }
    }
}
