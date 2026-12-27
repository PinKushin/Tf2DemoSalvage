using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `ClientEffectsThink` (B1073): when each weapon that has one gives off its idle effect, where, and in which colors (`tf_weapon_raygun.cpp:153-208`,
/// `tf_weapon_particle_cannon.cpp:383-425`, `tf_weapon_flaregun.cpp:287-330`, `tf_weapon_flamethrower.cpp:2650-2684`).
/// </summary>
/// <remarks>The dice are ours, so a time is held to its range: `rand() % 5` is a whole number of seconds from 0 to 4.</remarks>
public sealed class ClientWeaponSparksConformanceTests
{
    private const int Local = 1, Other = 2, Weapon = 10, Second = 64;

    /// <summary>An idle weapon's effect comes within 4 seconds of being drawn, then again 2 to 6 whole seconds after each.</summary>
    [TestCase("CTFRaygun", "drg_bison_idle")]
    [TestCase("CTFDRGPomson", "drg_pomson_idle")]
    [TestCase("CTFParticleCannon", "drg_cow_idle")]
    public void Think_AWeaponHeldForAMinute_SparksEveryTwoToSixSeconds(string className, string system)
    {
        Client client = new(className);
        int[] at = client.Run(60 * Second);

        at[0].ShouldBeInRange(0, 4 * Second);
        at.Zip(at.Skip(1), static (one, next) => next - one).ShouldAllBe(static gap => gap % Second == 0 && gap >= 2 * Second && gap <= 6 * Second);
        at.Zip(at.Skip(1), static (one, next) => next - one).Distinct().Count().ShouldBeGreaterThan(1, "the control: the dice fall");
        client.Systems.Distinct().ShouldBe([system]);
    }

    /// <summary>The Cow Mangler's comes out at one of its four mounts and in its team's color; the others' at the muzzle.</summary>
    [Test]
    public void Think_TheCowMangler_SparksAtItsFourMountsAndNotWhileHeTaunts()
    {
        Client client = new("CTFParticleCannon", SceneTeams.Blu);
        _ = client.Run(300 * Second);

        client.InWorld.Distinct().Order().ShouldBe(["crit_frontspark1", "crit_frontspark2", "crit_frontspark3", "crit_frontspark4"]);
        client.Systems.Distinct().ShouldBe(["drg_cow_idle_blue"]);
        client.Owner.Conditions = new PlayerConditions(1 << PlayerConditions.Taunting, 0, 0, 0, 0);

        client.Run(60 * Second).ShouldBeEmpty();
    }

    /// <summary>`GetParticleColor( 1 )` and `( 2 )` on control points 9 and 10, on both the models it is made on.</summary>
    [TestCase(SceneTeams.Red, 0.72f, 0.5f)]
    [TestCase(SceneTeams.Blu, 0.345f, 0.145f)]
    public void Think_ASpark_IsInItsHoldersTwoColors(int team, float one, float two)
    {
        Client client = new("CTFRaygun", team);
        _ = client.Run(5 * Second);

        client.List.Particles.Created.Select(static made => (made.AttachmentName ?? made.OnViewModel?.Attachment, made.CustomColours, made.ColourOne.X, made.ColourTwo.X))
            .Distinct().ShouldBe([("muzzle", true, one, two)]);
    }

    /// <summary>Another player's gives off nothing, nor does one put away; drawn again, it starts again.</summary>
    [Test]
    public void Think_AnothersOrOnePutAway_GivesOffNothing()
    {
        new Client("CTFRaygun", owner: Other).Run(60 * Second).ShouldBeEmpty();
        Client client = new("CTFRaygun");
        client.Run(10 * Second).ShouldNotBeEmpty("the control");

        client.Gun.Weapon.State = 1;
        client.Run(60 * Second).ShouldBeEmpty();

        client.Gun.Weapon.State = 2;
        client.Run(5 * Second).ShouldNotBeEmpty();
    }

    /// <summary>
    /// The Manmelter, `set_weapon_mode` 2: every quarter of a second once it can fire again, two effects, and its hum the first time since it was
    /// drawn or fired. Any other flare gun nothing.
    /// </summary>
    [Test]
    public void Think_TheManmelter_GlowsWhenItCanFireAndHumsOnceAShot()
    {
        Client client = new("CTFFlareGun_Revenge", hooked: "set_weapon_mode", answer: 2f);
        client.Gun.Weapon.NextPrimaryAttack = (Client.Start + Second) / (float)Second;

        client.Run(Second - 1).ShouldBeEmpty("it cannot fire yet");
        // Drawn on tick 1001, so its thinks are 1017, 1033, 1049 and 1065, and this run begins on 1064.
        client.Run(Second).ShouldBe([1, 17, 33, 49]);
        client.Systems.Distinct().ShouldBe(["drg_bison_idle", "drg_manmelter_idle"]);
        client.Heard.ShouldBe(["Weapon_SniperRailgun.NonScoped"]);

        client.Gun.Weapon.State = 1;
        _ = client.Run(1);
        client.Gun.Weapon.State = 2;
        _ = client.Run(Second);
        client.Heard.Count().ShouldBe(2);

        // A shot clears `m_bReadyToFire` (`:139-141`), and it is ready again a second on.
        client.Gun.Weapon.LastFireTime = client.Owner.TickBase / (float)Second;
        client.Gun.Weapon.NextPrimaryAttack = client.Gun.Weapon.LastFireTime + 1f;
        client.Run(Second - 1).ShouldBeEmpty();
        client.Heard.Count().ShouldBe(2);
        _ = client.Run(Second);
        client.Heard.Count().ShouldBe(3);

        new Client("CTFFlareGun", hooked: "set_weapon_mode", answer: 1f).Run(10 * Second).ShouldBeEmpty();
    }

    /// <summary>A trigger held with his eyes under water clears `m_bReadyToFire` at each command and fires nothing (`:125-141`), so it hums at every think.</summary>
    [Test]
    public void AttackedUnderWater_AHeldTrigger_HumsAtEveryThink()
    {
        Client client = new("CTFFlareGun_Revenge", hooked: "set_weapon_mode", answer: 2f);
        _ = client.Run(Second);
        client.Heard.Count().ShouldBe(1, "the control: it hums once by itself");

        for (int tick = 0; tick < Second; tick++)
        {
            client.Gun.Sparks!.AttackedUnderWater();
            _ = client.Run(1);
        }

        client.Heard.Count().ShouldBe(5);
    }

    /// <summary>A frame that holds five commands thinks on the ticks five frames of one do, and as often (D270).</summary>
    [TestCase("CTFRaygun", null, 0f)]
    [TestCase("CTFFlareGun_Revenge", "set_weapon_mode", 2f)]
    [TestCase("CTFFlameThrower", "set_buff_type", 5f)]
    public void Think_FramesOfFiveCommands_SparkWhenFramesOfOneDo(string className, string? hooked, float answer)
    {
        Client ones = new(className, hooked: hooked, answer: answer);
        Client fives = new(className, hooked: hooked, answer: answer);
        ones.Owner.RageMeter = fives.Owner.RageMeter = 90f;
        _ = ones.Run(1);
        _ = fives.Run(1);

        int[] single = ones.Run(60 * Second);
        int[] several = fives.Run(60 * Second, commands: 5);

        single.Length.ShouldBeGreaterThan(5, "the control");
        several.ShouldBe([.. single.Select(static tick => tick / 5).Distinct()]);
        fives.List.Particles.Created.Count.ShouldBe(ones.List.Particles.Created.Count);
    }

    /// <summary>The Phlogistinator, `set_buff_type`: nothing with no rage, more often the more he has, and at the full ten times a second.</summary>
    [Test]
    public void Think_ThePhlogistinator_SparksByItsRage()
    {
        Client client = new("CTFFlameThrower", hooked: "set_buff_type", answer: 5f);
        client.Run(60 * Second).ShouldBeEmpty("no rage");

        client.Owner.RageMeter = 50f;
        _ = client.Run(6 * Second);
        int[] half = client.Run(60 * Second);
        half.Zip(half.Skip(1), static (one, next) => next - one).ShouldAllBe(static gap => gap >= 38 && gap <= 167);

        client.Owner.RageMeter = 100f;
        _ = client.Run(6 * Second);
        int[] full = client.Run(Second);
        full.Zip(full.Skip(1), static (one, next) => next - one).Distinct().ShouldBe([6]);

        Client plain = new("CTFFlameThrower");
        plain.Owner.RageMeter = 100f;
        plain.Run(60 * Second).ShouldBeEmpty("a flamethrower with no buff");
    }

    /// <summary>
    /// `CTFFlameThrower::CalculateHalloweenSpell` (`:2133-2142`) as `recalculate_holidays` is heard: the holiday and the item's own spell, both
    /// (B1033). Another player's burns green from there.
    /// </summary>
    [TestCase(true, "halloween_green_flames", true, "flamethrower_halloween_new_flame")]
    [TestCase(false, "halloween_green_flames", false, "new_flame")]
    [TestCase(true, null, false, "new_flame")]
    public void RecalculateHolidays_AnothersSpell_IsTheHolidaysAndHisItems(bool holiday, string? hooked, bool green, string flame)
    {
        Client client = new("CTFFlameThrower", owner: Other, hooked: hooked, holiday: holiday);
        ClientFlamethrower.FlameName(client.List, client.Gun).ShouldBe("new_flame", "the control: before the event");

        client.List.RecalculateHolidays();

        client.Gun.HalloweenFlame.ShouldBe(green);
        ClientFlamethrower.FlameName(client.List, client.Gun).ShouldBe(flame);
    }

    /// <summary>A weapon in somebody's hands, 64 ticks to the second.</summary>
    private sealed class Client
    {
        /// <summary>`m_nTickBase` before the first run.</summary>
        public const int Start = 1000;

        public Client(
            string className, int team = SceneTeams.Red, int owner = Local, string? hooked = null, float answer = 1f, bool holiday = false)
        {
            List = new ClientEntityList(static _ => false)
            {
                LocalPlayer = Local,
                IntervalPerTick = 1f / Second,
                GameRules = new GameRulesState(0, 0, false, Exists: true),
                ConVars = new Core.Net.ServerConVars(),
                Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()) { Hooked = hooked, Answer = answer, Halloween = holiday },
            };

            foreach (int player in (int[])[Local, Other])
            {
                ClientEntity made = List.Create(player);
                made.IsPlayer = true;
                made.Team = team;
                made.TickBase = Start;
            }

            Owner = List.Get(owner)!;
            Gun = List.Create(Weapon);
            Gun.IsTfWeapon = true;
            Gun.Team = team;
            Gun.WeaponOwner = owner;
            Gun.Weapon.State = 2;
            Gun.Sparks = ClientWeaponSparks.For(className);
            Gun.Flamethrower = className == "CTFFlameThrower" ? new ClientFlamethrower() : null;
        }

        public ClientEntityList List { get; }

        public ClientEntity Owner { get; }

        public ClientEntity Gun { get; }

        public IEnumerable<string?> Systems => List.Particles.Created.Select(static made => made.System);

        public IEnumerable<string?> InWorld => List.Particles.Created.Select(static made => made.AttachmentName).Where(static name => name is not null);

        public IEnumerable<string?> Heard => List.OwnSounds.Select(static sound => sound.Script);

        /// <summary>Runs ticks, so many to a frame, and says in which of the frames, counted from 0, something was made.</summary>
        public int[] Run(int ticks, int commands = 1)
        {
            List<int> made = [];

            for (int tick = 0; tick < ticks / commands; tick++)
            {
                int before = List.Particles.Created.Count;
                Owner.TickBase += commands;
                List.PerformThinkFunctions(Owner.TickBase * List.IntervalPerTick);

                if (List.Particles.Created.Count > before)
                {
                    made.Add(tick);
                }
            }

            return [.. made];
        }
    }
}
