using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// Every drawn player's anim-state feet, advanced once per rendered frame from the eyes the frame draws (B450, B750).
/// </summary>
/// <remarks>
/// <c>C_BaseAnimating::UpdateClientSideAnimations</c> runs once a frame in <c>OnRenderStart</c>, after the interpolation
/// (<c>cdll_client_int.cpp:2156</c>, <c>:2189</c>), and <c>C_TFPlayer::UpdateClientSideAnimation</c> hands each anim state
/// the eyes: the local player's <c>EyeAngles()</c>, <c>InterpolateViewpoint</c>'s local angles (B56), and anyone else's
/// <c>m_angEyeAngles</c>, which the interpolator wrote (<c>c_tf_player.cpp:4279-4288</c>, B749).
/// <c>ComputePoseParam_AimYaw</c> converges the feet by <c>gpGlobals-&gt;frametime</c> (<c>multiplayer_animstate.cpp:1759</c>).
///
/// **The frame time is the FRAME's, whoever was sampled last** (B750 review). A player not updated meanwhile — dead,
/// dormant or <c>EF_NODRAW</c>, where <c>ShouldUpdateAnimState</c> fails (<c>:1381-1395</c>) — keeps his feet, and
/// <c>ClearAnimationState</c> does not touch them (<c>:136-146</c>), so on his return they converge by one frame's time,
/// not by the whole absence. **And once a frame**: every consumer that asks for the players this frame — the moment, the
/// sounds, the bullets — reads the feet that frame turned, where advancing again would step the 45-degree goal again.
///
/// **One per playing viewer, never on the timeline**, for <see cref="DemoPlayer"/>'s reason: it is per-client state.
/// **A reload's anim states are new and run once per skip frame** (B876 part 2): with a frame time from
/// <see cref="NoteFrame"/> — the viewer's own, D267 — a reload (or a move back) runs each player's new anim state over the
/// skip frames before the frame (<see cref="Replay"/>), and a skip's frames turn by that time rather than the ticks they jump.
/// **Above Valve (D268): every new anim state starts with its feet under the eyes**, where the engine's starts at zero
/// and, first updated moving, turns round at 720 a second (`:63-64`, `:1726-1731`, `:1759`): a player first asked for —
/// created, the first frame a custom model's branch leaves, after a backward move with no frame time — is planted at the
/// timeline's feet (which plant him under his eyes when he is created), and a reload's replay plants him at its first
/// update. So a seek draws the feet playing through drew (`docs/ABOVE-VALVE.md`).
/// Keyed on the entity index and checked against the serial, so a new player in a reused slot starts afresh, as a new
/// anim state does (B765 review).
/// </remarks>
public sealed class PlayerFeet
{
    /// <summary>
    /// Each player's feet (null until the class's path first plants them), the frame they were last turned, `m_angRender[YAW]`
    /// as last drawn, and which object in the slot this is.
    /// </summary>
    private readonly Dictionary<int, (FeetYaw? Feet, double Tick, float Rendered, int Serial)> _players = [];

    /// <summary>The tick the current frame shows.</summary>
    private double _frame = double.NaN;

    /// <summary>The seconds the current frame advanced: <c>gpGlobals-&gt;frametime</c>.</summary>
    private float _frameSeconds;

    /// <summary>Advances one player's feet to <paramref name="tick"/>'s frame and says where they point.</summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="tick">The fractional tick this frame shows.</param>
    /// <param name="eyeYaw">The eye yaw the frame draws him with.</param>
    /// <param name="speed">His velocity's three-dimensional length (<c>:1709</c>).</param>
    /// <param name="timelineFeet">The timeline's feet at this tick, started from when there is no earlier frame.</param>
    /// <param name="intervalPerTick">Seconds a tick.</param>
    /// <param name="serial">Which object in the slot he is (B727); a different one starts afresh.</param>
    /// <returns><c>m_flCurrentFeetYaw</c>, which the class's path draws him at (<c>:1765</c>).</returns>
    internal float Advance(
        int entityIndex, double tick, float eyeYaw, float speed, float timelineFeet, float intervalPerTick, int serial = 0)
    {
        BeginFrame(tick, intervalPerTick);

        // Planted the first time the class's path asks: by nobody yet, by a custom model's branch, which never turns the
        // feet (tf_playeranimstate.cpp:340-366), or by the slot's previous occupant.
        if (!_players.TryGetValue(entityIndex, out (FeetYaw? Feet, double Tick, float Rendered, int Serial) known) ||
            known.Serial != serial || known.Feet is not { } stood)
        {
            FeetYaw planted = FeetYaw.Planted(timelineFeet);
            _players[entityIndex] = (planted, tick, planted.Current, serial);

            return planted.Current;
        }

        // Already turned this frame: read, not advanced again.
        if (Same(known.Tick, tick))
        {
            return stood.Current;
        }

        FeetYaw feet = stood;
        feet.Advance(eyeYaw, speed, _frameSeconds);
        _players[entityIndex] = (feet, tick, feet.Current, serial);

        return feet.Current;
    }

    /// <summary>
    /// The drawn yaw of a custom model without the class's animations, which `CTFPlayerAnimState::Update` writes to
    /// `m_angRender` and returns before the feet (`tf_playeranimstate.cpp:340-366`, B765). The feet are left as they stood.
    /// </summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="tick">The fractional tick this frame shows.</param>
    /// <param name="written">The yaw this frame's branch writes, or null when the model does not rotate and it holds.</param>
    /// <param name="timelineYaw">The timeline's drawn yaw at this tick, started from when there is no earlier frame.</param>
    /// <param name="intervalPerTick">Seconds a tick.</param>
    /// <param name="serial">Which object in the slot he is (B727); a different one starts afresh.</param>
    /// <returns><c>m_angRender[YAW]</c>.</returns>
    internal float Render(int entityIndex, double tick, float? written, float timelineYaw, float intervalPerTick, int serial = 0)
    {
        BeginFrame(tick, intervalPerTick);

        // A first frame, or a new object in the slot, holds what the timeline drew him at this tick: zero for a fresh anim
        // state that never rotated, as the timeline itself answers (`m_angRender.Init()`, multiplayer_animstate.cpp:56).
        (FeetYaw? Feet, double Tick, float Rendered, int Serial) known =
            _players.TryGetValue(entityIndex, out (FeetYaw? Feet, double Tick, float Rendered, int Serial) was) && was.Serial == serial
                ? was
                : (null, tick, timelineYaw, serial);
        float rendered = written ?? known.Rendered;
        _players[entityIndex] = (known.Feet, tick, rendered, serial);

        return rendered;
    }

    /// <summary>
    /// The frame about to be sampled (B876 part 2, D267): whether it reloads, whether it is a skip's, and the wall seconds
    /// since the frame before — `gpGlobals->frametime` for a skip's frame, the viewer's own as TF2's is its machine's.
    /// </summary>
    /// <param name="reload">The frame reads from the file's start: every anim state is new (`SkipToTick`, `0x180074e10`).</param>
    /// <param name="skipping">The frame is one of a skip's read loops, or its landing.</param>
    /// <param name="realSeconds">The wall seconds since the frame before; null for none, which keeps the tick rule below.</param>
    /// <remarks>
    /// Read by the next frame <see cref="Advance"/> or <see cref="ReplaysAt"/> starts. A skip's or a reload's frame turns by
    /// <paramref name="realSeconds"/>; a reload with it also replays each player's new anim state over the skip frames
    /// before (<see cref="Replay"/>). With no seconds, or for a played frame, the frame time is the ticks it advanced.
    /// </remarks>
    public void NoteFrame(bool reload, bool skipping, float? realSeconds) => _pending = (reload, skipping, realSeconds);

    /// <summary>What <see cref="NoteFrame"/> said of the next frame, until it starts; a move back is a reload whatever it says.</summary>
    private (bool Reload, bool Skipping, float? Seconds) _pending;

    /// <summary>Whether the current frame is a reload with a frame time, whose players' anim states are replayed.</summary>
    private bool _replays;

    /// <summary>Whether a player's new anim state must be run over the skip frames before this frame first.</summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="tick">The fractional tick this frame shows.</param>
    /// <param name="intervalPerTick">Seconds a tick.</param>
    /// <returns>True once per player in a reload's frame: <see cref="Replay"/> him before <see cref="Advance"/>.</returns>
    internal bool ReplaysAt(int entityIndex, double tick, float intervalPerTick)
    {
        BeginFrame(tick, intervalPerTick);

        return _replays && !_players.ContainsKey(entityIndex);
    }

    /// <summary>
    /// A new anim state run over a reload's skip frames, each by this frame's time (D267); the frame's own
    /// <see cref="Advance"/> then turns it once more.
    /// </summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="serial">Which object in the slot he is.</param>
    /// <param name="frames">
    /// Each skip frame since he was created: the eye yaw and the three-dimensional speed it hands the anim state, or null
    /// where it does not update him (dead, or a custom model's branch), which leaves the feet as they stood
    /// (`ShouldUpdateAnimState`, `multiplayer_animstate.cpp:1381-1395`; `ClearAnimationState` does not touch them).
    /// </param>
    internal void Replay(int entityIndex, int serial, IReadOnlyList<(float EyeYaw, float Travel)?> frames)
    {
        // **Planted under the eyes at its first update, moving or not** (D268, above Valve): TF2's starts at 0 and turns
        // round at 720 a second while he moves (`multiplayer_animstate.cpp:63-64`, `:1726-1731`), so a seek would draw
        // other feet than playing through, which plants him on first sight.
        FeetYaw feet = default;

        foreach ((float EyeYaw, float Travel)? frame in frames)
        {
            if (frame is { } updated)
            {
                feet.Advance(updated.EyeYaw, updated.Travel, _frameSeconds);
            }
        }

        // NaN: no frame, so this frame's `Advance` turns him.
        _players[entityIndex] = (feet, double.NaN, feet.Current, serial);
    }

    /// <summary>The feet as they stand, for <see cref="Restore"/> (D270).</summary>
    /// <returns>A copy.</returns>
    public SavedFeet Save() => new(new(_players), _frame);

    /// <summary>
    /// The feet put back as <paramref name="saved"/> kept them, or every player forgotten for null (D270): a seek's
    /// pre-roll then turns them one frame a tick, as playing through did.
    /// </summary>
    /// <param name="saved">The checkpoint, or null for none.</param>
    public void Restore(SavedFeet? saved)
    {
        _players.Clear();
        _pending = default;
        _replays = false;
        _frame = double.NaN;

        if (saved is null)
        {
            return;
        }

        foreach (KeyValuePair<int, (FeetYaw? Feet, double Tick, float Rendered, int Serial)> pair in saved.Players)
        {
            _players[pair.Key] = pair.Value;
        }

        _frame = saved.Frame;
    }

    /// <summary>Starts <paramref name="tick"/>'s frame, once: every consumer of one frame asks at the same tick.</summary>
    private void BeginFrame(double tick, float intervalPerTick)
    {
        if (Same(tick, _frame))
        {
            return;
        }

        // NaN (no frame yet) and a backward move both fail this; a backward move restarts everyone, as a reload does.
        bool back = !(tick >= _frame);
        (bool reload, bool skipping, float? real) = _pending;
        _pending = default;
        reload |= back;
        float? seconds = reload || skipping ? real : null;
        _replays = reload && seconds is not null;

        if (back || _replays)
        {
            _players.Clear();
        }

        _frameSeconds = seconds ?? (back ? 0f : (float)(tick - _frame) * intervalPerTick);
        _frame = tick;
    }

    /// <summary>The same drawn moment, bit for bit: an identity, not a range.</summary>
    private static bool Same(double left, double right) =>
        System.BitConverter.DoubleToInt64Bits(left) == System.BitConverter.DoubleToInt64Bits(right);
}

/// <summary>Every player's feet and the frame they were turned at, copied by <see cref="PlayerFeet.Save"/> (D270): a seek's checkpoint.</summary>
public sealed class SavedFeet
{
    internal SavedFeet(Dictionary<int, (FeetYaw? Feet, double Tick, float Rendered, int Serial)> players, double frame)
    {
        Players = players;
        Frame = frame;
    }

    internal Dictionary<int, (FeetYaw? Feet, double Tick, float Rendered, int Serial)> Players { get; }

    internal double Frame { get; }
}
