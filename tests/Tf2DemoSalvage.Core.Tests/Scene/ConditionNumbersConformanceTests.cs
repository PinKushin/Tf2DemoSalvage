using System;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The conditions' numbers of demos before July 2010, by how wide their field was, and the observer modes' of those before Pass Time (B1301).</summary>
/// <remarks>
/// The rows are the cases of `OnConditionAdded` in the clients of October 2007, March 2008, July 2009 and July 2010, and for the years between what rises with
/// `m_nNumHealers` in demos of the time.
/// </remarks>
public sealed class ConditionNumbersConformanceTests
{
    private const int Healed = 21, Burning = 22, Overhealed = 23, Jarate = 24, Bleeding = 25;

    /// <summary>Healed, burning, overhealed, jarate and bleeding as each width had them; -1 for one that was not yet.</summary>
    [TestCase(12, 10, 11, -1, -1, -1)]
    [TestCase(13, 11, 12, -1, -1, -1)]
    [TestCase(15, 13, 14, -1, -1, -1)]
    [TestCase(20, 16, 17, 18, 19, -1)]
    [TestCase(23, 19, 20, 21, 22, -1)]
    [TestCase(25, 20, 21, 22, 23, 24)]
    [TestCase(26, 21, 22, 23, 24, 25)]
    [TestCase(32, 21, 22, 23, 24, 25)]
    public void Now_AConditionOfItsTime_IsTodays(int width, int healed, int burning, int overhealed, int jarate, int bleeding)
    {
        int first = ConditionNumbers.HealedOf(Schema(width));

        foreach ((int recorded, int today) in new[] { (healed, Healed), (burning, Burning), (overhealed, Overhealed), (jarate, Jarate), (bleeding, Bleeding) })
        {
            if (recorded >= 0)
            {
                ConditionNumbers.Now(1 << recorded, first).ShouldBe(1 << today);
            }
        }

        // Those before the healed one stand where they stood, and two at once stay two.
        ConditionNumbers.Now((1 << healed) - 1, first).ShouldBe((1 << healed) - 1);
        ConditionNumbers.Now((1 << burning) | (1 << 5), first).ShouldBe((1 << Burning) | (1 << 5));
    }

    /// <summary>A schema without the field, such as another game's, and the widest number: nothing moves.</summary>
    [Test]
    public void Now_WithTodaysNumbers_IsWhatWasSent()
    {
        ConditionNumbers.HealedOf(new DemoSchema([], [])).ShouldBe(Healed);
        ConditionNumbers.Now(-1, Healed).ShouldBe(-1);
    }

    /// <summary>A player of a demo of 2008 whose bit 14 is set burns, and was not healed over his health or feigning.</summary>
    [TestCase(13, Burning)]
    [TestCase(Healed, 14)]
    public void Conditions_OfAPlayer_AreTodays(int healed, int condition)
    {
        EntityStateTable table = new(EntityBaselines.None) { HealedCondition = healed };
        table.Apply(new DecodedEntity(3, 4, 1, EntityUpdateType.Enter, [Sent("DT_TFPlayerShared", "m_nPlayerCond", 1 << 14)]));

        PlayerConditions now = table.All.ShouldHaveSingleItem().Conditions();

        now.ShouldBe(default(PlayerConditions).With(condition, true));
    }

    /// <summary>A played demo of autumn 2008 has him burn by bit 14, and one of a width nobody has seen is left as it was sent.</summary>
    [TestCase(15, Burning)]
    [TestCase(17, 14)]
    public void Play_APlayerWithBit14_HasTheConditionOfThatWidth(int width, int condition) =>
        PlayedDemo.Build(SyntheticPlayer.DemoOfConditionsByWidth(width, 0.015f, playerSlot: 32, sourceTv: true, (100, 1 << 14, 0)))
            .PlayersAt(100).ShouldHaveSingleItem().Conditions.ShouldBe(default(PlayerConditions).With(condition, true));

    /// <summary>`OBS_MODE_ROAMING` was 6 until Pass Time's point of interest took that (shareddefs.h:499); the modes before it did not move.</summary>
    [TestCase("CTFPlayer", 6, ObserverModes.Roaming)]
    [TestCase("CTFPlayer", 5, ObserverModes.Chase)]
    [TestCase("CTFPlayer CPasstimeBall", 6, ObserverModes.PointOfInterest)]
    [TestCase("CTFPlayer CPasstimeBall", 7, ObserverModes.Roaming)]
    public void ObserverMode_ByWhetherPassTimeWasThere_IsTodays(string classes, int sent, int expected)
    {
        ArgumentNullException.ThrowIfNull(classes);

        DemoSchema schema = new([], [.. Array.ConvertAll(classes.Split(' '), static name => new ServerClass(0, name, "DT_" + name))]);
        EntityStateTable table = new(EntityBaselines.None) { HasOldObserverModes = ObserverModes.AreOld(schema) };
        table.Apply(new DecodedEntity(3, 4, 1, EntityUpdateType.Enter, [Sent("DT_BasePlayer", "m_iObserverMode", sent)]));

        table.All.ShouldHaveSingleItem().ObserverMode().ShouldBe(expected);
    }

    private static DemoSchema Schema(int width) =>
        new([new SendTable("DT_TFPlayerShared", NeedsDecoder: true, [Field("m_nPlayerCond", width), Field("m_bJumping", 1)])], []);

    private static SendProperty Field(string name, int width) => new(SendPropType.Int, name, 0, string.Empty, 0f, 0f, width, 0);

    private static DecodedProperty Sent(string table, string name, int value) => new(0, new FlatProperty(Field(name, 32), table, null), PropertyValue.FromInt(value));
}
