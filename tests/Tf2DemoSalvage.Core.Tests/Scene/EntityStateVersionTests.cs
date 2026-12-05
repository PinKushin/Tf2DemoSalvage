using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// An entity's version: what a reader that remembers an answer about the entity checks before handing it out again.
/// </summary>
public sealed class EntityStateVersionTests
{
    /// <remarks>
    /// **Everything an answer can depend on moves it, and reading does not**: a write (an equal value re-sent included, as
    /// the engine's receive writes it), a forget, and a class rename each move it; reads of every kind leave it.
    /// </remarks>
    [Test]
    public void Version_AfterEachKindOfChange_MovesAndAfterReadsDoesNot()
    {
        EntityState state = new(5, 1, 0, "CTFWearable");
        long created = state.Version;

        _ = (state.Integer("DT_ScriptCreatedItem.m_iItemDefinitionIndex"), state.PoseParameters(), state.EconAttributes(EconAttributeList.Local));
        long read = state.Version;

        state.Set("DT_ScriptCreatedItem.m_iItemDefinitionIndex", PropertyValue.FromInt(30));
        long written = state.Version;
        state.Set("DT_ScriptCreatedItem.m_iItemDefinitionIndex", PropertyValue.FromInt(30));
        long rewritten = state.Version;
        state.Forget();
        long forgotten = state.Version;
        state.ClassName = "CTFWearableDemoShield";

        (read == created, written > read, rewritten > written, forgotten > rewritten, state.Version > forgotten)
            .ShouldBe((true, true, true, true, true));
    }
}
