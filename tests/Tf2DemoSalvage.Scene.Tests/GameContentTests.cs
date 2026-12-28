using System;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Opening the installed game once, and what a viewer does when there is not one.
/// </summary>
/// <remarks>
/// **This was scattered through <c>MainForm.ReadMap</c>'s "first map only" branch** — the archives,
/// the FGD palette, the class models, the weapon schema and the sound reader, all opened inline the
/// first time a map was read (B188, D90). None of it is per-map and none of it is window work; it is
/// what the INSTALL provides, opened once and asked many times.
///
/// **Every case here runs without TF2**, which is the point: the viewer is meant to open a demo on a
/// machine that has never had the game, and every one of these degrades to "cannot say" rather than
/// throwing. That path had no test at all, and it is the one a fresh clone takes.
/// </remarks>
public sealed class GameContentTests
{
    [Test]
    public void Open_WithNoGameFolder_SucceedsAndSaysWhatIsMissing()
    {
        // **A viewer with no TF2 still opens demos**, draws the map outline, and reports what it
        // could not find. Refusing here would refuse exactly the salvage cases this project exists
        // for.
        RecordingLoggerFactory loggers = new();

        GameContent install = GameContent.Open(folder: null, loggers);

        install.Archives.IsEmpty.ShouldBeTrue();
        install.EntityClasses.ShouldBeNull();
        install.Classes.ShouldBeNull();
    }

    [Test]
    public void Open_WithNoGameFolder_StillAnswersEveryQuestionRatherThanThrowing()
    {
        // **The null-object half.** Callers ask these on every map read and every frame; a null here
        // is the shape that hid three missed wirings in one day (B193), so the install answers
        // instead of handing back nulls to be checked.
        GameContent install = GameContent.Open(folder: null, new RecordingLoggerFactory());

        Should.NotThrow(() => install.Weapons.For(default));
        Should.NotThrow(() => install.ModelPaths().ToList());
    }

    [Test]
    public void Open_WithAFolderThatHasNoBin_ReportsThePaletteIsAbsentRatherThanFailing()
    {
        // **The FGDs are EDITOR data**, so a dedicated-server or content-only copy has none. Losing
        // them costs one colour in one diagnostic view, which must not interrupt opening a demo —
        // but it is said out loud, because "entities draw as brushwork" is otherwise indistinguishable
        // from the colouring being broken.
        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "tf");
        RecordingLoggerFactory loggers = new();

        GameContent install = GameContent.Open(folder, loggers);

        install.EntityClasses.ShouldBeNull();
        loggers.Recorder.Count("entities draw as brushwork").ShouldBe(1);
    }

    /// <summary>An FGD past its limit is one that cannot be read, which is said (B1046).</summary>
    [Test]
    public void Open_AnFgdPastTheLimit_IsPassedOver()
    {
        string install = Directory.CreateTempSubdirectory("tf2ds-fgd-").FullName;
        string folder = Directory.CreateDirectory(Path.Combine(install, "tf")).FullName;
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(install, "bin")).FullName, "tf.fgd");

        try
        {
            File.WriteAllText(file, "@PointClass color(1 2 3) = info_x : \"x\" [ ]\n");
            GameContent.Open(folder, new RecordingLoggerFactory()).EntityClasses.ShouldNotBeNull("the control");

            using (FileStream grown = File.OpenWrite(file))
            {
                grown.SetLength(FileLimits.Text + 1L);
            }

            RecordingLoggerFactory loggers = new();
            GameContent.Open(folder, loggers).EntityClasses.ShouldBeNull();
            loggers.Recorder.Count("reading " + file).ShouldBe(1);
        }
        finally
        {
            Directory.Delete(install, recursive: true);
        }
    }

    /// <remarks>
    /// **The model facts the build reads name a weapon's item model from the install's own schema** (B873): the decode asks
    /// <c>ModelFacts</c> which model a TF weapon's client sets, and only the item schema knows. A loose `items_game.txt` in a
    /// folder with no `gameinfo.txt` is what the search path reads then. The control is the same question of a folder with
    /// no schema, which names nothing.
    /// </remarks>
    /// <param name="withSchema">Whether the folder carries an item schema.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ModelFacts_AWeaponOfAKnownItem_NamesTheItemsWorldModel(bool withSchema)
    {
        const string world = "models/weapons/c_models/c_slapping_glove/w_slapping_glove.mdl";
        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "tf");
        Directory.CreateDirectory(Path.Combine(folder, "scripts", "items"));

        try
        {
            if (withSchema)
            {
                File.WriteAllText(
                    Path.Combine(folder, "scripts", "items", "items_game.txt"),
                    $$"""
                    "items_game" { "items" { "1181" { "item_class" "tf_weapon_slap" "model_world" "{{world}}" } } }
                    """);
            }

            GameContent install = GameContent.Open(folder, new RecordingLoggerFactory());

            install.ModelFacts.WeaponWorldModel(new Tf2DemoSalvage.Core.Scene.WeaponModelQuestion("CTFSlap", 1181, null, 7, 2, null, _ => null, 0))
                .ShouldBe(withSchema ? new Tf2DemoSalvage.Core.Scene.WeaponModelAnswer(world, FromScript: false) : null);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }

    /// <remarks>
    /// **Today's TF2 has the model read for each weapon it took out, whole** (B1041): a rename by Valve would bring the ERROR sign back. And the two that held their
    /// weapon in hands of their own are the pyro's and the sniper's hands to the first-person scene. The control: a name that has no stand-in is not there.
    /// </remarks>
    [Test]
    public void Open_OfTheInstall_HasEachWeaponTf2TookOut()
    {
        GameContent install = GameContent.Open(GameInstall.Require(), new RecordingLoggerFactory());
        string[] gone =
        [
            "models/weapons/v_models/v_flamethrower_pyro", "models/weapons/v_models/v_machete_sniper", "models/weapons/w_models/w_flamethrower",
            "models/weapons/w_models/w_machete", "models/weapons/w_models/w_bottle_broken", "models/weapons/w_models/w_never_was",
        ];

        gone.Where(name => ((string[])[".mdl", ".vvd", ".dx90.vtx"]).All(part => install.Archives.Read(name + part) is not null)).ShouldBe(gone[..5]);

        install.Weapons.HandsFor(gone[0] + ".mdl", install.Classes!.Hands(7)).ShouldBe(gone[0] + ".mdl");
        install.Weapons.HandsFor(gone[1] + ".mdl", install.Classes.Hands(2)).ShouldBe(gone[1] + ".mdl");
    }

    /// <remarks>
    /// **The recorder's own move is found by the name his TF2 had for it, and by today's** (B1041): a demo of 2008 sends no item, so his client asks for
    /// `ACT_VM_PRIMARYATTACK`; one of 2009 sends the item, which today's list holds in the hands, so it is `ACT_PRIMARY_VM_PRIMARYATTACK`. The control: the
    /// same model in a demo of today's has only the second.
    /// </remarks>
    [Test]
    public void FactsOf_AWeaponReadAsTheHands_AnswersToTheOldActivityAndTodays()
    {
        const string Flamethrower = "models/weapons/v_models/v_flamethrower_pyro.mdl", Machete = "models/weapons/v_models/v_machete_sniper.mdl";
        GameContent install = GameContent.Open(GameInstall.Require(), new RecordingLoggerFactory());
        CarriedItems demo = new() { NetworkProtocol = 14 };
        demo.ServerClasses.Add("CTFPlayer");
        StudioModelFacts then = install.ModelFacts.NumberedAs(SequenceEras.Shipped.OrderOf(demo));

        int Asked(StudioModelFacts facts, string model, string activity, ulong roll = 0) =>
            facts.FactsOf(model).ShouldNotBeNull().SelectWeightedSequence.ShouldNotBeNull()(activity, -1, roll);

        Asked(then, Flamethrower, "ACT_VM_IDLE").ShouldBe(0);
        Asked(then, Flamethrower, "ACT_VM_PRIMARYATTACK").ShouldBe(1);
        Asked(then, Flamethrower, "ACT_PRIMARY_VM_PRIMARYATTACK").ShouldBe(1);
        Asked(then, Flamethrower, "ACT_VM_DRAW").ShouldBe(2);
        Asked(then, Flamethrower, "ACT_VM_SECONDARYATTACK").ShouldBe(3);
        Asked(then, Machete, "ACT_VM_DRAW").ShouldBe(2);

        // Whatever is rolled: the machete's two swings, and the flamethrower's own idle, never the Dragon's Fury's, which is of the same activity today.
        int[] Rolled(string model, string activity) =>
        [
            .. Enumerable.Range(0, (int)then.FactsOf(model).ShouldNotBeNull().ActivityTotalWeight.ShouldNotBeNull()(activity))
                .Select(roll => Asked(then, model, activity, (ulong)roll)).Distinct().Order(),
        ];

        Rolled(Machete, "ACT_VM_HITCENTER").ShouldBe([3, 4]);
        Rolled(Flamethrower, "ACT_VM_IDLE").ShouldBe([0]);

        Asked(install.ModelFacts, Flamethrower, "ACT_VM_PRIMARYATTACK").ShouldBe(-1);
    }

    /// <remarks>
    /// The old folder's file is what the level's readers get, and a hat it has is drawn as the demo names it rather than as today's
    /// (D303). Named by the folder above `tf`, as a config may. The control: no old folder, no file.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Open_WithAnOldGameFolder_ReadsAModelTodayLacks(bool with)
    {
        const string gone = "models/player/items/gone.mdl";
        string root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        string today = Path.Combine(root, "today", "tf"), old = Path.Combine(root, "old");
        Directory.CreateDirectory(today);
        Directory.CreateDirectory(Path.Combine(old, "tf", "models", "player", "items"));

        try
        {
            File.WriteAllText(Path.Combine(old, "tf", gone), "IDST");

            GameContent install = GameContent.Open(today, new RecordingLoggerFactory(), with ? old : null);

            (install.Archives.Read(gone) is not null).ShouldBe(with);
            install.Weapons.Has(gone).ShouldBe(with);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <remarks>
    /// **A level's model facts read the map's pakfile first** (B873 part 2): the engine has the level's pakfile mounted
    /// before the first entity packet, so a model only the map packs has its facts at the update that sets it. The control
    /// is the same install with no map, the decode's answer before this fix, which has none.
    /// </remarks>
    /// <param name="withMap">Whether the level's map is handed over.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ModelFactsAt_AModelOnlyTheMapPacks_HasFactsOnlyWithTheMap(bool withMap)
    {
        const string packed = "models/custom/only_in_the_map.mdl";
        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "tf");
        string map = Path.Combine(Path.GetDirectoryName(folder)!, "pl_custom.bsp");
        Directory.CreateDirectory(folder);

        try
        {
            File.WriteAllBytes(map, MapPacking(packed, StudioHeader()));
            GameContent install = GameContent.Open(folder, new RecordingLoggerFactory());

            Content.Assets.StudioModelFacts level = install.ModelFactsAt(
                withMap ? map : null, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

            (level.FactsOf(packed) is not null).ShouldBe(withMap);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }

    /// <remarks>
    /// **A map that cannot be listed is the install alone, said once** (B873 review 2, item 10): a file that is no BSP
    /// throws `InvalidDataException` from the header, which the listing catches and reports; the facts handed back are the
    /// install's own. A map whose directory does not fit is reported as listed in part. The control is a readable map,
    /// which reports nothing.
    /// </remarks>
    [Test]
    public void ModelFactsAt_AnUnreadableOrPartlyListedMap_IsReportedAndFallsBack()
    {
        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "tf");
        string root = Path.GetDirectoryName(folder)!;
        string notAMap = Path.Combine(root, "not_a_map.bsp");
        string partly = Path.Combine(root, "partly.bsp");
        string good = Path.Combine(root, "good.bsp");
        Directory.CreateDirectory(folder);

        try
        {
            File.WriteAllText(notAMap, "this is not a BSP at all, though it is long enough to be read as one");
            byte[] partlyBytes = MapPacking("models/a.mdl", StudioHeader());
            // The end record's entry count, two bytes past the 22-byte record's tenth: one entry claimed as three.
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(partlyBytes.AsSpan(partlyBytes.Length - 22 + 10), 3);
            File.WriteAllBytes(partly, partlyBytes);
            File.WriteAllBytes(good, MapPacking("models/a.mdl", StudioHeader()));
            GameContent install = GameContent.Open(folder, new RecordingLoggerFactory());
            RecordingLogger log = new();

            install.ModelFactsAt(notAMap, log).ShouldBeSameAs(install.ModelFacts);
            log.Count("could not be listed").ShouldBe(1);

            install.ModelFactsAt(partly, log).FactsOf("models/a.mdl").ShouldNotBeNull("the entry that is there is read");
            log.Count("listed only in part").ShouldBe(1);

            log.Clear();
            _ = install.ModelFactsAt(good, log);
            log.Lines.ShouldBeEmpty("the control");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <remarks>
    /// **An entry the pakfile lists but cannot read falls back to the install, said** (B873 review 2, item 10): a local file
    /// header that is not one throws `InvalidDataException` from `ReadFile`, inside the facts' reader, where the outer
    /// listing's catch cannot reach — so the reader catches the same failures. The control is the same entry intact.
    /// </remarks>
    /// <param name="corrupt">Whether the entry's local header is overwritten.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ModelFactsAt_AnEntryThatCannotBeRead_FallsBackToTheInstallAndSaysSo(bool corrupt)
    {
        const string packed = "models/custom/broken.mdl";
        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "tf");
        string map = Path.Combine(Path.GetDirectoryName(folder)!, "pl_broken.bsp");
        Directory.CreateDirectory(folder);

        try
        {
            byte[] bytes = MapPacking(packed, StudioHeader());

            if (corrupt)
            {
                // The first entry's local file header starts the zip, right after the BSP header: break its signature.
                bytes[8 + (64 * 16) + 4] = 0;
            }

            File.WriteAllBytes(map, bytes);
            GameContent install = GameContent.Open(folder, new RecordingLoggerFactory());
            RecordingLogger log = new();

            Tf2DemoSalvage.Core.Scene.ModelFacts? facts = Should.NotThrow(() => install.ModelFactsAt(map, log).FactsOf(packed));

            (facts is null).ShouldBe(corrupt, "the install has no such model, so the fallback answers none");
            log.Count("could not be read from").ShouldBe(corrupt ? 1 : 0);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }

    /// <summary>A 512-byte studio header with no pose parameters: `IDST`, version 48.</summary>
    private static byte[] StudioHeader()
    {
        byte[] file = new byte[512];
        "IDST"u8.CopyTo(file);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 48);

        return file;
    }

    /// <summary>A version-20 BSP whose pakfile, lump 40, stores one file.</summary>
    private static byte[] MapPacking(string path, byte[] content)
    {
        using MemoryStream zip = new();

        using (System.IO.Compression.ZipArchive archive = new(zip, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using Stream entry = archive.CreateEntry(path, System.IO.Compression.CompressionLevel.NoCompression).Open();
            entry.Write(content);
        }

        const int header = 8 + (64 * 16) + 4;
        byte[] file = new byte[header + zip.Length];

        "VBSP"u8.CopyTo(file);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 20);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8 + (40 * 16)), header);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8 + (40 * 16) + 4), (int)zip.Length);
        zip.ToArray().CopyTo(file, header);

        return file;
    }

    [Test]
    public void Open_WithNoLoggers_Refuses()
    {
        // Everything this reports is reported rather than returned, so a null sink is a caller
        // mistake rather than a quiet mode.
        Should.Throw<ArgumentNullException>(() => GameContent.Open(folder: null, loggers: null!));
    }
}
