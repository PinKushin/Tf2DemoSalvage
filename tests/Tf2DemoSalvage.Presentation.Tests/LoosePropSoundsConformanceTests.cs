using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// What the map's loose props are heard to do (B1037): `CPhysicsSystem::PhysicsSimulate` plays the frame's impacts and keeps the scrapes
/// (`physics.cpp:421-424, 465-466`), for a client's prop as for any other physics object.
/// </summary>
public sealed class LoosePropSoundsConformanceTests
{
    private const int Pushed = 250;

    /// <summary>
    /// A can lands with its surface's `impacthard`, on `CHAN_STATIC` from the world; pushed hard along the floor it scrapes, from itself, and the scrape
    /// ends once it lies still. A client copied before the landing sounds the same.
    /// </summary>
    [Test]
    public void Frame_APropThatLandsAndSlides_SoundsItsSurfacesImpactAndScrape()
    {
        VphysicsSurfaceProps surfaces = new([]);
        surfaces.ParseSurfaceData(Encoding.Latin1.GetBytes("\"default\" { \"friction\" \"0.8\" \"elasticity\" \"0.25\" \"impacthard\" \"Can.Hit\" \"scraperough\" \"Can.Scrape\" }"));
        Dictionary<string, SoundScriptEntry> scripts = new[] { Entry("Can.Hit", "hit.wav"), Entry("Can.Scrape", "scrape.wav") }
            .ToDictionary(static entry => entry.Name, StringComparer.OrdinalIgnoreCase);
        ClientSoundWorld sounding = new(scripts, null, null, surfaces);
        ClientPhysicsLevel level = LoosePropFixture.World(surfaces, LoosePropFixture.Spawn(0f, 60f));
        DemoHost? kept = null;

        using DemoHost host = SyntheticEffects.Played(
            LoosePropFixture.Demo(),
            now =>
            {
                Push(now);
                kept ??= now.PlaybackTick == 5 ? now.Checkpoint() : null;
            },
            () => new ClientEntityList(static _ => false)
            {
                Physics = new ClientPhysics(() => level),
                ClientSounds = new ClientFrameSounds(() => sounding),
            });

        IReadOnlyList<SceneSound> made = Made(host);
        made[0].Name.ShouldBe("hit.wav");
        (made[0].EntityIndex, made[0].Channel).ShouldBe((0, SoundScript.StaticChannel));
        made[0].Tick.ShouldBeInRange(1, Pushed - 1);

        SceneSound[] scrapes = [.. made.Where(static sound => sound.Name == "scrape.wav")];
        scrapes.ShouldNotBeEmpty();
        scrapes.ShouldAllBe(static sound => sound.EntityIndex == ClientProps.FirstEntityIndex && sound.Tick >= Pushed);
        scrapes[^1].IsStop.ShouldBeTrue();
        host.Entities!.ClientSounds.ShouldBeOfType<ClientFrameSounds>().Loops.ShouldBeEmpty();

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            Push(again);
        }

        Made(again).ShouldBe(made);
    }

    /// <summary>
    /// A corpse lands and slides through the same two paths (B172): its own surface's impact, from the world, and its scrape from its root body. The
    /// impact is played as `physicssound::PlayImpactSounds` plays one (`vphysics_sound.h:61-77`), by the wave its script named, so it deals nothing.
    /// </summary>
    [Test]
    public void Frame_ACorpseThatLandsAndSlides_SoundsItsSurfacesImpactAndScrape()
    {
        VphysicsSurfaceProps surfaces = new([]);
        surfaces.ParseSurfaceData(Encoding.Latin1.GetBytes(
            "\"default\" { \"friction\" \"0.8\" \"elasticity\" \"0.25\" } " +
            "\"flesh\" { \"friction\" \"0.8\" \"elasticity\" \"0.25\" \"impacthard\" \"Flesh.Hit\" \"scraperough\" \"Flesh.Scrape\" }"));
        SoundScriptEntry hit = new("Flesh.Hit", 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["a.wav", "b.wav", "c.wav"]);
        Dictionary<string, SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase) { [hit.Name] = hit, ["Flesh.Scrape"] = Entry("Flesh.Scrape", "slide.wav") };
        ClientSoundWorld sounding = new(scripts, null, null, surfaces);
        ClientPhysicsLevel level = LoosePropFixture.World(surfaces) with { Corpses = LoosePropFixture.Bodies() };
        Vector3 root = default;
        SceneSound? slid = null;

        using DemoHost host = SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(60f, 1500f),
            now =>
            {
                if (slid is null && Made(now).Cast<SceneSound?>().FirstOrDefault(static sound => sound!.Value.Name == "slide.wav") is { } first)
                {
                    slid = first;
                    root = ClientPhysics.Of(now)!.Corpses.Root(RagdollProps.FirstCorpseEntityIndex)!.Value;
                }
            },
            () => new ClientEntityList(static _ => false)
            {
                Physics = new ClientPhysics(() => level),
                ClientSounds = new ClientFrameSounds(() => sounding),
            });

        SceneSound landed = Made(host)[0];
        hit.Waves.ShouldContain(landed.Name);
        (landed.EntityIndex, landed.Channel).ShouldBe((0, SoundScript.StaticChannel));
        landed.Tick.ShouldBeInRange(LoosePropFixture.Death + 5, LoosePropFixture.Death + 60);

        SceneSound loop = slid.ShouldNotBeNull();
        loop.EntityIndex.ShouldBe(RagdollProps.FirstCorpseEntityIndex);
        (loop.OriginX, loop.OriginY, loop.OriginZ).ShouldBe((root.X, root.Y, root.Z));
        Made(host).Last(static sound => sound.Name == "slide.wav").IsStop.ShouldBeTrue();

        ScriptWaveDeck untouched = new();
        untouched.Dealt(loop, scripts);
        host.Entities!.ClientSounds.ShouldBeOfType<ClientFrameSounds>().Deck.Fingerprint().ShouldBe(untouched.Fingerprint(), "only the scrape was dealt");
    }

    /// <summary>A corpse that falls hard into water is five splashes, each with a sound of its own pitch and volume (`fx_water.cpp:237-248`, B1074, B1306).</summary>
    [Test]
    public void Frame_ACorpseThatFallsIntoWater_SplashesFiveTimesEachItsOwn()
    {
        const float Surface = 100f;
        ClientPhysicsLevel dry = LoosePropFixture.World(LoosePropFixture.Silent());
        ClientPhysicsLevel level = dry with
        {
            Corpses = LoosePropFixture.Bodies(),
            Environment = (step, gravity) =>
            {
                Animation.Animating.IvpRagdollWorld made = dry.Environment(step, gravity);
                made.AddMap([LoosePropFixture.Water(Surface, "default")], new Dictionary<int, Vector3>());
                return made;
            },
        };
        SoundScriptEntry splash = new(
            ImpactSounds.WaterSplash, 1, new SoundRange(0.5f, 1f), new SoundRange(50f, 150f), new SoundRange(75f, 75f), ["splash.wav"]);
        ClientSoundWorld sounding = new(
            new Dictionary<string, SoundScriptEntry>(StringComparer.OrdinalIgnoreCase) { [splash.Name] = splash }, null, null, LoosePropFixture.Silent());

        using DemoHost host = SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(Surface + 100f, 0f),
            static _ => { },
            () => new ClientEntityList(static _ => false)
            {
                Physics = new ClientPhysics(() => level),
                ClientSounds = new ClientFrameSounds(() => sounding),
            });

        List<SceneSound> first = [.. Made(host).Where(sound => sound.Tick == Made(host)[0].Tick)];
        first.Count.ShouldBe(5);
        first.Select(static sound => (sound.Pitch, sound.Volume)).ShouldBeUnique();
        first.ShouldAllBe(static sound => sound.OriginZ > 99.9f && sound.OriginZ < 100.1f);
    }

    /// <summary>`EmitSound( "TFPlayer.Dissolve" )` (`c_tf_player.cpp:1412`, B1303): one a plasma weapon killed, once, in the frame it dies, from where it lies.</summary>
    [TestCase(SceneRagdoll.PlasmaDamage, 1)]
    [TestCase(SceneRagdoll.ChargedPlasmaDamage, 0)]
    [TestCase(0, 0)]
    public void Frame_ACorpseThatDissolves_IsHeardOnce(int damage, int times)
    {
        ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent()) with { Corpses = LoosePropFixture.Bodies() };
        ClientSoundWorld sounding = new(
            new Dictionary<string, SoundScriptEntry>(StringComparer.OrdinalIgnoreCase) { [DissolveSounds.Name] = Entry(DissolveSounds.Name, "gone.wav") },
            null, null, LoosePropFixture.Silent());

        using DemoHost host = SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(60f, 0f, gib: false, [("m_iDamageCustom", damage)]),
            static _ => { },
            () => new ClientEntityList(static _ => false)
            {
                Physics = new ClientPhysics(() => level),
                ClientSounds = new ClientFrameSounds(() => sounding),
            });

        Made(host).Select(static sound => (sound.Name, sound.EntityIndex, sound.Tick, sound.OriginZ)).ShouldBe(
            Enumerable.Repeat(("gone.wav", LoosePropFixture.Corpse, LoosePropFixture.Death, 60f), times));
    }

    /// <summary>
    /// `PhysFrictionSound` turns a scrape's volume every half second (`physics.cpp:976-1022`) and does not start it again, so a landing (B1023) finds
    /// the loop as far in as it has played since it started, at the volume it has now.
    /// </summary>
    [Test]
    public void Loops_AScrapeWhoseVolumeChanges_IsTheSameLoopAsFarInAsItWas()
    {
        VphysicsSurfaceProps surfaces = new([]);
        surfaces.ParseSurfaceData(Encoding.Latin1.GetBytes(
            "\"default\" { \"friction\" \"0.8\" \"elasticity\" \"0\" } \"flesh\" { \"friction\" \"0.8\" \"elasticity\" \"0\" \"scraperough\" \"Flesh.Scrape\" }"));
        ClientSoundWorld sounding = new(
            new Dictionary<string, SoundScriptEntry>(StringComparer.OrdinalIgnoreCase) { ["Flesh.Scrape"] = Entry("Flesh.Scrape", "slide.wav") }, null, null, surfaces);
        ClientPhysicsLevel level = LoosePropFixture.World(surfaces) with { Corpses = LoosePropFixture.Bodies() };
        bool turned = false;

        using DemoHost host = SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(4.1f, 1900f),
            now =>
            {
                ClientFrameSounds sounds = now.Entities!.ClientSounds.ShouldBeOfType<ClientFrameSounds>();
                foreach (SceneSound playing in sounds.Loops)
                {
                    SceneSound start = sounds.Made.Last(static sound => sound is { IsStop: false, ChangesVolume: false });
                    SceneSound last = sounds.Made[^1];
                    turned |= last.ChangesVolume;
                    (playing.Tick, playing.Volume).ShouldBe((start.Tick, last.Volume));
                    sounds.LoopProgress[playing.WaveDraw!].Sum().ShouldBe((long)(now.PlaybackTick - start.Tick) * playing.Pitch);
                }
            },
            () => new ClientEntityList(static _ => false)
            {
                Physics = new ClientPhysics(() => level),
                ClientSounds = new ClientFrameSounds(() => sounding),
            });

        turned.ShouldBeTrue("the control: its volume was changed as it slid");
    }

    /// <summary>
    /// A seek lands on a copy of the client: one made while a corpse scrapes holds the scrape, which goes on as it was and stops when it did. One made
    /// before it, where a step back lands, holds none, and starts it again with the playthrough.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void FromCheckpoint_AroundAScrape_GoesOnAsThePlaythroughDid(bool during)
    {
        VphysicsSurfaceProps surfaces = Scraping();
        ClientSoundWorld sounding = SoundingScrapes(surfaces);
        ClientPhysicsLevel level = LoosePropFixture.World(surfaces) with { Corpses = LoosePropFixture.Bodies() };
        DemoHost? kept = null;
        int scraping = 0;

        using DemoHost host = SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(4.1f, 1900f),
            now =>
            {
                scraping += Sounds(now).Loops.Count;
                bool here = during ? scraping == 5 : now.PlaybackTick == LoosePropFixture.Death - 5;
                kept ??= here ? now.Checkpoint() : null;
            },
            () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level), ClientSounds = new ClientFrameSounds(() => sounding) });

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        Sounds(again).Loops.Count.ShouldBe(during ? 1 : 0);
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
        }

        Made(again).ShouldBe(Made(host));
        Made(again).Count(static sound => sound.IsStop).ShouldBe(1, "the control: it scraped, and stopped once");
        Sounds(again).Loops.ShouldBeEmpty();
    }

    /// <summary>Another level takes the corpse and its environment away as it scrapes, and the loop with them.</summary>
    [Test]
    public void Frame_AnotherLevelWhileACorpseScrapes_EndsTheLoop()
    {
        VphysicsSurfaceProps surfaces = Scraping();
        ClientSoundWorld sounding = SoundingScrapes(surfaces);
        ClientPhysicsLevel level = LoosePropFixture.World(surfaces) with { Corpses = LoosePropFixture.Bodies() };
        ClientPhysicsLevel next = LoosePropFixture.World(surfaces);
        bool scraped = false;

        using DemoHost host = SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(4.1f, 1900f),
            now =>
            {
                scraped |= Sounds(now).Loops.Count > 0;
                level = scraped ? next : level;
            },
            () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level), ClientSounds = new ClientFrameSounds(() => sounding) });

        scraped.ShouldBeTrue("the control");
        Made(host)[^1].IsStop.ShouldBeTrue();
        Sounds(host).Loops.ShouldBeEmpty();
    }

    private static VphysicsSurfaceProps Scraping()
    {
        VphysicsSurfaceProps surfaces = new([]);
        surfaces.ParseSurfaceData(Encoding.Latin1.GetBytes(
            "\"default\" { \"friction\" \"0.8\" \"elasticity\" \"0\" } \"flesh\" { \"friction\" \"0.8\" \"elasticity\" \"0\" \"scraperough\" \"Flesh.Scrape\" }"));
        return surfaces;
    }

    private static ClientSoundWorld SoundingScrapes(VphysicsSurfaceProps surfaces) => new(
        new Dictionary<string, SoundScriptEntry>(StringComparer.OrdinalIgnoreCase) { ["Flesh.Scrape"] = Entry("Flesh.Scrape", "slide.wav") }, null, null, surfaces);

    private static ClientFrameSounds Sounds(DemoHost host) => host.Entities!.ClientSounds.ShouldBeOfType<ClientFrameSounds>();

    private static IReadOnlyList<SceneSound> Made(DemoHost host) => host.Entities!.ClientSounds.ShouldBeOfType<ClientFrameSounds>().Made;

    /// <summary>A blast at its side.</summary>
    private static void Push(DemoHost host)
    {
        if (host.PlaybackTick == Pushed && ClientProps.Of(host) is { } props)
        {
            props.Blast(host, props.Props[0].Origin - new Vector3(100f, 0f, 0f), 400, 200, static (_, _) => true);
        }
    }

    private static SoundScriptEntry Entry(string name, string wave) =>
        new(name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), [wave]);
}
