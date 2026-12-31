using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The sounds of what a host's frame fires and builds (<see cref="ClientFrameSounds"/>, D283 group G): a server impact and a
/// client bullet where they land (`ImpactCallback`, `tf_fx_impacts.cpp:30-133`), a blast (`TFExplosionCallback`,
/// `tf_fx_explosions.cpp:162-163`), a decapitated corpse (`c_tf_player.cpp:1239-1245`) and a medigun's patches, each with the
/// wave the host's own deck deals it.
/// </summary>
/// <remarks>
/// What each sound is has its own suite (`ImpactSoundsConformanceTests`, `ExplosionSoundsTests`,
/// `DecapitationSoundsConformanceTests`, `MedigunSoundsConformanceTests`); here is which land, once, in which frame and order.
/// </remarks>
public sealed class ClientFrameSoundsEffectTests
{
    private const int Red = 2;
    private const int Blue = 3;
    private const int Shooter = 1;
    private const int Scout = 2;
    private const int Struck = 5;
    private const int Flesh = 1;
    private const string FleshScript = "flesh.bulletimpact";
    private const string BlastScript = "Test.Explode";

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly Dictionary<string, SoundScriptEntry> Scripts = new[]
    {
        Entry(FleshScript, "flesh1.wav", "flesh2.wav", "flesh3.wav"),
        Entry(BlastScript, "blast1.wav", "blast2.wav", "blast3.wav"),
        Entry(ImpactSounds.RicochetScript, "ricochet.wav"),
        Entry(ExplosionEffects.DefaultSound, "bang.wav"),
        Entry(ImpactSounds.WaterSplash, "splash.wav"),
        Entry(ImpactSounds.UnderWater, "muffled.wav"),
        Entry(DecapitationSounds.Name, "head.wav"),
        Entry("MVM_Robot.BulletImpact", "metal1.wav"),
        Entry("MVM_Giant.BulletImpact", "metal2.wav"),
        Entry("MVM_Tank.BulletImpact", "metal3.wav"),
        Entry("WeaponMedigun.HealingWorld", "heal.wav"),
        Entry("WeaponMedigun.HealingDetachWorld", "detach.wav"),
    }.ToDictionary(static entry => entry.Name, StringComparer.OrdinalIgnoreCase);

    private static readonly ClientSoundWorld World = new(Scripts, null, DecalEffectsTests.Decals(), DecalEffectsTests.Surfaces)
    {
        ExplosionSound = static _ => BlastScript,
    };

    private static SoundScriptEntry Entry(string name, params string[] waves) =>
        new(name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), waves);

    private static ClientEntityList List(int pellets) => new(static _ => false)
    {
        TempEntities = new ClientShots(() => new ShotWorld(Empty, Tracing(pellets), []), static () => DemoAppearance.None),
        ClientSounds = new ClientFrameSounds(static () => World),
    };

    /// <summary>The scattergun's script: so many pellets, no spread, over 1000 units.</summary>
    private static HitscanTracers Tracing(int pellets) => new(path =>
        string.Equals(path, "scripts/" + TfWeaponAliases.Of(0) + ".txt", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes($"WeaponData\n{{\n\"BulletsPerShot\"\t\"{pellets}\"\n\"Range\"\t\"1000\"\n}}\n")
            : null);

    /// <summary>A host played through a demo, its map empty, a shot of so many pellets.</summary>
    private static DemoHost Played(byte[] demo, int pellets = 1, Action<DemoHost>? eachFrame = null) =>
        SyntheticEffects.Played(demo, eachFrame, () => List(pellets));

    private static ClientFrameSounds SoundsOf(DemoHost host) =>
        host.Entities.ShouldNotBeNull().ClientSounds.ShouldBeOfType<ClientFrameSounds>();

    private static string[] Names(DemoHost host) => [.. SoundsOf(host).Made.Select(static sound => sound.WaveDraw.ShouldNotBeNull().Script)];

    private static SyntheticEffects.Effect Impact(int tick, int struck = Struck) => new(tick, "CTEEffectDispatch", Values(
        ("m_iEffectName", PropertyValue.FromInt(1)),
        ("entindex", PropertyValue.FromInt(struck)),
        ("m_vStart[0]", PropertyValue.FromFloat(100f)),
        ("m_nSurfaceProp", PropertyValue.FromInt(Flesh + 1)),
        ("m_nDamageType", PropertyValue.FromInt(Red))));

    private static SyntheticEffects.Effect Blast(int tick) => new(tick, "CTETFExplosion", Values(
        ("m_vecNormal", PropertyValue.FromVector(0f, 0f, 1f)),
        ("entindex", PropertyValue.FromInt(2047)),
        ("m_iCustomParticleIndex", PropertyValue.FromInt(65535))));

    private static SyntheticEffects.Effect Shot(int tick) => new(tick, "CTEFireBullets", Values(
        ("m_vecOrigin", PropertyValue.FromVector(0f, 0f, 40f)),
        ("m_iPlayer", PropertyValue.FromInt(Shooter - 1))));

    private static Dictionary<string, PropertyValue> Values(params (string Name, PropertyValue Value)[] values) =>
        values.ToDictionary(static value => value.Name, static value => value.Value, StringComparer.Ordinal);

    /// <summary>A shooter, and a non-player entity on a team — a weapon, standing in for a building.</summary>
    private static byte[] EntityDemo(int entityTeam, params SyntheticEffects.Effect[] effects) => SyntheticEffects.Demo(
        [
            new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(100f, 0f, -40f, Blue)),
            new(Struck, SyntheticEffects.WeaponClass, Values(
                ("m_iItemDefinitionIndex", PropertyValue.FromInt(13)),
                ("m_fEffects", PropertyValue.FromInt(0x001)),

                // A handle is slot and serial; the fixture gives each entity its slot as its serial.
                ("m_hOwnerEntity", PropertyValue.FromInt(Shooter | (Shooter << 11))),
                ("DT_BaseEntity.m_iTeamNum", PropertyValue.FromInt(entityTeam)))),
        ],
        [string.Empty, "Impact", "watersplash", "waterripple"],
        [],
        [],
        effects);

    /// <summary>`FX_GunshotSplash` ends with a sound from the world, in slime as in water (`fx_water.cpp:237`, `:399`; B1074); a ripple has none.</summary>
    [TestCase(2, 0, true)]
    [TestCase(2, 1, true)]
    [TestCase(3, 0, false)]
    public void Frame_ASplashTheServerSent_SoundsOnceFromTheWorld(int effect, int flags, bool sounds)
    {
        using DemoHost host = Played(EntityDemo(Blue, new SyntheticEffects.Effect(100, "CTEEffectDispatch", Values(
            ("m_iEffectName", PropertyValue.FromInt(effect)),
            ("m_vOrigin[0]", PropertyValue.FromFloat(500f)),
            ("m_fFlags", PropertyValue.FromInt(flags)),
            ("m_flScale", PropertyValue.FromFloat(8f))))));

        if (!sounds)
        {
            SoundsOf(host).Made.ShouldBeEmpty();
            return;
        }

        SceneSound heard = SoundsOf(host).Made.ShouldHaveSingleItem();
        heard.WaveDraw.ShouldNotBeNull().Script.ShouldBe(ImpactSounds.WaterSplash);
        (heard.OriginX, heard.EntityIndex).ShouldBe((500f, ExplosionSounds.FromWorld));
    }

    /// <summary>A shooter at the origin firing along +x at a man 300 units off.</summary>
    private static byte[] ShotDemo(int manTeam, params SyntheticEffects.Effect[] effects) => SyntheticEffects.Demo(
        [
            new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
            new(Scout, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(300f, 0f, 0f, manTeam)),
        ],
        [],
        [],
        [],
        effects);

    /// <remarks>
    /// At the server's origin with its surfaceprop, in its own place in the stream, drawn from its number among the dispatches
    /// fired, on the frame that fired it.
    /// </remarks>
    [Test]
    public void Frame_AServerImpactOnAPlayer_SoundsOnceInTheFrameThatFiredIt()
    {
        List<int> heard = [];
        using DemoHost host = Played(DecalEffectsTests.ImpactBytes(Blue), eachFrame: played =>
        {
            if (played.Frame is not null && SoundsOf(played).Made.Count > heard.Count)
            {
                heard.Add(played.PlaybackTick);
            }
        });

        SceneEffectDispatch fired = host.Effects.Dispatches.All.ShouldHaveSingleItem();
        SceneSound drawn = ImpactSounds.For(
            new BulletLanding(fired.Tick, (0f, 0f, 0f), FleshScript, true)
            {
                Order = new ClientSoundOrder(ClientSoundPhase.TempEntities, fired.TempEntity, 0),
            },
            ImpactSounds.SeedFor(-32),
            Scripts).ShouldHaveSingleItem();

        int frame = fired.FrameTick.ShouldNotBeNull();
        heard.ShouldBe([frame]);
        SoundsOf(host).Made.ShouldHaveSingleItem().ShouldBe(drawn with { Tick = frame });
        SoundsOf(host).Deck.Fingerprint().ShouldBe(new ScriptWaveDeck().Fingerprint(), "the view deals it, once near enough (B783)");
    }

    /// <remarks>
    /// B795: `C_TFPlayer::AddDecal` (`c_tf_player.cpp:7883-7906`) returns before it traces for one stealthed, disguised or invulnerable, so `Impact`
    /// answers false and the ricochet's number is not drawn (`tf_fx_impacts.cpp:79-90`); the impact sounds all the same.
    /// </remarks>
    /// <param name="condition">The struck man's condition, or -1 for none.</param>
    /// <param name="drawn">How many numbers are drawn before the impact's own.</param>
    [TestCase(-1, 1)]
    [TestCase(PlayerConditions.Stealthed, 0)]
    [TestCase(PlayerConditions.Disguised, 0)]
    [TestCase(PlayerConditions.Invulnerable, 0)]
    [TestCase(PlayerConditions.Burning, 1)]
    public void Frame_AClientBulletOnAManWhoTakesNoMark_SoundsAndDrawsNoRicochetNumber(int condition, int drawn)
    {
        using DemoHost host = Played(SyntheticEffects.Demo(
            [
                new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
                new(Scout, SyntheticEffects.PlayerClass, new Dictionary<string, PropertyValue>(SyntheticEffects.Standing(300f, 0f, 0f, Blue), StringComparer.Ordinal)
                {
                    ["m_nPlayerCond"] = PropertyValue.FromInt(condition < 0 ? 0 : 1 << condition),
                    ["m_nDisguiseTeam"] = PropertyValue.FromInt(Red),
                }),
            ],
            [], [], [], Shot(100)));

        SoundsOf(host).Made.Single(static sound => sound.WaveDraw?.Script == FleshScript).WaveDraw!.Stream.Drawn.ShouldBe(drawn);
    }

    /// <remarks>
    /// B796: `ImpactCallback` (`tf_fx_impacts.cpp:35`) plays nothing when `m_nDamageType` — the damage BITS — equals the
    /// struck entity's team number; `DMG_BULLET` is 2, `TF_TEAM_RED`. The fixture's bits are <see cref="Red"/>.
    /// </remarks>
    [TestCase(Red, 0, TestName = "Frame_AServerImpactWhoseDamageBitsEqualTheStruckPlayersTeam_IsSilent")]
    [TestCase(Blue, 1, TestName = "Frame_AServerImpactWhoseDamageBitsNameAnotherTeam_Sounds")]
    public void Frame_AServerImpactOnAPlayer_IsGatedByHisTeam(int team, int expected)
    {
        using DemoHost host = Played(DecalEffectsTests.ImpactBytes(team));

        host.Effects.Dispatches.All.ShouldHaveSingleItem().Struck.ShouldNotBeNull("the control: the host read whom it struck").Team.ShouldBe(team);
        SoundsOf(host).Made.Count.ShouldBe(expected);
    }

    [TestCase(Red, 0, TestName = "Frame_AServerImpactOnAnEntityOfTheDamageBitsTeam_IsSilent")]
    [TestCase(Blue, 1, TestName = "Frame_AServerImpactOnAnEntityOfAnotherTeam_Sounds")]
    [TestCase(1, 1, TestName = "Frame_AServerImpactOnAnEntityBelowTheFirstGameTeam_Sounds")]
    public void Frame_AServerImpactOnANonPlayer_IsGatedByItsTeam(int team, int expected)
    {
        using DemoHost host = Played(EntityDemo(team, Impact(100)));

        host.Effects.Dispatches.All.ShouldHaveSingleItem().Struck.ShouldBe(new StruckEntity(team, null), "the control: read as it fired");
        SoundsOf(host).Made.Count.ShouldBe(expected);
    }

    /// <remarks>
    /// B795: the map here is empty, so the client's own trace of the server's impact on the world meets nothing. `PlayImpactSound` plays all the
    /// same, at the server's origin and of its surface (`fx_impact.cpp:378-390`), and no ricochet's number is drawn.
    /// </remarks>
    [Test]
    public void Frame_AServerImpactOnTheWorldTheClientsTraceMisses_SoundsAtTheServersOrigin()
    {
        using DemoHost host = Played(EntityDemo(Blue, Impact(100, struck: 0)));

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldBeEmpty("the control: the trace met nothing");
        SceneSound sound = SoundsOf(host).Made.ShouldHaveSingleItem();
        (sound.WaveDraw!.Script, sound.OriginX, sound.OriginY, sound.OriginZ, sound.WaveDraw.Stream.Drawn).ShouldBe((FleshScript, 0f, 0f, 0f, 0));
    }

    private const int Rules = 9;

    /// <summary>
    /// A bullet on a robot is metal, three of four from the world and the fourth his own, a giant's his own script, and heard however far the camera is
    /// (`tf_fx_impacts.cpp:55-131`, B1338). The control: the same man in another game.
    /// </summary>
    [TestCase(1, 1, "Giant@2 Robot@0 Robot@0 Robot@0 Giant@2")]
    [TestCase(1, 0, "Robot@2 Robot@0 Robot@0 Robot@0 Robot@2")]
    [TestCase(0, 1, "flesh@0 flesh@0 flesh@0 flesh@0 flesh@0")]
    public void Frame_ServerImpactsOnABluMan_AreMetalInMannVsMachine(int machines, int giant, string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        Dictionary<string, PropertyValue> man = new(SyntheticEffects.Standing(300f, 0f, 0f, Blue), StringComparer.Ordinal)
        {
            ["m_bIsMiniBoss"] = PropertyValue.FromInt(giant),
        };
        using DemoHost host = Played(SyntheticEffects.Demo(
            [
                new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
                new(Scout, SyntheticEffects.PlayerClass, man),
                new(Rules, SyntheticEffects.RulesClass, Values(("m_bPlayingMannVsMachine", PropertyValue.FromInt(machines)))),
            ],
            [string.Empty, "Impact"],
            [],
            [],
            [.. Enumerable.Range(0, 5).Select(static shot => Impact(100 + shot, struck: Scout))]));

        IReadOnlyList<SceneSound> made = SoundsOf(host).Made;
        string.Join(' ', made.Select(static sound => $"{sound.WaveDraw!.Script.Replace("MVM_", string.Empty, StringComparison.Ordinal).Split('.')[0]}@{sound.EntityIndex}")).ShouldBe(expected);
        made.Select(static sound => sound.AudibleWithin).Distinct()
            .ShouldBe([expected.StartsWith("flesh", StringComparison.Ordinal) ? ImpactSounds.AudibleWithin : 0f]);
    }

    /// <summary>
    /// The client's own bullet on a robot is metal as a server's, and each pellet sounds, where another man's shot sounds once on a spot. A RED man, and a
    /// robot Spy dressed as one (`nApparentTeam`), is flesh.
    /// </summary>
    [TestCase(Blue, 0, "MVM_Robot@2 MVM_Robot@0")]
    [TestCase(Blue, Red, "flesh")]
    public void Frame_AClientShotOnARobot_IsMetalForEachPellet(int team, int dressedAs, string expected)
    {
        Dictionary<string, PropertyValue> man = new(SyntheticEffects.Standing(300f, 0f, 0f, team), StringComparer.Ordinal)
        {
            ["DT_TFPlayerShared.m_nPlayerCond"] = PropertyValue.FromInt(dressedAs == 0 ? 0 : 1 << PlayerConditions.Disguised),
            ["DT_TFPlayerShared.m_nDisguiseTeam"] = PropertyValue.FromInt(dressedAs),
        };
        using DemoHost host = Played(
            SyntheticEffects.Demo(
                [
                    new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
                    new(Scout, SyntheticEffects.PlayerClass, man),
                    new(Rules, SyntheticEffects.RulesClass, Values(("m_bPlayingMannVsMachine", PropertyValue.FromInt(1)))),
                ],
                [],
                [],
                [],
                Shot(100)),
            pellets: 2);

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.Count.ShouldBe(2, "the control: both landed on him");
        string.Join(' ', SoundsOf(host).Made.Select(static sound =>
            sound.WaveDraw!.Script == FleshScript ? "flesh" : $"{sound.WaveDraw.Script.Split('.')[0]}@{sound.EntityIndex}")).ShouldBe(expected);
    }

    /// <summary>A tank's is metal too, but silent from afar as any other's (`tf_fx_impacts.cpp:117-131`, B1338).</summary>
    [Test]
    public void Frame_ServerImpactsOnATank_AreMetalAndEveryFourthItsOwn()
    {
        using DemoHost host = Played(SyntheticEffects.Demo(
            [
                new(Struck, SyntheticEffects.TankClass, Values(("DT_BaseEntity.m_iTeamNum", PropertyValue.FromInt(Blue)))),
                new(Rules, SyntheticEffects.RulesClass, Values(("m_bPlayingMannVsMachine", PropertyValue.FromInt(1)))),
            ],
            [string.Empty, "Impact"],
            [],
            [],
            [.. Enumerable.Range(0, 5).Select(static shot => Impact(100 + shot))]));

        SoundsOf(host).Made.Select(static sound => (sound.WaveDraw!.Script, sound.EntityIndex, sound.AudibleWithin))
            .ShouldBe(new[] { Struck, 0, 0, 0, Struck }.Select(static source => ("MVM_Tank.BulletImpact", source, ImpactSounds.AudibleWithin)));
    }

    /// <remarks>`UTIL_ImpactTrace` is only for an entity off the shooter's team (`tf_player_shared.cpp:10510-10527`).</remarks>
    [TestCase(Blue, 1, TestName = "Frame_AClientBulletAnEnemyStopped_SoundsWhereItStopped")]
    [TestCase(Red, 0, TestName = "Frame_AClientBulletATeammateStopped_IsSilent")]
    public void Frame_AClientBulletAManStopped_SoundsOnlyOnAnEnemy(int team, int expected)
    {
        using DemoHost host = Played(ShotDemo(team, Shot(100)));

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldHaveSingleItem().Struck.ShouldBe(Scout, "the control: he stopped it");

        // His collision box, 24 units before his origin.
        SoundsOf(host).Made.Select(static sound => (sound.WaveDraw!.Script, sound.OriginX, sound.OriginZ))
            .ShouldBe(Enumerable.Repeat((FleshScript, 276f, 40f), expected));
    }

    /// <remarks>
    /// B1061: a bullet that goes through a loose prop on its way sounds on the man behind it, and `Impact`'s false leaves the ricochet's number undrawn
    /// (`tf_fx_impacts.cpp:79-90`). The can hangs asleep beside the shot in the control.
    /// </remarks>
    [TestCase(0f, 0)]
    [TestCase(50f, 1)]
    public void Frame_AClientBulletThroughALooseProp_DrawsNoRicochetNumber(float up, int drawn)
    {
        ClientPhysicsLevel level = Scene.Tests.LoosePropFixture.World(
            Scene.Tests.LoosePropFixture.Silent(), Scene.Tests.LoosePropFixture.Spawn(150f, 40f + up, flags: 1));
        ShotWorld world = new(Empty, Tracing(1), [])
        {
            Collide = static _ => new Animation.Animating.IvpStaticPropCollide(
                Animation.Tests.IvpTestSurface.Boxes((System.Numerics.Vector3.Zero, new System.Numerics.Vector3(0.1f))), "default"),
        };
        using DemoHost host = SyntheticEffects.Played(
            ShotDemo(Blue, Shot(100)),
            list: () => new ClientEntityList(static _ => false)
            {
                TempEntities = new ClientShots(() => world, static () => DemoAppearance.None),
                ClientSounds = new ClientFrameSounds(static () => World),
                Physics = new ClientPhysics(() => level),
            });

        SceneSound sound = SoundsOf(host).Made.Single(static sound => sound.WaveDraw?.Script == FleshScript);
        sound.OriginX.ShouldBe(276f);
        sound.WaveDraw!.Stream.Drawn.ShouldBe(drawn);
    }

    /// <remarks>B964: on the building where its hitbox stopped the bullet, by that hitbox's bone's surface; a teammate's is silent.</remarks>
    [TestCase(Blue, 1, TestName = "Frame_AClientBulletAnEnemyBuildingStopped_SoundsOnIt")]
    [TestCase(Red, 0, TestName = "Frame_AClientBulletAFriendlyBuildingStopped_IsSilent")]
    public void Frame_AClientBulletABuildingStopped_SoundsOnlyOnAnEnemys(int team, int expected)
    {
        PropModels.ModelFrames model = new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: Scene.Tests.SyntheticSkinnedModel.WithBones("root"),
            Hitboxes: [[new StudioHitbox(0, 0, new(-10f, -10f, 30f), new(10f, 10f, 50f), 0x40000000) { SurfaceProp = "flesh" }]]);
        ShotWorld world = new(Empty, Tracing(1), [])
        {
            Bodies = new HostBodies(_ => model),
            SurfaceIndex = DecalEffectsTests.Surfaces.GetSurfaceIndex,
        };

        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo(
                [
                    new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
                    new(Struck, SyntheticEffects.SolidClass, Values(
                        ("m_nModelIndex", PropertyValue.FromInt(2)), ("m_vecOrigin", PropertyValue.FromVector(300f, 0f, 0f)),
                        ("DT_BaseEntity.m_iTeamNum", PropertyValue.FromInt(team)), ("m_nSolidType", PropertyValue.FromInt(2)),
                        ("m_vecMins", PropertyValue.FromVector(-30f, -30f, 0f)), ("m_vecMaxs", PropertyValue.FromVector(30f, 30f, 60f)))),
                ],
                [], [], [], Shot(100)),
            list: () => new ClientEntityList(static _ => false)
            {
                TempEntities = new ClientShots(() => world, static () => DemoAppearance.None),
                ClientSounds = new ClientFrameSounds(static () => World),
            });

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldHaveSingleItem().Solid.ShouldNotBeNull("the control: it stopped it");
        SoundsOf(host).Made.Select(static sound => (sound.WaveDraw!.Script, sound.OriginX, sound.OriginZ))
            .ShouldBe(Enumerable.Repeat((FleshScript, 290f, 40f), expected));
    }

    /// <remarks>`FX_RicochetSound` (`fx.cpp:101-106`), for the client's own ricochet and `CTEArmorRicochet`; the other sparks are silent.</remarks>
    [Test]
    public void Frame_ARicochet_SoundsOnceWhereItIs()
    {
        bool thrown = false;
        using DemoHost host = Played(ShotDemo(Red), eachFrame: at =>
        {
            if (!thrown && at.Frame is not null)
            {
                thrown = true;
                at.Effects.Sparks.Ricochet(at.PlaybackTick, (1f, 2f, 3f), (1f, 0f, 0f));
            }
        });

        SceneSound sound = SoundsOf(host).Made.ShouldHaveSingleItem();
        (sound.WaveDraw!.Script, sound.OriginX, sound.OriginY, sound.OriginZ).ShouldBe((ImpactSounds.RicochetScript, 1f, 2f, 3f));
        sound.AudibleWithin.ShouldBe(0f, "no camera gate");
    }

    /// <remarks>
    /// `PlaySound` of a map's explosion (`fx_explosion.cpp:722-729`, `:1312-1328`): one bang where it is; in water a splash at the surface first,
    /// and the bang the muffled one more than 128 deep; none with `TE_EXPLFLAG_NOSOUND` (B1074).
    /// </remarks>
    [TestCase(0, 0f, "BaseExplosionEffect.Sound@0")]
    [TestCase(0, 60f, "Physics.WaterSplash@60 BaseExplosionEffect.Sound@0")]
    [TestCase(0, 200f, "Physics.WaterSplash@200 WaterExplosionEffect.Sound@0")]
    [TestCase(4, 200f, "")]
    public void Frame_AMapsExplosion_SoundsByTheWaterOverIt(int flags, float water, string expected)
    {
        using DemoHost host = SyntheticEffects.Played(
            ShotDemo(Red, new SyntheticEffects.Effect(100, "CTEExplosion", Values(("m_nFlags", PropertyValue.FromInt(flags))))),
            list: () => new ClientEntityList(static _ => false)
            {
                PointContents = _ => (_, _, z) => z < water ? 0x20 : 0,
                ClientSounds = new ClientFrameSounds(static () => World),
            });

        host.Effects.Blasts.All.Count.ShouldBe(1, "the control");
        string.Join(' ', SoundsOf(host).Made.Select(static sound => $"{sound.WaveDraw.ShouldNotBeNull().Script}@{MathF.Round(sound.OriginZ)}"))
            .ShouldBe(expected);
    }

    /// <remarks>
    /// `ImpactSoundGroup` (`tf_fx_shared.cpp:40-99`): the same sound within 300 units of one its shot played is dropped, and
    /// the group closes with the shot, so the next shot on the same spot sounds.
    /// </remarks>
    [Test]
    public void Frame_TwoPelletsOfEachOfTwoShotsOnOneSpot_SoundOnceAShot()
    {
        using DemoHost host = Played(ShotDemo(Blue, Shot(100), Shot(100), Shot(150)), pellets: 2);

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.Count.ShouldBe(6, "the control: every pellet landed on him");
        Names(host).ShouldBe([FleshScript, FleshScript, FleshScript]);
    }

    /// <remarks>`CL_FireEvents` walks one queue in arrival order, whatever kind each event is (B505).</remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Frame_ABlastAndAnImpactFiredTogether_SoundInTheQueuesOrder(bool blastFirst)
    {
        using DemoHost host = Played(blastFirst
            ? EntityDemo(Blue, Blast(100), Impact(100))
            : EntityDemo(Blue, Impact(100), Blast(100)));

        SoundsOf(host).Made.Select(static sound => sound.Tick).Distinct().Count().ShouldBe(1, "the control: one frame fired both");
        Names(host).ShouldBe(blastFirst ? [BlastScript, FleshScript] : [FleshScript, BlastScript]);
    }

    [Test]
    public void Frame_ADecapitatedCorpse_SoundsOnceInTheFrameThatBuiltIt()
    {
        using DemoHost host = Played(SyntheticPlayer.DemoOfACorpse(playerClass: 3, string.Empty, damageCustom: 20));

        SceneSound sound = SoundsOf(host).Made.ShouldHaveSingleItem();
        (sound.Name, (int?)sound.Tick).ShouldBe(("head.wav", host.Corpses.All.ShouldHaveSingleItem().BuiltTick));
    }

    /// <remarks>
    /// A heal loop is state a landing asks for (D270): held from its start to its stop. The detach is one wave that ends by
    /// itself, so it is never held.
    /// </remarks>
    [Test]
    public void Loops_AHealThenItsDetach_HoldsTheHealUntilItsStop()
    {
        using DemoHost host = Played(EntityDemo(Blue, Blast(100)));
        ClientFrameSounds sounds = SoundsOf(host);
        SceneMedigunSound heal = MedigunSoundsConformanceTests.Act(110, MedigunSoundAct.HealStart);

        sounds.Loops.ShouldBeEmpty();

        host.MedigunSounds.Add(heal);
        sounds.Frame(host);
        sounds.Loops.ShouldHaveSingleItem().Name.ShouldBe("heal.wav");

        host.MedigunSounds.Add(MedigunSoundsConformanceTests.Act(115, MedigunSoundAct.DetachStart));
        host.MedigunSounds.Add(heal with { Tick = 115, Act = MedigunSoundAct.HealStop });
        sounds.Frame(host);
        sounds.Loops.ShouldBeEmpty();
        Names(host).ShouldBe([BlastScript, "WeaponMedigun.HealingWorld", "WeaponMedigun.HealingDetachWorld", "WeaponMedigun.HealingWorld"]);
    }

    /// <summary>
    /// **A host resumed from a checkpoint deals the playthrough's waves** (D270, B503): each script's `available` flags are
    /// what every wave dealt since the level loaded left, so they are copied with the host. Ten blasts over a script of three
    /// waves, resumed after the fourth, in the middle of a deal. The control: the deck then is not a fresh one.
    /// </summary>
    [Test]
    public void Checkpoint_MidwayThroughAScriptsWaves_DealsThePlaythroughsRest()
    {
        DemoHost? kept = null;
        using DemoHost played = Played(
            EntityDemo(Blue, [.. Enumerable.Range(0, 10).Select(static index => Blast(100 + (index * 10)))]),
            eachFrame: host =>
            {
                if (kept is null && host.Frame is not null && SoundsOf(host).Made.Count == 4)
                {
                    kept = host.Checkpoint();
                }
            });
        using DemoHost resumed = kept.ShouldNotBeNull();

        SoundsOf(resumed).Made.Count.ShouldBe(4, "the control: the original's later sounds are not the copy's");
        SoundsOf(resumed).Deck.Fingerprint().ShouldNotBe(new ScriptWaveDeck().Fingerprint(), "the control: a deal is under way");

        while (!resumed.Stopped)
        {
            resumed.RunFrame(resumed.IntervalPerTick);
        }

        SoundsOf(played).Made.Count.ShouldBe(10, "the control: every blast sounded");
        SoundsOf(resumed).Made.ShouldBe(SoundsOf(played).Made);
        SoundsOf(resumed).Deck.Fingerprint().ShouldBe(SoundsOf(played).Deck.Fingerprint());
    }
}
