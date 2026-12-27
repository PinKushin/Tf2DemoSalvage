using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A type whose own methods and lambdas are held as delegates by objects copied with it (<see cref="StateCopy"/>): a copy's delegate calls the copy
/// (B1037). Without it a delegate is an input, and the copy's calls the original.
/// </summary>
/// <remarks>For a physics environment, whose parts call one another so.</remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CopiesItsDelegatesAttribute : Attribute;
