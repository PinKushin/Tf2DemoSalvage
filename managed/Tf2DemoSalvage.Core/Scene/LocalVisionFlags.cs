using System;
using System.Globalization;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One computation of `UpdateLocalPlayerVisionFlags` (`cdll_util.cpp:94-104`) without the watcher's
/// `tf_spectate_pyrovision`, which is read when the flags are used (B873 review 6, items 2-3).
/// </summary>
/// <param name="Vision">`GetVisionFilterFlags( false )` without the cvar.</param>
/// <param name="Spectator">Whether the local player is on `TEAM_SPECTATOR`, where the cvar joins.</param>
/// <param name="Forced">`m_nForceVisionFilterFlags`, the freeze cam's.</param>
public readonly record struct LocalVisionFlags(int Vision, bool Spectator, int Forced)
{
    /// <summary>The watcher's cvar `GetVisionFilterFlags` reads for a spectator (`c_tf_player.cpp:8083`).</summary>
    public const string SpectatePyrovision = "tf_spectate_pyrovision";

    /// <summary>`g_nLocalPlayerVisionFlags` and `g_nLocalPlayerVisionFlagsWeaponsCheck` with the cvar as read.</summary>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision`.</param>
    /// <returns>Both flag sets.</returns>
    /// <remarks>
    /// `if ( GetTeamNumber() == TEAM_SPECTATOR )` ORs `TF_VISION_FILTER_PYRO` while the cvar is true
    /// (`c_tf_player.cpp:8080-8087`); the weapon check returns the forced flags first when they are nonzero
    /// (`:8048-8051`), which the cvar never reaches.
    /// </remarks>
    public (int Vision, int WeaponVision) With(bool spectatePyrovision)
    {
        int vision = Spectator && spectatePyrovision ? Vision | VisionModels.PyroFlag : Vision;

        return (vision, Forced != 0 ? Forced : vision);
    }

    /// <summary>
    /// `ConVar::GetBool()`: `!!GetInt()`, whose integer is `(int)( fNewValue )` of `( float )atof( value )`
    /// (`ConVar::InternalSetValue`, `convar.cpp:792`, `:802`).
    /// </summary>
    /// <param name="value">The cvar's string; null for its default.</param>
    /// <returns>Whether it reads as true.</returns>
    /// <remarks>
    /// `atof` reads the longest numeric prefix and stops at the first character that cannot continue it — "1abc" is 1,
    /// "0.5" is 0.5, "abc" is 0 (B873 review 6, item 10). **Through a float** (review 7, S6): "0.9999999999" is 1.0f, so
    /// true, where the double truncates to 0.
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
                return (int)(float)number != 0;
            }
        }

        return false;
    }
}
