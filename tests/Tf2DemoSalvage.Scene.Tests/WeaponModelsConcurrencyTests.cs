using System;
using System.Diagnostics;
using System.Threading;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// <see cref="WeaponModels"/> asked from two threads at once (B919): the window's frame and the background checkpoint pass
/// pose through the install's one weapon table. Our threading, not an engine behaviour, so not a conformance suite.
/// </summary>
public sealed class WeaponModelsConcurrencyTests
{
    [Test]
    public void WeaponSkinForAndMaterialOverrideFor_FromEightThreadsAtOnce_AnswerEveryPropAndShareOneStoredAnswer()
    {
        // Each fresh prop has its own wire, so every call inserts a new key and the caches grow and resize under every
        // thread. Every fourth call is one shared prop, so threads also race on one key; each must get the stored
        // instance back, not its own copy. Dedicated background threads behind a barrier, so they overlap even where
        // the pool would ramp slowly, and one deadline, because a corrupted Dictionary can spin instead of throwing.
        WeaponModels weapons = WeaponModelsPaintKitsConformanceTests.Weapons();
        SceneProp shared = WeaponModelsPaintKitsConformanceTests.Painted(team: 3);
        const int PerThread = 4000;
        int[] answered = new int[8];
        object?[] sharedSkins = new object?[answered.Length];
        Exception?[] failures = new Exception?[answered.Length];
        using Barrier start = new(answered.Length);
        Thread[] threads = new Thread[answered.Length];

        for (int t = 0; t < threads.Length; t++)
        {
            int thread = t;
            threads[t] = new Thread(() =>
            {
                try
                {
                    start.SignalAndWait();

                    for (int i = 0; i < PerThread; i++)
                    {
                        bool isShared = i % 4 == 0;
                        SceneProp prop = isShared ? shared : WeaponModelsPaintKitsConformanceTests.Painted(team: 3);
                        WeaponSkin? skin = weapons.WeaponSkinFor(prop, false);

                        if (isShared)
                        {
                            sharedSkins[thread] ??= skin;
                        }

                        if (skin is { Name: "200_7_wear_03", Team: 3 }
                            && weapons.MaterialOverrideFor(prop, 3) == WeaponModelsPaintKitsConformanceTests.KitMaterial + ".vmt")
                        {
                            answered[thread]++;
                        }
                    }
                }
#pragma warning disable CA1031 // An exception escaping a raw thread takes the test host down; every kind is kept and asserted below.
                catch (Exception e)
#pragma warning restore CA1031
                {
                    failures[thread] = e;
                }
            })
            {
                IsBackground = true,
            };
            threads[t].Start();
        }

        Stopwatch deadline = Stopwatch.StartNew();
        bool[] joined = Array.ConvertAll(threads, thread => thread.Join(TimeSpan.FromSeconds(Math.Max(0, 60 - deadline.Elapsed.TotalSeconds))));

        joined.ShouldAllBe(done => done);
        failures.ShouldAllBe(failure => failure == null);
        answered.ShouldAllBe(count => count == PerThread);
        sharedSkins.ShouldAllBe(skin => ReferenceEquals(skin, sharedSkins[0]));
    }
}
