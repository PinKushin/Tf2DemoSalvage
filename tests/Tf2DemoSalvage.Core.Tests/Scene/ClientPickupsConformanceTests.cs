using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A dropped duck and a Halloween gift (`entity_halloween_pickup.cpp:327-338`, `:564-597`, `:743-750`), B1400.</summary>
public sealed class ClientPickupsConformanceTests
{
    private const int Pickup = 50, Me = 1, Other = 2, Serial = 5, AbsOriginFollow = 1;
    private const int None = (1 << 21) - 1;

    /// <summary>By its team, blue for any but red; a special one glows too, 10 up, and the glow alone is stopped as it goes.</summary>
    [TestCase(2, 0, "duck_collect_trail_red")]
    [TestCase(3, 0, "duck_collect_trail_blue")]
    [TestCase(0, 0, "duck_collect_trail_blue")]
    [TestCase(2, 1, "superrare_beams1", "duck_collect_trail_special_red")]
    [TestCase(3, 1, "superrare_beams1", "duck_collect_trail_special_blue")]
    public void DataChanged_ADuckComesIntoSight_TrailsAndQuacksOnce(int team, int special, params string[] systems)
    {
        ClientEntityList list = Sent("CBonusDuckPickup", out ClientEntity duck, ("DT_BaseEntity", "m_iTeamNum", team), ("DT_CBonusDuckPickup", "m_bSpecial", special));

        list.Particles.Created.Select(static made => made.System).ShouldBe(systems);
        list.Particles.Created.ShouldAllBe(static made => made.DamageType == AbsOriginFollow);
        list.Particles.Created[0].Raised.ShouldBe(special == 1 ? 10f : 0f);
        list.OwnSounds.Where(static heard => heard.Weapon == Pickup).Select(static heard => heard.Script).ShouldBe(["Duck.Quack"]);

        list.FrameTick = 9;
        duck.Duck!.Removed(list, duck);
        list.Particles.CreatedStops.ShouldBe(special == 1 ? [9, null] : [null]);
    }

    /// <summary>A gift is drawn to the local player if it is his; the control is another class.</summary>
    [TestCase("CHalloweenGiftPickup", Me | (Serial << 11), true)]
    [TestCase("CHalloweenGiftPickup", Other | (Serial << 11), false)]
    [TestCase("CHalloweenGiftPickup", None, false)]
    [TestCase("CHalloweenPickup", None, true)]
    public void ShouldDraw_AGift_IsForWhomItIsFor(string className, int target, bool drawn)
    {
        Sent(className, out ClientEntity gift, ("DT_CHalloweenGiftPickup", "m_hTargetPlayer", target));

        gift.HasRenderHandle.ShouldBe(drawn);
    }

    /// <summary>The local player hears a gift become his and go, in any packet but its first; another's he does not.</summary>
    [TestCase(Me, new[] { "sf15.Merasmus.Gargoyle.Spawn", "sf15.Merasmus.Gargoyle.Gone" })]
    [TestCase(Other, new string[0])]
    public void DataChanged_AGiftComesAndGoes_SoundsToWhomItIsFor(int target, string[] sounds)
    {
        ClientEntityList list = Sent("CHalloweenGiftPickup", out ClientEntity gift, ("DT_CHalloweenGiftPickup", "m_hTargetPlayer", target | (Serial << 11)));
        ClientEntity me = list.Create(Me);
        me.IsPlayer = true;
        gift.Gift!.DataChanged(list, created: true);
        list.OwnSounds.ShouldBeEmpty("the first packet says nothing");

        gift.Gift.DataChanged(list, created: false);
        gift.Gift.DataChanged(list, created: false);
        gift.Gift.Receive(new EntityState(Pickup, 9, Serial, "CHalloweenGiftPickup"));
        gift.Gift.DataChanged(list, created: false);

        list.OwnSounds.Select(static heard => heard.Script).ShouldBe(sounds);
        list.OwnSounds.ShouldAllBe(static heard => heard.Weapon == Me);
    }

    private static ClientEntityList Sent(string className, out ClientEntity entity, params (string Table, string Name, int Value)[] fields)
    {
        const int Model = 9;
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null);
        ClientEntityList list = new(static _ => true, _ => facts) { LocalPlayer = Me };
        ModelPrecache models = new();
        models.Replace([new StringTableEntry(Model, "models/workshop/player/items/pyro/eotl_ducky/eotl_bonus_duck.mdl", [])]);
        ClientEntityPackets packets = new(list, static _ => false, animating: static _ => true, models: models, protocol: 24);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(Model, className);
        DecodedEntity[] sent =
        [
            new(Pickup, Model, Serial, EntityUpdateType.Enter,
            [
                Of(0, "DT_BaseEntity", "m_nModelIndex", Model), .. fields.Select(static (field, at) => Of(at + 1, field.Table, field.Name, field.Value)),
            ]),
        ];

        table.Apply(sent[0]);
        packets.Apply(sent, table, new ClientFrameClock(1f, 0.1f, 1f));
        list.ProcessOnDataChangedEvents(1f);
        entity = list.Get(Pickup)!;
        return list;

        static DecodedProperty Of(int index, string table, string name, int value) =>
            new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));
    }
}
