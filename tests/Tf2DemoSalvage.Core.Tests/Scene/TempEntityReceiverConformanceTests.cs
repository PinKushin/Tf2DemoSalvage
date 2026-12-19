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

    private static Recorder Play()
    {
        ReadOnlyMemory<byte> file = SyntheticEffects.Demo(
            [new SyntheticEffects.Placed(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Blue))],
            [string.Empty, "Impact"],
            [],
            [],
            new SyntheticEffects.Effect(20, ShotFeed.EventClassName, Bullet(Shooter - 1)),
            new SyntheticEffects.Effect(30, EffectDispatchFeed.EventClassName, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_iEffectName"] = PropertyValue.FromInt(1),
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
            host.RunFrame(host.IntervalPerTick);
        }

        return recorder;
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
            }
        }
    }
}
