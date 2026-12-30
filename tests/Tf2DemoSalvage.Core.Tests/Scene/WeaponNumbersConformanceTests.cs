using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The weapons' numbers of demos before July 2010, by the classes each schema had (B1300).</summary>
/// <remarks>
/// The rows are what `player_death` had as `weaponid` for each `weapon`, in `tf2_fm_ocuk` and `fdbs_24-11-08_1_2` (2008), `auto-20090715-1926-pl_badwater` and
/// `auto-20090715-2000-ctf_turbine`, `auto-20100527-211411-cp_granary` and `auto-20101109-2141-cp_badlands`; the names are today's list's
/// (`g_aWeaponNames`, tf_shareddefs.cpp:599), and the list of 2008 the one in that client.
/// </remarks>
public sealed class WeaponNumbersConformanceTests
{
    private const string Early = "CTFScatterGun";
    private const string Bat = " CTFBat_Wood CTFStunBall CTFProjectile_Jar";
    private const string War = Bat + " CTFSword";

    // bat, bottle, fire axe, club, knife, fists, shovel, wrench, bonesaw; shotguns of engineer, soldier, heavy, pyro; scattergun, sniper rifle, minigun, SMG,
    // syringe gun, rocket launcher, flamethrower, sticky, pistol, scout's pistol, revolver, pipe, flare gun, huntsman.
    private static readonly int[] s_today = [1, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 22, 25, 35, 41, 42, 43, 53, 58, 61];

    /// <summary>Each number a demo of its time had is today's of the same weapon; -1 stands for one that time's demos do not show.</summary>
    [TestCase("", new[] { 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 24, 34, 37, 38, 39, 49, 54, -1 })]
    [TestCase(Bat, new[] { 1, 3, 4, 5, 8, -1, 10, 11, 12, 13, 14, -1, -1, 17, 18, 19, 20, 21, 23, 26, 36, 41, 42, 43, 53, 58, 61 })]
    [TestCase(War, new[] { 1, 3, 4, -1, 7, -1, 9, -1, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 22, 25, 35, -1, 41, 42, 52, -1, 60 })]
    [TestCase(War + " CTFProjectile_JarMilk", new[] { 1, 3, 4, -1, 7, -1, 9, -1, 11, 12, 13, -1, -1, 16, 17, 18, -1, 20, 22, 25, 35, -1, 42, 43, 53, -1, -1 })]
    public void Now_ANumberOfItsTime_IsTodaysOfThatWeapon(string classes, int[] recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);

        WeaponNumbers numbers = Of(Early + classes);

        recorded.Select((number, weapon) => number < 0 ? s_today[weapon] : numbers.Now(number)).ShouldBe(s_today);
        numbers.Now(0).ShouldBe(0, "none");
        numbers.Now(-1).ShouldBe(-1);
    }

    /// <summary>A demo with today's list is handed on untouched, and so is any of a later protocol.</summary>
    [TestCase(Early + War + " CTFProjectile_JarMilk", 15)]
    [TestCase(Early, 16)]
    public void Of_ADemoWithTodaysWeapons_IsTodays(string classes, int protocol)
    {
        ArgumentNullException.ThrowIfNull(classes);

        Of(classes, protocol).ShouldBeSameAs(WeaponNumbers.Todays);
    }

    /// <summary>What names a weapon by its number is told anew, an explosion or a volley and an event, and nothing else of them.</summary>
    [Test]
    public void Now_AnEffectAndAnEventOf2008_NameTheRocketLauncher()
    {
        WeaponNumbers numbers = Of(Early);
        DecodedTempEntity blast = new(7, 0.5f, [Sent("m_iWeaponID", 21), Sent("m_iMode", 21)]);

        DecodedTempEntity now = numbers.Now(blast);

        now.State.Select(static property => property.Value.AsInt).ShouldBe([22L, 21L]);
        (now.ClassId, now.DelaySeconds).ShouldBe((7, 0.5f));

        IReadOnlyDictionary<string, object?> death = numbers.Now(new Dictionary<string, object?> { ["weaponid"] = (short)21, ["userid"] = (short)21 });
        (death["weaponid"], death["userid"]).ShouldBe(((short)22, (short)21));
    }

    private static WeaponNumbers Of(string classes, int protocol = 15) =>
        WeaponNumbers.Of(new DemoSchema([], [.. classes.Split(' ').Select(static (name, id) => new ServerClass(id, name, "DT_" + name[1..]))]), protocol);

    private static DecodedProperty Sent(string name, int value) =>
        new(0, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_TETFExplosion", null), PropertyValue.FromInt(value));
}
