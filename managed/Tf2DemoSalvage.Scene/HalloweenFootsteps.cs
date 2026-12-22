using System;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The footprints a Halloween spell leaves (B963): `halloween_footstep_type` on a player while the holiday is on
/// (`c_tf_player.cpp:9101-9116`), as `SpawnHalloweenSpellFootsteps` makes them (`:9230-9254`).
/// </summary>
/// <remarks>
/// *Not here:* `m_nFootStamps`, the white stamps of a map's supporters, which come from Steam's own record of each player
/// (`MapInfo_GetDonationAmount`, `tf_mapinfo.cpp:783-815`) and are in no demo.
/// </remarks>
public static class HalloweenFootsteps
{
    private const int HeadlessHorseman = 2, TeamColour = 1;

    /// <summary>`kHalloweenSpell_RGB_Red` and `kHalloweenSpell_RGB_Blue`.</summary>
    private const int RedPrint = 12073019, BluePrint = 2192591;

    /// <summary>`TF_TEAM_BLUE`.</summary>
    private const int Blue = 3;

    /// <summary>What a player's step leaves, or null for nothing.</summary>
    /// <param name="host">The host, for the holiday.</param>
    /// <param name="items">The item schema; null without an install.</param>
    /// <param name="player">The player.</param>
    /// <returns>The system, and the colour its control point 1 carries, null for the one that takes none.</returns>
    public static (string System, (float X, float Y, float Z)? Colour)? Of(DemoHost host, ItemSchema? items, ScenePlayer player)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (items is null ||
            AttributeHooks.RoundFloatToInt(new AttributeHooks(items).OnPlayer(player, "halloween_footstep_type", 0f)) is not (not 0 and int type) ||
            !TfHolidays.IsHalloweenOrFullMoonActive(host.ConVars.Value, host.Frame?.Rules.MapHolidayType ?? 0, TfHolidays.WatcherClock))
        {
            return null;
        }

        if (type == HeadlessHorseman)
        {
            return ("halloween_boss_foot_impact", null);
        }

        int teams = player.Team == Blue ? BluePrint : RedPrint;
        int rgb = type == TeamColour ? teams : type;
        return ("halloween_boss_foot_impact_customcolor", (((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f));
    }
}
