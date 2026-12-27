using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D.Compilers;
using Silk.NET.Direct3D11;

namespace Tf2DemoSalvage.Render;

/// <summary>Every shader of this renderer compiled, once a process: the text does not change while it runs, and every device takes the same bytecode.</summary>
/// <remarks>
/// A device made again, as after one is lost, and each of the render tests' own devices compiled all of them anew.
/// </remarks>
internal static unsafe class ShaderBytecode
{
    private static readonly ConcurrentDictionary<(string Source, string Entry, string Profile), Lazy<byte[]>> Compiled = new();

    /// <summary>One entry point's bytecode, compiled the first time it is asked for.</summary>
    /// <param name="compiler">The compiler.</param>
    /// <param name="source">The HLSL.</param>
    /// <param name="entry">The entry point.</param>
    /// <param name="profile">The shader model, <c>ps_5_0</c>.</param>
    /// <returns>A blob of the caller's own, to dispose.</returns>
    /// <exception cref="InvalidOperationException">It does not compile. The message is the compiler's, which names the line.</exception>
    public static ComPtr<ID3D10Blob> Of(D3DCompiler compiler, string source, string entry, string profile)
    {
        byte[] code = Once((source, entry, profile), () => Compile(compiler, source, entry, profile));
        ComPtr<ID3D10Blob> blob = default;
        SilkMarshal.ThrowHResult(compiler.CreateBlob((nuint)code.Length, ref blob));
        code.CopyTo(new Span<byte>(blob.GetBufferPointer(), code.Length));

        return blob;
    }

    /// <summary>What a key was compiled to, by whoever asked first; others who ask meanwhile wait for it.</summary>
    /// <remarks>One that fails is not kept: a device made again asks anew, where a <see cref="Lazy{T}"/> throws the first failure for ever.</remarks>
    internal static byte[] Once((string Source, string Entry, string Profile) key, Func<byte[]> compile)
    {
        Lazy<byte[]> compiled = Compiled.GetOrAdd(key, _ => new Lazy<byte[]>(compile));

        try
        {
            return compiled.Value;
        }
        catch
        {
            Compiled.TryRemove(KeyValuePair.Create(key, compiled));
            throw;
        }
    }

    /// <remarks>
    /// **The source is converted to bytes first, and that is not incidental.** Passing a C# string through <c>GetPinnableReference</c> hands the
    /// compiler UTF-16: it reads 's', then a zero byte, and stops, with <c>(1,1): error X3000: unrecognized identifier 's'</c>.
    /// </remarks>
    private static byte[] Compile(D3DCompiler compiler, string source, string entry, string profile)
    {
        ComPtr<ID3D10Blob> bytecode = default;
        ComPtr<ID3D10Blob> errors = default;
        byte[] ascii = Encoding.ASCII.GetBytes(source);

        try
        {
            fixed (byte* text = ascii)
            {
                int result = compiler.Compile(
                    text, (nuint)ascii.Length, (byte*)null, null, ref Unsafe.NullRef<ID3DInclude>(), entry, profile, 0, 0, ref bytecode, ref errors);

                if (result < 0)
                {
                    string message = errors.Handle is null
                        ? $"0x{result:X8}"
                        : SilkMarshal.PtrToString((nint)errors.GetBufferPointer()) ?? "no detail";

                    throw new InvalidOperationException($"Compiling {entry} ({profile}) failed: {message}");
                }
            }

            return new ReadOnlySpan<byte>(bytecode.GetBufferPointer(), (int)bytecode.GetBufferSize()).ToArray();
        }
        finally
        {
            errors.Dispose();
            bytecode.Dispose();
        }
    }
}
