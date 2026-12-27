using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`ImpactCallback`'s sounds (`tf_fx_impacts.cpp:51-134`): the surface's bullet impact within 1024 of the camera (B415).</summary>
public sealed class ImpactSoundsConformanceTests
{
    [Test]
    public void For_ALanding_IsItsSurfacesSoundGatedTo1024()
    {
        SceneSound sound = ImpactSounds.For(
            new BulletLanding(50, (1f, 2f, 3f), "Concrete.BulletImpact", Ricochets: false),
            ImpactSounds.SeedFor(0),
            Scripts("Concrete.BulletImpact", "Bounce.Shrapnel")).ShouldHaveSingleItem();

        sound.Name.ShouldBe("Concrete.BulletImpact.wav");
        sound.Tick.ShouldBe(50);
        (sound.OriginX, sound.OriginY, sound.OriginZ).ShouldBe((1f, 2f, 3f));
        sound.AudibleWithin.ShouldBe(1024f);
    }

    [Test]
    public void For_ADmgBulletLanding_RicochetsThreeTimesInTen()
    {
        // `random->RandomInt( 1, 10 ) <= 3`, offered only to exactly `DMG_BULLET`.
        Dictionary<string, SoundScriptEntry> scripts = Scripts("Bounce.Shrapnel");

        int bounces = Enumerable.Range(0, 1000)
            .Sum(tick => ImpactSounds.For(new BulletLanding(tick, default, null, Ricochets: true), ImpactSounds.SeedFor(tick), scripts).Count);

        bounces.ShouldBeInRange(240, 360, "three in ten of a thousand");
        ImpactSounds.For(new BulletLanding(1, default, null, Ricochets: false), ImpactSounds.SeedFor(1), scripts).ShouldBeEmpty();
    }

    /// <remarks>
    /// B786. `ImpactCallback` (`tf_fx_impacts.cpp:85`): `bPlaySound &amp;&amp; random->RandomInt( 1, 10 ) &lt;= 3 &amp;&amp;
    /// ( iDamageType == DMG_BULLET )`, inside `if ( Impact( … ) )`. The `&amp;&amp;` runs left to right, so every hit
    /// `Impact` accepts takes the number before its damage type is tested: the impact sound's draws start one number on,
    /// for a bullet or not. The bullet row is the control.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void For_ALandingOfAnyDamage_DrawsTheRicochetNumberBeforeItsImpact(bool bullet)
    {
        SceneSound impact = ImpactSounds.For(
            new BulletLanding(50, default, "Concrete.BulletImpact", Ricochets: bullet), seed: 7, Scripts("Concrete.BulletImpact"))
            .ShouldHaveSingleItem();

        impact.WaveDraw!.Stream.ShouldBe(new RandomStreamPosition(7, 1));
    }

    /// <remarks>
    /// B1061: `Impact` answers false for a corpse in the way (`fx_impact.cpp:181-184`), so the ricochet inside `if ( Impact( … ) )` neither plays nor
    /// takes a number; `PlayImpactSound` after it is not inside (`tf_fx_impacts.cpp:128`).
    /// </remarks>
    [Test]
    public void For_ALandingBehindACorpse_IsHeardAndNeverRicochets()
    {
        Dictionary<string, SoundScriptEntry> scripts = Scripts("Concrete.BulletImpact", "Bounce.Shrapnel");

        SceneSound[] sounds =
        [
            .. Enumerable.Range(0, 100).SelectMany(seed => ImpactSounds.For(
                new BulletLanding(50, default, "Concrete.BulletImpact", Ricochets: true) { Refused = true }, seed, scripts)),
        ];

        sounds.Length.ShouldBe(100);
        sounds.ShouldAllBe(static sound => sound.Name == "Concrete.BulletImpact.wav");
        sounds[7].WaveDraw!.Stream.ShouldBe(new RandomStreamPosition(7, 0));
    }

    /// <remarks>`UTIL_ImpactTrace` lets nothing through on the sky; the fixture's texinfo 1 is sky and 0 is a wall.</remarks>
    [TestCase(0, "default.bulletimpact")]
    [TestCase(1, null)]
    public void OnWorld_AMissedBullet_SoundsAsTheWallsSurfaceAndNotOnTheSky(int texinfo, string? expected)
    {
        BulletLanding? landing = ImpactSounds.OnWorld(
            DecalEffectsTests.Missed() with { Texinfo = texinfo }, DecalEffectsTests.Decals(), DecalEffectsTests.Surfaces);

        landing?.ImpactSound.ShouldBe(expected);
        landing?.At.ShouldBe((-500f, 0f, 0f));
        (landing is null).ShouldBe(expected is null);
    }

    /// <remarks>
    /// B797 review 1: `PlayImpactSound` (`fx_impact.cpp:378-381`) takes the client trace's surface when the server named
    /// none (surfaceprop 0) — a static prop's `$surfaceprop`. The control names flesh itself, which the trace's does not
    /// replace.
    /// </remarks>
    [TestCase(0, 1, ExpectedResult = "flesh.bulletimpact")]
    [TestCase(1, 0, ExpectedResult = "flesh.bulletimpact")]
    public string? OnWorld_AServerPropImpactNamingNoSurface_SoundsAsThePropsOwn(int serverSurface, int propSurface) =>
        ImpactSounds.OnWorld(
            new ShotImpact(-1, 0, 50, 0, 0, (100f, 0f, 0f), (0f, 0f, 0f), (8.8f, 0f, 0f), -1, Normal: (1f, 0f, 0f), SurfaceProp: serverSurface)
            {
                StaticProp = 0,
                StudioSurfaceProp = propSurface,
            },
            DecalEffectsTests.Decals(),
            DecalEffectsTests.Surfaces)?.ImpactSound;

    [Test]
    public void InRange_ASoundGatedTo1024_PlaysNearerAndNotAtOrBeyond()
    {
        // `( MainViewOrigin() - vecOrigin ).LengthSqr() < 1024 * 1024`, strictly.
        SceneSound gated = new SceneSound(1, "a", -1, 0, 0, 1f, 75, 100, 0f, 0f, 0f, 0f) { AudibleWithin = 1024f };

        SoundPresenter.InRange(gated, (1023f, 0f, 0f)).ShouldBeTrue();
        SoundPresenter.InRange(gated, (1024f, 0f, 0f)).ShouldBeFalse();
        SoundPresenter.InRange(gated with { AudibleWithin = 0f }, (99999f, 0f, 0f)).ShouldBeTrue();
    }

    private static Dictionary<string, SoundScriptEntry> Scripts(params string[] names) =>
        names.ToDictionary(
            name => name,
            name => new SoundScriptEntry(name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f),[name + ".wav"]),
            StringComparer.OrdinalIgnoreCase);
}
