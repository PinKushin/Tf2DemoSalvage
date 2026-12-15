using System;
using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;

namespace Tf2DemoSalvage.Core.Primitives;

/// <summary>
/// The shared random numbers prediction draws (`util_shared.cpp:142-173`): each call seeds a stream with
/// `SeedFileLineHash( random_seed, name, additional )` and draws once, so client and server agree for one usercmd (B862).
/// </summary>
public static class SharedRandom
{
    /// <summary>`SeedFileLineHash` (`util_shared.cpp:142-155`): CRC32 over the seed, the additional seed, then the name.</summary>
    /// <param name="seed">`CBaseEntity::GetPredictionRandomSeed()`, the command's `random_seed`.</param>
    /// <param name="name">The shared name, such as `SelectWeightedSequence`.</param>
    /// <param name="additional">The additional seed, 0 by default.</param>
    /// <returns>The CRC as an int.</returns>
    public static int SeedHash(int seed, string name, int additional)
    {
        ArgumentNullException.ThrowIfNull(name);

        Crc32 crc = new();
        Span<byte> word = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(word, seed);
        crc.Append(word);
        BinaryPrimitives.WriteInt32LittleEndian(word, additional);
        crc.Append(word);
        crc.Append(Encoding.ASCII.GetBytes(name));

        return unchecked((int)crc.GetCurrentHashAsUInt32());
    }

    /// <summary>`SharedRandomInt` (`util_shared.cpp:166-173`).</summary>
    /// <param name="seed">The command's `random_seed`.</param>
    /// <param name="name">The shared name.</param>
    /// <param name="minimum">The lowest value.</param>
    /// <param name="maximum">The highest value.</param>
    /// <param name="additional">The additional seed.</param>
    /// <returns>The value.</returns>
    public static int RandomInt(int seed, string name, int minimum, int maximum, int additional = 0)
    {
        UniformRandomStream stream = new();
        stream.SetSeed(SeedHash(seed, name, additional));

        return stream.RandomInt(minimum, maximum);
    }
}
