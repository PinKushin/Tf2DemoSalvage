using System;
using System.Buffers.Binary;
using System.Text;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A model file of nothing but body parts.</summary>
internal static class SyntheticStudioFile
{
    private const int HeaderBytes = 512, PartBytes = 16, ModelBytes = 148, NameBytes = 32, Alternatives = 2;

    /// <summary>One of these parts, each of two alternatives, so that part n is the digit of place 2^n (`mstudiobodyparts_t`, `studio.h`).</summary>
    /// <param name="parts">Their names.</param>
    public static byte[] WithParts(params string[] parts)
    {
        int modelsAt = HeaderBytes + (parts.Length * PartBytes);
        int namesAt = modelsAt + (Alternatives * ModelBytes);
        byte[] file = new byte[namesAt + (parts.Length * NameBytes)];
        "IDST"u8.CopyTo(file);
        Set(4, 48);
        Set(232, parts.Length);
        Set(236, HeaderBytes);

        for (int part = 0; part < parts.Length; part++)
        {
            int at = HeaderBytes + (part * PartBytes);
            int name = namesAt + (part * NameBytes);
            Set(at, name - at);
            Set(at + 4, Alternatives);
            Set(at + 8, 1 << part);
            Set(at + 12, modelsAt - at);
            Encoding.ASCII.GetBytes(parts[part]).CopyTo(file, name);
        }

        return file;

        void Set(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
    }
}
