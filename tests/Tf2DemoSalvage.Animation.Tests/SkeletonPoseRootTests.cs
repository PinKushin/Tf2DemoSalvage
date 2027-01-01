using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>A class's own `BuildTransformations` that writes `pos[0]` and `q[0]` before its base's (`teleport_vortex.cpp:447-479`, B1399).</summary>
public sealed class SkeletonPoseRootTests
{
    private const int Vertices = 0x100;
    private const float Half = 0.70710677f;

    /// <summary>
    /// The first bone goes where it is told from where the entity stands, turned only when told to, whatever the animation says; the second hangs
    /// on it. Here the animation puts the first at ( 7, 7, 7 ), turned a quarter about x, and the entity stands at ( 100, 200, 300 ).
    /// </summary>
    [TestCase(false, 105f, 200f, 290f)]
    [TestCase(true, 105f, 200f, 290f)]
    public void SetupBones_ARootWrittenOver_IsThereAndCarriesItsChild(bool turned, float x, float y, float z)
    {
        float[] standsAt = [1f, 0f, 0f, 100f, 0f, 1f, 0f, 200f, 0f, 0f, 1f, 300f];
        (float, float, float, float)? quarterAboutZ = turned ? (0f, 0f, Half, Half) : null;
        SkeletonPose pose = new(
            [Bone("root", -1, (1f, 2f, 3f)), Bone("child", 0, (10f, 0f, 0f))], static (_, _, _, _) => [new StudioBonePose(0, (7f, 7f, 7f), (Half, 0f, 0f, Half))])
        {
            EntityTransform = standsAt,
            Root = ((5f, 0f, -10f), quarterAboutZ),
        };
        AnimatingEntity book = new(pose, new BoneFrameCounter());

        book.SetupBones(Vertices, 0d).ShouldBeTrue();

        float[] root = book.Bones.Bone(0).ToArray(), child = book.Bones.Bone(1).ToArray();
        (root[3], root[7], root[11]).ShouldBe((x, y, z));
        child[3].ShouldBe(turned ? x : x + 10f, 0.001f);
        child[7].ShouldBe(turned ? y + 10f : y, 0.001f);
        root[10].ShouldBe(turned ? 1f : 0f, 0.001f, "the animation's quarter about x stays only when it is not turned");
    }

    private static StudioBone Bone(string name, int parent, (float, float, float) at) =>
        new(
            Name: name,
            Parent: parent,
            Position: at,
            Rotation: (0f, 0f, 0f, 1f),
            PoseToBone: new float[] { 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f },
            Flags: ~0);
}
