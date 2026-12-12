namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The atmosphere at one moment, as the demo recorded it.</summary>
/// <param name="Start">Distance at which fog begins, in world units.</param>
/// <param name="End">Distance at which it reaches full strength.</param>
/// <param name="Red">Fog colour, 0 to 1.</param>
/// <param name="Green">Fog colour, 0 to 1.</param>
/// <param name="Blue">Fog colour, 0 to 1.</param>
/// <param name="MaxDensity">
/// The most fog any distance may reach, 0 to 1. **One means no cap**, which is also what an absent
/// value means — a controller that does not send it is not asking for clear air.
/// </param>
/// <param name="Radial">
/// <c>m_fog.radial</c>: fog by straight-line distance from the eye rather than by projected depth
/// (<c>CalcRadialFog_NonFixedFunction</c>, common_fxc.h:334). Modern TF2's server forces it on for
/// official maps (<c>CFogSystem::LevelInitPostEntity</c>, fogcontroller.cpp:375), and the demo
/// carries whatever the server sent.
/// </param>
/// <remarks>
/// **Fog is the first thing this project draws whose inputs come from the DEMO rather than from the
/// map.** <c>CFogController</c> networks these per tick (<c>fogcontroller.cpp:78</c>), so fog that
/// changes as a round's triggers fire is recorded and replayable — and a viewer that read the map's
/// entity lump instead would show the starting atmosphere for the whole match.
///
/// Measured on the committed corpus: 3 of 10 demos carry the class at all, the 2009 badlands POV and
/// both 2011 koth_viaduct recordings. A demo without one draws no fog rather than a default, which
/// is the honest reading — the alternative invents weather.
///
/// **The timeline's record takes the current values only**; the host's (<see cref="PlayerFog"/>) runs the
/// handle-change transition, the <c>lerptime</c> lerp and the <c>blend</c> mix as the client does, and the
/// camera draws the host's where it has landed (finding 118).
/// </remarks>
public readonly record struct SceneFog(
    float Start,
    float End,
    float Red,
    float Green,
    float Blue,
    float MaxDensity,
    bool Radial = false);
