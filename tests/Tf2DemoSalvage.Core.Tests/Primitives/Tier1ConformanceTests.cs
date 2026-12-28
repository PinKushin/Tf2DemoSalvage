using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Tests.Primitives;

/// <summary>`V_atoi` (`tier1/strtools.cpp:477-543`, `:598-601`), beside which the C runtime's `atoi` answers otherwise in each case marked.</summary>
public sealed class Tier1ConformanceTests
{
    [TestCase("7", 7)]
    [TestCase("-12abc", -12)]
    [TestCase("+7", 7)]
    [TestCase("3.9", 3)]
    [TestCase("", 0)]
    [TestCase("-", 0)]
    [TestCase("yes", 0)]
    [TestCase(" 7", 0, Description = "atoi: 7")]
    [TestCase("0x7", 7, Description = "atoi: 0")]
    [TestCase("-0X1fG", -31, Description = "atoi: 0")]
    [TestCase("0x", 0)]
    [TestCase("'7'", 55, Description = "atoi: 0")]
    [TestCase("-'a", -97, Description = "atoi: 0")]
    [TestCase("'", 0)]
    [TestCase("4294967300", 4, Description = "atoi: 2147483647")]
    [TestCase("18446744073709551623", 7, Description = "atoi: 2147483647")]
    public void Atoi_AText_IsValvesOwnReadingOfIt(string text, int expected) => Tier1.Atoi(text).ShouldBe(expected);
}
