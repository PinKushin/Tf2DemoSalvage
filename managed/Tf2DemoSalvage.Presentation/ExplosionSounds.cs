using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Every explosion's sound, emitted as the client emits it — a sound no demo carries (B415).</summary>
/// <remarks>
/// **`TFExplosionCallback` plays it itself**: `C_BaseEntity::EmitSound( filter, SOUND_FROM_WORLD, pszSound,
/// &amp;vecOrigin )` with a <c>CLocalPlayerFilter</c> (`tf_fx_explosions.cpp:162-163`), so the server never sends it
/// and `svc_Sounds` never carries it. A viewer that plays only what the demo recorded is silent for every blast.
///
/// **What the engine does with the name** is `CSoundEmitterSystem::EmitSoundByHandle`
/// (`SoundEmitterSystem.cpp:450-525`): `GetParametersForSoundEx` resolves the script entry — its channel and
/// soundlevel, a volume and a pitch drawn from its ranges, one of its waves — and hands them to
/// `enginesound->EmitSound` from entity 0 at the blast's origin. `EmitSound_t`'s flags default to 0
/// (`shareddefs.h:837`) and this overload sets none, so `SND_CHANGE_PITCH`/`SND_CHANGE_VOL` never override the draws.
///
/// ***Interpolated:* the draws.** The engine takes them from its global random stream, whose state depends on every
/// other draw the client made and is recorded nowhere. Each blast here is its own stream of Valve's generator, seeded
/// by the blast's place in the recording, so a seek replays the same draws rather than different ones each time. The
/// WAVE is not interpolated in the same way: it is dealt from the script's availability flags when it plays (B503), and
/// the draws are made there, from the blast's stream, because how many numbers the wave takes depends on the flags (B782).
/// </remarks>
public static class ExplosionSounds
{
    /// <summary>`SOUND_FROM_WORLD` — the entity an explosion's sound comes from.</summary>
    public const int FromWorld = 0;

    /// <summary>What <see cref="SceneSound.SoundNumber"/> holds for a sound no precache index named.</summary>
    public const int NotPrecached = -1;

    /// <summary>
    /// The script a blast plays: `TFExplosionCallback`'s pick (<see cref="ExplosionEffects.SoundFor"/>), with its item's
    /// replacement for the local team it fired under (`tf_fx_explosions.cpp:142`, <see cref="SceneExplosion.LocalTeam"/>).
    /// </summary>
    /// <param name="effects">The install's explosion effects.</param>
    /// <param name="items">The item schema, or null for none.</param>
    /// <returns>The picker.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="effects"/> is null.</exception>
    public static Func<SceneExplosion, string> Picker(ExplosionEffects effects, ItemSchema? items)
    {
        ArgumentNullException.ThrowIfNull(effects);

        return blast => effects.SoundFor(
            blast,
            (item, weaponSound) => items?.WeaponSoundReplacement(item, blast.LocalTeam ?? 0, weaponSound),
            hasLocalPlayer: blast.LocalTeam is not null);
    }

    /// <summary>
    /// Every script a blast can sound, for the level load to precache: the weapon scripts' explosion sounds
    /// (<see cref="ExplosionEffects.Sounds"/>) and every team's replacement of every shoot sound of each carried item.
    /// </summary>
    /// <param name="effects">The install's explosion effects.</param>
    /// <param name="items">The item schema, or null for none.</param>
    /// <param name="carried">The item definitions the recording's weapons carry (<c>CarriedItems</c>).</param>
    /// <returns>Each script once.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The server's precache, as the client receives it in the sound precache table** (the route `DemoSounds.ModelWaves`
    /// takes too, finding 87): `CTFWeaponBase::Precache` (tf_weaponbase.cpp:465-467) and `CBaseCombatWeapon::Precache`'s every
    /// `GetShootSound` (basecombatweapon_shared.cpp:302-309), which is the item's replacement for the WEAPON's team
    /// (tf_weaponbase.cpp:4668-4688). The client's own `PrecacheScriptSound` only looks the index up
    /// (SoundEmitterSystem.cpp:1427-1433). Not the blasts the recording fires, which only a walk of the whole file knows (D283).
    ///
    /// **Every team's replacement, above Valve in load timing only**: the callback picks by the LOCAL team
    /// (tf_fx_explosions.cpp:142), which can name a script no weapon precached, and TF2 loads that at first play. This list
    /// loads it with the level, as the whole-demo list it replaces did (B570). What plays is unchanged.
    /// </remarks>
    public static IEnumerable<string> Scripts(ExplosionEffects effects, ItemSchema? items, IEnumerable<int> carried)
    {
        ArgumentNullException.ThrowIfNull(effects);
        ArgumentNullException.ThrowIfNull(carried);

        // TEAM_VISUAL_SECTIONS' teams: the base visuals (any other team), red, blue and MvM's giant robots.
        int[] teams = [0, 2, 3, 4];

        IEnumerable<string> replaced = items is null
            ? []
            : carried.Distinct().SelectMany(item => teams.SelectMany(team => Enumerable.Range(0, ItemSchema.WeaponSoundCount)
                .Select(sound => items.WeaponSoundReplacement(item, team, sound))))
                .OfType<string>()
                .Where(static sound => sound.Length > 0);

        return effects.Sounds().Concat(replaced).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The sound each blast makes, in the blasts' own order.</summary>
    /// <param name="blasts">The explosions, in tick order.</param>
    /// <param name="soundFor">The script name a blast plays — <c>ExplosionEffects.SoundFor</c>.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <returns>One sound per blast whose name a script declares.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> For(
        IReadOnlyList<SceneExplosion> blasts,
        Func<SceneExplosion, string> soundFor,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts) =>
        Between(blasts, int.MinValue, int.MaxValue, soundFor, scripts);

    /// <summary>
    /// The sounds of the blasts fired by the frames of (<paramref name="after"/>, <paramref name="through"/>]: what
    /// `TFExplosionCallback` emits in a frame that fires them (D283), each drawn from its place in <paramref name="blasts"/>.
    /// </summary>
    /// <param name="blasts">Every blast the host fired, in tick order (<c>ExplosionFeed.All</c>).</param>
    /// <param name="after">The last tick already sounded.</param>
    /// <param name="through">The last tick to sound.</param>
    /// <param name="soundFor">The script name a blast plays — <c>ExplosionEffects.SoundFor</c>.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <returns>One sound per blast in the span whose name a script declares; an empty frame allocates nothing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> Between(
        IReadOnlyList<SceneExplosion> blasts,
        int after,
        int through,
        Func<SceneExplosion, string> soundFor,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        ArgumentNullException.ThrowIfNull(blasts);
        ArgumentNullException.ThrowIfNull(soundFor);
        ArgumentNullException.ThrowIfNull(scripts);

        // From the end: a played frame's blasts are the feed's last.
        int start = blasts.Count;

        // By the frame that fired each (`SceneExplosion.FrameTick`), which is where the callback emits its sound.
        while (start > 0 && blasts[start - 1].FrameTick > after)
        {
            start--;
        }

        List<SceneSound>? sounds = null;
        UniformRandomStream? random = null;

        for (int index = start; index < blasts.Count && blasts[index].FrameTick <= through; index++)
        {
            SceneExplosion blast = blasts[index];

            // `GetParametersForSoundEx` fails for a name no script declares, and `EmitSoundByHandle` returns.
            if (!scripts.TryGetValue(soundFor(blast), out SoundScriptEntry entry) || entry.Waves.Count == 0)
            {
                continue;
            }

            random ??= new UniformRandomStream();
            random.SetSeed(index);

            (sounds ??= []).Add(FromWorldAt(entry, random, blast.Tick, (blast.X, blast.Y, blast.Z), emitted: true) with
            {
                Order = new ClientSoundOrder(ClientSoundPhase.TempEntities, blast.TempEntity, 0),
                DealtBySkip = blast.Reliable,
            });
        }

        return sounds ?? (IReadOnlyList<SceneSound>)[];
    }

    /// <summary>`EmitSoundByHandle` from `SOUND_FROM_WORLD` at an origin: one wave, a volume and a pitch drawn from the entry.</summary>
    /// <param name="entry">The script entry, which has at least one wave.</param>
    /// <param name="random">The stream the draws come from, already seeded.</param>
    /// <param name="tick">When it starts.</param>
    /// <param name="at">Where.</param>
    /// <param name="emitted">
    /// `isbeingemitted`: true for a sound emitted by script name (`EmitSoundByHandle`), which deals its wave; false for a
    /// plain `GetParametersForSound`, which only reads the deck (B503).
    /// </param>
    /// <param name="after">The `GetParametersForSound` drawn on <paramref name="random"/> just before this one, or null.</param>
    /// <param name="scaled">A `CSoundPatch`'s `Init` draw (<see cref="ScriptWaveDraw.Scaled"/>).</param>
    /// <param name="leads">Another draw will be made after this one (<see cref="ScriptWaveDraw.Leads"/>).</param>
    /// <param name="kept">A later change or stop names this patch (<see cref="ScriptWaveDraw.Kept"/>).</param>
    /// <returns>
    /// The sound as a full deck would deal it; its own draws are made again, against the flags, when it plays
    /// (<see cref="SceneSound.WaveDraw"/>, `ScriptWaveDeck.Deal`).
    /// </returns>
    internal static SceneSound FromWorldAt(
        SoundScriptEntry entry,
        UniformRandomStream random,
        int tick,
        (float X, float Y, float Z) at,
        bool emitted,
        ScriptWaveDraw? after = null,
        bool scaled = false,
        bool leads = false,
        bool kept = false)
    {
        ScriptWaveDraw draw = new(entry.Name, emitted, after?.Stream ?? random.Position)
        {
            After = after,
            Scaled = scaled,
            Leads = leads,
            Kept = kept,
        };

        // `GetParametersForSound` (soundemittersystem.dll FUN_180003370), in its order, from one stream: volume, pitch, the
        // wave (FUN_180005680's `RandomInt( 0, count - 1 )` over the AVAILABLE waves), then the soundlevel. Here every wave
        // counts as available, which is what the deal at play time corrects (B782); `random` goes on from there for the
        // producer's next draw, which the deal makes again too.
        float volume = random.RandomFloat(entry.Volume.Low, entry.Volume.High);
        int pitch = (int)random.RandomFloat(entry.Pitch.Low, entry.Pitch.High);
        int wave = random.RandomInt(0, entry.Waves.Count - 1);
        int soundLevel = (int)random.RandomFloat(entry.SoundLevel.Low, entry.SoundLevel.High);

        return new SceneSound(
            tick, entry.Waves[wave], NotPrecached, FromWorld, entry.Channel, volume, soundLevel, pitch,
            DelaySeconds: 0f, at.X, at.Y, at.Z)
        {
            WaveDraw = draw,
        };
    }

    /// <summary>
    /// Two tick-ordered sound lists as one: within a tick by <see cref="SceneSound.Order"/> — `OnRenderStart`'s phases, then
    /// the temp entities' stream order (B505) — and the first list's first where both are equal.
    /// </summary>
    /// <param name="demo">What the recording carried, in tick order.</param>
    /// <param name="effects">What the client emits itself, in tick order.</param>
    /// <returns>Both, in tick order.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// A merge rather than a sort, because <see cref="SoundSchedule"/> walks the result with a cursor and both inputs
    /// are already in order; a sort would also be free to reorder two sounds on one tick, which a merge never does.
    /// </remarks>
    public static IReadOnlyList<SceneSound> Merged(IReadOnlyList<SceneSound> demo, IReadOnlyList<SceneSound> effects)
    {
        ArgumentNullException.ThrowIfNull(demo);
        ArgumentNullException.ThrowIfNull(effects);

        List<SceneSound> merged = new(demo.Count + effects.Count);

        int fromDemo = 0;
        int fromEffects = 0;

        while (fromDemo < demo.Count || fromEffects < effects.Count)
        {
            bool takeDemo = fromEffects == effects.Count ||
                (fromDemo < demo.Count && Precedes(demo[fromDemo], effects[fromEffects]));

            merged.Add(takeDemo ? demo[fromDemo++] : effects[fromEffects++]);
        }

        return merged;
    }

    /// <summary>Whether one sound is made no later than another: its tick, then its place on that tick's frame.</summary>
    /// <param name="first">The sound asked about.</param>
    /// <param name="second">The one it is compared with.</param>
    /// <returns>True when <paramref name="first"/> goes first, or they are made together.</returns>
    public static bool Precedes(SceneSound first, SceneSound second) =>
        first.Tick != second.Tick ? first.Tick < second.Tick : first.Order <= second.Order;
}
