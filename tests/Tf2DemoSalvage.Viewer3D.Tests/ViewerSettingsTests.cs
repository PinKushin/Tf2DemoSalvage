using System.IO;

using Tf2DemoSalvage.Viewer3D;

namespace Tf2DemoSalvage.Viewer3D.Tests;

/// <summary>
/// Preferences that survive a restart.
/// </summary>
/// <remarks>
/// **Reading is silent on failure and writing is not.** A settings file is a convenience, so a
/// missing or corrupt one must not stop the viewer opening a demo — but a preference that silently
/// fails to stick is worse than one that says so, because the user repeats the change forever.
/// </remarks>
/// <remarks>Serial, because this constructs a Windows Form — see B178. NOT `[Apartment(STA)]`: that was tried and broke CI, and the fix is serialisation.</remarks>
[NonParallelizable]
public sealed class ViewerSettingsTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "tf2salvage-tests", Path.GetRandomFileName());
        Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void RemoveFolder()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Disposable temp folder; a lock must not fail an otherwise passing test.
        }
    }

    [Test]
    public void Load_NoFile_GivesFullTextureDetail()
    {
        // The frag-movie baseline: the TF2 recording configs all set mat_picmip -10, and full
        // detail was measured at 0.58s and 355 MB for a whole map - fifteen megabytes more than
        // capping at 1024.
        ViewerSettings.Load(Path.Combine(_folder, "absent.cfg"))
            .TextureQuality.ShouldBe(TextureQuality.Full);
    }

    [Test]
    public void Load_NoFile_GivesBorderless()
    {
        // Borderless is the default because it always works: exclusive can be refused by DXGI.
        ViewerSettings.Load(Path.Combine(_folder, "absent.cfg"))
            .FullScreenMode.ShouldBe(FullScreenMode.Borderless);
    }

    [Test]
    public void SaveThenLoad_ExclusiveFullScreen_KeepsTheChoice()
    {
        string file = Path.Combine(_folder, "settings.cfg");

        new ViewerSettings { FullScreenMode = FullScreenMode.Exclusive }.Save(file).ShouldBeNull();

        ViewerSettings.Load(file).FullScreenMode.ShouldBe(FullScreenMode.Exclusive);
    }

    /// <summary>A settings file past its limit is as one that cannot be read (B1046): the defaults, and nothing of it read.</summary>
    [Test]
    public void Load_AFilePastTheLimit_GivesTheDefaults()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, "dsp_room 14\n");
        ViewerSettings.Load(file).RoomEffectRoom.ShouldBe(14, "the control");

        using (FileStream grown = File.OpenWrite(file))
        {
            grown.SetLength(Content.Assets.FileLimits.Text + 1L);
        }

        ViewerSettings.Load(file).RoomEffectRoom.ShouldBe(0);
    }

    /// <summary>`room_type` is another name of `dsp_room`, which has the last word where a file has both (B1020).</summary>
    [TestCase("room_type 14", 14)]
    [TestCase("room_type 14\ndsp_room 1", 1)]
    [TestCase("", 0)]
    public void Load_ARoomByItsOlderName_IsTheRoom(string config, int room)
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, config);

        ViewerSettings.Load(file).RoomEffectRoom.ShouldBe(room);
    }

    [Test]
    public void Save_IntoAMissingNestedFolder_CreatesTheFolder()
    {
        // First run on a new machine: nothing under LocalApplicationData exists yet.
        string file = Path.Combine(_folder, "nested", "deeper", "settings.json");

        new ViewerSettings { FullScreenMode = FullScreenMode.Exclusive }.Save(file).ShouldBeNull();

        File.Exists(file).ShouldBeTrue();
    }

    [Test]
    public void SaveThenLoad_FullTextureQuality_KeepsTheTextureQuality()
    {
        // Both settings in one file, so a reader that dropped one while keeping the other would
        // fail here rather than looking fine.
        string file = Path.Combine(_folder, "settings.cfg");

        new ViewerSettings
        {
            FullScreenMode = FullScreenMode.Exclusive,
            TextureQuality = TextureQuality.Full,
        }.Save(file).ShouldBeNull();

        ViewerSettings loaded = ViewerSettings.Load(file);

        loaded.TextureQuality.ShouldBe(TextureQuality.Full);
        loaded.FullScreenMode.ShouldBe(FullScreenMode.Exclusive);
    }

    [Test]
    public void Load_NoFile_HasNoChosenHud()
    {
        // No HUD chosen means TF2's stock HUD (D193) - the picker's starting point on a fresh install.
        ViewerSettings.Load(Path.Combine(_folder, "absent.cfg")).ChosenHud.ShouldBeNull();
    }

    [Test]
    public void SaveThenLoad_ACustomHudPath_KeepsTheChosenHud()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        string hud = Path.Combine(_folder, "custom", "frag_hud");

        new ViewerSettings { ChosenHud = hud }.Save(file).ShouldBeNull();

        ViewerSettings.Load(file).ChosenHud.ShouldBe(hud);
    }

    [Test]
    public void SaveThenLoad_AViewmodelFieldOfView_KeepsTheViewmodelFieldOfView()
    {
        // **TF2 lets a player change this, so this viewer does too** — the standing rule in
        // docs/findings/13-settings-parity.md. It was nearly shipped as a constant off the back of
        // reading the SDK, which is the shape of miss that rule exists to catch: the number was
        // right and the choice was taken away.
        string file = Path.Combine(_folder, "settings.cfg");

        new ViewerSettings { ViewmodelFieldOfView = 68f }.Save(file).ShouldBeNull();

        ViewerSettings.Load(file).ViewmodelFieldOfView.ShouldBe(68f, 0.01f);
    }

    [Test]
    public void Save_ASettingStillAtItsDefault_IsWrittenCommentedOut()
    {
        // **A default written into a file stops being a default**, and that is a real defect rather
        // than untidiness. Every setting used to be written on the first run, so a config recorded
        // the program's opinions as though they were the user's — and changing a default afterwards
        // reached nobody who had ever run the viewer.
        //
        // Measured, on the owner's machine: the viewmodel field of view was changed from 54 to 70
        // and their config, written earlier, pinned 54. The change appeared to do nothing, and
        // nothing could distinguish "I chose 54" from "54 was written for me before you changed it".
        string file = Path.Combine(_folder, "settings.cfg");

        new ViewerSettings().Save(file).ShouldBeNull();

        string written = File.ReadAllText(file);

        written.ShouldContain(
            $"// {ViewerSettings.ViewmodelFieldOfViewCommand} ",
            Case.Sensitive,
            "a setting nobody chose must stay a default, so it is written as a comment");

        written.ShouldNotContain(
            $"\n{ViewerSettings.ViewmodelFieldOfViewCommand} ",
            Case.Sensitive,
            "an uncommented line would pin the value and stop a later default reaching this user");
    }

    [Test]
    public void Save_ASettingTheUserChose_IsWrittenActive()
    {
        // **The control, and without it the test above passes against "comment out everything".**
        // A chosen value has to survive, which is the whole point of the file.
        string file = Path.Combine(_folder, "settings.cfg");

        new ViewerSettings { ViewmodelFieldOfView = 54f }.Save(file).ShouldBeNull();

        File.ReadAllText(file).ShouldContain(
            $"\n{ViewerSettings.ViewmodelFieldOfViewCommand} 54",
            Case.Sensitive,
            "a value the user chose must be written so that it is read back");

        ViewerSettings.Load(file).ViewmodelFieldOfView.ShouldBe(54f, 0.01f);
    }

    // A third test lived here — save the defaults, reload, expect the default back — and it was
    // deleted after the sabotage check showed it CANNOT FAIL. Writing the value uncommented still
    // reads back the same number, because the default is the same on both sides of the round trip;
    // it only discriminates if the default changes between save and load, which is the one thing a
    // single run cannot arrange. The two tests above measure the actual variable, which is what the
    // file says rather than what a reload happens to produce.

    [Test]
    public void Load_AViewmodelFieldOfViewOutsideTheGamesRange_IsClamped()
    {
        // **This asserted 54..70 and the citation above it was a misreading** (B166). It quoted
        // `..., true, 54, true, 70, NULL` as though that were the declaration; the real line carries
        // FOUR bounds:
        //
        //     ConVar v_viewmodel_fov( "viewmodel_fov", "54", FCVAR_ARCHIVE,
        //         "Sets the field-of-view for the viewmodel.",
        //         true, 0.1, true, 179.9, true, 54, true, 70, NULL );   // view.cpp:111
        //
        // The first pair is the range the convar accepts; the second is the COMPETITIVE range, which
        // the game applies only in that mode. Reading the last pair as the only one is why the
        // owner's stored `viewmodel_fov "0.100000"` — a legal value — could not survive here.
        //
        // A ConVar with bounds clamps rather than refuses, so a config asking for 500 gets 179.9 in
        // the game and gets 179.9 here.
        string file = Path.Combine(_folder, "settings.cfg");

        File.WriteAllText(file, $"{ViewerSettings.ViewmodelFieldOfViewCommand} 500\n");
        ViewerSettings.Load(file).ViewmodelFieldOfView.ShouldBe(179.9f, 0.01f);

        // The floor too, which a test checking only the ceiling would leave unmeasured.
        File.WriteAllText(file, $"{ViewerSettings.ViewmodelFieldOfViewCommand} -5\n");
        ViewerSettings.Load(file).ViewmodelFieldOfView.ShouldBe(0.1f, 0.01f);

        // **And the value the owner actually stores, which is the case that mattered.** 90 and 10
        // both sit inside the hard range, so neither is clamped now — asserting on them would have
        // been asserting the competitive rule under a different name.
        File.WriteAllText(file, $"{ViewerSettings.ViewmodelFieldOfViewCommand} 0.1\n");
        ViewerSettings.Load(file).ViewmodelFieldOfView.ShouldBe(0.1f, 0.01f);
    }

    [Test]
    public void ViewerSettings_TheTextureQualityValues_ArePixelCaps()
    {
        // The enum's values ARE the sizes, so they can be handed to the decoder directly. A
        // renumbering that broke that would silently load the wrong mip.
        ((int)TextureQuality.Low).ShouldBe(256);
        ((int)TextureQuality.Medium).ShouldBe(512);
        ((int)TextureQuality.High).ShouldBe(1024);
        ((int)TextureQuality.Full).ShouldBe(0, "zero means no cap, which is what the decoder expects");
    }

    [Test]
    public void Write_ExclusiveAndLowTextures_LooksLikeASourceConfig()
    {
        // The format is TF2's own: one command per line, value after a space, // for comments.
        // Someone who has edited config.cfg can edit this without being told how.
        string text = new ViewerSettings
        {
            FullScreenMode = FullScreenMode.Exclusive,
            TextureQuality = TextureQuality.Low,
        }.Write();

        text.ShouldContain("mat_fullscreen_mode 1");
        text.ShouldContain("texture_quality 256");
        text.ShouldContain("//", Case.Sensitive);
    }

    [Test]
    public void Parse_AHandWrittenConfig_ReadsItsCommentedValues()
    {
        // Written the way a person would: comments, a trailing comment, odd spacing, quotes.
        ViewerSettings settings = ViewerSettings.Parse(
            """
            // my settings
            mat_fullscreen_mode 1   // exclusive, I have one monitor

            texture_quality "1024"
            """);

        settings.FullScreenMode.ShouldBe(FullScreenMode.Exclusive);
        settings.TextureQuality.ShouldBe(TextureQuality.High);
    }

    /// <remarks>
    /// Bounds as the engine's (`materialsystem.dll` `0x180001bb0`, -10 to 4), where its default is 0. Nothing said is the lowest here, every texture at its
    /// full size (`docs/ABOVE-VALVE.md`), and TF2's own frag-movie configs say as much.
    /// </remarks>
    [TestCase("", -10)]
    [TestCase("mat_picmip 0", 0)]
    [TestCase("mat_picmip -1", -1)]
    [TestCase("mat_picmip 9", 4)]
    [TestCase("mat_picmip -99", -10)]
    public void Parse_MatPicmip_IsWithinTheEnginesBoundsAndFullSizeUnsaid(string config, int expected) =>
        ViewerSettings.Parse(config).PicMip.ShouldBe(expected);

    [Test]
    public void Parse_ACommandItDoesNotKnow_IsIgnored()
    {
        // A config from a later version must not stop this one starting, which is how Source
        // treats a cvar it does not have.
        ViewerSettings settings = ViewerSettings.Parse(
            """
            some_other_setting 2
            some_future_setting 7
            texture_quality 256
            """);

        settings.TextureQuality.ShouldBe(TextureQuality.Low);
    }

    [Test]
    public void Parse_AValueThatIsNotANumber_KeepsTheDefault()
    {
        // One bad line must not cost every other setting in the file.
        ViewerSettings settings = ViewerSettings.Parse(
            """
            mat_fullscreen_mode banana
            texture_quality 256
            """);

        settings.FullScreenMode.ShouldBe(FullScreenMode.Borderless);
        settings.TextureQuality.ShouldBe(TextureQuality.Low);
    }

    [Test]
    public void Parse_AValueOutsideTheKnownRange_KeepsTheDefault()
    {
        // 999 is not a texture size this program has; taking it would ask the decoder for a mip
        // that does not exist.
        ViewerSettings.Parse("texture_quality 999").TextureQuality.ShouldBe(TextureQuality.Full);
    }

    [Test]
    public void Parse_ClientCvars_AreKeptAsWritten()
    {
        ViewerSettings settings = ViewerSettings.Parse(
            """
            hud_deathnotice_time 10
            cl_hud_killstreak_display_time 4.5
            cl_chatfilters "4"
            """);

        settings.ConVars["hud_deathnotice_time"].ShouldBe("10");
        settings.ConVars["cl_hud_killstreak_display_time"].ShouldBe("4.5");
        settings.ConVars["cl_chatfilters"].ShouldBe("4");
    }

    [Test]
    public void Parse_AReplicatedOrUndeclaredCvar_IsNotKept()
    {
        // A replicated var is the server's; an undeclared name is not a ConVar this viewer reads.
        ViewerSettings settings = ViewerSettings.Parse("mp_tournament 1\nnot_a_cvar 3");

        settings.ConVars.ShouldBeEmpty();
    }

    [Test]
    public void Parse_ALaunchOptionOverAFile_WinsAndKeepsTheRest()
    {
        ViewerSettings file = ViewerSettings.Parse("hud_saytext_time 20\ncl_chatfilters 4");

        ViewerSettings launched = ViewerSettings.Parse("hud_saytext_time \"5\"", onto: file);

        launched.ConVars["hud_saytext_time"].ShouldBe("5");
        launched.ConVars["cl_chatfilters"].ShouldBe("4");
    }

    [Test]
    public void Load_CorruptFile_GivesDefaultsRatherThanThrowing()
    {
        string file = Path.Combine(_folder, "broken.cfg");
        File.WriteAllText(file, "this is not a config at all");

        ViewerSettings.Load(file).FullScreenMode.ShouldBe(FullScreenMode.Borderless);
    }

    [Test]
    public void Load_EmptyFile_GivesDefaults()
    {
        // Distinct from corrupt: a zero-length file is what a crash mid-write leaves behind, and
        // System.Text.Json treats it as an error rather than as an empty object.
        string file = Path.Combine(_folder, "empty.cfg");
        File.WriteAllText(file, string.Empty);

        ViewerSettings.Load(file).FullScreenMode.ShouldBe(FullScreenMode.Borderless);
    }

    [Test]
    public void Save_ToAnImpossiblePath_ReportsRatherThanThrows()
    {
        // The caller has the status line, so the failure is returned to it. Throwing here would
        // take down a menu click; swallowing would leave the user changing the setting forever.
        string? failure = new ViewerSettings().Save(Path.Combine(_folder, "\0bad", "settings.json"));

        failure.ShouldNotBeNullOrEmpty();
    }

    [Test]
    public void ViewerSettings_TheForm_ExposesAndChangesTheMode()
    {
        // End to end through the shell, since the menu items are what a user actually touches.
        using MainForm form = new();

        form.Session.SetFullScreenExclusive(true);
        form.Session.FullScreenExclusive.ShouldBeTrue();

        form.Session.SetFullScreenExclusive(false);
        form.Session.FullScreenExclusive.ShouldBeFalse();
    }

    [Test]
    public void Parse_AScreenshotFolder_KeepsThePathAsWritten()
    {
        // Quoted, because a Windows path has spaces in it more often than not and Source's own
        // config syntax accepts quotes around a value.
        ViewerSettings settings = ViewerSettings.Parse(
            "cl_screenshot_folder \"D:\\Tf2DemoSalvage\\my shots\"");

        settings.ScreenshotFolder.ShouldBe("D:\\Tf2DemoSalvage\\my shots");

        // The control: absent means null, which is "beside the log", not an empty path that would
        // be created as a folder called "" somewhere unpredictable.
        ViewerSettings.Parse("fps_max 60").ScreenshotFolder.ShouldBeNull();
    }

    [Test]
    public void Parse_AGameFolder_KeepsThePathAsWritten()
    {
        // D210: the folder the picker chose lives here, not in an environment variable.
        ViewerSettings.Parse("cl_game_folder \"G:\\My Games\\Team Fortress 2\\tf\"")
            .GameFolder.ShouldBe("G:\\My Games\\Team Fortress 2\\tf");

        // The control: absent is null, which means "detect it", not an empty path.
        ViewerSettings.Parse("fps_max 60").GameFolder.ShouldBeNull();
    }

    [Test]
    public void Write_AChosenGameFolder_ParsesBackToIt()
    {
        ViewerSettings chosen = new() { GameFolder = "G:\\My Games\\Team Fortress 2\\tf" };

        ViewerSettings.Parse(chosen.Write()).GameFolder.ShouldBe(chosen.GameFolder);

        // Unchosen is written commented out, like every other default.
        new ViewerSettings().Write().ShouldContain("// cl_game_folder ");
    }

    /// <remarks>Off by default (D303).</remarks>
    [Test]
    public void Write_AnOldGameFolder_ParsesBackToItAndNoneIsTheDefault()
    {
        ViewerSettings chosen = new() { OldGameFolder = "F:\\Old Games\\TF2 2013\\tf" };

        ViewerSettings.Parse(chosen.Write()).OldGameFolder.ShouldBe(chosen.OldGameFolder);
        ViewerSettings.Parse(chosen.Write()).GameFolder.ShouldBeNull("the two folders are two settings");

        ViewerSettings.Parse(new ViewerSettings().Write()).OldGameFolder.ShouldBeNull();
    }

    [Test]
    public void Parse_GameFolderAskZero_TurnsTheStartupPickerOff()
    {
        new ViewerSettings().AskForGameFolder.ShouldBeTrue();
        ViewerSettings.Parse("cl_game_folder_ask 0").AskForGameFolder.ShouldBeFalse();
        ViewerSettings.Parse(new ViewerSettings { AskForGameFolder = false }.Write())
            .AskForGameFolder.ShouldBeFalse("a declined picker must stay declined across a save");
    }

    [Test]
    public void ShouldAskForGameFolder_NothingFound_AsksOnlyWhenAllowedAndWatched()
    {
        ViewerSettings asking = new();

        asking.ShouldAskForGameFolder(found: null, headless: false).ShouldBeTrue();

        // Each condition alone suppresses it: a found install, a headless run, a declined picker.
        asking.ShouldAskForGameFolder(found: @"G:\TF2\tf", headless: false).ShouldBeFalse();
        asking.ShouldAskForGameFolder(found: null, headless: true).ShouldBeFalse();
        (asking with { AskForGameFolder = false }).ShouldAskForGameFolder(found: null, headless: false).ShouldBeFalse();
    }

    [Test]
    public void Parse_OneCommandOntoExistingSettings_LeavesTheOthersAlone()
    {
        // **This is what makes `+command value` safe as a launch option.** Parsing a single command
        // from the command line starts from whatever the config file already said; without the
        // `onto` argument it would start from the defaults, and passing one setting at startup
        // would silently reset every other one the user had chosen.
        ViewerSettings configured = ViewerSettings.Parse(
            "fps_max 60\nviewmodel_fov 54\ntexture_quality 256");

        configured.FrameRateLimit.ShouldBe(60);

        ViewerSettings overridden = ViewerSettings.Parse(
            "cl_screenshot_folder \"D:\\shots\"", onto: configured);

        overridden.ScreenshotFolder.ShouldBe("D:\\shots");

        // Everything the config chose survives — this is the assertion the feature turns on.
        overridden.FrameRateLimit.ShouldBe(60);
        overridden.ViewmodelFieldOfView.ShouldBe(54f, 0.01f);
        overridden.TextureQuality.ShouldBe(configured.TextureQuality);
    }

    [TestCase(0, Microsoft.Extensions.Logging.LogLevel.Information)]
    [TestCase(1, Microsoft.Extensions.Logging.LogLevel.Debug)]
    [TestCase(2, Microsoft.Extensions.Logging.LogLevel.Trace)]
    public void Verbosity_ForEachDeveloperLevel_IsTheLevelTheDocumentationPromises(
        int developer, Microsoft.Extensions.Logging.LogLevel expected)
    {
        // **`Developer`'s own doc states this mapping in prose**, and `MainForm` implemented it in a
        // switch (B208) — the same rule in two projects with only one of them running. Now the doc
        // describes a property that is tested, so the two cannot drift apart.
        new ViewerSettings { Developer = developer }.Verbosity.ShouldBe(expected);
    }

    [Test]
    public void Verbosity_AboveTwo_IsStillTraceRatherThanFallingToTheDefault()
    {
        // **`developer` is a Source ConVar and a user may type any number.** `ViewerSettings` clamps
        // to 0..2 when reading a config, but a value set another way must still mean "as much as
        // possible" — an `== 2` would silently drop `developer 3` back to Information, which is the
        // opposite of what was asked for.
        new ViewerSettings { Developer = 9 }.Verbosity
            .ShouldBe(Microsoft.Extensions.Logging.LogLevel.Trace);
    }

    /// <summary>
    /// The three switches the golden comparison isolates a term with (B161): Valve's own names, so the same line
    /// pins both sides. Defaults are the engine's — bloom on, no forced scale, HUD drawn — and smooth lightmaps on, which
    /// is what TF2's client sets on a first start with DirectX 9.5 or later (`cdll_client_int.cpp:1187-1195`, B1084).
    /// </summary>
    [Test]
    public void Load_NoFile_LeavesPostProcessingAndHudAtTheEngineDefaults()
    {
        ViewerSettings settings = ViewerSettings.Load(Path.Combine(_folder, "absent.cfg"));

        settings.DisableBloom.ShouldBeFalse();
        settings.ColorCorrects.ShouldBeTrue("bin/dxsupport.cfg at DirectX 9 and above (B1253)");
        settings.BicubicLightmap.ShouldBeTrue();
        settings.ForceToneMapScale.ShouldBe(0f);
        settings.DrawHud.ShouldBeTrue();
    }

    [Test]
    public void Load_PostProcessingSwitches_ReadsEachOne()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, "mat_disable_bloom 1\nmat_colorcorrection 0\nr_lightmap_bicubic 0\nmat_force_tonemap_scale 0.7\ncl_drawhud 0\n");

        ViewerSettings settings = ViewerSettings.Load(file);

        settings.DisableBloom.ShouldBeTrue();
        settings.ColorCorrects.ShouldBeFalse();
        settings.BicubicLightmap.ShouldBeFalse();
        settings.ForceToneMapScale.ShouldBe(0.7f);
        settings.DrawHud.ShouldBeFalse();
    }

    /// <summary>
    /// `r_glint_alwaysdraw` and `r_glint_procedural`, both default 0 and flags 0 in `studiorender.dll` (`0x180001060`,
    /// `0x1800010a0`), read from a config as a user's own would set them (D69, B725).
    /// </summary>
    [TestCase("", false, false)]
    [TestCase("r_glint_alwaysdraw 1\n", true, false)]
    [TestCase("r_glint_procedural 1\n", false, true)]
    public void Load_TheGlintConVars_ReadEachOverTheEngineDefaults(string contents, bool alwaysDraw, bool procedural)
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, contents);

        ViewerSettings.Load(file).EyeGlint.ShouldBe(new GlintSwitches(alwaysDraw, procedural));
    }

    /// <summary>`mat_bumpmap`, default 1 in TF2's own `cvarlist.log`, read from a config; TF2's shipped `low.cfg` sets 0 (B720).</summary>
    [TestCase("", true)]
    [TestCase("mat_bumpmap 0\n", false)]
    [TestCase("mat_bumpmap 1\n", true)]
    public void Load_MatBumpmap_ReadsTheSwitchOverAnEngineDefaultOfOn(string contents, bool expected)
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, contents);

        ViewerSettings.Load(file).BumpMap.ShouldBe(expected);
    }

    /// <summary>The speech ducker's five ConVars, engine.dll's defaults (DuckerConVarConformanceTests) and a config's (B719).</summary>
    [Test]
    public void Load_TheDuckerConVars_ReadEachOverTheEngineDefaults()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, string.Empty);

        ViewerSettings defaults = ViewerSettings.Load(file);

        defaults.DuckingOff.ShouldBeTrue();
        defaults.DuckToVolume.ShouldBe(0.55f);
        defaults.DuckerAttackTime.ShouldBe(0.5f);
        defaults.DuckerReleaseTime.ShouldBe(2.5f);
        defaults.DuckerThreshold.ShouldBe(0.15f);
        defaults.DisableMixerDuck.ShouldBeFalse();
        (defaults.RoomEffectOff, defaults.RoomEffectSlowCpu, defaults.RoomEffectStereo, defaults.RoomEffectVolume).ShouldBe((false, false, false, 1f));

        File.WriteAllText(
            file,
            "snd_ducking_off 0\nsnd_ducktovolume 0.3\nsnd_duckerattacktime 0.25\nsnd_duckerreleasetime 4\nsnd_duckerthreshold 0.5\nsnd_disable_mixer_duck 1\n");

        ViewerSettings set = ViewerSettings.Load(file);

        set.DuckingOff.ShouldBeFalse();
        set.DuckToVolume.ShouldBe(0.3f);
        set.DuckerAttackTime.ShouldBe(0.25f);
        set.DuckerReleaseTime.ShouldBe(4f);
        set.DuckerThreshold.ShouldBe(0.5f);
        set.DisableMixerDuck.ShouldBeTrue();

        // The paint's thread is on, where TF2's `snd_mix_async` is 0 (D304).
        (defaults.MixAhead, defaults.MixAsync).ShouldBe((0.1f, true));
        File.WriteAllText(file, "snd_mixahead 0.05\nsnd_mix_async 0\n");
        ViewerSettings paint = ViewerSettings.Load(file);
        (paint.MixAhead, paint.MixAsync).ShouldBe((0.05f, false));

        File.WriteAllText(file, "dsp_off 1\n");
        ViewerSettings off = ViewerSettings.Load(file);
        (off.RoomEffectOff, off.RoomEffectSlowCpu).ShouldBe((true, false));

        File.WriteAllText(file, "dsp_slow_cpu 1\n");
        ViewerSettings slow = ViewerSettings.Load(file);
        (slow.RoomEffectOff, slow.RoomEffectSlowCpu).ShouldBe((false, true));

        File.WriteAllText(file, "dsp_enhance_stereo 1\ndsp_volume 0.5\ndsp_room 1\ndsp_water 0\ndsp_spatial 41\n");
        ViewerSettings stereo = ViewerSettings.Load(file);
        (stereo.RoomEffectStereo, stereo.RoomEffectVolume, stereo.RoomEffectSlowCpu).ShouldBe((true, 0.5f, false));
        (stereo.RoomEffectRoom, stereo.RoomEffectWater, stereo.RoomEffectSpatial).ShouldBe((1, 0, 41));
        (slow.RoomEffectRoom, slow.RoomEffectWater, slow.RoomEffectSpatial).ShouldBe((0, 14, 40));
    }

    /// <summary>
    /// `r_shader_srgb` (default 0, shaderapidx9.dll 0x180001120) is read from a config, its three documented values and an
    /// undocumented 5, stored as given: the ConVar has no bounds (the four-argument constructor 0x18003ed80).
    /// </summary>
    [TestCase("", 0)]
    [TestCase("r_shader_srgb 1\n", 1)]
    [TestCase("r_shader_srgb -1\n", -1)]
    [TestCase("r_shader_srgb 5\n", 5)]
    public void Load_ShaderSrgb_ReadsTheConfigOrKeepsTheDefault(string line, int expected)
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, line);

        ViewerSettings.Load(file).ShaderSrgb.ShouldBe(expected);
    }

    /// <remarks>
    /// Three of Valve's switches a config or a command line may carry, which were logged as set and reached nothing
    /// (B521): `mat_specular` ("If mat_specular 0, then get rid of envmap"), `mat_fullbright` (0, 1 or 2) and
    /// `r_dopixelvisibility` (`c_pixel_visibility.cpp:24`), under which a glow's occlusion is a line trace.
    /// </remarks>
    [Test]
    public void Load_SpecularFullbrightAndPixelVisibility_ReadsEachOne()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, "mat_specular 0\nmat_fullbright 2\nr_dopixelvisibility 0\n");

        ViewerSettings settings = ViewerSettings.Load(file);

        settings.Specular.ShouldBeFalse();
        settings.Fullbright.ShouldBe(2);
        settings.DoPixelVisibility.ShouldBeFalse();
    }

    /// <remarks>
    /// `cl_crosshair_red/green/blue` (tf_hud_crosshair.cpp:23-25): Valve's default is 200 each, a near-white; a config's
    /// green, as the owner runs, must come through.
    /// </remarks>
    [Test]
    public void Load_ACrosshairColour_ReadsEachChannel()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, "cl_crosshair_red 0\ncl_crosshair_green 255\ncl_crosshair_blue 0\n");

        ViewerSettings settings = ViewerSettings.Load(file);

        (settings.Crosshair.Red, settings.Crosshair.Green, settings.Crosshair.Blue).ShouldBe((0, 255, 0));
    }

    [Test]
    public void Load_NoCrosshairColour_KeepsValvesTwoHundred()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, "cl_drawhud 1\n");

        ViewerSettings settings = ViewerSettings.Load(file);

        (settings.Crosshair.Red, settings.Crosshair.Green, settings.Crosshair.Blue).ShouldBe((200, 200, 200));
    }

    [Test]
    public void Load_WithNoneOfTheThree_KeepsValvesDefaults()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, "cl_drawhud 0\n");

        ViewerSettings settings = ViewerSettings.Load(file);

        settings.Specular.ShouldBeTrue();
        settings.Fullbright.ShouldBe(0);
        settings.DoPixelVisibility.ShouldBeTrue();
    }

    /// <remarks>`mat_fullbright` has three states and no fourth: anything else is not one of the substitutions.</remarks>
    [TestCase("3", 0)]
    [TestCase("-1", 0)]
    [TestCase("1", 1)]
    public void Load_AFullbrightOutsideItsThreeStates_IsOff(string written, int expected)
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllText(file, $"mat_fullbright {written}\n");

        ViewerSettings.Load(file).Fullbright.ShouldBe(expected);
    }

    [TestCase("snd_musicvolume nan", "snd_musicvolume nan")]
    [TestCase("snd_musicvolume 0.3", "snd_musicvolume 0.3")]
    [TestCase("snd_musicvolume 7", "snd_musicvolume 1.000000")]
    public void Write_AMusicVolume_IsSavedAsTheEngineStoresIt(string config, string expected)
    {
        string written = ViewerSettings.Parse(config).Write();

        written.ShouldNotContain("NaN", Case.Sensitive);
        written.ShouldContain(expected);
    }

    /// <remarks>`snd_surround_speakers`, "-1" by default (engine.dll FUN_180001f20), decides headphones or two speakers (B724).</remarks>
    [TestCase("", -1, true)]
    [TestCase("snd_surround_speakers 0", 0, true)]
    [TestCase("snd_surround_speakers 2", 2, false)]
    public void Parse_ASurroundSpeakers_IsReadAndSavedAndPicksTheDevice(string config, int expected, bool headphones)
    {
        ViewerSettings settings = ViewerSettings.Parse(config);

        settings.SurroundSpeakers.ShouldBe(expected);
        Tf2DemoSalvage.Audio.SpeakerPan.IsHeadphones(settings.SurroundSpeakers).ShouldBe(headphones);
        ViewerSettings.Parse(settings.Write()).SurroundSpeakers.ShouldBe(expected, "and saved as it was read");
    }

    /// <remarks>`voice_steal`, "2" by default (engine.dll FUN_180002180), read by the channel steal (B730).</remarks>
    [TestCase("", 2)]
    [TestCase("voice_steal 0", 0)]
    [TestCase("voice_steal 1", 1)]
    public void Parse_AVoiceSteal_IsReadAndSaved(string config, int expected)
    {
        ViewerSettings settings = ViewerSettings.Parse(config);

        settings.VoiceSteal.ShouldBe(expected);
        ViewerSettings.Parse(settings.Write()).VoiceSteal.ShouldBe(expected, "and saved as it was read");
    }

    /// <remarks>`snd_delay_sound_shift`, "0.01" by default (engine.dll FUN_180001960), read by each server-timed start (B732).</remarks>
    [TestCase("", 0.01f)]
    [TestCase("snd_delay_sound_shift 0", 0f)]
    [TestCase("snd_delay_sound_shift 0.05", 0.05f)]
    [TestCase("snd_delay_sound_shift 0.0004", 0.0004f)]
    [TestCase("snd_delay_sound_shift 0.0098", 0.0098f)]
    public void Parse_ADelaySoundShift_IsReadAndSaved(string config, float expected)
    {
        ViewerSettings settings = ViewerSettings.Parse(config);

        settings.DelaySoundShift.ShouldBe(expected);
        ViewerSettings.Parse(settings.Write()).DelaySoundShift.ShouldBe(expected, "and saved as it was read");
    }

    /// <remarks>
    /// **A ConVar's number is `atof` of its string** (B823; `ConVar::InternalSetValue`, `src/tier1/convar.cpp:792`): leading
    /// white space, the longest numeric prefix, 0 when there is none. A console set of `name 0.05 2` holds `0.05 2`.
    /// </remarks>
    [TestCase("0.05 2", 0.05f)]
    [TestCase(" 0.05x", 0.05f)]
    [TestCase("abc", 0f)]
    public void Set_ANumberWithTextAroundIt_ReadsAsAtof(string value, float expected)
    {
        ViewerSettings.Parse(string.Empty).Set(ViewerSettings.DelaySoundShiftCommand, value).DelaySoundShift.ShouldBe(expected);
    }

    /// <remarks>
    /// **A settings file's lone byte survives a load and a save** (B823 review 1, Fable). No ConVar value a config set is
    /// written — `Write` emits only the settings this viewer types, and the strings among them are folders — so the one
    /// route for a lone byte into the file is the file itself, edited by hand in a legacy code page. Loaded, its `E9` is
    /// U+DCE9; saved, it is `E9` again, where UTF-8 replacement would have written `EF BF BD` over the user's folder name.
    /// </remarks>
    [Test]
    public void Save_ALoadedFileWithALoneByte_WritesTheSameByte()
    {
        string file = Path.Combine(_folder, "settings.cfg");
        File.WriteAllBytes(file, System.Text.Encoding.Latin1.GetBytes("cl_screenshot_folder \"D:\\caf\u00E9\"\n"));

        ViewerSettings loaded = ViewerSettings.Load(file);
        loaded.ScreenshotFolder.ShouldBe("D:\\caf\uDCE9");
        loaded.Save(file).ShouldBeNull();

        System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file)).ShouldContain("D:\\caf\u00E9\"", Case.Sensitive);
    }

    /// <remarks>
    /// **A UTF-16 or UTF-32 settings file is read, not taken for defaults and saved over** (B823 review 2, Fable).
    /// `File.ReadAllText` honoured those marks; reading the bytes as UTF-8 made the file nothing the parser knew, so the
    /// viewer started on defaults and its next save destroyed the file. Each mark is read, and the save is UTF-8.
    /// </remarks>
    [TestCase("utf-16")]
    [TestCase("utf-16BE")]
    [TestCase("utf-32")]
    [TestCase("utf-32BE")]
    public void Load_ASettingsFileWithAUnicodeMark_ReadsItsSettings(string encoding)
    {
        string file = Path.Combine(_folder, "settings.cfg");
        System.Text.Encoding writer = encoding == "utf-32BE"
            ? new System.Text.UTF32Encoding(bigEndian: true, byteOrderMark: true)
            : System.Text.Encoding.GetEncoding(encoding);
        File.WriteAllBytes(file, [.. writer.GetPreamble(), .. writer.GetBytes("r_decals 77\n")]);

        ViewerSettings.Load(file).Decals.ShouldBe(77);
    }

    /// <remarks>
    /// **An int setting is `GetInt`** (B823 review 1, Sonnet): the float truncated as MSVC's `cvttss2si`, so `nan` and
    /// `1e10` are `0x80000000`, where C#'s `(int)` gives 0 and int.MaxValue.
    /// </remarks>
    [TestCase("nan", int.MinValue)]
    [TestCase("1e10", int.MinValue)]
    [TestCase("0x40 x", 64)]
    public void Set_ADecalCountAtofReads_IsGetInt(string value, int expected)
    {
        ViewerSettings.Parse(string.Empty).Set(ViewerSettings.DecalsCommand, value).Decals.ShouldBe(expected);
        ViewerSettings.Parse(string.Empty).Set(ViewerSettings.MaxModelDecalCommand, value).MaxModelDecals.ShouldBe(expected);
    }

    /// <remarks>
    /// **The clamp reads the same `atof`** (`convar.cpp:792-798`): `volume 2 x` is 2, past `volume`'s max of 1, so its string
    /// is stored as `"%f"` of the clamp.
    /// </remarks>
    [Test]
    public void ConVarText_ABoundedNumberWithTrailingText_IsClampedAsTheEngineStoresIt()
    {
        ViewerSettings.Parse(string.Empty).Set(ViewerSettings.VolumeCommand, "2 x").ConVarText(ViewerSettings.VolumeCommand).ShouldBe("1.000000");
    }

    [Test]
    public void Parse_ASavedNanMusicVolume_ReadsBackAsNan()
    {
        string saved = ViewerSettings.Parse("snd_musicvolume nan").Write();

        float.IsNaN(ViewerSettings.Parse(saved).MusicVolume).ShouldBeTrue("Math.Clamp keeps NaN, as ClampValue's two tests do");
    }
}
