using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What makes a moment of a demo worth a look (D300 step 2). One kill can be several.</summary>
[Flags]
public enum HighlightKinds
{
    /// <summary>Nothing more than a death.</summary>
    None = 0,

    /// <summary>A rocket, a grenade, an arrow or another shot that flies, into somebody who was off the ground.</summary>
    Airshot = 1 << 0,

    /// <summary>The dead one is a Medic.</summary>
    Medic = 1 << 1,

    /// <summary>A headshot.</summary>
    Headshot = 1 << 2,

    /// <summary>A backstab.</summary>
    Backstab = 1 << 3,

    /// <summary>Several kills, none long after the one before.</summary>
    Streak = 1 << 4,

    /// <summary>A whole life with several kills in it.</summary>
    Life = 1 << 5,
}

/// <summary>A moment of a demo worth a look.</summary>
/// <param name="Kinds">What it is.</param>
/// <param name="Tick">The tick it begins at, on the demo's own clock: a kill's own, a streak's first kill, a life's spawn.</param>
/// <param name="End">The tick it ends at.</param>
/// <param name="Player">The entity whose moment it is: who killed, or who died by nobody's hand; 0 for one the demo does not say.</param>
/// <param name="Name">Their name then.</param>
public sealed record Highlight(HighlightKinds Kinds, int Tick, int End, int Player, string Name)
{
    /// <summary>Who died; null for a streak and a life.</summary>
    public string? Victim { get; init; }

    /// <summary>What with, as the event names it; null for a streak and a life.</summary>
    public string? Weapon { get; init; }

    /// <summary>How many kills it has.</summary>
    public int Kills { get; init; }

    /// <summary>How much of an ÜberCharge a dead Medic had, in whole percent; null where no Medic died.</summary>
    public int? Charge { get; init; }
}

/// <summary>Finds a demo's moments while <see cref="ItemLookAhead"/> walks it: every kill, and what of them makes more than one (D300 step 2).</summary>
/// <remarks>
/// Above Valve, whose own list is the `.txt` a player's `ds_mark` and killstreaks leave beside a demo they record themselves; this one is found in any demo.
///
/// **Off the ground** is the server's own `FL_ONGROUND`, which every recording has for everybody in sight (`DT_BasePlayer`, player.cpp:8183; *measured* in a
/// player's own recording too), and not in the water, where the flag is clear as well. For a quarter of a second at least, or everybody who hops would be shot
/// from the air.
/// </remarks>
internal sealed class HighlightFinder
{
    /// <summary>`TF_DEATH_FEIGN_DEATH`, `DMG_BLAST`, `TF_DMG_CUSTOM_HEADSHOT`, `TF_DMG_CUSTOM_BACKSTAB` and `TF_CLASS_MEDIC`.</summary>
    private const int Feigned = 0x20, Blast = 1 << 6, CustomHeadshot = 1, CustomBackstab = 2, MedicClass = 5;

    private const int OnGround = 1;

    /// <summary>In seconds: in the air for an airshot, between two kills of a streak, and after a death the kills of what the dead one had shot.</summary>
    private const double InAir = 0.25, Between = 10d, Outlives = 3d;

    /// <summary>The fewest kills that are a streak, and that make a life worth a look.</summary>
    private const int StreakKills = 3, LifeKills = 4;

    /// <summary>What the kill feed calls shots that fly, where the damage is no blast or an old demo does not say (tf_gamerules.cpp:12115-12351, `item_logname`).</summary>
    private static readonly string[] Flying =
    [
        "tf_projectile", "arrow", "huntsman", "crossbow", "flare", "detonator", "scorch_shot", "manmelter", "cow_mangler", "righteous_bison", "pomson",
        "dragons_fury", "guillotine", "rescue_ranger", "loose_cannon",
    ];

    /// <summary>What it calls blasts that nobody shot: a building's, the map's, a grenade in the hand and a cloud that burns.</summary>
    private static readonly string[] NotShot = ["sentry", "wrangler", "pumpkin", "caber", "gas_blast", "dispenser", "world"];

    private readonly List<Highlight> _found = [];
    private readonly Dictionary<int, PlayerInfo> _players = [];
    private readonly Dictionary<int, PlayerInfo> _everyone = [];
    private readonly Dictionary<int, Track> _tracks = [];

    private double _interval = PlaybackClock.DefaultIntervalPerTick;
    private int _last;

    /// <summary>The `m_fFlags` list the demo was written with.</summary>
    public PlayerFlagLayout Layout { get; set; } = PlayerFlagLayout.Current;

    /// <summary>What was found, in the order it begins.</summary>
    /// <returns>It.</returns>
    public IReadOnlyList<Highlight> Found()
    {
        foreach (Track track in _tracks.Values)
        {
            EndLife(track, _last);
        }

        // Stable, so what begins together stands in the order it was found.
        return [.. _found.OrderBy(static one => one.Tick)];
    }

    /// <summary>A message of the demo.</summary>
    /// <param name="message">It.</param>
    /// <param name="table">The name of the table an update is for.</param>
    /// <param name="entities">The entities as the last snapshot left them; null before the first.</param>
    /// <param name="tick">The tick of its packet.</param>
    public void Note(INetMessage message, string? table, EntityStateTable? entities, int tick)
    {
        switch (message)
        {
            case ServerInfoMessage { IntervalPerTick: > 0f } server:
                _interval = server.IntervalPerTick;
                break;
            case CreateStringTableMessage { Name: RosterBuilder.TableName } created:
                RosterBuilder.Replace(created.Entries, _players, _everyone);
                break;
            case UpdateStringTableMessage updated when table == RosterBuilder.TableName:
                RosterBuilder.Apply(updated.Entries, _players, _everyone);
                break;
            case GameEventMessage { Name: "player_death" } death:
                _last = tick;
                Died(death, entities, tick);
                break;
            case GameEventMessage { Name: "player_spawn" } spawn when Whose(spawn) is { } track:
                EndLife(track, tick);
                Begin(track, tick);
                break;
            case GameEventMessage { Name: "player_disconnect" } gone when Whose(gone) is { } track:
                EndLife(track, tick);
                break;
            default:
                break;
        }
    }

    /// <summary>A player's entity came in a snapshot, or left the recorder's sight, where what was last known of it stands still.</summary>
    /// <param name="entity">It.</param>
    /// <param name="inSight">Whether it came.</param>
    public void Came(int entity, bool inSight)
    {
        if (_tracks.TryGetValue(entity, out Track? track))
        {
            track.Hidden = !inSight;
        }
    }

    /// <summary>How a player stands, once a snapshot.</summary>
    /// <param name="player">He.</param>
    /// <param name="tick">The tick of its packet.</param>
    public void Moved(EntityState player, int tick)
    {
        Track track = TrackOf(player.EntityIndex);
        _last = tick;

        if (track.Hidden)
        {
            track.Left = null;
            return;
        }

        // The dead have no ground either. What he did as he died stands until his death is told.
        if (player.LifeState() is > 0)
        {
            return;
        }

        if (track.Spawned is null)
        {
            Begin(track, tick);
        }

        track.Left = player.Flags() is { } flags && (flags & (OnGround | Layout.InWater)) == 0 ? track.Left ?? tick : null;
    }

    private static void Begin(Track track, int tick)
    {
        track.Ended = null;
        track.Spawned = tick;
        track.Left = null;
    }

    private void Died(GameEventMessage death, EntityStateTable? entities, int tick)
    {
        int flags = Number(death, "death_flags") ?? 0;

        if ((flags & Feigned) != 0 || Number(death, "userid") is not { } dead)
        {
            return;
        }

        PlayerInfo? victim = _everyone.TryGetValue(dead, out PlayerInfo known) ? known : null;
        int victimEntity = Number(death, "victim_entindex") ?? victim?.EntityIndex ?? 0;
        PlayerInfo? killer = Number(death, "attacker") is { } by && by != dead && _everyone.TryGetValue(by, out PlayerInfo other) ? other : null;
        EntityState? state = entities is not null && entities.TryGet(victimEntity, out EntityState? held) ? held : null;
        Track fell = TrackOf(victimEntity);
        string victimName = victim?.Name ?? string.Create(CultureInfo.InvariantCulture, $"#{dead}");
        string weapon = Text(death, "weapon") ?? string.Empty;

        if (killer is not { } who)
        {
            _found.Add(new Highlight(HighlightKinds.None, tick, tick, victimEntity, victimName) { Victim = victimName, Weapon = weapon });
        }
        else
        {
            bool medic = state?.PlayerClass() == MedicClass;
            HighlightKinds kinds = medic ? HighlightKinds.Medic : HighlightKinds.None;
            kinds |= Number(death, "customkill") switch
            {
                CustomHeadshot => HighlightKinds.Headshot,
                CustomBackstab => HighlightKinds.Backstab,
                _ => HighlightKinds.None,
            };

            if (fell.Left is { } left && Seconds(left, tick) >= InAir && Flies(weapon, Number(death, "damagebits") ?? 0))
            {
                kinds |= HighlightKinds.Airshot;
            }

            _found.Add(new Highlight(kinds, tick, tick, who.EntityIndex, who.Name)
            {
                Victim = victimName, Weapon = weapon, Kills = 1, Charge = medic ? ChargeOf(state!, entities!) : null,
            });

            Count(TrackOf(who.EntityIndex), who, tick);
        }

        EndLife(fell, tick);
    }

    /// <summary>A kill of a streak and a life: not one of a shot that outlived him.</summary>
    private void Count(Track track, PlayerInfo who, int tick)
    {
        // Another in his slot, whose spawn was not told.
        if (track.Kills > 0 && track.Player.UserId != who.UserId)
        {
            EndLife(track, tick);
            track.Ended = null;
        }

        if (track.Ended is { } ended && Seconds(ended, tick) < Outlives)
        {
            return;
        }

        // Out of sight, or not seen yet: that he kills is all that says he lives.
        if (track.Spawned is null)
        {
            Begin(track, tick);
        }

        if (track.Streak.Count > 0 && Seconds(track.Streak[^1], tick) > Between)
        {
            EndStreak(track);
        }

        track.Player = who;
        track.Streak.Add(tick);
        track.Kills++;
    }

    private void EndStreak(Track track)
    {
        if (track.Streak.Count >= StreakKills)
        {
            _found.Add(new Highlight(HighlightKinds.Streak, track.Streak[0], track.Streak[^1], track.Player.EntityIndex, track.Player.Name) { Kills = track.Streak.Count });
        }

        track.Streak.Clear();
    }

    private void EndLife(Track track, int tick)
    {
        EndStreak(track);

        if (track.Kills >= LifeKills)
        {
            _found.Add(new Highlight(HighlightKinds.Life, track.Spawned ?? tick, tick, track.Player.EntityIndex, track.Player.Name) { Kills = track.Kills });
        }

        track.Kills = 0;
        track.Spawned = null;
        track.Ended = tick;
        track.Left = null;
    }

    private static bool Flies(string weapon, int damage) =>
        ((damage & Blast) != 0 || weapon == "ball" || Array.Exists(Flying, part => weapon.Contains(part, StringComparison.Ordinal))) &&
        !Array.Exists(NotShot, part => weapon.Contains(part, StringComparison.Ordinal));

    /// <summary>A Medic's charge, off whichever of his weapons has one: whole percent, and none rounded up to a full one.</summary>
    private static int? ChargeOf(EntityState medic, EntityStateTable entities)
    {
        foreach (int slot in medic.MyWeapons())
        {
            if (entities.TryGet(slot, out EntityState? weapon) &&
                (weapon.Number("DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel") ?? weapon.Number("DT_LocalTFWeaponMedigunData.m_flChargeLevel")) is { } charge)
            {
                return (int)((charge * 100f) + 0.01f);
            }
        }

        return null;
    }

    private double Seconds(int from, int to) => (to - (long)from) * _interval;

    private Track? Whose(GameEventMessage told) =>
        Number(told, "userid") is { } user && _everyone.TryGetValue(user, out PlayerInfo who) ? TrackOf(who.EntityIndex) : null;

    private Track TrackOf(int entity)
    {
        if (!_tracks.TryGetValue(entity, out Track? track))
        {
            track = new Track();
            _tracks[entity] = track;
        }

        return track;
    }

    /// <summary>A whole number of an event; null for none and for a field that is no whole number, whatever a demo's own list says it is.</summary>
    private static int? Number(GameEventMessage told, string field) => told.Values.GetValueOrDefault(field) switch
    {
        int whole => whole,
        short small => small,
        byte tiny => tiny,
        _ => null,
    };

    private static string? Text(GameEventMessage told, string field) => told.Values.GetValueOrDefault(field) as string;

    /// <summary>What is kept of a player.</summary>
    private sealed class Track
    {
        /// <summary>The tick his life began at; null before he is first seen or kills, and once he is dead.</summary>
        public int? Spawned { get; set; }

        /// <summary>The tick his last life ended at; null while he lives.</summary>
        public int? Ended { get; set; }

        /// <summary>Whether he is out of the recorder's sight.</summary>
        public bool Hidden { get; set; }

        /// <summary>The tick he left the ground at; null on it.</summary>
        public int? Left { get; set; }

        /// <summary>His kills in this life.</summary>
        public int Kills { get; set; }

        /// <summary>Who he is, as of his last kill.</summary>
        public PlayerInfo Player { get; set; }

        /// <summary>The ticks of the kills that may yet be a streak.</summary>
        public List<int> Streak { get; } = [];
    }
}
