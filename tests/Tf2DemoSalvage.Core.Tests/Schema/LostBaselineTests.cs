using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

using static Tf2DemoSalvage.Core.Tests.LostBaselineDemo;

namespace Tf2DemoSalvage.Core.Tests.Schema;

/// <summary>
/// The baseline made for a weapon's class a recording never wrote one for (B1320): the state of the first such entity, which was sent as equal to it.
/// </summary>
public sealed class LostBaselineTests
{
    [Test]
    public void Decode_AWeaponEqualToALostBaseline_IsTheStockOneOfWhoHasIt()
    {
        EntityDecoder decoder = Decoder();

        IReadOnlyList<DecodedEntity> read = Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass), Enter(decoder, Builder, BuilderClass));

        Dictionary<string, long> knife = State(decoder, read[1]), builder = State(decoder, read[2]);
        (decoder.LacksBuffer(read[1]), read[1].Properties.Count).ShouldBe((false, 0), "what was sent stays what was sent");
        (knife["m_hOwner"], knife["moveparent"], knife["m_hOuter"], knife["m_iTeamNum"]).ShouldBe((Handle(Player), Handle(Player), Handle(Knife), 3));

        // In his hand, and drawn; the other is carried, with `EF_NODRAW`.
        (knife["m_iState"], knife["m_fEffects"], builder["m_iState"], builder["m_fEffects"]).ShouldBe((2, 129, 1, 161));
        (knife["m_iItemDefinitionIndex"], builder["m_iItemDefinitionIndex"]).ShouldBe((4, 735), "a spy's builder is his sapper");

        // What every weapon has is the wrench's, which shares more with it than the axe; what is a weapon's own is not.
        knife["m_nRenderMode"].ShouldBe(5);
        (knife.ContainsKey("m_nModelIndex"), knife.ContainsKey("m_iClip1"), knife["m_hExtraWearable"]).ShouldBe((false, false, (1 << 21) - 1));
        (knife["m_nViewModelIndex"], builder["m_iObjectType"]).ShouldBe((0, 3));
    }

    /// <summary>A spy's watch is in his other hand (tf_weapon_invis.cpp:53).</summary>
    [Test]
    public void Decode_AWatchEqualToALostBaseline_IsInTheOtherHand()
    {
        EntityDecoder decoder = Decoder();

        Dictionary<string, long> watch = State(decoder, Decode(decoder, isDelta: false, Enter(decoder, Knife, WatchClass))[0]);
        (watch["m_nViewModelIndex"], watch["m_iItemDefinitionIndex"]).ShouldBe((1, 30));
    }

    /// <summary>One that says it is in his hand differs by that from the baseline, which was therefore of one that was not, and the other way round.</summary>
    [TestCase(2, 1, 161)]
    [TestCase(1, 2, 129)]
    public void Decode_AWeaponThatSaysItsState_IsOfABaselineInTheOther(int says, int state, int effects)
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass, ("m_iState", says)));

        Dictionary<string, long> later = State(decoder, Decode(decoder, isDelta: true, Enter(decoder, 50, KnifeClass))[0]);
        (later["m_iState"], later["m_fEffects"]).ShouldBe((state, effects));
    }

    /// <summary>Where two recordings stand in one file, a copy's one table is the first's, and so are the baselines put in it.</summary>
    [Test]
    public void MadeBaselines_OfTwoRecordings_AreTheFirsts()
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass));
        decoder.TablesReplaced();
        decoder.ClearBaselines();
        Give(decoder, PlayerClass, ("m_iTeamNum", 2));
        Give(decoder, WrenchClass, ("m_nRenderMode", 1));
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass), Enter(decoder, Builder, BuilderClass));

        decoder.MadeBaselines.Keys.ShouldBe([KnifeClass]);
        decoder.MadeBaselines[KnifeClass].ShouldContain(static property => property.Definition.Property.Name == "m_nRenderMode" && property.Value.AsInt == 5);
    }

    /// <summary>A later one is what it says, over the made one.</summary>
    [Test]
    public void Decode_ALaterWeaponOfTheClass_DiffersByWhatItSays()
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass));

        DecodedEntity later = Decode(decoder, isDelta: true, Enter(decoder, 50, KnifeClass, ("m_iItemDefinitionIndex", 225)))[0];

        Dictionary<string, long> state = State(decoder, later);
        (state["m_iItemDefinitionIndex"], state["m_nRenderMode"]).ShouldBe((225, 5));
    }

    /// <summary>A real baseline that comes after all is the class's.</summary>
    [Test]
    public void Decode_ABaselineThatComesLater_ReplacesTheMadeOne()
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass));

        Give(decoder, KnifeClass, ("m_nRenderMode", 1));

        decoder.Baseline(KnifeClass).ShouldNotBeNull().Select(static property => property.Value.AsInt).ShouldBe([1L]);
    }

    /// <summary>No weapon has one made: it is refused, as before.</summary>
    [Test]
    public void Decode_WhatIsNoWeapon_StaysWithout()
    {
        EntityDecoder decoder = Decoder();

        decoder.LacksBuffer(Decode(decoder, isDelta: false, Enter(decoder, 60, FogClass))[0]).ShouldBeTrue();
    }

    /// <summary>One nobody has is nobody's.</summary>
    [Test]
    public void Decode_AWeaponOfNobody_HasNoOwner()
    {
        EntityDecoder decoder = Decoder();

        State(decoder, Decode(decoder, isDelta: false, Enter(decoder, Knife, KnifeClass))[0])["m_hOwner"].ShouldBe((1 << 21) - 1);
    }

    /// <summary>A fixed copy has the made ones in its string tables, so that a reader which makes none, as TF2, finds them; and a copy needs no other.</summary>
    [Test]
    public void WriteMended_ADemoWithLostBaselines_PutsThemInTheTables()
    {
        string folder = Directory.CreateTempSubdirectory("baselines").FullName;

        try
        {
            string lacking = Path.Combine(folder, "lacking.dem"), target = Path.Combine(folder, "fixed.dem");
            File.WriteAllBytes(lacking, Bytes());

            DemoMend mend = DemoFile.WriteMended(lacking, target).ShouldNotBeNull();

            (mend.Baselines, mend.Said).ShouldBe((2, "mended: the starting state of 2 kinds of weapon was not in it and was made anew"));
            File.ReadAllBytes(lacking).ShouldBe(Bytes());

            byte[] written = File.ReadAllBytes(target);
            BinaryPrimitives.ReadInt32LittleEndian(written.AsSpan(DemoHeader.SizeBytes - 4))
                .ShouldBe(BinaryPrimitives.ReadInt32LittleEndian(Bytes().AsSpan(DemoHeader.SizeBytes - 4)) + written.Length - Bytes().Length);
            DemoCommand tables = DemoCommandReader.Read(written.AsMemory(DemoHeader.SizeBytes)).Single(static command => command.Type == DemoCommandType.StringTables);
            IReadOnlyList<DemoStringTable> read = DemoStringTables.Read(tables.Payload.Span);
            read.Select(static table => table.Name).ShouldBe(["before", "instancebaseline", "behind"]);
            read[1].Entries.Select(static entry => entry.Text).ShouldBe(["0", "1", "2", "3"]);
            read[2].Entries[0].UserData.ShouldBe([7, 8]);

            // The knife's, as it was made for playing.
            EntityDecoder playing = Decoder(), given = Decoder();
            Decode(playing, isDelta: false, Spy(playing), Enter(playing, Knife, KnifeClass), Enter(playing, Builder, BuilderClass));
            BaselineBuilder.Apply(read[1].Entries, given);
            Values(given.Baseline(KnifeClass)).ShouldBe(Values(playing.Baseline(KnifeClass)));

            DemoFile.WriteMended(target, Path.Combine(folder, "again.dem")).ShouldBeNull();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        static (int, long)[] Values(IReadOnlyList<DecodedProperty>? properties) =>
            [.. properties.ShouldNotBeNull().Select(static property => (property.Index, property.Value.AsInt))];
    }

    private static Dictionary<string, long> State(EntityDecoder decoder, DecodedEntity entity) =>
        decoder.EffectiveProperties(entity).ToDictionary(static property => property.Definition.Property.Name, static property => property.Value.AsInt);

    private static IReadOnlyList<DecodedEntity> Decode(EntityDecoder decoder, bool isDelta, params DecodedEntity[] entities)
    {
        byte[] body = decoder.EncodeEntities(entities, [], isDelta, 0, out int bits);

        return decoder.Decode(body, new PacketEntitiesMessage(64, isDelta, isDelta ? 1 : null, false, entities.Length, bits, false, body), bits);
    }
}
