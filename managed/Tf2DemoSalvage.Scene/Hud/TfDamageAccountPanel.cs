using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHealthAccountPanel` (tf_hud_account.cpp:303-412): what the local player heals himself by hitting, over his own health, B1309.</summary>
/// <remarks>The same event of anyone else is a `healthgained_*` or `healthlost_*` particle, and no number.</remarks>
/// <param name="viewport">The viewport.</param>
public sealed class TfHealthAccountPanel(VguiPanel viewport) : TfAccountPanel(viewport, "CHealthAccountPanel", "resource/UI/HudHealthAccount.res")
{
    /// <summary>The event of the numbers; `building_healed` is a particle's.</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>(["player_healonhit"], StringComparer.Ordinal);

    /// <inheritdoc/>
    public override string ClassName => "CHealthAccountPanel";

    /// <summary>`FireGameEvent` (:315).</summary>
    /// <param name="fired">The event.</param>
    public void HandleGameEvent(HudGameEvent fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (fired.Event.GetInt("entindex") == fired.LocalPlayerIndex)
        {
            int amount = fired.Event.GetInt("amount");
            Add(amount, HealingColor(amount), fired);
        }
    }
}

/// <summary>What a hit or a kill of the local player's sounds like (`DisplayDamageFeedback`, tf_hud_account.cpp:582-616).</summary>
/// <param name="Script">The soundscript entry.</param>
/// <param name="Volume">The volume, in place of the entry's.</param>
/// <param name="Pitch">The pitch, in place of the entry's.</param>
public readonly record struct TfHitSound(string Script, float Volume, int Pitch);

/// <summary>
/// `CDamageAccountPanel` (tf_hud_account.cpp:493-971): the damage the local player does over whoever he does it to, the healing over whom he heals, the
/// points beside what earned them, and the sound of a hit, B1309.
/// </summary>
/// <remarks>
/// **A demo shows its recorder's, with the watcher's own settings.** SourceTV's local player is never alive (`IsAlive()`), so there are none there.
/// **Not here:** `hud_damagemeter`, damage by the second, a cheat's.
/// </remarks>
public sealed class TfDamageAccountPanel(VguiPanel viewport) : TfAccountPanel(viewport, "CDamageAccountPanel", "resource/UI/HudDamageAccount.res")
{
    private const string CombatText = "hud_combattext", CombatTextHealing = "hud_combattext_healing";

    /// <summary>`TF_CLASS_MEDIC`.</summary>
    private const int Medic = 5;

    /// <summary>`VEC_HULL_MAX.z`.</summary>
    private const float HullTop = 82f;

    /// <summary>How far a number rises: over a player or a building, and beside what earned points.</summary>
    private const int Rise = 32, PointsRise = 16;

    /// <summary>`kBonusEffect_None`, and which of `g_BonusEffects` have the large letters (c_tf_player.cpp:273-283): the splash and none have not.</summary>
    private const int NoBonusEffect = 4;

    private static readonly bool[] LargeText = [true, true, true, false, false, true, true];

    /// <summary>`g_HitSounds` and `g_LastHitSounds` (:147-171), without `Player.HitSound` and `Player.KillSound`.</summary>
    private static readonly string[] Sounds = ["DefaultDing", "Electro", "Notes", "Percussion", "Retro", "Space", "Beepo", "Vortex", "Squasher"];

    // `m_flLastDingTime`.
    private float _lastDing;

    /// <summary>The events it listens for (:499-503).</summary>
    public static IReadOnlySet<string> ListensFor { get; } =
        new HashSet<string>(["player_hurt", "npc_hurt", "player_healed", "player_bonuspoints", "building_healed"], StringComparer.Ordinal);

    /// <inheritdoc/>
    public override string ClassName => "CDamageAccountPanel";

    /// <summary>Plays a hit's sound; null where nothing sounds.</summary>
    public Action<TfHitSound>? HitSound { get; set; }

    /// <summary>`FireGameEvent` (:675-820).</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The state with the ConVars of the event's tick.</param>
    public void HandleGameEvent(HudGameEvent fired, HudState state)
    {
        ArgumentNullException.ThrowIfNull(fired);

        SceneGameEvent told = fired.Event;

        switch (told.Name)
        {
            case "player_hurt":
                int effect = told.GetInt("bonuseffect", NoBonusEffect);
                bool large = effect == NoBonusEffect
                    ? told.GetInt("crit") != 0 || told.GetInt("minicrit") != 0
                    : effect >= 0 && effect < LargeText.Length && LargeText[effect];
                Hurt(fired, state, told.PlayerForUserId(told.GetInt("attacker")), told.PlayerForUserId(told.GetInt("userid")), large);
                break;
            case "npc_hurt":
                Hurt(fired, state, told.PlayerForUserId(told.GetInt("attacker_player")), told.GetInt("entindex"), told.GetInt("crit") != 0);
                break;
            case "player_healed" when Heals(state) && told.PlayerForUserId(told.GetInt("healer")) == fired.LocalPlayerIndex:
                Over(fired, state, told.PlayerForUserId(told.GetInt("patient")), told.GetInt("amount"));
                break;
            case "player_bonuspoints" when state.ConVars.GetBool(CombatText) && told.GetInt("player_entindex") == fired.LocalPlayerIndex:
                Points(fired, state, told.GetInt("source_entindex"), told.GetInt("points") / 10);
                break;
            case "building_healed" when Heals(state) && told.GetInt("healer") == fired.LocalPlayerIndex:
                Repaired(fired, state, told.GetInt("building"), told.GetInt("amount"));
                break;
            default:
                break;
        }
    }

    /// <inheritdoc/>
    public override void SeekReset()
    {
        base.SeekReset();
        _lastDing = 0f;
    }

    /// <inheritdoc/>
    protected override bool HiddenByMode(HudState state) => false;

    private static bool Heals(HudState state) => state.ConVars.GetBool(CombatText) && state.ConVars.GetBool(CombatTextHealing);

    /// <summary>`DisplayDamageFeedback` (:525-670): his own damage, and to a medic that of whom he heals.</summary>
    private void Hurt(HudGameEvent fired, HudState state, int attacker, int victim, bool large)
    {
        int damage = fired.Event.GetInt("damageamount");

        if (damage <= 0 || Local(fired) is not { } local || attacker == 0 || PlaceOf(fired, state, victim) is not { } place)
        {
            return;
        }

        bool mine = attacker == local.EntityIndex;

        if (!mine && !(local.PlayerClass == Medic && local.ActiveMedigun?.HealTarget == attacker))
        {
            return;
        }

        bool feigns = false;

        // One the client has dormant is as it last had him, as `C_TFPlayer` stays.
        if ((fired.Player(victim) is { } seen ? HudHeldPlayer.Of(seen) : place.Player) is { } hurt)
        {
            if (victim == attacker)
            {
                return;
            }

            // "Don't show damage on stealthed and/or disguised enemy spies", but on one about to feign his death, who is to seem killed.
            // `HasFeignDeath()` of his watch (:552) goes without saying: the server sets the flag for a Dead Ringer alone (tf_weapon_invis.cpp:230, :300).
            if (hurt.PlayerClass == Disguise.SpyClass && hurt.Team != local.Team)
            {
                feigns = place.FeignDeathReady;

                if (!feigns && (hurt.DisguiseTeam == local.Team || hurt.Stealthed))
                {
                    return;
                }
            }
        }

        if (mine)
        {
            // "DamagedPlayer" (:571), empty in TF2's own scripts, is where a custom HUD hangs its hit marker.
            HudViewport.Of(this)?.Animations.StartAnimationSequence("DamagedPlayer");
            Ding(state, damage, killed: fired.Event.GetInt("health") <= 0 || feigns, fired.CurTime);
        }

        // "Ignore damage events on targets that we can't see, so it's not a cheat", from his eye as the event found him, so a seek hears it alike (D270).
        // **Interpolated:** `MainViewOrigin()` is the last frame's, which a kick or a smoothed step moves off it.
        Vector3 eye = new(local.X, local.Y, local.Z + (local.ViewOffsetZ ?? PlayerEye.Standing(local.PlayerClass ?? 0)));

        if (!state.ConVars.GetBool(CombatText) || state.NoBrushBetween?.Invoke(place.Center, eye) == false)
        {
            return;
        }

        if (Add(-damage, DamageColor(state), fired) is { } number)
        {
            number.PutInWorld(place.Origin, HullTop * place.Scale, near: true, new Vector3(local.X, local.Y, local.Z), Rise);
            number.Source = victim;
            number.BatchWindow = state.ConVars.GetBool("hud_combattext_batching") ? state.ConVars.GetFloat("hud_combattext_batching_window") : 0f;
            number.Large = large;
        }
    }

    /// <summary>`GetColor` of `ACCOUNT_DELTA_DAMAGE` (:1051), the watcher's own.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>The color.</returns>
    internal static (byte Red, byte Green, byte Blue, byte Alpha) DamageColor(HudState state) =>
        ((byte)state.ConVars.GetInt("hud_combattext_red"), (byte)state.ConVars.GetInt("hud_combattext_green"), (byte)state.ConVars.GetInt("hud_combattext_blue"), 255);

    /// <summary>`player_healed` (:710-746): over the patient.</summary>
    private void Over(HudGameEvent fired, HudState state, int patient, int amount)
    {
        if (Local(fired) is { } local && patient != 0 && PlaceOf(fired, state, patient) is { } place && Add(amount, HealingColor(amount), fired) is { } number)
        {
            number.PutInWorld(place.Origin, HullTop * place.Scale, near: true, new Vector3(local.X, local.Y, local.Z), Rise);
        }
    }

    /// <summary>`building_healed` (:785-819): 64 over the building's foot.</summary>
    private void Repaired(HudGameEvent fired, HudState state, int building, int amount)
    {
        if (Local(fired) is { } local && PlaceOf(fired, state, building) is { } place && Add(amount, HealingColor(amount), fired) is { } number)
        {
            number.PutInWorld(place.Origin, 64f, near: true, new Vector3(local.X, local.Y, local.Z), Rise);
        }
    }

    /// <summary>`player_bonuspoints` (:747-784): over a player who earned them for him, at the foot of anything else.</summary>
    private void Points(HudGameEvent fired, HudState state, int source, int points)
    {
        if (points != 0 && Local(fired) is { } local && PlaceOf(fired, state, source) is { } place && Add(points, GetColor("EventColor"), fired) is { } number)
        {
            bool player = place.Player is not null || fired.Player(source) is not null;
            number.PutInWorld(place.Origin, player ? HullTop * place.Scale : 0f, near: player, new Vector3(local.X, local.Y, local.Z), PointsRise);
        }
    }

    /// <summary>An entity as the event found it: a player as its packet left him, anything else as the client has it.</summary>
    private static HudEntityPlace? PlaceOf(HudGameEvent fired, HudState state, int index)
    {
        if (index <= 0 || state.PlaceOf?.Invoke(index) is not { } place)
        {
            return null;
        }

        return fired.Player(index) is { } player ? place with { Origin = new Vector3(player.X, player.Y, player.Z), Center = place.Center - place.Origin + new Vector3(player.X, player.Y, player.Z) } : place;
    }

    /// <summary>`Play hitbeeps` (:582-616): a kill's where that is on, whatever the wait; else a hit's.</summary>
    private void Ding(HudState state, int damage, bool killed, float curTime)
    {
        bool hits = state.ConVars.GetBool("tf_dingalingaling");
        bool kills = state.ConVars.GetBool("tf_dingalingaling_lasthit");
        float wait = state.ConVars.GetFloat("tf_dingalingaling_repeat_delay");

        if (kills && killed)
        {
            _lastDing = 0f;
        }

        if ((!hits && !kills) || !(curTime > _lastDing + wait || wait is 0f))
        {
            return;
        }

        _lastDing = curTime;
        bool kill = kills && killed;

        if (kill || hits)
        {
            string of = kill ? "tf_dingaling_lasthit" : "tf_dingaling";
            int which = state.ConVars.GetInt(kill ? "tf_dingalingaling_last_effect" : "tf_dingalingaling_effect");
            HitSound?.Invoke(new TfHitSound(
                (kill ? "Player.KillSound" : "Player.HitSound") + Sounds[Math.Clamp(which, 0, Sounds.Length - 1)],
                state.ConVars.GetFloat(of + "_volume"),
                (int)PitchOf(state, damage, kill, of)));
        }
    }

    /// <summary>`GetPitchFromDamage` (:128-140): from 10 damage to 150, or the one asked for. **A kill with none asked for its own takes the hit's.**</summary>
    private static float PitchOf(HudState state, int damage, bool kill, string of)
    {
        if (kill && state.ConVars.GetInt("tf_dingaling_lasthit_pitch_override") > 0)
        {
            return state.ConVars.GetFloat("tf_dingaling_lasthit_pitch_override");
        }

        return state.ConVars.GetInt("tf_dingaling_pitch_override") > 0
            ? state.ConVars.GetFloat("tf_dingaling_pitch_override")
            : TfHudRobotDestruction.RemapValClamped(damage, 10f, 150f, state.ConVars.GetInt(of + "_pitchmindmg"), state.ConVars.GetInt(of + "_pitchmaxdmg"));
    }
}

/// <summary>An entity's place as a HUD event asks for it, alive or not, sent or not (`C_BaseEntity`).</summary>
/// <param name="Origin">`GetAbsOrigin()`.</param>
/// <param name="Center">`WorldSpaceCenter()`.</param>
/// <param name="Scale">`GetModelScale()`.</param>
/// <param name="FeignDeathReady">`m_Shared.IsFeignDeathReady()`; false for no player.</param>
public readonly record struct HudEntityPlace(Vector3 Origin, Vector3 Center, float Scale, bool FeignDeathReady)
{
    /// <summary>Him, where it is a player.</summary>
    public HudHeldPlayer? Player { get; init; }
}

/// <summary>What a hit's number asks of a `C_TFPlayer`, dormant or not.</summary>
/// <param name="PlayerClass">`GetPlayerClass()`.</param>
/// <param name="Team">`GetTeamNumber()`.</param>
/// <param name="DisguiseTeam">`m_Shared.GetDisguiseTeam()`.</param>
/// <param name="Stealthed">`m_Shared.IsStealthed()`.</param>
public readonly record struct HudHeldPlayer(int PlayerClass, int Team, int DisguiseTeam, bool Stealthed)
{
    /// <summary>Of a player of the frame.</summary>
    /// <param name="player">The player.</param>
    /// <returns>It.</returns>
    public static HudHeldPlayer Of(ScenePlayer player) => new(player.PlayerClass ?? 0, player.Team ?? 0, player.DisguiseTeam ?? 0, player.Conditions.IsStealthed);
}
