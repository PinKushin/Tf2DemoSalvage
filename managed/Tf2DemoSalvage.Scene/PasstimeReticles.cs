using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One player as Pass Time's marks ask of him.</summary>
/// <param name="Index">His entity.</param>
/// <param name="Team">`GetTeamNumber()`.</param>
/// <param name="Alive">`!IsPlayerDead()`.</param>
/// <param name="Conditions">His conditions.</param>
/// <param name="DisguiseTeam">`GetDisguiseTeam()`.</param>
/// <param name="Eye">`EyePosition()`.</param>
/// <param name="Center">`WorldSpaceCenter()`.</param>
/// <param name="AskForBallTime">`AskForBallTime()`.</param>
/// <param name="Targeted">`IsTargetedForPasstimePass()`.</param>
public readonly record struct PasstimePlayer(
    int Index, int Team, bool Alive, PlayerConditions Conditions, int DisguiseTeam, Vector3 Eye, Vector3 Center, float AskForBallTime, bool Targeted);

/// <summary>What the local player's ball gun says while it is in his hands.</summary>
/// <param name="ThrowState">`m_eThrowState`.</param>
/// <param name="PlayerClass">His class.</param>
/// <param name="Forward">His view's forward.</param>
/// <param name="Velocity">`GetAbsVelocity()`.</param>
public readonly record struct PasstimeThrow(int ThrowState, int PlayerClass, Vector3 Forward, Vector3 Velocity);

/// <summary>What one frame's marks are made from.</summary>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="FrameTime">`gpGlobals->frametime`.</param>
/// <param name="Eye">`MainViewOrigin()`.</param>
/// <param name="Forward">`MainViewForward()`.</param>
/// <param name="OnScreen">`HudTransform`: how far from the middle of the screen a place is, 1 at its edges; null for one behind the view.</param>
/// <param name="Local">The local player.</param>
/// <param name="Observing">The entity he watches unless he roams, 0 for none, and null for one who does not observe (`IsObserver()`).</param>
/// <param name="Players">Every player who is not dormant.</param>
/// <param name="Ball">The ball's entity; 0 for none.</param>
/// <param name="BallTeam">Its team.</param>
/// <param name="BallHidden">Its `EF_NODRAW`.</param>
/// <param name="BallCenter">Its `WorldSpaceCenter()`.</param>
/// <param name="Carrier">Who has it; 0 for nobody.</param>
/// <param name="Homing">Whether it flies at somebody.</param>
/// <param name="PassTarget">The local player's `GetPasstimePassTarget()`; 0 for none.</param>
/// <param name="MaxPassRange">`GetMaxPassRange()`.</param>
/// <param name="Goals">Each goal's entity, team, whether its trigger is off, and `WorldSpaceCenter()`.</param>
/// <param name="Throw">The gun in the local player's hands; null for any other weapon.</param>
/// <param name="Setting">A server's convar by name.</param>
/// <param name="Trace">`UTIL_TraceHull` with `MASK_PLAYERSOLID` past the players: from, to and half the box's width.</param>
public readonly record struct PasstimeFrame(
    float CurTime,
    float FrameTime,
    Vector3 Eye,
    Vector3 Forward,
    Func<Vector3, float?> OnScreen,
    int Local,
    int? Observing,
    IReadOnlyList<PasstimePlayer> Players,
    int Ball,
    int BallTeam,
    bool BallHidden,
    Vector3 BallCenter,
    int Carrier,
    bool Homing,
    int PassTarget,
    float MaxPassRange,
    IReadOnlyList<(int Entity, int Team, bool Disabled, Vector3 Center)> Goals,
    PasstimeThrow? Throw,
    Func<string, float> Setting,
    Func<Vector3, Vector3, float, BspTrace> Trace);

/// <summary>The marks Pass Time's client puts into the world: `C_PasstimeReticle` and its six kinds (`tf_hud_passtime_reticle.cpp`, B1349).</summary>
/// <remarks>
/// <code>
/// ball       (:147) the carrier, else the ball: never the local player, a hidden one, another team's or whom an observer watches.
///                    64 across, 1 to 3 times that from 768 to 4096 away, twice when it homes or he is its target, who then see it blink
/// goal       (:204) his own team's goals while he carries it, within 53 degrees of his view: a ring that pulses, an arrow that rises 64 each second
/// pass       (:266) while he carries it: on his target, else fainter on the one nearest the middle of the screen he could pass to
/// bounce     (:410) where a throw would land, yellow, while he winds up (`CPasstimeGun::UpdateThrowArch`, tf_weapon_passtime_gun.cpp:915)
/// player     (:441) a shield on whom a wall hides: mates always, foes while he carries it (`tf_passtime_player_reticles_*`)
/// ask        (:554) over one who asks for the ball, five times a second
/// </code>
/// Each is a `CFXQuad` that turns while it is seen (`fx_quad.cpp:79`), so a mark's turn after a jump is not the playthrough's. *Interpolated*:
/// `GetPercentInvisible() > 0` is asked as the condition that makes him so, and no player stands in the way of a throw or of a pass.
/// </remarks>
public sealed class PasstimeReticles
{
    private const string Folder = "passtime/hud/";
    private const string Ring = Folder + "passtime_ball_reticle_piece_1", Arrows = Folder + "passtime_ball_reticle_piece_2";
    private const string Lock = Folder + "passtime_ball_reticle_passlock", Ask = Folder + "passtime_pass_to_me_prompt";
    private const string RedShield = Folder + "passtime_teamicon_red", BlueShield = Folder + "passtime_teamicon_blue";

    private const int Red = SceneTeams.Red, Blu = SceneTeams.Blu;

    /// <summary>`THROWSTATE_CHARGING`, `_CHARGED` and `_THROWN` (`tf_weapon_passtime_gun.h:94-102`).</summary>
    private const int Charging = 1, Charged = 2, Thrown = 3;

    private readonly Dictionary<(Mark Kind, int Entity, int Part), Sprite> _sprites = [];

    private enum Mark
    {
        Ball,
        Goal,
        Pass,
        Bounce,
        Player,
        Ask,
    }

    /// <summary>Every material they draw with, which a map loads.</summary>
    public static IReadOnlyList<string> Materials { get; } = [Ring, Arrows, Lock, Ask, RedShield, BlueShield];

    /// <summary>What is seen now.</summary>
    public ImpactEffect Effect { get; } = new();

    /// <summary>Everything gone, as for another level.</summary>
    public void Clear()
    {
        _sprites.Clear();
        Effect.Quads.Clear();
    }

    /// <summary>One frame's `OnClientThink` of each, and the turn its draw adds.</summary>
    /// <param name="frame">The frame.</param>
    public void Step(in PasstimeFrame frame)
    {
        foreach (((Mark kind, _, _), Sprite sprite) in _sprites)
        {
            // The bounce mark alone stays as it was where nothing moves it: its `Update` hides it for an observer only.
            sprite.Alpha = kind == Mark.Bounce ? sprite.Alpha : 0f;
        }

        PasstimePlayer? local = Find(frame.Players, frame.Local);

        BallMark(frame, local);

        if (frame.Ball != 0 && frame.Carrier == frame.Local && frame.Observing is null && local is { } carrier)
        {
            Goals(frame, carrier);
            Pass(frame, carrier);
        }

        Others(frame, local);
        Bounce(frame, local);
        Effect.Quads.Clear();

        foreach (Sprite sprite in _sprites.Values)
        {
            if (sprite.Alpha <= 0f)
            {
                continue;
            }

            // `anglemod`, on a draw that did not return for an alpha of 0.
            sprite.Yaw = (sprite.Yaw + (sprite.Spin * frame.FrameTime)) % 360f;
            Effect.Quads.Add(new ImpactQuad(
                sprite.Material, sprite.Origin, sprite.Normal, (sprite.Scale, sprite.Scale), (sprite.Alpha, sprite.Alpha), float.MaxValue, sprite.Yaw)
            {
                Color = sprite.Color,
            });
        }
    }

    private void BallMark(in PasstimeFrame frame, PasstimePlayer? local)
    {
        PasstimePlayer? carrier = frame.Carrier != 0 ? Find(frame.Players, frame.Carrier) : null;
        int entity = frame.Carrier != 0 ? frame.Carrier : frame.Ball;
        int team = frame.Carrier != 0 ? carrier?.Team ?? 0 : frame.BallTeam;

        if (frame.Ball == 0 || entity == frame.Local || (frame.Carrier != 0 ? carrier is null : frame.BallHidden) ||
            (team != 0 && team != (local?.Team ?? 0)) || frame.Observing == entity)
        {
            return;
        }

        Vector3 at = carrier?.Center ?? frame.BallCenter;
        bool aimed = frame.Homing || local is { Targeted: true };
        float alpha = aimed ? Blink(frame.CurTime) : 180f / 255f;
        float scale = Remap(Vector3.Distance(at, frame.Eye), 768f, 4096f, 1f, 3f) * (aimed ? 128f : 64f);

        Set(Mark.Ball, 0, 0, (Ring, 360f), (at, -frame.Forward), TeamColor(team), alpha, scale);
        Set(Mark.Ball, 0, 1, (Arrows, 360f), (at, -frame.Forward), TeamColor(team), alpha, scale);
    }

    private void Goals(in PasstimeFrame frame, PasstimePlayer carrier)
    {
        foreach ((int entity, int team, bool disabled, Vector3 at) in frame.Goals)
        {
            float facing = Vector3.Dot(frame.Forward, Vector3.Normalize(at - frame.Eye));

            if (disabled || team != carrier.Team || facing < 0.6f)
            {
                continue;
            }

            float faint = Remap(facing, 0.8f, 1f, 1f, 0.3f);
            float pulse = Math.Clamp(MathF.Cos(frame.CurTime * 10f), 0f, 1f);
            float rises = 1f - (frame.CurTime % 1f);
            Vector3 above = at + new Vector3(0f, 0f, rises * 64f);

            Set(Mark.Goal, entity, 0, (Ring, 50f), (at, -frame.Forward), TeamColor(team), Byte(pulse * (120f * faint)), 256f);
            Set(Mark.Goal, entity, 1, (Arrows, 0f), (above, -frame.Forward), TeamColor(team), Byte(rises * (255f * faint)), 128f);
        }
    }

    private void Pass(in PasstimeFrame frame, PasstimePlayer carrier)
    {
        if (frame.PassTarget != 0 && Find(frame.Players, frame.PassTarget) is { } aimed)
        {
            float scale = Remap(Vector3.Distance(aimed.Center, frame.Eye), 768f, 8192f, 1f, 8f) * 128f;

            PassMarks((aimed.Center, -frame.Forward), TeamColor(carrier.Team), Blink(frame.CurTime), 1f, scale);
        }
        else if (Hint(frame, carrier) is { } hint)
        {
            float pulse = Math.Clamp(MathF.Cos(frame.CurTime * 20f), 0.3f, 1f);
            float scale = Remap(Vector3.Distance(hint.Player.Center, frame.Eye), 768f, 8192f, 1f, 8f) * 64f;

            PassMarks(
                (hint.Player.Center, -frame.Forward), TeamColor(0), Byte(200f * pulse * Math.Clamp(hint.Score + 0.5f, 0f, 1f)), 80f / 255f, scale);
        }
    }

    private void PassMarks((Vector3 At, Vector3 Normal) place, Vector3 color, float alpha, float ring, float scale)
    {
        Set(Mark.Pass, 0, 0, (Lock, 100f), place, color, alpha, scale);
        Set(Mark.Pass, 0, 1, (Ring, 0f), place, TeamColor(0), ring, scale);
        Set(Mark.Pass, 0, 2, (Arrows, 0f), place, color, alpha, scale);
    }

    /// <summary>`FindPassHintTarget` (:336).</summary>
    private static (PasstimePlayer Player, float Score)? Hint(in PasstimeFrame frame, PasstimePlayer carrier)
    {
        (PasstimePlayer Player, float Score)? best = null;
        float narrow = MathF.Cos(float.DegreesToRadians(35f));

        foreach (PasstimePlayer player in frame.Players)
        {
            Vector3 to = player.Eye - frame.Eye;
            float away = to.Length();

            if (CanTake(carrier, player) && away <= frame.MaxPassRange - 400f && Vector3.Dot(to / away, frame.Forward) > narrow &&
                frame.OnScreen(player.Eye) is { } off && 0.5f - off > (best?.Score ?? float.MinValue) && frame.Trace(frame.Eye, player.Eye, 0f).Fraction >= 1f)
            {
                best = (player, 0.5f - off);
            }
        }

        return best;
    }

    /// <summary>`BValidPassTarget` (tf_weapon_passtime_gun.cpp:876) and `BCanPlayerPickUpBall` (c_tf_passtime_logic.cpp:247).</summary>
    /// <remarks>*Not asked*: `IsAllowedToPickUpFlag`, which an attribute alone denies, and an Engineer with a building in his arms.</remarks>
    private static bool CanTake(PasstimePlayer carrier, PasstimePlayer player)
    {
        bool disguised = player.Conditions.Has(PlayerConditions.Disguised);

        if (player.Index == carrier.Index || !player.Alive ||
            (player.Team == carrier.Team ? disguised : !disguised || player.DisguiseTeam != carrier.Team) || player.Conditions.IsStealthed)
        {
            return false;
        }

        foreach (int condition in Untouchable)
        {
            if (player.Conditions.Has(condition))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The conditions `BCanPlayerPickUpBall` refuses; any stun stands for `IsControlStunned`.</summary>
    private static readonly int[] Untouchable =
    [
        PlayerConditions.Invulnerable,
        PlayerConditions.Phase,
        PlayerConditions.InvulnerableWearingOff,
        SelectedToTeleport,
        PlayerConditions.StealthedBlink,
        PlayerConditions.Taunting,
        PlayerConditions.HalloweenGhostMode,
        PlayerConditions.Stunned,
    ];

    /// <summary>`TF_COND_SELECTED_TO_TELEPORT` (`tf_shareddefs.h`).</summary>
    private const int SelectedToTeleport = 10;

    private void Others(in PasstimeFrame frame, PasstimePlayer? local)
    {
        bool carries = frame.Carrier == frame.Local, watches = frame.Observing is not null;

        foreach (PasstimePlayer player in frame.Players)
        {
            // `GetVectorInHudSpace`, which says no behind the view.
            if (player.Index == frame.Local || !player.Alive || Vector3.Dot(player.Eye - frame.Eye, frame.Forward) <= 0f)
            {
                continue;
            }

            if (!watches && local is { Alive: true } he)
            {
                Shield(frame, he, player, carries);
            }

            // One who watches sees everybody's.
            if (player.AskForBallTime >= frame.CurTime && (watches || (local is { Alive: true } mate && (carries || mate.Team == player.Team))))
            {
                Vector3 at = player.Eye + new Vector3(0f, 0f, 16f);
                bool lit = ((int)(frame.CurTime * 10f) & 1) != 0;

                Set(
                    Mark.Ask, player.Index, 0, (Ask, 0f), (at, -frame.Forward), Vector3.One, lit ? 200f / 255f : 0f,
                    Remap(Vector3.Distance(at, frame.Eye), 1024f, 4096f, 40f, 200f));
            }
        }
    }

    private void Shield(in PasstimeFrame frame, PasstimePlayer local, PasstimePlayer player, bool carries)
    {
        bool passes = player.Conditions.Has(PlayerConditions.Disguised) && player.DisguiseTeam == local.Team;
        bool mate = player.Team == local.Team || passes;
        int detail = (int)frame.Setting(mate ? "tf_passtime_player_reticles_friends" : "tf_passtime_player_reticles_enemies");
        int team = mate ? local.Team : player.Team;

        if (player.Conditions.IsStealthed || detail <= 0 || (detail == 1 && !carries) || team is not (Red or Blu) ||
            frame.Trace(frame.Eye, player.Eye, 0f).Fraction >= 1f)
        {
            return;
        }

        Set(
            Mark.Player, player.Index, team, (team == Red ? RedShield : BlueShield, 0f), (player.Eye, -frame.Forward), Vector3.One, 100f / 255f,
            Remap(Vector3.Distance(player.Eye, frame.Eye), 1024f, 4096f, 80f, 128f));
    }

    /// <summary>`CPasstimeGun::ClientThink` (:1083) and `UpdateThrowArch` (:915).</summary>
    private void Bounce(in PasstimeFrame frame, PasstimePlayer? local)
    {
        if (frame.Observing is null && frame.Throw is { ThrowState: Charging or Charged } winds && frame.PassTarget == 0 && local is { } he &&
            Lands(frame, winds, he.Eye) is { } strikes)
        {
            Vector3 yellow = new(1f, 1f, 0f);

            Set(Mark.Bounce, 0, 0, (Lock, 0f), strikes, yellow, 200f / 255f, 160f);
            Set(Mark.Bounce, 0, 1, (Ring, 200f), (strikes.At, -frame.Forward), yellow, 200f / 255f, 80f);
        }
        else if (frame.Observing is not null || frame.Throw is not { ThrowState: Thrown })
        {
            foreach (((Mark kind, _, _), Sprite sprite) in _sprites)
            {
                sprite.Alpha = kind == Mark.Bounce ? 0f : sprite.Alpha;
            }
        }
    }

    /// <summary>Where a throw first strikes: a hundred steps of a sixteenth of a second, each of eight; null where it does not.</summary>
    private static (Vector3 At, Vector3 Normal)? Lands(in PasstimeFrame frame, PasstimeThrow winds, Vector3 eye)
    {
        const float Step = 1f / 16f / 8f;

        (float speed, float arc) = ClassNames.TryGetValue(winds.PlayerClass, out string? name)
            ? (frame.Setting("tf_passtime_throwspeed_" + name), frame.Setting("tf_passtime_throwarc_" + name))
            : (1000f, 0.3f);
        Vector3 velocity = Vector3.Normalize(Vector3.Lerp(winds.Forward, Vector3.UnitZ, arc)) * speed;

        velocity += winds.Forward * (frame.Setting("tf_passtime_throwspeed_velocity_scale") * Vector3.Dot(winds.Forward, winds.Velocity));

        Vector3 at = eye;
        float damping = Step * frame.Setting("tf_passtime_ball_damping_scale"), size = frame.Setting("tf_passtime_ball_sphere_radius") / 3f;

        for (int point = 0; point < 100; point++)
        {
            Vector3 start = at;

            for (int sample = 0; sample < 8; sample++)
            {
                velocity.Z -= Step * 800f;
                velocity -= velocity * damping;
                at += velocity * Step;
            }

            // `DidHit()`.
            BspTrace hit = frame.Trace(start, at, size);

            if (hit.Fraction < 1f || hit.StartSolid)
            {
                return (Vector3.Lerp(start, at, hit.Fraction), new Vector3(hit.Normal.X, hit.Normal.Y, hit.Normal.Z));
            }
        }

        return null;
    }

    /// <summary>`s_pThrowSpeedConvars` and `s_pThrowArcConvars`' order.</summary>
    private static readonly Dictionary<int, string> ClassNames = new()
    {
        [1] = "scout",
        [2] = "sniper",
        [3] = "soldier",
        [4] = "demoman",
        [5] = "medic",
        [6] = "heavy",
        [7] = "pyro",
        [8] = "spy",
        [9] = "engineer",
    };

    /// <summary>`GetTeamColor` (:23-31): "sampled from HUD art".</summary>
    private static Vector3 TeamColor(int team) => team switch
    {
        Red => new Vector3(0xFF, 0x51, 0x51) / 255f,
        Blu => new Vector3(0xA5, 0xDE, 0xFF) / 255f,
        _ => new Vector3(0xF5, 0xE7, 0xDE) / 255f,
    };

    /// <summary>`(int)( fmodf( curtime * 3, 1 ) * 255 )`.</summary>
    private static float Blink(float curTime) => Byte(curTime * 3f % 1f * 255f);

    /// <summary>What a float is as the byte it is handed over in.</summary>
    private static float Byte(float value) => MathF.Truncate(value) / 255f;

    /// <summary>`RemapValClamped`.</summary>
    private static float Remap(float value, float from, float to, float low, float high) =>
        low + ((high - low) * Math.Clamp((value - from) / (to - from), 0f, 1f));

    private static PasstimePlayer? Find(IReadOnlyList<PasstimePlayer> players, int index)
    {
        for (int at = 0; at < players.Count; at++)
        {
            if (players[at].Index == index)
            {
                return players[at];
            }
        }

        return null;
    }

    private void Set(
        Mark kind, int entity, int part, (string Material, float Spin) made, (Vector3 At, Vector3 Normal) place, Vector3 color, float alpha, float scale)
    {
        if (!_sprites.TryGetValue((kind, entity, part), out Sprite? sprite))
        {
            _sprites[(kind, entity, part)] = sprite = new Sprite(made.Material, made.Spin);
        }

        (sprite.Origin, sprite.Normal, sprite.Color, sprite.Alpha, sprite.Scale) = (place.At, place.Normal, color, alpha, scale);
    }

    /// <summary>`CreateReticleSprite` (:608).</summary>
    private sealed class Sprite(string material, float spin)
    {
        public string Material { get; } = material;

        public float Spin { get; } = spin;

        public float Yaw { get; set; } = 180f;

        public Vector3 Origin { get; set; }

        public Vector3 Normal { get; set; }

        public Vector3 Color { get; set; }

        public float Alpha { get; set; }

        public float Scale { get; set; }
    }
}
