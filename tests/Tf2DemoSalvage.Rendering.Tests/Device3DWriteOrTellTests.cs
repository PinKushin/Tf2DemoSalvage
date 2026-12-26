using System;
using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A picture that could not be written, on the drawing thread, where what nobody catches ends the viewer.</summary>
public sealed class Device3DWriteOrTellTests
{
    [TestCase(typeof(IOException))]
    [TestCase(typeof(UnauthorizedAccessException))]
    [TestCase(typeof(OverflowException))]
    [TestCase(typeof(ObjectDisposedException))]
    public void WriteOrTell_AnyFailure_IsToldAndEndsThere(Type kind)
    {
        Exception thrown = kind == typeof(ObjectDisposedException) ? new ObjectDisposedException("movie") : (Exception)Activator.CreateInstance(kind)!;
        string? told = null;

        Device3D.WriteOrTell(() => throw thrown, why => told = why, NullLogger.Instance, "a movie's picture");

        told.ShouldBe(thrown.Message);
    }

    [Test]
    public void WriteOrTell_WithNobodyToTell_Throws() =>
        Should.Throw<IOException>(static () => Device3D.WriteOrTell(static () => throw new IOException(), failed: null, NullLogger.Instance, "shot.png"));

    [Test]
    public void WriteOrTell_WhatWorks_TellsNothing()
    {
        string? told = null;
        bool wrote = false;

        Device3D.WriteOrTell(() => wrote = true, why => told = why, NullLogger.Instance, "a movie's picture");

        (wrote, told).ShouldBe((true, null));
    }
}
