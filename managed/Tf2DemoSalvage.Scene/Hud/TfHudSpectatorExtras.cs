using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `CTFHudSpectatorExtras` (tf_hud_spectator_extras.cpp): a name and a health bar over every player and building a spectator may see,
/// walls or no walls (B1228).
/// </summary>
/// <remarks>
/// <code>
/// OnTick, each 100 ms:  match summary, tf_spec_xray_disable, or a recorder with no team → none
///     a living recorder on a team without TF_COND_TEAM_GLOWS → none
///     SourceTV, or tf_spec_xray and (spectating, or dead past the freeze cam, or TEAM_GLOWS and tf_enable_glows_after_respawn) → the list, else none
///     everyone: SourceTV, a spectator, or a dead man with tf_spec_xray above 1;  else his team, and Spies who look like it
/// Paint, each frame:    `GetAbsOrigin()` and the height of what it is;  the name 35 above, a bar of 70 by 6 ten above
/// </code>
/// It also switches on each one's outline (<c>SetClientSideGlowEnabled</c>), which a demo shows only under `replay_rendersetting_renderglow 1`
/// (clientmode_shared.cpp:804-814): not built. *Not kept*: a building destroyed stays in TF2's list, and its name is written over whatever takes
/// its slot; buildings that overlap are painted by kind and not by age; a sapper has no name here.
/// </remarks>
public sealed class TfHudSpectatorExtras : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`tf_spec_xray_disable`, which TF2 saves.</summary>
    public const string DisableConVar = "tf_spec_xray_disable";

    private const string XrayConVar = "tf_spec_xray", AfterRespawnConVar = "tf_enable_glows_after_respawn";

    private const int TeamSpectator = 1, FirstGameTeam = 2, ClassSpy = 8;

    /// <summary>`Paint`'s `nNameOffset`, `nHealthWidth`, `nHealthHeight`, and the bar's place (:380-415).</summary>
    private const int NameOffset = 35, HealthWidth = 70, HealthHeight = 6, HealthLeft = 35, HealthAbove = 10;

    /// <summary>`VEC_HULL_MAX`'s z.</summary>
    private const float HullMaxZ = 82f;

    private readonly TfSpectatorTargetId _spectatorTarget;

    /// <summary>`m_vecEntitiesToDraw`, in the order they came.</summary>
    private readonly List<Extra> _shown = [];

    /// <summary>`CTFHudSpectatorExtras( pszElementName )`: "HudSpectatorExtras", on a tick of 100 ms.</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="spectatorTarget">`GET_HUDELEMENT( CSpectatorTargetID )`, over whose target no name is written.</param>
    public TfHudSpectatorExtras(VguiPanel viewport, TfSpectatorTargetId spectatorTarget)
        : base(viewport, "HudSpectatorExtras")
    {
        _spectatorTarget = spectatorTarget ?? throw new ArgumentNullException(nameof(spectatorTarget));
        DeclareAnimationVar("player_name_font", VguiPanelVarType.Font, "SpectatorVerySmall");
        new HudTickSignal(this, this, 100).Add();
    }

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <summary>`ShouldDraw` (:47): always.</summary>
    /// <param name="state">The frame.</param>
    /// <returns>True.</returns>
    public bool ShouldDraw(HudState state) => true;

    /// <inheritdoc/>
    public void OnTick()
    {
        if (HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        HudState state = viewport.State;

        // No local player: `return`, the list as it was (:108-110).
        if (!state.HasLocalPlayer && !state.Rules.ShowMatchSummary)
        {
            return;
        }

        if (!Shows(state, out bool everyone))
        {
            _shown.Clear();
            return;
        }

        IReadOnlyList<ScenePlayer> players = state.Players ?? [];
        IReadOnlyList<SceneBuilding> buildings = state.Buildings ?? [];

        // `RemoveEntity` of a player gone; of a building gone, which `GetEnt` finds no more (:394).
        _shown.RemoveAll(shown => shown.IsBuilding ? state.Building(shown.Entity) is null : state.Player(shown.Entity) is null);

        for (int at = 0; at < players.Count; at++)
        {
            Tick(state, players[at], everyone);
        }

        for (int at = 0; at < buildings.Count; at++)
        {
            Tick(state, buildings[at], everyone);
        }
    }

    /// <inheritdoc/>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);

        base.Paint(surface, context);

        if (HudViewport.Of(this)?.State is not { WorldToScreen: { } matrix } state || state.ConVars.GetBool(DisableConVar))
        {
            return;
        }

        VguiFontAmalgam? font = GetFont("player_name_font");

        foreach (Extra shown in _shown)
        {
            if (!shown.Named || PlaceOf(state, shown) is not { } place)
            {
                continue;
            }

            (bool onScreen, int x, int y) = HudSpace.GetVectorInHudSpace(
                matrix, (place.X, place.Y, place.Z + shown.Offset), context.ScreenWide, context.ScreenTall);

            if (!onScreen)
            {
                continue;
            }

            if (font is not null)
            {
                surface.DrawSetTextFont(font);
                surface.DrawSetTextPos(x - (surface.ComputeStringWidth(font, shown.Name) / 2), y - NameOffset);
                surface.DrawSetTextColor(shown.Color);
                surface.DrawPrintText(shown.Name, VguiFontDrawType.NonAdditive);
            }

            (int left, int top) = (x - HealthLeft, y - HealthAbove);
            surface.DrawSetColor((127, 127, 127, 255));
            surface.DrawFilledRect(left, top, left + HealthWidth, top + HealthHeight);
            surface.DrawSetColor(shown.Color);
            surface.DrawFilledRect(left, top, (int)(left + (HealthWidth * shown.Health)), top + HealthHeight);
        }
    }

    /// <summary>`OnTick`'s tests before its loops (:100-139).</summary>
    private static bool Shows(HudState state, out bool everyone)
    {
        everyone = false;

        if (state.Rules.ShowMatchSummary || state.ConVars.GetBool(DisableConVar) || (!state.IsHltv && state.Team < TeamSpectator))
        {
            return false;
        }

        bool teamGlows = state.Conditions.Has(PlayerConditions.TeamGlows);
        bool onTeam = state.Team >= FirstGameTeam;

        if (onTeam && state.Alive && !teamGlows)
        {
            return false;
        }

        int xray = state.ConVars.GetInt(XrayConVar);
        bool watching = state.ObserverMode > ObserverModes.FreezeCam;

        everyone = state.IsHltv || (state.Team == TeamSpectator && xray != 0) || (onTeam && watching && xray > 1);

        return state.IsHltv ||
            (xray != 0 && (state.Team == TeamSpectator || watching || (teamGlows && state.ConVars.GetBool(AfterRespawnConVar))));
    }

    /// <summary>One player of the first loop (:142-262).</summary>
    private void Tick(HudState state, ScenePlayer player, bool everyone)
    {
        int index = player.EntityIndex;
        int team = player.Team ?? 0;
        bool disguised = player.PlayerClass == ClassSpy && player.Conditions.Has(PlayerConditions.Disguised);
        bool foe = team != state.Team;
        bool hidden = index == state.LocalIndex || team < FirstGameTeam || !player.IsAlive ||
            (player.Conditions.IsStealthed && state.Team >= FirstGameTeam && foe) ||
            (!everyone && foe && !(disguised && player.DisguiseTeam == state.Team));

        // "don't draw their name if we're currently spectating them", and "if we're in chase mode, just remove them entirely".
        // SourceTV's own player is dead (`m_lifeState` 2 on the wire).
        bool watched = !state.Alive && (state.ObserverTarget == index || _spectatorTarget.TargetIndex == index);

        if (hidden || (watched && state.ObserverMode == ObserverModes.Chase))
        {
            _shown.RemoveAll(shown => shown.Entity == index);
            return;
        }

        bool looksOurs = !state.IsHltv && state.Team >= FirstGameTeam && disguised && foe;

        // One who has left is no target, and the Spy's own name and health are shown (:222).
        int? worn = looksOurs && player.DisguiseTarget is { } target && state.Names?.ContainsKey(target) == true ? target : null;
        (int health, int most) = worn is null
            ? (player.EntityHealth ?? 0, player.MaxHealth ?? 0)
            : (player.DisguiseHealth ?? 0, _spectatorTarget.DisguiseMaxHealth(player));

        // `GetGlowEffectColor` (c_tf_player.cpp:11423-11475). *Not kept*: a flag carrier's by his health, in CTF, which a living recorder has
        // for the moments after his respawn.
        Show(new Extra(
            index, false, state.Names?.GetValueOrDefault(worn ?? index) ?? string.Empty, (int)(HullMaxZ * (player.ModelScale ?? 1f)),
            Share(health, most), TeamGlowColor(looksOurs ? player.DisguiseTeam ?? team : team), !watched));
    }

    /// <summary>One building of the second (:265-357).</summary>
    private void Tick(HudState state, SceneBuilding building, bool everyone)
    {
        int index = building.EntityIndex;
        int team = building.Team ?? 0;

        if (!building.Drawn || building.MapPlaced || (!everyone && !(state.Team >= FirstGameTeam && state.Team == team)))
        {
            _shown.RemoveAll(shown => shown.Entity == index);
            return;
        }

        int offset = (building.ObjectType, building.UpgradeLevel) switch
        {
            (SceneBuilding.Teleporter, _) => 30,
            (SceneBuilding.Dispenser, _) => 70,
            (_, 1) => 50,
            (_, 2) => 65,
            _ => 80,
        };

        Show(new Extra(
            index, true, _spectatorTarget.SpectatorObjectIdString(state, building), offset, Share(building.Health, building.MaxHealth),
            TeamGlowColor(team), state.ObserverTarget != index));
    }

    /// <summary>In its place in the list, or at the tail.</summary>
    private void Show(Extra extra)
    {
        int at = _shown.FindIndex(shown => shown.Entity == extra.Entity);

        if (at < 0)
        {
            _shown.Add(extra);
        }
        else
        {
            _shown[at] = extra;
        }
    }

    private static (float X, float Y, float Z)? PlaceOf(HudState state, Extra shown)
    {
        if (shown.IsBuilding)
        {
            return state.Building(shown.Entity)?.Position;
        }

        return state.Player(shown.Entity) is { } player ? (player.X, player.Y, player.Z) : null;
    }

    /// <summary>Health of the most, "don't show buffed health for this simple bar"; full where the most is not known.</summary>
    private static float Share(int health, int most) => most > 0 ? MathF.Min((float)health / most, 1f) : 1f;

    /// <summary>`CTFGameRules::GetTeamGlowColor` (tf_gamerules.cpp:17565) times 255, cut to whole numbers as `Color` takes them.</summary>
    private static (byte Red, byte Green, byte Blue, byte Alpha) TeamGlowColor(int team) => team switch
    {
        SceneTeams.Red => (188, 58, 58, 255),
        SceneTeams.Blu => (124, 168, 196, 255),
        _ => (193, 193, 193, 255),
    };

    /// <summary>`spec_extra_t`.</summary>
    private readonly record struct Extra(
        int Entity, bool IsBuilding, string Name, int Offset, float Health, (byte Red, byte Green, byte Blue, byte Alpha) Color, bool Named);
}
