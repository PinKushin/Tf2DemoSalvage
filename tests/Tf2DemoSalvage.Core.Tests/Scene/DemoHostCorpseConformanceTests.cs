using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The corpses the host's entity list creates (D283 group F, finding 118): a <c>C_TFRagdoll</c> is built once, by
/// <c>OnDataChanged( DATA_UPDATE_CREATED )</c> (<c>c_tf_player.cpp:1157-1266</c>), from the player as the client holds him
/// then, and is drawn while its entity is held and not dormant.
/// </summary>
public sealed class DemoHostCorpseConformanceTests
{
    private const int Spy = 8;
    private const int Soldier = 3;

    private static readonly ClientInterp TwoTicks = new(Interp: 0f, Ratio: 1f, UpdateRate: 66f);

    private static DemoHost Host(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        return new DemoHost(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false));
    }

    /// <summary>A corpse's worn models as drawn with the flags given, then the items it carries.</summary>
    private static string Gear(SceneRagdoll corpse, int vision) =>
        string.Join(",", corpse.Worn.ShouldNotBeNull().Select(item => item.Vision is { } choices
            ? choices.Resolve(item.Model, vision, vision, item.ParachuteActive)
            : item.Model))
        + "|" + string.Join(",", corpse.Carried.ShouldNotBeNull().Select(item => item.ItemDefinitionIndex));

    private static string Gear(string[] worn, int[] carried) => string.Join(",", worn) + "|" + string.Join(",", carried);

    /// <summary>Plays the whole demo; each frame's corpses' last ticks, each change once.</summary>
    private static List<string> Play(DemoHost host)
    {
        List<string> seen = [];
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            string now = string.Join(",", host.Corpses.All.Select(corpse => corpse.LastTick == CorpseFeed.Open ? "open" : $"{corpse.LastTick}"));
            if (seen.Count == 0 || seen[^1] != now)
            {
                seen.Add(now);
            }
        }

        return seen;
    }

    /// <summary>
    /// The host describes each corpse once, as <c>CreateTFRagdoll</c> does (<c>ClientReads.DescribeCorpse</c>): born at 100
    /// of player 2, facing his yaw, its last tick open while the entity is held.
    /// </summary>
    /// <remarks>
    /// Each case's own field is the control that the specimen reached it: custom model, disguise, ghost and dispenser, as
    /// <c>CustomModel|DrawnAsDisguise|GibDisguiseClass|GibGhost|GibDispenser</c>.
    /// </remarks>
    [TestCase(Soldier, "", false, null, false, SceneTeams.Blu, false, "|False||False|False", TestName = "RunFrame_ACorpse_IsDescribedOnce")]
    [TestCase(Spy, "models/custom.mdl", false, null, false, SceneTeams.Blu, false, "models/custom.mdl|False||False|False", TestName = "RunFrame_ACorpseWithACustomModel_IsDescribedOnce")]
    [TestCase(Spy, "", true, Soldier, false, SceneTeams.Blu, false, "|True|3|False|False", TestName = "RunFrame_ADisguisedEnemysCorpse_IsDescribedOnce")]
    [TestCase(Spy, "", false, null, true, SceneTeams.Red, false, "|False||True|False", TestName = "RunFrame_AGhostTeammatesCorpse_IsDescribedOnce")]
    [TestCase(Spy, "", false, null, false, SceneTeams.Blu, true, "|False||False|True", TestName = "RunFrame_ADispenserEnemysCorpse_IsDescribedOnce")]
    public void RunFrame_ACorpse_IsDescribedOnce(
        int playerClass, string customModel, bool disguised, int? disguiseClass, bool ghost, int deadTeam, bool dispenser, string controls)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            playerClass, customModel, disguised, disguiseClass: disguiseClass, ghost: ghost, deadTeam: deadTeam,
            dispenser: dispenser, crouched: dispenser, eyeYaw: 90f);
        using DemoHost host = Host(demo);

        Play(host).ShouldBe(["", "open"]);

        SceneRagdoll actual = host.Corpses.All.ShouldHaveSingleItem();

        // Its gear's flags are 0 with no install.
        (actual.FirstTick, actual.PlayerIndex, actual.LastTick, actual.GearVision, actual.BuiltTick)
            .ShouldBe((100, 2, CorpseFeed.Open, (0, 0), 100));
        actual.Yaw.ShouldBe(90f, 0.05f, "his yaw, as the wire quantised it");
        $"{actual.CustomModel}|{actual.DrawnAsDisguise}|{actual.GibDisguiseClass}|{actual.GibGhost}|{actual.GibDispenser}".ShouldBe(controls);
    }

    /// <summary>
    /// A corpse whose player is another class as it is made has both, and takes his own's model (<c>c_tf_player.cpp:688-699</c>, B1392), but the one it
    /// died as where he is drawn as his disguise.
    /// </summary>
    [TestCase(false, Soldier)]
    [TestCase(true, Spy)]
    public void RunFrame_ACorpseOfAnotherClassThanItsPlayer_TakesHisModelUnlessDisguised(bool disguised, int model)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, disguised, disguiseClass: disguised ? Soldier : null, corpseClass: Spy);
        using DemoHost host = Host(demo);

        Play(host);

        SceneRagdoll actual = host.Corpses.All.ShouldHaveSingleItem();
        (actual.PlayerClass, actual.OwnersClass, actual.ModelClass).ShouldBe((Spy, Soldier, model));
    }

    /// <summary>
    /// **Built once, as the engine builds it**: every later update of the corpse only touches <c>m_nRenderFX</c>
    /// (<c>c_tf_player.cpp:1267-1274</c>), so the yaw it took from <c>GetRenderAngles()</c> at creation (<c>:761</c>) stays.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWhosePlayerTurnsAfter_KeepsTheYawItWasCreatedWith()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, eyeYaw: 90f, laterEyeYaw: 180f);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().Yaw.ShouldBe(90f, 0.05f);
    }

    /// <summary>
    /// **A corpse carries the frame that built it** (<see cref="SceneRagdoll.BuiltTick"/>, D283): its `OnDataChanged` sounds
    /// there (`c_tf_player.cpp:1239-1245`). Played a tick a frame, the first corpse is built in the frame that reads 100,
    /// and one made again at 105 in the frame that reads 105.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseMadeLater_CarriesItsBuildFramesTick()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)]);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.Select(static corpse => (corpse.FirstTick, corpse.BuiltTick)).ShouldBe([(100, 100), (105, 105)]);
    }

    /// <summary>Plays one tick a frame until the first corpse is deleted at 104, so the next frame reads from 105.</summary>
    private static void PlayThroughTheFirstDelete(DemoHost host)
    {
        while (!host.Stopped && host.Corpses.All is not [{ LastTick: 104 }, ..])
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Stopped.ShouldBeFalse("the delete at 104 was read");
    }

    /// <summary>A demo whose first corpse is deleted at 104, a second made in its slot at 105, then <paramref name="at106"/>.</summary>
    private static byte[] SecondCorpse(
        EntityUpdateType? at106, IReadOnlyList<(int Tick, float EyeYaw)>? turnsLater = null) =>
        SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, eyeYaw: 90f,
            corpseLater: at106 is { } update
                ? [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, update)]
                : [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)],
            turnsLater: turnsLater);

    /// <summary>
    /// **Described at the frame's data-change event, from the player after every packet of the frame**
    /// (`ProcessOnDataChangedEvents`, <c>cdll_client_int.cpp:2194</c>, from <c>FRAME_RENDER_START</c>; queued by
    /// <c>DATA_UPDATE_CREATED</c>, <c>c_baseentity.cpp:4978</c>): a corpse made at 105 by a frame that reads 105 and 106,
    /// where the player turns at 106, faces the turn. The control: a frame a tick faces the yaw of 105 (finding 118).
    /// </summary>
    [Test]
    public void RunFrame_AFrameOfTwoPacketsWithATurn_DescribesTheCorpseFromTheSecond()
    {
        byte[] demo = SecondCorpse(at106: null, turnsLater: [(106, 180f)]);
        using DemoHost twoAtOnce = Host(demo);
        using DemoHost oneAtATime = Host(demo);

        PlayThroughTheFirstDelete(twoAtOnce);
        twoAtOnce.RunFrame(2 * twoAtOnce.IntervalPerTick);
        PlayThroughTheFirstDelete(oneAtATime);
        oneAtATime.RunFrame(oneAtATime.IntervalPerTick);

        twoAtOnce.Corpses.All[1].Yaw.ShouldBe(180f, 0.05f);
        oneAtATime.Corpses.All[1].Yaw.ShouldBe(90f, 0.05f, "the control: built before the turn");
    }

    /// <summary>
    /// **A corpse released before its frame's events run is never built** (`~C_BaseEntity` clears its queued event,
    /// <c>c_baseentity.cpp:986</c>, <c>cdll_client_int.cpp:2044-2048</c>): made at 105 and deleted at 106 in one frame, it
    /// is a placeholder that ends before it begins, keeping its place in the list. The control: a frame a tick builds it.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseMadeAndDeletedInOneFrame_IsNeverBuilt()
    {
        byte[] demo = SecondCorpse(EntityUpdateType.Delete);
        using DemoHost twoAtOnce = Host(demo);
        using DemoHost oneAtATime = Host(demo);

        PlayThroughTheFirstDelete(twoAtOnce);
        twoAtOnce.RunFrame(2 * twoAtOnce.IntervalPerTick);
        Play(oneAtATime);

        SceneRagdoll unbuilt = twoAtOnce.Corpses.All[1];
        (unbuilt.FirstTick, unbuilt.LastTick, unbuilt.PlayerClass).ShouldBe((105, 104, null));
        SceneRagdoll built = oneAtATime.Corpses.All[1];
        (built.FirstTick, built.LastTick, built.PlayerClass).ShouldBe((105, 106, Soldier), "the control");
    }

    /// <summary>
    /// A corpse made at 105 and dormant at 106 in one frame still exists when the frame's events run, so it is built and
    /// closed at its <c>Leave</c>.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseMadeAndLeavingInOneFrame_IsBuiltAndClosedAtTheLeave()
    {
        using DemoHost host = Host(SecondCorpse(EntityUpdateType.Leave));

        PlayThroughTheFirstDelete(host);
        host.RunFrame(2 * host.IntervalPerTick);

        SceneRagdoll left = host.Corpses.All[1];
        (left.FirstTick, left.LastTick, left.PlayerClass).ShouldBe((105, 106, Soldier));
    }

    /// <summary>
    /// **Another class taking the slot with a new serial ends the corpse at the tick before** (`CL_CopyNewEntity` releases
    /// the old object for the new).
    /// </summary>
    [Test]
    public void RunFrame_ANonRagdollTakingTheSlot_EndsTheCorpseAtTheTickBefore()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, replacedAt: 104);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(103);
    }

    /// <summary>
    /// **A dormant corpse deleted later keeps the tick it left on**: it was last drawn there;
    /// the control is <see cref="RunFrame_ACorpseLeavingReturningAndDeleted_ClosesReopensAndCloses"/>, closed at its delete
    /// when it came back first.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseDeletedAfterALeave_KeepsTheLeaveTick()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, corpseLater: [(102, EntityUpdateType.Leave), (104, EntityUpdateType.Delete)]);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(102);
    }

    /// <summary>
    /// **A full packet that omits the corpse releases it** (`CL_DeleteDLLEntity` for every entity the full update does not
    /// name): closed at that packet's tick.
    /// </summary>
    [Test]
    public void RunFrame_AFullPacketWithoutTheCorpse_EndsItAtThatTick()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, fullPacketAt: 104);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(104);
    }

    /// <summary>
    /// **The gear is the wearable's validated model and the carried items**
    /// (`CreateBoneAttachmentsFromWearables`, <c>c_tf_player.cpp:10169-10251</c>, the wearable's <c>GetModel()</c>;
    /// <c>TfWeaponModels.WornModel</c>).
    /// **In the engine's order, which is not entity order**: the attachments walk <c>m_hMyWearables</c> down
    /// (<c>c_tf_player.cpp:10176</c>), the body's passes walk <c>m_hMyWeapons</c> up (<c>tf_weaponbase.cpp:6202</c>), then
    /// <c>m_hMyWearables</c> up (<c>econ_wearable.cpp:300</c>). The specimen's lists are 12, 11 and 10, 13, so entity order
    /// would give 199 before 200 and the first hat before the second; the hat at 14 is in neither list, so on neither walk.
    /// **And one set of vision choices**: the hat at 10 has a <c>VISION_MODE_PYRO</c> override, which both lists carry the
    /// same, so both draw it under <c>TF_VISION_FILTER_PYRO</c> and the wire's hat without (<c>c_baseentity.cpp:2494-2532</c>).
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWithGear_WearsAndCarriesInTheEnginesOrder()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, eyeYaw: 90f, gear: true, pyroHat: true);
        using DemoHost host = Host(demo);

        Play(host);

        SceneRagdoll actual = host.Corpses.All.ShouldHaveSingleItem();
        string wire = Gear([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpseHat], [200, 199, 30, 31]);
        string pyro = Gear([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpsePyroHat], [200, 199, 30, 31]);
        (Gear(actual, 0), Gear(actual, VisionModels.PyroFlag)).ShouldBe((wire, pyro));
        actual.Yaw.ShouldBe(90f, 0.05f);

        // What each worn item's `GetSkin()` asks (B1002): itself, and the weapon its handle resolves to, slot and serial, for
        // the wearer's team and the wearable's own.
        actual.Worn.ShouldNotBeNull().Select(static item => (item.Item?.DefinitionIndex, item.AssociatedWeapon?.DefinitionIndex, item.WearerTeam, item.OwnTeam))
            .ShouldBe([(31, null, SceneTeams.Blu, SceneTeams.Red), (30, 199, SceneTeams.Blu, null)]);
    }

    /// <summary>
    /// The item of a wearable's weapon comes with its prop (B1002): the entity `GetWeaponAssociatedWith()` resolves to, slot
    /// and serial (`tf_item_wearable.cpp:659`), so no list of props has to hold the weapon.
    /// </summary>
    [Test]
    public void PropsInto_AWearableOfAWeapon_BringsThatWeaponsItem()
    {
        using DemoHost host = Host(SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, gear: true));
        List<SceneProp> props = [];
        while (!host.Stopped && props.Count == 0)
        {
            host.RunFrame(host.IntervalPerTick);
            host.PropsInto(props);
        }

        props.Where(static prop => prop.ItemDefinitionIndex is 30 or 31)
            .Select(static prop => (prop.ItemDefinitionIndex, prop.WeaponAssociatedWith is not null, prop.AssociatedItem?.DefinitionIndex))
            .ShouldBe([(30, true, 199), (31, false, null)], "the second names a serial its slot no longer holds");
    }

    /// <summary>
    /// A wearable made anew by an update keeps its weapon's attributes as the same object while they say the same: the scene
    /// remembers an item's skin by that object and forgets none.
    /// </summary>
    [Test]
    public void PropsInto_AWearableUpdated_KeepsItsWeaponsAttributesObject()
    {
        using DemoHost host = Host(SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, gear: true, gearAt: 101));
        HashSet<object> made = new(ReferenceEqualityComparer.Instance);
        HashSet<object> attributes = new(ReferenceEqualityComparer.Instance);
        List<SceneProp> props = [];
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            host.PropsInto(props);
            foreach (SceneProp hat in props.Where(static prop => prop.ItemDefinitionIndex == 30))
            {
                made.Add(hat);
                attributes.Add(hat.AssociatedItem.ShouldNotBeNull().Econ.ShouldNotBeNull());
            }
        }

        made.Count.ShouldBeGreaterThan(1, "the control: the update made the prop anew");
        attributes.Count.ShouldBe(1);
    }

    /// <summary>
    /// `CTFWearable::GetSkin` asks for the disguise's team while the wearer is disguised to the viewer's team
    /// (`tf_item_wearable.cpp:633-653`, B1002), and for his own to his own.
    /// </summary>
    [TestCase(SceneTeams.Red, ExpectedResult = SceneTeams.Red)]
    [TestCase(SceneTeams.Blu, ExpectedResult = SceneTeams.Blu)]
    public int? RunFrame_ADisguisedBluSpysCorpse_AsksForHisDisguisesTeamToTheEnemy(int recorderTeam)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Spy, string.Empty, disguised: true, disguiseClass: Soldier, disguiseTeam: SceneTeams.Red, gear: true, recorderTeam: recorderTeam);
        using DemoHost host = Host(demo);

        Play(host);

        return host.Corpses.All.ShouldHaveSingleItem().Worn.ShouldNotBeNull()[0].WearerTeam;
    }

    /// <summary>
    /// **A corpse that <c>m_bWasDisguised</c> wears the disguise's hats only while the player is still drawn as it**
    /// (`CreateBoneAttachmentsFromWearables`, `c_tf_player.cpp:10171-10175`): none once the disguise is over,
    /// none to his own team, and none to one he posed to as its own spy. The server says so of a feigned death alone
    /// (`tf_player.cpp:15820`), under a teammate's disguise (`:15713`), which the cases here do not hold to. His body is
    /// `GetBody()`'s, the disguise's by the same test (`c_tf_player.cpp:10681-10692`, B1005).
    /// </summary>
    /// <param name="disguised">Whether he still is when the corpse is made, as in a feigned death.</param>
    /// <param name="disguiseClass">What he posed as, to RED.</param>
    /// <param name="recorderTeam">The local player's team.</param>
    /// <param name="hats">The models the corpse wears.</param>
    /// <param name="carried">The items its body is made from.</param>
    [TestCase(true, Soldier, SceneTeams.Red, SyntheticPlayer.CorpseSecondHat, "31")]
    [TestCase(false, Soldier, SceneTeams.Red, "", "200,199,30")]
    [TestCase(true, Soldier, SceneTeams.Blu, "", "200,199,30")]
    [TestCase(true, Spy, SceneTeams.Red, "", "200,199,30")]
    public void RunFrame_ACorpseThatWasDisguised_WearsItsDisguiseOnlyWhileDrawnAsIt(
        bool disguised, int disguiseClass, int recorderTeam, string hats, string carried)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Spy, string.Empty, disguised: disguised, disguiseClass: disguiseClass, disguiseTeam: SceneTeams.Red, gear: true,
            recorderTeam: recorderTeam, wasDisguised: true);
        using DemoHost host = Host(demo);

        Play(host);

        SceneRagdoll corpse = host.Corpses.All.ShouldHaveSingleItem();
        corpse.WasDisguised.ShouldBeTrue("the control: the corpse says so");
        string.Join(",", (corpse.Worn ?? []).Select(static item => item.Model)).ShouldBe(hats);
        string.Join(",", (corpse.Carried ?? []).Select(static item => item.ItemDefinitionIndex)).ShouldBe(carried);

        // What falls off is asked for the flag alone, whoever watches (`CreatePlayerGibs`, `:7528-7532`, B1008).
        corpse.Gear.ShouldNotBeNull().Select(static item => item.Model).ShouldBe([SyntheticPlayer.CorpseSecondHat]);
    }

    /// <summary>
    /// **A player whose lists were never sent** (an era before them) is walked by entity index, every child included: the
    /// hats at 10, 13 and 14 worn in that order, and every item carried. The control is the test above, with the lists.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWithGearAndNoLists_WalksByEntityIndex()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, gear: true, gearLists: false);
        using DemoHost host = Host(demo);

        Play(host);

        string byIndex = Gear(
            [SyntheticPlayer.CorpseHat, SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpseSecondHat], [30, 199, 200, 31, 32]);
        Gear(host.Corpses.All.ShouldHaveSingleItem(), 0).ShouldBe(byIndex);
    }

    /// <summary>
    /// **Each kind on its own list** (round 3, item 3): protocols 11 and 14 send <c>m_hMyWeapons</c> without
    /// <c>m_hMyWearables</c>, so the weapons walk their list and every hat, the unlisted one at 14 included, is walked by
    /// entity index. The control is the test with both lists, which drops the hat at 14.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWithAWeaponsListOnly_KeepsEveryHat()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, gear: true, wearablesList: false);
        using DemoHost host = Host(demo);

        Play(host);

        string weaponsListed = Gear(
            [SyntheticPlayer.CorpseHat, SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpseSecondHat], [200, 199, 30, 31, 32]);
        Gear(host.Corpses.All.ShouldHaveSingleItem(), 0).ShouldBe(weaponsListed);
    }

    /// <summary>
    /// **A wearable's choices as its last validation used them** (round 3, item 5): new in the corpse's packet, its
    /// creating update's (<c>AtCreation</c>, no translation), so the wire's <see cref="SyntheticPlayer.CorpseBombs"/> under
    /// <c>TF_VISION_FILTER_PYRO</c>; created by the first packet and never updated again, before a corpse made at 105, the
    /// draws' translation, <see cref="SyntheticPlayer.CorpseBombsPyro"/>, though its <c>JustCreated</c> is still set. Each
    /// case is the other's control. **Created and updated again in the corpse's frame** (round 5, item 2), the second
    /// packet's update clears <c>JustCreated</c>, but `m_nWorldModelIndex` is 0 until its `DATA_UPDATE_CREATED` event runs
    /// (<c>tf_item_wearable.cpp:796-806</c>), so it still takes its creation's.
    /// </summary>
    /// <param name="later">Whether the corpse is the one remade at 105, after its gear.</param>
    /// <param name="twice">Whether the first entities' command sends the gear again in a second packet.</param>
    /// <param name="bombs">The second hat's model, drawn under the Pyro flag.</param>
    [TestCase(false, false, SyntheticPlayer.CorpseBombs, TestName = "RunFrame_AWearableNewInTheCorpsesPacket_TakesItsCreationsModel")]
    [TestCase(true, false, SyntheticPlayer.CorpseBombsPyro, TestName = "RunFrame_AWearableMadeBeforeTheCorpse_TakesItsTranslation")]
    [TestCase(false, true, SyntheticPlayer.CorpseBombs, TestName = "RunFrame_AWearableCreatedAndUpdatedInTheCorpsesFrame_TakesItsCreationsModel")]
    public void RunFrame_AWearableWithATranslation_TakesItsLastValidationsModel(bool later, bool twice, string bombs)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, gear: true, bombs: true, gearOnce: !twice, gearUpdatedAtCreation: twice,
            corpseLater: later ? [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)] : null);
        using DemoHost host = Host(demo);

        Play(host);

        string expected = Gear([bombs, SyntheticPlayer.CorpseHat], [200, 199, 30, 31]);
        Gear(host.Corpses.All[^1], VisionModels.PyroFlag).ShouldBe(expected);
    }

    /// <summary>
    /// **The B.A.S.E. Jumper's pack as its last validation saw its owner** (round 3, item 4): the death clears every
    /// condition in the tick that makes the ragdoll (<c>tf_player.cpp:12759</c>, <c>:12764</c>), so the corpse's packet
    /// at 105 carries him without <c>TF_COND_PARACHUTE_ACTIVE</c>. A pack that packet does not update was last validated by
    /// the frame before's draw, with the condition held: open. One it updates validates in its <c>PostDataUpdate</c>
    /// with the condition cleared: closed. Each case is the other's control.
    /// </summary>
    /// <param name="gearAt">A tick the gear is sent again; null for none.</param>
    /// <param name="pack">The pack the corpse wears.</param>
    [TestCase(null, SyntheticPlayer.CorpsePackOpen, TestName = "RunFrame_AParachutistsPackNotUpdatedAtDeath_IsOpen")]
    [TestCase(105, SyntheticPlayer.CorpsePackClosed, TestName = "RunFrame_AParachutistsPackUpdatedAtDeath_IsClosed")]
    public void RunFrame_AParachutistsPack_TakesTheConditionItsLastValidationSaw(int? gearAt, string pack)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, gear: true, parachute: true, gearAt: gearAt,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], turnsLater: [(105, 0f)]);
        using DemoHost host = Host(demo);

        Play(host);

        string expected = Gear([SyntheticPlayer.CorpseSecondHat, pack], [200, 199, 30, 31]);
        Gear(host.Corpses.All[^1], 0).ShouldBe(expected);
    }

    /// <summary>
    /// **A host frame reading two packets validated what either updated** (round 4, item 1): every `PostDataUpdate` of the
    /// frame runs before its `OnDataChanged`s build the corpse, so a pack updated in the frame's first packet took the
    /// condition as THAT packet left its owner (`tf_item_wearable.cpp:476-494`). The host reads 105 and 106 in one frame.
    /// <list type="bullet">
    /// <item>Corpse made at 105 and updated at 106, pack updated at 105 with the death's cleared condition: closed. Comparing
    /// with the corpse's last packet called the pack's update older and took the frame before's open pack.</item>
    /// <item>Pack updated at 105 while he still parachutes, the death and its corpse at 106: open, the condition as 105 left
    /// him, not as 106 did.</item>
    /// </list>
    /// Each case is the other's control.
    /// </summary>
    /// <param name="corpseAt">The tick the second corpse is made.</param>
    /// <param name="pack">The pack the corpse wears.</param>
    [TestCase(105, SyntheticPlayer.CorpsePackClosed, TestName = "RunFrame_ACorpseUpdatedLaterInItsFrame_TakesThePackItsFrameValidated")]
    [TestCase(106, SyntheticPlayer.CorpsePackOpen, TestName = "RunFrame_APackValidatedBeforeTheDeathInOneFrame_TakesThatPacketsCondition")]
    public void RunFrame_AFrameOfTwoPackets_TakesThePackEachValidationSaw(int corpseAt, string pack)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, gear: true, parachute: true, gearAt: 105,
            corpseLater: corpseAt == 105
                ? [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, EntityUpdateType.Delta)]
                : [(104, EntityUpdateType.Delete), (106, EntityUpdateType.Enter)],
            turnsLater: [(corpseAt, 0f)]);
        using DemoHost twoAtOnce = Host(demo);

        PlayThroughTheFirstDelete(twoAtOnce);
        twoAtOnce.RunFrame(2 * twoAtOnce.IntervalPerTick);

        string expected = Gear([SyntheticPlayer.CorpseSecondHat, pack], [200, 199, 30, 31]);
        (twoAtOnce.Corpses.All[^1].FirstTick, Gear(twoAtOnce.Corpses.All[^1], 0)).ShouldBe((corpseAt, expected));
    }

    /// <summary>
    /// **A pack updated AFTER the corpse in its frame was validated before the corpse was built** (round 4, item 6): every
    /// `PostDataUpdate` of a frame precedes its `OnDataChanged`s (<c>c_baseentity.cpp:2609</c>, <c>cdll_client_int.cpp:2194</c>),
    /// so a pack sent in a second packet of the corpse's command, with the death's cleared condition, is closed.
    /// The control: the pack sent in the
    /// corpse's own packet (<see cref="RunFrame_AParachutistsPack_TakesTheConditionItsLastValidationSaw"/>).
    /// **Two commands at one tick are one frame** (round 5): a host frame reads every command through its tick, so a pack
    /// sent by a second command of the corpse's tick is closed too.
    /// </summary>
    /// <param name="secondCommand">Whether the pack's packet is a command of its own at the corpse's tick.</param>
    [TestCase(false, TestName = "RunFrame_APackUpdatedAfterTheCorpseInItsFrame_IsClosed")]
    [TestCase(true, TestName = "RunFrame_APackUpdatedByASecondCommandOfTheCorpsesTick_IsClosed")]
    public void RunFrame_APackUpdatedAfterTheCorpseInItsFrame_IsClosed(bool secondCommand)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, gear: true, parachute: true, gearAt: 105, gearAfterCorpse: true,
            gearCommandAfterCorpse: secondCommand,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], turnsLater: [(105, 0f)]);
        using DemoHost host = Host(demo);

        Play(host);

        string expected = Gear([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpsePackClosed], [200, 199, 30, 31]);
        Gear(host.Corpses.All[^1], 0).ShouldBe(expected);
    }

    /// <summary>
    /// **A spy whose death ends his disguise validates his gear again before his corpse copies it** (round 4, item 4):
    /// `C_TFPlayer::OnDataChanged` runs `UpdateWearables` when `m_bDisguised` — the condition before his last update
    /// (<c>c_tf_player.cpp:4386</c>) — differs from <c>InCond( TF_COND_DISGUISED )</c> (`:4591-4597`), outside SourceTV's
    /// local player only; the death clears every condition (<c>tf_player.cpp:12764</c>), and his event, queued first by the
    /// lower index, runs before the corpse's (<c>cdll_client_int.cpp:2051-2067</c>). The controls: still disguised, no
    /// flip; the flip in the frame's packet AFTER the corpse's, his event queued second.
    /// </summary>
    /// <param name="undisguisedAt">The tick his update clears the disguise; null keeps it.</param>
    /// <param name="twoAtOnce">Whether the host reads 105 and 106 in one frame.</param>
    /// <param name="expected">Whether the corpse's gear was validated in its own frame.</param>
    [TestCase(105, false, true, TestName = "RunFrame_ASpyUndisguisedByHisDeath_RevalidatesHisGear")]
    [TestCase(null, false, false, TestName = "RunFrame_ASpyStillDisguised_DoesNotRevalidateHisGear")]
    [TestCase(106, true, false, TestName = "RunFrame_ASpyUndisguisedAfterHisCorpseInOneFrame_DoesNotRevalidateHisGear")]
    public void RunFrame_ASpysDeath_RevalidatesHisGearWhenItEndsHisDisguise(int? undisguisedAt, bool twoAtOnce, bool expected)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Spy, string.Empty, disguised: true, disguiseClass: Soldier, gear: true, undisguisedLater: undisguisedAt is not null,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], turnsLater: [(undisguisedAt ?? 105, 0f)]);
        using DemoHost host = Host(demo);

        PlayThroughTheFirstDelete(host);
        host.RunFrame((twoAtOnce ? 2 : 1) * host.IntervalPerTick);

        SceneRagdoll hosted = host.Corpses.All[^1];
        (hosted.FirstTick, hosted.GearRevalidated).ShouldBe((105, expected));
    }

    /// <summary>
    /// **`m_bDisguised` is the condition before his FIRST update of the frame** (round 5, item 1): `OnPreDataChanged` runs
    /// only when his event is newly queued (<c>c_baseentity.cpp:2153-2157</c>, <c>cdll_client_int.cpp:2026-2035</c>), so a
    /// second packet of the frame updating him again does not take it again. Updated twice in the corpse's frame:
    /// <list type="bullet">
    /// <item>disguised before it, cleared by the first packet: the frame ends his disguise, revalidated;</item>
    /// <item>not disguised before it, disguised by the first packet and cleared by the death in the second: no flip, not.</item>
    /// </list>
    /// Taking the condition at each update got both backwards. **And either way** (round 6, item 1; `m_bDisguised !=
    /// InCond( TF_COND_DISGUISED )`, <c>c_tf_player.cpp:4591</c>): a spy who disguises in the frame of a feigned death's
    /// ragdoll, the Dead Ringer leaving him alive and disguised, is revalidated too. Each case is another's control.
    /// </summary>
    /// <param name="disguisedBefore">Whether he was disguised before the corpse's frame.</param>
    /// <param name="firstPacket">Whether the frame's first packet leaves him disguised.</param>
    /// <param name="secondPacket">Whether the second does.</param>
    /// <param name="expected">Whether the corpse's gear was validated in its own frame.</param>
    [TestCase(true, false, false, true, TestName = "RunFrame_ASpyUndisguisedByHisFirstPacketAndUpdatedByHisSecond_RevalidatesHisGear")]
    [TestCase(false, true, false, false, TestName = "RunFrame_ASpyDisguisedByHisFirstPacketAndDeadInHisSecond_DoesNotRevalidateHisGear")]
    [TestCase(false, true, true, true, TestName = "RunFrame_ASpyDisguisingInHisFeignedDeathsFrame_RevalidatesHisGear")]
    public void RunFrame_ASpyUpdatedTwiceInHisCorpsesFrame_TakesHisDisguiseBeforeTheFirst(
        bool disguisedBefore, bool firstPacket, bool secondPacket, bool expected)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Spy, string.Empty, disguised: disguisedBefore, disguiseClass: Soldier, gear: true,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], updatedTwiceAt: (105, firstPacket, secondPacket));
        using DemoHost host = Host(demo);

        PlayThroughTheFirstDelete(host);
        host.RunFrame(host.IntervalPerTick);

        SceneRagdoll hosted = host.Corpses.All[^1];
        (hosted.FirstTick, hosted.GearRevalidated).ShouldBe((105, expected));
    }

    /// <summary>
    /// **A wearable made in a revalidated corpse's frame validates as its event order leaves it** (round 5, item 3): the
    /// dying spy's `UpdateWearables` (<c>c_tf_player.cpp:4591-4597</c>) runs at his event. Queued before the wearable's
    /// `DATA_UPDATE_CREATED`, it finds `m_nWorldModelIndex` still 0 (<c>tf_item_wearable.cpp:796-806</c>), so the
    /// creation's untranslated <see cref="SyntheticPlayer.CorpseBombs"/>; queued after it, by a packet making the gear
    /// first, the translation, <see cref="SyntheticPlayer.CorpseBombsPyro"/>. Each case is the other's control.
    /// </summary>
    /// <param name="gearFirst">Whether the gear is made by a packet before the spy's.</param>
    /// <param name="bombs">The second hat's model, drawn under the Pyro flag.</param>
    [TestCase(false, SyntheticPlayer.CorpseBombs, TestName = "RunFrame_AWearableMadeAfterTheRevalidatingSpyQueued_TakesItsCreationsModel")]
    [TestCase(true, SyntheticPlayer.CorpseBombsPyro, TestName = "RunFrame_AWearableMadeBeforeTheRevalidatingSpyQueued_TakesItsTranslation")]
    public void RunFrame_AWearableMadeInARevalidatedCorpsesFrame_TakesTheModelItsEventOrderLeaves(bool gearFirst, string bombs)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Spy, string.Empty, disguised: true, disguiseClass: Soldier, gear: true, bombs: true, gearOnce: true,
            undisguisedLater: true, corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)],
            turnsLater: [(105, 0f)], gearRemadeAt: (105, gearFirst));
        using DemoHost host = Host(demo);

        Play(host);

        SceneRagdoll hosted = host.Corpses.All[^1];
        string expected = Gear([bombs, SyntheticPlayer.CorpseHat], [200, 199, 30, 31]);
        (hosted.GearRevalidated, Gear(hosted, VisionModels.PyroFlag)).ShouldBe((true, expected));
    }

    /// <summary>
    /// **A child's parent is resolved when the corpse is built** (round 6, item 2; `GetMoveParent` dereferences the handle
    /// then, <c>c_tf_player.cpp:10169-10251</c>): gear sent once, before its owner exists, so its handle resolved to nothing
    /// at its only update, hangs off him once he arrives, and his corpse wears and carries it.
    /// </summary>
    [Test]
    public void RunFrame_GearSentBeforeItsOwnerArrived_IsOnHisCorpse()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, gear: true, gearOnce: true, ownerLate: true, corpseLater: [(105, EntityUpdateType.Enter)]);
        using DemoHost host = Host(demo);

        Play(host);

        string expected = Gear([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpseHat], [200, 199, 30, 31]);
        Gear(host.Corpses.All.ShouldHaveSingleItem(), 0).ShouldBe(expected);
    }

    /// <summary>
    /// **Made, released and made again in one frame, listed in the order made** (round 6, item 4): a corpse made by the
    /// frame's first packet and replaced by a new serial in its second is released before its event runs
    /// (<c>c_baseentity.cpp:986</c>), a placeholder ending before it begins, and the second is built; both start at the
    /// frame's tick and slot, so only the order made tells them apart, and the placeholder comes first.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseMadeAndRemadeInOneFrame_ListsThePlaceholderFirst()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, corpseLater: [(104, EntityUpdateType.Delete)], madeTwiceAt: 105);
        using DemoHost host = Host(demo);

        Play(host);

        static string Listed(IEnumerable<SceneRagdoll> corpses) =>
            string.Join(",", corpses.Select(corpse => $"{corpse.Serial} {corpse.FirstTick}-{(corpse.LastTick == CorpseFeed.Open ? "open" : corpse.LastTick)}"));
        Listed(host.Corpses.All).ShouldBe("40 100-104,40 105-104,41 105-open");
    }

    /// <summary>
    /// **A released object takes its queued event with it** (round 5, item 7; `~C_BaseEntity`, <c>c_baseentity.cpp:986</c>):
    /// a corpse updated by the frame's first packet, then replaced in its slot by a new one with a new serial beside the
    /// dying spy, gives the new corpse a place after the spy's, so his `UpdateWearables` runs first and the gear is
    /// revalidated. Keeping the old object's place put the new corpse first. The control: without the first packet, the
    /// slot holds no place, and the answer is the same.
    /// </summary>
    /// <param name="touchedFirst">Whether the first corpse is updated by a packet before the frame's other entities.</param>
    [TestCase(true, TestName = "RunFrame_ACorpseRemadeInASlotQueuedEarlierInItsFrame_QueuesAfterTheSpy")]
    [TestCase(false, TestName = "RunFrame_ACorpseRemadeInASlotNotQueuedInItsFrame_QueuesAfterTheSpy")]
    public void RunFrame_ACorpseRemadeInItsSlot_QueuesWhereItIsMade(bool touchedFirst)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Spy, string.Empty, disguised: true, disguiseClass: Soldier, gear: true, undisguisedLater: true,
            turnsLater: [(105, 0f)], corpseRemadeAt: (105, touchedFirst));
        using DemoHost host = Host(demo);

        Play(host);

        SceneRagdoll hosted = host.Corpses.All[^1];
        (hosted.FirstTick, hosted.GearRevalidated).ShouldBe((105, true));
    }

    /// <summary>
    /// **A corpse in the recording's first full packet is born at playback start** (round 5, item 6): every command through
    /// the packet carrying the first full <c>PacketEntities</c> is read on frame 0, demo tick 0 (`EntityStateTable.ReadAt`,
    /// B880 review 13b, item 4), so its corpse's first tick is 0, not the packet's block tick of 100. The
    /// control: after an earlier full packet, the packet is read at its own tick, 100.
    /// </summary>
    /// <param name="asRecorded">Whether the corpse's packet is the first full one.</param>
    /// <param name="expected">The corpse's first tick.</param>
    [TestCase(true, 0, TestName = "RunFrame_ACorpseInTheFirstFullPacket_IsBornAtPlaybackStart")]
    [TestCase(false, 100, TestName = "RunFrame_ACorpseInALaterFullPacket_IsBornAtItsTick")]
    public void RunFrame_ACorpsesFirstTick_IsTheTickItsPacketIsRead(bool asRecorded, int expected)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, asRecorded: asRecorded);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().FirstTick.ShouldBe(expected);
    }

    /// <summary>
    /// **A player a full packet recreates is a new object** (round 5, item 4; B877): `m_bDisguised` starts false, so his
    /// first event's `UpdateWearables` sees no disguise end (<c>c_tf_player.cpp:4591-4597</c>), though the object before
    /// was disguised. The control is <see cref="RunFrame_ASpysDeath_RevalidatesHisGearWhenItEndsHisDisguise"/>, the same
    /// clearing by a delta, revalidated.
    /// </summary>
    [Test]
    public void RunFrame_ASpyRecreatedByAFullPacketBesideHisCorpse_DoesNotRevalidateHisGear()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Spy, string.Empty, disguised: true, disguiseClass: Soldier, gear: true, undisguisedLater: true,
            corpseLater: [(104, EntityUpdateType.Delete)], fullPacketAt: 105, corpseAfterFullPacket: true);
        using DemoHost host = Host(demo);

        PlayThroughTheFirstDelete(host);
        host.RunFrame(host.IntervalPerTick);

        SceneRagdoll hosted = host.Corpses.All[^1];
        (hosted.FirstTick, hosted.GearRevalidated).ShouldBe((105, false));
    }

    /// <summary>
    /// **A new schema is a new entity list** (`ReadDataTables`): a second <c>dem_datatables</c> leaves no corpse of the
    /// list before it. The control: without it, the corpse stays.
    /// </summary>
    [Test]
    public void RunFrame_ASecondDataTables_ResetsTheCorpses()
    {
        using DemoHost again = Host(SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, dataTablesAgain: true));
        using DemoHost once = Host(SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty));

        Play(again);
        Play(once);

        again.Corpses.All.ShouldBeEmpty();
        once.Corpses.All.ShouldHaveSingleItem("the control");
    }

    /// <summary>
    /// A dormant entity is not drawn, and one that comes back is the same <c>C_TFRagdoll</c>, not a new one; a deleted one
    /// is gone. The host closes the corpse at the <c>Leave</c>, opens it again at the <c>Enter</c> and closes it for good at
    /// the <c>Delete</c>, keeping it in the list (its place is its drawn index).
    /// </summary>
    [Test]
    public void RunFrame_ACorpseLeavingReturningAndDeleted_ClosesReopensAndCloses()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty,
            corpseLater: [(102, EntityUpdateType.Leave), (103, EntityUpdateType.Enter), (104, EntityUpdateType.Delete)]);
        using DemoHost host = Host(demo);

        List<string> seen = Play(host);

        seen.ShouldBe(["", "open", "102", "open", "104"]);
        host.Corpses.All[0].FirstTick.ShouldBe(100, "the return is the same corpse, not a new one");
    }

    /// <summary>
    /// A deleted corpse is gone, and a ragdoll made in its slot after, even with the same serial, is a new
    /// <c>C_TFRagdoll</c> built by its own <c>DATA_UPDATE_CREATED</c>: the first ends at its delete, whatever later happens
    /// at the index, and the second is born where it is made. Taking the second for the first come back ended the pair at
    /// the last delete (measured on <c>z1800</c>: a corpse the server removed at 3610 ran to 12670).
    /// </summary>
    [Test]
    public void RunFrame_ACorpseDeletedThenAnotherInItsSlot_EndsTheFirstAtItsDelete()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, EntityUpdateType.Delete)]);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.Select(corpse => (corpse.FirstTick, corpse.LastTick)).ShouldBe([(100, 104), (105, 106)]);
    }

    /// <summary>
    /// A snapshot carries the corpses (D283 group G's restore): a host resumed from a checkpoint taken after the corpse was
    /// made holds it, and playing on from there ends where a straight play ends.
    /// </summary>
    [Test]
    public void FromCheckpoint_AfterACorpse_HoldsItAndPlaysOnAlike()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, corpseLater: [(104, EntityUpdateType.Delete)]);
        using DemoHost host = Host(demo);
        while (host.Corpses.All.Count == 0)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        DemoHost checkpoint = host.Checkpoint();
        using DemoHost resumed = DemoHost.FromCheckpoint(checkpoint);

        resumed.Corpses.All.ShouldBe(host.Corpses.All);
        Play(host);
        resumed.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(CorpseFeed.Open, "a copy: the original playing on leaves it");
        Play(resumed);
        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(104, "the control: the delete closed it");
        resumed.Corpses.All.ShouldBe(host.Corpses.All);
    }

    /// <summary>
    /// A checkpoint of a resumed host resumes alike (D283 group G): the corpse list, the frame's queue and each player's
    /// held weapon and serial travel through two copies, so a corpse made after the second plays as a straight play does.
    /// </summary>
    [Test]
    public void FromCheckpoint_OfAResumedHost_PlaysOnAlike()
    {
        byte[] demo = SecondCorpse(EntityUpdateType.Delete);
        using DemoHost host = Host(demo);
        host.RunFrame(host.IntervalPerTick);

        using DemoHost once = DemoHost.FromCheckpoint(host.Checkpoint());
        using DemoHost twice = DemoHost.FromCheckpoint(once.Checkpoint());

        Play(host);
        Play(twice);
        host.Corpses.All.Select(corpse => (corpse.FirstTick, corpse.LastTick)).ShouldBe([(100, 104), (105, 106)], "the control");
        twice.Corpses.All.ShouldBe(host.Corpses.All);
    }
}
