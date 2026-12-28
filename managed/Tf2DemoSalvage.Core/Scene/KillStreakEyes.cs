using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The glow in a player's eyes on a kill streak, and the flash in them at each kill: `C_TFPlayer::UpdateKillStreakEffects`
/// (`c_tf_player.cpp:10414-10610`) as `ClientKillStreakBuffThink` drives it (`tf_player_shared.cpp:6520-6552`, B1056).
/// </summary>
/// <remarks>
/// <code>
/// ClientThink:  streak or the weapon's slot changed → Update( streak, flash: it grew );  else dead → Update( 0 )
///               else CUSTOM_COLOR_CP1 = one of the two colors, by a static bool every player's think turns over
/// OnAddStealthed, OnRemoveStealthed, the taunt camera out and back → Update( streak )        ClientPlayerRespawn → Update( 0 )
/// Update:  stop both eyes;  no weapon → done;  disguised → his target's streak, or 0
///          no killstreak_effect or no killstreak_idleeffect → done
///          flash → killstreak_t0_lvl1_flash at both eyes, let go of
///          under 5 kills or cloaked → done;  else the effect's system, the brighter from 10 kills, at both eyes
/// </code>
/// A Demoman has the right eye alone: his left is the Eyelander's (<see cref="ConditionParticles"/>).
///
/// **`IsFirstPersonView` is where the view is now** and not where it was at the update: the effect is made whoever watches and
/// a view from his eyes leaves it out, as an animation's is.
/// *Not built*: a Soldier's or Demoman's secondary wearable asked by itself (`:10457-10473`), whose equipped slot is the watcher's own
/// inventory's to say. What he wears is asked all the same: it provides to him, and so to the weapon's own hook (`attribute_manager.cpp:456-491`).
/// </remarks>
public sealed class KillStreakEyes
{
    /// <summary>`PATTACH_POINT_FOLLOW`.</summary>
    private const int PointFollow = 4;

    private const int Demoman = 4;

    /// <summary>`tf_killstreakeyes_minkills` (`c_tf_player.cpp:203`), `FCVAR_DEVELOPMENTONLY`.</summary>
    public const int MinKills = 5;

    /// <summary>`g_KillStreakEffectsBase` (`c_tf_player.cpp:336-346`): colors 1 and 2 of each sheen, 0 to 255; the empty first is none.</summary>
    private static readonly ((int R, int G, int B) One, (int R, int G, int B) Two)[] Sheens =
    [
        ((0, 0, 0), (0, 0, 0)),
        ((255, 118, 118), (255, 35, 28)),
        ((255, 237, 138), (255, 213, 65)),
        ((255, 111, 5), (255, 137, 31)),
        ((230, 255, 60), (193, 255, 61)),
        ((103, 255, 121), (165, 255, 193)),
        ((105, 20, 255), (185, 145, 255)),
        ((255, 120, 255), (255, 176, 217)),
    ];

    /// <summary>`g_KillStreakEffectsBlue[ 1 ]` (`:352`), the one sheen with a team's color.</summary>
    private static readonly ((int R, int G, int B) One, (int R, int G, int B) Two) TeamShineBlue = ((0, 92, 255), (134, 203, 243));

    /// <summary>`m_pEyeGlowEffect`: each eye's place in the client's created effects.</summary>
    private int? _right;
    private int? _left;

    /// <summary>`m_iOldKillStreak`, `m_iOldKillStreakWepSlot`.</summary>
    private int _streak;
    private int _slot;

    private (int? Item, int Class, int Slot) _asked;
    private int? _spawn;
    private (bool Cloaked, bool UserBuff) _cloak;

    /// <summary>`m_vEyeGlowColor1`, `m_vEyeGlowColor2`.</summary>
    private ((float X, float Y, float Z) One, (float X, float Y, float Z) Two) _colors;

    /// <summary>What `CUSTOM_COLOR_CP1` of the eyes is now.</summary>
    public (float X, float Y, float Z) Color { get; private set; }

    /// <summary>`GetVectorColorForParticleSystem` (`c_tf_player.cpp:10389-10411`): one sheen's two colors, 0 to 1; null out of range, which leaves the last.</summary>
    /// <param name="sheen">`killstreak_idleeffect`.</param>
    /// <param name="blue">Whether he is BLU.</param>
    /// <returns>The colors, or null.</returns>
    public static ((float X, float Y, float Z) One, (float X, float Y, float Z) Two)? ColorsOf(int sheen, bool blue)
    {
        if (sheen < 0 || sheen >= Sheens.Length)
        {
            return null;
        }

        ((int R, int G, int B) one, (int R, int G, int B) two) = blue && sheen == 1 ? TeamShineBlue : Sheens[sheen];

        return (Of(one), Of(two));

        static (float X, float Y, float Z) Of((int R, int G, int B) color) => (color.R / 255f, color.G / 255f, color.B / 255f);
    }

    /// <summary>His `ClientThink`'s part, with what his data's change asked for before it.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    internal void Think(ClientEntityList list, ClientEntity player)
    {
        if (_spawn is { } spawn && spawn != player.SpawnCounter)
        {
            Update(list, player, 0, flash: false);
        }

        _spawn = player.SpawnCounter;

        PlayerConditions conditions = player.SharedConditions;
        (bool, bool) cloak = (conditions.Has(PlayerConditions.Stealthed), conditions.Has(PlayerConditions.StealthedUserBuff));

        if (cloak != _cloak)
        {
            _cloak = cloak;
            Update(list, player, player.KillStreak, flash: false);
        }

        int streak = player.KillStreak;
        int slot = SlotOf(list, player);

        if (streak != _streak || slot != _slot)
        {
            Update(list, player, streak, flash: _streak < streak);
            _streak = streak;
            _slot = slot;
        }
        else if (player.LifeState != 0)
        {
            // `UpdateKillStreakEffects( 0, false )` each think he is dead: with no kills nothing but its stops is seen, a dead man's
            // disguise being gone.
            Stop(list, player, ref _right);
            Stop(list, player, ref _left);
        }
        else
        {
            Color = list.EyeColorsTurn ? _colors.One : _colors.Two;
            list.EyeColorsTurn = !list.EyeColorsTurn;
        }
    }

    /// <summary>
    /// The recorder's taunt camera going out (`TurnOnTauntCam`, `c_tf_player.cpp:5576`) or coming back (`TurnOffTauntCam_Finish`, `:5642`): the
    /// eyes' effects begin anew, with no flash.
    /// </summary>
    /// <param name="player">The recorder.</param>
    internal void CameraSwitched(ClientEntity player)
    {
        if (player.List is { } list)
        {
            Update(list, player, player.KillStreak, flash: false);
        }
    }

    /// <summary>His weapon's `GetLoadoutSlot`, asked of the schema once an item and a class; the primary for no weapon, and with no install yet.</summary>
    private int SlotOf(ClientEntityList list, ClientEntity player)
    {
        if (list.ActiveWeaponOf(player)?.Item?.DefinitionIndex is not { } item)
        {
            return 0;
        }

        if (_asked.Item != item || _asked.Class != player.PlayerClass)
        {
            if (list.Install?.Invoke() is not { } install)
            {
                return 0;
            }

            _asked = (item, player.PlayerClass, install.LoadoutSlot(item, player.PlayerClass));
        }

        return _asked.Slot;
    }

    /// <summary>`UpdateKillStreakEffects`.</summary>
    private void Update(ClientEntityList list, ClientEntity player, int count, bool flash)
    {
        Stop(list, player, ref _right);
        Stop(list, player, ref _left);

        if (list.ActiveWeaponOf(player) is not { } weapon)
        {
            return;
        }

        if (player.SharedConditions.Has(PlayerConditions.Disguised))
        {
            count = list.PlayerAt(player.DisguiseTarget)?.KillStreak ?? 0;
        }

        int effect = list.WeaponAttribute(weapon, "killstreak_effect");
        int sheen = list.WeaponAttribute(weapon, "killstreak_idleeffect");

        if (sheen == 0 || effect == 0)
        {
            _colors.One = default;
            return;
        }

        _colors = ColorsOf(sheen, player.Team == SceneTeams.Blu) ?? _colors;

        if (flash)
        {
            _ = Create(list, player, "killstreak_t0_lvl1_flash", "eyeglow_R", glow: false);

            if (player.PlayerClass != Demoman)
            {
                _ = Create(list, player, "killstreak_t0_lvl1_flash", "eyeglow_L", glow: false);
            }
        }

        if (count < MinKills || player.SharedConditions.Has(PlayerConditions.Stealthed) ||
            list.Install?.Invoke()?.EyeGlow(effect, count, player.Team) is not { } system)
        {
            return;
        }

        Color = _colors.One;
        _right = Create(list, player, system, "eyeglow_R", glow: true);

        if (player.PlayerClass != Demoman)
        {
            _left = Create(list, player, system, "eyeglow_L", glow: true);
        }
    }

    /// <summary>`ParticleProp()->Create( …, PATTACH_POINT_FOLLOW, LookupAttachment( … ) )` and `CUSTOM_COLOR_CP1`; null where his model has no such place.</summary>
    private int? Create(ClientEntityList list, ClientEntity player, string system, string eye, bool glow) =>
        player.Model?.LookupAttachment?.Invoke(eye) is > 0 and int at
            ? list.Particles.Create(
                player.Index, system, PointFollow, at, list.FrameTick, colours: (_colors.One, default), eyeGlow: glow)
            : null;

    /// <summary>`ParticleProp()->StopEmission( m_pEyeGlowEffect[ i ] ); m_pEyeGlowEffect[ i ] = NULL`.</summary>
    private static void Stop(ClientEntityList list, ClientEntity player, ref int? eye)
    {
        if (eye is { } held)
        {
            list.Particles.StopCreated(player.Index, held, list.FrameTick);
            eye = null;
        }
    }
}
