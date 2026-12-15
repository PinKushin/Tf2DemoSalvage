using System;
using System.Text;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Tests.Primitives;

/// <summary>
/// `SharedRandomInt` and its seed, `SeedFileLineHash` (`util_shared.cpp:142-173`): the CRC32 of the command's
/// `random_seed`, the additional seed and the name, in that order, which seeds the global stream for one draw (B862).
/// </summary>
public sealed class SharedRandomConformanceTests
{
    /// <remarks>
    /// The buffer `CRC32_ProcessBuffer` sees is the seed's four bytes, then the additional seed's, then the name's
    /// characters. Choosing the two ints whose little-endian bytes are "1234" and "5678" and the name "9" makes it
    /// "123456789", whose CRC-32 is the algorithm's published check value 0xCBF43926 (`checksum_crc.cpp` is the
    /// reflected 0xEDB88320 table with an all-ones start and final xor).
    /// </remarks>
    [Test]
    public void SeedHash_SeedThenAdditionalThenName_IsTheCrc32CheckValue()
    {
        int seed = BitConverter.ToInt32(Encoding.ASCII.GetBytes("1234"));
        int additional = BitConverter.ToInt32(Encoding.ASCII.GetBytes("5678"));

        Assert.That(SharedRandom.SeedHash(seed, "9", additional), Is.EqualTo(unchecked((int)0xCBF43926)));
    }

    /// <remarks>
    /// `MD5_PseudoRandom` hashes the number's four bytes (`checksum_md5.cpp:259-271`). The int whose bytes are "test"
    /// hashes to the published 098f6bcd4621d373cade4e832627b4f6; bytes 6 to 9 are d3 73 ca de, read little-endian
    /// 0xdeca73d3, and `usercmd.cpp:280` masks the sign bit away.
    /// </remarks>
    [Test]
    public void CommandSeed_TheNumberSpellingTest_IsTheMiddleOfItsMd5()
    {
        int number = BitConverter.ToInt32(Encoding.ASCII.GetBytes("test"));

        Assert.That(SharedRandom.CommandSeed(number), Is.EqualTo(0x5eca73d3));
    }

    /// <remarks>`RandomSeed( seed ); return RandomInt( min, max )` (`:170-172`): one fresh stream, one draw.</remarks>
    [Test]
    public void RandomInt_ANameAndSeed_IsRandomIntFromTheHashedSeed()
    {
        UniformRandomStream control = new();
        control.SetSeed(SharedRandom.SeedHash(1234, "SelectWeightedSequence", 0));

        Assert.That(SharedRandom.RandomInt(1234, "SelectWeightedSequence", 0, 99), Is.EqualTo(control.RandomInt(0, 99)));
    }
}
