using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Which of a system's initializers run on a new particle, and in what order (B1072).</summary>
/// <remarks>
/// `CParticleCollection::InitializeNewParticles` and `SimulateFirstFrame` (`particles.obj` of the SDK's x64 library), read in the decompiler:
/// <code>
/// left = ( m_nPerParticleInitializedAttributeMask | m_nPerParticleUpdatedAttributeMask ) &amp; ~what the emitter wrote
/// each in order:  if ( left &amp; GetWrittenAttributes() ) and not InitMultipleOverride():  run it;  left &amp;= ~GetWrittenAttributes()
/// each in order:  if InitMultipleOverride():                                             run it;  left &amp;= ~GetWrittenAttributes()
/// </code>
/// So of two that write one attribute the first alone runs, unless the second is made to change what is there, and those come last
/// (<see cref="Modifiers"/>): an offset, a velocity, a warp, an age, a rotation's speed, every remap but the noise's.
/// </remarks>
internal static class ParticleInitializers
{
    private const int Noise = 1 << 31, Placed = 0x5;

    /// <summary>`GetWrittenAttributes` of each initializer with no `InitMultipleOverride` (`builtin_initializers.obj`).</summary>
    private static readonly Dictionary<string, int> Written = new(System.StringComparer.Ordinal)
    {
        ["Position Along Path Random"] = Placed,
        ["Position In CP Hierarchy"] = Placed,
        ["Position Within Box Random"] = Placed,
        ["Position Within Sphere Random"] = Placed,
        ["Random position within a curved cylinder"] = Placed,
        ["Position From Parent Particles"] = 0x7,
        ["Move Particles Between 2 Control Points"] = 0x7,
        [SequentialPath.Named] = 0x8005,
        [PositionOnModel.Named] = 0xc005,
        ["Lifetime Random"] = 0x2,
        ["Radius Random"] = 0x8,
        ["Rotation Random"] = 0x10,
        ["Color Random"] = 0x40,
        ["Alpha Random"] = 0x80,
        ["Sequence Random"] = 0x200,
        ["Trail Length Random"] = 0x400,
        ["Rotation Yaw Random"] = 0x1000,
        ["Sequence Two Random"] = 0x2000,
        [ParticleFollows.AssignTarget] = 0x200000,
        ["Remap Noise to Scalar"] = Noise,
    };

    /// <summary>Those whose `InitMultipleOverride` answers true: each changes what is there, `Lifetime From Sequence` and its like too.</summary>
    private static readonly HashSet<string> Modifiers = new(System.StringComparer.Ordinal)
    {
        "Position Modify Offset Random", "Position Modify Warp Random", "Velocity Random", "Velocity Noise", "Velocity Inherit from Control Point",
        "Velocity Repulse from World", "Lifetime Pre-Age Noise", "Lifetime From Sequence", "Lifetime From Control Point Life Time",
        "Lifetime from Time to Impact", "Rotation Speed Random", "Rotation Yaw Flip Random", "Remap Initial Scalar",
        ParticleRemaps.InitialDistance, ParticleRemaps.PointToScalar, ParticleRemaps.PointToTint, ParticleRemaps.ScalarToVector,
    };

    /// <summary>The names in neither table, which nothing here runs: whether each would hold another back is not known, so a map's load says so.</summary>
    /// <param name="declared">A system's initializers.</param>
    /// <returns>Their names.</returns>
    /// <remarks>
    /// `C_INIT_CreateFromPlaneCache` (it writes 7, with no override) and `C_INIT_DistanceToCPToVector` (override) are two the library has under
    /// names that were not read.
    /// </remarks>
    public static IEnumerable<string> Unknown(IReadOnlyList<ParticleFunction> declared) => declared
        .Select(static one => one.Function)
        .Where(static name => !Written.ContainsKey(name) && !Modifiers.Contains(name));

    private static readonly ConditionalWeakTable<IReadOnlyList<ParticleFunction>, ParticleFunction[]> Orders = [];

    /// <summary>Those that run, in the order they run in.</summary>
    /// <param name="declared">A system's initializers, as it declares them.</param>
    /// <returns>They, worked out once for each system.</returns>
    public static ParticleFunction[] Running(IReadOnlyList<ParticleFunction> declared) => Orders.GetValue(declared, static all => Order(all));

    private static ParticleFunction[] Order(IReadOnlyList<ParticleFunction> declared)
    {
        List<ParticleFunction> running = new(declared.Count), last = [];
        int done = 0;

        foreach (ParticleFunction one in declared)
        {
            if (!Written.TryGetValue(one.Function, out int writes))
            {
                if (Modifiers.Contains(one.Function))
                {
                    last.Add(one);
                }

                continue;
            }

            // `C_INIT_CreationNoise`: the one attribute it is given.
            if (writes == Noise)
            {
                writes = 1 << ((int)one.Number("output field", 3d) & 0x1f);
            }

            if ((writes & ~done) != 0)
            {
                running.Add(one);
                done |= writes;
            }
        }

        return [.. running, .. last];
    }
}
