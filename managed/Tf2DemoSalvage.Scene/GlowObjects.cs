using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene;

/// <summary>A `GlowObjectDefinition_t` (glow_outline_effect.h): an entity to outline, and in what.</summary>
/// <param name="Entity">`m_hEntity`.</param>
/// <param name="Color">`m_vGlowColor`, in gamma, which may pass 1.</param>
/// <param name="Alpha">`m_flGlowAlpha`.</param>
public readonly record struct GlowObject(int Entity, Vector3 Color, float Alpha = 1f);

/// <summary>What the client outlines through walls: `g_GlowObjectManager`'s list (glow_outline_effect.cpp, B1228).</summary>
/// <remarks>
/// <code>
/// ClientModeTFNormal::DoPostScreenSpaceEffects (clientmode_tf.cpp:1620):
///     a demo plays and replay_rendersetting_renderglow is 0 → none (clientmode_shared.cpp:804)
///     in the freeze cam → none;   glow_outline_effect_enable is 0 → none
/// </code>
/// The engine's makers hold an object each and make it anew as what they are told changes; here each is asked again every frame what it would
/// hold. *Interpolated* where that differs: a flag's is made anew only as its team, its carrier or its switch changes
/// (entity_capture_flag.cpp:452-476), so one disabled while it lies keeps its outline in TF2 until the next of those, and one of no team that is
/// home with no last carrier is taken for one never touched; a player's color changes in TF2 only with his health or team (c_tf_player.cpp:4480-4483),
/// here as soon as he takes the flag or a disguise; and of two objects on one thing the later slot's color wins there, the spectator's here.
/// The two draw flags of an object are left out: every way of drawing with either marks the whole shape in the stencil (:176-250), so the outline
/// is the same.
/// A dropped weapon's is <see cref="TfTargetId.DroppedWeaponGlows"/>', which knows what the local player can take.
/// *Not kept* (B1228): the Mannpower and coach's (c_tf_player.cpp:11357-11371), and what
/// `ForcedMaterialOverride` loses while an ÜberCharged player is among those outlined (c_tf_player.cpp:8446-8463); a brush model's, should a map's
/// `tf_glow` or train be one.
/// Mann vs. Machine's money makes none: nothing sets `m_bShouldGlowForLocalPlayer` (c_entity_currencypack.cpp:16).
/// </remarks>
public static class GlowObjects
{
    /// <summary>`replay_rendersetting_renderglow`, which TF2 saves.</summary>
    public const string DemoConVar = "replay_rendersetting_renderglow";

    /// <summary>`glow_outline_effect_enable`, which TF2 saves.</summary>
    public const string EnableConVar = "glow_outline_effect_enable";

    private const string PlayerClass = "CTFPlayer", FlagClass = "CCaptureFlag";

    private const int ClassSpy = 8, FirstGameTeam = 2, FlagCtf = 0, FlagRobotDestruction = 5, FlagPlayerDestruction = 6;

    /// <summary>Whether outlines are drawn at all.</summary>
    /// <param name="state">The frame, as the HUD reads it.</param>
    /// <returns>Whether they are.</returns>
    public static bool Shown(HudState state) =>
        state.ConVars.GetBool(DemoConVar) && state.ConVars.GetBool(EnableConVar) && state.ObserverMode != ObserverModes.FreezeCam;

    /// <summary>`CTFGameRules::GetTeamGlowColor` (tf_gamerules.cpp:17565).</summary>
    /// <param name="team">The team.</param>
    /// <returns>Its color, in gamma.</returns>
    public static Vector3 OfTeam(int team) => team switch
    {
        SceneTeams.Red => new Vector3(0.74f, 0.23f, 0.23f),
        SceneTeams.Blu => new Vector3(0.49f, 0.66f, 0.77f),
        _ => new Vector3(0.76f),
    };

    /// <summary>`C_TFPlayer::GetGlowEffectColor` (c_tf_player.cpp:11417-11475).</summary>
    /// <param name="state">The frame.</param>
    /// <param name="player">The player.</param>
    /// <returns>His color, in gamma.</returns>
    public static Vector3 OfPlayer(HudState state, ScenePlayer player)
    {
        int team = player.Team ?? 0;

        // "In CTF, show health color glow for alive player" — while whoever watches is alive.
        if (state.Alive && state.Rules.GameType == SceneGameRules.GameTypeCtf && player.HasTheFlag)
        {
            float health = (float)(player.EntityHealth ?? 0) / Math.Max(player.MaxHealth ?? 0, 1);

            return health switch
            {
                > 0.6f => new Vector3(0.33f, 0.75f, 0.23f),
                > 0.3f => new Vector3(0.75f, 0.72f, 0.23f),
                _ => new Vector3(0.75f, 0.23f, 0.23f),
            };
        }

        return OfTeam(LooksOurs(state, player) ? player.DisguiseTeam ?? team : team);
    }

    /// <summary>Whether a recorder on a team is shown a foe's disguise.</summary>
    /// <param name="state">The frame.</param>
    /// <param name="player">The player.</param>
    /// <returns>Whether he is.</returns>
    internal static bool LooksOurs(HudState state, ScenePlayer player) =>
        !state.IsHltv && state.Team >= FirstGameTeam && player.PlayerClass == ClassSpy && player.Conditions.Has(PlayerConditions.Disguised)
        && (player.Team ?? 0) != state.Team;

    /// <summary>The frame's list.</summary>
    /// <param name="state">The frame, as the HUD reads it.</param>
    /// <param name="table">What the client holds of each entity.</param>
    /// <param name="isDormant">Whether an entity is out of the client's view.</param>
    /// <param name="spectated">
    /// Those the HUD finds: `CTFHudSpectatorExtras`' (<see cref="TfHudSpectatorExtras.Glowing"/>) and the dropped weapons.
    /// </param>
    /// <param name="into">The list, cleared first; an entity is in it once.</param>
    /// <param name="cart">The cart of a train's watcher in a demo older than `m_hGlowEnt` (<see cref="PayloadCarts"/>); null for none.</param>
    public static void Into(
        HudState state, EntityStateTable table, Func<int, bool> isDormant, IEnumerable<GlowObject> spectated, ICollection<GlowObject> into,
        Func<EntityState, int?>? cart = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(isDormant);
        ArgumentNullException.ThrowIfNull(spectated);
        ArgumentNullException.ThrowIfNull(into);

        into.Clear();
        HashSet<int> held = [];

        void Add(GlowObject glow)
        {
            if (!isDormant(glow.Entity) && held.Add(glow.Entity))
            {
                into.Add(glow);
            }
        }

        foreach (GlowObject glow in spectated)
        {
            Add(glow);
        }

        foreach (EntityState entity in table.All)
        {
            if (!isDormant(entity.EntityIndex) && Made(state, table, entity, cart) is { } glow)
            {
                Add(glow);
            }
        }
    }

    /// <summary>The outline an entity makes, of itself or of another; null for none.</summary>
    private static GlowObject? Made(HudState state, EntityStateTable table, EntityState entity, Func<EntityState, int?>? cart)
    {
        return entity.ClassName switch
        {
            // c_team_train_watcher.cpp:77-92.
            "CTeamTrainWatcher" => CartOf(table, entity, cart) is { } train
                ? new GlowObject(train, OfTeam(TeamOf(entity)))
                : null,

            FlagClass => IsShown(state, table, entity, TeamOf(entity)) ? new GlowObject(entity.EntityIndex, OfTeam(TeamOf(entity))) : null,

            // c_tf_glow.cpp:54-82; a mode of none of the three draws nothing.
            "CTFGlow" => entity.Integer("DT_TFGlow.m_bDisabled") is not > 0 && entity.Integer("DT_TFGlow.m_iMode") is null or (>= 0 and <= 2)
                && table.Resolve(entity.Integer("DT_TFGlow.m_hTarget")) is { } target
                ? OfColor32(target, unchecked((uint)(entity.Integer("DT_TFGlow.m_glowColor") ?? 0)))
                : null,

            // tf_weapon_grenade_pipebomb.cpp:260-270: the Scottish Resistance's, for its thrower.
            "CTFGrenadePipebombProjectile" => entity.Integer("DT_TFProjectile_Pipebomb.m_bDefensiveBomb") is > 0
                && table.Resolve(entity.Integer("DT_BaseGrenade.m_hThrower")) is { } thrower && thrower == state.LocalIndex
                    ? new GlowObject(entity.EntityIndex, OfTrap(TeamOf(entity)))
                    : null,

            // `C_BaseCombatCharacter::UpdateGlowEffect` (c_basecombatcharacter.cpp:135-153).
            _ => entity.Integer("DT_BaseCombatCharacter.m_bGlowEnabled") is > 0
                ? new GlowObject(entity.EntityIndex, OfFighter(state, entity))
                : null,
        };
    }

    /// <summary>`m_hGlowEnt`, or what it would be where the server had no such property: one that has it states it in the watcher's baseline, since no proxy withholds it (team_train_watcher.cpp:139).</summary>
    private static int? CartOf(EntityStateTable table, EntityState watcher, Func<EntityState, int?>? cart) =>
        watcher.Integer("DT_TeamTrainWatcher.m_hGlowEnt") is { } named ? table.Resolve(named) : cart?.Invoke(watcher);

    private static int TeamOf(EntityState entity) => entity.Integer("DT_BaseEntity.m_iTeamNum") ?? 0;

    private static Vector3 OfTrap(int team) => team == SceneTeams.Red ? new Vector3(150f, 0f, 0f) : new Vector3(0f, 0f, 150f);

    /// <summary>`GetGlowEffectColor` and its three overrides: a player's, a building's (c_baseobject.cpp:851), the tank's (c_tf_tank_boss.cpp:20); else gray.</summary>
    private static Vector3 OfFighter(HudState state, EntityState entity)
    {
        if (entity.ClassName == PlayerClass && state.Player(entity.EntityIndex) is { } player)
        {
            return OfPlayer(state, player);
        }

        return OfTeam(entity.ClassName is PlayerClass or "CTFTankBoss" or SceneBuilding.SapperClass || SceneBuilding.IsBuilding(entity.ClassName) ? TeamOf(entity) : SceneTeams.Unassigned);
    }

    /// <summary>`RecvProxy_IntToColor32`: red in the top byte, the alpha in the lowest.</summary>
    private static GlowObject OfColor32(int target, uint color) =>
        new(target, new Vector3(color >> 24, (color >> 16) & 0xFF, (color >> 8) & 0xFF) / 255f, (color & 0xFF) / 255f);

    /// <summary>`!CCaptureFlag::ShouldHideGlowEffect()` (entity_capture_flag.cpp:537-590).</summary>
    private static bool IsShown(HudState state, EntityStateTable table, EntityState flag, int team)
    {
        // `m_bGlowEnabled = true` of the constructor until it is sent (:262).
        if (flag.Integer("DT_CaptureFlag.m_bGlowEnabled") is <= 0)
        {
            return false;
        }

        int? previous = table.Resolve(flag.Integer("DT_CaptureFlag.m_hPrevOwner"));
        int status = flag.Integer("DT_CaptureFlag.m_nFlagStatus") ?? 0;

        // One of no team that nobody has taken yet has had none of the changes that make its outline (:452-476).
        if (team == SceneTeams.Unassigned && status == 0 && previous is null)
        {
            return false;
        }

        if (state.Rules.PowerupMode)
        {
            return true;
        }

        int type = flag.Integer("DT_CaptureFlag.m_nType") ?? 0;

        // `tf_rd_flag_ui_mode`, 3 and for developers alone.
        if (type == FlagRobotDestruction)
        {
            return false;
        }

        if (type == FlagPlayerDestruction && state.RobotDestruction is { } logic)
        {
            return previous is { } owner && state.Player(owner) is { } was && logic.TeamLeader(was.Team ?? 0) == owner;
        }

        bool foes = type == FlagCtf ? state.Team == team : state.Team != SceneTeams.Spectator && state.Team != team;
        bool hide = state.Rules.MannVsMachine ? status == 0 : status == 1 && foes;

        return !hide && flag.Integer("DT_CaptureFlag.m_bDisabled") is not > 0 && flag.IsDrawn;
    }
}
