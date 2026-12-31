using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

using static Tf2DemoSalvage.Core.Tests.Scene.VisionScript;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The local player's vision flags as the frames compute them (B873 reviews 6-12): one render a frame over every packet it
/// read, before that frame's `OnDataChanged`s (`cdll_client_int.cpp:2151`, `:2194`).
/// </summary>
public sealed class VisionStepConformanceTests
{
    /// <summary>`ConVar::GetBool()` is `!!GetInt()` of the value's `atof`, which goes through a float (`convar.cpp:792`, `:802`).</summary>
    /// <param name="value">The cvar's string.</param>
    /// <param name="expected">Whether it reads as true.</param>
    [TestCase("1", true)]
    [TestCase("1abc", true)]
    [TestCase("0.5", false)]
    [TestCase("2.5", true)]
    [TestCase(" -1", true)]
    [TestCase("abc", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    [TestCase("0.9999999999", true)]
    [TestCase("0.99999", false)]
    public void IsTrue_ACvarString_ReadsAsAtofTruncated(string? value, bool expected) =>
        LocalVisionFlags.IsTrue(value).ShouldBe(expected);

    /// <summary>
    /// **A local spectator's flags take the cvar of the frame; a player's never do** (`c_tf_player.cpp:8080-8087`), and the
    /// weapon check returns the forced flags first (`:8048-8051`).
    /// </summary>
    /// <param name="spectator">Whether the local player is on `TEAM_SPECTATOR`.</param>
    /// <param name="forced">The freeze cam's forced flags.</param>
    /// <param name="expectedVision">`g_nLocalPlayerVisionFlags` with the cvar on.</param>
    /// <param name="expectedWeapon">The weapons' flags with the cvar on.</param>
    [TestCase(true, 0, VisionModels.PyroFlag, VisionModels.PyroFlag)]
    [TestCase(false, 0, 0, 0)]
    [TestCase(true, VisionModels.HalloweenFlag, VisionModels.PyroFlag, VisionModels.HalloweenFlag)]
    public void With_TheCvarOn_ReachesOnlyASpectatorsUnforcedFlags(bool spectator, int forced, int expectedVision, int expectedWeapon) =>
        new LocalVisionFlags(0, spectator, forced).With(spectatePyrovision: true).ShouldBe((expectedVision, expectedWeapon));

    /// <summary>
    /// **The render that reads packet T computes before T's `OnDataChanged`s; every render after, after them** (review 7,
    /// item 9c). Goggles register at 10. **A frame that reads 10 AND 11** — a slow frame — computes once before both, so 0.
    /// </summary>
    /// <param name="playedTo">The tick played to, one frame a tick.</param>
    /// <param name="tick">The tick the next frame reads through.</param>
    /// <param name="expected">`g_nLocalPlayerVisionFlags`.</param>
    [TestCase(9, 10, 0)]
    [TestCase(10, 10, VisionModels.PyroFlag)]
    [TestCase(10, 11, VisionModels.PyroFlag)]
    [TestCase(9, 11, 0)]
    [TestCase(11, 12, VisionModels.PyroFlag)]
    [TestCase(0, 5, 0)]
    public void Render_ARegisteringPacket_IsSeenOnlyByTheRendersAfterItsOwn(int playedTo, int tick, int expected) =>
        new VisionScript().Read(1, Player(Local)).Read(10, Item(5, Goggles, 1, Local)).PlayTo(playedTo).Frame(tick).Vision.ShouldBe(expected);

    /// <summary>
    /// **A frame reading several packets draws the LAST one's state over the providers before the first** (review 8, item 2):
    /// the freeze cam forces the killer's flags at 11, in the local player's `PostDataUpdate`, which a render reading 10 and
    /// 11 sees; goggles registered before that frame give Pyro, goggles arriving at 10 do not yet.
    /// </summary>
    /// <param name="registersAt10">Whether the goggles' provision arrives at 10 rather than at 1.</param>
    /// <param name="vision">The vision flags drawn at 11 by a frame that had read through 9.</param>
    [TestCase(false, VisionModels.PyroFlag)]
    [TestCase(true, 0)]
    public void Render_AFrameReadingTwoPackets_TakesTheLastStateOverTheProvidersBeforeTheFirst(bool registersAt10, int vision)
    {
        VisionInput goggles = Item(5, Goggles, 1, Local);
        LocalVisionFlags drawn = new VisionScript()
            .Read(1, [Player(Local), Player(2, team: 3), Item(6, HalloweenItem, 1, 2), .. registersAt10 ? [] : new[] { goggles }])
            .Read(10, registersAt10 ? [goggles] : [])
            .Read(11, Player(Local, freezeTarget: 2))
            .PlayTo(9)
            .Frame(11);

        (drawn.Vision, drawn.Forced).ShouldBe((vision, VisionModels.HalloweenFlag));
    }

    /// <summary>
    /// **Two packets at one tick are read by one frame, which renders once** (review 9, item 4): the freeze cam starts in the
    /// second packet's local `PostDataUpdate`, reading the killer's flags, whatever the first registered, and holds while the
    /// freeze cam does.
    /// </summary>
    /// <param name="firstRegisters">Whether the first packet carries the local player's goggles.</param>
    /// <param name="playedTo">The tick played to before the frame drawing 10.</param>
    [TestCase(false, 9)]
    [TestCase(true, 9)]
    [TestCase(false, 10)]
    public void Render_TwoPacketsAtOneTick_SeesTheSecondsFreezeCam(bool firstRegisters, int playedTo) =>
        new VisionScript()
            .Read(1, Player(Local), Player(2, team: 3), Item(6, HalloweenItem, 1, 2))
            .Read(10, firstRegisters ? [Item(5, Goggles, 1, Local)] : [])
            .Read(10, Player(Local, freezeTarget: 2))
            .PlayTo(playedTo)
            .Frame(10)
            .Forced.ShouldBe(VisionModels.HalloweenFlag);

    /// <summary>
    /// **One render runs each changed entity's `OnDataChanged` once, against its parity at the render before**
    /// (`ProcessOnDataChangedEvents`, `cdll_client_int.cpp:2194`; `OnPreDataChanged` once per render, `c_baseentity.cpp:2153-2157`,
    /// `attribute_manager.cpp:138-161`). The local player owns goggles, which go to player 3 at 10 and back at 11. Read by one
    /// render the providee is the same, so his list keeps its order: goggles first. Rendered tick by tick,
    /// `FindAndFastRemove` moves the last provider into the goggles' place and the goggles come back at the tail.
    /// </summary>
    /// <param name="perTick">The control: a render per tick.</param>
    /// <param name="expected">The local player's provider list.</param>
    [TestCase(false, new[] { 5, 7, 8 })]
    [TestCase(true, new[] { 8, 7, 5 })]
    public void Render_AProvideeAToBToAInOneRender_KeepsTheListOrder(bool perTick, int[] expected)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Player(3), Item(5, Goggles, 1, Local))
            .Read(2, Item(7, Plain, 1, Local))
            .Read(3, Item(8, Plain, 1, Local))
            .Read(10, Item(5, Goggles, 2, 3))
            .Read(11, Item(5, Goggles, 3, Local))
            .PlayTo(perTick ? 10 : 9);
        script.Frame(11);

        script.Frame(12).Vision.ShouldBe(VisionModels.PyroFlag, "the control: the goggles provide again");
        script.Step.Providers(Local).ShouldBe(expected);
    }

    /// <summary>
    /// **An owner A→B→C inside one render moves the provision once** (`C_EconEntity::ReapplyProvision`,
    /// `econ_entity.cpp:285-308`): the local player is B. Read by one render, the goggles never reach him. Rendered tick by
    /// tick (the control), the frame after 10 draws Pyro.
    /// </summary>
    /// <param name="perTick">The control: a render per tick.</param>
    /// <param name="expected">What the frame reading 11 draws.</param>
    [TestCase(false, 0)]
    [TestCase(true, VisionModels.PyroFlag)]
    public void Render_AnOwnerAToBToCInOneRender_MovesTheProvisionOnce(bool perTick, int expected)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Player(3), Player(4), Item(5, Goggles, 1, 3))
            .Read(10, Item(5, Goggles, 2, Local))
            .Read(11, Item(5, Goggles, 3, 4))
            .PlayTo(perTick ? 10 : 9);

        (script.Frame(11).Vision, script.Frame(12).Vision).ShouldBe((expected, 0));
        script.Step.Providers(4).ShouldBe([5], "the control: the last owner has them");
    }

    /// <summary>
    /// **A parity that leaves 3 and returns inside one render is one compare and no reapply** (`attribute_manager.cpp:146-160`:
    /// `OnDataChanged` compares against `OnPreDataChanged`'s snapshot, taken at the render's first update). The goggles are at
    /// parity 3, then 0 at 10 and 3 at 11. One render: equal, no `ClearCache`, so the cached hook stands and is not asked
    /// again. Tick by tick (the control), each change clears it and the next render asks again.
    /// </summary>
    /// <param name="perTick">The control: a render per tick.</param>
    /// <param name="asked">How many hooks the frames from 10 on asked.</param>
    [TestCase(false, 0)]
    [TestCase(true, 2)]
    public void Render_AParityThreeTwiceInOneRender_IsOneCompareAndNoReapply(bool perTick, int asked)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Item(5, Goggles, 3, Local))
            .Read(10, Item(5, Goggles, 0, Local))
            .Read(11, Item(5, Goggles, 3, Local))
            .PlayTo(9);
        int before = script.Facts.VisionSources.Count;

        if (perTick)
        {
            script.Frame(10);
        }

        script.Frame(11);
        script.Frame(12);

        (script.Facts.VisionSources.Count - before).ShouldBe(asked);
    }

    /// <summary>
    /// **The opt-in cache keeps the first value computed after a clear, until the next clear** (B873 review 12, item 6;
    /// `CAttributeManager::m_CachedResults`, `attribute_manager.cpp:358-385`; `ClearCache` only on a parity change or a
    /// provider list change, `:157`, `:224-249`). Goggles register at 10, clearing the local player's cache; the frame after
    /// reads 11 and 12 and refills it. The goggles' definition then turns plain with no parity bump, at 12 (inside the
    /// refill's frame) or at 13 (after it): the frames drawing 13 and 14 keep what the refill computed.
    /// </summary>
    /// <param name="plainAt">The tick the goggles' definition turns plain.</param>
    /// <param name="expected">The flags drawn at 13 and at 14.</param>
    [TestCase(12, 0)]
    [TestCase(13, VisionModels.PyroFlag)]
    public void Render_AnOptInChangeWithNoParityBump_KeepsTheRefillFramesValue(int plainAt, int expected)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local))
            .Read(10, Item(5, Goggles, 1, Local))
            .Read(plainAt, Item(5, Plain, 1, Local))
            .PlayTo(10);
        script.Frame(12);

        (script.Frame(13).Vision, script.Frame(14).Vision).ShouldBe((expected, expected));
    }

    /// <summary>
    /// `CTFPowerupBottle::ReapplyProvision` (`tf_item_powerup_bottle.cpp:159-179`): a canteen gives its wearer its attributes while he drinks, and
    /// not before or after (B1269); another item always. Each change comes with a new parity, as the server's provision bumps it.
    /// </summary>
    [Test]
    public void Render_ACanteen_ProvidesOnlyWhileItIsInUse()
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Item(5, Plain, 1, Local), Item(6, Plain, 1, Local, bottleActive: false))
            .Read(10, Item(6, Plain, 2, Local, bottleActive: true))
            .Read(20, Item(6, Plain, 3, Local, bottleActive: true))
            .Read(30, Item(6, Plain, 4, Local, bottleActive: false))
            .PlayTo(2);
        script.Step.Providers(Local).ShouldBe([5]);

        script.PlayTo(11);
        script.Step.Providers(Local).ShouldBe([5, 6]);
        script.PlayTo(21);
        script.Step.Providers(Local).ShouldBe([5, 6], "once, though it is asked again");
        script.PlayTo(31);
        script.Step.Providers(Local).ShouldBe([5]);
    }

    /// <summary>The same from the packets, `DT_TFPowerupBottle.m_bActive` (`tf_item_powerup_bottle.cpp:32-40`): not sent is false, and an ordinary hat has no such field.</summary>
    [TestCase("CTFPowerupBottle", null, false)]
    [TestCase("CTFPowerupBottle", 0, false)]
    [TestCase("CTFPowerupBottle", 1, true)]
    [TestCase("CTFWearable", null, true)]
    public void Packet_ACanteen_ProvidesByWhatIsSentOfIt(string className, int? active, bool provides)
    {
        const int Worn = 5, Serial = 1;
        static DecodedProperty Property(string table, string name, int value) => new(
            0, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, "CTFPlayer");
        table.SetClassName(2, className);
        List<DecodedProperty> sent =
        [
            Property("DT_AttributeContainer", "m_iReapplyProvisionParity", 1), Property("DT_BaseEntity", "m_hOwnerEntity", Handle(Local)),
            .. active is { } drinks ? [Property("DT_TFPowerupBottle", "m_bActive", drinks)] : (DecodedProperty[])[],
        ];
        DecodedEntity[] packet =
        [
            new(Local, 1, Serial, EntityUpdateType.Enter, [Property("DT_BaseEntity", "m_iTeamNum", 2)]), new(Worn, 2, Serial, EntityUpdateType.Enter, [.. sent]),
        ];
        foreach (DecodedEntity entity in packet)
        {
            table.Apply(entity);
        }

        TfWeaponModels models = new();
        models.Packet(
            packet,
            new WeaponContext(table, new ModelPrecache(), 24, Local - 1, IsSourceTv: false, static _ => null, new FixedFacts(new Dictionary<string, ModelFacts>()), models),
            tfWeapons: [], combatWeapons: []);
        models.DataChanged(Worn);

        models.Providers(Local).ShouldBe(provides ? [Worn] : []);
    }

    /// <summary>
    /// **Only what a draw can reach is loaded** (D283 group F, round 3 item 6): a none-mode override stands before the pack
    /// and the translation, a pack before the translation, and the wire's model is the creation's. Each case is the others'
    /// control, and every model <c>Resolve</c> returns, for every flag and both conditions, here and at creation, is listed.
    /// </summary>
    /// <param name="none">The none-mode override, or null.</param>
    /// <param name="parachute">Whether it is a B.A.S.E. Jumper.</param>
    /// <param name="expected">The models listed, joined.</param>
    [TestCase("none", false, "pyro,none", TestName = "Reachable_ANoneOverride_ShadowsThePackTheTranslationAndTheWire")]
    [TestCase(null, true, "pyro,open,closed,wire", TestName = "Reachable_AParachute_ShadowsTheTranslation")]
    [TestCase(null, false, "pyro,world,worldPyro,wire", TestName = "Reachable_ATranslation_ListsBothAndTheWire")]
    public void Reachable_EveryChoice_ListsWhatResolveCanReturn(string? none, bool parachute, string expected)
    {
        VisionModels choices = new(
            null, "pyro", null, none, "world", "worldPyro", parachute ? 2 : null, parachute ? "open" : null,
            parachute ? "closed" : null, "wire");
        List<string> reachable = [.. choices.Reachable().OfType<string>()];
        IEnumerable<string> resolved =
            from vision in Enumerable.Range(0, 8)
            from weaponVision in Enumerable.Range(0, 2)
            from active in new[] { false, true }
            from chosen in new[] { choices, choices.AtCreation() }
            select chosen.Resolve("model", vision, weaponVision, active);

        (string.Join(",", reachable), string.Join(",", resolved.Except(reachable))).ShouldBe((expected, string.Empty));
    }
}
