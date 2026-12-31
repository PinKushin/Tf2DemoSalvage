namespace Tf2DemoSalvage.Scene;

/// <summary>One corner of a detail sprite's quad, in world space.</summary>
/// <param name="X">Where it is, east-west.</param>
/// <param name="Y">Where it is, north-south.</param>
/// <param name="Z">Where it is, vertically.</param>
/// <param name="U">Texture coordinate across the shared sprite sheet.</param>
/// <param name="V">Texture coordinate down it.</param>
/// <param name="Red">The colour <c>vrad</c> baked for the sprite, 0 to 1.</param>
/// <param name="Green">The colour <c>vrad</c> baked for the sprite, 0 to 1.</param>
/// <param name="Blue">The colour <c>vrad</c> baked for the sprite, 0 to 1.</param>
/// <param name="Alpha">
/// The distance fade, 0 to 1 — <c>CDetailModel::SetAlpha</c>, computed per view by
/// <see cref="DetailFade"/>. It is a whole-sprite value rather than a per-corner one, so all four
/// corners of a quad carry the same number.
/// </param>
/// <param name="NextU">
/// The same coordinate in the frame this one is animating TOWARD, across.
/// </param>
/// <param name="NextV">The same, down.</param>
/// <param name="Blend">
/// How far between the two frames, 0 to 1 — <c>0</c> means "show <paramref name="U"/> alone", which
/// is what a detail sprite passes.
/// </param>
/// <param name="SecondU">The second sequence's frame, for a `$dualsequence` card alone.</param>
/// <param name="SecondV">The second sequence's frame.</param>
/// <param name="SecondNextU">The frame its second sequence is going toward.</param>
/// <param name="SecondNextV">The frame its second sequence is going toward.</param>
/// <remarks>
/// **Its own vertex type, rather than the world's, because the world's has nowhere to put alpha.**
/// <see cref="WorldVertex"/>'s `Alpha` is the two-texture blend a `WorldVertexTransition`
/// displacement uses, not opacity — overloading it would give one field two meanings and a
/// displacement's blend would fade the grass.
///
/// **This is also what the engine has.** Detail sprites are drawn by `CDetailObjectSystem` through
/// one material of its own with its own mesh, not through the world's surface path.
///
/// **Two texture coordinate sets and a blend, because that is Valve's OWN vertex format for a
/// sprite card.** `spritecard.cpp:271` lists them: texcoord `0` is "sheet bounding uvs, frame0",
/// texcoord `1` is "frame 1", and texcoord `2` carries "frame blend, rot, radius". The pixel shader
/// samples both and mixes them — `blended_rgb = lerp( baseTex0, baseTex1, i.blendfactor0.x )`
/// (`spritecard_ps2x.fxc:77`) — and `BLENDFRAMES` defaults to ON (`spritecard.cpp:143`), so a
/// particle drawn from one frame is a divergence rather than a simplification (B373).
///
/// **A detail sprite passes <c>Blend</c> of zero and the same coordinates twice**, which makes the
/// lerp an identity and leaves that pass drawing exactly what it drew before. That is deliberate:
/// one sprite pipeline serves both, and two that must agree about blending is the defect shape this
/// project has already met.
///
/// **A `$dualsequence` card has two more** (B984): `spritecard.cpp`'s texcoords 5 and 6, the second sequence's two frames. Its
/// <c>Blend</c> is <see cref="Dual"/> past the first sequence's, which is how the pixel shader tells one, all four corners alike.
/// </remarks>
public readonly record struct DetailSpriteVertex(
    float X, float Y, float Z, float U, float V,
    float Red, float Green, float Blue, float Alpha,
    float NextU, float NextV, float Blend,
    float SecondU = 0f, float SecondV = 0f, float SecondNextU = 0f, float SecondNextV = 0f)
{
    /// <summary>
    /// The middle of a card that lies in the view's plane, whose depth all four corners have: `spritecard_vsxx.fxc`'s `ORIENTATION == 0` moves them in
    /// view space, where their z is one number, so of two such cards at one place the later passes the test everywhere (B1346). Zero for any other corner,
    /// which has its own.
    /// </summary>
    public System.Numerics.Vector3 Middle { get; init; }

    /// <summary>What a `$dualsequence` card's blend has added to it.</summary>
    public const float Dual = 2f;

    /// <summary>
    /// What a <c>SpriteCard</c> rope's blend has added to it, itself 0 (`splinecard_vsxx.fxc:61`): its vertex shader hands the pixel shader no place on the
    /// screen, `o.vScreenPos = float4(0,0,0,0)` (`:62`), so it does not fade by its own depth (B1081).
    /// </summary>
    public const float Spline = 4f;
}
