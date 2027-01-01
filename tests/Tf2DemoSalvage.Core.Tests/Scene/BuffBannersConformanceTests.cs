using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A banner on a soldier's back (`tf_weapon_buff_item.cpp:278-346`, `c_tf_buff_banner.cpp`), B1397.</summary>
public sealed class BuffBannersConformanceTests
{
    private const int Player = 3, Pack = 70, FirstCorpse = 4096, Serial = 5;

    /// <summary>By its pack's buff; one that gives none, or is the parachute, puts out none here.</summary>
    [TestCase(1, "models/weapons/c_models/c_buffbanner/c_buffbanner.mdl")]
    [TestCase(2, "models/workshop/weapons/c_models/c_battalion_buffbanner/c_battalion_buffbanner.mdl")]
    [TestCase(3, "models/workshop_partner/weapons/c_models/c_shogun_warbanner/c_shogun_warbanner.mdl")]
    [TestCase(0, null)]
    [TestCase(4, null)]
    public void Deployed_APacksBuff_PutsOutItsBannerOnHim(int buff, string? model)
    {
        ClientEntityList list = Soldier(buff);

        list.Banners.Deployed(list, list.Get(Player)!, 10f);

        Drawn(list).Select(static prop => (prop.ModelPath, prop.AttachedTo, prop.BoneMerged, prop.Follows)).ShouldBe(
            model is null ? [] : [(model, (int?)Player, true, true)]);
    }

    /// <summary>Ten seconds from the first horn: a second while it is out does not put its end off. The attribute's own length counts.</summary>
    [TestCase(null, 20f)]
    [TestCase(15f, 25f)]
    public void Think_ABanner_EndsInItsTime(float? duration, float ends)
    {
        ClientEntityList list = Soldier(1, duration);
        list.Banners.Deployed(list, list.Get(Player)!, 10f);
        list.Banners.Deployed(list, list.Get(Player)!, 18f);
        Drawn(list).Count.ShouldBe(1);

        list.Banners.Think(list, [], ends, 1);
        list.Banners.Count.ShouldBe(1);
        list.Banners.Think(list, [], ends + 0.01f, 2);
        list.Banners.Count.ShouldBe(0);
    }

    /// <summary>It goes to his corpse and with it; it stays on him who is blown to pieces until he comes back.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void CorpsesMade_OfItsBearer_TakesItUnlessInPieces(bool gib)
    {
        ClientEntityList list = Soldier(1);
        ClientEntity player = list.Get(Player)!;
        list.Banners.Deployed(list, player, 10f);
        List<SceneRagdoll> dead = [Corpse(99), Corpse(Player) with { Gib = gib }];
        player.LifeState = 1;

        list.Banners.CorpsesMade(dead);
        list.Banners.Think(list, dead, 11f, 100);
        Drawn(list).ShouldHaveSingleItem().AttachedTo.ShouldBe(gib ? Player : FirstCorpse + 1);

        if (gib)
        {
            player.LifeState = 0;
        }
        else
        {
            dead[1] = dead[1] with { LastTick = 100 };
        }

        list.Banners.Think(list, dead, 11.1f, 101);
        list.Banners.Count.ShouldBe(0);
    }

    /// <summary>A dead man puts out none, and one whose pack goes out of sight loses his.</summary>
    [Test]
    public void Deployed_WithoutABearerOrAPack_IsNone()
    {
        ClientEntityList list = Soldier(1);
        list.Get(Player)!.LifeState = 1;
        list.Banners.Deployed(list, list.Get(Player)!, 10f);
        list.Banners.Count.ShouldBe(0);

        list.Get(Player)!.LifeState = 0;
        list.Banners.Deployed(list, list.Get(Player)!, 10f);
        list.Banners.Count.ShouldBe(1);
        list.Get(Pack)!.IsDormant = true;
        list.Banners.Think(list, [], 10.1f, 1);
        list.Banners.Count.ShouldBe(0);
    }

    private static List<SceneProp> Drawn(ClientEntityList list)
    {
        List<SceneProp> props = [];
        list.Banners.Fill(FirstCorpse, props);
        return props;
    }

    private static SceneRagdoll Corpse(int player) =>
        new(40, 1, 3, 2, 0f, 0f, 0f, false, false, false, false, 90, CorpseFeed.Open, PlayerIndex: player);

    private static ClientEntityList Soldier(int buff, float? duration = null)
    {
        Dictionary<string, float> hooks = new() { ["set_buff_type"] = buff };

        if (duration is { } seconds)
        {
            hooks["mod_buff_duration"] = seconds;
        }

        FixedFacts facts = new(new Dictionary<string, ModelFacts>()) { Hooks = hooks };
        ClientEntityList list = new(static _ => true) { Install = () => facts };
        EntityStateTable table = new(EntityBaselines.None);
        ClientEntityPackets packets = new(list, static _ => false, player: static state => state.EntityIndex == Player, tfWeapon: static state => state.EntityIndex == Pack);
        table.SetClassName(7, "CTFBuffItem");
        DecodedEntity[] sent =
        [
            new(Player, 1, Serial, EntityUpdateType.Enter, []),
            new(Pack, 7, Serial, EntityUpdateType.Enter,
            [
                new DecodedProperty(
                    0, new FlatProperty(new SendProperty(SendPropType.Int, "m_hOwner", 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseCombatWeapon", null),
                    PropertyValue.FromInt(Player | (Serial << 11))),
            ]),
        ];

        foreach (DecodedEntity entity in sent)
        {
            table.Apply(entity);
        }

        packets.Apply(sent, table, new ClientFrameClock(1f, 0f, 1f));
        return list;
    }
}
