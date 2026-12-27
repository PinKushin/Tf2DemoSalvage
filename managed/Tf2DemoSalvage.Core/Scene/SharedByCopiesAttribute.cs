using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A type a copied client shares rather than copies (<see cref="StateCopy"/>): nothing writes an instance, or anything it
/// holds, once it has been handed to a host.
/// </summary>
/// <remarks>For what a host's carry keeps from outside this assembly: a placed decal, the map it was cut against.</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class SharedByCopiesAttribute : Attribute;

/// <summary>
/// A field a copied client has at its default, and a comparison of two clients does not look at (<see cref="StateCopy"/>): something about the run, not
/// about the demo, such as how long the machine took.
/// </summary>
/// <remarks>`StateCopy.NotCopied` is this for the assembly's own.</remarks>
[AttributeUsage(AttributeTargets.Field)]
public sealed class LeftOutOfCopiesAttribute : Attribute;
