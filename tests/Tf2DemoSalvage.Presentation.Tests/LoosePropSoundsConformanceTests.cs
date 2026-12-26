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
        ClientPropWorld world = LoosePropFixture.World(surfaces, LoosePropFixture.Spawn(0f, 60f));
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
                LooseProps = new ClientProps(() => world),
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

    private static IReadOnlyList<SceneSound> Made(DemoHost host) => host.Entities!.ClientSounds.ShouldBeOfType<ClientFrameSounds>().Made;

    /// <summary>A blast at its side.</summary>
    private static void Push(DemoHost host)
    {
        if (host.PlaybackTick == Pushed && ClientProps.Of(host) is { } props)
        {
            props.Blast(host, props.Props[0].Origin - new Vector3(100f, 0f, 0f), 400, 200, static (_, _, _) => true);
        }
    }

    private static SoundScriptEntry Entry(string name, string wave) =>
        new(name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), [wave]);
}
