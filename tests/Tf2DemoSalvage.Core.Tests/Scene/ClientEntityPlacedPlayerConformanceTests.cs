using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A player as the host draws and sees him (D283 step 6, group A players, step 5): at his interpolated `GetAbsOrigin()`,
/// which `CalcInEyeCamView` puts the eye on (`c_baseplayer.cpp:1755-1756`), with `C_TFPlayer::EyeAngles()`: the local
/// player's `pl.v_angle` outside a kill cam, anyone else's interpolated `m_angEyeAngles` (`c_tf_player.cpp:7280-7290`).
/// </summary>
public sealed class ClientEntityPlacedPlayerConformanceTests
{
    private const int Local = ClientEntityPredictionConformanceTests.Local;
    private const int Other = ClientEntityPredictionConformanceTests.Other;

    private static readonly ScenePlayer Received = new(0, 1f, 2f, 3f, 2, 100, 1);

    private static (ClientEntityList List, ClientEntity Entity) Drawn(int index)
    {
        ClientEntityList list = ClientEntityPredictionConformanceTests.Entered(index).List;
        ClientEntity entity = list.Get(index)!;
        entity.Origin[0] = 10f;
        entity.Origin[1] = 20f;
        entity.Origin[2] = 30f;
        entity.EyeAngles[0] = 5f;
        entity.EyeAngles[1] = 90f;
        list.LocalViewAngles = (7f, 45f, 0f);
        return (list, entity);
    }

    [TestCase(Other, 5f, 90f)]
    [TestCase(Local, 7f, 45f)]
    public void Placed_ADrawnPlayer_IsAtHisOriginWithHisEyeAngles(int index, float pitch, float yaw)
    {
        (ClientEntityList list, _) = Drawn(index);

        ScenePlayer placed = list.Placed(Received with { EntityIndex = index });

        (placed.X, placed.Y, placed.Z, placed.EyePitch, placed.EyeYaw).ShouldBe((10f, 20f, 30f, (float?)pitch, (float?)yaw));
    }

    [Test]
    public void Placed_APlayerTheListDoesNotHold_IsUnchanged()
    {
        (ClientEntityList list, _) = Drawn(Other);

        list.Placed(Received with { EntityIndex = 9 }).ShouldBe(Received with { EntityIndex = 9 });
    }
}
