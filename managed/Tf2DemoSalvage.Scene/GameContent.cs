using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>What the installed game provides, opened once and asked many times.</summary>
/// <remarks>
/// **Named for the CONTENT rather than the install, because `GameInstall` was already taken** — by
/// `Tf2DemoSalvage.SdkReference.GameInstall`, a static locator that finds the `tf` folder for the
/// conformance suites. Two types called `GameInstall` in one solution compiles wherever their
/// namespaces do not meet and is confusing everywhere, so this one says what it holds: the archives,
/// the palette, the class scripts and the item schema, already opened.
///
/// **This was <c>MainForm.ReadMap</c>'s "first map only" branch, plus <c>LoadEntityPalette</c> and
/// <c>FindGameFolder</c>** (B188, D90). None of it is per-map and none of it is window work — it is
/// the archives, the editor palette, the class scripts, the item schema and the soundscape catalog,
/// every one of which comes off disk once and is asked on every frame afterwards.
///
/// **It sat inside a map read because that is where the first caller happened to be**, which is the
/// drift D89 names: the home was chosen by proximity rather than by what the thing is.
///
/// **Every member degrades to "cannot say" rather than throwing.** The viewer is meant to open a
/// demo on a machine that has never had TF2 — the map outline still draws, the players still move,
/// and what could not be found is reported. Refusing here would refuse exactly the salvage cases
/// this project exists for (D5).
/// </remarks>
public sealed class GameContent
{
    private GameContent(
        GameArchives archives,
        FgdClasses? entityClasses,
        PlayerClassModels? classes,
        WeaponModels weapons)
    {
        Archives = archives;
        EntityClasses = entityClasses;
        Classes = classes;
        Weapons = weapons;
        MuzzleFlashes = new WeaponMuzzleFlashes(archives.Read, weapons.Items);
    }

    /// <summary>Each weapon's muzzle flash from its item and script, read before play by <c>OpenGame</c> (B595 part 6).</summary>
    public WeaponMuzzleFlashes MuzzleFlashes { get; }

    /// <summary>Every content source: the VPKs, plus any loose folders beside them.</summary>
    public GameArchives Archives { get; }

    /// <summary>The HUD the user chose — a folder or `.vpk` — or null for TF2's stock HUD (D193).</summary>
    /// <remarks>
    /// **Read by the HUD and by the level's preload alike** (B779 review 20 item 1), through <see cref="HudArchives"/>: the
    /// preload lists the models the HUD's layouts name, and must read the layouts the HUD draws. Set by the viewer's
    /// presenter from either thread — the UI's choice, or the map read's worker when it publishes the install — under the
    /// presenter's one lock for both (`ViewerPresenter.ChooseHud`, review 21 item 5); locked here too. A change reaches the
    /// HUD at its next frame and the preload at the next level's load — the preload is read with the map (D86), and a load
    /// reads the HUD fixed at its start (<see cref="BeginLevelLoad"/>), so a HUD chosen mid-level or mid-load whose layouts
    /// name a model no other layout does draws it from the next load.
    /// </remarks>
    public string? ChosenHud
    {
        get
        {
            lock (_hudLock)
            {
                return _chosenHud;
            }
        }

        set
        {
            lock (_hudLock)
            {
                _chosenHud = value;
            }
        }
    }

    /// <summary>The HUD's files: the chosen HUD searched first, then the stock files (`GameArchives.WithHud`).</summary>
    /// <remarks>
    /// Made again only when <see cref="ChosenHud"/> changed. **Opened outside the lock** (B779 review 23 item 10): opening a
    /// HUD reads its folder or `.vpk`, and a choice made meanwhile would wait on it; the view is published only if the choice
    /// is still the one it was opened for, else it is opened again for the newer one.
    /// </remarks>
    public GameArchives HudArchives
    {
        get
        {
            while (true)
            {
                string? chosen;

                lock (_hudLock)
                {
                    if (_hudArchives is { } cached && string.Equals(_hudArchivesFor, _chosenHud, StringComparison.Ordinal))
                    {
                        return cached;
                    }

                    chosen = _chosenHud;
                }

                GameArchives opened = Archives.WithHud(chosen);

                lock (_hudLock)
                {
                    if (string.Equals(chosen, _chosenHud, StringComparison.Ordinal))
                    {
                        _hudArchives = opened;
                        _hudArchivesFor = chosen;
                        return opened;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Fixes the HUD view the level's preload reads (<see cref="LevelHudArchives"/>) for one level's load, from its start to
    /// <see cref="EndLevelLoad"/>, so `DemoModels.Needed` at the map read and `ToPack` at the precache — and `Apply`'s second
    /// precache — read the same layouts even if the HUD changes meanwhile (B779 reviews 22-23; B195). The view fixed is the
    /// one for the choice current under the lock, never one opened for an older choice (review 23, Gemini).
    /// </summary>
    public void BeginLevelLoad()
    {
        while (true)
        {
            GameArchives now = HudArchives;

            lock (_hudLock)
            {
                if (ReferenceEquals(now, _hudArchives) && string.Equals(_hudArchivesFor, _chosenHud, StringComparison.Ordinal))
                {
                    _levelHudArchives = now;
                    return;
                }
            }
        }
    }

    /// <summary>Ends the load <see cref="BeginLevelLoad"/> began: outside a load the preload reads the HUD as it is now.</summary>
    /// <remarks>Also lets the fixed view's archives go (review 23 item 3).</remarks>
    public void EndLevelLoad()
    {
        lock (_hudLock)
        {
            _levelHudArchives = null;
        }
    }

    /// <summary>The HUD view fixed by <see cref="BeginLevelLoad"/> while a load runs, or the current one outside a load.</summary>
    public GameArchives LevelHudArchives
    {
        get
        {
            lock (_hudLock)
            {
                if (_levelHudArchives is { } fixedForLevel)
                {
                    return fixedForLevel;
                }
            }

            return HudArchives;
        }
    }

    private GameArchives? _levelHudArchives;

    private readonly System.Threading.Lock _hudLock = new();
    private string? _chosenHud;
    private GameArchives? _hudArchives;
    private string? _hudArchivesFor;

    /// <summary>Valve's entity palette from the shipped FGDs, or null when there are none.</summary>
    /// <remarks>
    /// **Editor data, so a dedicated-server or content-only copy has none.** Losing it costs one
    /// colour in one diagnostic view, which is why its absence is reported rather than fatal.
    /// </remarks>
    public FgdClasses? EntityClasses { get; }

    /// <summary>The class scripts, which is where a player's model actually comes from.</summary>
    /// <remarks>
    /// ICE-encrypted KeyValues in the install. Nothing in a demo carries a player's model path
    /// unless the server overrode it, so the class number on the wire is all that is needed — and
    /// this is what turns it into a model.
    /// </remarks>
    public PlayerClassModels? Classes { get; }

    /// <summary>
    /// What the decode's anim state reads of the install: the class scripts, and each class model's crouch walk through
    /// the held weapon's role and item (B437) — or null without class scripts.
    /// </summary>
    public ClassAnimation? ClassAnimation =>
        Classes is { } classes ? _classAnimation ??= new ClassAnimation(classes, Weapons.Items, Archives.Read) : null;

    private ClassAnimation? _classAnimation;

    /// <summary>
    /// What `OnNewModel` reads of each model, which the decode hands the track when an update sets one (B870); and which
    /// model a TF weapon's item sets, from the item schema (B873).
    /// </summary>
    public StudioModelFacts ModelFacts =>
        _modelFacts ??= new StudioModelFacts(Archives.Read, Weapons);

    private StudioModelFacts? _modelFacts;

    /// <summary>The model facts a level's decode reads: its map's pakfile first, then the install (B873 part 2).</summary>
    /// <param name="mapFile">The demo's map, or null when it is not to be had.</param>
    /// <param name="log">Where an unreadable pakfile or entry is reported.</param>
    /// <returns><see cref="ModelFacts"/> for no map or a map that packs nothing; otherwise facts over the level's reader.</returns>
    /// <remarks>
    /// **The engine has the level's pakfile before any entity packet**: the client loads the map while it signs on and
    /// mounts its pakfile at the head of <c>"GAME"</c> (<see cref="PakFile.AheadOf"/>), so every `OnNewModel` reads a model
    /// the map packs — or shadows — through it. Only the zip's directory is read here (<see cref="PakFile.ReadDirectory"/>);
    /// an entry is read when a model is asked. A map that is absent or unreadable is the install alone, as a demo without
    /// its map fails soft (D224).
    /// </remarks>
    public StudioModelFacts ModelFactsAt(string? mapFile, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);

        if (mapFile is null)
        {
            return ModelFacts;
        }

        PakFile pak;

        try
        {
            pak = PakFile.ReadDirectory(mapFile);
        }
        catch (Exception failure) when (Unreadable(failure))
        {
            log.LogWarning(failure, "{Message}", $"{Path.GetFileName(mapFile)}'s pakfile could not be listed, so its models have no facts");
            return ModelFacts;
        }

        if (pak.Rejected is { } why)
        {
            log.LogWarning("{Message}", $"{Path.GetFileName(mapFile)}'s pakfile is listed only in part: {why}");
        }

        if (pak.Count == 0)
        {
            return ModelFacts;
        }

        return new StudioModelFacts(
            path =>
            {
                try
                {
                    return pak.ReadFile(path) ?? Archives.Read(path);
                }
                catch (Exception failure) when (Unreadable(failure))
                {
                    log.LogWarning(failure, "{Message}", $"{path} could not be read from {Path.GetFileName(mapFile)}'s pakfile");
                    return Archives.Read(path);
                }
            },
            Weapons);
    }

    /// <summary>
    /// What a map file on disk can throw when read — the listing and each entry alike, since an entry is read from the same
    /// file later (B873 review 2): the file gone or locked, its permissions changed, or its bytes not what they claim.
    /// </summary>
    private static bool Unreadable(Exception failure) =>
        failure is IOException or InvalidDataException or UnauthorizedAccessException;

    /// <summary>What model is in a player's hands, from <c>items_game.txt</c>.</summary>
    /// <remarks>A real resolver that answers nothing when there is no install, never null (D83).</remarks>
    public WeaponModels Weapons { get; }

    /// <summary>The shell each weapon throws (B963).</summary>
    public BrassModels Brass => _brass ??= new BrassModels(Archives.Read, Weapons.Items);

    private BrassModels? _brass;

    /// <summary>`CTFWeaponBase::GetShootSound` (`tf_weaponbase.cpp:4669-4688`): the item's own for the team, else the script's.</summary>
    /// <param name="item">The weapon's item, or null.</param>
    /// <param name="weaponClass">Its class.</param>
    /// <param name="playerClass">Who holds it, whose class can choose the script.</param>
    /// <param name="team">Its team, an MvM giant's being 4.</param>
    /// <param name="slot">The sound's slot by name, such as `TAUNT`.</param>
    /// <returns>The sound script's name, or null for a slot that is none or says nothing.</returns>
    public string? WeaponSound(int? item, string? weaponClass, int? playerClass, int team, string slot)
    {
        if (ItemSchema.WeaponSoundOf(slot) is not (>= 0 and int sound))
        {
            return null;
        }

        if (item is { } definition && Weapons.Items?.WeaponSoundReplacement(definition, team, sound) is { } own)
        {
            return own;
        }

        foreach (string name in weaponClass is null ? [] : WeaponScriptName.Candidates(weaponClass, playerClass))
        {
            if (WeaponScript.Read(Archives.Read, name) is { } script)
            {
                return script.Sound(slot);
            }
        }

        return null;
    }

    /// <summary>What each surface is like to touch, parsed by vphysics' own parser from the game's files (B58, B369).</summary>
    /// <remarks>
    /// **The friction and elasticity a corpse collides with**, out of the files `scripts/surfaceproperties_manifest.txt` lists —
    /// shipped data, parsed in the manifest's order through <see cref="VphysicsSurfaceProps.ParseSurfaceData"/>, the port of the
    /// parser the engine hands them to.
    ///
    /// **Empty when there is no install**, like everything else here: every body then keeps
    /// <see cref="IvpRigidBody.NoSurfaceFriction"/> rather than failing (D83).
    /// </remarks>
    public VphysicsSurfaceProps Surfaces { get; init; } = new([]);

    // **The soundscape catalog is NOT here, deliberately.** It reads from these same archives, so it
    // looks like it belongs — but it lives in the Audio project, and putting it here would mean
    // Scene referencing Audio: a sideways model-to-model edge that forbids nothing, which is the
    // test D92 sets for adding one. The audio side loads it from `Archives.Read` instead.

    /// <summary>Opens the install, reporting whatever it could not find.</summary>
    /// <param name="folder">The <c>tf</c> folder, or null when none was located.</param>
    /// <param name="loggers">Where each piece reports itself, by category (D83).</param>
    /// <param name="oldFolder">A user's own old <c>tf</c> folder, for models <paramref name="folder"/> lacks (D303); null for none.</param>
    /// <returns>The install, which is never null and answers "cannot say" when empty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="loggers"/> is null.</exception>
    public static GameContent Open(string? folder, ILoggerFactory loggers, string? oldFolder = null)
    {
        ArgumentNullException.ThrowIfNull(loggers);

        ILogger assets = loggers.CreateLogger("assets");
        ILogger render = loggers.CreateLogger("render");

        assets.LogInformation("{Message}", $"game folder: {folder ?? "not found"}");

        // Asked of a config's own words too, so the folder above `tf` does there what it does in the menu.
        string? old = oldFolder is null ? null : SteamInstall.AsOldGameFolder(oldFolder);
        GameArchives archives = GameArchives.Open(folder).WithOldModels(old);

        if (old is not null)
        {
            assets.LogInformation("{Message}", $"old game folder: {old}");
        }
        else if (oldFolder is not null)
        {
            assets.LogWarning("{Message}", $"old game folder not used: {oldFolder} holds no models folder and no _dir.vpk file");
        }

        assets.LogInformation(
            "{Message}",
            archives.IsEmpty
                ? "content sources: none"
                : $"content sources: archives plus {archives.FolderCount.ToString(CultureInfo.InvariantCulture)} folders");

        PlayerClassModels? classes = archives.IsEmpty
            ? null
            : PlayerClassModels.Read(archives.Read);

        if (classes is not null)
        {
            assets.LogInformation(
                "{Message}", $"class models: {string.Join(", ", ModelPaths(classes))}");
        }

        return new GameContent(
            archives,
            ReadEntityPalette(folder, assets),
            classes,
            archives.IsEmpty
                ? WeaponModels.None(render)
                : new WeaponModels(archives.Read, render)
                {
                    Hands = playerClass => classes?.Hands(playerClass),
                    Has = path => archives.ReadHead(path, 4) is not null,
                    StandIn = archives.StandInFor,
                })
        {
            Surfaces = ReadSurfaces(archives, assets),
        };
    }

    /// <summary>Parses the game's surface files in its manifest's order — <c>PhysParseSurfaceData</c> (<c>physics_shared.cpp:537-561</c>).</summary>
    /// <remarks>
    /// **The order is the engine's: each `file` key of `scripts/surfaceproperties_manifest.txt`, in turn**, so a later file
    /// redefines an earlier surface in place, keeping every parameter it does not name, and the shadow surface follows the first
    /// file. The archive order this read before diverged from it.
    ///
    /// **Reported rather than silent, because an empty set is indistinguishable from a working one** until a corpse slides.
    /// The engine stops on a missing manifest or file (`Error`); a viewer reports it and goes on (D83).
    /// </remarks>
    private static VphysicsSurfaceProps ReadSurfaces(GameArchives archives, ILogger assets)
    {
        VphysicsSurfaceProps surfaces = new([]);

        if (archives.IsEmpty)
        {
            return surfaces;
        }

        if (archives.Read(SurfacePropertiesManifest) is not { Length: > 0 } manifest)
        {
            assets.LogWarning("{Message}", $"surface properties: unable to load manifest file '{SurfacePropertiesManifest}'");
            return surfaces;
        }

        KeyValuesReader.Read(manifest, (key, value, depth) =>
        {
            if (depth != 1 || value is null)
            {
                return true;
            }

            if (!string.Equals(key, "file", StringComparison.OrdinalIgnoreCase))
            {
                assets.LogWarning("{Message}", $"surface properties: manifest key '{key}' is not 'file'");
            }
            else if (archives.Read(value) is { } text)
            {
                surfaces.ParseSurfaceData(text);
            }
            else
            {
                assets.LogWarning("{Message}", $"surface properties: unable to load surface prop file '{value}'");
            }

            return true;
        });

        assets.LogInformation(
            "{Message}",
            $"surface properties: {surfaces.Surfaces.Count.ToString(CultureInfo.InvariantCulture)} surfaces, "
            + $"flesh {FrictionText(surfaces, "flesh")}, concrete {FrictionText(surfaces, "concrete")}, ice {FrictionText(surfaces, "ice")}");

        return surfaces;
    }

    private const string SurfacePropertiesManifest = "scripts/surfaceproperties_manifest.txt";

    private static string FrictionText(VphysicsSurfaceProps surfaces, string name) =>
        surfaces.ObjectMaterial(name)?.Physics.Friction.ToString("0.##", CultureInfo.InvariantCulture) ?? "none";

    /// <summary>The model every playable class wears.</summary>
    /// <remarks>
    /// **Read from the install rather than listed here.** <c>CTFPlayerClassShared::GetModelName</c>
    /// returns <c>m_iszCustomModel</c> when a server has overridden it and otherwise
    /// <c>GetPlayerClassData( m_iClass )-&gt;GetModelName()</c>, which is the class script — so the
    /// class number is the only thing a demo needs to carry, and it does.
    ///
    /// The custom model is networked and decoded as <c>ScenePlayer.CustomModel</c> (B763); it is not a class's model, so
    /// it is not listed here.
    /// </remarks>
    public IEnumerable<string> ModelPaths()
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'models'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Classes is not { } models)
        {
            yield break;
        }

        foreach (string path in ModelPaths(models))
        {
            yield return path;
        }
    }

    private static IEnumerable<string> ModelPaths(PlayerClassModels models)
    {
        for (int playerClass = PlayerClassModels.FirstClass;
            playerClass <= PlayerClassModels.LastPlayingClass;
            playerClass++)
        {
            if (models.Model(playerClass) is { } model)
            {
                yield return model;
            }
        }
    }

    /// <summary>Reads Valve's entity palette out of the FGDs beside the game.</summary>
    /// <remarks>
    /// **Best effort, and silent about being absent rather than about failing.** The FGDs are editor
    /// data: a game install has them, and a dedicated-server or content-only copy may not. Losing
    /// them costs one colour in one diagnostic view, so it must not interrupt opening a demo — but a
    /// file that exists and will not parse is a different thing and says so.
    /// </remarks>
    private static FgdClasses? ReadEntityPalette(string? folder, ILogger assets)
    {
        if (folder is null || Path.GetDirectoryName(folder) is not { } install)
        {
            return null;
        }

        string bin = Path.Combine(install, "bin");
        List<string> read = [];

        // In mount order, so a later file's redefinition wins — which is what tf.fgd's own
        // `@include "base.fgd"` amounts to without needing to resolve includes.
        foreach (string name in PaletteFiles)
        {
            string path = Path.Combine(bin, name);

            try
            {
                if (File.Exists(path))
                {
                    FileLimits.Check(path, new FileInfo(path).Length, FileLimits.Text);
                    read.Add(File.ReadAllText(path));
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                assets.LogWarning(failure, "{Message}", $"reading {path}");
            }
        }

        if (read.Count == 0)
        {
            assets.LogInformation(
                "{Message}", $"no FGD files in {bin}; entities draw as brushwork");

            return null;
        }

        FgdClasses classes = FgdClasses.Parse([.. read]);

        assets.LogInformation(
            "{Message}",
            $"entity palette: {classes.Count.ToString(CultureInfo.InvariantCulture)} classes from " +
            $"{read.Count.ToString(CultureInfo.InvariantCulture)} FGD files");

        return classes;
    }

    /// <summary>The FGDs, in mount order.</summary>
    private static readonly string[] PaletteFiles = ["base.fgd", "halflife2.fgd", "tf.fgd"];
}
