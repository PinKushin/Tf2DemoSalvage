using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A medigun on the ground (`CTFDroppedWeapon::OnDataChanged` and `ModifyEmitSoundParams`, `tf_dropped_weapon.cpp:264-280`, B1379).</summary>
public sealed class ClientDroppedWeaponConformanceTests
{
    private const int Weapon = 50;

    /// <summary>
    /// `fmod( m_flChargeLevel, 0.1f ) &lt; 0.01f`, as the charge changes: once each tenth, at `RemapVal( charge, 0, 1, 90, 180 )`. A hundredth
    /// over a tenth is not under it, and a packet that leaves the charge alone makes nothing.
    /// </summary>
    [Test]
    public void DataChanged_ADrainingMedigun_PuffsAndSoundsAtEachTenth()
    {
        ClientEntityList list = new(static _ => true, static _ => null);
        ClientEntityPackets packets = new(list, static _ => false, animating: static _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientDroppedWeapon.ClassName);
        int tick = 100;

        foreach (float charge in new[] { 0.55f, 0.505f, 0.505f, 0.45f, 0f })
        {
            DecodedEntity sent = new(
                Weapon,
                1,
                6,
                tick == 100 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                [new(0, new FlatProperty(new SendProperty(SendPropType.Float, "m_flChargeLevel", 0, string.Empty, 0f, 0f, 32, 0), "DT_TFDroppedWeapon", null), PropertyValue.FromFloat(charge))]);
            table.Apply(sent);
            list.FrameTick = tick;
            packets.Apply([sent], table, new ClientFrameClock(tick * 0.015f, 0.1f, tick * 0.015f));
            list.ProcessOnDataChangedEvents(tick * 0.015f);
            tick++;
        }

        list.Particles.Created.Select(static made => (made.System, made.AttachmentName, made.Tick))
            .ShouldBe([("drain_effect", "muzzle", 101), ("drain_effect", "muzzle", 104)]);
        list.OwnSounds.Select(static own => (own.Script, own.FromWeapon, own.Changed))
            .ShouldBe([("Medigun.DrainCharge", true, (null, 135)), ("Medigun.DrainCharge", true, (null, 90))]);
    }
}
