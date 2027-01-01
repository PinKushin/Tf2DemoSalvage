using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

using Tf2DemoSalvage.SdkReference;
using Tf2DemoSalvage.Viewer3D.UiTests;

namespace Tf2DemoSalvage.Viewer3D.GoldenTests;

/// <summary>The stock HUD against TF2's own, element by element (D222, under D219's golden rules).</summary>
/// <remarks>
/// **The goldens are TF2 screenshots**, taken 2026-10-17 on the modern client with the owner's HUD moved out of
/// `tf/custom` (D222), on `cp_process_f12` loaded with `map`, 1280x720, `cl_savescreenshotstosteam 0`, with `crosshair 1`,
/// `viewmodel_fov 54`, `tf_use_min_viewmodels 0` and `r_drawviewmodel 1` set for the capture. The viewer side plays the
/// POV demo recorded in that session, `hudref-cp_process_f12-2026-10-17-pov.dem`, from the recorder's own eye. Kept at
/// full 1280x720 rather than D219's 640, because the ammo number is 37 pixels wide at 1280 and a HUD's shapes are its
/// subject.
///
/// **Measured per element, never pixel for pixel**: each element's rectangle is cut into a 4x2 grid and every cell's
/// mean red, green and blue compared. The world shows through the HUD's translucent backgrounds, and it is the same map
/// from the same eye on both sides, so it is in the measure rather than masked out.
/// </remarks>
[NonParallelizable]
public sealed class HudGoldenImageUiTests
{
    /// <summary>How far one channel of a cell's mean may sit from TF2's, in 0..255.</summary>
    /// <remarks>Set from the measured gaps once the fixes landed; the numbers are in each case's remarks.</remarks>
    private const double ChannelTolerance = 12.0;

    private const string Demo = "hudref-cp_process_f12-2026-10-17-pov.dem";

    private static readonly TimeSpan LongEnoughToBeAHang = TimeSpan.FromSeconds(180);

    /// <summary>The BLU soldier at full health: the ammo panel (4 in the clip, 20 in reserve) and the class portrait with
    /// its health cross.</summary>
    /// <remarks>
    /// Measured 2026-10-17 after the background, team, pose and gamma fixes, 2026-10-19 after B552 and the HUD tone-map
    /// scale, and 2026-11-04. **Ammo: worst cell 6.3 on 2026-11-04, under the tolerance of 12, and this case holds B552** (the
    /// shadow painted over the "4"); it was 10.8 on 2026-10-19, 53.0 on 2026-10-17, every cell under the "4", and 39.6 before
    /// the fixes (a flat block). **Class and health: worst 8.8 on 2026-11-04, so no longer `[Explicit]`** (15.1 on 2026-10-19,
    /// 23.1 on 2026-10-17, 63.2 before the fixes). Both fell by the same cause, B636: the world behind the panel came down to
    /// TF2's, and the portrait did not move, so that fall is not a fix of B559's model brightness.
    ///
    /// **What the ammo case is, and is not.** Its headroom is 5.7 (6.3 against 12) over cell MEANS that include the
    /// map behind the translucent panel, so it is a world-shading lock as much as a HUD test: the HUD tone-map scale
    /// alone moved this cell before. **It catches** the B552 regression (removing the `ZPos` re-run in
    /// `VguiPanel.SetParent` puts the worst back to about 53) and a lost or mis-scaled panel. **It misses** a 1-pixel
    /// shadow offset and a wrong glyph of similar ink, which move no cell mean. So a red here reads as "which side
    /// moved", the HUD or the world behind it (compare the cells beside the number), not as "B552 is back".
    /// </remarks>
    [TestCase("ammo", 1150, 640, 1265, 705)]
    [TestCase("class and health", 0, 585, 200, 705)]
    public void Soldier_TheElement_MatchesTf2(string element, int x0, int y0, int x1, int y1) =>
        Measure("hud_cp_process_f12_soldier.png", SoldierTick, element, new Rectangle(x0, y0, x1 - x0, y1 - y0));

    /// <summary>The BLU medic holding the medigun: the ÜberCharge meter at 0%, and the class portrait.</summary>
    /// <remarks>
    /// Measured 2026-10-17, 2026-10-19 and 2026-11-04. **Meter: worst cell 80.4, 74.3, now 80.3**, and not the meter's: its shape,
    /// outline, label and bar match TF2's by eye at 3x, and the cells that differ are where TF2's first-person medigun
    /// hand sits behind the translucent background and ours does not — the viewmodels differ, which a HUD golden cannot
    /// isolate. Before the port there was no meter at all (the control below measures that absence). **Class and
    /// health: worst 24.8, 20.2, 13.5, and 11.3 on 2026-12-24, so no longer `[Explicit]`**: B1003, the cross and the panel's
    /// border read from their top level. What is left is the model again (B559, unknown cause), so its headroom is 0.7.
    /// </remarks>
    [TestCase("ubercharge meter", 1078, 630, 1262, 702, Explicit = true, Reason = "red: worst cell 80.3 from the viewmodel behind it, not the meter (finding 78)")]
    [TestCase("class and health", 0, 585, 200, 705)]
    public void Medic_TheElement_MatchesTf2(string element, int x0, int y0, int x1, int y1) =>
        Measure("hud_cp_process_f12_medic.png", MedicTick, element, new Rectangle(x0, y0, x1 - x0, y1 - y0));

    /// <summary>
    /// **Regression locks, not parity**: the viewer against ITS OWN render after the fixes (`regression_lock_ours_*`),
    /// so the backgrounds, team colour, pose, gamma and ÜberCharge meter cannot quietly come undone while the TF2
    /// comparisons above are red for the reasons they state. A tighter tolerance, because the viewer repeats itself
    /// to the printed digit (D219).
    ///
    /// **The medic's regenerated 2027-01-01**: it held the end of the Vaccinator's sign above the meter (B1391), and his sleeve lit at the eye (B1389).
    /// Before it, both **2026-12-24** (B1003): the crosses, portraits and borders had been read through smaller mip levels and
    /// were blurred, as TF2's are not. Before it, **2026-11-04** (B688): `52000ff5`, B636's fix, made the world behind the panels draw at the frame's tone-map
    /// scale, about 0.68 of what these images had recorded, and everything in the boxes that moved is explained by that (the
    /// measurement: B688). Before it, **2026-10-19**, because the images predated B552 and the HUD tone-map fix (ammo worst 57.8).
    /// **The recipe**: the viewer exactly as `Compare` runs it, at 1280x720
    /// (`TF2VIEW_VIEWPORT_SIZE=1280x720 TF2VIEW_NO_CONFIGS=1`), `+volume 0 &lt;the lcor demo&gt; --tick N --shot out.png
    /// --first-person +cl_showfps 0 +cl_hud_playerclass_use_playermodel 1`, with N = `SoldierTick` (1830) for the soldier image and `MedicTick` (4600) for the medic one,
    /// the output copied over `Goldens/Hud/regression_lock_ours_hud_soldier.png` and `…_medic.png`. **Both images were
    /// looked at by eye before being kept**: the ammo "4 20" drawn over its shadow, the soldier and medic portraits
    /// present, the HUD whole (the medic's meter at 0%).
    /// </summary>
    [TestCase("regression_lock_ours_hud_soldier.png", SoldierTick, "ammo", 1150, 640, 1265, 705)]
    [TestCase("regression_lock_ours_hud_soldier.png", SoldierTick, "class and health", 0, 585, 200, 705)]
    [TestCase("regression_lock_ours_hud_medic.png", MedicTick, "ubercharge meter", 1078, 630, 1262, 702)]
    public void RegressionLock_TheElement_MatchesTheFixedRender(string golden, int tick, string element, int x0, int y0, int x1, int y1)
    {
        (double worst, string report) = Compare(golden, tick, new Rectangle(x0, y0, x1 - x0, y1 - y0));

        TestContext.Out.WriteLine($"HUD REGRESSION LOCK {golden} {element}: worst {worst:0.0}; {report}");
        worst.ShouldBeLessThanOrEqualTo(2.0, $"the {element} moved from the fixed render: {report}");
    }

    /// <summary>
    /// The control: the medic's ÜberCharge meter rectangle in the SOLDIER's frame, which has no meter there, is outside
    /// the tolerance — so the measure can tell an element from its absence.
    /// </summary>
    [Test]
    public void Soldier_TheMedicsMeterRectangle_IsOutsideTheTolerance()
    {
        Rectangle meter = new(1078, 630, 184, 72);
        (double worst, string report) = Compare("hud_cp_process_f12_medic.png", SoldierTick, meter);

        TestContext.Out.WriteLine($"HUD GOLDEN control: medic meter vs soldier frame {report}");
        worst.ShouldBeGreaterThan(ChannelTolerance, $"a frame without the meter measures like one with it: {report}");
    }

    /// <summary>Ticks inside the moments TF2 was captured: soldier at 200 health, medic with the medigun out.</summary>
    private const int SoldierTick = 1830;

    private const int MedicTick = 4600;

    private static void Measure(string golden, int tick, string element, Rectangle rectangle)
    {
        (double worst, string report) = Compare(golden, tick, rectangle);

        TestContext.Out.WriteLine($"HUD GOLDEN {golden} {element}: worst {worst:0.0}; {report}");
        worst.ShouldBeLessThanOrEqualTo(
            ChannelTolerance, $"a cell of the {element} is off TF2's by more than {ChannelTolerance}: {report}");
    }

    private static (double Worst, string Report) Compare(string golden, int tick, Rectangle rectangle)
    {
        if (!GameInstall.Available)
        {
            Skip.Because("Team Fortress 2 is not installed, so the HUD's files cannot be read.");
        }

        string demo = Path.Combine(CheckoutRoot(), "tools", "corpus", "local", Demo);

        if (!File.Exists(demo))
        {
            Assert.Ignore($"The lcor demo {Demo} is not present at {demo} (docs/memory/lcor-is-not-in-a-worktree.md).");
        }

        using Bitmap expected = new(Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens", "Hud", golden));
        using Bitmap actual = new(Shot(demo, tick));

        (actual.Width, actual.Height).ShouldBe((expected.Width, expected.Height), "the viewer frame is not TF2's size");

        double[] want = Cells(expected, rectangle);
        double[] got = Cells(actual, rectangle);
        double worst = 0;
        List<string> cells = [];

        for (int index = 0; index < want.Length; index++)
        {
            worst = Math.Max(worst, Math.Abs(want[index] - got[index]));
            cells.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{want[index]:0.0}/{got[index]:0.0}"));
        }

        return (worst, string.Join(" ", cells));
    }

    /// <summary>The run's one capture of the demo at a tick, taken the first time a case asks for it.</summary>
    /// <remarks>
    /// **One viewer per tick, not per case** (owner, 2026-12-04: a test launches its own viewer only when it needs
    /// isolation). Every case at a tick ran the same command line on the same demo and so drew the same frame; five cases
    /// at 1830 paid five full loads for one picture. Each capture is still its own fresh process with the recipe's options,
    /// so a case reads exactly the frame it read before.
    /// </remarks>
    private static string Shot(string demo, int tick)
    {
        if (Shots.TryGetValue(tick, out string? taken))
        {
            return taken;
        }

        Directory.CreateDirectory(ShotFolder);

        string png = Path.Combine(ShotFolder, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"viewer-{tick}.png"));
        string[] options =
        [
            "--first-person", "+cl_showfps", "0",

            // **The portrait the goldens were taken with, whatever the watcher's TF2 config says** (B764): the viewer
            // execs `cfg/config.cfg`, and one written with this at 0 draws the 2D class image instead of the model.
            "+cl_hud_playerclass_use_playermodel", "1",
        ];

        (int Exit, string Errors) run = CaptureUiTests.Capture(
            new Dictionary<string, string> { [MainForm.ViewportSizeVariable] = "1280x720" },
            demo, png, LongEnoughToBeAHang, tick, options);

        run.Exit.ShouldBe(0, $"standard error:{Environment.NewLine}{run.Errors}");
        Shots[tick] = png;
        return png;
    }

    /// <summary>Each tick's capture this run, by tick.</summary>
    private static readonly Dictionary<int, string> Shots = [];

    /// <summary>Where this run's captures are kept until the fixture ends.</summary>
    private static readonly string ShotFolder = Path.Combine(Path.GetTempPath(), "tf2ds-hud-golden", Guid.NewGuid().ToString("N"));

    /// <summary>Deletes the run's captures.</summary>
    [OneTimeTearDown]
    public void DeleteShots()
    {
        Shots.Clear();
        CaptureUiTests.Clean(ShotFolder);
    }

    /// <summary>A rectangle's 4x2 grid of cells, each cell's mean red, green and blue in turn.</summary>
    private static double[] Cells(Bitmap image, Rectangle rectangle)
    {
        const int Columns = 4;
        const int Rows = 2;
        double[] means = new double[Columns * Rows * 3];

        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                int left = rectangle.Left + (rectangle.Width * column / Columns);
                int right = rectangle.Left + (rectangle.Width * (column + 1) / Columns);
                int top = rectangle.Top + (rectangle.Height * row / Rows);
                int bottom = rectangle.Top + (rectangle.Height * (row + 1) / Rows);
                double red = 0, green = 0, blue = 0;
                int count = 0;

                for (int y = top; y < bottom; y++)
                {
                    for (int x = left; x < right; x++)
                    {
                        Color pixel = image.GetPixel(x, y);
                        (red, green, blue, count) = (red + pixel.R, green + pixel.G, blue + pixel.B, count + 1);
                    }
                }

                int at = ((row * Columns) + column) * 3;
                (means[at], means[at + 1], means[at + 2]) = (red / count, green / count, blue / count);
            }
        }

        return means;
    }

    private static string CheckoutRoot()
    {
        for (DirectoryInfo? at = new(TestContext.CurrentContext.TestDirectory); at is not null; at = at.Parent)
        {
            if (File.Exists(Path.Combine(at.FullName, "Tf2DemoSalvage.slnx")))
            {
                return at.FullName;
            }
        }

        throw new DirectoryNotFoundException($"no Tf2DemoSalvage.slnx above {TestContext.CurrentContext.TestDirectory}.");
    }
}
