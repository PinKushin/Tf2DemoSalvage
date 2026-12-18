using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What parsing a whole recording's messages once, in file order and keeping none, costs (group G step 3a): the price of
/// the quick pre-read D283's Q2 allows for the small lists a host needs before it runs, such as `DemoPlayer`'s view
/// commands (D238).
/// </summary>
public sealed class MessageParseProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "message-parse";

    /// <inheritdoc/>
    public string Summary => "seconds and allocated bytes of one in-order parse of a demo's messages: message-parse <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("message-parse <demo>");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        DemoHeader header = DemoHeader.Parse(file);
        NetDecodeState state = new() { NetworkProtocol = (ushort)header.NetworkProtocol };
        int commands = 0;
        int messages = 0;

        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        Stopwatch parsed = Stopwatch.StartNew();

        foreach (DemoCommand command in DemoCommandReader.ReadFile(path))
        {
            commands++;
            messages += DemoStringTables.MessagesOf(command, state)?.Count ?? 0;
        }

        parsed.Stop();
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"parse: {parsed.Elapsed.TotalSeconds:F1} s, {commands} commands, {messages} messages, " +
            $"{allocated / (1024d * 1024d):F0} MiB allocated, file {file.Length / (1024d * 1024d):F0} MiB"));
    }
}
