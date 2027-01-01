using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The sounds a host's entities make as its frame runs (<see cref="ClientFrameSounds"/>, D283 group G), over a demo player
/// playing an authored demo whose one model fires one animation event a cycle.
/// </summary>
/// <remarks>
/// What each sound is has its own suite (`FootstepsConformanceTests`), and when an event fires has
/// `ClientEntityAnimationEventsConformanceTests` (Core); here is which entity sounds which event. What a frame's temp entities
/// and corpses sound is <see cref="ClientFrameSoundsEffectTests"/>. **Not here:** a footstep on ground a trace found, which
/// needs a map with a floor and its surface properties.
/// </remarks>
public sealed class ClientFrameSoundsTests
{
    private const int Player = 1;

    /// <summary>
    /// The first snapshot's tick: at once, because the host reads up to it in its first frame, and one that stated a later
    /// tick would have its clock step back when playback got there, holding his cycle still until it caught up.
    /// </summary>
    private const int First = 1;
    private const int Last = 300;

    /// <summary>A tick past the interpolation of his first step, so his estimated velocity is his walk's.</summary>
    private const int Moving = First + 15;

    private const float UnitsPerTick = 1.5f;

    /// <summary>`FL_CLIENT` in a nine-bit (2007-2009) demo's `m_fFlags`, `FL_ATCONTROLS` in the current one (B501).</summary>
    private const int Bit7 = 1 << 7;

    private static readonly ClientSoundWorld World = new(Scripts(), null, null, Surfaces());

    private static VphysicsSurfaceProps Surfaces()
    {
        VphysicsSurfaceProps props = new([]);
        props.ParseSurfaceData(Encoding.Latin1.GetBytes(
            "\"water\" { \"stepleft\" \"Water.StepLeft\" \"stepright\" \"Water.StepRight\" } " +
            "\"wade\" { \"stepleft\" \"Wade.StepLeft\" \"stepright\" \"Wade.StepRight\" }"));
        return props;
    }

    private static Dictionary<string, SoundScriptEntry> Scripts() =>
        new[] { "Water.StepLeft", "Water.StepRight", "Wade.StepLeft", "Wade.StepRight", "Test.Reload", "Weapon_RPG.Reload", "Weapon_QuakeRPG.Reload" }.ToDictionary(
            static name => name,
            static name => new SoundScriptEntry(name, 4, new SoundRange(0.9f, 0.9f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), [$"{name}.wav"]),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>A player walking 100 units a second from <see cref="First"/> to <see cref="Last"/>, in water to a level.</summary>
    /// <param name="waterLevel">`m_nWaterLevel`: 1 his feet, 2 his waist.</param>
    /// <param name="recorder">Whether he is the recording's own player.</param>
    /// <param name="flags">`m_fFlags` beside `FL_ONGROUND`.</param>
    /// <param name="classAnimations">`m_bUseClassAnimations`.</param>
    /// <param name="weaponItem">The item of the weapon he holds, or null for no weapon.</param>
    private static byte[] Walking(
        int waterLevel, bool recorder = false, int flags = 0, bool classAnimations = true, int? weaponItem = null) => SyntheticPlayer.DemoOfGestures(
        0.015f,
        SceneTeams.Red,
        SyntheticPlayer.ScoutClass,
        rules: null,
        alwaysLoser: false,
        [
            .. Enumerable.Range(First, Last - First + 1).Select(tick => new SyntheticPlayer.GestureSnapshot(tick, 0f, PlayerActivityState.OnGround | flags)
            {
                X = tick * UnitsPerTick,
                WaterLevel = waterLevel,
                CustomModel = "models/walker.mdl",
                UsesClassAnimations = classAnimations,
                WeaponItem = weaponItem,
                RecorderSlot = recorder ? (byte)0 : (byte)5,
            }),
        ]);

    /// <summary>
    /// A host over a demo, every activity of its models one looping sequence, five cycles a second, firing one event half way.
    /// Sequence 0, which an unused gesture slot holds, fires nothing but where asked.
    /// </summary>
    private static DemoHost Host(
        byte[] demo, int fires, string options = "", bool predictsLandings = false, bool onSequenceZero = false, ClientSoundWorld? world = null)
    {
        ModelFacts facts = new([], StaticProp: false, SequenceLoops: static _ => true)
        {
            SequenceCount = 2,
            SequenceLooping = static _ => true,
            SequenceCycleRate = static (_, _) => 5f,
            SelectWeightedSequence = static (_, _, _) => 1,
            SequenceActivity = static sequence => sequence == 1 ? "ACT_MP_RUN" : string.Empty,
            SequenceEvents = sequence => sequence == 1 || onSequenceZero
                ? [new StudioEvent(0.5f, fires, StudioEvent.NewSystemType | StudioEvent.ClientType, options)]
                : [],
        };

        return new DemoHost(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(static entity => entity.IsViewModel, _ => facts)
            {
                ClientSounds = new ClientFrameSounds(() => world ?? World),
                LocalPrediction = predictsLandings
                    ? (tick, _, _) => new PredictedFrame([new PredictedCommand(0, (1f, 2f, 3f), tick) { Landing = (0.85f, "water") }])
                    : null,
            });
    }

    /// <summary>Plays on to a tick, one a frame: how many events the frames fired.</summary>
    private static int Play(DemoHost host, int to = Last)
    {
        int fired = 0;

        while (!host.Stopped && host.PlaybackTick < to)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
            fired += host.Entities?.FiredEvents.Count ?? 0;
        }

        return fired;
    }

    /// <summary>Plays the walk from where he is seen moving: how many events it fired, and the sounds it made.</summary>
    private static (int Fired, IReadOnlyList<SceneSound> Made) Walk(DemoHost host)
    {
        Play(host, Moving);
        int before = Made(host).Count;
        int fired = Play(host);

        fired.ShouldBeGreaterThan(15, "the control: the walk fired its events");
        return (fired, [.. Made(host).Skip(before)]);
    }

    /// <summary>Whether a sound is where the player was drawn on its tick: his interpolation, 0.1 s, behind.</summary>
    private static bool WhereHeStood(SceneSound sound) => sound.OriginX - (sound.Tick * UnitsPerTick) is < 0f and > -8f * UnitsPerTick;

    private static IReadOnlyList<SceneSound> Made(DemoHost host) => host.Entities.ShouldNotBeNull().ClientSounds.ShouldNotBeNull().Made;

    [Test]
    public void Frame_AFootstepWithFeetInWater_IsTheWatersStepAtThePlayerFootAfterFoot()
    {
        using DemoHost host = Host(Walking(waterLevel: 1), StudioEvent.FootstepId);

        (int fired, IReadOnlyList<SceneSound> made) = Walk(host);

        made.Count.ShouldBe(fired);
        made.ShouldAllBe(static sound => sound.EntityIndex == Player && !sound.FromAttachment);
        made.Select(static sound => sound.Name).ShouldBe(
            Enumerable.Range(0, fired).Select(static step => step % 2 == 0 ? "Water.StepRight.wav" : "Water.StepLeft.wav"));
        made.ShouldAllBe(static sound => WhereHeStood(sound));
    }

    [Test]
    public void Frame_AFootstepOverNoGround_IsSilent()
    {
        using DemoHost host = Host(Walking(waterLevel: 0), StudioEvent.FootstepId);

        Walk(host).Made.ShouldBeEmpty("GetGroundSurface found nothing within 64 units");
    }

    /// <summary>
    /// `GetFlags() &amp; (FL_FROZEN|FL_ATCONTROLS)` in the flag list the DEMO was written with (B501): the bit is `FL_CLIENT`
    /// in a 2007-2009 demo, set on every player, so the current list silenced every step of them.
    /// </summary>
    [TestCase(true, TestName = "Frame_AClientInANineBitDemo_Steps")]
    [TestCase(false, TestName = "Frame_AtControlsInAnElevenBitDemo_IsSilent")]
    public void Frame_AFootstepWithBitSevenSet_AsksTheDemosOwnFlagList(bool nineBit)
    {
        using DemoHost host = Host(Walking(waterLevel: 1, flags: Bit7), StudioEvent.FootstepId);
        Play(host, First + 1);
        host.Entities.ShouldNotBeNull().FlagLayout = nineBit ? PlayerFlagLayout.OrangeBox : PlayerFlagLayout.Current;

        (int fired, IReadOnlyList<SceneSound> made) = Walk(host);

        made.Count.ShouldBe(nineBit ? fired : 0);
    }

    [TestCase(StudioEvent.ObsoleteSoundId)]
    [TestCase(AnimationEventList.PlaySound)]
    public void Frame_APlaySoundEvent_IsItsScriptFromTheEntitysAttachment(int id)
    {
        using DemoHost host = Host(Walking(waterLevel: 0), id, "Test.Reload");

        (int fired, IReadOnlyList<SceneSound> made) = Walk(host);

        made.Count.ShouldBe(fired);
        made.ShouldAllBe(static sound => sound.Name == "Test.Reload.wav" && sound.EntityIndex == Player && sound.FromAttachment);
        made.ShouldAllBe(static sound => WhereHeStood(sound));
    }

    /// <summary>`AE_WPN_PLAYWPNSOUND` with nothing in his hands is silent: `if ( GetActiveWeapon() )` (`c_tf_player.cpp:9156`).</summary>
    [Test]
    public void Frame_AWeaponSoundWithNoWeapon_IsSilent()
    {
        using DemoHost host = Host(Walking(waterLevel: 0), AnimationEventList.PlayWeaponSound, "TAUNT");

        Walk(host).Made.ShouldBeEmpty();
    }

    /// <summary>`AE_WPN_PLAYWPNSOUND`: the held weapon's sound of the slot named, from its owner.</summary>
    [Test]
    public void Frame_AWeaponSound_IsTheHeldWeaponsFromHim()
    {
        List<(int? Item, string? Weapon, int Team, string Slot)> asked = [];
        ClientSoundWorld world = World with
        {
            WeaponSound = (item, weapon, _, team, slot) =>
            {
                asked.Add((item, weapon, team, slot));
                return "Test.Reload";
            },
        };
        using DemoHost host = Host(Walking(waterLevel: 0, weaponItem: 35), AnimationEventList.PlayWeaponSound, "TAUNT", world: world);

        (int fired, IReadOnlyList<SceneSound> made) = Walk(host);

        made.Count.ShouldBe(fired);
        made.ShouldAllBe(static sound => sound.Name == "Test.Reload.wav" && sound.EntityIndex == Player && !sound.FromAttachment);
        ClientEntity weapon = host.Entities.ShouldNotBeNull().Get(host.Entities.Get(Player)?.ActiveWeapon ?? -1).ShouldNotBeNull();
        weapon.ClassName.ShouldBe("CTFRocketLauncher", "the control");
        asked.Distinct().ShouldBe([(weapon.Item?.DefinitionIndex, weapon.ClassName, weapon.Team, "TAUNT")]);
    }

    /// <summary>
    /// The recorder's own gun (B945): what a predicted command sounded, the weapon's sound of that slot, once and from him, before
    /// anything the frame's animation makes.
    /// </summary>
    [Test]
    public void Frame_HisOwnPredictedShot_IsTheWeaponsSoundFromHim()
    {
        List<(int? Item, string? Weapon, int Team, string Slot)> asked = [];
        ClientSoundWorld world = World with
        {
            WeaponSound = (item, weapon, _, team, slot) =>
            {
                asked.Add((item, weapon, team, slot));
                return "Test.Reload";
            },
        };
        using DemoHost host = Host(Walking(waterLevel: 0, recorder: true, weaponItem: 35), StudioEvent.FootstepId, world: world);
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        ClientEntity weapon = list.Get(list.Get(Player)?.ActiveWeapon ?? -1).ShouldNotBeNull();
        int before = Made(host).Count;

        list.AddOwnSound(new OwnSound(weapon.Index, "burst"));
        list.ClientSounds.ShouldNotBeNull().Frame(host);
        Play(host, First + 4);

        SceneSound made = Made(host).Skip(before).ShouldHaveSingleItem();
        (made.Name, made.EntityIndex, made.FromAttachment, made.Order.Phase).ShouldBe(("Test.Reload.wav", Player, false, ClientSoundPhase.Prediction));
        asked.ShouldBe([(weapon.Item?.DefinitionIndex, "CTFRocketLauncher", weapon.Team, "burst")]);
    }

    /// <summary>
    /// A weapon's own patch (B1023): its `GetShootSound` slot's script, from the weapon, at `Play`'s volume times the script's; its ramp is the
    /// loop's as it stands, no sound of its own; its destruction stops the wave it started.
    /// </summary>
    [Test]
    public void Frame_AWeaponsPatch_StartsRampsAsALoopAndStops()
    {
        List<string> asked = [];
        ClientSoundWorld world = World with
        {
            WeaponSound = (_, _, _, _, slot) =>
            {
                asked.Add(slot);
                return "Test.Reload";
            },
        };
        using DemoHost host = Host(Walking(waterLevel: 0, weaponItem: 35), StudioEvent.FootstepId, world: world);
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        ClientFrameSounds sounds = list.ClientSounds.ShouldBeOfType<ClientFrameSounds>();
        int weapon = list.Get(Player)?.ActiveWeapon ?? -1;
        int before = Made(host).Count;
        void Frame()
        {
            sounds.Frame(host);
            list.WeaponSounds.ForgetActs();
        }

        SoundPatch? patch = list.WeaponSounds.Play(weapon, "special1", host.PlaybackTick, ClientSoundPhase.DataChanged, volume: 0.5f);
        Frame();

        SceneSound start = Made(host).Skip(before).ShouldHaveSingleItem();
        (start.Name, start.EntityIndex, start.Pitch, start.IsStop).ShouldBe(("Test.Reload.wav", weapon, 100, false));
        start.Volume.ShouldBe(0.45f, 0.001f, "half the script's 0.9");
        asked.ShouldBe(["special1"]);

        patch.ChangeVolume(1f, 0f);
        patch.ChangePitch(140f, 0f);
        Frame();
        Made(host).Count.ShouldBe(before + 1, "a ramp makes no sound");
        SceneSound loop = sounds.Loops.ShouldHaveSingleItem();
        (loop.Pitch, loop.ChangesVolume, loop.Tick).ShouldBe((140, true, start.Tick));
        loop.Volume.ShouldBe(0.9f, 0.001f);

        list.WeaponSounds.Destroy(ref patch, ClientSoundPhase.DataChanged);
        Frame();
        SceneSound stop = Made(host)[^1];
        (stop.Name, stop.EntityIndex, stop.IsStop).ShouldBe(("Test.Reload.wav", weapon, true));
        sounds.Loops.ShouldBeEmpty();
    }

    /// <remarks>`StartSound` sends what `Play` was told (`soundenvelope.cpp:569-593`); what its maker changes after it in the frame is the next `Update`'s to send.</remarks>
    [Test]
    public void Frame_APatchChangedInTheFrameItStarts_StartsAtWhatPlayWasTold()
    {
        using DemoHost host = Host(
            Walking(waterLevel: 0, weaponItem: 35), StudioEvent.FootstepId, world: World with { WeaponSound = static (_, _, _, _, _) => "Test.Reload" });
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        SoundPatch patch = list.WeaponSounds.Play(
            list.Get(Player)?.ActiveWeapon ?? -1, "special1", host.PlaybackTick, ClientSoundPhase.DataChanged, volume: 0f);
        patch.ChangeVolume(1f, 0f);

        list.ClientSounds.ShouldNotBeNull().Frame(host);

        patch.Volume.ShouldBe(1f, "the control: it was changed");
        Made(host)[^1].Volume.ShouldBe(0f);
    }

    /// <summary>
    /// **A landing in the middle of a burst is the playthrough** (D270, B1023): a loop that starts silent and is faded in and hurried is, when
    /// landed on, at the volume, the pitch and the place in its wave that playing there brings it to. It stands on its first sample until it is
    /// heard, so its age is not its place.
    /// </summary>
    /// <param name="frames">How far in: not heard yet, fading in, faded in.</param>
    [TestCase(8)]
    [TestCase(22)]
    [TestCase(60)]
    public void Landing_OnAWeaponsLoop_IsWherePlayingIs(int frames)
    {
        const int Silent = 10;
        SoundSample tone = new(44100, 1, new float[44100 * 5], Loops: true) { Key = "test.reload.wav" };
        using DemoHost host = Host(
            Walking(waterLevel: 0, weaponItem: 35), StudioEvent.FootstepId, world: World with { WeaponSound = static (_, _, _, _, _) => "Test.Reload" });
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        ClientFrameSounds sounds = list.ClientSounds.ShouldBeOfType<ClientFrameSounds>();
        int weapon = list.Get(Player)?.ActiveWeapon ?? -1;
        float interval = host.IntervalPerTick;
        int samples = (int)MathF.Round(interval * 44100f);

        using AudioOutput played = Loopback();
        SoundPresenter playing = Presenter();
        Hear(playing, played);
        SoundPatch patch = list.WeaponSounds.Play(weapon, "special1", host.PlaybackTick, ClientSoundPhase.DataChanged, volume: 0f);
        sounds.Frame(host);

        for (int frame = 0; frame < frames; frame++)
        {
            Hear(playing, played);
            played.Update(default, interval);
            _ = played.Render(samples);

            if (frame == Silent)
            {
                patch.ChangeVolume(1f, 0.3f);
                patch.ChangePitch(140f, 0.3f);
            }

            Play(host, host.PlaybackTick + 1);
        }

        Hear(playing, played);
        using AudioOutput landed = Loopback();
        Hear(Presenter(), landed);

        int was = played.Voices.ShouldHaveSingleItem();
        int now = landed.Voices.ShouldHaveSingleItem();
        int place = played.OffsetOf(was).ShouldNotBeNull();
        ((double)landed.OffsetOf(now).ShouldNotBeNull()).ShouldBe(place, 50d, "about a millisecond");
        (place > samples).ShouldBe(frames > Silent, "the control: only a loop faded in has moved");
        (landed.VolumesOf(now).Left.Target, landed.VolumesOf(now).Right.Target).ShouldBe((played.VolumesOf(was).Left.Target, played.VolumesOf(was).Right.Target));

        int before = landed.OffsetOf(now) ?? 0;
        played.Update(default, interval);
        landed.Update(default, interval);
        _ = played.Render(4096);
        _ = landed.Render(4096);
        (landed.OffsetOf(now) - before).ShouldBe(played.OffsetOf(was) - place, "at one pitch");
        ((played.OffsetOf(was) - place) > 0).ShouldBe(frames > Silent, "the control: it is heard only once it is faded in");

        SoundPresenter Presenter() => new(
            new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), _ => tone, NullLogger.Instance)
        {
            DemoOpen = true,
            Held = _ => tone,
            SecondsPerTick = () => interval,
        };

        void Hear(SoundPresenter presenter, AudioOutput output) => presenter.Update(
            output, host.PlaybackTick, (host.PlaybackTick * UnitsPerTick, 0f, 0f), (0f, -1f, 0f), host.PlaybackTick * interval, host: HostReads.Of(host));

        static AudioOutput Loopback() => AudioOutput.InMemory(NullLogger.Instance);
    }

    /// <summary>
    /// `CTFPlayer::ModifyEmitSoundParams` (`tf_player_shared.cpp:12193-12202`) hands what is emitted from him to the weapon he
    /// holds, and `CTFRocketLauncher`'s renames the stock reload with `centerfire_projectile` on
    /// (`tf_weapon_rocketlauncher.cpp:222-225`): the Original's view model asks for `Weapon_RPG.Reload` and TF2 plays Quake's.
    /// The controls: the stock launcher, and another sound.
    /// </summary>
    [TestCase(35, "Weapon_RPG.Reload", "Weapon_QuakeRPG.Reload")]
    [TestCase(18, "Weapon_RPG.Reload", "Weapon_RPG.Reload")]
    [TestCase(35, "Test.Reload", "Test.Reload")]
    public void Frame_AReloadWithACenterFireLauncherHeld_IsQuakes(int item, string emitted, string heard)
    {
        ClientSoundWorld world = World with
        {
            Items = ItemSchema.Read(Encoding.UTF8.GetBytes("""
                "items_game"
                {
                    "attributes" { "1" { "name" "centerfire" "attribute_class" "centerfire_projectile" "description_format" "value_is_additive" } }
                    "items"
                    {
                        "18" { "name" "stock" }
                        "35" { "name" "original" "attributes" { "centerfire" { "attribute_class" "centerfire_projectile" "value" "1" } } }
                    }
                }
                """)),
        };
        using DemoHost host = Host(Walking(waterLevel: 0, recorder: true, weaponItem: item), StudioEvent.FootstepId, world: world);
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        ClientEntity weapon = list.Get(list.Get(Player)?.ActiveWeapon ?? -1).ShouldNotBeNull();
        weapon.ClassName.ShouldBe("CTFRocketLauncher", "the control");

        // The fixture's weapon declares no attribute container, so its item is set here.
        weapon.Item = new SceneItem(weapon.Index, weapon.ClassName, item, new EconAttributeWire([], [], HasValidItemId: false), IsWeapon: true);
        int before = Made(host).Count;

        list.AddOwnSound(new OwnSound(weapon.Index, string.Empty, emitted));
        list.ClientSounds.ShouldNotBeNull().Frame(host);

        SceneSound made = Made(host).Skip(before).ShouldHaveSingleItem();
        (made.Name, made.EntityIndex).ShouldBe(($"{heard}.wav", Player));
    }

    /// <summary>What the launcher emits itself goes through its own `ModifyEmitSoundParams` (`SoundEmitterSystem.cpp:1235-1252`), and stays its own.</summary>
    [Test]
    public void Frame_AReloadTheLauncherItselfEmits_IsQuakes()
    {
        ClientSoundWorld world = World with
        {
            Items = ItemSchema.Read(Encoding.UTF8.GetBytes("""
                "items_game"
                {
                    "attributes" { "1" { "name" "centerfire" "attribute_class" "centerfire_projectile" "description_format" "value_is_additive" } }
                    "items" { "35" { "name" "original" "attributes" { "centerfire" { "attribute_class" "centerfire_projectile" "value" "1" } } } }
                }
                """)),
        };
        using DemoHost host = Host(Walking(waterLevel: 0, recorder: true, weaponItem: 35), StudioEvent.FootstepId, world: world);
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        ClientEntity weapon = list.Get(list.Get(Player)?.ActiveWeapon ?? -1).ShouldNotBeNull();
        weapon.Item = new SceneItem(weapon.Index, weapon.ClassName, 35, new EconAttributeWire([], [], HasValidItemId: false), IsWeapon: true);
        int before = Made(host).Count;

        list.AddOwnSound(new OwnSound(weapon.Index, string.Empty, "Weapon_RPG.Reload") { FromWeapon = true });
        list.ClientSounds.ShouldNotBeNull().Frame(host);

        SceneSound made = Made(host).Skip(before).ShouldHaveSingleItem();
        (made.Name, made.EntityIndex).ShouldBe(("Weapon_QuakeRPG.Reload.wav", weapon.Index));
    }

    /// <summary>
    /// A charge (`CTFPipebombLauncher::PrimaryAttack`, `tf_weapon_pipebomblauncher.cpp:217`) is the launcher's own sound, so what its
    /// `StopSound` ends is on the launcher too, by the script's wave and channel (`SoundEmitterSystem.cpp:865-879`).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Frame_HisLaunchersCharge_StartsAndStopsOnTheLauncher(bool stops)
    {
        using DemoHost host = Host(Walking(waterLevel: 0, recorder: true, weaponItem: 35), StudioEvent.FootstepId);
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        int weapon = list.Get(Player)?.ActiveWeapon ?? -1;
        int before = Made(host).Count;

        list.AddOwnSound(new OwnSound(weapon, string.Empty, "Test.Reload") { FromWeapon = true, Stops = stops });
        list.ClientSounds.ShouldNotBeNull().Frame(host);

        SceneSound made = Made(host).Skip(before).ShouldHaveSingleItem();
        (made.Name, made.EntityIndex, made.Channel, made.IsStop, made.Order.Phase).ShouldBe(("Test.Reload.wav", weapon, 4, stops, ClientSoundPhase.Prediction));
    }

    /// <summary>A sound with a switch is on as its ConVar is by default, and off where the watcher has it at 0 (`tf_sniper_fullcharge_bell`, B1372).</summary>
    [TestCase(null, 1)]
    [TestCase("0", 0)]
    public void Frame_ASoundTheWatcherCanTurnOff_IsHeardUnlessHeDid(string? set, int heard)
    {
        ClientSoundWorld world = World with { ConVars = name => name == "tf_sniper_fullcharge_bell" ? set : null };
        using DemoHost host = Host(Walking(waterLevel: 0, recorder: true, weaponItem: 35), StudioEvent.FootstepId, world: world);
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        int before = Made(host).Count;

        list.AddOwnSound(new OwnSound(list.Get(Player)?.ActiveWeapon ?? -1, string.Empty, "Test.Reload") { Switch = "tf_sniper_fullcharge_bell" });
        list.ClientSounds.ShouldNotBeNull().Frame(host);

        Made(host).Skip(before).Count(static made => made.EntityIndex == Player).ShouldBe(heard);
    }

    /// <summary>
    /// What comes out of a near miss (B1034): `EmitSound( localFilter, pLocalPlayer->entindex(), params )` (`cdll_util.cpp:1367-1375`) from the projectile's
    /// `ClientThink`, so the script's wave, from him, among `SimulateEntities`' sounds.
    /// </summary>
    [Test]
    public void Frame_AProjectileThatJustMissesHim_IsHeardFromHimInTheThink()
    {
        using DemoHost host = Host(Walking(waterLevel: 0, recorder: true), StudioEvent.FootstepId);
        Play(host, First + 1);
        ClientEntityList list = host.Entities.ShouldNotBeNull();
        int before = Made(host).Count;

        list.AddOwnSound(new OwnSound(Player, string.Empty, "Test.Reload") { FromWeapon = true, Phase = ClientSoundPhase.Simulate });
        list.ClientSounds.ShouldNotBeNull().Frame(host);

        SceneSound made = Made(host).Skip(before).ShouldHaveSingleItem();
        (made.Name, made.EntityIndex, made.Order.Phase).ShouldBe(("Test.Reload.wav", Player, ClientSoundPhase.Simulate));
    }

    /// <summary>`if ( !IsLocalPlayer() ) EmitSound( options )` (`c_tf_player.cpp:9194-9200`).</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Frame_AnExcludePlayerSound_IsHeardFromEveryPlayerButTheLocalOne(bool recorder)
    {
        // From his gesture slots: in his own eyes he is not drawn, so his main sequence's events are not walked
        // (`c_baseanimating.cpp:3568-3572`). A custom model without the class's animations clears the slots each frame, and a
        // reset slot runs its sequence, 0, to completion.
        using DemoHost host = Host(Walking(waterLevel: 0, recorder, classAnimations: false), AnimationEventList.ExcludePlayerSound, "Test.Reload", onSequenceZero: true);

        (int fired, IReadOnlyList<SceneSound> made) = Walk(host);

        (host.Entities?.LocalPlayer == Player).ShouldBe(recorder, "the control: who records");
        made.Count.ShouldBe(recorder ? 0 : fired);
        made.ShouldAllBe(static sound => !sound.FromAttachment);
    }

    /// <summary>A boss whose `FireEvent` does not call its base's plays none of its model's sound events (`c_headless_hatman.cpp:92-101`, B1343); Merasmus does.</summary>
    [TestCase("CHeadlessHatman", false)]
    [TestCase("CMerasmus", true)]
    public void Frame_ASoundEventOfABoss_IsHisClassesToRefuse(string className, bool heard)
    {
        using DemoHost host = Host(Walking(waterLevel: 0), AnimationEventList.PlaySound, "Test.Reload");
        Play(host, Moving);
        host.Entities.ShouldNotBeNull().Get(Player).ShouldNotBeNull().Boss = ClientBoss.For(className, 0f);

        (int fired, IReadOnlyList<SceneSound> made) = Walk(host);

        made.Count.ShouldBe(heard ? fired : 0);
    }

    /// <summary>"We override sound requests so that we can play them locally on the owning player" (`c_baseviewmodel.cpp:138-147`).</summary>
    [Test]
    public void Frame_AViewmodelsPlaySound_IsItsOwners()
    {
        // Restated later only so the demo runs on past its one snapshot; recorded by another, as this fixture sends no
        // command to predict and a predicted view model's cycle is the prediction's.
        using DemoHost host = Host(SyntheticPlayer.DemoWithViewmodel(owner: Player, parityOmittedLater: true, playerSlot: 5), AnimationEventList.PlaySound, "Test.Reload", onSequenceZero: true);
        List<int> fired = [];

        for (int frame = 0; frame < 200; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
            fired.AddRange(host.Entities?.FiredEvents.Where(static one => one.Entity.IsViewModel).Select(static one => one.Entity.Index) ?? []);
        }

        fired.ShouldNotBeEmpty("the control: the viewmodel fired");
        fired.ShouldNotContain(Player, "the control: it is another entity");
        Made(host).ShouldNotBeEmpty();
        Made(host).ShouldAllBe(static sound => sound.EntityIndex == Player && !sound.FromAttachment);
    }

    /// <summary>
    /// The recorder's landing: what his prediction ran for the first time this frame (`PlayStepSound`,
    /// `baseplayer_shared.cpp:673-676`). Each tick here is one new landing command, which the frame's first pass predicts and
    /// its second, after the packet's entities, predicts again (B945: the second used to forget what the first had landed).
    /// </summary>
    [Test]
    public void Frame_APredictedLanding_IsTheRecordersStepWhereHeLanded()
    {
        using DemoHost host = Host(Walking(waterLevel: 0, recorder: true), StudioEvent.FootstepId, predictsLandings: true);

        Play(host, First + 1);
        int before = Made(host).Count;
        Play(host, First + 4);

        IReadOnlyList<SceneSound> made = Made(host);
        (made.Count - before).ShouldBe(3, "one a frame");
        made.ShouldAllBe(static sound => sound.Name.StartsWith("Water.Step") && sound.EntityIndex == Player);
        (made[0].OriginX, made[0].OriginY, made[0].OriginZ).ShouldBe((1f, 2f, 3f));
    }

    /// <summary>
    /// `CTFPlayer::PlayStepSound` (`tf_player_shared.cpp:12826-12832`): none of his own in third person, as in a taunt (B1203). The control: before it
    /// each landing sounds.
    /// </summary>
    [Test]
    public void Frame_APredictedLandingSeenFromOutside_IsSilent()
    {
        const int Taunts = 20;
        byte[] demo = SyntheticPlayer.DemoOfConditionListOverTicks(
            0.015f, playerSlot: 0, sourceTv: false, [.. Enumerable.Range(First, 40).Select(static tick => (tick, tick >= Taunts ? 1 << PlayerConditions.Taunting : 0, 0))]);
        using DemoHost host = Host(demo, StudioEvent.FootstepId, predictsLandings: true);

        Play(host, Taunts - 4);
        int before = Made(host).Count;
        Play(host, Taunts - 1);
        Made(host).Count.ShouldBe(before + 3, "the control: in his own eyes");
        Play(host, Taunts + 2);
        host.ThirdPersonView.ShouldNotBeNull();
        int outside = Made(host).Count;
        Play(host, Taunts + 8);

        Made(host).Count.ShouldBe(outside);
    }

    /// <summary>
    /// **A host resumed from a checkpoint steps the playthrough's feet** (D270): waist-deep, whose wade skips every fourth step
    /// and whose feet alternate, played on from a checkpoint after the original already ran to the end. The controls: the
    /// wade skipped, and a walk begun at the checkpoint's tick steps other feet.
    /// </summary>
    [Test]
    public void Checkpoint_OfAWader_StepsThePlaythroughsFeet()
    {
        using DemoHost played = Host(Walking(waterLevel: 2), StudioEvent.FootstepId);
        Play(played, First + 60);
        using DemoHost kept = played.Checkpoint();
        int before = Made(kept).Count;

        int fired = Play(played);
        int again = Play(kept);

        string[] expected = [.. Made(played).Skip(before).Select(static sound => $"{sound.Tick} {sound.Name}")];
        again.ShouldBe(fired);
        expected.Length.ShouldBeInRange(2, fired - 1, "the control: the wade skips");
        Made(kept).Skip(before).Select(static sound => $"{sound.Tick} {sound.Name}").ShouldBe(expected);
    }
}
