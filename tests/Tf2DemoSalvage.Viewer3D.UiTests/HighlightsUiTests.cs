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
            int worth = list.Items.Length;
            Choose(kind, HighlightsPresenter.Kinds[^1]);
            Retry.WhileFalse(() => list.Items.Length != worth, Timeout, ViewerSession.PollInterval, throwOnTimeout: true, timeoutMessage: $"another kind left the same {worth} rows");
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
            Choose(kind, HighlightsPresenter.Kinds[0]);
        }
    }

    /// <summary>Chooses from a box that drops down, and sees that it is chosen.</summary>
    /// <param name="box">It.</param>
    /// <param name="choice">The choice's text.</param>
    internal static void Choose(ComboBox box, string choice)
    {
        // By its first letter, which a box that drops down goes to: automation is told of no items in a WinForms one, so that FlaUI's own `Select` chooses none
        // and says nothing, and a value set through its pattern shows and tells nobody.
        ViewerApplication.PostText(box, choice[..1]);
        Retry.WhileFalse(() => box.Value == choice, Timeout, ViewerSession.PollInterval).Success.ShouldBeTrue($"'{choice}' was not chosen: '{box.Value}'");
    }
}
