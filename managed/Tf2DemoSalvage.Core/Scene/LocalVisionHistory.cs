using System;
using System.Collections.Generic;
using System.Globalization;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The local player's vision flags as each frame of the recording computed them — `UpdateLocalPlayerVisionFlags`
/// (`cdll_util.cpp:94-104`) — with the watcher's `tf_spectate_pyrovision` left to the moment it is read (B873 review 6,
/// items 2-3).
/// </summary>
/// <remarks>
/// **The cvar is the only input of `GetVisionFilterFlags` that is the watcher's, not the recording's**: the opt-in
/// attribute, the holiday and the freeze cam's forced flags are all the demo's, so the build keeps them per frame and
/// the view ORs `TF_VISION_FILTER_PYRO` in for a local player on `TEAM_SPECTATOR` while the cvar is true
/// (`c_tf_player.cpp:8080-8087`). The engine reads the cvar every frame, so a console change takes effect at the next
/// frame with no decode at all — as here.
/// </remarks>
public sealed class LocalVisionHistory
{
    private readonly List<int> _ticks = [];

    private readonly List<(int Vision, bool Spectator, int Forced)> _values = [];

    /// <summary>Records one frame's flags; only a change is kept.</summary>
    /// <param name="tick">The packet the frame read.</param>
    /// <param name="vision">`GetVisionFilterFlags( false )` without the cvar.</param>
    /// <param name="spectator">Whether the local player is on `TEAM_SPECTATOR`.</param>
    /// <param name="forced">`m_nForceVisionFilterFlags`, the freeze cam's.</param>
    internal void Note(int tick, int vision, bool spectator, int forced)
    {
        if (_values.Count > 0 && _values[^1] == (vision, spectator, forced))
        {
            return;
        }

        if (_ticks.Count > 0 && _ticks[^1] == tick)
        {
            _values[^1] = (vision, spectator, forced);
            return;
        }

        _ticks.Add(tick);
        _values.Add((vision, spectator, forced));
    }

    /// <summary>`g_nLocalPlayerVisionFlags` and `g_nLocalPlayerVisionFlagsWeaponsCheck` of the frame drawing a tick.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision` as that frame read it.</param>
    /// <returns>Both flag sets; 0 before the first frame.</returns>
    /// <remarks>
    /// The weapon check returns the forced flags first when they are nonzero (`c_tf_player.cpp:8048-8051`), which the
    /// cvar never reaches.
    /// </remarks>
    public (int Vision, int WeaponVision) At(double tick, bool spectatePyrovision)
    {
        int at = _ticks.BinarySearch((int)Math.Floor(tick));
        int index = at >= 0 ? at : ~at - 1;

        if (index < 0)
        {
            return (0, 0);
        }

        (int vision, bool spectator, int forced) = _values[index];

        if (spectator && spectatePyrovision)
        {
            vision |= VisionModels.PyroFlag;
        }

        return (vision, forced != 0 ? forced : vision);
    }

    /// <summary>`ConVar::GetBool()`: `!!GetInt()`, whose integer is the value's `atof`, truncated (`convar.cpp`).</summary>
    /// <param name="value">The cvar's string; null for its default.</param>
    /// <returns>Whether it reads as true.</returns>
    /// <remarks>
    /// `atof` reads the longest numeric prefix and stops at the first character that cannot continue it — "1abc" is 1,
    /// "0.5" is 0.5, "abc" is 0 (B873 review 6, item 10).
    /// </remarks>
    public static bool IsTrue(string? value)
    {
        if (value is null)
        {
            return false;
        }

        string text = value.TrimStart();

        // The longest prefix `double.TryParse` accepts is `atof`'s, for the decimal forms a cvar holds.
        for (int length = text.Length; length > 0; length--)
        {
            if (double.TryParse(
                text.AsSpan(0, length),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture,
                out double number))
            {
                return (int)number != 0;
            }
        }

        return false;
    }
}

/// <summary>
/// The value `tf_spectate_pyrovision` had when each update was PLAYED, which a TF weapon's world-model translation baked
/// in (B873 review 6, item 3).
/// </summary>
/// <remarks>
/// **The engine keeps a weapon's translated model until its next update**: `CTFWeaponBase::UpdateModelIndex` and
/// `C_BaseCombatWeapon::OnDataChanged` translate at an update, and a console change runs `VisionMode_ChangeCallback`
/// (`c_tf_player.cpp:153-160`), whose `CalculateVisionUsingCurrentFlags` re-validates wearables only (`:8112-8131`). So
/// an update played before the change keeps the old value's model, one played after takes the new. **A seek backwards
/// replays every update with the value then**, as a demo rewind does — so it starts the record again.
/// </remarks>
public sealed class ConVarPlayback
{
    private readonly List<(double Tick, bool Value)> _changes = [];

    private bool _baseline;

    private bool _current;

    private double _last = double.NaN;

    /// <summary>One frame: the tick it shows and the value it read.</summary>
    /// <param name="tick">The tick drawn.</param>
    /// <param name="value">The cvar as this frame read it.</param>
    public void Observe(double tick, bool value)
    {
        if (double.IsNaN(_last) || tick < _last)
        {
            _baseline = value;
            _changes.Clear();
        }
        else if (value != _current)
        {
            // Every update up to the last frame's tick was played with the old value.
            _changes.Add((_last, value));
        }

        _current = value;
        _last = tick;
    }

    /// <summary>The value the update at a tick was played with.</summary>
    /// <param name="updateTick">The update's tick.</param>
    /// <returns>The value.</returns>
    public bool PlayedWith(int updateTick)
    {
        bool value = _baseline;

        foreach ((double tick, bool changed) in _changes)
        {
            if (tick < updateTick)
            {
                value = changed;
            }
        }

        return value;
    }
}
