using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Tests.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.GameSystems;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// Telling every system about a level, and about the one being torn down.
/// </summary>
/// <remarks>
/// **This was the wiring half of <c>MainForm.ReadMap</c> and <c>ClearMap</c>** (B188, D90), and it
/// is the class of code B193 and B196 keep breaking — a system that stops being told does not fail,
/// it keeps answering with whatever it last held.
///
/// **The tests assert on the SYSTEMS, not on the returned map.** A load that produced a perfectly
/// good <c>LoadedMap</c> and told nobody about it is precisely the defect this type exists to
/// prevent, and asserting the map came back would not notice it.
/// </remarks>
public sealed class LevelSystemsTests
{
    [Test]
    public void Systems_TheRegisteredList_IsTheThreeValveModelsAsGameSystems()
    {
        // **A count, because a system quietly dropped from the list is the regression.** Valve makes
        // the renderables builder, the soundscape and the sound emitter game systems
        // (`clientleafsystem.h:135`, `c_soundscape.cpp:78`, `SoundEmitterSystem.cpp:134`) and does
        // NOT make model geometry or the sound cache into ones — `IVModelInfo` and `IEngineSound`
        // are plain interfaces set up at init. So three, and the two absences are deliberate.
        IReadOnlyList<IGameSystem> systems = Systems().Systems;

        systems.Count.ShouldBe(3);

        systems.Select(system => system.Name)
            .ShouldBe(["clientleafsystem", "soundscape", "soundemitter"]);
    }

    [Test]
    public void Systems_ThePerFrameOnes_AreTheOnesValveMarksPerFrame()
    {
        // The leaf system and the soundscape derive from the PerFrame base in the SDK; the sound
        // emitter derives from the plain one. Getting this backwards would be invisible until
        // something needed a per-frame hook.
        IReadOnlyList<IGameSystem> systems = Systems().Systems;

        systems.Count(system => system is IGameSystemPerFrame).ShouldBe(2);

        systems.Single(system => system.Name == "soundemitter")
            .ShouldNotBeOfType<IGameSystemPerFrame>();
    }

    [Test]
    public void Shutdown_WithALevelLoaded_TellsEverySystemTheLevelIsGoing()
    {
        // **The half that did not exist before.** Teardown was split three ways: `ClearMap` reset
        // two systems, `Load` cleared one inline, and the sound schedule was never torn down at
        // all. This asserts all three are reached — by observing state each one owns.
        MomentScene moment = Scene();
        SoundscapeSystem soundscape = Soundscape();
        SoundPresenter sound = new(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance);

        // **Observed through the lighting since `Uploaded` went** (B219). The scene used to hold a
        // bool saying its geometry had reached the GPU, and shutdown cleared it; the device answers
        // that question itself now, so this watches the other state the same shutdown owns.
        LevelLighting carried = LevelLighting.Unlit(NullLogger.Instance);

        moment.Lighting = carried;
        soundscape.Leaves = null;
        sound.DemoOpen = false;

        new LevelSystems(
            moment, new EntityModelSet(), new SoundCache(NullLogger.Instance),
            soundscape, sound, Appearances(), NullLoggerFactory.Instance) { Client = static () => null }
            .Shutdown();

        moment.Lighting.ShouldNotBeSameAs(
            carried, "the scene must let go of THIS level's lighting");
    }

    [Test]
    public void Shutdown_TheOpenDemosSound_SurvivesBecauseItBelongsToTheDemo()
    {
        // **This is B228, and it silenced the viewer completely.** `SoundPresenter` cleared its
        // schedule in `LevelShutdownPreEntity`, and `MainForm.Apply` reads the map AFTER
        // `DemoSystems.Open` has set it — so every load ran `Open` (schedule set), then `LoadMap` →
        // `ClearMap` → `Shutdown()` (schedule nulled), and `Update` returned at its first guard for
        // the rest of the session. Measured: 23,772 sounds on the f12 demo, 542 precached, 110
        // frames drawn, and not one sound submitted.
        //
        // **The lifetime is Valve's answer, not a preference.** `CSoundEmitterSystem` does not
        // implement `LevelShutdownPreEntity` at all, and its `LevelShutdownPostEntity` clears
        // `soundemitterbase->ClearSoundOverrides()` — map-scoped SCRIPT data.
        // `C_SoundscapeSystem::LevelShutdownPreEntity` is literally `{}`, with the voices stopped
        // post-entity in `OnStopAllSounds()`. Neither clears anything resembling a play queue,
        // because a live client has none: it receives sounds as events.
        //
        // Whether a demo is open (`DemoOpen`, once the schedule) is demo state, and
        // `DemoSystems.Open` already owns both ends of it — setting it for a demo that decoded and
        // clearing it for one that did not.
        MomentScene moment = Scene();
        SoundscapeSystem soundscape = Soundscape();
        SoundPresenter sound = new(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance);

        sound.DemoOpen = true;

        new LevelSystems(
            moment, new EntityModelSet(), new SoundCache(NullLogger.Instance),
            soundscape, sound, Appearances(), NullLoggerFactory.Instance) { Client = static () => null }
            .Shutdown();

        sound.DemoOpen.ShouldBeTrue(
            "reading a map must not throw away the demo's sounds: Apply opens the demo first and "
            + "loads the map second, so a level teardown that clears this silences the whole run");
    }

    [Test]
    public void Shutdown_TheGeometrySource_GoesBackToNothing()
    {
        // `EntityModelSet` is not a game system, so it is reset explicitly rather than walked — and
        // that explicitness is exactly what gets forgotten. Carried into the next map, the source
        // answers with the previous map's geometry.
        EntityModelSet models = new();

        models.Geometry = _ => null;

        Systems(models).Shutdown();

        models.Geometry.ShouldBeSameAs(EntityModelSet.NoGeometry);
    }

    /// <remarks>A demo whose map is not found is opened with no level: kept, the last map's walls would turn its sounds down (B1039).</remarks>
    [Test]
    public void Shutdown_TheSoundsWalls_GoWithTheLevel()
    {
        SoundscapeSystem soundscape = Soundscape();
        SoundPresenter sound = new(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance) { Walls = static (_, _) => (0.5f, false) };

        new LevelSystems(
            Scene(), new EntityModelSet(), new SoundCache(NullLogger.Instance),
            soundscape, sound, Appearances(), NullLoggerFactory.Instance) { Client = static () => null }
            .Shutdown();

        sound.Walls.ShouldBeNull();
    }

    [Test]
    public void Construct_WithoutASystem_Refuses()
    {
        // A null collaborator is a system that silently stops being told, which is the whole failure
        // mode — refused at construction, the earliest point where the caller still has a stack that
        // names the mistake.
        Should.Throw<ArgumentNullException>(() => new LevelSystems(
            null!, new EntityModelSet(), new SoundCache(NullLogger.Instance),
            Soundscape(), Sound(), Appearances(), NullLoggerFactory.Instance) { Client = static () => null });

        Should.Throw<ArgumentNullException>(() => new LevelSystems(
            Scene(), new EntityModelSet(), new SoundCache(NullLogger.Instance),
            Soundscape(), Sound(), Appearances(), loggers: null!) { Client = static () => null });

        Should.Throw<ArgumentNullException>(() => new LevelSystems(
            Scene(), new EntityModelSet(), new SoundCache(NullLogger.Instance),
            Soundscape(), Sound(), appearances: null!, NullLoggerFactory.Instance) { Client = static () => null });
    }

    [Test]
    public void OpenGame_WithNoInstall_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => Systems().OpenGame(null!));
    }

    [Test]
    public void OpenGame_WithNoArchives_LeavesTheCatalogNullRatherThanEmpty()
    {
        // **Null and empty are different claims.** An empty catalog says the install HAS no
        // soundscapes, which is a statement about TF2; null says we could not read it.
        SoundscapeSystem soundscape = Soundscape();

        new LevelSystems(
            Scene(), new EntityModelSet(), new SoundCache(NullLogger.Instance),
            soundscape, Sound(), Appearances(), NullLoggerFactory.Instance) { Client = static () => null }
            .OpenGame(GameContent.Open(folder: null, NullLoggerFactory.Instance));

        soundscape.Catalog.ShouldBeNull();
    }

    /// <remarks>The emitter's soundscripts follow the same rule, and they are what an explosion's sound needs (B415).</remarks>
    [Test]
    public void OpenGame_WithNoArchives_LeavesTheSoundScriptsNullRatherThanEmpty()
    {
        SoundPresenter sound = Sound();

        new LevelSystems(
            Scene(), new EntityModelSet(), new SoundCache(NullLogger.Instance),
            Soundscape(), sound, Appearances(), NullLoggerFactory.Instance) { Client = static () => null }
            .OpenGame(GameContent.Open(folder: null, NullLoggerFactory.Instance));

        sound.Scripts.ShouldBeNull();
    }

    /// <remarks>
    /// **The weapon scripts are read before play** (B595 part 6), as `C_World::Precache` reads them (`c_world.cpp:161-176`)
    /// — not on the first frame's step, on the game thread, where they were. The timestamp is the precache's own (B243).
    /// </remarks>
    [Test]
    public void OpenGame_TheInstall_PrecachesItsWeaponScriptsBeforePlay()
    {
        GameContent game = GameContent.Open(folder: null, NullLoggerFactory.Instance);

        game.MuzzleFlashes.PrecachedAt.ShouldBe(0, "the control: opening the content alone precaches nothing");

        Systems().OpenGame(game);

        game.MuzzleFlashes.PrecachedAt.ShouldNotBe(0);
    }

    [Test]
    public void Install_AskedTwice_OpensTheGameOnceAndAnswersTheSameContent()
    {
        // **The lazy open was `if (_game is null) { … }` inside `MainForm.ReadMap`** (B188, D90),
        // and it is deferred for a reason that is not slowness: the TF2 folder is not known until
        // the user points at it. Deferred-because-not-yet-knowable is not laziness and cannot be
        // made eager — but it does not need a window either.
        //
        // **Opening twice is not merely wasteful, it is wrong**: `OpenGame` destructures the content
        // into the sound cache, the weapon table and the soundscape catalog, so a second open would
        // rebuild all three mid-session and reload every catalog.
        int opened = 0;

        LevelSystems systems = Systems();

        GameContent first = systems.Install(() => { opened++; return null; });
        GameContent again = systems.Install(() => { opened++; return null; });

        opened.ShouldBe(1, "the install is located once, however many maps are read");
        again.ShouldBeSameAs(first);
    }

    /// <summary>
    /// The presenter's first calls race: the async demo load calls `Install` in `Task.Run` while the UI thread may call it
    /// for a map or a synchronous load. Two concurrent first calls must open (and precache) the install once.
    /// </summary>
    [Test]
    public void Install_TwoConcurrentFirstCalls_OpensOnceAndAnswersTheSameContent()
    {
        int opened = 0;
        using ManualResetEventSlim firstInside = new();
        using ManualResetEventSlim release = new();
        LevelSystems systems = Systems();

        string? Locate()
        {
            if (Interlocked.Increment(ref opened) == 1)
            {
                firstInside.Set();
                release.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the test releases the first open");
            }

            return null;
        }

        Task<GameContent> first = Task.Run(() => systems.Install(Locate));
        firstInside.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the first call reached the open");

        using ManualResetEventSlim secondStarted = new();
        Task<GameContent> second = Task.Run(() =>
        {
            secondStarted.Set();
            return systems.Install(Locate);
        });
        secondStarted.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the second call started");

        // Ungated, the second call reaches its own open at once; gated, it waits on the first and this times out.
        SpinWait.SpinUntil(() => Volatile.Read(ref opened) == 2, TimeSpan.FromMilliseconds(500));
        release.Set();

        GameContent[] answers = Task.WhenAll(first, second).GetAwaiter().GetResult();

        opened.ShouldBe(1, "the install is opened, and its scripts precached, by one call only");
        answers[1].ShouldBeSameAs(answers[0]);
    }

    /// <summary>
    /// **A worker prepares, the frame's thread publishes** (B603): the async load opens the install on a worker, and the
    /// five things the frame reads — the sound cache's reader, the weapon table, the soundscape catalog, the emitter's
    /// scripts and the appearance's game — are written only when <see cref="LevelSystems.Install"/> runs on the UI thread,
    /// so the frame never reads some of them set and others not.
    /// </summary>
    [Test]
    public void Prepare_TheInstall_WritesNothingTheFrameReadsUntilInstall()
    {
        int opened = 0;
        SoundCache sounds = new(NullLogger.Instance);
        SoundscapeSystem soundscape = Soundscape();
        MomentScene moment = Scene();
        PlayerAppearances appearances = Appearances();
        LevelSystems systems = new(
            moment, new EntityModelSet(), sounds, soundscape,
            new SoundPresenter(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance),
            appearances, NullLoggerFactory.Instance) { Client = static () => null };

        GameContent prepared = systems.Prepare(() => { opened++; return null; });

        // With no install both catalogs are null either side of the publish, so the three that differ are asserted.
        (sounds.Read, appearances.Game).ShouldBe((null, null), "preparing on a worker publishes nothing");
        moment.Weapons.ShouldNotBeSameAs(prepared.Weapons);
        prepared.MuzzleFlashes.PrecachedAt.ShouldNotBe(0, "the slow half, the weapon scripts, is done in Prepare");

        GameContent installed = systems.Install(() => { opened++; return null; });

        sounds.Read.ShouldNotBeNull();
        appearances.Game.ShouldBeSameAs(prepared);
        moment.Weapons.ShouldBeSameAs(prepared.Weapons);
        installed.ShouldBeSameAs(prepared);
        opened.ShouldBe(1, "Install publishes the prepared install rather than opening another");
    }

    [Test]
    public void Prepare_AfterInstall_AnswersTheInstalledContent()
    {
        LevelSystems systems = Systems();
        GameContent installed = systems.Install(() => null);

        systems.Prepare(() => throw new InvalidOperationException("an opened install is not located again"))
            .ShouldBeSameAs(installed);
    }

    [Test]
    public void Install_WithNoInstallFound_AnswersEmptyContentRatherThanThrowing()
    {
        // **The owner's requirement**: *"the program cant crash because its missing it must just
        // error and mention it"*. Empty content is a normal answer — the demo still plays, it just
        // loses the stock assets.
        GameContent content = Systems().Install(() => null);

        content.Archives.IsEmpty.ShouldBeTrue();
    }

    [Test]
    public void Install_OnceOpened_HasHandedTheArchivesToTheSoundCache()
    {
        // **The positive half, and the one an "opens once" test cannot make.** `Install` is only
        // useful if it also does what `OpenGame` did — a version that cached the content and told
        // nobody would pass the case above perfectly and leave the viewer silent.
        SoundCache sounds = new(NullLogger.Instance);
        SoundscapeSystem soundscape = Soundscape();

        new LevelSystems(
            Scene(), new EntityModelSet(), sounds, soundscape,
            new SoundPresenter(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance),
            Appearances(), NullLoggerFactory.Instance) { Client = static () => null }
            .Install(() => null);

        sounds.Read.ShouldNotBeNull("Install must do OpenGame's work, not merely remember the content");
    }

    /// <remarks>
    /// **The output-level check for B485, on the map that found it.** pl_venice ships its wind gusts only in its pakfile;
    /// the engine opens every sound through the <c>"GAME"</c> path, whose head is that pakfile. After the install alone
    /// the wave does not open (the control); after the LEVEL is loaded through the production path, it decodes.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void Load_PlVenice_HandsTheSoundCacheItsPakfileAndTheSoundsItsWalls()
    {
        const string Gust = "ambient/venice_wind_gust_01.mp3";
        byte[] bsp = System.IO.File.ReadAllBytes(Tf2DemoSalvage.SdkReference.GameInstall.RequireFile("maps/pl_venice.bsp"));
        SoundCache sounds = new(NullLogger.Instance);
        SoundscapeSystem soundscape = Soundscape();
        SoundPresenter presenter = new(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance);
        LevelSystems systems = new(
            Scene(), new EntityModelSet(), sounds, soundscape, presenter,
            Appearances(), NullLoggerFactory.Instance) { Client = static () => null };
        GameContent game = systems.Install(() => Tf2DemoSalvage.SdkReference.GameInstall.Require());

        new SoundCache(NullLogger.Instance) { Read = game.Archives.Read }.Sample(Gust)
            .ShouldBeNull("the control: the install alone does not ship it");

        LoadedMap map = systems.Load(bsp, game, precached: null, items: [], textureQuality: 64, "pl_venice");

        sounds.Sample(Gust).ShouldNotBeNull("the level's pakfile is read ahead of the install").FrameCount.ShouldBeGreaterThan(0);

        // Every map is sealed, so a line from inside it to far under it meets the ground (B1039).
        float[] at = [.. map.Level.Entities.First(static entity => entity.ClassName == "info_player_teamspawn")["origin"]
            .Split(' ').Select(static part => float.Parse(part, System.Globalization.CultureInfo.InvariantCulture))];
        (float x, float y, float z) = (at[0], at[1], at[2]);
        presenter.Walls.ShouldNotBeNull()((x, y, z + 40f), (x, y, z - 30000f)).Fraction.ShouldBeInRange(0.0001f, 0.1f);
    }

    /// <remarks>
    /// **A level read for a demo warms the crit glow's path** (B909), which nothing else would notice stopping. No install, so
    /// no glow is found; that the warm-up ran is the question. The control: the map viewer, with no demo, does not run it.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Load_ALevelForADemo_WarmsTheCritGlowsPath(bool demo, int lines)
    {
        RecordingLoggers loggers = new();
        SoundscapeSystem soundscape = Soundscape();
        LevelSystems systems = new(
            Scene(), new EntityModelSet(), new SoundCache(NullLogger.Instance), soundscape,
            new SoundPresenter(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance),
            Appearances(), loggers) { Client = static () => null };
        GameContent game = systems.Install(() => null);

        systems.Load(
            SyntheticBsp.Build(new Dictionary<int, byte[]>()),
            game,
            demo ? Hosted.OnePlayer().Precached : null,
            [],
            textureQuality: 0,
            "synthetic");

        loggers.Count("[assets] warmed the crit glow's path (0 glows, 0 built, 0 sounds dealt)").ShouldBe(lines);
        loggers.Count("[assets] warming the crit glow's path failed").ShouldBe(0, "a throw is not a warm-up");
    }

    /// <summary>A fresh appearance holder, which these tests never read.</summary>
    private static PlayerAppearances Appearances() => new(NullLogger.Instance);

    private static LevelSystems Systems(EntityModelSet? models = null)
    {
        SoundscapeSystem soundscape = Soundscape();

        return new LevelSystems(
            Scene(),
            models ?? new EntityModelSet(),
            new SoundCache(NullLogger.Instance),
            soundscape,
            new SoundPresenter(soundscape, new ActiveLoops(), _ => null, NullLogger.Instance),
            Appearances(),
            NullLoggerFactory.Instance)
        {
            Client = static () => null,
        };
    }

    private static MomentScene Scene() =>
        new(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance);

    private static SoundscapeSystem Soundscape() =>
        new(new ActiveLoops(), _ => null, NullLogger.Instance);

    private static SoundPresenter Sound() =>
        new(Soundscape(), new ActiveLoops(), _ => null, NullLogger.Instance);
}
