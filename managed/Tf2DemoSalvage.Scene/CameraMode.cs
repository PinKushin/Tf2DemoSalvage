namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Which camera the viewport is drawn through.
/// </summary>
/// <remarks>
/// **This was a boolean, and a boolean cannot hold three answers.** The viewer had a map view and a
/// free camera with a <c>_freeLook</c> flag between them; a first-person view is a third, so the
/// flag becomes a mode. Written as an enum rather than two booleans because two booleans have four
/// states and one of them is nonsense — and it is exactly the nonsense state a keyboard shortcut
/// reaches when two toggles are pressed in the wrong order.
/// </remarks>
public enum CameraMode
{
    /// <summary>Flying anywhere, looking anywhere. The view a demo is normally watched from.</summary>
    /// <remarks>
    /// **There used to be a third member, `Map`, and removing it is D49.** The requirement was "a
    /// top down map view"; an orthographic projection was one reading of it and a perspective
    /// camera placed high and pointed down is the other. The second needs no mode of its own — it
    /// is a *placement* of this camera, computed by `OverheadPlacement` — so what was a mode is now
    /// a starting position that the camera flies away from.
    ///
    /// First rather than merely default, for the reason `Map` was: this is the view that works on
    /// every demo, including the ones with no recorded camera and no players worth following.
    /// </remarks>
    Free,

    /// <summary>
    /// Through a player's eyes — the recorder's on a point-of-view demo, a chosen player's
    /// otherwise.
    /// </summary>
    /// <remarks>
    /// **One mode covering two mechanisms, because that is what it is to the person watching.**
    /// A point-of-view demo carries the camera the client computed, in <c>democmdinfo_t</c>, and it
    /// already accounts for death, spectating and every observer mode. A SourceTV demo carries no
    /// camera at all, so the view is built from the spectated player's own position and eye angles
    /// — which is what the engine does when you spectate in game.
    /// </remarks>
    FirstPerson,

    /// <summary>Behind and slightly above a player, looking the way they look — the chase camera.</summary>
    /// <remarks>
    /// **Valve's <c>OBS_MODE_CHASE</c>, and it is not a convenience mode.** It is where the engine
    /// GOES when first person is unavailable: <c>C_HLTVCamera::CalcInEyeCamView</c>
    /// (<c>hltvcamera.cpp:307</c>) hands straight to <c>CalcChaseCamView</c> for a dead target,
    /// under the comment "if dead, show from 3rd person". A viewer without this mode has nowhere to
    /// put the camera when that happens, which is why this project ended up emptying a dead player's
    /// hands while leaving the camera in his skull — see D116.
    ///
    /// **It also decides the viewmodel, and that is the same rule rather than a second one.**
    /// <c>CViewRender::ShouldDrawViewModel</c> (<c>viewrender.cpp:974</c>) refuses whenever
    /// <c>C_BasePlayer::ShouldDrawLocalPlayer()</c> is true, which is exactly "the view is third
    /// person". So no viewmodel here, and the followed player IS drawn — the two consequences are
    /// one condition.
    ///
    /// The placement is <see cref="ChaseCamera"/>: ninety-six units back along the target's yaw,
    /// over their eyes, or over their ragdoll and pitched down fifteen degrees when they are dead.
    /// </remarks>
    ThirdPerson,

    /// <summary>Where the last view was, turning to look at the living target: <c>OBS_MODE_FIXED</c>, `spec_mode 3` (B1108, <see cref="HeldCamera"/>).</summary>
    Fixed,

    /// <summary>
    /// A mode TF2 stores and has no view for, any number but 3, 4, 5 and 7: <c>C_HLTVCamera::CalcView</c> writes nothing (`hltvcamera.cpp:531-545`), so the
    /// last view stays (B1108).
    /// </summary>
    Kept,
}
