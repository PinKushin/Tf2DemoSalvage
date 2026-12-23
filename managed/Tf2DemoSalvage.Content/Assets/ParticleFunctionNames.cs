using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>The name a <c>functionName</c> is found by: old ones renamed, and case ignored (B971).</summary>
/// <remarks>
/// `CParticleSystemDefinition::ParseOperators` (`particles.obj`): the name is looked for in the first column of
/// `s_RemapOperatorNameTable` by `V_stricmp` and replaced by the second, then matched to a registered operator by `V_stricmp`.
/// 162 shipped initializers differ from the registered name by case alone, and some two hundred functions carry an old name.
/// </remarks>
internal static class ParticleFunctionNames
{
    /// <summary>The registered name for one a file states, or the file's own where it is none this knows.</summary>
    /// <param name="stated">The file's <c>functionName</c>.</param>
    /// <returns>The name every reader compares with.</returns>
    public static string Registered(string stated) => Names.GetValueOrDefault(stated, stated);

    private static Dictionary<string, string> Build()
    {
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in Unrenamed)
        {
            names[name] = name;
        }

        foreach ((string old, string now) in Remapped)
        {
            names[old] = now;
            names[now] = now;
        }

        return names;
    }

    /// <summary>The registered names this project compares with that no old name maps to.</summary>
    private static readonly string[] Unrenamed =
    [
        ParticleConstraints.Distance, ParticleConstraints.Plane, "Constrain distance to path between two control points", "Lifetime From Sequence", "Move Particles Between 2 Control Points",
        "Remap Initial Scalar", "emit_continuously", "emit_instantaneously", "render_animated_sprites", "render_sprite_trail", "render_rope",
        "Lifespan Minimum Velocity Decay", "Cull when crossing plane", "Cull relative to model", "Remap CP Speed to CP",
        "random force", "Pull towards control point", "twist around axis", "Movement Rotate Particle Around Axis",
        "Rotation Orient Relative to CP",
        "Set Control Point Positions", "Set Control Point To Particles' Center", "Set Control Point To Player",
        "Set child control points from particle positions", ParticleConstraints.Collision, ParticleFollows.Follow,
        ParticleRemaps.DistanceToTint, ParticleRemaps.Facing, ParticleRemaps.InitialDistance, ParticleRemaps.PointToScalar,
        ParticleRemaps.PointToTint, ParticleRemaps.ScalarToVector, "Lifetime From Control Point Life Time",
        "Random position within a curved cylinder", "emit noise", "render_screen_velocity_rotate",
    ];

    /// <summary>`s_RemapOperatorNameTable`, its 54 pairs in order.</summary>
    private static readonly (string Old, string Now)[] Remapped =
    [
        ("alpha_fade", "Alpha Fade and Decay"),
        ("alpha_fade_in_random", "Alpha Fade In Random"),
        ("alpha_fade_out_random", "Alpha Fade Out Random"),
        ("basic_movement", "Movement Basic"),
        ("color_fade", "Color Fade"),
        ("controlpoint_light", "Color Light From Control Point"),
        ("Dampen Movement Relative to Control Point", "Movement Dampen Relative to Control Point"),
        ("Distance Between Control Points Scale", "Remap Distance Between Two Control Points to Scalar"),
        ("Distance to Control Points Scale", "Remap Distance to Control Point to Scalar"),
        ("lifespan_decay", "Lifespan Decay"),
        ("lock to bone", "Movement Lock to Bone"),
        ("postion_lock_to_controlpoint", "Movement Lock to Control Point"),
        ("maintain position along path", "Movement Maintain Position Along Path"),
        ("lock to saved position along path", "Movement Lock to Saved Position Along Path"),
        ("Match Particle Velocities", "Movement Match Particle Velocities"),
        ("Max Velocity", "Movement Max Velocity"),
        ("noise", "Noise Scalar"),
        ("vector noise", "Noise Vector"),
        ("oscillate_scalar", "Oscillate Scalar"),
        ("oscillate_vector", "Oscillate Vector"),
        ("Orient Rotation to 2D Direction", "Rotation Orient to 2D Direction"),
        ("radius_scale", "Radius Scale"),
        ("Random Cull", "Cull Random"),
        ("remap_scalar", "Remap Scalar"),
        ("rotation_movement", "Rotation Basic"),
        ("rotation_spin", "Rotation Spin Roll"),
        ("rotation_spin yaw", "Rotation Spin Yaw"),
        ("alpha_random", "Alpha Random"),
        ("color_random", "Color Random"),
        ("create from parent particles", "Position From Parent Particles"),
        ("Create In Hierarchy", "Position In CP Hierarchy"),
        ("random position along path", "Position Along Path Random"),
        ("random position on model", "Position on Model Random"),
        ("sequential position along path", "Position Along Path Sequential"),
        ("position_offset_random", "Position Modify Offset Random"),
        ("position_warp_random", "Position Modify Warp Random"),
        ("position_within_box", "Position Within Box Random"),
        ("position_within_sphere", "Position Within Sphere Random"),
        ("Inherit Velocity", "Velocity Inherit from Control Point"),
        ("Initial Repulsion Velocity", "Velocity Repulse from World"),
        ("Initial Velocity Noise", "Velocity Noise"),
        ("Initial Scalar Noise", "Remap Noise to Scalar"),
        ("Lifespan from distance to world", "Lifetime from Time to Impact"),
        ("Pre-Age Noise", "Lifetime Pre-Age Noise"),
        ("lifetime_random", "Lifetime Random"),
        ("radius_random", "Radius Random"),
        ("random yaw", "Rotation Yaw Random"),
        ("Randomly Flip Yaw", "Rotation Yaw Flip Random"),
        ("rotation_random", "Rotation Random"),
        ("rotation_speed_random", "Rotation Speed Random"),
        ("sequence_random", "Sequence Random"),
        ("second_sequence_random", "Sequence Two Random"),
        ("trail_length_random", "Trail Length Random"),
        ("velocity_random", "Velocity Random"),
    ];

    /// <summary>Every name to its registered one; below the arrays it is built from, whose initializers must run first.</summary>
    private static readonly Dictionary<string, string> Names = Build();
}
