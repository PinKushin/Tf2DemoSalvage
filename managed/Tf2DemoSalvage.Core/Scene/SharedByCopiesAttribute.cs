using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A type a copied client shares rather than copies (<see cref="StateCopy"/>): nothing writes an instance, or anything it
/// holds, once it has been handed to a host.
/// </summary>
/// <remarks>For what a host's carry keeps from outside this assembly: a placed decal, the map it was cut against.</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class SharedByCopiesAttribute : Attribute;
