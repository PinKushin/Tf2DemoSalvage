using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>One file to put in a fixture archive.</summary>
internal sealed record VpkFile(
    string Extension, string Folder, string Name, int Archive, uint Offset, uint Length,
    byte[] Preload);

/// <summary>Builds VPK directories for tests, so they run without a TF2 install.</summary>
internal static class VpkFixture
{
    /// <summary>Builds a version 2 VPK directory holding the given entries.</summary>
    public static byte[] Build(params VpkFile[] files)
    {
        List<byte> tree = [];

        // Grouped the way the format nests: extension, then folder, then name.
        foreach (IGrouping<string, VpkFile> byExtension in
            files.GroupBy(file => file.Extension, StringComparer.Ordinal))
        {
            Write(tree, byExtension.Key);

            foreach (IGrouping<string, VpkFile> byFolder in
                byExtension.GroupBy(file => file.Folder, StringComparer.Ordinal))
            {
                Write(tree, byFolder.Key);

                foreach (VpkFile file in byFolder)
                {
                    Write(tree, file.Name);

                    tree.AddRange(BitConverter.GetBytes(0u));                      // CRC
                    tree.AddRange(BitConverter.GetBytes((ushort)file.Preload.Length));
                    tree.AddRange(BitConverter.GetBytes((ushort)file.Archive));
                    tree.AddRange(BitConverter.GetBytes(file.Offset));
                    tree.AddRange(BitConverter.GetBytes(file.Length));
                    tree.AddRange(BitConverter.GetBytes((ushort)0xFFFF));
                    tree.AddRange(file.Preload);
                }

                tree.Add(0);
            }

            tree.Add(0);
        }

        tree.Add(0);

        byte[] vpk = new byte[28 + tree.Count];
        BinaryPrimitives.WriteUInt32LittleEndian(vpk, 0x55AA1234);
        BinaryPrimitives.WriteUInt32LittleEndian(vpk.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(vpk.AsSpan(8), (uint)tree.Count);
        tree.CopyTo(vpk, 28);

        return vpk;
    }

    private static void Write(List<byte> tree, string text)
    {
        tree.AddRange(Encoding.UTF8.GetBytes(text));
        tree.Add(0);
    }
}
