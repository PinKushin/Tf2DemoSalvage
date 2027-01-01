using System;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// The local player's killstreak eye state as `C_TFPlayer` keeps it — `m_pszEyeGlowEffectName`, `m_vEyeGlowColor1/2` —
/// set by `UpdateKillStreakEffects` (c_tf_player.cpp:10414-10610) when `ClientKillStreakBuffThink` (tf_player_shared.cpp:6520)
/// sees the streak or the weapon's slot change, or the player dead, and when stealth is added or removed (:7036, :7124).
/// </summary>
/// <remarks>
/// Only what `GetEyeGlowEffect`/`GetEyeGlowColor` read (c_tf_player.h:501-502). The effects in every player's own eyes in the world
/// are <see cref="KillStreakEyes"/>' (B1056), whose colors and system these are. The wearable fallback (:10457-10473) matches
/// `GetEquippedPositionForClass`, which reads SOC data (econ_item_view.h:321) a demo does not have, so it never matches here.
/// </remarks>
public sealed class TfKillStreakEyes
{
    private const int ClassDemoman = 4;

    private int _oldKillStreak;
    private int _oldKillStreakSlot;
    private bool _wasStealthed;

    /// <summary>`GetEyeGlowEffect()`: the system's name, or null.</summary>
    public string? EffectName { get; private set; }

    /// <summary>`m_vEyeGlowColor1` — `GetEyeGlowColor( true )`.</summary>
    public Vector3 Color1 { get; private set; }

    /// <summary>`m_vEyeGlowColor2` — `GetEyeGlowColor( false )`.</summary>
    public Vector3 Color2 { get; private set; }

    /// <summary>`ClientKillStreakBuffThink` plus the stealth add/remove calls, for the local player.</summary>
    /// <param name="player">The local player.</param>
    /// <param name="state">The game state, for a disguise target's streak.</param>
    /// <param name="schema">The item schema.</param>
    /// <param name="hook">`CALL_ATTRIB_HOOK_*_ON_OTHER( weapon, ... )`.</param>
    public void Think(ScenePlayer player, HudState state, ItemSchema schema, Func<ScenePlayer, SceneItem, string, float, float> hook)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(hook);

        int killStreak = player.KillStreak ?? 0;
        bool stealthed = player.Conditions.Has(PlayerConditions.Stealthed);

        if (stealthed != _wasStealthed)
        {
            // `OnAddStealthed` / `OnRemoveStealthed` (tf_player_shared.cpp:7036, :7124).
            _wasStealthed = stealthed;
            UpdateKillStreakEffects(killStreak, player, state, schema, hook);
        }

        int slot = player.ActiveWeaponItem() is { DefinitionIndex: { } definition }
            ? schema.LoadoutSlot(definition, player.PlayerClass ?? 0)
            : ItemSchema.LoadoutSlotPrimary;

        if (killStreak != _oldKillStreak || _oldKillStreakSlot != slot)
        {
            UpdateKillStreakEffects(killStreak, player, state, schema, hook);
            _oldKillStreak = killStreak;
            _oldKillStreakSlot = slot;
        }
        else if (!player.IsAlive)
        {
            UpdateKillStreakEffects(0, player, state, schema, hook);
        }
    }

    /// <summary>`C_TFPlayer::UpdateKillStreakEffects( iCount )` (c_tf_player.cpp:10414-10610), its eye-state half.</summary>
    private void UpdateKillStreakEffects(
        int count, ScenePlayer player, HudState state, ItemSchema schema, Func<ScenePlayer, SceneItem, string, float, float> hook)
    {
        if (player.ActiveWeaponItem() is not { } weapon)
        {
            return;
        }

        // "Disguised Spies, Use targets kill streak. Otherwise nothing" (:10434).
        if (player.Conditions.Has(PlayerConditions.Disguised))
        {
            count = player.DisguiseTarget is { } target && state.HeldPlayer(target) is { } disguiseTarget ? disguiseTarget.KillStreak ?? 0 : 0;
        }

        int effectIndex = AttributeHooks.RoundFloatToInt(hook(player, weapon, "killstreak_effect", 0f));
        int colorIndex = AttributeHooks.RoundFloatToInt(hook(player, weapon, "killstreak_idleeffect", 0f));

        if (colorIndex == 0 || effectIndex == 0)
        {
            EffectName = null;
            Color1 = Vector3.Zero;
            return;
        }

        if (KillStreakEyes.ColorsOf(colorIndex, player.Team == SceneTeams.Blu) is { } colors)
        {
            Color1 = new Vector3(colors.One.X, colors.One.Y, colors.One.Z);
            Color2 = new Vector3(colors.Two.X, colors.Two.Y, colors.Two.Z);
        }

        if (count < KillStreakEyes.MinKills || effectIndex < 0 || player.Conditions.Has(PlayerConditions.Stealthed))
        {
            EffectName = null;
            return;
        }

        // None found leaves the last one's name (:10570-10604).
        EffectName = schema.EyeGlow(effectIndex, count, player.Team ?? 0) ?? EffectName;
    }

    /// <summary>`C_TFPlayer::GetDemomanEyeEffectName( iDecapitations )` (c_tf_player.cpp:10370).</summary>
    /// <param name="decapitations">The heads taken.</param>
    /// <returns>The system, or null below one.</returns>
    public static string? DemomanEyeEffectName(int decapitations) => decapitations switch
    {
        < 1 => null,
        1 => "eye_powerup_green_lvl_1",
        2 => "eye_powerup_green_lvl_2",
        3 => "eye_powerup_green_lvl_3",
        _ => "eye_powerup_green_lvl_4",
    };

    /// <summary>`TF_CLASS_DEMOMAN`, whose left eye is the Eyelander's (tf_playermodelpanel.cpp:1742).</summary>
    internal const int Demoman = ClassDemoman;
}
