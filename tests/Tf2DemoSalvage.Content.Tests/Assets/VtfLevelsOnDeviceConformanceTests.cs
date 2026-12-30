using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// How many mips of a VTF the engine uses (B1256): <c>CTexture</c>'s size computation, `materialsystem.dll` of 2026-12-16, `0x1800381d0`.
/// </summary>
public sealed class VtfLevelsOnDeviceConformanceTests
{
    private const uint NoMip = 0x100, AllMips = 0x400, EightBitAlpha = 0x2000;

    /// <remarks>
    /// `while ( 0x20 &lt; min( width, height ) )` halves both and counts one more, from one: the smaller side decides. The first is the
    /// wire of TF2's door grates, `door_grate001_metalgrate`.
    /// </remarks>
    [TestCase(256, 256, EightBitAlpha, 4)]
    [TestCase(1024, 1024, 0u, 6)]
    [TestCase(1024, 64, 0u, 2)]
    [TestCase(64, 1024, 0u, 2)]
    [TestCase(33, 33, 0u, 2)]
    [TestCase(32, 32, 0u, 1)]
    [TestCase(512, 32, 0u, 1)]
    [TestCase(8, 8, 0u, 1)]
    [TestCase(256, 256, AllMips, 9)]
    [TestCase(512, 32, AllMips, 10)]
    [TestCase(256, 256, NoMip, 1)]
    [TestCase(256, 256, NoMip | AllMips, 1)]
    public void LevelsOnDevice_ByTheSmallerSideAndTheFlags_IsTheEnginesCount(int width, int height, uint flags, int expected) =>
        VtfTexture.LevelsOnDevice(width, height, flags).ShouldBe(expected);
}
