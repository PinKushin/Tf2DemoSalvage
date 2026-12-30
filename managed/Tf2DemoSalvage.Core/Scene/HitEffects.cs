using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The words over a player who is hit, "CRITICAL HIT!!!" and its like, and their sounds: `C_TFPlayer::FireGameEvent`'s `player_hurt`
/// (`c_tf_player.cpp:10854-10973`); and the numbers over one who is healed by his hits (`CHealthAccountPanel`, `tf_hud_account.cpp:320-396`; B1308).
/// </summary>
/// <remarks>
/// <code>
/// player_hurt, by the local player's listener:
///   bonuseffect, or for 4, none: minicrit, then crit;  none still, or unknown → nothing
///   the attacker and the victim both found;  a disguised victim only with showdisguisedcrit;  none for a crit on a carrier of Resist
///   allseecrit → text and sound for the attacker's whole team
///   for a team and not the local player's own hit: 0.5 s between two of a kind on one victim
///   text, for whom the filter says: at the victim's head; none while hud_combattext is on and hud_combattext_doesnt_block_overhead_text off
///   sound, for whom the filter says: the attacker in his own ears, anyone else from the victim
/// player_healonhit, for anyone but the local player: healthgained_red or _blu at his head once, by how much and whether he is a giant
/// building_healed: healthgained_red_large or _blu_large 32 over it
/// </code>
/// A SourceTV client's local player is a spectator who hits nobody, so only its healed ones show there.
/// </remarks>
public sealed class HitEffects
{
    /// <summary>`kBonusEffect_Crit`, `_MiniCrit`, `_None`.</summary>
    private const int Crit = 0, MiniCrit = 1, None = 4;

    /// <summary>`PATTACH_ABSORIGIN`, `PATTACH_POINT`, `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOrigin = 0, Point = 3, PointFollow = 4;

    /// <summary>`TF_COND_RUNE_RESIST`.</summary>
    private const int RuneResist = 93;

    /// <summary>`Vector( 0, 0, 32 )`.</summary>
    private const float OverABuilding = 32f;

    private const string CombatText = "hud_combattext", DoesNotBlock = "hud_combattext_doesnt_block_overhead_text";

    /// <summary>`g_BonusEffects` (`c_tf_player.cpp:273-283`), by `EAttackBonusEffects_t`: `BothTeams` is `kEffectFilter_BothTeams`, else the attacker alone.</summary>
    private static readonly (string? Sound, string? Text, bool AtHead, bool BothTeams)[] Effects =
    [
        ("TFPlayer.CritHit", "crit_text", true, false),
        ("TFPlayer.CritHitMini", "minicrit_text", true, false),
        ("TFPlayer.DoubleDonk", "doubledonk_text", true, true),
        (null, "sploosh_text", true, true),
        (null, null, true, false),
        (null, "dragons_fury_effect", false, false),
        ("TFPlayer.Stomp", "stomp_text", true, true),
    ];

    /// <summary>Every system named here, which a map loads whether or not the demo's table lists it.</summary>
    public static IReadOnlyList<string> Systems { get; } =
    [
        "crit_text", "minicrit_text", "doubledonk_text", "sploosh_text", "dragons_fury_effect", "stomp_text",
        "healthlost_red", "healthlost_blu", "healthgained_red", "healthgained_blu", "healthgained_red_large", "healthgained_blu_large",
        "healthgained_red_giant", "healthgained_blu_giant", "achieved",
    ];

    /// <summary>`m_flNextAchievementAnnounceTime`, by player.</summary>
    private readonly Dictionary<int, float> _nextAchievement = [];

    /// <summary>`m_flNextMiniCritEffectTime`, by victim and effect.</summary>
    private readonly Dictionary<(int Victim, int Effect), float> _next = [];

    /// <summary>A player's `m_flNextMiniCritEffectTime` goes with him.</summary>
    /// <param name="player">His entity's index.</param>
    internal void Removed(int player)
    {
        _nextAchievement.Remove(player);

        for (int effect = 0; effect < Effects.Length; effect++)
        {
            _next.Remove((player, effect));
        }
    }

    /// <summary>An event, as its packet is read.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="heard">The event.</param>
    internal void Hear(ClientEntityList list, SceneGameEvent heard)
    {
        switch (heard.Name)
        {
            case "player_hurt":
                Hurt(list, heard);
                break;

            case "player_healonhit":
                Healed(list, heard.GetInt("entindex"), heard.GetInt("amount"));
                break;

            case "achievement_earned" when list.PlayerAt(heard.GetInt("player")) is { IsDormant: false } proud:
                float now = heard.World?.CurTime ?? 0f;

                // `ShouldAnnounceAchievement`: ten seconds since his last (`clientmode_shared.cpp:1272-1283`, `c_tf_player.cpp:9983`).
                if (!_nextAchievement.TryGetValue(proud.Index, out float after) || after < now)
                {
                    _nextAchievement[proud.Index] = now + 10f;

                    if (proud.Index != list.LocalPlayer && proud.LifeState == 0)
                    {
                        Create(list, proud, "achieved", PointFollow);
                    }

                    list.AddOwnSound(new OwnSound(proud.Index, string.Empty, "Achievement.Earned") { FromWeapon = true, Phase = ClientSoundPhase.Network });
                }

                break;

            case "building_healed" when list.Get(heard.GetInt("building")) is { } building:
                (float x, float y, float z) = building.AbsOrigin;
                list.Particles.Create(
                    building.Index, building.Team == SceneTeams.Red ? "healthgained_red_large" : "healthgained_blu_large", AbsOrigin, -1, list.FrameTick,
                    at: ((x, y, z + OverABuilding), building.AbsAngles), whoeverWatches: true);
                break;

            default:
                break;
        }
    }

    private void Hurt(ClientEntityList list, SceneGameEvent heard)
    {
        int effect = heard.GetInt("bonuseffect", None);

        if (effect == None)
        {
            effect = heard.GetInt("minicrit") != 0 ? MiniCrit : effect;
            effect = heard.GetInt("crit") != 0 ? Crit : effect;
        }

        if (effect is None or < 0 || effect >= Effects.Length || list.PlayerAt(list.LocalPlayer) is not { } local ||
            list.PlayerAt(heard.PlayerForUserId(heard.GetInt("attacker"))) is not { } attacker ||
            list.PlayerAt(heard.PlayerForUserId(heard.GetInt("userid"))) is not { } victim ||
            (victim.Conditions.Has(PlayerConditions.Disguised) && heard.GetInt("showdisguisedcrit") == 0) ||
            (victim.Conditions.Has(RuneResist) && effect is Crit or MiniCrit))
        {
            return;
        }

        (string? sound, string? text, bool atHead, bool bothTeams) = Effects[effect];
        bool allSee = heard.GetInt("allseecrit") != 0;
        bool own = attacker == local;

        if ((allSee || bothTeams) && !own)
        {
            float now = heard.World?.CurTime ?? 0f;

            if (_next.TryGetValue((victim.Index, effect), out float next) && now <= next)
            {
                return;
            }

            _next[(victim.Index, effect)] = now + 0.5f;
        }

        bool seen = own || (allSee && attacker.Team == local.Team) ||
            (!allSee && bothTeams && (attacker.Team == local.Team || victim.Team == local.Team));

        if (!seen)
        {
            return;
        }

        if (text is not null && !(IsOn(list, CombatText) && !IsOn(list, DoesNotBlock)))
        {
            Create(list, victim, text, atHead ? PointFollow : AbsOrigin);
        }

        if (sound is not null)
        {
            list.AddOwnSound(new OwnSound((own ? attacker : victim).Index, string.Empty, sound) { FromWeapon = true, Phase = ClientSoundPhase.Network });
        }
    }

    /// <summary>`CHealthAccountPanel::FireGameEvent`'s `player_healonhit`, for one who is not the local player.</summary>
    private static void Healed(ClientEntityList list, int player, int amount)
    {
        if (list.PlayerAt(player) is not { IsDormant: false } healed || healed.Index == list.LocalPlayer || list.Get(list.LocalPlayer) is not { } local)
        {
            return;
        }

        PlayerConditions conditions = healed.Conditions;
        bool sneaks = local.Team != healed.Team && healed.PlayerClass == LoserState.Spy &&
            (conditions.IsStealthed || (conditions.Has(PlayerConditions.Disguised) && healed.DisguiseTeam == local.Team));
        int? shown = sneaks ? local.Team : healed.Team;
        string team = shown == SceneTeams.Red ? "red" : "blu";
        string size = (amount, healed.IsMiniBoss) switch
        {
            ( < 100, _) => string.Empty,
            (_, true) => "_giant",
            _ => "_large",
        };

        Create(list, healed, amount < 0 ? $"healthlost_{team}" : $"healthgained_{team}{size}", Point);
    }

    /// <summary>`ParticleProp()->Create` on a player, by name at his head: none where his model has no such place.</summary>
    private static void Create(ClientEntityList list, ClientEntity player, string system, int attach)
    {
        int? at = attach == AbsOrigin ? -1 : player.Model?.LookupAttachment?.Invoke("head");

        if (at is null or 0)
        {
            return;
        }

        list.Particles.Create(
            player.Index, system, attach, at.Value, list.FrameTick, at: attach == AbsOrigin ? (player.AbsOrigin, player.AbsAngles) : default,
            whoeverWatches: true);
    }

    /// <summary>A ConVar of the watcher's that is on unless he says otherwise.</summary>
    private static bool IsOn(ClientEntityList list, string conVar) => list.ClientConVars?.Invoke(conVar) is not { } value || LocalVisionFlags.IsTrue(value);
}
