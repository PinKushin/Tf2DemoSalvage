using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A Halloween kart and what the client hangs on it (B1097); the engine is quoted in <see cref="HalloweenKart"/>.</summary>
public sealed class HalloweenKartConformanceTests
{
    private const int Player = 3, Kart = PlayerConditions.HalloweenKart, Cage = 88, Braking = 2, Driving = 1;

    /// <summary>`CreateKart`: skin 0 for RED and 1 for anyone else, on his bones, until the condition ends; the cage beside it.</summary>
    [TestCase(SceneTeams.Red, 0)]
    [TestCase(SceneTeams.Blu, 1)]
    public void DataChanged_TheKartsCondition_PutsHimInOneOfHisTeam(int team, int skin)
    {
        (ClientEntityList list, ClientEntity player, HalloweenKart kart) = Client(team);

        Change(100, [Kart], []);
        SceneProp car = Shown().ShouldHaveSingleItem();
        (car.EntityIndex, car.ModelPath, car.Pose.Skin, car.AttachedTo, car.BoneMerged, car.Follows, car.OwnedBy)
            .ShouldBe((HalloweenKart.KartOf(Player), HalloweenKart.Model, skin, Player, true, true, null));

        Change(110, [Kart, Cage], [Kart]);
        Shown().Select(static prop => prop.ModelPath).ShouldBe([HalloweenKart.Model, HalloweenKart.CageModel]);
        Shown().Select(static prop => prop.EntityIndex).Distinct().Count().ShouldBe(2);

        Change(120, [], [Kart, Cage]);
        Shown().ShouldBeEmpty();

        void Change(int tick, int[] now, int[] was)
        {
            list.FrameTick = tick;
            kart.DataChanged(list, player, Conditions(was), Conditions(now));
        }

        List<SceneProp> Shown()
        {
            List<SceneProp> props = [];
            kart.Fill(Player, props);
            return props;
        }
    }

    /// <summary>`VehicleThink`: dust at both wheels from 20 units a second, in his team's color, gone below it.</summary>
    [TestCase(SceneTeams.Red, "kart_dust_trail_red")]
    [TestCase(SceneTeams.Blu, "kart_dust_trail_blue")]
    public void Think_From20UnitsASecond_ThrowsDust(int team, string system)
    {
        (ClientEntityList list, ClientEntity player, HalloweenKart kart) = Client(team);
        PlayerConditions driving = Conditions([Kart]);
        kart.DataChanged(list, player, default, driving);

        kart.Think(list, player, driving, 19.9f);
        list.Particles.Created.ShouldBeEmpty();

        kart.Think(list, player, driving, 20f);
        kart.Think(list, player, driving, 500f);
        list.Particles.Created.Select(static effect => (effect.Entity, effect.System, effect.AttachmentName)).ShouldBe(
            [(HalloweenKart.KartOf(Player), system, "bumpercar_wheel_left"), (HalloweenKart.KartOf(Player), system, "bumpercar_wheel_right")]);

        list.FrameTick = 150;
        kart.Think(list, player, driving, 10f);
        list.Particles.CreatedStops.ShouldBe([150, 150]);
    }

    /// <summary>
    /// `UpdateKartState`: sparks while it brakes. `StopKartBrakeEffect` leaves both held, so a second braking has none until the dust's end has
    /// forgotten them.
    /// </summary>
    [Test]
    public void DataChanged_Braking_SparksOnceUntilTheDustHasEnded()
    {
        (ClientEntityList list, ClientEntity player, HalloweenKart kart) = Client(SceneTeams.Red);
        PlayerConditions driving = Conditions([Kart]);
        kart.DataChanged(list, player, default, driving);
        kart.Think(list, player, driving, 300f);

        State(Braking);
        Sparks().ShouldBe(["left_rear_wheel", "right_rear_wheel"]);
        State(Driving);
        list.Particles.CreatedStops.Count(static stop => stop is not null).ShouldBe(2);

        State(Braking);
        Sparks().Count.ShouldBe(2, "both effects are still held");

        kart.Think(list, player, driving, 0f);
        State(Driving);
        State(Braking);
        Sparks().Count.ShouldBe(4);

        void State(int state)
        {
            player.KartState = state;
            kart.DataChanged(list, player, driving, driving);
        }

        List<string?> Sparks() =>
            [.. list.Particles.Created.Where(static effect => effect.System == "kart_braking_sparks").Select(static effect => effect.AttachmentName)];
    }

    /// <summary>
    /// `OnDataChanged` asks about brake and damage before `m_Shared.OnDataChanged()` makes the kart (`c_tf_player.cpp:4460-4467`, `:4589`), and not at
    /// all in the update that makes him (`:4419`): a brake sent with the condition is spent on no kart, one he is made with waits for his next update.
    /// </summary>
    [TestCase(false, 0)]
    [TestCase(true, 2)]
    public void DataChanged_ABrakeSentWithTheKart_SparksOnlyWhenHeWasMadeWithIt(bool created, int sparks)
    {
        (ClientEntityList list, ClientEntity player, HalloweenKart kart) = Client(SceneTeams.Red);
        PlayerConditions driving = Conditions([Kart]);
        (player.KartState, player.DataChangeEventCreated) = (Braking, created);

        kart.DataChanged(list, player, default, driving);
        list.Particles.Created.ShouldBeEmpty();
        player.DataChangeEventCreated = false;
        kart.DataChanged(list, player, driving, driving);

        list.Particles.Created.Count.ShouldBe(sparks);
    }

    /// <summary>
    /// The whole of it from a recording: a driver at 300 units a second, his brake pressed from 120 and the kart gone from 150. No other test
    /// here would miss a call of the client's list or a property not read.
    /// </summary>
    [Test]
    public void RunFrame_ADriverInARecording_HasHisCarItsLoopAndItsDust()
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfAMedievalRecorder(
            static tick =>
            [
                ("m_nPlayerCondEx2", tick is >= 110 and < 150 ? 1 << (Kart - 64) : 0), ("m_flCurrentTauntMoveSpeed", 300),
                ("m_iKartState", tick >= 120 ? Braking : 0), ("m_iKartHealth", tick >= 130 ? 200 : 0),
            ],
            Enumerable.Range(100, 81));
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(0f, 0f, 66f),
            static _ => new ClientEntityList(static _ => false));

        At(105).ShouldBe((0, 0));
        At(140).ShouldBe((1, 1));
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        list.Particles.Created.Select(static effect => effect.System).ShouldBe(
            ["kart_dust_trail_red", "kart_dust_trail_red", "kart_braking_sparks", "kart_braking_sparks", "kartdamage_4"], ignoreOrder: true);
        At(170).ShouldBe((0, 0));

        (int Cars, int Loops) At(int tick)
        {
            while (!host.Stopped && host.PlaybackTick < tick)
            {
                host.RunFrame(host.IntervalPerTick);
            }

            List<SceneProp> props = [];
            host.Entities!.Get(1)!.Kart?.Fill(1, props);
            return (props.Count, host.Entities.WeaponSounds.Playing.Count(static patch => patch.Script == "BumperCar.GoLoop"));
        }
    }

    /// <summary>`UpdateKartEffects`: smoke past 150 of damage, 40 above him, made again at each change and gone with a new kart's 0.</summary>
    [Test]
    public void DataChanged_PastAHundredAndFiftyOfDamage_Smokes()
    {
        (ClientEntityList list, ClientEntity player, HalloweenKart kart) = Client(SceneTeams.Red);
        PlayerConditions driving = Conditions([Kart]);
        kart.DataChanged(list, player, default, driving);

        Health(150);
        list.Particles.Created.ShouldBeEmpty();
        Health(151);
        SceneEffectDispatch smoke = list.Particles.Created.ShouldHaveSingleItem();
        (smoke.Entity, smoke.System, smoke.Raised).ShouldBe((Player, "kartdamage_4", 40f));
        Health(0);
        list.Particles.CreatedStops.ShouldHaveSingleItem().ShouldNotBeNull();

        void Health(int health)
        {
            player.KartHealth = health;
            kart.DataChanged(list, player, driving, driving);
        }
    }

    /// <summary>
    /// `UpdateKartSounds`: the engine starts at a pitch of 1 and goes to 30 standing, 55 at 500 units a second and 80 at 1,000, a tenth of a
    /// second to each; it ends with the kart, or with him.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Think_InAKart_RunsItsEngineByTheSpeed(bool leaves)
    {
        (ClientEntityList list, ClientEntity player, HalloweenKart kart) = Client(SceneTeams.Red);
        PlayerConditions driving = Conditions([Kart]);
        kart.DataChanged(list, player, default, driving);

        kart.Think(list, player, driving, 0f);
        SoundPatch engine = list.WeaponSounds.Playing.ShouldHaveSingleItem();
        (engine.Weapon, engine.Script, engine.StartPitch, engine.StartVolume).ShouldBe((Player, "BumperCar.GoLoop", 1, 1f));

        list.WeaponSounds.Update(0f);
        list.WeaponSounds.Update(0.1f);
        engine.Pitch.ShouldBe(30);
        Settled(500f).ShouldBe(55);
        Settled(1500f).ShouldBe(80);
        Settled(-100f).ShouldBe(30);

        if (leaves)
        {
            kart.Removed(list, player);
        }
        else
        {
            kart.Think(list, player, default, 0f);
        }

        list.WeaponSounds.Playing.ShouldBeEmpty();

        int Settled(float speed)
        {
            kart.Think(list, player, driving, speed);
            engine.Update(1f);
            return engine.Pitch;
        }
    }

    /// <summary>What his own move played goes out as his own sound, and a wall's sparks fly a unit from him its way.</summary>
    [Test]
    public void Moved_ACommandWithABump_SoundsAndSparks()
    {
        (ClientEntityList list, ClientEntity player, _) = Client(SceneTeams.Red);

        HalloweenKart.Moved(list, player, new PredictedCommand(0, (10f, 20f, 30f)) { KartSounds = ["BumperCar.Bump"], KartImpact = new(9f, 20f, 30f) });

        OwnSound own = list.OwnSounds.ShouldHaveSingleItem();
        (own.Weapon, own.Script, own.FromWeapon).ShouldBe((Player, "BumperCar.Bump", false));
        SceneEffectDispatch sparks = list.Particles.Created.ShouldHaveSingleItem();
        (sparks.System, sparks.Entity).ShouldBe(("kart_impact_sparks", Player));

        HalloweenKart.Moved(list, player, new PredictedCommand(0, (10f, 20f, 30f)));
        list.OwnSounds.Count.ShouldBe(1);
    }

    private static (ClientEntityList List, ClientEntity Player, HalloweenKart Kart) Client(int team)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = 1, FrameTick = 100 };
        ClientEntity player = list.Create(Player);
        player.IsPlayer = true;
        player.Team = team;

        return (list, player, new HalloweenKart());
    }

    private static PlayerConditions Conditions(IEnumerable<int> conditions)
    {
        uint[] words = new uint[5];

        foreach (int condition in conditions)
        {
            words[condition / 32] |= 1u << (condition % 32);
        }

        return new PlayerConditions((int)words[0], (int)words[1], (int)words[2], (int)words[3], (int)words[4]);
    }
}
