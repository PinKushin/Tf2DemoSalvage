using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The bumper car of a player on a Halloween map and all the client hangs on it (B1097): `m_pKart`, `m_hHalloweenKartCage`,
/// `m_pKartParticles`, `m_hKartDamageEffect` and `m_pKartSounds` of `C_TFPlayer`.
/// </summary>
/// <remarks>
/// <code>
/// OnAddHalloweenKart      CreateKart: bumpercar.mdl, skin by team, FollowEntity( him, bonemerge )        tf_player_shared.cpp:5486-5539, c_tf_player.cpp:8279-8296
/// OnRemoveHalloweenKart   RemoveKart: StopKartEffect, released                                            tf_player_shared.cpp:5545, c_tf_player.cpp:8302-8318
/// ...KartCage             bumpercar_cage.mdl the same way                                                 tf_player_shared.cpp:5688-5718
/// OnDataChanged           m_iKartHealth changed: kartdamage_4 on him, 40 up, past 150                     c_tf_player.cpp:4460-4467, :4933-4952
///                         m_iKartState changed: kart_braking_sparks at both rear wheels while it brakes   :4955-4973, :8360-8391
/// VehicleThink            the engine's loop, its pitch by the speed; the dust of 20 units a second        tf_player_shared.cpp:13588-13636, c_tf_player.cpp:4974-4997
/// </code>
/// **`StopKartBrakeEffect` does not forget its two effects** (`:8379-8391`), and `StartKartBrakeEffect` makes none where one is held: a kart
/// that brakes a second time throws no sparks until its dust has ended, whose stop forgets all four.
///
/// *Not built*: the parachute a kart hangs from (`OnAddCondParachute`, `tf_player_shared.cpp:3716-3747`).
/// </remarks>
public sealed class HalloweenKart
{
    /// <summary>`TF_COND_HALLOWEEN_KART_CAGE` (`tf_shareddefs.h:778`); the kart's own is <see cref="PlayerConditions.HalloweenKart"/>.</summary>
    private const int Caged = 88;

    /// <summary>`kKartState_Braking` (`tf_player_shared.h:284`).</summary>
    private const int Braking = 1 << 1;

    /// <summary>`GetKartHealth()` above which it smokes.</summary>
    private const int Damaged = 150;

    /// <summary>`WheelEffect_t( 20.f, … )`.</summary>
    private const float DustSpeed = 20f;

    /// <summary>`tf_halloween_kart_dash_speed`, `tf_halloween_kart_sound_slow_pitch` and `_fast_pitch`, whose defaults every server has: they are cheats.</summary>
    private const float DashSpeed = 1000f, SlowPitch = 30f, FastPitch = 80f;

    /// <summary>`PATTACH_ABSORIGIN`, `PATTACH_ABSORIGIN_FOLLOW` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOrigin = 0, AbsOriginFollow = 1, PointFollow = 4;

    /// <summary>The kart's model, and its cage's.</summary>
    public const string Model = "models/player/items/taunts/bumpercar/parts/bumpercar.mdl", CageModel = "models/props_halloween/bumpercar_cage.mdl";

    /// <summary>Where the karts' entity indices start, clear of every other prop's; the cages' are after them.</summary>
    public const int FirstEntityIndex = (1 << 18) + (1 << 17);

    /// <summary>`MAX_PLAYERS` and one.</summary>
    private const int PlayerSlots = 128;

    /// <summary>`m_pKart`, as its skin.</summary>
    private int? _kart;

    /// <summary>`m_hHalloweenKartCage` is held.</summary>
    private bool _caged;

    /// <summary>`m_pWheelEffect` is not null.</summary>
    private bool _dust;

    /// <summary>`m_pKartParticles`: the two wheels' dust, then the two rear wheels' sparks.</summary>
    private readonly int?[] _particles = new int?[4];

    private int? _smoke;

    /// <summary>`m_iOldKartHealth` and `m_iOldKartState`.</summary>
    private int _oldHealth, _oldState;

    private SoundPatch? _loop;

    /// <summary>Whether he has either condition, before which there is nothing to keep.</summary>
    /// <param name="conditions">His conditions.</param>
    /// <returns>True for a kart or a cage.</returns>
    internal static bool Has(PlayerConditions conditions) => conditions.Has(PlayerConditions.HalloweenKart) || conditions.Has(Caged);

    /// <summary>
    /// `OnDataChanged`'s two questions, which an update that made him does not ask (`c_tf_player.cpp:4419`), then `m_Shared.OnDataChanged()`
    /// (`:4589`), whose `OnConditionAdded` and `OnConditionRemoved` make the kart: a brake sent with the condition finds none and throws no sparks.
    /// </summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <param name="was">His conditions before the frame's packets.</param>
    /// <param name="now">His conditions after.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity player, PlayerConditions was, PlayerConditions now)
    {
        bool driving = now.Has(PlayerConditions.HalloweenKart);

        if (_oldHealth != player.KartHealth && !player.DataChangeEventCreated)
        {
            Smoke(list, player, driving);
        }

        if (_oldState != player.KartState && driving && !player.DataChangeEventCreated)
        {
            _oldState = player.KartState;
            Brake(list, player, (_oldState & Braking) != 0);
        }

        if (driving != was.Has(PlayerConditions.HalloweenKart))
        {
            StopAll(list, player);
            int skin = player.Team == SceneTeams.Red ? 0 : 1;
            _kart = driving ? skin : null;
        }

        _caged = now.Has(Caged);
    }

    /// <summary>`VehicleThink`, from every `SharedThink`: before a packet is read into him, and before each command of his own.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <param name="conditions">What `InCond` answers then.</param>
    /// <param name="speed">`GetCurrentTauntMoveSpeed()` then.</param>
    internal void Think(ClientEntityList list, ClientEntity player, PlayerConditions conditions, float speed)
    {
        bool driving = conditions.Has(PlayerConditions.HalloweenKart);
        if (driving)
        {
            _loop ??= list.WeaponSounds.Play(player.Index, slot: null, list.FrameTick, ClientSoundPhase.DataChanged, script: "BumperCar.GoLoop", pitch: 1f);
            _loop.ChangePitch(SlowPitch + ((FastPitch - SlowPitch) * Math.Clamp(speed / DashSpeed, 0f, 1f)), 0.1f);
        }
        else
        {
            list.WeaponSounds.Destroy(ref _loop, ClientSoundPhase.DataChanged);
        }

        bool dust = driving && speed >= DustSpeed;
        if (dust == _dust || _kart is null)
        {
            return;
        }

        _dust = dust;
        if (dust)
        {
            string system = player.Team == SceneTeams.Red ? "kart_dust_trail_red" : "kart_dust_trail_blue";
            _particles[0] = OnKart(list, player, system, "bumpercar_wheel_left");
            _particles[1] = OnKart(list, player, system, "bumpercar_wheel_right");
        }
        else
        {
            StopAll(list, player);
        }
    }

    /// <summary>
    /// What the recorder's own move of his kart plays and throws (`tf_gamemovement.cpp:1271`, `:2014-2023`, `:2943`), each time a command is
    /// predicted: `EmitSound( name )`'s filter has no prediction rules on either side (`SoundEmitterSystem.cpp:1128-1141`,
    /// `c_recipientfilter.cpp:91-109`), so a command run again plays again, and the server's own jump and landing come beside his.
    /// </summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The recorder.</param>
    /// <param name="command">The command.</param>
    internal static void Moved(ClientEntityList list, ClientEntity player, in PredictedCommand command)
    {
        for (int at = 0; at < command.KartSounds?.Count; at++)
        {
            list.AddOwnSound(new OwnSound(player.Index, string.Empty, command.KartSounds[at]));
        }

        if (command.KartImpact is { } place)
        {
            list.Particles.Create(
                player.Index, "kart_impact_sparks", AbsOrigin, attachment: -1, list.FrameTick, at: ((place.X, place.Y, place.Z), default), whoeverWatches: true);
        }
    }

    /// <summary>His entity goes: `RemoveAllCond`, and with him what he holds.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    internal void Removed(ClientEntityList list, ClientEntity player)
    {
        StopAll(list, player);
        list.WeaponSounds.Destroy(ref _loop, ClientSoundPhase.Network);
        (_kart, _caged) = (null, false);
    }

    /// <summary>Adds the kart and the cage to a frame's props, each on his bones.</summary>
    /// <param name="player">The player's entity index.</param>
    /// <param name="into">The frame's props.</param>
    /// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
    public void Fill(int player, ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (_kart is { } skin)
        {
            Put(KartOf(player), Model, skin);
        }

        if (_caged)
        {
            Put(KartOf(player) + PlayerSlots, CageModel, 0);
        }

        // `FollowEntity( him, true )`: `EF_BONEMERGE`, no fast cull, at his origin.
        void Put(int index, string model, int skin) =>
            into.Add(new SceneProp(
                index, model, SceneModelKind.Studio, new ScenePose { Skin = skin, Scale = 1f }, AttachedTo: player, BoneMerged: true)
            {
                Follows = true,
            });
    }

    /// <summary>The entity index of a player's kart, which its effects are on.</summary>
    /// <param name="player">The player's entity index.</param>
    /// <returns>The index.</returns>
    public static int KartOf(int player) => FirstEntityIndex + player;

    /// <summary>`UpdateKartEffects`.</summary>
    private void Smoke(ClientEntityList list, ClientEntity player, bool driving)
    {
        if (_smoke is { } held)
        {
            list.Particles.StopCreated(player.Index, held, list.FrameTick);
            _smoke = null;
        }

        if (!driving)
        {
            return;
        }

        _oldHealth = player.KartHealth;
        if (_oldHealth > Damaged)
        {
            _smoke = list.Particles.Create(
                player.Index, "kartdamage_4", AbsOriginFollow, attachment: -1, list.FrameTick, whoeverWatches: true, raised: 40f);
        }
    }

    /// <summary>`StartKartBrakeEffect` and `StopKartBrakeEffect`.</summary>
    private void Brake(ClientEntityList list, ClientEntity player, bool brakes)
    {
        if (_kart is null)
        {
            return;
        }

        for (int wheel = 2; wheel < _particles.Length; wheel++)
        {
            if (brakes)
            {
                _particles[wheel] ??= OnKart(list, player, "kart_braking_sparks", wheel == 2 ? "left_rear_wheel" : "right_rear_wheel");
            }
            else if (_particles[wheel] is { } sparks)
            {
                list.Particles.StopCreated(KartOf(player.Index), sparks, list.FrameTick);
            }
        }
    }

    /// <summary>`StopKartEffect`: all four, and forgotten.</summary>
    private void StopAll(ClientEntityList list, ClientEntity player)
    {
        for (int at = 0; _kart is not null && at < _particles.Length; at++)
        {
            if (_particles[at] is { } running)
            {
                list.Particles.StopCreated(KartOf(player.Index), running, list.FrameTick);
                _particles[at] = null;
            }
        }
    }

    private static int OnKart(ClientEntityList list, ClientEntity player, string system, string attachment) =>
        list.Particles.Create(
            KartOf(player.Index), system, PointFollow, attachment: -1, list.FrameTick, whoeverWatches: true, named: attachment);
}
