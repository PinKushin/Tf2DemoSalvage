---
name: no-var-anywhere
description: "No `var` in C#, patterns included (`is var x`, `{ P: var p }`, `var x =>`); IDE0008 misses patterns, anonymous types and files outside projects (D273)."
metadata:
  type: feedback
---

Owner, 2026-12-01: *"nothing should be a var really, i hate var usage"*; *"thats been a rule since the get go, but never been
a hook"*; then *"you said nothing about var usage earlier?"* — the lead had answered "IDE0008 already errs" and stopped.

**Why:** the analyzer is not the rule. A sweep found ~85 `var` patterns, an anonymous type's `var`, and a script outside
every project, all building clean (D273).

**How to apply:**
- Name the type everywhere: `is Keys code`, `is (int, int) pair`, `{ Speed: float speed }`, a named record for an
  anonymous type.
- Touching a line with a `var` pattern: convert it in the same edit.
- Hook `tf2-no-var.ps1` (Edit/Write, `.cs`, strings and `//` comments aside) — drafted 2026-12-01, owner installs.
- "The build enforces it" is a claim about the analyzer, not the rule: sweep the text before saying a rule holds.
