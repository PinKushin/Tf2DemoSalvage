using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>An explosion's sound, emitted as the client does it — a sound no demo carries (B415).</summary>
/// <remarks>
/// **`C_BaseEntity::EmitSound( filter, SOUND_FROM_WORLD, pszSound, &amp;vecOrigin )`**, then
/// `CSoundEmitterSystem::EmitSoundByHandle` (`SoundEmitterSystem.cpp:450-525`): the script entry's channel,
/// soundlevel, a volume and pitch drawn from its ranges and one of its waves, handed to the engine from entity 0 at the
/// blast's origin. No flags are set, so nothing overrides the script's own values.
/// </remarks>
public sealed class ExplosionSoundsTests
{
    [Test]
    public void For_ABlastWithAScriptedSound_IsASoundFromTheWorldAtTheBlast()
    {
        SceneSound sound = ExplosionSounds.For(
            [Blast(tick: 100, x: 1f, y: 2f, z: 3f)],
            static _ => "Test.Explode",
            Scripts(Entry("Test.Explode", channel: 1, level: 95, ")weapons/explode1.wav"))).ShouldHaveSingleItem();

        sound.WaveDraw.ShouldNotBeNull().Script.ShouldBe("Test.Explode");

        sound.Order.Phase.ShouldBe(ClientSoundPhase.TempEntities);

        (sound with { WaveDraw = null, Order = default }).ShouldBe(new SceneSound(
            Tick: 100,
            Name: ")weapons/explode1.wav",
            SoundNumber: ExplosionSounds.NotPrecached,
            EntityIndex: ExplosionSounds.FromWorld,
            Channel: 1,
            Volume: 1f,
            SoundLevel: 95,
            Pitch: 100,
            DelaySeconds: 0f,
            OriginX: 1f,
            OriginY: 2f,
            OriginZ: 3f));
    }

    /// <remarks>`GetParametersForSoundEx` fails for a name no script declares, and `EmitSoundByHandle` returns.</remarks>
    [Test]
    public void For_ASoundNoScriptNames_IsSilent()
    {
        ExplosionSounds.For([Blast()], static _ => "Nobody.Declares", Scripts(Entry("Test.Explode", 1, 95, "a.wav")))
            .ShouldBeEmpty();
    }

    /// <remarks>
    /// **An `rndwave` is a draw, and the draw must not change on a seek.** The engine draws from its global stream,
    /// whose state no demo records; each blast here is its own seeded stream, so the same blast always picks the
    /// same wave — and different blasts do not all pick the first.
    /// </remarks>
    [Test]
    public void For_AnRndwave_PicksOneOfItsWavesTheSameWayEveryTime()
    {
        SceneExplosion[] blasts = [.. Enumerable.Range(0, 64).Select(tick => Blast(tick: tick))];
        IReadOnlyDictionary<string, SoundScriptEntry> scripts =
            Scripts(Entry("Test.Explode", 1, 95, "a.wav", "b.wav", "c.wav"));

        IReadOnlyList<SceneSound> first = ExplosionSounds.For(blasts, static _ => "Test.Explode", scripts);
        IReadOnlyList<SceneSound> again = ExplosionSounds.For(blasts, static _ => "Test.Explode", scripts);

        first.Select(sound => sound.Name).ShouldBe(again.Select(sound => sound.Name));
        first.Select(sound => sound.Name).Distinct().Count().ShouldBe(3);
    }

    /// <remarks>`volume_t::Random()` is `RandomFloat( start, start + range )`; a ranged pitch is the same, truncated to int.</remarks>
    [Test]
    public void For_RangedVolumeAndPitch_DrawWithinThem()
    {
        SoundScriptEntry ranged = new(
            "Test.Explode", 1, new SoundRange(0.5f, 0.75f), new SoundRange(90f, 110f), new SoundRange(95f, 95f), ["a.wav"]);

        IReadOnlyList<SceneSound> sounds = ExplosionSounds.For(
            [.. Enumerable.Range(0, 64).Select(tick => Blast(tick: tick))],
            static _ => "Test.Explode",
            Scripts(ranged));

        sounds.ShouldAllBe(sound => sound.Volume >= 0.5f && sound.Volume <= 0.75f);
        sounds.ShouldAllBe(sound => sound.Pitch >= 90 && sound.Pitch <= 110);
        sounds.Select(sound => sound.Pitch).Distinct().Count().ShouldBeGreaterThan(5);
    }

    /// <remarks>
    /// `GetParametersForSound` (soundemittersystem.dll FUN_180003370) draws in a fixed order from ONE stream: the volume
    /// (`RandomFloat`), the pitch (`(int)RandomFloat`), the wave (FUN_180005680, `RandomInt( 0, n - 1 )` through the
    /// emitter's `IUniformRandomStream`, whose slot 2 is a thunk to the same vstdlib `RandomInt` export), and the
    /// soundlevel last (`(int)RandomFloat`, B487).
    /// </remarks>
    [Test]
    public void FromWorldAt_EveryRange_IsDrawnVolumePitchWaveSoundLevel()
    {
        SoundScriptEntry ranged = new(
            "Test.Explode", 1, new SoundRange(0.5f, 1f), new SoundRange(90f, 110f), new SoundRange(80f, 90f), ["a.wav", "b.wav", "c.wav"]);

        Tf2DemoSalvage.Core.Primitives.UniformRandomStream expected = new();
        expected.SetSeed(7);
        float volume = expected.RandomFloat(0.5f, 1f);
        int pitch = (int)expected.RandomFloat(90f, 110f);
        string wave = ranged.Waves[expected.RandomInt(0, 2)];
        int level = (int)expected.RandomFloat(80f, 90f);

        Tf2DemoSalvage.Core.Primitives.UniformRandomStream random = new();
        random.SetSeed(7);

        SceneSound sound = ExplosionSounds.FromWorldAt(ranged, random, 1, (0f, 0f, 0f), emitted: true);

        (sound.Volume, sound.Pitch, sound.Name, sound.SoundLevel).ShouldBe((volume, pitch, wave, level));
    }

    /// <remarks>
    /// **A frame sounds the blasts the host fired since the last one** (D283), each drawn from its own place in the host's
    /// feed, so a frame's sounds are exactly what one walk of the whole feed gives the same blasts, however the frames cut it.
    /// </remarks>
    [Test]
    public void Between_AFramesSpan_IsTheWholeWalksSoundsOfItsBlasts()
    {
        SceneExplosion[] blasts = [.. new[] { 40, 50, 55, 55, 60, 70 }.Select(tick => Blast(tick: tick))];
        IReadOnlyDictionary<string, SoundScriptEntry> scripts = Scripts(Entry("Test.Explode", 1, 95, "a.wav", "b.wav", "c.wav"));

        IReadOnlyList<SceneSound> all = ExplosionSounds.For(blasts, static _ => "Test.Explode", scripts);

        ExplosionSounds.Between(blasts, 50, 60, static _ => "Test.Explode", scripts).ShouldBe([all[2], all[3], all[4]]);
        ExplosionSounds.Between(blasts, 70, 80, static _ => "Test.Explode", scripts).ShouldBeEmpty("the control: a frame past every blast");
    }

    /// <remarks>
    /// **A blast sounds in the frame that fired it, not its stamp's** (`TFExplosionCallback` emits from `CL_FireEvents`,
    /// `tf_fx_explosions.cpp:162-163`): a frame on a whole tick fires an event due inside the tick before it, so a blast
    /// stamped 54 that the frame at 55 fired sounds in that frame's span, and the sound keeps its stamp.
    /// </remarks>
    [Test]
    public void Between_ABlastStampedATickBeforeTheFrameThatFiredIt_SoundsInThatFrame()
    {
        SceneExplosion[] blasts = [Blast(tick: 54) with { FrameTick = 55 }];
        IReadOnlyDictionary<string, SoundScriptEntry> scripts = Scripts(Entry("Test.Explode", 1, 95, "a.wav"));

        ExplosionSounds.Between(blasts, 53, 54, static _ => "Test.Explode", scripts).ShouldBeEmpty();
        ExplosionSounds.Between(blasts, 54, 55, static _ => "Test.Explode", scripts).ShouldHaveSingleItem().Tick.ShouldBe(54);
    }

    [Test]
    public void Merged_TwoTickOrderedLists_AreOneTickOrderedListWithTheDemosFirstOnATie()
    {
        SceneSound[] demo = [Sound(10, "demo10"), Sound(20, "demo20"), Sound(30, "demo30")];
        SceneSound[] effects = [Sound(5, "blast5"), Sound(20, "blast20"), Sound(40, "blast40")];

        ExplosionSounds.Merged(demo, effects).Select(sound => sound.Name)
            .ShouldBe(["blast5", "demo10", "demo20", "blast20", "demo30", "blast40"]);
    }

    /// <remarks>Within a tick the client's own sounds keep `OnRenderStart`'s order, temp entities by their place (B505).</remarks>
    [Test]
    public void Merged_TwoEffectsOnOneTick_TakeTheClientsOrder()
    {
        SceneSound late = Sound(20, "late") with { Order = new ClientSoundOrder(ClientSoundPhase.TempEntities, 9, 0) };
        SceneSound early = Sound(20, "early") with { Order = new ClientSoundOrder(ClientSoundPhase.TempEntities, 4, 0) };

        ExplosionSounds.Merged([late], [early]).Select(sound => sound.Name).ShouldBe(["early", "late"]);
    }

    /// <remarks>
    /// The server's precache, which reaches the client in the sound precache table: `CTFWeaponBase::Precache` precaches each
    /// weapon's `m_szExplosionSound` (tf_weaponbase.cpp:465-467) and `CBaseCombatWeapon::Precache` every shoot sound its item
    /// replaces (basecombatweapon_shared.cpp:302-309); every team's, because the blast picks by the local team
    /// (tf_fx_explosions.cpp:142; above Valve in load timing, `ExplosionSounds.Scripts`). An item nobody carried names nothing.
    /// </remarks>
    [Test]
    public void Scripts_ACarriedItem_IsEveryTeamsReplacementWithEveryWeaponsExplosionSound()
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal)
        {
            ["scripts/TF_WEAPON_ROCKETLAUNCHER.txt"] = Encoding.UTF8.GetBytes("WeaponData\n{\n\"ExplosionSound\" \"Weapon_RPG.Explode\"\n}\n"),
        };
        ItemSchema items = ItemSchema.Read(Encoding.UTF8.GetBytes(
            """
            "items_game"
            {
                "items"
                {
                    "513"
                    {
                        "visuals" { "sound_special1" "Base.Boom" }
                        "visuals_red" { "sound_special1" "Red.Boom" }
                        "visuals_blu" { "sound_single_shot" "Blu.Shot" }
                    }
                    "999" { "visuals" { "sound_special1" "Uncarried.Boom" } }
                }
            }
            """));

        ExplosionSounds.Scripts(new ExplosionEffects(path => files.GetValueOrDefault(path)), items, [513])
            .ShouldBe(
                ["BaseExplosionEffect.Sound", "Halloween.PumpkinExplode", "Weapon_RPG.Explode", "Base.Boom", "Red.Boom", "Blu.Shot"],
                ignoreOrder: true);
    }

    private static SceneExplosion Blast(int tick = 1, float x = 0f, float y = 0f, float z = 0f) =>
        new(tick, x, y, z, (0f, 0f, 1f), WeaponId: 22, Entity: SceneExplosion.NoEntity, SceneExplosion.NoCustomParticle);

    private static SoundScriptEntry Entry(string name, int channel, int level, params string[] waves) =>
        new(name, channel, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(level, level), waves);

    private static Dictionary<string, SoundScriptEntry> Scripts(params SoundScriptEntry[] entries) =>
        entries.ToDictionary(entry => entry.Name, StringComparer.OrdinalIgnoreCase);

    private static SceneSound Sound(int tick, string name) =>
        new(tick, name, -1, 0, 0, 1f, 75, 100, 0f, 0f, 0f, 0f);
}
