using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One bubble round a player: a `C_LocalTempEntity`, `m_pTempShield` until it fades (B987).</summary>
/// <param name="Player">The player it is attached to, `clientIndex`.</param>
/// <param name="Made">The tick it was made.</param>
/// <param name="Skin">`m_nSkin`.</param>
/// <param name="Scale">`SetModelScale`, his own as it was made.</param>
/// <param name="Angles">His `GetAbsAngles()` as it was made, which it keeps.</param>
/// <param name="Faded">The tick it began to fade, or null.</param>
/// <param name="Left">Where he was when his entity went, or null while there is one to follow.</param>
public readonly record struct ResistShield(
    int Player,
    int Made,
    int Skin,
    float Scale,
    (float Pitch, float Yaw, float Roll) Angles,
    int? Faded = null,
    (float X, float Y, float Z)? Left = null);

/// <summary>The bubbles round players a resist keeps: `AddResistShield` and `RemoveResistShield` (`tf_player_shared.cpp:4806-4895`, B987).</summary>
/// <remarks>
/// <code>
/// Add( cond ):     not the local player, not cloaked, none held:
///                  SpawnTempModel( resist_shield.mdl, his origin, his angles, NEVERDIE | PLYRATTACHMENT );  scale = his
///                  skin: BLU in MvM: 2, 3, 4 by the resist;  else the team he is shown as: RED 0, any other 1
/// Remove:          held, and no other cause left: FADEOUT | PLYRATTACHMENT, die = now, fadeSpeed 1:  let go of
///                  another left: in MvM its skin, and it stays
/// causes, the last that holds: bullet, blast, fire uber; the resist rune uncloaked; the plague's carrier to a plagued recorder
/// </code>
/// A temp entity attached to a player is put on his origin every frame (`c_te_legacytempents.cpp:308-314`), and one that fades is
/// `255 · ( 1 − seconds since )`, translucent, until it is nothing (`:260-276`).
/// </remarks>
public sealed class ResistShields
{
    /// <summary>The bubble's model, which the medigun precaches.</summary>
    public const string Model = "models/effects/resist_shield/resist_shield.mdl";

    /// <summary>Where their entity indices start, clear of every other prop's.</summary>
    public const int FirstEntityIndex = 1 << 18;

    /// <summary>`TF_COND_MEDIGUN_UBER_BULLET_RESIST`, its immunity's twin, and the rune (`tf_shareddefs.h`).</summary>
    private const int UberResist = 58, Immune = 67, RuneResist = 93;

    /// <summary>`MEDIGUN_FIRE_RESIST`, and how many kinds there are.</summary>
    private const int FireResist = 2, Kinds = 3;

    /// <summary>`kRenderTransTexture`.</summary>
    private const int TransTexture = 2;

    /// <summary>Players in a slot of made ticks, so a bubble made while the last fades is another entity.</summary>
    private const int PlayerSlots = 128, MadeSlots = 1024;

    /// <summary>Whether an entity index is a bubble's: a `C_LocalTempEntity`, a model with no instance whose light is averaged (B676).</summary>
    /// <param name="entity">The index.</param>
    /// <returns>True for a bubble's.</returns>
    public static bool IsShield(int entity) => entity is >= FirstEntityIndex and < FirstEntityIndex + (PlayerSlots * MadeSlots);

    private readonly Dictionary<int, ResistShield> _held = [];
    private readonly List<ResistShield> _fading = [];

    /// <summary>`m_flLastResistTime` by player, as the tick his `damage_resisted` was heard.</summary>
    private readonly Dictionary<int, int> _resisted = [];

    /// <summary>`damage_resisted`: a player's resist took damage.</summary>
    /// <param name="player">The player.</param>
    /// <param name="tick">The tick its packet is read at.</param>
    internal void Resisted(int player, int tick) => _resisted[player] = tick;

    /// <summary>`CProxyResistShield::OnBind`: `RemapValClamped( since, 0, 0.4, 7, -4 )` (`c_tf_player.cpp:2408-2410`).</summary>
    /// <param name="since">Seconds since he last resisted damage.</param>
    /// <returns>What `ShieldFalloff` writes.</returns>
    public static float Falloff(double since) => (float)(7d - (11d * Math.Clamp(since / 0.4d, 0d, 1d)));

    /// <summary>`OnConditionAdded` and `OnConditionRemoved`'s bubbles, and a cloak's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <param name="was">His conditions before the frame's packets.</param>
    /// <param name="now">His conditions after.</param>
    /// <param name="disguised">Whether his disguise's class or team changed.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity player, PlayerConditions was, PlayerConditions now, bool disguised = false)
    {
        if (was == now && !disguised)
        {
            return;
        }

        // Each condition in its order, as `SyncConditions` walks them.
        for (int kind = 0; kind < Kinds; kind++)
        {
            Change(UberResist + kind, kind);
        }

        for (int kind = 0; kind < Kinds; kind++)
        {
            // A spy's fire immunity shows nothing (`:5144`, `:5159`).
            if (kind != FireResist || player.PlayerClass != LoserState.Spy)
            {
                Change(Immune + kind, kind);
            }
        }

        Change(RuneResist, kind: null);

        // `:6968`, `:7084`: a cloak takes the rune's off and gives it back.
        foreach (int cloak in (ReadOnlySpan<int>)[PlayerConditions.Stealthed, PlayerConditions.StealthedUserBuff])
        {
            if (was.Has(cloak) != now.Has(cloak) && now.Has(RuneResist))
            {
                if (now.Has(cloak))
                {
                    Remove(list, player, now);
                }
                else
                {
                    Add(list, player, now, kind: null);
                }
            }
        }

        Plague(list, player, was, now);

        // `UpdateSpyStateChange` (`c_tf_player.cpp:10020-10024`).
        bool spyState = disguised || was.Has(PlayerConditions.Disguised) != now.Has(PlayerConditions.Disguised) || was.IsStealthed != now.IsStealthed;

        if (spyState && now.Has(RuneResist) && _held.TryGetValue(player.Index, out ResistShield worn))
        {
            _held[player.Index] = worn with { Skin = TeamSkin(list, player, now) };
        }

        void Change(int condition, int? kind)
        {
            if (was.Has(condition) == now.Has(condition))
            {
                return;
            }

            if (now.Has(condition))
            {
                Add(list, player, now, kind);
            }
            else
            {
                Remove(list, player, now);
            }
        }
    }

    /// <summary>
    /// The plague's carrier, as a plagued recorder sees an enemy one (`:5786-5791`, `:5806`, `:5834-5868`). *Interpolated*: whom he caught it
    /// from is taken as the enemy who carries it, since a team has one at most.
    /// </summary>
    private void Plague(ClientEntityList list, ClientEntity player, PlayerConditions was, PlayerConditions now)
    {
        bool local = player.Index == list.LocalPlayer;
        int condition = local ? ConditionParticles.Plague : ConditionParticles.RunePlague;

        if (was.Has(condition) == now.Has(condition))
        {
            return;
        }

        if (!local)
        {
            if (!now.Has(condition))
            {
                Remove(list, player, now);
            }
            else if (list.Get(list.LocalPlayer) is { } recorder && recorder.Conditions.Has(ConditionParticles.Plague) && IsEnemy(list, player))
            {
                Add(list, player, now, kind: null);
            }

            return;
        }

        foreach (ClientEntity carrier in list.All)
        {
            if (!carrier.IsPlayer || !carrier.Conditions.Has(ConditionParticles.RunePlague) || !IsEnemy(list, carrier))
            {
                continue;
            }

            if (now.Has(condition))
            {
                Add(list, carrier, carrier.Conditions, kind: null);
            }
            else
            {
                Remove(list, carrier, carrier.Conditions);
            }
        }
    }

    /// <summary>`UpdateOnRemove`'s `RemoveAllCond`: his entity is going, and what fades stays where he was.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    internal void Removed(ClientEntityList list, ClientEntity player)
    {
        Fade(list, player);
        _resisted.Remove(player.Index);

        for (int at = 0; at < _fading.Count; at++)
        {
            if (_fading[at].Player == player.Index && _fading[at].Left is null)
            {
                _fading[at] = _fading[at] with { Left = player.AbsOrigin };
            }
        }
    }

    /// <summary>Adds every bubble to a frame's props.</summary>
    /// <param name="list">The client's entities, for where each player is.</param>
    /// <param name="tick">The tick drawn.</param>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <param name="clock">The client's clock.</param>
    /// <param name="into">The frame's props.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Fill(ClientEntityList list, double tick, float intervalPerTick, ClientClock clock, ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(into);

        foreach (ResistShield held in _held.Values)
        {
            Put(held, byte.MaxValue);
        }

        foreach (ResistShield fading in _fading)
        {
            double gone = Since(fading.Faded!.Value);

            if (gone < 1d)
            {
                Put(fading, (byte)(byte.MaxValue * (1d - Math.Max(gone, 0d))));
            }
        }

        double Since(int then) => (clock.CurTickAt(tick) - clock.CurTickAt(then)) * intervalPerTick;

        // One who never resisted has the time an entity is allocated with, 0, which is long ago.
        double SinceResist(int player) => _resisted.TryGetValue(player, out int then) ? Since(then) : double.MaxValue;

        void Put(ResistShield shield, byte alpha)
        {
            if (alpha == 0 || (shield.Left ?? list.Get(shield.Player)?.AbsOrigin) is not (float x, float y, float z))
            {
                return;
            }

            into.Add(new SceneProp(
                FirstEntityIndex + shield.Player + (PlayerSlots * (shield.Made % MadeSlots)),
                Model,
                SceneModelKind.Studio,
                new ScenePose
                {
                    X = x,
                    Y = y,
                    Z = z,
                    Pitch = shield.Angles.Pitch,
                    Yaw = shield.Angles.Yaw,
                    Roll = shield.Angles.Roll,
                    Scale = shield.Scale,
                    Skin = shield.Skin,
                    RenderAlpha = alpha,
                    RenderMode = shield.Faded is null ? 0 : TransTexture,
                },
                FirstTick: shield.Made,

                // A player gone leaves the proxy its 1 (`:2418`).
                ShieldFalloff: shield.Left is null ? Falloff(SinceResist(shield.Player)) : 1f));
        }
    }

    /// <summary>`AddResistShield`; <paramref name="kind"/> is the resist's, or null for a rune's.</summary>
    private void Add(ClientEntityList list, ClientEntity player, PlayerConditions now, int? kind)
    {
        if (player.Index == list.LocalPlayer || now.IsStealthed || _held.ContainsKey(player.Index))
        {
            return;
        }

        _held[player.Index] = new ResistShield(
            player.Index, list.FrameTick, BotSkin(list, player, kind) ?? TeamSkin(list, player, now), player.ModelScale, player.AbsAngles);
    }

    /// <summary>`RemoveResistShield`.</summary>
    private void Remove(ClientEntityList list, ClientEntity player, PlayerConditions now)
    {
        if (!_held.TryGetValue(player.Index, out ResistShield held))
        {
            return;
        }

        int? kind = null;
        bool stays = false;

        for (int resist = 0; resist < Kinds; resist++)
        {
            if (now.Has(UberResist + resist))
            {
                (kind, stays) = (resist, true);
            }
        }

        if ((now.Has(RuneResist) && !now.IsStealthed) ||
            (now.Has(ConditionParticles.RunePlague) && IsEnemy(list, player) &&
                list.Get(list.LocalPlayer) is { } recorder && recorder.Conditions.Has(ConditionParticles.Plague)))
        {
            (kind, stays) = (null, true);
        }

        if (stays)
        {
            _held[player.Index] = held with { Skin = BotSkin(list, player, kind) ?? held.Skin };
        }
        else
        {
            Fade(list, player);
        }
    }

    private void Fade(ClientEntityList list, ClientEntity player)
    {
        if (_held.Remove(player.Index, out ResistShield held))
        {
            // What faded long before is nothing now; a second is under a hundred ticks on any server.
            _fading.RemoveAll(old => old.Faded + MadeSlots < list.FrameTick);
            _fading.Add(held with { Faded = list.FrameTick });
        }
    }

    /// <summary>`GetResistShieldSkinForResistType`, for BLU in Mann vs. Machine; 0 for a cause it has no skin for; null for anyone else.</summary>
    private static int? BotSkin(ClientEntityList list, ClientEntity player, int? kind)
    {
        if (!list.GameRules.MannVsMachine || player.Team != SceneTeams.Blu)
        {
            return null;
        }

        return kind is { } resist ? resist + 2 : 0;
    }

    /// <summary>`GetDisplayedTeam() == TF_TEAM_RED ? 0 : 1`.</summary>
    private static int TeamSkin(ClientEntityList list, ClientEntity player, PlayerConditions now)
    {
        int? shown = now.Has(PlayerConditions.Disguised) && IsEnemy(list, player) ? player.DisguiseTeam : player.Team;

        return shown == SceneTeams.Red ? 0 : 1;
    }

    /// <summary>`IsEnemyPlayer()`: of the other of the two teams than the local player's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <returns>Whether he is.</returns>
    internal static bool IsEnemy(ClientEntityList list, ClientEntity player) =>
        (list.Get(list.LocalPlayer)?.Team, player.Team) is (SceneTeams.Red, SceneTeams.Blu) or (SceneTeams.Blu, SceneTeams.Red);
}
