using System.Collections;
using System.Linq;
using System.Reflection;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **Every pose half is cleared and forgotten, the seek's undrawn one included** (B876 review 9, Sonnet 1): `PoseHalves.Undrawn`
/// (slot 2) is written by a seek's entities-only poses, so a level's shutdown and an entity's forget must empty it as they do
/// slots 0 and 1 — or it keeps the old level's skinning and face streams, and a reused entity index hits another entity's
/// face cache.
/// </summary>
public sealed class PoseHalvesClearTests
{
    private static readonly string[] PerHalf = ["_skinning", "_lastFace", "_faceShading"];

    /// <summary>A level's shutdown empties every half of every per-half cache.</summary>
    [Test]
    public void LevelShutdown_EveryHalf_IsEmptied()
    {
        EntityModelSet models = new();
        Seed(models, entity: 7);

        models.LevelShutdown();

        foreach (string name in PerHalf)
        {
            Halves(models, name).Select(half => half.Count).ShouldAllBe(count => count == 0, name);
        }
    }

    /// <summary>An entity's forget removes it from every half of the face caches.</summary>
    [Test]
    public void Forget_AnEntity_LeavesItInNoHalf()
    {
        EntityModelSet models = new();
        Seed(models, entity: 7);

        typeof(EntityModelSet).GetMethod("Forget", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(int)])
            .ShouldNotBeNull("the instrument: the private forget").Invoke(models, [7]);

        foreach (string name in new[] { "_lastFace", "_faceShading" })
        {
            Halves(models, name).Count(half => half.Contains(7)).ShouldBe(0, name);
        }
    }

    /// <summary>Puts a default entry for <paramref name="entity"/> in every half of every per-half cache.</summary>
    private static void Seed(EntityModelSet models, int entity)
    {
        foreach (string name in PerHalf)
        {
            IDictionary[] halves = Halves(models, name);
            halves.Length.ShouldBe(PoseHalves.Count, $"the instrument: {name} has a slot per half");

            foreach (IDictionary half in halves)
            {
                System.Type value = half.GetType().GetGenericArguments()[1];
                half[entity] = value.IsValueType ? System.Activator.CreateInstance(value) : null;
            }
        }
    }

    private static IDictionary[] Halves(EntityModelSet models, string name) =>
        ((System.Array)typeof(EntityModelSet).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            .ShouldNotBeNull($"the instrument: {name}").GetValue(models)!).Cast<IDictionary>().ToArray();
}
