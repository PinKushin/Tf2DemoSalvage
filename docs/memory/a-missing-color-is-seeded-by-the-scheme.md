---
name: a-missing-color-is-seeded-by-the-scheme
description: "Reading VGUI source gives white for a color no scheme file states; TF2 draws another, since the scheme manager seeds missing settings. Look at TF2 before writing a color down from source alone (B1318)."
metadata:
  type: project
---

The bars on a Spy's watch read as white in the source: `GetSchemeColor` falls back to it, and `ProgressBar.FgColor` stands in no scheme file. TF2 draws them teal. The base scheme's defaults (`VguiScheme.BaseSettingDefaults`) give `ProgressBar.FgColor` the value of `BrightControlText`.

Two more of the same work: a panel's border moves what it paints by the border's inset, and a VGUI surface clips polygons to the panel.

**Why:** the source was read right and the answer was wrong; one TF2 picture showed it.
**How to apply:** for any VGUI color, border or shape, one picture of TF2 beside ours before the merge. A claim "drawn as nothing" needs the same look. See [[compare-with-tf2-at-its-best]].
