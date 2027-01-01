using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>What `UpdateItemPanel` put in the spectator GUI's item panel (tf_spectatorgui.cpp:985-1011).</summary>
/// <param name="Item">`GetInspectItem`'s item.</param>
/// <param name="OwnerHolds">Whether the label is `#FreezePanel_Item` rather than `#FreezePanel_ItemOtherOwner` (:990-996).</param>
/// <param name="Killer">`killername`: the spectated player's name.</param>
/// <param name="Owner">`ownername`: the original owner's, or null where he is not in the game.</param>
public readonly record struct TfCarriedItem(SceneItem Item, bool OwnerHolds, string Killer, string? Owner);

/// <summary>
/// The spectator GUI's walk through a player's items (`CTFSpectatorGUI::UpdateItemPanel`, tf_spectatorgui.cpp:928): the
/// fields it keeps (tf_spectatorgui.h:109-114) and what it last put in the panel. One rule for the GUI that draws the item and
/// for the host's HUD carry that walks along (D293; <see cref="Step"/>).
/// </summary>
/// <remarks>
/// *Interpolated:* the engine's player handle also compares serials; here an entity index.
/// *Not ported:* `CTFStatPanel`, whose showing hides the panel; `ForceItemPanelCycle`, a key bind.
/// </remarks>
public record struct TfItemWalk
{
    /// <summary>`curtime + 8.0` (:959).</summary>
    private const float Interval = 8f;

    /// <summary>`GR_STATE_TEAM_WIN`.</summary>
    private const int RoundTeamWin = 5;

    /// <summary>The watcher's `cl_spec_carrieditems` (:69), which hides the panel.</summary>
    public const string CarriedItemsConVar = "cl_spec_carrieditems";

    // `m_flNextItemPanelUpdate`, `m_iPrevItemShown`, `m_iFirstItemShown`, `m_bShownItems`, `m_hPrevItemPlayer`.
    private float _next;
    private int _prevItemShown;
    private int _firstItemShown;
    private bool _shownItems;
    private int? _prevItemPlayer;
    private bool _firstShown;

    // Whom the last frame left watched.
    private int _target;

    /// <summary>What the panel shows, or null while it is hidden.</summary>
    public TfCarriedItem? Item { get; private set; }

    /// <summary>Whether the first show's scheme reload came after the last update, over what it had set.</summary>
    public bool Reloaded { get; private set; }

    /// <summary>Whether the last <see cref="Step"/> left the GUI up; the GUI itself keeps its own `Visible`.</summary>
    public bool GuiShown { get; private set; }

    /// <summary>One frame of the GUI as far as the walk goes, in `TfSpectatorGui.Update`'s order.</summary>
    /// <param name="state">The game state.</param>
    /// <param name="target">Whom the local observer watches, 0 for nobody.</param>
    /// <param name="targetsChanged">Whether a `spec_target_updated` fired (<see cref="TargetsChanged"/>).</param>
    /// <param name="items">The item schema, or null with no install.</param>
    public void Step(in HudState state, int target, bool targetsChanged, ItemSchema? items)
    {
        bool shown = TfSpectatorGui.IsShown(state);

        if (shown && !GuiShown)
        {
            Open();
            Update(state, ShowTarget(state, target, targetsChanged), items);
            _ = FirstShow();
        }

        GuiShown = shown;

        if (targetsChanged)
        {
            Update(state, target, items);
        }

        if (shown && Due(state.CurTime))
        {
            Update(state, target, items);
        }

        Stepped(target);
    }

    /// <summary>
    /// Whom the update of a show finds watched (B1358): the server's `VGUIMenu` stands in the packet before the entities, so
    /// where they bring a new target the show still sees the old one, and `spec_target_updated` comes after it. A SourceTV client
    /// shows it as the map comes (`game_newmap`, baseviewport.cpp:696-709), with nobody watched yet.
    /// </summary>
    /// <param name="state">The game state.</param>
    /// <param name="target">Whom the local observer watches now.</param>
    /// <param name="targetsChanged">Whether a `spec_target_updated` fired.</param>
    /// <returns>Whom the show's update reads.</returns>
    public readonly int ShowTarget(in HudState state, int target, bool targetsChanged)
    {
        if (state.IsHltv)
        {
            return 0;
        }

        return targetsChanged ? _target : target;
    }

    /// <summary>Ends a frame of the walk: whom it left watched.</summary>
    /// <param name="target">Whom the local observer watches.</param>
    public void Stepped(int target) => _target = target;

    /// <summary>`ShowPanel( true )`'s `m_flNextItemPanelUpdate = 0` (:890).</summary>
    public void Open() => _next = 0f;

    /// <summary>
    /// `CSpectatorGUI::ShowPanel`'s first show, which reloads the scheme at once — the `.res` again over what the update just
    /// set (SpectatorGUI.cpp:593-613).
    /// </summary>
    /// <returns>Whether this is the first show.</returns>
    public bool FirstShow()
    {
        if (_firstShown)
        {
            return false;
        }

        _firstShown = true;
        Reloaded = true;
        return true;
    }

    /// <summary>`m_flNextItemPanelUpdate &lt; gpGlobals->curtime` (:334).</summary>
    /// <param name="curTime">The time.</param>
    /// <returns>Whether an update is due.</returns>
    public readonly bool Due(float curTime) => _next < curTime;

    /// <summary>
    /// `UpdateItemPanel` (:928): every eight seconds the spectated player's next item — weapons then wearables, by
    /// `GetInspectItem` — until the walk comes round to the first again, which hides the panel for that player.
    /// </summary>
    /// <param name="state">The game state.</param>
    /// <param name="target">Whom the local observer watches, 0 for nobody.</param>
    /// <param name="items">The item schema, or null with no install.</param>
    /// <returns>Whether the panel was set, to <see cref="Item"/>; false where the update returns early (:946, :949).</returns>
    public bool Update(in HudState state, int target, ItemSchema? items)
    {
        TfCarriedItem? item = null;

        if (state.RoundState != RoundTeamWin && state.ConVars.GetBool(CarriedItemsConVar)
            && (state.HasLocalPlayer || state.IsHltv)
            && state.Player(target) is { } player
            && (!state.HasLocalPlayer || player.EntityIndex != state.LocalIndex))
        {
            if (_next != 0f && _next > state.CurTime && _prevItemPlayer == player.EntityIndex)
            {
                return false;
            }

            // `TF_TEAM_PVE_INVADERS`: MvM's robots are BLU.
            if (state.Rules.MannVsMachine && player.Team == SceneTeams.Blu)
            {
                return false;
            }

            if (_prevItemPlayer != player.EntityIndex)
            {
                _prevItemShown = 0;
                _firstItemShown = 0;
                _shownItems = false;
                _prevItemPlayer = player.EntityIndex;
            }

            _next = state.CurTime + Interval;

            // "Don't reshow the items for a player unless we're being forced to".
            if (!_shownItems && items is not null)
            {
                item = NextItem(state, player, items);
            }
        }

        Item = item;
        Reloaded = false;
        return true;
    }

    /// <summary>
    /// Whether any player's networked `m_hObserverTarget` arrived different from the last seen: `spec_target_updated`, which
    /// `C_BasePlayer::SetObserverTarget`, the receive proxy of EVERY player's, fires (c_baseplayer.cpp:598-609).
    /// </summary>
    /// <param name="seen">Each player's last seen, brought up to date.</param>
    /// <param name="players">The players.</param>
    /// <returns>Whether one changed.</returns>
    /// <remarks>A first sighting counts when its handle is set: the client's starts invalid, so the proxy sees a change.</remarks>
    public static bool TargetsChanged(Dictionary<int, int> seen, IReadOnlyList<ScenePlayer>? players)
    {
        System.ArgumentNullException.ThrowIfNull(seen);

        bool changed = false;

        // By index: an interface's `foreach` enumerator is a heap object every frame.
        for (int at = 0; at < (players?.Count ?? 0); at++)
        {
            changed |= TargetChanged(seen, players![at].EntityIndex, players[at].ObserverTarget ?? 0);
        }

        return changed;
    }

    /// <summary>One player's <see cref="TargetsChanged"/>.</summary>
    /// <param name="seen">Each player's last seen, brought up to date.</param>
    /// <param name="player">The player's entity index.</param>
    /// <param name="target">Whom he observes, 0 for nobody.</param>
    /// <returns>Whether it changed.</returns>
    public static bool TargetChanged(Dictionary<int, int> seen, int player, int target)
    {
        System.ArgumentNullException.ThrowIfNull(seen);

        bool changed = seen.TryGetValue(player, out int before) ? before != target : target != 0;

        seen[player] = target;
        return changed;
    }

    /// <summary>
    /// Whether <see cref="Step"/> reads the watched player in this state, so its caller can leave the players unbuilt when it
    /// does not: whether one of the three updates runs, past the round's end, which hides the panel whoever is watched (:942).
    /// </summary>
    /// <param name="state">The game state; its players are not read.</param>
    /// <param name="targetsChanged">Whether a `spec_target_updated` fired.</param>
    /// <returns>Whether it does.</returns>
    public readonly bool ReadsItsPlayer(in HudState state, bool targetsChanged) =>
        state.RoundState != RoundTeamWin
        && (targetsChanged || (TfSpectatorGui.IsShown(state) && (!GuiShown || Due(state.CurTime))));

    /// <summary>The body of :964-1005: the next item, or null with none or the loop closed.</summary>
    private TfCarriedItem? NextItem(in HudState state, ScenePlayer player, ItemSchema items)
    {
        SceneItem? item = InspectItem(player, items, ref _prevItemShown);

        // "If we've looped, we're done. Hide the item."
        if (_firstItemShown != 0 && _firstItemShown == _prevItemShown)
        {
            _firstItemShown = 0;
            _prevItemShown = 0;
            _shownItems = true;
            return null;
        }

        if (item is null)
        {
            return null;
        }

        if (_firstItemShown == 0)
        {
            _firstItemShown = _prevItemShown;
        }

        ScenePlayer? owner = state.PlayerByAccountId(item.AccountId);

        // The spectated player's own account against the item's.
        return new TfCarriedItem(
            item,
            owner is null || state.AccountId(player.EntityIndex) == item.AccountId,
            state.Names?.GetValueOrDefault(player.EntityIndex) ?? string.Empty,
            owner is { } holder ? state.Names?.GetValueOrDefault(holder.EntityIndex) ?? string.Empty : null);
    }

    /// <summary>
    /// `C_TFPlayer::GetInspectItem( &amp;iLast )` (c_tf_player.cpp:10257): the item after the <paramref name="last"/>th — the
    /// valid weapons that are not hidden, then the valid wearables — else the first, as item 1; null with none.
    /// </summary>
    private static SceneItem? InspectItem(ScenePlayer player, ItemSchema schema, ref int last)
    {
        SceneItem? first = null;
        int found = 0;

        foreach (bool weapons in (bool[])[true, false])
        {
            foreach (SceneItem carried in player.Items ?? [])
            {
                if (carried.IsWeapon != weapons || carried.DefinitionIndex is not { } definition || !schema.HasDefinition(definition)
                    || (weapons && schema.IsItemHidden(definition)))
                {
                    continue;
                }

                first ??= carried;

                // "Found the next item, we're done."
                if (++found > last)
                {
                    last = found;
                    return carried;
                }
            }
        }

        // "If we didn't find an item, go back to the first one."
        if (first is not null)
        {
            last = 1;
        }

        return first;
    }
}
