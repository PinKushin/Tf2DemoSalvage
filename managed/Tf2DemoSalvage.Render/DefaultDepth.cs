using Silk.NET.Direct3D11;

namespace Tf2DemoSalvage.Render;

/// <summary>What every material's depth test is until its shader says otherwise.</summary>
public static class DefaultDepth
{
    /// <summary><c>SHADER_DEPTHFUNC_NEAREROREQUAL</c>, so that a shader's second draw of a surface shows over its first (B1221).</summary>
    /// <remarks>
    /// *Read in disassembly*: <c>SetDefaultState</c> (shaderapidx9.dll `0x18002e770`) begins with <c>DepthFunc( 3 )</c>, the fourth of <c>ShaderDepthFunc_t</c>
    /// (`ishadershadow.h:31-41`). Water is such a shader: its reflection is a second draw over its refraction (`water.cpp:534-584`), and under "nearer" alone none of
    /// it is seen.
    /// </remarks>
    public const ComparisonFunc Func = ComparisonFunc.LessEqual;
}
