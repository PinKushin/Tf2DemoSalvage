using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Every field of a pose survives being rebuilt, including fields nobody has added yet.
/// </summary>
/// <remarks>
/// **Three defects in one session had one shape.** <c>ScenePropTrack.At</c> constructs a new
/// <c>ScenePose</c> field by field when asked for a moment between keyframes, and <c>Body</c> was
/// missing from that list, then <c>Skin</c> was; <c>ScenePlayer</c> was built positionally and
/// <c>Yaw</c> fell off the end. Every one drew something plausible: capture points showed the "?"
/// sign, team colours drew neutral, and players faced due east.
///
/// **The failure is silent by construction.** A forgotten field takes the record's default, and
/// every default here is also a legitimate value — zero IS a body number, zero IS a yaw, family
/// zero IS a skin. Nothing can report the omission, and none of it fails a test that checks the
/// fields someone remembered to check.
///
/// **A hand-written comparison does not close it, and that is why this uses reflection.** The test
/// that caught <c>Skin</c> compares the result against an object built in the test — so a field
/// added tomorrow defaults on BOTH sides, matches, and passes. This one discovers the properties
/// instead, sets every one to a value that is not its default, and asserts none of them came back
/// as one. A field added later is covered the moment it exists, with nobody remembering to add it
/// here.
/// </remarks>
public sealed class PoseCompletenessTests
{
    [Test]
    public void Interpolate_EveryFieldOfAPose_Survives()
    {
        // Both keyframes carry identical values except the position, so anything the rebuild keeps
        // must come back exactly — there is nothing to interpolate towards except itself.
        ScenePose filled = Distinctive();

        ScenePropTrack track = new(entityIndex: 3, "models/props/anything.mdl");

        track.Add(0, filled with { X = 0f });
        track.Add(10, filled with { X = 100f });

        // **Between keyframes, which is the only condition where the defect exists.** On a keyframe
        // the stored pose is returned whole and every field is right by construction.
        // Sampled a full interpolation delay past the midpoint, because a client draws cl_interp
        // behind the present and cannot be pulled toward an update that has not arrived yet.
        ScenePose between = track.At(12d)!.Value;

        between.X.ShouldBeGreaterThan(0f, "the sample must be BETWEEN the keyframes, not on one");
        between.X.ShouldBeLessThan(100f);

        List<string> lost = [];

        foreach (PropertyInfo property in Readable<ScenePose>())
        {
            // **Three fields legitimately do not survive, and each says why.** Position is what
            // interpolation is FOR. The two movement parameters are derived from where the entity
            // was a tenth of a second ago, so they are a property of the track rather than of a
            // stored moment — PropsAt fills them in after interpolating, and a keyframe carrying
            // them would be wrong at every tick between two.
            //
            // **The eye angles are interpolated, not carried** (B749): a player's pose holds `m_angEyeAngles` in its
            // angles too (`RecordProp`), so the rebuild gives them the angles it slerped — this fixture's eyes and
            // angles differ, as a player's never do. `EyeAnglesInterpolationConformanceTests` pins them, null included.
            //
            // This exclusion list is the dangerous part of the test and is kept short, each entry
            // argued. Anything added here without a reason turns the guard back into the silence it
            // exists to break.
            if (property.Name is nameof(ScenePose.X)
                or nameof(ScenePose.MoveX)
                or nameof(ScenePose.MoveY)
                or nameof(ScenePose.Speed)
                or nameof(ScenePose.EyePitch)
                or nameof(ScenePose.EyeYaw))
            {
                continue;
            }

            object? expected = property.GetValue(filled);
            object? actual = property.GetValue(between);

            if (!Equals(expected, actual))
            {
                lost.Add($"{property.Name}: expected {expected}, got {actual}");
            }
        }

        lost.ShouldBeEmpty(
            "ScenePropTrack.At rebuilds the pose field by field, and these did not survive it — " +
            "which is silent in production because every default here is also a legitimate value. " +
            string.Join("; ", lost));
    }

    [Test]
    public void Fixture_EveryFieldOfAPose_HasADistinctiveValue()
    {
        // **The control, and it is what makes the test above mean anything.** If Distinctive left a
        // property at its default, the assertion for that property would compare a default against
        // a default and pass however badly the code lost it. This fails the moment someone adds a
        // field to ScenePose without teaching Distinctive to fill it, which is the only maintenance
        // this pair needs.
        ScenePose filled = Distinctive();
        ScenePose empty = new();

        List<string> untouched =
        [
            .. Readable<ScenePose>()
                .Where(property => Equals(property.GetValue(filled), property.GetValue(empty)))
                .Select(property => property.Name),
        ];

        untouched.ShouldBeEmpty(
            "these fields are left at their default by Distinctive(), so the completeness test " +
            "above cannot tell whether the code keeps them: " + string.Join(", ", untouched));
    }

    /// <remarks>
    /// **The other half of the exclusion above, moved to the path that actually computes them**
    /// (B258). `Speed`, `move_x` and `move_y` come from
    /// `CBasePlayerAnimState::ComputePoseParam_MoveYaw`, which the engine runs for players and for
    /// nothing else — so `PropsAt` no longer derives them, and the test that asserted it did has
    /// become the pair below: the player path fills them, and the prop path leaves them alone.
    ///
    /// The prop half is not a formality. It is the assertion that would fail if somebody restored
    /// `Moving()` to `PropsAt` for a plausible-looking reason, and it is cheap to state.
    /// </remarks>
    [Test]
    public void PoseCompleteness_TheDerivedFields_AreFilledInByPlayersAt()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/player/scout.mdl");

        track.Add(0, new ScenePose { X = 0f, Y = 0f, Z = 0f, Yaw = 0f });
        track.Add(7, new ScenePose { X = 200f, Y = 0f, Z = 0f, Yaw = 0f });

        DemoTimeline timeline = DemoTimeline.ForPlayerTracks(
            [track],
            [new ScenePlayer(
                EntityIndex: 3, X: 0f, Y: 0f, Z: 0f, Team: 2, Health: 100, PlayerClass: 1)]);

        List<ScenePlayer> players = [];
        timeline.PlayersAt(13d, players);

        ScenePlayer sampled = players.Single();

        sampled.Speed.ShouldBeGreaterThan(
            0f, "a player that is moving must report a speed to choose an animation");

        // Running straight forward is move_x = 1 in the body's own frame, which is the far end of
        // the grid rather than its middle.
        sampled.MoveX.ShouldBeGreaterThan(0.5f, "running forward should drive move_x towards 1");
    }

    /// <remarks>
    /// **A prop is not a player and the engine derives none of this for one.** `PropsAt` computed
    /// `Speed`, `move_x` and `move_y` for every crate on the map — three timeline lookups each, per
    /// frame — and never for a player, since player tracks are not in the prop list at all.
    /// Measured on `tf2-2026-pub-pov-clean`: zero of 79 prop groups are `CTFPlayer`.
    /// </remarks>
    [Test]
    public void PoseCompleteness_TheDerivedFields_AreLeftAloneByPropsAt()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props/crate.mdl");

        track.Add(0, new ScenePose { X = 0f, Y = 0f, Z = 0f, Yaw = 0f });
        track.Add(7, new ScenePose { X = 200f, Y = 0f, Z = 0f, Yaw = 0f });

        DemoTimeline timeline = DemoTimeline.ForTracks([track]);

        List<SceneProp> props = [];
        timeline.PropsAt(13d, props);

        ScenePose pose = props.Single().Pose;

        pose.Speed.ShouldBeNull("a prop has no animation state to derive a speed for");
        pose.MoveX.ShouldBe(0f);
        pose.MoveY.ShouldBe(0f);
    }


    /// <summary>A pose whose every field differs from the default for its type.</summary>
    /// <remarks>
    /// Written by hand rather than generated, because the VALUES have to be legal: a sequence of
    /// −1 means "does not animate" and a scale of 0 collapses the model, so a generator filling
    /// everything with 1 would test a pose the code is entitled to treat specially.
    /// </remarks>
    private static ScenePose Distinctive() => new()
    {
        X = 12f,
        Y = 34f,
        Z = 56f,
        Pitch = 11f,
        Yaw = -139f,
        Roll = 7f,
        Scale = 2.5f,

        // **The three per-BONE scales, distinct from each other and from the model scale above**
        // (B312). All four are floats defaulting to 1, so equal values would let a carry into the
        // wrong one pass.
        HeadScale = 1.5f,
        TorsoScale = 0.5f,
        HandScale = 3f,

        // False is the default and every living player's answer (B746).
        Decapitated = true,
        HeadSmashClass = 5,

        // Null is every drawn entity's; a bullet's trace poses a player with the host's.
        HostBones = new PlayerBoneState([], 0.5f),
        Sequence = 5,
        Cycle = 0.25f,

        // Not zero, which is the default meaning "measure the cycle from demo time". A viewmodel
        // restarts its animation on `m_nAnimationParity` and measures from here instead, so a
        // default here would compare a default against a default and never notice the field.
        AnimationStartSeconds = 8.75d,

        // Not `int.MinValue`, the default meaning "from the recording's start" (B880 review 15, item 4).
        AnimationJoinTick = 4321,

        // True, since false is the default (B880 review 3).
        NoInterpolationFrame = true,

        // `AC_STATE_SPINNING`, chosen because zero is `AC_STATE_IDLE` and would be
        // indistinguishable from the field never being carried (B347).
        MinigunState = 3,

        // Three distinct values (B348): a chamber mid-rotation from tube 2 toward tube 4, started
        // at a time that is neither. One repeated number could not tell a carried field from one
        // carried into its neighbour.
        Chamber = (2, 4, 7.5d),
        Speed = 320f,
        MoveX = 0.5f,
        MoveY = -0.5f,
        Body = 3,
        Skin = 1,

        // **All three away from their defaults, and each default is a legitimate value** — 255 is
        // opaque, 0 is `kRenderFxNone` and 0 is `kRenderNormal` — so a rebuild that dropped any of
        // them would look correct on every ordinary entity and wrong only on the ones that fade.
        // That is the exact shape this file exists for, and the shape `ScenePropTrack`'s own comment
        // warns about beside `Body`.
        //
        // `kRenderFxFlickerSlow` and `kRenderNone` rather than arbitrary numbers: both occur in real
        // matches (76 and 118 entities respectively), so the fixture is a state the code will meet.
        RenderAlpha = 128,
        RenderFx = 12,
        RenderMode = 10,
        NoShadow = true,
        NoReceiveShadow = true,

        // The color's three bytes, all different and none 255 — white is the default and exactly
        // what a rebuild that dropped the field would hand back (B391).
        RenderColor = (17, 34, 51),
        FadeMinimumDistance = 826f,
        FadeMaximumDistance = 900f,
        FadeScale = 0.83f,

        // An areaportal window's three, which travel together or not at all (B358). Distinctive
        // rather than harvest's real 1200/1500/0, so a value copied from the wrong field is visible.
        PortalWindow = (827f, 901f, 0.37f),

        // **Non-empty, because empty is the default AND the answer for every player** — so a
        // rebuild that dropped this would look correct on the entities this project draws most and
        // wrong only on buildings. Two values rather than one, so a rebuild that kept the array but
        // truncated it is distinguishable from one that kept it whole.
        PoseParameters = [0.25f, 0.75f],

        // Non-zero, because zero is both the default and a legal counter value — an entity that
        // has never replayed an animation sits at it, so a rebuild that dropped this would look
        // right on everything except the taunt it exists for.
        ResetEventsParity = 3,

        // Non-zero and unlike the events parity, for the same reason (B878).
        NewSequenceParity = 6,

        // Not 1, which is the default and would make the completeness assertion compare a default
        // against a default. This pair caught PlaybackRate the moment it was added, which is the
        // entire point of the control.
        PlaybackRate = 1.75f,

        // Null is the default and the answer for every server-animated prop (B876 review 3, item 8(b)).
        PlayedSeconds = 0.6875d,
        PlayedAtSeconds = 2.5d,
        ClockStart = ClientClockStart.FrameReset,
        ClockStartSeconds = 1.75d,
        FlipPrior = (7, 0.375f),

        // Not 0, the default and the "no time ever sent" answer a stepped flip frame would span back from (B876).
        FlipAnimTimeSeconds = 1.625d,
        Hidden = true,
        OutOfPvs = true,
        Effects = 0x31,

        // A reload in the slot it belongs to. Null is the default, and a pose that lost its
        // gestures in a rebuild would look identical to a player who is holding none — which is
        // most players most of the time, so nothing else would notice (B282).
        Gestures =
        [
            new SceneGesture(
                GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, 13.6d),
        ],

        // A sentry's aim layer, which is the other source of layers and the one a player never
        // has (B285). Empty is the default, and an entity whose layers were dropped in a rebuild
        // looks exactly like one that sends none — which is most of them.
        Layers = [new SceneAnimationLayer(Order: 1, Sequence: 7, Cycle: 0.25f, Weight: 0.5f, Element: 0, PrevCycle: 0.125f)],

        // The same layer as the overlay element it is (B876): what the track's layer histories latch.
        LayerElements = [new SceneAnimationLayer(Order: 1, Sequence: 7, Cycle: 0.25f, Weight: 0.5f, Element: 0, PrevCycle: 0.125f)],

        // Four inputs, none of them the 0 or 1 an endpoint would produce anyway, so a rebuild that
        // dropped them reads as a bone at rest rather than as a bone bent to its limit (B288).
        BoneControllers = [0.25f, 0.5f, 0.75f, 0.125f],

        // **`WEAPON_IS_ACTIVE`, and neither of the two values it must be told apart from is safe
        // here.** Null means "not a weapon" and 0 is `WEAPON_NOT_CARRIED`, so a rebuild that
        // dropped this would read as a wearable or as a weapon on the floor — and both of those
        // DRAW, which is why losing it was invisible for as long as it was (B244). Two is the one
        // value whose loss changes what appears on screen.
        WeaponState = 2,

        // **Every value away from `SceneSprite.Default`'s, because each of those is legitimate**
        // (B378). A scale of 1 and a brightness of 255 are what `CSprite`'s own constructor leaves,
        // so a rebuild that dropped this record and re-made a default one would be indistinguishable
        // from a sprite that said nothing — which is the exact failure this file exists to catch.
        // The numbers are granary's own, from `CSprite`'s instance baseline.
        Sprite = new SceneSprite(
            Scale: 0.25f,
            Brightness: 120,
            Frame: 3f,
            Framerate: 10.078f,
            GlowProxySize: 4f,
            HdrColourScale: 2f,
            ScaleIsWorldSpace: true),

        // Non-null, because null is "not a beam" — a rebuild that dropped it would turn a spotlight back into
        // nothing at every tick between two updates (B474).
        Beam = new SceneBeam(
            Type: 0, Flags: 0x280, EntityCount: 0, Ends: [], HaloIndex: 12, HaloScale: 60f, Width: 100f,
            EndWidth: 30f, FadeLength: 190f, Amplitude: 0f, StartFrame: 0f, Speed: 0f, FrameRate: 0f,
            HdrColourScale: 1f, Frame: 0f, EndPosition: (32f, -1f, -197f), MinDxLevel: 0),

        // Non-null for the same reason: null is "not a trail" (B475).
        SpriteTrail = new SceneSpriteTrail(
            LifeTime: 0.4f, StartWidth: 9f, EndWidth: -1f, StartWidthVariance: 0f, TextureRes: 0.01f,
            MinFadeLength: 0f, SkyboxOrigin: (0f, 0f, 0f), SkyboxScale: 1f, AttachedTo: 1234, Attachment: 0),

        // And null is "not a rope" (B477). Viaduct's cable, as `entity-census` reads it.
        Rope = new SceneRope(
            StartPoint: 4321, StartAttachment: 0, EndPoint: 4322, EndAttachment: 0, Slack: 120, Length: 300,
            LockedPoints: 3, Flags: 104, Segments: 10, ConstrainBetweenEndpoints: false, Subdiv: 2, TextureScale: 1f,
            Width: 2f, ScrollSpeed: 0f),

        // Non-null and non-zero, because null is the "nothing said" case and zero would mean
        // airborne — neither is distinctive enough for this test to measure the field being lost.
        Flags = PlayerActivityState.OnGround | PlayerActivityState.Ducking,

        // Standing on the world, entity 0, since null is "no ground entity" (B768).
        GroundEntity = 0,

        // Not PRIMARY, which is the value the lookup falls back to when this is lost — so a pose
        // that dropped it would still animate plausibly and this test would not notice.
        Slot = "SECONDARY",

        // HandleJumping's answer, and not null — a pose that dropped it would draw a rocket jump as a run.
        JumpActivity = PlayerActivity.Airwalk,

        // Non-zero, so a pose that dropped it would restart no cycle (B876 part 2).
        MainRestarts = 3,

        // Neither at its default, so a pose that dropped either draws the winner's ordinary body (B437).
        ActivityOverride = PlayerActivityOverride.LoserState,
        CompetitiveWinnerClass = 8,

        // Non-null, so a pose that dropped it draws the item's stock reload (B437).
        ItemActivities = new Dictionary<string, string> { ["ACT_MP_RELOAD_STAND_PRIMARY"] = "ACT_MP_RELOAD_STAND_PRIMARY3" },

        // Non-default, so a pose that dropped it draws a humiliated, aiming player standing like anyone (B437).
        Posture = new TfPosture(IsLoser: true, IsAiming: true),

        // Non-zero, so a dropped value reads as looking level rather than as the default.
        EyePitch = 21f,

        // Different from Yaw, because the feet and the eyes are different angles the moment a
        // player turns on the spot — equal values would hide a rebuild that confused them.
        EyeYaw = -95f,
        AimYaw = 44f,

        // Waist deep, so a dropped value reads as dry land.
        WaterLevel = 2,

        // False, the opposite of the default, so a dropped value reads as an anim state that writes (B876).
        AnimStateWritesPose = false,

        // False and non-empty, so a dropped value reads as a live anim state writing no weapon parameter (B876).
        AnimStateUpdates = false,
        WeaponPoseParameters = [("r_hand_grip", 14f)],
    };

    /// <summary>Every property of a type that a test can read.</summary>
    private static IEnumerable<PropertyInfo> Readable<T>() =>
        typeof(T)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanRead && property.GetIndexParameters().Length == 0);
}
