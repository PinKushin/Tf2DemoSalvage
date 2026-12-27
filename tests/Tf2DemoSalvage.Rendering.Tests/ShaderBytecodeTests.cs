using System;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A shader is compiled once a process, and one that fails is compiled again when asked again.</summary>
public sealed class ShaderBytecodeTests
{
    [Test]
    public void Once_AfterAFailure_CompilesAgainAndThenKeepsIt()
    {
        (string, string, string) key = ("a source of this test's own", "PsMain", "ps_5_0");
        int asked = 0;

        byte[] Compile()
        {
            asked++;
            return asked == 1 ? throw new InvalidOperationException("not this time") : [7];
        }

        Should.Throw<InvalidOperationException>(() => ShaderBytecode.Once(key, Compile));
        byte[] compiled = ShaderBytecode.Once(key, Compile);

        compiled.ShouldBe([7]);
        ShaderBytecode.Once(key, Compile).ShouldBeSameAs(compiled);
        asked.ShouldBe(2);
    }
}
