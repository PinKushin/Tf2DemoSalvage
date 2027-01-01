using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What `C_TFPlayer` itself puts on a player, no condition asking for it: his call for a medic (B1307), a spy's cigarette, his dive and his
/// coming up (B1308).
/// </summary>
/// <remarks>
/// <code>
/// OnDataChanged  m_bSaveMeParity changed → CreateSaveMeEffect()                                          (c_tf_player.cpp:4550-4554)
///                eyes under within 0.5 s of touching water → water_playerdive, its point 1 left where he is      (:4612-4630)
///                eyes were under and are out, not just spawned → water_playeremerge, its point 1 on him      (:4632-4638)
/// ClientThink    CanLightCigarette() → cig_smoke at cig_smoke, once; else stopped                             (:5976-5992, :5826-5868)
///                dead → water_playeremerge stopped                                                            (:5994-5998)
///                dead, or a disguised enemy with any cloak → StopSaveMeEffect( true )                        (:6000-6008)
/// CreateSaveMeEffect  recorder in his own eyes, a match's summary → none;  one not disguised as the other team, or cloaked → his team's
///                     eyes alone;  the last one stopped;  speech_mediccall at head, point 1 his health's share (:8138-8203)
/// OnRemoveDisguised   not predictable → StopSaveMeEffect( true )                                 (tf_player_shared.cpp:7236-7253)
/// </code>
/// *Interpolated*: any cloak is one of the cloaking conditions, since the host keeps no `m_flInvisibility`: smoke is back a moment early as a
/// spy uncloaks. The recorder's own call is made and not drawn from his eyes, where TF2 makes none in his first person (`:8141`): which view is
/// the watcher's choice, which nothing the client keeps may hang on (D270). It shows only where the view leaves his eyes within the bubble's life.
/// *Not built*: `player_calledformedic` takes an automatic sign off where its player's user id is the caller's entity index (tf_hud_mediccallers.cpp:504-520),
/// two numbers that have nothing to do with one another.
/// </remarks>
public sealed class PlayerEffects
{
    /// <summary>`PATTACH_ABSORIGIN_FOLLOW` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOriginFollow = 1, PointFollow = 4;

    /// <summary>`WL_Eyes`.</summary>
    private const int Eyes = 3;

    /// <summary>`FL_DUCKING`, and half the height of his hull standing and ducked (`VEC_HULL_MAX`, `VEC_DUCK_HULL_MAX`, `tf_gamerules.cpp`).</summary>
    private const int Ducking = 1 << 1;

    private const float HalfStanding = 41f, HalfDucked = 31f;

    private const string Cigarette = "cig_smoke", Dive = "water_playerdive", Emerge = "water_playeremerge";

    /// <summary>Every system named here, which a map loads whether or not the demo's table lists it.</summary>
    public static IReadOnlyList<string> Systems { get; } = ["speech_mediccall", "speech_mediccall_auto", Cigarette, Dive, Emerge];

    /// <summary>`m_pSaveMeEffect`, by its place in the feed.</summary>
    private int? _call;

    /// <summary>`m_bCigaretteSmokeActive`, `m_bWaterExitEffectActive`.</summary>
    private bool _smokes, _drips;

    /// <summary>`m_flWaterEntryTime`.</summary>
    private float _waterEntry;

    /// <summary>`m_iOldSpawnCounter`.</summary>
    private int? _spawn;

    /// <summary>`OnDataChanged`'s, before `m_Shared.OnDataChanged()`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <param name="maxHealth">`GetMaxHealth()`, the player resource's; null with none.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity player, int? maxHealth, float curtime)
    {
        if (player.SaveMeParity != player.OldSaveMeParity)
        {
            Call(list, player, maxHealth, curtime);
        }
    }

    /// <summary>`OnDataChanged`'s, after `m_Shared.OnDataChanged()`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void WaterChanged(ClientEntityList list, ClientEntity player, float curtime)
    {
        bool spawned = _spawn is { } spawn && spawn != player.SpawnCounter;
        _spawn = player.SpawnCounter;

        if (player.WaterLevel == player.OldWaterLevel)
        {
            return;
        }

        if (player.OldWaterLevel == 0)
        {
            _waterEntry = curtime;
        }

        if (player.WaterLevel == Eyes && curtime - _waterEntry < 0.5f)
        {
            // `WorldSpaceCenter()`, which `PATTACH_WORLDORIGIN` keeps.
            float half = (player.Flags & Ducking) != 0 ? HalfDucked : HalfStanding;

            list.Particles.Create(
                player.Index, Dive, AbsOriginFollow, -1, list.FrameTick, whoeverWatches: true,
                color: (player.AbsOrigin.X, player.AbsOrigin.Y, player.AbsOrigin.Z + half));
        }
        else if (player.OldWaterLevel == Eyes && player.WaterLevel < Eyes && !spawned)
        {
            list.Particles.Create(player.Index, Emerge, AbsOriginFollow, -1, list.FrameTick, points: [(1, player.Index)], whoeverWatches: true);
            _drips = true;
        }
    }

    /// <summary>`ClientThink`'s.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    internal void Think(ClientEntityList list, ClientEntity player)
    {
        bool dead = player.LifeState != 0;
        bool smokes = !dead && CanLight(list, player);

        if (_smokes && !smokes)
        {
            list.Particles.StopParticles(player.Index, Cigarette, null, list.FrameTick);
            _smokes = false;
        }
        else if (smokes && !_smokes && player.Model?.LookupAttachment?.Invoke(Cigarette) is > 0 and int lips)
        {
            list.Particles.Create(player.Index, Cigarette, PointFollow, lips, list.FrameTick);
            _smokes = true;
        }

        if (_drips && dead)
        {
            list.Particles.StopParticles(player.Index, Emerge, null, list.FrameTick);
            _drips = false;
        }

        if (_call is not null &&
            (dead || (player.Conditions.Has(PlayerConditions.Disguised) && IsEnemy(list, player) && player.Conditions.IsStealthed)))
        {
            StopCall(list, player);
        }
    }

    /// <summary>`StopSaveMeEffect( true )`: gone with its bubble.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    internal void StopCall(ClientEntityList list, ClientEntity player)
    {
        if (_call is { } call)
        {
            list.Particles.DestroyCreated(player.Index, call, list.FrameTick);
            _call = null;
        }
    }

    /// <summary>`CreateSaveMeEffect( nType )`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <param name="maxHealth">`GetMaxHealth()`; null with none.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="auto">`CALLER_TYPE_AUTO`: he is hurt and has not called (<see cref="ClientMedigun.UpdateAutoCallers"/>).</param>
    internal void Call(ClientEntityList list, ClientEntity player, int? maxHealth, float curtime, bool auto = false)
    {
        bool dressedUp = player.Conditions.Has(PlayerConditions.Disguised) && player.DisguiseTeam != player.Team && !player.Conditions.IsStealthed;

        if (list.GameRules.ShowMatchSummary || (!dressedUp && list.Get(list.LocalPlayer) is { } local && local.Team != player.Team))
        {
            return;
        }

        if (_call is { } last)
        {
            list.Particles.StopCreated(player.Index, last, list.FrameTick);
            _call = null;
        }

        if (auto)
        {
            list.AddOwnSound(new OwnSound(player.Index, string.Empty, "Medic.AutoCallerAnnounce") { FromWeapon = true, Phase = ClientSoundPhase.DataChanged });
        }

        if (player.Model?.LookupAttachment?.Invoke("head") is > 0 and int head)
        {
            float left = (float)player.Health / (maxHealth is > 0 and int most ? most : Math.Max(player.Health, 1));

            _call = list.Particles.Create(
                player.Index, auto ? "speech_mediccall_auto" : "speech_mediccall", PointFollow, head, list.FrameTick,
                whoeverWatches: player.Index != list.LocalPlayer, color: (left, left, left));

            // His own call makes none in his own eyes (`:8141`), where a recorder is.
            if (player.Index != list.LocalPlayer && list.Get(list.LocalPlayer) is { PlayerClass: Medic, LifeState: 0 })
            {
                list.MedicCallers = [.. list.MedicCallers, new MedicCaller(player.Index, curtime + 5f, auto)];
            }
        }
    }

    internal const int Medic = 5;

    /// <summary>`CanLightCigarette`, but that he lives, and the view from his eyes, which where the effect is drawn asks.</summary>
    private static bool CanLight(ClientEntityList list, ClientEntity player)
    {
        PlayerConditions conditions = player.Conditions;

        return player.PlayerClass == LoserState.Spy && player.Index != list.LocalPlayer && list.Get(list.LocalPlayer) is not null &&
            !(conditions.Has(PlayerConditions.Disguised) && IsEnemy(list, player) && player.DisguiseClass != LoserState.Spy) &&
            !(list.GameRules.MannVsMachine && player.Team == SceneTeams.Blu) &&
            !conditions.IsStealthed && !conditions.Has(PlayerConditions.Urine);
    }

    private static bool IsEnemy(ClientEntityList list, ClientEntity player) => ResistShields.IsEnemy(list, player);
}
