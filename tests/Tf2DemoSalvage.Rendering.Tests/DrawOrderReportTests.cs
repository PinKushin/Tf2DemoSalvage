using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>Which frame the one-shot `opaque draw order` line reports (B426).</summary>
/// <remarks>
/// Static props are models from map load, so the seek's capture frame — drawing a stale pose of three
/// cobwebs — became "the first frame with a model" and the UI wiring tests read it as static props
/// missing. The line waits for a networked entity, as it did before static props were models.
/// </remarks>
public sealed class DrawOrderReportTests
{
    private static ModelInstance At(int entity) =>
        new("models/props/crate.mdl", new float[16], null, null, EntityIndex: entity);

    [Test]
    public void ReportsDrawOrder_StaticPropsAlone_IsFalse() =>
        Device3D.ReportsDrawOrder(
                [At(PropModels.FirstStaticPropEntityIndex), At(PropModels.FirstStaticPropEntityIndex + 5)])
            .ShouldBeFalse();

    /// <remarks>The control: the same list with one networked entity in it is reported.</remarks>
    [Test]
    public void ReportsDrawOrder_StaticPropsAndAnEntity_IsTrue() =>
        Device3D.ReportsDrawOrder([At(PropModels.FirstStaticPropEntityIndex), At(12)])
            .ShouldBeTrue();

    /// <summary>One in both lists is counted once, drawn in halves (12) or whole twice (13), as a merged two-pass model is (B1206).</summary>
    [Test]
    public void KeptOnce_OneInBothLists_IsThereOnce()
    {
        List<ModelInstance> kept = [At(99)];

        Device3D.KeptOnce(
            [[(0, At(11), false)], [(0, At(12), true), (0, At(13), false)]],
            [(0, At(12), true), (0, At(13), false), (0, At(14), false)],
            static instance => instance.EntityIndex >= 12,
            kept);

        kept.Select(static instance => instance.EntityIndex).ShouldBe([11, 12, 13, 14]);
    }
}
