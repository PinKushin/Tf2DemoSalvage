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
/// <param name="Player">The entity whose moment it is: who killed, or who died by nobody's hand.</param>
/// <param name="Name">Their name then.</param>
public sealed record Highlight(HighlightKinds Kinds, int Tick, int End, int Player, string Name)
{
    /// <summary>Who died; null for a streak and a life.</summary>
    public string? Victim { get; init; }

    /// <summary>What with, as the event names it; null for a streak and a life.</summary>
    public string? Weapon { get; init; }

    /// <summary>How many kills it has.</summary>
    public int Kills { get; init; }

    /// <summary>How much of an ÜberCharge a dead Medic had, in percent; null where no Medic died.</summary>
    public int? Charge { get; init; }
}

/// <summary>Finds a demo's moments while <see cref="ItemLookAhead"/> walks it: every kill, and what of them makes more than one (D300 step 2).</summary>
/// <remarks>
/// Above Valve, whose own list is the `.txt` a player's `ds_mark` and killstreaks leave beside a demo they record themselves; this one is found in any demo.
///
/// **Off the ground** is the server's own `FL_ONGROUND`, which a SourceTV recording has for everybody and a player's own only for the recorder
/// (<see cref="EntityState.Flags"/>). Where it is not sent, somebody whose height changes faster than stairs allow is taken for flying. And for a quarter of a
/// second at least, or everybody who hops would be shot from the air.
/// </remarks>
internal sealed class HighlightFinder
{
    /// <summary>`TF_DEATH_FEIGN_DEATH`, `DMG_BLAST`, `TF_DMG_CUSTOM_HEADSHOT`, `TF_DMG_CUSTOM_BACKSTAB` and `TF_CLASS_MEDIC`.</summary>
    private const int Feigned = 0x20, Blast = 1 << 6, CustomHeadshot = 1, CustomBackstab = 2, MedicClass = 5;

    private const int OnGround = 1;

    /// <summary>What a moment takes, in seconds: in the air, between two kills of a streak, and looked back for a climb or a fall.</summary>
    private const double InAir = 0.25, Between = 10d, LookedBack = 0.25;

    /// <summary>The height gained or lost in <see cref="LookedBack"/> that no stairs give: 360 units a second.</summary>
    private const float Flown = 90f;

    /// <summary>The fewest kills that are a streak, and that make a life worth a look.</summary>
    private const int StreakKills = 3, LifeKills = 4;

    private readonly List<Highlight> _found = [];
    private readonly Dictionary<int, PlayerInfo> _players = [];
    private readonly Dictionary<int, PlayerInfo> _everyone = [];
    private readonly Dictionary<int, Track> _tracks = [];

    private double _interval = PlaybackClock.DefaultIntervalPerTick;

    /// <summary>What was found, in the order it begins.</summary>
    /// <returns>It.</returns>
    public IReadOnlyList<Highlight> Found()
    {
        foreach (Track track in _tracks.Values)
        {
            EndStreak(track);
            EndLife(track, track.Seen);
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
                Died(death, entities, tick);
                break;
            case GameEventMessage { Name: "player_spawn" } spawn when Number(spawn, "userid") is { } user && _everyone.TryGetValue(user, out PlayerInfo who):
                EndLife(TrackOf(who.EntityIndex), tick);
                TrackOf(who.EntityIndex).Spawned = tick;
                break;
            default:
                break;
        }
    }

    /// <summary>Where a player is, once a snapshot.</summary>
    /// <param name="player">He.</param>
    /// <param name="tick">The tick of its packet.</param>
    public void Moved(EntityState player, int tick)
    {
        Track track = TrackOf(player.EntityIndex);
        track.Spawned ??= tick;
        track.Seen = tick;

        bool flies;

        if (player.Flags() is { } flags)
        {
            flies = (flags & OnGround) == 0;
        }
        else
        {
            float height = player.Origin()?.Z ?? 0f;
            track.Heights.Enqueue((tick, height));

            while (track.Heights.Count > 1 && Seconds(track.Heights.Peek().Tick, tick) > LookedBack)
            {
                track.Heights.Dequeue();
            }

            flies = Math.Abs(height - track.Heights.Peek().Height) > Flown;
        }

        track.Left = flies ? track.Left ?? tick : null;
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
        string victimName = victim?.Name ?? NameOf(dead);

        if (killer is not { } who)
        {
            _found.Add(new Highlight(HighlightKinds.None, tick, tick, victimEntity, victimName) { Victim = victimName, Weapon = Text(death, "weapon") });
        }
        else
        {
            string weapon = Text(death, "weapon") ?? string.Empty;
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
        fell.Left = null;
    }

    /// <summary>A kill of a streak and a life.</summary>
    private void Count(Track track, PlayerInfo who, int tick)
    {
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
    }

    /// <summary>Whether a shot of a weapon flies, and is no more than a bullet with a place to hit.</summary>
    private static bool Flies(string weapon, int damage) =>
        ((damage & Blast) != 0 && !weapon.Contains("sentry", StringComparison.Ordinal)) ||
        weapon.Contains("arrow", StringComparison.Ordinal) || weapon.Contains("huntsman", StringComparison.Ordinal) ||
        weapon.Contains("crossbow", StringComparison.Ordinal) || weapon.Contains("flare", StringComparison.Ordinal);

    /// <summary>A Medic's charge, off whichever of his weapons has one.</summary>
    private static int? ChargeOf(EntityState medic, EntityStateTable entities)
    {
        foreach (int slot in medic.MyWeapons())
        {
            if (entities.TryGet(slot, out EntityState? weapon) &&
                (weapon.Number("DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel") ?? weapon.Number("DT_LocalTFWeaponMedigunData.m_flChargeLevel")) is { } charge)
            {
                return (int)MathF.Round(charge * 100f);
            }
        }

        return null;
    }

    private double Seconds(int from, int to) => (to - (long)from) * _interval;

    private Track TrackOf(int entity)
    {
        if (!_tracks.TryGetValue(entity, out Track? track))
        {
            track = new Track();
            _tracks[entity] = track;
        }

        return track;
    }

    private static string NameOf(int user) => string.Create(CultureInfo.InvariantCulture, $"#{user}");

    private static int? Number(GameEventMessage told, string field) =>
        told.Values.TryGetValue(field, out object? value) && value is IConvertible number and not string ? number.ToInt32(CultureInfo.InvariantCulture) : null;

    private static string? Text(GameEventMessage told, string field) => told.Values.GetValueOrDefault(field) as string;

    /// <summary>What is kept of a player.</summary>
    private sealed class Track
    {
        /// <summary>The tick he left the ground at; null on it.</summary>
        public int? Left { get; set; }

        /// <summary>The tick his life began at, the last one he was seen at, and his kills in it.</summary>
        public int? Spawned { get; set; }

        /// <summary>The last tick he was seen at.</summary>
        public int Seen { get; set; }

        /// <summary>His kills in this life.</summary>
        public int Kills { get; set; }

        /// <summary>Who he is, as of his last kill.</summary>
        public PlayerInfo Player { get; set; }

        /// <summary>The ticks of the kills that may yet be a streak.</summary>
        public List<int> Streak { get; } = [];

        /// <summary>How high he was, where his flags are not sent.</summary>
        public Queue<(int Tick, float Height)> Heights { get; } = [];
    }
}
