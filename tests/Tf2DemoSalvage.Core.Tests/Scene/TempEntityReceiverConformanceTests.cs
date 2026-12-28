using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The client's temp entities handed on as `CL_FireEvents` fires them (D283 group G): `C_TEFireBullets::PostDataUpdate`
/// (`c_tf_fx.cpp:48-58`) runs `FX_FireBullets` on `DATA_UPDATE_CREATED`, which reads the shooter with
/// `ToTFPlayer( ClientEntityList().GetBaseEntity( iPlayer ) )` (`tf_fx_shared.cpp:170`) as the table stands at that fire,
/// and `C_TEEffectDispatch` looks its effect's name up in the `EffectDispatch` string table (`c_te_effect_dispatch.cpp`).
/// </summary>
public sealed class TempEntityReceiverConformanceTests
{
    private const int Shooter = 1;
    private const int Blue = 3;

    [Test]
    public void Receive_APlayedDemo_IsHandedEveryFiredTempEntityInStreamOrder()
    {
        Recorder recorder = Play();

        recorder.Classes[..3].ShouldBe([ShotFeed.EventClassName, EffectDispatchFeed.EventClassName, ShotFeed.EventClassName]);
    }

    /// <remarks>The control: a shot from slot 41, which holds nobody, has no shooter, as `FX_FireBullets` returns at once.</remarks>
    [Test]
    public void Receive_AFireBullets_ReadsItsShooterOffTheHostsTableAtTheFire()
    {
        Recorder recorder = Play();

        recorder.Shooters.ShouldBe([new ShotShooter(Blue, null, null), null]);
    }

    [Test]
    public void EffectName_AFiredDispatch_IsItsNameInTheEffectDispatchTable()
    {
        Recorder recorder = Play();

        recorder.Names.ShouldBe(["Impact"]);
    }

    /// <summary>
    /// The host keeps every dispatch it fired, as the effects read them (D283 group G): at the playback tick of its fire, its
    /// place among every event fired (the second here), its name in the `EffectDispatch` table and its `m_nHitBox` in
    /// `ParticleEffectNames` as the host received them. The shots are not dispatches (the control).
    /// </summary>
    [Test]
    public void Dispatches_APlayedDemo_LogsEachFiredDispatchWithItsPlaceAndNames()
    {
        (Recorder recorder, EffectDispatchFeed fired) = Played();

        // Logged at the tick its fire time falls in: it arrives on 30 and fires 1/66 s later (`cl_interp_ratio 1`,
        // `cl_updaterate 66`), 1.01 ticks of 0.015 s, so inside 31 — though the frame that fires it is 32's.
        (int stamped, int frame) = recorder.DispatchTicks.ShouldHaveSingleItem();
        frame.ShouldBe(32, "the control: a whole-tick frame fires it a tick after its fire time");
        SceneEffectDispatch dispatch = fired.All.ShouldHaveSingleItem();
        (dispatch.Tick, stamped, dispatch.TempEntity, fired.Names.Name(dispatch.Name), fired.ParticleNames.Name(dispatch.HitBox))
            .ShouldBe((31, 31, 2, "Impact", "rockettrail"));
    }

    /// <summary>
    /// A projectile whose think finds it near the local player is handed on when the think list has run, in that frame alone (B1034): a trace says
    /// whether it is heard.
    /// </summary>
    [Test]
    public void NearMiss_AFireballFlyingAtTheLocalPlayer_IsHandedOnOnce()
    {
        Recorder recorder = Played(static host =>
        {
            if (host.Entities is { } list && list.Get(Shooter) is { IsPlayer: true } && list.Get(Fireball) is null)
            {
                list.LocalPlayer = Shooter;
                ClientEntity made = list.Create(Fireball);
                made.ClassName = ProjectileTrails.FireballClass;
                made.Trails = new ProjectileTrails();
                made.Team = Blue - 1;
                made.Origin[0] = -100f;
            }
        }).Recorder;

        recorder.Misses.ShouldHaveSingleItem().Sound.ShouldBe("Weapon_DragonsFury.Nearmiss");
    }

    private const int Fireball = 500;

    private static Recorder Play() => Played().Recorder;

    private static (Recorder Recorder, EffectDispatchFeed Dispatches) Played(Action<DemoHost>? before = null)
    {
        ReadOnlyMemory<byte> file = SyntheticEffects.Demo(
            [new SyntheticEffects.Placed(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Blue))],
            [string.Empty, "Impact"],
            [string.Empty, "rockettrail"],
            [],
            new SyntheticEffects.Effect(20, ShotFeed.EventClassName, Bullet(Shooter - 1)),
            new SyntheticEffects.Effect(30, EffectDispatchFeed.EventClassName, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_iEffectName"] = PropertyValue.FromInt(1),
                ["m_nHitBox"] = PropertyValue.FromInt(1),
            }),
            new SyntheticEffects.Effect(40, ShotFeed.EventClassName, Bullet(40)),

            // A tail, so the shots asserted on are not in the demo's last packet.
            new SyntheticEffects.Effect(50, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)));
        Recorder recorder = new();

        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false) { TempEntities = recorder });

        while (!host.Stopped)
        {
            before?.Invoke(host);
            host.RunFrame(host.IntervalPerTick);
        }

        return (recorder, host.Effects.Dispatches);
    }

    private static Dictionary<string, PropertyValue> Bullet(int player) => new(StringComparer.Ordinal)
    {
        ["m_iPlayer"] = PropertyValue.FromInt(player),
        ["m_iWeaponID"] = PropertyValue.FromInt(16),
    };

    /// <summary>What each fire handed over, read through the production decoders.</summary>
    private sealed class Recorder : ITempEntityReceiver
    {
        public List<string> Classes { get; } = [];

        public List<ShotShooter?> Shooters { get; } = [];

        public List<string?> Names { get; } = [];

        /// <summary>Each dispatch's stamp as the host handed it over, and the playback tick of the frame that fired it.</summary>
        public List<(int Stamped, int Frame)> DispatchTicks { get; } = [];

        public void Receive(DemoHost host, string className, DecodedTempEntity effect)
        {
            Classes.Add(className);

            if (className == ShotFeed.EventClassName && host.Table is { } table)
            {
                Shooters.Add(ShotFeed.Decode(effect, host.PlaybackTick, player => ShotShooter.Of(table, player)).By);
            }
            else if (className == EffectDispatchFeed.EventClassName)
            {
                Names.Add(host.EffectName(EffectDispatchFeed.Decode(effect, host.PlaybackTick).Name));
                DispatchTicks.Add((host.FiredTick, host.PlaybackTick));
            }
        }

        public void Shoot(DemoHost host, OwnShot shot) => throw new System.InvalidOperationException("No recorder predicts here.");

        public void Smack(DemoHost host, OwnSmack smack) => throw new System.InvalidOperationException("No recorder predicts here.");

        public List<NearMiss> Misses { get; } = [];

        public void NearMiss(DemoHost host, NearMiss miss) => Misses.Add(miss);
    }
}
