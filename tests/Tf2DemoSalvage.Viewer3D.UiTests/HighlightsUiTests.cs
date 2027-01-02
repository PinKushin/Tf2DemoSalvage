using System;

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>The list of the open demo's moments in the real window (D300 step 2).</summary>
[TestFixture]
public sealed class HighlightsUiTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>A match has deaths; a name nobody has leaves none of them, and the first one chosen with Enter puts the picture before it.</summary>
    [Test]
    public void Highlights_ChoosingAMoment_GoesToIt()
    {
        ViewerApplication viewer = ViewerSession.App;
        ListBox list = viewer.Find(MainForm.HighlightsId).AsListBox();
        ComboBox kind = viewer.Find(MainForm.HighlightKindId).AsComboBox();
        TextBox search = viewer.Find(MainForm.HighlightSearchId).AsTextBox();

        try
        {
            kind.Select(HighlightsPresenter.Kinds[^1]);
            search.Text = "nobody is called this";
            Retry.WhileFalse(() => list.Items.Length == 0, Timeout, ViewerSession.PollInterval, throwOnTimeout: true, timeoutMessage: "the search left rows");
            search.Text = string.Empty;
            Retry.WhileEmpty(() => list.Items, Timeout, ViewerSession.PollInterval, throwOnTimeout: true, timeoutMessage: "a match without a death");

            int gone = viewer.Count(HighlightsPresenter.JumpedTo);
            list.Items[0].Select();
            viewer.PressRealKey(VirtualKeyShort.RETURN); // real key: a WinForms row's invoke pattern raises no ItemActivate

            Retry.WhileFalse(() => viewer.Count(HighlightsPresenter.JumpedTo) > gone, Timeout, ViewerSession.PollInterval).Success.ShouldBeTrue("Enter went nowhere");
        }
        finally
        {
            search.Text = string.Empty;
            kind.Select(HighlightsPresenter.Kinds[0]);
        }
    }
}
