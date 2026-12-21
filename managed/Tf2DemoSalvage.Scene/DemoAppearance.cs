using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What the players in a demo look like, resolved once the install is open.</summary>
/// <remarks>
/// **This was <c>MainForm.EnsureWeaponRoles</c>** (B188, D90): walking a timeline, reading an
/// archive and building an appearance. None of it is window work and none of it had a test.
///
/// **It is the member that already caused a shipped regression, which is why its shape changed.**
/// When `AddViewmodel` moved out of the form, the call to `EnsureWeaponRoles` went with it by
/// accident: every weapon suffix answered null and every player animated with the generic primary
/// pose — the right weapon, the wrong hold, on everybody. An analyzer caught it, but only because
/// the method became unreachable; had one other caller remained, nothing would have said a word.
///
/// **So the wiring is the RETURN VALUE now.** The old method wrote into `MomentScene.Appearance` as
/// a side effect, and a side effect is exactly the thing that goes missing when code moves —
/// B193's whole subject. <see cref="Ensure"/> hands back the appearance to use, which a caller
/// cannot benefit from without assigning it.
///
/// **Lazy on purpose, and this is a constraint rather than an optimisation.** The archives open
/// AFTER a demo is applied, so building as the demo opens reads nothing — the first attempt did exactly
/// that and produced an empty table in silence. The level's precache calls this once the map read has
/// opened the install (B933), and each moment calls it again, answering instantly once built.
/// </remarks>
public static class DemoAppearance
{
    /// <summary>An appearance that knows nothing, used until the install can be read.</summary>
    /// <remarks>
    /// **A sentinel compared by identity**, both here and by `MomentScene`'s "no player appearance"
    /// report, so it has to be one instance. It is also what makes "nothing built yet"
    /// distinguishable from "built, and this demo genuinely resolved no models" — a distinction the
    /// null-object pattern loses unless something keeps it (D83).
    /// </remarks>
    public static IPlayerAppearance None => NoAppearance.Instance;

    /// <summary>The appearance to use, building it the first time the install can be read.</summary>
    /// <param name="current">What the caller is using now; returned unchanged once it is real.</param>
    /// <param name="demo">What the open demo gives the faces, or null when none is open.</param>
    /// <param name="game">What the install provides, or null before it is opened.</param>
    /// <param name="log">Where what the install holds is reported.</param>
    /// <returns>The appearance to use, which the caller must assign.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="log"/> is null.</exception>
    /// <remarks>
    /// Weapon roles and scenes are read the first time one is asked for and kept (<see cref="WeaponRoles"/>, B351): a role costs
    /// an ICE decryption, and a scene a CRC search, an LZMA decompression and an event walk. The walk's and the recorder's
    /// hosts ask on threads of their own, so what is kept is concurrent.
    /// </remarks>
    public static IPlayerAppearance Ensure(
        IPlayerAppearance current, FaceFeed? demo, GameContent? game, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);

        if (current is not NoAppearance || demo is null || game is null)
        {
            return current;
        }

        ConcurrentDictionary<string, FlexSettings?> expressionFiles = new(StringComparer.OrdinalIgnoreCase);
        FlexSettings? Expression(string name) => expressionFiles.GetOrAdd(name, file => ReadExpression(game, file, log));

        // Null when the install has no `scenes.image`, which leaves every taunt unresolved rather than failing: the same
        // degradation the class models and the item schema take.
        SceneImage? scenes = game.Archives.Read(ScenePath) is { Length: > 0 } image ? SceneImage.Read(image) : null;
        ConcurrentDictionary<string, SceneTaunt?> taunts = new(StringComparer.Ordinal);

        log.LogInformation(
            "{Message}",
            scenes is null
                ? "scenes: no scenes.image, so taunts will not resolve"
                : $"scenes: {scenes.Count.ToString("N0", CultureInfo.InvariantCulture)} in the archive");

        // **The item schema comes along because a player's body number needs it** (B352): a hat
        // hides the head it replaces, and only `items_game.txt` says which part that is. Reached
        // for here rather than by the scene for the same reason the class models are — this is the
        // one place that already holds the install. Its `anim_slot` decides the weapon's table too (B105).
        (Dictionary<string, Sentence> sentences, Dictionary<string, float> lengths) = Sentences(game, log);

        GameAppearance appearance = new(
            game.Classes,
            new WeaponRoles(game.Archives.Read),
            game.Weapons.Items,
            scene => scenes is null || scene.Length == 0
                ? null
                : taunts.GetOrAdd(scene, name => ReadScene(scenes, name, Expression, log)))
        {
            Faces = new FaceSources(
                demo,
                sentences,
                Expression,
                lengths,

                // A sound the cache lists no count for — every MP3, an ADPCM wave, a map's own — is read from its file;
                // the path is the cache's spelling, and a .wav name may be served by its .mp3.
                path =>
                {
                    string file = path.Replace('\\', '/');
                    return (game.Archives.Read(file) ?? game.Archives.Read(System.IO.Path.ChangeExtension(file, ".mp3"))) is { } bytes
                        ? SoundLength.Seconds(bytes)
                        : null;
                }),
        };

        // Before play, as `S_PrecacheSound` creates each source at level load (B595 part 6).
        long lengthsFrom = System.Diagnostics.Stopwatch.GetTimestamp();
        appearance.Faces.PrecacheLengths();
        log.LogInformation(
            "{Message}",
            "face sound lengths read before play in " +
            System.Diagnostics.Stopwatch.GetElapsedTime(lengthsFrom).TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms");

        return appearance;
    }

    /// <summary>The VPKs' sound caches that carry sentences (B513) — the voice archive and the misc one.</summary>
    private static readonly string[] SoundCaches =
        ["tf2_sound_vo_english.vpk.sound.cache", "tf2_sound_misc.vpk.sound.cache", "tf2_misc.vpk.sound.cache"];

    /// <summary>
    /// Every cached sentence, by sound path (B513). **TF2's voice lines are MP3s with no phoneme chunk**, so the
    /// engine's lip sync reads the sentence the sound cache stores beside the VPK (<c>CAudioSourceCachedInfo::Restore</c>,
    /// x64 <c>engine.dll</c> <c>0x180053740</c>); a missing or unreadable cache moves no mouth.
    /// </summary>
    private static (Dictionary<string, Sentence> Sentences, Dictionary<string, float> Lengths) Sentences(
        GameContent game, ILogger log)
    {
        Dictionary<string, Sentence> all = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, float> lengths = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in SoundCaches)
        {
            if (game.Archives.Read(name) is not { Length: > 0 } bytes)
            {
                continue;
            }

            try
            {
                (Dictionary<string, Sentence> sentences, Dictionary<string, float> cached) = SoundCacheFile.ReadAll(bytes);

                foreach ((string path, Sentence sentence) in sentences)
                {
                    all.TryAdd(path, sentence);
                }

                foreach ((string path, float length) in cached)
                {
                    lengths.TryAdd(path, length);
                }
            }
            catch (System.IO.InvalidDataException failure)
            {
                log.LogWarning(failure, "sentences: {Cache} could not be read", name);
            }
        }

        log.LogInformation(
            "{Message}",
            $"sentences: {all.Count.ToString(CultureInfo.InvariantCulture)} cached for lip sync, " +
            $"{lengths.Count.ToString(CultureInfo.InvariantCulture)} sound lengths");
        return (all, lengths);
    }

    /// <summary>Where the compiled choreography archive sits inside the game's VPKs (B351).</summary>
    private const string ScenePath = "scenes/scenes.image";

    /// <summary>What a scene holds, or null when the archive has none of that name or its entry cannot be read.</summary>
    private static SceneTaunt? ReadScene(SceneImage scenes, string name, Func<string, FlexSettings?> expression, ILogger log)
    {
        try
        {
            return scenes.TauntFor(name, expression);
        }
        catch (System.IO.InvalidDataException failure)
        {
            log.LogWarning(failure, "scenes: {Scene} could not be read", name);
            return null;
        }
    }

    /// <summary>
    /// <c>expressions/%s.vfe</c> (<c>c_baseflex.cpp:465</c>), or null when absent or unreadable — the engine then
    /// skips the event, and so does the face (B513).
    /// </summary>
    private static FlexSettings? ReadExpression(GameContent game, string name, ILogger log)
    {
        string path = "expressions/" + name.Replace('\\', '/') + ".vfe";

        if (game.Archives.Read(path) is not { Length: > 0 } bytes)
        {
            log.LogInformation("{Message}", $"expressions: {path} is not in the archives, so its events move no face");
            return null;
        }

        try
        {
            return FlexSettings.Read(bytes);
        }
        catch (System.IO.InvalidDataException failure)
        {
            log.LogWarning(failure, "expressions: {Path} could not be read", path);
            return null;
        }
    }
}
