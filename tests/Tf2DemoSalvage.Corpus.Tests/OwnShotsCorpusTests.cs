using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Probe;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// The recorder's own shots on a real demo, through the viewer's prediction, shots and sounds (B945): the wiring no synthetic test
/// holds. **The server's count is the control**: `m_flLastFireTime` (`DT_LocalTFWeaponData`) moves once a shot, whatever is made here.
/// </summary>
/// <remarks>
/// The live granary specimen, up to tick 1800: by hand, the scattergun twice (ticks 746 and 788), the scout's pistol four times,
/// the bat, the rocket launcher once and the soldier's shotgun once (`ownshots`). Needs the game and the map.
/// </remarks>
public sealed class OwnShotsCorpusTests
{
    private const string Demo = "tf2-live-build11138802-spec-pov-cp_granary";
    private const int To = 1800;

    /// <summary>
    /// Each gun sounds, flashes, traces and lands as often as the server says it fired, at a tick a frame, at 30 frames a second and at
    /// 11: a frame of several ticks lost shots after a reload (`DemoHost`'s compare of the weapon's fields). Every bullet lands,
    /// ten a shell and one a pistol shot (3 · 10 + 4), and every second one traces (3 · 5 + 2).
    /// </summary>
    [TestCase(1f)]
    [TestCase(2.2222f)]
    [TestCase(6f)]
    public void Frames_ToTheSoldiersShotgun_MakeEveryShotTheServerCounted(float ticks)
    {
        OwnShotsRig rig = Rig();
        Dictionary<string, int> server = [];
        Dictionary<string, int> made = [];
        Dictionary<int, float> fired = [];

        foreach ((DemoHost host, HostFrame _) in rig.Frames(_ => ticks).TakeWhile(static at => at.Host.PlaybackTick <= To))
        {
            ClientEntityList list = host.Entities.ShouldNotBeNull();
            foreach (ClientEntity weapon in list.All.Where(one => one is { IsTfWeapon: true, Item: not null } && one.WeaponOwner == list.LocalPlayer))
            {
                float last = weapon.Item!.LastFireTime;
                if (fired.TryGetValue(weapon.Index, out float before) && last > before)
                {
                    server[weapon.ClassName!] = server.GetValueOrDefault(weapon.ClassName!) + 1;
                }

                fired[weapon.Index] = last;
            }

            foreach (OwnSound own in list.OwnSounds.Where(static one => one.Slot is "single_shot" or "burst"))
            {
                string name = list.Get(own.Weapon)!.ClassName!;
                made[name] = made.GetValueOrDefault(name) + 1;
            }
        }

        Counts(server).ShouldBe(["CTFPistol_Scout 4", "CTFRocketLauncher 1", "CTFScatterGun 2", "CTFShotgun_Soldier 1"], "the control");
        Counts(made).ShouldBe(Counts(server));
        rig.Sounds.Made.Count(static one => one.Name.Contains("scatter_gun_shoot", StringComparison.OrdinalIgnoreCase)
            || one.Name.Contains("shotgun_shoot", StringComparison.OrdinalIgnoreCase)).ShouldBe(3, "the scattergun twice and the shotgun once, by their own waves");
        (rig.Shots.Tracers.Count, rig.Shots.Impacts.Count(static one => !one.FromServer)).ShouldBe((17, 34));
    }

    /// <summary>
    /// A seek is a checkpoint played on (D270), and a paused view draws a frame again: a copy taken between his two scattergun shots,
    /// drawn five times and played on, makes the sounds, tracers and impacts the playthrough made, and no more.
    /// </summary>
    [Test]
    public void FromCheckpoint_BetweenTwoShots_MakesThePlaythroughsShotsOnce()
    {
        const int Between = 760;
        DemoHost? kept = null;
        DemoHost? played = null;
        IEnumerator<(DemoHost Host, HostFrame Frame)> walk = Rig().Frames().GetEnumerator();
        while (walk.MoveNext() && walk.Current.Host.PlaybackTick < To)
        {
            played = walk.Current.Host;
            kept ??= played.PlaybackTick >= Between ? played.Checkpoint() : null;
        }

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        (int Sounds, int Shots) before = (Sounds(again).Count, Shots(again).Count);
        for (int paused = 0; paused < 5; paused++)
        {
            again.RenderView(ViewGates.Drawn);
        }

        (Sounds(again).Count, Shots(again).Count).ShouldBe(before, "a frame drawn again fires nothing");
        while (again.PlaybackTick < played.ShouldNotBeNull().PlaybackTick)
        {
            again.RunFrame(again.IntervalPerTick);
            again.RenderView(ViewGates.Drawn);
        }

        Sounds(again).ShouldBe(Sounds(played));
        Shots(again).ShouldBe(Shots(played));
        Shots(again).Count.ShouldBeGreaterThan(before.Shots, "the control: he fired after the copy");
        before.Shots.ShouldBeGreaterThan(0, "the control: and before it");
        walk.Dispose();
    }

    private static List<string> Sounds(DemoHost host) =>
        [.. host.Entities!.ClientSounds!.Made.Select(static one => $"{one.Tick} {one.EntityIndex} {one.Name}")];

    private static List<string> Counts(Dictionary<string, int> of) =>
        [.. of.OrderBy(static one => one.Key, StringComparer.Ordinal).Select(static one => $"{one.Key} {one.Value}")];

    private static List<string> Shots(DemoHost host)
    {
        ClientShots shots = DemoMoments.ShotsOf(host).ShouldNotBeNull();
        return
        [
            .. shots.Tracers.Select(static one => $"{one}"),
            .. shots.Impacts.Select(static one => $"{one.Tick} {one.Shot} {one.Bullet} {one.End}"),
        ];
    }

    private static OwnShotsRig Rig()
    {
        StringWriter said = new();
        if (Corpus.Demo(Demo) is { } path && OwnShotsRig.Open(File.ReadAllBytes(path), said) is { } rig)
        {
            return rig;
        }

        Assert.Ignore($"{Demo}.dem, the game or its map is not available. {said}");
        throw new InvalidOperationException("unreachable: Assert.Ignore throws");
    }
}
