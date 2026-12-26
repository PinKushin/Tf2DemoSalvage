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

    /// <summary>
    /// A medic's bonesaw striking a wall on the October specimen, by hand at tick 6451: the hit sound his client alone makes, on the
    /// command after the swing's 13 ticks, and one club mark on the map.
    /// </summary>
    [Test]
    public void Frames_ToABonesawStrikingTheMap_MakeItsHitAndItsMark()
    {
        const int Bonesaw = 6451, Club = 1 << 7;
        OwnShotsRig rig = Rig("tf2ds_specimen-2026-10-02");
        PlayTo(rig, Bonesaw + 5);

        SceneSound hit = rig.Sounds.Made.Where(static one => one.Name.Contains("cbar_hit", StringComparison.OrdinalIgnoreCase)).ShouldHaveSingleItem();
        hit.Tick.ShouldBe(Bonesaw);

        // And before it a frying pan of his at 3368, 14 ticks after its swing, which sounds as a pan.
        rig.Shots.Impacts.Where(static one => !one.FromServer && one.DamageType == Club).Select(static one => (one.Tick, one.Struck))
            .ShouldBe([(3368, null), (Bonesaw, null)]);
    }

    /// <summary>
    /// A demoman's attack2 on the 2011 specimen, by hand: the refusal at 4483 with the launcher in hand and a bomb just fired, and the
    /// detonation at 4656 with the bottle out, which `DoClassSpecialSkill` asks the holstered launcher for. The demo carries neither.
    /// </summary>
    [Test]
    public void Frames_ToADemomansDetonation_SoundTheRefusalAndTheBang()
    {
        OwnShotsRig rig = Rig("tf2-2011-build4604-spec-pov-cp_granary");
        DemoHost host = PlayTo(rig, 4700);

        static bool Sticky(SceneSound one) =>
            one.Name.Contains("stickybomblauncher_det", StringComparison.OrdinalIgnoreCase) || one.Name.Contains("wpn_denyselect", StringComparison.OrdinalIgnoreCase);
        rig.Sounds.Made.Where(Sticky).Select(static one => $"{one.Tick} {one.Name}")
            .ShouldBe(["4483 common/wpn_denyselect.wav", "4656 )weapons/stickybomblauncher_det.wav"]);
        host.Sounds.Where(one => Sticky(one) && one.EntityIndex == host.Entities!.LocalPlayer).ShouldBeEmpty("the server left him out");
        host.Sounds.Any(one => one.EntityIndex == host.Entities!.LocalPlayer).ShouldBeTrue("the control: it does carry others of his");
    }

    /// <summary>
    /// What a real demo sends of the shots the client makes (B1032): every syringe of the first 1,900 ticks of a match flies, from the gun of the
    /// one who fired it and not the place sent, with a trail; and most strike something by then.
    /// </summary>
    [Test]
    public void Frames_OfAMatchWithMedics_FlyEverySyringeSentFromItsGun()
    {
        OwnShotsRig rig = Rig("demostf-koth_product_final-2026-08-07");
        List<(float X, float Y, float Z)> sent = [];
        int read = 0;
        bool asserted = false;

        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(static at => at.Host.PlaybackTick <= 1900))
        {
            for (IReadOnlyList<SceneEffectDispatch> all = host.Effects.Dispatches.All; read < all.Count; read++)
            {
                if (host.EffectName(all[read].Name) == "ClientProjectile_Syringe")
                {
                    sent.Add(all[read].Origin);
                }
            }

            if (host.PlaybackTick < 1900)
            {
                continue;
            }

            List<(float CurTime, float X, float Y, float Z)> made = [.. host.Effects.Dispatches.Created
                .Where(static one => one.System?.StartsWith("nailtrails_medic_", StringComparison.Ordinal) is true).Select(static one => one.Projectile!.Value)];
            sent.Count.ShouldBeGreaterThan(20, "the control: the demo sends some");
            made.Count.ShouldBe(sent.Count);

            // The third, at tick 18, is of a man killed since he fired it: he holds no weapon, and it leaves the place sent.
            List<float> away = [.. made.Zip(sent, Away)];
            away[2].ShouldBe(0f);
            away.RemoveAt(2);
            away.Min().ShouldBeGreaterThan(1f, "not the place sent");
            away.Max().ShouldBeLessThan(60f);
            rig.Shots.Impacts.Count(static one => one.Shot >= 1 << 23).ShouldBeGreaterThan(sent.Count / 2);
            asserted = true;
        }

        asserted.ShouldBeTrue("a frame fell on the last tick");

        rig.Shells.Refusals.Keys.ShouldNotContain("no player or model for a syringe");

        static float Away((float CurTime, float X, float Y, float Z) from, (float X, float Y, float Z) to) =>
            MathF.Sqrt(MathF.Pow(from.X - to.X, 2f) + MathF.Pow(from.Y - to.Y, 2f) + MathF.Pow(from.Z - to.Z, 2f));
    }

    /// <summary>The first Dragon's Fury shot of a public server's demo, at tick 5833, is one fireball of the client's, unseen but for its fire.</summary>
    [Test]
    public void Frames_ToADragonsFuryShot_FlyItsFireball()
    {
        OwnShotsRig rig = Rig("tf2-2026-pub-pov-clean");
        List<SceneEffectDispatch> made = [];
        float fastest = 0f;

        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(static at => at.Host.PlaybackTick <= 5840))
        {
            made = [.. host.Effects.Dispatches.Created.Where(static one => one.System?.StartsWith("projectile_fireball", StringComparison.Ordinal) is true)];
            fastest = rig.Shells.Shells.Where(static one => one.Flight is { Debris: true, Drawn: false }).Aggregate(fastest, static (most, one) => MathF.Max(most, one.Velocity.Length()));
        }

        made.ShouldHaveSingleItem().Tick.ShouldBeInRange(5830, 5837);
        fastest.ShouldBe(3000f, 5f);
    }

    private static DemoHost PlayTo(OwnShotsRig rig, int tick)
    {
        DemoHost? played = null;
        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(at => at.Host.PlaybackTick <= tick))
        {
            played = host;
        }

        return played.ShouldNotBeNull();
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

    private static OwnShotsRig Rig(string demo = Demo)
    {
        StringWriter said = new();
        if (Corpus.Demo(demo) is { } path && OwnShotsRig.Open(File.ReadAllBytes(path), said) is { } rig)
        {
            return rig;
        }

        Assert.Ignore($"{demo}.dem, the game or its map is not available. {said}");
        throw new InvalidOperationException("unreachable: Assert.Ignore throws");
    }
}
