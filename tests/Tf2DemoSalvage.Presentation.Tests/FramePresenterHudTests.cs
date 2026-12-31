using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The frame's VGUI as it left the view (D214) [no engine counterpart: which HUD frames this viewer runs, and what it
/// asks its window for, is the viewer's own]: built once an install is open, asked of the window at the overlay's
/// tick, and run unpainted for each frame of a seek.
/// </summary>
/// <remarks>
/// The install is `GameContent.Open( null )` — the machine with no TF2, which is every CI run — so the HUD runs on an
/// empty scheme and draws defaults. **What the HUD draws is `VguiHud`'s and has its own suites**; asserted here is when
/// it exists, what it asks the window and at which ticks.
///
/// **Not here:** the HUD's scripts and attribute hooks, which need `items_game.txt`, and which models the class panel's
/// precache names, which needs a class model; that the frame asks for it is here (B779 review 3). The first-person frames
/// hold the drawn HUD, byte for byte.
///
/// **One at a time among themselves, beside other fixtures**: they play one static demo and write one scheme file.
/// </remarks>
[Parallelizable(ParallelScope.Self)]
public sealed class FramePresenterHudTests
{
    /// <summary>
    /// A map's packed layout stands before the install's, as player destruction's panel is only in its map (B1350); a scheme or the HUD's own layout, read before
    /// any map is there, is the install's though a map packs one.
    /// </summary>
    [TestCase("resource/UI/WatergateHud.res", "map")]
    [TestCase("resource\\ui\\watergatehud.res", "map")]
    [TestCase("resource/UI/Other.res", "game")]
    [TestCase("resource/ClientScheme.res", "game")]
    [TestCase("scripts/HudLayout.res", "game")]
    public void HudFile_OneTheMapPacks_IsTheMapsForAPanelsLayoutAlone(string path, string from)
    {
        using System.IO.MemoryStream packed = new();

        using (System.IO.Compression.ZipArchive zip = new(packed, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string name in (string[])["resource/ui/watergatehud.res", "resource/clientscheme.res", "scripts/hudlayout.res"])
            {
                using System.IO.Stream entry = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.NoCompression).Open();
                entry.Write("map"u8);
            }
        }

        Encoding.UTF8.GetString(FramePresenter.HudFile(path, PakFile.Read(packed.ToArray()), static _ => [.. "game"u8])!).ShouldBe(from);
    }

    private static readonly DemoMoments Timeline = Hosted.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
        [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
        [],
        [],
        [],
        new SyntheticEffects.Effect(2600, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)))));

    /// <summary>The first tick of <see cref="Timeline"/>'s demo, which <see cref="WithAnObjectDestroyedAt"/> builds on.</summary>
    internal static int FirstTick => Timeline.FirstTick;

    /// <summary>A frame presenter with a window attached that records everything the HUD asks it.</summary>
    private sealed class Window
    {
        public Window(DemoMoments? whole = null, string hintWaves = "\t\"wave\" \"ui/hint.wav\"\n", string? hud = null, ItemSchema? items = null)
        {
            _items = items;
            _timeline = whole ?? Timeline;
            EntityModelSet models = new();
            MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
            SoundPresenter sound = new(
                new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance),
                new ActiveLoops(),
                static _ => null,
                NullLogger.Instance);

            Sound = sound;

            byte[] manifest = Encoding.UTF8.GetBytes("\"game_sounds_manifest\"\n{\n\t\"precache_file\" \"scripts/test.txt\"\n}\n");
            byte[] script = Encoding.UTF8.GetBytes("\"Hud.Hint\"\n{\n" + hintWaves + "}\n");

            sound.Scripts = SoundScriptCatalog.Load(path => path switch
            {
                "scripts/game_sounds_manifest.txt" => manifest,
                "scripts/test.txt" => script,
                _ => null,
            });

            GameContent game = GameContent.Open(null, NullLoggerFactory.Instance);

            game.ChosenHud = hud;
            Game = game;
            Models = models;
            Moment = moment;
            Moments = new MomentPresenter(moment, new FrameLedger(), NullLogger.Instance);

            // The window's host, as production binds it (`DemoSystems.Bind`): the HUD hears what it read (D283 group G).
            if (Hosted.DemoOf(_timeline) is { } demo)
            {
                HostedBy(demo);
            }

            Frames = new FramePresenter(models, moment, Moments, sound, NullLogger.Instance, NullLogger.Instance);
            Frames.AttachHud(new HudWindow(
                Gdi,
                () => Game,
                static () => "cp_test",
                tick =>
                {
                    Asked.Add(tick);
                    InAsk?.Invoke(tick);

                    return (new HudView(Demo, tick, null, null, null, null, (float)Wall, 90f, Mode, FollowedAt(tick)) with { ClientConVars = ClientConVars, Host = Demo.Host }, [], Frame(tick));
                },
                () =>
                {
                    Positions++;

                    return default;
                },
                () =>
                {
                    Clocks++;

                    return Seconds;
                },
                static () => null,
                () => Spectating));
        }

        /// <summary>The picture's size.</summary>
        public (int Wide, int Tall) Size { get; set; } = (1280, 720);

        /// <summary>Seconds since the window opened.</summary>
        public double Seconds { get; set; } = 2.5d;

        /// <summary>What the HUD's fonts are made through.</summary>
        public FpsPanelTests.SolidGdi Gdi { get; } = new();

        /// <summary>The install the window hands the HUD: one with no archives, or none once a test clears it.</summary>
        public GameContent? Game { get; set; }

        /// <summary>The watcher's own ConVars the window hands the HUD: none set by default.</summary>
        public Func<string, string?>? ClientConVars { get; set; }

        /// <summary>The camera the window draws through: free by default.</summary>
        public int Mode { get; set; } = ObserverModes.Roaming;

        /// <summary>Whom the camera follows at a tick (`CameraPresenter.Followed`): nobody by default.</summary>
        public Func<int, int?> FollowedAt { get; set; } = static _ => null;

        /// <summary>Whom the watcher asked the camera to follow (`CameraPresenter.Spectating`): nobody by default.</summary>
        public int? Spectating { get; set; }

        /// <summary>The window's wall clock in seconds, which the HUD's view reads as `gpGlobals->realtime`.</summary>
        public double Wall { get; set; } = 1d;

        /// <summary>Whether the frames the window hands over are played ones, covering a tick of demo time; false is paused.</summary>
        public bool PlaysFrames { get; set; }

        /// <summary>Every moment <see cref="Play"/>'s frames showed, in order.</summary>
        public List<double> Shown { get; } = [];

        /// <summary>Whether a frame's HUD is to be exact: false while reverse play runs under D276's default.</summary>
        public bool HudExact { get; set; } = true;

        /// <summary>The start of a host frame at the moment shown: what a seek under way, or a HUD owed, does in it.</summary>
        /// <param name="shown">The moment the frame before showed.</param>
        /// <returns>Whether it took the frame.</returns>
        public bool Begin(double shown) => Frames.StepSkip(Frame(shown));

        /// <summary>Whether the viewer itself is paused (D279): false by default.</summary>
        public bool ViewerPaused { get; set; }

        /// <summary>A played frame at a tick, the transport not jumping: one frame of a playthrough.</summary>
        /// <param name="tick">The tick.</param>
        public void Play(double tick) => Frames.ShowMoment(
            Frame(tick),
            tick,
            null,
            shown =>
            {
                Shown.Add(shown);
                Moments.Show(shown, new MomentView(CurrentTick: (int)shown, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f) { Playing = PlaysFrames });
                return Frame(shown);
            },
            _jumps);

        /// <summary>
        /// The window's moments drawn by a host playing <paramref name="demo"/>, its walk run to the end so no jump waits on it,
        /// as production binds them (`DemoSystems.Bind`).
        /// </summary>
        /// <param name="demo">The demo's bytes.</param>
        /// <param name="facts">The install's model facts, which the host's vision flags need; none by default.</param>
        /// <returns>The source.</returns>
        public DemoMoments HostedBy(byte[] demo, StudioModelFacts? facts = null)
        {
            DemoPlayback playback = new(
                SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => new ClientEntityList(_ => false, facts is null ? null : facts.FactsOf) { Install = () => facts }, 0, hud: () => new HudCarry(() => _items));

            while (playback.WalkFrame())
            {
                // One frame of the walk a call.
            }

            DemoMoments source = Hosted.On(demo, playback);
            source.Jumps = () => _jumps;
            Moments.Source = source;
            return source;
        }
        public SoundPresenter Sound { get; }

        /// <summary>Called each time the HUD asks the window about a tick, inside the HUD's frame: a test's HUD sound.</summary>
        public Action<int>? InAsk { get; set; }

        /// <summary>The model set the presenter and its HUD share.</summary>
        public EntityModelSet Models { get; }

        /// <summary>The scene whose upload the device takes.</summary>
        public MomentScene Moment { get; }

        public FramePresenter Frames { get; }

        /// <summary>Every tick the HUD asked the window about, in order.</summary>
        public List<int> Asked { get; } = [];

        public int Positions { get; private set; }

        public int Clocks { get; private set; }

        /// <summary>The moment presenter the frames show through.</summary>
        public MomentPresenter Moments { get; }

        public VguiDrawList? Overlay(int tick, bool reversing = false, IReverseHudPolicy? policy = null)
        {
            // The client's frame runs before its HUD draws, as the window's does: more than a frame's move is a jump.
            if (Moments.Source is DemoMoments demo)
            {
                _jumps += Math.Abs(tick - (demo.Host?.DrawnTick ?? 0d)) > 1.5d ? 1 : 0;
                demo.Run(tick, playing: true);
            }

            return Frames.BuildOverlay(new OverlayFrame(Demo, null, "cp_test", tick, Size.Wide, Size.Tall, new CrosshairSettings(), 0, false, 0.016d, reversing, policy), null);
        }

        /// <summary>A seek: the transport jumps, so the move is a skip (D221).</summary>
        /// <param name="tick">The target.</param>
        /// <param name="showsMoments">Whether each frame shows the moment too, as the viewer's show does.</param>
        /// <param name="afterEachShow">Run after each frame's show: a skip batch's HUD frame has just run.</param>
        /// <param name="playing">Whether the transport plays while the moments are shown.</param>
        public void Seek(double tick, bool showsMoments = false, Action? afterEachShow = null, bool playing = true) => Frames.ShowMoment(
            Frame(tick),
            tick,
            null,
            shown =>
            {
                if (showsMoments)
                {
                    Moments.Show(shown, new MomentView(CurrentTick: (int)shown, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f) { Playing = playing });
                }

                afterEachShow?.Invoke();

                return Frame(shown);
            },
            ++_jumps);

        /// <summary>One host frame of a skip under way, <paramref name="seconds"/> long, paused.</summary>
        /// <param name="seconds">The frame's real length.</param>
        /// <param name="later">What else the frame does after the skip's step: a reprojection, say.</param>
        public void Step(float seconds, Action? later = null)
        {
            Frames.HostFrame(open: true);

            try
            {
                Frames.StepSkip(new ViewFrame(Demo, null, null, 0, 0d, false, false, null, 1280, 720, seconds, 0d, true, true, true) { TransportPaused = !PlaysFrames });
                later?.Invoke();
            }
            finally
            {
                Frames.HostFrame(open: false);
            }
        }

        private int _jumps;

        private readonly DemoMoments _timeline;

        /// <summary>The demo the frames are of: the one the window plays, or its own while a stub is the source.</summary>
        private DemoMoments Demo => Moments.Source as DemoMoments ?? _timeline;

        // The item schema the host's HUD carry walks: none by default, as with no install.
        private readonly ItemSchema? _items;

        private ViewFrame Frame(double shown) =>
            new(Demo, null, null, (int)shown, shown, PlaysFrames, false, null, 1280, 720, 0.016f, PlaysFrames ? _timeline.IntervalPerTick : 0d, true, true, true) { ViewerPaused = ViewerPaused, TransportPaused = !PlaysFrames, HudExact = HudExact };
    }

    /// <summary>`replay_rendersetting_renderglow` of the watcher's config has the frame work outlines out for the device (B1228); without it, none.</summary>
    [TestCase("1", true)]
    [TestCase(null, false)]
    public void DrawOver_WithOutlinesAskedFor_HandsTheDeviceAList(string? wanted, bool asked)
    {
        Window window = new(hud: SchemeHud()) { ClientConVars = name => name == GlowObjects.DemoConVar ? wanted : null };
        FakeFrameDevice device = new();
        int tick = Timeline.FirstTick + 10;

        window.Overlay(tick);
        window.Moments.Show(tick, new MomentView(CurrentTick: tick, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f));
        window.Frames.DrawOver(
            new ViewFrame(Timeline, null, null, tick, tick, false, false, null, 1280, 720, 0.016f, 0d, true, true, true) { TransportPaused = true }, new FreeCamera(), device);

        ReferenceEquals(device.Glows, GlowFrame.None).ShouldBe(!asked);
    }

    /// <remarks>
    /// **The HUD's scheme loads with the level, on the screen the loading frame drew** (B941): `CHud::Init` loads it at the
    /// client DLL's load (hud.cpp:395-475). The loading frame here has no install, so it builds no HUD and only states the
    /// screen; the install then opens, as a demo's load opens it, and the load builds the HUD before any frame does. The
    /// control: before any frame there is no screen, so the load leaves the HUD to the first frame, as it did before.
    /// </remarks>
    [Test]
    public void LoadHud_AfterALoadingFrameWithNoInstall_BuildsTheHudBeforeAnyFrameDoes()
    {
        Window window = new(hud: SchemeHud());
        GameContent game = window.Game.ShouldNotBeNull();
        HudConVars conVars = new(null, null);

        window.Frames.LoadHud(conVars, default).ShouldBeFalse("the control: no frame has stated the screen");
        window.Game = null;
        window.Overlay(100).ShouldBeNull("the loading frame, with no install, builds no HUD");
        window.Frames.HasHud.ShouldBeFalse();
        window.Game = game;

        Dictionary<string, ParticleSystem> systems = new(StringComparer.Ordinal);

        Dictionary<string, ParticleMaterial> materials = new(StringComparer.Ordinal);

        window.Frames.LoadHud(conVars, (systems, materials)).ShouldBeTrue();

        window.Frames.HasHud.ShouldBeTrue();
        VguiHud hud = window.Frames.Hud.ShouldNotBeNull();
        (hud.Viewport.ParticleSystems, hud.Viewport.ParticleMaterials).ShouldBe((systems, materials), "the level's, which a particle panel resolves at layout");
        object loaded = hud.Viewport.Context.ShouldNotBeNull("the scheme is loaded, not only the HUD built");
        hud.Viewport.Scripts.ShouldNotBeNull("wired as an overlay wires it, for a seek heard before any overlay");
        new[] { hud.DeathNotice.SoundEmitter, hud.Chat.SoundEmitter, hud.MatchStatus.SoundEmitter, hud.ItemEffectMeters.SoundEmitter, hud.Viewport.SoundEmitter }
            .ShouldAllBe(emitter => emitter != null, "an event heard by the opening seek has a sound to play");
        hud.DamageAccount.HitSound.ShouldNotBeNull("and a hit has its own (B1309)");
        window.Asked.ShouldBeEmpty("loading the scheme asks the window about no tick: no HUD frame ran");

        window.Overlay(101);

        hud.Viewport.Context.ShouldBeSameAs(loaded, "the first frame on the same screen loads the scheme no more");
    }

    /// <remarks>
    /// **A HUD particle effect finds its system at the load's layout** (B941 review 3): `CTFParticlePanel::ApplySettings`
    /// resolves each `ParticleEffects` entry as it reads it (TfParticlePanel.cs:254), and only a `start` command retries
    /// one left without, so the level's systems must be on the viewport before the layout. The control: a name the level
    /// does not have resolves to nothing.
    /// </remarks>
    [Test]
    public void LoadHud_WithAParticlePanelInTheLayout_ResolvesItsSystemAtTheLayout()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tf2DemoSalvage.FramePresenterHudTests", System.IO.Path.GetRandomFileName());
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "resource", "UI"));

        try
        {
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "resource", "ClientScheme.res"), []);
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "resource", "UI", "HudMatchStatus.res"), """
                "Resource/UI/HudMatchStatus.res"
                {
                    "FrontParticlePanel"
                    {
                        "ControlName" "CTFParticlePanel" "fieldName" "FrontParticlePanel" "wide" "640" "tall" "480" "visible" "1"
                        "ParticleEffects"
                        {
                            "0" { "particle_xpos" "c0" "particle_ypos" "c0" "particleName" "hud_fx" }
                            "1" { "particle_xpos" "c0" "particle_ypos" "c0" "particleName" "not_in_the_level" }
                        }
                    }
                }
                """);
            Window window = new(hud: folder);
            GameContent game = window.Game.ShouldNotBeNull();
            window.Game = null;
            window.Overlay(100);
            window.Game = game;
            Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase)
            {
                ["hud_fx"] = new("hud_fx", [], [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            };

            window.Frames.LoadHud(new HudConVars(null, null), (systems, null)).ShouldBeTrue();

            TfParticlePanel panel = (TfParticlePanel)window.Frames.Hud.ShouldNotBeNull().MatchStatus.FindChildByName("FrontParticlePanel").ShouldNotBeNull();
            (panel.Effects[0].System is not null, panel.Effects[1].System is null).ShouldBe((true, true));
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    /// <remarks>
    /// **A scheme that cannot be read leaves the HUD to the first frame, and throws nothing** (B941 review 1): the load runs
    /// inside the demo's open, where a throw would fail the open. Here the chosen HUD's `ClientScheme.res` is held open with
    /// no sharing; the HUD's read answers it as absent. The control: the same HUD unlocked loads.
    /// </remarks>
    [Test]
    public void LoadHud_WithTheSchemeUnreadable_LeavesTheHudToTheFirstFrame()
    {
        // Its own folder per run: the temp folder is shared by every worktree's run, and the lock below is exclusive.
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tf2DemoSalvage.FramePresenterHudTests", System.IO.Path.GetRandomFileName());
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "resource"));

        try
        {
            string scheme = System.IO.Path.Combine(folder, "resource", "ClientScheme.res");
            System.IO.File.WriteAllBytes(scheme, []);
            Window window = new(hud: folder);
            GameContent game = window.Game.ShouldNotBeNull();
            HudConVars conVars = new(null, null);
            window.Game = null;
            window.Overlay(100);
            window.Game = game;

            using (new System.IO.FileStream(scheme, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
            {
                window.Frames.LoadHud(conVars, default).ShouldBeFalse();
            }

            window.Frames.LoadHud(conVars, default).ShouldBeTrue("the control: unlocked, the same HUD loads");
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public void BuildOverlay_WithAnInstallOpen_BuildsTheHudOnceAndAsksTheWindowAtTheOverlaysTick()
    {
        Window window = new();

        window.Frames.HasHud.ShouldBeFalse("the control: nothing is built before the first overlay");

        VguiDrawList first = window.Overlay(100).ShouldNotBeNull();
        VguiDrawList second = window.Overlay(101).ShouldNotBeNull();

        window.Frames.HasHud.ShouldBeTrue();
        second.ShouldBeSameAs(first, "one surface for the life of the install");

        // The first overlay is a reset no seek led to, so it runs the HUD's pre-roll first, from the demo's first tick (D275).
        window.Asked.ShouldBe([.. Enumerable.Range(Timeline.FirstTick, 100 - Timeline.FirstTick + 1), 101]);
        window.Positions.ShouldBe(2, "cl_showpos is read when the tools panel is framed, once an overlay");
        window.Clocks.ShouldBe(2);
    }

    /// <remarks>
    /// **A model the HUD's paint packed is on the device before the frame draws** (B779 review 16): the engine loads and
    /// draws in one frame (basemodelpanel.cpp:407, mdlpanel.cpp:185), but the scene's upload (`MomentScene.Pack`) runs
    /// from the moment's show, before the overlay (`FrameSequence.Run`), and a paused still camera shows no moment at all.
    /// So the overlay uploads what its paint grew before it returns, and `Draw` follows it. The load is made INSIDE the
    /// HUD's frame (review 17 item 1), as a model panel's paint makes it — through `VguiHud.FrameStarted`, since the harness
    /// has no install and so no scheme to paint with. Uploading before the HUD's frame would hand over a set without it.
    /// The controls: the frame did load it, and nothing was packed before the overlay.
    /// </remarks>
    [Test]
    public void BuildOverlay_AModelThePaintPacked_IsUploadedBeforeTheOverlayReturns()
    {
        const string path = "models/vgui/round_sign.mdl";
        Window window = new();
        RecordingUpload upload = new();

        window.Overlay(100);
        window.Moment.Upload = upload;
        window.Models.Geometry = SignGeometry(path);
        StrongBox<int> loads = LoadInTheHudFrame(window, path);
        window.Models.FindMdl(path).ShouldBeNull("the control: nothing packed before the overlay");

        window.Overlay(101);

        loads.Value.ShouldBe(1, "the control: the HUD's frame ran the load");
        upload.Uploaded.ShouldHaveSingleItem().ShouldContain(path);
        window.Models.Grown.ShouldBeFalse("the set was told its contents reached the device");
    }

    /// <remarks>
    /// **An overlay with nothing grown uploads nothing** (review 17 item 2): the upload rebuilds the whole set, so the
    /// overlay's `UploadGrown` hands it over only when the set grew. One load, then three overlays: one upload. The
    /// control: the first overlay uploaded the load.
    /// </remarks>
    [Test]
    public void BuildOverlay_ThreeOverlaysAfterOneLoad_UploadOnce()
    {
        const string path = "models/vgui/round_sign.mdl";
        Window window = new();
        RecordingUpload upload = new();

        window.Overlay(100);
        window.Moment.Upload = upload;
        window.Models.Geometry = SignGeometry(path);
        _ = LoadInTheHudFrame(window, path);

        window.Overlay(101);
        upload.Uploaded.Count.ShouldBe(1, "the control");
        window.Overlay(102);
        window.Overlay(103);

        upload.Uploaded.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **With no device the growth waits for one** (review 17 item 2): the overlay has nothing to hand the set to, and the
    /// set stays grown, so the first upload after a device is set takes it. The control: the paint did grow the set.
    /// </remarks>
    [Test]
    public void BuildOverlay_WithNoDevice_LeavesTheSetGrown()
    {
        const string path = "models/vgui/round_sign.mdl";
        Window window = new();

        window.Overlay(100);
        window.Models.Uploaded();
        window.Models.Geometry = SignGeometry(path);
        _ = LoadInTheHudFrame(window, path);
        window.Moment.Upload.ShouldBeNull("the control: no device");

        window.Overlay(101);

        window.Models.FindMdl(path).ShouldNotBeNull("the control: the paint grew the set");
        window.Models.Grown.ShouldBeTrue();
    }

    /// <summary>
    /// A model loaded inside the HUD's frame, as a model panel's paint loads one: through `VguiHud.FrameStarted`, since the
    /// harness has no install and so no scheme to paint with. Counts its runs.
    /// </summary>
    private static StrongBox<int> LoadInTheHudFrame(Window window, string path)
    {
        StrongBox<int> loads = new(0);

        window.Frames.Hud.ShouldNotBeNull().FrameStarted = () =>
        {
            loads.Value++;
            window.Models.LoadMdl(path);
        };

        return loads;
    }

    /// <summary>An upload that records the paths it was handed, each call.</summary>
    private sealed class RecordingUpload : IModelUpload
    {
        public List<List<string>> Uploaded { get; } = [];

        public bool HasModels => Uploaded.Count > 0;

        public void UploadModels(EntityModelSet models) => Uploaded.Add([.. models.Paths]);
    }

    /// <remarks>
    /// **The HUD's model panels load through the presenter's model set in the call** (B779 review 15): after a load the set
    /// has forgotten every model, and a skip's batch or the HUD's first frame can set a panel up before any precache lists
    /// it. The engine's `SetupModel` loads the model in the call (`InitializeAsClientEntity`, basemodelpanel.cpp:407), so
    /// ours asks the set to (`EntityModelSet.LoadMdl`), and the model is packed for the device with it. The control: the
    /// load forgot the model.
    /// </remarks>
    [Test]
    public void UpdateModel_AfterALoadWithNothingPacked_LoadsThePanelsModelThroughTheModelSet()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Models.LevelShutdown();
        window.Frames.ClearMap();
        window.Models.FindMdl("models/vgui/round_sign.mdl").ShouldBeNull("the control: the load forgot the model");

        sign.UpdateModel();

        sign.SetUpModel.ShouldNotBeNull();
        window.Models.FindMdl("models/vgui/round_sign.mdl").ShouldNotBeNull("packed by the set-up");
    }

    /// <remarks>
    /// **A level change after a level releases the HUD's model panels' models and marks them dirty** (B779 reviews 3, 4, 8, 9,
    /// 10). Both halves run from `FramePresenter.ClearMap`, which `ViewerPresenter.ClearMap` runs before every load: the old
    /// level's shutdown releases each `CModelPanel`'s model with every client entity (`cl_entitylist->Release()`,
    /// `cdll_client_int.cpp:1735`), and the new map's `game_newmap` marks the panel dirty (`basemodelpanel.cpp:56`,
    /// :196-205) so it sets its model up again from the new level's frames. **The shutdown runs at every load** (B779 review
    /// 12): it releases exactly what the panels hold, paired with the model set forgetting its models, whatever the load
    /// before came to (a map, none, superseded, failed). Here: a frame, a load, the sign set up again, a frame, a second
    /// load. The control: the round sign, set up, is clean before the change.
    /// </remarks>
    [Test]
    public void ClearMap_AfterAFrameOfALevel_ReleasesTheModelPanelsModelsAndMarksThemDirty()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Frames.ClearMap();
        sign.UpdateModel();
        sign.SetUpModel.ShouldNotBeNull("the control: set up again after the first load");
        window.Overlay(101);
        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull("the level's shutdown released it (cdll_client_int.cpp:1735)");
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <remarks>
    /// **A panel set up before the first load is released by it** (B779 reviews 12-14): the first load's model-set shutdown
    /// clears the set (`EntityModelSet.LevelShutdown`), and the panels go with it. The engine's first load returns early
    /// (`cdll_client_int.cpp:1714-1715`) and would keep such a model until the dirty `SetupModel` replaces it — a
    /// divergence on paper only: in the viewer nothing sets a panel up before the first load (no demo, so no local
    /// player, no paint, no event, no skip; finding 75). The sign here is set up by hand (`SignWithAModel`), which is
    /// also the control.
    /// </remarks>
    [Test]
    public void ClearMap_AfterAFrameBeforeAnyLoad_ReleasesTheModelPanelsModelsAndMarksThemDirty()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull("the first load released what was set up before it");
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <remarks>
    /// **Every load releases what was set up since the last** (B779 review 12, replacing review 10's flag): the model set
    /// forgets its models at every load (`ViewerPresenter.ClearMap`), so the panels must too, whatever ran between — a
    /// frame or only a skip's events setting the panel up. A load, the sign set up again with no frame, a second load:
    /// released again.
    /// </remarks>
    [Test]
    public void ClearMap_Twice_TheSecondReleasesWhatWasSetUpBetween()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Frames.ClearMap();
        sign.SetUpModel.ShouldBeNull("the control: the first load released it");

        sign.UpdateModel();
        sign.SetUpModel.ShouldNotBeNull("the control: set up again with no frame between");
        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull();
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <remarks>
    /// **Nothing set up, the panel still marked dirty** (B779 reviews 9, 12 and 13): ours runs the shutdown at every load,
    /// and the new map's event (`game_newmap`, basemodelpanel.cpp:196-205) marks a panel dirty whether or not it held a
    /// model. Only deleting the event half can redden this; with nothing set up, no shutdown fault is visible, so it claims
    /// no release. The control: the sign was clean before the load.
    /// </remarks>
    [Test]
    public void ClearMap_WithNothingSetUp_MarksThePanelDirty()
    {
        Window window = new();
        window.Overlay(100);
        VguiModelPanel sign = window.Frames.Hud.ShouldNotBeNull().MatchStatus.RoundSignModel;
        sign.UpdateModel();
        sign.SetUpModel.ShouldBeNull("the control: nothing set up");
        sign.PanelDirty.ShouldBeFalse("the control: clean before the load");

        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull();
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <summary>An empty scheme's context, for a panel's own settings: the install of nothing has no `ClientScheme.res`.</summary>
    private static VguiContext Context()
    {
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);

        return new VguiContext(colours, VguiBorders.Load(scheme, colours, 720), scheme.Find("Fonts")!, 1280, 720, "english");
    }

    /// <summary>One bone at the origin, one sequence: enough for a panel to set the model up.</summary>
    private static PropModels.SkinnedModel OneBone()
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
            [(0, [new StudioSequence(Animation: 0, Flags: 0, Label: "idle", Blend: null, Activity: "idle", ActivityWeight: 1)])];

        return new PropModels.SkinnedModel(
            Bones:
            [
                new StudioBone(
                    Name: "root",
                    Parent: -1,
                    Position: (0f, 0f, 0f),
                    Rotation: (0f, 0f, 0f, 1f),
                    PoseToBone: new float[] { 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f },
                    Flags: ~0),
            ],
            Models: [[]],
            Sequences: StudioSequenceTable.Merge(groups),
            Groups: groups,
            PoseParameters: [],
            MasterPose: []);
    }

    /// <summary>A loader answering a one-bone, two-corner model for <paramref name="path"/> alone.</summary>
    private static Func<string, PropModels.ModelFrames?> SignGeometry(string path)
    {
        PropModels.ModelFrames frames = new(
            [
                new PropVertex[]
                {
                    new(0f, 0f, 0f, 0f, 0f, MaterialIndex: 1) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) },
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 1) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) },
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: OneBone());

        return requested => requested == path ? frames : null;
    }

    /// <summary>The HUD built, its round sign given a model the presenter's set has packed, and set up.</summary>
    private static VguiModelPanel SignWithAModel(Window window)
    {
        const string path = "models/vgui/round_sign.mdl";

        window.Models.Geometry = SignGeometry(path);
        window.Models.Precache([path]);
        window.Overlay(100);

        VguiHud hud = window.Frames.Hud.ShouldNotBeNull();
        VguiModelPanel sign = hud.MatchStatus.RoundSignModel;

        sign.ApplySettings(
            KeyValuesTree.Load(
                Encoding.UTF8.GetBytes($$"""
                    "Panel" { "fieldName" "Panel" "wide" "100" "tall" "100" "model" { "modelname" "{{path}}" } }
                    """),
                "panel.res",
                _ => null),
            Context());
        sign.UpdateModel();
        sign.SetUpModel.ShouldNotBeNull("the control: the sign has a model");
        sign.PanelDirty.ShouldBeFalse("the control");

        return sign;
    }

    /// <summary>The HUD is told where a demo begins (B1309), which it cannot see of a frame itself.</summary>
    [Test]
    public void Overlay_ADemosFirstTick_IsToldToTheHud()
    {
        Window window = new();

        window.Overlay(FirstTick);
        window.Frames.Hud.ShouldNotBeNull().AtDemosStart.ShouldBeTrue();

        window.Overlay(FirstTick + 1);
        window.Frames.Hud.AtDemosStart.ShouldBeFalse();
    }

    /// <summary>
    /// **The HUD's script sounds over a seek's window are dealt as the played frames dealt them, silently** (D270, above
    /// Valve; B876 item 2, the lead's call): the HUD asks for a three-wave script at 400 and 450 of the window (367-499) of a
    /// seek to 500, and the deck the seek lands with is the one a presenter that dealt exactly those two, from a fresh
    /// script, leaves — the script is the view's, so no checkpoint carries it and the window deals it from every wave
    /// available. Nothing is played. The control: with no HUD sound the deck is another.
    /// </summary>
    /// <param name="asks">Whether the HUD asks for the sound.</param>
    /// <param name="hit">Whether it is a hit's, with a volume and pitch of its own (B1309).</param>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void ShowMoment_AHudSoundInTheWindow_IsDealtSilentlyAsThePlayedFramesDealtIt(bool asks, bool hit)
    {
        const string Waves = "\t\"rndwave\"\n\t{\n\t\t\"wave\" \"a.wav\"\n\t\t\"wave\" \"b.wav\"\n\t\t\"wave\" \"c.wav\"\n\t}\n";
        Window window = new(hintWaves: Waves);
        window.Sound.DemoOpen = true;
        window.Overlay(0);

        if (asks)
        {
            window.InAsk = tick =>
            {
                if (tick % 50 == 0 && hit)
                {
                    window.Frames.Hud.ShouldNotBeNull().DamageAccount.HitSound.ShouldNotBeNull()(new TfHitSound("Hud.Hint", 0.5f, 120));
                }
                else if (tick % 50 == 0)
                {
                    window.Frames.HudSound(tick, "Hud.Hint", hudReplaying: false);
                }
            };
        }

        window.Seek(500d);
        window.Sound.Update(new ScriptWaveDeckConformanceTests.Silent(), 500, (0f, 0f, 0f), (0f, -1f, 0f), now: 0d, move: window.Frames.Skip);

        ScriptWaveDeck played = new();

        // A paused seek's window runs through its target, the played frame before the paused landing (review 7 C).
        foreach (int tick in new[] { 400, 450, 500 })
        {
            played.Deal(HudSounds.Emit(tick, "Hud.Hint", window.Sound.Scripts!.Entries).ShouldNotBeNull(), window.Sound.Scripts.Entries);
        }

        window.Sound.Emitted.ShouldBeEmpty("dealt, never played");
        (window.Sound.DeckFingerprint == played.Fingerprint()).ShouldBe(asks);
    }

    /// <summary>
    /// **A seek's HUD hears the whole HUD reach before its target, a frame a tick** (D275, above Valve; B876): each tick from
    /// `target - WindowReach.HudTicks` (800 at the defaults) asks the window about itself once, as the playthrough's frame at
    /// that tick did — the ticks before the scene's window and the window's alike — and nothing else. TF2's skip ran a HUD
    /// frame per 99 packets, which the viewer's HUD heard until B876; until D275 only the 133-tick window was heard
    /// (superseded: `ShowMoment_OnceTheHudExists_AsksTheWindowAtEachWindowTick`). The control: the overlay after the landing
    /// asks at the target.
    /// </summary>
    [Test]
    public void ShowMoment_OnceTheHudExists_AsksTheWindowAtEachTickOfTheHudsReach()
    {
        Window window = new();
        int target = Timeline.FirstTick + 1500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);

        window.Overlay(Timeline.FirstTick);
        window.Asked.Clear();
        window.Seek(target);

        reach.ShouldBe(800, "the control: the defaults' reach is the chat's twelve seconds");

        // Paused: the window runs through the target (review 7 C).
        window.Asked.ShouldBe([.. Enumerable.Range(target - reach, reach + 1)]);
        window.Asked.Clear();
        window.Overlay(target);
        window.Asked.ShouldBe([target]);
    }

    /// <summary>
    /// **A seek's HUD reach is the watcher's own fade times, not the defaults** (D278; D275): `hud_saytext_time` 20 keeps a chat
    /// line twenty seconds (hud_basechat.cpp:37), a `hud_deathnotice_time` of 10 keeps the local player's notice twenty
    /// (doubled, hud_basedeathnotice.cpp:923-931), and a streak banner shows `cl_hud_killstreak_display_time` (tf_hud_deathnotice.cpp:161),
    /// so the seek hears that long before its target. Until D278 the feed's settings were never set in production and every
    /// seek heard the defaults' twelve. The control: each reach is longer than the defaults'.
    /// </summary>
    [TestCase("hud_saytext_time", "20", 20d)]
    [TestCase("scr_centertime", "20", 20d)]
    [TestCase("hud_deathnotice_time", "10", 20d)]
    [TestCase("cl_hud_killstreak_display_time", "22", 22d)]
    public void Seek_AWatcherWithALongerFade_HearsThatFadeBeforeTheTarget(string conVar, string value, double seconds)
    {
        Window window = new() { ClientConVars = name => name == conVar ? value : null };
        int target = Timeline.FirstTick + 1500;
        WindowSettings expected = conVar switch
        {
            "hud_saytext_time" or "scr_centertime" => new WindowSettings(SayTextSeconds: seconds),
            "hud_deathnotice_time" => new WindowSettings(DeathNoticeSeconds: seconds / 2d),
            _ => new WindowSettings { KillStreakSeconds = seconds },
        };
        int reach = WindowReach.HudTicks(expected, Timeline.IntervalPerTick);

        reach.ShouldBeGreaterThan(WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick), "the control: longer than the defaults'");

        window.Overlay(Timeline.FirstTick);
        window.Asked.Clear();
        window.Seek(target);

        window.Asked.ShouldBe([.. Enumerable.Range(target - reach, reach + 1)]);
    }

    /// <summary>
    /// **A seek spread over frames hears its HUD reach a frame's share at a time, and a frame between hears nothing** (D275):
    /// with `SkipsAcrossFrames`, the HUD hears each tick of the one walk, at most `RewindTicksPerFrame` a frame, and an overlay
    /// drawn between batches asks the window nothing — a frame at the transport's tick would be heard out of order. The landing
    /// hears every tick once, in order, as the one-call seek does. The control: the one-call seek asks the same ticks.
    /// </summary>
    [Test]
    public void StepSkip_ASeekSpreadOverFrames_HearsEachTickOfTheHudsReachOnceInOrder()
    {
        int target = Timeline.FirstTick + 1500;
        Window once = new();
        Window spread = new();

        once.Overlay(Timeline.FirstTick);
        once.Asked.Clear();
        once.Seek(target);

        spread.Overlay(Timeline.FirstTick);
        spread.Asked.Clear();
        spread.Frames.SkipsAcrossFrames = true;
        spread.Seek(target);

        int frames = 0;
        int mostInAFrame = 0;

        while (spread.Frames.Skipping)
        {
            int before = spread.Asked.Count;

            spread.Step(0.016f, () => spread.Overlay(target));
            mostInAFrame = Math.Max(mostInAFrame, spread.Asked.Count - before);
            frames++;
        }

        frames.ShouldBeGreaterThan(4, "the control: the seek was spread");
        mostInAFrame.ShouldBeLessThanOrEqualTo(FramePresenter.RewindTicksPerFrame);
        // The last frame's overlay, after its landing, asks at the target once more.
        spread.Asked.ShouldBe([.. once.Asked, target]);
    }

    /// <remarks>
    /// **An opening seek near the demo's start waits for the HUD too** (B966): its HUD reach begins at the demo's first tick, so
    /// the ticks before its scene window are none, and unwaited its first batch was heard by nobody and reached the HUD as one
    /// frame's. The second case is short enough that it landed in the call that began it, and waits now.
    /// </remarks>
    /// <param name="ahead">How far past the first tick the seek lands.</param>
    [TestCase(100)]
    [TestCase(5)]
    public void StepSkip_AnOpeningSeekNearTheStartBeforeTheHud_HearsEveryTick(int ahead)
    {
        int target = Timeline.FirstTick + ahead;
        Window window = new(hud: SchemeHud()) { PlaysFrames = true };

        window.Frames.SkipsAcrossFrames = true;
        window.Seek(target, showsMoments: true);

        while (window.Frames.Skipping)
        {
            window.Step(0.016f, () => window.Overlay(target));
        }

        window.Overlay(target);

        window.Asked.Distinct().ShouldBe(Enumerable.Range(Timeline.FirstTick, ahead + 1));
        window.Frames.HudPreRolls.ShouldBe(1, "heard by the seek's own walk, not by a second one the overlay ran");
    }

    /// <remarks>
    /// **The frame after reverse play is the exact moment, shown before the frame is posed** (B966): the HUD it owes was run by the
    /// overlay, after the camera and the pose, and landed on the overlay's whole tick, so that frame's scene was a whole tick's
    /// and had no pose. It is owed at the frame's start, whichever way reverse stopped.
    /// </remarks>
    [Test]
    public void StepSkip_AfterReversePlayStopsAtAFraction_LandsTheHudOnTheFraction()
    {
        int target = Timeline.FirstTick + 800;
        Window window = new(hud: SchemeHud()) { PlaysFrames = true };

        window.Play(target + 1);
        window.Overlay(target + 1);
        window.HudExact = false;
        window.Play(target + 0.5d);
        window.Overlay(target, reversing: true);
        window.Begin(target + 0.5d).ShouldBeFalse("the control: nothing is owed while reverse play runs");
        window.HudExact = true;

        int preRolls = window.Frames.HudPreRolls;

        window.Begin(target + 0.5d).ShouldBeTrue();
        window.Shown[^1].ShouldBe(target + 0.5d);
        window.Overlay(target);

        window.Shown[^1].ShouldBe(target + 0.5d, "the overlay shows nothing again");
        window.Frames.HudPreRolls.ShouldBe(preRolls + 1);
        window.Begin(target + 0.5d).ShouldBeFalse("once");
    }

    /// <summary>A step back whose HUD is to be exact lands on its own fraction, not on the overlay's whole tick (B966).</summary>
    [Test]
    public void ShowMoment_AStepBackWithAnExactHud_LandsOnTheFraction()
    {
        int target = Timeline.FirstTick + 800;
        Window window = new(hud: SchemeHud()) { PlaysFrames = true };

        window.Play(target + 1);
        window.Overlay(target + 1);

        int preRolls = window.Frames.HudPreRolls;

        window.Play(target + 0.5d);
        window.Overlay(target, reversing: true, AlwaysExact.Instance);

        window.Shown[^1].ShouldBe(target + 0.5d);
        window.Frames.HudPreRolls.ShouldBe(preRolls + 1);
    }

    /// <summary>
    /// **The freeze cam's callouts are handed the drawn list** (D283 group F, round 8, all but GLM): the call site in
    /// `WithFreezeCallouts`. A freeze-cam state with a local player asks
    /// for its callouts, and what `FreezeCalloutSources.Of` is handed is read; the control: outside the freeze cam nothing
    /// is asked.
    /// </summary>
    [Test]
    public void WithFreezeCallouts_WithAHostFrame_HandsTheCalloutsTheHostsList()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            3, string.Empty, damageCustom: 20,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, EntityUpdateType.Delete)]);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        DemoMoments moments = Hosted.On(demo, playback);
        Window window = new(moments);
        window.Moments.Source = moments;
        moments.Run(106, playing: true);
        List<IReadOnlyList<SceneRagdoll>?> handed = [];
        window.Frames.FreezeCalloutsOf = (_, _, corpses, _, _, _, _) =>
        {
            handed.Add(corpses);
            return null;
        };
        ViewFrame frame = new(moments, null, null, 106, 106d, false, false, null, 1280, 720, 0.016f, 0d, true, true, true) { TransportPaused = true };
        HudState freezing = default(HudState) with { HasLocalPlayer = true, ObserverMode = ObserverModes.FreezeCam };

        (window.Frames.WithFreezeCallouts(freezing with { ObserverMode = ObserverModes.Chase }, 106, frame).FreezeCallouts is null)
            .ShouldBeTrue("the control: outside the freeze cam nothing is asked");
        window.Frames.WithFreezeCallouts(freezing, 106, frame).FreezeCallouts.ShouldNotBeNull().Invoke();

        handed.ShouldHaveSingleItem().ShouldBeSameAs(playback.Host.Corpses.All);
    }

    /// <summary>
    /// **Every pre-roll tick in a host frame is a frame of its own** (B876 review 7 D): the seek's batch is posed inside one
    /// host frame, but each tick, before the window or in it, is a playthrough's frame. A cold seek to 1500 and a rewind to
    /// 1400 each start at the HUD's reach before the target and run every tick to it. The control: the seeks ran ticks
    /// before the window.
    /// </summary>
    [Test]
    public void ShowMoment_ASeekInAHostFrame_RunsEveryTickOfItsReachInOrder()
    {
        Window window = new();
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;

        List<double> Seek(int target)
        {
            int before = source.Runs.Count;

            window.Frames.HostFrame(open: true);
            window.Seek(target, showsMoments: true);
            window.Frames.HostFrame(open: false);

            return [.. source.Runs.Skip(before).Select(static run => run.Tick)];
        }

        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        int coldTarget = Timeline.FirstTick + 1500;
        int rewindTarget = Timeline.FirstTick + 1400;

        (rewindTarget - reach).ShouldBeGreaterThan(Timeline.FirstTick, "the control: the reach starts inside the demo");
        reach.ShouldBeGreaterThan(FramePresenter.CameraTicks, "the control: ticks before the window are shown");

        // The rig's frames cover no demo time, so each seek is paused: its window runs through the target, and the landing is
        // the frame after it at the same tick (review 7 C).
        Seek(coldTarget).ShouldBe([.. Ticks(coldTarget - reach, coldTarget), coldTarget], "the cold seek");
        Seek(rewindTarget).ShouldBe([.. Ticks(rewindTarget - reach, rewindTarget), rewindTarget], "the rewind");
    }

    private static IEnumerable<double> Ticks(int from, int to) => Enumerable.Range(from, to - from + 1).Select(static tick => (double)tick);

    /// <summary>
    /// **A paused seek's window runs as playing, and only its landing as paused** (D270; B876 review 7 C): the window's ticks
    /// are the playthrough's played frames, through the target, and the landing — the paused frame after it — is not. The
    /// control: the landing runs paused.
    /// </summary>
    /// <param name="acrossFrames">
    /// Whether the rewind is spread over host frames (B873 review 13, item 4, Fable): `StepSkip` shows the tick posed last
    /// after each batch, which is no frame of the playthrough, so it runs nothing.
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void ShowMoment_APausedRewind_RunsItsWindowAsPlayingAndItsLandingPaused(bool acrossFrames)
    {
        Window window = new();
        int target = Timeline.FirstTick + 300;
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;
        window.Frames.SkipsAcrossFrames = acrossFrames;

        void Rewind(int to)
        {
            window.Seek(to, showsMoments: true, playing: false);

            for (int frame = 0; frame < 50; frame++)
            {
                window.Step(0.016f);
            }
        }

        Rewind(Timeline.FirstTick + 400);
        int before = source.Runs.Count;
        Rewind(target);
        List<(double Tick, bool Playing)> runs = [.. source.Runs.Skip(before)];

        runs[^1].ShouldBe((target, false), "the control: the landing is paused");
        runs[..^1].ShouldBe([.. Ticks(Timeline.FirstTick, target).Select(static tick => (tick, true))], "the HUD's reach is longer than the demo so far");
    }

    /// <summary>
    /// **An event takes the world and flags its host stamped on it** (<see cref="SceneGameEvent.World"/>,
    /// <see cref="SceneGameEvent.Vision"/>, D283 group G). The control: one no host read carries no world and is refused,
    /// since the demo's lookup at its tick is gone (D295).
    /// </summary>
    /// <param name="hostRead">Whether a host read the event.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ResolveFrame_AnEvent_TakesItsHostsWorldAndStamp(bool hostRead)
    {
        SceneGameEvent fired = new(Timeline.FirstTick + 5, "object_destroyed", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>())
        {
            Read = 0,
            Vision = 8,
            World = hostRead ? new EventWorld(12.5f, [], SceneGameRules.Unsent, 3) : null,
        };

        if (!hostRead)
        {
            Should.Throw<ArgumentException>(() => HudEventFeed.ResolveFrame([fired], "cp_test"));
            return;
        }

        HudGameEvent heard = HudEventFeed.ResolveFrame([fired], "cp_test").Single();

        (heard.LocalVisionFlags, heard.CurTime, heard.LocalPlayerIndex).ShouldBe((8, 12.5f, 3));
    }

    /// <summary>
    /// **End to end through the production source: a seek's event hears the playthrough** (D270, above Valve; B876): a POV
    /// demo writes two packets a tick; the game rules turn Halloween on at tick 20 and off at 110 (`m_nMapHolidayType`,
    /// `c_tf_player.cpp:8092-8095`), and an `object_destroyed` at 85 (`tf_hud_deathnotice.cpp:790`) resolves, after a seek
    /// to the last tick, with what the playthrough one frame a tick drew at 84: Halloween, which neither the landing's drawn
    /// 0 nor a lost wiring's fallback 0 can fake. `FramePresenter` over `DemoMoments` and its host, as production binds
    /// them, no stub: each tick of the seek's HUD reach is a host frame whose `OnRenderStart` computed the flags the event
    /// is stamped with (D283 group G). Red with the host given no install (no flags: 0). Superseded: the skip's loop ends at commands 99, 198, 297 and their command counts
    /// (B873 review 13, items 1 and 5; `ShowMoment_ASkipsFrames_CarryTheirLoopsCommandCounts`).
    /// </summary>
    /// <param name="rewind">
    /// Whether the seek is a rewind from the last tick to 105, where the holiday is still on, rather than a seek from the
    /// first to the last: the host restores a checkpoint before the HUD's reach and walks it again.
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void ShowMoment_ASeekOverTwoPacketsATick_HearsItsEventAsThePlaythroughDid(bool rewind)
    {
        const int holidayOnFrame = 20;
        const int holidayOffFrame = 200;
        const int eventFrame = 150;
        (int, int, float[], float?, int?)[] frames = [.. Enumerable.Range(0, 320).Select(frame => (10 + (frame / 2), 1, Array.Empty<float>(), (float?)null, (int?)null))];
        WeaponModels weapons = new(static _ => null, NullLogger.Instance) { Clock = static () => new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Local) };
        StudioModelFacts facts = new(static _ => null, weapons);
        byte[] demo = SyntheticAnimatingProp.Weapon(
                ["", "models/weapons/w_models/w_medigun.mdl"],
                new TfWeaponSpec
                {
                    OwnerClass = 5,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    MapHolidayType = frame => frame switch
                    {
                        holidayOnFrame => TfHolidays.Halloween,
                        holidayOffFrame => 0,
                        _ => null,
                    },
                    GameEventAt = (eventFrame, "object_destroyed"),
                },
                frames);
        DemoMoments whole = Hosted.Build(demo);
        Window window = new(whole);
        DemoMoments source = window.HostedBy(demo, facts);
        const int last = 10 + (319 / 2);
        int target = rewind ? 105 : last;
        List<(string, int)> heard = [];

        window.Overlay(whole.FirstTick);

        if (rewind)
        {
            window.Seek(last, showsMoments: true);
            window.Overlay(last);
        }

        window.Seek(target, showsMoments: true, afterEachShow: () => heard.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags))));
        window.Overlay(target);
        heard.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags)));

        window.ShouldSatisfyAllConditions(
            () => heard.Distinct().ShouldBe([("object_destroyed", VisionModels.HalloweenFlag)]),
            () => source.Vision.ShouldNotBeNull().Vision.ShouldBe(rewind ? VisionModels.HalloweenFlag : 0, "the control: the landing draws the holiday as it stands there"),
            () => source.Playback.ShouldNotBeNull().Host.PlaybackTick.ShouldBe(target, "the control: the host walked to the landing"));
    }

    /// <summary>
    /// **A chat line inside a seek's window is drawn at the playthrough's fade stage** (D270, above Valve; B876 fix 10): a
    /// `SayText` at `FirstTick + 100` is 700 ticks, 10.5 s, old at `+ 800` — inside `hud_saytext_time`'s 12 s and in its last
    /// 2.5 s (`InsertFade`, hud_basechat.cpp), so a playthrough one played frame a tick at 1x, its wall clock moving a tick a
    /// frame, draws it at (12 - 10.5) / 2.5 × 255 = 153. A playing seek to `+ 800` draws the same whether its HUD frames took
    /// no wall time or two seconds each (<paramref name="slow"/>): a line's age is demo time since it printed, never the
    /// seek's. Red before the fix: the line replayed at the seek's own wall time, fresh (255) or, slow, long faded (none).
    /// </summary>
    /// <param name="slow">Whether each HUD frame of the seek takes two seconds of wall time.</param>
    /// <param name="serverPause">
    /// Whether the server pauses for 200 of the line's 700 ticks (B876 review 10, Grok's server-pause ageing, judged false): a
    /// recording's demo ticks run on through a pause — only the client's tick is held (`ClientClock.PausedTicksAt`,
    /// `CL_ReadPackets`' `!cl.IsPaused()`) — so a playthrough at 1x spends the pause's wall time in demo ticks, and the seek's
    /// demo-time clock already counts it: the same 153.
    /// </param>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Seek_AChatLineInsideTheWindow_IsDrawnAtThePlaythroughsFadeStage(bool slow, bool serverPause)
    {
        int target = Timeline.FirstTick + 800;
        byte[] body = [0, .. "hi\0"u8, 1];
        (int Tick, INetMessage[] Messages) line = (target - 700, [new UserMessage(SceneUserMessage.SayText, "SayText", body.Length * 8, Body: body)]);
        DemoMoments whole = WithMessagesAt(serverPause
            ? [line, (target - 500, [new SetPauseMessage(true)]), (target - 300, [new SetPauseMessage(false)])]
            : [line]);

        Hosted.At(Hosted.DemoOf(whole).ShouldNotBeNull(), target - 400).Paused.ShouldBe(serverPause, "the control: the window runs through a pause");

        Window played = new(whole, hud: SchemeHud()) { PlaysFrames = true };

        for (int tick = whole.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - whole.FirstTick) * (double)whole.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        List<(string Text, int Alpha)> playthrough = played.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();

        Window sought = new(whole, hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };

        sought.Overlay(whole.FirstTick);

        if (slow)
        {
            sought.InAsk = _ => sought.Wall += 2d;
        }

        sought.Seek(target);
        sought.Overlay(target);

        List<(string Text, int Alpha)> seek = sought.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();

        Hosted.At(Hosted.DemoOf(whole).ShouldNotBeNull(), target).HudHeard.Messages.ShouldHaveSingleItem().Tick.ShouldBe(target - 700, "the control: the demo carries the line");
        playthrough.ShouldContain(("\nhi", 153),"the control: the playthrough draws the line in its fade");
        seek.ShouldBe(playthrough);
    }

    /// <summary>
    /// The line a server prints in the middle of the screen (`HUD_PRINTCENTER`, B1309) is up for `scr_centertime`'s five seconds after it came, where a seek lands
    /// inside them, and gone after them and before it.
    /// </summary>
    [Test]
    public void Seek_AroundACenterPrint_HasItForItsFiveSeconds()
    {
        int line = Timeline.FirstTick + 500;
        byte[] body = [4, .. "no\0\0\0\0\0"u8];
        Window window = new(WithMessagesAt((line, [new UserMessage(SceneUserMessage.TextMsg, "TextMsg", body.Length * 8, Body: body)])), hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };
        window.Overlay(Timeline.FirstTick);

        (At(line + 100), At(line + 700), At(line + 300), At(line - 200)).ShouldBe(("no", null, "no", null));

        string? At(int tick)
        {
            window.Seek(tick);
            window.Overlay(tick);
            TfCenterPrint print = window.Frames.Tools.ShouldNotBeNull().CenterPrint;
            return print.Visible ? print.Text : null;
        }
    }

    /// <summary>
    /// **A rewind to before a chat line draws it no more** (D270, above Valve; B876 fix 10): played to 100 ticks after the
    /// line, it is drawn whole; a seek back to 300 before it lands where the playthrough has printed nothing, so the history
    /// is empty (B1012; until then it held the line at alpha 0). `Clear` never empties the history, so before the fix the
    /// line kept its fade on the clock it was printed by. The control: drawn before the rewind.
    /// </summary>
    [Test]
    public void Seek_BackBeforeAChatLine_DrawsTheLineNoMore()
    {
        int line = Timeline.FirstTick + 500;
        Window window = new(WithAChatLineAt(line), hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };

        for (int tick = line - 10; tick <= line + 100; tick++)
        {
            window.Wall += Timeline.IntervalPerTick;
            window.Play(tick);
            window.Overlay(tick);
        }

        List<(string Text, int Alpha)> before = window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();

        window.Seek(line - 300);
        window.Overlay(line - 300);

        before.ShouldBe([("\nhi", 255)], "the control: drawn before the rewind");
        window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns().ShouldBeEmpty();
    }

    /// <summary>
    /// **A seek to the demo's first tick leaves no chat** (B1012): it has no pre-roll, so its own overlay is the HUD's reset.
    /// The control: the line drawn before it.
    /// </summary>
    [Test]
    public void Seek_ToTheFirstTickAfterAChatLine_DrawsNoLine()
    {
        int line = Timeline.FirstTick + 100;
        Window window = new(WithAChatLineAt(line), hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };

        for (int tick = line - 10; tick <= line + 10; tick++)
        {
            window.Wall += Timeline.IntervalPerTick;
            window.Play(tick);
            window.Overlay(tick);
        }

        List<(string Text, int Alpha)> before = window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();

        window.Seek(Timeline.FirstTick, showsMoments: true);
        window.Overlay(Timeline.FirstTick);

        before.ShouldBe([("\nhi", 255)], "the control: drawn before the seek");
        window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns().ShouldBeEmpty();
    }

    /// <summary>
    /// **A seek back after one no frame landed draws the playthrough's chat** (D270, above Valve; B1012): a drag of the slider
    /// or two jumps in one frame seeks past a line and then to before it, with no HUD frame between. The landing draws the
    /// line said before the target and none from after it, over the older lines the playthrough's history still holds, faded;
    /// and the HUD's clock lands a reach after the first seek's landing, never on it, so nothing else heard there lives on.
    /// </summary>
    /// <param name="dropped">Whether the first seek is dropped before its landing rather than landed unseen.</param>
    [Test]
    public void Seek_AfterOneNoFrameLanded_DrawsThePlaythroughsChat([Values] bool dropped)
    {
        int target = Timeline.FirstTick + 1700;
        DemoMoments whole = WithMessagesAt(
        [
            .. new[] { (100, "a"), (200, "b"), (900, "first heard"), (1600, "c"), (1800, "future"), (1900, "end") }.Select(static line =>
            {
                byte[] body = [0, .. System.Text.Encoding.UTF8.GetBytes(line.Item2), 0, 1];

                return (Timeline.FirstTick + line.Item1, new INetMessage[] { new UserMessage(SceneUserMessage.SayText, "SayText", body.Length * 8, Body: body) });
            }),
        ]);
        Window played = new(whole, hud: SchemeHud()) { PlaysFrames = true };

        for (int tick = whole.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - whole.FirstTick) * (double)whole.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        Window sought = new(whole, hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };
        double reach = WindowReach.HudTicks(new WindowSettings(), whole.IntervalPerTick) * (double)whole.IntervalPerTick;

        sought.Overlay(whole.FirstTick);

        bool droppedUnderWay = false;

        sought.Seek(target + 190, showsMoments: true, afterEachShow: () =>
        {
            if (dropped && sought.Frames.Skipping && FadedRuns(sought).Contains(("\nfuture", 255)))
            {
                droppedUnderWay = true;
                sought.Frames.DropSkip();
            }
        });

        FadedRuns(sought).ShouldContain(("\nfuture", 255), "the control: the first seek heard the line");
        (droppedUnderWay, sought.Frames.Skipping).ShouldBe((dropped, false), "the control: dropped under way, or landed");

        sought.Seek(target, showsMoments: true);
        sought.Overlay(target);

        // The one on the pre-roll's first tick is the reset frame's own and in the carry too, and is said once.
        (target - WindowReach.HudTicks(new WindowSettings(), whole.IntervalPerTick)).ShouldBe(Timeline.FirstTick + 900, "the control");
        FadedRuns(played).ShouldBe([("\na", 0), ("\nb", 0), ("\nfirst heard", 0), ("\nc", 255)], "the control: the playthrough keeps its faded lines");
        FadedRuns(sought).ShouldBe(FadedRuns(played));
        ((double)sought.Frames.Hud.ShouldNotBeNull().Viewport.State.RealTime).ShouldBe(2d * reach, 0.01d);

        // What the team bar and the payload bar tell a seek by (B1015, B1016); opening at the first tick is none.
        (sought.Frames.Hud.Viewport.Seeks, sought.Frames.Hud.Viewport.PreRolls).ShouldBe((2, false));

        static List<(string Text, int Alpha)> FadedRuns(Window window) => window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();
    }

    /// <summary>
    /// **A seek asks the window about its HUD pre-roll's ticks and none before them** (D275): the state no reach bounds, the
    /// spectator item walk among it, comes from the host's carry (<see cref="HudCarry"/>; D283 group G), not from a replay of
    /// earlier ticks.
    /// </summary>
    [Test]
    public void ShowMoment_ASeekWithTheHudHearing_AsksOnlyItsPreRollsTicks()
    {
        Window window = new(hud: SchemeHud());
        int target = Timeline.FirstTick + 2500;
        int first = target - WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);

        window.Overlay(Timeline.FirstTick);
        window.Asked.Clear();
        window.Seek(target);

        first.ShouldBeGreaterThan(Timeline.FirstTick, "the control: there are ticks before the pre-roll");
        window.Asked.Distinct().ShouldBe(Enumerable.Range(first, target - first + 1));
    }

    /// <summary>
    /// **A reverse-play frame runs no HUD pre-roll** (D276, above Valve; B876 fix 17): under the default policy each step back is
    /// the cheap reset — the window is asked about the frame's own tick only and no pre-roll begins. The control: the same step
    /// back with reverse play not running (paused, stepped) runs the pre-roll over the HUD's reach. Red with the reset's policy ignored: every frame pre-rolls.
    /// </summary>
    [Test]
    public void Overlay_AReversePlayFrame_RunsNoHudPreRoll()
    {
        int target = Timeline.FirstTick + 2500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        Window reversing = new(hud: SchemeHud());
        Window stepped = new(hud: SchemeHud());

        foreach (Window window in new[] { reversing, stepped })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
            window.Asked.Clear();
        }

        int preRolls = reversing.Frames.HudPreRolls;

        reversing.Overlay(target - 1, reversing: true);
        stepped.Overlay(target - 1);

        reversing.Frames.HudPreRolls.ShouldBe(preRolls);
        // Its own tick only; a reset frame asks its tick more than once on this base (the seek tests' `first, first, first`).
        reversing.Asked.Distinct().ShouldBe([target - 1]);
        stepped.Frames.HudPreRolls.ShouldBe(preRolls + 1, "the control: a step back with reverse play not running pre-rolls once");
        stepped.Asked.ShouldContain(target - 1 - reach, "the control: the pre-roll's first tick");
    }

    /// <summary>
    /// **A HUD pre-roll that throws partway is run again by the next frame** (D276 review, the owner: *"Should we maybe make our
    /// program tell us if that happens so its not silent"*): the throw reaches the viewer's unhandled-exception log with its
    /// stack, and the HUD it left half-built is not kept — the next frame at the same tick pre-rolls from the reach again. The
    /// control: the same frames with no throw pre-roll once. Red with the pre-roll's failure not marking the HUD approximate.
    /// </summary>
    [Test]
    public void Overlay_AHudPreRollThatThrew_IsRunAgainByTheNextFrame()
    {
        int target = Timeline.FirstTick + 2500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        Window threw = new(hud: SchemeHud());
        Window control = new(hud: SchemeHud());

        foreach (Window window in new[] { threw, control })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
        }

        threw.InAsk = tick => _ = tick == target - 1 - reach + 10 ? throw new InvalidOperationException("a pre-roll fails") : 0;
        Should.Throw<InvalidOperationException>(() => threw.Overlay(target - 1));
        threw.InAsk = null;
        control.Overlay(target - 1);

        int threwRolls = threw.Frames.HudPreRolls;
        int controlRolls = control.Frames.HudPreRolls;

        threw.Overlay(target - 1);
        control.Overlay(target - 1);

        control.Frames.HudPreRolls.ShouldBe(controlRolls, "the control: a finished pre-roll is not run again");
        threw.Frames.HudPreRolls.ShouldBe(threwRolls + 1);
    }

    /// <summary>
    /// **A HUD pre-roll that throws every time is retried once, not on every frame** (review 2 of the retry): a throw the data
    /// makes each time would otherwise throw, log and drain the log on every frame. Three frames after the first failure run
    /// one pre-roll between them, the retry. Red with the retry unlatched: each frame pre-rolls and throws.
    /// </summary>
    [Test]
    public void Overlay_AHudPreRollThatAlwaysThrows_IsRetriedOnce()
    {
        int target = Timeline.FirstTick + 2500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        Window window = new(hud: SchemeHud());

        window.Overlay(Timeline.FirstTick);
        window.Overlay(target);
        window.InAsk = tick => _ = tick == target - 1 - reach + 10 ? throw new InvalidOperationException("a pre-roll fails") : 0;
        Should.Throw<InvalidOperationException>(() => window.Overlay(target - 1));

        int preRolls = window.Frames.HudPreRolls;
        int throws = 0;

        for (int frame = 0; frame < 3; frame++)
        {
            try
            {
                window.Overlay(target - 1);
            }
            catch (InvalidOperationException)
            {
                throws++;
            }
        }

        window.Frames.HudPreRolls.ShouldBe(preRolls + 1);
        throws.ShouldBe(1);
    }

    /// <summary>
    /// **A reverse frame that throws does not leave its cheap reset to the next frame** (D276 review): the frame after reverse
    /// stops runs the pre-roll, though the reverse frame before it threw. The control: the same stop frame with no throw.
    /// </summary>
    [Test]
    public void Overlay_AReverseFrameThatThrew_LeavesTheStopFramesPreRoll()
    {
        int target = Timeline.FirstTick + 2500;
        Window threw = new(hud: SchemeHud());
        Window control = new(hud: SchemeHud());

        foreach (Window window in new[] { threw, control })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
        }

        threw.InAsk = _ => throw new InvalidOperationException("a reverse frame fails");
        Should.Throw<InvalidOperationException>(() => threw.Overlay(target - 1, reversing: true));
        threw.InAsk = null;
        control.Overlay(target - 1, reversing: true);

        int threwRolls = threw.Frames.HudPreRolls;
        int controlRolls = control.Frames.HudPreRolls;

        threw.Overlay(target - 1);
        control.Overlay(target - 1);

        control.Frames.HudPreRolls.ShouldBe(controlRolls + 1, "the control: the stop frame pre-rolls");
        threw.Frames.HudPreRolls.ShouldBe(threwRolls + 1);
    }

    /// <summary>
    /// **`demo_reverse_hud_exact 1` runs the pre-roll on every reverse-play frame** (D276's alternative, kept: the owner asked
    /// for the choice to be swappable): `AlwaysExact` pre-rolls each of three steps back, against the default's none.
    /// Red with the overlay reading the default whatever it is handed.
    /// </summary>
    [Test]
    public void Overlay_ReversePlayUnderAlwaysExact_RunsAPreRollEveryFrame()
    {
        int target = Timeline.FirstTick + 2500;
        Window exact = new(hud: SchemeHud());
        Window cheap = new(hud: SchemeHud());

        foreach (Window window in new[] { exact, cheap })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
        }

        int preRolls = exact.Frames.HudPreRolls;

        for (int step = 1; step <= 3; step++)
        {
            exact.Overlay(target - step, reversing: true, AlwaysExact.Instance);
            cheap.Overlay(target - step, reversing: true, ExactWhenStopped.Instance);
        }

        exact.Frames.HudPreRolls.ShouldBe(preRolls + 3);
        cheap.Frames.HudPreRolls.ShouldBe(preRolls, "the control: the default runs none while reversing");
    }

    /// <summary>
    /// **The first frame after reverse play stops is the playthrough's** (D276; D275's oracle): a chat line 700 ticks before
    /// the target is drawn at 153 by a playthrough one played frame a tick (`Seek_AChatLineInsideTheWindow_IsDrawnAtThePlaythroughsFadeStage`).
    /// Reversing from 20 ticks past the target down to it, the cheap reset leaves the line drawn at 20 ticks past fading on
    /// the wall clock (the control: reverse frames are not exact); the first frame after reverse stops, paused at the target, runs the pre-roll once — reset or
    /// not, the tick unchanged — and draws the playthrough's 153. Red with the
    /// stop frame not owing the pre-roll: it keeps 255.
    /// </summary>
    [Test]
    public void Overlay_TheFrameAfterReversePlayStops_DrawsThePlaythroughsChat()
    {
        int target = Timeline.FirstTick + 800;
        DemoMoments whole = WithAChatLineAt(target - 700);
        Window played = new(whole, hud: SchemeHud()) { PlaysFrames = true };

        for (int tick = whole.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - whole.FirstTick) * (double)whole.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        List<(string Text, int Alpha)> playthrough = played.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();
        Window reversed = new(whole, hud: SchemeHud()) { Wall = 0d };

        reversed.Overlay(whole.FirstTick);
        reversed.Overlay(target + 20);

        for (int tick = target + 19; tick >= target; tick--)
        {
            reversed.Wall += whole.IntervalPerTick;
            reversed.Overlay(tick, reversing: true);
        }

        // The history keeps a line once printed, at alpha 0 when gone (`Seek_BackBeforeAChatLine_DrawsTheLineNoMore`): what is drawn is the rest.
        List<(string Text, int Alpha)> reversing = Drawn(reversed);
        int preRolls = reversed.Frames.HudPreRolls;

        reversed.Overlay(target);

        playthrough.ShouldBe([("\nhi", 153)], "the control: the playthrough draws the line in its fade");
        reversing.ShouldHaveSingleItem().Alpha.ShouldBeLessThan(153, "the control: reverse frames are not exact, the line fading on as drawn");
        reversed.Frames.HudPreRolls.ShouldBe(preRolls + 1);
        Drawn(reversed).ShouldBe(playthrough);

        reversed.Overlay(target);

        reversed.Frames.HudPreRolls.ShouldBe(preRolls + 1, "once: the next frame reads on");

        static List<(string Text, int Alpha)> Drawn(Window window) =>
            [.. window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns().Where(run => run.Alpha > 0)];
    }

    /// <summary>
    /// **A HUD chosen while a demo plays is the HUD of the next frame** (B1062), wholly: its scheme's fonts, its icons and none of the first one's, and
    /// what the first one had on it, a chat line in its fade and a line of the kill feed. TF2 starts anew for it. The first one's fonts and font
    /// files are given back to Windows.
    /// </summary>
    [Test]
    public void Overlay_AfterAnotherHudIsChosen_IsWhollyThatHudWithTheSameChatAndFeed()
    {
        int target = Timeline.FirstTick + 300;
        Window window = Watched(target, NamedHud("first"));

        VguiHud before = window.Frames.Hud.ShouldNotBeNull();
        Has(before).ShouldBe(["font first", "icon first"], "the control");
        List<(string Text, int Alpha)> chat = Drawn(before);
        chat.ShouldHaveSingleItem().Text.ShouldContain("hi");
        (string, float)[] feed = Feed(before);
        feed.Length.ShouldBe(1);
        window.Gdi.Files.ShouldHaveSingleItem().ShouldContain("first");
        int fonts = window.Gdi.Held;
        fonts.ShouldBeGreaterThan(0);
        window.Overlay(target);
        window.Frames.Hud.ShouldBeSameAs(before, "the control: with the same choice it is the same HUD");

        window.Game!.ChosenHud = NamedHud("second");
        window.Overlay(target);

        VguiHud after = window.Frames.Hud.ShouldNotBeNull();
        Has(after).ShouldBe(["font second", "icon second"]);
        Drawn(after).ShouldBe(chat);
        Feed(after).ShouldBe(feed);
        window.Gdi.Files.ShouldHaveSingleItem().ShouldContain("second");
        window.Gdi.Held.ShouldBe(fonts, "the first one's are given back");
        int preRolls = window.Frames.HudPreRolls;
        window.Overlay(target);
        window.Frames.Hud.ShouldBeSameAs(after);
        window.Frames.HudPreRolls.ShouldBe(preRolls, "once");

        static string[] Has(VguiHud hud) =>
        [
            .. new[] { "first", "second" }.Where(name => hud.Viewport.Context!.GetFont(name, proportional: true) is not null).Select(static name => "font " + name),
            .. new[] { "first", "second" }.Where(name => hud.Viewport.Icons!.GetIcon(name) is not null).Select(static name => "icon " + name),
        ];

        static List<(string Text, int Alpha)> Drawn(VguiHud hud) => [.. hud.Chat.History.FadedRuns().Where(run => run.Alpha > 0)];

        static (string, float)[] Feed(VguiHud hud) => [.. hud.DeathNotice.Notices.Select(static notice => (notice.Icon, notice.CreationTime))];
    }

    /// <summary>A HUD chosen while a seek runs waits for its landing: the seek's pre-roll is the first one's, which a frame between shows from its own files.</summary>
    [Test]
    public void Overlay_AHudChosenDuringASeek_WaitsForTheLanding()
    {
        int target = Timeline.FirstTick + 1500;
        Window window = new(hud: NamedHud("first"));
        window.Overlay(Timeline.FirstTick);
        VguiHud before = window.Frames.Hud.ShouldNotBeNull();
        window.Frames.SkipsAcrossFrames = true;
        window.Seek(target);
        window.Game!.ChosenHud = NamedHud("second");
        int frames = 0;

        while (window.Frames.Skipping)
        {
            window.Frames.Hud.ShouldBeSameAs(before, $"{frames} frames on");
            before.Viewport.Context!.Read!("resource/second.ttf").ShouldBeNull("it reads its own files");
            window.Step(0.016f, () => window.Overlay(target));
            frames++;
        }

        frames.ShouldBeGreaterThan(4, "the control: the seek was spread");
        window.Overlay(target);
        window.Frames.Hud.ShouldNotBeNull().Viewport.Context!.GetFont("second", proportional: true).ShouldNotBeNull();
    }

    /// <summary>
    /// **A paused frame stays the picture it was when the window changes size** (D279, B1060): a new size's `ResetHUD` takes down the freeze panel,
    /// which only its event puts up, so a paused HUD is made again as a seek to its tick would. Playing, the panel goes, as in TF2.
    /// </summary>
    /// <param name="paused">Whether the viewer is paused.</param>
    /// <param name="minMode">Whether `cl_hud_minmode` is turned rather than the size changed; known a frame late.</param>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Overlay_ANewSizeWhilePaused_KeepsWhatTheHudShowed(bool paused, bool minMode) => ANewSize(paused, minMode, spread: false);

    /// <summary>
    /// The viewer spreads it over frames, none of which is drawn: its window poses the last two seconds again. Played on before the size has settled,
    /// none is owed.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void StepSkip_ANewSizeWhilePaused_WorksUnseenOverFrames(bool staysPaused)
    {
        Window window = ANewSize(paused: true, minMode: false, spread: true, staysPaused);

        if (!staysPaused)
        {
            window.Frames.WorksUnseen.ShouldBeFalse();
            window.Frames.Hud.ShouldNotBeNull().FreezePanel.Visible.ShouldBeFalse("TF2's own answer");
        }
    }

    /// <summary>An edge held still in the middle of a drag, with frames going on (B1020), owes nothing until it is let go.</summary>
    [Test]
    public void HoldHudSettle_AnEdgeHeldStill_WaitsUntilItIsLetGo()
    {
        int target = Timeline.FirstTick + 800;
        Window window = Watched(target, SchemeHud());
        window.ViewerPaused = true;
        window.Overlay(target);
        window.Size = (1920, 1080);
        window.Overlay(target);
        window.Seconds += FramePresenter.HudSettleSeconds + 1;

        window.Frames.HoldHudSettle();
        window.Begin(target).ShouldBeFalse("held");

        window.Seconds += FramePresenter.HudSettleSeconds + 0.01;
        window.Begin(target).ShouldBeTrue("let go");
        window.Seconds += 1;
        window.Frames.HoldHudSettle();
        window.Begin(target).ShouldBeFalse("and nothing is owed again");
    }

    private static Window ANewSize(bool paused, bool minMode, bool spread, bool staysPaused = true)
    {
        int target = Timeline.FirstTick + 800;
        Window window = Watched(target, SchemeHud());
        window.ViewerPaused = paused;
        window.Overlay(target);
        window.Frames.Hud.ShouldNotBeNull().FreezePanel.Visible.ShouldBeTrue("the control: its event put it up");
        int preRolls = window.Frames.HudPreRolls;

        if (minMode)
        {
            window.ClientConVars = static name => name == "cl_hud_minmode" ? "1" : null;
        }
        else
        {
            window.Size = (1920, 1080);
        }

        // At once with the new size, reset as TF2's is; an edge dragged gives a size every frame, and none of them owes a pre-roll yet.
        window.Overlay(target);
        window.Frames.Hud.FreezePanel.Visible.ShouldBeFalse();
        window.Seconds += FramePresenter.HudSettleSeconds - 0.01;
        window.Begin(target).ShouldBeFalse("the size may still change");
        window.Overlay(target);
        window.Frames.HudPreRolls.ShouldBe(preRolls);

        window.Seconds += 0.02;
        window.ViewerPaused = paused && staysPaused;
        window.Frames.SkipsAcrossFrames = spread;
        window.Begin(target).ShouldBe(paused && staysPaused);

        if (!staysPaused)
        {
            window.ViewerPaused = true;
            window.Begin(target).ShouldBeFalse("and pausing again owes nothing new");
            return window;
        }

        int frames = 0;
        while (window.Frames.Skipping)
        {
            window.Frames.WorksUnseen.ShouldBeTrue();
            window.Begin(target).ShouldBeTrue();
            frames++;
        }

        (frames > 1).ShouldBe(spread);
        window.Frames.WorksUnseen.ShouldBeFalse();
        window.Overlay(target);
        window.Frames.Hud.FreezePanel.Visible.ShouldBe(paused);
        window.Frames.HudPreRolls.ShouldBe(preRolls + (paused ? 1 : 0));

        window.Seconds += 1;
        window.Begin(target).ShouldBeFalse();
        window.Overlay(target);
        window.Frames.HudPreRolls.ShouldBe(preRolls + (paused ? 1 : 0), "once");
        return window;
    }

    /// <summary>
    /// A demo watched from its start to a tick, a frame a tick: a chat line, a line of the kill feed and the freeze panel up. This demo's events are at a
    /// curtime of 0, so the feed keeps its line for the first six seconds alone.
    /// </summary>
    private static Window Watched(int target, string hud)
    {
        byte[] line = [0, .. "hi\0"u8, 1];
        DemoMoments whole = WithMessagesAt(
            (target - 200, [new UserMessage(SceneUserMessage.SayText, "SayText", line.Length * 8, Body: line)]),
            (target - 100,
            [
                new GameEventListMessage(
                [
                    new GameEventDefinition(1, "special_score", [new GameEventField("player", GameEventValueType.Short)]),
                    new GameEventDefinition(2, "show_freezepanel", [new GameEventField("killer", GameEventValueType.Short)]),
                ]),
                new GameEventMessage(1, "special_score", new Dictionary<string, object?> { ["player"] = (short)1 }),
                new GameEventMessage(2, "show_freezepanel", new Dictionary<string, object?> { ["killer"] = (short)1 }),
            ]));
        Window window = new(whole, hud: hud) { PlaysFrames = true };

        for (int tick = whole.FirstTick; tick <= target; tick++)
        {
            window.Wall = (tick - whole.FirstTick) * (double)whole.IntervalPerTick;
            window.Play(tick);
            window.Overlay(tick);
        }

        return window;
    }

    /// <summary>
    /// **A picture whose material reckons from frame to frame is after a seek what the playthrough has** (B1326, D270), and stays so while paused (D279):
    /// this one goes half the way to the clock at each frame, so it is behind it by what the frames before were. From the HUD's own files, through the
    /// presenter. Red without the frames the seek passes, and with the HUD's list given no materials.
    /// </summary>
    [Test]
    public void Seek_AMaterialThatReckonsFromFrameToFrame_DrawsThePlaythroughs()
    {
        int target = Timeline.FirstTick + 400;
        string hud = SchemeHud("proxies");
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(hud, "materials", "vgui"));
        System.IO.File.WriteAllText(System.IO.Path.Combine(hud, "materials", "vgui", "lags.vmt"), """
            "UnlitGeneric"
            {
                $basetexture vgui/white $vertexcolor 1 $vertexalpha 1 $t 0.0 $x 0.0 $half 0.5 $scale 0.05
                Proxies
                {
                    CurrentTime { resultVar $t }
                    Add { srcVar1 $x srcVar2 $t resultVar $x }
                    Multiply { srcVar1 $x srcVar2 $half resultVar $x }
                    Multiply { srcVar1 $x srcVar2 $scale resultVar $alpha }
                }
            }
            """);
        DemoMoments whole = WithMessagesAt();
        Window played = new(whole, hud: hud) { PlaysFrames = true };
        float playthrough = 0f;

        for (int tick = whole.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - whole.FirstTick) * (double)whole.IntervalPerTick;
            played.Play(tick);
            playthrough = Drawn(played.Overlay(tick));
        }

        Window sought = new(whole, hud: hud) { PlaysFrames = true, Wall = 0d };
        Drawn(sought.Overlay(whole.FirstTick));
        sought.Seek(target, showsMoments: true);
        sought.Frames.FinishSkip();
        float landed = Drawn(sought.Overlay(target));

        float clock = sought.Frames.HudStateAt(target).CurTime * 0.05f;
        playthrough.ShouldBe(clock - (whole.IntervalPerTick * 0.05f), 1e-5f, "the control: it is a tick behind the clock");
        landed.ShouldBe(playthrough, 1e-6f);
        sought.ViewerPaused = true;
        Drawn(sought.Overlay(target)).ShouldBe(landed, "the frame drawn again");

        static float Drawn(VguiDrawList? list)
        {
            VguiPanel panel = new(null, "Panel") { Wide = 50, Tall = 30 };
            VguiLayout.InternalSolveTraverse(panel);
            list.ShouldNotBeNull().PushMakeCurrent(panel, false);
            list.DrawSetColor((255, 255, 255, 255));
            list.DrawSetTexture("vgui/lags");
            list.DrawTexturedRect(0, 0, 10, 10);
            list.PopMakeCurrent(panel);
            return list.Quads[^1].Modulation.ShouldNotBeNull().W;
        }
    }

    /// <summary>A HUD with a font, a font file and an icon of its name.</summary>
    private static string NamedHud(string name)
    {
        string folder = SchemeHud("named-" + name);
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "scripts"));
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(folder, "resource", "ClientScheme.res"),
            $$"""
            Scheme
            {
                Colors { } Borders { }
                Fonts { "{{name}}" { "1" { "name" "Tahoma" "tall" "12" } } }
                CustomFontFiles { "1" "resource/{{name}}.ttf" }
            }
            """);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "resource", name + ".ttf"), []);
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(folder, "scripts", "hud_textures.txt"),
            $$""" "sprites/640_hud" { TextureData { "{{name}}" { "font" "{{name}}" "character" "a" } } } """);
        return folder;
    }

    /// <summary>
    /// **`demo_reverse_hud_exact` picks the policy** (D276): unset or 0 is `ExactWhenStopped`, 1 is `AlwaysExact`, and it is
    /// ours — declared, the watcher's, default 0.
    /// </summary>
    /// <param name="value">The watcher's value, or null where unset.</param>
    /// <param name="exact">Whether `AlwaysExact` is picked.</param>
    [TestCase(null, false)]
    [TestCase("0", false)]
    [TestCase("1", true)]
    public void For_DemoReverseHudExact_PicksThePolicy(string? value, bool exact)
    {
        EngineConVar declared = EngineConVars.ByName(ReverseHudPolicies.ConVarName);

        declared.Default.ShouldBe("0");
        declared.Replicated.ShouldBeFalse("a watcher's choice");
        IReverseHudPolicy expected = exact ? AlwaysExact.Instance : ExactWhenStopped.Instance;

        ReverseHudPolicies.For(name => name == ReverseHudPolicies.ConVarName ? value : null).ShouldBeSameAs(expected);
    }

    /// <summary>
    /// **A seek's reset frame takes the HUD's unbounded state from the host standing there** (D270, above Valve; D283 group G):
    /// the recorder's duck levels up every 40 ticks from tick 20, far past the HUD's reach, and the banner a seek to 985 shows
    /// is the one playing there shows — its stream one draw per level-up since the demo's first tick. Red with the carry not
    /// handed to the HUD (*sabotaged*).
    /// </summary>
    [Test]
    public void Seek_WithDuckLevelUpsBeforeTheHudsReach_DrawsThePlaythroughsBanner()
    {
        const int target = 985;
        string hud = SchemeHud("ducks");

        System.IO.File.WriteAllBytes(System.IO.Path.Combine(hud, "resource", "tf_english.txt"), VguiHudStreakTests.Strings);

        DemoMoments ducks = Hosted.Build(VguiHudStreakTests.DucksDemo());
        Window played = new(ducks, hud: hud) { PlaysFrames = true };

        for (int tick = ducks.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - ducks.FirstTick) * (double)ducks.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        Window sought = new(ducks, hud: hud) { PlaysFrames = true, Wall = 0d };

        sought.Overlay(ducks.FirstTick);
        sought.Seek(target, showsMoments: true);
        sought.Frames.FinishSkip();
        sought.Overlay(target);

        string banner = played.Frames.Hud.ShouldNotBeNull().DeathNotice.Streak.ShouldNotBeNull().Text;

        banner.ShouldNotBeEmpty("the control: the playthrough shows the banner of 980");
        sought.Frames.Hud.ShouldNotBeNull().DeathNotice.Streak.ShouldNotBeNull().Text.ShouldBe(banner);
    }

    /// <summary>
    /// **A seek draws the speaker list the playthrough draws** (`CHudVoiceStatus`, hud_voicestatus.cpp:206; D270, above
    /// Valve): both players have talked since long before the HUD's reach, slot 2 first, and a speaker joins at the tail, so
    /// the rows are 3 then 2 — a list begun at the landing has them lowest first. A watcher with `voice_enable 0` has no rows.
    /// Red with the reset frame not replaying the carry's speakers.
    /// </summary>
    [Test]
    public void Seek_WithPlayersTalkingSinceBeforeTheHudsReach_DrawsThePlaythroughsSpeakerList()
    {
        HudCarryTests.NeedsCelt();

        const int target = 1500;
        string hud = SchemeHud("voices");
        DemoMoments voices = Hosted.Build(HudCarryTests.VoiceDemo());
        Window played = new(voices, hud: hud) { PlaysFrames = true };

        for (int tick = voices.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - voices.FirstTick) * (double)voices.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        Rows(played).ShouldBe([3, 2], "the control: the playthrough's order");
        Rows(Sought(null)).ShouldBe([3, 2]);
        Rows(Sought(static name => name == ViewerSettings.VoiceEnableCommand ? "0" : null)).ShouldBeEmpty();

        Window Sought(Func<string, string?>? conVars)
        {
            Window window = new(voices, hud: hud) { PlaysFrames = true, Wall = 0d, ClientConVars = conVars };

            window.Overlay(voices.FirstTick);
            window.Seek(target, showsMoments: true);
            window.Frames.FinishSkip();
            window.Overlay(target);

            return window;
        }

        static IEnumerable<int> Rows(Window window) =>
            window.Frames.Hud.ShouldNotBeNull().VoiceStatus.Speakers.Select(static speaker => speaker.PlayerId);
    }

    /// <summary>
    /// **A seek past a point-of-view demo's last tick draws a HUD** (B876 fix 15): the transport runs on past the last recorded
    /// tick (a `--tick 20000` of a 17,493-tick demo threw), and the ticks beyond read as any tick does.
    /// </summary>
    [Test]
    public void Seek_OnAPovDemoPastItsLastTick_RunsTheHudsPreRoll()
    {
        DemoMoments pov = Hosted.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.PointOfViewDemo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
            [])));
        Window window = new(pov, hud: SchemeHud());

        window.Overlay(pov.FirstTick);

        int preRolls = window.Frames.HudPreRolls;

        window.Seek(pov.StopTick + 300);

        window.Frames.HudPreRolls.ShouldBe(preRolls + 1);
        window.Asked[^1].ShouldBe(pov.StopTick + 300);
    }

    /// <summary>
    /// **A seek draws the "is carrying" panel the playthrough draws, for whomever the SourceTV camera follows** (D270, above
    /// Valve; B756; `UpdateItemPanel`, tf_spectatorgui.cpp:928): the walk began when the players entered, far before the HUD's
    /// reach, and steps every eight seconds, so at 1300 player 1 (knife, revolver, hat) is at his hat and player 2
    /// (flamethrower, knife, revolver) at his revolver. Whom the camera follows is the watcher's to change, so each player's
    /// walk is on the host: the same window then seeks again asked to follow the other. Red with the reset frame not handed
    /// the carry's walk, and with the asked player's walk not picked.
    /// </summary>
    /// <param name="spectating">Whom the watcher asked for first, or null for whom the camera follows unasked, player 1.</param>
    /// <param name="item">The item the playthrough shows.</param>
    /// <param name="then">Whom he asks for next.</param>
    /// <param name="thenItem">The item a playthrough following them shows.</param>
    [TestCase(null, 300, 2, 202)]
    [TestCase(1, 300, 2, 202)]
    [TestCase(2, 202, 1, 300)]
    public void Seek_OnSourceTvWithItemsShownBeforeTheHudsReach_DrawsThePlaythroughsItemPanel(int? spectating, int item, int then, int thenItem)
    {
        const int target = 1300;
        string hud = VguiHudSpectatorGuiTests.WriteItemPanelFiles(SchemeHud("items"));
        DemoMoments items = Hosted.Build(HudCarryTests.ItemDemo());
        Window played = Following(spectating);

        for (int tick = items.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - items.FirstTick) * (double)items.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        Window sought = Following(spectating);

        Land();

        Panel(played).ShouldBe((true, item), "the control: the playthrough's walk");
        Panel(sought).ShouldBe((true, item));

        sought.Spectating = then;
        sought.FollowedAt = _ => then;
        Land();

        Panel(sought).ShouldBe((true, thenItem), "the camera changed whom it follows");

        void Land()
        {
            sought.Seek(target, showsMoments: true);
            sought.Frames.FinishSkip();
            sought.Overlay(target);
        }

        // The HUD is built by its first overlay and has the schema from then on; the first tick shown after it is behind it, so
        // a reset, and the playthrough walks from there on its own.
        Window Following(int? asked)
        {
            Window window = new(items, hud: hud, items: VguiHudSpectatorGuiTests.Schema)
            {
                PlaysFrames = true,
                Wall = 0d,
                Mode = ObserverModes.InEye,
                Spectating = asked,
                FollowedAt = _ => asked ?? 1,
            };

            window.Overlay(items.FirstTick + 50);
            window.Frames.Hud.ShouldNotBeNull().Viewport.Items = VguiHudSpectatorGuiTests.Schema;

            return window;
        }

        static (bool, int?) Panel(Window window)
        {
            TfItemModelPanel panel = window.Frames.Hud.ShouldNotBeNull().SpectatorGui.ItemPanel;

            return (panel.Visible, panel.ModelPanel?.Item?.DefinitionIndex);
        }
    }

    /// <summary>
    /// **A player `--spectate` names is found before the HUD's first tick of the opening's seek** (B1010, D270): the client's
    /// roster knows him once it stands there, and the item panel is that player's, 202, and not whom the camera follows
    /// unasked, 300 (<see cref="Seek_OnSourceTvWithItemsShownBeforeTheHudsReach_DrawsThePlaythroughsItemPanel"/>).
    /// </summary>
    [Test]
    public void Seek_WithTheWatchedPlayerFoundOnTheWay_DrawsTheirItemPanel()
    {
        const int target = 1300;
        DemoMoments items = Hosted.Build(HudCarryTests.ItemDemo());
        Window window = new(items, hud: VguiHudSpectatorGuiTests.WriteItemPanelFiles(SchemeHud("named")), items: VguiHudSpectatorGuiTests.Schema)
        {
            PlaysFrames = true,
            Wall = 0d,
            Mode = ObserverModes.InEye,
            FollowedAt = static _ => 1,
        };

        window.Overlay(items.FirstTick + 50);
        window.Frames.Hud.ShouldNotBeNull().Viewport.Items = VguiHudSpectatorGuiTests.Schema;
        window.Frames.ClientStands = () =>
        {
            window.Spectating = 2;
            window.FollowedAt = static _ => 2;
        };

        window.Seek(target, showsMoments: true);
        window.Frames.FinishSkip();
        window.Overlay(target);

        TfItemModelPanel panel = window.Frames.Hud.ShouldNotBeNull().SpectatorGui.ItemPanel;
        (panel.Visible, panel.ModelPanel?.Item?.DefinitionIndex).ShouldBe((true, 202));
    }

    /// <summary>
    /// **The HUD's clock never reads less than a dropped seek's landing** (B876 review 10, Fable L4; B1012): a seek to 800 ticks
    /// in is dropped while its window is heard (`DropSkip`), and the rest of that batch is heard at wall clock 0, which the
    /// landing's 12 s lifts; the next frame, 50 seconds of wall clock on, reads 62. Red with `DropRebuild` keeping
    /// `_hudLanding`: that frame took the dropped landing's clock plus the ticks between, a clock of another moment.
    /// </summary>
    [Test]
    public void Overlay_AfterASeekDroppedInItsWindow_NeverReadsBeforeItsLanding()
    {
        Window sought = new(hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };
        bool dropped = false;

        sought.Overlay(Timeline.FirstTick);
        sought.Seek(
            Timeline.FirstTick + 800,
            showsMoments: true,
            afterEachShow: () =>
            {
                if (!dropped && sought.Frames.Skipping)
                {
                    sought.Overlay(Timeline.FirstTick + 700);
                    dropped = true;
                    sought.Frames.DropSkip();
                }
            });
        sought.Wall = 50d;

        // The tick after the last the dropped seek's HUD heard — the batch under way when it was dropped runs on to the
        // target — so no reset, whose own pre-roll would land a reach on (D275).
        sought.Overlay(Timeline.FirstTick + 801);

        dropped.ShouldBeTrue("the control: the seek was dropped in its window");
        sought.Frames.Hud.ShouldNotBeNull().Viewport.State.RealTime.ShouldBe(62f, 0.01f);
    }

    /// <summary>
    /// **While the viewer is paused the HUD's animation clock holds and its tick clock runs** (D279, above Valve; B913): a
    /// chat line's fade, a model panel's cycle and every other real-time animation read <see cref="HudState.RealTime"/>, which
    /// stays where pausing left it however much wall time passes; the 250 ms tick signals read <see cref="HudState.TickTime"/>,
    /// which follows the wall clock, so `+showscores` and a camera switch still reach the HUD. Played on, the animation clock
    /// goes on from where it held, with no jump. The control is the frame before the pause, whose animation clock moved.
    /// </summary>
    [Test]
    public void Overlay_WhileTheViewerIsPaused_HoldsTheAnimationClockAndRunsTheTickClock()
    {
        int at = Timeline.FirstTick + 100;
        Window window = new(hud: SchemeHud()) { Wall = 10d };

        window.Overlay(at);
        HudState first = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.Wall = 11d;
        window.Overlay(at + 1);
        HudState played = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.ViewerPaused = true;
        window.Wall = 12d;
        window.Overlay(at + 1);
        HudState paused = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.Wall = 15d;
        window.Overlay(at + 1);
        HudState later = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.ViewerPaused = false;
        window.Wall = 16d;
        window.Overlay(at + 2);
        HudState resumed = window.Frames.Hud.ShouldNotBeNull().Viewport.State;

        (played.RealTime - first.RealTime).ShouldBe(1f, 1e-4f, "the control: a playing frame's animation clock runs");
        later.RealTime.ShouldBe(paused.RealTime);
        (later.TickTime.ShouldNotBeNull() - paused.TickTime.ShouldNotBeNull()).ShouldBe(3f, 1e-4f);
        (resumed.RealTime - later.RealTime).ShouldBe(1f, 1e-4f);

        // The hold itself reaches the panels, whose jiggle bones a frozen clock alone does not hold (B917), and so does which
        // pause it is, counted here so a panel hidden across the edge still sees a new one (review 6, Gemini, Sonnet).
        window.ViewerPaused = true;
        window.Wall = 17d;
        window.Overlay(at + 2);
        HudState again = window.Frames.Hud.ShouldNotBeNull().Viewport.State;

        (played.AnimationHeld, later.AnimationHeld, resumed.AnimationHeld, again.AnimationHeld).ShouldBe((false, true, false, true));
        (played.AnimationPauses, paused.AnimationPauses, later.AnimationPauses, resumed.AnimationPauses, again.AnimationPauses)
            .ShouldBe((0, 1, 1, 1, 2));
    }

    /// <summary>
    /// **A paused seek's pre-roll runs the animation clock as a playthrough's** (D279 and D270; review, Fable): the pre-roll's
    /// frames are never held, so the paused landing reads the clock an unpaused seek to the same tick reads, and holds from
    /// there. Held through the pre-roll, it would read the clock the seek began on, its lines aged by nothing.
    /// </summary>
    [Test]
    public void Overlay_ASeekWhileThePauseHolds_LandsOnThePlaythroughsAnimationClock()
    {
        int target = Timeline.FirstTick + 800;
        Window playing = new(hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };
        Window paused = new(hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };

        playing.Overlay(Timeline.FirstTick);
        paused.Overlay(Timeline.FirstTick);
        paused.ViewerPaused = true;
        playing.Seek(target);
        paused.Seek(target);
        playing.Overlay(target);
        paused.Overlay(target);

        float landed = playing.Frames.Hud.ShouldNotBeNull().Viewport.State.RealTime;
        landed.ShouldBeGreaterThan(1f, "the control: the unpaused landing's clock is a reach on from where the seek began");
        paused.Frames.Hud.ShouldNotBeNull().Viewport.State.RealTime.ShouldBe(landed, 1e-4f);
    }

    /// <summary><see cref="Timeline"/>'s demo with an `object_destroyed` in a packet of its own at a tick.</summary>
    internal static DemoMoments WithAnObjectDestroyedAt(int tick) => WithMessagesAt(
        tick,
        new GameEventListMessage([new GameEventDefinition(1, "object_destroyed", [new GameEventField("objecttype", GameEventValueType.Short)])]),
        new GameEventMessage(1, "object_destroyed", new Dictionary<string, object?> { ["objecttype"] = (short)2 }));

    /// <summary><see cref="Timeline"/>'s demo with a server's `SayText` of "hi" in a packet of its own at a tick.</summary>
    private static DemoMoments WithAChatLineAt(int tick)
    {
        byte[] body = [0, .. "hi\0"u8, 1];

        return WithMessagesAt(tick, new UserMessage(SceneUserMessage.SayText, "SayText", body.Length * 8, Body: body));
    }

    /// <summary>A folder holding an empty `resource/ClientScheme.res`: chosen as the HUD, the HUD runs on defaults and hears.</summary>
    private static string SchemeHud(string name = "hud")
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tf2DemoSalvage.FramePresenterHudTests", name);

        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "resource"));
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "resource", "ClientScheme.res"), []);

        return folder;
    }

    /// <summary><see cref="Timeline"/>'s demo with messages in a packet of their own at a tick, appended if past its last.</summary>
    private static DemoMoments WithMessagesAt(int tick, params INetMessage[] messages) => WithMessagesAt((tick, messages));

    /// <summary><see cref="Timeline"/>'s demo with packets of messages of their own, in tick order.</summary>
    private static DemoMoments WithMessagesAt(params (int Tick, INetMessage[] Messages)[] packets)
    {
        byte[] demo = SyntheticEffects.Demo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
            [],
            [],
            [],
            new SyntheticEffects.Effect(900, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)));
        List<DemoCommand> commands = [];
        Queue<(int Tick, INetMessage[] Messages)> waiting = new(packets);

        foreach (DemoCommand command in DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type == DemoCommandType.Stop)
            {
                continue;
            }

            while (command.Type == DemoCommandType.Packet && waiting.TryPeek(out (int Tick, INetMessage[] Messages) next) && command.Tick > next.Tick)
            {
                commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, next.Tick, next.Messages));
                waiting.Dequeue();
            }

            commands.Add(command);
        }

        foreach ((int Tick, INetMessage[] Messages) last in waiting)
        {
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, last.Tick, last.Messages));
        }

        return Hosted.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands])));
    }
}
