using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Of each demo in folders: its protocol, how wide `m_nPlayerCond` is and which properties and classes tell its age (B1301).</summary>
public sealed class ConditionWidthProbe : IProbe
{
    private const int Head = 6_000_000;

    private static readonly string[] s_properties =
        ["m_flPhaseMeter", "m_bFeignDeathReady", "m_iStunFlags", "m_iMovementStunAmount", "m_hPeeAttacker", "m_flEnergyDrinkMeter", "m_flChargeMeter", "m_iObjectMode"];

    private static readonly string[] s_classes =
        ["CTFBat_Wood", "CTFSword", "CTFBuffItem", "CTFLunchBox_Drink", "CTFProjectile_JarMilk", "CTFFlareGun", "CTFLaserPointer", "CTFProjectile_Jar"];

    /// <inheritdoc/>
    public string Name => "condition-widths";

    /// <inheritdoc/>
    public string Summary => "how wide m_nPlayerCond is in every demo of folders, with what tells its age: condition-widths <folder>…";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        foreach (string path in arguments.SelectMany(static folder => Directory.EnumerateFiles(folder, "*.dem", SearchOption.AllDirectories)))
        {
            try
            {
                using FileStream file = File.OpenRead(path);
                byte[] bytes = new byte[(int)Math.Min(file.Length, Head)];
                file.ReadExactly(bytes);
                ushort protocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol;

                if (protocol > 15)
                {
                    continue;
                }

                DemoCommand tables = DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)).First(static command => command.Type == DemoCommandType.DataTables);
                DemoSchema schema = SendTableParser.Parse(tables.Payload.Span, protocol);
                int? width = schema.FindTable("DT_TFPlayerShared")?.Properties.FirstOrDefault(static property => property.Name == "m_nPlayerCond").BitCount;
                HashSet<string> names = [.. schema.Tables.SelectMany(static table => table.Properties).Select(static property => property.Name)];
                HashSet<string> classes = [.. schema.ServerClasses.Select(static one => one.ClassName)];
                string has = string.Join(' ', s_properties.Where(names.Contains).Concat(s_classes.Where(classes.Contains)));

                output.WriteLine($"{width,3} protocol {protocol} classes {schema.ServerClasses.Count} {Path.GetFileName(path)} | {has}");
            }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException or EndOfStreamException or ArgumentException)
            {
                output.WriteLine($"  ? {Path.GetFileName(path)}: {error.Message}");
            }
        }
    }
}
