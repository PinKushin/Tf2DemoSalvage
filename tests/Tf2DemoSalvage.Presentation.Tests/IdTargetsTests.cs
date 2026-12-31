using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// What the local player can look at, as it left the view (D214): `C_TFPlayer::GetIDTarget()` drawn only for a
/// point-of-view demo's living recorder outside any observer mode (`CMainTargetID`), over the players where the frame
/// drew them, and `GetDroppedWeaponInRange`'s trace, `TF_WEAPON_PICKUP_RANGE` long (tf_player_shared.cpp:14761).
/// </summary>
/// <remarks>
/// The demo is `SyntheticPlayer`'s with recorded views (D38, D213), which is all that makes it a point-of-view demo; the
/// players are handed over as the frame's own sample. **The traces are Scene's and have their own suites**
/// (`IdTargetTraceConformanceTests`, `IdTargetTracesTests`); asserted here is who is in them, from which eye, and when
/// nothing is traced at all.
///
/// **Not here:** a building's box and a dropped weapon's collide, which need a demo that carries them.
/// </remarks>
public sealed class IdTargetsTests
{
    private const int Tick = 100;
    private const int Local = 1;
    private const int Other = 2;
    private const int Behind = 3;
    private const int Red = 2;
    private const int Blue = 3;

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly DemoMoments Pov = Hosted.Build(SyntheticPlayer.DemoWithRecordedViews(
        (0, (0f, 0f, 64f)), (200, (0f, 0f, 64f))));

    private static readonly DemoMoments SourceTv = Hosted.OnePlayer();

    private static readonly FreeCamera Eye = new() { Origin = (0f, 0f, 64f), Angles = (0f, 0f, 0f) };

    private static readonly HudState Living = new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 125, Alive: true)
    {
        LocalIndex = Local,
        Team = Red,
    };

    private static ScenePlayer Player(int entity, float x, int team = Blue, int? lifeState = 0) =>
        new(entity, x, 0f, 0f, Team: team, Health: 125, PlayerClass: 1, LifeState: lifeState);

    /// <summary>Target ID over players nobody posed, whose hulls answer for them, and how often the eye was asked for.</summary>
    private sealed class Looking
    {
        private readonly IdTargets _targets;

        public Looking() => _targets = new IdTargets(Posed, new RecordingLogger());

        public FakePosedEntities Posed { get; } = new();

        public int EyeAsked { get; private set; }

        public HudState With(HudState state, DemoMoments? played, IReadOnlyList<ScenePlayer>? shown, MapLevel? level, FreeCamera? eye)
        {
            IdTargetFrame frame = new(
                played,
                null,
                null,
                shown,
                () =>
                {
                    EyeAsked++;

                    return eye;
                });

            return _targets.WithOver(state, frame, level);
        }
    }

    [Test]
    public void WithOver_ThePovRecorderLookingAtAPlayer_NamesHimAndSaysWhereTheEyeIs()
    {
        Pov.HasRecordedView.ShouldBeTrue("the control: recorded views are what make this a point-of-view demo");

        HudState state = new Looking().With(Living, Pov, [Player(Local, 0f, Red), Player(Other, 300f)], Empty, Eye);

        state.IdTarget.ShouldBe(Other);
        state.EyePosition.ShouldBe((0f, 0f, 64f));
        state.WeaponPickupTraceHit.ShouldNotBe(Other, "three hundred units is past TF_WEAPON_PICKUP_RANGE");
    }

    [Test]
    public void WithOver_APlayerWithinAHundredAndFiftyUnits_IsWhatThePickupTraceMeets()
    {
        HudState state = new Looking().With(Living, Pov, [Player(Local, 0f, Red), Player(Other, 100f)], Empty, Eye);

        state.WeaponPickupTraceHit.ShouldBe(Other, "EyePosition() + vecForward * TF_WEAPON_PICKUP_RANGE");
    }

    /// <summary>
    /// `IsLineOfSightClear` (basecombatcharacter_shared.cpp:719) is `MASK_VISIBLE`: solid, movable and opaque; glass, a grate, a player and what is
    /// opaque without being drawn are seen through (B1228). The wall is all behind x = 0.
    /// </summary>
    [TestCase(0x1, SurfaceProperties.None, false)]
    [TestCase(0x1, SurfaceProperties.NoDraw, false)]
    [TestCase(0x80, SurfaceProperties.None, false)]
    [TestCase(0x80, SurfaceProperties.NoDraw, true)]
    [TestCase(0x2, SurfaceProperties.None, true)]
    [TestCase(0x8, SurfaceProperties.None, true)]
    public void WithOver_TheLivingRecorder_SeesPastWhatIsNotOpaque(int contents, SurfaceProperties side, bool seen)
    {
        FreeCamera before = new() { Origin = (50f, 0f, 64f), Angles = (0f, 180f, 0f) };

        HudState state = new Looking().With(Living, Pov, [Player(Local, 50f, Red), Player(Other, 20f)], RoomTracesTests.Level(contents, side), before);

        System.Func<System.Numerics.Vector3, bool> sees = state.InSight.ShouldNotBeNull();
        sees(new System.Numerics.Vector3(-50f, 0f, 64f)).ShouldBe(seen);
        sees(new System.Numerics.Vector3(10f, 0f, 64f)).ShouldBeTrue("this side of it");

        // A Medic's sign asks `MASK_OPAQUE` (tf_hud_mediccallers.cpp:384, B1342), which what is opaque and not drawn stops too.
        System.Func<System.Numerics.Vector3, bool> open = state.NothingOpaqueTo.ShouldNotBeNull();
        open(new System.Numerics.Vector3(-6000f, 0f, 64f)).ShouldBe(contents is not (0x1 or 0x80));
        open(new System.Numerics.Vector3(10f, 0f, 64f)).ShouldBeTrue();

        // A damage number's is `MASK_SOLID_BRUSHONLY` (tf_hud_account.cpp:624, B1309): glass and a grate hide it, what is only opaque does not.
        System.Func<System.Numerics.Vector3, System.Numerics.Vector3, bool> clear = state.NoBrushBetween.ShouldNotBeNull();
        System.Numerics.Vector3 eye = new(50f, 0f, 64f);
        clear(new System.Numerics.Vector3(-6000f, 0f, 64f), eye).ShouldBe(contents == 0x80, "beyond the wall, which ends at -5000");
        clear(new System.Numerics.Vector3(-6000f, 0f, 64f), new System.Numerics.Vector3(-5500f, 0f, 64f)).ShouldBeTrue("the eye it is given, not the camera's");
        clear(new System.Numerics.Vector3(-50f, 0f, 64f), eye).ShouldBeTrue("in it: a trace that starts in a brush and leaves it has a fraction of 1");
        clear(new System.Numerics.Vector3(10f, 0f, 64f), eye).ShouldBeTrue();
    }

    /// <summary>The view that a Medic's sign is seen from is `MainViewOrigin()`, wherever it is, and a head is its attachment, posed or not (B1342).</summary>
    [Test]
    public void WithOver_TheLivingRecorder_FindsHeadsAndTracesFromTheView()
    {
        Looking looking = new();
        looking.Posed.Indices[(Other, "head")] = 4;
        looking.Posed.OnDemand[(Other, 4)] = Content.Assets.ParticleControlPoint.Unoriented(new System.Numerics.Vector3(1f, 2f, 3f));
        MapLevel wall = RoomTracesTests.Level(0x1, SurfaceProperties.None);
        FreeCamera eye = new() { Origin = (50f, 0f, 64f) }, beyond = new() { Origin = (-6000f, 0f, 64f) };

        HudState state = looking.With(Living with { View = beyond }, Pov, [Player(Local, 50f, Red), Player(Other, 20f)], wall, eye);

        state.HeadOf.ShouldNotBeNull()(Other).ShouldBe(new System.Numerics.Vector3(1f, 2f, 3f));
        state.HeadOf(Behind).ShouldBeNull();
        state.NothingOpaqueTo.ShouldNotBeNull()(new System.Numerics.Vector3(-6500f, 0f, 64f)).ShouldBeTrue("on the view's side of the wall, not the eye's");
    }

    [Test]
    public void WithOver_ADeadPlayerInTheWay_IsLookedThrough()
    {
        HudState state = new Looking().With(
            Living, Pov, [Player(Local, 0f, Red), Player(Other, 200f, lifeState: 2), Player(Behind, 400f)], Empty, Eye);

        state.IdTarget.ShouldBe(Behind);
    }

    [Test]
    public void WithOver_LookingTheOtherWay_HasNoTarget()
    {
        FreeCamera away = new() { Origin = (0f, 0f, 64f), Angles = (0f, 180f, 0f) };

        HudState state = new Looking().With(Living, Pov, [Player(Local, 0f, Red), Player(Other, 300f)], Empty, away);

        (state.IdTarget ?? 0).ShouldBe(0);
        state.EyePosition.ShouldBe((0f, 0f, 64f));
    }

    /// <summary>
    /// An observer whose camera is on nobody is told who stands in its line (`UpdateIDTarget`, c_tf_player.cpp:7058-7100, B1239); in the death and the
    /// chase camera, in first person and in the freeze camera nothing is traced.
    /// </summary>
    [TestCase(ObserverModes.Roaming, 0, Other)]
    [TestCase(ObserverModes.Fixed, 0, Other)]
    [TestCase(9, 0, Other)]
    [TestCase(ObserverModes.Roaming, Other, Other, Description = "the second trace, with MASK_SHOT, passes the watcher alone, and there is a player to ask it for")]
    [TestCase(ObserverModes.Roaming, Behind, Other)]
    [TestCase(ObserverModes.Chase, 0, Other)]
    [TestCase(ObserverModes.Chase, Other, null)]
    [TestCase(ObserverModes.DeathCam, Other, null)]
    [TestCase(ObserverModes.InEye, Other, null)]
    [TestCase(ObserverModes.FreezeCam, 0, null)]
    public void WithOver_AnObserversCamera_NamesWhoIsInItsLineWhereItFollowsNobody(int mode, int followed, int? named)
    {
        Looking looking = new();
        HudState watching = Living with { Alive = false, LocalIndex = 20, Team = 1, ObserverMode = mode, ObserverTarget = followed, View = Eye };

        HudState state = looking.With(watching, SourceTv, [Player(Other, 300f), Player(Behind, 400f)], Empty, null);

        state.IdTarget.ShouldBe(named);
        state.WeaponPickupTraceHit.ShouldBeNull("only the living pick up");
        looking.EyeAsked.ShouldBe(0, "the view is the camera's own");
    }

    /// <summary>The first trace passes whom the camera last followed (`GetObserverTarget()`, c_tf_player.cpp:7076-7079): alone in the line he is not named.</summary>
    [TestCase(Other, 0)]
    [TestCase(Behind, Other)]
    public void WithOver_AFreeCameraOnOnePlayer_NamesHimUnlessItLastFollowedHim(int followed, int named)
    {
        HudState watching = Living with { Alive = false, LocalIndex = 20, Team = 1, ObserverMode = ObserverModes.Roaming, ObserverTarget = followed, View = Eye };

        new Looking().With(watching, SourceTv, [Player(Other, 300f)], Empty, null).IdTarget.ShouldBe(named);
    }

    /// <summary>"don't show IDs if mp_fadetoblack is on", to the dead of a team (c_tf_player.cpp:7047-7052).</summary>
    [TestCase("1", SceneTeams.Red, null)]
    [TestCase("0", SceneTeams.Red, Other)]
    [TestCase("1", SceneTeams.Spectator, Other)]
    public void WithOver_ADeadObserverUnderFadeToBlack_IsToldNobody(string fade, int team, int? named)
    {
        HudState watching = Living with
        {
            Alive = false, LocalIndex = 20, Team = team, ObserverMode = ObserverModes.Roaming, View = Eye,
            ConVars = new HudConVars(name => name == "mp_fadetoblack" ? fade : null),
        };

        new Looking().With(watching, SourceTv, [Player(Other, 300f)], Empty, null).IdTarget.ShouldBe(named);
    }

    [Test]
    public void WithOver_WithNoSampleOfThisTickFromTheFrame_TracesTheRecordingsOwnPlayers()
    {
        DemoMoments recorded = Hosted.Build(SyntheticEffects.Demo(
            [
                new(Local, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
                new(Other, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(300f, 0f, 0f, Blue)),
            ],
            [],
            [],
            [],
            new SyntheticEffects.Effect(200, "CTETFBlood", new Dictionary<string, Core.Schema.PropertyValue>(System.StringComparer.Ordinal))));

        recorded.Run(Tick, playing: true);
        recorded.Players().Count.ShouldBe(2, "the control: both stand at this tick");

        // Not a point-of-view demo, so nothing is traced; the recorded players are reached only past that guard.
        new Looking().With(Living, recorded, null, Empty, Eye).IdTarget.ShouldBeNull();
        recorded.HasRecordedView.ShouldBeFalse();
    }

    [TestCase("dead", TestName = "WithOver_ADeadLocalPlayer_TracesNothingAndNeverAsksForTheEye")]
    [TestCase("none", TestName = "WithOver_WithNoLocalPlayer_TracesNothingAndNeverAsksForTheEye")]
    [TestCase("observer", TestName = "WithOver_AnObserver_TracesNothingAndNeverAsksForTheEye")]
    [TestCase("sourcetv", TestName = "WithOver_ADemoWithNoRecordedView_TracesNothingAndNeverAsksForTheEye")]
    [TestCase("nomap", TestName = "WithOver_WithNoMap_TracesNothingAndNeverAsksForTheEye")]
    public void WithOver_WhereTheTargetIdCannotDraw_ClearsTheTargetWithoutTracing(string refused)
    {
        Looking looking = new();
        HudState had = Living with { IdTarget = 9 };

        HudState state = refused switch
        {
            "dead" => had with { Alive = false },
            "none" => had with { HasLocalPlayer = false },
            "observer" => had with { ObserverMode = ObserverModes.InEye },
            _ => had,
        };

        HudState traced = looking.With(
            state,
            refused == "sourcetv" ? SourceTv : Pov,
            [Player(Local, 0f, Red), Player(Other, 300f)],
            refused == "nomap" ? null : Empty,
            Eye);

        traced.IdTarget.ShouldBeNull();
        traced.EyePosition.ShouldBeNull();
        looking.EyeAsked.ShouldBe(0, "the camera is asked for last, once everything cheaper allows a trace");
    }

    [Test]
    public void WithOver_WithNoFirstPersonCamera_ClearsTheTarget()
    {
        Looking looking = new();

        HudState state = looking.With(Living with { IdTarget = 9 }, Pov, [Player(Local, 0f, Red), Player(Other, 300f)], Empty, null);

        state.IdTarget.ShouldBeNull();
        state.EyePosition.ShouldBeNull();
        looking.EyeAsked.ShouldBe(1);
    }
}
