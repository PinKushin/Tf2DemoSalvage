# Decisions log (ADR-style)

Short record of every locked decision from planning, with the reasoning. If you're reconsidering any of these, read the reasoning first — most were argued through explicit wins/drawbacks, not just picked.

## Adding a decision

**Every entry says where the decision came from** (D183): *Owner-voiced* — he stated it in his own words, which the entry
quotes — or *Picked from offered options* — he chose from a list the assistant wrote, which the entry names, with the options
he did not take. A picked decision is only as good as the list: it can leave out the obvious answer, and some were past what
the owner should have to check, so it is the first thing to re-examine when its premise moves.

**The next number is D44.** Take it from the index below, never by scrolling to the end — entries are
in the order they were written and the file is not sorted, so the last heading is not the highest
number. D32 and D33 sit between D34 and D35.

**A number is permanent once cited.** Correcting a decision means an addendum under its existing
heading (`### D15 addendum`, `### D25 outcome`) or a new number that says what it reverses. Never
renumber a live entry.

This section is deliberately not itself a numbered decision: it has to be read by whoever is about to
add one, and that is the top of the file, not entry 43 of 43.

`build/assert-decision-numbers.sh` fails the gate on a number used twice, and `build/gate.sh` runs
it. It exists because D20–D28 each named two different decisions for a while (B118): a session
restarted the count at D20 without reading the file, the two series interleaved, and the heading
level was the only thing telling them apart — invisible in a citation. Both series were cited from
live source comments, and half the "D20" citations pointed each way.

## Index

| # | Decision |
|---|---|
| D1 | scope: extraction first, 2D viewer, 3D viewer, repair parked |
| D2 | language: pure C# for Phase 1 and 2, native C deferred |
| D3 | native build: MSBuild/vcxproj, not CMake |
| D4 | Source SDK: not used by default, per-format only in Phase 3 |
| D5 | corpus strategy: two different problems, not one |
| D6 | engineering practice: TDD, SOLID, DRY |
| D7 | licence: MIT, public repo |
| D8 | fuzzing: adopted, two layers, primitives first |
| D9 | map assets resolved at runtime, not bundled |
| D10 | rendering API: Direct3D 11, not DX9 (binding choice superseded by D34) |
| D11 | demo corpus storage: Git LFS |
| D12 | property-based testing with CsCheck |
| D13 | the mutation gate runs incrementally, fully before a merge |
| D14 | the corpus stores one demo per map |
| D15 | the mutation gate runs at most once a day (+ two addenda) |
| D16 | JSON Lines is the machine-readable output |
| D17 | SQLite export is removed, not deferred |
| D18 | the primary output is a Quake-style trace |
| D19 | old demos need old binaries, not old source (+ two addenda) |
| D20 | the protocol boundary list comes from Valve |
| D21 | the era boundaries stay open, a demo is cheaper than research (+ outcome) |
| D22 | the trace reaches the command line, the CLI gets its own tests |
| D23 | corpus work is cached per process |
| D24 | a faster suite recalibrated the mutation tool (+ correction) |
| D25 | the test project splits along the pure/stateful seam (+ outcome) |
| D26 | CI runs mutation and fuzzing on separate schedules |
| D27 | entity baselines, and what they are not wired to yet |
| D28 | user messages are named, not decoded |
| D29 | mutation testing moves to the shared Oracle box |
| D30 | date a candidate build before downloading it |
| D31 | two corpora: gcor per generation, lcor everything else |
| D32 | a downloaded BSP is hostile input |
| D33 | FlaUI for the UI tests |
| D34 | one renderer with two camera modes, Direct3D 11 via Silk.NET |
| D35 | geometry is world space; only the camera knows about the view |
| D36 | surf and jump runs are a named audience |
| D37 | models are lit the way the engine lights them |
| D38 | the suite runs on synthetic demos; the corpus keeps what only real bytes prove |
| D39 | test names are `{Subject}_{Scenario}_{Expected}` |
| D40 | no scripted edits to source files |
| D41 | this project's measurement check names this project |
| D42 | the viewmodel lookup answers the main hand |
| D43 | the viewmodel field of view defaults to 70, the top of the game's range |

## D1. Scope: extraction first, 2D viewer, 3D viewer (primitives first), repair parked

Goal is "recover data from TF2 demos of any age" primarily, with a viewing story on top, in the spirit of Quake community demo tools (parse → text/data → 2D playback → 3D playback), not dependent on Valve's live client.

- Phase 1: parse to structured/readable data. This alone satisfies "restore lost demos."
- Phase 2: 2D top-down scrub viewer.
- Phase 3: 3D viewer, v0.1 = primitive geometry only (spheres/capsules for players, same shapes TF2's own hitboxes already use, over flat-shaded BSP brush geometry). Fidelity work (real models/materials/animation) is explicitly unscoped/later, not part of v0.1.
- Phase 4 ("repair a demo so it replays in the live TF2 client again"): **dropped 2027-01-01 (D311).** As first decided: parked, treated as basically never happening. Feasibility is genuinely uncertain (would mean rewriting entity data to match a constantly-moving current-client schema), and Phase 3 already meets the actual need ("see what happened") without fighting client-side validation at all.

## D2. Language: pure C# for Phase 1 and 2. Native C deferred entirely, revisit only if Phase 3 profiling demands it.

**Superseded from the original plan** (first draft proposed a C decode core + C# everything else — that C core was never built, don't resurrect it from an old conversation transcript or stale docs). Current call: there's no reason to believe Phase 1 (demo decode) or Phase 2 (2D viewer) need native code at all — modern C# (`unsafe`, `Span<T>`, `stackalloc`, `MemoryMarshal`, `System.Numerics` SIMD) is fast enough for bit-level binary decoding and bulk corpus processing. Write Phase 1/2 entirely in C#, in `managed/Tf2DemoSalvage.Core` (the decode engine itself, not just bindings over one) and `managed/Tf2DemoSalvage.Cli`/`Tf2DemoSalvage.Viewer2D`.

- `native/libtf2dem` stays in the repo as a placeholder only. Do not start implementation there for Phase 1/2. Revisit *only* if Phase 3 (3D viewer) profiling shows a specific piece genuinely needs native code (most likely candidate, if any: a hot per-frame render-loop transform step, not demo decoding) — and even then, treat it as a last resort after `unsafe` C# has actually been tried and measured, not assumed inadequate.
- **If native code is ever justified, default to C, but Zig is an open long-shot alternative — not C++.** Zig exports a plain C ABI as its native mode, not an accommodation bolted on — so from C#'s side (via P/Invoke) a Zig library looks exactly like a C library, zero interop cost difference. What it buys over raw C: bounds-checked slices, no implicit null, explicit error unions instead of silent undefined behavior — real safety improvements with none of C++'s naming-convention chaos or template/smart-pointer learning curve. Caveat: Zig isn't MSVC/vcxproj-native (own build system, `build.zig`), so it wouldn't slot into D3's "lives in the main .sln" build story as cleanly as C would — it'd produce a static/dynamic lib as a separate build step that the C# solution links against, same as any external native dependency. Still pre-1.0-flavored and smaller ecosystem than C, which is why it's "open to," not "preferred over," C — treat the actual choice between them as a decision to make *if and when* D2's native-code trigger ever fires, not now.
- Reference point for that future decision, if it ever comes: [PlummersSoftwareLLC/Primes](https://github.com/PlummersSoftwareLLC/Primes) ("Software Drag Racing") is a legitimately harder-to-game cross-language benchmark than most — open PR review, an explicit standard algorithm every submission must implement, and rules against exactly the "shell out to a faster language for the hot path" trick — and it already has both C and Zig entries. Worth checking as a sanity check alongside our own workload-specific benchmark, not as a substitute for one.
- Note on Phase 3 rendering specifically, since "will C# be fast enough for DirectX" is a reasonable thing to doubt: **Vortice.Windows is a thin wrapper directly over the real D3D11/12 COM interfaces**, not a heavy engine abstraction layer — the interop overhead itself should be close to native. Unity's reputation for uneven performance isn't evidence against this; Unity's overhead mostly comes from its own scripting/component architecture and GC churn patterns sitting *on top of* the native engine, not from C#-to-native interop being inherently slow. So "thin C# wrapper calling straight into D3D" and "Unity game" aren't the same kind of C# usage, and shouldn't be expected to have similar performance characteristics.
- Explicitly rejected: Rust (owner preference, do not suggest again), pure Python (too slow for bulk corpus processing), C++ as a default (owner doesn't want to deal with its quirks) — **except** where Source SDK reuse is deliberately chosen for a specific Phase 3 asset format (see D4), isolated behind a C ABI shim if it happens.
- Practical implication for D6 (TDD/mutation testing): since the decode engine is now C#, Stryker.NET mutation testing applies to it directly — no separate "C core has no mutation tool" carve-out needed for Phase 1/2. Byte-level adversarial fixtures are still the right approach for the decode primitives regardless of language, just written and tested in C# from the start.

## D3. Native build: MSBuild/vcxproj, not CMake

`libtf2dem` lives as a native project in the same Visual Studio solution as the C# projects. Tightest IDE/debugging integration across the native/managed boundary; matches how the rest of the owner's repos are organized.

Trade-off accepted knowingly: Windows/MSVC-only, no cheap Linux CI for ASan/UBSan fuzzing of the decode core. If fuzzing becomes a priority later, add a secondary CMake-based fuzz target rather than migrating the main build.

## D4. Source SDK: not used by default; evaluated per-format only in Phase 3

> **SUPERSEDED IN PRACTICE, 2026-08-22.** Both halves of this entry are now wrong, and it is left
> standing with this note because a decision that was quietly deleted is one nobody can learn from.
>
> **The factual premise is false.** "Only mod-side game code" understates it badly: the SDK carries
> **1,318 files of TF2's own game code**, including the HUD, player conditions and the econ schema —
> see `docs/memory/nothing-is-closed.md#tf2-game-code-is-in-the-sdk`, written after "TF2 is closed" had been asserted
> in three places and checked in none. `docs/memory/nothing-is-closed.md` is the general form: check
> the SDK, then the shipped data, then a decompiler, before ever writing "unavailable".
>
> **The conclusion is contradicted by daily practice.** This project reads the SDK constantly and
> deliberately. `tests/Tf2DemoSalvage.SdkReference` exists solely to read it; `CLAUDE.md` instructs
> to *"read and cite freely; quoting it in comments is the point"*; and `SdkCoverageTests` generates
> its denominator from the SDK — 489 shader parameters, 66 lumps, 54 studio structures. Every
> conformance suite in the repository rests on it.
>
> **The licence worry was also relitigated and settled differently.** The owner's position is that
> the legal question is grey and not a practical concern here, and that the hard rule about
> decompilers is about **repository size**, not licensing (`~/.claude/CLAUDE.md`). Reading published
> source was never decompilation in the first place.
>
> What survives unchanged: the rule that if C++ is ever pulled in it stays behind a C ABI shim. Nothing
> in this project has needed that yet. ("Clean-room parsing of the asset formats" also survived here
> until D207 withdrew it: the project is written from the SDK, shipped data and disassembly.)

Source SDK 2013 does **not** contain the demo/net parser or renderer (`engine.dll` stays closed) — it only has mod-side game code, `tier0`/`tier1`/mathlib utilities, and compiler tool headers (`bspfile.h`, `studio.h`). So it's irrelevant to Phase 1/2 regardless.

(Superseded by D207: not clean-room.) For Phase 3 asset parsing (BSP/MDL/VTF), default is clean-room parsing from community-documented formats (Valve Developer Community wiki, cross-checked against prior art like SourceIO/Crowbar/HLLib) to avoid the SDK's license ambiguity (written around non-commercial mods requiring the base game — a standalone public tool is a gray-area fit) and to avoid pulling C++ into the codebase. Reconsider **only** if a specific format (most likely MDL/VVD/VTX skeletal animation) proves too error-prone to reverse-engineer cleanly — and if so, wrap it behind a C ABI shim like the core, don't let C++ leak into the rest of the codebase.

## D5. Corpus strategy: two different problems, not one

**Rewritten 2026-08-07.** The original version treated corpus scarcity as a single problem and rested on a factual error: it described `z1800.dem` as "~2015 era", inferred from its protocol pair. Reading the file's own string tables dates it to **mid-2020 or later** (`sum20_fire_fighter_style1`, `@20_handsome_devil`, `rglgg_medal`, Competitive Mode voice lines). Demo protocol 3 / network protocol 24 was current in July 2015 *and stayed current for years* — see `SPEC.md`. Protocol numbers tell you which decode quirks apply and nothing whatever about age.

That correction splits the problem in half, and the halves need opposite strategies.

### Modern demos (roughly 2016 onward): abundant, and we were treating them as scarce

They are freely available from demos.tf, and the owner can record new ones on demand. This is not a constraint at all, and three things follow that the old decision missed:

- **Self-recorded demos are the only source of correctness ground truth we have.** For a demo you recorded, you know what happened — map, classes, a kill at a known moment — so the parser's output can be checked against reality. Neither `z1800.dem` (nobody knows what is in it) nor fuzzing (D8 proves the parser does not fall over, explicitly not that it decodes correctly) can do this. It is the only axis that catches a decoder that runs cleanly and reports the wrong thing.
- **Two eras side by side is how version quirks get found.** One specimen cannot show which behaviours are version-gated. A second era can, by disagreeing.
- **`z1800.dem` is still a good first target**, but for a reason we had wrong. It is not rare — it is a *2020 demo broken by the July 2023 schema change*, which is precisely the failure this project exists to work around. That makes it representative of the common case, not of a historical edge case.

### Historical demos (pre-2016): genuinely scarce, and we currently have **zero**

The original reasoning here still holds. TF2's early competitive era (~2008–2010) ran mostly on live Mumble casts rather than recorded STV, no centralised archive existed before demos.tf, and sizzlingstats — which did keep demos — has been gone for years. Recovering anything from that far back depends on an individual having personally kept a file for 15+ years.

What changed is the count. We believed we had one mid-2010s specimen; we have none. **The parser currently has no historical coverage of any kind, and no test that would detect its absence.**

### Decision

- **Build against modern demos, and say plainly that this is what we have tested.** Do not let a green suite imply era coverage we do not possess.
- **Add modern specimens deliberately, not incidentally**: demos.tf for variety, self-recorded for ground truth. Each one gets an entry in `tools/corpus/manifest.json` and a regression fixture in `tests/`.
- **Date every acquired demo from its assets**, never its protocol numbers, and record the evidence in the manifest. This is cheap and would have caught the original error immediately.
- **Historical outreach stays parallel and non-blocking** (r/tf2, TF2 Discords, ETF2L/teamfortress.tv forums). Still worth doing, still not a dependency.
- **The schema-driven design (D1/D2) remains the hedge**, and the correction strengthens the case for it rather than weakening it: we now know we have no way to test the historical path, so the architecture has to be right by construction rather than by verification.
- **Prefer publicly published demos. Self-recorded ones are allowed, owner's call.** A POV demo's `client_name` header field is the recording player's name, and the string tables carry player names and SteamIDs. Committing the owner's own POV demo would bind their handle to a public repository permanently, and in LFS history at that. Public league demos carry other players' names too, but those matches were published by the league itself, so committing them exposes nothing new.
  - Format coverage needs no self-recording: ETF2L publishes POV demos (`etf2l-12025-pov-2020-07-21.dem` is one), which covers the POV-only command paths.
  - Correctness ground truth still does, since nobody knows what happened inside a public demo. Owner's position (2026-08-07): their name and SteamID are already widely published, so committing a self-recorded demo is acceptable, recorded under an altered screen name to be marginally harder to search for. `tools/corpus/local/` is git-ignored and stays available for anything they would rather keep off the repo, but it is not mandatory.
  - One technical caveat on the alias: the `userinfo` string table carries the **SteamID** next to the display name, so changing the screen name does not break the link to the account. It reduces casual searchability, nothing more. Not a problem given the owner's stated position — just do not expect more from it than it delivers.

- **The one-byte-short `dem_stop` is not a salvage fixture.** It was recorded as one; two further demos showed every TF2 demo ends that way, so it is the normal terminator (`SPEC.md`).

**Restated 2026-08-24, because D5 had framed this as a hedge against scarcity rather than as the
design.** The owner: *"the dating gap was never blocking, never was the corpus gap really, i was
going to make this with or without demo examples, and pray it worked for untested demos, because
there is plenty of information available to reverse the changes and account for them without
actually having to have a demo from every protocol, or client ever. we did most of our demo decode
work before we ever had a launch tf2 client, but it worked as soon as we passed a demo in because
the changes had all been documented online or by referencing earlier sdk's."*

That is the plan, stated before this project had a name, and it is confirmed by its own history:
the decode work was done and correct **before** a launch client was ever obtained, from published
changelogs and earlier SDK branches, and it worked the moment a real demo was finally passed in.
The corpus did not teach the parser anything it did not already know — it corroborated a design
already believed correct by construction.

So: **a demo is a specimen to corroborate the design, never an input the design depends on.** The
schema-driven read (D1/D2) is not insurance against not having one; it is the actual bet. Every
corpus and dating gap this project has filed — 12–13, 17–20/23, the un-dated recovered demos — is
notable and worth closing, but none of it has ever been blocking, and treating an open one as
blocked work is a category error the project has made before and should not make again.

## D6. Engineering practice: TDD, SOLID, DRY — applied everywhere, not just talked about

Owner's standing global preference for all work, not specific to this project, but worth stating concretely here since it should shape how Claude Code actually implements Phase 1 onward:

- **TDD**: tests come first, especially for `Tf2DemoSalvage.Core`'s decode engine (per D2, this is where the decode primitives now live — pure C#, not a separate native core). The golden-corpus regression tests in `tests/` (D5) are the outer loop — but the decode primitives (varint reader, bit reader, SendTable delta decode, string table decode) each need their own unit tests written *before* the implementation, using small hand-built byte fixtures, not just relying on `z1800.dem` end-to-end. End-to-end-only testing means a bug in an untested primitive won't surface until it happens to matter for that one demo, which is exactly the failure mode this project can't afford given how sparse the corpus is (D5).
  - **Mutation testing with Stryker.NET on every C# project** (`Tf2DemoSalvage.Core` included — per D2 there's no separate native core to carve out for Phase 1/2) — coverage percentage alone doesn't prove the tests would actually catch a bug, Stryker mutates the code and confirms the suite kills the mutants. Run it as part of the normal test-writing loop, not as an afterthought bolted on later, and treat a surviving mutant as a real gap to close (either the test is missing an assertion, or the mutated line genuinely doesn't matter and can be simplified away). If Phase 3 ever produces actual native C code (D2, last resort only), that piece would need adversarial hand-built fixtures instead, since Stryker is .NET/JS-only.
- **Static analysis on all C# projects: SonarLint + the Roslyn analyzer stack** (`Microsoft.CodeAnalysis.NetAnalyzers` at minimum, plus SonarLint's own analyzer via the Sonar for VS/Rider extension or `SonarAnalyzer.CSharp` NuGet package for CI enforcement) wired in from the first C# project, not added later — `.editorconfig` should set analyzer severities to `warning` or `error` for anything correctness-related so violations surface at build time. Treat these the same way as the mutation-testing gate: a finding is either fixed or the suppression is justified in a comment, not silently ignored.
- **SOLID**, applied concretely to this codebase's actual seams:
  - *Single Responsibility*: keep "decode bytes for protocol version X" separate from "interpret decoded entities into game-level concepts" (kills, captures, chat) — the former lives in `libtf2dem`/`Tf2DemoSalvage.Core`, the latter shouldn't know about bit-packing at all.
  - *Open/Closed*: per-protocol-version quirks (D1's "small table of documented quirks per version range") should be added as new strategy implementations, not by branching deeper into existing decode functions. A new TF2 era showing up shouldn't require touching code that already works for other eras.
  - *Liskov / Interface Segregation*: any viewer (2D or 3D) should consume a narrow playback/query interface over parsed demo data, not the raw parser internals — so Phase 3 replacing/extending Phase 2's data access doesn't ripple into parsing code.
  - *Dependency Inversion*: the C ABI boundary between `libtf2dem` and `Tf2DemoSalvage.Core` already forces this — C# code depends on the stable ABI shape, not native internals. Keep that discipline going up the stack too (CLI/viewers depend on `Tf2DemoSalvage.Core`'s abstractions, not on each other).
- **DRY**: one schema/quirk table is the single source of truth for "how does version X differ," referenced by every consumer (CLI, both viewers) rather than each reimplementing its own notion of version handling. If the same "which protocol quirks apply" logic starts getting duplicated across projects, that's a signal that abstraction needs to move down into `Tf2DemoSalvage.Core` or `libtf2dem`.

## D7. License: MIT, public repo

Public so the wider TF2 demo-tooling community (demos.tf, tf-demo-parser maintainers, etc.) can contribute schema fixes for versions the owner doesn't personally have test demos for. MIT chosen as a simple permissive default; easy to revisit if a reason to change comes up.

## D8. Fuzzing: adopted, two layers, primitives first

Accepted 2026-08-07. Full reasoning and the toolchain setup traps live in `FUZZING.md`; this entry is the decision record, not a duplicate of it.

The case rests on two facts about this project compounding. The decode primitives are hand-written at the bit level — `BitReader` and everything after it are original code with no `Utf8JsonReader`-style layer underneath that has already absorbed a decade of adversarial input. And D5 says the corpus is one demo and will probably stay that way. A fuzzer can't manufacture a 2009 demo, but it manufactures hundreds of thousands of *malformed* ones from the file already in hand, which is exactly the input class a sparse corpus never supplies. Fuzzing is therefore the second hedge against D5, alongside the schema-driven decoder design.

- **The property, at every level:** a parse either succeeds, or throws an exception this project documents as meaning "that input was not valid" — currently `EndOfStreamException` (the buffer ended mid-field), `InvalidDataException` (the bytes are structurally impossible, e.g. a varint longer than its type allows), and `ArgumentException`. An `IndexOutOfRangeException`, `NullReferenceException`, `OutOfMemoryException`, or a non-terminating loop is a defect, because a caller can't defend against those when the bytes came from a file someone downloaded. The list grows as decoders are added; adding to it is a deliberate act, not something a new decoder does by accident.
- **Two layers, because they cost different amounts.** A deterministic, seeded mutation suite runs in the normal test suite on every build — milliseconds, reproducible failures, catches obvious regressions. Coverage-guided fuzzing (SharpFuzz + libFuzzer) runs on a slower cadence and is where inputs nobody would think to write actually come from.
- **Target order:** `BitReader`, then the varint reader, then string-table and SendTable delta decode, then whole-file parse seeded with `z1800.dem`. Primitives first because a crash in one is trivially localised; a crash in the whole-file parse is not.
- **Scope limit, stated so it isn't oversold:** fuzzing proves the parser didn't fall over. It proves nothing about whether the bits were decoded *correctly*. It does not reduce the need for real demos (D5) — it covers a different axis. Correctness still comes from unit tests and golden-corpus regression.
- **Relationship to D6:** unit tests ask "right answer on input we thought of", Stryker asks "would the tests notice if the code were wrong", fuzzing asks "what happens on input nobody thought of". Three different questions; none substitutes for another.

Deliberately deferred: the *scheduled* coverage-guided workflow. The coverage-guided path itself runs locally under WSL and has been verified (805,921 executions, no crashes — see `FUZZING.md`), but the repo has no CI and no remote yet, so the job lands when CI does. There is a second reason not to rush it: against `BitReader` alone the feature count saturates after ~15,000 executions, so a scheduled long run today would burn budget and produce a green badge that proves nothing. It earns its place once targets #3 and #4 exist and the state space is actually large.

## D9. Map assets: resolved at runtime, not bundled — and no blanket "ships no assets" promise

Decided 2026-08-07, replacing the earlier README/ROADMAP line "ships no TF2 game assets," which was an over-promise made without the owner's agreement. Phases 2 and 3 genuinely need map geometry, and a tool that refuses to touch maps is useless for the corpus it exists to serve.

**Default: resolve, don't bundle.** A map is located, in order:

1. The user's own TF2 install (`.../steamapps/common/Team Fortress 2/tf/maps`, and any custom/download directories). They own the game; Valve's maps are legitimately on their disk already.
2. A local cache directory owned by this tool.
3. A source the *user* configures — a league fastdl, TF2Maps, wherever they already get maps.

This is the better engineering answer regardless of licensing. The long tail of community comp maps is unbounded and changes every season; no bundle can cover it, so a resolver is strictly more capable than shipping a fixed set. Bundling only ever solves maps we anticipated.

**Rules that follow:**

- **Never bundle Valve-authored content.** Not a legal opinion, just the one clear-cut case, and the user already has those files.
- **Community maps may be bundled case by case**, when the author's terms actually permit redistribution — recorded in a manifest naming the map, author, license, and source. Not ruled out; just not done by default and never done silently. Worth being precise here: community maps are not Valve's, but that means the copyright is the *mapmaker's*, not that it is unowned. Permission to host a map for play (which is what fastdl relies on) is not automatically permission to redistribute it inside a separate tool. Usually the author is fine with it; occasionally not; checking per map is a real research cost that scales badly. The resolver avoids the question entirely.
- **MIT covers this project's code only.** Any asset that ever does get bundled keeps its own license, stated in that manifest.
- **Prefer the TF2 `maps` directory when there is one; fall back to a tool-owned cache.** An earlier draft of this decision said never write into the game install, on the grounds that it would collide with Steam's file validation. **That was wrong** — Steam verifies files it has manifests for, and a community map is in no manifest, so validation ignores it. Community maps have lived in `tf/maps` for the game's whole life and that is where users and servers already put them. Writing there is also what a TF2 player actually wants, because the game can then use the map too.
  - Fall back to the tool's own cache when there is no TF2 install (headless analysis), the path is not writable, or the user asks for it.
  - **Never overwrite an existing map file.** This is the real hazard, and it is not Steam's: a user may have a modified or differently-versioned map of the same name, and silently replacing it destroys something we cannot restore. If the target name exists and differs from what we fetched, write to the cache and say so rather than clobbering.
- **Treat every fetched map as untrusted input** (per the global security standard): no baked-in mirror URLs, sanitize any path derived from a demo's map name before it touches the filesystem (`Path.GetFullPath` plus a prefix check — a map name is attacker-controlled text inside a demo someone downloaded), and validate what comes back before parsing it.

**Not yet decided:** whether the fetch step ships at all in v1, or whether resolution is install-and-cache only, with fetching left to the user. Decide when Phase 2 actually needs a map we do not have.

## D10. Rendering API for Phase 3: Direct3D 11 via Vortice, not DX9

Decided 2026-08-07, ahead of the work, because the question ("TF2 is a DX9 game, shouldn't the viewer be DX9?") is reasonable enough that it will be asked again otherwise.

**The premise to reject first: TF2's rendering API and ours are independent.** We are not reimplementing Valve's renderer; we are reading Valve's *data formats*. BSP brushes, MDL meshes and VTF textures are bytes on disk with no API affinity — nothing about parsing them becomes easier by matching the API the game happened to ship with. "We know DX9 works" is evidence about TF2, not about this viewer.

**Why not DX9:**

- On current Windows it frequently runs through `d3d9on12` translation anyway, so the "closer to the metal" intuition is inverted — you land on D3D12 with a translation layer in between.
- Tooling is the real cost. RenderDoc and PIX are first-class on D3D11/12 and poor-to-absent on D3D9. The first time brush geometry renders inside-out, a frame debugger is the difference between an hour and a day.
- Shader model 3 ceiling, fixed-function-era baggage, single-threaded-era design.
- Vortice's maintained surface is D3D11/12; choosing DX9 means fighting the binding library as well as the API.

**Why D3D11 rather than D3D12:** D3D12's control — manual descriptor heaps, explicit fences, resource-state tracking — only pays off when CPU-bound on draw-call submission. Phase 3.0 renders roughly 3,110 brushes and a couple of dozen player capsules (measured from `koth_harvest_final.bsp`), which is nowhere near that regime. D3D12 would cost full complexity for no gain. D3D11 also runs on any GPU from roughly 2009 onward, which in practice is broader real-world coverage than DX9, since DX9-only hardware has aged out.

**The DX9-era detail that does matter, and is not an API question:** Source's formats encode 2004 conventions — DXT1/3/5 texture compression, VMT shader parameters, and a right-handed **Z-up** world space. Direct3D's convention is left-handed Y-up, so a coordinate transform is required no matter which API is chosen. Getting it wrong is the classic "everything renders sideways/mirrored" bug. This is parsing and math work, identical under DX9 or DX11, and it should not be confused with the API decision.

Revisit only if Phase 3.x fidelity work (real models, materials, lightmaps, particles) turns out to be draw-call bound — which would be a measured finding, not an assumption, per D2's standing rule about profiling before reaching for more machinery.

## D11. Demo corpus storage: Git LFS, with the bandwidth tradeoff stated

Decided 2026-08-07 when the corpus went from one 8.9 MB file to three totalling ~131 MB. `z1800.dem` was already committed as a plain blob, so `git lfs migrate import --include="*.dem" --everything` rewrote history — cheap at 6 commits with no remote and no collaborators, painful later. Tag `pre-lfs-backup` marks the pre-migration state; integrity was verified by SHA-256 against the manifest after checkout.

**The reasoning first offered for this was wrong and is recorded so it is not repeated.** The initial argument was git's "every version of every file, forever". Demos are write-once artefacts — a recorded demo is never edited — so there is only ever one version and that multiplication never happens. The owner caught this.

The arguments that actually hold:

- **GitHub refuses any single file over 100 MB in normal git.** This is the decisive one. Our SourceTV demo is 75.6 MB for a 30-minute match; a 40-minute STV demo clears 100 MB and then simply cannot be committed at all. LFS raises the per-file ceiling to 2 GB.
- **Clone cost falls on everyone.** Without LFS a contributor who only wants the C# code still downloads every demo byte. With LFS they get ~130-byte pointers and fetch blobs on demand.
- **The corpus is meant to grow** (D5), and compressed binaries do not delta-compress, so repository size is simply the sum of file sizes.

**The tradeoff pointing the other way, stated because it may reverse this decision later:** on a *public* repository, LFS bandwidth is billed to the repository owner — 1 GB/month on the free tier, paid beyond. Ordinary git clones cost the owner nothing. If this repository ever attracts real traffic, LFS becomes the more expensive option, and the demos should move to release assets or a fetch-on-demand model with checksums in `manifest.json`. That is a volume problem, not a correctness one, and can be decided when it happens.

**Practical consequence:** anyone cloning needs `git lfs install` first, or the `.dem` files arrive as pointer stubs. `git lfs checkout` restores them if that happens — as it did during this migration.

## D12. Property-based testing with CsCheck, alongside the existing gates

Adopted 2026-08-08. CsCheck 4.8.0, Apache-2.0, actively maintained (the NuGet registration index confusingly reports a `3.0.0-rc4` prerelease line as "latest" — 4.8.0 is the current stable).

**The gap it fills is not decoder bugs. It is fixture bugs.** By this point in the project the least reliable part of the test suite was the hand-written fixtures, not the code they tested. Real examples, all found the hard way: a byte-aligned message appended to another so the reader consumed a type field spanning the padding; forgetting that trailing zero padding decodes as `net_NOP`; an expected value computed wrongly by hand; and an assertion (`ShouldNotContain("#     1")`) that could never match anything and so passed regardless.

A round-trip property has no hand-computed expectation to get wrong: encode an arbitrary value, decode it, require what came out to equal what went in.

**Honest limits, measured rather than assumed.** A fault was injected into `VarInt` (6-bit groups instead of 7) to check the properties actually detect faults. They did, shrinking to a minimal case and printing a reproducible seed. But **the existing hand-written tests caught it too**, with 14 failures. For a fault that breaks every value, both approaches work.

The advantage is narrower than the sales pitch: faults that break only *some* values. Hand-written tests check chosen points — 0, 1, 127, 128, 300, `uint.MaxValue`. A bug at exactly 2^28, or in 64-bit values with bits set in both halves, sits between those points and is found by a generator rather than by taste. Shrinking and seed reproduction are real conveniences on top, not the reason.

**How it relates to what already exists**, since four testing mechanisms now sound redundant and are not:

| Mechanism | Question it answers |
|---|---|
| Unit tests | Right answer on input we thought of? |
| **CsCheck properties** | **Right answer across the whole input space?** |
| Stryker (D6) | Would the tests notice if the code were wrong? |
| SharpFuzz (D8) | Does it survive input nobody would write? |
| Corpus tests (D5) | Does it work on bytes TF2 actually produced? |

CsCheck largely supersedes D8's *deterministic* layer, which is a hand-rolled and worse version of the same idea — seeded random buffers with no shrinking, reporting only that one of two thousand cases failed. The coverage-guided layer is unaffected: libFuzzer explores toward new code paths, which property generators do not.

**Scope for now:** `BitReader` and `VarInt` only, as a proof. Extending it to the codecs is worth doing — a generated-schema round trip would have caught the 16-versus-17-bit flags error immediately — but each codec needs an encoder written from the format description, which is real test-only code to maintain. Decide per codec rather than as a sweep.

**One integration note:** SonarAnalyzer does not recognise `Gen.Sample(...)` as an assertion and raises S2699. Suppressed at class scope on property-test classes, with the reason inline, rather than project-wide — S2699 is worth keeping for ordinary tests.

## D13 — the mutation gate runs incrementally during work, fully before a merge

`dotnet stryker` with no arguments mutates everything: roughly 865 mutants, **26 minutes**. That
is the wrong cadence for iterating, and running it repeatedly is how a session ends up with
three contradictory scores in one afternoon.

**During work:**

```bash
dotnet stryker --since:main
```

Only mutates files that differ from `main`, including uncommitted changes. On a clean tree it
tests nothing and reports "unable to calculate a mutation score", which is the correct answer
rather than a failure. The floor is about **7 minutes** — Stryker always builds and runs the
full suite once before it can diff, so this never becomes instant.

**Before a merge:** the full run, once, with nothing else touching the repository.

Two things that cost time before they were understood:

- **The target must be a branch name or a full SHA.** `--since:HEAD~3` fails, and it fails
  *after* doing all the work — fifteen minutes in, at report generation. `stryker-config.json`
  sets `since.target` to `main` so the bare `--since` flag works; Stryker's default target is
  `master`, which does not exist in this repository.
- **Never run the gate against a tree that is still being edited.** Stryker builds and re-runs
  against the working tree, so concurrent edits corrupt coverage collection. Two runs on
  2026-08-08 reported 92.93% and 82.56% for this reason; the second claimed entire files were
  uncovered and finished in eight minutes instead of twenty-six. Both were noise, and one of
  them triggered a full pass of unnecessary work. The undisturbed runs that day were 98.12% and
  99.57%.

**The score is not a target to chase, and 80 is a floor.** `break` stays at 80. Not because the
number is sacred, but because it works in both directions: there is nothing to gain from
driving it higher, and a suite that cannot hold 80 is saying something real about the code
rather than about the threshold. Dropping below it is a smell to investigate, not a setting to
adjust.

Two things not to do, which matter more than the number:

- **Don't trace dead ends.** A survivor that turns out to be equivalent, or in code whose
  behaviour nothing depends on, is finished the moment that is established. Write the one-line
  reason and move on. Chasing it further is time spent proving something already known.
- **Don't write tests for tests' sake.** A test that exists to kill a mutant, rather than to
  pin behaviour someone depends on, is a change-detector — it fails on every future refactor
  and catches nothing. Rewriting production code so a mutant dies is the same mistake wearing a
  disguise; `IsSupported` was rewritten today and was borderline.

This is D6's "read the survivors, not the score", meant literally.


## D14 — the corpus stores one demo per map, not every demo

Nine modern demos.tf files arrived on 2026-08-08 and all parsed end to end. Three were kept and
five were recorded by hash only, in `manifest.json` under `verifiedButNotStored`.

**Why not all of them.** Git LFS on the free tier allows 1 GB of storage and 1 GB of bandwidth
per month. The stored corpus is now ~316 MB; keeping all eight would have reached ~660 MB, and
every fresh clone spends that against the same monthly allowance. Two clones would exceed it.

**Why that costs little.** Test value here is per-map and per-quirk, not per-file. A second
`cp_sunshine` demo from the same platform in the same week exercises the same entity mix, the
same message types and the same schema shape as the first. What earns storage is a new map, a
new era, a new point of view, or a new platform.

**What the recording preserves.** Hash, size and the decode result for each unstored file, so
the claim "these parse" stays auditable and any of them can be re-identified if it surfaces
again. The owner holds the files locally.

This does not relax D5. That gap is **pre-2020 demos**, and none of these are — they are all
modern. Nine modern files decoding proves generality across maps and platforms, and says
nothing about whether the parser handles a 2013 build, because no such file has ever been seen.


## D15 — the mutation gate runs at most once a day, never per change

Owner's call on 2026-08-08, after three consecutive full runs cost about two and a half hours
between them: **stop mutating every time.** Once a day is the cadence. The suite is already
large and still growing, and an hour of waiting between touching code does not work.

**The arithmetic.** A full run is now **43-48 minutes** against 505 tests and ~1,300 mutants,
up from 22 minutes earlier in the same project. It scales with tests times mutants, so every
feature makes it worse. Three runs in one evening produced 92.79% -> 97.34% -> 99.37%, and the
second and third told us progressively less for the same cost.

**What to run instead, during work:**

```bash
dotnet stryker --since:main
```

Per D13. It mutates only what changed, and its floor is about seven minutes because Stryker
always builds and runs the suite once before it can diff.

**When the full run is worth it:** once a day, or before a milestone — not before a merge, and
never repeatedly in one session to watch a number climb. That last one is the trap this decision
exists to prevent. `break` stays at 80 (D13); a full run confirming 99% is not more valuable
than the hour it costs.

### In CI it becomes a schedule, not a trigger

Direction, not yet settled: when this reaches CI the full gate is a **scheduled** job like the
fuzzer — weekly, or daily early in the morning — rather than anything attached to a push or a
pull request. Same reasoning as above, amplified: a 45-minute job on every push is worse in CI
than locally, because it blocks nothing useful and burns runner minutes on a number that moves
slowly.

Exact cadence to be decided when the workflow is written. What is decided is the shape:
scheduled, off the critical path, and reported rather than gating.

### A ceiling worth knowing about

**444 mutants are removed before testing** — Stryker's safe mode drops mutations it cannot
compile, and this codebase is full of `ref struct BitReader` parameters its instrumentation
cannot wrap. That is roughly a quarter of all mutants, concentrated in the decode core.

So the headline score covers **less of the parser than it appears to**. The number is honest
about what it measured and silent about what it could not reach. Treat a high score as evidence
about the tested subset, not about the decoder as a whole — the corpus differential in
`tools/differential/` is what actually covers the decode paths, and it runs in seconds.


## D16 — JSON Lines is the machine-readable output, and the scan is shared

Phase 1 names two outputs: a readable text dump and JSON Lines. Both exist now, and the pairing
is deliberate — the text dump is for a person deciding whether a demo is intact, the JSON Lines
file is for anything that wants to compute over it.

**One object per line, never pretty-printed.** That single rule is the reason to choose the
format: a consumer can `grep` for a player, pipe to `jq`, or stream a 120,000-event demo without
holding any of it in memory. A record split across lines breaks all three at once, so the writer
is configured so it cannot happen rather than merely avoiding it.

**Fields keep their types.** A boolean is `true`, not `"False"` — the latter is a trap in every
language whose truthiness rules differ from C#'s. Numbers are numbers, so a consumer comparing
`damageamount` against a threshold does not parse a string first.

**Event fields keep raw ids rather than resolved names.** The text dump resolves them because a
human reads it; this format is joined against the `player` records instead, which is what a
consumer would want anyway and avoids baking one interpretation into the data.

### The scan is shared, not duplicated

Both writers now use `DemoScan`, which walks the packet stream once. Decoding is the expensive
part of reading a demo, and the writers want different slices of the same messages — scanning
per writer would make cost scale with the number of output formats, which is the wrong thing to
scale with. It was already wrong once inside the text dump, when the player section added a
second pass.


## D17 — SQLite export is removed, not deferred

**Withdrawn entirely on 2026-08-10, at the owner's instruction: "remove sqlite output from the
roadmap completely its not needed idk where it even came from honestly."** It is gone from
`ROADMAP.md` and `managed/README.md`. Nothing was ever built, so there is no code to remove.

**Where it came from, since the owner reasonably did not recognise it:** the original `ROADMAP.md`
draft, written in the planning conversation before any code existed. It was the planner's
suggestion, not a requirement the owner stated, and it survived this long purely because it was
written down — which is the failure mode a roadmap invites. The and/or phrasing ("JSON Lines
and/or a per-demo SQLite file") was doing real work, and nobody chose.

The reasoning below is kept as the record of why it was never built. D18 supersedes the whole
question: the trace is the primary deliverable, and per that decision **the demo is its own best
archive** — a `.dem` is bit-packed, so any derived format is larger than the thing it came from.
Derived formats exist for *reading*, not for keeping.

`ROADMAP.md` §3 lists "JSON Lines **and/or** a per-demo SQLite file". The and/or was always
there; this records the choice.

**Not building it now, because it would buy nothing.** A full demo's JSON Lines output is about
10,000 lines — header, players, chat, events. That is small enough to `grep`, load whole, or
pipe to `jq`. SQLite would hold the same data in a heavier container, and add a dependency and a
schema to keep in step with the decoders for no capability gained.

**The trigger is entity state, not a checklist.** Entity positions per tick are roughly 14.8
million entity updates and 94 million property values per demo. As JSON Lines that is gigabytes,
and answering "where was this player at tick 40,000" means scanning all of it. With an index on
`(tick, entity)` it is immediate — which is precisely what the Phase 2 viewer needs to scrub a
timeline, and the first thing that genuinely cannot be served by a streamed text format.

So the condition is **"something needs random access by tick"**, and the natural moment is when
entity snapshots start being exported at all. Building it before then means maintaining a schema
for data nobody queries.

Worth stating plainly because the pull was real: the roadmap named SQLite, Phase 1 felt
incomplete without it, and "the doc says so" is not a reason to build something.


## D18 — the primary output is a Quake-style trace, not a summary

**Correction to D16 and to the scaffold's framing.** `ROADMAP.md` §3 said "a Quake-style
readable text dump, plus JSON Lines and/or a per-demo SQLite file", and the JSON and SQLite half
of that came from the pre-code planning conversation rather than from a stated need. Working
through it as a checklist produced a summary dump and a JSON Lines writer before anyone asked
what the output was actually for.

**What was actually wanted:** the output a Quake demo parser produces, with TF2 content.

### What that format is

`lmpc` — the Quake tool that decompiles a `.dem` to text *and compiles it back* — writes
block-structured source. Its decompiler emits keywords (`block`, `time`, `print`, `stufftext`,
`setangle`, `serverinfo`, `spawnbaseline`, `temp_entity`, …) with `{`, `}` and `;` from its
grammar. So a decompiled demo is a linear stream of blocks, each holding that frame's messages,
each message a keyword with fields.

`DemoTraceWriter` produces the same shape with Source names:

```
block dem_packet tick 14 {
    net_tick tick 12742 frametime 0.015000;
    svc_updatestringtable;
    svc_packetentities delta 1 updated 27 bits 1566;
}
```

### Why a trace beats a summary here

**Aggregates hide position, and position is the whole point when a demo is damaged.** "3,412
game events" says nothing about where a stream stopped making sense; a block ending in `stopped
after N bits` says exactly. So anything the reader cannot finish is reported **in place** rather
than omitted, and commands carrying no messages still get a block — a trace that skipped what it
could not read would describe a healthier file than the one on disk.

### On archiving, which is where JSON and SQLite really came from

**The demo is its own best archive.** A `.dem` is bit-packed; any text or JSON expansion of the
same content is larger, and complete entity state as JSON Lines would be gigabytes against a
39 MB demo. Nothing here should be built on the premise that a derived format preserves a demo
better than the demo does. What derived formats are for is *reading* — by a person, or by a
tool — not keeping.

The summary dump and the JSON Lines writer both stay: the summary answers "is this demo intact"
at a glance, and JSON Lines is a reasonable machine format for tools that want one. Neither is
the primary deliverable.


## D19 — old demos need old binaries, not old source

Researched 2026-08-09, after the idea came up of building TF2 from source to record a
period-correct demo and close D5's corpus gap.

**It does not work, and the reason is worth keeping** so nobody spends a weekend on it.

### The protocol history

| Era | Engine branch | Network protocol |
|---|---|---|
| 2007–2009 | Source 2007 | pre-15 |
| 2009–2011 | Source 2009 | 15–16 |
| Oct 2011–2013 | Source MP | 18–23 |
| 2013–present | Source 2013 MP, then the TF2 branch | **24** |

Every demo in the corpus is protocol 24. The untested range is 15–23 and earlier.

### Why source does not help

Valve released TF2's client and server code officially on **18 February 2025**, explicitly so
modders need not use leaked material. That release is **TF2-branch code** — building it produces
a modern client, which records protocol 24 demos. The same is true of Source SDK 2013.

The 2020 leak is no better: it is 2017–2018 code, also Source 2013 era, also protocol 24. So the
leaked dump does not solve this problem either, quite apart from being material this project has
no business sourcing.

**Valve has never released engine source for the 2007, 2009 or MP branches.** There is no build
path to those protocols, from official code or otherwise.

### What would actually work

An old **binary**: an archived TF2 client from the relevant era, or an old depot manifest via
Steam's `download_depot`. Recording a demo then needs only a client that runs, not code that
compiles.

### The consolation

The four protocol-conditional rules in the message layer (see `SPEC.md`) sit exactly on these
era boundaries: the replay flag at >15, the 16-byte map hash at >17, `svc_Prefetch`'s width at
>22, varint lengths at >23. **All four are implemented.** So the parser is built for those eras
and merely untested against them — which is a different and much better position than being
unprepared.


### D19 addendum — a concrete route to a 2009 client exists, and is parked

Two archive.org leads were checked on 2026-08-09.

**The retail DVD (`tf2-2009`) is the wrong shape.** It is a Russian retail disc: `Setup.exe`
plus `.sid`/`.sim`/`.sis` Steam Installation Data. Those packages are Steam-encrypted, and the
installer hands them to Steam as a local cache before Steam authenticates and **updates to
current**. The disc saves a download; it does not pin a version. Running it produces modern TF2.

**The Steam 2 depot archive is the right shape.** `steam2dats-part1` holds pre-SteamPipe depot
data dated 2004–2009, including:

| Depot | Contents | Size |
|---|---|---|
| 441 | Team Fortress 2 Content | 4.05 GB |
| 442 | Team Fortress 2 Materials | 628 MB |
| 443 | Team Fortress 2, further content | 197 MB |
| 217 | Multiplayer Orange Box Binaries — the engine | — |

That is a 2009 client in extractable form rather than encrypted retail packages.

**Parked, on cost.** Assembling it needs the depot chunks, the ~30 GB of Steam content blobs in
`steam2dats-meta`, and Steam 2-era extraction tooling this project has no familiarity with. It
is a preservation exercise in its own right, measured in days, with no guarantee of a client
that launches offline.

**Recorded because the position improved.** D19 previously said no build path existed to
protocols 15–23. That is still true of *source*, but a path to a period-correct *binary* now has
a name and a location. If closing the era axis ever becomes the priority, this is where to start
rather than from nothing.


### D19 second addendum — a prebuilt 2009 client exists, and closing the era axis is the priority

**Priority correction, owner-stated 2026-08-09:** closing the era axis *is* the point of the
project. Earlier notes here treated it as a background concern to be picked up if convenient,
and ranked parser work above it. That was wrong and is corrected: work that gets a
pre-2013 demo into the corpus outranks feature work on the parser.

**And it turns out to be cheap.** `archive.org/details/team-fortress-2-3862` is Team Fortress 2
build **3862, dated 4 June 2009** — "fully functional, uses the original .GCF contents" — as a
single 3.9 GB zip. Its directory was verified before downloading, by range-requesting the zip's
central directory and reading the file list:

```
team fortress 2/hl2.exe              launcher
team fortress 2/bin/engine.dll       the 2009 engine
team fortress 2/tf/bin/client.dll    game DLL, and therefore the 2009 SendTables
team fortress 2/tf/maps/             500 entries
```

A complete extracted install. **No depot extraction, no Steam 2 blobs, no retail decryption** —
the route recorded in the first addendum is superseded and should not be attempted.

**Why the game DLL is the part that matters.** `client.dll` and `server.dll` define the `DT_`
send tables, so they determine the entity schema and the protocol a recording announces. Old
binaries with modern content would still record an old-protocol demo; old binaries are the whole
requirement.

**Recording it:** launch `hl2.exe -game tf -insecure -novid -console`, then `map cp_dustbowl`
and `record`. Two likely obstacles, both ordinary: the archive carries no `steam_appid.txt`, so
one containing `440` may be needed beside `hl2.exe`; and a 2009 engine expects 2009 Steam API
interfaces, for which Steam in offline mode is the usual answer. Extract outside the Steam
library so nothing tries to update it.

**What it would settle.** A protocol 15 demo exercises all four protocol-conditional rules on
their old side simultaneously — every one currently implemented from reading the reference
parser and never executed against real data. See `SPEC.md` and the alignment tests in
`OldProtocolTests`, which prove internal consistency and nothing more.


### D20 — the protocol boundary list comes from Valve, and it is longer than this parser implements

Until 2026-08-09 this project treated its four protocol-conditional rules as the complete set,
inferred from reading `demostf/parser`. They are not the complete set, and the authoritative list
was available the whole time: **`common/proto_version.h`**, still shipped in the current TF2 SDK
(`alliedmodders/hl2sdk`, branch `tf2`) precisely because the live engine still reads old demos.

Every constant in it is a demo-backward-compatibility boundary, annotated with what changed:

| Constant | Annotation | Implemented here |
|---|---|---|
| `PROTOCOL_VERSION 24` | current | — |
| `PROTOCOL_VERSION_23` | `NET_MAX_PAYLOAD_BITS` went away | yes — varint table lengths |
| `PROTOCOL_VERSION_22` | sound index bits used to = 13 | yes — `svc_Prefetch` width |
| `PROTOCOL_VERSION_21` | before the special DSP shipped | no |
| `PROTOCOL_VERSION_20` | old-style dynamic model loading | no |
| `PROTOCOL_VERSION_19` | post-Halloween sound flag extra bit | no |
| `PROTOCOL_VERSION_18` | pre-Halloween sound flag extra bit | no |
| `PROTOCOL_VERSION_17` | MD5 in map version | yes — 16-byte hash vs 4-byte CRC |
| `PROTOCOL_VERSION_REPLAY 16` | replay shipped to public | yes — `svc_ServerInfo` replay flag |
| `PROTOCOL_VERSION_14` | create string tables compression flag | **yes, added on discovering this file** |
| `PROTOCOL_VERSION_12` | (unlabelled) | no |

**Read the convention before using the table.** Each constant names the last build *without* the
change, not the build that introduced it: `PROTOCOL_VERSION_17` is "MD5 in map version" and the
MD5 appears at 18. The four pre-existing rules independently confirm this reading, which is what
makes the entries for 14 and 12 usable rather than ambiguous.

**Why 14 was fixed immediately and the others were not.** String tables are load-bearing —
`svc_CreateStringTable` is not skippable, and reading a flag bit that was never sent shifts every
table and everything behind it. And it is on the era axis rather than hypothetical: **TF2 shipped
on the Orange Box engine in October 2007, which is pre-15**, so TF2's own 2007–2008 demos have no
flag there. The remaining unimplemented boundaries (21, 20, 19, 18) are all sound-related, in
messages this parser steps over rather than interprets, so they cost nothing until sounds are
decoded. 12 is unlabelled and needs its own investigation.

**Confirmed against a real client the same day.** The 2009 build recorded per D19 reports:

```
Protocol version 15
Exe version 1.0.5.9 (tf)
Exe build: 13:52:56 Jun  4 2009 (3862) (0)
```

Protocol 15 sits above the compression-flag boundary and below the other four, so a demo from it
exercises the replay flag, the CRC, the prefetch width and the fixed table lengths **all at once**
— every rule this project had written from reading someone else's parser and never executed.
It does not reach the 14 boundary; that one stays theoretical until a 2007–2008 demo turns up.

**Standing consequence:** when a protocol-conditional rule is needed, check `proto_version.h`
first. It is a short file, it is authoritative, and it enumerates the boundaries rather than
leaving them to be discovered one desynchronisation at a time.


### D21 — the era boundaries stay open, and a demo is cheaper than more research

After B17 and B18 both landed with an unverified boundary somewhere in protocols 16–23, a pass
was made at pinning them from changelogs, SDK branches and Valve documentation. Recording what
it produced, because the negative result is worth as much as the positive one.

**What worked: bracketing `DPT_VectorXY` across SDK branches.** `alliedmodders/hl2sdk` keeps one
branch per game, each frozen at that game's release, so the presence of a symbol dates it:

| Branch | Era | `DPT_VectorXY` |
|---|---|---|
| `episode1` | 2006 | no |
| `orangebox` | 2007–2009 | **no** |
| `l4d` | Nov 2008 | yes |
| `l4d2`, `swarm`, `portal2`, `csgo`, `sdk2013`, `tf2` | 2009+ | yes |

**This shows the change is engine-branch-driven, not TF2-version-driven.** `VectorXY` entered the
engine line with Left 4 Dead in late 2008, yet the June 2009 TF2 demo does not have it — because
TF2 was still on the Orange Box branch and did not inherit it until it was moved onto a newer
one. So the TF2 protocol boundary is whenever *TF2 changed engine branch*, which is not the same
question as when the feature was written, and is why searching for the feature's introduction
date cannot answer it.

**What did not work.** The Valve Developer Community sits behind a proof-of-work anti-bot
challenge that plain fetching cannot read, and the pages that would carry a protocol table
(`DEM (Source 1)`) are empty. TF2's patch notes do document protocol bumps — the 119th update
retrospective states "Added backward compatibility code to allow demos recorded with protocol 12
to continue to be playable under protocol version 13" — which proves the changelog route is
viable in principle, but no note covering the 15→24 span surfaced in this pass.

**Decision: leave both boundaries open and stop looking.** Justified by the failure mode rather
than by the difficulty. A wrong boundary on either rule wrecks the decode immediately and
visibly — 11,002 unreadable packets, a schema that dies mid-payload — so a protocol 16–23 demo
would announce the correct answer within seconds of being added, and until one exists neither
boundary can be wrong in a way that matters.

**Consequence for corpus priority.** The most valuable acquisition is no longer "anything older"
but specifically **one demo in protocols 16–23**, which would settle B17 and B18 together. A
2007–2008 launch-era client (protocol 14) remains valuable for a different reason: it is the only
thing that would exercise the string table compression rule from D20.

#### D21 outcome, 2026-08-10 — the demo was cheaper, and it settled both

A June 2011 client (build 4604) recording at **protocol 16** was obtained and settled B17 and B18
together, exactly as this entry predicted, within minutes of being decoded. Six-bit message type
and current `SendPropType` numbering, both at 16, so **both boundaries are 15→16** — the value the
code had guessed. The research pass that preceded this produced no answer in a day; the demo
produced two in seconds.

**The general lesson is the one this entry already stated, now with a measurement behind it: for a
rule whose failure is loud, a specimen beats research.** Not because research is useless — the SDK
branch bracketing above is still the reason we understand *why* the boundary is where it is — but
because a specimen answers the question the parser actually asks.

**One of this entry's own quotes turned out to be evidence.** It cites a TF2 patch note about
"backward compatibility code to allow demos recorded with protocol 12 to continue to be playable
under protocol version 13", noted at the time only as proof the changelog route was viable. The
launch client turned out to record at **protocol 11**, not the 14 assumed here, so protocols 12
and 13 sit in a five-month window between October 2007 and March 2008 — and that patch note is
independent confirmation that both existed and are consecutive. It was in hand before the demo
was, and was not recognised as an answer because it was being read for a different question.

**Corpus priority now:** protocols **12–13** (Oct 2007 → Mar 2008) and **17–23** (Jun 2011 → Mar
2013). Both windows are narrow enough that `bin/engine.dll` dating (D30) makes candidate triage
cheap.


### D22 — the trace reaches the command line, and the CLI gets its own tests

`DemoTraceWriter` had been the primary output since D18 and was unreachable from the tool: the
CLI only offered the summary dump. Fixed — `-t` traces, `-j` writes JSON Lines, `-e` and
`--entity-limit` control entity expansion.

**Argument parsing moved out of `Program` into `CommandLine`, and the CLI got a test project.**
It had none. That is the wrong surface to leave untested: parsing is where a command-line
program is quietly wrong most easily. An option that consumes the wrong number of arguments
shifts everything behind it, and a flag that silently loses to another produces the wrong output
with no complaint — neither is reachable from a test that only inspects a successful run's
output. Both are now pinned, and both were verified by sabotage rather than by having been
written down: removing the cursor advance after `-o` fails exactly one test, and removing the
`--entity-limit` implication fails exactly one other.

**`--entity-limit` implies `-e`.** Asking for a limit without asking for entities describes a
run that would do nothing with either, so reading it as a request for both is the interpretation
that cannot be a mistake.

**Progress redraws on change, not on a clock.** A 120,000-command demo reports progress hundreds
of times per visible percentage point. A time-based throttle would make the output depend on
machine speed — the same demo producing different bytes on different runs — which is precisely
what makes a test unfalsifiable. Two reports that render identically are indistinguishable to a
reader, so dropping the second costs nothing and keeps the behaviour deterministic and testable.
The bar draws only to standard error and only when it is not redirected, because standard output
may be where the trace is going.


### D15 addendum — the mutation run is now 1h29m, not 26 minutes

D15 recorded a full run at roughly 865 mutants and **26 minutes**. Measured again on 2026-08-09:
**1 hour 29 minutes**. The suite has grown by hundreds of tests and the corpus from three demos
to eight, and corpus tests dominate — every mutant re-runs them.

That changes the cadence advice rather than the decision. Once a day was already the rule; at
ninety minutes it is firmly a background or overnight job, and `--since:main` during work is no
longer a nicety. Whatever CI schedule this lands on should assume an hour and a half, not half
an hour, and it should not gate a push.

Worth noting for whoever tunes it: the cost is corpus tests, so `mutate` globs narrowed to the
file under change would cut it sharply — but see `tests/STRYKER-NOTES.md`, those globs are
project-relative and a wrong one reports a clean run rather than an error.


### D23 — corpus work is cached per process, and the measurement that found it

The core suite ran in 36 seconds and a full mutation run took 1h29m. Both were dominated by the
same thing: **tests re-deriving the same facts from the same eight demos, over and over.**

Three caches now live in `Corpus`, keyed by demo path: the parsed header, the parsed schema, the
`userinfo` roster, and the first 400 entity-snapshot headers. Suite time went **36s to 13s**, and
the whole solution now runs in under 19 seconds.

**The mutation-run saving is larger than the suite saving, and that is the actual point.** A
static cache lives for the life of a test host, and Stryker reuses a host across many mutants —
so the first mutant pays for the walk and the rest are free. The 36-to-13 figure understates it.

**How it was found, because the first attempt was wrong and cost an hour.** Timing each test
class separately said schema parsing dominated, so schemas were cached first — and the suite went
from 36s to 34s. That inference was wrong twice over: each per-class run carried about two
seconds of host startup, and xUnit runs classes in parallel, so a sum of per-class times says
nothing about wall clock. Per-test durations from the detailed logger showed the real shape in
one command: four tests in `CorpusPlayerTests` at 6–12 seconds each, all rebuilding the same
roster, and tests within a class run *sequentially* so they did not even overlap.

**Lesson worth keeping: measure the thing you are going to change, at the granularity you are
going to change it.** Per-class timing was the wrong instrument for a per-test problem.

**What is deliberately not cached.** Demo bytes — the corpus was 305 MB when this was written (it is now 20 MB, D31) and Stryker runs several
hosts at once, which would trade a time problem for a worse memory one. `EntityDecoder` — it is
stateful by design, since a delta update's class comes from the snapshot the entity entered on,
so a shared one would let one test's entities answer another's questions. And snapshot *bodies*,
which are `ReadOnlyMemory` views over the demo bytes and would pin the whole corpus by the back door;
only the scalar header fields are kept.

**A cap with teeth.** `FirstSnapshots` holds 400 per demo and *throws* if asked for more, rather
than quietly returning a short list. The tests that use it now assert the result is non-empty
per demo as well — B20 was precisely a helper that silently yielded nothing while every test
built on it kept passing, and a cache is a new place for that to happen.

### D24 — a faster suite recalibrated the mutation tool, and timeouts score as kills

Two findings from the 2026-08-09 mutation work, sharing one theme: **the number moved for a
reason that was not quality.**

#### Timeouts count toward the score

Verified by arithmetic rather than assumed, against the complete run of 2026-08-09 04:54:

```
Killed 662, Timeout 134, Survived 59, NoCoverage 76   -> Stryker reported 85.50%
(662 + 134) / (662 + 134 + 59 + 76) = 796 / 931 = 85.50%   correct
```

The formula is `(Killed + Timeout) / (Killed + Timeout + Survived + NoCoverage)`. A timeout sits
in the numerator beside a real kill, and a timeout is **never** evidence a test detected
anything — no assertion failed, something merely failed to finish.

| | score |
|---|---|
| headline | **85.50%** |
| floor, timeouts counted against | **71.11%** |

Three files whose perfect score is mostly unknowns:

| file | killed | timeout | headline | floor |
|---|---|---|---|---|
| `ChatMessage.cs` | 9 | 25 | **100.0%** | 26.5% |
| `NetMessageReader.cs` | 10 | 20 | **100.0%** | 33.3% |
| `StringTableCodec.cs` | 33 | 32 | **100.0%** | 50.8% |

#### Those timeouts are artifacts, not hangs

Classified by mutation kind. Genuine infinite loops would cluster in loop conditions; these do
not. `ChatMessage`'s land on guard clauses and ternaries — `if (body.Length <= HeaderBytes)`,
`if (end < 0)` — which cannot loop. Twelve of twenty-five are equality mutations on branch
conditions.

So the timeout status is **measurement noise**: each of those mutants is really a Killed or a
Survived that went unobserved. The true score is somewhere in 71-86% and is currently unknown.

#### The mechanism: our own optimisation moved a measurement

Stryker records a **per-test** baseline. During the baseline run the first test pays the cold
corpus walk and every later test is fast, so most tests carry a small recorded time. In a mutant
host — fresh, cold cache — whichever test runs first pays that walk, and if its baseline was
small it is recorded as a timeout.

Evidence: the timeout count doubled, 63 to 128, across exactly the corpus-caching commit (D23),
concentrated in the files corpus tests walk.

**The generalisation worth keeping:** the optimisation broke nothing. It recalibrated a tool that
derives thresholds from observed timing. Same family as the VsTest false-green recorded in
`tests/STRYKER-NOTES.md`.

#### Rules adopted

1. **Report two numbers** — headline and floor. When they bracket a wide range, the true figure
   is unknown whatever the headline says.
2. **Never tune `additional-timeout` to move a score.** Raise it once to learn what the timeouts
   resolve to, then lower it again. Measured cost of 5s to 30s: 25 extra seconds per hanging
   mutant, roughly 10-15 minutes of wall clock here.
3. **Judge a timeout change by what the timeouts became**, not by the count. A `Timeout ->
   Survived` is a real gap the short threshold had been scoring as a kill.
4. **Prefer fixing the cause to widening the window.** Warming the corpus cache outside any
   test's timer — a module initializer or assembly fixture — makes the cost independent of which
   test runs first, which is the actual defect.

#### Checked and cleared

Does caching blunt mutation detection, given only the first test executes a cached computation?
No. The mutation is baked *into* the cached value, so downstream assertions still fail on wrong
data, and `GetOrAdd` does not cache exceptions.

### D15 second addendum — cadence, and why this project is the slow one

Every other project the owner mutates finishes in 10-20 minutes. This one exceeds 90.

**The corpus is the entire difference.** Others mutate against small synthetic fixtures; this one
carried 305 MB of real demos when this was written, and its strongest tests are corpus tests, so every mutant touching
decode code re-walks eight files.

**A trade, not waste.** Those tests found B12, B17, B18 and B20. Removing them would match the
other projects' runtime and stop catching the defect class this project exists for.

- **During work:** `--since:main`.
- **Full run:** weekly or pre-milestone, overnight, never gating a push.
- **CLI project:** 52 seconds. Run freely.

### D25 — the test project splits along the pure/stateful seam

Owner decision, 2026-08-09. The seam already exists in the layout: eleven corpus-backed files
(`Corpus*Tests.cs` plus `Corpus.cs`), everything else synthetic. Two stragglers mix them —
`Differential/HeaderDifferentialTests.cs`, and the single corpus test in
`Text/DemoJsonLinesWriterTests.cs`.

| Project | Contents | Cadence |
|---|---|---|
| `Tf2DemoSalvage.Core.Tests` | synthetic fixtures only | daily, minutes |
| `Tf2DemoSalvage.Corpus.Tests` | the eleven corpus-backed files | weekly, overnight |

Shared helpers (`BitWriter`, `GameEventFixtures`) move to a `TestSupport` project referenced by
both and never mutated.

**The daily run must scope `mutate` to the pure files.** Otherwise every mutant reachable only
through corpus tests reports `NoCoverage`, which counts against the score, producing a
meaningless low number whose obvious "fix" is lowering the threshold.

Candidate pure set: `Primitives/*`, `SchemaFlattener`, `SendPropDecoder`, `SendTableParser`,
`PropertyValue`, `DemoHeader`. Stateful, therefore weekly: `NetDecodeState`, `NetMessageReader`,
`StringTableCodec`, `EntityDecoder`, `EntityTracker`, all of `Text/`.

**The guard, and the first version of it was wrong.** "Assert NoCoverage is near zero" cannot
detect a bad glob: an unmatched file generates no mutants at all, so it never enters any status
bucket and NoCoverage stays zero *because* the file was skipped. Caught by an outside reviewer.

The working guard **asserts the set of files in the report equals the expected pure set**.
Stryker lists only what it mutated, so a missing entry names the offending glob. A mutant count
also works, but cannot say which of six globs was wrong.

Failure modes are asymmetric, which is why a guard is needed: every glob wrong yields zero
mutants and a loud error; *one* glob wrong yields a real run and a plausible percentage covering
five-sixths of the intended set.

#### D24 correction — a module initializer is not a valid warmup hook

Rule 4 above suggested warming the corpus cache in "a module initializer or assembly fixture".
The module initializer half was tried on 2026-08-09 and **is wrong**:

```
[xUnit.net 00:01:15] Catastrophic failure:
System.InvalidOperationException: Test process did not respond within 60 seconds
```

A module initializer runs at **assembly load**, which is before the test host completes its
startup handshake with the runner. That handshake has a hard 60-second limit. Expensive work
there kills the host before a single test runs — and it runs again on every load, including
discovery.

A second thing the attempt measured, which is more useful than the failure: **eagerly warming
everything took over 60 seconds, against a 13-second suite.** Warming all four caches for all
eight demos does far more work than the tests ever ask for, because the lazy caches only compute
what something actually requests. That is evidence for attacking the walk's cost rather than its
placement.

Remaining options, in preference order:

1. **Make the walk cheaper.** `NetMessageReader` fully decodes every string table it passes,
   including `modelprecache` and `soundprecache` with thousands of entries, when a roster walk
   needs only `userinfo`. Each table carries a length prefix, so its body can be stepped over
   without being decoded. This must be **opt-in per caller** — a default that narrows what a walk
   sees is how B20, B21 and B22 all happened, and B22 shows `instancebaseline` is needed too.
2. **An xunit assembly fixture**, which at least runs after the handshake. Its cost is likely
   attributed to the first test, so it may not solve the per-test baseline problem at all —
   measure before adopting.
3. **Accept it and keep `additional-timeout` raised**, paying roughly 25 seconds per hanging
   mutant, and always reading the floor alongside the headline.

### D26 — CI runs mutation and fuzzing on separate schedules, and LFS bandwidth shapes both

Two workflows, deliberately separate so each can be run independently and so the dashboard names
which one failed: `.github/workflows/mutation.yml` and `.github/workflows/fuzz.yml`.

#### The binding constraint is Git LFS bandwidth, not Actions minutes

The repository is public, so Actions minutes are free and unlimited. **Git LFS is not.** The free
tier allows 1 GiB of bandwidth per month for the account, and the corpus was 305 MB — so an
uncached checkout exhausts the quota in **three runs**, whatever the repo's visibility.

Both workflows are built around that:

- `actions/checkout` runs with `lfs: false`, and the objects are fetched separately behind an
  `actions/cache` keyed on the LFS object ids. The corpus changes rarely, so after the first run
  this costs nothing.
- The **fuzz workflow never fetches the corpus at all.** Fuzzing builds Core and the harness and
  reads no demos, so it spends none of the quota and can run nightly.
- The mutation workflow runs its two jobs in sequence rather than in parallel — CLI first, which
  takes about a minute and populates the shared cache, then Core. Run in parallel they would both
  miss the cache and pull the whole corpus each.

#### Cadence follows measured cost, not preference

| Workflow | Schedule | Why |
|---|---|---|
| Mutation | weekly, Sunday 06:00 UTC | 1.5-2 hours locally, slower on a hosted runner (D15) |
| Fuzz | nightly, 05:00 UTC, 120s per target | short by design, see below |

**The fuzz job is deliberately short**, and that follows `docs/FUZZING.md` rather than caution:
the current targets saturate after roughly 15,000 executions — `ft:` stops moving and the
remaining ~790,000 executions discover nothing. A long nightly run against `BitReader` or
`VarInt` would burn hours to learn nothing. It is a regression guard today, and `MAX_TOTAL_TIME`
should rise when targets #3 and #4 land (string-table and SendTable delta decode, then whole-file
parse), which have enough distinct paths to justify it.

#### Both workflows assert that their inputs actually arrived

Three checks exist because the corresponding failures are all silent:

1. **The corpus really downloaded.** An LFS pointer stub is ~130 bytes; if the demos do not
   arrive, every corpus test degrades to a no-op and passes. The workflow asserts the smallest
   `.dem` exceeds 4 KB. This is RISKS B20 as a CI step.
2. **Instrumentation really happened.** `sharpfuzz` rewriting `Tf2DemoSalvage.Core.dll` must grow
   the file. An un-instrumented fuzz run explores nothing and looks exactly like a clean one.
3. **Artifacts really uploaded.** `if-no-files-found: error`, not the default warning — an upload
   that finds nothing is precisely how a workflow keeps a green tick after it has stopped
   producing anything.

#### Still to verify on the first real run

Per the standing rule that a green tick is not a clean run, read the **annotations** of the first
run of each workflow, not just the status:

```bash
gh api repos/{owner}/{repo}/check-runs/{job-id}/annotations --jq 'length'
```

Specifically unverified until then: whether a hosted 4-core runner finishes the core mutation
inside the 300-minute timeout, and whether `libfuzzer-dotnet` builds cleanly against the runner's
clang.

### D27 — entity baselines, and what they are not wired to yet

`instancebaseline` is now read, stored and applied. An entering entity is seeded from its class
baseline before the update's own properties, so defaults that never reach the wire are known.

**Measured effect, over the same 300 snapshots per demo:**

| demo | properties known without | with baselines |
|---|---|---|
| `z1800` | 3,369 | **49,452** |
| `demostf-cp_process_f12` | 4,624 | 46,050 |
| `tf2-2009-build3862` | 531 | 6,566 |

Roughly **ninety percent of entity state was missing**, which is what the gap recorded on
`EntityTracker` since it was written actually amounted to.

#### Three rules, each verified by sabotage rather than asserted

1. **Seed on entry only, never on a delta.** Re-applying a baseline on every update resurrects
   defaults over values the match already changed — a player's health springing back to full
   because a later tick touched only their position. Inverting the condition fails exactly the
   two baseline tests.
2. **The class id is the entry's *text*, not its index.** This is the reverse of `userinfo`,
   where B22 established the entity index *is* the entry index. For `instancebaseline` the two
   differ on essentially every entry — index 0 carries class 353, index 1 carries class 318.
   Reusing B22's rule files every baseline under the wrong class, and a baseline on the wrong
   class still decodes: real values into the wrong fields, silently.
3. **Drop the decoded copy when the raw bits are rewritten.** Baselines change mid-match through
   `svc_UpdateStringTable` — 101 times in one corpus demo — so a memo kept against a class id
   would serve a stale parse for the rest of the file. Removing the invalidation fails exactly
   the rewrite test, which reads before *and* after precisely so a never-invalidated cache
   cannot pass.

#### Stored raw, decoded on demand

A demo carries a baseline for every class while a match instantiates only some, and one in the
corpus runs to 7,669 bytes. The reference implementation makes the same choice for the same
reason. No new codec was needed: a baseline is encoded exactly like an entity delta, so the
existing property loop reads it.

#### What this is not wired to, and why that is deliberate

**Nothing in production consumes it yet.** The trace prints *deltas* — what changed each tick,
in stream order — which is what a trace is for, and baselines do not belong there. `EntityTracker`
plus baselines is Phase 2 infrastructure: the 2D viewer is exactly a query for every player's
position at an arbitrary tick, and that is the consumer this was built for.

Inventing a consumer now to make the wiring look finished would add output nobody asked for and
inflate the trace tenfold. The honest state is: the capability exists, is tested against every
corpus demo, and waits for Phase 2.

### D25 outcome — the split landed, and it settled the glob question by measurement

Done 2026-08-10. Cleaner than planned: **no shared `TestSupport` project was needed**, because no
corpus test uses `BitWriter` or `GameEventFixtures`. The seam really was already there. Only two
files mixed the two kinds, exactly as predicted, and `ReferenceParser` came along with the
differential test.

| project | tests | wall clock |
|---|---|---|
| `Tf2DemoSalvage.Core.Tests` (synthetic) | 558 | **274 ms** |
| `Tf2DemoSalvage.Corpus.Tests` | 62 | 12 s |
| `Tf2DemoSalvage.Cli.Tests` | 51 | 7 s |

#### Mutation on the fast project: 1h29m to 3m55s

```
Killed 808   Survived 51   Timeout 8   NoCoverage 100   ->  84.38 %
```

**The measurement got better, not just faster.** Timeouts fell from 134 to 8, which confirms D24's
diagnosis outright: they were cold-corpus-walk artifacts, and the synthetic project never walks a
demo. The honest floor is now `808 / 967 = 83.6%`, so the band between headline and floor
collapsed from **71–86%** to **83.6–84.4%**. That is the difference between a number worth acting
on and a number worth arguing about.

#### Correction: no `mutate` globs, contrary to the plan

D25 said the daily run must scope `mutate` to the pure files, or corpus-only code would report
`NoCoverage` and produce a meaningless low score. Measured, that fear was overstated: 100
NoCoverage mutants out of 967, and the score still clears the threshold.

And nearly all of it is the output writers, not decode logic:

```
47  DemoJsonLinesWriter.cs      24  DemoTraceWriter.cs      15  DemoTextDumper.cs
 7  NetDecodeState.cs            3  RosterBuilder.cs         3  DemoScan.cs
```

Those are covered by the weekly corpus run, which is where they belong.

**So no globs are configured.** The reasoning is asymmetric risk: a wrong glob fails *silently*,
measuring a fraction of the intended set while reporting a plausible percentage (see
`tests/STRYKER-NOTES.md`). Six globs is six chances to write one repo-relative out of habit, and
the entire prize is recovering ten percent of a score that already passes. Not worth it.

The file-set guard designed for those globs is therefore not needed either. Recorded rather than
deleted, because the reasoning behind it — that a NoCoverage check cannot detect a missing file —
stays true if globs are ever added.

#### Cadence, now that the numbers are known

| run | cost | cadence |
|---|---|---|
| Core.Tests mutation | 4 min | every change, freely |
| Cli.Tests mutation | 1 min | every change, freely |
| Corpus.Tests mutation | hours | weekly, CI only |

### D28 — user messages are named, not decoded, and the name table is generated

`svc_UserMessage` used to vanish into an anonymous `SkippedMessage` — 106 of them in a single
2009 demo. They now report their type and its registered name.

**Named rather than decoded, deliberately.** Each of the 79 types has its own body layout defined
by the game DLL, so decoding them all is 79 separate formats. Naming the type is most of the
readability for a fraction of the work, and it turns one anonymous count into 79 individually
addressable items — any of which can be decoded later when something actually needs it.

**The table is generated from `game/shared/tf/tf_usermessages.cpp` in the TF2 SDK, not recalled.**
A user message carries no name on the wire, only an id, which is that file's registration order —
so a wrong table renames every message in a trace while failing nothing.

#### Two independent cross-checks, because the table could not be diffed across eras

The 2009 SDK ships no TF2 game code, so the old registration order cannot be read from source.
Both checks are behavioural instead:

1. **`SayText2` lands at index 4**, matching a constant proven against real chat in real demos
   long before this table existed.
2. **Point-of-view demos carry `Damage`, `Rumble` and `VoiceSubtitle`; SourceTV demos carry
   none of them.** Those go to the local player, so the split is exactly what the game would
   produce — and a misaligned table would not reproduce it.

**And the second check holds across eras**, which is what settles the era question: the 2009 POV
demo shows `Damage` and `Rumble`, the 2020 POV demo shows them, and neither SourceTV demo does.
The 2009 demo also uses **only ids 0–28**, with no MvM messages — those start at 55 and MvM
shipped in 2012. So the low range has been append-only, and the table applies to both eras.

That is evidence rather than proof. If a message was ever *inserted* rather than appended, ids
after the insertion shift — the same trap as the property-type renumbering in RISKS B18. Ids past
the end of the table are reported by number with no name, so an unknown one is visible rather
than mislabelled.

#### One oddity, recorded rather than explained

Every modern corpus demo shows a dozen or so `MVMResetPlayerStats` (id 57) in ordinary
competitive matches, and the 2009 demo shows `Geiger` and `Train` — both HL2 leftovers TF2 has
no obvious use for. Either those ids mean something else in the builds that recorded these
demos, or the game really does send them. Not resolved, and not blocking: the ids are reported
alongside the names, so a reader can see the number that was actually on the wire.

### D29 — mutation testing moves to the shared Oracle box, and the corpus job is why

GitHub-hosted runners cannot finish this repo's slow mutation job. Measured 2026-08-10: the
pre-split combined project took **1h29m locally** and was **still running at 4h36m** on a hosted
4-core runner before its 300-minute timeout killed it with no report. **A hosted runner is
roughly 3× slower than the owner's machine on this workload.**

That is survivable for the fast projects and not for the corpus one, which is the whole reason
the measurement boxes exist.

#### The split across machines

| Workload | Where | Cadence | Cost |
|---|---|---|---|
| `Core.Tests` (synthetic) | GitHub Actions | daily | ~4 min local, ~12 min hosted |
| `Cli.Tests` | GitHub Actions | daily | ~1 min local |
| `Corpus.Tests` | **`mutation-box`** | weekly | 1h25m local, est. 3–5h on the box |
| Fuzzing | GitHub Actions | nightly, 120s/target | trivial |

#### What was provisioned, and the one thing that was missing

`~/tf2demosalvage` on `mutation-box`, with `build/run-measurements.sh` modelled on
PokemonBattleJournal's runner — the boxes are shared **by workload, not by project**, so two
repos run Stryker on one machine and have to agree about how.

**`git-lfs` was not installed.** It is now. Without it a clone yields ~130-byte pointer stubs
instead of demos, and every corpus test degrades to a passing no-op — RISKS B20 with a different
cause. The runner therefore asserts the smallest `.dem` exceeds 4096 bytes before it starts, and
that check is not decoration: it is the only thing standing between a broken clone and a clean
green run that measured nothing.

#### The lock guards the box, not the project

`/tmp/measurement-box.lock` is shared with every other repo on that machine. Giving this repo its
own lock file would let two projects mutate simultaneously, and **Stryker reads a build failure
caused by a concurrent job as a surviving mutant, not as an error** — so two locks would quietly
corrupt both projects' results rather than colliding loudly. It was originally named for PBJ and
has since been renamed for the box, which is the correct name for something guarding a machine.

#### Scheduling belongs to whoever owns the box

The crontab is not edited from this repo, by owner's instruction. What is offered instead is the
runner plus the constraints it has to satisfy:

- must not overlap PBJ's 07:00 and 19:00 daily, or 08:15 Sunday — the flock **refuses rather than
  queues**, so a collision silently skips a run;
- needs a window of up to five hours, against PBJ's 38 minutes;
- must not finish inside 02:00, the DST transition hour;
- weekly is sufficient — daily would be waste, since the fast projects already run on Actions.

A 3–5 hour weekly run also *helps* Oracle's idle-reclamation threshold rather than threatening
it, adding roughly four hours a week on top of PBJ's 8.9.

### D30 — date a candidate build before downloading it, and prefer ZIP items for that reason

Closing the era axis means finding period clients, and the candidates on archive.org are 3–5 GB
each with titles that often say only a year. Downloading one to find out it is redundant costs an
hour; **the build date is four bytes of information sitting inside a 4 MB file.**

**`bin/engine.dll` carries the build stamp as a plain string**, so a build can be dated without
launching it, without Steam, and without unpacking anything:

```
Exe build: 18:14:51 Oct  9 2007 (%i)          <- 2007 launch, PatchVersion 1.0.0.5
Exe build: 20:17:35 Mar 19 2008 (3420)        <- protocol 14
Exe build: 17:24:29 Mar 25 2013 (5252) (215)  <- protocol 24
```

The `%i` is a format specifier, not a value — the build number is substituted at runtime, so the
date is what the binary yields statically. Note the 2013 stamp takes **two** trailing numbers where
the older two take one; two samples is not a rule, but it is a candidate fingerprint.

**Archive.org will serve one file from inside a ZIP, and will not from inside a 7z.** Both formats
get a browsable listing at `/download/<item>/<archive>/` (which redirects to `view_archive.php`),
and that listing is enough to confirm the layout. But only ZIP supports fetching a member:

```bash
# ZIP: 4 MB, dates the build in seconds
curl -sSL -o e.dll "https://archive.org/download/<item>/<archive>.zip/<path>%2Fbin%2Fengine.dll"

# 7z: returns HTTP 200 with a ZERO-byte body
```

That is not a bug to work around — a solid 7z cannot be partially decompressed, so there is nothing
to serve without expanding the whole archive. **Check for a `200` with `size_download=0`**, because
the status code alone says success.

**Consequence for the hunt:** prefer a ZIP candidate when one exists, and treat a 7z candidate as a
full download. It is also worth reading the item's file listing first for a second reason — an item
whose `.7z` sits inside a subdirectory needs that path in the URL, and a wrong filename returns a
146-byte HTML 404 that `curl -o` will happily write over the target name.

**Verified 2026-08-10** by dating the 2007 launch client (`Oct 9 2007`, PatchVersion 1.0.0.5) from
a 3 GB ZIP for 4 MB, and by getting a zero-byte body from the equivalent 7z request.

### D31 — two corpora: gcor is one specimen per generation, lcor is everything else

The committed corpus went from 10 demos and 308 MB to 6 and 16.5 MB in one change, then back to
10 and 20.3 MB as five eras were added. Those are not the same ten demos, and the difference is
the decision.

**gcor — `tools/corpus/demos/`, committed.** One specimen per **era × point of view**. Ten files,
20.3 MB, protocols 11, 14, 15, 16, 24.

**lcor — `tools/corpus/local/`, git-ignored.** Everything else: modern matches, duplicate
specimens, anything held for volume. Fourteen files, 774 MB. `Corpus.Files()` includes it
automatically, so a **local run is a superset of CI** — a local pass cannot hide a CI failure,
only the reverse, which is the useful direction.

**What forced the split was a bill, not taste.** GitHub's free Git LFS tier is 1 GiB of bandwidth
per month and every CI job that fetches the corpus spends it. At 308 MB that was three runs. Six
of those ten demos were protocol-24 SourceTV recordings differing only in map and date — 257 MB to
say the same thing six times. At 20.3 MB it is fifty runs.

**The rule for growth: gcor grows for a new GENERATION, never for volume.** Another modern demo
tests the modern path again; a protocol 12 demo tests four rules nothing else can reach. When told
to "add demos", the default is lcor.

**Era specimens are kept to 2–4 minutes deliberately, and that is what keeps gcor small — not the
age of the client.** Measured across gcor: 0.18–0.23 MB/min for SourceTV on a listen server,
0.34–0.92 for POV (which carries `dem_usercmd` once per tick where SourceTV carries none), 0.59
for a 24-player match. The same recordings at 30 minutes would make gcor 90 MB. Every
protocol-conditional rule fires during signon and the first snapshots, so length buys an era
specimen nothing.

**Consequence for the mutation box:** the corpus job's input is now effectively stable. Filling
both remaining protocol gaps adds a few MB, not tens — provided the recordings stay short, which
is a condition rather than a promise.

## D34 — one renderer with two camera modes, on Direct3D 11 via Silk.NET

Decided 2026-08-11, when the viewer stopped being hypothetical.

**One project, not two.** The intended progression is a top-down labelled overview first, then a
free camera over real map geometry. Those differ by a projection matrix and a camera controller —
orthographic against perspective — not by a codebase. A separate 2D viewer would be thrown away at
exactly the point it started being interesting, so the empty `managed/Tf2DemoSalvage.Viewer2D`
placeholder was deleted rather than filled in.

The staging falls out of what is already decoded, which is convenient:

| stage | needs | status |
|---|---|---|
| top-down, labelled players | entity origins, `democmdinfo_t` camera track | **decoded already** |
| map geometry | BSP + VPK reading | Phase 3, not started |
| free camera, voice playback | the above, plus the codec work | in progress |

The useful stage is reachable before the expensive one, and the expensive one is additive.

**Direct3D 11, and the usual reason for it is wrong.** "TF2 is a Direct3D game" does not constrain
a tool that reads TF2's *files* rather than using its renderer. BSP geometry is vertices and faces;
VTF textures are DXT-compressed and upload unconverted as BC1/BC3 under Direct3D or as S3TC under
OpenGL. There is no compatibility argument in either direction, and it is written down here
explicitly so nobody re-derives the wrong one later.

The reasons that do hold:

- **This project is Windows-only regardless**, so OpenGL's portability buys nothing. *(Superseded by D209: a
  Linux front end is planned. The choice of D3D11 over OpenGL stands; the portable backend is Vulkan, through
  the same Silk.NET family.)*
- **PIX and the Windows graphics tooling** are better than the OpenGL equivalents.
- **Silk.NET's Direct3D bindings are a thin layer over the COM vtables.** Every buffer map, every
  `UpdateSubresource`, every copy is visible and controllable. An abstraction such as Veldrid or
  MonoGame hides precisely the things worth reaching for when something turns out to be slow —
  which is the same argument as using `unsafe` at the codec interop boundary rather than a
  marshalling layer. Keep the layer thin where the cost lives.

The cost is real and was accepted knowingly: raw COM in C# means `ComPtr<T>`, manual device and
swap-chain setup, and HLSL through `D3DCompile` — a few hundred lines before anything is on screen,
against roughly eighty for OpenGL. It is front-loaded, so it lands before there is much to lose.

**`AllowUnsafeBlocks` and one scoped analyzer suppression.** `S6640` ("avoid using this unsafe code
block") is disabled by an `.editorconfig` in the renderer directory alone. There is no safe
formulation of this layer to prefer — the alternative to unsafe is a marshalling copy per frame —
and scoping the suppression to the directory means the analyzer still objects if `unsafe` ever
appears in `Core`, where it would be a decision to argue on its own merits.

### D32 — a downloaded BSP is hostile input, and the rules are written before the parser

Maps come from fastdl, the same HTTP mirror a game server hands a joining client. That is the
right source — it is where the game itself gets them — but it means **the bytes are supplied by
whoever runs the server**, not by Valve, and a map that arrives this way has passed through no
review.

This is not hypothetical. The Source engine has had map-driven remote-code-execution research
published against it, and a BSP is a fat target by construction:

- **A header of 64 lump entries, each a file offset and a length**, pointing anywhere in the file.
- **An embedded ZIP** — the pakfile lump — so a BSP reader inherits a zip parser's entire attack
  surface, including compression ratio bombs and `../` in entry names.
- **A tree structure** in the node and leaf lumps, which a naive reader walks recursively.
- **Indices between lumps everywhere**: texinfo into texdata, faces into edges, edges into
  vertices. Every one is a number from the file used to subscript an array.

**The rules, which apply when the reader is written and not after:**

1. **Validate every lump against the file length before reading it.** `offset >= headerSize`,
   `length >= 0`, and `offset + length <= fileLength` computed in `long`. This is the same check
   `WireBounds` already performs for the demo format, and for the same reason.
2. **Derive counts from lump length, never from a count inside the data**, where the format allows
   the choice. A length is at least cross-checkable against the file; a declared count is not.
3. **Allocate from what is present, not what is declared.** The two DoS defects found in this
   project on 2026-08-12 were both allocate-before-validate — `Lzss` sizing a buffer from a
   declared length that agreed with a second declared length, and `CopyBits` taking 250 MB from a
   declared bit count before the first read could fail.
4. **Bound-check every cross-lump index at use.** An index read from the file is untrusted even
   when the lump it came from validated.
5. **Traverse the BSP tree iteratively, or cap the depth.** Unbounded recursion raises
   `StackOverflowException`, which .NET cannot catch — it kills the process outright, so it is a
   denial of service that no `try` can soften.
6. **Cap bzip2 expansion.** fastdl serves `maps/<name>.bsp.bz2`, and a decompression bomb is the
   cheapest attack on the list.
7. **Never write into the user's game install.** Their `tf/maps` is read-only to us; downloads land
   in this application's own maps directory. A parser bug then cannot corrupt their game, and a
   malicious map cannot be planted where the game itself will load it.
8. **Sanitise any path taken from a pakfile entry** with `Path.GetFullPath` plus a prefix check
   before it touches the file system — the standard zip-slip guard.

**And the mechanism, because rules in a document decay.** The BSP reader gets a SharpFuzz target
alongside `container` and `snappy` the day it can parse a header. That harness already exists, it
already found a real bug in `Snappy` within sixty seconds of first running, and a format this
shape is exactly what it is good at.

### D33 — FlaUI for the UI tests, not WinAppDriver and not WindowsDriverCore

The owner is writing WindowsDriverCore, a WinAppDriver-compatible server on raw `IUIAutomation`.
It is not used here, and the reason is not readiness — it is that this project does not want what
it provides.

**A driver server exists to serve clients that speak WebDriver or Appium.** That protocol is what
lets an existing Python or Java suite drive a Windows application unchanged. This project is
Windows-only, its tests are C#, and nothing here speaks WebDriver — so the protocol layer would be
cost with no corresponding benefit.

**FlaUI is in-process, and that makes it the floor.** Every call a driver server handles is
marshalled over HTTP to another process and back; a library calling the same COM interfaces
directly cannot be beaten on latency by something doing strictly more work. For a suite that
launches a real application and then makes hundreds of element queries against it, that difference
compounds into minutes.

**Reversible cheaply, and only on one side.** Nothing in the viewer knows how it is being driven —
the application exposes automation ids and accessible names, which is what *any* UIA-based tool
consumes. Changing driver later is a migration of the test suite, and some tests would need
rewriting, but it touches no application code.

Practical consequence for anyone reading this later: **`ViewerApplication` is the only file that
references FlaUI types.** Tests speak to it, not to the library, so the blast radius of that
migration is one file plus whatever assertions genuinely depend on driver behaviour.

## D35 — geometry is world space; the camera is the only thing that knows about the view

**Decided 2026-08-13**, while wiring entity models into the viewer, and it changes what "add
models" means.

The renderer's vertex shader was already camera-agnostic:

```hlsl
output.pos = mul(float4(input.pos, 1.0f), viewProjection);
```

Two things around it were not, and both were reasonable when the only camera was an overhead one:

- **The vertex's third component is a precomputed `Depth`** — world height, inverted — rather than
  world Z.
- **The camera matrix ignores Z**, with the row `0, 0, 1, 0` and the note "Z passes through
  untouched". Depth is computed before the matrix ever runs.

That is a top-down projection baked into the geometry. It works, and it cost nothing while nothing
else existed, but **models must not be built on it**: a model whose vertices are already flattened
for one camera has to be rebuilt for the next one, and the point of the top-down view is that it is
one camera among several. The owner's framing, which decided this: the top-down view *is* a free
camera at its core, and everything built for animation and props should work unchanged for a free
camera and for a point-of-view camera.

**So: vertices carry world X, Y, Z. The camera matrix does the projecting.** Overhead becomes an
orthographic matrix that maps world height into the depth range; a free camera and a first-person
camera are different matrices over the same geometry. Nothing in a model, a prop, an animation or
an interpolated pose learns which camera is looking at it.

This is also what the engine does, and following it is the whole reason to look: a studio model in
Source is world-space geometry posed by bone matrices, and the view is a separate transform applied
after. Flattening geometry per camera is a thing this project invented, not a thing Source does.

**Consequence for the height cut.** The overhead view's "take the roof off" cutting plane currently
works on the precomputed depth. It becomes a world-height test instead, which is what it always
meant — and it is the mechanism B49's black lids need, so the two land together.

## D36 — surf and jump runs are a named audience, and they set the accuracy bar

**Stated by the owner, 2026-08-16.** Part of why this parser exists is so TF2's surf and jump
communities can properly document old runs — recordings the live client can no longer play, which is
the same problem this project was built for, arriving from a direction that had not been written
down.

**Not the same "surf" as `SURF_*`.** Those are texinfo bits in `bspflags.h` — sky, nodraw, hint,
bumplight — and have nothing to do with the game mode. The collision is named here because reading
one as the other builds the wrong thing confidently, and it happened in the session that produced
this entry.

**What it changes: which errors are tolerable.** A viewer can be approximate about a material and
still be useful to this audience. It cannot be approximate about a number. Specifically:

| Quantity | Why it is load-bearing |
|---|---|
| `dem_usercmd` view angles and `sidemove`/`forwardmove` | this IS the strafe, per tick, not a summary of one |
| tick attribution | a run's time is a tick count, so an off-by-one is a falsified record |
| `m_vecOrigin`, and a recording player's `m_vecVelocity` | derived speed from position deltas approximates velocity, it is not the same number |
| zone and timer events | usually plugin-driven on these servers, so they arrive as user messages or trigger entity state rather than as documented messages |

**The consequence for priorities**: a wrong material is a cosmetic defect here and a wrong tick,
angle or origin is a fabricated record. `UserCommandConformanceTests` exists because of this — it
extracts the field order from `WriteUsercmd` rather than transcribing it, since a transposed pair
still decodes and produces a complete command describing a run that never happened.

**What this does NOT commit to.** Emulating `gamemovement.cpp` would let positions be *reproduced*
from the recorded inputs, which is how a spliced demo would be detected and how a run could be
replayed with no client at all. That is a much larger job and is not needed to document a run —
decoding gives the run as recorded. The two compose if it is ever built: inputs from the demo,
positions from emulation, and any disagreement is a finding.

## D37 — models are lit the way the engine lights them, ambient cube plus local lights

**Owner's decision, 2026-08-17, stated when brush entities first drew and came out flat-lit:** the
lighting should be done as Valve does it. This closes a question the B71 amendment had left open,
and it settles a class of future ones — the target is the engine's model, not something that looks
close.

**What the engine's model is**, from `public/istudiorender.h`, which describes the whole of it in
three fields:

```cpp
Vector m_vecAmbientCube[6];		// ambient, and lights that aren't in locallight[]
int    m_nLocalLightCount;
LightDesc_t m_LocalLightDescs[4];
```

So a model takes the ambient cube of its leaf **and up to four local lights**, with everything beyond
those four folded back into the cube. Not one or the other.

Two consequences that are already visible:

- **Brush entities are lightmapped by the engine and are not lightmapped here.** A door drawn through
  the entity path takes an ambient cube, so it draws flat against lightmapped walls. The fix is
  lightmap coordinates in the entity vertex format, or the world shader with a per-instance
  transform, and it is a real divergence rather than a detail.
- **No prop receives direct light from a point or spot light** (B95). The cube is the bounce term;
  the direct term is the world lights, and only the sun was applied.

**Why this is a decision and not just a bug list.** The alternative — tuning the ambient term until
screenshots look right — was live for a while, and B83 shows where that leads: five falsified
appearance hypotheses across a month, every one proposed from a picture. Naming the engine as the
target means a disagreement is settled by reading Valve's code and measuring, not by argument about
how a screenshot looks.

**Where the answers live, since this project twice recorded that they were unavailable:** the falloff
is stated inline in `public/bspfile.h`, the ambient reconstruction is `Mod_LeafAmbientColorAtPos` in
`utils/vrad/leaf_ambient_lighting.cpp`, and `utils/` generally holds the compilers that WRITE the
data the engine reads. See the `nothing-is-closed` memory.

## D38 — the test suite runs on synthetic demos; the corpus keeps only what real bytes alone can prove

**Owner's direction, 2026-08-19**, given in several steps over one session. Recorded together
because the reasoning only makes sense as a sequence, and because two of the steps reversed an
earlier position of mine.

**The starting instruction** was operational: *"all the corpus tests should be changed to
synthetics, thats the only way we are going to be able to run them on any box, or github"*, and
*"using the real corpus is not and should not be needed for anything but the cli tests"*. The
corpus needs 305 MB of Git LFS, which means it cannot run on the measurement boxes and costs
bandwidth on every CI job.

Enabled by something the project already had and I had lost track of — the owner had to point it
out: *"you should be able to synthetically make a demo from scratch if you cant find a demo already
with something, thats the great thing about being able to compile back to dem format, we can create
demos to test things."* Followed by *"make sure to make a note of that, because its something we
worked on early, and while i hadnt forgotten, you seem to have."* Hence
`docs/memory/author-the-specimen-the-corpus-lacks.md`.

**Where the synthetic replacements live: `Core.Tests`, not `Corpus.Tests`.** The owner's instinct
was the opposite — *"the replacements you were making could go into the corpus project, instead of
anywhere else"* — and accepted the counter-argument, which is worth keeping because it is not
obvious: Stryker runs per project, the `corpus` mutation route is permanently closed on the
measurement box, so a synthetic test placed there is one **nothing ever mutates**.

**What killed most of the remaining corpus tests was the owner's question**, not the audit:
*"why do we need to verify a demo has anything? that is not a test we should really have to be
making, unless we are checking to make sure we decode that and or encode it properly."*

That collapsed a whole category. Those tests assert that a real recording contains a crouch, a
death, a mid-game join, and justify it as a control — *"if the recording contained no death the
assertion below measures nothing."* But that guard exists only because **the corpus is an
uncontrolled fixture**. A synthetic test constructs the death; there is nothing to guard. And the
other thing such a test appears to prove — that this occurs in real gameplay — is a claim about
TF2, not about this parser, and a test does not establish it. Reading the SDK does, which is what
the conformance suites are for.

**The final scope**, owner's words: *"if something really cant be converted than that is fine, but
the corpus suite should be basically nothing at this point, it was serving more like a bad
conformance test then the good ones we have, and it was slow."*

So what stays is only what real engine bytes alone can prove:

- byte-exact round trips of real demos, which is the project's flagship criterion
- the differential against an independent parser
- voice codec payloads, which cannot be synthesised as valid compressed audio at all
- totality — the engine wrote these bytes and reads them back, so anything failing to decode is
  our defect
- facts about specific real files, such as the launch-build SourceTV schema truncating at 64 KiB

Everything else converts. Where a corpus test asserted a plausibility RANGE — "inside the world
bounds", "more than ten distinct positions" — the synthetic version asserts the value, because a
written demo knows the answer and found data does not.

## D39 — test names are `{Subject}_{Scenario}_{Expected}`, converted repo-wide

**Owner's decision, 2026-08-19, and a reversal within the same session.** First position:
*"just dont change it, its no big deal"* and *"im not wasting time and money fixing this."* Then,
after I said the prose names cost me a file-open to learn what a failing test even touched:
*"if its a problem for you too then we will convert the names, this is going to suck balls and i
hate you, but we have to do it, start using the standard industry convention."*

**The deciding reason is the owner's and it is not aesthetic:** *"i will ignore it, even though it
actually makes me hand debugging and figuring out what failed in a test harder."* A failure reading
`TheTraceNamesEveryKindItWalksPast` names the CLAIM and not the SUBJECT, so a red run begins by
opening the file. That cost is paid on every failure, by both of us.

880 methods across five projects were converted. The convention itself is in `CLAUDE.md`; what
belongs here is why it was worth doing rather than what it is.

**No decision ever produced the old convention.** Checked against this file, `CLAUDE.md` and every
memory entry: it drifted. One early file used prose names, each later file matched its neighbours
because matching surrounding style is the default instruction, and nobody compared practice against
the written standard until it reached 2,132 tests. The owner's summary: *"the guilty party is many
many previous sessions models."* Writing the convention down is therefore the actual fix; the
renames are cleanup.

Declined at the same time, and worth recording so it is not re-proposed: splitting `Core.Tests` by
area into `Core.Decode.Tests` and similar, and renaming `Corpus.Tests` to match what it tests.
Owner: *"just dont change it, its no big deal, we are moving out of corpus.tests anyway which it
the weird one."*

## D40 — no scripted edits to source files, restated after a live near-miss

The global standards already ban editing source with `sed`/Python. It happened anyway on
2026-08-19, and the failure is worth recording because it is the exact one the rule predicts.

A `sed` rewriting 33 call sites of `DemoTimeline.Build` to `TimelineCache.For` also rewrote the
cache's own body into `() => TimelineCache.For(key)` — which compiles, and recurses until the stack
dies. It was caught only because the file was re-read afterwards.

Owner: *"thats why your not supposed to script like that."*

The distinction that makes the rule workable rather than absolute: **choosing** a change is
judgement and must be done by reading; **applying** an already-chosen identifier rename across many
files can be scripted, but only with a per-substitution assertion that the old token existed, that
the new one did not already exist, and that the counts match afterwards. That is what
`build/`-adjacent rename tooling did for the 880 test renames, and it caught four crefs that a
free-hand edit would have left dangling. It did not save the call-site rewrite above, because that
edit had no such guard.

## D41 — this project's measurement check names this project, on every line

`build/check-measurements.ps1` reports Tf2DemoSalvage's own runs on the shared boxes, and says
"Tf2DemoSalvage" in its header, in each box heading, and in its summary line.

Owner, 2026-08-19: *"make sure it tells me its for tf2, pbj's doesnt and it confused me at first."*

**The confusion is structural, not cosmetic.** PokemonBattleJournal's
`build/check-measurement-boxes.ps1` reports the single newest run directory in `~/measurements/`
— whichever project owns it — and prints its mutation score under a header that names no project.
Three projects share mutation-box. So on any given morning that line is a coin toss, and on
2026-08-19 it would have shown `20260819T230001Z-76e28b6-stryker-core` (PBJ's) while four
Tf2DemoSalvage runs sat directly beneath it, invisible.

The two checks are complementary rather than duplicated, and that is why a second one was written
instead of the first being changed:

| | Answers |
|---|---|
| PBJ's `check-measurement-boxes.ps1` | is the box alive, is anything running, is the disk full |
| this repo's `check-measurements.ps1` | did **our** five slots run, and what did they come back with |

**Runs are selected by the `.owner` marker, never by a name glob**, which is the rule the shared
box has already taught twice: `~/measurements/` holds `<stamp>-<sha>-<mode>` directories, so the
obvious own-glob `*-fuzz` also matches a neighbour's `*-tcgdex-fuzz`. Fuzz targets are taken from
the run's own `fuzz-<target>.log` filenames for the same reason.

Two things the first version got wrong, both found by running it:

- **A fuzz run has no mutation score**, so reporting "ran and scored" for it was a green line
  about a measurement that had not been read at all. It now reports targets and outstanding crash
  inputs, and a run with no score line at all is reported as a failure rather than as a blank.
- **It counted crash inputs that were already regression fixtures.** The Snappy artifact from
  2026-08-15 had been fixed and committed on the 16th and still sat in `~/findings-snappy`, so the
  check asked for work already finished — which is how a real finding gets scrolled past. Triaged
  artifacts now move to `findings-<target>/triaged/` on the box, with a README naming the fixture
  that replaced them, and the count is `-maxdepth 1`. Moved rather than deleted: the bytes are the
  fixture, and a reimaged box loses anything not committed.

**The daily schedule is session-only and this is a real limitation.** `CronCreate` jobs live in
one Claude session and auto-expire after seven days, so the durable artefact is the script; the
schedule around it has to be re-made, or wired into a Windows scheduled task, to outlive a session.

## D42 — the viewmodel lookup answers the main hand, and the off hand is left undrawn on purpose

A player carries two viewmodels: `MAX_VIEWMODELS` is 2, slot 0 is the weapon in hand and slot 1 is
the off hand — `CTFPlayer::GetOffHandViewModel` is `return GetViewModel( 1 )`. TF2 puts the spy's
Invis Watch in slot 1, and **the watch is the only thing that uses it.**

The SDK reads as though there were two. `tf_weaponbase_grenade.cpp:74` also calls
`SetViewModelIndex( 1 )` and was cited here as a second case — but TF2's throwable grenades were cut
before release. The class is still linked and nothing shipped names it: the only
`tf_weapon_grenade*` item class in `items_game.txt` is `tf_weapon_grenadelauncher`, the demoman's
PRIMARY. The owner caught the claim ("this isnt tf1, tf2 only has the spy watch for offhand"), and
the correction is kept because it is the recurring shape of error here — living SDK code that
nothing shipped exercises, read as evidence about the game.

The first implementation of `DemoTimeline.ViewmodelAt` kept
whichever viewmodel it saw last and therefore showed a spy watch in a soldier's hands on the one
corpus demo that carries both.

`ViewmodelAt` now filters on `m_nViewModelIndex` and answers with the main hand only.

**The off hand is not an alternative to the main hand — both are on screen at once.** The owner,
asked directly:

> main viewmodel doesnt get hidden when a spy goes invis, the watch just comes up and everything
> goes transparent

and:

> yep the watch is the left hand, the weapon in in the right, unless you use left handed
> viewmodels, then its the opposite

So answering with the main hand alone is knowingly one weapon short of what a cloaking spy saw.
That is the decision: **one weapon short beats the wrong weapon**, and drawing both is its own
piece of work with its own test. Recorded rather than fixed in passing so the gap is a known
absence instead of a surprise the next time somebody watches a spy demo.

The handedness remark does not change the lookup at all, and that is worth stating because it looks
like it should. `cl_flipviewmodels` is a setting on the machine playing the demo, not something the
recording carries; the demo names the entity and the model, and which hand it appears in is decided
at draw time by `C_BaseViewModel::InternalDrawModel` switching to `MATERIAL_CULLMODE_CW` when the
model is mirrored.

### D42 outcome, 2026-08-20 — the off hand is drawn, and the gap was a missing property

The known absence above is closed. `MainForm.AddViewmodel` now draws the off hand beside the weapon,
under its own entity index because all three models are on screen together.

**What made it a piece of work rather than a second lookup was a property this file said did not
exist.** The comment on `EntityState.ViewModelTable` read "a viewmodel inherits no `DT_BaseEntity` —
no origin, no angles, no `m_fEffects`". The first two are true. The third is not:
`baseviewmodel_shared.cpp:565` declares `m_fEffects` on `DT_BaseViewModel` itself, ten bits
unsigned. NOBASE stops a table INHERITING a property; it does not stop it declaring one.

That mattered because **a slot-1 entity is not a watch in a hand.** Every player carries both
viewmodels for their whole life. Drawing every slot-1 entity would have put a watch in eighteen
players' hands for a whole match, and the engine's answer is exactly the property we had written off:
`CTFWeaponInvis::SetWeaponVisible` resolves `pOwner->GetViewModel( m_nViewModelIndex )` and calls
`vm->AddEffects( EF_NODRAW )` on it.

Nothing failed while the claim was wrong. `IsDrawn` looked in `DT_BaseEntity`, a viewmodel answered
null, and null reads as "no flags set" and therefore as "draw it". Third time in this repository that
a right property name in the wrong table has been silent — see
`docs/memory/a-property-name-needs-its-declaring-table.md`.

**Two ways a viewmodel leaves the screen, and both are now handled in one place.** `EF_NODRAW`, and a
model index of zero, which is what an unused off hand sends — all 22 of z1800's do. Both are recorded
onto the sample rather than filtered at record time, because a viewmodel that is emptied or hidden
must not leave its last drawable sample standing: the lookup keeps the newest match, so a skipped
update means a watch that was put away stays in frame for the rest of the demo.

**Measured on z1800 afterwards: 190 of 9,165 sampled player-ticks, three distinct models, every one a
spy watch** — the stock Invis Watch, the Enthusiast's Timepiece and the Quäckenbirdt. The corpus
agreeing with the SDK that only `CTFWeaponInvis` claims slot 1, and confirming the off hand needs no
weapon merged onto it: each path is a complete model, not arms.

**Nothing here needed a decompiler, and it was proposed that it might.** The concern was reasonable
— the defect appears only on older demos, and the SDK is the 2013 tree — but a demo carries the
schema that describes it, so "did the 2009 build send this property" is a question the 2009 file
answers itself. `ViewmodelConformanceTests` asserts the property's presence and its 1-bit unsigned
width against each demo's own schema, back to the 2007 build.

## D43 — the viewmodel field of view defaults to 70, the top of the game's range

**Owner's decision, 2026-08-20**, made while trying to check whether the hands and arms were drawn
correctly: "the 55 doesnt let me see the hands or arms to check those". Then, on being told 75 would
be outside what TF2 permits: "sorry 70 if thats parity."

TF2 declares the convar with a default of 54 and hard bounds of 54 and 70:

```cpp
ConVar v_viewmodel_fov( "viewmodel_fov", "54", FCVAR_ARCHIVE, ..., true, 54, true, 70, NULL );
```

This viewer keeps the bounds and changes the default to 70.

**The distinction that makes this acceptable is between the game's DEFAULT and the game's
BEHAVIOUR.** 70 is a value any TF2 player can set, so every frame drawn at it is a frame the engine
could draw — nothing is invented and no geometry appears that a player could not see. A config asking
for 90 still gets 70, exactly as in game, because the bounds are unchanged. What is being departed
from is only the number a player sees before touching the setting.

**And the reason is what this program is for.** It exists to show what a demo contains, and at 54 the
arms sit mostly outside the frame — which is precisely the thing that could not be checked while the
viewmodel work was going on. A default that hides the subject is the wrong default for a tool whose
job is inspection, even when it is the game's own.

The exchange is worth keeping for its shape: the owner asked for 75, was told that exceeds the
engine's clamp, and immediately chose parity over convenience. **The bound is the engine's and the
default is ours** — set `viewmodel_fov 54` in the settings file for the player's-eye value.

`ViewerSettingsTests` covers the clamp at both ends, which is the part that must not drift; the
default is stated in `ViewerSettings.ViewmodelFieldOfView` and written into the generated config with
the reason beside it.

## D44 — a model's `env_cubemap` is resolved by Valve's nearest-cubemap rule, and the interpolation is flagged

**Owner's direction, 2026-08-20**, on how to close the gap that left every reflective prop matte:
"do it however valve does".

**The question this answers.** A material's `$envmap` can name a concrete texture or the literal
`env_cubemap`. vbsp rewrites the literal at compile time for every brush face it binds, so brushwork
arrives naming a real texture and needs no search — that is what closed B55. A model's material
cannot be rewritten, because `Cubemap_CreateTexInfo` works on texinfo and a model has none, so it
arrives still saying `env_cubemap`. Something has to decide which cubemap that means.

**The two shaders disagree, and that disagreement is the specification.** `LightmappedGeneric`
refuses the literal outright:

```cpp
if( stricmp( params[info.m_nEnvmap]->GetStringValue(), "env_cubemap" ) == 0 )
{
    Warning( "env_cubemap used on world geometry without rebuilding map. . ignoring: %s\n", ... );
    params[info.m_nEnvmap]->SetUndefined();
}
```

`VertexLitGeneric` carries no such rejection anywhere in the file and calls
`LoadCubeMap( info.m_nEnvmap, ... )` on whatever the material says. So on a model the literal is not
a compile leftover to be discarded — **it is the request**, and it resolves against whatever the
engine has bound with `BindLocalCubemap` (`imaterialsystem.h:1200`).

**What is implemented.** `Cubemap_FindClosestCubemap` (`vbsp/cubemap.cpp:835`), reduced to the half a
model can use. Valve's function runs two passes: nearest placement lying in front of the surface,
tested `DotProduct( vecDelta, pPlane->normal ) >= 0`; and if none is in front, nearest overall. The
first pass needs one brush side's plane — the function returns -1 immediately when handed no side —
and a model has no such plane. So the second pass is the whole of the applicable rule, and it is what
`BspCubemaps.Closest` does, ties going to the earlier placement as Valve's strict `<` gives.

**The evidence classes are NOT equal and this is the part that must not be smoothed over.**

- That the rule is nearest-by-distance: **read from published source**.
- That the engine chooses a model's local cubemap by this same rule at runtime: **interpolated**.
  The routine that does it is inside the closed engine; the published client binds a local cubemap
  only in `basemodelpanel.cpp` and only a fixed default. Nothing published states the runtime rule,
  and settling it would need a decompile.

The interpolation is recorded here, in `BspCubemaps.Closest`'s remarks and in
`EnvmapConformanceTests`, because a rule whose basis is forgotten gets defended as if it were
measured. If the engine turns out to select per leaf rather than per point, the two differ only near
a leaf boundary — but that is a prediction, not a finding.

**What it fixed.** B83, open since the capture point was first noticed drawing almost black, and
whose own entry said: "If `$envmap` appears there, B83 is B55 on a prop and the two close together."

**It already appeared there, and had for some time.** B83 records all three materials as
`VertexLitGeneric` with `$envmap env_cubemap` — that measurement was taken and written down, and
what was missing afterwards was not evidence but code. The diagnosis sat complete in the risks
document while the renderer went on discarding the key, which is the failure this project keeps
meeting from the other side: a correct measurement that nothing acts on looks exactly like an open
question.

So the contribution here is an assertion rather than a discovery. `CubemapLoadingTests` now names
`cap_point_base`, `cap_point_base_red` and `cap_point_base_blue` and fails if they stop asking, so
the fact lives where it can break rather than only where it can be read.

## D45 — a conformance gap marker must be able to fail when its gap closes

**Owner's direction, 2026-08-21**, on being shown the list of still-skipping conformance tests:
"yea they were suppose to auto start working or you were suppose to keep them updated so they follow
what we have integrated".

Both halves of that were the design and only the second was ever implemented, as a discipline. It
lapsed.

**What was measured.** Five markers were claiming features that demonstrably worked:

| Marker | Reality |
|---|---|
| `WorldConformanceTests.Cubemaps_AreNotRead` | `BspCubemaps` complete; 43 placements decode |
| `SourceConformanceTests.EnvironmentMaps_AreNotImplemented` | reflections draw, brush and model |
| `SourceConformanceTests.AttachmentPoints_AreNotImplemented` | `AttachmentPlacement.Matrix` in use |
| `ModelConformanceTests.Attachments_AreNotRead` | same |
| `EffectConformanceTests.ViewModels_AreNotDrawn` | arms, weapon and the off-hand watch all draw |

The last one had predicted its own obsolescence in its comment — "invisible until a first-person
camera exists" — and went on skipping through the entire session that built the camera.

**The cost is not tidiness.** `docs/CONFORMANCE.md` is quoted from these markers and is what this
project reads to decide what to build next. A false entry there meant `BspCubemaps` was written a
second time by someone who believed the map, over a complete and better implementation, deleting ten
tests with it (see `docs/memory/write-can-destroy-what-you-did-not-read.md`).

**The decision: a marker must carry evidence that can turn against it.** `ConformanceGapAuditTests`
holds one row per checkable marker — the marker's name, and a probe for whether the gap is still
open. It **fails** rather than skips, because a marker that has outlived its gap is not a gap, it is
a wrong entry.

Two kinds of probe, and the second is much the stronger:

- **A parameter** is checked against `MaterialCensus.ImplementedParameters`. That list is maintained
  for reasons of its own — leaving a parameter out means the asset log goes on reporting it missing
  on every map load — so it does not depend on anyone remembering this file. `$envmap` had been in
  it for a day while a test said otherwise.
- **A feature** is checked by loading a real map and asking whether it produced anything. That
  measures the output rather than a list somebody keeps, which is the rule in
  `docs/memory/measure-the-output-not-the-capability.md`.

**Policed in both directions, and this is the half that is easy to omit.** A row naming a marker that
has been deleted checks nothing while looking exactly like coverage. The audit's own first version
had that defect — it asked "does the feature work" and so failed for ever once the markers were
removed — and its second version caught two dead rows on the first run.

**What it cannot do.** A marker with no cheap probe — jiggle bones, ragdolls, particles — has no row,
and `Markers_EveryCheckableGap_HasExactlyOneRow` pins the count so a new marker has to be classified
rather than silently unpoliced. That is a smaller claim than "every marker is policed", and it is
made deliberately: the alternative is a probe that measures the wrong quantity, which the audit did
once already and which accused a correct entry (`MaterialProxies_AreNotEvaluated`, whose real gap was
narrower than the probe understood — renamed, not removed).

## D46 — where this project's code diverges from Valve's, this project's code changes

### Why, in the owner's words — added 2026-08-21

> *"part of the reason i harp on valve standards too is im pretty confident valve hires some of the
> best programmers in the world. Its an extremely hard place to be hired, and based on valves work
> outside tf2, when they are not too rushed, they are really really good at optimizing and writing
> robust maintainable software. Tf2 is only semi unoptimized because of everything that was added on
> after the fact, that valve never went back to fix."*

**The operational consequence, and it is sharper than "prefer their way":** when Valve's code does
something that looks wrong, the first hypothesis is that something of ours is distorting it — not
that they got it wrong. TF2's rough edges are accretion, and accretion looks different from a bad
decision: it is a feature bolted beside an old one, not a constant that makes no sense.

**Two demonstrations in one evening, both mine:**

- Valve's decal bias `-262144` was declared wrong for this project twice, on 2026-08-14 and again on
  2026-08-21. Both times the depth buffer was `D32_FLOAT` where the engine's is 24-bit fixed point,
  so D3D was scaling the constant by a data-dependent factor instead of the fixed `1/2^24` it is
  calibrated against (D48). The number was never tested; our format was the fault.
- The same constant then appeared to do nothing at all, which read as further evidence against it.
  A `SetDecalBias` method was disposing the rasteriser state at map load and replacing it, so every
  experiment measured a value neither Valve nor anyone else had chosen (B135). Ours again.

So the rule below is not deference for its own sake. **A divergence is a variable, and an
uncontrolled variable makes every measurement downstream of it meaningless** — which is why matching
Valve first is cheaper than reasoning about why their value misbehaves.

### The failure mode this guards against, by analogy

> *"think about it like this, if you were to just randomly come across quakes fast inverse square
> root function, you would immediately notice it isnt a perfect approximation and probably call it a
> bug, try to fix it, but that would be wrong and bad to do, because then quake will start rendering
> at a snails pace, im sure theres a bunch of that in valves code."*

**An apparent defect in expert code is usually a trade whose other side is invisible at the site.**
`0x5f3759df` looks like a magic number, the Newton step looks like it is missing iterations, and the
result is measurably wrong — every local signal says bug. The thing it is traded against, a
reciprocal square root per vertex per frame, is nowhere in the function.

The practical rule that follows, and it is a rule about **evidence** rather than about respect:
**before changing anything of Valve's, name what it is trading against.** If that cannot be named,
the code is not understood well enough to change, and the honest move is to reproduce it exactly and
record the puzzlement — `docs/findings/` exists for precisely that.

Candidates already met here that look wrong and are not: `SHADER_POLYOFFSET_DECAL` as an enum where a
float would do, the decal bias being a raw buffer-unit constant rather than a world distance, an
overlay's face list including faces at 45 degrees to its own basis, and `m_nFaceCountAndRenderOrder`
packing two fields into one short. Each was read as a defect or an oddity at some point in this
project; each is deliberate.

**The asymmetry is what makes the rule cheap:** reproducing something correct costs nothing, and
"fixing" something correct costs a defect plus the time to find it again. Two of tonight's hours went
to exactly that.

### The qualification: the trade may have been against a platform that is gone

> *"some of the optimizations may be dx 9 only or earlier, and rely on bugs which existed then but
> dont exist now, but we will find those when they cause issues with the dx11 rendering"*
>
> *"i know there are some video game console optimizations like that"*

So "name the trade" has a second admissible answer: **the trade was against Direct3D 9, or against a
console, and the other side of it no longer exists.** That is not Valve being wrong — it is a correct
decision whose premise expired — and transcribing the mechanism faithfully then produces the wrong
picture. Reproduce the *intent* instead, and say in the code which premise lapsed.

**The tell:** a faithful transcription that misbehaves on DX11 while the reasoning behind it is
sound. The question then changes from "what is this trading against" to "what did Direct3D 9 do here
that Direct3D 11 does not".

> **Reversal, 2026-08-21 — the worked example of this qualification was wrong, and it was mine.**
>
> This paragraph used to read: *"Already met: the decal bias. `m_DepthBias_Decal = -262144` is a
> D3D9-era value, and the two APIs do not agree on what a depth bias is — D3D9's `D3DRS_DEPTHBIAS`
> is a float added to depth, D3D11's is an integer scaled by a factor the buffer format decides. The
> number cannot mean the same thing in both, whatever the format."*
>
> **They do agree, and Valve says so in published source.** `public/togl/linuxwin/dxabstract.h:966`
> is Valve's own D3D9-to-OpenGL translation layer handling that exact render state:
>
> ```cpp
> case D3DRS_DEPTHBIAS:            // kGLDepthBias
> {
>     // the value in the dword is actually a float
>     float fvalue = *(float*)&Value;
>     gl.m_DepthBias.units = fvalue;
> ```
>
> `units` is the second argument of `glPolygonOffset(factor, units)`, which OpenGL scales by **r,
> the smallest resolvable depth difference** — 1/2²⁴ on a 24-bit fixed-point buffer. Direct3D 11
> defines its integer `DepthBias` with the same scale on a UNORM format. **One quantity, three
> APIs**, and Valve's constant transfers unchanged: −262144 · r = −0.015625 of the depth range under
> any of them.
>
> The constant is now set to Valve's value, and `DecalRenderStateConformanceTests` parses it out of
> `materialsystem_config.h` and asserts ours equals it.
>
> **What made this expensive is that it was the *illustration* of a real rule.** The qualification
> above is sound — a trade can expire — and attaching a false example to a true rule makes the
> example inherit the rule's authority. It sat here as the canonical case of "the premise lapsed"
> and was quoted twice more, in `WorldRenderer` and in `docs/HANDOFF.md`, in both places as settled.
>
> **And it was reachable the whole time.** `togl` is in `source-sdk-2013`, in the same checkout every
> other citation here comes from. Nobody looked, because the claim sounded like an API fact rather
> than like something Valve would have written down — which is the same shape as
> [[nothing-is-closed]] and the "TF2's game code is closed" correction in `docs/CONFORMANCE.md`.
> **The tell is a confident claim about someone else's system with no citation attached.**

**A genuine instance of the qualification is still wanted**, and the decal bias is no longer it. The
rule stands on its own reasoning; what it lacks now is a case that actually demonstrates it.

**Console paths are simply out of scope, and need no weighing:** *"for all intents we can ignore tf2
on console, its not even current"*. The console versions were the 2007 Orange Box release and never
received the later updates, so `#if defined( _X360 )` and `_PS3` blocks describe a product that
stopped moving around 2009 and hardware this project will never run on. Read the PC branch and ignore
the guarded one.

Two were read while hunting B135: `CSimpleWorldView::Draw` calls `PushVertexShaderGPRAllocation( 32 )`
under `_X360` to split the Xbox 360's unified shader registers between vertex and pixel work, and
`DecalModulate_dx9.cpp` picks its vertex-texture path under `#ifndef _X360`. The risk with these is
not transcribing one by accident — they announce themselves — it is quoting one as *evidence* of
"what Valve does" when the PC branch beside it says otherwise.

### And the point the console remark was actually making

> *"my note about consoles was actually referencing stuff done on like the nintendo, to get overlays
> and the like. you know how mario 3 got the nonscrolling part at the bottom of the screen"*

Not TF2's port — the older tradition of building an effect out of a hardware quirk. Super Mario Bros.
3's status bar is a raster trick: the NES scrolls a whole nametable, so a fixed strip beneath a moving
playfield is not on offer, and the game changes the scroll registers *mid-frame* on a scanline timed
by sprite-0 hit or the MMC3 IRQ. One screen drawn with two scrolls, out of a chip that has one.

**That is the sharpest statement of why this rule exists.** The trick is inexplicable from the code
alone — no comment says "status bar", there is only a register write at a suspiciously precise
moment, and the constraint that makes it correct is nowhere near it. Same shape as `0x5f3759df`, and
same shape as a decal bias expressed in raw depth-buffer units instead of world distance.

So the tell to watch for in the engine is **arbitrary and precise at the same time**: a magic
constant, an odd ordering, a value that only makes sense at one particular moment. That combination
is a trick, not a mistake, and the correct response is to find what it answers — or to reproduce it
and record the puzzlement.



**Owner's direction, 2026-08-21**, given while `$lightwarptexture` was being specified and it became
clear that implementing it faithfully would mean editing a half-Lambert path that had been correct
for a year: *"we do not hesitate to change our own code to properly match valves"*.

**The situation it settles.** Valve's `DiffuseTerm` squares the half-Lambert result **only when there
is no light warp** — `if ( !bDoLightingWarp ) fResult *= fResult;` — because a warp texture is
authored to carry that curve. This project squares it unconditionally, which was right while nothing
warped and becomes a double application the moment something does. The tempting move is to add the
warp beside the existing term and leave the square alone, since the existing term is tested, shipped
and looks correct.

The direction says no: **change ours.** The prior code is not a constraint on parity.

**Why it is worth writing down rather than treating as obvious.** Every argument for leaving existing
code alone is a good one in isolation — it is covered by tests, it produces a plausible picture, and
touching it risks a regression in something unrelated. Taken together those arguments freeze a
divergence in place and then defend it, and the defence gets stronger the longer it stands. This
project's entire premise is that the answer is knowable from Valve's own source, so a difference
between the two is a defect here by definition, not a design choice to be weighed.

**What it does not license.** Changing our code to match a *guess* about Valve's, or to match a
decompiled fragment with no citation. The rule is about deferring to published source when it is
read, not about churning toward whatever seems more engine-like. The evidence classes in
`docs/findings/` still apply, and an interpolation stays flagged as one — D44 is the worked example.

Corollaries that follow from it and have already come up:

- A test that encodes the old behaviour is **rewritten with the code**, not preserved as a
  compatibility constraint. Twelve light tests wrote the wrong scale into their own expectations and
  had to be corrected alongside `LocalLights` (B95).
- A constant that was tuned to look right, rather than read from source, is a candidate for deletion
  the moment the source is found — the Fresnel term in B125 was exactly that.

---

## D47 — when a component can be handed the wrong one of two equivalent-looking views, the right one becomes a required dependency

**Prompted by B132**, where `EntityStateTable.Apply` read `DecodedEntity.Properties` — what the
snapshot carried — for months, while the state-faithful view it wanted sat next door in
`EntityDecoder.EffectiveProperties` behind a doc comment that spelled the difference out explicitly.
Both are `IReadOnlyList<DecodedProperty>`; on almost every entity they hold the same values; and the
one entity class where they differ totally is one nothing had asked about.

**The choice made.** Not "pass the merged list at the call site" — one line, one place, done. That
leaves the wrong call reachable, and the wrong call is what happened. Instead: `IEntityBaselines`, a
one-method interface implemented by `EntityDecoder`, taken as a **required** constructor argument by
`EntityStateTable`. There is no parameterless constructor. A caller that has no schema writes
`EntityBaselines.None` and says so.

**Why the required form rather than an optional one with a sensible default.** An optional dependency
defaulting to "no baselines" is exactly the defect, spelled as a feature: `new EntityStateTable()`
would still compile, still run, and still lose every entity whose state equals its baseline. The
cost of requiring it was twelve mechanical edits in test files, all compile errors, all loud.

**The general shape, since this is the second instance in the repository.** A type that offers two
accessors over the same data — wire versus state, raw versus effective, declared versus resolved —
has created a decision that every caller must get right and that nothing checks. The distinction
belongs in the type system or in a required argument, not in prose. `EffectiveProperties`' comment
was excellent, accurate, and did not prevent the bug it described.

**What this does not license.** Turning every optional parameter into a required one. The test is
whether the two options produce *plausible* results that differ — an optional logger or an optional
cache does not, because leaving it out is visibly nothing. This applies where both answers look
right.

---

## D48 — the depth buffer matches the engine's format, for debugging rather than for speed

**Owner's direction, 2026-08-21**, after an attempt to transplant Valve's decal bias produced a map
of floating signage: *"that difference is going to change more than just this and make debugging a
pita"*.

**The situation it settles.** This renderer used `D32_FLOAT`; the engine uses 24-bit fixed point.
D3D11 applies a rasteriser's `DepthBias` as `DepthBias × r`, and `r` is decided by the format — the
fixed `1 / 2^24` for UNORM, and `2^(exponent(max depth in the primitive) − 23)` for FLOAT, which is
data-dependent and roughly double near a depth of 1. So **every depth constant in this project meant
something other than what it said**, and any constant read out of Valve's source meant something
different again.

That was already showing. `SetDecalBias` computes `2^24 / worldRange` and calls the result "about one
world unit" — the arithmetic for a 24-bit fixed-point buffer, applied to a float one. The number was
neither one unit nor any fixed distance, and the wall stripes had been tuned around it.

**Why parity beats the alternatives here.** The projection already matched: the near plane is the
engine's own `VIEW_NEARZ` of 7, the field of view its `CViewSetup` default of 75, and the viewmodel
pass mirrors Source's separate near plane of 1. The buffer format was the last structural difference,
and it is the one that silently rescales every depth comparison — so leaving it different meant a
translation step on every future depth question, paid forever, to save nothing measurable.

**What was weighed and rejected.** Performance: `D24_UNORM_S8_UINT` is a packed format some drivers
expand to 64 bits per pixel, so matching may cost bandwidth. Judged speculative and small against a
certain, recurring debugging cost — the owner's argument, and the right one.

**The trade, stated so it is not rediscovered as a defect.** This forecloses reversed-Z, which pairs
float precision with a projection's depth distribution and would beat both options in the far field.
Parity was chosen over it deliberately. The eight stencil bits are unused.

**What it does not license.** Copying Valve's depth constants now that the format agrees. Matching
the format removes a confound; it does not by itself import a solution.

> **Amended 2026-08-21.** This paragraph went on to say the arithmetic in B70 showed
> `m_DepthBias_Decal` *"cannot be applied as a plain rasteriser bias in the world pass even at
> Valve's own near and far planes"*. **With the format matched, it can be, and it now is.**
>
> `DecalState.ConstantBias` is Valve's −262144 and `DecalRenderStateConformanceTests` parses the
> number out of `materialsystem_config.h` to check it. What settled the units was `togl` — see the
> reversal recorded under D46 — and what settled the behaviour was rendering it:
> `OverlayOcclusionRenderTests` puts an occluder either side of the bias's reach and measures which
> surface wins each pixel.
>
> The caution was not baseless, it was just aimed at the wrong thing. The constant genuinely does
> misbehave under an ORTHOGRAPHIC projection, where depth is linear over a whole map's height and
> 1.6% of the range is about twenty-five world units. That is D49's problem, not the constant's, and
> D49 is removing the camera responsible.

---

## D49 — the orthographic camera goes; the overhead view becomes a placement of the free camera

**Owner's direction, 2026-08-21**, stated while the decal bias and the height cut were both being
diagnosed as camera-dependent: *"we will likely actually get rid of the ortho cam, basically make it
just the default placement for the free cam by matching what the ortho sees with the free cam."*

**And it is not a change of mind — it is where the design was always heading.** The owner's account,
given twice and in this order:

> *"thats what i meant to do in the first place, but you ai made the ortho cam first."*

> *"the ortho cam is probably mostly my fault, i didnt really know the design completely at first,
> and didnt ecpress that the first cam should be like valves cam, just said i wanted a top down map
> view."*

**The second is the accurate one and it corrects the first, so it is what this entry is built on.**
There was no override. The requirement was "a top down map view", an orthographic camera is a
perfectly ordinary way to read that, and it went in on **2026-08-12** (`af03199`, the third viewer
commit ever) without anybody being wrong.

**What it cost anyway, which is the part worth keeping.** Nine days later that reading had produced a
second projection, a decal constant retuned to suit it that was wrong the moment a real camera
existed, a height cut that is not a height, a reflection gap with no eye vector, and — twice — an
attempt to reconcile the two projections that had to be reverted.

**So the lesson is not about whose fault it was.** It is that an underspecified requirement gets
resolved into a design decision, and the resolution then reads as the requirement. `TopDownCamera`
appears in the history with reasons attached, because that is how a considered implementation is
written up; nothing recorded that "top down map view" admitted more than one reading, or that a
projection had been chosen where only a viewpoint was asked for. Every later decision therefore
treated it as ground rather than as a choice to revisit — including two attempts, on 2026-08-14 and
2026-08-21, to make Valve's decal bias work across both projections rather than asking why there
were two.

**The practice that would have caught it**, and it is cheap: when a request admits more than one
implementation and one of them is load-bearing, say which was picked and why *at the time*, in the
same commit. "Top down map view — implemented as an orthographic projection rather than a high
perspective camera, because X" would have left a thread to pull. A design decision recorded as a
design decision can be revisited; one recorded as a requirement cannot.

**Recorded now, before it is done, because it changes what is worth building today.** Several open
items exist only to reconcile two projections, and reconciling them is wasted work if one is leaving.

| item | if the ortho camera goes |
|---|---|
| **B135**, the decal depth bias | the two-rasteriser-state design is unnecessary — one projection has one answer. The `2^24 / worldRange` formula and `DefaultDecalBias` become dead code, and the fix is `LESS_EQUAL` against coplanar fragments, which was the right shape regardless |
| **B136**, the height cut | must be clipped on world Z. Today the shader clips `SV_POSITION.z` and the comment calls depth "height", which is true only looking straight down — with no such camera the shortcut is never valid rather than sometimes valid |
| **B126**, no reflections under ortho | moot. It exists because an orthographic projection has no eye position to mirror about, and this project's own convention would have had to be invented |

**Why it is the right direction, in the terms this project already uses.** The overhead view is a
placement, not a projection — what it is *for* is seeing the whole map at once, and a perspective
camera placed high and looking down does that. Keeping a second projection to express a camera
position has been paying for itself in exactly the coin recorded three times today: a quantity that
is derived under one projection and fundamental under none gets written as whichever is cheaper, and
its comment records the equivalence as a definition. See
`docs/memory/build-time-shortcuts-assume-the-camera.md`.

**Not started, and nothing has been removed yet.** The work is a free-camera placement that
reproduces the current framing — fitting the map's bounds in view from above — and only then the
removal of `TopDownCamera`. Order matters: deleting first would lose the reference the replacement
has to match.

**One thing to check when it is done, because it is the reason the ortho camera survived this long:**
whether the overhead view still reads well under perspective. A high perspective camera showing the
whole map has convergence an orthographic one does not, and that difference is a matter of taste
rather than correctness — so it is a question for the owner's eyes, not for a test.

**What it does not license.** Deleting the ortho paths pre-emptively, or leaving B136 unfixed on the
grounds that its camera is going. The height cut is wrong under the free camera *today*, which is the
camera the owner is using.

---

## D50 — the convention audit against TcgDex.CSharpSdk: adopt all four, refuse one

**Source: the TcgDex.CSharpSdk agent, at the owner's direction**, comparing the convention-bearing
files of both repositories — `.gitattributes`, `.editorconfig`, `Directory.Build.props`,
`Directory.Packages.props`, the workflows, `dotnet-tools.json`, `GlobalUsings`, `docs/memory`.
Written up in `PinKushin/TF2DEMOSALVAGE-LOG.md`, 2026-08-22 00:31.

**Every claim was checked against this repository before acting.** The log's own convention says an
outside observation is a claim until the project's agent has run it, and the standing instruction
here is not to take another agent's results at face value. All four held: no CodeQL workflow (only
`fuzz`, `mutation`, `test`), no `NuGetAudit`, no `Directory.Packages.props`, and no
`InvariantGlobalization`.

### Adopted

**CodeQL** (`.github/workflows/codeql.yml`). The audit's own argument for it is the right one and
worth restating: this repository is the *stronger* candidate of the two. Almost everything here
parses hostile binary from strangers — demos from ESEA, ETF2L and archive.org, BSP maps, VTF
textures, MDL models — and there is a fuzzing harness whose entire job is to feed the decoders
malformed bytes. A REST client has an attack surface; a parser IS one.

**What it adds over the analyzers already here**, which is the question worth answering before
adding a second tool: `AnalysisMode=All` plus SonarAnalyzer is a strict stack, but it is
per-compilation and largely syntactic. CodeQL builds a database and asks **interprocedural**
questions — whether a length read out of a file reaches an allocation or an index without passing a
bound, across method and assembly boundaries. That is the shape of every parser defect in
`RISKS.md`, and it is the shape a per-file analyzer cannot see.

Scoped to `Core` and `Content` explicitly rather than by autobuild, because the Viewer3D projects
are `net10.0-windows` and cannot build on ubuntu — an autobuild would fail or quietly analyze a
subset. Those two are also where the hostile input is actually read.

**`NuGetAudit`**, in `Directory.Build.props`, with `NuGetAuditMode=all` and `NuGetAuditLevel=low`.
The mode matters more than the switch: the SDK default has historically covered **direct**
dependencies only, so an advisory against something a package pulls in would not have been reported.
`low` because a severity threshold is a decision about which vulnerabilities to ignore, and a few
dozen packages is not a graph that needs triage. Paired with `TreatWarningsAsErrors`, which is what
turns a new advisory into a failed build rather than a line that scrolls past.

**Central Package Management** (`Directory.Packages.props`), with
`CentralPackageTransitivePinningEnabled`. Versions had lived in twelve `.csproj` files.

**What it fixes is drift that has not happened yet, and that is worth saying plainly rather than
overselling:** the inventory taken first found every package on exactly one version across all
twelve projects, so nothing was broken. What was missing is anything that would keep it that way —
seven test projects each pinned NUnit, Shouldly, the test SDK and the adapter separately.

The clearest case in the repo is Silk.NET: its four packages are generated together, and a
mismatched pair between DXGI and Direct3D11 surfaces as a marshalling fault at runtime rather than
as a restore error.

Transitive pinning is on because auditing transitively (`NuGetAuditMode=all`) while letting
transitive *versions* float would be half a decision. `TargetFramework` stays in each `.csproj` —
CPM centralises versions, and the Stryker/Buildalyzer problem is a different property.

**A CI code-coverage gate**, in the unit job, via `build/assert-coverage.sh`.

**Gated per ASSEMBLY, not per report, and that distinction is the whole test.** A Cobertura file's
root `line-rate` averages every assembly the run loaded, including ones the suite never touches.
Measured 2026-08-22:

| suite | file total | the assembly under test |
|---|---|---|
| `Core.Tests` | 88.8 line / 83.9 branch | **Core: 96.0 / 89.5** |
| `Cli.Tests` | 37.1 line / 33.5 branch | **Cli: 99.6 / 97.0** |

Cli's file number is dragged to 37% by Core sitting at 56% in its report. **A gate on the file total
would have been set to something below 37 and could then never fail** — the same instrument fault as
everything else in this repository, with the same tempting wrong fix of adjusting the threshold
instead of the measurement.

Floors are 90/85 and 95/92: a ratchet below the current numbers, deliberately a "don't regress off a
cliff" line rather than a target. The owner's framing is that implementations are being taken fast,
so this must not become a tax on writing code. The mutation score stays a fluctuating signal rather
than a gate (`docs/memory/mutation-score-is-not-the-goal.md`).

**Not extended to the Windows job, and that is a scoping decision rather than an omission.**
`Viewer3D.Tests` creates real Direct3D devices and skips what it cannot run, so its coverage in CI —
on a runner with no GPU — would differ from a local run and move with the runner image rather than
with the code. A floor that drifts for reasons unrelated to the commit is worse than none.

### Also found while adopting these

Two things the audit did not raise, noted here rather than acted on:

- **`Content.Tests` is not run by CI at all** — 612 tests, including every BSP, VTF and MDL reader
  test, gated only by the local `build/gate.sh`.
- **The CI count floors are far below the real counts** — Core 1000 against 1491, Viewer 340 against
  570. `docs/memory/read-the-trx-total-not-the-console.md#a-floor-must-track-the-number-it-guards` is explicit that a floor is only a
  guard while it is close to the number it guards, and the workflow's own comment says so. Not
  changed here because CI's counts are not the local ones and I cannot run CI to measure them.

### Forbidden, and this is the entry that matters most

**`InvariantGlobalization` must never be set in this repository.** The SDK sets it; the audit
flagged it as the one thing not to copy, and that flag is correct.

It strips ICU and culture data, and `docs/memory/international-names-are-required.md` records the
defect it would resurrect: a player named `miałker` came through the demo header as `mia??ker` while
the `userinfo` table read the same name correctly — **both plausible, in the same dump, and only
visible because they disagreed**. This project's inputs are strangers' player names by definition.

Correct for a REST client with no culture-sensitive string work; wrong here. It is written into
`Directory.Build.props` as a comment beside the settings that *were* adopted, because the natural
way to act on a convention audit is to work down the list, and this is the entry that has to survive
somebody doing exactly that.

**The transferable point.** A convention audit is "adopt what fits", not "match the other repo" —
and the fit is decided by what the code does, not by which repo is stricter. The same document
recommended two things this repo should take from a REST-client SDK and one it must refuse, and
getting the third wrong would have cost more than the first two gained.

---

## D51 — game audio: Valve's mixing reproduced by us, `Silk.NET.XAudio` as a dumb sink

**Owner's direction, 2026-08-22**, on starting game audio: *"its kinda boring watching demos without
game audio"*, then, weighing the output API: *"silk i think, unless it makes more sens to match
valves audio which is probably WASAPI"* and *"valve has decent 3d audio, 1.6 is the gold standard
imo, source is worse but not bad"*.

### The question was the wrong one, and answering it properly reframed the work

"Match Valve's audio API" is a non-question, because **Valve does not use a 3D audio API**. The
engine mixes in software — computes per-channel gains, spatialises to stereo, sums into a paint
buffer — and hands finished PCM to the operating system. Which OS API receives that PCM has no
bearing on what anybody hears.

So the parity question is entirely about the **mixer**, and the output device is a sink.

### Why not OpenAL, which was the first suggestion

**OpenAL would do the spatialisation for us, and its model is not Valve's.** Distance attenuation,
panning and the doppler treatment would all be OpenAL's, in exactly the place the owner says Valve
is good. Worse, it would sound *plausible* — a distance falloff that is merely a different curve is
not something a screenshot or an assertion catches, and it would be very hard to unpick later.

Using OpenAL purely as a stereo sink avoids that and wastes its only advantage.

Two practical points settle the rest:

- **`Silk.NET.XAudio` is version 2.23.0**, the same version as the four Silk.NET packages this
  project already ships. No new vendor, and the version is already pinned centrally (D50).
- **XAudio2 is an OS component, so there is no native binary to build or ship.** OpenAL Soft needs
  one per architecture, and this project already has friction there — `tools/native-audio/build.ps1`
  builds celt and speex, and CI carries a whole step for it.

### The mixer is closed, and that is a decompiler job rather than a wall

`snd_dma.cpp` and `SND_Spatialize` are not in `source-sdk-2013`; the mixer lives in `engine.dll`.
That binary is already imported in the Ghidra project from the `$decal` work
(`docs/memory/where-the-game-and-clients-live.md`), so this is an afternoon's habit rather than an
expedition — the same conclusion `findings/18-decals.md` drew.

What **is** published gives the frame to hang the recovered rules on, in `public/soundflags.h`:

```c
SNDLVL_NORM = 75
#define SNDLVL_TO_ATTN( a ) ((a > 50) ? (20.0f / (float)(a - 50)) : 4.0)
#define ATTN_TO_SNDLVL( a ) (soundlevel_t)(int)((a) ? (50 + 20 / ((float)a)) : 0)
#define MAX_SNDLVL_BITS  9      // 0-255 regular, 256-511 goldsrc-compatible
#define MAX_ATTENUATION  3.98f  // attenuation * 64 in 8 bits
```

**Note the reserved range.** Soundlevels 256–511 are "reserved for sounds using goldsrc
compatibility attenuation" — Valve kept the 1.6 model addressable from Source, which is worth
knowing given the owner rates 1.6 as the better of the two.

The engine-side parameters are **not** in the SDK at all — `snd_refdb`, `snd_refdist`,
`snd_foliage_db_loss`, `snd_gain_max`, `snd_gain_min` return nothing from a full grep of the
checkout. Those cvars ARE the attenuation model, which is what makes them the decompiler's anchor:
find their registration, and the function that reads them is the curve.

### The layering this produces

| layer | source |
|---|---|
| sound events | already decoded — `DecodedSound` from `svc_Sounds` |
| name to file | `SoundName` (prefix characters, done), then soundscripts |
| WAV/MP3 to PCM | ours, no dependency |
| **spatialisation and mix** | **Valve's rules, recovered from `engine.dll`** |
| output | `Silk.NET.XAudio`, fed finished stereo |

### Assets are read from the user's install and never packed

Owner, same conversation: *"those wav files are in the tf2 folder right? we are not needing to pack
them? I dont want to include wav files in this program"*.

Correct, and it needs no change: sounds are read through `GameArchives.Read`, the same path models,
textures and maps already use, and D32 makes the user's install read-only to this project. Nothing
is copied into the repository and nothing is redistributed — decoded PCM exists in memory for as
long as it is playing.

That also disposes of the size objection on its own terms: a WAV's cost is a storage cost, and this
project never stores one.

## D52 — one place knows where the game is installed, because 73 places did

**Decided 2026-08-22, while writing the soundscript conformance suite.**

Tests that read TF2's shipped data — VMTs, BSPs, VPK archives, soundscripts — each carried their own
copy of the install path: an environment-variable check, a list of Steam library roots, and a file
whose presence proved the folder was really the game. Seventy-three files had one.

**A copy of that lookup was already corrupt, and it had disarmed a test without breaking a build.**
`BspModelsTests` held the path as

```
@"F:SteamLibrarysteamapps<0x0F>mmonTeam Fortress 2<TAB>f"
```

— `\common` and `\tf` run through escape interpretation, inside a verbatim string where C#
interprets nothing, so the mangling happened before the file was written. The test looked the path
up, found nothing, and took its `Assert.Ignore` branch. **A skip is not a failure**: it passes the
gate, it passes the count floor, and it prints nothing anyone reads. The map had gone unread for an
unknown length of time behind a green suite.

**So the decision is not "tidy the duplication".** It is that a hardcoded absolute path is an
unfalsifiable claim about a machine, and repeating it 73 times makes it unfalsifiable 73 times over.
One copy can be wrong; it cannot be wrong *invisibly*, because everything that reads game data fails
together and the failure is loud.

`GameInstall` lives in `tests/Tf2DemoSalvage.SdkReference` beside `SourceSdk`, which exists for
exactly the same reason at smaller scale — its own header says "One place that knows where the SDK
lives, because three had it." The two are now symmetrical: `Root`, `Available`, `Missing`, and
accessors that return null for an absent file so the caller skips rather than throws.

**Existence is checked inside the helper rather than left to callers**, because the corrupt path
proved the check is precisely where the silence gets in. `Vpk("tf2_misc")` exists separately from
`Find(...)` for the same reason: every caller spelling `_dir.vpk` itself is another chance for a
misspelling to skip instead of fail.

**What was NOT done, deliberately:** the other 72 files were left alone in this change. Converting
them is mechanical, touches a large number of test files, and belongs in its own commit where the
count floors can be read as evidence that nothing was lost. Only the corrupt one was migrated, plus
the files this change added.

**Related:** `docs/memory/edit-files-with-the-file-tools.md` (how the corruption got there),
`docs/memory/one-place-or-it-drifts.md`, `docs/memory/measure-the-output-not-the-capability.md` (a
fallback branch making a dead test look healthy).

## D53 — sound belongs to the audio project, including its own parsing

**Owner's direction, 2026-08-22.** On finding the soundscript reader, the WAV reader and the
attenuation constants spread across `Tf2DemoSalvage.Content` and `Tf2DemoSalvage.Core`:

> i kinda figured the audio would be in the audio project

and, on the principle behind it:

> i figured either all the audio should be in audio or audio should be renamed to voice if its
> solely dealing with voice audio lol, but i think the audio project makes more sense, we already
> seperate projects based on what they are doing, the parser is seperate from the 3dviewer which is
> seperate from the audio and even its own parsing logic

### The tension this resolves, and it was a real one

`SoundScript` reads a KeyValues file. So does `ItemSchema`, and so does `VmtMaterial`, and both live
in `Tf2DemoSalvage.Content` — which is organised as "the game's file formats". By that rule a
soundscript reader belongs in Content, and that is where it was first written.

**The owner's rule is different and it is the better one: projects are split by WHAT THEY DO, and
each owns its own parsing.** Under that rule the file's syntax is irrelevant to where the reader
lives. A soundscript is not interesting because it is KeyValues; it is interesting because it says
how loud a shotgun is. That belongs with everything else about sound.

The naming observation is the sharpest part of the argument: the project was called `Audio` while
containing only voice-chat codecs, so either the contents were wrong or the name was. Renaming it to
`Voice` was a live option and was rejected in favour of making the name true.

### What moved

| from | to |
|---|---|
| `Content/Assets/RiffWave.cs` | `Audio/RiffWave.cs` |
| `Content/Assets/SoundScript.cs` | `Audio/SoundScript.cs` |
| `Content/Assets/SoundScriptCatalog.cs` | `Audio/SoundScriptCatalog.cs` |
| `Core/Net/SoundAttenuation.cs` | `Audio/SoundAttenuation.cs` |

with their five test files. Counts: core −7, content −33, audio +40. **The arithmetic balancing
exactly is the evidence that nothing was lost**, which is the only check a move like this really
has.

### What did NOT move, and why

**`SoundName` stays in `Core/Net`.** It parses the `soundchars.h` prefixes off a precached name, and
`DemoTraceWriter` and `SoundNames` — both in Core — use it to write the text trace. Moving it would
mean `Core` referencing `Audio`, and Core references nothing on purpose. It is also genuinely
wire-level: it decodes a name out of the demo's string table, which is parsing the demo rather than
playing a sound.

### The cost, stated rather than hidden

`Audio` now references `Content` for one type, `KeyValuesReader`, and so drags in the BSP, VTF, VPK
and studio-model readers it will never call. No cycle — nothing references `Audio` — so this is
weight, not entanglement. If it becomes annoying, the fix is to extract `KeyValuesReader` into a
small shared primitive, not to move the soundscript reader back.

## D54 — the viewer follows MVP, not MVVM; recorded late, and the delay is the finding

**Owner's decision, made early in the project and NEVER WRITTEN DOWN until 2026-08-22.**

> it was something i specifically talked about because MVVM doesnt work well on winforms

> its also the obvious thing we should have been using even without me mentioning it because its
> [...] win forms and was made to use MVP

### The decision

The WinForms viewer follows **Model-View-Presenter**.

**The owner opened by naming MVVM** — but as the only pattern he knew, not as a position:

> we didnt decide on every architectural decision yet, are we using MVVM, i kinda want to use MVVM
> and winforms

Clarified by him afterwards, and it changes how this reads:

> the argument for mvvm from me was only that it was the only thing i knew, thats why i asked about
> other ones

So this was **a question, not a preference that was overturned**. Worth stating plainly, because the
first draft of this entry framed it as the owner being "argued out of" MVVM, which invents a
contested decision where there was an open one. It also means the reasoning below carries the entire
weight of the choice: nothing was traded away for it, and there is no dissenting position to
reconsider — only an argument that either holds or does not.

**The argument that won, recovered verbatim on 2026-08-22 from the planning conversation** — and it
is not the one this entry first claimed:

> The reason MVVM's binding felt shaky as a fit and MVP doesn't isn't really about familiarity —
> it's that **MVP's boundary can be made a compiler error**, not just a convention someone (or
> something) has to remember to follow. If `Presenter` classes live in a project that has no
> reference to `System.Windows.Forms.dll` at all, then a Presenter reaching for a `Button` or a
> `Control` doesn't compile.

Two supporting reasons, both recovered with it:

- **It composes with the TDD requirement.** A Presenter test needs a fake `IView` that records what
  was called and nothing else — no WinForms runtime, no STA thread, no window. On this project that
  is worth more than usual: the UI suite takes the desktop and needs `run-exclusive.ps1`, which is
  why the `ui-suite-optional-until-ui-grows` memory existed; `docs/memory/ui-tests-run-every-time.md` retired it.
- **MVP is old and boring, and that is a point in its favour**, because "a well-known, decades-old
  pattern name gives an AI a strong, consistent prior to pattern-match against; a bespoke in-house
  architecture has to be re-explained perfectly every time or it drifts inconsistently across
  files."

### This entry originally recorded the wrong reason, which is worth keeping

The first version of D54 said MVVM was rejected because "its binding model is WPF-shaped and
WinForms cannot express it — no `ICommand`, no `DataTemplate`". **That was a reconstruction and it
is not what happened.** It was inferred from the owner's later recollection, *"it was something i
specifically talked about because MVVM doesnt work well on winforms"* — which is a compressed memory
of a much more specific argument about **enforceability**, not about binding.

Both are now recorded because the gap between them is the point. `CLAUDE.md` says to write the
owner's reasoning in his words where he gave it *"rather than your reconstruction of it"*, and this
is what the failure looks like when it is subtle: the reconstruction was plausible, technically
defensible on its own terms, and would have been quoted as authoritative by anyone who found it. A
reader acting on the wrong version would have concluded that MVVM becomes acceptable wherever
binding is good enough — when the actual reason has nothing to do with binding and does not weaken
anywhere.

- **Model** — already correct: `DemoTimeline`, `MapScene`, and the `Core` / `Content` / `Audio`
  projects behind them.
- **View** — `MainForm`, reduced to controls, events and property setters. No decisions.
- **Presenter** — does not exist yet. This is the whole of the work.

### Why it is being recorded now instead of then

**It was not deleted. It was never written.** Checked rather than assumed, across 1,225 commits:

```
git log -S"MVP" --oneline --all          # no results
git log -S"Presenter" --oneline --all    # no results
git log -S"Model-View" --oneline --all   # no results
git log --diff-filter=D --name-only -- 'docs/*'   # no docs ever deleted
```

The owner's account is that this took **over an hour to decide** and was discussed specifically. None
of that reached the repository, so the reasoning — including the rejection of MVVM, which is the
valuable half — existed only in a conversation that is gone.

**And it was decided before the repository existed, which is what makes the loss structural rather
than incidental.** Owner:

> an hour of reasoning at the very start before the repo was even made is what makes it hurt the
> most

`CLAUDE.md` opens by stating that this project *"was planned in a Cowork conversation before any code
existed"*, and that `ROADMAP.md` and this file are where that planning survives. Carrying pre-repo
reasoning forward is the entire purpose of the initial scaffold commit — `7c83a6e`, *"Initial
scaffold: architecture, decisions, and corpus seed"* — and MVP did not make it in. The one document
whose job was to prevent exactly this is the document that dropped it.

**The root cause, established afterwards: the planning session was a CLOUD session, and nothing
crosses that boundary.** The owner's first assumption was that it had been local:

> i thought i did it local, but if it was on clowd then that was probably the real issue

Checked, and it holds. The four memories that session reported writing are in none of the nine local
project memory directories nor in `~/.claude/memory`, and its transcript is not in
`~/.claude/projects/` — the one apparent `MVVM` hit in a local transcript turned out to be base64
inside an encoded blob. A Cowork session's memory and transcript are both server-side, so **the only
thing that crosses to the machine is what somebody writes into a repo file before the session ends.**

That makes the handoff document the single point of failure, and this one had the right instructions
and still leaked: `CLAUDE.md` opens by saying the project was planned in a Cowork conversation and
that `ROADMAP.md` and this file are where that planning survives. The mechanism was understood. MVP
did not make it through.

**The lesson generalises past MVP: a decision made before the first commit has no code to leave a
trace in.** Every later decision is at least inferable from a diff — someone can look at the codebase
and reconstruct that a choice was made, even without the reason. A pre-repo decision leaves nothing
at all, so if the scaffold omits it, it is gone with no evidence that anything is missing. Those
decisions need recording *first* and checking *hardest*, and the check is to read the list back to
the person who made them.

**This is exactly the failure `CLAUDE.md` already describes for test naming**: a convention that
lives only in someone's head, or only in the surrounding code, drifts, and nobody can distinguish
drift from a decision. It cost the same thing here that it cost there — the code grew for two weeks
in a shape nobody had agreed to, and the divergence was invisible because there was nothing to
compare against.

### The state it is being recorded against

`MainForm.cs` is **4,436 lines, 95 methods and 103 fields**. It calls `DemoTimeline.Build` itself,
holds `_timeline`, and carries domain helpers such as `HeldWeaponModels(DemoTimeline)`. That is a
form doing a presenter's job, and it is the largest file in the viewer apart from the renderer.

### What this buys beyond correctness of pattern

The viewer's 8 UI tests take the desktop and need `run-exclusive.ps1`, which is why
`ui-suite-optional-until-ui-grows` existed at all (`docs/memory/ui-tests-run-every-time.md` has since retired it). **A presenter is testable in the
ordinary suite** — no window, no desktop lock, no focus stealing — so the same logic that today can
only be checked by driving a real form becomes six ordinary unit tests. That is a direct answer to a
measured, recurring cost in this project rather than an abstract benefit.

### Sequencing

Owner, same conversation:

> once we finish this audio shit we will have to redo the 3dviewer/winforms project to properly
> follow MVP

So: finish the audio pipeline, then retrofit MVP. Not started here.

## D55 — the MVP contract: what the Form may not do, and where the Presenters live

**Recovered 2026-08-22 from the planning conversation, alongside D54.** These are the rules that
were agreed with MVP and never written down, so the viewer was built without them.

### The three roles

**View is a thin interface, not the Form.** The shape agreed at the time:

```csharp
public interface IDemoViewerView
{
    event Action PlayPauseClicked;
    event Action<int> ScrubberMoved;      // tick the user dragged to

    void SetCurrentTick(int tick);
    void SetPlaybackState(bool isPlaying);
    void SetEventList(IReadOnlyList<TimelineEvent> events);
}
```

`DemoViewerForm : Form, IDemoViewerView` implements it, and its job is *"purely mechanical
translation"* — a real button click raises `PlayPauseClicked`; `SetCurrentTick(500)` sets a label and
moves the scrubber. No knowledge of what a tick means.

**The tell, and it is a good one:**

> If a Form method needs an `if` statement about business state, that's the tell it's doing the
> Presenter's job.

**Presenter** holds the interface, not the concrete Form, plus the logic — "when the scrubber moves
to tick X, ask the parsed demo for the state at that tick, then push the result to the view". A
plain C# class with **zero UI framework dependency**.

**Model** is `Tf2DemoSalvage.Core`'s parsed demo and playback state. The Presenter mediates; Model
and View never know about each other.

### The assembly boundary is the mechanism, not the pattern name

This is the load-bearing rule and the reason MVP was chosen at all (D54): **Presenters live in a
project with no reference to `System.Windows.Forms`**, so a Presenter touching a `Button` fails to
compile. Only the Forms project references both the presentation layer and WinForms. The dependency
graph enforces the rule rather than a comment asking politely.

### The failure mode to watch, named in advance

> A single Presenter can grow into a "God Presenter" if one `IView` interface tries to cover too
> much — e.g., cramming playback controls, the event list, and render-surface state into one
> `IDemoViewerView`.

The fix is the D6 one: **several small view interfaces per cohesive concern** —
`IPlaybackControlsView`, `ITimelineEventListView`, `IRenderSurfaceView` — composed together in the
Form, rather than one interface that does everything.

**Current state, for honesty:** `MainForm.cs` is 4,436 lines, 95 methods and 103 fields, calls
`DemoTimeline.Build` itself and carries domain helpers. It is the God Presenter and the View at
once. The retrofit is queued behind the audio work at the owner's direction.

## D56 — enterprise patterns are refused; the decode path stays low level

**Recovered 2026-08-22 from the planning conversation.** The owner asked whether any enterprise
patterns would help, and the answer was a deliberate refusal rather than an omission — which is
exactly the kind of decision that leaves no trace in code and so cannot be inferred later.

> is there anything im not thinking of like maybe some enterprise patterns that will come in handy
> for this, or instructions to keep things as low level as possible for speed, because this app has
> to be super performant

### Refused, and why

Repository/Unit-of-Work, heavy DI containers, CQRS/MediatR pipelines, layered DTO + AutoMapper
stacks. They exist to let large teams work independently, decouple deployment, or abstract swappable
infrastructure. This is one developer plus an AI, one data source, one output format at a time —
so they are not merely unnecessary ceremony, they **fight the stated performance goal**: every
mapping layer, container resolution and repository abstraction is indirection and allocation
multiplied across thousands of demos in a batch.

### Kept, both already implied by earlier decisions rather than new ceremony

- **Strategy**, for per-protocol quirk handling (D1/D6's Open/Closed point) — one implementation per
  version range, selected once per file at parse start. This is the actual mechanism that makes "a
  new TF2 era does not require touching working code" true.
- **Builder**, optionally, for assembling the parsed result incrementally — *"only if the result
  object ends up complex enough to warrant it; don't add it preemptively."*

### The low-level rules, as agreed

| Rule | Reason given |
|---|---|
| **Span/Memory zero-copy parsing** | read over `ReadOnlySpan<byte>`, no intermediate `byte[]` per field. This is the specific capability that makes deferring native C (D2) justified rather than optimistic |
| **Memory-map the `.dem`** (`MemoryMappedFile`), not `File.ReadAllBytes` | avoids double-buffering a file that can be tens of megabytes for a long STV demo; lets the OS page cache work |
| **Structs, not classes, on the hot path** | tens of thousands of ticks × many entity deltas; class instances there are GC pressure that shows up in profiling |
| **No LINQ and no exceptions in the decode loop** | LINQ's iterator/delegate allocations and .NET's exception unwinding are both hot-loop traps. Malformed input is `TryParse`-shaped; exceptions are for outer-boundary failures ("this isn't an HL2DEMO file at all") |
| **Streaming/callback emission** | not "materialise every tick into one giant list first". Pairs with MVP's push model on the viewer side |
| **Parallelise across the corpus, never within one file** | a demo's command stream is inherently sequential — each tick's entity state depends on the prior tick's delta — so the throughput lever is a producer/consumer pipeline over many files, each decoded efficiently single-threaded |
| **BenchmarkDotNet from day one on the decode hot path** | D2 defers native C on the bet that C# is fast enough, *"and that bet needs actual measurement, not assumption"*. A benchmark showing a primitive cannot hit throughput in C# is the evidence D2 requires before reaching for C |

### What was actually done, measured against the above

- **Memory mapping**: adopted — 23 files use `MemoryMappedFile`. Never recorded until now.
- **Structs on the hot path**: adopted, extensively — the repository is full of record structs, to
  the point that `docs/memory/nullable-pattern-on-a-struct-is-dead-code.md` exists because of it.
- **Strategy for protocol quirks**: adopted.
- **Enterprise patterns**: correctly absent — no AutoMapper, MediatR or CQRS anywhere.
- **BenchmarkDotNet "from day one"**: **not honoured.** It was added on 2026-08-21, two weeks in and
  only when the MP3 decoder question forced it. D50 records adding it as though it were a new idea,
  because the decision requiring it had been lost.
- **No LINQ in the decode loop**: **unverified, and 97 files under `managed/` use LINQ.** That is not
  itself a violation — the rule is about the decode loop, not the codebase — but nothing has ever
  checked which of those are on the hot path. Filed as a risk rather than claimed either way.
- **Parallelise across the corpus**: not applicable yet; no batch mode exists.

## D57 — the era this project exists for, in the owner's words

**Recovered 2026-08-22 from the planning conversation.** Previously in this repository only
second-hand, as an assistant's paraphrase, and therefore never treated as scope.

> this is a niche within a niche not many people are going to use this im sure, but i wanna try its
> kinda important to me becasue i played tf2 from season 12 to the season right before esea ended
> tf2 maybe 2 seasons before

**Corrected 2026-08-22, immediately, because the first version of this entry got the scope wrong.**
It read the quote above as the *boundary* of what the project supports. It is not:

> the era scope is fully season 2, tf2 beta, till today, but the esea time period is the big thing
> im trying to get back the demos for

**Scope is the whole history — TF2 beta and season 2 through today. The ESEA period is the
PRIORITY within that, not the edge of it.** Those are different claims and conflating them would
have quietly licensed dropping support for anything outside a window, which is the opposite of the
project's founding sentence: *"we need to plan out how to parse tf2 demos of arbitrarily old age"*.

So the personal motivation and the technical scope are separate facts, and both are worth keeping:
the demos most wanted back are the ones from seasons this person played, and the parser is meant to
read everything from the beta onward regardless.

### Why it changes a priority rather than just adding colour

`docs/TIMELINE.md` treats protocols **17–23** as the remaining gap on the era axis — twenty-one
months between protocol 16 (15 June 2011) and protocol 24 (25 March 2013) — and has a whole section
on failing to find a specimen. It is currently framed as a completeness problem.

**The 17–23 gap sits inside the ESEA window, which is the priority band.** That moves it from "the
axis has a hole" to "the demos most wanted back may be exactly the ones we cannot decode" — a
different priority entirely, even though every era remains in scope.

Note the gap is a *decoding* priority, not a scope boundary: protocols 11 through 16 and 24 are
already measured and supported, so nothing outside the ESEA window is at risk from ranking 17–23
first.

**Stated as conditional on purpose, because the dates are not established.** ESEA season numbers
have not been mapped to calendar dates anywhere in this repository, and guessing them would be the
same error as dating a demo from its protocol number (`docs/memory/era-axis-is-measured.md#z1800-is-modern-not-2015`).
The mapping is discoverable rather than unknowable: `http://demos.igmdb.org/` carries **per-season
directories**, already cited in `docs/findings/01-container.md`, so a season maps to a date range by
reading what is in it.

**Do that before acting on this entry.** Until then the claim is "the target era plausibly overlaps
the gap", not "it does".

### Immediate application

Twenty demos from roughly 2011, from professional matches, are expected shortly. Protocol 16 is
dated 15 June 2011, so anything recorded after that date is a candidate for 17–23. **Read the
headers before anything else** — the protocol is in the demo header and needs no client — and apply
`tools/corpus/manifest.json`'s rule: a new protocol earns a place in gcor, everything else goes to
lcor, because GitHub's free LFS tier is 1 GiB/month and every CI job pays for it.

## D58 — the name is one fused word, because a dot must split two real things

**Recovered 2026-08-22 from the planning conversation.** The repository went `tf2-demo-parser` →
`tf2-demo-salvage` → `Tf2Demo.Salvage` (proposed) → **`Tf2DemoSalvage`**, and only the final name
survived into the repository. The rule that produced it did not.

### The rule, in the owner's words

> well this isnt an add on to another tool so I dont really like the dot, if the front wasnt tf2demo
> making it look like it was a plugin or addition for another app that would work, but I dont have a
> buisness name to put in front like newtonsoft, the base project everthing else is built on
> shouldn't have a dot thats not needed in it imo either, i dont really like that convention, because
> it cause some dots in your dot notation in code to not actually be real dot notation, there is no
> way to split newtonsoft from json and anything work so why not just call it NewtonsoftJson imo

**A dot is legitimate only when it separates two independently real things.** `Newtonsoft.Json`
earns one — a business and a library. `TcgDex.CSharpSdk` earns one — an API and which per-language
SDK this is. `Tf2Demo.Salvage` earns nothing, because there is no separate `Tf2Demo` product this
attaches to, so the dot would be decoration that *looks* like namespace structure.

The sharpest part is the last clause: a decorative dot **makes some dots in dot notation not real
dot notation**. `Newtonsoft.Json` cannot be split at its dot and have either half mean anything.

### What follows from it

- **The repo is `Tf2DemoSalvage`** — fused, PascalCase.
- **The namespaces follow**: `Tf2DemoSalvage.Core`, `.Cli`, `.Content`, `.Audio`, `.Viewer3D`. Those
  dots *are* the legitimate kind — product root, then a specific sub-project.
- **`Tf2`, not `TF2`**, which is .NET's convention for a three-character abbreviation.
- **PascalCase over kebab-case**, matching the owner's other repositories and .NET open source
  generally (`Newtonsoft.Json`, `AutoMapper`, `CommunityToolkit.Mvvm`), against the JS/Python/Rust
  lean toward kebab.

### Not a reason to rename anything else

The owner second-guessed `TcgDex.CSharpSdk` on the strength of this and was talked out of it:

> honestly that name for the sdk was probably bad because i used the tcgdex name like that with a
> dot, but i decided on that naming a long time ago to differentiate me from the already existing sdks

That dot is the legitimate kind — the language stands in for the product name, distinguishing this
SDK from siblings for the same API. The rule is *"a dot must split two real things"*, not *"dots are
bad"*, and applying it correctly leaves `TcgDex.CSharpSdk` alone.

### Inside the code: .NET conventions win, and the exception is narrow

**Added 2026-08-22.** This repository carries two standing instructions that can conflict — *match
Valve's conventions* and *keep to proper .NET naming* — and which one governs was never written
down. The owner's ruling:

> ive told you to match valve, ive also told you to keep to proper .net naming conventions wherever
> possible. The only time our naming may not be able to be .net convention, is when we have to name
> it to match the sdk or it wont be called

**The principle behind it, stated separately because it is broader than naming:**

> proper porting means using the conventions of the language you are porting to

That is the general rule and the naming ruling is one consequence of it. Transcribing a routine from
Valve's C++ into C# is a *port*, and a port that carries the source language's conventions across is
a bad port — Hungarian prefixes, `::`-flavoured static helpers, out-parameters where a tuple or a
record belongs. The behaviour is what must match; the spelling and the shape should look like the
language it now lives in. The owner has applied this consistently elsewhere, asking of NLayer —
itself a port of a Java decoder — whether "they at least do it properly and follow c# conventions".

**So .NET conventions govern identifiers, and the exception is not stylistic — it is when the name
is load-bearing.** "Or it won't be called" is the test: does anything resolve this name at runtime
or by string lookup? If yes, spell it the way the thing on the other side spells it. If no, it is a
C# identifier and gets PascalCase.

| Load-bearing — spell it Valve's way | Not load-bearing — spell it .NET's way |
|---|---|
| wire property names (`m_flCycle`, `m_iRawValue32`) — these are **string data**, matched against the demo's own schema | the C# property that holds a decoded value |
| shader and material parameters (`$detail`, `$basetexture`) | the type modelling a material |
| game event field names, string table names (`soundprecache`) | the reader that walks them |
| P/Invoke symbols, where the exported name must match | the managed wrapper method, which may rename via `EntryPoint` |

**Most apparent conflicts are not conflicts**, which is why this needed saying rather than
enforcing: `m_flCycle` and `$detail` live in *string literals* and lookup tables, and string
literals have no naming convention to violate. The genuine cases are narrow — an exported symbol, a
serialized member name — and everything else is an ordinary C# identifier that should look like one.

The failure this prevents runs in both directions. Naming a C# property `m_flCycle` because the wire
does imports Valve's convention into code that has no need of it; renaming the *string* to
`Cycle` because .NET prefers PascalCase breaks the lookup silently, and a silent lookup failure here
reads as missing data rather than as an error — see
`docs/memory/key-a-lookup-on-the-question.md#lookups-must-match-exactly`.

## D59 — the MVP work is a rewrite beside the old code, not a retrofit

**Owner's direction, 2026-08-22**, given while sequencing the work after audio:

> fix the audio, then start the mvp "retrofit" even though i hate the fact we even have to retrofit,
> so im tempted to tell you to "remove" the problem projects and just redo them, by which i mean
> build the replacement beside what we have so we can reference our current code, but remove it for
> being called so we can effectivly start from scratch

**Recorded as a stated lean rather than a locked decision**, because it was put as a temptation and
the audio work comes first. The final call is made when that finishes; this exists so the reasoning
is not lost in the meantime.

### Why a rewrite beats a retrofit here

A retrofit extracts presenters from `MainForm` incrementally. It never breaks the app and keeps the
suite green throughout — but the shape of the existing code biases every step, and the usual outcome
is MVP-flavoured code rather than MVP. D55's rule is an **assembly boundary**: presenters in a
project that cannot reference WinForms. That is not something a file arrives at by degrees; either
the project exists with the reference absent or it does not.

Building beside, with the old code present but no longer called, gets the boundary on day one and
keeps the previous implementation readable as reference.

### The risk, which is real and specific

`MainForm` contains a great deal of behaviour that was found empirically and never written down as a
requirement — the taskbar staying on top in full screen, focus that could not be asserted, a
transport bar drawn a quarter of the way up the viewport, an empty sidebar left docked. Several of
those exist in `docs/memory/` precisely because **they were caught by a person looking at the
screen, not by a test**. A rewrite drops that silently, and the 8 UI tests are nowhere near a safety
net for it.

**Two things make it survivable, and they should be treated as preconditions:**

1. **Scope the rewrite to the presentation layer only.** "The problem projects" is really
   `MainForm` and the logic it has absorbed — around 4,400 lines. `WorldRenderer`, `MapAssets`,
   `PropModels`, `EntityModels` and the rest are Model-side, carry 570 tests between them, and are
   not what MVP is about. Rewriting those would discard the most expensively-earned code in the
   repository for no architectural gain.
2. **Harvest before disconnecting.** Sweep `MainForm` for the empirically-found fixes and turn each
   into a test, a note, or a line in the new implementation *before* it stops being called.
   `docs/memory/` already names many of them and is the place to start.

### On leaving the old code in place

It is the right call for reference and the wrong call to leave permanently: this repository has
already been bitten by stale markers that outlived their subject (D45, and the five deleted gap
markers behind the viewer floor drop). The old form should be deleted in the commit that proves the
replacement covers it, not left indefinitely as a fossil nobody dares remove.

## D60 — the scene layer is its own project on plain `net10.0`, and the boundary is proved

**Owner's direction, 2026-08-22**, on being shown that only the presenters would gain a
compiler-enforced boundary under the first plan:

> we want as much on .net10 plain as we can, when we have to use -windows we cant run it on the
> linux boxes. I want the model compiler enforcement too this needs to be done right, not half
> assed

### The measurement that made this worth doing

`Viewer3D` was `net10.0-windows` because it hosts WinForms — and **that TFM cannot run on the ARM64
Linux measurement boxes**, so every file sharing the assembly was excluded from mutation testing and
fuzzing for a reason that had nothing to do with the file. Measured before moving anything:

| | |
|---|---|
| files in `Viewer3D` | 46 |
| files touching WinForms **or** Silk.NET | **11** |
| viewer tests that reference Direct3D at all | 64 of 570 |
| **tests locked to Windows by association alone** | **506** |

**Silk.NET's D3D11 bindings need no `-windows` TFM.** They are P/Invoke wrappers, so the render layer
is plain `net10.0` as well — only WinForms forces the Windows TFM.

### What was moved, and what the compiler found

35 files to `Tf2DemoSalvage.Scene`, `net10.0`. The pre-move check said no scene file referenced a
renderer or form type in code — five did, and **every one was a comment** ("see
WorldRenderer.DrawModel", the phrase "Program Files").

**That check was still wrong, and the compiler said so.** It grepped for type names matching FILE
names, and a C# file declares more than one type: `WorldVertex`, `WorldBatch` and `SunLight` sat at
the top of `WorldRenderer.cs` and are pure data — a vertex, a run of triangles, a light colour and
direction, carrying no Direct3D type at all. They belonged to the scene layer and now live in
`WorldGeometry.cs`. Worth recording as a method note: *grepping for file names does not enumerate
types*.

**A layering error surfaced that the TFM alone would never have caught.** `MessageQueue` and
`ForegroundProbe` P/Invoke `user32.dll`, and they compiled perfectly happily inside a plain
`net10.0` project — because **a plain TFM blocks WinForms *types*, not P/Invoke into Windows DLLs**.
Both are message-pump and foreground-window concerns; both went back to `Viewer3D` and back to
`internal`. Anything doing `DllImport`/`LibraryImport` on a Windows library is a Windows-layer file
regardless of what its project file says.

### The boundary is proved, not asserted

A temporary file using `System.Windows.Forms.Button` fails in `Scene` with CS0246, and so does one
using `Silk.NET.Direct3D11`. Both were compiled deliberately and removed. D54's argument was that
MVP's boundary *can be made a compiler error*; this is that claim tested rather than trusted.

### The cost, stated

35 types became `public` where they had been `internal`, because they are now a contract between
assemblies. That surfaced six analyzer complaints, split by what they actually are:

- **Fixed**: CA1002 (`List<string>` parameter → `ICollection<string>`), CA1062 (two missing null
  guards on newly-public methods) and CA2000 — the last by giving `MapDownloader` a `Create` factory
  so ownership of its `HttpClient` never crosses a call site, which is better API than the argument
  it replaced.
- **Suppressed as a false positive**: CA1027 on `TextureQuality`, whose members are 0, 1024, 512 and
  256 — *pixel dimensions*, powers of two because texture sizes are, not because they combine.
- **Suppressed as inapplicable**: CA1819 (arrays returned from properties) on per-vertex and
  per-lightmap draw-path data, which D56 explicitly requires stay low level.
- **Suppressed as a judgement call, and labelled as one**: CA1034 on `PropModels.SkinnedModel` and
  `PropModels.ModelFrames`. The rule's own alternative — make them not externally visible — is
  unavailable because the renderer consumes them, and un-nesting two large records with method
  bodies across ~62 call sites is real risk for a guideline aimed at published library APIs. Not
  dressed up as a false positive; revisit if `Scene` ever ships to anyone outside this solution.

**Verification: all 570 viewer tests still pass**, along with every other suite. For a move of this
size that is the only check that means anything.

## D61 — the renderer is its own project too, and `System.Drawing` had to go for it

**Continues D60.** With the scene layer extracted, `Viewer3D` still held six Direct3D files behind
the `net10.0-windows` framework. They are now `Tf2DemoSalvage.Render`, plain `net10.0`, leaving the
WinForms host as the only project on the Windows framework — five files.

| Project | Framework | Files |
|---|---|---|
| `Tf2DemoSalvage.Scene` | `net10.0` | 35 |
| `Tf2DemoSalvage.Render` | `net10.0` | 7 |
| `Tf2DemoSalvage.Viewer3D` | `net10.0-windows` | 5 |

**`System.Drawing` was the only thing standing in the way**, in exactly two places — a screenshot
writer in `Device3D` and a frame dump in `OffscreenTarget`. `System.Drawing.Common` is Windows-only
by design since .NET 7, so keeping it would have locked the render layer to Windows for the sake of
writing a PNG.

**So `PngWriter` was written**, and the requirement is genuinely small: one colour type, no
interlacing, no palette, filter 0. PNG's container is four chunks and a CRC, and the compression is
`ZLibStream` out of the framework. A package would have been larger than the code and carried
decoding, resizing and conversion that nothing here needs.

**`OffscreenTarget.SavePng` had no callers at all** — it was dead. It was reimplemented rather than
deleted because its own doc comment makes the case for the capability: *"A test that renders can
leave the picture behind, and it should."*

### The lenient decoder, which is the finding worth keeping

The encoder was verified differentially — encode with ours, decode with `System.Drawing`, compare
pixels — on the reasoning that a fixture cannot falsify your own reading of a specification.

**Then the sabotage passed.** Swapping `ZLibStream` for `DeflateStream` writes raw deflate with no
zlib header and no Adler-32 trailer, which PNG forbids, and **all eight round-trip tests still
passed**: Microsoft's decoder accepts it.

So the independent decoder is *more lenient than the specification*, which makes it the wrong
instrument for that particular claim — the same shape as
`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#a-faithful-fixture-can-be-blind`, and with the same remedy: measure the thing
directly instead of strengthening an assertion that was never sensitive. A byte-level check of the
IDAT payload against RFC 1950 §2.2 — low nibble 8, and the first two bytes a multiple of 31 — now
fails on that sabotage while the round-trips continue to cover the pixels.

**A differential test is only as strict as the other implementation.**

### The `.editorconfig` followed its code

The S6640 suppression (*"avoid using this unsafe code block"*) was scoped to `Viewer3D` and its
comment said "scoped to the Direct3D layer only". That layer is now its own project and **no file
left in `Viewer3D` uses `unsafe` at all**, so the file moved with the code it was written for rather
than staying with the folder name.

### A gap marker's control did its job

`Fog_NothingInThisRendererReadsTheDecodedFog_WhichIsB139` went red — **on its control, not its
claim**. The sweep looks for `SceneFog` in `typeof(WorldRenderer).Assembly`, which correctly followed
the renderer into its new project; the control asked whether the same sweep could find a scene type
the renderer really uses, and named `DemoTimeline` — which the *form* consumes, not the renderer.

The claim was still true, so without the control the suite would have gone on asserting an
unfalsifiable "not referenced" forever. `MapAssets` replaces it, since `WorldRenderer.UploadTextures`
takes one. This is D45's rule earning its keep: a gap marker must be able to fail.

## D62 — the first presenter: playback, lifted out of the form with its tests

**The MVP work D54 and D55 describe, starting.** `Tf2DemoSalvage.Presentation` exists, on plain
`net10.0`, referencing **Core alone** — not Render, not Scene, and above all not WinForms.

**The absence of that reference is the design.** D54 records why MVP was chosen over MVVM and it was
not familiarity: *"MVP's boundary can be made a compiler error, not just a convention someone (or
something) has to remember to follow."* A presenter here that reaches for a `Button` does not
compile, and nothing else is doing that work.

### Why playback went first

Four methods and three fields in `MainForm`, entangled with a WinForms control and a live
`Stopwatch`. **Every rule in it was written from a bug, and not one had a test**, because reaching
the logic needed a form, a message pump and the desktop lock. The behaviour is also genuinely subtle
— three separate stopwatch rules that look arbitrary until each one's reason is stated:

- **Starting play restarts the elapsed clock.** Real time passed while paused is not playback time;
  without this the first frame after resuming jumps the demo forward by however long the user spent
  reading the map.
- **Pausing resets it**, so that gap cannot accumulate while stopped.
- **Changing speed restarts it, but only while playing**, so the frame straddling the change is not
  counted at the new rate.

Plus the cap: a stall — loading a map, dragging the window by its title bar — is not elapsed
playback time, and handing the whole gap to the clock teleports the demo. 100 ms turns a hitch into
a brief slowdown.

### `IElapsedTime` is what made any of it testable

The presenter takes where time comes from. In production that is a `Stopwatch`; in a test it is a
number the test sets. **Without it every rule above could only be observed by sleeping**, which this
project bans outright — and which would have turned deterministic checks into probabilistic ones.

That one interface is the difference between sixteen tests running in 24 ms and none existing at
all.

### What the suite covers that nothing covered before

Sixteen tests, no window, no STA thread, no `run-exclusive.ps1`, and it runs on the Linux boxes.
Two were verified by sabotage: removing the stall cap reddens the clamp test, and stopping only at
`AtEnd` reddens the reverse-playback test — the latter being a case that forward-only testing cannot
reach, since reverse playback spinning against tick zero still claims to be playing.

The controls matter as much as the claims. *"Speed changed while paused does not restart"* exists so
that *"speed change restarts"* and *"everything restarts"* are distinguishable, and the moment test
asserts the FRACTION (0.5) as well as noting the whole tick is still 0 — because truncating there
makes the interpolation layer a no-op that passes all of its own tests.

### `EventArgs` types rather than `EventHandler<int>`

CA1003 rejects the latter, and the named types read better at the call site anyway: `e.Tick` says
what the number is where `(_, tick)` only reports what somebody named a parameter. Three tiny
records — `TickEventArgs`, `PlayingEventArgs`, `SpeedEventArgs` — plus `MomentEventArgs` for the
fractional position going the other way.

### Not yet wired

`MainForm` still owns its copy. The presenter is built beside it, per D59, and the form is switched
over only when the replacement covers it — with the old code deleted in the commit that proves it,
not left as a fossil.

## D63 — the playback presenter is wired, and writing its interface found a real bug

**D62 built the presenter beside the form; this connects it and deletes what it replaced**, which is
the order D59 requires — the old code goes in the commit that proves the replacement covers it,
rather than being left as a fossil nobody dares remove.

`TransportBar` now implements `IPlaybackView` directly. It *is* the view, so an adapter would have
been a second object doing nothing but renaming events.

| | before | after |
|---|---|---|
| `MainForm.cs` | 4,436 lines | **4,379** |
| playback logic in the form | 3 event handlers, `AdvancePlayback`, a `Stopwatch` | `_playback.Advance()` and one redraw handler |
| tests over that logic | **0** | **16** |

### Writing the interface found a defect that had always been there

`IPlaybackView` documents that setting `Playing` must **not** raise `PlayPauseToggled`, or the
presenter re-enters its own handler. Writing that rule down forced a look at the real control, and
**`TransportBar.Playing`'s setter raised the event** — so the contract was violated by the very
control the interface was written for.

That conflated two genuinely different things: *the user pressed the button*, and *somebody assigned
the property*. `SetDemoLength` assigns it, and the presenter assigns it when playback reaches an end.

**The control already knew this distinction and had simply never applied it here.** `ShowTick`'s own
summary says it moves the readout "without raising `Scrubbed`" — ticks had the rule, playing did
not. The fix is `TogglePlayingByUser()` for the button, leaving the setter to update state and
labels only.

**This is the argument for interfaces stated concretely.** The bug was invisible while the form and
the control were one tangle, because the form never assigned `Playing` from a path that could
re-enter. It became visible the moment the boundary had to be *written down* — which is the same
mechanism as D54's compiler-enforced boundary, one level up: the compiler enforces what you write,
and writing it is what makes you look.

### Verification

All seven suites green, and **the UI suite too — 12 tests under `run-exclusive.ps1`** — which is the
one that actually drives the transport control whose event contract changed. Running it was not
optional here: `docs/memory/ui-tests-run-every-time.md` says every change, and this change is
precisely the kind the ordinary suites cannot see.

### What is left

Playback is one concern of roughly seven still in the form: camera, demo library and playlist, map
loading, scene composition, render-loop hosting, settings and full screen, capture. The pattern is
now proven end to end on the smallest of them, which was the point of doing it first — extracting
six more on an unvalidated pattern is how a design flaw arrives six presenters late.

## D64 — MVP's payout, measured: three of four defects came from the boundary, not the tests

**Owner, 2026-08-22, confirming the decision after watching it land:**

> the bugs you found and extra things you have been able to test are one of the big upsides of MVP,
> its separation of concerns, which enables testability

Recorded because D54 was decided on an *argument* before the repository existed, and this is the
first time it can be scored against evidence. It is also a sharper claim than "separation enables
testing" — **most of the value arrived before any new test ran.**

| Surfaced by | Defect |
|---|---|
| **Writing `IPlaybackView`** | `TransportBar.Playing`'s setter raised its own change event, so a presenter assigning it re-entered its own handler (D63). |
| **Extracting `Scene`** | `WorldVertex`, `WorldBatch`, `SunLight` — pure data — declared inside the renderer; `MessageQueue` and `ForegroundProbe` P/Invoking `user32.dll` from a project meant to be portable (D60). |
| **Extracting `Render`** | A gap marker's control named a type the renderer never consumed, leaving its claim unfalsifiable (D61). |
| The new tests | 16 playback rules with no coverage at all (D62). |

**Why three of four came from the boundary rather than the suite, and it is not luck.** A test asks
whether code behaves correctly *inside the structure it has*. A boundary asks whether the structure
is right, so it reaches defects that are invariant under every test you could write against the old
shape.

The re-entrancy bug is the clean example: **it had no failing input.** The form never assigned
`Playing` from a path that could re-enter, so no test over the old code — however thorough — could
have gone red. It became reachable only when a presenter started assigning that property, and
visible only when the rule had to be written into an interface.

**The practical form of this**, and it is the part worth carrying into the six remaining concerns:
writing an interface is an *inspection*, not paperwork. The sentence you are forced to state — "this
setter must not raise that event" — is the moment somebody checks whether the real implementation
obeys it. Nobody had ever had to state it.

## D65 — splitting the key mapping from the flight geometry, and the bug that fell out

**The camera concern, started.** `FreeFlight.Movement` took an `IReadOnlySet<Keys>` and did two
unrelated jobs: decide that W means forward and Ctrl means down, and then work out where that puts
the camera given a pitch and a yaw.

- The first is a **view** concern. It is about a keyboard, and rebinding it changes nothing about
  the movement.
- The second is trigonometry, and it is the half worth testing.

Welded together, the geometry could only be exercised by constructing WinForms key sets — **which is
why a function of sines and cosines had no direct tests for weeks.** `FlightInput` is the seam:
`FreeFlight.Intent` maps keys to axes and stays in the viewer, `FreeFlightPath.Movement` does the
geometry and lives in the presentation layer.

### The defect this surfaced immediately, and it was reachable

The first run of the new tests went red on the cancellation case, and the cause was inherited rather
than introduced:

```csharp
if (length <= 0f)   // "Opposed keys cancelling exactly"
```

**Floating point almost never produces exactly zero.** Fly forward and up while looking straight
down and the two cancel — but `cos(90°)` is **−4.4e-8**, not 0. So the length came out at 4.4e-8,
passed the guard, and the normalisation `travel / length` scaled that residue up to the full travel
distance: **the camera jumped 300 units sideways instead of standing still.**

**Reachable, not theoretical.** The mouse drag clamps pitch to ±89, with a comment saying the basis
is degenerate looking along the world's up axis — so the author knew. But `ParseCamera`, which reads
`TF2DEMOSALVAGE_CAMERA` and exists specifically to reproduce an exact viewpoint copied out of the
game's own `ang` readout, **did not clamp at all**. Pitch 90 is an ordinary thing to copy.

Fixed at both ends, because either alone leaves a trap:

- `FreeFlightPath.Movement` guards with an epsilon of `1e-4` — far below any genuine input, since
  the axes are ±1 and the smallest real resultant is of order one, and far above the residue a
  cancellation leaves. **A function should not depend on a clamp somewhere else to protect its own
  division.**
- `ParseCamera` clamps pitch to the same ±89 as the drag, so it stops producing an angle the rest of
  the viewer treats as impossible.

### This is D64's pattern again, and the fifth instance

The bug had **no failing input** in the old shape: nothing constructed a key set at pitch 90, so no
test over `FreeFlight.Movement` could have gone red. It became reachable only once the geometry took
numbers instead of keys, and visible on the first run of the tests that became possible.

### The constants are forwarded, not copied

`FreeFlight.SpeedPerSecond` and `ShiftMultiplier` now forward to `FreeFlightPath`. Two copies of a
speed is two speeds waiting to disagree, and the disagreement would show up as a camera that flies at
one rate while its tests assert another.

### Verification

Ten new tests over the geometry — the axis convention at two yaws, the pitch sign, diagonal
normalisation, world-up regardless of pitch, and the cancellation case that found the bug. The
existing eleven `FreeFlightTests` in the viewer suite still pass unchanged, which is the check that
the key mapping was moved rather than altered.

## D66 — the free camera's own state, and the overhead placement that replaces the ortho camera

**Two pieces of the camera concern, both pure and both previously untestable.**

### `FreeLookState` — where the camera is and which way it faces

Three fields and two event handlers in `MainForm`. No viewport, no control, no logging, so nothing
but the company it kept ever made it untestable.

**Pitch is clamped and yaw is not, and the asymmetry is the engine's.** Looking exactly along the
world's up axis makes the basis degenerate — forward parallel to up, no right vector — so the engine
clamps a player to ±89 and this does too. Yaw wraps and every value is a legal heading; bounding it
would introduce a discontinuity the geometry does not have, and a camera that stops turning after
enough drags one way.

`PlaceAt` clamps as well, which is the other half of D65: `TF2DEMOSALVAGE_CAMERA` exists so a
viewpoint can be copied out of the game's own `ang` readout, 90 is an ordinary thing to copy, and the
original path applied it raw.

### `OverheadPlacement` — the ortho camera's replacement

**Owner, 2026-08-22**, on the pending removal:

> remember the ortho cam is going to be pulled out, so if you just want to pull that out now, and
> set the free cam to have a start position thats not under the map, thats fine

D49 committed to this: the overhead view becomes a *placement* of the free camera rather than a
second projection. So this computes an origin and a pair of angles — not a projection, not a mode.
The camera flies away from it normally afterwards, and there is nothing to switch between.

- **Above the play area's centre**, not the world origin; plenty of Source maps are built well away
  from it.
- **Pitch 89, not 90**, for the degeneracy reason above.
- **Framed on whichever axis is tighter.** A map is rarely square and a viewport never is, so fitting
  the depth alone leaves a wide map cropped — the classic zoom-to-fit mistake, which looks like the
  map being bigger than it is rather than like a framing bug.
- **Height is the greater of the framing distance and the tallest geometry plus clearance.** That is
  the owner's "not under the map" requirement made precise: framing alone can sit below a skybox
  brush on a wide flat map, and clearance alone crops a large one.

### Sequencing, which this changed

**The ortho removal has to come before the camera presenter, not after.** A presenter modelling
`Map`/`Free`/`FirstPerson` modes and owning `_zoom` and `_lookingAt` would be built for code that is
about to be deleted. The placement above is the piece that makes the removal possible, so it comes
first and the presenter is shaped by what survives.

Presentation floor 26 → 46.

## D67 — the free camera starts above the map, and why the skybox does not break that

**Owner, 2026-08-22:** *"set the free cam to have a start position thats not under the map"* — and,
on being shown the anchor: *"im not sure how well highest point is going to work because technically
the skybox can be placed anywhere outside teh main map"*.

### The bug that was there

The entry placement orbited `FreeFocus()`, which anchored to **`_heightRange.Lowest` plus an eye
height**. Its comment gives the reasoning, and the reasoning is sound as far as it goes: the middle
of a map's vertical range is nowhere anybody stands, because that range includes the skybox and the
basements.

**The correction overshot.** The *lowest* drawn geometry is a basement floor or the underside of a
displacement, so entering the free view started the camera below the map rather than above it.

### The skybox objection, and why it is already handled

It is a real hazard — a TF2 map carries its 3D skybox as ordinary world geometry at reduced scale,
placed at an arbitrary offset — but this project solved it before, twice over, and the height range
already inherits both fixes:

- **`MapOutline.MainBounds` is the largest connected cluster of geometry.** Measured across nine
  shipped maps, that cluster holds 91.1%–99.7% of all points, and the outliers are single digits.
- **`_heightRange` is computed against those bounds**, not the whole file:
  `MapWorldBuilder.HeightRange(_surfaceList, _map.MainBounds)`. So the skybox is excluded in Z as
  well as in X and Y.

**And `sky_camera` was tried as the marker and rejected**, which is worth repeating because it is the
obvious thing to reach for: the entity is placed to *view* the skybox room rather than to sit in it,
and on four of the nine maps it falls outside every cluster of geometry altogether.

### Valve has nothing to copy here

The nearest thing in the engine is `cl_leveloverview`, a developer cvar that renders a top-down view
so someone can make a radar image — and even that leans on per-map numbers a mapper writes by hand
into a `.txt`. No Valve game needs "frame this map from above" at runtime, so no engine algorithm
exists for it. The connected-cluster heuristic is this project's own, and it is measured rather than
assumed.

### What went with it

`FreeFocus` and `PlayerEyeHeight` are deleted. The constant was correct about Source — `VEC_VIEW` is
64 for a standing player — but nothing reads it now: the first-person camera takes its eye position
from the demo rather than from a constant.

**Not yet verified by eye.** The arithmetic is tested and the camera is provably above the highest
play-area geometry, but whether the framing *looks* right is a UI claim, and the owner has said
matching the old ortho view exactly is not the concern yet — being above the map rather than under
it is.

## D68 — actions are bound, not keys, and the defaults are TF2's

**Owner, 2026-08-22:** *"the key should be settable by the user, so dont hard code it, cam changes
should be on space like valves controls in real tf2, if i remember right"* — and, on the awkward
ones: *"we keep the same defaults then, but allow them to be changed just like tf2"*.

### The shape, which TF2 supplies

TF2 does not hardcode keys anywhere the player can see. Its spectator HUD carries

```
"TF_Spectator_SwitchCamModeKey"   "[%jump%]"
"TF_Spectator_SwitchCamMode"      "Switch Camera Mode"
"TF_Spectator_CycleTargetFwdKey"  "[%attack%]"
```

— the label names the **action** and the engine substitutes whatever the player bound. `ViewerAction`
plus `KeyBindings` is the same idea: the presenter deals in actions and never sees a key, the view
owns the mapping, and rebinding changes one table.

**This extends the seam D65 opened.** That split "which keys mean what" from "what the movement is";
this makes the first half data instead of code.

### The defaults, all read from the game rather than remembered

| Action | Key | Source |
|---|---|---|
| Switch camera mode | `Space` | `[%jump%]` in `tf_english.txt` |
| Cycle target forward / reverse | `MouseLeft` / `MouseRight` | `[%attack%]`, `[%attack2%]` |
| Fly up / down | `'` / `/` | `bind "'" "+moveup"` in `config_default.cfg` |

**The vertical keys are the interesting ones.** `in_main.cpp` builds the roaming camera's vertical
from `in_up`/`in_down` — that is `+moveup`/`+movedown`, **separate commands from `+jump`** — so
Valve has no collision between "go up" and "switch mode".

I proposed E and Q instead, on the grounds that `'` and `/` are Quake-era leftovers nowhere near
WASD. **Overruled, and the owner's reasoning is better:** a TF2 player's own config translates, and
rebinding is the escape hatch exactly as in the game. Picking friendlier keys would make this
viewer's controls a third thing to learn. *"them being all the way over there is why i never used
them"* — which is a criticism of Valve's default, not a reason for us to invent a fourth convention.

### The collision that bit, because it is instructive

`FlyUp` was on `Space` alongside `SwitchCameraMode` for one commit. `ProcessCmdKey` checks flight
keys first, so it swallowed the press, the camera mode never switched, and **three UI tests failed
by timing out on a key that did nothing** — with Windows dinging on every unhandled press.

The owner diagnosed it from the sound before any log said anything, which is another entry for
`docs/memory/` on UI defects living where automated instruments do not look.

Two things came out of it:

- **`Defaults_NoTwoActions_ShareAKey`**, which would have caught it. Sharing a key is legal and
  `ActionsFor` deliberately reports every match — but a *default* that shares one is a control the
  user cannot reach out of the box, and it fails by doing nothing.
- **UI tests now press what is bound**, asserting the binding first. A test pressing a literal key
  fails the wrong way when a binding moves: it times out rather than saying the binding changed.

### `KeyNames` is the other half of the boundary

`KeyBindings` cannot reference `System.Windows.Forms.Keys`, so a binding is a **name** and
`KeyNames` resolves it. That also means bindings survive in a settings file as text a person edits,
which is what `config.cfg` does.

Note `'` and `/` are `Keys.OemQuotes` and `Keys.OemQuestion` — named after scan codes rather than
the characters printed on them, so neither resolves by `Enum.TryParse` and both would otherwise
become `Keys.None`: a binding that reads correctly in a file and does nothing.

## D69 — a real TF2 config must work wholesale, and the earlier "small return" assessment is reversed

**Owner, 2026-08-22:**

> i want someone like myself to be able to just copy and paste there tf2 configs over wholesale, in
> .cfg or vpk form like comfig's configs

### This is a REVERSAL, and the original is the instructive part

`ROADMAP.md` already carried the requirement, filed like this:

> Reading the user's **actual TF2 cfg** for camera controls is wanted eventually, but the return is
> small: apart from sensitivity, little transfers — a personal cfg is mostly movement scripts, which
> a viewer has no use for. Copying TF2's default camera bindings gets almost all of the benefit.

**So it was not lost. It was recorded with a dismissive assessment, and the assessment governed the
work.** D68 built precisely "copy TF2's default bindings" earlier the same day and treated it as the
finished feature — because the roadmap said that was almost all of the benefit.

**That is a worse failure mode than the MVP one (D54).** A lost decision leaves a gap somebody may
notice. A decision recorded with a wrong judgement attached looks like due diligence, so nobody
re-opens it — the reasoning is right there, apparently considered.

### Why the assessment was wrong

**The value is not in which commands transfer; it is in the user not having to set anything up.**
Someone running mastercomfig has already made every one of these decisions once, and being asked to
make them again in a second, different settings file is exactly the friction the requirement exists
to remove.

"Mostly movement scripts" is also true of the *lines* and false of the *file*: the binds are what
matter here and they are all present. Counting lines measured the wrong thing.

### What follows, including one thing already built wrong

- **Our vocabulary must BE Source's.** Keys named `SPACE`, `CTRL`, `MOUSE1`, `'`, `/`; actions named
  `+forward`, `+jump`, `+moveup`, `+speed`. D68 used its own names (`"MouseLeft"`,
  `SwitchCameraMode`) which would need a translation layer — and a translation layer means the paste
  does not work, which is the requirement.
- **Ignoring is the primary feature.** A real config is hundreds of `mat_*`, `cl_*`, `alias` and
  `exec` lines this viewer does not implement. A parser that objected to unknown commands would
  reject every real file it was pointed at.
- **`unbindall` and later-wins ordering are honoured**, because `config_default.cfg` opens with the
  first and `exec` layering depends on the second.
- **VPK form is in scope.** mastercomfig ships as `.vpk` under `tf/custom/`, this project has already
  read one (`docs/findings/24-reference-capture.md`, against `mastercomfig-base.vpk`), and
  `VpkArchive` is the tool.

### The cost of the wrong reading, stated

A typo in a binding and a command this viewer does not implement are indistinguishable — both do
nothing. So the reader returns **every** bind it saw rather than only the ones that mapped, leaving a
caller able to report the difference rather than swallowing it.

## D70 — a config is a program, so the viewer runs one rather than reading one

**Owner, 2026-08-22, while D69's static reader was being finished:**

> yea since we are going to take valve cfgs, we have to allow scripting or it wont work. valve
> configs are little state machines themselves

**He is right, and D69's first implementation was wrong because of it.** That version resolved a
bind statically: follow `+mfwd` to its alias body, take the first command it recognised, record
`w -> FlyForward`. It reads a script as though it were a table.

### Why static resolution cannot work, stated precisely

`alias` is a **runtime** command, and null-cancelling movement scripts — which is what most
competitive configs are — use it to redefine *other* aliases as they run:

```
alias +mfwd   "-back;      +forward;   alias checkfwd   +forward"
alias -mfwd   "-forward;   checkback;  alias checkfwd   none"
```

`checkfwd` means `none` before W is pressed and `+forward` afterwards. **The same name has two
meanings and which one is current depends on what has been pressed.** A static reader must pick one,
and whichever it picks is wrong half the time. This is not an exotic case; it is the owner's own
`config.cfg`.

### What was built

`Tf2DemoSalvage.Presentation/ConfigConsole.cs` — an interpreter with a mutable alias table, a bind
table, and one `kbutton_t` per action. It is the single source of truth for the controls;
`KeyBindings` became a projection of it for the settings screen to display.

Everything in it is read from `src/game/client/in_main.cpp` and `kbutton.h`, both published in
`source-sdk-2013`, and pinned by nineteen conformance tests written **before** the implementation:

| Behaviour | Where it comes from |
|---|---|
| `+foo` presses, `-foo` releases | `IN_ForwardDown`/`IN_ForwardUp` both take `args[1]` |
| a button holds **two** keys | `int down[ 2 ]` in `kbutton_t`; `KeyUp` returns early while either is set |
| a third key on one button is dropped | `DevMsg( 1,"Three keys down for a button ..." ); return;` |
| a repeat is ignored | `if (k == b->down[0] \|\| k == b->down[1]) return; // repeating key` |
| a key-up with no key-down is ignored | `return; // key up without coresponding down (menu pass through)` — typo Valve's |
| partial-frame credit of 0.25/0.5/0.75/1 | `CInput::KeyState`'s four impulse cases |
| reading the state consumes it | `key->state &= 1;` as the last statement of `KeyState` |

### Two findings that only a failing test produced

**1. The key number does not survive into an alias body, and the whole pattern depends on it.** The
engine appends the key to the command a key is *bound* to (`+mfwd 32`), and Source aliases take no
parameters — so `+forward` inside that body runs with nothing. `KeyUp` treats an empty argument as a
reset:

```c
if ( !c || !c[0] )
{
    b->down[0] = b->down[1] = 0;
    b->state = 4;   // impulse up
    return;
}
```

So `-forward` issued from inside `+mback` releases forward **no matter which key holds it**. Had the
key propagated, that release would have been discarded as unmatched and null-cancelling would do
nothing. The first implementation propagated it, and exactly one conformance test caught it.

**2. The release line flips ONE character, not every `+`.** Two independent binding layers in the
SDK build it identically — `in_sixense_gesture_bindings.cpp` writes
`m_pDeactivateCommand[0] = '-'` and `in_steamcontroller.cpp` writes `cmdbuf[0] = '-'`, both after
testing only `[0]`. Consequences, both reproduced deliberately:

- a bind not starting with `+` runs **nothing** on release;
- `"+forward; +moveright"` releases as `"-forward; +moveright"`, so the second button sticks down
  for ever.

**The second is a real Source footgun and it is why competitive configs wrap compound binds in
aliases.** A viewer that quietly improved on it would behave differently from the game the config
was written for, which is worse than reproducing the flaw. **A conformance test here asserted the
opposite before the SDK was read** — it was written from an assumption about what the engine
"obviously" does, and the citation corrected it. That is the case for writing these first and
citing them: the wrong answer was plausible enough to have shipped.

### What this cost elsewhere

- **`FreeFlight.Movement`, `Intent`, `Axis` and `IsDown` were deleted.** Once `MainForm` drove the
  console, nothing called them — and **eleven tests went on passing against dead code**, which reads
  as coverage. Those tests were repointed at the live path rather than removed; the assertions were
  fine, only their subject was wrong. This is
  `docs/memory/output-level-assertion-or-it-is-not-done.md` arriving from the other direction.
- **Shift moved from `Control.ModifierKeys` into the console**, because `+speed` is a bound command
  like any other. Reading it separately would have been a second source of truth for one fact, and
  the failure would have been silent: a camera that simply never goes fast.
- **The sided-modifier special case moved to `KeyNames.NameOf`**, so `ShiftKey`/`LShiftKey`/
  `RShiftKey` collapse onto the one name a config binds. It used to live in `FreeFlight.IsDown`, and
  having it in two places is how one side gains a key the other does not know about.

### Deliberately not implemented

Cvars, `exec`, `wait`, `toggle`, `incrementvar`, and the several hundred game commands this viewer
has no concept of are skipped in silence. A real config is mostly commands we ignore, and objecting
to them would reject every file it was pointed at. `Bound` and `Applied` are reported as a pair so a
caller can distinguish "your config loaded and bound nothing" from "your config did not load", which
otherwise look identical.

### Measured

The owner's own `config.cfg` plus `autoexec.cfg`: 78 binds, **13 applied**, up from 5 under static
reading and 0 when either file was read alone. Pressing W flies forward; holding S overrides it;
releasing S resumes forward with W never touched. That last sequence is asserted against the real
files in `RealTf2ConfigTests`.

## D71 — a config's silence about a feature the game lacks is not a preference

**Found by the diagnostic written one hour earlier, on the owner's real install.** Loading his three
configs logged:

```
[config] 3 files, 9 of 95 binds applied
[config] no key reaches: ResetCamera, PlayPause, FlyFast
```

**Three viewer controls, disabled by loading a config.** The mechanism is plain once seen:
`resetcamera` and `playpause` are *this project's own* command names, invented in D68 because TF2
has no equivalent for either. A TF2 config therefore cannot bind them — it just uses `f` and `k` for
its own purposes, and the keys those actions lived on are taken away with nothing put back.

**`+speed` is the same case in practice.** TF2 has no sprint, so the command appears in essentially
no config, while `bind "SHIFT" "+duck"` is completely ordinary — his config has exactly that. So
fly-fast loses its key for most people who paste a config in.

### The rule, and the reasoning that was wrong first

**A key whose config binding does nothing in this viewer keeps whatever this viewer had on it.**

The first implementation did the opposite and had an argument for it: the player said Shift is duck,
and overriding them would be the viewer claiming to know better than the file it was told to obey.
That argument is right about `+duck` and wrong about the general case, because **a config cannot
express a preference about a feature the game does not have.** Reading its silence as one is
inventing intent.

**Nothing is lost by falling back, which is what makes this safe rather than a guess.** The fallback
applies only when the config's command for that key does nothing here — the key was inert either
way, so no conflict is possible.

**The fallback yields the moment the config gives the action a new home.** Binding `CTRL` to
`+speed` and `SHIFT` to `+duck` is a player *moving* fly-fast, not losing it, so Shift must stop
doing it — otherwise two keys answer to one action and the settings screen picks one arbitrarily.
A conformance test caught that as a wrong key rather than as a crash, which is why the rule is
"unless the config claimed this action elsewhere" rather than the simpler "defaults always win".

**An action the config genuinely takes over is still reported unbound**, by `ConfigConsole.Unbound`.
Binding `SHIFT` to `+forward` is a statement this viewer can act on, so fly-fast really does lose
its key and the log says so.

### Why no test could have predicted this

Every fixture in `SourceConfigTests` was written by the same person who wrote the parser, and none
of them binds `f` or `k`, because there is no reason to unless you are looking at a file written by
somebody who had never heard of this program. **The real config binds keys for reasons that have
nothing to do with this viewer**, and that is the whole content of the finding.

The instrument that caught it was a diagnostic added for a different purpose — reporting unreachable
controls — pointed at real data. `docs/memory/output-level-assertion-or-it-is-not-done.md` again,
and the assertion now lives in `Tf2ConfigFilesTests`.

**Measured after:** the same install went from 9 of 95 binds applied to 12, and nothing unreachable. B823 reviews 5 to
7 redefined both counts: `Bound` is the keys a bind line set that still hold a command, and `Applied` those whose own
command reaches a viewer action or sets state. Remeasured 2026-11-24 on the same install: three configs, **12 of 79 binds
applied**, by `dotnet test tests/Tf2DemoSalvage.Rendering.Tests --filter
"FullyQualifiedName~Read_TheInstalledGame_FindsTheConfigsAndTheyBind" --logger "console;verbosity=detailed"`.

## D72 — spectator target cycling, and the test shape that was missing

**B145: the feature existed as a binding and nothing else.** `CycleTargetForward` and
`CycleTargetReverse` were declared, bound to `MOUSE1`/`MOUSE2`, given the Source command names
`+attack`/`+attack2`, and asserted on by three tests. No production code read them, so clicking
cycled nothing.

**The tests were not wrong.** They checked that a binding table held what it should, and it did.
**Nothing about a binding table can tell you whether anything consults it** — and no unit test of a
search can either, because the search would have been fine. It was simply never called.

### What the SDK settled, and what it did not

`source-sdk-2013` ships TF2's own game code, so this needed no decompiler
(`docs/memory/nothing-is-closed.md#tf2-game-code-is-in-the-sdk`). From `CTFPlayer::FindNextObserverTarget` and
`GetNextObserverSearchStartPoint`:

- the search starts one step past the current target (`startIndex += iDir`), so a cycle never
  returns the player already being watched;
- **both directions wrap**, written as two explicit arms — a one-armed wrap works for exactly as
  long as nobody cycles backwards;
- **null when nothing is found**, and the caller's use of it is the point:
  `if ( target ) SetObserverTarget( target );`. A failed cycle leaves the camera where it was, which
  matters because the first seconds of a competitive match really are SourceTV alone.

**And from `ClientModeShared::HandleSpectatorKeyInput`, the part that decided the design**: the
engine dispatches on `pszCurrentBinding`, the bound command *string* — `Q_strcmp( pszCurrentBinding,
"+attack" )` — not on a key code. So the viewer feeds mouse buttons into `ConfigConsole` under their
Source names and acts on the action that comes back. Someone who has moved attack to a thumb button
gets cycling on that thumb button, and no code in `MainForm` knows about it.

**Not copied, deliberately.** `IsValidObserverTarget` also admits buildings, observer points and a
coached student, and rejects `target == this`. Neither transfers: this viewer follows players, and
"this" is the recording client — in a POV demo, precisely who you want to watch. A rule copied
without its context is the kind that gets confidently repeated.

**Ordering is ours and is stated as such.** TF2 walks `m_hObservableEntities`, rebuilt per search and
holding more than players. This walks entity index ascending, matching `SpectatorTarget.Choose`, so
the first click does not jump somewhere unrelated to the default target.

### The stale mouse names

`KeyNames.Resolve` still special-cased `MOUSELEFT`/`MOUSERIGHT`/`MOUSEMIDDLE`, .NET's vocabulary,
which the D69 move to Source spellings had left behind. They were **dead as written and correct only
by accident**: the live names `MOUSE1`/`MOUSE2` fell through to the `Enum.TryParse` fallback and also
produced `Keys.None`. Two ways of being right for different reasons is how a rename goes unnoticed.

### The test shape, which is the transferable part

Three levels, and the middle one is the one this project keeps missing:

1. **Conformance**, from the SDK with citations, written before the code — eleven tests.
2. **Real data**, three tests walking z1800's actual player list: a full lap visits all 24 playing
   players and returns to the start, forward-then-back is a no-op from every position including both
   wrap points, and 222 cycles across the match never land on the SourceTV camera.
3. **The wiring**, one UI test that clicks the real button in the real window and asks whether the
   spectator code ran — plus its control, that clicking in the free camera does not cycle, since
   `spec_next` is gated on being in an observer mode.

**Only the third can fail if the wiring is removed, and it was verified that way**: deleting the
`CycleTarget` call reddened it and nothing else. A feature that reached no code is exactly what
happens when levels 1 and 2 are present and level 3 is not — which is the whole of B145 and of
`docs/memory/output-level-assertion-or-it-is-not-done.md`.

**A POV demo would have been the wrong specimen at level 2** and would have passed while measuring
nothing: the committed era POVs are the owner's solo recordings, so a cycle finds one target and
stops — indistinguishable from a broken search
(`docs/memory/author-the-specimen-the-corpus-lacks.md#pov-demos-are-pvs-limited`). The UI session opens one of those, which is why the
UI test asserts that the spectator code *ran* and leaves the claim about *which* player to z1800.

## D73 — demos decode off the UI thread, and a load returns a result rather than nothing

**Owner, 2026-08-23**, watching a UI run open a real match:

> the program is stalling for a few seconds on every load, windows even thinks the program is hung

and then:

> yes demos should be loading somewhere that isnt the ui thread, thats just best practice

`MainForm.LoadDemo` ran entirely in the click handler. Windows marks a window that has not pumped
messages for five seconds as "Not Responding", and `z1800.dem` — a 24-minute nine-versus-nine match
— spends 4.9 s in `DemoTimeline.Build` alone.

**Split into `Decode` and `Apply`, and the line between them is "does this touch the form".**
`Decode` is **static**, so it cannot reach a field even by accident — the same argument as the
project boundaries in D54, where a rule that could be a compile error should be one. `Apply` assigns
the fields, the transport, the clock and the map, and must stay on the UI thread because it ends in
Direct3D.

### Two corrections from the owner, both about naming and shape

**`BeginLoadDemo` became `LoadDemoAsync`:**

> if something is async naming conventions would suggest we make sure that is obvious in the naming,
> so begin load demo might be better off as loaddemoasync or something

`Begin*` is the legacy APM pairing (`BeginX`/`EndX`) and reads as that to anyone who knows it. .NET's
current convention is the `Async` suffix.

**And no `async void`:**

> we dont async void, we do pass back, at least just pass a sucess or fail message

> im pretty sure our analyzers would have kept you from doing async void without a suppression
> anyway, and there was no argument for doing one here other than lazyness really

**He is right on both, and the second is checkable: it would have been a build error.**
`SonarAnalyzer.CSharp` is referenced with `AnalysisMode=All` and `TreatWarningsAsErrors=true`, and
S3168 — *"async" methods should not return "void"* — is not suppressed in `.editorconfig`. The
justification offered for it ("event handlers are the sanctioned exception") is a real convention,
and here it was a real convention doing duty as an excuse: the handler had an obvious place to keep
the task.

So `LoadDemoAsync` returns `Task<DemoLoadResult>`, the handler stores it in `Loading`, and the
outcome is one of three — `Loaded`, `Superseded`, `Failed`. **Three rather than a bool** because a
load abandoned when the user picks a different demo did not fail (nothing is wrong, nothing to
report) but did not load either, and collapsing them would put "Could not open" in the status bar
every time somebody changed their mind.

### A deadlock, found by a hanging test

The first version awaited with `ConfigureAwait(true)` and let the synchronisation context return it
to the UI thread. That works under WinForms and **hangs under NUnit**, whose single-threaded test
context stops pumping while the test itself is awaiting — the run was killed at ten minutes.

Replaced with an explicit `OnUi` helper: `IsHandleCreated && InvokeRequired ? Invoke(work) : work()`.
A form with no handle has no thread affinity, which is why every existing test can drive `MainForm`
without a message loop, and it is why the fallback is simply to run the work in place.

### What this did NOT fix, measured afterwards

**The decode was the smaller half.** Timing the phases either side of it showed ~20 s of a ~21 s
demo switch is asset loading — `reading surfaces and textures` alone is 13–18 s — and all of it is
still on the UI thread. B146 carries the table. The first diagnosis picked the one phase that
happened to be wrapped in a timer already, which is
`docs/memory/nothing-is-closed.md#measure-every-hop-before-blaming-one` almost word for word.

Two further defects fell out of chasing it, both filed rather than fixed: **B147**, the scrub bar
cannot be set through automation and therefore not by anyone without a mouse; and **B148**, switching
demos permanently costs 15x the frame time (300 fps to 19, paused, with posing and lighting at zero).

## D74 — everything Valve puts on the GPU goes on the GPU, and fidelity decides the rest

**Owner, 2026-08-23**, after finding every texture was being decompressed on the CPU:

> i told the AI that was doing the decompressing to unload everything it could on the gpu and it must
> have ignored me or not realized it had already put one on the CPU. thats fning source SDK and video
> game dev 101 though, you offload everything you can to the gpu

and then, when the rule was about to be applied as a blanket performance principle, he narrowed it:

> when i say everything that can be on the gpu should be on the gpu, i really mean everything valve
> puts on the gpu has to be there, and if they have something on the cpu we see why, and likely
> follow it, but if theres not a good reason to keep it on the cpu anymore and it can be moved off
> without changing too much when it comes to matching valve and wont cause bugs we cant use the sdk
> and decomp to fix, then we might move it.

**That second message is the rule, and the difference matters.** It is not "move work to the GPU
because the GPU is faster". It is:

1. **Whatever Valve does on the GPU, we do on the GPU.** Not negotiable — it is a fidelity
   requirement, and performance is a side effect.
2. **Whatever Valve does on the CPU, find out why, and expect to follow it.** Their reason is
   usually still the reason.
3. **Only then, and only if** moving it costs nothing in matching Valve and any resulting bug is one
   the SDK or a decompiler can settle, is it a candidate to move.

### Applied: B149, DXT textures

Valve's material system hands a VTF to the device in whatever format it was stored in, and the
shaders sample it there — `texCUBE( envmapSampler, reflect )` in `common_ps_fxc.h` for a cubemap,
ordinary 2D samplers for everything else. So DXT belongs on the GPU by rule 1, before any argument
about speed.

That it also happened to be **the whole load time** is the side effect:

| | before | after |
|---|---|---|
| VTF decode | 16.87 s CPU | **0.10 s** |
| loading props | 4.52 s | 2.38 s |
| loading entity models | 9.01 s | 2.29 s |
| reading surfaces and textures | 17.85 s | **8.20 s** |
| uploading textures | 0.92 s | 0.55 s |

**Cubemaps were nearly excluded and should not have been.** The plan was to leave them on the RGBA
path because combining six faces into one buffer is awkward with blocks. The owner refused:

> dont skip the cubemaps, cubemap bugs are some of the most common map bugs in tf2, there may not be
> a lot of them but they are heavy, and they break easily, so they need to be on the gpu like valve
> has them.

He was right on the principle and it turned out to be *easier* that way, not harder — a cube is six
array slices times its mips, supplied at creation, which replaces the copy-into-one-buffer step
rather than complicating it.

### The CPU expander stays, and CI is the reason

The tidy conclusion — delete the DXT decoder, since production no longer needs it — is wrong. Some
tests genuinely read texel values: a Phong ramp's shape, a normal map's channels, a material's
brightness against the map's stated reflectivity. The obvious replacement is to read the texture back
off the device, which would test what is actually drawn.

> just curious, but im making sure we are not creating a test that doesnt actually check anything in
> a round about way.

> no it has to be cpu, the ci has no gpu

**A verification that cannot run where the suite runs is not a verification**, so `TextureImage.ToRgba`
keeps the expander for callers that must read values, documented as never belonging in a load.

### What the tests can and cannot reach, stated rather than implied

- **Covered on CPU**: that the bytes handed over are the right bytes — offset, mip, face, level size,
  chain order.
- **Covered as arithmetic** (`BlockUploadDescriptionTests`): the DXGI format each DXT format maps to,
  and the row pitch in blocks. These are the failures that leave the bytes correct and only the
  *description* wrong — a DXT1 image called `BC3_UNORM`, or a pitch measured in pixels — which no
  byte-level assertion can see and which produce a skewed or wrongly-lit picture rather than an
  error.
- **Not covered by anything**: whether the hardware's decode of a correctly-described block matches
  Valve's. That is the S3TC specification and the driver, and the only instrument is looking at the
  screen.

### A number this corrected

`PropModels.BakeSeconds` read **11.15 s** before this change and **2.44 s** after. Baking was not
touched. The difference was CPU contention with 16.87 s of parallel texture decoding, so the earlier
figure said more about the decode than about baking. B150's trade should be judged against 2.44 s.

## D75 — debug draws carry Valve's names, and exist to be used during development

**Owner's direction, 2026-08-23**, given while a rendering bug was being hunted by rebuild-and-look:

> "we need to do all of those debug draws, because they are very important for testing and
> debugging"

and, on scope and order:

> "if we just start with textures thats fine, but implemnt anything that could be causing this, fix
> this, then we go into including the rest"

**The reason is measured, not stylistic.** During the B154 hunt four hypotheses were cleared by
building the viewer and looking at it — DXT upload, alpha-test classification, strip winding,
back-face culling — at roughly two minutes each plus the owner's time flying to the same spot. The
bug was then found in a single pair of screenshots of one view, drawn two ways. A debug view is not a
convenience here; it is the difference between a measurement and a guess.

**They take Valve's names and Valve's defaults**, for the same reason the config console does (D69):
the viewer's vocabulary is Source's, so `mat_wireframe` and `mat_specular` are what they are called,
and a pasted config that sets them works. Where the SDK declares a default, that is the default —
`r_3dsky` is `"1"`, `mat_specular` is on.

**One deliberate divergence, stated rather than absorbed:** Valve gates several of these behind
`FCVAR_CHEAT` and `sv_cheats` (`WireFrameMode()` in `game/client/view.h:68` returns 0 unless cheats
are on). There is no server here to protect and no opponent to gain an advantage over, so the gate is
ceremony and is not implemented. `r_3dsky` is not cheat-gated by Valve either, which is the case that
proves the distinction is real rather than convenient.

Config, bind and launch-option paths: superseded by D253 (B791).

**Implementation note that is part of the decision:** `mat_wireframe` builds a wireframe twin of
every rasteriser state rather than one shared wireframe state. A single shared state would drop each
pass's culling and depth bias, and would therefore answer "what is in the vertex buffer" instead of
"what is being drawn". Those are different questions, and the difference is exactly what a
missing-geometry hunt turns on.

What `mat_wireframe` draws: superseded by B803/B808 — the twin is taken for a `Wireframe` material, which the switch binds
over the solid world; findings 113.

## D76 — the 3D skybox is drawn, and whether it is drawn is the user's setting

**Owner's direction, 2026-08-23**, twice and with the reasoning both times. First that it stops being
deleted:

> "we dont need to drop the skybox anymore either, the free cam can be positioned and set properly
> without having to drop it completely, we are going to need it later to make the maps look right in
> free cam and pov anyway"

then that it becomes a setting rather than a decision:

> "yes having the skybox seeable is weird but people like me who played without the skybox are use to
> it and expect it, tf2 allows you to run skybox on or off, so we will too, video makers need the
> skybox on"

**Valve agrees, and the SDK is explicit about which of the two is a cheat**
(`game/client/viewrender.cpp:113`): `r_3dsky` defaults to `"1"` with no flags, `r_skybox` defaults to
`"1"` with `FCVAR_CHEAT`. So the 3D skybox is an ordinary preference and the 2D one is not — which is
precisely the split the owner described from playing the game.

**What was actually removed** is the play-area cull that deleted the skybox as a side effect of
framing the overhead camera. It was never a skybox feature; it was a camera shortcut that happened to
hide the skybox, and it also discarded 133 real world faces. Removing it is the same correction as
the downward-normal cull and the decal bias — see B155.

**The intermediate state is deliberate and is not the feature.** Drawing the skybox room without the
`sky_camera` transform puts a miniature copy of the surroundings far outside the level at its literal
scale. That is what the file contains. Tracked as B152, and a visible wrong thing is a better base to
build the transform on than an invisible one.

## D77 — a defect in the demo is in scope, because recovery is the point

**Owner's direction, 2026-08-23.** The case that prompted it turned out NOT to be a demo glitch —
the stock rocket launcher draws centred where TF2 holds it to the right, which is ours — but the
principle was stated in general and stands on its own:

> "we need to fix it either way, thats a demo glitch i want to fix, because the whole point in this
> is to recover demos and make them look at least as good as they did originally."

**This retires a triage question that was about to become a habit.** The instinct on finding that a
demo carries a wrong sequence index, a missed weapon change or a truncated field is to establish
whose fault it is and close the entry if the answer is "the recording's". That instinct is right for
a renderer and wrong for this project: a viewer whose job is to play back demos the live client can
no longer play does not get to hand the defect back to the file. The file is the input, and the
input is damaged — that is the premise of the whole thing, not an exception to it.

**The distinction still matters, but it decides HOW rather than WHETHER.** A rendering fault is
fixed in the renderer and must not be papered over at the decode layer, where it would corrupt every
other consumer. A demo fault is fixed by reconstructing what the recording failed to say — the same
work as `docs/memory/the-client-builds-what-the-demo-omits.md`, where the first-person weapon is a
client-side entity no demo contains and the item index plus `items_game.txt` rebuilds it. So the
question "is it ours or the demo's" is still worth answering first; it just never answers "leave
it".

**The bar it sets is explicit and is higher than "does not crash":** at least as good as the demo
originally looked. Not our best guess at plausible, and not a blank where the data was bad — what a
player watching it in the live client at the time would have seen.

## D78 — PROJECT RULE: every control is customisable, in Valve's config language, scripting included

**The owner, 2026-08-23, stating it as a rule rather than as a fix:** *"yea thats a project rule all
controls need to be able to be customized so we use valves config style, including scripting, in out
own config, for settings that valve doesnt carry"*.

Said first as a correction to a hardcoded shortcut — *"remember all this needs to be able to be
customized, so it needs to be done liek valve does in our app config"* — and then restated as
standing policy when the narrower reading was filed. **It binds every control this viewer will ever
have, not the debug views that prompted it.** A new feature with a fixed key is a violation of this
rule, not a thing to be migrated later.

**"Including scripting" is the part most easily dropped, and it is not decoration.** Valve's config
language is a language: `alias`, `exec`, `+`/`-` commands, several commands separated by semicolons
in one bind. The owner's own `viewmodels.cfg` is exactly that —
`alias vm_off "viewmodel_fov 0; r_drawviewmodel 0"` — so a viewer that accepted only `bind KEY
command` would reject the file it is meant to accept. `docs/memory/a-config-is-a-program.md` already
records why: aliases redefine each other at runtime, so resolving them statically is wrong by
construction.

Said while a hardcoded `Keys.Control | Keys.L` was being written for the leaf-box view, which is the
shape being rejected. The debug views, the lighting modes, wireframe, reflections, surface colours,
full screen and capture are all fixed `ShortcutKeys` in `MainForm` today, reachable only from the
menu — while movement, camera and playback already come from a config file through D69's console
(`SwitchCameraMode SPACE`, `FlyForward w`, and the rest, 12 of 95 binds applied on the owner's own
`config.cfg`). Two mechanisms for the same question, and only one of them the user can change.

**What follows, and it is Valve's model rather than a keybinding dialogue:**

- Each view is a **cvar with Valve's own name** — `mat_leafvis`, `mat_drawflat`, `mat_luxels`,
  `mat_normalmaps`, `mat_bumpbasis`, `mat_fullbright`, `mat_wireframe`, `r_drawworld`,
  `r_drawentities`. They exist in the engine, so inventing names for them would be the translation
  layer D69 exists to avoid.
- Keys reach them with `bind`, in the same vocabulary as everything else, so a key is a binding and
  never a constant in a menu item.
- **The current F-keys become the defaults**, not the mechanism. F1–F4 debug, F5–F7 lighting, F8
  reflections, F9 surface colours, F10 wireframe, F11 full screen, F12 capture — and `Ctrl+L` for
  the leaf box, which is only where it sits because F11 was already spoken for.
- It goes in **our** config beside TF2's, not in the stock one, per the owner's earlier rule: the
  viewer has settings the game has no equivalent for, and they must not be written into a file the
  game owns.

**Why it matters beyond preference:** the collision this was said over — leaf box and full screen
both on F11 — is a class of bug that a constants-in-menus design keeps producing and a bind table
makes visible, because a bind table can be read, listed and checked for duplicates while
`ShortcutKeys = Keys.F11` in two places cannot.

Filed as work in `docs/RISKS.md` B165. Not done in the change that recorded it, deliberately: the
outstanding viewmodel defect is a bug and this is a feature, and mixing them would put a feature in
a fix's commit.

**As a rule it applies from now on, so the test for a new control is "can the user rebind it in a
config file, and does a script that does so work" — asked before the control ships, not after.**

## D79 — PROJECT RULE: every setting is a cvar, and it is Valve's name wherever one exists

**The owner, 2026-08-23:** *"the debug modes might exist in real tf2 btw, they are valves debug
modes, idk if they only exist in hammer though. so they need to be cvars too, make a note about the
cvars, and maybe a rule that all our systems should use cvars matching valves if possible, or ones
just styled like valves if they dont have an equivalent."*

The companion to D78. That one says every control is bindable; this one says every **setting** is a
cvar, and names it:

1. **Where Valve has one, use Valve's name exactly** — `mat_fullbright`, `mat_wireframe`,
   `mat_leafvis`, `r_drawviewmodel`, `viewmodel_fov_demo`. Not a similar name, not a wrapper.
2. **Where Valve has none, invent one in Valve's style** — lower case, subsystem prefix, underscores
   (`r_`, `mat_`, `cl_`, `snd_`), a value rather than a flag word. It lives in our own config beside
   TF2's, per the owner's earlier rule that the game's files must not carry settings the game has no
   equivalent for.
3. **Never invent a name for something Valve already named.** That is the translation layer D69
   exists to prevent, and it breaks the requirement that a real config works by being pasted in.

**The uncertainty in the direction was worth resolving, and it resolved in favour of the rule.** The
owner did not know whether these were retail cvars or Hammer-only. Measured by scanning the shipped
binaries for each string:

| cvar | ships in |
|---|---|
| `mat_drawflat`, `mat_normalmaps` | `materialsystem.dll` |
| `mat_leafvis`, `mat_luxels`, `mat_bumpbasis` | `engine.dll` |
| `mat_fullbright` | `engine.dll`, `materialsystem.dll`, `client.dll` |

**All of them ship in retail Team Fortress 2.** So they are not a Hammer facility this project is
imitating — they are cvars a player can type today, and the viewer offering the same name is parity
rather than homage. `docs/memory/nothing-is-closed.md#binaries-answer-what-the-sdk-cannot` is the technique: the SDK
publishes some of these and the shipped binary settles which are actually present.

**Why it matters beyond consistency:** a name is an interface. Somebody who knows TF2 already knows
this viewer's settings, a real config keeps working, and a launch option keeps working — the owner's
earlier observation that "a lot of valves launch options are real config options". A viewer with its
own vocabulary would have to document and teach all of it, and would still fail the one requirement
that a paste of a real config works.

## D80 — Audio output is Silk.NET.OpenAL, used as a dumb stereo sink

Chosen by the owner from three options while wiring B168. Silk.NET.OpenAL over NAudio and over raw
WASAPI, on the grounds that **it is the same generated package family the renderer already uses** —
`Silk.NET.Direct3D11`, `Silk.NET.DXGI` and `Silk.NET.Maths` are all pinned together at 2.23.0 for a
reason this repo already documents, and the marshalling conventions are ones it already knows. It is
also the only one of the three that is not Windows-only.

`Silk.NET.OpenAL.Soft.Native` comes with it because `openal32.dll` is not present on Windows by
default, unlike `d3d11.dll`: the binding is P/Invoke over a library that has to be shipped.

**OpenAL's own 3D audio is switched OFF, and that is the substantive half of this decision.**

This project already implements Valve's spatialisation — `SoundGain` and `SoundAttenuation`, written
against the SDK and against measured engine constants (`snd_refdist` 36, `snd_refdb` 60, per
`docs/memory/a-default-is-not-a-constant.md`). OpenAL has a distance model of its own and
applies it per source by default. Enabling both would either double-attenuate or, worse, quietly
substitute OpenAL's curve for Valve's.

Neither failure looks like an error. Sound would come out, it would fall off with distance, and it
would be wrong in a way nobody could hear as a defect — which is precisely the class of silent
divergence D79 was written to prevent, and precisely how three no-ops shipped here with a green
suite in one session.

So the sink is deliberately stupid: it receives finished stereo samples and plays them.
`AL_SOURCE_RELATIVE` with the distance model set to none means OpenAL never computes a gain of its
own, and **the only spatialisation in the program stays the one that can be compared against
Valve's**.

**The consequence worth stating for later:** anything OpenAL offers for free — Doppler, cones,
reverb, HRTF — is off limits on the same reasoning unless Valve's own behaviour is implemented first
and the library is merely being asked to reproduce it. A feature that sounds good and is not what
the demo recorded is not a feature of this project.

## D81 — The corpus lives on archive.org and is fetched, not committed

**The owner, 2026-08-24:** *"they are backed up on archive, which is where im going to put all the
corpus files and we will start pulling from there when we want to test against a demo"*.

This replaces Git LFS as the corpus's home, and it dissolves the constraint that has shaped the
corpus rules from the beginning. **gcor grows "only for a new generation" because GitHub's free LFS
tier is 1 GiB/month and every CI job pays it** — that is the entire reason era specimens are trimmed
to 2–4 minutes and the reason protocols 21 and 22 are currently local-only while filling a measured
gap. Fetching removes the bill, so the question stops being "can we afford to commit this" and
becomes "which demos does a run need".

**Two things this must not become, both of which fail quietly.**

- **A test that skips when a fetch fails.** A skip is not a pass
  (`docs/memory/read-the-trx-total-not-the-console.md#a-skip-is-not-a-pass-or-a-failure`) and it is invisible in a summary line, so a
  corpus that cannot be reached would report a green suite that measured nothing. Whatever the
  fetch layer is, an unavailable demo has to be a failure or a loudly-reported absence — never a
  silent one.
- **A demo identified only by URL.** A fetched file that differs from the one a result was recorded
  against turns every historical measurement into a claim about something else. Each entry needs a
  checksum in `manifest.json`, verified after fetch. That is also what makes archive.org's own
  durability guarantees usable rather than trusted.

A local cache follows from both: the measurement boxes should not re-download on every run, and
`TF2DEMOSALVAGE_GCOR_ONLY` exists precisely because run time is the thing being managed. The natural
shape is the cache being what tests read, and the fetch being what fills it.

**lcor consolidates onto `D:` in the same move, by symlink rather than by copying.** The owner,
2026-08-26, first on what lcor actually is — *"the FULL lcor includes the 3 gigs of esea and etf2l
demos, and the benroads demos, and the 20 demos found by another agent on d:, and the tf2 research
repo"* — and then on where it should be: *"i kinda want all the lcor demos in the d: demo archive,
although that still leaves a bunch of demos actually in another repo too, but we might be able to use
symlinks for those or for all of the consolidation so nothing has to actually move"*. Symlinks mean
nothing is copied and no repo loses its own copy, which is what makes the consolidation reversible.
`tools/corpus/local/` is therefore the part a test currently sees, not the pool — a distinction that
misleads about scale in both directions if it is forgotten.

Related and still to decide: whether anything stays committed at all. A handful of tiny specimens in
the repository means `git clone && dotnet test` works with no network, which has real value for a
contributor and for CI. That is a smaller question than it was, and worth answering deliberately
rather than by attrition.

## D82 — Ambience follows the transport, even if TF2 does not, because TF2 is wrong here

**The owner, 2026-08-24**, on being told that pausing leaves the ambient loops running and that the
engine might well do the same:

> *"i will still want to fix it even if tf2 does the same thing, that is a bug with tf2 imo, and it
> would open up video makers a bit, allowing them to include audio they wouldnt before because of
> the obvious desync. like if tf2 does it itself im pretty sure they sv_cheats 1 and turn anbience
> off for videos, its not like they dont put music over it anyway, sooo"*

**This is the SECOND deliberate departure from "match Valve", not the first** — the owner named the
other one immediately, and the correction is worth keeping because the two are instructive against
each other. Prop and animation baking (B150) poses small props once at load instead of skinning them
per frame, and B150 describes itself as *"Deliberate, owner-approved, and the one place this project
knowingly departs from how the engine does it"* — a sentence that was true when written and is not
any more.

Every audio decision before this one was settled by finding what the engine does and doing that: the
gain curve out of `engine.dll`, `AddLoopingSound`'s slot reuse, the soundscape index order,
`SND_STOP`, the suppression of positioned loops the map cannot place. B173 and B142 are both closed
on that principle.

**The two departures are not the same kind of thing, and the difference is the lesson.** Baking
departs for PERFORMANCE, and B150's finding is that what it buys was never measured — no benchmark
exists, no decision entry was written at the time, and the owner's own recollection of having tested
it is one he doubts in writing. It slid in. This one departs for CAPABILITY, with a stated
user-facing reason, recorded as it was made. A performance departure needs a number or it is a
guess; a capability departure needs an argument, and has one here.

The principle has a limit, and this is where it falls: **fidelity is the default because the engine
is usually right, not because matching it is the goal.** Where the engine's behaviour is a defect,
reproducing it reproduces the defect. A viewer whose ambience runs against a stopped clock is not
faithful to anything a viewer is for.

**The argument is about what the tool is FOR, and the evidence is the workaround.** If frag video
makers already turn ambience off with `sv_cheats 1` and lay music over the result, then TF2's
behaviour has not been tolerated — it has been routed around, at the cost of everything the map
sounds like. Fixing it does not merely tidy a transport edge; it makes an entire category of audio
usable that is currently discarded before anyone hears it. That is a capability, not a polish item.

**What this does NOT license, in the owner's own words, given immediately after the decision:**

> *"i will depart from valve in small ways if we have very good reason to, we just cant make massive
> changes, and shouldnt, because valves code is really good already, all our changes will do is slow
> it down and make it worse"*

So the licence is bounded on two axes at once, and both bounds are load-bearing:

- **SIZE.** Small departures, not massive ones. Not because large changes are forbidden in
  principle, but because a large one stops being a departure and becomes a reimplementation — at
  which point the thing being matched is gone and there is nothing left to check our behaviour
  against.
- **JUSTIFICATION.** "Very good reason", which the argument above supplies and a preference does
  not.

**And the reason for the bound is an assessment of the code, not deference.** Valve's is good; ours
will usually be slower and worse. That is a claim about relative quality, and this project has
evidence for it in both directions — every audio bug closed today was ours and not theirs, and the
one thing found in their code (the alternating-crossfade comment at `c_soundscape.cpp:1136`) is a
bug they had already noticed and fixed.

The practical test, then: the reasoning here was specific and each part had to hold — the behaviour
is a defect on its own terms rather than a taste, the divergence is observable and explicable to a
user, and there is a concrete thing it enables that is otherwise impossible. Absent all three, D80's
rule stands and the engine's behaviour wins, including where it looks like a bug.

**Consequence for B176:** measuring what the engine does when paused stops being a gate on the work
and becomes a footnote. It is still worth knowing — it belongs in `docs/findings/` either way, and
"Valve does the same" is precisely the kind of thing that gets confidently misremembered — but the
implementation proceeds regardless of the answer.

**Measured the same day, and the answer was the one that made this decision necessary.** The owner
paused a demo in TF2: *"nope tf2 plays the ambience and lets all the active sounds play out"*. The
engine does exactly what this viewer does, so B176 was never a defect in our reproduction — it is a
faithful reproduction of a defect.

Worth noting what that costs, because it is the price of every departure taken under this decision:
**there is now no reference implementation for the fixed behaviour.** Everywhere else, a
disagreement about audio is settled by reading the SDK or the binary. Here nothing can adjudicate,
so the design is ours and so is any bug in it — which is a further reason the licence is bounded to
small departures with very good reason.

### A departure is sequenced AFTER parity, never before it

**The owner, on being told the engine behaves identically:** *"that means the fix comes after
parity though, not before"*.

This is the operational half of the decision and it is what stops the licence corroding. A
departure has to be built on a baseline that already matches, for a reason that is about
measurement rather than tidiness: **once the viewer differs deliberately, every remaining difference
becomes ambiguous.** A wrong sound afterwards could be a decode fault, a wiring fault, or the
departure working as designed, and there is no longer an engine to compare against to tell them
apart — the one instrument that settled every audio question this session.

The order is therefore: reach parity, confirm it, and only then diverge from a known-matching
baseline, so the delta is exactly the change and nothing else. The same reasoning as
`docs/memory/fixtures-are-the-weak-point.md#two-recordings-of-one-value` — a comparison is only worth what the control is worth.

Applied to B176: it is filed and reasoned but does not get built while other audio parity work is
outstanding.

**The rule does not cover every departure, and the owner drew the line immediately:**

> *"for things like this that rule works, for baking it wouldnt have, we needed to have baking setup
> to guide later stuff, at least by my understanding of what would have been the best decision"*

So the sequencing depends on what KIND of departure it is, and there are two:

- **A behavioural departure** — B176 — changes what the viewer does at one moment. Nothing is built
  on top of it, so deferring it costs nothing and sequencing it after parity buys the unambiguous
  control described above.
- **A structural departure** — baking (B150) — decides how everything downstream is written.
  Prop drawing, bone merging, the skinning path and the frame budget were all built against it.
  Deferring that until parity was complete would have meant reaching parity on an architecture
  chosen to be thrown away, and then rewriting all of it. The departure has to come first precisely
  BECAUSE later work is guided by it.

**The test is whether anything is built on top of it.** If a departure is a leaf, it waits for
parity. If it is load-bearing, it goes in early and the parity work is done against it — and then
the cost is that the engine is no longer a clean control for that subsystem, which is exactly the
price B150 is still paying: baking caused the bone-merge defect, and what it bought has never been
measured.

Recorded with the owner's hedge intact — *"at least by my understanding of what would have been the
best decision"* — because it is a judgement about a decision taken earlier and partly from memory,
not a claim of fact.

## D83 — Two logging systems, and why the viewer's was hand-rolled was never written down

**The owner, 2026-08-24, on seeing `Microsoft.Extensions.Logging` referenced only by the CLI:**
*"logging should basically be everywhere too, are we not logging the viewer and the rest of the
projects?"* and then *"why did viewer custom roll a log class?"*

Measured rather than assumed:

| project | logging |
|---|---|
| `Core`, `Content`, `Audio`, `Presentation` | none |
| `Scene` (6 files), `Render` (2), `Viewer3D` (2) | `ViewerLog`, a hand-rolled static |
| `Cli` (2 files) | `ILogger` |

**The library silence is deliberate and stays.** Those four return structured refusals instead of
logging — `SoundSampleReader` reports why a sound would not decode, `BspVisibility` throws naming
the cluster and the reason, `SoundScriptCatalog` hands back what it resolved. A library that logs
picks a sink on its consumer's behalf, which is the concretion D6's dependency-inversion rule warns
about. It is also why this session's audio defects were diagnosable at all: the viewer could report
what the decoder told it.

**Why `ViewerLog` is hand-rolled is NOT recorded, and this entry does not invent a reason.** Its own
remarks justify the LOGGING — three defects that were invisible rather than hard, fallbacks that
must announce themselves, a file rather than a console because a WinForms app has none, and never
failing the caller over a log line. None of that explains build-versus-buy.

The strongest reconstruction, offered as reconstruction: **`Microsoft.Extensions.Logging` ships no
file provider.** Console, Debug, EventSource and EventLog are the built-ins, so "just use `ILogger`"
would have meant taking Serilog or NLog for a sink the viewer's whole purpose depends on. Against
roughly a hundred lines of writer for one desktop application, hand-rolling is defensible. But
nobody wrote that down at the time and it may not be the reason.

**What is genuinely open**, and not decided here:

- **`ViewerLog` is a static.** That is the concretion the DI rule argues against, and it has a
  concrete cost: library code cannot log even where logging would be right, because reaching for a
  static in `Core` would drag `Scene` in behind it.
- **The CLI and the viewer diverge**, so a future shared component has no obvious way to report.

Neither is a defect today. Recorded so the next person asking "why two?" finds the measurement and
the honest gap rather than reconstructing it again — which is what just happened.

### Resolved the same day: full DI conversion, and the assistant's recommendation was overruled

**The assistant proposed keeping `ViewerLog`'s static surface as a thin facade over an
`ILoggerFactory`** — one file sink underneath, 193 call sites untouched, the divergence fixed in the
plumbing without a mass edit. It was argued from size: 193 edits across three projects with no
behaviour change, and D82's own reasoning that large changes usually make things slower and worse.

**The owner rejected that:**

> *"we do the full di conversion because its the correct thing to do, its a massive rewrite but weve
> done them before"*

Recorded because the disagreement is the useful part. The facade would have fixed the SYMPTOM — two
logging systems — while preserving the thing that caused it: a static that library code cannot use
and that no consumer can substitute. D6's dependency-inversion rule is not satisfied by hiding a
static behind a nicer implementation.

The size argument was also weaker than it looked. D82 bounds departures from VALVE, not refactors of
this project's own plumbing; and "we've done them before" is evidence, not optimism — this codebase
has absorbed several conversions of comparable reach.

**What was decided:**

1. A file `ILoggerProvider` — the piece .NET genuinely lacks — carrying `ViewerLog`'s proven
   guarantees: never throw to the caller, mirror to `Debug`, thread-safe append, same format.
2. Every logging class takes an injected `ILogger`; `MainForm`, which writes to eight areas, takes an
   `ILoggerFactory`.
3. **The log AREA becomes the logger CATEGORY**, which is what categories are for and preserves the
   existing file format exactly.
4. The CLI uses the same provider, so both halves of the project log one way.
5. `ViewerLog` goes.

Staged project by project — Render (15 calls), Scene (75), Viewer3D (103) — gating between, so the
tree is never far from green.

### Done, 2026-08-24. What it cost beyond renaming, and what nearly went wrong

`ViewerLog` is deleted. Gate green at 3,231 across eight projects.

**The parts a rename would not have covered:**

- **A class writing to more than one area takes a FACTORY, not a logger** — `WorldRenderer`,
  `EntityModelSet`, `MapWorldBuilder`, and `MainForm` with eight. Folding categories together would
  quietly reclassify lines people grep for.
- **Static methods have no field to inject into**, so the logger is threaded as a parameter:
  `WritePng`, `UploadCube`, `Decode`, `Superseded`, `Walk`, `PackLighting`, `LoadPlacedCubemaps`,
  `Resolve`, `Register`, `LoadOne`, `LoadFrames`.
- **`MainForm` keeps a `(params string[])` overload** delegating to the factory one, because
  `params` cannot follow an optional parameter and thirty tests construct it directly.
- **`GameArchives` and `DecodeLog` needed no change at all.** Both already took delegates rather
  than reaching for a static — better inverted than they looked. `LoggerAdapters.LogTo` bridges
  them.

**The analyzers caught a bug the conversion introduced.** S6668 flagged nine calls where
`ViewerLog.Warn(area, what, failure)` had become `LogWarning(what, failure)` — `ILogger` takes the
exception FIRST, so the exception was being passed as a template argument and its type and message
would have vanished from every caught-and-handled failure in the viewer.

**Reading the output caught one the tests could not, and it is the lesson worth keeping.** After the
conversion the viewer logged 13 `assets` lines and zero warnings, against 215 and 16 before.
`MainForm` was calling `MapAssets.Load`, `MapWorldBuilder.Build` and `EntityModelSet` without
passing its factory, so each fell back to the null logger.

Nothing failed. The suite was green throughout, because **the null-object default that makes the
tests convenient is also what makes a missed wiring silent** — the same shape as every other defect
in `docs/memory/output-level-assertion-or-it-is-not-done.md`. It was found by launching the viewer
and comparing category counts against a pre-conversion log: `assets` 215, `map` 58, `config` 16,
`demo` 8 all match exactly.

**The CLI needed no work.** It already used `ILoggerFactory` with a console provider, so the
divergence is resolved by both halves speaking `ILogger` with different providers — which is what
the abstraction is for, and what the facade would not have achieved.

## D84 — The HUD is drawn in Direct3D as VGUI draws it, and rasterised with GDI for pixel parity

**The owner, on seeing a WinForms overlay being built for the frame rate meter:** *"how does valve
display it? i dont mind this stuff being dx, since its stuff tf2 has too, i dont expect it to be in
winforms"*. And immediately after, on scope: *"yea we are going to implement huds, so we should
setup this backbone now"*.

So this is a backbone decision rather than a detail of B174. The frame rate meter is the first
consumer; the scoreboard (B175) is the second.

### What Valve does

`CFPSPanel` is a `vgui::Panel` whose `Paint` calls
`g_pMatSystemSurface->DrawColoredText( m_hFont, x, y, r, g, b, a, ... )` — the material system's 2D
surface, composited into the same frame as the world. Not an OS window. The font is the scheme's
`DefaultFixedOutline`, and finding that took one wrong turn worth recording: it is in neither
`tf/resource/ClientScheme.res` nor `hl2/resource/ClientScheme.res` but in
`platform/Resource/SourceScheme.res`, which is why every Source game's meter looks alike.

```
"DefaultFixedOutline" { "1" { "name" "Lucida Console"  "tall" "10"  "weight" "0"  "outline" "1" } }
```

### What was nearly built instead, and why it was wrong

An owned borderless `Form` hosting a `Label`, following the transport bar's `OverlayWindow`. That
pattern exists for a real reason — a child HWND over a `FLIP_DISCARD` swap chain does not composite
reliably — and the reason it was reached for is a real constraint too: text drawn inside Direct3D is
invisible to UIA and therefore to any UI test.

It was still wrong. The viewer is imitating a game HUD, and a HUD that is an operating-system window
cannot be captured in a screenshot of the viewport, cannot be positioned in viewport coordinates,
and would not survive into any later video capture. The UIA objection is real and the answer is that
HUD content gets asserted by picture rather than by tree — `docs/memory/a-picture-is-assertable.md`.

### REVERSAL — the rasteriser, from SkiaSharp to GDI

**The assistant recommended SkiaSharp and was overruled.** Both positions, because the losing one
was argued at length and is the kind that gets repeated:

- **Assistant:** one rasteriser on both platforms, because the point of the Linux box is testing, and
  a test result only transfers if the box runs the same program. Valve's own answer is platform-split
  — GDI on Windows, FreeType on Linux — so copying Valve would mean the Linux box exercised a
  rasteriser the Windows build never runs. Also argued that pixel parity was unreachable anyway.
- **Owner:** *"we will go for windows pixel parity, and just know we cant really test it on linux,
  which is fine because the viewer cant go opn linux either, but it means another project that cant
  if its a new project, which idk if this should be or if its a part of the viewer.3d project anyway
  so going skia actually doesnt get us anything anyway"*.

**What kills the assistant's argument is the consumer, and it is not a close call.** `Render` is
Direct3D 11 and the host is WinForms — this code cannot run on Linux under any rasteriser. So Skia's
cross-platform property was buying protection against a divergence that cannot occur, at the cost of
the one thing that was actually achievable. The Linux box was never going to run the HUD; it was only
ever going to run a rasteriser in isolation, which measures nothing anyone cares about.

Generalised, because it is a trap worth naming: **a portability argument is about the CONSUMER, not
about the library.** Choosing a cross-platform dependency for a component that only a Windows-only
consumer can call buys nothing and costs the platform-specific capability.

### What pixel parity actually costs, stated so it is not discovered later

Reachable on Windows, and not free:

1. **`vguimatsurface` is closed.** It is not in `source-sdk-2013` — only `fontabc.h` and
   `BitmapFontFile.h` are. The DLL ships, so it is decompilable under the usual rule (output outside
   every git tree), but it is a decompile rather than a read.
2. **`outline` is not a font feature.** It is Valve's own post-process over the GDI glyph bitmap, as
   are `blur`, `dropshadow` and `scanlines`. Matching them means recovering that code.
3. **TF2 is not pixel-identical to itself across platforms**, since its Linux build uses FreeType.
   "Pixel-identical to TF2" is therefore a per-platform target by construction.

Parity with the Windows build is the target. The decompile is not done, so anything below is an
approximation until it is, and the approximation must be labelled as one rather than claimed.

### Layering, which the reversal constrains

**Scheme parsing stays in `Tf2DemoSalvage.Content`.** Not tidiness: Content's suites run on the
Linux measurement boxes for mutation testing, so putting `System.Drawing` in Content would break
those runs — and it would break them as a build failure that Stryker scores as a surviving mutant
rather than reports as an error.

**The rasteriser gets its OWN project, `Tf2DemoSalvage.Fonts`, on `net10.0-windows`.** It went
through two wrong homes first and both are worth recording, because each was wrong for a different
reason.

*Wrong home one, `Render`.* The assistant wrote "Render is already Windows-only through Direct3D, so
it costs nothing there" — plausible, and false. `Render` targets plain `net10.0` deliberately
(D60/D61), and
`PngWriter` exists *only* because `System.Drawing.Common` was the last thing keeping it on
`net10.0-windows`. Its own project file states the rule: *"Anything doing DllImport on user32 or
kernel32 belongs in Viewer3D however portable its project file looks."* Putting GDI back in `Render`
would have quietly undone a decision taken two days earlier and thrown away a hand-written PNG
encoder's whole reason for existing.

Worth keeping as an example of the shape: **"it's already platform-specific" is a claim about a
project that has to be CHECKED, not inferred from what it happens to call.** Direct3D 11 is
Windows-only at runtime; the project referencing it is not Windows-only at compile time, and the
difference is the entire point of the split.

*Wrong home two, `Viewer3D`.* Corrected by the owner: *"it might not becuase of MVP, it might need
its own project"*. `Viewer3D` is the **View**. A glyph rasteriser is not view logic — it is
infrastructure that happens to need a Windows API, the same category as `Render` and `Logging`, both
of which were split out for exactly this reason. Folding it into the shell would put a testable
service inside a WinForms application project and blur the one boundary this architecture is built
on.

**And the enforcement is the point, not the tidiness.** The owner: *"we want the compile time safety
from MVP"*. A layering rule written in a document is a rule someone breaks by accident; a layering
rule expressed as a project reference is a rule the compiler refuses. This is the argument `Render`
already makes about itself — *"nothing in this project can quietly reach for a Form"* — applied
once more. With `Fonts` separate, no amount of carelessness can put GDI in the decode path, the
render path or the presenter, because none of them reference it.

**Rasterisation sits behind an interface, on the owner's direction:** *"we want to be able to test
this so a interface is probably not a bad idea, its SOLID if nothing else"*. The assistant had
talked itself out of one a minute earlier as speculative generality — one implementation, extract
when a second appears — and that reasoning was wrong here, because the second consumer is a test.

It also decides the split cleanly, and the split is better than any of the three suggestions:

| lives in | framework | what |
|---|---|---|
| `Content` | `net10.0` | `SchemeFont`, the scheme reader, `IGlyphRasteriser`, glyph metrics, atlas packing, text layout |
| `Fonts` | `net10.0-windows` | `GdiGlyphRasteriser` and nothing else — the only project in the tree allowed to know what a font file is |
| `Render` | `net10.0` | the atlas texture and the HUD draw call, in terms of pixels and quads |
| `Viewer3D` | `net10.0-windows` | composition: builds the atlas, hands it to the renderer |

So the ARITHMETIC of a HUD — where each glyph lands, how wide a string is, how the atlas packs — is
deterministic, Linux-testable and needs no font installed, while only the glyph bitmaps themselves
are Windows-bound. That is the part worth testing anyway: a wrong advance width is a bug, and a
one-pixel difference in antialiasing is not.

The abstraction lives in `Content` and the implementation in `Fonts`, which is the direction
dependency inversion asks for: the low, stable, portable project owns the interface, and the
high, volatile, platform-bound one implements it. Nothing references `Fonts` except the composition
root.

## D85 — User content is IMPORTED into our folder, never read live out of TF2

**This corrects how D69 was built, not what D69 said.** The owner, on finding the viewer reading
`tf/cfg` directly at startup:

> *"btw when i talked about using a players config, i wasnt talking about using it directly from the
> tf2 cfg folder, because movie makers probably play with a different config than they make videos
> with, i want to enable us to import the players config, and match everything we need from it
> basically. i figure the player can either copy paste their tf2 config into our config folder or we
> have a ui import path or option to auto import from the tf2 folder"*

and then: *"yea i think i should have made that more obvious from the get go because we kinda
implemented to config too strongly"*.

**The requirement was always "a real config works wholesale". The implementation read that as "read
the real config, in place", which is a different and worse thing.** A person who plays with a
competitive config and records with a movie config has two, and the viewer silently picking whichever
one `tf/cfg` holds is not a feature. Worse, live reading makes the game's folder an input the viewer
depends on: reinstall TF2, or verify files, and the viewer's controls change under it.

So: **TF2's folder is an import SOURCE, and our own folder is the truth.** Three routes, all landing
in the same place:

1. copy a file in by hand,
2. import from the TF2 install on request,
3. import from a zip.

**And the same rule covers HUDs**, on the owner's direction: *"the hud is another one of those places
where we should allow the user to add it manually to our files, or import from there tf2, or import
from a zip"*. That is exactly how TF2's own HUD community works — a custom HUD ships as a zip that
gets dropped into `tf/custom/`, so "import from a zip" is not an extra convenience, it is the native
distribution format.

### The general rule, and where the line falls

The owner generalised it past configs and HUDs:

> *"yea bascially everything we inport from tf2 which can be user changed should be handeled like
> that, i know the models and stuff cant be, because they are vpks and change when valve updates,
> but configs, huds, basically everything in the custom folder now lol"*

**So the boundary is `tf/custom/`, and it is a good boundary because Valve drew it.** That folder
exists precisely to hold what a player added; everything else in `tf/` is what Valve shipped.

| kind | example | how we read it | why |
|---|---|---|---|
| **user content** | configs, HUDs, anything under `tf/custom/` | **imported** into our folder | it is the player's, it varies per purpose, and it must not change under us when they reinstall |
| **game content** | models, materials, sounds in the VPKs | **read live** | Valve rewrites it on every update, so a copy is a copy that goes stale — and it is gigabytes |

The asymmetry is not inconsistency. A stale config is *wrong* — the viewer would silently use
controls the player has abandoned. A stale model is *wrong in the other direction* — a demo from
today wants today's assets, and a snapshot taken at import would drift from the game the demo was
recorded against.

**Nothing in the reading layer has to change for any of this, which is worth stating because it is
the test of whether the layering was right.** `SchemeFonts.Find` takes a `ReadOnlySpan<byte>` and
`ConfigConsole.Load` takes strings; neither knows what a folder is. The work is entirely in
acquisition — where bytes come from — and none of it reaches the parsers.

**Not built yet.** What exists today is the live read this entry says is wrong. Filed rather than
fixed in passing, because it is a UI feature (an import path, a picker, a zip reader) rather than a
one-line change, and the frame rate meter was the task in hand.


## D86 — PROJECT RULE: a departure from Valve must be DECLARED where it is made

**The owner, on discovering that the model upload had never matched the engine:**

> *"when that commit was made it was not explained that it was a departure or i would have never
> approved it, it might have been something you said was closed off, but its obviously not"*

D82 already says departures are bounded by size and justification. It assumed they would be
**visible**. This one was not, and an undeclared departure cannot be bounded, argued with, or
rejected — it is simply absorbed as though it were the design.

### The case that produced the rule

`a54e61e` (2026-08-13) introduced one packed vertex buffer holding every entity model, rebuilt
whenever the set grew. Its commit message reasons entirely from first principles:

> *"Two buffers rather than one because the lifetimes differ: the map's geometry is rebuilt when the
> world is, while this grows only when the demo shows a model it has not shown before."*

**Valve is not mentioned anywhere in it.** Not as a comparison, not as a rejected option, not as
something unknowable. So there was nothing for the owner to approve or refuse — the choice never
appeared as a choice.

And the engine's answer was two greps away in *published* headers.
`public/materialsystem/imaterialsystem.h` declares `CreateStaticMesh` / `DestroyStaticMesh`: one
mesh per model, created once, destroyed once. `CBaseEntity::PrecacheModel` behind
`IsPrecacheAllowed()` says when. Nothing here was closed; nobody checked. That is the failure
`docs/memory/nothing-is-closed.md` exists for, and the reason
`docs/memory/conformance-test-before-implementation.md` asks for the parity question to be answered
*before* the code that would bias the answer.

**What it cost:** roughly 200 ms of frozen application every time a model came into view, 25 times
in 1 minute 43 seconds of one match, for eleven days — invisible to every counter, because the cost
sat outside both the posing and drawing timers.

### The rule

1. **Before implementing anything the engine also does, find out how the engine does it.** The menu
   in `CLAUDE.md` is a menu: go to the source that holds the answer. For rendering structure that is
   the material system headers, which are published even though the implementation is not.
2. **If the design differs, say so IN THE COMMIT MESSAGE**, in the form: what the engine does, what
   we are doing, and why. Not in a code comment alone — a commit message is what gets reviewed.
3. **"I could not find out what Valve does" is a claim that must be shown**, not assumed. It is
   almost always false; when it is true the binaries are decompilable.
4. **A comment asserting our arrangement is cheap is not evidence and must not be written as
   though it were.** The one here — *"rare and bounded … known within a few seconds of playback"* —
   was measured at 25 rebuilds over 1m43s. Confident, specific and unchecked is the worst
   combination, because it reads as though somebody verified it and stops the question being asked
   again.

**The assistant's first proposal for the FIX repeated the original mistake** and is kept here as the
worked example: it suggested keeping the packed buffer and appending to it, which addresses the cost
while preserving the undeclared departure that caused it. Overruled — *"so we switch to valves,
which is what we should have been using in the first place, becasue valves imp is blazingly fast"*.

### The bone-merge ordering departure was DELETED on 2026-08-24, not amended

A subsection here declared the depth sort as a departure from Valve's recursion. B181 said to delete
it rather than amend it when the code changed, and the code has changed (D88): `EntityModelSet` now
drives `AnimatingEntity`, and `_ordered`, `_worn`, `_wanted`, `_wearerBones`, `_parents` and
`Depth()` are gone.

**What is worth keeping is why the declaration was wrong, and it was wrong twice.** It claimed the
outputs were identical — they were not, a chain three deep mixed two spaces (B180) — and it named
`DrawModel`'s recursion as the mechanism it was trading against, when the ordering is actually solved
by `CBoneMergeCache::MergeMatchingBones` calling `SetupBones` on its parent directly. There was no
ordering code on Valve's side to trade against. It was forty lines against zero.

That is recorded in `docs/findings/35-the-bone-pipeline-audit.md`, which is where the reasoning
belongs now that the code it governed no longer exists. **A departure declared under D86 is only as
good as the reading behind it**, and this one cited the second mechanism it found rather than the one
that mattered.

## D87 — PROJECT RULE: load at load time, not on sight

**The owner, after three stalls in one session all turned out to be the same shape:**

> *"yea i think most things in this project should probably not lazy load, i dont think video games
> use lazy loading too often, because they need execution speed over size"*

Right, and the engine says so in its own API. `CBaseEntity::PrecacheModel` is guarded by
`IsPrecacheAllowed()` and carries the comment *"Warn on out of order precache"* — Source does not
merely prefer loading at level load, it **complains when you do it later**. Sounds, models and
materials all go through a precache pass before play begins.

### Why a game does this and a general-purpose program does not

Lazy loading trades a bounded, one-off cost at start-up for an unbounded cost at an unpredictable
moment. That is a good trade when the deadline is a human's patience and a bad one when the deadline
is 6.9 ms. **A frame has a deadline; RAM does not.**

It is also the worse trade in the other direction here: a demo viewer is going to show what the demo
contains, so almost nothing loaded eagerly is wasted. The set is known before the first frame,
because the recording already happened.

### What this cost, measured on 2026-08-24

Every stall found in one session was the same mistake wearing different clothes:

| what was lazy | cost | fixed by |
|---|---|---|
| the packed vertex buffer, rebuilt on every addition | 193-231 ms, 25 times in 1m43s | per-model static meshes (D86) |
| model geometry PACKED when a prop first appears | 385 ms in one frame | precache from the timeline |
| slices and rebased batches, rebuilt per call | 40-53 ms | cached per path |

And the owner's report was the same each time — *"everything freezes for a half a second to maybe a
second"* — while the frame rate never dropped, because a stall is not a slow frame rate.

### The rule

1. **Anything the demo will need, load before playback starts.** The timeline knows every model
   before the first frame; the string tables know every sound and material. There is no reason to
   discover them by being surprised.
2. **Do it on the worker that already reads the map**, behind the `_readingMap` barrier, so it costs
   nothing on the UI thread and shows up as load time rather than as a hitch.
3. **Asynchronous loading is NOT the fix and must not be mistaken for it.** Loading a model off-
   thread when a prop appears still leaves the first appearance wrong — either it hitches waiting or
   it pops in late. Precaching removes the event; async only moves it.
4. **A cache keyed on something that changes every frame is not a cache.** The lighting cache keys
   on exact position, so static props hit it and players — who move every tick — never do.

### Still lazy, and known

- **Sound decode.** `Sample()` reads from the VPK and decodes on first play. Instrumented on
  suspicion during this session and it recorded nothing, so it is not a current stall — but it is
  the same shape, and the demo carries a `soundprecache` table naming every sound. Filed.
- **The map itself**, deliberately: 33.5 seconds, already off the UI thread, and a viewer that
  waited for every map on disk would never start.

## D88 — The bone pipeline matches Valve's ARCHITECTURE, threading included, with no departures

**Owner direction, 2026-08-24**, after the audit in `docs/findings/35-the-bone-pipeline-audit.md`
found the pose loop had diverged structurally rather than just cosmetically:

> *"all of the architecture needs to match valves"*

and, when offered a menu of options with the maximal one marked:

> *"give me trhe options you do not choose and i can almost guarantee im going for the option that is
> 100% parity"*

So the target is not "behaves the same". It is the engine's object model: a per-entity animating
object owning its own bone array, a bone accessor with readable/writable masks, per-bone flags read
from the `.mdl`, one idempotent `SetupBones` as the single entry point, and the merge pulling its
parent through it rather than any ordering pass of ours.

### The one departure that was proposed, and overruled

The assistant proposed keeping the entry point and lock seam but **not** building Valve's threaded
bone setup, on the grounds that it is an optimisation rather than semantics, and declaring that
under D86. The owner rejected it outright and gave the reason:

> *"go for the threading too, full parity thats an optimization valve did for vary good reason, the
> bones are heavy, they need speed."*

That is right, and the measurement here already agreed with it before it was said: posing is about
**420 ms of every second** in this viewer (B99), and the heavy entities are exactly the ones Valve's
pre-pass targets. Proposing to skip it was a case of classifying something as "merely an
optimisation" without checking the number that was already in the risk register.

**Recorded because the reasoning generalises:** an optimisation in Valve's code is not decoration. It
was written against a shipping frame budget by people measuring it, and the default assumption should
be that it earns its place. A departure from one needs the same evidence as a departure from a
behaviour.

### What Valve's threading actually is, since it is not what the name suggests

Read from `c_baseanimating.cpp:2749-2793` and `cdll_client_int.cpp:2210`. **It is a speculative
prefetch of last frame's expensive roots, not a parallel-for over the draw loop:**

1. During the draw, `SetupBones` **enrols** an entity that is expensive and independent —
   `nBoneCount >= 16 && !GetMoveParent() && m_iMostRecentBoneSetupRequest != g_iPreviousBoneCounter`
   (`:2897`) — into `g_PreviousBoneSetups`. Nothing threaded happens then.
2. At the **start of the next frame**, after `SimulateEntities()` and `PhysicsSimulate()` and before
   rendering, `ThreadedBoneSetup()` runs `ParallelProcess` over that list (`:2787`), posing each with
   `boneMask = -1` — which `SetupBones` resolves to `m_iPrevBoneMask`, "whatever was asked for last
   frame" (`:2827`). Then `g_iPreviousBoneCounter++` and the list clears.
3. When the draw pass later asks for those bones, the readable-bones early-out at `:2911` returns
   them immediately.

Three things make it safe, and all three must be carried over:

- **Only roots are enrolled** (`!GetMoveParent()`), so no parent/child chain is being walked
  concurrently. The recursion and the parallelism never overlap.
- **Per-entity lock, and inside threaded mode it BAILS rather than blocks** — `TryLock` then
  `return false` (`:2845`). A contested entity is simply left for the draw pass.
- **The model cache is held for the whole parallel region**, `PreThreadedBoneSetup` /
  `PostThreadedBoneSetup` wrapping `mdlcache->BeginLock()` / `EndLock()`.

`InitBoneSetupThreadPool` and `ShutdownBoneSetupThreadPool` are empty in this SDK — `ParallelProcess`
uses the engine's global pool, so the .NET thread pool is the faithful equivalent and no pool of our
own is needed.

### The consequence for the viewer's frame

Valve's phase order is **simulate → threaded bone setup → render**, and ours poses inside the render
loop. Adopting this means the viewer grows that phase split. That is a real structural change and it
is the reason this is a decision rather than an implementation note.

**And set the expectation correctly: the win is not "posing goes parallel".** It is that posing for
heavy roots moves off the critical path, and it only pays when the same entities are expensive frame
to frame. In a demo viewer they are — the players persist — which is why this should pay here and
why it is worth measuring against the 420 ms rather than assuming.

## D89 — Valve parity is the FIRST principle, and performance never buys a departure from it

**2026-08-25.** The owner, mid-optimisation, when I was about to trade structure for speed:

> "this isnt messing up the matching valve rule is it? we gained a lot of performance my matching
> valve, but weve seemed to lose part of them"

and then, plainly:

> "ok well dont change things that are valve parity, keep valve parity as first principal"

### What this settles

D82 bounds departures and D86 requires them to be declared where they are made. Neither says what
happens when a departure would be **faster**. This does: it does not happen. Parity is not one
consideration weighed against performance — it is the constraint the performance work happens
inside.

### The reason it is not merely a preference, in the owner's own observation

**Matching Valve is where the performance came from.** Every measured win on this viewer has been a
move *toward* the engine, not away from it:

| Change | Result | Valve's own shape |
|---|---|---|
| one static mesh per model (B163) | 193–231 ms × 25 → gone | `CreateStaticMesh` / `DestroyStaticMesh` |
| precache models at load (B163) | 385–425 ms in-frame → 515 ms once | `IsPrecacheAllowed()` |
| precache sounds at load | 27–91 ms every few seconds → 2,261 ms once | `Assert( "PrecacheSound: too late" )` |
| reuse the skinning buffer | ~20,000 arrays a frame → none | `m_CachedBoneData.SetSize` when the count differs |

An assistant proposal to keep the packed vertex buffer and append to it was overruled during B163
with "so we switch to valves, which is what we should have been using in the first place, becasue
valves imp is blazingly fast" — the same argument, and it was right then too.

**The owner states it as a general law, and the table above is four instances of it:**

> "every place we diverge we have issues, bugs or prformance"

That is worth taking literally when hunting a defect, not only when writing new code. **A bug of
unknown cause is a reason to go looking for a divergence**, because the divergence is where the bugs
have actually been. Found this way on 2026-08-25, after the four above: `StudioAnimation.Pose`
returns a fresh `IReadOnlyList<StudioBonePose>` per call while Valve's `CalcPose` writes into
caller-supplied `Vector pos[]` / `Quaternion q[]` (`bone_setup.cpp:2346`) and `SlerpBones` blends in
place. Nothing declared it, and posing owns ~540 ms of every second.

**So the burden of proof runs the other way from where an optimiser expects it.** A candidate
optimisation that departs from Valve is not a trade to be evaluated; it is first evidence that the
engine's arrangement has not been understood yet. The question to ask is "what does Valve do here,
and why is it fast" — not "how much parity is this worth".

### How to apply it

- Before proposing a performance change, find the engine's arrangement for the same problem. If ours
  already matches it, the cost is somewhere else and the change is the wrong one.
- If the engine's arrangement IS the cost — profiled, not assumed — that is a departure, and D86
  applies: declare it where it is made, with the measurement that forced it.
- **A change that moves toward Valve needs no such justification**, even when its immediate purpose
  is speed. The skinning buffer and both precaches are all parity restorations that happen to be
  faster, which is the ordinary case rather than a lucky one.

### The cycle itself is the defect: decide the home and the parity BEFORE writing

The owner, 2026-08-25, after three days of it:

> "every time we implement a couple of new things, we have to go back and fix all the archetectural
> and parity issues, the going back over and over is the annoying part."

**That is a process defect, not a tidiness preference, and the ratio names it.** The initial MVP
switch took a day. Undoing the drift that grew back took another. Bringing the same code to Valve's
conventions took a third. Three days of rework against "a couple of new things" is the cost of
deciding those two questions *after* the code exists rather than before.

**The project already has this rule for BEHAVIOUR and lacks it for STRUCTURE.** A conformance test
comes first, with its citation, before any code exists to bias the answer — that is written down and
it works. Nothing said the same about where code lives or what the engine's arrangement is, so both
were settled by proximity: new code went where its neighbours were, and matched what was already
there.

So, before writing a new piece, answer two questions and put the answers in the commit:

1. **What is the engine's arrangement for this job?** One grep. If Valve models it as a system, a
   presenter or a per-frame pass, ours takes that shape and preferably that name — `SoundscapeSystem`
   and `UpdateClientSideAnimations` are both named for their originals so the parity is checkable
   rather than rediscoverable.
2. **Which project does it belong in, and can it be tested there?** If the answer is "the viewer
   because that is where the thing that calls it lives", that is the drift starting. `AddViewmodel`
   was written into the form for exactly that reason and cost three viewmodel bugs their testability.

**Both questions are cheap before and expensive after.** A divergence written into a NEW type reads
as deliberate; a misplaced type takes its tests with it, and those tests are what stop the next
regression. The going-back is not caused by the refactors — it is caused by the two minutes not
spent when the code was written.

### A refactor is when the parity check is cheapest

The owner, 2026-08-25, while `ShowMoment` was being extracted:

> "the refactors are perfect times to double check stuff like that"

**Because the code is being moved anyway.** Reading the engine's arrangement for the same job costs
one grep at the moment you are already deciding what the new shape should be, and the alternative is
worse than merely skipping it: a divergence written into a NEW type is harder to see afterwards than
one left in an old method, because the new structure looks deliberate.

It also runs the other way. **An extraction is a chance to find a divergence nobody was looking
for** — the boundary you are drawing has an equivalent in the engine, and comparing them asks
"why is ours shaped differently" at the only moment when changing the answer is free.

Found this way, in the first minutes of extracting `ShowMoment`: Valve's equivalent is
`IClientLeafSystem::BuildRenderablesList( const SetupRenderInfo_t &info )`
(`clientleafsystem.h:169`), and `SetupRenderInfo_t` (`:75`) carries the output list, the render
origin, the render forward and the render frame. The builder is **told** where the camera is; it does
not read it from ambient state. `ShowMoment(double tick)` takes a tick and reads the rest off the
form, which is exactly the coupling that makes it untestable without a window (B188).

## D90 — `Viewer3D` is a view AND a presenter, and the split is the port

**2026-08-25.** The owner, on being asked to keep thinning it:

> "is the VIewer3d suppose to be a view or a presenter, because if its a view, thats a very fat
> view, but i think rendering is more presenting than view, so its a kinda fat presenter, but not
> quite a god presenter, but its probably time to split it up where we can for the compile time
> safety"

**The diagnosis is right and names the real fault.** `Viewer3D` is not a view that got large; it is a
view and a presenter sharing one `net10.0-windows` project. That TFM is what makes the fatness
matter, because it puts presenter work on the wrong side of the only boundary the compiler enforces.

### Rendering splits three ways, not two

| role | what | needs Windows |
|---|---|---|
| **View** | window, menus, layout, key handling, message pump, full screen, the surface D3D draws into | yes |
| **Presenter** | `ShowMoment`, `ReadMap`, `ProjectMap`, the camera, `ReportWeapons`, capture options, the ledgers | **no** |
| **Renderer** | turning a scene into draw calls | no — `Tf2DemoSalvage.Render` is already `net10.0` |

So "rendering is more presenting than view" is right, and it separates further than that: deciding
WHAT to draw is presenter, issuing the draw calls is `Render`, and the window it lands in is view.

### The acceptance test is a Linux port, and it is a real one

> "we should be easily able to replace the view with something that runs on linux… and not have to
> touch anything outside the winforms view and d3d"

**That is the correct test for this work and it should be treated as the definition of done.** It is
also close: only two projects carry a `-windows` TFM.

| Windows-pinned | everything else |
|---|---|
| `Tf2DemoSalvage.Viewer3D` (WinForms) | Core, Content, Scene, Animation, Audio, Presentation, **Render**, Logging, Cli |
| `Tf2DemoSalvage.Fonts` (GDI rasteriser) | |

A port therefore needs a frontend (Qt, or Dear ImGui — the owner's "really lite UI library"), a
backend other than D3D11 through the same Silk.NET family, and FreeType in place of GDI. **What it
must not need is a reimplementation of the viewer**, and every line of presenter logic still sitting
in `Viewer3D` is exactly that: work a second frontend would have to write again.

That is the argument for the split, and it is a better one than tidiness — it is the difference
between "write a new window" and "write a new viewer".

### Why a PARTIAL thin view is worse than none, which is the real argument

The owner, 2026-08-25:

> "a true view has zero domain knowledge, nothing a presenter or model would do. it also is one of
> those things that are worse when its not followed since im using AI, because it invites later AI
> to not follow the convention and we get a fat view again. we also get far better compile time
> protection by moving it all out."

All three hold, and the middle one is the reason this cannot be left at ninety percent.

**Zero domain knowledge is the definition, not an ideal.** A passive view renders what it is told and
forwards input; it cannot answer a question about the domain. Being one line does not make a
delegator view code — it makes it a concise violation.

**A convention that lives only in surrounding code drifts, and this repository has proved it twice.**
The strongest signal for "how do I write this" is "what do the neighbours do", which is true of any
contributor and especially of one that pattern-matches on context:

- **MVP itself.** D54 chose it, D62 built the first presenter, and B188 records the outcome —
  *"Nothing else followed… everything written since has gone into the form because that is where its
  neighbours are."*
- **Test naming.** `CLAUDE.md`: *"one early file set the style, every later file matched its
  neighbours, and nobody compared practice against the standard."* 2,132 tests drifted to the exact
  opposite of the written rule.

So a mostly-thin view does not read as "nearly done". It reads as **"logic in the view is acceptable
here"**, and the next change extends the precedent instead of the rule. That is why the bar is
literal: everything that is not view comes out.

**And the enforcement is the TFM, not the file.** `net10.0` cannot reference WinForms — that is the
compiler refusing, which is what D54 meant by a boundary that is a compile error. Moving logic to
another FILE inside `Viewer3D` buys nothing: the project is still `net10.0-windows` and the next
person can reach for a `Control` freely. **"Move it out" therefore means out of the PROJECT.** Given
the drift above, only the kind of rule a compiler enforces survives contact with the next session.

### How it proceeds

Presenter pieces move to a `net10.0` project as they are extracted, so the compiler refuses a
WinForms reference from any of them. `Tf2DemoSalvage.Presentation` already holds `PlaybackPresenter`
and `SoundPresenter`; the viewer's own presenter work joins it or gets a sibling when its
dependencies (Scene, Render) make that cleaner. What stays behind is what genuinely cannot compile
without a window.

## D91 — Settings are config-settable, and `custom/` holds configs and MORE THAN ONE hud

**2026-08-25**, recorded while the world field of view was being taken out of three hardcoded
constants. Two separate things, and the second is a deliberate step BEYOND TF2 rather than toward it.

### Every setting a player can change in the game is settable here

The owner, on being asked whether 90 or 75 was the right default:

> "its an easy change to change the default so i doesnt matter, but that is exactly why i want our
> settings to be settable from a config file, it makes changing them and changing defaults free."

**That is the argument, and it is better than the number.** A value compiled in has to be argued
about; a value in a config is tried. The field of view had been compiled into three separate places
— `FreeCamera.FieldOfView`, `OverheadPlacement.For`'s default and the call site — so nobody could
try anything, and the discussion about 75 versus 90 could only be settled by a rebuild.

This restates `docs/findings/13-settings-parity.md` with its reason attached: the miss it exists to
catch is not a wrong number, it is a **choice taken away**.

### `custom/`, and huds are chosen rather than installed — AFTER parity

**Scheduled after parity, and recorded now because it constrains decisions being made now.** The
owner: *"its a after parity goal, but it might effect some earlier design decisions, so it needs to
be kept in mind"*. So nothing below is work in flight; it is a shape the current settings and asset
code must not make impossible.

> "our program is suppose to/going to be able to import a users config, or allow a user to paste
> their config into our folder structure somewhere, likely a custom folder like modern tf2, along
> with a hud or huds, im going to go for being able to choose huds on demand, meaning more than one
> hud can be in custom and you can choose which one to use, which is something tf2 doesnt do, the
> user will be allowed to just import huds too, so they dont have to find our folders to put it in
> the right place."

Three commitments, and the middle one is the departure:

1. **A `custom/` folder, laid out as modern TF2 lays it out**, so a config or a hud that works in the
   game works here by being put in the same place. Parity, and it costs nothing.
2. **Several huds may sit in `custom/` at once and one is CHOSEN at runtime.** TF2 cannot do this —
   a hud is installed by being the one present. **This is deliberate and must not be "corrected"
   toward parity under D89.** D89 governs how the ENGINE's behaviour is reproduced; it does not
   forbid the viewer offering something the game does not, and a demo viewer is a tool for looking
   at recordings rather than a client that has to behave like one.
3. **Importing, so nobody has to find the folder.** The layout is parity for people who already know
   it; the importer is for everyone else.

**What this means for settings work now**, which is why it is written down today rather than when
the feature is built: the config reader must keep ignoring what it does not implement (D69), keep
using Valve's own cvar names, and never assume one config file — a `custom/` tree is several, and a
hud carries its own.


## D92 — Presenters compose DOWNWARD, and a new project must forbid something

Two questions the owner asked while the `MainForm` refactor was in progress, 2026-08-25:

> "should maps maybe become their own project… i know this solution is already super project heavy,
> but the different projects is what give compile time protection for cross talk, likt are presenters
> suppose to talk to each other? or no? i know models dont."

Both answers were checked against the code before being given, and one of them changed as a result.

### Presenters: downward yes, sideways no

- **A presenter MAY own sub-presenters and presentation state types.** That is how a composite view
  gets a composite presenter, and it is the direction that stays testable: the owner can be
  constructed with fakes for what it owns.
- **Peer presenters MUST NOT reach into each other.** If two need the same thing it goes DOWN into
  the model layer, where both can reach it. Sideways coupling means neither presenter can be tested
  or replaced alone, which is the whole point of the layer.
- **Models never talk up**, which was already true and is not in question.

**Measured before writing it down, and the repo is clean:** every reference between types in
`Tf2DemoSalvage.Presentation` is a presenter owning something smaller — `FpsOverlay` owns `FpsMeter`,
`SoundPresenter` owns `SoundSchedule`, `FreeCameraController` owns `OverheadPlacement`,
`ConfigConsole` owns `FlightInput` and `SourceConfig`. Not one is peer-to-peer.

### A new project must FORBID something

**The test is not "this cluster is big". It is: is there a dependency direction I want the compiler
to reject?**

Maps were the case in point, and the answer is no — because the arrow already points the way a split
would allow. Measured inside `Scene`:

| entity-side type | depends on map-side type |
|---|---|
| `MomentScene` | `LevelLighting` |
| `EntityModels` | `BrushModels` |
| `PropModels` | `MaterialTable` |

Models are lit by the level, brush entities ARE map geometry, and props resolve map materials. A
`Maps` project would be referenced by the rest of `Scene` on its first day, so the ceremony and build
time would buy an edge that already exists and is correct.

**Contrast with the splits that did pay**, which is what makes this a rule rather than a preference:

| split | what it forbids | real? |
|---|---|---|
| `net10.0` vs `net10.0-windows` | a presenter touching WinForms | **yes** — the compiler refuses (D54, D90) |
| `Scene` cannot see `Presentation` | a model reaching up to a presenter | **yes** |
| `Maps` vs entities | nothing — entities already depend on maps | no |

**What WOULD trigger a maps project later:** a second consumer that needs map reading without the
entity layer — a standalone BSP tool, say. That is a real trigger. "This cluster is large" is not,
and the answer to a large cluster is usually one type instead of ten fields. Which is exactly what
the map state turned out to be: six of `MainForm`'s ten map fields were `MapLevel` unpacked into the
form, so the fix was to keep the record rather than to build a project around it.

## D93 — Decode everything Valve writes; consume it when there is a reason

The owner, 2026-08-25, on finding that six BSP lumps went unread:

> "the reason i dont like dropping anything valve does is because i dont want to need it later and
> require a uge change"

**This corrects a conclusion I had just filed.** I had checked whether anything CONSUMES the vertex
normal lumps today, found nothing did, and closed B194 as "nothing to fix". That answered the wrong
question. The right one is what it costs to add when something does.

### Two costs, and conflating them is the mistake

| | cost | when |
|---|---|---|
| **Reading** a lump | one reader, one field on `MapLevel` — local and self-contained | **now** |
| **Consuming** it | a new vertex-layout element, a changed shader signature, a world-buffer re-upload | when there is a reason |

Only the second ripples. Deferring the first buys nothing and is exactly the "huge change later" the
owner is describing — the archaeology of working out which lump held what, months after the context
is gone.

**So: decode is total, rendering is not.** `docs/memory/decode-must-be-total.md` already said the
first half — "anything that does not decode to 100%, with no errors, is wrong" — and I had been
reading it as though a lump with no consumer were exempt. It is not. What we DRAW is a separate
question from what we READ, and only the drawing waits for a reason.

### The evidence that settled the specific case

Our world faces take their PLANE's normal. That looked equivalent to the lump, and `vbsp` even
writes it that way:

```cpp
// Add this face plane's normal.
// Note: this doesn't do an exhaustive vertex normal match because the vrad does it.
g_vertnormals[g_numvertnormals] = dplanes[f->planenum].normal;
```

— `src/utils/vbsp/normals.cpp:38`. But the comment is the point: **vrad replaces them.** In a
compiled map the lump holds true smoothed normals wherever a smoothing group applies, and the plane
normal only where none does. The two are equal on flat unsmoothed brushwork and nowhere else, so
"we can always derive it from the plane" was wrong.

### What this does NOT license

Reading a lump is not implementing a feature, and a reader with no consumer must not pretend
otherwise: no vertex-layout change, no shader work, no "while I am here" rendering. The consumer
arrives with the feature that needs it, and B194 records what that feature would be.

Collision and water lumps (`BrushSides`, `LeafWaterData`, `AreaPortals`) are the honest edge of
this rule: a demo viewer neither collides nor swims. They are still worth reading when something
plausibly wants them — showing trigger volumes in a demo-analysis tool is not far-fetched — but they
are the ones to defer if any are deferred, and deferring them is a decision to state rather than a
default.

### The conformance instrument already knew, which is the owner's point about ordering

> "yep thats why i say conformance tests first too"

`SdkCoverageTests` extracts every `LUMP_` the engine declares and diffs it against what this project
reads, then writes `docs/SDK-COVERAGE.md`. That file said, in the repository, committed:

```
## BSP lumps
**27 of 66** declared by the engine are handled here.
Not handled: ... LUMP_VERTNORMALINDICES, LUMP_VERTNORMALS, ...
```

**I found the same gap by grepping `Mod_Load*` out of `engine.dll`.** The binary scan was a fine
technique and it was the second time the answer had been derived — the conformance test wrote the
denominator from the SDK first, exactly as the rule intends, and nobody read the output.

**So the rule earns its keep at the point of ASKING, not only at the point of writing.** A
conformance test's whole value is that it holds the denominator before our data can bias it; consult
it before reaching for a decompiler, a binary, or a fresh count.

**And it exposes the instrument's one weak joint.** The denominator is extracted and cannot go
stale; the numerator — `ImplementedLumps()` — is a hand-maintained list. Adding a reader without
adding its name there fails nothing and quietly understates coverage. So a new lump reader is two
edits, and the second is not optional.


## D94 — Core stays the demo decoder, and a shared constant needs a shared REASON

Two things were settled in one exchange on 2026-08-25, and the second reversed what the assistant
was about to do.

### Core does not grow

The owner, when asked where a threshold shared by four projects should live:

> "i mean if that needs to go into a shared project then do it, thats the more proper implementation
> isnt it? or a global variable?"

> "id prefer core to stay mostly centered on the pure demo decode, theres probably stuff there that
> should not be already though, but we shouldnt add to it"

**So: Core is the demo decoder, and things that are not decoding do not move into it — even when it
is the only project everything already references.** The convenient answer and the correct one point
in opposite directions here, which is exactly how Core would have accumulated a viewer's perception
threshold.

**When something genuinely is shared, `Tf2DemoSalvage.Logging` is the diagnostics home** and it
satisfies D92's test for reusing or adding a project: it has no `ProjectReference` of its own, so
depending on it can create no cycle and can pull no decoder, scene or renderer type in behind it.
It already holds `LoggerTiming`, which is the same concern.

**The owner's aside — "theres probably stuff there that should not be already" — is filed rather
than acted on.** `Core/Scene/DemoTimeline.cs` holds `ScenePlayer` and `SceneProp`, which are
arguably scene types in the decoder. Not moved: that is a large change with its own audit, and
nothing is broken by it today.

### A constant is shared only when the REASON is shared

The prompt for the above was three declarations of `StallSeconds = 0.03` — in `SoundCache`,
`MomentScene` and `MainForm` — which read as an obvious DRY violation.

**It was not one, and unifying them would have reverted two recorded decisions.** Both of the
first two say in their own remarks why they are separate:

> "Its own threshold rather than the frame loop's, even though the numbers agree. A constant carries
> no scope: this one is applied to one decode blocking the thread that draws, and the viewer's frame
> threshold is applied to a whole frame. Sharing the symbol would tie two independent judgements
> together, and changing either would silently move the other."

**Three symbols that agree on a number are three judgements, not one fact repeated.** The test for
merging is not "are the values equal" but "is the REASON the same" — and here it is demonstrably
not: one decode, one rebuild step, one whole frame.

**There was a real defect underneath, and it is the mirror image of the one being guarded against.**
`MainForm.ReportSlowMoment` compared a whole moment — the rebuild plus the sampling plus the marker
pass — against `MomentScene.StallSeconds`, a constant whose own documentation says it is "applied to
one step of a scene rebuild". Borrowing a symbol whose stated meaning is narrower than the use is
how the two judgements get tied together, which is the thing the separation exists to prevent.
`StallReport` now declares its own, for the whole-step measurements it makes.

**The general rule, and it is cheap to apply:** before merging two constants that happen to be
equal, read what each is applied TO. Before borrowing one, read whether its documentation describes
your use. Both questions are answered by the declaration site, and neither was asked.


## D95 — The viewer is another instance of TF2: always 3D, always the engine's camera

Stated by the owner on 2026-08-25, while a stale comment in `PointRenderer` was being used to
justify a clip-space drawing path:

> "the whole idea is we never have to change the renderer from 3d or do anything special with the
> cameras other then set that default wide overhead view to free cam, so we are always in engine and
> the user is able to act as if the viewer is always just another instance of tf2 for the most part"

**This extends D49 from a camera decision into a renderer one.** D49 removed `CameraMode.Map`
because a top-down view is a *placement* of a perspective camera rather than a mode of its own.
D95 says the same thing about everything downstream: there is no second projection, no second
drawing path, and no primitive that exists only for a flat view.

### What it settles

- **Nothing is drawn in clip space because "the overhead view has no depth".** That reasoning is
  D49's world, and D49 deleted it. `PointRenderer` still carried it in a comment — "a flat overhead
  view has one axis that does not participate, so the caller sorts by height and the later triangle
  wins" — which was true when written and had quietly become a justification for markers floating
  over a 3D scene.
- **Debug primitives take WORLD coordinates and choose depth per call**, which is what the engine
  does: `DebugDrawLine( vecAbsStart, vecAbsEnd, r, g, b, bool test, duration )` and the
  `bool noDepthTest` field on the overlay record (`game/server/ndebugoverlay.h:24`, `:28`). A leaf
  box describes geometry and should be occluded by it; a player marker is an annotation about
  somewhere you cannot see and should not be.
- **The CPU does not project.** Transforming on the CPU to feed a clip-space shader is a second
  implementation of the camera, and this project has already had it wrong once — the leaf box was
  indexed as a column-vector transform and collapsed a room-sized box into, in the owner's words,
  "a dot that gets kinda triangular".

### What it defers, deliberately

> "the seperate povs displaying at once and the rest of the security cam like stuff i want to add
> comes after we get the 3d right and full parity"

**Several points of view on screen at once, and the security-camera features around them, are wanted
— and they are AFTER parity.** They are recorded here so nobody builds toward them early: a second
simultaneous view is exactly the kind of feature that tempts a second render path, which is the
thing this entry forbids until the first one matches the engine.

**It is also the reason parity is worth the effort rather than an end in itself.** A viewer that is
"another instance of TF2" can add a second camera by adding a second camera. One that has drifted
has to reconcile two renderers first.


## D96 — `playdemo` becomes one of OUR commands — ROADMAP, not now

Proposed by the owner on 2026-08-25:

> "can our cli tool be made to turn playdemo into a shell command so you can actually start viewing a
> demo from command line without any other shell?"

**This is about THIS tool's own command surface**, and the assistant first misread it as launching
TF2 from PowerShell — recorded because a decisions entry that misattributes an idea is worse than no
entry. The owner's clarification:

> "i meant turning playdemo into our own shell command not starting tf2 from powershell but it
> doesnt matter its a roadmap item not something for now"

**It fits what already exists rather than adding a vocabulary.** The viewer speaks Source's console
language (D69, D70): a real `.cfg` works wholesale, `+command value` is honoured on the command line,
and unknown commands are ignored on purpose. `playdemo` is the missing verb in that set — the one
command a person watching demos actually types in TF2 — and adding it to `ConfigConsole` would mean a
real config, alias or `exec` could drive this viewer the way it drives the game. That is the D69
requirement carried one step further: not just "a paste works", but "the thing you would type works".

**Roadmap, explicitly. Not to be started as part of the thin-view refactor.**

### The assistant's misreading, kept because the capability is separately worth having

Source also takes console commands as LAUNCH options, so `tf_win64.exe -game tf +playdemo <name>`
starts the real game on a demo, and **`-condebug` writes the console to `tf/console.log`** — which
turns the shipping engine into an instrument this project can read.

### Why that matters here specifically

This repository's hardest questions are all of the form "what does the engine actually do", and the
answers have come from reading `source-sdk-2013`, shipped data files, and occasionally a decompiler.
None of those can answer a question about the CLOSED renderer's behaviour at runtime. A scripted
`playdemo` plus a parsed `console.log` can:

- **Does the engine object to this map?** The question that cost an evening (B198, B200). The SDK
  snapshot predates TF2's map hash, so there is no citation for it — but the running game will say.
- **Differential rendering.** Launch both, capture both, compare. The project already prefers
  differential evidence to fixtures, because a fixture cannot falsify our own reading of a spec.
- **Era clients.** `docs/TIMELINE.md`'s protocol windows are estimated from changelogs; the period
  clients on `F:` can be driven the same way to turn estimates into measurements.

### What it must not become

**Not a dependency of the viewer, and not part of the gate.** It needs a TF2 install, a real desktop
and Steam running — the three things the measurement boxes do not have and the gate must not require.
It is a diagnostic verb, skipped when the install is absent, exactly as the SDK-backed suites skip.

**And it takes the machine-wide lock.** Launching the game is a UI workload: it steals the
foreground, so it belongs behind `run-exclusive.ps1` like every other desktop-taking run.

---

## D97 — Playback speed is continuous from 0.01 to 8, mirrored for reverse

**Three ways our transport differs from Valve's, and the owner sorted them on 2026-08-26.** The
assistant had raised the comparison as one open question; the answer was that it is three, with
different standing:

> "yea our frame scruber going backwards and us parsing the whole demo first instead of streaming it
> are known changes, the difference in scrubber resolution was not though."

and, clarifying which quantity "resolution" meant:

> "yes the 'resolution' was referring to the time scale."

**So two departures were already deliberate and one was an accident.** That distinction is the whole
value of this entry: a divergence nobody chose looks exactly like one somebody did, and only the
owner can tell them apart.

### The deliberate two, restated so they are not re-litigated

- **Reverse playback.** The engine streams a demo forward and each snapshot is a delta on the last,
  so it has nothing to step back into. This viewer decodes the whole demo to absolute positions
  first, so reverse costs what forward costs. This meets the owner's standing test for an acceptable
  departure — *know exactly why Valve does it, and exactly why we do not have to* — and is the same
  shape as `custom/` HUDs under D91: a deliberate step beyond the game, not a failure to match it.
- **Whole-demo decode instead of streaming.** The premise of the project (`ROADMAP.md` §1) and the
  thing that makes reverse, instant seeking and cross-era decoding possible at all.

### The accident, and what it was

**Valve's timescale is continuous; ours was eleven fixed steps.** Measured from
`game/client/replay/vgui/replayperformanceeditor.cpp`:

| | Valve | ours (before) |
|---|---|---|
| slowest | `TIMESCALE_MIN 0.01f` (`:78`) | 0.25 |
| fastest | `TIMESCALE_MAX 3.0f` (`:79`) | 8 |
| shape | slider, `SLIDER_RANGE_MAX 10000.0f` (`:83`) | 11 steps `[-4 … 8]` |

The slider is integer-valued over `[0, 10000]` and mapped linearly onto the range (`:567`, `:669`,
`:724`) — **10,001 reachable speeds**, a step of about 0.0003.

**A second divergence fell out of checking the first, and nobody had named it either: our slow floor
was 0.25 against Valve's 0.01.** An entire band 25× finer than anything we offered was unreachable,
and that band is precisely what frame-exact review needs — which
`docs/memory/surf-and-jump-are-an-audience.md` records as a real audience for this tool.

### The decision

**Continuous, from 0.01 to 8, mirrored into the negatives for reverse.** Valve's floor is taken
because it costs nothing and serves a real use; Valve's range becomes a strict subset of ours, with
every extension being one of the departures above.

**Where it lives is part of the decision.** The speed ladder, the clamping and the spoken
description were all inside `TransportBar`, a WinForms control in `Tf2DemoSalvage.Viewer3D` — so
building a slider there naively would have *added* a range, a clamp and a position mapping to a
view, which is the opposite of D90. The owner caught this immediately:

> "this fix touched the 3d viewer doesnt it?"

So the quantity is a `TimeScale` value in `Presentation` and `TransportBar` keeps only the widget.
**`PlaybackClock.TimeScale` was already a `double`** — the model was continuous all along and the
view was quantising it, which is why this needed no change below the presentation layer.

**The parity comparison was written before the code**, per `docs/CONFORMANCE.md` and the plan in
`docs/HANDOFF.md`: `TimeScaleConformanceTests` cites Valve's three constants and asserts our range
contains Valve's and our resolution is at least as fine, over Valve's own span rather than ours — a
coarser slider must not be able to pass by being wider.

**Corrected 2026-08-26, after decompiling: `demo_timescale` is a ConCommand, not a ConVar.** This
entry's commit message and the conformance test both described it as "a float convar whose help
string reads *Sets demo replay speed*". The help string is right; the kind was read off the help
string alone and never checked. Its registration is five pushes with a `.text` pointer in the
callback slot — see `docs/findings/37-the-engines-demo-vocabulary.md` — so it has no default and no
flags, because a command has neither.

**The decision above is unaffected, and saying why matters more than the correction.** The parity
reference for the numbers is the *slider* in `replayperformanceeditor.cpp`, read from published
source; the console command was context. What the error cost was a false claim sitting in a
decisions document — which is exactly the failure the owner named when he asked that no research be
left unused: the convar/command distinction was available in the same twenty bytes as the help
string, and taking only the string is what let the wrong claim through.

---

## D98 — The orthographic camera goes entirely (closes B205)

**B205 asked whether the overhead camera should survive now that it is reachable only as a
first-person fallback. The owner, 2026-08-26:**

> "i dont think the ortho cam should survive at all"

**This finishes what D49 started.** D49 deleted `CameraMode.Map` on the reading that an overhead
*view* is a **placement** of the ordinary camera rather than a projection of its own. The projection
survived anyway, reachable through exactly one path — first person with no eye available — which is
a mode nobody chose and nobody could name.

**It also settles what "overhead" still means here**, restating the owner's earlier position: *"the
overhead view is gone unless it is specifically talking about the free cams default poistion"*. So
`OverheadPlacement` **stays** — it computes an origin and angles for the free camera — and
`TopDownCamera`, the orthographic projection, goes.

**A correction to the assistant's account of the mouse wheel, in the owner's words:**

> "the mouse wheel was working in free cam before, i used it all the time"

That is right and the earlier summary read as saying otherwise. In the free camera the wheel calls
`FreeCameraController.Dolly` and always has; only the *ortho zoom* branch was first-person-only. The
distinction matters for this deletion: **the wheel keeps working, it simply stops having a second
meaning.**

**Most of the entanglement turned out to be vestigial, which is why this is smaller than it looks.**
`TopDownCamera` is threaded through `LoadedMap.BuildWorld` into `MapWorld.Build`, which **never reads
it** — a leftover of the top-down culling that
`docs/memory/build-time-shortcuts-assume-the-camera.md` records as having broken the free camera.
The build path needs no camera at all.

**What the first-person fallback becomes is part of this decision**: when there is no eye to look
through, the viewer falls back to the **free camera**, not to an overhead placement of it. A demo
that loses its subject drops the viewer into the view it can always offer.

**The flat player markers go with it, and that is the owner's call rather than a consequence**
(2026-08-26):

> "get rid of the flat markers for now, we will reimplement them into the flycam and make it on
> option later"

**They were the orthographic camera's last real consumer.** `MapOverview.Players` and
`MapOverview.Positions` turn `ScenePlayer`s into `ScenePoint(X, Y, R, G, B)` — flat, two-dimensional,
positioned by projecting through `MapCamera()`. With the world drawn in perspective through the eye
or the free camera and the markers placed by a top-down orthographic projection, **the two do not
agree about where anything is**; the markers were correct only for a view that no longer exists.

**"For now" is load-bearing and this is not a deletion on the merits.** The feature returns as a free
camera option — billboards or a 3D overlay that shares the actual view matrix — which is a different
implementation of the same idea rather than a revival of this one. Recorded so nobody later reads the
empty space as "markers were tried and rejected".

**One older note is worth carrying forward**, because it states the rule any reimplementation has to
obey and it was learned the hard way: **a player drawn as a model must not also get a flat marker on
top of it, and a player without a model must still get one or they vanish.** Asked in two places the
answers drifted, and they did — the markers went on being drawn over the models the moment those
started working, which hid whether the models were there at all.

---

## D99 — `fps_max`'s "cannot be set while connected" is not adopted

**Valve's frame limiter carries a restriction we are not taking.** `fps_max`'s help string in
`bin/engine.dll` reads *"Frame rate limiter, cannot be set while connected to a server"*; ours is
settable at any time. B209 raised it; the owner ruled on it, 2026-08-26:

> "the ' cannot be set while connected' is kinda irrelecent for us, because while we are emulating
> server side stuff to render right, we are not a server"

**The exemption is structural, not a preference.** The restriction is about a client's relationship
with a server, and a demo viewer has none — which is the owner's standing test for an acceptable
departure: know exactly why Valve does it, and exactly why we do not have to.

**A caveat he raised himself, recorded because it is a prediction rather than a finding:**

> "although that means we might run into some bugs if we switch frame rate while the demo is
> playing"

Nothing has been measured against that. If a mid-playback frame-rate change ever misbehaves, this
entry is where the suspicion was first written down.

**And his reading of why the restriction exists at all, kept as HYPOTHESIS and not as fact:**

> "i think that was valves way of stopping fps bugs like those in HL1 that allow speedrunners to do
> some crazy stuff, idk why it would have been transfered from gldsrc to src because source doesnt
> have the same framerate bugs as hl1 and gldsrc did, but i can understand why they would keep you
> from chaning fps in say cs 1.6"

That is unverified — no Valve source or changelog has been read for it — and it is worth keeping
precisely because it is a plausible story: a plausible story recorded as a conclusion is the kind
that gets repeated. Flagged so the next reader knows which it is.

---

## D100 — `engine_no_focus_sleep`, under Valve's own name

**The viewer renders at full frame rate while alt-tabbed; the engine does not.** The other half of
B209. The owner, 2026-08-26:

> "oh and the no focus we should probably implement, but i think the background fps is a cvar, in
> real tf2, if its not then we should make it one so it can be users choice."

**It is a real ConVar, and the decompile settles it exactly.** The owner searched first and found
nothing:

> "yea it doesnt look like theres a cvar for it in tf2, at least not that i could find on
> google/bing, the sleep per frame isnt even mentioned, so i think most people and the searc, diesnt
> know tf2 has a sleep time when in the background because it all talks about lowing graphics setting
> to get better fps int he background"

then: *"check the decomp, see what it really is"*. The registration decodes from twenty bytes of x86
in `bin/engine.dll` at `0x100436AA`:

```asm
push 0x80              ; flags
push 0x102eb2f8        ; default -> the string "50"
push 0x1032e4b8        ; name    -> "engine_no_focus_sleep"
mov  ecx, 0x1066f840   ; the ConVar object
call ConVar::ConVar
```

which is

```cpp
ConVar engine_no_focus_sleep( "engine_no_focus_sleep", "50", FCVAR_ARCHIVE );
```

`FCVAR_ARCHIVE` is `(1<<7)` — *"set to cause it to be saved to vars.rc"*
(`public/tier1/iconvar.h:48`).

**So it is not hidden and not development-only: it is archived, which means Valve treats it as a
user setting and persists it to the config.** Three arguments were pushed, not four, so it has **no
help string** — and that is the entire reason it is undocumented and the searching turned up
graphics advice instead. An undocumented convar and an internal one look identical from outside; the
flag distinguishes them and only the binary carries the flag.

**Default: 50 milliseconds of sleep per frame while the engine lacks focus.**

**Evidence class: measured**, all of it — the name, the default, the flag, and the argument count.
Nothing here is interpolated. An earlier draft of this entry hedged it as "present in the binary,
exposure inferred"; that hedge was correct at the time and is now superseded by the measurement.

**A note on why adjacency could not have answered this**, since it is a reusable trap: the default
`"50"` lives in a pool of short numeric strings beside `dsp_speaker` and `"40"`, nowhere near the
name. Short literals are string-pooled and shared across every convar that wants them, so reading
the bytes around a cvar's NAME finds its neighbours' help text and never its own default.

**What we build:** the same convar, same name, same units, defaulting to 50. D69 makes our
vocabulary Source's, so a real config that sets it works — which is the outcome the owner asked for
either way (*"if its not then we should make it one so it can be users choice"*), reached here
without having to invent anything.

**One precision on the mechanism, because it changes what gets built.** It is a **sleep duration per
frame while unfocused**, not a background frame-rate cap. The name says sleep, and the engine's
neighbouring convar is `mat_powersavingsmode` rather than a second `fps_max`. A "background fps"
number would be a different control with a different feel, so this implements the one Valve has.

**A stale paragraph stood here until 2026-08-26 and said the opposite of the entry above it:**
*"Its default was NOT read. The string table gives the name and no readable default, and reading one
out would need a disassembler."* True when written, and superseded four paragraphs earlier by the
disassembly that reads `push 0x102eb2f8 ; default -> the string "50"`. Left in place, it had this
entry simultaneously measuring the default and declaring it unmeasurable.

**Kept rather than deleted, because it is the third instance of one shape found in a single day** —
see `docs/memory/filing-a-divergence-is-not-fixing-it.md#an-impossibility-claim-expires`. `ViewerSettings` said `fps_max`'s default could
not be recovered while finding 37 had recovered it; B209 stood "OPEN, needs the owner" while this
entry had already answered it; and this paragraph outlived its own evidence. In every case the
positive claim advanced and the negative one was never re-read, because nothing depends on a
negative claim and so nothing drags it back into view.

**Where it goes: `FramePacer`**, which already owns the budget and the sleep-or-spin decision. The
window contributes the one thing it knows — whether it currently has focus.

**Built 2026-08-26** as `FramePacer.NoFocusSleep(hasFocus, milliseconds)` with
`ViewerSettings.NoFocusSleep` defaulting to 50, exactly as specified above. One detail this entry did
not anticipate: the sleep goes in `OnIdle` **before** the frame-due check rather than inside the
existing wait, because that wait only runs when a frame is *not* due — an unfocused window would
otherwise have rendered at full rate whenever one was, which is every frame at any reachable limit.

## D101 — No hardcoded controls, ever; every key goes through the config

**The owner, 2026-08-26, in three messages while a speed slider was being wired up:**

> *"no hard coded controls ever"*

> *"and everything gets to be customized so runs through the config"*

> *"do not hard code home, no new hard codes"*

**This is a standing rule rather than a fix for one key.** It was said while looking at the height
cut's `Keys.Home`, but it is stated generally and applies to everything a person can press.

### What prompted it

A UI test pressed `Home` on a focused speed slider and nothing happened. `MainForm.ProcessCmdKey`
compared `keyData` against three literals — `Keys.Home`, `Keys.PageUp`, `Keys.PageDown` — and
returned true, and `ProcessCmdKey` runs **before any control sees a key**. So the height cut was
reaching over every control on the form: `Home` in the search box moved the map instead of the caret,
and the playlist, the scrub bar and the new slider all lost their standard navigation (B212).

Chasing that turned up a worse one with no unusual configuration at all: **`Space` is the default
bind for switch-camera-mode**, so typing `cp process` into the search box toggled first person
instead of inserting a space. In the free camera the flight keys took `w`, `a`, `s` and `d` as well.

### The rule

**Every key a user can press is resolved through the config**, the same way `ConfigConsole` already
resolves a real TF2 `.cfg` (D69). A literal `Keys.X` comparison in a handler, or a `ShortcutKeys` set
on a menu item, is a control nobody can rebind — and D69's whole premise is that a person's own
config works wholesale.

**It follows from D69 rather than adding to it**, which is why it was stated so briefly: if a pasted
config must work, the actions it can bind cannot be a subset chosen by whoever wrote each handler.

### What is NOT yet done, and the ordering is the owner's

> *"yea the migration and refactor for the config, will come after we refactor the views to actually
> be pure views"*

So the debt is filed and not paid yet. Today two actions route through `KeyBindings`
(`SwitchCameraMode`, `ResetCamera`) and the flight keys go through `ConfigConsole`; **every menu
shortcut is still a hardcoded `ShortcutKeys`** — F1 to F12, Ctrl+L, Ctrl+T. That is B214.

**What the rule forbids in the meantime is ADDING to the pile.** A speed slider was about to get
`Home` mapped to 1× — the owner's own suggestion, and a good one, since *"'Home means minimum' is
literally 1x when it comes to video playback, its the default too"* — and it was not built, because
building it would have meant one more literal to migrate. The slider uses the `TrackBar`'s own
platform behaviour instead, which is not ours to un-hardcode.

**Removals count as progress and were taken immediately.** The height cut's three keys are gone with
the feature (B213), and the guard added in their place names no key at all.

### Done 2026-08-26 (B214), and it needed one thing Source does not have

Every key in the viewer now resolves through `KeyBindings`. **`Escape` is the single exception and is
named as one in the code**: it is the way out of full screen, so a config that rebound it away would
leave a user with no menu, no title bar and no key that closes either. TF2 treats `ESCAPE` the same
way, as the escape hatch rather than as a control.

**Making the keys rebindable was the easy half. Choosing defaults was the hard one**, because
`tf/cfg/config_default.cfg` binds 64 keys — **every letter except `o`** — so any single-key default
elsewhere is taken away the moment a real config loads, and the action is silently gone. Six free
single keys, fifteen actions.

**So `CTRL+<key>` was added to the key vocabulary as a deliberate SUPERSET of Source's.** `bind`
takes one key and has no modifier syntax, which cuts both ways: no real config can name a
combination, so nothing pasted is misparsed *and* the entire combination space is unclaimable. That
is the only reason there is room for the viewer's own actions at all. Same shape as `custom/` HUDs
under D91 — a step beyond the game, taken knowingly, in the game's own style.

## D102 — The free camera imitates the roaming SPECTATOR, not the demo camera

**Source has two free cameras and they share nothing but a purpose.** Which one this viewer copies
had never been decided, so its speed was neither — 600 units a second, reasoned from a keyboard-repeat
defect (B97) rather than from the engine.

The parity audit of 2026-08-26 offered `CalcDemoViewOverride` as the reference, on the grounds that it
is literally the engine's demo-playback camera. The owner picked the other one:

> *"the correct speeds to use are spectator speeds, im pretty sure, idk what the demo cam speed is
> even actually for becasue ive never seen a tf2 server which has spectators off really"*

**This reverses an answer they gave twenty minutes earlier** — "Valve exactly, 320 u/s", which is
`cl_demoviewoverride` at scale 1. Recorded as a reversal because the second answer is better for a
reason the first question never surfaced: **`cl_demoviewoverride` ships `"0"`**, so it is a feature
almost nobody has switched on, while spectating is the thing every demo viewer is imitating. The
assistant had presented one of two candidates as though it were the only one.

### What follows from it

`FullObserverMove` (`gamemovement.cpp:2144`) delegates to `FullNoClipMove( sv_specspeed,
sv_specaccelerate )` because `sv_specnoclip` ships `1`, so the clipped body below that branch is dead
at shipped settings and `FullNoClipMove( 3, 5 )` is the reference.

| | value | from |
|---|---:|---|
| normal flight | **960 u/s** | `sv_maxspeed 320 × sv_specspeed 3` — the clamp at `:2260` |
| `+speed` held | **675 u/s** | `cl_forwardspeed 450 × 1.5`, which never reaches the clamp |

**`+speed` is Source's WALK key**, and this viewer had it quadrupling the speed. Under D69 that means
a pasted config did the opposite of what its author meant. `ViewerAction.FlyFast` is `FlyWalk` now.

**And it is not a halving.** `maxspeed` is computed from the unhalved factor on the line above
`factor /= 2.0f`, so the normal case is clamped and the walking case is not: 70.3%, not 50%.

### The rule this sets, beyond the numbers

**When the engine has two mechanisms for a job, which one we copy is a decision to record, not an
implementation detail to pick.** The audit found the divergence correctly and then nearly closed it
against the wrong reference — with a citation, which would have made it look settled. Ask which
mechanism, then cite it. Same family as
`docs/memory/name-the-reading-you-picked.md`.

---

## D103 — HDR lighting is planned work, not a bug fix; LDR stays until it lands

**Owner-set, 2026-08-27**, on being shown that TF2 ships HDR on by default: *"i think most comp
players run ldr so i didnt know that tf2 shipped with it on be default, we will need to implement
that, but its roadmap so write it down"*.

### What was found

Every compiled map carries **both** lighting compiles, and this project reads the LDR one with no
branch — `BspAmbientLight.Read` takes `LUMP_LEAF_AMBIENT_LIGHTING` (56) and its index (52), and
`BspLightmaps` takes `LUMP_LIGHTING` (8). The HDR pair (53, 55, 51) is never touched. Measured on
three maps spanning the era axis, both compiles are present at effectively the same size, and
`cp_granary`'s are byte-identical (`LightingLumps_AcrossTheEraAxis_AreReported`).

**The LDR reader and the missing tone map are consistent with each other, which is why neither is a
defect.** `FinalOutput` (`common_ps_fxc.h:345`) scales by `LINEAR_LIGHT_SCALE` before `SRGBOutput`,
but `viewrender.cpp:2214` sets that scale only under `HDR_TYPE_INTEGER`; under `HDR_TYPE_NONE`
Source does no tone mapping and overbright light clips. **That is exactly what this renderer does**,
so as an LDR renderer it is already at parity, and bolting a tone mapper onto the LDR path would
match neither engine mode.

### The decision

**Implementing HDR is a roadmap item, and it is a fork rather than a patch.** It means reading the
HDR lumps, and then the tone mapping that HDR obliges — including autoexposure, which is what makes
walking from shade into sun settle rather than stay blown out. Half of it is worse than neither.

**LDR is not a wrong choice in the meantime, and the owner's reason is the interesting part**: the
audience this viewer is for largely runs LDR anyway. So the current state is what a competitive
player's own client looks like, and the gap is against Valve's *default* rather than against what
these demos were watched in.

**This was not filed as a B-number**, because it is not a defect. It went to the roadmap, and the
correction that put it there is worth keeping: it arrived while investigating B170 and was briefly
treated as a candidate fix for it. It is not one — see B170, where only the weapon washes out while
the arms beside it are lit by the same cube, the same sun and the same tone-map-less output.

---

## D104 — Inventory Valve's convars deliberately, instead of adding one each time we miss it

**Owner-set, 2026-08-27**, immediately after `mat_phong` had to be built before B170 could be
tested at all: *"we are going to go through all valves settings, see which ones we need to import,
and fill out our cvar list completely so we can stop forgetting to make shit bindable the right
way"*.

### What keeps happening

**Every convar so far has arrived because something broke without it**, one at a time:

| convar | what forced it |
|---|---|
| `r_drawviewmodel`, `viewmodel_fov_demo` | B166 — the owner's own config turns viewmodels off and this viewer drew them anyway |
| `mat_leafvis`, `mat_showlowresimage` | B210 — a debug view was unreachable and its shortcut toggled a different one |
| `engine_no_focus_sleep` | D100 — the viewer rendered at full rate while alt-tabbed |
| `mat_phong` | B170 — the experiment that would settle it had no instrument |

That is a pattern, not four coincidences. **The gap is only ever found by hitting it**, and the cost
lands in the middle of investigating something else: `mat_phong` had to be designed, tested, wired
and merged before the actual question could be asked.

### The decision

**Enumerate the whole surface once, from `tf/cvarlist.log`** — 3,668 shipped convars with defaults,
flags and help text, which this project already treats as a source (`docs/findings/40`). Classify
each: implemented, deliberately out of scope, or a gap worth filling. The output is a checked list
rather than prose, so a later reader can tell "we decided against this" from "nobody looked".

**"Bindable the right way" is the second half and is not automatic.** D101 is that every control
goes through the config; D69 is that a real config must work wholesale. A convar can be implemented
and still be wrong on both counts — reachable only from our own menu, or under a name we invented.
`mat_phong` nearly shipped as a menu item alone, and the owner's correction is what put it in the
config: *"if its a valve setting then yes it goes in the config and can be imported from a
config"*.

**Sequenced after B170.** The owner: *"after this mat_phong test, if its not the issue"*. The
inventory is a sweep, and starting one while a live bug is mid-diagnosis is how the diagnosis gets
dropped.

---

## D105 — Conformance tests get their own project, and should have already

**Owner-set, 2026-08-27**: *"conformance test sshould have gotten their own project earlier"*.

Said while `PhongCvarConformanceTests` was being added to `Tf2DemoSalvage.Rendering.Tests`, which is
the fourth conformance suite to land in a project named for something else.

**This is a repeat of a mistake already made once.** B184 moved the render and scene suites into
their own assemblies after they had spent weeks in `Viewer3D.Tests`, and the reason recorded there
was that tests drift from their subjects when they do not live beside them. Conformance tests have
the same problem from the other direction: their subject is not a class of ours at all — it is
**Valve's behaviour** — so no project named after one of our assemblies is ever the right home.

**`docs/CONFORMANCE.md` already selects them by name**, with `--filter
'FullyQualifiedName~Conformance'`, and `CLAUDE.md` requires any class whose name contains
`Conformance` to keep it. That convention exists precisely because the suites are scattered; a
project boundary would carry the same meaning structurally and stop depending on a naming rule
nobody can enforce at compile time.

**Not done in the same change as `mat_phong`**, deliberately — the move is mechanical, touches
several assemblies and every count floor, and folding it into a bug investigation is how both get
harder to review. Recorded here so the sequencing is a decision rather than an omission.

---

## D106 — Nothing is hardcoded that Valve does not hardcode

**Owner-set, 2026-08-27**, while auditing the convar surface under D104:

> *"the vast majority of the cvars are going to be constants that never change, but i still dont want
> anything hardcoded that valve does not hard code, because doing so makes the rendering engine we
> are using less agnostic, and while i dont plan to include any other source engine games, there is a
> small possibility i change my mind and decide to run any demo from gldsrc to source 2, so i want to
> be able to do that pretty easily if we decide to."*

### The rule

**If Valve expresses a value as a `ConVar` — a name, a default, and the ability to change it — this
project expresses it the same way.** A `const float` is only correct where the engine itself has a
constant.

**The test is what Valve wrote, not whether the number ever moves.** Most of these never change in
practice; that is not the point and the owner says so explicitly. A value that never changes is still
a *named, defaulted* value in the engine, and copying only the number throws away the two parts that
make it portable.

### Why: engine-agnosticism, and the era axis is already the live case

The motive is not that users will retune movement speeds. It is that **a hardcoded number bakes one
engine build's answer into the renderer**.

**And that is not hypothetical here.** The owner, correcting a first draft of this entry that framed
it as future-proofing: *"well we already are handeling demos across engine versions, but not across
games"*. This project reads protocols 11 through 24, from 2007 builds to 2026 ones — a nineteen-year
span of one engine, with the corpus to prove it. A default that moved between TF2 builds is already
wrong for half the corpus, and a `const float` cannot even express the question.

**Cross-GAME is the hypothetical part**, and the owner says so plainly: GoldSrc through Source 2 is
a possibility rather than a plan. So the rule earns its keep on the era axis this project already
serves, and the cross-game case is the extension it happens to make cheap.

That ordering matters. A rule justified only by a maybe gets relaxed the first time it is
inconvenient; this one is justified by the corpus sitting in `tools/corpus/`.

### What this is NOT

**Not a demand that every value be settable from a config.** D104 establishes three homes for a
value — the watcher's config, the demo, or Valve's default as a fallback — and this decision is about
the FORM rather than the source. A default read from a named declaration is still a default; it
simply stays a *default* rather than becoming a constant.

**And no category is exempt, including the ones a demo can never supply.** The owner, on a first
draft of `CVAR-COVERAGE.md` that let client-side convars off: *"baked default is never the right
answer i dont think, at least not if its not a baked default valve has"*. That page had said a baked
default was correct for the seven client-only convars — `snd_gain`, `cl_showpos` and the rest — on
the reasoning that a demo cannot carry them. That reasoning settles where the value COMES FROM and
says nothing about how it is written, which is what this decision governs. Valve declares all seven
as ConVars, so all seven are named defaults here too.

**The one real exemption is a value Valve itself hardcodes.** `MAX_EDICTS`, a struct's field order,
the overbright factor of two — the engine wrote those as constants, so a constant is the faithful
copy. The test is always "what did Valve write", never "does this number ever change".

**Not retroactive panic.** Twenty are baked today, measured under D104 and listed in
`docs/CVAR-COVERAGE.md`. They are wrong by this rule and none of them is urgent, because every corpus
demo measured ran the engine's own values.

### The measurement that motivated it

Every era demo's `net_setconvar` was read, and **none of the twenty appears in any of them**:

```
2007 stv   6   sv_skyname, mp_timelimit, think_limit, sv_turbophysics, mp_winlimit, tv_transmitall
2011 stv   5   sv_skyname, think_limit, sv_turbophysics, tf_gamemode_cp, tv_transmitall
2013 stv   9   ... plus mp_maxrounds, steamworks_sessionid_server
z1800     30   mp_allowspectators, mp_tournament, mp_tournament_post_match_period, ...
f12 pov    6   func_break_max_pieces, sv_skyname, think_limit, sv_turbophysics, tf_gamemode_cp, ...
```

So the baked defaults are right for every demo this project has — **by luck of the servers running
Valve's values, not by design**. A server that raised `sv_maxspeed` would send it, this viewer would
receive it, decode it, and ignore it.

---

## D107 — LINQ is a test tool; the program proper does without it

**Owner-set, 2026-08-27**, on a `Join` over a `Select` added to the trace writer:

> *"linq can be slow if its in a hot path, i dont like link in the program proper so performance stays
> high, its really only a test thing in this project."*

### The rule

**Never on a hot path. Off one, allowed when what LINQ buys outweighs the cost — and it is always a
cost.** Tests may use it freely.

The first draft of this entry made it an outright ban and argued that a second standard "splits every
reader into is-this-hot arguments nobody wins". The owner corrected that immediately: *"if its not on
a hot path and the better things linq does overrides the downsides, i am open to having it in the
program, but it is a performance hit."* Recorded because the overstatement was mine and a rule
stricter than its author intended gets cited later as if it were.

So the test is a judgement the author has to actually make, not a keyword ban:

1. **Is this a hot path?** Then no, regardless of what the query buys.
2. **Otherwise, does the query genuinely read better or fail less often?** If yes, take it knowing it
   costs allocations. If it is a wash, the loop wins by default.

The cost is the enumerator and the closure, not taste: `Select` allocates, `Join` allocates, and a
lambda capturing a local allocates again. In a method called once at load that is invisible; in one
called per message of a demo, per entity of a snapshot, or per frame, it is the whole cost.

### What counts as a hot path here

Per-message decode and text, per-entity instancing and posing, per-batch drawing. Those are where
every performance finding of the last month landed — B181's ordering pass, B189's uncounted worn
lighting, B191's per-frame log formatting — and a query there is paid tens of thousands of times a
second.

**Load time counts too.** The owner: *"we just have to make sure none of its in a hot path, or slowing
loads down."* A map load is once per demo and still the thing a person waits on, so "not per frame"
is not the same as "free". Asset resolution and config parsing are where the second half of the rule
applies, and even there the question is whether the query earns its cost rather than whether anyone
will notice.

**And LINQ is already sparing here**, which changes what the debt below is worth. The owner:
*"linq is uses very sparingly already, so we just have to make sure none of its in a hot path"*. The
job is a check, not a migration.

### The debt this creates, measured rather than waved at

**45 of 356 files in `managed/` declare `using System.Linq;` — 13%.**

| project | files with LINQ | of |
|---|---:|---:|
| `Scene` | 15 | 58 |
| `Core` | 10 | 102 |
| `Content` | 7 | 70 |
| `Presentation` | 4 | 38 |
| `Audio` | 3 | 27 |
| `Render` | 2 | 16 |
| `Viewer3D` | 2 | 15 |
| `Animation`, `Cli` | 1 each | 8 each |

**This decision does not order a sweep, and under the corrected rule most of the 45 may be fine.**
The number worth having is not "how many files use LINQ" but "how many use it on a hot path", and
that is unmeasured. `Scene` and `Core` are where to look first, since they hold the per-entity and
per-message paths; a query in a map loader or a config reader is exactly the case the owner is open
to.

**What was forbidden outright is the one that prompted this.** Rendering `net_SetConVar` was a
`string.Join` over a `Select`, in a method that runs once per message of a demo — a hot path by any
reading, and the first test of the rule failed it.

---

## D108 — The budget is one millisecond a frame, and the engine we are copying meets it

**Owner-set, 2026-08-27**, as the thing to understand above every other performance rule:

> *"what must be understood above all is that at 1000fps we have to do everything in around 1
> millisecond and the real tf2 can do it."*

### The standard

**One frame is one millisecond, and that covers everything** — sampling the timeline, deciding what
is drawn, packing, posing, lighting, the viewmodel pass, the HUD, the sound. Not one of those gets a
millisecond; all of them share one.

**And the comparison is not aspirational.** TF2 renders the same map, the same players, the same
weapons at that rate on the same machine. Whatever this project cannot do inside the budget, the
engine it is copying does — so a shortfall is never evidence that the target is unreasonable. It is
evidence that something here is doing more work than Valve's equivalent, and the interesting question
is always which.

### What follows from it

**A cost is measured against a millisecond, not against a stopwatch's noise floor.** "It only takes
three milliseconds" is not a small number; it is three frames. Every stall this project has found
reads differently in that light: B189's deterministic 130 ms was a hundred and thirty frames, and
B191's per-frame log formatting was paying for strings nobody read.

**"Fast enough" is not a finding.** The number to report is the share of a millisecond, and the
comparison is what Valve spends on the same work — which is usually readable, because
`source-sdk-2013` is right there and this project already reads it for everything else.

**It also bounds D107 and every convenience like it.** A `Select` is not banned because allocation is
distasteful; it is banned on a hot path because the path has microseconds to spend and an allocation
is not one of the things worth spending them on. The same test applies to anything else that looks
harmless per call: at a thousand calls a frame, per-call costs are the frame.

### Where it does not apply, and saying so keeps it credible

**Load time is not this budget** — it has its own, which is a person's patience rather than a frame,
and D107's note on loads covers it. **Tests are not this budget either**; a test's cost is developer
seconds and its clarity is the product.

The rule is about the frame, and the frame is one millisecond.

---

## D109 — One place decides that a missing prerequisite is a skip, not a failure

**Owner-set, 2026-08-27.** Asked whether pulling the conformance tests into their own project (D105)
was worth it, the owner put the question the useful way round:

> *"does having the the tests seperate really gain us anything, or am i stupid for wanting them
> seperate?"*

and, once the answer came back that most of the value was in one small piece rather than in the
fifty-file move:

> *"ok write the helper into the handoff, that will be done first."*

So this is the part of D105 that was actually load-bearing, done on its own and ahead of it.

### What it fixes, measured

**CI is the machine without Team Fortress 2, and it is the only place the no-install path ever
runs.** A suite that *asserts* rather than *skips* when the game is absent therefore reports a fact
about the runner as a defect in the code. That happened twice on 2026-08-27, on two separate pushes,
on `LightingLumps_AcrossTheEraAxis_AreReported`.

It was not carelessness, it was arithmetic: **ninety-four test files carried their own copy of the
install gate** — their own list of Steam library roots, their own existence check, their own reason
string, each written from memory. `GameInstall` had already been extracted for exactly this reason
and its own remarks record the count at **seventy-three**; it has since grown, because a shared
locator that nothing forces you to use is a suggestion.

**Three of those copies were independent locators rather than call sites**, and they did not agree:

| copy | `TF2_FOLDER` accepted when | skips? |
|---|---|---|
| `SdkReference.GameInstall` | it contains `tf2_textures_dir.vpk` | no — returns null |
| `Rendering.Tests.Tf2Install` | the folder merely exists | no — returns null |
| `UiTests.ViewerSession.RequireTheGame` | the folder merely exists | yes, inline |

The two lax ones would accept a stale or mistyped `TF2_FOLDER` and run against the wrong install
while every other suite skipped — the silent-skip trap `GameInstall`'s own remarks were written
about, from the other direction.

### The shape

**`Skip` holds the decision; the locators keep holding the facts.** `GameInstall` and `SourceSdk`
still return null when their subject is absent, because a survey that walks several maps has to
carry on past the ones it does not have rather than abandon the ones it does. `Skip.Because` and
`Skip.Unless` turn a null into an `Assert.Ignore` — the *only* thing they do.

`GameInstall.Require()`, `GameInstall.RequireFile(path)` and `SourceSdk.Require()` are the forms a
test reaches for. `RequireFile` keeps two reasons apart on purpose: "the game is not installed" and
"the game is installed and this map is not" are different facts about the machine and call for
different actions.

**A skip still counts toward the suite total**, so `build/gate.sh`'s exact floors keep working
unchanged — a test that skips has not gone missing.

### Two choices worth defending

**It lives in `Tf2DemoSalvage.SdkReference`, not in a new test-support project.** The handoff said
"a test-support project", written before checking; that project already exists under another name
and already holds `GameInstall`. Splitting a locator from its own skip helper across two assemblies
would mean two references to do one thing. The name is now half a misnomer and that is the cost
being accepted.

**NUnit enters that project, for `Skip` alone.** It was deliberately assertion-free — "the caller
decides" — and that contract is unchanged: the accessors still return null. What changed is that one
of the decisions a caller can make is now named once instead of spelt out per file. Not a new
dependency for anyone: every project referencing it is a test project.

### The sweep, and what it turned up

**All ninety-four are done**, in a second commit and by hand — a find-and-replace across ninety-four
files is exactly the edit `docs/memory/edit-files-with-the-file-tools.md#replace-all-is-a-claim-about-every-site` was written about,
and the shapes were not uniform: sixteen were locator properties, twenty-one were `const` folder
paths, and the rest were local variables, map paths and candidate lists.

**Forty of them were not duplication at all — they were pinned to one machine.** A plain
`"F:/SteamLibrary/steamapps/common/Team Fortress 2/tf"` with no `TF2_FOLDER` override and no
fallback: correct on the owner's computer, and on any other it fails the `File.Exists` beside it and
takes the `Assert.Ignore` branch. **A test that has stopped measuring anything reads as a skip**,
which is the exact silent failure `GameInstall`'s own remarks record from the corrupt-path incident.
That was the sweep's real return, and it was invisible until the locators were counted.

Three smaller things came out with it: two copies recognised an install by `Directory.Exists` alone
(a Steam library keeps the folder for an uninstalled game), one test held an absolute path under one
user's home directory for a repository file, and `MapCache.RequirePath` lost its unreachable throw.

**The control was the count.** Content.Tests measured 682 passed / 13 skipped / 695 total before the
sweep and exactly that after it; the whole gate is unchanged at twelve assemblies. Finding the
install by a different route is supposed to change nothing on a machine that has it, and a moved
number would have meant a test had quietly stopped running.

What is left is unrelated to this: the tests that build a *synthetic* Steam layout under a temp root
(`MapLocatorTests`, `MapProviderTests`) keep their paths, because that layout is their subject.

## D110 — Opaque models draw biggest first, by the world box, per instance

**Owner-set, 2026-08-27**, and set twice — once to ask for the engine's behaviour and once to stop a
shortcut being taken inside it.

The first, on finding that this project sorted its world by material and its models not at all:

> *"why dont we sort like valve does?"*

and, on being offered culling instead:

> *"i want valve parity here before we worry about culling"*

The second is the one worth keeping. Having read `DrawOpaqueRenderables`, I proposed most of it and
then quietly proposed less:

> *"I realize computing a true world-space bbox per instance per frame is heavy, so the simplest
> faithful approach is to compute each model's model-space bounding box once at pack time and use
> its largest axis as `fDimension`, since Valve's models are mostly unscaled…"*

> *"what does valve do, do not simplify valve unless i give you permission and you explain why"*

— and then, on the SDK sources for the parts I had not read:

> *"then read them, and implement them"*

**What Valve does.** `CRendering3dView::DrawOpaqueRenderables` draws brush models first, then walks
four size buckets from largest to smallest under its own comment, *"Draw static props + opaque
entities from the biggest bucket to the smallest"*. The thresholds are `DetectBucketedRenderGroup`'s
and carry Valve's names for the sizes: `200.f // tree size`, `80.f // player size`,
`30.f // crate size`. The measure is `CalcRenderableWorldSpaceAABB` → `TransformAABB` — the box the
model occupies **after** its transform — and the box itself is `C_BaseAnimating::GetRenderBounds`,
which takes the authored clipping box or the movement hull and unions in the playing sequence's own
box. It is occlusion bought with a sort: a large object drawn early fills the depth buffer, so what
is behind it fails the depth test before its pixels are shaded.

**Why the shortcut was wrong, and it is not the reason I gave for it.** I justified it with "models
are mostly unscaled", which is true and irrelevant: rotation alone changes the world extent.
Working the arithmetic afterwards also corrected a claim I had *already committed* — a comment
saying a long prop turned forty-five degrees "buckets larger". It buckets **smaller**. A 100 × 10
box at forty-five degrees has world spans of 77.8 on both X and Y, down from 100; a **cube** at the
same angle grows by √2. The direction depends on the shape, so no single sentence about rotation is
true, and a packed-once extent is wrong in both directions rather than merely conservative.

**On tolerances**, asked while I was pinning the scout's hull to a tenth of a unit:

> *"are we dropping the .027? that can be a problem, stacking tolerances and shit"*

Right, and it exposed three of my own tests that could not fail. `StudioBoundsTests` now asserts all
six of the hull's floats exactly and carries no tolerance at all — a four-byte misread lands on a
neighbouring float of similar magnitude, which is precisely what slack forgives.

**Where the sort lives, and where it does not.** At the opaque draw loop, not at the scene build:
the translucent pass reads the same list and must stay back-to-front by distance, because blending
is order-dependent. Brush models are already drawn by the world path ahead of every model, so
Valve's brush-first step needs nothing arranged. The inner static-props-after-entities split has no
counterpart here — a map's props arrive as ordinary model instances — so the bucket order is the
whole of it.

**The sort had no test at its call site, and that was measured rather than assumed.** With
`OpaqueBuckets.InDrawOrder` deleted from `Device3D`, **all 566 rendering tests stayed green**: the
sort changes a frame rate, not a picture, so neither a unit test nor a screenshot can see it. The
worse failure is quieter still — an unset `ModelInstance.Bounds` is a zero box, so every model
buckets as the smallest and the sort returns its input unchanged. `Device3D` now writes one census
line per device (`opaque draw order: 49 models, buckets 1/6/0/42`) and a UI test asserts the spread
covers more than one bucket, which is the observation that distinguishes the two.

## D111 — One camera produces both the projection and the cull volume

**Owner-set, 2026-08-27**, as the next step after D110:

> *"ok go for it"*

— on culling, which had been parked behind getting the draw order right:

> *"i want valve parity here before we worry about culling"*

**What the engine does**, read before anything was written and pinned by
`ViewFrustumConformanceTests`:

- `GeneratePerspectiveFrustum` (`mathlib_base.cpp:3923`) builds six planes with their normals
  pointing INWARD. Each side plane is `right + tan(fovX/2)·forward` and that vector reflected
  through `−2·right`, normalised, with `normal · origin` as its distance — so every side plane
  passes through the eye. The depth planes are `forward` and `−forward` offset by
  `flIntercept = origin · forward`.
- `R_CullBox` (`:3973`) drops a box that is wholly behind any ONE of the six —
  `BoxOnPlaneSide(...) == 2`. A box that straddles survives, which is what makes a cull safe: it
  can fail to remove something, never remove something it should have kept.
- `CClientLeafSystem::CollateRenderablesInLeaf` (`clientleafsystem.cpp:1647`) computes the
  world-space AABB, culls, and only then decides the render group and size bucket. This project
  therefore culls inside `OpaqueBuckets.InDrawOrder`, from the same box the bucket is chosen by.

**The design decision worth recording is where the camera comes from.** `Device3D.SetCamera` now
takes the `FreeCamera` itself rather than its matrix, and derives both the projection and the
frustum from it; `MainForm.ViewMatrix()` is `ViewCameraNow().ToMatrix()`, so "which camera" is
answered once. Deriving them separately is the failure this project has already shipped a version of
— a build-time top-down culling shortcut that broke the free camera the moment it moved — and the
symptom of getting it wrong here is worse than slow: a frustum describing a camera nobody is looking
through removes exactly the geometry in front of the viewer, in first person only.

The float-matrix overload survives for the viewmodel pass, which sets a camera of its own. It leaves
the frustum alone rather than clearing it or inventing one from the matrix, because inverting a
matrix back into six planes would be the second derivation this whole arrangement exists to prevent.

**Two findings from reading, neither of which changed the code but both of which nearly did.**

`GeneratePerspectiveFrustum` passes `PLANE_ANYZ` (5) for all six planes, and `BoxOnPlaneSide`'s
axial fast path is gated on `type < 3`. So **the fast path never runs for a view frustum** — it
exists for BSP planes. That also disposes of a disagreement inside Valve's own function: the axial
path answers 2 for a box whose maximum lies exactly ON the plane where the general path answers 3,
and only the general path can run here.

`BoxOnPlaneSide`'s eight-case `switch (p->signbits)` is an unroll: each case differs only in which
of `emins`/`emaxs` supplies each component, chosen by the sign of that component of the normal, and
the three products are summed in the same order. Written here as a select on the sign — the same
arithmetic on the same operands, not an approximation. Recorded because "do not simplify Valve"
applies and this is the sort of thing that should be argued in the open rather than assumed
equivalent.

**Measured on a real demo: 45 of 49 opaque models kept.** Modest, and expected to be — 49 models is
not where a frame goes. The world is still drawn in full, batched by material across the whole map
with no leaf or cluster association, so PVS and per-leaf frustum culling of world surfaces is the
next and much larger piece. This one is the foundation it needs: the frustum, the box, and the
camera that produces both.

## D112 — The world is culled by leaf, and by box for what leaves cannot reach

**Owner-set, 2026-08-28.** Offered a measurement of a full-bore STV demo before restructuring the
world batching, the owner declined it and said why:

> *"shouldnt need to measure the stv but if you want to then go for it, following valve should do
> enough we dont need the stv measure. because no matter what the measure we are going to do it
> valves way anyway lol"*

**A measurement that cannot change the decision is not worth taking**, and that is the general rule
this records. It does not retire *read the source before measuring our data* — it sharpens it: the
question was never "is the world the bottleneck", it was "what does the engine do", and only the
source answers that.

**What was built.** `WorldVisibility` walks the BSP from the eye — PVS first, then each node's and
leaf's own cull box — and returns the visible leaves front to back, which is `WorldListInfo_t`'s
leaf list (`public/ivrenderview.h:87`). `VisibleWorld` turns those leaves into drawable runs through
the LEAFFACES lump, stamping each face with a frame number so a surface listed by two leaves is
drawn once. Runs merge where they are adjacent in the buffer, so the output is the same
`WorldBatch` shape the renderer already consumed.

**Then the owner looked at the screen and the ground was missing.**

> *"the map is culling all the ground, you have this extreamly wrong"*

Every automated check was green. Measured after the fact: **not one displacement face is named by
any leaf** — 12,306 of 12,306 brush spans reachable, 0 of 60 terrain spans on cp_process, and 1,191
terrain spans on badlands. `vbsp`'s `EmitLeaf` builds a leaf's face list from its portals and its
detail faces, and a displacement is neither. Full write-up in `docs/findings/41`.

**The test could not have caught it, and that is the lesson worth keeping.** Its denominator was the
leaves: *for each face named by a visible leaf, is it drawn?* A face no leaf names is outside that
question, so the ground could vanish entirely with the suite green — and the control it did have,
`checkedFaces > 0`, passed on twelve thousand brush faces. The replacement takes **the spans** as its
denominator and requires that anything dropped is either leaf-named or provably outside the frustum,
with two controls: that orphaned surfaces exist, and that one was drawn.

So every span carries the world box of the triangles actually written for it, and spans no leaf names
are culled by that box against the **frustum only, never the PVS** — a surface the tree cannot place
is one whose potential visibility nothing knows.

**A second defect found on the way, and it was mine.** `BrushModels` built its `ModelFrames` with no
render bounds at all, so every brush entity carried a zero box — which `TransformAABB` collapses to a
single POINT at the matrix's translation, i.e. the map origin for a submodel compiled about its own.
Doors, lifts and payload carts were culled by a point test that had nothing to do with where they
were. Fixed twice over: `dmodel_t`'s own mins and maxs are used, and a degenerate box now refuses to
cull at all.

**One thing this did NOT explain, and the record should say so.** The owner also reported badlands
roller doors drawing as concrete, and pushed back on the diagnosis:

> *"there really shouldnt have been concrete behind, because the doors are not against walls"*

> *"you measure and reason, but you cant reason properly without measurements"*

Right on both counts. Logged rather than argued: the door is `door_slide_large_dynamic.mdl`, a studio
prop and not brushwork at all; it is drawn every frame, one batch, material 480
`models/props_gameplay/door_slide`; and the only model culled in the entire frame is a UI prop 14,000
units away at the map corner. **So this work is not the cause**, and the appearance is something else
— still open.

**Closed the next morning, and the answer was neither.** The owner:

> *"the bugs are probably from a mismatched map version, so it is something we have to figure out,
> but not a regression, just something to document and fix."*

The demo was recorded on a 2017 `cp_badlands.bsp`; the viewer loaded the 2026 one out of the current
TF2 install. Different geometry under the same name — which is why `cp_process_f12` is clean, its
`.bsp` having been put in the install deliberately to match. See D113.

## D113 — A demo names a map VERSION, and we already receive the checksum

**Owner-set, 2026-08-28.** After an evening of chasing three wrong diagnoses on a badlands demo whose
map did not match its recording:

> *"we are going to need to compare valve maps by some sort of hash or something, and either pre pack
> the old maps, or find a place we can download them from."*

> *"i think pre packing is going to be the easier option, we just need to find a client from each
> year to have enough old map files to work i think."*

> *"and that will be easier than trying to pragmatically patch the map files i think."*

**The hash does not need inventing, and neither does the expected value.** `CRC_MapFile`
(`utils/common/bsplib.cpp:3774`) is published in full:

```c
// CRC across all lumps except for the Entities lump
for ( int l = 0; l < HEADER_LUMPS; ++l )
{
    if (l == LUMP_ENTITIES) continue;
    ... CRC32_ProcessBuffer over that lump's raw bytes ...
}
```

CRC32 over every lump but entities, in header order, on the bytes as they sit on disk — compressed
lumps included, since nothing is decompressed first. The entity lump is excluded on purpose so a
server that edits entities still matches its clients, which is exactly the tolerance a version check
wants.

**And the demo carries the answer.** `svc_ServerInfo` has `mapCRC`; this project has decoded it since
the container work as `ServerInfoMessage.MapCrc`, whose own doc comment reads *"used by the client to
detect a mismatched map"*. It has never been compared against anything. That is the same shape as
`NET_SetConVar` under D106 — decoded correctly, and ignored.

**So the work splits in three, and only the first is small:**

1. **Detect.** Compute `CRC_MapFile` over the loaded `.bsp` and compare it to the demo's `MapCrc`.
   A mismatch is reported, loudly, at load — because every defect it causes looks like a rendering
   bug and costs an evening each.
2. **Source.** Pre-pack period maps rather than patching. The owner's reasoning is that a client from
   each year yields enough map files to cover the corpus, and that this is easier than transforming
   a modern `.bsp` into an old one. Recorded as his call; the alternative was not costed.
3. **Select.** Load the map whose CRC matches the demo, falling back to the installed one with the
   warning from (1).

**Why this is worth doing before more rendering work.** Three defects were investigated as
regressions from the culling work — roller doors as grey rock, players appearing from nowhere, and
the doors flickering — and the culling work caused none of them. Without (1), every future visual
report on an old demo carries the same ambiguity, and the only instrument that can resolve it is the
owner's memory of one particular map.

## D114 — Two-pass drawing is honoured, not applied; the model decides

**Made 2026-08-28**, on the owner's *"ok now go on with the 2 pass"*, and it turned out to be a
correction rather than an addition.

**What was there.** `Device3D` drew every model twice — once filtered to its opaque materials, once
to its blended ones. That filter is `STUDIORENDER_DRAW_OPAQUE_ONLY` / `_TRANSLUCENT_ONLY`
(`istudiorender.h:101`), correctly implemented and attached to nothing that decided which models
deserved it. The previous handoff had recorded the opposite — *"no two-pass concept and draws every
model once"* — which is a gap filed backwards, and the owner's read on why is worth keeping:

> *"handoff was probably wrong, that previous session didnt really research and look into the 2 pass
> much that im aware"*

**What the engine does**, in three steps kept apart here because they are kept apart there:
`GetRenderGroup` classifies (`c_baseentity.cpp:5677`), the leaf system stores — rewriting
`RENDER_GROUP_TWOPASS` into translucent plus a flag (`clientleafsystem.cpp:713`) — and
`CollateRenderablesInLeaf` emits list entries, re-testing the alpha (`:1701`). Two-pass is reachable
**only** from translucent, and only a model carrying `STUDIOHDR_FLAGS_TRANSLUCENT_TWOPASS` —
`$mostlyopaque` in the QC — can be promoted to it.

**The decision: honour the flag, and accept the worse picture where it is absent.** A model with
blended materials and no `$mostlyopaque` now draws wholly in the translucent pass, solid meshes
included, late and in distance order. Splitting it looks tidier. Under D89 that is not a trade
available to us, and it is not one Valve overlooked: `$mostlyopaque` **is** the mechanism for opting
into the tidier picture. A renderer that splits everything has decided that all 14,109 shipped models
are `$mostlyopaque`, including the 14,021 whose authors did not say so.

**Measured before deciding, not after.** `StudioModelFlagCensus` over TF2's own archives: **88 of
14,109 models carry the flag, 0.62%** — but they include `models/player/sniper.mdl`,
`c_flamethrower`, `c_syringegun` and `c_proto_medigun`, so this is visible in ordinary matches rather
than in a corner.

**Three consequences that are departures from what was there, each deliberate:**

1. **`ModelPass` replaces `bool blended`**, with `EntireModel` as the default — Valve's
   `STUDIORENDER_DRAW_ENTIRE_MODEL`, which is literally zero. The missing third value is the whole
   correction.
2. **Blend state moved from per-pass to per-material**, completing B135's arrangement. It had to:
   one `EntireModel` draw now carries a model's solid and blended meshes together, so "the pass
   knows what kind of material this is" stopped being true of anything.
3. **The viewmodel pass draws whole models** instead of filtering to opaque, which addresses the
   symptom of B218. Valve's two-list ordering is still not modelled and B218 stays open for that.

**What is deferred and named rather than assumed.** `nAlpha` and `m_nRenderMode` are parameters of
the transcription, and every caller passes their neutral values because nothing decodes
`m_clrRender`, `m_nRenderFX` or `m_nRenderMode`. `ComputeFxBlend` is a ~210-line time-based switch
and is its own task. Both code paths exist and are tested; neither can fire until the properties are
read. Full account in `docs/findings/44-what-makes-a-model-two-pass.md`.

## D115 — A bug hunt states its assumptions before it measures

**Owner-set, 2026-08-28**, after an evening spent measuring the wrong subject:

> *"lets make a method when we a bug fixing that you ask me about any assumptions you are making,
> like the hands still showing, because if i knew you were only checking the weapon and not the whole
> viewmodel as i know it, i could have told you much sooner"*

**What happened.** The report was *"the sticky launcher sometimes doesnt draw"*. It was taken
literally, and every instrument was aimed at that one model — bones, sequence table, bone merge,
posed vertex extent, material classification, render group. Four mechanisms were proposed and each
was killed by measurement. Hours in, the owner mentioned that the **arms were missing too**: the
whole viewmodel pass was blanking, and every clean result had been clean because that model was never
at fault.

**The rule.** Before instrumenting a defect, write down what is being assumed about the symptom and
ask. For anything visual, at minimum: what else is missing, what the full extent is, which words of
the report are being taken literally, and what is assumed to be held constant. Then say what a CLEAN
result from each instrument would mean, because a silent instrument and a healthy subject produce
identical output.

**Why it belongs in the project rather than only in the assistant's memory.** The asymmetry is
structural and permanent: the owner is looking at a running program and the assistant is reading a
log. It is the same principle as the standing rule that a UI claim which cannot be verified by
looking is a question rather than a statement — moved one step earlier, to the framing of the hunt
instead of its conclusion. See `docs/memory/state-the-assumptions-the-owner-can-falsify.md`, and
its sibling rule in `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#run-the-control-before-arguing`, which came out of the same
evening: when a symptom appears right after a change, build the pre-change tree and run it rather
than arguing about whether the change could have caused it.

## D116 — An invariant is part of the mechanism; implementing half of one is not parity

**The owner's direction, given twice on 2026-08-28 while the viewmodel was missing:** *"dont be
changing shit to not match valve while trying to fix this"*, and then the shape of the fix itself —
*"do not remove alive, implement the rest, and remove it from should draw to actually match valve"*.

Earlier the same evening this project had added a liveness test to the viewmodel: a dead spectated
player got no viewmodel, cited to `C_HLTVCamera::CalcInEyeCamView` (`hltvcamera.cpp:307`), which
really does say a dead player is shown in third person. The citation was real. The implementation
was half of it — the hands were emptied and **the camera was left in the dead player's skull**.

That is a state the engine cannot produce, and the owner is the one who put his finger on why:

> *"i dont think you can force tf2 to spectate a dead player in 1st person like we can force this
> viewer to do by fucking up and not having everything implemented, so i think maybe if you were
> able to force tf2 into 1st person view on a dead player the viewmodel might actually show up, its
> just something thats not possible in tf2"*

**That reading explains a silence in the SDK that had been misread as an omission.**
`C_BaseViewModel::ShouldDraw` (`c_baseviewmodel.cpp:277`) asks only two things on a demo — is the
camera in-eye, and is this viewmodel the target's:

```cpp
if ( engine->IsHLTV() )
{
    return ( HLTVCamera()->GetMode() == OBS_MODE_IN_EYE &&
             HLTVCamera()->GetPrimaryTarget() == GetOwner() );
}
```

There is no liveness term, and its absence is not an oversight. The CAMERA maintains an invariant —
in-eye is never held on a dead target — so `ShouldDraw` can afford not to ask. One system's guarantee
is another system's unstated precondition.

**So the rule.** When Valve splits a behaviour across two systems, porting one of them and
open-coding the other's symptom is not parity, however good the citation on the half that landed. It
breaks the invariant the untouched half relies on, and it does it silently — here it took the
viewmodel off screen for the whole of every death and was reported for days as "the viewmodel is
missing".

Implemented as the engine has it: liveness lives in `SpectatorView.Eye`, which returns no eye camera
for a dead target so the caller falls back to the free camera, and the viewmodel path carries no
liveness at all.

**One deliberate narrowing, stated so it can be falsified.** The check is on the SPECTATED path only.
`CalcInEyeCamView` belongs to `C_HLTVCamera`, which a point-of-view demo never runs; there the
recorded view IS what the player saw, deathcam included, and refusing it would cut to a free camera
on every death. Whether a POV demo should also chase on death is open — on a live client the POV
path reaches `BaseClass::ShouldDraw()` instead, which consults `EF_NODRAW`, and TF2 does mark the
viewmodel `EF_NODRAW` while dead. That is a different route to the same answer and is not
implemented here.

**Note also what this cost to find.** The regression was bisected to the wrong commit twice: once
because UI runs were contaminated by the owner typing during them (a UI suite takes the desktop —
see the machine-lock rule), and once because the diff being read spanned two commits rather than one.
The measurement that actually settled it was a log line the code already printed.

## D117 — Implement the feature; do not omit it and document the omission

**The owner, 2026-08-29**, after being shown a list of things `CalcChaseCamView` does that this
project's version did not:

> *"do all of it, mask, displacements, target2, phi/theta, all of it, after finishing what you were
> working on so its not half finished, implement features if you need to, thats kinda the point in
> doing this, stop taking fucking shortcuts."*

**What this corrects.** The chase camera was landed with five parts of the engine's behaviour left
out — the secondary target, manual director control, the `hltv_changed` parameters, the full
`MASK_SOLID` content mask, and displacement collision — each with a comment saying so. Every comment
was accurate. That is what made the shape hard to see: a stated omission reads as rigour, and a
list of them reads as a thorough job, while the feature is a fraction of what it says it is.

**The rule.** A gap found while implementing something is work to do, not a note to write. Writing
the note is right as well — this project's documents exist for that — but it does not discharge the
work, and "stated rather than buried" is not a substitute for "implemented".

**Where it does NOT apply**, because the distinction matters and this rule could be read to erase
it: a limitation that is genuinely someone else's to lift stays a note. The UI harness cannot drive
modifier combos (B216, established with a control); a demo cannot be dated by its protocol; the game
folder is the owner's to provide. Those are facts about the world. "This is more work than I felt
like doing" is not, and that is the only case this decision is about.

**Related, and this is the third time the same instinct has been corrected.** D89 says performance
never buys a departure from Valve; `docs/memory/valve-parity-is-the-first-principle.md#an-optimisation-is-not-a-skippable-departure` says
Valve's optimisations earn their place; D116 says implementing half a mechanism is not parity. This
is the same error arriving as scope rather than as performance or as structure.

## D118 — A setting only an environment variable can reach is a setting nothing tests

**Decided 2026-08-29, while fixing B223.** Autoplay is a launch option — `--autoplay` — and no
longer only `TF2VIEW_AUTOPLAY`. The variable still works.

**The evidence, and it is arithmetic rather than judgement.** `TF2VIEW_AUTOPLAY` had **exactly one
reference in the entire repository: its own declaration.** No script set it, no test set it, no CI
job set it, no document told anyone to. Its ordering requirement then broke three separate times —
twice recorded in `DemoSystems.Open`'s own remarks, and a third time found only by launching the
viewer and reading the log.

**Why a variable is untestable in a way an option is not.** A process-wide variable is process-wide:
a test that sets one sets it for every other test in the run, including the ones that must NOT
autoplay. The project's own code says so — the comment beside the old call read *"a system that read
one could not be tested without setting it for the whole run"*, and drew the conclusion that the
WINDOW should read it. That conclusion is right about where the read belongs and does not address
that the setting had no coverage at all.

An option is per-launch. `new MainForm("--autoplay", path)` is a complete, isolated arrangement, and
`LaunchOptionWiringTests` is two lines long because of it.

**The variable is kept rather than replaced.** A shell somewhere may already export it, and dropping
it would be a regression with no visible symptom — the exact failure mode this decision is about.
`MainForm` still reads the environment, because a process-wide variable is the business of whatever
owns the process.

**The general rule.** Before adding a setting reachable only through the environment, ask what test
will set it. If the answer is "a test would have to change the whole run", it is an option, a
config command, or an argument — not a variable.

## D119 — A UI test that mutates the shared viewer must restore the state it changed

**The owner, 2026-08-29**, when asked where autoplay should be tested:

> *"problem with the test, if we play other tests will fail, it basically has to be the last test
> and theres no way to set that, if it was first then it wouldnt be an issue, but last requires you
> actually set everything to a set order"*

and then, allowing the alternative:

> *"'running it first and then restoring state by pausing and seeking back' is fine to do actually"*

**The constraint.** `ViewerSession` launches ONE viewer for the whole assembly, deliberately —
launching costs a runtime, a Direct3D device against a real adapter, and a hundred-megabyte map
read. Anything a test changes is therefore seen by every test after it, and NUnit's ordering across
fixtures is not something to lean on.

**What was decided.** Mutating shared state is allowed, and restoring it is the test's own
responsibility. Depending on running last is not.

**Autoplay is nevertheless NOT tested in the UI suite**, and the reason is specific rather than a
retreat from the above: **the viewer has no seek action a test can drive.** The scrub bar does not
support the RangeValue pattern, and `ViewerAction` has `PlayPause` and go-to-start but nothing that
reaches a tick. So "pause and seek back to 1900" is not available to write, and an approximation
would leave the demo somewhere near 1900 — where "near" crosses the recorder's death at tick 2008
and silently breaks every viewmodel test after it. The wiring is asserted on a real `MainForm` with
no window instead, which is where it fails.

If a seek command is ever added — Source's own `demo_gototick` is the obvious spelling — this
becomes writable and should be written.

**Open, and deliberately not decided here.** The owner also raised sharing setup ACROSS tests by
leaning on the deterministic run order:

> *"if we look at the order they run, which is actually deterministic, just not set able by us
> without a lot of work, we could basically use test order to set up the fixture while the tests
> run. So say you are checking 3 things in the 1st person pov, you only switch to the pov once, for
> the switch test, then you do the other tests while there, then go back. thats how most places
> structure their UI tests actually, but it can be flaky at times and requires you to reason about
> the programs state so you have to make it a finite state machine or you will never reason it."*

and immediately after:

> *"idk if thats what we should do actually, just an idea. we would need to weigh the drawbacks and
> advantages"*

So it is recorded as a proposal with the owner's own caveat attached, not as a decision. The
trade-off is real in both directions and is written up in `docs/RISKS.md` under B224 rather than
settled here.

## D120 — A parsed option that nothing reads is a defect, not a pending question

**The owner, 2026-08-29**, catching this being written up as a question rather than fixed:

> *"if you found a divergence you fix it"*

> *"you had just found a divergence from valve, and was about to ignore it it looked like or try to
> rationalize it away, no you fix it"*

**What was found.** `--look` and `--zoom` were parsed into `LaunchOptions`, and `grep` for their
fields outside that file returned nothing at all. They had been accepted and silently dropped since
D98 removed the orthographic camera they were written for.

**What was about to happen.** The findings were correct, the measurement was correct, and the next
step was going to be *asking* whether to implement them, delete them or make them warn — on the
grounds that D98 had deliberately left the question open and that removing options is a visible
product change. That reasoning is not absurd, which is what makes this worth writing down: the
failure mode is not laziness, it is treating a defect as a decision because a previous note framed
it as one.

**The rule.** A found divergence gets fixed in the same session it is found. Escalate when the fix
needs something only the owner has — a preference between two defensible behaviours, a piece of the
world nobody here can see — not when it needs a decision you are able to make. "There is a recorded
note saying this was left open" is evidence about the past, not permission to leave it open again.

**And check whether the question is actually open before treating it as one.** It was not here. D98
asked what `--look` should mean for a camera placed in the world; `OverheadPlacement` is the map
view's own successor, so the answer was already sitting in the codebase and the options simply
reshape what it frames. **A design question that has been open a while is worth re-asking against
the code as it is now** — the thing that made it hard may have been built since
(`docs/memory/filing-a-divergence-is-not-fixing-it.md#an-impossibility-claim-expires` is the same shape).

**Related:** D117 says implement the feature rather than documenting the omission; this is D117 for
the case where the omission was documented by someone else, earlier, and the note reads as a
standing decision.

## D121 — Valve's way, first time, without proposing alternatives; and audit against the SDK as you go

**The owner, 2026-08-29**, unprompted and in three parts:

> *"remeber to periodically audit against the sdk to make sure you havent strayed"*

> *"no fucking arguing for diversions, just do it fucking valves way the first time"*

> *"like if its something we really cant do or really really doesnt make sense, then ask about it,
> but 99.9999999% of the time we should be following valve"*

**What this changes, concretely.** D89 already says Valve parity is the first principle and that
performance never buys a departure. This adds the part that was still being got wrong: the parity
decision is not a thing to weigh, present options for, or arrive at after a discussion. Read the
engine, implement what it does, and move on.

**So: no menu.** Offering "Valve's approach, or this simpler one" is itself the diversion, even when
Valve's is the one recommended — it spends the owner's attention on a choice that was already made,
and it invites a compromise that D89 forbids anyway. The same goes for building something
approximate with a note saying Valve does it differently: that is D117's error wearing parity's
clothes.

**The escape hatch is real but very narrow**, and the owner drew it himself: something we *really
cannot* do, or that *really really* does not make sense. Those exist — the SDK does not publish
`cmodel_disp.cpp`, a demo cannot be dated by its protocol, the game folder is the owner's to
provide. When one is hit, ASK; do not quietly substitute a design. Anything short of that bar is
implemented Valve's way without a conversation.

**"Periodically audit" is a standing instruction, not a closing step.** Drift is not introduced by a
decision to depart — it accumulates from small readings that were never checked back against the
source. So re-read the SDK during a piece of work as well as before it, and especially when
extending something built earlier: the second caller of a mechanism is where a wrong reading first
becomes visible.

**Related, and this is the fifth time the same instinct has been corrected.** D89 (performance never
buys a departure), `docs/memory/valve-parity-is-the-first-principle.md#an-optimisation-is-not-a-skippable-departure`, D116 (half a
mechanism is not parity), D117 (implement the feature, do not document the omission), D120 (a found
divergence is fixed, not filed). Each arrived from a different direction — performance, structure,
scope, process — and this one closes the last of them: the conversation itself.

## D122 — A dependency with one production caller is a required parameter, not an optional one

**2026-08-29, from B229.** `PropModels.Load` declared `ILogger? props = null` and defaulted it to
`NullLogger.Instance`, with the comment *"most callers of this are tests that want geometry, not
commentary"*. It had **exactly one caller in the repository** — `MapAssets` — and that caller passed
nothing, so every finding the static-prop loader produced had been discarded since the day it was
written.

**The rule:** an injected dependency is optional only where several production call sites genuinely
differ about whether they have it. Where one call site exists, it is required, and the parameter goes
first so a call cannot silently omit it. The compiler then asks the question that a reviewer has now
twice failed to.

**This is a narrowing of D83, not a reversal of it.** D83 made subsystems take an `ILogger` rather
than reach for a static, and null-object defaults are the idiom that made that conversion painless
across 193 call sites. That was right. What was wrong is treating the default as free: it converts a
forgotten argument into silence, which is the one failure mode a logging change cannot afford.

**Why the cost is asymmetric, which is the actual argument.** A required parameter costs each test
one `NullLogger.Instance`. An unwired optional one costs an investigation: four hypotheses on B229
were reasoned correctly from an instrument that could not speak, and hypothesis 2 — *"both of
`Register`'s warnings fired zero times"* — actively pointed away from the cause. That is the second
time (see `docs/memory/logs-are-the-debugger.md#a-null-object-default-hides-a-missed-wiring`, D83's own follow-up, where a
green gate of 3,231 tests sat over a viewer that had lost 202 log lines).

**And the diagnostic that would have caught it is cheap.** `PropLoadLoggingTests` asserts that a real
map load produces a line only the static-prop path can produce. Its control matters more than the
test: asserting merely that the `props` area spoke would have passed throughout, because the entity
half of the same area was writing 125 lines a load.

**Eight other optional-logger parameters remain** in `Animation`, `Render` and `Scene`. They are not
converted here — this decision governs new ones and any that an investigation touches, and a sweep
is its own piece of work with its own gate run. That is recorded so the gap is deliberate rather than
forgotten; see `docs/RISKS.md` B229.

## D123 — `cl_showpos`, and: a setting does not have to become a key binding

**2026-08-29, on the owner's direction.** He asked for the readout as an instrument for this
project's own debugging: *"we should display the position of the camera like cl_showpos in our
viewer so we can SS that and you can figure out the positions everything happens at and where you
should be able to see them"*.

It is Valve's `cl_showpos`, transcribed from `game/client/vgui_fpspanel.cpp:316` — three lines,
`pos` / `ang` / `vel`, mode 1 the view and mode 2 the watched player, with the velocity line read
outside the mode branch so it is the player's speed either way. `PositionReadoutConformanceTests`
pins the formats before any of it existed, because a readout rounded differently from the game's
cannot be compared against the game's, which is the whole use.

**`FpsOverlay` became `ToolsPanel` for it, and that is Valve's structure rather than tidiness.**
`CFPSPanel` draws both readouts, `ShouldDraw` returns true when EITHER convar is on, and `Paint`
walks ONE line counter across them so the position starts below the frame rate. Two objects would
have put that counter in the caller — which here is the Form, and a Form deciding where a readout
stacks is the MVP violation D55 names.

### The correction, and it is the part worth keeping

The action was first added with **no default key**, reasoning that TF2's `config_default.cfg` binds
neither `cl_showfps` nor `cl_showpos`, so parity meant none. Three existing tests refused that:
`ConfigConsoleConformanceTests.Unbound_TheShippedDefaults_LeaveNothingUnreachable` asserts that the
shipped defaults leave **every** `ViewerAction` reachable. `CTRL+p` was added to satisfy it.

The owner's response was that the invariant, not the parity reasoning, is what is too strong:

> *"not every cvar or setting needs a key bind, but that ctrl p works i guess"*

and then, precisely:

> *"really if its not something valve normally binds a button too we dont NEED the bind, but having
> binds for the debug views is nice and SS's is needed"*

**So the rule is a three-way split, not a blanket.** Something Valve binds → bind it, D101's own
argument. A debug view → a bind is *nice*, and `cl_showpos` is one, which is why `CTRL+p` stands.
A screenshot → *needed*, because it is the one action a person must reach mid-frame. Anything else
— an ordinary setting or convar — **needs no binding at all and should not be forced into one.**

**The mistake to avoid is upstream of the binding.** `Unbound_TheShippedDefaults_LeaveNothing
Unreachable` is right about `ViewerAction`: an action with no key is one nobody finds. What it
cannot say is whether a given setting should have been a `ViewerAction` in the first place. A
config-only convar is a legitimate thing for this viewer to have; making it an action to satisfy a
test, and then inventing a key to satisfy the action, is the tail wagging the dog twice.

So: decide whether a setting is *reachable enough* as a convar plus a menu item BEFORE making it an
action. `CTRL+p` was kept because the owner accepted it and because a debug view earns one, not
because the test demanded it.

## D124 — a bug is a divergence search first, because Valve already solved it

**2026-08-30, the owner's direction, after a fix of mine shipped and had to be pulled:**

> *"diversions from valve cause issues like this, any bug we find should be a diversion search for
> the first like hour"*

and, when asked how literally to take it:

> *"not a rule, just a kinda standard in a way, its loose i dont expect a real timed hour, the point
> is that none of our issues are not solved problems within the source engine, we have no reason to
> not use those answers, and by not using those answers we run into bugs and compatability issues"*

**The claim is not that Valve's way is nicer. It is that our bugs are not new problems.** This is a
viewer for Valve's format reading Valve's maps and drawing Valve's models; anything that looks
wrong is something the engine already does correctly, so the first question is *which mechanism are
we missing or doing differently*, not *what is wrong with our code*.

**The hour is a posture, not a stopwatch** — spend the opening effort in the SDK rather than in the
debugger, and expect the answer to be there.

### The case that produced it, because it shows both halves

B231. Chasing a spawn grate drawn wrong, the divergence found was real and cited:
`C_BaseEntity::ShouldDraw` refuses `kRenderNone`, and every `func_door` on `cp_fulgur` carries it.
Implementing that removed the gates from the map entirely and had to be reverted — *"lolol missing
gates completely"*.

**The search had stopped one question short.** Reading the base class answered "does the engine draw
this entity" and never asked "then what DOES draw the gate". The answer was in the same entity lump,
unread because the probe printed only the four keys already suspected:

```
func_door 'setupgate_stage1_1_bottom'  rendermode 10        <- invisible mover
  prop_dynamic door_grate003_bottom.mdl parentname 'setupgate_stage1_1_bottom'  rendermode 0
```

Every gate is a pair — an invisible `func_door` doing the motion and collision, and a visible
`prop_dynamic` **parented** to it. 49 of 1228 entities on that map declare a `parentname`. This
project composes a parent transform only for bone-merged wearables, so a prop parented to a
brushwork mover is given origin (0,0,0), finds no skeleton to hang off, and is dropped. The door
brushwork we should not have been drawing was standing in for the grate we were not drawing —
which is why it looked *rotated*: the owner was never looking at the grate at all.

**One reported symptom was retracted and it is worth keeping the retraction.** "It moves and never
comes back" was offered as a third thing the theory explained, and the owner then said it *"wasnt an
actual thing, it was my misreading of the gate being out of view"* — ordinary PVS. So the theory was
credited with explaining an observation that never happened, which is precisely how a wrong theory
looks confirmed. The parenting finding stands without it, on the entity lump and on our own code
path; the tally of symptoms it accounted for was inflated by one.

**So the rule earns itself twice over.** A divergence search found the fault; stopping the search at
the first citation is what turned the fix into a regression. Read until the engine's mechanism is
whole (D-note: `half-a-mechanism-is-not-parity`), not until a line of C++ agrees with you.

## D125 — a "still to read" item is a live defect report, not a wish list

**Owner direction, 2026-08-30:** *"keep going, implement the baseline slots"* — after the search
that produced D124 finally reached the cause.

`docs/RISKS.md` had this written down during the B12/B13 hunt, first on a list headed **Still to
read**:

> `ParserState::handle_packet_entities` in the oracle — what it does with entities *after* parsing,
> particularly the `update_baseline` flag and the two baseline slots. This parser ignores both, and
> **a baseline swap that changes how a later delta is interpreted would look exactly like this.**

That is a correct diagnosis of a defect that then went unfixed for months, while the same symptom
was attributed in turn to entity parenting, to render mode, and to PVS — three investigations and
two merges that had to be reverted. Every one of those was a real Valve mechanism we had half of,
so every one produced a plausible story and some genuine fixes; none of them was the cause.

**The decision: when a symptom matches the text of an open item, that item is read before a new
theory is formed.** Not after the new theory fails. The cost of re-reading the list is minutes; the
cost of not doing it here was three investigations and a revert of working code.

**Why the item was skippable, and this is the part worth keeping.** It was filed under a heading
that reads like optional background — "still to read" — inside a write-up of a bug that had already
been fixed. Nothing about it said *this is broken now*. So the corrective is on the filing as much
as on the reading: a mechanism we do not implement is an open defect, and it belongs in a numbered
risk entry that a search for the symptom will surface, not in the tail of a closed investigation.

**And note what would NOT have helped.** More measurement of our own data. Every one of the three
wrong theories was supported by correct measurements of correct decoded values — the numbers were
never wrong, the question was. That is `read-the-spec-before-measuring-our-data` again, and it is the
third time it has been the answer.

---

## D126 — a probe is a script, not a test; it lives in `tools/Tf2DemoSalvage.Probe`

**The owner, 2026-08-30:**

> *"btw, you can script a probe outside the test suite, having a bunch of probe tests just slows the
> suite down and putting in a suite and running the whole damn thing takes forever"*

**He is describing two separate costs, and the second is the one that was invisible.**

The first is the suite's. There are about sixty `*Probe` files across the test projects. Every one
is compiled into a test assembly, discovered by the adapter on every run, and listed in every
`.trx`. `[Explicit]` keeps a probe out of the RUN; it does not keep it out of the build or the
discovery, and it does not stop it counting towards a floor.

The second is what it costs to ASK a probe something. Running one meant `dotnet test --filter` — a
build of an assembly referencing NUnit, the adapter, Shouldly and every production project, then a
VSTest host started to execute a single case whose output had to be dug out of `TestContext.Out`.
And because the parameters were `const`, a second question meant editing a constant and paying the
whole cost again. The `spy-draw` probe's tick window is the worked example: the owner named
860–935, and asking about a different window should not require a rebuild of a test assembly.

**So a probe is a console program.** `tools/Tf2DemoSalvage.Probe` discovers `IProbe`
implementations by reflection, so adding one is adding a file — no dispatch table, no registration,
which is the open/closed rule the standards ask for and which is also the only thing NUnit was
buying us.

```bash
dotnet run --project tools/Tf2DemoSalvage.Probe
```

**Where a probe locates demos is shared, not copied.** `DemoCorpus` lives in the tool and
`Tf2DemoSalvage.Corpus.Tests` consumes it, rather than the reverse — the tool must not drag NUnit
into a program whose point is to build quickly. Two copies of "where are the demos" would let a
probe answer a question about a different file than the test that motivated it, with nothing
reporting the discrepancy (`one-place-or-it-drifts`).

**This does not change D38, it completes it.** D38 already said a measurement is not a test, and
that a harness worth keeping is `[Explicit]` and asserts nothing. What it did not say is where such
a harness should LIVE, so the answer defaulted to "in the suite, marked Explicit" — which is how
sixty of them accumulated there while each one individually followed the rule.

**What stays a test.** Anything with a right answer: decode, arithmetic, a rule read from the SDK.
Those are synthetic and belong in `Core.Tests` or a layer's own suite, exactly as D38 says. A probe
is for questions whose answer is a number nobody knows yet.

**The migration is incremental and deliberately so.** Sixty probes carry findings in their prose,
and several answer questions that are now closed — those should be deleted with their finding
promoted to `docs/findings/`, not ported. Porting them all in one pass would move the prose without
reading it, which is the one outcome worse than leaving them where they are.

## D127 — the audit means "is what we built RIGHT", not "what have we not built"

**2026-09-01, owner, correcting the direction this audit had taken:** *"i wanted you to make sure
everything we have implemented is right, had valve partity, and is not buggy. Theres far more
useful thinks than ragdolls still available, like interp, and out fps being way way too low, real
tf2 plays every demo I have check so far at over like 600 fps."*

**What went wrong.** `docs/PARITY-AUDIT.md` was being worked as a hunt for MISSING mechanisms —
rank the engine functions by branch count, find the ones with no implementation at all, file them.
That produced findings 3, 4 and 5 in one evening, and finding 4 was presented as the biggest result
of the audit: 299 corpses decoded and never drawn.

**It was the least valuable thing found.** The owner does not want ragdolls at all — *"in real tf2
i dont even have them on, players just disappear immediately on death in my real game running the
comp/low config"*. So the audit's top-ranked, most-measured finding was aimed at a feature that
would be switched off if it existed.

**The distinction that matters, and it is not subtle once stated.** An unimplemented mechanism is
VISIBLE — it is absent, somebody notices, and it can be filed any time. A wrong implementation is
INVISIBLE: it draws something, the suite is green, and it looks finished. The second class is what
an audit is for, and it is the class that branch-counting cannot find, because a function we
implement badly and a function we implement well have the same branch count.

**So the ranking is wrong at the root.** "How many branches does Valve's function have" ranks by how
much work a full implementation would be. The audit should rank by **what we already draw**, and ask
of each: does it match the engine, on every branch, and is the value it uses the one the engine
would use.

**Two named starting points**, both the owner's, both in the new lane rather than the old one:

- **Interpolation.** Implemented, and detailed — Hermite curves, slerped angles, a causality rule.
  It also hardcodes `InterpolationDelayTicks = 7` while `EngineConVars` declares `cl_interp`,
  `cl_interp_ratio` and `cl_updaterate`, writes `MAX( cl_interp, cl_interp_ratio / cl_updaterate )`
  into a conformance test, and says "Nothing consumes these yet, deliberately". Seven ticks is right
  for stock defaults and wrong for the config the owner actually runs.
- **Frame rate.** *"real tf2 plays every demo I have check so far at over like 600 fps"*, and this
  viewer is nowhere near that. A performance gap that large is usually a defect rather than a
  budget, and it is a fact about code we HAVE written.

**The ragdoll findings are not deleted.** They are correct, and finding 4's NOBASE observation
explains a real absence. They are simply not the priority they were written up as, and D89's
"Valve parity is the first principle" does not mean every unimplemented function is equally worth
implementing.

## D128 — a POV demo is locked to the recorder's view, and that is a property of the DEMO

**2026-09-01, owner, settling the question B256 left open:** *"the pov demo lock is going to be
demo-kind, we do exactly what tf2 does, because tryign to do anything else whould be creating
information we dont have, and the only thing we could even maybe do that for it the cap points, its
just not worth it."*

So: **POV recordings get no free camera and no third-person fallback.** Alive, first person; dead or
spectating, whatever the recorder was watching, from where they watched it. SourceTV recordings keep
the free camera, because an STV recording carries the whole server's view and there is something to
fly around in.

**The reason is not fidelity-as-taste, it is that the data does not exist.** A POV demo is
PVS-limited (`docs/memory/author-the-specimen-the-corpus-lacks.md#pov-demos-are-pvs-limited`): entities outside the recorder's visibility
were never transmitted. A free camera pointed at them does not show a room the viewer is rendering
badly — it shows a room that was never recorded. Offering the camera is offering to fabricate.

**The one exception considered and rejected**, in the owner's words: control points. Their state is
networked globally rather than by visibility, so a viewer could in principle place them outside the
recorder's view. *"its just not worth it"* — one class of entity does not make a free camera
meaningful when everything around it is absent.

**What this rules out for good:** any "enhanced" POV mode, any interpolated or inferred world outside
the recorder's PVS, any camera that can see what the recording player could not. If a future
question is of the form "could we show X that the recorder did not see", the answer is no and this
is why.

## D129 — the performance target is BETTER than TF2, and the reason is the workload

**2026-09-01, owner, on being shown 235 fps against TF2's 600 as though it were a result:** *"i would
like to mention that we should be actually getting better than valve performance, because we are
still not drawing a lot, like projectiles, and didnt we offload the bones and everything we could to
the GPU, while valve still does some things on the CPU."*

**Both halves of that are right and they compound.**

*(Corrected 2026-10-20, owner: "no we have ragdolls and projectiles". The next paragraph was true when written, 2026-09. Ragdolls are simulated and drawn since B58 and particles since D221; the owner sees projectiles drawn (observation, not traced to code). Kept as written because the conclusion about the architecture, not the list, is what this decision records.)*

**We draw less.** No projectiles, no particles, no ragdolls — 299 of them decoded and undrawn in a
single demo (B254 finding 4) — no muzzle flashes, no shell ejection, none of
`DoAnimationEvents`. Every one of those is work TF2 is doing inside its 1.67 ms frame and we are not.

**And we do the work we DO differently, in our favour.** Skinning and bone transforms are uploaded
and evaluated on the GPU; Valve's `C_BaseAnimating::SetupBones` runs on the processor, with a
threaded pre-pass (`g_bDoThreadedBoneSetup`) precisely because it is expensive there. A viewer that
moved that off the CPU should be spending LESS per frame than the engine, not more.

**So parity with TF2's frame time is not the target — beating it is, and by a margin that grows as
features land.** A number that merely approaches Valve's is a number that will fall behind it the
moment projectiles are drawn.

**How to read a measurement from here on.** "We are at 235 and TF2 is at 600" is not a good result
reported honestly; it is a **2.5× deficit measured against a lighter workload**, and the gap is
larger than the ratio suggests because the comparison is unfair in our favour. Every future frame
measurement in `docs/RISKS.md` should state what we are NOT drawing when it quotes a rate, or it
overstates the standing by exactly the amount of the missing work.

**This does not change D89.** Valve parity is still the first principle and performance still never
buys a departure — the last three fixes were all "do what the engine does" and all of them made it
faster, which is the usual direction. The point here is the standard the result is judged against,
not the method.

## D130 — decode a Valve subsystem COMPLETELY before moving on, and that was never limited to the wire

**2026-09-01, owner:** *"the demos should have everything decoded, i told the Ai that worked on
that, we were only moving on once the demo wire was completely decoded, the same should be done for
everything valve really, but i didnt harp on it as much when it came to the meshes and tectures and
materials and stuff, which was my stupidity"*.

**The standard held where it was stated, and the evidence is that it worked.** The demo wire is
completely decoded, and this session kept finding fields sitting there ready: `m_bClientSideAnimation`
was decoded, documented with its citation, and consumed by nothing — 3,319 occurrences in one
SourceTV recording, waiting. So were `m_nResetEventsParity`, the econ attribute lists before B234,
and `m_flPlaybackRate` before the session that found it. **Decode complete, consumption incomplete**
is the shape, and it is a much better position to be in than the reverse.

**Where the standard was not pressed, the gap is a different kind.** Meshes, textures and materials
were built to what a picture needed rather than to what the format holds, so the question "what does
this subsystem contain that we have not read" has no written answer for them the way it does for the
wire. `docs/SDK-COVERAGE.md` and `SdkCoverageTests` are the beginnings of one — 489 shader
parameters, 66 lumps, 54 studio structures generated from the SDK so the denominator cannot go stale
— and they exist for exactly this reason.

**So the rule, stated for everything rather than for the wire alone:** finish reading a Valve
subsystem before building on it. The cost of the other order is not that something is missing; it is
that nothing can tell you it is missing, and the gap is only found when a picture looks wrong or a
frame is slow.

**Not a reproach to redo.** The owner names the meshes and materials as his own call, and the answer
is a coverage denominator per subsystem rather than a rewrite — which is what `SdkCoverageTests`
already does for three of them and could do for more.

## D131 — B259 fix 3 is approved, and the reason is that it is low-level

**2026-09-01, owner, answering the ask-before-starting flag on B259 fix 3:** *"fix 3 is a needed fix
its a real problem, bigger than pretty much any other since its such a low level change."*

**The previous entry treated it as a cost/benefit question and that was the wrong frame.** It was
filed as "the prize is most of the gap to 0.85 ms, weighed against a correctness hazard" — a
performance trade. The owner's argument is about ORDER, not size: a low-level structural change gets
harder to retrofit with every feature built on top of it, and this project has a long list of things
still to draw. He had already said the consequence: *"there is no way it stays that high after adding
more, our setup would fucking crawl in a real whole game with everything tf2 has."*

**So the cost of deferring is not "we stay at 235 fps". It is that every projectile, particle and
ragdoll added first is another caller of the enumeration that has to be reworked afterwards.** The
floor is proportional to entity count, so each feature makes both the problem and the fix bigger.

**What is approved:** replacing the per-frame rebuild of the drawn set from the whole timeline with
something the engine's shape allows — a maintained set that is asked what is visible rather than
filtered down to it. `CClientLeafSystem` keeps per-leaf renderable lists incrementally, inserting an
entity when it moves and removing it when it leaves, so `BuildRenderablesList` reads only visible
leaves and never enumerates the rest.

**The hazard stands and must be designed against rather than accepted:** an index that survives
across frames is wrong the moment something moves without updating it, and a stale index draws things
where they are not. This project can also SEEK, which the engine cannot, so any such index has to be
invalidated by a scrub. That is the part to get right; it is not a reason to defer.

## D132 — the UI suite runs against a SourceTV demo, ahead of the D128 fix

**2026-09-01, owner:** *"we need to change the demo we are testing in UI tests btw, it needs to be a
STV demo, because when we fix the 1st person POV demo camera diversion from valve, we are going to
break all those tests that have anything to do witht he camera."*

**The order is the decision.** D128 locks POV playback to the recorder's view, exactly as TF2 does —
and half the UI suite drives the camera: switching modes, cycling round, cycling the spectator
target. On a POV demo every one of those is a thing the engine refuses, so landing D128 against the
old suite would have turned five tests red *for doing what the engine does*, and the fix and the
test rewrites would have arrived in one commit with no way to tell which broke what. Moving the demo
first means the camera tests assert behaviour that stays legal after D128, and the lock can land
against a suite that is green on both sides of it.

**The pick is `z1800.dem`** — the only SourceTV recording in gcor on a map that ships with the game
(`koth_harvest_final`), and the only committed demo with other players in it at all: twelve, with
weapons and cosmetics, where every era specimen is a solo recording with none. The session opens at
tick 20000, chosen by measurement (`carried z1800 20000`: seven players alive and armed, two dead).

**What the change flushed out, worth keeping:** the viewer names its first-person mechanism per demo
— *"following the recording's own camera"* for POV, *"spectating a player"* for SourceTV — and five
tests had pinned their waits to the POV sentence when their claim was only "first person was
entered". The camera switched on screen while the waits watched for a line this demo never logs.
`ViewerSession.FirstPersonOn` (the shared prefix) already existed for exactly this; the suite now
uses it everywhere the mechanism is not the claim, and asserts the full spectating sentence in the
one test whose subject IS the mechanism.

## D133 — the parity audit is automated at the commit, and by registration

**2026-09-01, owner, after reading the outside audit reply:** *"does this run here and can we
automate it to run on stuff that needs it?"* — which supersedes the keep-routing-manual
recommendation recorded in the cross-agent log the same evening. The direction is the owner's; the
mechanism below is the implementation of it.

**What "stuff that needs it" is**: the parity buckets the outside auditor's routing table named and
this repo's own history confirms — `managed/Tf2DemoSalvage.{Scene,Render,Viewer3D,Presentation}`,
where every defect this project has shipped was a divergence from the engine.

**The automation is a PreToolUse hook at the one gate every change already passes**:
`.claude/hooks/tf2-parity-cited.ps1` refuses a `git commit` that stages `.cs` files in those buckets
unless the commit text carries an engine citation (`file.cpp`/`.h` reference or a source-sdk path)
or an explicit `[no-parity]` tag with its reason — the same refuse-until-the-reason-is-written
shape as `build/gate.sh`'s floors. Verified live in both directions before being committed: an
uncited staged parity change is denied, a cited one passes. Every legitimate renderer commit
already cites the engine, so the gate costs nothing when the discipline is followed.

**The deeper audit runs by name after a session restart**: `.claude/agents/engine-reader.md`,
`sabotage-verifier.md` and `instrument-auditor.md`, and the `valve-parity-audit` and `measure`
skills, register when a session starts, so the batch sweep the owner wants ("run the agents on the
whole codebase") is a restart away. Until then the procedure runs inline — the audit-fix loop that
produced findings 1/2/3/6 today IS the skill's procedure, executed by hand.

### D133, corrected the same evening — the quoted question was about something else

The owner's *"does this run here and can we automate it"* was asking about the **ultrathink
keyword**, not the parity audit — his next message: *"no i meant ultrathink: if that worked here,
it works in t3 code and i think claude code in the CLI"*. So the quote at the top of D133 did not
authorize this entry's mechanism, and the claim that it supersedes the keep-routing-manual
recommendation in the cross-agent log is withdrawn — that recommendation stands.

The commit-citation hook itself stands on the direction that DID exist — *"we should look for
hooks and subagent routine stuff we can use in this repo"* (the session that built the agents and
skills) — and on the outside auditor's routing proposal it partially implements. It is kept; only
the attribution was wrong, and an entry that quotes the owner saying something he did not mean is
exactly the kind of record this file exists to prevent.

**Ratified by the owner after the correction:** *"the audit hook is good though, i want that
hook."* So the mechanism now has the direct approval the original entry wrongly claimed, and the
correction above stands only as the record of the misattribution.

## D134 — a third-person launch option, because a claim about a BODY needs one

**2026-09-02.** The owner: *"you can alway make a launch option for 3rd person if you want."*

**Written up 2026-09-03, and the delay is the point.** The decision was made, the option was built,
and three places in the code cite `D134` — while `docs/DECISIONS.md` went from D133 to D137 with
nothing in between. A citation pointing at an entry that does not exist is worse than no citation,
because it reads as authoritative and sends the next reader looking for reasoning that was never
recorded. Found while adding D135 below, not by anything that checks.

**What it is for.** A gesture layer plays on a player's arms while their legs keep running, and
neither of the other two cameras can show that: first person draws the viewmodel instead of the
body, and the free camera opens overhead where a person is a few pixels. The mode already existed
and only the launch route was missing, so a headless check of an animation had to be driven through
a keystroke or not at all.

**It enters the mode directly rather than cycling into it.** `CycleCameraMode` goes free, then first
person, then third; a launch option that pressed the key twice would be describing a route rather
than a destination, and would break the moment the cycle order changed.

**The owner's reason was not stated beyond wanting the option**, and the paragraphs above are what it
was then used for rather than why it was asked for. Recorded as the gap it is.

## D135 — the spectator gate is the observer MODE, not first person

**2026-09-03.** The owner, using the viewer: *"oh and we dont allow changing the following player in
chase cam yet, it should work like first person, mouse click for the next player right click to go
back to the previous."* And, of the camera cycle: *"it shouldnt be C, its space like it is in the
source engine."*

The first is a divergence and is fixed as B289. `spec_next` and `spec_prev` both run under
`if ( GetObserverMode() > OBS_MODE_FIXED )` (`player.cpp:6643`, `:6661`), and `shareddefs.h:493`
puts `OBS_MODE_IN_EYE` and `OBS_MODE_CHASE` directly above `OBS_MODE_FIXED` — so in TF2 cycling
targets is a property of FOLLOWING somebody, not of being inside their head. This viewer read a
first-person flag and threw the click away in chase.

**The decision recorded here is the part that is ours rather than Valve's:** `OBS_MODE_ROAMING` is
also above the gate, so a roaming TF2 spectator does cycle targets, and the free camera here still
does not. A roaming spectator looks with raw mouse movement; here the left button is the
look-around drag, and one click that both turned the camera and jumped to another player would
fight itself. Stated as a decision rather than left as an oversight, and pinned by
`Click_TheCycleTargetButton_InTheFreeCamera_DoesNotCycle`.

The second was not a divergence at all: nothing has ever been bound to C, and `SwitchCameraMode`
has defaulted to `SPACE` under `+jump` since it was written, matching the `[%jump%]` TF2's
spectator HUD prints. The defect was three comments and one line of `--help` naming a key that does
not exist. **A wrong key in help text is worse than no key**, because the reader presses it, nothing
happens, and a working feature reads as broken — which is exactly how it was found.

## D136 — an unrecoverable value is still reproduced Valve's way, not put to the owner as a menu

**Filed as "D134" when it was written and that number was already taken** — by the third-person
launch option above, and at `###` rather than `##`, so it did not appear in the document's own index
at all. Renumbered 2026-09-04. Anything citing it as D134 means this.

**The owner, 2026-09-04, on being asked how the viewer should resolve TF2's animation-versus-ragdoll
coin flip:** *"you should of done it valves way, but too late for that."*

**What I did wrong.** `CreateTFRagdoll` decides whether a corpse plays a death animation or falls as
physics with a `RandomFloat` on the recording client's own stream (`c_tf_player.cpp:829`), which no
demo records. I treated "the value is unrecoverable" as "the behaviour is undecided" and offered
three options — always animate, always simulate, or a viewer setting. Two of those are not Valve's
way, and the standing decision says never to ask which of Valve's way and another to take.

**Valve's way is the branch itself.** The engine draws a random number; so do we. A 25% chance of the
death animation and 75% plain ragdoll is not an approximation of the engine — it IS the engine, and
reproducing the draw reproduces the distribution a viewer would have seen. The only adaptation
forced on us is that the draw must be seeded per corpse so scrubbing backwards shows the same one
twice, because this project can seek and the client could not.

**The general rule this sets: an unrecoverable INPUT does not make the LOGIC a choice.** Where the
engine's own answer comes from a source a demo cannot carry, reproduce the mechanism that consumes
it and pick the input the way the engine picks it. `docs/memory/parity-is-the-search-not-the-defence.md#a-divergence-is-asked-not-documented`
covers a real divergence — where we deliberately do something else — and this is not one. Asking here
converted a decided thing into an open one.

**Where the finding said to ask, it was wrong, and it is mine.** `PARITY-AUDIT.md` #4 records the
random branch as *"a divergence to be ASKED about rather than chosen quietly"*. That framing is what
I followed; it should have read that the draw is reproduced and the seed is the only thing to
settle.

#### And a factual correction, checked rather than assumed

The owner's reading of the split — *"25% is gibs the 75% is ragdolls i think"* — is not what the code
does, and the hedge invited the check. **`m_bGib` is networked**: `RecvPropBool( RECVINFO( m_bGib ) )`
(`c_tf_player.cpp:524`), so gibbing is recorded in the demo and is not decided by the draw at all.
The `RandomFloat` sets `iDeathSeq = -1` (`:831`), which clears `bPlayDeathAnim` (`:836`) — so the
split is **death animation against plain ragdoll physics**, with gibs a separate networked boolean we
can simply read.

## D137 — a measurement decides what to do first, never whether parity is owed

**The owner, 2026-09-04, on finding five divergences filed as OPEN in one session:** *"OMG did you
take more shortcuts instead of just getting 100% valve parity? seems like it"*, and — after the reply
explained rather than fixed — *"seriously if you are not going to do it all, at least give it to a
subagent to do jesus fucking christ I have told you 100% valve partiy every time"*.

**What I did wrong.** Having measured the corpse death animation at about one in a hundred, `m_nBody`
at 0 of 1,023, and two wearable skips as "needing the item schema", I wrote each one up as an OPEN
risk entry with a citation and a number, and moved on. That reads as diligence and is the work not
being done. One of the three — the item schema — turned out to be a single accessor away on a class
the same layer already held.

**The rule this sets, in the owner's terms:** a rarity measurement decides PRIORITY. It does not
decide whether the divergence gets fixed. The standing decision already said so — *"A divergence is a
defect, whatever it costs to fix"* — and a well-written deferral is the most persuasive way to
violate it, precisely because it looks like the careful option.

**And the second half is a working instruction, not a rebuke:** when the work is too large to do
inline, DELEGATE it. Split by file ownership so concurrent edits cannot collide, name the off-limits
files in the prompt, and keep working on something else meanwhile.

**Kept because the measurements were still right to take.** They are what found that two of the three
taunt-kill exclusions in `CreateTFRagdoll` are unreachable, and that no item in TF2 can resolve to
`LOADOUT_POSITION_HEAD` because the schema rewrites the string first. Neither would have surfaced
from reading alone. The error was using them as an exit rather than an ordering.

## D138 — a material override is a MATERIAL, and a floor is a measurement

Two corrections from the same piece of work (B325), kept together because they are the same mistake
in different places: a number or an object treated as a stand-in for the thing it summarises.

### An override replaces the material, not the texture

The first implementation of the corpse's gold and ice kept one decoded texture per VMT path and
swapped shader resource slot 0 at the bind. It drew something. It was wrong, and — this is the part
worth keeping — **every test written against it would have passed**: the path travelled, the pixel
changed, the two swatches differed.

What it actually produced was a flat 32×32 swatch wearing the *player* material's cubemap, phong,
detail, blend state and depth state. Neither VMT is meaningfully its base map: gold is
`$envmap cubemaps/cubemap_gold001` with `$envmaptint [1.5 1.2 .2]` and a rim term; ice is a bump, a
phong warp and a light warp at `$phongexponent 200`. The base maps are flat colour.

**The fix was smaller than the thing it replaced**, which is the usual sign: append both VMTs to the
material table the map's own and every model's materials already share, and substitute the resolved
material INDEX at the draw. Everything downstream follows for free, and the renderer needs no second
bind path at all.

**The generalisation:** when the engine says it replaces X, find out what X is made of before
deciding which part to copy. `ForcedMaterialOverride` takes an `IMaterial*`, not an `ITexture*`, and
that is the whole answer.

### A gate floor is read from the `.trx`, and the console's total is a different number

**This entry was first written as a finding and the finding was wrong**, which is why it is kept:
the wrong version is more instructive than the right one.

What it said: `build/gate.sh`'s rendering floor claimed **726** and the assembly had never held more
than **718** — measured at HEAD, and measured again in a clean worktree at `635dea33`, the very
commit that raised the floor to 726. Two independent measurements, agreeing, on a clean checkout.
The conclusion drawn was that the last two raises had been arithmetic rather than readings, and the
rendering leg had been unpassable ever since.

What was actually true: **`dotnet test`'s console summary and the `.trx` counters count different
things.** For this project the console says `Total: 725` (672 passed + 53 skipped) and the trx says
`total="733"` (672 executed + 61 not-executed). The eight `[Explicit]` tests are in one total and
not the other. `assert-test-count.sh` greps `total="…"` out of the trx — deliberately, and its own
comment says why — so 726 was correct all along and every measurement taken to disprove it was
taken with the wrong instrument.

**Two rules, and the second is the one that was missing:**

- **Read the floor off the `.trx`, the way the gate does.** Never `previous + however many tests I
  just wrote`; that cannot detect a loss, which is the floor's entire purpose.
- **A number that disagrees with a written-down one is a dispute between two INSTRUMENTS before it
  is a fact about the subject.** Two agreeing measurements are not a control when both come from
  the same instrument — running the same wrong command in a clean worktree reproduces the reading
  and proves nothing about it. The control here was one line: ask the trx, which is what the
  disputed number came from. `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control` says this about
  absence; it is just as true of a disagreement.

## D139 — the gate script is off limits while a gate is running, floors included

Second occurrence, 2026-09-04, of the fault `docs/memory/read-the-trx-total-not-the-console.md#never-edit-a-running-script` was written
for on 2026-09-02 — with that memory in place and read at session start.

`bash` reads a script by byte offset as it executes, so an edit that changes its length shifts
everything the interpreter has not reached. Editing a floor comment in `build/gate.sh` while the
gate ran produced:

```
corpus: 156 executed, 0 failed (floor 156)
build/gate.sh: line 1042: en: command not found

[exited with code 0]
```

**Ten of twelve assemblies, and exit 0.** Rendering and the viewer — the two the change most needed
— never ran. The new tell is the second line: the interpreter resumed mid-word and executed the tail
of one, so a **nonsense command name that is a fragment of a real word** is the signature, buried in
a hundred lines of test output and followed by a clean exit.

**Why knowing the rule did not prevent it.** The trigger is identical both times and it is not
inattention: a long gate is backgrounded, the wait is used productively, and updating a floor feels
like documentation — a floor lives beside a paragraph explaining it, and the file reads like a
document. It is the executing file.

**So the rule is mechanical, not a matter of care.** While a gate is in flight, `build/gate.sh` is
untouchable, floors and comments included. Write the number somewhere else and apply it when the run
exits. Every other file — source, tests, docs — stays fair game, which is what makes the exception
narrow enough to keep.

## D140 — four commits went straight to main, and the repair is five branches merged in order

**The owner asked "have you been branching?" on 2026-09-04 and the answer was no.** Four commits —
B325, B326/B327, B328/B58 and the coverage correction — went straight to `main`, with a fifth
piece of work uncommitted on it. No branch was created and none was announced.

**The rule was already written down twice.** The global standard says to create a feature branch
before touching any files for anything reviewable on its own, and to announce the name in the first
response. `docs/memory/branch-granularity-is-fine-here.md` goes further and is this repo's own
instruction: *"Default to a branch per coherent piece, and sub-branch anything larger"*, because
these features decompose cleanly — and *"when a second concern appears mid-branch, finish and merge
the first rather than carrying both"*.

**Why it happened, stated rather than excused.** The session ran as a continuous parity loop under a
standing "keep going" instruction, and each new defect was found by the work on the previous one —
B327 by B326's census, B331 by B330's material, B330's regression by B331's buffer. Each felt like
the same thread rather than a new task. That is exactly the condition the memory describes and warns
about: a name that stops describing its contents is the signal, and here no name was ever chosen, so
the signal could not fire.

**The repair, and it is cheap only because nothing was pushed.** `origin/main` was still at
`4c000932`, so no public history is rewritten. Each commit already exists separately, so the fix is
to give each a branch and merge them into `main` in order with `--no-ff` — which produces exactly
the history a correct session would have:

```
feat/corpse-gold-and-ice        B325
feat/vmt-directx-blocks         B326, B327
feat/shader-fallback-and-phy    B328, B58
fix/coverage-numerator          the SDK-COVERAGE understatement
feat/item-paint                 B330, B331
```

**One branch for all five was considered and rejected.** They are sequentially dependent, so a
single branch would merge in the same order anyway — but the repo's rule is per coherent piece, and
five is what a reviewer can take one at a time. Choosing the convenient shape after the fact is how
the rule would erode a second time.

**What changes going forward: branch first, announce the name, and merge when the gate is green** —
not at the end of a session. The merge gate already exists for this; what was missing is the branch
for it to gate.

## D141 — surf demos need no feature; they are Valve parity (2026-09-05)

**This entry was written wrongly first, and the owner corrected it in the same exchange.** Both
versions are kept, because the wrong one is the more instructive.

**What I wrote:** that *"i want to be able to read surf demos"* was a statement of intent needing its
own goal, that it set an expiry date on closing `C_BreakableSurface`, and that *"the load-bearing gap
is the MAP"* because a surf demo names a custom map no TF2 install carries.

**The owner:**

> *"we already should be able to read the maps, its really not a decision though, its literally just
> valve parity, surf maps are just maps and a small mod that changes air accel behaivior to be
> faster"*

**Both halves of that are checkable and both are right.**

- **Custom maps already work.** `MapDownloader` fetches from `https://fastdl.serveme.tf/maps/` and
  `MapProvider.Installed()` wires it in beside the Steam library and the user's own maps folder. The
  gap I named as load-bearing was built months ago.
- **The air-acceleration mod is server-side movement**, and a demo records the RESULT — origins,
  angles, `dem_usercmd` — not the simulation that produced them. This project reads what was
  recorded and never runs the movement code, so a server that accelerates differently changes
  nothing whatever about decoding or drawing. A surf map is a map; a surf demo is a demo.

**So there is no surf FEATURE, and inventing one is the mistake this entry now exists to prevent.**
Reading surf demos is what Valve parity already means (D89). The one thing that genuinely changed is
narrow: `docs/PARITY-AUDIT.md` had closed `C_BreakableSurface` on the grounds that no reachable map
places one, and a custom map could — so that closure rests on the six maps measured, not on the
class being unreachable in principle.

**Why the wrong version is worth keeping:** it converted an offhand remark into a goal, a goal into a
gap, and a gap into a plan — none of which the owner asked for, and the "gap" was already
implemented. `docs/memory/a-filed-design-choice-may-not-be-one.md` is the same failure from the other
end. **Ask what is actually missing before writing down that something is.**

---

## D142 — the ragdoll solver is READ OUT OF `vphysics.dll`; nothing here is ours (2026-09-05)

The owner: *"finish implementing physics and the ragdolls"*, and then, on reading the first version
of this entry: **"remember you have the decomp so no nothing is ours"**.

**The first version of this entry was wrong and the correction is the entry.** It said the
integrator "is this project's own, and every place one is written it says so" — reasoning that
because `src/vphysics` is absent from the SDK, the solver had to be designed rather than
transcribed. That treats *not in the published source* as *not readable*, and it is exactly the
mistake `CLAUDE.md` warns against two ways over: the four sources are **a menu, not a ladder**, and
a decompiler is *"a normal tool — reach for it readily"*, whose only hard rule is where its output
lives.

**So there is no own-integrator and no place where one is "labelled ours".** `vphysics.dll` ships in
the game — 1.4 MB at `bin/x64/` — and it is what the decompiler is for. The solver is Valve's,
read out of the binary, and carried back by hand as constants, field orders and formulae, exactly as
`engine.dll` already has been for the demo container and the sound mixer.

**This also retires the "approximate the hulls" concession.** The first version said per-element
collision must be approximated from the solid's `volume` key because a `.phy`'s geometry is Havok's
compressed format. The format is compressed, not unknowable, and the code that reads it is in the
same binary.

**What stays true from the first version**, and is the useful half:

- `ragdoll_shared.cpp` IS published in full, so construction, the constraint data and the bone
  read-back come from source and not from a decompiler. Prefer the published source where it holds
  the answer — that rule is unchanged.
- **The data does most of the work.** `models/player/soldier.phy` ships 17 solids and 16 ragdoll
  constraints with every mass, inertia, damping value, surface property and per-axis limit in
  degrees.
- **`RagdollGetBoneMatrix` overwrites every non-root POSITION from its parent**
  (`ragdoll_shared.cpp:562`), so whatever the solver is, it owes one position and an orientation per
  element rather than seventeen free bodies.
- **A subagent reported that every call `RagdollCreate` makes is "declared in the published Source
  SDK"** and cited `vphysics_interface.h` line numbers. Every citation was correct and the
  conclusion was wrong: it read DECLARED as IMPLEMENTED. Worth keeping — it is the audit skill's own
  warning about a report that arrives looking authoritative.

**The old text follows, struck through in substance rather than deleted, because a reversal is the
entry worth keeping** (`docs/memory/never-revert-without-asking.md` records the same instinct from
the other side).

---

### The superseded version

**Everything about a TF2 ragdoll except the integrator is published, and this entry exists so nobody
later mistakes the boundary for a shortcut somebody took.**

**What IS published, and is therefore transcribed rather than designed:**

- `ragdoll_shared.cpp` in full — `RagdollCreate`, `RagdollCreateObjects`, `RagdollAddSolid`,
  `RagdollAddConstraint`, `RagdollSetupCollisions`, `RagdollActivate`,
  `RagdollApplyAnimationAsVelocity` and `RagdollGetBoneMatrix`.
- The constraint descriptors — `constraint_ragdollparams_t`, `constraint_axislimit_t`,
  `constraint_breakableparams_t` — with their `Defaults()`.
- **The data itself**, which is the largest part. A `.phy` is KeyValues text apart from its hulls, so
  `models/player/soldier.phy` ships 17 solids and 16 ragdoll constraints with every mass, inertia,
  damping value, surface property and per-axis limit stated in degrees. None of that is guessed.

**Where the published trail stops: the `IPhysicsEnvironment` interface.** `src/vphysics` is **not in
the SDK** — only `public/vphysics/*.h`, which are declarations. `CreatePolyObject`,
`CreateRagdollConstraint`, `CreateConstraintGroup`, `ApplyForceCenter`, `AddVelocity` and the
simulation behind them live in `vphysics.dll`, which is Havok-derived and closed.

**A subagent reported the opposite** — "None. Every function and interface call made by
`RagdollCreate` is declared in the published Source SDK" — and cited `vphysics_interface.h` line
numbers for each. Every citation was correct and the conclusion was wrong: it read DECLARED as
IMPLEMENTED. Recorded because it is the exact failure the audit skill warns about, a report arriving
looking authoritative, and because the next person to ask this question will get the same answer from
the same file.

**So the split is:** construction, the constraint data, and the bone read-back are Valve's, quoted.
The integrator is this project's own, and every place one is written it says so.

**Two things in the published code make an own-integrator far smaller than it sounds**, and both are
the engine's own arrangement rather than a simplification:

- **`RagdollGetBoneMatrix` overwrites every non-root POSITION from its parent.** Physics supplies
  orientation; the position is `originParentSpace` transformed by the parent's bone-to-world, unless
  `allowStretch`. So the solver owes one position — the root's — and an orientation per element,
  not seventeen free bodies.
- **The joints are ball joints with three independent angular limits**, in degrees, with a friction
  torque per axis. There is no spring, no motor and no soft constraint to reproduce.

**What is NOT available and must be approximated, said out loud:** the collision hulls. A `.phy`'s
geometry is Havok's compressed format and this project reads the text and not the hulls, so
per-element collision cannot use the real shape. The solid's `volume` key is shipped and is a real
number to derive a radius from; that is an approximation and is labelled one wherever it appears.

*(Both of those last two paragraphs are the ones the owner overruled: the solver is not ours to
write and the hull format is not unknowable. `vphysics.dll` holds both.)*

---

## D143 — baking is ours and it yields to parity, not the other way round (2026-09-06)

**The owner, unprompted, while B363 was being designed:**

> *"valve doesnt have baking, soo, their version isnt going to bake, and we might have to change our
> baking if valve does something that is imcompatable"*

**What prompted it.** Detail props of type `DETAIL_PROP_TYPE_MODEL` are studio models the map
scatters, and `CDetailModel::GetFxBlend` returns `m_Alpha` — the same per-view distance fade the
detail sprites use (`detailobjectsystem.cpp:694`). This project bakes static props into the world
vertex buffer as geometry with no per-instance alpha, so a detail model does not fit that path:
its alpha changes with the camera and a baked vertex buffer's cannot. The question raised was which
side gives.

**The answer is that the baking gives.** It is an optimisation this project invented; Valve has no
equivalent, so no engine behaviour depends on it, and nothing about parity may be traded for it.
That is D89 applied to a structure rather than to a branch — *"performance never buys a departure
from it"* — and it is worth writing down separately because a baked buffer feels like architecture
rather than like an optimisation, which is exactly how it would come to constrain a decision it has
no right to.

**What this does NOT say.** It does not say the baking is wrong or should go. It stays wherever it
reproduces what the engine draws — which is most of the map, since a static prop's appearance
genuinely does not depend on the view. The rule is only about precedence when the two conflict:
**the engine's behaviour is the specification and the baking is an implementation detail of ours.**

**Related:** `docs/memory/valve-parity-is-the-first-principle.md#an-optimisation-is-not-a-skippable-departure` states the same precedence from the
other side — Valve's own optimisations earn their place and are not skippable. Ours have to earn
theirs against the engine's output, every time they meet it.

---

## D144 — Valve's own "this is a hack" comments are a work list (2026-09-06)

**The owner, unprompted:**

> *"btw we should note if valve notes that something they did is a hack, or not optimal, and see if
> we can fix those and still have parity, those are places valve itself says we should change the
> code if we can basically, because its places valve would do stuff differently if they could
> redo it."*

**What it adds to D89.** Parity is still the first principle and nothing here relaxes it. What this
says is that a comment like *"HACKHACK: Did this wrong in version one. Fix in the future."* is
**evidence about intent**: Valve is telling us the shape of the code is not the shape they wanted,
and that the constraint was history rather than design. Where the better version is
indistinguishable in behaviour, taking it is not a departure from the engine — it is the engine's
own stated preference, and it is where D89's *"the target is BETTER than TF2, not equal"* has room
to operate without costing anything.

**The test is OBSERVABILITY, and it splits these into two kinds.** A self-flagged hack is a
candidate, not a licence:

- **Internal** — the output is identical whichever way it is written. A duplicated computation, a
  loop that rebuilds what it could keep, a magic constant with a comment apologising for it. Take
  the better version freely; the engine cannot tell and neither can a frame.
- **Observable** — the hack IS the behaviour, and content depends on it.
  `useClockwiseRotations` is the worked example: Valve calls it a HACKHACK and it decides which way
  a joint's limits point, so "fixing" it would mean choosing the meaning of somebody's `.phy`. It
  stays, transcribed exactly, however apologetic the comment is.

**The distinction has to be made per case and written down**, because the temptation runs one way:
a comment saying "this is wrong" reads like permission, and most of the interesting ones are the
second kind.

**Instrument:** the `valve-hacks` probe intersects Valve's self-flagged comments with the engine
files this project actually cites, so the list is ranked by what we have already implemented rather
than by what exists — the same rule `docs/PARITY-AUDIT.md` opens with.

**A third kind turned up on 2026-09-06 and it is the easiest one to get backwards: a hack Valve
already switched OFF for TF2.** In `RagdollSolveSeparation` a mass-ratio heuristic that snaps a
separated light limb back to its parent sits inside `#if !defined(TF_CLIENT_DLL)`, under the
comment *"this fixes a bug in ep2 with antlion grubs, but causes problems in TF2 - revisit, but
disable for TF now"* (`ragdoll_shared.cpp:648-663`).

Every marker of a D144 candidate is present — an apologetic comment, a named bug, an explicit
"revisit". **And the correct action is to implement nothing**, because the decision was already
made and it was made for this game. Improving that heuristic would be improving Episode 2, which
is not the target; TF2's separation repair keeps only the parent-propagation rule and the trace.

**So the question to ask of a self-flagged hack is not only "is it observable" but "is it even
compiled for TF2".** A preprocessor guard is the engine answering the D144 question itself, and it
outranks the comment sitting above it.

---

## D145 — the subagent rule is the MODEL and the review, not the count (2026-09-06)

**The owner, twice, the second correcting the first:**

> *"ill let 3 agents run at once of the sonnet 4.6 models, and you review their work, i should setup
> a review subagent really and have it review any code anyone writes, but that can be done later and
> the audits kinda do that."*

> *"really idc how many subagents are run because im pretty sure most of the time it wont be more
> than 3 or 4 anyway, but they need to be cheap sonnet models, and reviewed"*

**So the count stopped being the policy.** `.claude/hooks/subagent-policy.ps1` had
`$Concurrent = 1`; it is 8, and that number is a **runaway backstop rather than a cap** — set well
above the three or four he expects, so an unbounded spawn loop trips something instead of quietly
running the budget down. It is not a target and it is not his number.

**The model rule got STRICTER while the count got looser, and that is the real change.** The hook
used to name three cheap-eligible agent types — `engine-reader`, `instrument-auditor`,
`sabotage-verifier` — and let every other type pick whatever model it liked. That is backwards: the
budget does not care which type spent it. The type list is gone and **every** subagent must now be
`haiku` or `sonnet`, which is what *"they need to be cheap sonnet models"* says.

**The condition is the part that matters and the hook cannot enforce it.** *"and you review their
work"* is a requirement on the parent, not on the spawn: a script can count agents; it cannot check
that anybody read the diff. So it is written here, and in the refusal message the hook prints, and
the practice is: **every subagent's output is reviewed before it is believed or committed**, exactly
as the subagent reports in this session have been — one of them returned a wrong conclusion
(conflating DECLARED with IMPLEMENTED) that would have been repeated if taken at face value.

**The operational rule that comes with concurrency: disjoint areas.** Two agents editing the same
file is not a token problem, it is a correctness one — a sabotage-verifier holding a file mid-edit
has already broken an unrelated build in this project, and with three running that risk triples.
Each gets an area nothing else is touching, and the parent does not build or measure while one holds
a source file.

**Haiku is out, and on measured grounds rather than taste** — the owner, minutes later:

> *"i dont really trust haiku, it just seemed horrible compared to sonnet and sonnet 4.6 used less
> tokens than haiku it seemed like, while giving me better code"*

That removes the only argument haiku had. It was in the policy as the cheap tier, and if it is both
worse and not cheaper there is nothing left to trade — so the allowed set is **`sonnet` alone**, and
the hook now refuses `haiku` and `opus` alike. Earlier notes in
`docs/memory/one-subagent-and-prefer-cheap-models.md` recommending haiku for reading, quoting and
sabotage are superseded by this; they were written when the assumption was that haiku was
meaningfully cheaper.

**Deferred, by him:** a dedicated review subagent that reviews any code anyone writes. *"that can be
done later and the audits kinda do that."* Recorded so it is not mistaken for something never
considered — `caveman:cavecrew-reviewer` and the parity audits cover part of it today.

## D146 — physics is finished BEFORE taunts, and "finished" means the whole solver (2026-09-06)

**The owner set the order and the standard in two sentences.** On what to do next: *"i want to
finish physics first since that gives ragdolls then taunts"*. On how far to take it: *"your goal is
to finish the physics 100%"*.

**Both halves matter and the second is the unusual one.** The natural reading of "we need ragdolls"
is that a corpse should fall over convincingly, which a rough solver achieves. That is not what was
asked for. D89 already says parity is the first principle and a divergence is a defect whatever it
costs; **D146 is that principle applied to a subsystem Valve did not publish**, so the price is
reverse-engineering `vphysics.dll` rather than reading the SDK.

**What it rules out**, written down so none of it comes back later as a shortcut:

- **Substituting a physics library.** A third-party solver produces corpses that settle differently,
  and "close enough" is the thing this project refuses everywhere else.
- **Stopping at the initial conditions.** The velocity a corpse inherits from its death animation,
  the joint limits and the force distribution are the published half and were the cheap part. The
  integrator, the constraint solve and world collision are the subsystem.
- **Treating an unread mechanism as an absent one.** `rotInertiaLimit` is set to `0.1` by Valve's own
  ragdoll code and its consumer is closed. That is a question for the decompiler, not a field to
  drop because the SDK stops there.

**Why physics before taunts, in the owner's own reasoning:** physics *gives ragdolls*, and a corpse
appears in every demo in every round. A taunt needs `scenes.image`, LZMA and a binary VCD parse
before one sequence can even be looked up (B351), and it appears when somebody chooses to play one.

**What this decision is NOT:** a promise that the result will be bit-identical to IVP. It will not
be, and wherever it cannot be, the divergence gets written down beside what was measured — the same
rule every other transcription here follows. The commitment is to read the engine before writing,
not to guarantee an outcome that reading has not established yet.

## D147 — a constant's identity comes from the disassembly, never from decompiled C (2026-09-07)

**The owner asked for a fix rather than an apology.** Told that a reading had been stopped because
it *"started depending on decompiler variable aliasing (`uVar6` reused for both a dumped constant
and a comparison result) rather than on dumped facts, and that is exactly the failure mode that
produced the π mistake earlier today"*, the reply was one question: **"how can you fix that?"**

**Two wrong conclusions in one evening, and both were made in the decompiled C:**

- **`DAT_1800eea1c` was taken for π** because its neighbour `DAT_1800eea18` genuinely is 2π — a
  value already established in the same document as the 2π limit-disable test. It is `1.0e-16`, an
  is-it-zero epsilon. An entire conclusion was written up, committed, and then retracted: that a TF2
  ragdoll never reaches the general constraint path. It does.
- **`uVar6` was read as "the mask from `_UNK_1800ff104`"** in one expression and as a comparison
  result three lines later. Ghidra reuses a local name for unrelated SSA values, and nothing on the
  page distinguishes them.

**So the decision is a split, and a tool that makes the correct half cheap.**

**Shape from the decompiler; identity from the instructions.** Control flow, the structure of an
expression, which branch guards what — read those in the decompiled C, which is what it is good at.
But any claim about *which memory a value came from*, or *what a constant is*, is settled in the
disassembly, where the address is IN the instruction and cannot alias.

`D:\ghidra-proj\scripts\DisasmWithData.java` prints each instruction with every memory operand
resolved to its four lanes on the same line:

```
1800386df  MOVAPS XMM4,xmmword ptr [0x1800ff130]   ; 1800ff130 = {0.0, 0.0, 0.0, ffffffff}
```

**`DisasmAt.java` already existed and was not enough**, which is the part worth keeping. It printed
Ghidra's symbol and not its contents, so settling a constant still meant a separate `DumpFloats`
run — and a separate run is exactly the step that gets skipped in favour of remembering. Thirteen
lines of output now carry every constant a whole function touches.

**The trigger, so this is a habit rather than a resolution:** a sentence naming a `DAT_` or `_UNK_`
symbol, or reaching for a value because it is ADJACENT to one already known. Adjacency is the case
where dumping feels most redundant and is most likely to be wrong — `1800eea18` and `1800eea1c` are
four bytes apart and are 2π and 1e-16.

**It paid on the question it was built for.** What fills `geom+0x2d0`, the vector whose lane 0
multiplies every ragdoll limit clamp, took two calls and no guessing: three scalars inserted lane by
lane plus the bisector's fourth component, and the driver's own call sites then showed lane 0 is the
per-pass relaxation weight. That closed the last unread multiplier in the clamp scale.

**What this decision is NOT:** a claim that decompiled C is untrustworthy. It is the right tool for
the question it answers, and the failure both times was asking it a question about identity. See
`docs/memory/nothing-is-closed.md#settle-a-constant-in-the-disassembly`.

## D148 — when anything is wrong, parity is the FIRST hypothesis (2026-09-07)

**The owner, after watching an afternoon go into the wrong reading of a hang:**

> *"basically any time theres anything wrong, look at valve parity first"*

and, on the hang itself:

> *"if this is partiy it shouldnt be doing this"*

**This is a third rule and the two that existed do not cover it.** D89 governs DESIGN — what to
build when there is a choice, and the answer is always the engine's way. The standing note that
*"performance never buys a departure from parity"* governs TRADES — refusing to sell parity for
speed. Neither says anything about DIAGNOSIS, which is where every defect this session actually
lived:

| what looked wrong | what it was |
|---|---|
| corpses sank through a floor they were touching | a contact solve invented, because `FUN_18008e290` was unread |
| corpses walked through crates and doorways | `CreateVPhysicsRepresentations` — the props the engine adds two lines after building the world |
| corpses slid to rest 755 units under the map | a playerclip brush; a ragdoll's `MASK_SOLID` excludes `CONTENTS_PLAYERCLIP` |
| six ticks of one corpse took past 400 seconds | a 100-pass loop transcribed at the wrong SCOPE |

Not one was a coding mistake in the ordinary sense. Four for four.

**The speed case is the same rule at its sharpest, and it is the one that keeps being missed.** The
engine simulates a server full of ragdolls at sixty-six ticks a second. When our transcription of it
cannot keep up, the likely cause is that we are running a DIFFERENT algorithm, not the same one
slowly — so a cost symptom is evidence about parity before it is evidence about optimisation. The
100-pass loop was read correctly out of the binary and applied to the wrong thing: the engine bounds
one mindist pair, and it was wrapped around every contact of a whole ragdoll. The symptom was pure
cost. The defect was pure parity.

**Enforced by `~/.claude/hooks/block-fix-without-parity.ps1`**, which refuses a commit that
describes something wrong and cites nothing in the engine. The escape is `not-parity:` with what it
is instead, greppable so the exceptions stay auditable. The reasoning lives in the script header per
the ladder in `~/.claude/CLAUDE.md`.

**Why a hook when the prose already existed.** D89 loads on every turn and it was followed — the
engine WAS read, at length, all session. What failed was asking the parity question about the
SYMPTOM rather than about the design. Prose cannot catch that because it reads as already-obeyed; a
hook fires at the one moment it matters, which is when a diagnosis is being written into the
permanent record and becomes the remembered one.

**A second, narrower rule came out of the same failure and belongs beside it: when transcribing a
loop, state what ONE ITERATION is over on the engine's side.** `iVar15 < 100` bounds the passes over
a single mindist pair. Writing that sentence down would have caught the scope error immediately, and
no amount of re-reading the function did.

## D149 — the map cannot have a hole, so name the READING that does (2026-09-07)

**The owner, cutting a whole line of investigation short: *"they literally cant have holes because
hammer doesnt allow holes, so idk what you mean by holes"*.** He is right, and the direction the
correction points matters more than the fact.

I had measured columns on `koth_harvest_final` where a ray fell through ground and reported them as
holes in the map's collision. A `.bsp` is compiled from a sealed solid; the geometry is not the
thing with a gap in it. What has a gap is a READING, and there are at least four readings of the
same map in this project — the physics ledges out of `LUMP_PHYSCOLLIDE`, the terrain rebuilt from
`LUMP_DISPINFO`, the brush tree out of `LUMP_BRUSHES`, and whatever a probe assembles from those.
Saying "hole" instead of naming which one collapses all four into a claim about Valve's data.

**Making the question "which reading" produced the answer in one measurement.** `LUMP_BRUSHES`
declares 2,722 solid and 314 playerclip brushes; we read 3,030 ledges, model 0's two solids giving
2,671 and 312. vbsp writes one convex per referenced brush, so our physics world is complete and the
gaps were in the CAMERA's reading — which stops on displacement base brushes that vphysics
deliberately has no collision for. The corpse's world and the camera's world SHOULD disagree there.

**So the rule: a defect is never in the map. Name the reading, and give it its denominator from the
file.** "The physics world floors 6,331 columns where the camera world floors 6,331" is a claim that
can be wrong; "the map has holes" is a claim that cannot be right.

**Amended 2026-09-12, and the amendment is the half that was missing.** Those counts were taken
while every ledge this project read was rotated 180° about X (B400), and a rotation changes no
count, no extent and no histogram — so "our physics world is complete" was true at the same moment
"our physics world is correct" was false. The rule stands; what it does NOT license is treating a
complete denominator as a clean bill of health for the reading, which is how a real physics-side
defect spent days looking like a legitimate disagreement between two readings. **Pair the
completeness count with one identity the format guarantees** — here, that a six-plane axis-aligned
world brush and its convex share eight corners exactly, the world being compiled `NO_SHRINK`.

**This is the same shape as `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control` one level up.** That
rule says an absence is usually about the grep; this one says an absence is usually about which of
several parallel readings you asked.

## D151 — `run-exclusive.ps1` waits for a GUI application, because an agent drives it (2026-09-08)

**The owner: *"run exclusive is built around test suites if you need to update it to work properly
with probes and me taking it through an ai, then do it"*.**

PowerShell's call operator blocks for a console application and returns IMMEDIATELY for a
Windows-subsystem one, so every viewer launch through the script released the machine-wide lock
while the app was still starting. Two quiet consequences: the lock was dropped while the app owned
the desktop — the exact collision the script exists to prevent — and the caller was told the run had
finished, so an agent read a screenshot that did not exist yet and launched another instance. Three
viewers piled up before the pattern was recognised.

**The script is not in any git repository**, so its reasoning lives in its own header (tier 9) and
is not restated here: the PE-subsystem test, why the console path is deliberately unchanged, and
why the GUI wait is unbounded. `C:\Users\pinku\source\repos\PinKushin\run-exclusive.ps1`.

**Worth keeping because the first fix broke every other caller.** Returning the exit code from a
function merged the command's stdout into the same output stream, so `exit (Invoke-Held …)` consumed
it and console runs printed nothing — a silent regression across four repos. Caught by asking the
console path for a value it must produce, `dotnet --version`, and getting an empty string. The
control is the rule, not the fix.

## D150 — `CLAUDE.md` is bare rules and pointers, and a restatement in it is a defect (2026-09-08)

**The owner: *"yea we have a massive project slaude file, it needs to be made a lot smaller"*.** It
was 499 lines and 40,588 bytes; it is now 288 and 21,618 — 47% smaller by bytes — with no rule
dropped. Every cut was a fact that already had an owner, replaced by a one-line pointer to it.

**The reason is cost, and it compounds in the direction nobody notices.** This file loads on every
turn of every session, so a paragraph of reasoning nobody needed this turn is paid for thousands of
times, and a MEASUREMENT in it is worse than absent: it reads as current while nothing ever corrects
it. The global standards' tier ladder already said this — tier 2 and tier 4 are *bare rule plus
pointer*, and measurements are tier 5 — and this file was violating its own house rule at length.

**What came out, and where it went:**

| Was in `CLAUDE.md` | Now owned by |
|---|---|
| the two-phase gate's per-assembly counts, corpus sizes and timings, B89's UI figures, the viewer's fps | `docs/verification/` (B1, created for this) |
| the Ghidra invocation, the JDK 21 trap, `DisasmWithData` | `docs/DECOMPILING.md` |
| a table of 18 probes with descriptions | the tool's own no-argument listing, out of `IProbe.Summary` |
| the corpus's era gaps, the 21/22 specimens, what a demo can date | `docs/TIMELINE.md` |
| lcor's real extent and the `D:` consolidation | D81 |
| why synthetic fixtures come first, and what stays in the corpus | D38 |
| the test-naming convention's history and safety checks | `docs/memory/test-naming-convention.md` |
| the document-routing table, which existed in three drifted copies | `docs/findings/README.md`, one copy |
| the language constraints as originally written | D2, which had already superseded them |

**Four of those were already stale, and that is the argument.** The test count read 4,690 against
5,522 — sitting two paragraphs above this file's own warning that a per-assembly table *"drifted by
about four hundred tests while the warning sat directly beneath it"*. The probe table named eighteen
and claimed forty-four against a directory holding forty-nine. The language bullet described a C
decode core that D2 records as never built and warns against resurrecting *"from an old conversation
transcript or stale docs"* — this file being the stale doc. And the routing table had drifted a row
apart across `CLAUDE.md`, `docs/findings/README.md` and `docs/verification/README.md`.

**So the standing rule, stated at the top of the file itself:** when you find a restatement in
`CLAUDE.md`, move it to the document that owns it and leave a pointer. A snapshot labelled "this will
go stale" is still a stale number that somebody reads.

## D152 — determinism is not a reason to flatten a random draw; the engine's own draw is already deterministic (2026-09-09)

**A correction to how D136 was applied here, not to D136.** D136 already says the adaptation forced
on this project is that a draw *"must be seeded per corpse so scrubbing backwards shows the same one
twice"* — a seed, not the removal of the draw. What happened in the particle code was the removal:
`Lifetime Random` was read as the MIDPOINT of `lifetime_min` and `lifetime_max`, with a comment
citing D136 for it.

**Both positions, because this is a reversal.** The midpoint was defended on two grounds, and both
were wrong:

1. *"The two bounds are equal on this effect, so the distribution does not matter here."* They are
   not. `rockettrail` declares `lifetime_min 0.8` and `lifetime_max 1.2`. The claim was written
   without asking the file — a comment about shipped data that the shipped data contradicts, which is
   `docs/memory/nothing-is-closed.md#a-valve-comment-can-be-stale` turned on our own writing.
2. *"A random number would break replay determinism."* It would not. `CParticleCollection::RandomInt`
   is `s_pRandomFloats[ ( m_nRandomSeed + nRandomSampleId ) & RANDOM_FLOAT_MASK ]`
   (`particles.h:1782`), and the sample id is the PARTICLE's own id (`:1801`). The engine's draw is a
   pure function of the particle. Reproducibility was never the price of the draw — it is a property
   of the draw.

**What was visible while it was wrong:** every particle in a rocket trail lived exactly one second,
so a plume thinned evenly and then vanished all at once instead of trailing off.

**The rule this sets.** Before flattening a distribution for determinism, read how the engine gets
its randomness. Source's particle system, its shared prediction and its client effects all draw from
seeded streams for exactly the reason this project wants determinism — so the two goals usually
coincide, and a conflict between them is evidence the engine has not been read yet (D89, D148).
Where they genuinely do conflict, the seed is the adaptation; the draw is not negotiable.

**What is NOT established, flagged rather than buried:** the CONTENTS of `s_pRandomFloats` ship only
in `particles.lib`, so this project's table is its own — uniform and stable, which is every property
the arithmetic needs, but not float-for-float Valve's. Full statement and how to falsify it:
`docs/findings/52-a-particle-plays-a-sheet.md`.

## D153 — a POV demo has one camera and uses it; an STV demo is told who to watch (2026-09-09)

**The owner, in his own words:**

> *"first person shouldn't be needed for pov demos, you only have 1 cam to use in those and we
> should just force it to only show the exact cam the pov player was using while alive and dead,
> since pov demos show what the pov player was spectating after they die too. in stv first person
> should probably just pick the first real player on the server or allow the input of a player name
> or id to first person cam a specific player on boot."*

**So the mode is a property of the RECORDING, not a preference.** A point-of-view demo contains
exactly one camera — `democmdinfo_t` on every packet, which `RecordedView` already reads — and it is
what that player saw *including after they died*, because a POV recording keeps rolling through the
deathcam and through whoever they spectated afterwards. Opening such a demo on a free camera offers a
choice the file does not contain. It now opens on the recorded view whenever `HasRecordedView` is
true.

**A SourceTV recording has no recorder**, so there the choice is real: eighteen players and nobody
nominated. The default was already right — `SpectatorTarget.Choose` takes the first player on a
playing team and skips the SourceTV slot, which `docs/findings/29` records the cost of getting wrong.
What was missing is the second half: **`--spectate` now accepts a NAME**, as well as a user id or an
entity index, and puts the camera in first person on that player at boot.

**A name is the only memorable one of the three**, which is why it was the gap worth closing: an
entity index is a number nobody knows, and a user id is barely better. Matching is
case-insensitive, exact first and then by part — competitive names carry tags and unicode, so
requiring an exact match would make the option useless for exactly the demos it exists for, while an
exact match must still WIN or `b4nny` could never be picked over `b4nnyPog`. The SourceTV slot never
matches, whatever it is called.

**It needed the roster, which the timeline did not keep.** `userinfo` is now read in the same switch
that already collects `instance_baseline`, `modelprecache` and `soundprecache`, through the existing
`RosterBuilder` — both of its maps, because a slot reused by a later joiner overwrites its first
occupant and only the by-user-id map remembers everybody.

**The control that this works**, rather than a claim: `--spectate gummo` and `--spectate koel` on the
same demo and tick produce two entirely different first-person views. And the POV branch was proved
NOT to fire on `cp_process_f12`, which reports `Client: SourceTV Demo` — so the default correctly
left it alone.

---

## D154 — TF2 cannot load a demo at boot, and the owner's install is not the stock HUD (2026-09-09)

**Two corrections, both from the owner watching what a session was doing rather than from anything
this project measured.** They land together because they are about the same instrument: the reference
capture tool, `tools/tf2-reference-capture.ps1`.

### A demo cannot be loaded from the command line

The owner, on seeing Steam's screenshot overlay come up:

> *"yea tf2 cant load a demo at boot, you have to start the client then load the demo lol, its fine,
> I was just wondering why the SS thing on steam was up, and was wondering what you were trying to
> do"*

**The tool's first launch passed `+exec` with a config containing `playdemo`, and that is not a
working route.** It happened to reach the right place anyway, because the tool then uses `-hijack` to
send commands into the already-running client — which IS "start the client then load the demo". So the
`+exec`-at-boot half was doing nothing, and four runs handing back a stale main-menu shot is consistent
with exactly that: the client sat on its menu because the demo was never loaded by the flag, and only
the hijacked commands moved it.

**What this means for the tool:** the launch and the load are two steps and must stay two steps.
Nothing should be added to the boot line that assumes a demo can be named there.

### The owner's TF2 shows Garm3n, not the stock HUD

> *"thats not the stock hud/menu btw, that is my custom Garm3n update"*

**So a screenshot taken from this install is not a picture of TF2's default interface**, and the HUD
work that comes next cannot use one as a reference for stock layout. This is the practical edge of
`docs/memory/custom-folder-and-choosable-huds.md`, which already records that a custom HUD is
deliberate and must not be "fixed": the same fact makes the install unusable as a stock reference
without saying which HUD produced the picture.

**Two consequences, and neither is a preference to be revisited:**

- **A captured reference frame must record which HUD was in force**, or it is a measurement of an
  unknown. `custom/` is where the answer is, and it is per-run rather than a property of the game.
- **Stock layout comes from the SHIPPED `.res` files**, not from a screenshot — `resource/ui/*.res`
  and `scripts/hudlayout.res` in the game's own VPKs, which are unaffected by anything in `custom/`.
  That is the same "read what the game ships" rule that answered `$modblend` and the game-event field
  widths.

### Who removes the HUD, and what is out of scope for good

> *"for the hud, we will have to remove it from my tf2 install for parity SS's if you do those, but
> the main menu is something we will never deal with"*

**A stock-HUD comparison shot is available, and taking `custom/` out is the OWNER'S action.** Nothing
in this project moves, renames or disables anything under his `custom/` folder — that is his install and
his configuration, and `custom-folder-and-choosable-huds.md` already says a custom HUD is deliberate.
So the sequence for a parity capture is: ask, he clears it, the shot is taken, and the capture records
that stock was in force.

**The main menu is permanently out of scope.** Not deferred, not "later" — a demo viewer never draws
one, so no finding, risk or test should be opened about it, and a menu screenshot is never a reference
for anything. This is why the stale main-menu frames from the B161 runs were worthless twice over: they
were the wrong moment AND a picture of something this project will never render.

**Evidence class: owner statement**, unprompted, on every half.

---

## D155 — a symptom patch on a filed structural divergence is worse than nothing (2026-09-09)

**The owner, on a special case I added to `ScenePropTrack.At` that made the door symptom disappear:**

> *"yea i dont care if your hack worked, you shouldnt even have done the hack actually, because that was
> a waste when it needs to be ripped out and replaced to do the B382 properly, which is what you are
> going to do, you will make a hook or skill to do force you to do it if you need to"*

### What happened

B382 was already filed: one keyframe list serves two interpolation histories where the engine keeps two,
appended under `originChanged || anglesChanged || simTimeChanged` and `animTimeChanged` separately. Its
third listed consequence was that the Hermite spline's third sample is the previous DISTINCT pose rather
than the same restated pose, so a closing door carries the opening's velocity and rises before it drops.

I then wrote a special case — *if the pose was restated, use that pose as the third sample* — watched the
conformance test go green, and reported the door fixed. **The divergence it was a consequence OF was
still there, and the patch is in the code that has to be deleted to remove it.**

### The rule

**When a structural divergence is filed, the symptom is not a separate task.** Patching it:

- **spends the work twice**, because the patch lives in the code the real fix replaces;
- **removes the evidence** — a green test and a working door make the structural defect look academic,
  which is exactly how B382 would have survived another month;
- **and reads as a fix in the log**, which is the part that misleads somebody later.

This is `filing-a-divergence-is-not-fixing-it` turned around: that memory is about not stopping at the
filing. This is about not stopping at the SYMPTOM either. Both end in the same place — the divergence
still there, and something in the repository claiming otherwise.

**What to do instead:** state the engine's structure, replace ours with it, and let the symptom test be
the thing that proves the replacement. The conformance tests written for the symptom are kept — they were
derived from the engine and they are the right assertions; they simply go red until the structure is
right, which is the correct order.

**Enforcement**: the owner asked for a hook or skill, so the judgment half is
`.claude/skills/tf2-parity-structural-fix/` — loaded when a filed divergence is being worked on, and it
refuses the symptom route explicitly. (The directory needs the `tf2-` prefix; a hook rejects one without
it, and this line named the unprefixed path for a while.)

## D156 — a guard built on a misread of the engine comes out, even when it prevents an ugly frame (2026-09-09)

**The owner's order for the work, which is what put this question in front of me:**

> *"yea door fix and parity first, then b382, if that itself isnt the door issue, then we can worry about
> the fps"*

### The guard, and what it was built on

`HermiteWindowTests` and the window it guards were written to stop a door sinking through its own frame
(B94). Half of that fix was right and stays: a client cannot interpolate toward an update it has not
RECEIVED, and this reader holds the whole recording, so an arrival bound is genuinely missing and is now
stored per history entry.

The other half was a span limit — refuse a spline when its samples are far apart — and its stated
justification was that Valve's pruning keeps the three samples close together. Reading
`RemoveEntriesPreviousTo` (`interpolatedvar.h:782`) kills that: it keeps `Truncate( i + 3 )`, the first
stale entry **plus two more**, so those two can be arbitrarily old. `INTERPOLATE_LINEAR_ONLY`, the only
switch that disables hermite, is set on exactly one variable in the whole client — `m_viewtarget`
(`c_baseflex.cpp:133`), not the origin.

So the engine's own arithmetic for the test's fixture, worked out before the value was read back:
`frac = dt1/dt2 = 200`, `Lerp( 1-200, 600, 584 ) = 3784`, `Lerp_Hermite( 0.96, 3784, 584, 584 )` =
**579.085** — five units below a shut height of 584. **TF2 undershoots there too.**

### The decision

The window is removed and the test now asserts 579.085. This follows the standing decision rather than
reopening it — *"Valve's way. Always"*, and *"a divergence is a defect, whatever it costs to fix"* — and
the removed guard was a divergence with a comfortable-sounding rationale, which is the kind that survives
review.

**It goes both ways, and the second half is the one that shows the mechanism.** A replacement assertion —
"the drawn height never exceeds the highest height the demo stated" — failed at 117.395 against 111, on a
door held open after rising at 4.625 units per tick. Also not a defect. `TimeFixup2_Hermite` respaced at
`frac = 36/4 = 9`, putting the synthetic sample at `Lerp( 1-9, 92.5, 111 ) = -55.5`, whose slope to the
older sample is `(111 - -55.5)/36 = 4.625` — **the door's real speed.** Respacing PRESERVES the velocity,
which is its entire purpose, and a curve handed a real velocity and a dead stop overshoots before it
settles. **TF2's doors are slightly springy**, and flattening that would be a second guard of our own.

**Flagged rather than asked**, because it alters something the owner can see: a door can now dip below
shut and rise above open in the same frames TF2 would. Two things bound how much that matters, and both
are recorded in B382 as not established. It needs a restatement long after a door stops with nothing in
between, and a `func_door` that has stopped also stops simulating — so its updates stop entirely and the
shape may not occur on a real recording at all. The measurement that settles it is `jitter` on a match
demo, and it belongs to B370.

**What would reverse this**: the owner deciding he wants the viewer to look better than TF2 here. That is
his call and it is a different decision from parity — D89 says the target is BETTER than TF2, and this
would be the first place that meant deliberately not reproducing a Valve artefact. It is not being taken
unasked.

## D157 — build the engine's BOTTOM layer first; a top-down port retrofits every fact into the wrong object (2026-09-09)

**The owner, on why B382 turned out to be a large refactor rather than a small fix:**

> *"these problems happened because we started top down and not bottom up i think"*

He is right, and B382 is the worked example rather than an isolated case.

### The two shapes

The engine builds interpolation from the bottom: `CInterpolatedVarArrayBase` is a dumb list of entries,
each a changetime and `m_nMaxCount` floats, and it knows nothing about what the floats mean. `AddVar`
registers one per networked member with a latch group (`c_baseentity.cpp:875`).
`OnLatchInterpolatedVariables` appends to every watcher whose group fired (`:2814`). Only above all of
that does anything ask "what pose should be drawn".

This project started at the top. `ScenePropTrack.At` was written as *"what pose should be drawn"*, over one
list of whole `ScenePose` records, and every engine fact learned afterwards had to be retrofitted into
that object:

| the engine's fact | what it became here | what that cost |
|---|---|---|
| one history per registered variable | one list, two search KEYS | B274, B382 |
| the animation latch has its own changetime | a side-table of applied times | B278, B382 |
| `AddToHead` is unconditional | collapse plus `_heldUntil` to reconstruct the hold | B382, and the door |
| the history holds only ARRIVED entries | a guard inside `At` | B94, lost again in the rewrite |
| `oldest` is the entry before `older` | `_keyframes[index - 1]`, the previous DISTINCT pose | the door leaving open early |
| `TimeFixup_Hermite` | a private method on the track, whose call site a refactor silently dropped | nearly deleted as dead code |

Each row is a fact about a small object expressed as a property of a large one. None of them is wrong on
its own; together they made a structure that was neither ours nor Valve's, which is what the parity skill
warns about.

### It infected the tests too, and that is the part worth remembering

Every test written for this area asserted on the drawn pose — the top layer. So when the fix's own
conformance test needed to detect a missing HISTORY ENTRY, it could not: while a value is held the
bracketing pair is degenerate and the drawn pose is correct whatever the history contains. Three sweeps in
a row were written and none could fail for the fault it named. What finally worked was one exact value at
the single tick where the bottom layer's contents reach the top: 111 at tick 304, against 94.85 collapsed.

**A test at the top of a stack cannot see a defect in the bottom of it unless the two happen to be
coupled at the moment sampled.** That is the same rule as
`docs/memory/output-level-assertion-or-it-is-not-done.md`, pointing the other way: an output-level
assertion is necessary and it is not sufficient.

### What this changes going forward

- **Port the engine's smallest named object first, with its own tests, before anything that consumes it.**
  `InterpolatedHistory` is that object and it should have existed before `At` did.
- **When a divergence is filed, ask which layer it belongs to.** B383's cycle reset belongs on the
  history, not in `InterpolateCycle`; the state-selection divergence under it belongs to "a member
  assigned on receipt", not to `At`.
- **`ScenePose` is the remaining top-down object**: one record carrying interpolated values and plain state
  together, which is why "state at the delayed target" was even expressible. Named here rather than fixed,
  because splitting it is its own change.

## D158 — American English for everything new; what is already written stays (2026-09-10)

The owner, on seeing `RenderColour` added to `ScenePose` for B391: *"can we only use american spellings
lol, colour shouldnt never be in my codebase lol"* — and, of this repository, *"this repo should use
american english"*.

I pointed out that every British spelling already here was mine, written over earlier sessions — a grep
for a list of British forms finds 4,228 lines across 930 tracked files, some in public names
(`HdrColourScale`, `ColourFactor`, `VmtMaterial.Colour`) — and recommended converting them as a separate
pass once the work in flight had landed. He declined: *"preexisting can stay, its not worth a refactor,
expecially in comments and prose"*.

**So the rule is new text only.** Identifiers, comments, documents and commit messages written from here on
use American spelling — color, behavior, center, normalize, gray, initialize, optimization. What is already
written stays as it is. Following from his reason, which is that the conversion is not worth a refactor, a
file being edited for another reason is not an occasion to convert its old lines.

The first application was B391's own additions: `ScenePose.RenderColor`, `EntityState.RenderRgb` — RGB
because `EntityState.RenderColor()` already returns the packed field — and the prose around them.

## D159 — `docs/memory/` follows the assistant's consolidated layout, and a folded entry is cited as `host.md#slug` (2026-09-10)

**The owner's direction, 2026-09-10.** The two memory copies had diverged — 196 files here against 152
in the assistant's own directory, 44 of them only here — and the assistant's copy was the newer,
consolidated structure: small entries folded into larger ones as sections. The instruction was to
reconcile this directory onto that layout, as *"a content merge and not a copy"*: diff each fold against
the standalone it absorbed and carry anything dropped into the fold, in both copies; keep personal
material out of `docs/memory/`; rewrite every wiki link that names a retired file, because *"a dangling
wiki link is the same harm `build/assert-risk-citations.sh` now guards for `B###` citations"*; rebuild
both indexes; and edit with the file tools, never a script.

**What the merge measured**, word-diffing every retired file against its fold section:

- **38 of 43 folds were faithful.** Five had dropped material, now carried back: three branching rules
  (into `branch-granularity-is-fine-here`), the `GlobalUsings.cs` half of the build-gate note
  (`tests-before-codecs`), *"a task big enough to want fan-out is a signal to narrow it"*
  (`one-subagent-and-prefer-cheap-models`), and that `orangebox` lacks the engine's netmessage table
  (`hl2sdk-branches-are-per-era-headers`). `fuzzing-belongs-here` had no fold and still said "proposed,
  nothing wired up"; `docs/FUZZING.md` and D8 own it.
- **The assistant's copy was not newer everywhere.** It lacked edits made here after its fold — the B384
  flush section of `the-prune-keeps-two-stale-entries`, the B386-to-B389 renumber in two memories, the
  `tf2-` hook prefix, and B388's past tense — and those went the other way.

**The assistant's own calls, none of them asked** (named as such under the standing rule on
attribution):

- **Personal material.** Of the five candidates the owner named, only `branch-scope-and-toolchain-prefs`
  had carried anything personal into its fold: the owner's habit of tangents, and the signal they watch
  for memory falling behind. Both moved to the assistant's global memory; the branching rule stayed.
  `no-workflows-or-subagents`, `the-viewer-suite-wants-the-gpu` and `tf2demosalvage-build-gates` were
  judged project-scoped and kept. A home-directory path and a handle in two memories became pointers.
- **The fold's own removals were kept where they were corrections:** *"true for a year"* of a
  five-week-old repository, and twelve CI counts that `build/gate.sh` owns and that had already moved.
- **The citation form.** A folded entry keeps its slug in backticks in its section heading, so from
  outside this directory it is `docs/memory/<host>.md#<slug>` — the file resolves and the slug still
  greps to exactly one heading.
- **Every dangling path in the repository was rewritten, not only this fold's.** Deleting 43 files broke
  about 90 citations; about 150 more had dangled since earlier folds, one of them in `CLAUDE.md`, and
  every one of those folds had rewritten its links and left its paths. All but four slugs mapped to
  exactly one heading; the four were a renamed file, two merged without a heading, and
  `ui-suite-optional-until-ui-grows`, retired in 2026-08, whose three citations now say so.

Why the paths matter more than the links, and how to fold without breaking them:
`docs/memory/one-place-or-it-drifts.md#a-fold-leaves-its-paths-behind`.

## D160 — an old demo's sequence numbers are translated into today's models by NAME, from the era's own sequence lists (2026-09-10)

**Amended 2026-12-26 (B380), in the way and not in the aim.** The lists are as decided; what is done with them turned round: today's model is put in the
demo's order where it is loaded, and no number is translated. A number translated at the draw had already been read by the host, and one the client's own
prediction wrote was translated too. The assistant's choice, after three reviews found it; the owner was asleep.

**The problem (B380).** A networked `m_nSequence` is an index into the model the recording client had
loaded. Valve re-ordered some models' sequence tables after 2008: the sticky launcher gained a `ref` at
index 0, so the 2008 demo's `draw` (2) plays as today's `fire`. The engine resolves the index against
whatever model is loaded, so the only faithful source for an old demo is the old model.

**The owner's first answer**, when asked how the viewer should get the 2008 files: *"shit, most people
wont have the old data, so we have to copy it over to our program and fall back to it when we need it
i guess"*.

**Then, asked whether "it" meant whole old models or only their sequence lists:** *"damn it, i want to
repro the animations that are suppose to be there, but i guess the only thing we can realisticly do is
number 1 or something like it which converts the old calls into the new models, but it sucks, i wanted
it to actually look and function like the old game did when watching the old games, but its likely
they had to update the animations when they added all the weapon attachment stuff"*.

**So:** ship the era sequence LISTS, generated from the period installs, and translate an old demo's
sequence index to the NAME it had in that era, then to today's index for that name. No Valve meshes,
textures or animation data go into the repository.

**What this does NOT give, and the owner said so first:** the old animations themselves. A sequence
Valve re-authored under the same name plays today's version. His goal was the old game's look and
behavior; this is the realistic part of it, not all of it. His own guess at why the animations changed,
the weapon-attachment rework, is recorded as his guess and has not been checked.

**Why not whole models**, from the question as it was put: they are large, they would redistribute
Valve's assets in a repository meant to be public, and every CI job pays GitHub's free large-file
download allowance for them.

**Provenance: picked from offered options** (D183), then the source chosen in his own words.

**Protocol 24 needs more snapshots, and the owner chose to get them (2026-09-10/11).** The census found
every class's arms reordered between the 2013 install and today, and protocol 24 spans both, so the
protocol cannot pick the table. Asked how to handle it, the owner chose to fetch more snapshots over
leaving 2013-onward demos on today's tables. Asked where from, between old-build archives and
DepotDownloader: *"depot downloader seems nice, wtf is it? either archives or depot downlaoder is
fine"*. The tool is his to install and his login his to type; the assistant does not download or run
it.

**Reversed the same day.** The owner: *"you literally can pull it and downlaod it yourself, and this seems
like an open source tool we can just rip out the code we need from to use in our program itself"*. So
the assistant cloned it (`F:\src\DepotDownloader`, outside every repository) — and its license changed
the plan. See D161.

## D161 — old content is fetched by our own code on SteamKit2, not by copying DepotDownloader (2026-09-11)

**What the owner asked for:** take the code this project needs out of DepotDownloader and put it in the
program (quoted in D160's last paragraph).

**What the clone showed.** DepotDownloader is GPL-2.0, and this repository is MIT. Copying its code in
would make the whole program subject to the GPL. Its Steam protocol layer is a separate library,
SteamKit2, under LGPL-2.1, which an MIT program can take as an ordinary NuGet dependency without
relicensing.

**The owner's answer**, given three choices (our own fetcher on SteamKit2, running DepotDownloader as
an outside tool, or copying its code and relicensing to GPL): *"i really dont know the difference
between the two, but i guess 1 is the best choice, we dont need all the extra stuff."*

**So:** a small depot fetcher of our own, on the SteamKit2 package, with no DepotDownloader code in it,
and in a tools project first because only generating the era tables needs it. Reading DepotDownloader
to learn how Steam's content protocol works is fine; copying from it is not.

**He said he does not know the difference between the licenses.** Recorded so the choice is read as
his direction on scope — *"we dont need all the extra stuff"* — rather than as a settled view on
licensing he may want to revisit.

**His view on how much of DepotDownloader is protected at all**, given after the choice: *"depot cant
copyright a lot of their code, its either forced code based on valve, which they cant copyright because
that copyright actually belongs to valve, or its just the only way for something to work, so again it
cant be copyrighted because you cannot copyright language or conventions."*

**Where that lands, as the assistant answered it (not legal advice):** the protocol — which messages,
in which order, what the manifest and chunk formats are — is fact, and code whose form is dictated by
function is not protectable expression, so all of that is free to reimplement. DepotDownloader's
authors do own their particular expression of it: its structure, names and comments. Valve's
copyright covers Valve's code, not code written by others to talk to it. So D161 stands unchanged in
practice: learn the steps from DepotDownloader, write them ourselves, and do not copy its source text.

## D162 — an old demo gets the map and models it was recorded against, from the first source that has them (2026-09-11)

**The owner's direction**, over four messages:

- *"since we have access to valves stuff with that depot program now, we need to actually bring it into
  the program to pull the right maps and models when an old demo needs the old stuff. i would like to
  draw the right map version for older demos but idk if its actually goign to be possible"*
- *"for community maps its perfectly possible and easy, community maps rename on change, valve maps
  dont, and we will include stuff we cant get from the internet or through valve, we ship the actual
  fucm,king maps and data we need, IDK about valve copyright on it, because they dont care themselves,
  and I can perfectly articulate in court why it was required, and why it doesnt hurt valve at all.
  meaning they have no losses to even sue for.  hbaving a user have to log into steam isnt a big deal,
  we doint have to actually handle any of their creds."*
- *"we dont ship modern stuff we can get from a real tf2 install, old gcf's or things like that, if we
  cant get them through steam, which i actually think valve is going to still have those backed up, are
  fine.  I trust tf2maps and fastdl, real tf2 servers use both of them to download maps im pretty sure."*
- *"yes use archive to host anything we cant host on github, thats why i started the archive"*

**So, in order, where the program gets a file an old demo needs:**

1. **The user's own TF2 install**, for anything current. Nothing obtainable there is shipped.
2. **Steam, by version** (D161's fetcher on SteamKit2), for Valve content. Whether Valve still serves
   content from before its 2013 move to SteamPipe is to be tested, not assumed. The owner expects it
   does, and the answer sets how much ever has to be shipped.
3. **FastDL, then TF2Maps**, for community maps, which get a new file name when they change. A demo
   that recorded its server's `sv_downloadurl` names its own FastDL, and that URL goes first.
4. **Files this project ships**, for what none of the above can supply, such as GCF-era content if
   Steam no longer has it. Hosted on the owner's archive.org archive, never in git: D81's rules apply,
   with a checksum per file verified after fetch and an unreachable file a loud failure.

**How a Valve map's version is chosen:** by the demo's `MapCrc`, checked with `BspMapChecksum`, which
already computes the CRC as the engine does. Valve maps keep their names across changes, so the name
cannot choose the version and the CRC can.

*Pointer (2026-11-27, B874 review 6):* the field is `MapHash`, not `MapCrc` — finding 43 measured `mapCRC` as
`FFFFFFFF`, never filled, from 2013 on, with the map hash carrying the CRC or MD5; `MapProvider.Find`'s `checksum` takes
`DemoTimeline.MapHash`. Before 2013, the era this decision is about, `MapCrc` is an unidentified value that matches
nothing and `MapHash` is 4 bytes (`docs/memory/a-demo-names-a-map-version.md`). Wired into the viewer by B894, 2026-12-24.

**Steam login is the user's, through QR.** SteamKit2's QR session: the program shows a code, the user
approves it in the Steam mobile app, and no password passes through this program. That goes a step
beyond what the owner asked, which was only that the program need not handle credentials.

**Reversal of D160's reason for shipping nothing.** D160 shipped only sequence lists and gave three
reasons against whole models: size, redistributing Valve's assets, and the large-file bill. The owner
has now decided the redistribution question himself, for exactly what nothing else supplies, and the
other two are answered by hosting on archive.org rather than in git. **The legal view is the owner's,
recorded as his**; the assistant noted it is not legal advice and did not argue it.

**A reversal of an earlier position that was never numbered.** The remarks on `MainForm.DownloadMapAsync`
recorded the owner saying a map's version need not match the demo: *"valve has never really blocked
off a map as an update, so new demos will go through walls on old maps, but old demos will play fine
on new maps, just look like the people are completely oblivious to a huge choke point and no one is
using a part of the map."* The remarks concluded that a period-map archive *"would be effort spent on
the direction nobody plays"*. The owner now wants the recorded version drawn: *"i would like to draw
the right map version for older demos"*. **What changed:** the only reason given is the new route to
Valve's content, *"since we have access to valves stuff with that depot program now"*. The earlier
reasoning about unused space still describes what a mismatched map looks like; it no longer decides
what is drawn.

**Uploading is the owner's to do or to approve, file by file**, because it publishes. The archive's item
names go in the repository; the owner's profile does not, because its handle carries his name and this
repository is meant to be public.

## D163 — a feature beyond parity is still built in Valve's shape (2026-09-11)

**The owner**, on D162's fetching of old maps and models, after it was split into what is parity and
what goes beyond TF2: *"tf2 might simply not play those demos which use the old maps btw, but it might
not be because of the map changes, its because they broke the protocol and other shit. so yea it is a
better than valve area, but even those areas need to take vavles conventions into account and probably
follow them so any ai working on it stays looking like valve code. idk"*

**So:** where there is no engine behavior to match, the work still takes Valve's conventions: its
mechanisms, its order of operations and its names, as close as the SDK and the disassembly show.
**His reason:** *"so any ai working on it stays looking like valve code"*.

**What that means for D162, concretely:**

- **Old content is a search path, not a separate loader.** Fetched or shipped files for a demo's era mount
  ahead of the live install, which is the engine's own mechanism for one file overriding another:
  `IFileSystem::AddSearchPath` and the order `gameinfo.txt` lists, the same way a map's pakfile and the
  `custom` folder already override stock content here.
- **Downloads follow the engine's download queue**, as B392 does: its order, its steps and its names,
  and its file filter (`1801cf450` in the x64 `engine.dll`) ported once anything but a map is fetched.
- **The version check is named and shaped after the client's own map-CRC check.**

**His protocol point is recorded as his, not verified here:** a current TF2 client refuses old demos
at the protocol level, independently of map versions. Which break a given demo meets is not measured.

**A wrong map version waits for the download, as TF2 does.** Asked what to do when a demo's map is
installed but is another version, the owner answered: *"it should probably wait for the download to get
done to play, swapping will work, but thats going to be jarring as hell ... showing the user the map is
downloading like tf2 does, and waiting for the download, is probably the correct choice, unless we cant
find the map or changed data"*. So playback holds while the recorded version downloads and says it is
downloading, the way the client's own map download does; the installed version is drawn only when no
source has the recorded one. Swapping maps under a playing demo is refused as jarring.

**Clarified 2026-09-30 — structure like Valve's, names in our own C# style.** Asked whether B438's sampling state should
move into the viewer (behaviour identical) or stay on the timeline, as the engine keeps interpolation state on the
entity, the owner chose the engine's shape: *"I'd rather it be closer to the valve source, that's why I say 100% valve
parity. I want someone who knows source to be able to understand it immediately."* The assistant then read that as a new
decision plus a rename to Valve's identifiers; the owner corrected it: *"a source expert should be able to tell from our
c# style names what they are equivalent to"*, and *"I definitely don't want to change naming conventions right in the
middle of the project, that would read and look horrible"*. So structure and ownership follow the engine; names stay
C# style and must map recognisably to the engine concept; there is no rename pass.

## D164 — a player is namable by every spelling a person actually has (2026-09-11)

**The owner, twice in one session.** First on the lookup being broken: *"its the right tick but out
spectate beleleu isnt working"*, then *"do it by ID or something, because it should work both ways,
but this should be a test for the fucking parser too"* — so a name and an id are not alternatives to
choose between, and the parser owes a test rather than the viewer owing a workaround. Then: *"the
user should be able to use the steam ID too"*.

**So `--spectate` takes a name, a user id, an entity index and a Steam id**, and a Steam id in any of
its three spellings, because the demo's own `userinfo` guid is `[U:1:n]` on modern recordings and
`STEAM_0:y:z` on older ones while what a person pastes comes from a profile page. Matching the text
would work only when the two happened to agree, so the comparison is by Steam ACCOUNT, converted
Valve's way (`steamid.cpp:598`, `steamclientpublic.h:856` and `:804`).

**The rule this sets, beyond the flag:** where a person types an identifier, accept every form that
identifier really has, and settle the equivalence in the engine's own conversion rather than in a
string comparison. What must NOT become ambiguous is a number a smaller namespace already owns — a
32-bit number stays a user id then an entity index, and only a value too large to be either is read
as a Steam id.

**And the defect underneath was a parser defect** (B398): the roster read a `userinfo` client slot as
an entity index, so every name resolved one entity short. Filed and tested as
`RosterEntityIndexConformanceTests`, per his "this should be a test for the fucking parser too".

## D165 — stock TF2 data is presumed correct, and a divergence is looked for in our own reader first (2026-09-12)

**The owner's words, given while B400 was being investigated as though the map might be at fault:**

> *"you know its a parity issue right, i guarantee it"*

and then, when the map's own brush data was the remaining suspect:

> *"yea you can never treat tf2's stock stuff as having a mistake, because it basically never does
> outside of a few bugs, but even those must be parity first, then fix"*

**This is a rule about where to look, not about whether Valve can be wrong.** Stock maps, models and
compiled data are treated as correct by default; when our reading of them disagrees with the game,
the hypothesis is our reader. Where TF2 genuinely does have a bug, that bug is still reproduced
first — matched, then fixed — so the divergence is deliberate and recorded rather than incidental.
It is D89's parity-first principle applied to DATA rather than to code.

**It changed the investigation and it found the defect.** B400 had spent a session ruling causes out
by measuring our data: the ledge-tree depth guard, the contents mask, the bounding spheres, the units,
the plane histogram — nine correct measurements, all of them about the wrong subject. The suspicion
then moved to `cp_process`'s brushes, on the grounds that a floor the camera sees and physics does not
must be a compile artefact. His instruction stopped that, and reading our own hull seam instead found
it in three lines: `IvpWorldCollision.ToSource` applied `IvpTransform.Position` a second time instead
of inverting it, rotating every collision hull in the project 180° about X.

**What it costs when ignored, and it is the expensive direction:** measuring our own data can only
find data that is wrong, so every measurement comes back correct while looking like progress
(`docs/memory/nothing-is-closed.md#read-the-spec-before-measuring-our-data`). Suspecting the shipped
data adds a second wrong subject to the same search.

## D166 — the owner's guesses are hypotheses and get tested like anyone's (2026-09-12)

**His words, immediately after giving a steer that turned out to be right:**

> *"make sure im right do not take my word as law, valve is law and god, I am making random
> educated guesses lol"*

and then the rule behind it:

> *"my educated and frankly also ignorant guesses, need to be tested, always, thats why i said and
> made the point, programming is a hard science, and not one which should have issues with
> replication, so you always test your and my hypothesis, more than once if you need to"*

**This is not modesty, it is a ranking.** D89 already says Valve is the authority; this says the
owner is NOT a second authority beside it. A steer from him is a hypothesis worth taking seriously
because he has played the game for years — and it is still a hypothesis, settled by the engine's
source or by a measurement, never by who said it.

**It earned itself on the spot.** He suggested using the last known weapon for a corpse's
bodygroups. Measured on `demostf-cp_process_f12-2026-08-07`, that took the deployed-weapon count
from 11 of 204 to 199 of 204 — so he was right. But reading the engine first showed the fix was
more specific than either of us had said: `RecalculatePlayerBodygroups` runs **three passes in a
fixed order**, and a version built only on his wording would have applied the items in list order
and been wrong wherever two of them claim the same body part.

**And the measurement had to be SPLIT to mean anything.** "11 of 204 name the held weapon" is
equally consistent with the value being absent and with the comparison being wrong, which have
opposite fixes. Measuring the two apart — readable at all, and matching when readable — gave 15 of
204 and 15 of 15, which settles it.

**How to apply:** when he proposes a mechanism, treat it exactly as a finding from any other
source — read the engine for it, then measure it on a real demo, then say which of those two
established it. Report the number back rather than "you were right", because the number is what a
later reader can check. Related: D89, D165, `docs/memory/state-the-assumptions-the-owner-can-falsify.md`.

## D167 — WARP is a diagnostic you reach for, never something the local suite runs (2026-09-12)

`TF2VIEW_WARP=1` makes `Device3D` ask for the software rasteriser instead of the hardware adapter,
which is what a machine with no display adapter gets. It exists because B402 crashed on every CI
capture for six runs and could not be reproduced here at all — four fixes were written from stories
about a log line, and the variable turns that into one command.

**It is opt-in and nothing sets it automatically.** The owner, watching a WARP capture:

> *"the fps was shit, do not run the tests as warp locally please"*

He is right on the arithmetic as well as the annoyance: software rasterisation turns a seconds-long
capture into a minutes-long one, so a suite that took it would pay that on every run to guard a
fault only a GPU-less machine can have. **CI already runs on WARP by having no adapter**, so the
case is covered exactly where it occurs, and the local suite keeps the hardware path it is meant to
be testing.

Related: B402 in `docs/RISKS.md`, D89.

## D168 — subagents run on sonnet, and haiku is refused (2026-09-12)

**Reverses the haiku-only rule of 2026-09-07**, recorded in `docs/memory/one-subagent-and-prefer-cheap-models.md`
and in the global hook's header. That rule rested on haiku costing less per call than any sonnet, with
review paying for the bugs it would bring.

**What changed his mind was an outcome, not a chart.** A haiku subagent sent to find where IVP writes an
object's offset inside its core (B403) came back with its central evidence taken from the wrong struct —
vphysics' wrapper object, a qword where IVP stores a float vector — and nothing established on the
question. Review caught it, and the main loop read the answer from the disassembly itself. The owner had
first assumed the opposite:

> *"so the subagent found your assumption wrong? yes thats why they always get checked"*

It had not: the check caught the subagent, and the false premise was caught by reading the binary. Told
that, he decided:

> *"change the rule/hook from haiku to sonnet, haiku really does just suck doesnt it lol"*

**So `~/.claude/hooks/block-expensive-subagents.ps1` allows `sonnet` alone**, for an `Agent` call and for
every `agent()` in a Workflow script, and its backup in `.claude/hooks/global/` is kept byte-identical.
**Review stays mandatory (D145).** The model is a cost decision; it does not make a subagent's report
evidence.

Related: D145, B403.

## D169 — no task cards: side work is done in the main loop or by a reviewed subagent (2026-09-12)

**The owner, after a `spawn_task` card was offered** for a difference found in passing — `PhysicsHull`'s
per-solid refusals against vphysics' load loop `FUN_18000a100`, while the vertex-face search (B369) was
being ported:

> *"you should probably not use cards, either take care of it yourself or subagent it, those cards end up
> needing help being merged a lot of the time, because you end up hitting the same files"*

and, of that card: *"i started that one though"*.

**His reason is the merge, and this session had the example in hand.** A card runs as a separate session
in its own worktree. The card's subject, `PhysicsHull.cs`, had just gained `PhysicsLedge.EdgeOffsets` on
this branch (`8eb0a6dc`), so the two sessions were set to edit one file independently.

**Then he gave the second reason, and softened the rule to a preference:**

> *"it just seems easier for you all to pass messages back and forth, and for you to review if its a subagent,
> when its a peer agent, you have to look into the worktree itself and only talk through that filesystem mcp
> server i think, if its all the same really then i guess chips are fine, but i still would rather you
> subagent so they auto start"*

**So:** a subagent is the default for side work — it starts without him, it can be messaged, and its output
comes back to be reviewed in place — and a card is not offered. **Asked whether he was right, checked
rather than agreed:** right that a subagent starts itself and reports back for review, and that a card waits
for his click; not right that a peer is reachable only through the filesystem — `ListAgents` listed the running
card's session and `SendMessage` addresses it, and its worktree is an ordinary git branch. Neither route
removes the merge risk on its own: a subagent in the same tree collides during the edit instead of at the
merge, so scoping to disjoint files is what prevents it.

**He then placed `SendMessage` as an MCP addition, newer than the cross-agent log files**, and said the
measurement log has to be a file whatever else changes, *"because that actually needs to be able to be read
even after all sessions die, and a new session is made"*. The second half stands and is why those logs stay
files: a message does not outlive the sessions it passed between. On the first half, the tool list says
otherwise — `SendMessage` and `ListAgents` are built-in names, where every MCP tool here is named
`mcp__server__tool`. When it arrived is not something this session can check. Side work is done in the main loop or delegated
to one subagent on `sonnet` (D168), scoped away from the files the main loop holds, with its diff reviewed
(D145). The card already started runs to completion; this branch stays out of `PhysicsHull.cs` and
`PhysicsModel.cs` until it lands, and then merges it.

Related: D145, D168, B369.

## D170 — the sibling branch lands on main whole, the unwired B369 port with it (2026-09-13)

**Provenance: picked from offered options** (D183).

**Asked what should land on main** when `fix/vphysics-solid-load-table` was to be merged and pushed, the
owner chose **"Whole branch"**. The branch carries the loader fix (B404/B405), B403's core mass
properties, and — merged into it at `ef22e894` — the B369 narrow-phase port up to `875cbf83`, none of
which runs yet. The choices he did not take were cherry-picking the loader fix alone, which conflicts in
`RISKS.md` and `findings/51`, and merging `fix/b369-ivp-narrow-phase` with its further eleven commits. He
gave no reason beyond the choice.

**What follows:** unwired B369 code and its synthetic conformance tests are on main, and main's gate floors
count them. `fix/b369-ivp-narrow-phase` stays open for the rest of the port, and merging main back into it
is conflict-free, since it already contains this branch.

Related: D169, B369, B403, B404, B405.

## D171 — the main session is the first mate: subagents over cards and sibling sessions, and it works the merges (2026-09-13)

**The owner, while this session merged the B404 card's branch to main:**

> *"and this is why i like subagents over chips/sibling agents, I need a "first mate" to oversee agents, so
> the work gets merged and done right. thats why i want you running subagents over chips, you get to see
> where the work is at and work the merges so nothing gets weird."*

**What "this" was:** `fix/vphysics-solid-load-table`, the branch of the card D169 let run, had merged the
in-progress B369 branch into itself, so a branch named for a loader fix held forty-four commits, most of them
another port. It had never been pushed or merged; its session raised the scope only when this session
announced the merge, and the owner had to be asked what main should get (D170).

**So D169's preference becomes the working model.** The main session runs side work as reviewed subagents on
`sonnet` (D168), not as cards or sibling sessions, keeps track of what every branch holds, and does the merges
itself — gate, merge, push — so nothing is left for the owner to reconcile. Sibling sessions that already exist
are coordinated through `SendMessage`, and their branches are checked against main before anything of theirs is
merged. **Once its work is merged, a sibling session is archived**, at the owner's word on this one: *"the
siblling session is done after the merge it can be deleted and archived"* — archiving is reversible and is
done by the main session; deleting stays the owner's own click.

Related: D145, D168, D169, D170.

## D172 — all of IVP's collision to parity and running: the goal of B369 (2026-09-13)

**The owner asked, midway through porting the contact point:** *"how was everything so fucked up we needed this massive
refactor anyway? i thought we had all this on parity and working but idk"*.

**The answer given:** it never was. The body half — the integrator, gravity, damping, the joint solve, the hull reader,
the mass properties — was read out of `vphysics.dll`. Collision was not: `IvpContact` transcribed the impact solver at
the center of IVP's collision path, and this project invented everything around it — per-vertex sampling against
triangle planes, manifold clipping, push-out compensators, warm starts keyed by normal — each labeled in its own remarks
as not the engine's, while reports leaned on the per-function claims ("the impact loop is the engine's"), which made the
whole sound closer to parity than it was. The measured failures were already recorded beside that code: a corpse bouncing
for ever, limit cycles, uphill sliding, buried limbs, and about nine tuning attempts that each measured worse.

**The owner's reply:**

> *"ok well fix it all, i was hoping we had enough contraints that shit wouldnt happen but w/e lets get it done, thats
> your goal"*

**What follows:** B369's goal is the whole of IVP's collision path — the pair scheduler and hull managers already ported,
the contact points and their records, the friction systems, both solves and the listeners — ported bottom layer first and
put on the running path, replacing `IvpContact`'s invented structure rather than sitting beside it, with the compensators
deleted as step 7 says. **A claim of parity names the subsystem, not a function**: a transcribed routine inside structure
of this project's own is reported as exactly that. The owner's remark about constraints came with no instruction to add
any, and none is inferred from it.

Related: D89, D129, D131, D163, B369.

## D173 — IVP runs in metres inside; Hammer units stop at the vphysics seam (2026-09-14)

**The owner asked, while the older IVP ports were being converted from inches:** *"Why tf are converting to real life
measures valve uses hammer units"*.

**The answer given:** the game uses Hammer units and keeps them; `vphysics.dll` converts at its own boundary and runs IVP in
metres. The SDK says so — `METERS_PER_INCH (0.0254f)` in `src/public/vphysics_interface.h:40`, and game code converting before
it calls in through `HL2IVP`/`IVP2HL` in `game/server/fourwheelvehiclephysics.cpp:562-564` — and so does the binary: `0.0254f`
at `DAT_18011f000`, the collision tolerance derived as `(0.25f − 1e-4f) × 0.0254f`, gravity multiplied by `0.0254f` in
`SetGravity`, and every IVP threshold (`1e-19`, `1e-12`, `1e-10f`, `1e-8`) a metre value. The older ports had multiplied those
constants by 39.37 to stay in inches, which rounds differently from the binary's arithmetic and cannot reach bit parity.

**The owner's reply:** *"Oh ok so parity."*

**What follows:** every IVP port runs in metres with the binary's own constants, and the conversion to and from Hammer units
happens once, where `CPhysicsEnvironment` and `CPhysicsObject` do it. The code still running in Source units (`IvpEnvironment`,
`IvpContact`, `RagdollSimulation`) is the structure D172 replaces; it is not converted in place.

Related: D89, D172, B369.

## D174 — a read function is named for what it does; `FUN_` addresses stop being the vocabulary (2026-09-14)

**The owner, mid-port:** *"Can we start renaming the functions to have readable names which say what they do, like how a human
reverse engineers. We don't keep the decomped naming, when we do this stuff by hand, because it's more difficult to read. So even
though you are AI and can easily match the decomp function name, you still have to either note somewhere what that function does,
which can be replaced by renaming, or rederive it every time. Both of which are unneeded if you rename the functions to tell us
what they do, rather than having generic fun_ names."*

**Why it follows:** `FUN_1800b2700` in a comment carries no meaning, so every reader — the owner, or a later session — has to look
it up in a findings table or read the disassembly again to learn that it is the larger mindist's freeze. A name in the Ghidra
project answers that at every call site the decompiler shows, and in every document that cites it.

**What follows:**
- **In the Ghidra project** (`D:\ghidra-proj`, saved after renaming), a function with a port is named for the port member it
  became, as `Type::Member` — `FUN_1800b2700` is `IvpRecursiveMindist::Freeze` — so the disassembly, the code and the documents
  share one name. A function read but not ported is named by what it writes, under IVP's class where the evidence names one. **Only
  a read function is named**: an unread one keeps its `FUN_` name, which then says truthfully that nobody knows what it does.
- **New code and documents cite the name.** The address goes beside it only where a reader must find the instructions — a reading
  block, an instruction address. Existing `FUN_` references convert when their file is next edited, not in one scripted pass.
- Data labels (`DAT_`) follow the same rule once read.

**The owner, clarifying:** *"i really didnt mean you needed to redo the names on what youve already done, but its fine that you
are, the big thing was to have any new ones be done like a human normally does, just so i can follow along better, and maybe even
actually help if i knoww what a function is suppose to do."* Then, told how professionals work — names kept in the disassembler's
database rather than find-and-replaced into exported text; variables, parameters, struct fields, globals and vtables named as
understanding grows; recoverable names (library signatures, RTTI class names, assertion source paths) preferred to invented ones —
*"yea lets do it that way from here on out then, i want the reverseing to look like it was done by a pro."*

**So, for every function read from here on, in the Ghidra project:** the function named; its parameters named and typed, with a
struct declared for the object it works on once its fields are read; the globals and vtables it touches named and typed; and a
plate comment saying what it does and which port member it became. `vphysics.dll` carries no RTTI class names, but its assertion
paths name IVP's source files (`ivp_collision\ivp_mindist_recursive.cxx`), which place a function in its IVP module. The Ghidra MCP
plugin's own naming check demands a Hungarian `g_` prefix on globals; that check is switched off per call (`strict_mode: false`) so
vtables keep Ghidra's `Class::vftable` form.

**Reversed 2026-09-14 — the practice itself stands (existing renames kept), but it stops being mandatory for every newly-read
function.** The owner: *"i think we will remove the decomp renaming rule/memory, that shit took a lot of tokens, and it still
needs a lot, and thats going to cost way too many tokens... unless the real reason it took so many tokens was it didnt script
but the rename cant really be scripted to save tokens i wouldnt think."* He is right about the second half: a rename call is
cheap, but it buys nothing without the reading that decided the name, and that reading is the same reading the port needs
anyway — so the cost isn't the renaming, it's that renaming got asked for as a per-function ceremony on top of an already
token-heavy reverse-engineering pass, during a week already at 41% of budget. Full parameter/struct/global/vtable typing and a
plate comment on every function, going forward, is the part that stops — not because the practice is wrong, but because it is
not the highest-value use of the tokens a read costs, under the standing budget constraint (`docs/memory/rename-decompiled-functions.md`,
now noting the reversal). A function already renamed keeps its name. A function worth naming for a specific reason (it recurs,
it's about to be cited a lot, the address is actively confusing) can still be renamed case by case — it just is not the default
anymore.

Related: D89, D172, B369.

## D175 — the sticking-friction branch is a stated divergence: its gate is unreachable in this project's own object model (2026-09-14)

**The blocker, after five dedicated reads:** `IvpFrictionSystem::SolveTangentialPair`'s sticking dispatch
(`FUN_180085a80`) is gated on a per-core pointer field (informally `core+0x58`) naming a persistent, per-pair
"sticking anchor" object. Every read this session found only readers and null-checks of this field — in
`SolveTangentialPair` itself, in `FUN_180085a80`, and in `IvpMindistManager::Revalidate` — and, after a targeted
fifth pass specifically hunting for its allocator (tracing `AddCore`'s own join path, `search_instructions` for the
write pattern), no instruction anywhere reached this session stores a pointer into it. The most likely owner —
constraint/joint code (`Ivp*Joint*`/`Ivp*Constraint*`) — was never opened this session or any prior one.

**The decision: stop searching, and recognise the search itself is the answer for THIS project.** This project
implements exactly one collision shape — a movable ragdoll body against the immovable world
(`IvpFrictionLinking.LinkContactByCore` throws `NotSupportedException` for any other pairing) — and ports no joint
or constraint system at all (`IvpFrictionPair::Build`'s own constraint-adjacent fields were already found and
left unported, D172's running notes). **Nothing in this codebase, and nothing this project intends to build, ever
writes the field that gates the sticking branch.** Whatever native code owns it is entirely on the joint/constraint
side of `vphysics.dll`, which is out of scope by the project's own stated boundary, not by an oversight.

**So the sticking branch's dispatch condition is provably always false here** — not assumed, not defaulted, but a
direct consequence of this project's own object model never populating the field it tests. `SolveContact`/
`SolveOncePerPair` (already landed, B369) taking only the non-sticking branch is therefore not an approximation
pending a future port: it is the complete, correct behaviour for every contact this project's simulation can ever
produce. A body-against-body port, if one is ever undertaken, would need to open the joint/constraint side of the
binary first and re-open this decision.

**What follows:** `docs/HANDOFF.md`'s tangential-solve tracking is updated to close this out as a stated divergence
rather than an open port item. The exact decompile obtained this session (`FUN_180085a80`, in full, four attempts
to get an untruncated read) stays recorded there as a citation, in case a future joint/constraint port needs it.

Related: D89, D129, D172, B369.

## D176 — Debug builds are optimized; the Debug viewer is what the owner runs (2026-09-15)

**The owner, verbatim:** *"debug needs to be fast too ya know, its what i see more often than not, and shouldnt be
at like 40fps like it is"* — said while fps work was being measured in Release only.

**What the measurement showed.** On `demostf-cp_process_f12-2026-08-07.dem`, first person, `+fps_max 0`,
`--measure 20`, the Debug viewer at `75f08a99` ran 3-5 fps once the first corpses fell, with `project` at 230-270 ms
a frame. A `dotnet-trace` sampled-thread-time profile of that build put 81% of the frame in
`IvpContact.Find` and 45% of Find in `Thread.PollGC`. The cause is two things compounding: the unoptimized JIT
leaves every `Vector3` operation and property getter as a call, so a corpse step costs an order of magnitude
more; and corpse physics steps by TICK, so a slow frame owes more steps next frame and never recovers.

**The same code with `Optimize=true` in the Debug configuration**, after the allocation fixes in `35a7a4fa`, ran
50/91/116/132 fps across the warm-up and 300-425 fps after it — faster than the Release build measured earlier
the same day, because the gib-list cache removed most of the 3 ms `sample` column.

**The decision: `<Optimize>true</Optimize>` for every configuration, in `Directory.Build.props`.** Symbols are
still produced, so a debugger attaches and breakpoints bind; the cost is that some locals read as optimized away
while stepping. The owner's reason is that Debug is the build they look at, and a Debug that is a different
program from Release hides every performance question behind the JIT.

**What would reopen it:** a debugging session that needs unoptimized locals can pass `-p:Optimize=false` on the
command line for that build; no project should set it back.

Related: B58 (corpse physics), D172.

## D177 — the sabotage verifier runs on haiku (2026-09-15)

**Reverses D168 for one agent type, in the owner's words:** *"btw sabatages can be haiku for subagent, that
doesnt really need an agent that can reason or do anything but follow your directions exactly"* — and, on the
guard that would have refused it: *"the hooks going to block because i didnt think about sabatages when i told
the ai to write it"*.

**Why the split holds rather than reopening D168.** What sank haiku was a subagent asked to ESTABLISH
something: it took its central evidence from the wrong struct and reported a conclusion, which had to be
redone. The sabotage verifier establishes nothing. The main loop hands it the exact edit, the exact filter and
the exact inverse restore; it reports which test reddened. The judgement stays in the main loop — choosing
which sabotages are worth running, and reading what survives.

**What checks it.** A mangled restore shows in the file's diff after the run, and a misreported result shows
in the test count. Both are read here, so a cheap model's failure mode is visible rather than silent.

**The hook changed with it**: `~/.claude/hooks/block-expensive-subagents.ps1` now allows `haiku` when
`subagent_type` is `sabotage-verifier`, and refuses it everywhere else; its header carries this reasoning and
the repo's backup copy is updated in the same commit.

Related: D145, D168, D172.

## D178 — a C# symbol lookup goes to the LSP, enforced by a hook (2026-09-16)

**The owner, watching a session port IVP on grep and sed:** *"Remember the lsp and mcp servers. Idk if you have been
using them but I just saw grep"*, then *"Yea you've wasted so many tokens not using that today. There needs to be a
hook that reminds you."*

**Why a hook and not another memory line.** `docs/memory/spend-fewer-tokens.md` already said code reads go through
`agent-lsp`, in the owner's words from 2026-09-13; a whole session ignored it. Every "where is X", "who calls X" and
"show me X" was a grep printing dozens of lines and a sed printing a hundred, where `find_symbol`,
`find_references` and `get_symbol_source` return the one answer.

**What it does.** `~/.claude/hooks/prefer-lsp-for-symbols.ps1` (on `Grep`, `Bash`, `PowerShell`) refuses a search over
C# whose pattern is symbol-shaped — a PascalCase identifier, a member access, a declaration or a call, alone or
alternated — and names the tools. It leaves text questions alone: `FUN_`/`DAT_` addresses, offsets, prose, docs,
test output. **Deny rather than a note**, because a note arrives after the search has printed and the tokens are
spent. Thirteen cases in its `.tests.json`, controls included; the backup is in `.claude/hooks/global/`.

**What would reopen it:** a class of legitimate text search it refuses, which goes in the tests as a control.

**The MCP half, the same day.** The owner: *"Did you make a hook to remind you to use the mcp and lsp servers?"* — the first
hook covered only the LSP. `~/.claude/hooks/prefer-ghidra-mcp.ps1` refuses an `analyzeHeadless` read script (`DecompAt`,
`DisasmWithData`, the dumps) against the analysed vphysics projects and names the headless GhidraMCP server's start line and
endpoints; imports, analysis and other programs pass. Six cases in its tests.

Related: D168, D177.

## D179 — one physics environment for every corpse; a backward seek replays the corpses on screen (2026-09-18)

**The question, asked because it changes what scrubbing shows.** The engine keeps one environment for the map and every client
ragdoll (`physenv`), and some of its state is environment-wide — the margin-decay look counter at `env+0x13c` (the counter whose
one-event-early decay was a divergence this week), the random stream, the time code. The viewer ran one simulation per corpse,
which is why a rewind reproduced each corpse exactly. Three ways were offered: replay the corpses on screen, replay everything from
the map's start, or keep one world per corpse with its own copy of the map.

**The owner chose: replay live corpses** — one shared world, and a backward seek rebuilds it and replays from the earliest death
among the corpses in the moment being drawn. *No reasoning was given beyond the choice*; the option as offered said seeks stay fast,
and that a corpse can land slightly differently after a rewind than straight through, because corpses that already disappeared are
not replayed and they touched the shared state.

**What it settles.** The structure is the engine's. The rewind is this project's adaptation, as D136's per-corpse seed was: the
engine could not seek. A forward play and a rewind agree exactly for any corpse whose shared state no departed corpse touched.

**What would reopen it:** a rewind whose difference from straight-through play is visible, or a seek the replay makes slow.

**The owner's check, the same day:** *"Does that mean you can't just seek wherever you want and play? … You should be able to seek
wherever you want and the physics just runs from there."* Answered: any tick can be sought and played from; the replay is a catch-up
paid once at the seek, because a corpse's place at a tick depends on everything since it died and the demo carries only where it
died. *"That sounds fine, just making sure I understood."* **So the requirement is a seek that feels instant**, and the catch-up's
cost — measured at 5 s for 992 ticks on f12 — is a defect to fix, not a property of this decision.

Related: D136, D146, D172.

## D180 — code production does not read is dead, and goes with the tests that call it (2026-09-18)

**The owner, on the old solver's map world:** *"If production doesn't read it, it's dead code and can be removed with the tests that
call it can't it?"* I had kept `IvpWorldCollision` (the old solver's map collision), `MapPropCollision` and `Gjk` alive after the
switch-over (D172 step 7) because a probe (`map-collision`) and a handful of tests still used them, and had turned
`MapLevel.Physics` from a load-time build into an on-request method for them. No reason beyond the question was given; the one it
implies is that a test or probe is not a reader — a test of code nothing runs proves nothing about the product.

**The rule:** when production stops reading a component, delete it with its tests and probes. **Carry across what production still
needs** — here `CONTENTS_SOLID`/`MASK_SOLID` (to `IvpRagdollWorld`) and the IVP-to-Source hull convention (to
`IvpTransform.SourcePosition(Vector3)`, its B400 conformance tests retargeted) — and **port a test whose ENGINE RULE still holds**
onto the component that now implements it (the killing blow, the twist axis and the joint anchors moved to `IvpRagdollTests`), rather
than deleting the rule with the old code.

**Addition (2026-11-27), an instrument on production code.** B873 review 9 asked whether counters and logs on code production
runs are dead under this rule. The owner, verbatim: *"'The record's reading is that a test or probe isn't a reader, because
testing code nothing runs proves nothing about the product.' that is correct, the GLM gemini one is correct, that sounds like it
is testing or loggin thats getting called dead. but if the reason they are there is gone, they should be removed"*. So: a counter,
a log, or a test seam on code production runs is not dead under D180 while its reason stands — an open question for an
instrument; for a seam, a test that cannot observe the behaviour any other way (B873 review 10: `FramePresenter.HudEventsHeard`,
kept while the CI install has no HUD scheme, so `VguiHud.Think` returns before any listener hears an event). Once the reason is
gone — the measurement recorded and nothing open needs it, or the behaviour observable without the seam — it is deleted with
its probe use and tests. Applied the same day: `VisionCallCounts` (`TfWeaponModels.Calls`,
`DemoTimeline.VisionCalls`; B873 review 8 item 1d's measurement is in RISKS) and `ValidatedProps.Made`/`Reused`/`Held` with the
`validated-props` probe (item 9's reuse measurement is in RISKS).

Related: D172, D179.

## D181 — every corpse is simulated once, in the background, straight through; a seek is a lookup (2026-09-18)

**Reversed by D305 (2026-12-26).**

**Provenance: picked from offered options** (D183) — and all three missed that the corpse fade bounds a seek; see D183.

**Supersedes D179's backward-seek replay** (its one-environment rule stands). Offered three ways to make a seek instant — precompute
in the background, only speed up the step, or checkpoint the world while playing — the owner chose **"Precompute in background"**,
the recommended option; no further reason given.

**What it means:** at demo load a background thread plays every corpse in the demo through ONE environment, in death order, from
the first death to the last corpse's end, exactly as straight-through playback would, and records each corpse's pose per tick while
it moves. A seek anywhere reads the record. **So a rewind now matches straight-through play exactly**, the difference D179 had
accepted. Until the background pass reaches a tick, the viewer falls back to D179's replay.

**Measured before choosing:** a step costs about 0.8 ms per awake corpse in Debug (f12 scout drop, 276 ms over 355 awake ticks),
spread across the whole driver with no single hotspot, after halving its allocation (54 KB an awake tick); the f12 seek to tick
26578 replayed 992 ticks in 0.7–0.95 s. **Its costs, accepted with the choice:** one core for tens of seconds after load, and the
recorded poses — tens of megabytes on a full match.

Related: D172, D179.

## D182 — the window opens at once and a loading overlay reports the decode; a command-line demo loads after Shown (2026-09-18)

**The owner asked:** *"is there a way to add like a splash screen that pops up immediately on boot and gives the user a progress
bar?"* and answered "yes" to the plan: open a window immediately, show progress from the decode, then the map load, and close when
the demo is on screen, with its own UI test.

**What it means:** the demo named on the command line is no longer loaded inside `MainForm`'s constructor, which kept the window
off screen for the whole decode and map read (measured on f12: 80 s decode plus about 14 s map). It loads through
`LoadDemoAsync` from `Shown`, the task held in `Loading` as the playlist does (no `async void`, the owner's standing rule). A
centered `LoadingOverlay` shows "Decoding the demo… N%" from `DemoTimeline.Build`'s progress callback (about 200 reports per
decode), then marquee stages for the map and the model/sound precache, and hides when the last in-flight load ends. The `--shot`
patience does not count frames while a load is in flight, because at 300 fps it would give up two thirds of the way through a
real decode.

**Not a separate splash window:** an overlay inside the main window meets "pops up immediately" without a second top-level
window to position and close. That reading is mine, not the owner's words, and is his to reverse.

**Corrected the same day — I had built the wrong thing.** The owner: *"yea you didnt actually do what i asked at all … I asked
for a splash screen for when the APPLICATION IS LOADING, literally on the boot of the app itself, i thought the demos loaded
during that, but they dont, I want to see something happening basically immediately after double clicking the program, Like how
maui and MPF do just naturally. this demo loading and map loading prograss bar is great though, i want to keep it, but it better
also work and do the same thing if you just boot the program with no demo, and load one after boot."* And then: *"the splash
screen will probably be basically unseeable on my PC, with how fast it is, I just want to see how long our boot time is, and be
able to notice if it becomes crazy long."*

So, added: `StartupSplash`, opened first thing in `Main` on its own UI thread and closed at the main window's first `Shown`;
and the boot time itself — process start to that `Shown` — logged as `startup: window shown N ms` and put in the status bar when
no demo is opening. The loading overlay stays, and serves a demo opened after boot too (the playlist and File > Open both reach
`LoadDemoAsync`). Measured warm with no demo: window after 1.57 s.

Related: B146, B401.

## D183 — every decision records whether the owner voiced it or picked it from offered options (2026-09-19)

**Owner-voiced.** After a multiple-choice question about faded corpses left out the obvious answer — that the 15-second fade
bounds a seek's replay, so full Valve parity costs nothing — the owner: *"you need to take into account in the decisions if
they were decisions i made and voiced myself, and those you gave me a multiple choice for, because those multiple choice
answers can leave out obvious things, like we just saw now, and sometimes i wont catch them because some of those decisions
have been a bit over my knowledge level."*

**What it means:** each entry carries a provenance line (the rule is under *Adding a decision* above). A picked decision
names the options offered and those not taken, and is the first to re-examine when its premise changes. Tagged on
2026-09-19 by a keyword search, not a full audit of all 168: **D160, D170 and D181 were picked from offered options**; D102 and
D112, which also followed an offer, are owner-voiced — he declined what was offered and said why. Entries before this one
that carry no tag are unaudited, not owner-voiced by default.

**D181 is already in question.** It was picked ("Precompute in background", marked Recommended) from three options that all
missed that the corpse fade bounds a seek to about fifteen seconds of simulation — the reason full Valve parity needs no
precompute. Whether D181 still earns its cost is measured once faded corpses leave the world (the engine's `EndFadeOut` →
`ClearRagdoll`), and brought back to the owner with numbers.

## D184 — conformance tests are not mutation-tested; the mutation box never gets the SDK (2026-09-19)

**Owner-voiced.** I had found that about 65 fixtures ignore themselves without the Source SDK, gave the box a clone, and merged
it. The owner: *"we shouldnt put the sdk itself on the boxes, those are likely conformance tests, which are not really needed to
be mut tested"* — then, on whether that holds: *"make sure their conformance tests, but they should be because we dont own the
sdk code and dont change it, this is actually why i originally wanted the conformance tests in a seperate suite, but the Agent
that made them didnt do it right at all and it just snowballed from there."*

**What it means:** a test that reads the SDK is checking our constants against code we do not own and never change; mutating
our side under it adds nothing a normal run does not already catch. The SDK clone came out of `run-measurements.sh` and off the
box the same day. **What stays owed:** any test inside an SDK-gated fixture that does NOT read the SDK is mis-gated — hidden from
the box like `RiffConformanceTests`' ten hand-built-file tests were (B217) — and must move out from behind the gate. The audit
of all ~65 fixtures is that task.

**The history, in his words:** conformance tests were meant to be a separate suite from the start; they were not built that way.
Splitting them out properly is the structural fix, not yet scheduled.

**The line, drawn by the owner the same day:** *"the map and vtf stuff isnt the sdk, that can go on because we USE it in the
program itself when we actually read a demo, but we dont grab anything from the sdk directly, we only reference the sdk to tell
us what we need to do to emulate the rendering, physics, and other things we need to display and play the demos faithfully."*
So game DATA the program reads at runtime (maps, VTFs, VPK contents) may go on the box and its tests are mutation-tested; the
SDK is reference only and never goes there. Demos stay off for cost (`docs/memory/mutation-box-gets-maps-never-demos.md`).

## D185 — the splash test asserts the splash EXISTED, not that a user saw it (2026-09-20)

**Owner-voiced**, on being shown that `Launch_BeforeTheMainWindow_ShowsTheStartupSplash` fails on `main` and asked how he
wanted it settled: *"im pretty sure the splash screen test failed because i backgrounded the program, idk why it failed but
really the test should just make sure it shows for a millisecond because hypothetically a pc can be fast enough its never seen
by the user, my pc isnt wuite that fast, but it is close its up for less than half a second"*.

**What it means, and it is a narrower demand than the test currently makes.** The assertion is that the splash window comes
into existence before the main window — for a millisecond is enough. It is NOT that the splash is on screen long enough to be
perceived, and it is NOT that a minimum display time should be imposed. A machine fast enough to skip it entirely is a machine
that needed no splash, which is the outcome `StartupSplash.Open`'s close-flag check already produces on purpose.

**So the defect is in the instrument, not the feature.** On his machine the splash is up for **under half a second** — he is
the measurement — so a test that reports "no startup splash appeared" is failing to observe a window that was there. B412's
first reading, that the test asserted a guarantee the design withheld, is superseded by this: the guarantee is wanted, the
window does appear, and the 20 ms poll over top-level windows is missing it. His own hypothesis is that backgrounding the
program is what hid it, which is the first thing to test — and `docs/memory/ui-tests-run-every-time.md` already records that
foreground is not focus, so a background window must still be enumerable.

**What is NOT licensed by this:** weakening the test to pass, or holding the splash on screen longer to make it easier to see.
The half-second is his machine's real boot and must not be padded.

## D186 — everything a gun or a player puts into the world is built to parity before the f12 performance check (2026-09-21)

**Owner-voiced.** After hitscan tracers landed: *"keep going, do the decals i want everything implemented that can come out
of a gun/player in game, then ill watch f12 and make sure the fps is still good and parity was properly done, because if
parity is proper, we probably shouldnt have ANY fps issues, the fps issues have all been parity or us not using the right type
in c#, causing updates, redraws, and massive memory usage every frame. Basically forgetting to use span properly lol"*

**What it means:** the scope of B415 is every effect a weapon or a player puts into the world, not only the three he first
named. That covers bullet impact decals and debris, blood, the temp entities the census counts (world decals, player decals,
sparks, dust, ricochets, particle effects and effect dispatches), muzzle flashes, and the heal beam (B396). It is done as one
stretch. Performance is checked once, at the end, by the owner watching `demostf-cp_process_f12`, and is not measured by the
assistant in between (`docs/memory/a-measure-needs-focus.md`).

**His premise, recorded because it decides where a later slowdown is looked for first:** a correct port should cost nothing
extra. The slowdowns found so far were a divergence from the engine, or the wrong C# type: allocating and rebuilding every
frame where a `Span` or a reused buffer belonged.

## D187 — no interop with Valve's DLLs; the ports stay (2026-09-21)

**The owner asked** whether the viewer could load Valve's own DLLs from the user's TF2 install and call them, rather than
reverse-engineering and porting what they do. The assistant answered that `vphysics.dll` was the realistic candidate,
since the probes already call it in process, and that the engine, client, studiorender and material system DLLs cannot be
hosted outside the engine.

**He closed it**, verbatim: *"We have the physics finished already though,so just forget it, the place it might have
helped we already got right anyway. And nothing we copied or decomped doesn't fall under fair use, I've checked."*

So:

- **No runtime interop with Valve's binaries.** Loading a DLL in process stays what it is today: an instrument the probes
  use to check a port, never a production path.
- **The physics port is finished**, and a host would buy nothing it does not already give.
- **Licensing is settled by the owner.** What has been read, copied or decompiled has been checked as fair use. The rules
  for where decompiler output lives are about size, as `docs/DECOMPILING.md` already says.

**Reopened and settled again, 2026-09-23.** The owner reopened it after the playback UI test found B418, a crash in the
port's object removal: *"wait would just using the real physics.dll fix all this?"* The case for the DLL was real. It would
remove this whole class of port bug, and the probes showed it replays deterministically: a box drop and a Soldier collision
solid landing on a barrel over 660 ticks came out identical across two processes, apart from heap addresses.

**What killed it is the testing the port exists to enable.** The owner: *"CI and the oracle box specifically are why this
project even decided to go 'cross platform' … I can deal with winforms not working on linux, that doesnt cost all that many
tests, but everything else i want to be able to be tested really."* TF2 ships `vphysics` only for x86-64, as a Windows
`.dll` and a Linux `.so`. The measurement boxes are ARM64 Linux, where neither can load, and Stryker would have nothing of
ours to mutate for physics. The DLL also cannot go in the repo (*"we CANT legally include the physics DLL in the repo"*),
and fetching the dedicated server in CI covers x86-64 runners only. His ruling: *"that is a good reason to actually
reverse this, despite the difficulty"*, meaning back to the port.

So the port stays and its bugs are ours to chase. **The real DLL keeps one role**: an oracle on an x86-64 Windows machine,
where a probe runs Valve's code beside ours for a disputed case. Never a production path.

## D189 — a playback test in the UI suite was tried and reverted; gate phase 3 stays (2026-09-23)

**Tried:** the owner asked why B408's hang check was a separate gate phase and not part of the UI suite (*"the UI suite
just does no playing of the demo, so we can just add a playing test to the ui suite"*). A test playing `z1800` at 8x in the
shared session replaced `build/playback-check.ps1`. Its first run found B418, the removed-corpse crash, which is fixed and
stays fixed.

**Reverted, in the owner's words:** *"can we just stop, and revert to when we had the 3rd gate, as much as it sucks,
because that 3rd gate doesnt run in CI, i just dont want to waste too many tokens and time trying to make a playback test
work in the UI suite, as much as its needed."* A test that plays a demo in the shared session changes the state every
test after it runs in. Making that safe took fixture ordering, a tick reset with only whole-percent seek resolution, and a
chase through frame timings. The cost was the time, not the idea.

**Kept for later, on the owner's direction:** *"do not delete this branch though, i want it for reference because we will
come back to this, once we have all the physics and hud done and we are ready for beta"*. The whole attempt is branch
`ref/playback-ui-test` (commit `6b174aad`), pushed to `origin`: the fixture, the ordering, the tick reset and the
measurements behind them.

**What stays:** B418's destructor port and B419's audit, the `flags & 0x12` guard, and building only the active camera.
B420 (a paused frame staying ~10x dearer after playback, even after seeking back) is a real viewer bug the attempt found,
filed but not pursued.

**Phase 3 now plays at 8x**, in the owner's words: *"update it to run in fast forward, that was the biggest change between
the ui test and the gate 3 test, gate 3 is basically playback test suite lol"*. `playback-check.ps1 -Speed` (default 8)
passes Valve's own `+demo_timescale` to the viewer, which sets the transport's speed slider after the demo opens.

## D188 — a POV demo follows everything the recorder did, including whom he spectated (2026-09-22)

**The owner, on B417** (a POV recorder spectating in-eye was still shown from his own eyes), verbatim: *"POV demos are
suppose to run the cam the same way tf2 does, meaning you only ever see what the POV player who recorded sees, including
the cams they choose to use and the player they choose to follow ... basically POV demos dont allow you the viewer to
change the camera at all it only follows whatever the player who recorded did."*

This extends D128 and D153 from the camera to everything the camera implies:

- **The camera is always the recorded view**, in every observer mode. Leaving first person for the deathcam, a freezecam
  or a chase changes what is drawn in the view, never where the view is. `SpectatorView.Chase` returns the recorded view
  on a POV demo. Before this it built a chase camera behind the recorder's corpse, which broke D153 on every death.
- **In-eye, "me" is the target.** `Followed` answers the recorder's `m_hObserverTarget` when his `m_iObserverMode` is
  `OBS_MODE_IN_EYE`. So the target's body is the one hidden, and the target's viewmodel and muzzle flashes are drawn.
  The server sends that viewmodel for exactly this case (`baseviewmodel.cpp:91`).

## D190 — interp is the watcher's setting, read from the config, never a constant (2026-09-23)

*Voiced.* The viewer hardcoded 0.1 s of interpolation, TF2's default. Temp entities fired 7 ticks after arrival where
TF2, on the owner's config, fired them 1 tick after. The owner: *"that should be hardcoded, thats a changable thing and
most comp configs go low on it"*. Taken as "should NOT be hardcoded", which the rest of the sentence says. Then: *"comp
puts cl_updaterate to 66, so that can be set"*.

So `cl_interp`, `cl_interp_ratio` and `cl_updaterate` are read from the viewer's config (`ViewerSettings.Interp`). They
are bounded by the recording server's `sv_client_min/max_interp_ratio` and `sv_min/maxupdaterate`, as
`GetClientInterpAmount` bounds them. The result sets both the temp-entity fire tick and every track's draw delay.
Defaults are read from `engine.dll`'s registrations: `cl_updaterate` "20", `sv_minupdaterate` "10", `sv_maxupdaterate`
"66". The owner remembered the last one before it was read.

## D191 — packages are kept current; nothing is pinned back without a security reason (2026-09-25)

The owner, on updating the NuGet packages and build tools: *"nothing should be pinned really, things need to be kept up
to date, unless theres reason to think the new update is not secure and has some zero day"*.

So every package moves to its latest release when checked, including a major version (NLayer 2 → 3, benchmark-only).
A version is held back only for a known security problem in the newer release, and that reason is written beside the
pin in `Directory.Packages.props`. Holding Silk.NET's packages to one shared version is not pinning: they move
together, to the latest. On 2026-09-25 the update was Sonar 10.34, Microsoft.Extensions and System.* 10.0.12, the test
SDK 18.10.1, NUnit.Analyzers 4.15, CsCheck 4.9.1 and NLayer 3.0. `dotnet list package --vulnerable` reported none.

**Why newer is the safer default, in the owner's words:** *"a new update is never going to have much security
docmentation, but if the buisness is trustworthy and has a history of not having regressions, like microsoft we can be
pretty sure the update is better than the version we are on, we might want to audit open source packages, but those are
pretty routinely audited and for the tools and checkers at least, the security vuln would be the program itself, not
something any other threat actor could use really"*. So:
- A trusted publisher with a record of few regressions, such as Microsoft: update without waiting for documentation.
- Open-source packages: audit where warranted, though they are routinely audited already.
- Build tools, analyzers and test tooling: a flaw is exposure of this program alone, not a route an outside attacker
  could use, so they carry the least risk of all.

## D192 — HUDs before more lighting; auto-exposure stays on, and captures wait for it to settle (2026-09-25)

Asked whether to build TF2's HDR post-processing (bloom, auto-exposure, colour correction; `viewpostprocess.cpp`)
and whether auto-exposure should be switchable off for comparison captures, the owner said: *"the auto exposer settles
after a few seconds so, no need to turn it off, just make sure the scene has settled, which ive honestly never seen it
not settle so idk wtf you are even talking about, but id rather start huds before worryying about more lighting"*.

So:
- **The HUD comes next**; post-processing waits behind it.
- **When auto-exposure is built it is on, as TF2's default is**, with no off switch added for captures. A comparison
  capture waits for the exposure to settle, in TF2 and here alike. The worry that it makes a still depend on where the
  camera looked a moment earlier only holds for the first seconds after a cut, which settling removes.

## D193 — the HUD defaults to TF2's stock HUD; a custom HUD is chosen, and tests never read one (2026-09-26)

The viewer's HUD read the whole install, `tf/custom` included, so it drew the owner's own HUD — and so did the UI suite,
which launches that viewer. He found out when a run showed a HUD crosshair, which the stock HUD does not have. The
owner: *"exclude fucking custom from tests, wtf, i told you when starting this fucking feature, we were allowing custom
huds, but noy USING MINE since it is not real parity, it is missing things that the normal hud has, and has some shit,
the default hud doesnt like the hud crosshair. you were suppose to build this, to allow customization, but be tested,
against valve defaults, and start with valve defaults, part of the reason some people might use this, is so they dont
have to watch demos with their actual in game hud, or to make frag videos, which need a different hud, so we can allow
the user to import a hud to us, or use the one from their custom folder since we are using stuff in the tf folder
anyway, or use the default, but we should default to tf2's default, and we will probably allow you to hotswap huds, if
we can, like make a menu where any hud found in our programs custom folder can be picked."*

So:
- **The HUD reads the install without `custom/`** — its scheme, layout, scripts, animations, fonts and materials alike
  (`GameArchives.WithoutCustom`). Everything a test drives is therefore Valve's default.
- **A custom HUD is opt-in**: imported, taken from the user's `tf/custom`, or none — chosen, with the stock HUD the
  default. A picker over the huds in the program's own custom folder, hot-swapped if possible, is the intended shape
  (D91's choosable huds, unchanged).
- **A user's HUD is meant to win — at the user's choice.** The owner, clarifying: *"well a users hud "is meant to win"
  but its at the users choice, so they dont have to constantly delete huds from the programs custom folder, I figure
  the viewer can be a good way for people to compare huds too."* Several huds can sit in the custom folder at once and
  the chosen one is drawn; the stock HUD is what is drawn when none is chosen, and what tests read. Comparing huds is a
  use the picker should serve.
- **What a player imports or copies in lands in OUR `custom/` folder**, subfolders allowed. The owner: *"id rather huds
  players "import" or copy into our program be in the custom folder, we can sub folder, but tf2 players are use to
  putting anything cutom like huds and configs, in the custom folder now, although cfgs can also technically just be
  put in the cfg folder, so we have to actually check both"*. So huds live under `custom/`, and **configs are looked for
  in both `custom/` and `cfg/`**, as TF2 players place them in either.
- `WithoutCustom` was documented "for parity, never for the viewer"; that half was wrong and is corrected.
- **The choice is an input, not a hardcoded stock view** — the owner asked whether hardcoding `WithoutCustom` would
  stop huds being switched, and it would have. The HUD reads `GameArchives.WithHud(choice)`: the chosen HUD's folder or
  `.vpk` above the stock files, stock alone when nothing is chosen, remade when the choice changes. `--hud <path>` sets
  it at launch today; the picker will set it at runtime.

## D194 — the view's field of view is `GetFOV`, exactly; `demo_fov_override` is its own setting (2026-09-26)

**Decision.** Every camera takes the field of view the engine's demo playback would: `demo_fov_override` when above
zero (clamped 10..90), otherwise the recorded player's `GetFOV()` — `m_iFOV` while zoomed, lerped on the recorder's own
`m_flFOVRate`, else `m_iDefaultFOV`. SourceTV follows `C_HLTVCamera`: in-eye the target's `GetFOV()`, chase
`default_fov`, roaming the last in-eye value (90 before one). The viewmodel moves with it
(`fovViewmodel = viewmodel_fov - (default_fov - fov)`). `fov_desired` is no longer read: it is userinfo the server
turns into `m_iDefaultFOV`, and playback has no server. `demo_fov_override` keeps D91's default of 90; 0 turns it off.

**The owner's direction.** After being told that D91's default override hides scope zoom, as it does in TF2, the owner
said *"and create the override setting to"*. Asked whether an override of 0 should fall back to the watcher's
`fov_desired` or to the demo's `m_iDefaultFOV`, the owner said *"do it how valve does, like ive said 100 times 100%
valve parity everywhere"*.

**What it replaced.** One `FieldOfView` setting read from both `fov_desired` and `demo_fov_override`. Only the free
camera used it; the in-eye and chase cameras sat at a compiled-in 90 until the commit before this one. Scope zoom was
never applied.

## D195 — CI gates are not hard constraints yet; a small coverage drop is undertesting

**2026-09-27, owner direction.** Given mid-session, to stop spending on CI and keep implementing: *"i dont care
about the ci right now, so keep going with implementations, you can fix the ci gates later, they are not hard
constraints on this project yet, because it moves very fast, and as long as its not a massive drop, showing
something got deleted that shouldnt, a small drop is just undertesting and will show up in surviving mutants when
we go after them"*.

So a red CI coverage floor does not block implementation. A **small** drop is undertesting, left for the mutation
pass to surface. A **massive** drop is still a defect to investigate now, because it suggests something was deleted
that should not have been. The local three-phase gate before a merge to main is unchanged.

His reason, added right after: *"things like what we have been doing the last 2 weeks, are massive systems, the
covereage percentage, is going to drop, because the testing is simply not going to be able to keep up without
stalling the implementation, unless you wait till the implementation is done to worry about it"*. So coverage
catch-up belongs after a system's implementation is done, not interleaved with it.

## D196 — Opus subagents for implementation work; the lookup hooks cover C/C++ and Ghidra

**2026-09-28, owner direction, three parts.**

**Subagent model.** *"if you are using subagents for real code work like this they should probably be other opus 5.5
models, the hook was made with the idea that subagents were only doing very very basic work, like creating a single
known method, or a single known branch to look at. not doing full implementation work like this"*. What prompted it:
every sonnet first pass on the HUD's model panels and target ID under-ported. Items came back "narrowed", "stated
unavailable" or "deferred", and every one turned out portable, at two or three review rounds and 500–700k tokens per
agent. So the global subagent hook now allows `opus` on Agent for full implementation work. `sonnet` stays for a
bounded, known task, and the model must still be named. This amends D168, which made sonnet the only option; it does
not remove D145's review requirement.

**C/C++ lookups.** *"we need a hook that forces you to use the lsp for c++ code, I have one for C# already ... but you
are constantly going back to grep for fucking c++"*. The C# rule's trigger was `.cs`, so greps over the Source SDK
were never caught. The same hook now refuses a symbol-shaped grep over C/C++ files or the SDK tree and names clangd.

**Ghidra.** *"it should also force the use of the mcp/lsp for ghidra and the stuff that helps keep tokens low during
reversing too, thats the whole point in the lsps and MCPs"*. The Ghidra hook covered only vphysics reads by
`analyzeHeadless`. It now also refuses read scripts against any project, curl to the MCP server, and greps over dumps,
and it names the `mcp__ghidra__*` tools.

**Also decided the same day:** keep Valve's class shape for the model panels (*"yes do both, valve shape always"*),
so the folded `VguiModelPanel` is split back into `CPotteryWheelPanel` / `CMDLPanel` / `CBaseModelPanel`; and
`HudState` stops growing one field per convar, in favor of one convar lookup.

## D197 — CI runs on `ubuntu-latest`, never a pinned image

GitHub's notice that `ubuntu-latest` moves to Ubuntu 26 from October 19, 2026 raised whether to pin `ubuntu-24.04`.
The owner: *"no we will go with tha latest, always the latest"*. Same rule as packages (D191). The migration notice is
an accepted annotation until the move lands; anything the new image breaks is fixed in the workflow, not pinned away.

## D198 — static props are drawn as models, lit per draw like the engine (B426)

The port merged every static prop into the world batches with light baked into vertex colours, so an unbaked prop got
one origin cube and no local lights, and B424's fallback to full lighting had nowhere to go. The engine draws a static
prop through the model draw `0x1800f1bd0` with its lighting handle. Asked whether to rewrite, the owner: *"If the rewrite
is valve parity, then do it."* It is, so static props move to the model path; the extra draw calls are accepted.

## D199 — one full collection after load, and the memory line reports the live set (B433)

B433 offered four options after measuring that most of z1800's logged 12 GB heap was dead objects: collect once
after load, a keyframe timeline, dropping model source frames, and relabelling the log line. The assistant recommended
the first and the last, because they keep a seek a lookup (D181). The owner: *"Sure sounds good, good job."* Keyframes
and dropping source frames are not built; they stay filed in B433.

## D200 — decode comes first: every demo in the pool decodes and round-trips at 100% (2026-09-30)

The first full superset (B439) found two protocol-15 SourceTV demos misread from their first bytes (B440), a Speex
voice layout not read (B441) and entity removal lists that do not re-encode (B443), all hidden for weeks by gcor-only
gates, a sweep that dropped undecodable demos silently, and per-demo loops that stop at the first bad demo. The owner:
*"Ok the demo decode is the biggest fix right now. I need the decode to be perfect before we fuck everything up by not
having it decoding and converted to quake script at 100%. Fuck I really thought the parser was already completed but I
guess not."*

**So:** decode takes priority over other work until the whole pool — not only gcor and lcor, but the D81 pool:
`D:/tf2-demo-archive` (ETF2L seasons 29/30/32, ESEA seasons 29-31, pin), the game installs' own recordings, and
`tf2-comp-archive`, about 460 demos — decodes completely and its Quake-style trace compiles back to the same bytes. The
measure is a census over every demo through the production path, with each failure a regression specimen and a
test. "100%" is a claim about a named set of demos, stated with its count; it is re-measured when the pool grows.

## D201 — Steam Voice is decoded with a vendored native SILK library, like speex and celt (2026-10-01)

B441's engine read showed every post-2011 voice packet is Steam Voice carrying SILK, decoded by Steam's library
rather than framed by the engine. No pure C# SILK decoder exists. Asked whether to vendor the Skype SILK SDK as
native code under `tools/native-audio` or file Steam Voice as recognised but unplayable, the owner: *"yes, vendor
SILK like speex"*. So D4's no-C++-by-default holds, with a third audio codec joining the existing native exception.

## D202 — the beta zip is self-contained, ships full licence texts, and the SILK licence ships as is (2026-10-01)

Five directions on the first release package (`build/package.ps1`, `RELEASE-NOTES.md`):

1. **SILK ships as is.** The SILK licence grants no patent rights; asked whether that blocked shipping, the owner:
   *"ship it as is, idk what patent rights mean, but we are not claiming to own it or have written it"*. The notes
   say so plainly, with no "pending" wording.
2. **Full licence texts.** `OPUS-COPYING.txt` (xiph/opus v1.6.1, matching libopus 1.6.1.3) and
   `OPENAL-SOFT-COPYING.txt` (kcat/openal-soft 1.23.1, matching `Silk.NET.OpenAL.Soft.Native` 1.23.1) were fetched
   from upstream at those tags into `tools/native-audio/licenses/`. The owner: *"yes add them"*. The OpenAL file is
   the GNU Library GPL v2; the notes call it "LGPL 2.0 or later", per the package metadata.
3. **Trimmed folders.** `.pdb`/`.xml` stay; non-Windows libopus copies under `runtimes/` are dropped, keeping
   `runtimes/win-x64/native/opus.dll`, which `NativeLibraryResolver` reads.
4. **Memory line.** The notes say "8 GB RAM minimum, 16 GB recommended", because the viewer holds about 4 GB with a
   full match loaded (B433).
5. **Self-contained win-x64**, folder not single-file, for the viewer and the CLI; the .NET runtime requirement is
   gone from the notes. This reverses the framework-dependent choice the first package script made (smaller zip,
   one tested configuration); the owner's reason: *"I want the program to run without the user having to download
   anything extra, like an external runtime, 90% of bugs for programs that require users to download the right .net
   runtime, are the user not DLing the right fucking runtime lol"*. The zip grows; that is accepted.

## D203 — TF2_FOLDER overrides everything, a stale registry falls through, the test helper keeps its own list (2026-10-02)

Three follow-ups to the `SteamInstall` resolver, offered after it merged. The owner: *"Yes to all 3 I
guess. Number 3 is the only iffy one."*

1. **`TF2_FOLDER` is a full override.** When set (and the folder exists), maps, models, materials,
   sounds and configs all come from it. `MapProvider.Installed()` now takes its game folder from
   `SteamInstall.Machine.GameFolder`, and `Locate` searches that folder's `maps` first, so the one
   answer feeds every lookup the viewer makes (archives through `LevelSystems`, configs through
   `ConfigConsole`). Before this, the override reached configs only; maps still came from Steam's
   library list. Documented in `README.md` and `RELEASE-NOTES.md`.
2. **A stale registry falls through.** `SteamInstall.Root` takes the first of HKCU `SteamPath`, HKLM
   `InstallPath`, Program Files `Steam` whose `steamapps\libraryfolders.vdf` exists. When none has
   one, the first source named is still returned, so a "not installed" message names Steam's own
   record rather than a guess.
3. **Not built; the layering answer is "no such assembly".** The direction was: move the resolver
   down into the lowest assembly both the viewer stack and `tests/Tf2DemoSalvage.SdkReference`
   already reference, and never make the shared test helper depend on Scene. **SdkReference
   references no project at all** (NUnit only), so that assembly does not exist, and the resolver
   also needs `MapLocator`'s library-list parse, which lives in Scene. The options, for the owner:
   - *SdkReference → Core*, with `SteamInstall` and the VDF parse moved into Core: the test helper
     gains its first production dependency, and Core (the decoder) gains registry code.
   - *A new leaf assembly* (registry + file system + VDF parse, no references) that Scene and
     SdkReference both reference: clean direction, one more project.
   - *Leave it*: `GameInstall.Root` keeps `TF2_FOLDER` then its hard-coded library paths. Tests on a
     machine with TF2 elsewhere set `TF2_FOLDER`, which they already document.

  **Chosen: leave it.** Owner, 2026-10-02: *"Yea just keep it as it is, it doesn't hurt anything I don't think."*

## D204 — 0.1.0-beta.1 is published without an owner review of the draft (2026-10-02)

The release workflow makes a draft so the owner can review it before anything is public. The owner waived that
review: *"Tag and go back to parity work, actually release too, I don't want to review it, because I really can't.
I'll post on team fortress.tv when I get home, so we can maybe get some downloads and beta testers."* So the
assistant tagged `v0.1.0-beta.1` at `8501be74`, checked the CI-built zip itself (no workflow annotations; the
packaged CLI summarised `z1800.dem`, `tf2demoview --help` exited 0, the bundled runtime and voice DLLs present),
and published it as a pre-release. Later betas follow the same path unless the owner asks to review.

## D205 — the POV recorder's velocity comes from prediction, as the client's does; CGameMovement is ported (2026-10-02)

B56 put porting CGameMovement out of scope. The engine read for B450 showed `CL_RunPrediction` (engine x64
`0x180092710`) runs prediction during demo playback, skipping only while seeking, and re-simulates the recorded
usercmds — so the real client animates the recorder from prediction's velocity, not the networked one. Owner: *"Fix
that divergence next, if it's not a divergence that is from us allowing actual rewinding and reverse playback."* It is
not: prediction re-simulates forward from the last received network state every frame, so it holds after a seek or
a rewind the same way it does after a packet. B56's out-of-scope line is reversed by this entry.

## D206 — the published release always matches the completed code on main (2026-10-02)

Owner: *"i havent made a post either, because i wasnt sure it was really ready yet, if the app has changed since the
release we need to do another release, the release should basically always be the code we have completed."* So after
a merge that changes what a user runs (viewer, CLI, packaging), the assistant cuts the next beta from main — version
bump in `Directory.Build.props`, a "Changes since" section in `RELEASE-NOTES.md`, tag, the CI zip smoke-tested, then
published as a pre-release under D204. Docs-only and test-only merges do not need a release.

---

## D207 — "clean-room" withdrawn: the project is written from the SDK, shipped data and disassembly (2026-10-03)

A teamfortress.tv reply pointed out that "clean-room" does not fit a project built with access to everything,
including Valve's source. Correct: clean-room means implementers who never saw the original code, and this project
quotes the Source SDK 2013 in its comments and disassembles the shipped binaries (D174, `docs/DECOMPILING.md`) — which
the parity rule (D89) requires. The phrase was the owner's own early wording, carried into the README and ROADMAP.
Owner: *"yea fix the readme wording"* — the README now says what the sources actually are: the published SDK, the
game's shipped data and disassembly of the shipped binaries, never leaked source, and no Valve assets distributed (D9).

**The decoder's own history does not change the claim (owner, 2026-10-05):** *"we did technically do the parser
itself 'clean room' style, but i dont want to claim it, the agent just went through the demo, it never had to look at
any source code for that."* The demo container and entity decode were worked out from the demo bytes; the bit reader
did follow the published `bf_read` (`src/tier1/bitbuf.cpp`). Either way the project as a whole is not called
clean-room anywhere.

---

## D208 — an online viewer is on the roadmap, built from this codebase, after viewer parity (2026-10-03)

Prompted by a dribble.tf user asking how this compares. The owner first said *"its a roadmap item after i get full
valve parity in the 3d viewer, and maybe even after video editing and export capability, but idk"*, then, asked
whether that was a decision: *"write it in, is is a roadmap item, i wanted to match rusts capabilities and hopefully be
faster and better because rust is simply put not the right language for this type project, it requires a lot of
workarounds for mutability and wrong base assumptions built into the language design."*

So: an online viewer matching what dribble.tf does on demos.tf's Rust parser is a roadmap item (`ROADMAP.md` §3),
ordered after full Valve parity in the 3D viewer and possibly after video editing and export. It is built on this
project's C# decoder, never by adopting the Rust parser; the standing no-Rust constraint (CLAUDE.md) now carries the
owner's reason above.

---

## D209 — a Linux front end is planned: Dear ImGui for WinForms, Vulkan for D3D11 (2026-10-03)

**Reverses D34's "this project is Windows-only regardless."** That was true when D34 was written: Linux was not the
plan. It became one during the thin-view work (D90), when the measurement boxes turned out to be Linux-only, so
running on Linux became a requirement rather than a nice-to-have. Owner: *"i think the earlier linux
possiblilities just were not copmpletely documented right. I specifically required the true thin view so that we
could replace winforms with dear imgui, later, and replace D3d with vulken, since the vulcan change is actually just a
change in the silk framework."*

The requirement was already on record as D90's acceptance test — *"we should be easily able to replace the view with
something that runs on linux… and not have to touch anything outside the winforms view and d3d"* — with Dear ImGui
named as the frontend. What changes is its status: a Linux front end is a roadmap item (`ROADMAP.md` §3), not a
hypothetical test of the split. Its parts: Dear ImGui in place of WinForms, Vulkan in place of D3D11 through the same
Silk.NET family, and FreeType in place of the GDI rasteriser (D90). D34's choice of D3D11 over OpenGL is unchanged —
the portable backend is Vulkan, not OpenGL. The same portable renderer is what the online viewer (D208) needs.

**Why Direct3D stays first** (owner, correcting a first draft of this entry that said Linux was the plan from the
start): *"[if] it was initially the plan, … i would have wwent with vulkan only, probably, but d3d is better for
windows and more native tf2 expesically in old clients, so having the true or at least the modern true renderer that
tf2 was built for as first priority still makes since, the easrly decision just costs a little extra time in the
linux port, and web port"*, and *"linux was NOT the plan from the start, it came up when we went full thin view and
realized the testing box was only linux and so cross platform was really a requirement not just a nice have."* So
D3D remains the first renderer because it is the API TF2 itself renders through, which matters most for parity on
old clients; the early Windows-only choice costs a little extra time on the Linux and web ports, accepted.

## D210 — users never touch environment variables: a folder picker, and user settings live in the viewer's cfg (2026-10-04)

The owner: *"we need to make a folder picker if we dont find the steam and tf folders too, users should never have
to fuck with env variables, they should have a UI to change it and it should probably live in a cfg file. all env
vars and launch options probably should be made part of our own cfg too, if they are not solely dev and debug stuff,
which i think a lot is"*.

So:

- **When the TF2 install is not found** (Steam registry, library list), the viewer offers a folder picker for the `tf`
  folder, and a menu item changes it later. The choice is saved in the viewer's own cfg
  (`%LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg`, the file `ViewerSettings` already writes), as a ConVar-style line.
- **`TF2_FOLDER` stays as an override for scripts and CI**, but no user path requires it.
- **Every environment variable and launch option gets sorted** into user-facing or dev/debug. User-facing ones
  become cfg settings with UI where it makes sense. Dev and debug ones (`--measure`, `--shot`, `TF2VIEW_CAMERA` and
  similar) stay as they are. The owner expects most to be dev/debug; the sort is recorded where the setting is read.

**Implementation (2026-10-04).** Precedence for the `tf` folder: `TF2_FOLDER` > `cl_game_folder` (cfg) > Steam
discovery (`SteamInstall.Machine`, which re-reads the cfg on every lookup). When nothing is found and the run is not
headless, the viewer opens a native folder picker at startup; the choice must hold `tf2_textures_dir.vpk` (the folder
above `tf` is accepted too), is saved as `cl_game_folder`, and Cancel saves `cl_game_folder_ask 0` so a TF2-less user
is not asked every launch. **File > TF2 folder...** changes it later (a demo already loaded keeps its archives until
the next start). The sort:

| Name | Kind | Classification | Where it lives now |
|---|---|---|---|
| `cl_game_folder`, `cl_game_folder_ask` | cfg | user | new; picker + File menu |
| `cl_screenshot_folder`, `hud_chosen`, every other cfg line | cfg | user | unchanged |
| `TF2_FOLDER` | env | scripts/CI override | kept; beats the cfg |
| `TF2VIEW_CAPTURE_FOLDER` | env | — | read by nothing; `--help` still listed it; removed (`cl_screenshot_folder` replaced it) |
| `TF2VIEW_AUTOPLAY`, `TF2VIEW_CAMERA`, `TF2VIEW_PICK`, `TF2VIEW_MODEL_CULL`, `TF2VIEW_WARP`, `TF2VIEW_WINDOW_POS`, `TF2VIEW_WINDOW_SIZE` | env | dev/debug/CI | unchanged; `--help` marks the section "nothing a user needs" |
| `TF2VIEW_SETTINGS`, `TF2VIEW_STEAM_ROOT` | env | test seams (B497) | new |
| `TF2VIEW_SEEK_THROUGH` | env | dev/debug: ticks a `--shot` seeks through before its own (D214, slice 5) | new, 2026-10-13 |
| `TF2DEMOSALVAGE_GCOR_ONLY` | env | gate/tests | unchanged |
| `--autoplay`, `--first-person`, `--third-person`, `--tick`, `--spectate` | launch | per-run choice of what to open, not a setting | unchanged |
| `--hud` | launch | per-run; the persistent setting already exists (`hud_chosen` + picker) | unchanged |
| `--shot`, `--measure`, `--then-seek`, `--look`, `--zoom`, `--colours` | launch | dev/debug | unchanged |
| `+<cvar> <value>` | launch | Source's own per-run cfg override | unchanged |
| CLI (`tf2demosalvage`) options | launch | per-invocation; nothing persistent | unchanged |

~~Known limit: `+cl_game_folder <path>` on the command line does not reach discovery, which reads the cfg file; a
per-run folder is `TF2_FOLDER`'s job.~~ **Superseded (2026-10-05, B498):** discovery reads the LIVE
`cl_game_folder` (`SteamInstall.ConfiguredFolder`, pointed at the viewer's in-memory settings), so the precedence is
`TF2_FOLDER` > command line `+cl_game_folder` > cfg > Steam. That is Source's order: TF2's shipped `cfg/valve.rc`
runs `exec autoexec.cfg` and then `stuffcmds`, which executes the command line's `+` commands, so the later reader
sees the command line's value (read from shipped game data, `game-file cfg/valve.rc`). The caller asked for this;
the earlier note had filed it as `TF2_FOLDER`'s job, which made a Source-syntax launch option silently do nothing.
Also: a folder picked at startup reloads the player's config, and the menu's shortcut labels are now redone from
it (`ViewerMenu.ApplyBindings`); they had kept the keys from before the read.

## D211 — no known-protocol list: a header is checked against a floor of 11, and coverage is a report (2026-10-06)

**Trigger.** The overnight full-corpus superset failed exactly two tests:
`Container_EveryCorpusDemo_WalksCleanlyAndAgreesWithItsHeader` on the lcor ESEA POVs at protocols 18
(build 4735) and 19 (build 4743), because the test pinned `NetworkProtocol` to
`[11, 14, 15, 16, 21, 22, 24]`. Both files decode end to end (CLI trace and the decode fixes B488/B489
already made for them); only the list refused them.

**The owner, verbatim:** *"we shouldnt really need a 'known list' though should we? We know tf2 demos are
protocol 11+, and we dont really need to know anything else, other then how many of them we have covered,
but not having it listed somewhere should never keep it from being tested"*.

**So:** the container test asserts `NetworkProtocol >= 11` and agreement with its header, nothing else.
Which protocols have specimens is a fact in `docs/TIMELINE.md`, never a test gate. A decode branch gated
by a protocol RANGE is fine — that is the wire format; a closed set of accepted values is not. A grep of
`tests/`, `managed/` and `tools/` found no other closed set (the list was the only `ShouldBeOneOf` over a
protocol, and nothing in Core refuses or skips an unlisted protocol).

## D212 — the Oracle measurement boxes are gone; mutation and fuzzing run as scheduled GitHub Actions workflows (2026-10-08)

**Trigger.** Oracle disabled both measurement boxes (`mutation-box`: 3 OCPU / 18 GB, `fuzz-box`: 1 OCPU /
6 GB, 47 GB boot volume each) at the end of the free trial on 2026-10-08. All usage was inside Always
Free. Support was unreachable past an AI bot.

**Owner, verbatim:** *"all my stuff is public, and no I DONT WANT TO PAY AT ALL. the reason i dont put
my CC into oracle is because this CS is so bad, its pissed me off so much I dont even wwant to deal with
them anymore."*

**Decision.** Everything the boxes ran moves to scheduled workflows on GitHub-hosted runners, which are
free for a public repository. Paid hosting is not an option and is not to be proposed.

- `.github/workflows/fuzz.yml`: a Saturday `0 8 * * 6` schedule carries the long budgets (container and
  snappy 4 h, netmessage 2 h); the nightly run keeps the short ones. `netmessage`, `voiceopus`,
  `voicecelt` and `voicespeex` join the matrix; the voice targets also instrument `Audio.dll`, which they
  decode entirely inside (the Core-only run grew nothing).
- `.github/workflows/mutation.yml`: a weekly `projects` job covers Scene, Presentation, Rendering,
  Animation, Content and Audio.
- `build/run-measurements.sh`, `check-measurements.ps1`, `install-measurement-check-task.ps1`,
  `test-box-lock.sh` and `test-prune.sh` are marked retired and kept for reference. Nothing in
  `build/gate.sh` or `test.yml` depends on a box.

**Amended 2026-12-23: `fuzz-box` was not lost, and fuzzing runs in both places.** It was still up, and
its 16:00 cron had failed every day since 2026-10-29 (no `git-lfs` on the box, so the self-update's reset
failed). Offered removal as a duplicate of the workflow, the owner chose to keep it: *"i kinda wanted to
have both, because cant i stress this box longer and more?"* It gives ARM64 coverage and one 9 h
`netmessage` run a day, past a hosted job's 6 h limit. `mutation-box` is gone, and nothing may depend on
`fuzz-box`. Budgets and their measurements: `build/run-measurements.sh`, at the budget `case`.

**What is lost, measured 2026-10-08** (`dotnet test` on a hosted ubuntu runner after installing the TF2
dedicated server with SteamCMD, `.github/actions/tf2-server`; TF2_FOLDER at its `tf` directory). The
server is 15 GB (`tf` 14 GB), too large for the 10 GB Actions cache, so it is downloaded each run:
about 4-6 minutes, and the runner had 93 GB free afterwards. SteamCMD failed its first install on 3 of
4 parallel runners with "Missing configuration" and succeeded on retry. The server carries no
`tf2_textures_*.vpk` and no client models, and the runner has no OpenAL, Direct3D, Source SDK checkout or
native celt/speex/silk:

| project | tests | skipped | failed |
|---|---:|---:|---:|
| Presentation | 605 | 0 | 0 |
| Audio | 295 | 38 | 16 |
| Content | 1636 | 200 | 10 |
| Rendering | 1018 | 336 | 32 |

**Follow-up, same day: the environment was provided, not skipped** (coordinator decision: a test that
needs real data gets it; failures are never converted to skips). `.github/actions/test-env` builds the
native voice codecs with `tools/native-audio/build.sh`, installs OpenAL Soft with `ALSOFT_DRIVERS=null`,
clones `ValveSoftware/source-sdk-2013` to `SOURCE_SDK`, and fetches the one committed demo
(`z1800.dem`) a Rendering test reads. Remeasured:

| project | tests | skipped | failing | what remains |
|---|---:|---:|---:|---|
| Presentation | 605 | 0 | 0 | |
| Audio | 295 | 14 | 1 | `tf2_sound_misc_003.vpk` absent |
| Content | 1636 | 70 | 10 | `tf2_textures_*.vpk` absent |
| Rendering | 1018 | 186 | 31 | materials unresolved, `tf2_textures_*.vpk` absent |

Every remaining failure is client-only content: the dedicated server ships the archive directories but
not the data archives, and app 440 needs a logged-in account, which this project never uses. That is
the accepted known loss. Skips left are Direct3D (64+ in Rendering), Windows-only tests, diagnostics
marked to run deliberately, and tests that need a map the server lacks. No real defect turned up.
**Correction to the first draft of this entry:** a failing baseline does not abort Stryker; it logs
"N tests are failing. Stryker will continue but outcome will be impacted" and runs on. Baselines were
confirmed with dispatch runs mutating one small file per project. The Oracle box had the owner's full
install under `~/tf2-data`, so these projects' mutation scores are understated meanwhile: the failing
tests are failing against every mutant.

## D213 — no unit test opens a real demo (2026-10-11)

**Owner, in his words:** *"its breaking my rules using a real demo anyway, those are suppose to be unit tests are
they not? no unit test should ever use a real demo, at least not a full fledged 30+min long demo"*.

**What prompted it.** The Rendering suite's own gate run took 18.6 minutes (`rendering.trx`, 2026-10-11 00:41-01:00;
the figure may include contention from viewer captures taken at the same time, and is to be re-timed idle). In it
27 tests over ten seconds hold 739 of 1,117 seconds, led by real-demo face and trail tests at 30-114 seconds each
— one match demo and its map loaded per test, with no shared fixture. The same tests are part of why mutation runs
stopped finishing (`tests/STRYKER-NOTES.md`, "MutationHeavy"). When this was written, files naming a real demo:
Core.Tests 13, Rendering.Tests 12, Viewer3D.Tests 4, Presentation.Tests 3, Scene.Tests 1.

**The rule.** A test in a unit test project builds its state — `SyntheticDemo`, or the entity directly — or reads
a short authored specimen. A real recorded match belongs to `Corpus.Tests` and to probes. This is D38 applied
where it had been let slip, not a new principle: D38 already says a synthetic fixture is the stronger one and the
corpus keeps only what real bytes alone can prove.

**Maps and models, settled by the owner the same day:** *"real maps and models are fine, they actually load pretty
fast, but we shouldnt be testing them directly anyway, that is testing VALVES code not ours. but to test OUR code,
using the real model and map is fine i think. map would be the slowdown if there was one between the two, but we
cant fake a map so its stuck being used if we need to run its code through OUR code"*. So a real map or model is an
input to this project's code and never the subject of the test: an assertion about what the file holds is a claim
about Valve's data, which is a measurement or a probe (D38, D126). The output-level rule ("not done until an
assertion has read the output on real data", `CLAUDE.md`) is met with a real map or model in the unit suite, or
with a real demo in `Corpus.Tests`.

**Shared inputs, also the owner's, same day:** *"if theres a way to share the stuff and run parallel, then thats
what we should probably be doing"*. A loaded map, model or archive index is immutable, so one copy per assembly
(lazy and thread-safe, as `TimelineCache` already is for demos) serves every parallel test; only what a test mutates
stays per test. The unit suites are `Parallelizable(ParallelScope.All)` and stay that way.

**Not yet done.** The existing real-demo tests are not converted by this entry; each needs reading to choose its
synthetic equivalent (never a mechanical rewrite). `MutationHeavy` keeps them out of mutation runs meanwhile.

**Rendering.Tests, done 2026-10-11 (`test/d213-rendering`).** Four things, measured with one command
(`dotnet test tests/Tf2DemoSalvage.Rendering.Tests`, trx total and wall clock):

| state | wall | summed | total / passed / skipped |
|---|---|---|---|
| before, idle machine | 19 m 22 s | 1,163 s | 1080 / 1033 / 47 |
| the parallel policy alone, 3 workers (two runs) | 932 s, 942 s | 2,722 s | 1080 / 1033 / 47 |
| loads shared and every real-demo test converted, 3 workers | 372 s | 1,060 s | 1080 / 1033 / 47 |
| five report-only fixtures moved to probes, 3 workers (kept) | 336 s | 968 s | 1076 / 1029 / 47 |
| the same at 6 workers, tried and not kept (two runs) | 274 s, 272 s | 1,459 s | 1076 / 1029 / 47 |

- **It was never parallel.** The assembly had no `AssemblyTestPolicy.cs` — the file stayed in `Viewer3D.Tests` when
  these tests were split out (B184) — so the sentence above, "The unit suites are `Parallelizable(ParallelScope.All)`",
  was false of this one. Summed time equal to wall time was the evidence, and it was in every run's `.trx`. Scene,
  Animation, Presentation, Fonts and Logging have no policy file either and are not changed here.
- **Parallel without sharing bought a fifth.** Three workers each loading their own map and demo took 2.4 times as
  long per test. The time came out when the loads were shared: `SharedGame` (the archives and the game content, once)
  and `MapCache` extended to sprite lists and to the downloaded-maps folder, where seven fixtures each loaded
  `cp_process_f12` per TEST.
- **Fourteen tests opened a real demo and none does now** — nine fixtures' worth: the beam, three rope, two trail, the
  rocket puff, five face and two spy-tangent tests. Each is built from the entity as `moment-dump` (new probe) printed
  it, with the recording and tick named beside the constants, and everything after the timeline is production's. The
  five face tests and the two spy tests go through `DemoTimeline.ForPerformance` (new, internal: players, scenes,
  sounds, corpses) and the presenter's own `PlayerAppearances`, and reproduce the real recordings' printed numbers
  exactly (3,785 vertices for the medic; 4,168 / 1,824 / 2,548 for the scout; 8,105 at 1.791 for the soldier).
  Every one reddened under a sabotage of the code it tests. What they no longer say — that the timeline produces
  those entities from the wire — is `Core.Tests`' and `Corpus.Tests`' claim.
- **Five report-only fixtures became probes**: `dark-materials`, `shader-parity`, `world-culling`,
  `overlay-face-filter`, `overlay-quad-extent`. Eight more are listed with their fates in the branch's report.

The cost that remains is memory, not time: the test host peaks at 16.1 GB at three workers and 16.8-18.0 GB at
six, which is mostly one whole map per distinct `MapCache` request retained for the run. Six workers passed both
runs and saved a minute; three is kept for the margin under B185's 21 GB ceiling.

## D214 — the thin view regressed unguarded; the measure is DOMAIN REACH, held by a list that only shrinks (2026-10-12)

**What was found.** `Viewer3D`'s mutation score in CI is 8.47%: 4,355 mutants, of which 2,153 are compile errors,
1,178 have no coverage, 710 were tested and 159 killed. Behind it: `Tf2DemoSalvage.Viewer3D.csproj` references Core,
Content, Scene and Audio directly, and `MainForm.cs` imports `Content.Assets`, `Content.Bsp`, `Core.Scene`,
`Core.Text`, `Scene.Hud` and `Scene.Prediction` — so every fix placed in the form compiled. Five implementer reports
in one week said "the MainForm call site is untested wiring", and each was merged.

**The owner, in his words:**

> "mainform is suppose to be a thin view already isnt it?"

> "fuck no, we did get it to be thin, we spent days on it, when i realized the MVP wasnt being followed, fuck i
> thought i had a hook for this already, but we need one"

**A correction, both positions.** The coordinator first measured LINES — `MainForm.cs` was 7,227 on 2026-08-24, 4,266
on 08-26 after the D90 thinning, 10,162 now — and wrote a no-growth hook on that. The owner overruled it:

> "the line number should groww though, thin view is about domain logic, not lines of code"

> "when we add options to the winforms skeleton, its obviously going to groww"

So size is no measure in either direction: a view grows with every menu and option it rightly owns, and a short view
can still know the domain. (D90's own record says the same — *"the line count isnt a actual target… the line count is
just a smell"* — and the line hook was the smell mistaken for the target a second time.)

**Decided.**

1. **The measure is domain reach**: the types and members the built view assembly uses from the domain assemblies —
   Core, Content, Scene, Audio, and with them Animation and GameSystems. Presentation and Render are where behaviour
   goes (D90's table) and are not counted; nor are Fonts and Logging.
2. **It is held by a test and a list that may only shrink.** `ThinViewConformanceTests` reads the assembly's metadata
   and requires it to equal `tests/Tf2DemoSalvage.Viewer3D.Tests/thin-view-domain-reach.txt` exactly: a use that is not
   listed fails, and so does a line no longer used. A hook guards the list against additions.
3. **The end state is the list empty and the project references removed**, so that the compiler enforces D90 and
   neither the test nor the hook is needed.
4. **Order:** *"we release beta 42 then go into the refactor"*. Parity work is paused for it. The first branch builds
   the instrument and the guard and moves nothing; the slices that follow are sized by the reach table (B540).
5. **A report that says "untested wiring in MainForm" is not mergeable.** Behaviour goes in Presentation, Scene or
   Render with tests; the view gets one call.

**Why now is the good time**, the owner again: *"still glad we found it now and not when we were 'finished' and trying
to change the frontend to dear ImGUI"*.

**Why a list and not a count.** A count lets one domain use be traded for another. The list names each, the test's
failure names the method that added it, and a line can leave only by the view no longer needing it.

**Where it stood when the list was first taken** (beta.42, `12034eda`): 1,025 entries — 263 types and 762 members —
of which Scene 678, Core 241, Content 75, Animation 16, Audio 15, GameSystems none. `MainForm` uses 758 of the 762
members; `ViewerMenu` 8 and `Program` 2, some of them the same ones.

**What the slices added to the rule, 2026-10-12** (the counts after each are B540's):

- **A `tests/Tf2DemoSalvage.TestSupport` project**, directed in the slice 2 brief; no reason was given with it, and
  the one the work supplies is that point 5 cannot be met without it. A presenter that reads a `DemoTimeline` needs a
  timeline a test wrote, `SyntheticDemo` lived in Core.Tests, and a test project referencing another imports its
  fixtures and breaks the per-project counts the gate holds. This does not reverse the earlier choice to keep
  `GameInstall` in `SdkReference` rather than start a test-support project: `SdkReference` references no production
  assembly, by design, and these writers need Core and its internals.
- **A presenter the view calls is signed in types the view already holds**, because a callee's signature is a
  `TypeRef` in the caller (B540). So a presenter has two entries where it needs a narrow seam for its tests: the one
  the view calls takes the concrete type (`EntityModelSet`, `Device3D`, `LoadedMap`), and an internal one takes the
  interface or the data (`IPosedEntities`, `IDecalUpload`, a record of what the map holds).
- **A helper two presenters share stays in Presentation while the view still calls it**, though D92 sends it to the
  model layer: moved to Scene with the view still naming it, it would add a line to a list that only shrinks.
  `BulletStrikes` is the case; it goes down when its last view caller does. *Slice 4:* the last caller went, and it
  still cannot move, because NAMING it is enough — the view constructs it and clears it, as the one place the four
  presenters that share it are made. It goes down when something other than the view owns those four.
- **What one presenter needs of another, the view hands over as a delegate** (slice 3): the map's light walk
  (`DecalEffects.WorldOf`) to the light styles and the impacts, and a style's value (`LightStyleEffects.Scale`) to the
  impacts. A presenter that called a sibling would be the sideways reach D92 forbids; a delegate of `LoadedMap` or
  `int` adds nothing to the view's list.
- **A part of a frame that is its own seam stays in the view as a callback** rather than being dragged along:
  `FrameParticles.Build` is handed `BuildEffectEntities` (beams, trails, ropes) and calls it where `DrawParticles`
  did. It leaves with its own slice — which was slice 4, as `EffectEntities.Build`, behind the same callback.
- **Behaviour that ends in an existing presenter's own call goes INTO that presenter, as a second file of it**
  (slice 4): the client's own sounds each end in `SoundPresenter.Emit`, so they are `SoundPresenter.ClientSounds.cs`
  and the class is `partial`. A second sound presenter would have called the first.
- **A value the old code asked for last is handed over as a delegate, not a value** (slice 4): the target ID's
  first-person camera sat behind five cheaper guards, and a record field would have computed it every frame.
- **The composition is a presenter's, in D92's shape** (slice 5): `FramePresenter` constructs the parts the window
  constructed, runs them in order, and owns what a seek rebuilds and the HUD beside them. The window holds the one
  object and hands it records of what a window knows (`ViewFrame`, `OverlayFrame`) and, for what the old code read at
  its own moment, questions (`HudWindow`). No container was added: an owner that constructs its parts is the whole
  mechanism.
- **A part its owner calls takes the interface it asks, not the concrete type** (slice 5). The parts took `Device3D`
  only because the view called them and a callee's signature is the caller's `TypeRef`; once an owner in Presentation
  calls them, each takes its Scene interface, and only the owner's public entry names the concrete device.
- **What two presenters share goes down the moment the view stops naming it** (slice 5): `BulletStrikes` is Scene's
  now, with its tests, as D92 said it should be and the list had forbidden since slice 1.
- **A proof that needs a capability the viewer lacks gets an instrument first, in its own commit** (slice 5):
  `TF2VIEW_SEEK_THROUGH` exists because one `--tick` is only ever a seek from the start, so nothing headless could
  show a seek back. The baseline is taken with the instrument in, so before and after differ only by the move.
- **What a load fills has one owner, and the load is its method** (slice 6): `LoadPresenter` constructs the model
  set, the sound cache, soundscape and presenter, the moment scene and presenter, the frame presenter, the level's
  systems and the demo's, holds the four things a load assigns (the demo, its timeline, the install, the map), and
  runs the load on the threads the window ran it on. It is the frame presenter's owner and not its peer, because a
  load tears down and fills what the frame draws from.
- **What the moved code reached into the window for is an interface, one member per reach, called at the same
  moment** (slice 6, `ILoadView`): the marshal, the status line, the progress display, the device's world, the
  projection, the camera for the demo's kind, the countdown. No member takes or returns a domain type — the window
  asks the owner for the demo when one runs — so implementing it adds nothing to the list.
- **A load's proof is its LOG, cut to what two runs of the old code repeat** (slice 6). A paused frame is the same
  whether the load ran in order or merely finished. Each baseline is run twice first; what the two disagree on is
  named and removed (duration thresholds), compared as a set (parallel workers) or masked (durations), and
  everything else is compared line for line in order.
- **A device goes to the owner of what uses it, and the window keeps only what it alone knows** (slice 6): the sound
  device sits beside the sound presenter it plays for, and the window's sound step hands over the listener's camera
  and eyes as two questions. An assembly the view no longer names (Audio, Animation) is a reference that can come
  out.
- **The camera's mode has one owner, and the lock on a point-of-view demo lives where the mode changes** (slice 7):
  `CameraPresenter` holds the requested mode, the spectator and the free camera, and `RefusedByTheDemo` is asked
  inside the three methods that can change the mode — so D128 and D188 are a property of the owner, not of each
  key handler remembering to ask. The window passes raw input (a notch's direction, a drag in pixels, the flight
  input's reader, an action already resolved through the bindings) and its tick and shape (`CameraWindow`).
- **The window's composite presenter is named for the role D92 gives it** (slice 7): `ViewerPresenter`, which was
  `LoadPresenter` while a load was all it owned. It constructs the frame presenter and the camera presenter and
  holds what both read; the window holds it and nothing it constructs. `ILoadView` and `ICameraView` are what two
  of its concerns ask of the window, and stay two interfaces.
- **An input that is consumed by being read is handed over as its reader** (slice 7): flight's `Intent` loses its
  impulse bits on a read, so the camera is given the function and reads it once, only in the free camera — the
  window cannot read it at the wrong time because the window no longer reads it.
- **The device goes behind an interface, and the Scene reference leaves: the owner's decision, 2026-10-13.** Slice 7
  ended on a question a move could not answer: the window passes `FreeCamera`, `ModelInstance` lists, `IWorldUpload`,
  `IModelUpload`, `VguiDrawList` and `LoadedDemo` through to the device, so it names them while it is the one calling
  the device. Two options were put to him: (1) the composite presenter drives the device through an interface of its
  own, the view names no Scene type, and the Scene reference leaves the csproj; (2) accept those types as the view's
  vocabulary and keep the reference. His answer, as the coordinating agent relayed it: *"1 true thin view"*. No
  reason was given beyond those words. Slice 8 is that: a settings owner, a playlist owner, the frame records
  filled by the presenter, the device behind `IViewerDevice`, and then the three references out.
- **The end state, 2026-10-13: the view reaches nothing, and three tests hold it — not the compiler.** The plan above
  said removing the project references would make the compiler enforce D90. It does not: the domain assemblies
  still arrive through Presentation and Render, so a `using` compiles, and they cannot be shut out because the
  view uses `Device3D`, which implements Scene's interfaces. `ThinViewConformanceTests` asserts the assembly's
  reach is empty, the csproj names no domain project, and no code line of the view's sources names a domain
  namespace — the last of which also sees an inlined `const`, the one thing the reach instrument read as zero
  while it was still there (B540, slice 8).
- **The device is handed over by its concrete type, once** (slice 8): `AttachDevice( Device3D, … )`. Presentation
  references Render, so the entry may name Render's device; a Scene interface as the parameter's type would have
  been a Scene type in the view's signature table. Inside, the presenter drives it through `IViewerDevice`.
- **A value carried between two frame stages stays an argument, even when the carrier must not name it** (slice 8):
  `FrameOverlay` is an opaque struct around the draw list, so the window passes it from `BuildOverlay` to `Draw`
  without a field in between (B193, B196).
- **Reach at zero is necessary and was not sufficient; the window holds one session** (slice 9, 2026-10-13). The
  owner asked: *"are you sure thin view is fully closed, and wont ever be made fat again?"* The coordinating agent
  relayed that he approved an audit of the view for behaviour the reach count cannot see; no further reason was
  given. The audit found the idle loop, the frame's steps, the capture and measurement runs, the key dispatch and
  the render switches still in `MainForm`, written over Presentation objects it held. They are `ViewerSession` now,
  the window is `IViewerWindow` and `IIdleHost`, and a fourth conformance test holds the mechanism that made it
  possible: no view type has a field holding a class or interface of Presentation, Render or the domain, except the
  session. That rule is sound and is not complete — a decision made in locals between two session calls passes it —
  and the rules that would have been weak (a branch count, a ban on arithmetic, a pinned list of callable members)
  were judged and left out rather than added (B540, slice 9).

## D215 — the UI suite uses no real input where the control can be driven without it (2026-10-13)

**Owner, in his words:** *"i cant even move the mouse while the ui is running or it fails, that doesnt work, tests
whould not be using the real mouse unless they have to, like no other option"*, and on which call it was: *"its
the mouse.click, flauis click moves the mouse yes, and is a real click yes, but it moves and clicks in one thing, I
cant and havent been able to fuck those up, but using asseccability stuff would be better"*.

**What prompted it.** The viewer UI suite takes about seven minutes and `ViewerApplication.Click(element, what)`
took the foreground, waited, and then clicked the real mouse at the element's centre. A hand on the mouse or a
focus change in that gap put the click somewhere else, so the owner could not use the machine during a run.

**The rule.** A control is driven through `ViewerApplication.Activate`: no cursor, no key, no foreground demanded.
Real input is kept for what has no other route, goes through three named helpers grouped in one region of
`ViewerApplication` (`RealClick`, `PressRealKey`, `TypeRealText`), and each call carries a comment saying why.

**Two things measured on the way that changed the shape** (both 2026-10-13, both on the owner's machine):

- **A button is sent a posted `BM_CLICK`, not the invoke pattern.** The invoke of a WinForms button runs its click
  handler inside the automation call. When the handler opens a modal dialog the call does not return, and while it
  is outstanding the viewer answers no other automation request — running the invoke off the test thread, the
  shape first built, changed nothing, and all eight tests in the run fell with `0x80131505`. A posted message is
  handled from the viewer's own loop; `ButtonBase` turns it into `PerformClick`. It is not a UI Automation pattern.
  It is the route that moves no cursor and needs no foreground, which is what was asked for.
- **A WinForms menu that opens brings its form forward.** Expanding a menu through the pattern sends no input, and
  the viewer still held the foreground afterwards. So a menu needs nothing from the desktop and does take the
  foreground from whoever had it; a button press takes neither. The test holds the button to both and the menu to
  the cursor only, and says so.

**What remains real input, and why:**

| What | Where | Why no other route |
|---|---|---|
| Left click on the viewport | `FirstPersonUiTests`, three tests | a raw Direct3D surface with no pattern; the mouse binding is the subject (B145) |
| F11, Escape | `ShellUiTests`, `MapFullScreenUiTests` | the key binding is the subject, and full screen hides the menu a pattern would need to leave it. `MapFullScreenUiTests` enters through the View > Full screen item (F11 is that item's own shortcut) and keeps only Escape to leave |
| SPACE | `ViewerSession.PressSwitchCameraMode`, every caller | the binding reaching the window is the subject |
| Home, End | `TransportUiTests` | which control hears the key is the subject |
| Enter on a playlist row | `ViewerApplication.LoadFromPlaylist` | a WinForms list row's invoke only focuses it and raises no `ItemActivate` |
| A path typed into the common file and folder dialogs | `ExportCompileUiTests.FillDialog`, `GameFolderUiTests.Choose` | on the CI runner the file dialog saved its default name when the box was set through `ValuePattern` (`docs/memory/a-uia-expanded-menu-eats-later-keys.md`); a local pass cannot show otherwise, and the folder box is the same dialog, unmeasured |

B216 stands: a modified shortcut such as Ctrl+R still cannot be driven.

**Moved off real input:** the three Export and Compile button clicks, the File and View menu clicks and the TF2
folder item in `GameFolderUiTests`, the screenshot key in `FirstPerson_TheCapturedFrame_IsAViewRatherThanASurface`
(the View menu item instead; the key is not that test's subject). `ViewerApplication.Focus`, which fell back to a real click on the window and had no caller, is removed.

**Diagnosed inline with the owner, 2026-10-13: two test faults, neither one full screen, and one viewer question
filed as B541.** (1) The readout: `CFPSPanel` becomes visible in `OnTick`, which `AddTickSignal( panel, 250 )` runs
every 250 ms and `VguiTools` ports, so the readout can lag the setting by a quarter second. The test captured once;
the old mouse click took longer than a tick and a UIA invoke does not (185 ms in the failing run). It now captures
until the white count rises. Full screen was a bystander: which fixtures ran first only moved the timing. (2) Run
first in a session, the full-screen test acted on "map built", which is seconds before the opening seek lands; the
shared viewer then sounded no footstep at the opening tick and `PausedSoundUiTests` lost its control, twice. It now
waits for `opening state applied`. The owner saw it on screen first: *"it went full screen before the map/models
fully loaded"*. With both fixed the five fixtures pass through the menu item, so F11 left that test again. Two
relays of the owner's observations by the lead were misread on the way and retracted; diagnosing a UI test is done
inline for that reason (`docs/memory/steerable-work-is-done-inline.md`). The evidence as first recorded:

With `MapFullScreenUiTests` entering full screen through View > Full screen, `PositionReadoutUiTests` failed
twice in the full suite (362 == 362 white pixels) and once in a run of the five fixtures from `MapFullScreen` to
`PositionReadout` (255 == 255); with F11 the full suite passed. What the viewer's own log and captures show for the
failures: the full-screen teardown did leave full screen (`Escape reached the form`, then `full screen off` at
984x551); the readout test ran windowed and paused; `cl_showpos 1` was logged; and the two captures either side of
it were byte-identical, a whole frame with its HUD and no readout. It did not reproduce with only the two fixtures
(285 -> 820 entered during the load, 255 -> 820 entered after it). A stuck full screen and stranded menu mode are
both ruled out by that log.

**A fixture that changes the shared window puts it back or fails.** `ShellUiTests` and `MapFullScreenUiTests`
record the window's bounds at setup and call `ViewerApplication.RestoreWindow` at teardown, which throws when the
bounds do not return. The two teardowns it replaces waited ten seconds for the window to shrink and carried on
either way, so a window left full screen failed whichever fixture came next.

**Binding `cl_showpos` — the owner, 2026-10-13**, on how a user flips it in full screen, where there is no menu and
no console: *"I think as long as we let it get bound its fine, tf2 does, but we dont need to make it a stock
binding"*. No default key is added by this decision (the action already carries `CTRL+p` from the project's own
every-action-has-a-key rule). What a config can do today, measured on `ConfigConsole` with a throwaway test:

| Form | Result |
|---|---|
| `bind x cl_showpos` (the bare name) | works: raises the position readout action on each press |
| `bind x "cl_showpos 1"`, `bind y "cl_showpos 0"` | **gap**: the value lands in the console's ConVar table and no action is raised; the readout reads `ViewerSettings.ShowPosition`, which nothing updates from that table |
| the owner's own toggle shape — `alias t "ton"`, `alias ton "+showscores; cl_showpos 1; alias t toff"`, `alias toff "-showscores; cl_showpos 0; alias t ton"`, `bind tab t` | the script runs correctly (alias calling alias: yes; an alias redefined from inside a running body: yes; several commands in a body: yes; a bind to a plain alias: yes; the scoreboard goes down and up on alternate presses) and `cl_showpos` reaches the table as `1`, `0`, `1` — **the same gap**: it never reaches the readout |
| `bind x "toggle cl_showpos"`, `bind x "incrementvar cl_showpos 0 1 1"` | **gap**: neither command is implemented; skipped in silence (**closed 2026-10-14**, below) |

The gap is one thing: a client ConVar set by a command at run time is stored and not applied. Not built here.

**Closed for `name value`, 2026-10-14** (branch `fix/convar-applies-at-run-time`). A ConVar set by a command a key
runs is raised as `ConfigConsole.ConVarSet`, and the session hands it to `SettingsPresenter.SetConVar`, which applies
it through `ViewerSettings.Set` — the same `Parse(…, onto:)` the `+name value` launch option now also calls. So rows
two and three above now work for every ConVar `ViewerSettings.Parse` reads (`cl_showpos`, `cl_showfps`, `mat_*`,
the crosshair, the HUD's `ConVars` lookup…), saved to no file, as a launch option is. A config line read at load
is NOT applied this way: `ClientConVar` keeps the viewer's own settings over the TF2 configs, and that order is
unchanged. **The second copy is kept, not removed**: removing it means every reader of `ViewerSettings` reading a
ConVar table instead, a rewrite of the settings record, its writer and its menu, out of this branch's scope.
Held by `ConfigConsoleConformanceTests.KeyDown_TheOwnersSelfRewritingToggle_…`, `…TwoKeysBoundToSetAndClear_…`,
`Load_ACvarLine_AnnouncesNothing` and `SettingsPresenterTests.SetConVar_ShowPositionAtRunTime_…`; suppressing the
event reddened the first two, a no-op `SetConVar` the last. No output-level (UI) assertion yet: it needs a key press
into the viewer, the input path B542 is about.

**`toggle`, `incrementvar` and `multvar` remain a gap**: engine commands in closed `engine.dll`. What the binary
gives by string alone: `Usage: incrementvar varName minValue maxValue delta`, `Usage: multvar varName minValue
maxValue factor`, `multvar without a varname`, and `toggle`'s help `Toggles a convar on or off, or cycles through a
set of values.` (the two usage strings are referenced from `FUN_1801a7fe0` and `FUN_1801a8bc0` in the `tf2engine`
project). The wrap/clamp rule and the missing-ConVar behaviour need those functions read, which was not done.

**Closed, 2026-10-14** (branch `feat/toggle-incrementvar`). The lead read the three from x64 `engine.dll`
(`tf2engine`): `incrementvar` FUN_1801a7fe0 (5 tokens exactly; float current + delta; above max wraps to min, below
min wraps to max, equal keeps; executes `"%s %f"`), `multvar` FUN_1801a8bc0 (same arity; current * factor; above max
clamps to max, `<=` min clamps to min; `"%s %f"`), `toggle` FUN_180177cd0 with validity FUN_180176f20 — addresses of the build read then; in build 1007 `incrementvar` is
FUN_1801a9920, `multvar` FUN_1801aa500, `toggle` FUN_180179390 and its validity check FUN_1801785e0 (B823 review 3) — (unknown cvar
refused; bare `toggle name` flips the INT value; with values, an exact byte compare of the STRING value picks the
next, the first on the last or on no match). `ConfigConsole` turns each into the `name value` it executes and sends
that through the same `SetConVar`/`ConVarSet` path, so it applies as above. An unset cvar's current value is its
declared default. The engine's console
messages (usage, not found, `%s = %f`) are not reproduced, since the viewer has no console. Held by the
`ConfigConsoleConformanceTests` `KeyDown_IncrementVar_…`, `…MultVar_…`, `…Toggle…` and `…MalformedOrUnknownCvarCommand…`
cases; making incrementvar clamp at max reddened two, wrapping at equality to min one, and a numeric toggle compare two.

**The second copy removed, 2026-10-14** (branch `fix/one-convar-store`; owner, after the one dead press was
explained: *"yes fix it now"*). In Source a ConVar's value IS the setting, read and written by console and UI alike,
so the console now reads its current value from the viewer's settings: `SettingsPresenter.Attach(console)` hands it
`ViewerSettings.ConVarText` and subscribes `ConVarSet`, and the console keeps no copy of a ConVar `ViewerSettings`
implements (`ViewerSettings.Implements`). Its own table remains only for ConVars the viewer does not implement, which
a TF2 config may still set and a bind read. The rendering rule, in `ConVarText` beside `Set`: the string last
written while it still means the current setting (the engine keeps a cvar's string as set, and `toggle` compares it
byte for byte), else the setting as the engine's `SetValue` would store it, `%d`, `%f`, or 1/0 for a switch — so the
menu's position readout reads `"1"`, as `cl_showpos 1` leaves it. Found on the way: an integer setting ignored every
`incrementvar`/`multvar` set, because `"1.000000"` failed an int-only parse; it is now read as `GetInt` reads it, the
float's integer part. Held by `SettingsPresenterTests` `Toggle_AfterTheMenuTurnedThePositionReadoutOn_…`,
`Toggle_WithValuesAfterTheMenuSetOne_…`, `Menu_AfterAKeyTurnedThePositionReadoutOn_…`, `IncrementVar_FromAMenuSetValue_…`
and `Toggle_AConVarTheViewerDoesNotImplement_…`; restoring the console's own read reddened the first, second and
fourth, and restoring the int-only parse the fourth.

**Held by** `ViewerApplicationActivateUiTests`: another application is put in front, the cursor position is read,
a transport button and a menu item are driven, and the cursor must be exactly where it was while the control's
effect has happened (for the button, the other application must still hold the foreground too). Putting the old
`Mouse.Click` back at the top of `Activate` reddened both on the cursor position.

## D216 — the menu strip leaves stranded menu mode through WinForms' own internal switch, by reflection, until .NET 11 (2026-10-14)

**Owner, in his words**, offered reflection, a longer hunt for a public route, or putting a real mouse click back
in the tests: *"reflection i guess"*. And on the runtime: *"we willl update to 11 when it comes out io think, unless
theres a reason not to"*.

**What it is for.** B542: after UI Automation picks a menu item, WinForms 10 stays in keyboard menu mode with the
strip not focused, so every later key goes to the strip and SPACE opens the title bar's system menu. No public call
leaves that state (B542 lists what was tried). `ToolStripManager.ModalMenuFilter.InMenuMode` and `ExitMenuMode()`
are the state and the exit; both are internal.

**The decision.** `ViewerMenu.ViewerMenuStrip` reaches the two by reflection, once, into delegates, and asks between
messages (`Application.Idle`): menu mode on, no menu open, and nobody on the bar (the strip focused and visible)
means leave. One `#pragma warning disable S3011` covers the three reflected members and says why. This is the one
place the project suppresses an analyzer for something that is not a false positive, on the owner's word.

**What it costs.** A WinForms update may rename either member. Then the delegates are null, nothing is done, and
the UI suite's key tests that follow a menu item fail and say where the key went (`key X sent to MainMenu`).

**When it goes.** At the move to .NET 11, whose WinForms is recorded as leaving menu mode itself on `WM_KILLFOCUS`
(`docs/memory/a-uia-expanded-menu-eats-later-keys.md`; not re-read in Microsoft's source for this entry). Confirm
that first, then delete the reflection, the pragma and `LeaveStrandedMenuMode`'s Escape pair with it.

## D217 — the timeline is to become checkpoints plus decode-forward; the first step shares what does not change (2026-10-14)

**Superseded by D283 (2026-12-08):** the whole-demo timeline and its checkpoint windows give way to a streamed player
with small snapshots.

**Owner, in his words:** *"we need to have the whole thing for scrubbing, but not the whole thing as the whole thing
i guess idk, the reason we preparse was to be able to scrub"*. He accepted full-state checkpoints every few seconds
plus the demo's own bytes between them — a seek restores the nearest earlier checkpoint and decodes forward — and a
scrub between checkpoints taking up to ~100–200 ms: *"yea thats fine"*. Goal: memory ~1x the file plus checkpoints.
A seek must still produce exactly the state playing to that tick produces (B527, B438, B449).

**Measured first** (`timeline-holders`, which releases each field and must sum to the total — it closed within 2 MB):
f12, 58 MB, timeline 2,948 MB = frames 1,498 (an 800-byte `ScenePlayer` per player per frame), prop keyframes 856,
soundscapes 281, everything else ~300.

**Why not checkpoints yet.** `DemoTimeline.BuildTimeline` is one forward pass carrying ~60 locals (feeds,
per-player dictionaries, tracks) beside `NetDecodeState` and the entity table, then post-passes (`Backfill`) that
rewrite earlier frames; and every consumer reads random-access lists (`Frames`, `Props`' keyframe histories,
`Sounds`). Checkpointing needs that state snapshot-able and those readers windowed — a larger change than one evening,
and not one to make without the equivalence harness first. Interpolation by changetime and the post-passes are where
a resumed decode could silently differ.

**What this step did, with no answer changed** (`timeline-fingerprint` hashes every frame value and `SoundscapeAt` at
every frame tick: identical before and after on f12, rgl-pug-2026-08-10-pov and movement-test-pov-cp_process):
- Soundscapes keep one sample per tick, the last — the only one `SoundscapeAt` can return (B544 for whose it is).
- `ScenePlayer`'s rarely-changing members moved to `ScenePlayerDetail`, a reference the timeline hands the next frame
  whenever every value is equal (the B433 `SameAsBefore` pattern). `Velocity` and `Movement` stay inline: `player-churn`
  measured them changing on 75% and 92% of f12's player-frames.
- f12: 2,948 → 1,981 MB. rgl-pug: 2,422 MB after (keyframes 1,199, frames 824).

**Next, by the same measure:** prop keyframes (`ScenePose`, 336 bytes each) are now the largest holder, then the
checkpoint design above.

**Owner, 2026-10-14, how this should work.** He asked how video editors seek without holding the raw footage. The
answer recorded: keyframes plus decode-forward, an index, and a cache near the playhead — our pre-parse becomes the
encoder that inserts the keyframes. On `BuildTimeline` having to be made resumable for that, in his words: *"it should
have been, but thats fine we fix it now"*.

**Second step, prop keyframes, with no answer changed.** `prop-churn` (new) counted which `ScenePose` members change
between a track's consecutive keyframes on f12: X and Y 71%, Z and yaw 43%, pitch 23%, roll 6%, and nothing else above
1.3%. `PoseKeyframes` now stores position and angles inline and shares the rest with the keyframe before whenever every
value in it is equal, lists element by element; the track's repeat test compares against the pose last GIVEN, so it keeps
its by-reference answer. `ScenePose` itself is unchanged, so no reader or constructor moved.
- f12: 1,981 → 1,235 MB (keyframes 856 → 108). rgl-pug: 2,422 → 1,401 MB (keyframes 1,199 → 175). Frames, 812 and
  823 MB, are now the largest holder.
- `timeline-fingerprint` now hashes every track's keyframes too (it did not before, so the first step never proved
  them); identical before and after on f12, rgl-pug-2026-08-10-pov and movement-test-pov-cp_process.
- **Found on the way, not changed:** 310,948 of f12's 1,492,310 stored keyframes (21%) equal the one before in every
  value. The repeat test compares lists by reference and the timeline builds fresh lists, so they are kept. Collapsing
  them would move `AppliedAt`/`HeldUntil` indices, so it waits for the checkpoint work rather than riding on this.

**An ADDITION above the engine, kept: the first-stated team and class (2026-10-14).** `Backfill` gave a player sighted
before `CTFPlayerResource` mentions them the earliest team and class the demo ever states. The engine has no such thing:
`C_PlayerResource::GetTeam` (`c_playerresource.cpp:172`) returns `m_iTeam[iIndex]` as received, so TF2 shows that player
unassigned until the resource says otherwise. Asked whether to drop it for parity, the owner kept it, in his words:
*"it seems like something smalll we can do a whatbove what tf2 does"*, and *"i dont really mind a divergence if its a
added feature, we cant drop anything valve does, adding to it to be better is OK, but can come with own problems down
the road,, because theres probably a reason valve doesnt do it"* (`docs/memory/an-addition-above-valve-is-allowed.md`).
- **Open question, not answered:** why Valve does not do it. The client plays a demo forward and cannot see a value
  before it arrives; whether there is a reason beyond that (a team that is genuinely unassigned at first, a class
  chosen after the first sighting) is unknown.
- **Shape since D283 (2026-12-21):** the walk ahead (`DemoPlayback.WalkFrame`) records each player's first statement in
  `FirstStatedRoster`, and `DemoMoments.PlayersInto` fills a drawn player from it. Until the walk has passed the statement
  the player is drawn as TF2 draws him. The HUD reads the client directly and stays TF2's. Held by
  `PlayersInto_PlayerEntersBeforeTheirTeamIsStated_ReadsTheFirstStatedTeam`.
- **The timeline's shape, gone with it:** `Backfill` rewrote finished frames after the pass; then `TimelineFrames` filled a
  frame from the table when it was read.
- Output identical: `timeline-fingerprint` hashes unchanged on f12, rgl-pug-2026-08-10-pov and
  movement-test-pov-cp_process. **But the control says that proves little:** with the table disconnected the three
  hashes are ALSO unchanged — none of those demos has a player sighted before a stated team or class — so the fill is
  held by an authored demo instead (`FirstStatedRosterTests`, which reddens when the table is disconnected or fed only
  the final frame).

**The builder is resumable (2026-10-14).** `BuildTimeline` is now `DemoTimeline.Builder`: what were its ~90 locals are
fields under the same names, `Run(commands)` is the old loop body unchanged, `Finish()` the post-passes. The body keeps
its old indentation so the diff shows only the move; a whitespace-only reindent is a separate pass. Sonar's S3398 then
asked for every helper only the pass calls to move inside the class; they are wrapped in place as `partial` pieces of
`Builder` rather than moved, for the same reason.
- **Snapshot and resume.** `Builder.Snapshot()` copies the pass between two commands; `Builder.Resume(snapshot)`
  continues from it. The output lists (frames, sounds, soundscapes, director shots, view and user commands, acks,
  ConVar history, viewmodels, fog, game events, user messages, choreography, finished corpses) are not copied: each is
  only appended to or has its LAST element replaced, so a snapshot keeps its count and last element and a resume cuts
  the live list back to them. Everything else — the entity table, the decoder's baselines, the feeds, every
  `ScenePropTrack` — is deep-copied by `StateCopy`, one reflection copier that keeps the graph's shape (a track in both
  the slot map and the track list stays one track) rather than a hand-written `Clone` on twenty types, each of which
  would have had to agree on that sharing and would silently miss a field added later. **This departs from the plan of
  a clone and a test per type**: the copier has its own tests, and the snapshot-then-resume equivalence holds the rest.
- **Equivalence, synthetic (D38):** `TimelineBuilderSnapshotTests` snapshots after EVERY command of three authored
  demos, lets the live builder run on, resumes, and requires the straight build's `TimelineFingerprint`. It reddens
  when the snapshot shares instead of copying, when the marks are not restored, and when the copier loses identity or
  copies shallowly. Restoring the last element's VALUE cannot be told from replaying it — replay is deterministic — and
  is kept because it is the exact state.
- **Equivalence, real demos:** the `timeline-resume` probe cuts at half way and compares fingerprints, identical on all
  three: movement-test-pov-cp_process (after 7,032 of 14,064 commands), rgl-pug-2026-08-10-pov (150,770 of 301,541)
  and f12 (48,298 of 96,596), each over the full value count (8.9 M, 1.22 G, 1.21 G).
- `TimelineFingerprint` moved into Core so the probe and the test share one hasher.
- The refactor alone: `timeline-fingerprint` identical on f12, rgl-pug and movement-test.
- **Cost, not yet paid down:** a snapshot deep-copies every track and its keyframes, so it is as large as the
  timeline's track half; checkpoints every few seconds need the tracks windowed first (step 3).

**Review of 3d3f5457, and what it found wrong (2026-10-15).** Three reviewers and the coordinator, every point checked:
- **`choreography` was marked as tail-only and is not**: a run's stop is written at `FindLastIndex` by entity, behind
  later runs. A resume stopped part-way inherited the live run's later stop — a scene reported stopping in the future.
  The full-replay test could not see it, because replaying to the end rewrites the same value. It is now deep-copied.
  The test resumes at EVERY cut and stops at EVERY later command against a straight build stopped there, on a new
  authored demo (`DemoOfScenes`: two scene slots, a stop behind the last run, two packets on one tick contending
  soundscapes); it reddened on the old marking before the fix.
- **The invariant is enforced, not commented**: the marked lists are `TailList<T>`, which throws on any write that is
  not an append or a replacement/removal of the last element.
- **`Finish` re-timed and re-sorted `sounds` in place**: it now works on a copy. And the marked lists are handed to the
  returned timeline, so **a resume after `Finish` is refused** (a lease shared by a builder, its snapshots and their
  resumes), as is a second `Finish`.
- **Back, then forward, was silently wrong.** Resuming an earlier snapshot cuts the shared lists; marks can cut but not
  restore, so resuming a later snapshot afterwards left a gap (S1 at 100 frames, S2 at 500 gave 101). Resume now refuses
  when the lists no longer reach the snapshot; forward-then-back is exact, and back-then-forward works once the run has
  walked past the later snapshot again. **This is the checkpoint seek pattern, so step 4 cannot be built on marks**: a
  checkpoint must own its output since the one before, or the output must be produced per window — step 3.
- **The fingerprint was narrower than claimed** (frames, `SoundscapeAt`, keyframes only). It now hashes every other
  public collection of the timeline by name — events, director shots, scenes, ConVar history, fog, viewmodels, sounds,
  corpses, effects — and refuses a span-typed member rather than skip it.
- **`StateCopy`** throws on a multi-dimensional array of references instead of a silent shallow copy; shares a
  `ReadOnlyMemory<T>` and what it views; and shares everything reachable from the schema plus the decoder's
  schema-derived caches. Identity-sensitive objects reachable from both a shared list and copied state were checked:
  `SceneRagdoll` and `SceneViewmodel` are value types, and nothing compares them by reference.
- **Per-snapshot cost, measured** (`timeline-resume <demo> 0.5 cost`, at half way): the schema share took
  movement-test from 112.6 to 103.6 MB, rgl-pug from 1,265.2 to 1,243.6 MB and f12 from 798.8 to 780.4 MB (the schema alone is 4.2 MB; the rest was
  definitions reached through structs). Following or sharing the demo's bytes made no difference (103.7/103.6,
  780.4/780.4) — the state holds no slice of the file at that point, so that rule guards rather than saves. By field on
  f12, each copied alone: tracks 532 MB, player tracks 451, props 203, entities 114, decoder 35. **A checkpoint every
  few seconds is not affordable this way**; the tracks must be windowed first.
- **Equivalence on real demos, now over every collection**: `timeline-resume` at half way, with every fix above in,
  identical on movement-test, rgl-pug and f12 (9.2 M, 1.23 G and 1.22 G values).

**Step 3, checkpoints that own their output, and windows resumed from them (2026-10-15, branch
`feat/timeline-windows`).** What was built is the Core half: a demo walked ONCE into checkpoints with no whole-demo
output kept, and any tick answered by a window — the nearest earlier checkpoint copied and decoded forward
(`DemoTimeline.Checkpoints`). **The viewer is not on it yet**; that is step 4, below.

- **What a checkpoint is.** Run, `Builder.Trim(cut, trackCut)`, `Builder.Checkpoint()`. The trim drops what no question
  at or after the cut can read: track keyframes (indices stay ABSOLUTE, so `AppliedAt(n)` means the same keyframe in a
  window as in the whole timeline; the birth tick and first pose are kept), interpolation history received before the
  track cut less an 8-entry tail, tracks that ended, and the front of every tick-ordered output list — `viewmodels` per
  stream, below. Sounds stay whole, because a loop started long ago is still playing. The checkpoint copies state AND
  output tail, so it owns everything it holds: **back-then-forward seeks are exact**, the case marks had to refuse.
- **Checkpoints share.** `StateCopy` reuses an object of the previous checkpoint's copy when its original is still
  equal (floats bit for bit, every reference still naming the copy of the same original). That alone is not enough,
  because one changed element re-creates a whole array: the census in `timeline-windows … cost` counts what each
  checkpoint CREATES, by type, and named three quadratic holders, each fixed by giving it a shape that changes in one
  place — `TailList` stores 1,024-element chunks (sounds were 5.3 M elements re-created on f12); track history is kept
  for a one-second track cut rather than the four-second list lookback; and an entity's two property dictionaries
  became one `PropertyBag` (a key → slot map plus 32-slot value chunks, insertion order kept because several readers
  take the first key matching a pattern).
- **Whole-demo facts a window cannot know** come from the walk's end: `Finish(whole)` takes the final server ConVars
  (the interpolation's bounds), the first-stated roster and everyone who played.
- **Equivalence** (`timeline-windows`; `TimelineAnswers` is every public question at one tick — players, every live
  track's `At` and `Held`, `PropsAt`, frame state, fog, soundscape, director, recorded view, ConVars, viewmodels, sounds,
  events and messages — shared with `TimelineCheckpointsTests`). 40 ticks, visited latest-first then earliest-first, so
  every window after the first is a seek back or forward: movement-test identical (6.5 M values). f12 and rgl-pug
  differ only in props' `Econ` and `ModelPath`, at 16 of 80 and 6 of 80 seeks.
- **Those two are the whole timeline leaking the future, filed, not changed.** `ScenePropTrack.Econ`, `ModelPath`
  (`Follow`), `ItemDefinitionIndex`, `ClassName`, `TeamNumber` and the other track scalars are written last-write-wins,
  so the whole timeline answers every tick with the value the demo ENDED on; a window built to its own end answers the
  value as of then, which is what the engine holds. Making them per-tick histories changes the whole timeline's
  answers, so it is the owner's call (`docs/memory/name-the-trade-before-fixing-valve.md`).
- **Found on the way:** `viewmodels` interleaves every player's two hands and writes each only on change, so a plain
  tick cut dropped a quiet player's record in force (f12: 50 of 80 seeks); it is trimmed per (owner, hand).
  `DemoTimeline.Viewmodel` also walks the list from the start on every question, linear in the demo.
- **The straight build is unchanged**: `timeline-fingerprint` at the branch's head identical to origin/main (e10fd9e1)
  on movement-test (9.3 M values), rgl-pug (1.24 G) and f12 (1.23 G), every section. **Frame time too**: `--measure 20`
  on f12 at tick 60000, first person, two alternating rounds each: settled 33–37 fps and a 12.7–13.2 ms moment cost on
  both origin/main and the branch.

**Cost** (a checkpoint every 5 s; "a window" is the mean over the 80 seeks, split into copying the checkpoint, decoding
forward and finishing):

| demo, after | checkpoints hold | a window takes |
|---|---:|---:|
| f12 (58 MB, 291 checkpoints; whole timeline 1,235 MB): trimmed, shared by equality | 2,830 MB | 428 ms |
| + chunked tail lists, one-second track cut | 2,158 MB | — |
| + frames at the track cut | 1,663 MB | 399 ms |
| + `PropertyBag`, feeds and choreography chunked | **1,075 MB** | 469 ms (copy 201, decode 265) |
| rgl-pug (52 MB, 431 checkpoints; whole 1,401 MB), all of the above | 2,726 MB | 627 ms (copy 350, decode 272) |
| movement-test (2 MB, 21 checkpoints), all of the above | — | 173 ms (copy 132, decode 41) |

**Not yet affordable, and why — what step 4 starts from.** On f12 the checkpoints now hold less than the whole timeline;
on rgl-pug, twice as much, because a copy of its entity table and decoder baselines is 224 + 161 MB against f12's
95 + 35. And a window costs 470–630 ms against the owner's 100–200 ms: about half copying the checkpoint
(reflection, field by field), half decoding a mean 2.5 s forward. Before the viewer moves onto windows:
1. **The copy**: a resume that does not copy what it will only read (copy-on-write for the entity table and the
   decoder's baselines), or a compiled per-type copier instead of reflection; and a compact entity state.
2. **The decode**: denser checkpoints are only affordable once (1) shrinks what each new one creates; the walk's
   census (`timeline-windows … cost`) is the instrument.
3. Then the window cache in Presentation: every reader in the inventory below asks for state at a tick through it, a
   window is built per checkpoint span around the playhead and evicted behind it, and a seek is restore plus
   decode-forward.

**Reader inventory** (references outside `DemoTimeline.cs`, tools included, at 99252b84): `Frames` 71 in 30 files,
`Corpses` 56 in 11, `Props` 52 in 27, `Dispatches` 37 in 10, `Sounds` 23 in 14, `HealBeams` 12 in 5, `Scenes` 12 in 5,
`Decals` 10 in 4, `PlayerTracks` 9 in 7, `Shots` 6, `Explosions` 5, `Soundscapes` 5, `Tonemap` 5, `MuzzleFlashes` 4,
the other feeds 1–3 each; and track internals (`Keyframes`, `KeyframeCount`, `AppliedAt`, `Simulation`…) in eight
production files (`IvpRagdollWorld`, `FrameParticles`, `CorpseRecord`, `DemoModels`, `EntityModels`, `MomentScene`,
`RagdollFade`, `RagdollProps`) and nineteen probes. Most ask per tick already; the ones that walk a whole list
(`Viewmodel`, corpse and ragdoll readers over keyframes) are the ones a window changes.

**The 1.3 GB idle demo** (B449's koth_product, `D:\tf2-demo-archive\ETF2L Season 29`; it is not in lcor): the
checkpoint walk, one every 60 s, ran 90 minutes at a 3.0–3.4 GB working set (peak 3,623 MB, of which the file itself is
1.3 GB and the command list most of the rest) without finishing, and was stopped because it held the machine lock.
So it no longer runs out of memory partway, but it does not open in useful time either: the walk is the whole
timeline build plus a checkpoint copy, and the command list still holds the file (B449's streaming reader is not used
by the timeline).

### Step 4 — the resume copy, and the order of what follows (2026-10-16)

**The plan chosen**, by the lead from the planner's diagnosis: `Checkpoints.Window` resumes through
`Builder.FromCheckpoint`, a FULL `StateCopy.Of` with no prior, which reflects over every object and copies struct
arrays element by element. Its first two steps:
1. **A census of the resume copy** — `FromCheckpoint` takes a `created` count, printed by `timeline-windows` as
   `resume creates …` beside `CostByField`.
2. **Frozen property bags.** `Builder.Checkpoint` freezes every `PropertyBag` it reaches before copying it; the frozen
   form is immutable and `StateCopy` shares it (beside `Immutable`). The first write after a freeze thaws, copying the
   key map only when a key is added and a chunk only when it is written. The straight build never freezes.

The framing is the owner's video-editor question above (*keyframes plus decode-forward, an index, and a cache near
the playhead*): a resume is the decoder starting from a keyframe, and a keyframe that has to be copied whole before it
can be read is not one.

**Built simpler than the plan, deliberately.** The plan packed a frozen bag into one `byte[]` of fixed records plus an
`object[]` side table. Shared by reference, the existing chunks already ARE immutable once frozen, so the frozen form
is the key map and the chunk arrays, unchanged; the packing would only save heap, and the heap the checkpoints keep
did not move (below), so it was not worth a second representation. Revisit only if a census says the chunks are
what is held.

**Measured** (`timeline-windows`, 120 seeks, machine shared with other agents so the milliseconds are noisy; the
before is the same commit with the freeze turned off):

| demo | resume copy ms | decode ms | MB a resume allocates | retained heap | seeks differing |
|---|---:|---:|---:|---:|---:|
| f12, before | 279 | 366 | 146.5 | 1,016 MB | 0 of 120 |
| f12, after | **117** | 299 | **88.9** | 1,020 MB | 0 of 120 |
| rgl-pug, before | 363 | 254 | 281.4 | 3,026 MB | 0 of 120 |
| rgl-pug, after | **280** | 252 | **222.9** | 3,024 MB | 0 of 120 |

`timeline-fingerprint` on f12 is identical to main's (frames `4F4509E1…`, props `3C6967B2…`, collections
`F97EF29D…`), measured on both trees. The census confirms the mechanism: the resume no longer creates any `(PropertyValue, long)[]` chunk (f12 2,144 →
0, rgl-pug 2,232 → 0) or `Dictionary<string, int>` entry array (625 → 0, 670 → 0). **What is left, for the next
step**: `Int32[]` (279 k elements on f12, 481 k on rgl-pug), `Single[]` (125 k / 237 k) and, on rgl-pug,
`DecodedProperty[]` (90 k) — a resume of rgl-pug's mid checkpoint still allocates 163 MB for `entities` and 161 MB
for `decoder` (the probe's `mid resume allocates` lines, each field copied alone; renamed from `mid checkpoint`, which
read as what the checkpoint holds). **And a write to any one property still re-copies that entity's whole
`EntityState` shell** at the next checkpoint, every field of it, since the shell is what changed; that is the next cost
to attack beside the `Int32[]`/`Single[]` and decoder state above. Checkpoint spacing is unchanged; that is a later
step.

**Hardened after review** (Fable's and the coordinator's): a bag's ownership of its key map and chunks is
`[StateCopy.NotCopied]`, so a copy owns nothing and copies before its first write — a copied "owned" could have written
into a chunk a prior copy reuses (unreachable today, impossible now). `Checkpoints.WindowsWriteTheirCheckpoint` is the
direct control: a value hash of a checkpoint (`StateCopy.Digest`, which follows shared frozen state) before and after
two windows from it. Sabotaged by letting a thawed bag write its frozen chunks in place, it reddens while the
window-equals-whole-build test stays green — the case where IDENTICAL alone masks a leak. `timeline-windows` prints it.
Re-measured after it: f12 copy 108 ms, 69.6 MB a resume, 1,020 MB kept; rgl-pug copy 256 ms, 174.6 MB, 3,023 MB; both
IDENTICAL (0 of 120) with the control unchanged, and the f12 fingerprint as above. The resume shrank again because a
copy no longer carries the ownership lists.

### Step 4, part 2 — the three costs the census named (2026-10-16)

**The census by owner came first** (`timeline-windows` prints `owner <field>.<field>`, each owner copied alone): it
moved the order. The `EntityStateTable` dictionaries were not a cost — `entities` in the per-field line was the decoder
seen again through the table's `_baselines` reference — so (a) was dropped with that evidence. The `Int32[]`/`Single[]`
belonged to the tracks' histories, and the decoder's bytes were `DecodedProperty[]` in its class baselines and baseline
slots.

1. **Track histories give back capacity on a trim.** A copy copies a list's whole backing array; the histories grew,
   then the trim before every checkpoint cut their front and kept the capacity. `TrimExcess` after each cut
   (`InterpolatedHistory`, `HeldValues`, `PoseKeyframes`, the track's applied-at lists). f12: the tracks' `Int32[]` a
   resume creates 227 k → 52 k elements, **retained heap 1,020 → 785 MB**; rgl-pug 3,023 → 2,635 MB.
2. **Decoded property lists are write-once and shared.** `ReadProperties` and `BaselineMerge.Overlay` hand back
   `DecodedProperties`, a list its maker gives away, which `StateCopy.Immutable` names (and `Digest` still follows).
   rgl-pug: the decoder's resume allocation 126 → 0.7 MB, `entities` 127 → 1.8 MB.

| demo, 5 s spacing | copy ms | decode ms | MB a resume allocates | heap kept | seeks differing |
|---|---:|---:|---:|---:|---:|
| f12, part 1 | 108 | 337 | 69.6 | 1,020 MB | 0 of 120 |
| f12, part 2 | **84** | 417 | **38.2** | **785 MB** | 0 of 120 |
| rgl-pug, part 1 | 256 | 282 | 174.6 | 3,023 MB | 0 of 120 |
| rgl-pug, part 2 | **82** | 282 | **46.7** | **2,636 MB** | 0 of 120 |

The digest control is unchanged after both, and the f12 fingerprint is identical. f12's decode figure rose on a busy
machine (other agents' gates were running); rgl-pug's did not move, so it is read as noise, not as the wrapper.

**Checkpoint spacing measured at 2 s, not adopted:**

| demo, 2 s spacing | window ms (copy + decode) | heap kept | checkpoints |
|---|---:|---:|---:|
| f12 | **205** (68 + 135) | 1,505 MB | 727 |
| rgl-pug | **220** (85 + 132) | 3,996 MB | 1,076 |

That reaches the owner's 100–200 ms band at the edge, at about twice the heap. **Spacing stays 5 s: the owner
decides it.** *(Superseded: see "Step 4 — checkpoint spacing is 2 s" below.)*

**After review** (Fable, coordinator): `DecodedProperties` copies what it is given into its own array, so immutability
is enforced, not promised; a trim shrinks a list only past half spare (`ListCapacity.TrimIfSparse`), so a history
appended to again does not reallocate every checkpoint; and the owner census has its control — owners' elements
summed per type must reach the whole resume's (`ResumeCensusByOwner_EveryType_ReachesTheWholeResume`, also printed by
the probe). That control failed at once: the census counted no owner's own shell (the builder, the entity table, each
feed), which is now fixed. Frame cost, `--measure 20` on f12 at tick 30000, first person, `+fps_max 0`, unconditional
shrink then half-spare: 164.0 then 171.7 ms mean over 122 and 117 frames — the same, as expected, since the viewer
builds its timeline straight and never trims. **Both are about 12 fps**, which is far below earlier measurements on this
demo and is not caused by this change (pose and project dominate); flagged for its own look.

### Step 4, part 3 — memory first (2026-10-16)

**Owner, 2026-10-16:** *"shrink memory first lets see what we can do"*. So checkpoint spacing stays at 5 s until the
checkpoints keep less; 2 s was measured above at about twice the heap. *(Superseded: see "Step 4 — checkpoint
spacing is 2 s" below.)*

**The instrument**: `Checkpoints.KeptByOwner` — every object every checkpoint keeps, counted once under the first owner
that reaches it, in estimated bytes (`StateCopy.Footprint`). Its control is the sum beside the measured retained heap
(f12 752.7 against 782.9 MB; rgl-pug 2,559.7 against 2,627.5). Top owners: on rgl-pug the decoder's per-entity baseline
slots (812 MB) and the entity table (789), then frames (214) and tracks (209); on f12 frames (182), the entity table
(166), tracks (66) and view commands (56). Order taken, the coordinator's: baseline slots, entity bags, tracks; frames
only if the change is lossless for what the HUD feed reads.

1. **Decoded property lists without their definitions.** Every property a class decodes carried `flat[Index]` by value,
   most of its bytes. `DecodedProperties` given the class's flattened list keeps the rest and reads the definition back;
   a property whose definition is not the list's own keeps the list whole, so reads are exactly what was stored.
   rgl-pug: baseline slots 812 → 311 MB, heap kept 2,628 → 2,127 MB. f12 783 → 781 (its slots were small).
2. **A frozen property bag is packed.** `PropertyValue.Pack` keeps a value in 24 bytes (the integer and the first two
   floats share one long, the string and the array one reference) and `Unpack` gives back the value field for field;
   a thawed bag reads unwritten chunks from the frozen form, unpacked once per bag. rgl-pug 2,127 → 2,029 MB.
3. **One string per property key.** The key `Table.Prop` was built per write and every entity kept its own copy of
   every key — 254 MB of strings on rgl-pug. `PropertyKeys.Of` interns it. rgl-pug 2,029 → 1,768 MB.
4. **The baseline slots' compact record packs its value too.** With (5) below, rgl-pug 1,768 → 1,513 MB.
5. **A cleared bag keeps its key map and hides the keys**: a re-entered entity sent its keys in the same order re-uses
   the map; one out of order gets a map of its own with exactly its visible keys, in order. Key maps were 210 MB of
   rgl-pug's entity table.
6. **Output lists chunk by 64, not 1,024.** A checkpoint keeps a trimmed tail of a few dozen elements per output list,
   but a copy copies whole chunks, so a 1,024-slot tail chunk was mostly empty slots. The largest single step:
   **f12 719 → 407 MB, rgl-pug 1,513 → 1,061 MB.**

Tried and dropped, with the number that killed it: property-bag chunks of 8 instead of 32 saved 15 MB of rgl-pug's
1,514 — an entity written between two checkpoints writes most of its chunks, so smaller chunks only add headers.
Frames were left alone except for (6), which changes their storage and not one value: what the HUD feed reads is the
same frames, and every window answered IDENTICAL.

| demo, 5 s | heap kept, before part 3 | after | window ms (copy + decode) after |
|---|---:|---:|---:|
| f12 | 783 MB | **408 MB** | 590 (78 + 509), machine loaded: walk 326 s against 188 s earlier |
| rgl-pug | 2,628 MB | **1,061 MB** | 426 (76 + 347) |

| demo, 2 s | heap kept, part 2 | after part 3 | window ms (copy + decode) |
|---|---:|---:|---:|
| f12 | 1,505 MB | **681 MB** | **234** (62 + 170) |
| rgl-pug | 3,996 MB | **1,571 MB** | **227** (73 + 152) |

Every step: 0 of 120 seeks differ on both demos, the digest control unchanged, the census controls green; the f12
fingerprint is unchanged at the end. At 2 s the checkpoints now keep less than they did at 5 s before part 3. **Decode
is the caveat**: it has read higher through part 3 (f12 317 → 509, rgl-pug 249 → 347 ms at 5 s), on a machine whose
walk time also rose by as much, so it is not settled whether unpacking costs decode time; measure it on a quiet machine
before deciding spacing. Next candidates by the instrument: the tracks' five parallel history lists per history (one
list of a struct would save about 30 MB on rgl-pug), and the packed bag chunks themselves (202 MB), which are what
written entities change between checkpoints.

**The decode regression was real, and is fixed** (review, 2026-10-17). Measured back to back under the machine lock on
f12, main then the branch: decode 304 → 428 ms, walk 197 → 257 s. A sampled trace of the walk (`dotnet-trace`,
`dotnet-sampled-thread-time`) put 18% of it in the property bag's enumerator — a LINQ `Take` over the boxed map
enumerator and a chunk lookup per value — under the pattern scans `BoneControllers`, `PoseParameters` and
`AnimationLayers`. Now the enumerator walks the map's own struct enumerator and resolves each chunk once; decoded lists
hand the entity table a key and a value without building a property (`KeyAt`, `ValueAt`); the baseline merge of one
class's two compact lists runs record by record; the decoder's own lists skip the definition compare. After: **f12
decode 266 ms, walk 174 s; rgl-pug decode 222 ms, copy 75** — below main's, memory unchanged (409 and 1,064 MB), all
windows IDENTICAL, fingerprint unchanged. Also from the review: keys are built once per class by the decoder and shared
as schema-derived, not cached process-wide, so a corpus sweep holds one demo's keys at a time; the unpack cache
publishes by compare-and-swap. Chunks of 64 against 1,024, checkpoint build time (walk, same run kind): f12 174 against
183 s, rgl-pug 254 against 237 s — within the run-to-run spread, so the build costs no more; the copy's per-element
reflection was 2% of the trace and was left. What the next step is for: what each
checkpoint still holds beyond the one before — tracks and props are now most of a resume (11.6 + 9.2 MB on f12).

**The order after these two steps — the viewer half, decided by the owner the same day: a backward seek must NOT
replay the demo from the start.** The state the skip replay builds up — the dealt HUD sounds and decals of B504,
`ReplaySkip` in `FramePresenter.Seek.cs` — is to be carried in checkpoints instead, the way D220 carries corpses.
Owner: *"I think you're second idea is how we should do it. We are having to do something here valve hasn't even
done. So it's not simple."* It comes after the copy work above, not before; not built yet.

### Step 4 — checkpoint spacing is 2 s (2026-10-17)

**Owner, 2026-10-17:** *"go with 2 s"*, once part 3 had shrunk what the checkpoints keep. The one owner of the number
is `TimelineWindows.SpacingSeconds` (moved there from `Checkpoints` by the piece 1 review); the `timeline-windows` probe defaults to it. No production caller walks
checkpoints yet (the window cache in Presentation is the next step), so this sets what that caller will use.

**Seconds to ticks truncates**, in the probe that is the only caller: 2 s is 133.33 ticks at TF2's 15 ms, so a
checkpoint falls every 133 ticks — never further apart than asked.

| demo, 2 s | checkpoints | memory kept | seek ms = copy + decode + finish | seeks differing |
|---|---:|---:|---:|---:|
| f12 | 727 | 683 MB | **229** = 76 + 150 + 3 | 0 of 120 |
| rgl-pug | 1,076 | 1,573 MB | **233** = 98 + 131 + 4 | 0 of 120 |

Each row is one run: the means of its 120 seeks. The digest control is unchanged on both. **Not a quiet machine**: run
under the machine lock, which keeps other locked work off but not other agents' builds; the f12 run waited for an
owner's viewer measurement to finish first. These are after the decode-regression fix above (the property bag's
enumerator, "The decode regression was real, and is fixed"), which is what brought decode under main's.

### Step 4 — the viewer's window cache, piece 1 of 4 (2026-10-17)

**The owner's goal, restated for this work** (2026-10-14, above): memory about the file plus checkpoints — no whole
timeline at all. The order, four pieces each gated: (1) a window cache in Presentation, running beside the whole timeline
behind a launch option; (2) the readers that walk whole lists moved onto windows, one family at a time; (3) the
skip-replay state carried in checkpoints; (4) the whole-timeline build dropped once nothing reads it.

**Where the skip-replay state lives — MY call, not the owner's**, which the coordinator relayed as an implementation
choice since what he sees is the same either way. The state a seek replays (the dealt HUD sounds and decks, the HUD feed,
the animation-event walk, model decals; `FramePresenter.ReplaySkip`) is presenter state, and moving it into Core so
`StateCopy` checkpoints it would put presentation behaviour below the D214 line. So Presentation snapshots its own
presenters' state at each checkpoint tick, in a Presentation-side copy testable on its own and keyed to the Core
checkpoint's tick; Core keeps no presenter state.

**Piece 1, built:** `WindowCache` (Presentation) over `TimelineWindows` (Core's public face of the checkpoint walk). A
window spans one checkpoint to the next; serving one sets the next building on a worker (the prefetch), and only those
two are held. `WindowCache.SpacingTicks` owns seconds-to-ticks and **truncates** (2 s at 15 ms is 133 ticks; never
further apart than asked), pinned by a test. `--windows` turns it on beside the whole timeline: the walk runs on a
worker after load, every seek asks the cache for its window, and the frame after the window is ready compares it with
the whole timeline (`WindowEquivalence.Compare`, the probe's own walk) and logs the time and the verdict. Nothing drawn
changes; off by default (a launch option, D210). Tested: every tick of a synthetic walk answers as the whole timeline
through the cache; eight windows of one span built at once all answer the same and leave their checkpoint unchanged;
sixteen threads reading one frozen bag all see its values (the unpack cache's compare-and-swap, which a publish-before-
fill sabotage reddens).

**Measured in the running viewer** (Release, `--windows --tick 30000 --measure 400 --then-seek 60000 +fps_max 0`, under
the machine lock, the viewer rendering uncapped beside the walk):

| demo | walk, beside playback | memory the walk kept | seek to 60000: window ready | answers |
|---|---:|---:|---:|---|
| f12 | 258 s, 727 checkpoints | 809 MB | **461 ms** | IDENTICAL, 1,990,280 values |
| rgl-pug | 358 s, 1,076 checkpoints | 1,776 MB | **414 ms** | IDENTICAL, 1,359,421 values |

The seek here is about twice the probe's 230 ms because the viewer is drawing uncapped on the same cores; the memory is
a full-collection delta across the walk, so it includes what the viewer allocated meanwhile, above the probe's 683 and
1,573 MB. **Two findings for piece 2**: in a Debug viewer — what the owner runs (D176) — the walk had not finished on
z1800 or f12 after several minutes, so the walk itself needs to be faster or incremental before windows replace the
whole timeline; and the walk runs AFTER the whole build today, so a load pays both until piece 4 removes the first.

**Latest wins, nothing queues — owner, 2026-10-17:** *"builds probably chouldnt qeue at all? when people scrub they care
about where they end up, not what they hit before"*. It replaces the review's "add cancellation" with a stronger rule: a
new seek drops every held window but its target and cancels its build (`Checkpoints.Window` stops between commands); the
next window is prefetched only once the target's is built and only if no newer seek has come; the frame never waits, it
shows what it has. Tested by four seeks in quick succession, each overtaking a running build: three cancelled mid-build,
none completes, one in flight, no prefetch meanwhile — and keeping the stale windows reddens it.

**Light and heavy — owner, 2026-10-17, and it CORRECTS the plan above:** *"that design kinda needed to be here from the
beggining, but yes thats a decision, scub means nothing if it doesnt give youu live feedback really"*. A LIGHT layer stays
whole in memory and scrubs live — what the demo states, with no simulation: positions and angles, animation sequence and
cycle, pose parameters, health, class, alive or dead, the kill feed and the score — sized on f12 and rgl-pug to stay about
the demo's order plus a little. A HEAVY layer — particles, corpses, sounds, dealt decals and decks, the HUD's built-up
state — is built by windows only when the scrub stops, latest wins. While dragging the viewer draws the light layer; on
release the window fills the heavy state in. **So piece 4 drops only the heavy part of the whole build, never the light
one, and piece 2 becomes splitting the readers into light and heavy, the light layer its own type in Core** — planned
first, with the reader inventory sorted, before it is built.

**Refined the same day — owner, 2026-10-17:** *"the light layer doesnt neccasarily need to be kept in memory, but i know
some of it does, but basicallly build our scrub as close to the best video editors scrub iff we can"*. So the light layer
holds only what live scrubbing needs, modelled on the best editors' scrub (a small resident index, a proxy for the drag,
a cache growing outward from the playhead with prefetch in the scrub direction, exact on release, frame-accurate
stepping, shuttle); audio scrub is flagged, not built. The plan maps each technique before anything is built.

**Review fixes to piece 1** (Sonnet): a faulted or cancelled walk or window parks the check with one warning instead of
throwing every frame; a seek made during the walk is checked when the walk ends; the check is disposed — walk told to
stop, windows cancelled — on close or a new demo; it reuses the bytes the load read (`DecodedDemo.Bytes`, kept only under
`--windows`) and the demo's own tick interval; the memory it logs is the checkpoints' own `KeptBytes` (B243), not a
forced-GC delta; it logs how long the UI-thread compare took; `WindowEquivalence` counts answers too; the Core surface is
`TimelineWindows` with the test-only member internal and `SpacingSeconds` in one place. Tests added: the faulted walk, the
faulted window, the seek during the walk, the last window, a tick before the first checkpoint, a faulted window rebuilt,
cancellation in Core, and the two races released together by a barrier.

**The UI-thread compare, measured and spread** (rgl-pug, Release, under the lock): in one go it took 709 and 1,089 ms of
a frame. Now the window's answers are computed on a worker and the whole timeline's one question per drawn frame: 585
and 1,112 ms over the frames, but **the longest single question still takes 472–561 ms**, so one frame per checked seek
still stalls. It is a diagnostic behind `--windows`, and piece 2's light layer replaces the whole-timeline side it
reads; left as measured, not chased. A seek made during the walk was checked when the walk ended (30006, IDENTICAL), and
60000 was IDENTICAL; the checkpoints keep 1,454 MB by `KeptBytes`.

**The scrub plan's first answers — owner, 2026-10-17:** *"1a, 2 light, 3 idk, maybe?"*. (1a) Checkpoints stay at 2 s and
shrink further — the tracks next, then the packed bag chunks. (2) The viewmodel is LIGHT during a drag. (3) Quantizing
the light table's positions to 16 bits is NOT decided: the table is built exact first, measured on f12 and rgl-pug with
and without 16-bit positions, and he decides from the numbers.

## D218 — TF2's volume ConVars, and the test suite launches the viewer silent (2026-10-14)

**Owner, in his words:** *"its kinda irritating to have to lissten to the tests and probes all the time when they
have nothing to do with the test"*. Before this the viewer had no volume control: `volume` was not declared, so a
config line or a bind setting it did nothing.

**What follows from it:**

- `volume`, `snd_musicvolume`, `snd_mute_losefocus` and `voice_scale` are declared in `EngineConVars` with TF2's
  defaults and bounds, read from a running TF2's `help name` (`MixerConVarConformanceTests`). A config line, a launch
  option, a bind, `toggle` and `incrementvar` all reach one store (D215).
- **`volume` is the master gain**: the OpenAL listener gain, which scales the whole mix including sounds already
  playing. The engine's mixer is closed. That it applies at the end of the mix follows Quake's
  `S_TransferPaintBuffer`, which the engine descends from. **Interpolated, not read.**
- **`snd_mute_losefocus` defaults to 1, so the viewer now goes silent when unfocused**, as TF2 does. This is a
  behaviour change for anyone who watched with the viewer in the background.
- View > Volume offers tenths and the unfocused mute, and saves both (`volume` is `archive` in TF2).
- Every UI-test launch puts `+volume 0` FIRST (`ViewerApplication.Silent`), so a test whose subject is sound overrides
  it later on the line. `PausedSoundUiTests` does that with `+volume 1`. No probe launches the viewer.
- `snd_musicvolume` and `voice_scale` were declared and stored but applied nowhere (B545). **Corrected 2026-10-15:**
  this line used to say "this viewer plays no voice" as though leaving voice out were a decision. It was not one.
  The owner: *"that was never made, no idea how it got there voice has always been in scope"*, and why: *"theres not
  a lot of comp demos that will have voice, but if the pros did use ingame voice for a taunt or talking shit, i want
  to hear it, and pub demos wiill have voice a lot of the time"*. Voice has always been in scope. What is true is
  narrower: the four voice decoders exist, but only probes, corpus tests and the fuzzer construct them, so nothing
  plays voice yet and `voice_scale` has nothing to scale (B545). `snd_musicvolume` is now applied, from
  `engine.dll`: a `#` sound at soundlevel 0 (`SoundMusicVolumeConformanceTests`).

**Review fixes, 2026-10-14** (branch `fix/volume-review`):

- `snd_mute_losefocus` and `engine_no_focus_sleep` both key on the APPLICATION being active
  (`IViewerWindow.IsActiveApp`: the foreground window is ours), not on keyboard focus, which an Export or folder
  dialog and the full-screen switch take from the window. **Read from x64 engine.dll** (2026-10-15, the lead and this
  branch): FUN_180040cc0 zeroes a channel's gains when `snd_mute_losefocus` is nonzero, `IsActiveApp()` is false and
  the channel's bit 0x40 at +0x13d is clear; both sound-start paths clear that bit (18002e59b in FUN_18002dd10,
  18002f04d in FUN_18002e990) and nothing in engine.dll sets it, so no channel is exempt and one master gain matches.
  FUN_18020cbd0 (`CEngine::Frame`) sleeps `engine_no_focus_sleep` ms on `!IsActiveApp()`. `HasFocus` had no reader
  left and is removed.
- `cl_showfps` and `cl_showpos` are not archived in TF2 (`vgui_fpspanel.cpp:27-28`: `FCVAR_ALLOWED_IN_COMPETITIVE`
  and no flags), so they do not persist here either; before this branch they persisted only as a side effect of an
  unrelated menu save.
- A menu item's re-read now covers Phong, texture quality and the HUD picker too, on every top-level menu's opening;
  the menu's Phong writes `mat_phong` for the run so the re-read keeps it. **A KEYBOARD key bound to a console
  command still never reaches the console** (only mouse buttons and the held flight keys do: B542), so the UI test
  binds MOUSE3. A run-time ConVar set is now logged (`name value (set at run time)`).
- The View menu re-reads its checks each time it opens (`ViewerMenu.Sync`), so a bind, `toggle` or `incrementvar`
  is shown; a moved check calls no action. Covers `cl_showfps`, `cl_showpos`, Volume and the unfocused mute.
- A menu choice is saved onto the record as READ (`SettingsPresenter.Choose`), never the run's record, which carries
  `+name value` and every bound key's set. Every saving setter shared the bug (HUD, texture quality, full-screen mode,
  TF2 folder, and both volume items); fixed once.
- `volume nan` is stored as NaN, as `ConVar::ClampValue` leaves it (both comparisons false, `convar.cpp`); the mix
  takes NaN as silence and the menu checks no level. The menu rounds a level half away from zero; the cfg writes `volume` as `ConVarText` holds it.
- The loopback test device takes its THREAD's context (`ALC_EXT_thread_local_context`) and puts back the one it
  found, only while its own is still current (per thread: disposed on another thread, it leaves the opener's alone); `alcRenderSamplesSOFT` is resolved once; a missing library ignores the test rather than erroring.
- `tools/golden-viewer-shot.sh` launches with `+volume 0`.

## D219 — golden images: real TF2 screenshots, compared by measure in real UI tests (2026-10-14)

**Owner, in his words:** *"real goldens are used for tests, real UI or integration tests"*. Asked whether TF2
screenshots may be committed to this public repo: *"tf2s screenshots are not vallve content, they are SSs"* and *"yes,
screenshots only"*. On building them at all: *"build the golden tests if we can get them to work"*. If they cannot be
made reliable, that is reported instead of shipping flaky ones.

**What follows from it:**

- **Screenshots may be committed, but game files never are.** VPKs, maps, models, textures and sounds stay out of the
  repo as before. Valve's content-use policy allows non-commercial use of screenshots. That is the lead's reading,
  recorded as such, and is not legal advice.
- **Few goldens, only what a test reads.** They are ordinary PNGs, resampled to 640 wide, in
  `tests/Tf2DemoSalvage.Viewer3D.UiTests/Goldens/`, not Git LFS. `Golden.cs` records each one beside it: map, the demo
  the viewer plays, camera, field of view, ConVars, and what the image shows.
- **The comparison is a measure, never pixel equality** (`GoldenMeasure`): grid region means, the bright-pixel
  fraction, and a radial luma profile. Every tolerance states its numbers in the test.
- **TF2 captures a map it loaded itself, never one reached by playing an old demo.** The viewer plays a demo recorded
  in the same TF2 session on the same map, with `TF2VIEW_CAMERA` and `demo_fov_override 90`. The goldens were taken
  with the tf2 MCP's screenshot tool, which writes nothing to Steam's library, after setting
  `cl_savescreenshotstosteam 0`. It was found at 1 (default 0), which is how earlier agent captures reached the library.
- **The tests skip, with a reason, without the game or the lcor demo.** CI has neither
  (`docs/memory/ci-is-the-machine-without-tf2.md`).
- **The tests are reliable**, measured: `docs/verification/README.md#golden-images-d219`.
- **A golden is taken after a map LOAD at its `mat_hdr_level`, never after a live switch.** Switching from 2 to 1
  on a loaded map changed nothing in TF2; switching to 0 changed the frame, but not to what a map loaded at level 0
  draws (regions up to 7.5 luma apart, the right-hand wall's light shafts absent). The level-0 golden was retaken
  after a load on 2026-10-15; numbers in the verification section above. **The viewer's level 0 matches the switched
  frame and not the loaded one** (worst region 7.6), so the level-0 case is `[Explicit]` until that is understood.
  There is still no level-1 golden.
- **The viewer frame is drawn at TF2's 1280x720**, not the 984x551 viewport the default window leaves; the three sizes
  measured are in `GoldenImageUiTests.SameSizeAsTf2`.
- **A capture's exposure is read, not assumed**: `--shot` waits for `PostProcessingSettled` (B514, B520), and the
  `wrote …` log line now carries `PostProcessingReport` at the frame written.
- **The lakeside sun golden is still red after B537**, and stays `[Explicit]`: the numbers are in its remarks.

## D220 — a window's lookback is computed from the current settings over every reader; unbounded state is carried (2026-10-15)

**The question.** D217 step 3 trims each checkpoint to a lookback, and the first cut chose numbers: 4 s for the output
lists and 67 ticks (1 s) for track histories. A review asked whether the 1 s frame cut was enough for a 4 s lookback.

**The owner, in his own words:** *"the longer before we look the better the sim will be, but we obviously cant hold the
whole demo like i thought wwe could originally"*; *"corpses fade, but the fade can be changed"*; *"a lot of the stuff
we might need to reach backk for might be in settings and cvars but im not sure"*. Asked whether that was a decision or
brainstorming: *"no thats a fine decision"*.

**What followed:**

- **The reach is ONE function of the current settings over every reader** — `WindowReach.For(WindowSettings,
  ServerConVars, interval)`, never a fixed number of seconds. Each reader, with what bounds it, is listed in its
  remarks: track pose by the interpolation set (`cl_interp`, `cl_interp_ratio`, `cl_updaterate` under
  `sv_client_min/max_interp_ratio`, cdll_bounded_cvars.cpp:126); the kill feed by `hud_deathnotice_time`; chat by
  `hud_saytext_time` (the feed span is the longer of twice `hud_deathnotice_time` — `GetExpiryTime` doubles it for
  the local player — and `hud_saytext_time`); frames reach that span too, because the HUD resolves each replayed
  event at its own tick; every other at-or-before list needs no reach, because the trim keeps the value in force.
- **A settings change re-windows**: `Checkpoints.Covers(settings)` is false when the interpolation set differs (it is
  decoded into every checkpoint) or any reader would reach further than was kept, and the caller walks again.
- **Anything no setting bounds is carried in the checkpoint**, not reached for: sounds (a loop is state), a track's
  birth tick and pose. A corpse is the case the owner named, and reading the engine made it unbounded rather than a
  setting: `C_TFRagdoll::ClientThink` re-arms the fade at `cl_ragdoll_fade_time × 0.33` on every think the corpse is
  visible (c_tf_player.cpp:1532-1546), so a corpse in view never fades. Its live simulated state belongs in the
  checkpoint — the ragdoll entity already is (a live track keeps its birth), the viewer's simulated corpse
  (`RagdollFade`) is not yet, and is filed as follow-up work rather than given a reach.
- **The final server bounds govern**: a window finishes with the demo's END ConVars, so a walk whose checkpoints kept
  less than those need walks again at the needed reach.

## D221 — particles are simulated once a frame, by the frame's demo time, as TF2 does; a seek's replay is our addition (2026-10-16)

**The question.** B539: in the medic's eyes the heal beam swings toward the camera and back. Control point 0's place
and axes measured right; what differed was the cadence. Every effect in `ParticleEffects` — bursts and rocket trails
alike — was stepped once per TICK, with its control points set only inside that step.

**The owner, in his own words:** *"the particles should go to per frame for parity and more correctness"*.

**Why it follows** (*read from published source*): `CHLClient::FrameStageNotify`'s render start places the player and
the view models (`view->OnRenderStart()`, cdll_client_int.cpp:2184) and then runs
`ParticleMgr()->Simulate( gpGlobals->frametime )` (`:2234`) every frame. Its `OnParticleSystemUpdated`
(particle_property.cpp:427-446) calls `UpdateControlPoint` (`:527-640`) for every followed point, so each frame
re-reads the points and steps by that frame's time. In first person the beam's start is about 80 units from the eye;
held to a tick, it stays where the tick left it while the eye and the hands move on.

**What was built:**

- `ParticleEffects.Bursts` and `Update` take the frame's moment (`ShownTick`, fraction included). **A played frame is
  one step of the demo time since the last frame, however long** — the engine's one `Simulate( frametime )`, which cuts
  itself into sub-steps — on the points the frame read. A frame that does not move the clock — paused — steps
  nothing, as a paused client's frame time of 0 does (B538). A step across a burst's stop is split at the stop, as
  `StopEmission` lands before the frame's `Simulate`.
- **A seek's replay is OUR ADDITION, not parity.** On a seek — the frame's one skip decision below, carried as
  `Seeked` — or a clock that went backwards, a burst is rebuilt from its start a tick at a time, each at that tick's points (B527), then the fraction;
  every rocket trail is dropped and replayed along its rocket's path, which `Update` already does for an empty trail.
  A long PLAYED frame never rebuilds: as first built, more than a quarter second of demo time did, so 8x at 30 fps or a
  stall replayed every live burst from birth on every frame.
- **One skip decision a frame** (`FrameSkip`): made where the moment is shown (`FramePresenter.ReplaySkip`) and read
  once by the particles and the sound, which kept cursors of their own until now. A frame whose effects do not run —
  no trail definition, every CI run — holds the seek for the first frame whose effects do.
- **The frame-time clamp is the transport's, and it is the engine's** (*read in disassembly* by the coordinator,
  engine.dll x64 `Host_FilterTime` = FUN_18019ffe0 [another build's address; in the build read for B931, 2026-12-09,
  it is `0x1801a1920`]): playing back with `host_timescale` above 0, the frame time is
  multiplied by the timescale and clamped to at most timescale × 0.1 s; otherwise to [0.001, 0.1] s; `host_framerate`
  above 0 replaces it with a fixed step times the playback timescale. `PlaybackPresenter.Advance` already hands the
  clock `min( elapsed, 0.1 s )` and the clock multiplies by the timescale, so a demo frame advances at most
  timescale × 0.1 s of demo time — the same bound. The particles step by the clock's demo time, so their played
  step carries the same clamp and takes none of its own. *Not compared:* the 0.001 s floor and `host_framerate`.
- **A skip is a JUMP, never a distance** (owner via the coordinator, 2026-10-16: *"a played frame is never a skip in
  TF2, however many ticks it covers. Only an explicit jump (demo_gototick or the transport seek) skips"*).
  `PlaybackPresenter.Jumps` counts seeks, scrubs and a new clock; the skip decision is a changed count, or the first
  move, and no longer `SoundSchedule.IsSkip`'s 133-tick distance — for the seek replay, the particles and the sound.
  B504's dealt-sound replay still runs on a real seek (`FramePresenterSeekTests`). It replaced a rule under which, at
  8x, a frame slower than a quarter second counted as a seek and replayed the skip and every live burst, which is
  what `Play_AtEightTimesSpeed…` measured: 6 rate samples of 10, mean frame 690 ms.
- **Three edges of the decision, each tested:** a jump that lands on the tick already shown is a skip; a new demo
  starts its own history (its first move is a skip, not a move from the last demo's tick); and a frame the sound sits
  out — no schedule, no audio, no listener, or a move about another tick — marks the move seen, so the skip is not
  taken later in the middle of play. The frame's tick and the sound's are both `(int)` of one clock position, never
  negative, so they agree on every played frame.
- **A reader asks whether a skip happened since it last asked**, not whether the last move was one (`FrameSkip.Skips`).
  *Measured* (z1800, `--tick 20000 --autoplay --measure 20 +demo_timescale 8`, Debug): the opening state's jump and
  the frame's played step both land before the sound runs, so a reader of the last move called a 20,000-tick jump
  playing and the sound started every sound since tick 0 — sound 2,159 ms over the first three frames, 5 rate samples,
  against main's 23 ms and 11. After: sound 15.8 ms over those frames, 12 samples, mean frame 267 ms (main 435 ms).
- **The trade, stated.** TF2 does not replay. *Read from this project's disassembly* (B504, `FramePresenter.Seek`): a
  `demo_gototick` reads at most 99 packets a frame and `_Host_RunFrame` renders after each batch with no skip test, so
  the engine's particles see a skip as a few frames of real frame time across hundreds of demo ticks, and effects
  arrive nearly fresh. Ours arrive mid-life, as playing would have left them. The coordinator's reading that the
  engine skips rendering and particles on `demo_gototick` (`IsSkipping`) disagrees with B504's; it was not re-read here
  — the Ghidra server was down — and B504's reading stands until it is.
- **The same after a seek, not the same as playing** (`Bursts_ReachedBySeekFromDifferentPlaces_AreTheSame`): a seek
  to a moment gives one answer from anywhere. Playing to it differs by the frames' sizes, as two TF2 clients at
  different frame rates do; measured by `Bursts_PlayedAgainstSoughtToOneMoment_DifferByLessThanAFramesEmission` as
  the same age and at most one particle apart.
- **Not built: capping a replay to the effect's particle lifetime.** An emitter's `emission_start_time` and
  `emission_duration` count from the effect's birth (the beam's stage 1 emits only for its first 0.75 s), so starting a
  replay later needs the collection's clock set forward without simulating, which `ParticleEffect` cannot do. A seek's
  cost is bounded by the callers' windows instead (two seconds for a heal beam, 200 ticks for an explosion), as it
  was before this change.
- **A frame that steps nothing still reads its points**: `UpdateNewEffects` calls every effect's `Update`, and so
  `UpdateControlPoint`, before it chooses what to simulate (particlemgr.cpp:1841-1853). A burst re-reads control
  point 0 and its model's hitboxes; a trail its control point.
- **The pose comes before the particles**: `UploadCameraOver` poses the moment after `SetCamera` and before the
  effects step, as `OnRenderStart` places the view models before `Simulate`. Stepped first, every followed point read
  the previous frame's pose, and the first frame after a seek read a viewmodel posed for no camera — B539's
  invisible beam (control point 0 at (102 -67 -68), about 1,000 units from the eye). The pose's time moves from the
  frame's `project` column to `camera` (`device`); the column shift is recorded in `docs/verification/README.md`.
- **Correction:** B539's first write-up said rocket trails already stepped by frame. They did not; `Update` stepped
  whole ticks too, and moves with the bursts here.

## D222 — stock-HUD goldens come from the modern client with the owner's HUD moved out; the D219 exception for the HUD (2026-10-17)

**The owner, in his words**, watching a UI run: *"the hud isnt right for stock, we need golden images for the hud and to
fix those issues"*; then naming what he saw: *"the ammo font color, the background blocks on the ammo, and player
model"*. Asked which client the stock reference comes from — his modern install carries his own HUD and config
(`docs/memory/modern-tf2-is-not-a-stock-reference.md`), the era clients cannot play a 2026 demo — he chose: *"1 get rid
of my hud, use the modern up to date client"*.

**What followed:**

- **His HUD was moved, not deleted**: `tf/custom/Garm3n-VIP-Quad` now lives at `F:\tf2-hud-backup\Garm3n-VIP-Quad`, and
  stays out by default. "Get rid of" is his not wanting it back by default; it remains recoverable.
- **His config still runs** (autoexec and the class configs set viewmodels and the crosshair); the ConVars a HUD capture
  reads are set to their defaults for the capture and put back after, except `cl_savescreenshotstosteam`, which is his
  setting at 0 and is never "restored" to anything else.
- **The D219 exception, for the HUD alone:** a HUD golden is taken on `cp_process_f12`, the parity map
  (`docs/memory/the-f12-demo-is-the-parity-reference.md`), on a map TF2 loaded itself with a POV demo recorded in the
  same session — D219's route — because the HUD that matters is a playing player's, which the SourceTV f12 recording
  does not show. The SourceTV f12 demo is the reference for the spectator view.
- Until a golden is taken from TF2, a golden of our own render is a regression lock only, and is labelled as one.

## D223 — the front end moves from WinForms to Dear ImGui (Hexa.NET.ImGui on the D3D11 backend), one front end for every platform (2026-10-18)

**The owner, in his words.** On why: *"im really thinking winforms will get fully pulled out on the switch to deaimgui
so we only have to style a single frontend"*. On accessibility, which decided what the toolkit has to provide: *"the
accesssabiliity in this project is moreso a test thing, blind people cannot play tf2, deaf can, and other disabilities
can, but not blindness"* (`docs/memory/accessibility-here-is-for-tests.md`). After comparing it with Avalonia: *"we will
go iimguii because while i dont exactly get what you are saying and describing, i think we are already doing it with the
controls in full screen"*.

**He is right about the full-screen controls.** `OverlayWindow` already floats the transport bar over the viewport as a
separate owned window, because a child control over a `FLIP_DISCARD` swap chain does not composite; its remarks name
"drawing the controls inside Direct3D" as the alternative refused only because it would put them beyond UIA. Dear ImGui
draws inside the same D3D11 frame, so UI over the 3D view stops needing a second window, and UIA is no longer a
requirement (accessibility here serves tests).

**What was compared (2026-10-18, sources read that day):**
- **Dear ImGui stack**: Hexa.NET.ImGui (MIT, docking branch, generated bindings) with its `Hexa.NET.ImGui.Backends` D3D11
  backend drawing into the viewer's existing device; widget lookup by name through `ktsu.ImGui.Probes` or the same idea
  written here; our own small test driver for input injection and frame stepping around the D3D11 host. The official
  Dear ImGui Test Engine is free for this project (individual, OSI-licensed and under the turnover threshold) but has no
  C# binding; `ktsu.ImGui.App.Testing` is built on its own OpenGL shell and a CPU rasteriser, so only its Probes fit.
- **Avalonia**: mature, MIT, headless testing and native controls built in; the 3D view would embed either as a native
  child window (no UI over it) or through `ICompositionGpuInterop` with a shared keyed-mutex D3D11 texture.
- **egui** was ruled out: it is Rust, and Rust is refused for this project.

**What this does not decide:** the order of the port, the test driver's shape, and the Linux renderer (D3D11 to Vulkan
or OpenGL), which is the larger job under either toolkit. Text input, IME and file dialogs need a native helper under
ImGui; that is part of the port's design. The icon's source already lives outside the WinForms project, at
`assets/icon.svg`.

## D224 — a demo without its map still opens, soft and not advertised; it is not a supported play mode (2026-10-19)

**The occasion.** During a frame-cost measurement the viewer ran an "empty view" (a free camera aimed at nothing) to
separate per-draw cost from per-frame fixed cost, and the owner saw a window that drew neither map nor HUD. TF2 will not
play a demo whose map is missing: it refuses and tells the player to download the map. This viewer opens the demo and shows
what the demo carries without a map, which is an addition above Valve (`an-addition-above-valve-is-allowed`).

**The owner, in his words.** First, as an opinion: *"i dont think this should be an expected play mode of our viewer, no one
is going to want to play a demo without a map, but it should be possible for this exact testing reason"*. Then, when asked
whether to record it as "possible, not advertised, not supported": *"well i mean, lets not cut it off arbitrarily, we auto dl
the maps so, a regular user should never run into it, and id rather it fail soft then fail hard in a no map available
situation"*.

**What follows from it.**
- **It stays possible, and a missing map fails SOFT**: the viewer keeps running and shows what it can, rather than refusing
  to open the demo or ending in an error. It is the right behavior for the testing it serves (an empty view is a legitimate
  measurement input, and has no TF2 equivalent to compare with) and for the rare real case.
- **It is not a supported play mode.** The user guide, README and `--help` do not describe it as a feature, and no test or
  golden depends on it looking like play. A regular user never meets it, because the maps are downloaded automatically.
- **Nothing is cut off arbitrarily.** No code is added to refuse a map-less demo, and none already there to survive it is
  removed.

**The viewer tells the user when there is no map.** Asked whether a visible message belongs here (a message is a
different change from refusing), the owner: *"that question's answer is a yes, we should tell the user when theres no map,
but i think we already do in the status bar"*. What the code shows so far: `MapProvider` builds `"No map for <demo>: <reason>"`
when the fetch fails (`MapProvider.cs:341`), and `OpeningSequence` and `LaunchOptions` already mention fixing a viewer that
sat on no map "with nothing said". **Unverified:** that this message reaches the status bar in every path that leaves a demo
without its map (a failed download, a map the install cannot find, a demo opened from the library); a test that opens a demo
whose map is absent and reads the status text is the check, and if it is not there it is a defect to fix, not a new decision.

## D225 — CI runs more of the suite and holds a higher floor, now that the pace has slowed (2026-10-19)

**The owner, in his words.** First as thinking: *"id kinda like to up the tests that can run on CI, and the floor boosted, the
floor wasnt hard because we are integrating and writting and moving fast, but now iits slowed down a bit"*. Asked whether it
was a decision or a brainstorm: *"thinking, but probably turning into a decision idk"*. Then, about when to do the work and
the memory experiment below: *"do it once the running agents are done"*, and, correcting which one he meant: *"i meant the ci
stuff but it works for both"*. That makes it a decision to do the CI work, after the agents running on 2026-10-19 finish.

**Why the floors were loose, and why that can change.** The floors guard only a DROP, and while the project was integrating
fast a tight floor failed every push; the workflow's own comments record floors that sat far below the real count and caught
nothing. The pace has slowed, so a floor can sit at the measured number again (the project rule: *"a floor must track the
number it guards"*, `docs/memory/read-the-trx-total-not-the-console.md`).

**What the work is** (the plan, not yet started): measure from the last green CI run, per project, how many tests are skipped
and why (no game install, no demos, no GPU, Windows only); convert the cheapest skips to synthetic fixtures (D38: synthetic
first) so CI can run them; raise each count and coverage floor to the number measured on CI (a CI floor has to be measured
on CI, never copied from a local run); and make the workflow read its floors from `build/gate.sh` so the two stop drifting,
which the workflow itself names as the fix. CI stays free of LFS bandwidth (`lfs: false`, the blob cache).

**Not decided here:** which skipped tests are worth converting, and the new numbers. They come from the measurement.

## D226 — every golden shot carries a sidecar of what it depended on; TF2's capture comes first and ours matches it (2026-10-19)

**The owner, in his words.** After a door comparison could not be reproduced because its camera was recorded nowhere (the lead
dug it out of an agent's transcript, and once took the wrong demo): *"is there a hook we can make that forces all the relevant
info to be captured with a golden shot?"* Then, on the order: *"and does them TF2 first, since TF2 can't pause properly and
still be controlled"* (`docs/memory/driving-tf2-demo-playback.md`: TF2 cannot rewind, a paused demo stops answering RCON,
a seek lands within a few ticks of the request). And: *"go ahead"*.

**What is decided.**
1. **The instrument writes the record.** A viewer `--shot <path>` also writes `<path>.json`, and a TF2 capture is accompanied by
   one from its session notes. A hook alone sees a command line, not what the viewer used, so the values are carried from
   where they were used (the instrument rule: never recompute a reported value by a second route, B243).
2. **TF2 first, ours matches.** TF2 is the constrained side; its sidecar records what it ACTUALLY did (the tick `demoui` read,
   not the one requested; the camera `spec_pos` read back; the ConVars read back after the session). The viewer takes
   `--like <tf2 sidecar>` and sets its tick, camera, viewport and `mat_*` values from it. A viewer shot with no TF2 sidecar to
   match is "ours only", labeled so, and cannot be paired.
3. **A hook enforces it** once the viewer writes sidecars (a hook that required them before would block every `--shot` run):
   a `--shot` command without its sidecar is refused with what is missing; a comparison pair is refused unless the TF2 sidecar
   exists, the viewer sidecar names it (`like`), and the demo hashes agree. It lives in `~/.claude/hooks/` with its reasoning in
   the script header; the owner said to go ahead, so it is wired by the lead.

**The sidecar format** (`<image>.json`; unknown fields are kept, missing required ones are refused):
- common: `schema` (1), `side` (`"viewer"` or `"tf2"`), `captured` (UTC time), `demo` (file name) and `demoSha256`, `map`,
  `tick` (the tick the capture ACTUALLY showed, in the viewer's numbering), `camera` (`[x, y, z, pitch, yaw]`), `viewport`
  (`[w, h]`), `convars` (name to value, read back from that side), `notes` (free text).
- viewer only: `gitSha`, `build` (Debug or Release), `args`, `env` (every `TF2VIEW_*` set), `like` (the TF2 sidecar's file name
  and its sha256, or null for "ours only").
- tf2 only: `client` (the build), `demoTickRequested`, `playbackPercent` read from `demoui`, `sv_allow_wait_command`, and
  `cheatsUsed` (the ConVars it touched and their restored values).

**Order of work.** The viewer sidecar and `--like` (an implementer, with tests: a shot writes a sidecar with the fields filled;
`--like` reproduces tick, camera and viewport from a TF2 sidecar), then the hook, then the TF2-side sidecar in the tf2 MCP
session notes. **Not decided here:** whether a golden TEST (the `HudGoldenImageUiTests` family) should read the sidecar to
set its own capture instead of constants; that is a later step once the files exist.

**Refinements, 2026-10-20, after the first implementation and a Fable review.** Owner's words in quotes.
1. **ConVars: only those that differ from their declared default.** *"only the ones that differ from defaults"*. The sidecar was
   listing about 47, mostly defaults. `--like` still applies every ConVar a TF2 sidecar names.
2. **`--like` on a demo-hash mismatch warns and still shoots**, recording the reason in `notes`: the TF2 sidecar's `demoSha256`
   is compared with the demo actually opened. The owner did not follow the hash point (*"I don't really get 2 and 3, but
   probably?"*), so this is the lead's default for what he approved; the comparison is also what the hook in item 3 will enforce.
3. **`gitSha` gets `-dirty`** when the working tree is not clean at the moment of the shot (same "probably"). It describes the
   tree at shot time, while the sha names the commit at build time; they can disagree, which is acceptable for a record of the shot.
4. **The F12-key hand screenshot writes a sidecar only in a Debug build**: *"have it write the sidecar only in debug"*, after
   the lead explained that the F12 meant the key and not the f12 demo. `--shot` writes one in every build, because the golden
   tests and the hook depend on it. The screenshot tidy-up deletes a shot's `.png.json` with its PNG.

## D227 — the lead publishes each release after checking it; betas 16-44 were never published (2026-10-20)

**What was found.** `gh release list` shows 45 releases, 16 published (beta.1 to beta.15, the last on 2026-10-04) and 29 still
DRAFTS (beta.16 to beta.44). Anyone downloading from the public repo got the 2026-10-04 build. The cause was a comment and a
habit: `release.yml` (commit `d8f65d34`, 2026-10-01, made by an assistant session under the owner's git name) said *"the owner
reviews the draft and presses Publish by hand"*. The owner, 2026-10-20: *"I've never published by hand so no idea where that
came from lol"* and, asked whether this was deliberate: *"it's a bug and something I didn't know about"*.

**What is decided.** The owner: *"do the publishing is yours"* (the lead publishes) and, on the 29 old drafts, the lead's
recommendation was taken after he first said *"publish them"* and then withdrew it: **publish only `0.1.0-beta.45`**. Its notes
(`RELEASE-NOTES.md` already holds one section per version, so they cover everything since beta.15) open with a line saying that
betas 16-44 were never published. The old drafts stay drafts; the owner can have them published later.

**The workflow still only creates a DRAFT**, because the lead looks at it first: the zip is attached, the title and notes are
right, the gate and CI are green. Then `gh release edit <tag> --draft=false` (it stays a prerelease). The false comment in
`release.yml` is replaced.

## D228 — match the engine's queued material system (render on a second thread) as parity; no offloading beyond parity yet (2026-10-22)

**The question.** Finding 98 found that TF2 queues its material-system calls to a render thread (`mat_queue_mode -1`) and we draw on
the game thread (B581). The owner asked whether this should be made parity if we can.

**What is decided.** The owner, 2026-10-22: *"yes, I approve that change"* — build the queued/threaded rendering as the engine's
`mat_queue_mode` does, keeping today's serial path as the engine's mode 0. His conditions: *"I'm not against going better than Valve
in the offloading to other threads, like the HUD could be if we figure out how, but don't force anything, let's just get parity
first."* So: parity first; offloading more than the engine does (the HUD, for one) is allowed later if the output is identical,
and is not done as part of this.

**What he believes about latency, and what is not yet known.** *"I don't think TF2 has a frame of latency, Source would be horrible
with a frame of latency, 1.6 had none, so I think if they have a +1 frame it's not held, but probably predicted or something or
able to be turned off, or not in the real game world, I don't know."* This is his expectation, said with *"I don't know"*; it is
not an established fact. The engine's actual queue depth and what blocks the game thread are in the closed `materialsystem.dll`
(finding 98 could not read them from the SDK). The first step of the work is the Ghidra read that settles it; what the engine does
is what we match. If matching it would make free-camera or mouse-look respond a frame later than they do now, that is reported and
the owner decides before it becomes the default.

**Follow-up, 2026-10-22 (finding 99, read from the binary).** The Ghidra read settled it: TF2's queue is one frame deep
(two double-buffered contexts; the game thread waits at `EndFrame` only if the previous frame's draw is still running) and
adds **no held frame**: input-to-screen is game time plus render time, as in serial mode, so the owner's expectation holds.
`-1` resolves to threaded mode on 2 or more physical cores. A design that held frame N until N+1 was built would be a
divergence. The render thread still needs a frame snapshot first (the prototype in finding 98 section 7 measured at most
about 0.5 ms without one), and the saving estimate stays 1-2 ms of 13.4, not the whole gap.

## D229 — `mat_queue_mode` defaults to TF2's -1: threaded rendering on 2 or more physical cores (2026-10-23)

**What is decided.** The owner, 2026-10-23: *"and yes make our default the same as tf2's so we use as many cores as we
have available"*. Beta.49 shipped `mat_queue_mode` defaulting to 0, which D228 held back until the queue was measured.
It now defaults to the engine's own `-1` (the default string at `0x1800b69b4`, finding 99).

**Why.** The engine's default is parity, and parity and fps gains are pre-approved. The measurement that held it back
is now done: 13.04 to 11.25 ms on f12 (`measurements/2026-10-23-queued-render-thread-rung-2.md`).

**What changes for users.** On a machine with 2 or more PHYSICAL cores, the viewer draws each frame on a second thread
by default. On one core it draws serially, as before. `+mat_queue_mode 0`, or the same line in `settings.cfg`, brings
back the old behaviour. A `settings.cfg` saved earlier holds the default only as a comment, so it follows the new
default. The engine's other fall-backs to 0, `-threads` among them, are in finding 98 section 10.

## D230 — the viewer's file log is written by a background thread; the caller only enqueues (2026-10-24)

**What is decided.** The owner, 2026-10-24: *"async the f\*\*\*ing out of it, background thread should be where
basically all logging is done nowadays. It's even better there architecturally since it can run independently of the
main CPU core locking up and the program itself locking up."* Settled; not to be relitigated.

`FileLogWriter.Write` puts the line on a bounded queue and returns. One named background thread (`file log writer`)
writes the queue in order and flushes once per drained batch. `Flush(timeout)` drains on the calling thread; the three
crash handlers in `Program.cs` (`ThreadException`, `UnhandledException`, `UnobservedTaskException`) and
`AppDomain.ProcessExit` call it, and `Dispose`, which runs last in `Main`, drains and closes. Timestamps are taken when
the line is formatted, before the enqueue. This supersedes the per-line `AutoFlush` that B191 kept.

**Why it follows.** B595 part 3 (`measurements/2026-10-24-b595-log-writer-stalls.md`) measured 6 of 7 frames over 100 ms
as the main thread blocked on the per-line flush (lock wait ~0; flush 9.7-291.9 ms a run on the main thread, ~320 writes
a run). With the file log held at Warning, frames over 100 ms went 7 to 0 over 5 interleaved 60 s runs. Only a writer
thread takes the main thread off the disk whichever line is slow; demoting lines one at a time (B191, B591) never could.

**The queue: bounded at 65,536 lines, drop-oldest, counted.** The main thread must never wait on disk or on a full
queue, so blocking is out. Unbounded is out too, because a disk that stops answering would then grow memory without
limit. Dropping the OLDEST keeps the tail, which is the part B191 kept `AutoFlush` for. Each gap is written into the file
as `(N log lines dropped here: the queue was full)` where it happened. `--measure` prints the dropped count and the
queue's high-water mark.

**The trade, named.** A hard kill that skips the handlers (End Task on a hung viewer, a native crash that takes the
process without unwinding) loses the lines still queued at that moment. Measured in
`measurements/2026-10-24-d230-async-file-log.md`. The owner's reasoning on it, 2026-10-24: *"When users hard kill,
it's normally because of a freeze, meaning you more than likely have the up-to-date logs. That's a very edge case, and
it probably only really shadows weird glitches, like a program that crashes when ended by Task Manager."* Why that
follows: the writer thread keeps draining while the main thread is frozen, so a freeze leaves the current log on disk.
That is better than the synchronous log, which stopped writing when the thread that wrote it hung. The loss window is
only the lines queued at the instant of the kill. A normal close goes through `Dispose`, and the viewer's shutdown is
short, so only End Task on a hung viewer is a true hard kill.

## D231 — CI pins .NET SDK 10.0.402 for a day while 10.0.403 cannot be downloaded (2026-10-25)

**What happened.** CI run `ab5648ce` failed on both jobs in the install step, not in any test: the runner's installer
could not fetch SDK 10.0.403 or runtime 10.0.14 (`dotnet_install: Error: Could not find .NET Core SDK with version =
10.0.403`; the blob download from `dotnetorigin.blob.core.windows.net` failed). Two reruns failed the same way. The
workflows ask for `10.0.x`, so they follow whatever Microsoft lists as newest, and the listing ran ahead of the files.
The last green runs used SDK 10.0.402 and runtime 10.0.13. Locally, both gate phases had passed.

**The owner, 2026-10-25, when told CI was red for that reason and that the options were to wait or to pin:**
*"pin the older one for now, we will unpin tomorrow, and get it green to merge and release and keep working."* When
the assistant had instead paused everything over the red CI, the owner said it had *"stopped all work for this bs"*.

**Decision.** Every `setup-dotnet` step in `.github/workflows/` uses `dotnet-version: '10.0.402'`, each line marked
`TEMP-PIN` with the unpin date, 2026-10-26. To unpin: replace `'10.0.402' # TEMP-PIN...` with `'10.0.x'` in
`test.yml`, `codeql.yml`, `release.yml`, `fuzz.yml` and `mutation.yml`, and watch the next run's install step. The
reasoning for pinning rather than waiting was the owner's: keep merging and releasing while a Microsoft rollout
finishes. The cost of a pin is that someone has to remember to remove it, which is why each line carries the date.

**Unpinned 2026-10-26** as planned: `https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.403/dotnet-sdk-10.0.403-win-x64.zip`
and the 10.0.14 runtime both answered HTTP 200 (300,745,255 bytes for the SDK). All `setup-dotnet` steps are `10.0.x` again; the
first run after the unpin is the check.

**Not a defect in the repo.** This is the same class as `docs/memory/runner-migration-notices-are-not-defects.md`: an
upstream change, observed by rerunning, not a fault to fix in the code.

## D232 — the cached visibility filters match the engine's answer, not its structure (2026-10-25)

**Context.** B578 (`docs/RISKS.md`) filed that the viewer judges five visibility filters over the whole draw list every
moment, where the engine caches its verdicts and re-judges at trigger points (`UpdateVisibility`). Finding 104 re-read
the engine and found the premise too wide: **three of the five are judged every frame in the engine too**, in
`DrawModel` — the followed player (`c_baseplayer.cpp:1445-1456`), his weapon under an in-eye observer
(`c_basecombatweapon.cpp:481-493`), and the respawn-room visualizer (`c_func_respawnroom.cpp:48-64`). Caching those
three would have CREATED a divergence, not removed one. Only the holstered weapon, the disguise and the vision filters
are cached by the engine.

**The question the owner was asked.** For those three: match the engine's ANSWER (judge every moment, so the drawn set
is the engine's wherever the engine is not stale), or its STRUCTURE (judge only at the engine's trigger points, keep
stale verdicts where no trigger fires, and rebuild a history on every seek).

**The owner chose "Same answer"**, the recommended option: keep judging every moment. The owner gave no further reason.

**Why it follows (the assistant's recorded reasoning, not the owner's words).** Judging every moment draws exactly what
the engine draws wherever the engine is not stale. The engine's stale cases (a viewer team change, a vision-flag change:
neither has a trigger) are quirks of a live game, not behaviour to reproduce in a viewer that rebuilds scenes per moment
and seeks. The measured cost is at most about 0.02 ms (`measurements/2026-10-24-drawlist-parts.md`), so the structure
would buy nothing in frame time.

**The earlier push in this thread (typos fixed).** The owner had asked for the caching on performance grounds: *"that
has to have a fps increase by not checking every frame, there is no way a frame check isn't heavy"*. **The measured
answer:** the filters cost 0.06 ms after the comparer fix (the `HashSet<SceneProp>` hashing the whole record, now by
reference), and the whole drawlist 0.22 ms. A per-frame check was not heavy.

**Corrective finding.** B578 was drawn too wide, as above. `FirstPersonVisibility` and `RespawnRoomVisibility` are
parity as they are. B578 is closed by this decision; see finding 104.

## D233 — player animation picks a sequence the way the engine does; the deterministic pick is dropped (2026-10-25)

**The question.** Where a model has several sequences for one activity, does a player's main sequence take the heaviest
(first of a tie) every time, or the engine's random weighted pick, held until the activity changes?

**The owner's words:**

1. *"the random mode seems to be more parity actually than how you implied it"*
2. *"it sounds to me like we can drop the deterministic, because it doesn't really help anything, it's just a straight
   divergence"*
3. *"it's really this divergence gains us nothing real, it's a bad divergence"*

**The assistant's mistake, stated plainly.** It had called the deterministic pick the engine-matching one because it
equals `SelectHeaviestSequence` (`animation.cpp:413-437`) — a different function from the one the player path calls,
`SelectWeightedSequence` (`multiplayer_animstate.cpp:1170`, `animation.cpp:277-335`) — and had defaulted to it. It had also
argued that a random pick would flicker; that was true only of a stateless port, because the engine keeps the roll only
when the activity changed (`multiplayer_animstate.cpp:1171-1172`), so it rolls once and holds.

**The decision.** Engine behaviour only, no setting: rolled by weight on an activity change and held; a current sequence
of negative weight kept (`animation.cpp:291-297`); a failed lookup is sequence 0, unrolled (`:1174-1177`). **The one
addition** is the seed: the roll comes from (entity, activity, the tick the activity began) rather than a running RNG, so a
replay or a repeated seek shows the same pick. It changes which value comes up, not how often each does.

**Why it follows.** A setting that switches to a divergence keeps the divergence alive and gains nothing; the seed is the
only part a viewer needs that the engine does not (the engine never seeks). Implementation, tests and cost: RISKS B584,
`measurements/2026-10-25-d233-activity-tuples-cost.md`.

**Seeks — the owner's decision, the same day.** The first cut keyed a seek's roll on the landing tick, so landing in the
middle of an activity could show a different variant from the one playing through it showed. Offered three options —
recover the real start, a pick fixed per player and activity, or accept it as is — the owner chose *"Recover real start
(Recommended)"*. No further reasoning was given; the option's own case was that it is the only one where a seek and a
play-through agree while keeping the engine's once-per-activity roll.

**What it became.** The tick an activity began is never remembered, only recovered: on every activity change, first
sight, seek or forward jump past four ticks, a backward scan over whole ticks finds the start of the stretch the player
is in, so playing and seeking run the same code. A tick he was not drawn on (dead, not yet joined) is passed over, since
a dead player is not animated and `ClearAnimationState` leaves the main sequence alone (`multiplayer_animstate.cpp:136-146`);
he respawns into the variant he died in. Gestures needed no scan: each carries its own start, and the roll is seeded on
it (`AddToGestureSlot` rolls once, `:616-688`). Ceilings, cost and what remains: RISKS B584.

## D234 — a demo rewind is bounded only for a provably simple file; everything else re-reads from the start (2026-10-26)

**The question.** `DemoPlayer.Restart` starts a rewind's re-read near its target instead of at the file's start (batch-31
review 2: 115k commands a rewind on etf2l-12025 before, ~40 after). Three reviews in a row each found a file shape where
the bounded start left the parse-ahead list, and sometimes the view, different from a fresh read's — a tick gap, a
backward run, a backward run after a synctick, signons with no synctick — and the fourth listed more.

**The decision — the owner's and the lead's, relayed by the coordinator:** *"stop chasing edge cases; make the bound
CONSERVATIVE."* At load, decide once whether the file is simple; if it is, use the bounded restart, otherwise the
unbounded one exactly, "correct by construction". No reasoning beyond that was given; the record of three reviews, each
finding a new shape, is the context it was given in.

**What it became.** Simple is an opening closed by a synctick or stop, then a trailing run of `dem_packet`s whose ticks
never step back (`DemoPlayer.Simple`, whose remarks carry the proof). The bounded start sits past the body's first
packet and is counted from the last packet read. Held by `DemoPlayerRewindPropertyTests` (600 seeded synthetic demos,
every target, view + list + `m_bInterpolateView` against a fresh player) and the four hand-built shapes. **One
correction the coordinator's sketch did not have:** the first cut also required the opening's signons to be ticked past
every packet, which a sweep of real demos showed the era specimens fail (opening signons at 158 and 6,041); the proof
does not need it, so it was dropped and the start moved past the body's first packet instead. How many real demos are
simple, and what a rewind costs on each path: `measurements/2026-10-26-pov-recorder-seek-scan.md`.

## D235 — the model constants stay discarded per draw; the D3D11.1 constant rings are reverted, the occlusion batching kept (2026-10-26)

**The question.** B597 put the opaque models' 5 µs a draw on their two buffer maps, an interpolation, and the obvious
fix was the D3D11.1 one: write constants into a ring mapped `WRITE_NO_OVERWRITE` and bind each draw by offset. Built on
`perf/model-pass-constant-ring` (per-slot rings for the model, bone and material constants) beside a second change, the
occlusion proxies in one upload a frame.

**What was measured** (measurements/2026-10-26-b597-constant-ring-and-occlusion.md). The three constant maps are 0.10 ms,
about 9%, of the pass's 1.14-1.15 ms; the face upload, per-batch binds, model proxies, cubemap search and string-keyed
reports are the rest. Matched by load, the rings cost **+0.011 to +0.017 ms** in OpaqueModels and +0.011 to +0.013 in the
world; the occlusion batching took the Occlusion pass from 0.37 to 0.18 ms and the render thread down 0.19-0.21 ms.

**The decision — the owner's, relayed by the coordinator:** *"Revert, keep occlusion".* No reasoning beyond that was given;
it was given against those numbers: the rings were a second code path that measured slightly slower, aimed at a cost that
turned out to be 9% of the pass. The occlusion batching, the per-call-kind instrument (`SubmitSpans`) and a
byte-identical test of the occlusion change stay; the rings, their tests, `TF2VIEW_CONSTANT_RING` and the `--measure`
ring line go. The rings-off runs (condition R) measured the state that ships.

## D236 — the face cache is reverted: on f12 no face holds still for a frame (2026-10-26)

**The question.** B597's largest model-pass span is the face upload (0.27 ms, 3.16 MB a frame on f12). The first lever
tried was to skip the upload of a face whose floats had not changed since its last draw: a stamp per write carried on
`ModelInstance.FlexWritten`, and a device buffer per face re-sent only on a new stamp (`perf/b597-flex-upload`, `e784275c`
and `f1f94056`). The output was identical: a six-frame pixel A/B, a scene test, and `0 changed` from the queue verifier.

**Measured** (`measurements/2026-10-26-b597-face-cache.md`, eight interleaved runs, none discarded): **under 1%** of the
5.4 faces drawn a frame held still since the previous frame. Flex CPU was 0.277-0.295 ms with the cache against
0.270-0.277 without it, and the frame's high end was 9.77 ms against 9.60. The weights are taken at the continuous
render time, and TF2's idle scenes move the face continuously. The engine also recomputes them on every draw
(`c_baseflex.cpp:1147-1156`), so these faces really do differ from frame to frame.

**The decision — the owner's, relayed by the lead:** *"Revert (Recommended)"*: revert the stamp, `FaceStreams` and the
per-face buffers in a commit of their own, so the measurement history stays readable (`7e3490ec`). The owner gave no
reasoning beyond choosing that option, and the numbers above are what he was shown. The spans that told held faces from
uploaded ones were reverted too, because they mean nothing without the cache. **What follows instead** is the bytes:
each upload sends a model's whole stream, yet a flex reaches only about a third of a soldier's slots (finding 92 section
4). That work is measured and decided in `measurements/2026-10-26-b597-flex-extent.md`.

## D237 — the release keeps its `-beta` name and is never a prerelease; supersedes D204's "pre-release" (2026-10-27)

Owner, 2026-10-27, after beta.54 was published with the pre-release flag: *"release it i dont do prerelease bs that
never gets a real release thats worthless"*, and, asked why a prerelease at all: *"no one can use it"*. On the name:
*"ive made the call to keep the beta name the last time i asked about it, ive asked about that naming convention about
4 times, and this is the first im hearing about that prerelease convention"*, and his reason for leaving it: *"changing
it now really doesnt do anything"*. **The `-beta.N` name stays; do not ask about it again.**

**The pre-release flag was an assistant's wiring, never his choice.** `release.yml` (`d8f65d34`, 2026-10-01) passed
`--prerelease` for any tag containing a `-`, and D204 recorded beta.1 as "published as a pre-release" under his words
about wanting *"downloads and beta testers"*, a goal and not a label. GitHub does not tie a `-beta` name to that flag; the
workflow line did. Nobody told him the two were linked. The flag hid every release from the Latest link, so testers
following the repository's front page never saw one, which is the opposite of the goal.

**What changed:** the `--prerelease` line is gone from `release.yml` (`8042477e`); beta.45 to beta.54 were switched to full
releases and beta.54 is Latest; publishing now means `gh release edit <tag> --draft=false --prerelease=false --latest`
until the draft is created without the flag (memory `the-lead-publishes-releases.md`). The Discord post for beta.54 had
already gone out labelled "prerelease" and stays; the workflow labels a post by the flag, so later posts read "release".

## D238 — the first-person origin is retimed by the server's tick, above Valve, on by default as `demo_retimeview 1` (2026-10-27)

**The owner, 2026-10-27**, on finding 106 (a POV demo whose camera stutters in TF2's own playback, because each
`dem_packet` is stamped with the client's arrival time): *"we would fix it above valve, the information seems to be
there, just need to be properly spread out"*. So this is an addition above the engine
(`docs/memory/an-addition-above-valve-is-allowed.md`), not a parity fix.

**What Valve does, and what we depart from.** `CDemoRecorder::GetRecordingTick` (`engine.dll` `0x180071f80`) stamps a
multiplayer recording's packets with `TIME_TO_TICKS( net_time ) - m_nStartTick`, the client's wall clock when it wrote
the packet. `CDemoPlayer::InterpolateViewpoint` (`0x180072180`) pairs the recorded views on that stamp, so network
jitter (two packets in one tick, none in the next) becomes uneven camera speed. Every packet also carries the server's
own tick (`net_Tick`), and the recorded origins follow it. With `demo_retimeview 1` the ORIGIN alone is paired on that
server tick instead, placed on the stamp's axis by the delay most packets arrive with over the 333 packets either side
(`DemoPlayer.ServerTimed`; about 5 s at 65 packets a second). The view angles stay on the stamp, because the recorder
writes them from `cl.viewangles`, the client's clock. Reading, the parse-ahead, the rewind and the snaps' current view are
unchanged. The origin takes the engine's pair whenever any queued `FDEMO_NOINTERP` packet lies between the outermost
ends of its own pair and the engine's (a hold counts as a pair). That covers a cut placed one tick early, two or more
ticks early, lifted above its stamp, or held past a gap, so the cut frames are the engine's.
`DemoPlayerRetimeViewTests` covers each case against the engine. It took two reviews:
- Before the Fable review of `4c4b247b`, a cut placed a tick early cut the origin a frame before the angles and then held
  it.
- The round-2 rule checked only the pair's two ends and its cut branch. The Opus review of `b7a8a751` found a cut two
  ticks early, and a held cut, still getting through.

**Two steps accepted as the price.**
- **The hull's edges.** The frame a cut enters that span, and the frame both pairs clear it, the origin moves between the
  server's blend and the engine's. That step is up to one tick of motion. It is the accepted cost of every cut frame being
  the engine's. Its size on the three demos was not measured.
- **The first frames on a packet placed after its stamp.** This happens at the start of playback, or on a seek that lands
  on one. The target lies before every queued placement, so there is neither a pair nor anything to hold, and the origin
  is the engine's blend. When the server's pair appears, the origin steps by up to one tick of motion.
  `InterpolateViewpoint_FirstFramesOnAPacketPlacedAfterItsStamp_AreTheEnginesThenTheLine` asserts the exact values on
  both sides of the hand-over, from the start and after a seek back onto it.

**How to switch it off.** `demo_retimeview 0` in a config or at the console gives the engine's answer bit for bit
(`DemoRecordingStampConformanceTests`). The name is ours (D79 rule 2); `cvarlist.log` has no such ConVar.

**Where it falls back.** Wherever a packet carries no `net_Tick`, or its placement would be more than the parse-ahead's 8
ticks from its stamp, the stamp is used: old demos and clock steps fall back to the engine.

**A change of the usual delay that reverts within 333 packets is not taken** (rounds 4 and 5, measured). Each change
moves every later placement by a tick, and rgl has two near-tied delays: their commonest traded the lead 252 times, 231
of them back again within a window.
- **Round 4** held the delay in force until a challenger led it by more than 33 packets. That cut the trades to 17, but a
  real one-tick step was followed about 17 packets late (deduced from the margin), and a step in a run's last ~170
  packets never.
- **Round 5 replaces it.** A change is taken at the very packet the commonest delay changes, unless the delay in force
  is the commonest again within the next 333 packets.
  - A clean step is followed at its own packet; a test holds that.
  - A noisy step, where the old delay is the commonest again now and then, is taken only after its last such return.
    Chained returns have no limit, and a test holds the rule.
  - rgl, measured: 14 changes, none back. Each change's lag behind the first commonest change toward it is 0 five times;
    2, 4, 6 and 12 once each; and 249, 605, 2,801, 3,320 and 13,281 packets once each. Those last five are long
    near-ties holding the delay they started with.
- **A near-tie, and a run's tail** (round 6, decided). The window at a run's first packets looks forward only. In a
  near-tie that lasts, the delay it picks is kept to the run's end, and that is intended: both delays are common there,
  and holding one is what stops the trades. A change with less than 333 packets of the run ahead of it is held, because
  nothing ahead can show it lasts. The price is that a real step in a run's last 333 packets is never taken; those packets
  stay a tick off.

**The repeat memo reads the ConVars on every call**, so a change made while paused applies at once. No cache was added.
- **Measured, per call:** about 0.44 µs, a hot loop in Release over a stand-in for the settings and console lookups.
- **Deduced, per frame:** one read more while playing and two while paused, from the two callers that ask each moment
  (the camera, `SpectatorView.cs:66`, and the recorder's body, `IMomentSource.cs:257`). That is under 0.001 ms.

**A SourceTV demo is not a fallback.** Its packets DO carry `net_Tick` and are placed. They land on the stamp only
because SourceTV stamps with the server's own `host_tickcount`, a constant delay. On the 2013 foundry SourceTV specimen,
measured with the probe, all 5,972 packets were placed exactly on their stamps. The demo also records no view, so
`InterpolateViewpoint` answers null at every one of its 23,899 ticks with the setting on and off. The setting changes
nothing there.

**What it does not need to fix: the world.** Every other entity's origin is interpolated by its changetime, the
entity's own `m_flSimulationTime` (`ScenePropTrack._appliedAt`, B273), not by its packet's stamp. In this port that
changetime reaches the stamp axis through the packet, as a server-axis lag applied to the demo tick. So whether the
world carries the jitter was measured rather than assumed, with the probe's world-pacing section on the subject.
- **Method.** Every other player's drawn origin from `DemoTimeline.PlayerAt` is put through ONE loop, frame cap and
  classification, alongside both cameras.
- **Excluded.** Dead or undrawn frames, and frames faster than `demo_interplimit`, end a segment, so a respawn is not
  measured.
- **Result.** Mean speed over the local median, after a lone stamp, a shared stamp, a step of 2 and a shared step of 2:

  | series | lone | shared | step 2 | step 2, shared |
  |---|---|---|---|---|
  | camera, setting off (the positive control) | 1.11 | 2.66 | 0.78 | 1.83 |
  | camera, setting on | 1.01 | 1.00 | 1.02 | 1.01 |
  | the other players | 1.06 | 1.10 | 1.10 | 1.13 |

  The medians are 1.000 in every class of the camera with the setting on and of the players. For the camera with the
  setting off they are 1.990 after a shared stamp and 0.714 at step 2.
- **Verdict.** The camera's pattern is absent from the world. A residual 3–6% rise on shared stamps is unexplained. rgl
  is in the measurement file.

Each player still paces unevenly on his own (CV 0.46–0.68 once deaths and teleports are excluded), which is not examined
here. The recorder's body follows the view it is placed from, so it moves with the camera.

**The open question, as the owner's rule asks.** Why does Valve not do this? *Interpolated:* nobody needed it. The
SourceTV recorder stamps with the server's own `host_tickcount` (`0x18019baa0`), and the single-player branch uses a
tick counter, so only a POV recording over a jittery connection shows the stutter. The measured
result, and what it does not fix, is `docs/measurements/2026-10-27-retime-view-by-server-tick.md`.

## D239 — merge B581 rung 3 step 1 (the pose into its own half); the one UI-suite hang is filed as a flake, B609 (2026-10-28)

**The owner, 2026-10-28**, on the double-buffer-pose change (merged as `35000cda`) and its one phase-2 hang: *"merge it, file the hang
as a flake, i think it was probably just a slow load because tf2 was open or somethign"*. The text is his, verbatim,
with the typo kept.

**The decision:** rung 3 step 1 merges.
- What merges: the pose's outputs held per pose half (`PoseHalves`), and the wait for the frame in flight moved to
  after the pose (`FinishDrawBeforeEffects`). It measured −0.49 ms (7.2%) of f12's steady first-person frame
  (measurements/2026-10-28-double-buffer-pose.md).
- `PausedSoundUiTests.Footsteps_HeardWhilePlaying_StopWhenTheDemoIsPaused` hung once. It is filed as a known flake,
  B609, rather than holding the merge.

**His reasoning is his own:** a slow load, with TF2 open on the same machine. **The evidence neither confirms nor
refutes it.**
- The one hang came on the day's first and slowest suite (11 m 8 s), at 87% memory load, with TF2 running.
- But loads measured 53-65 s on both builds against the test's 300 s bound. The failed viewer stopped logging about
  4 minutes before the timeout, where a merely slow load keeps writing its rate report each second.
- The like-for-like control found 0 hangs in 6 clean baseline suites and 0 in 6 branch suites. That leaves the branch
  at 1 in 12, which cannot be told apart from the baseline at that count.

What would decide it next time, the `queue stall` report, and when B609 reopens, are in B609.

## D240 — the measurement gate accepts a labelled amendment; 21 old measurements get a Verdict written after the fact (2026-10-29)

**What happened.** Merging B259 was blocked: `.claude/hooks/tf2-measurement-gate.ps1` (gate 2) denied every
`git commit`, on any branch, because of `docs/measurements/` files from 2026-10-22..27 that were already on main.

**Three separate causes:**
- **A hook bug.** The hook decoded `git cat-file` output with the console code page (437 when launched from a shell), so
  a UTF-8 `…` came back as three characters and every section containing one looked edited since its run. Fixed by
  setting `[Console]::OutputEncoding` to UTF-8 at the top of the hook. *Evidence class: measured* (a replica of the
  section comparison printed 915,199,170 against 8230 for the same character).
- **21 files with a Result and no `## Verdict` heading**, or a Prediction whose Verdict never said confirmed, falsified
  or inconclusive. Genuine against the hook's own rule.
- **Three files whose Control or Method was amended after the run**, each with a sentence saying so: `f12-camera-breakdown`
  ("added after R1/R2 and before it runs"), `burst-walk-and-pose-copies` ("Changed from the plan"),
  `b597-constant-ring-and-occlusion` ("Added after this record was committed").

**Owner, asked how to clear the 21 (options: delegate Verdicts to a bounded-task agent, loosen gate 2 to touched files
only, or clear it himself):** chose to delegate the Verdicts, then added *"shit i didnt actuallyy read all those options
but its ok"*. **Asked what to do about the three amendments (restore the original text, or loosen the gate for labelled
amendments):** *"loosen the gate i guess"*. His reasoning is not given beyond that; the hedge ("i guess") is his.

**What was done.**
- Gate 2 skips a frozen section whose current text contains "added after", "changed from the plan" or "amendment". The
  label tells the reader; **the hook does not check that the original text survives**, so a label can excuse a rewrite
  (the burst-walk amendment did replace the plan's text). Sequence-test cases added first and seen red: 2 of 2.
- A bounded-task agent (sonnet) added a `## Verdict` to the 21 files. A fresh Verdict ends "Verdict written 2026-10-29
  after the fact from the Result above; the run itself was not repeated", and an existing one that lacked the word ends
  "Verdict extended 2026-10-29 …". No frozen section was touched; one heading was renamed (`main-thread-cpu-profile`:
  "What this settles…" became "Verdict: what this settles…"). The agent's text was read in full before it landed; **its
  figures were not re-checked against the raw output**, only against each file's own Result.

**Number note:** the specimen branch held entries also numbered D240 and D241, written before this merge. The
decision-number check refuses a gap (`build/assert-decision-numbers`), so this entry took D240 on main, and **those two
were renumbered to D241 and D242, with their citations, when `origin/main` was merged into the specimen branch
(2026-10-29).**

## D241 — era specimens must be comparable: a per-era difference is fixed in the script, or documented as the build's (2026-10-29)

**The owner, 2026-10-29**, relayed by the lead after the 2008 specimen's dispenser was killed at 44 % built: *"any
differences like that should be fixed, it lets us obviously see and notice changes too, which should be documented"*.
His reasoning, in his words: fixing them is what lets a real change between eras be seen.

**The decision:** every difference in what an era specimen contains (build times, unknown commands, a name that does
not take, bots, conditions, voice, buildings) is handled one of two ways:
- **fixed in the script**, where the build allows it, so the eras record the same thing;
- **documented as an era difference**, where the build itself behaves differently, in the per-era "differences
  observed" table of `docs/measurements/2026-10-28-era-specimens-v2-plan.md`, with its evidence class and whether it
  was fixed or is inherent.

The first fix under it: the Engineer step waits until both buildings read finished in the demo being recorded, instead
of a fixed `wait` (same document, the 2009 run). The table is the only list of differences; this entry does not
restate it.

(Number note: the plan document reserved "D240 at time of writing" for the gcor swap decision; that entry takes the
next free number when it lands.)

## D242 — the shared specimen script names the player `PinKushin`, ASCII (2026-10-29)

*Owner-voiced.* **The owner, 2026-10-29**, on the UTF-8 name `Пётр大将` in `tools/specimen/tf2ds_specimen.cfg`: *"fix the
name to my name, so we dont have to wworry about it PinKushin"* [typos kept as spoken: "wworry" is "worry"].

**The decision:** `ds_extras` in the shared specimen script runs `name PinKushin`, an ASCII name, on every build.

**Why it followed:** on build 3258 a UTF-8 byte in the alias ends its quoted body early and the rest of the line runs
at once at top level, so the shared cfg defined a broken `ds_extras` there (measured, run 9 of
`docs/measurements/2026-10-28-era-specimens-v2-plan.md`); on 3420 and 3862 `name` does not take at all. An ASCII name
removes one per-era difference from the specimens (D241) instead of documenting it. The owner gave no further reason.

**What it does not touch:** the UTF-8 name finding (the old 2013 POV demo in gcor) stays as it is. Pairs recorded
before this carry whatever name took in each demo. A UTF-8 name test, if wanted, is a separate dedicated specimen. The
plan document's differences table carries the dated row.

## D243 — gcor's era specimens are the 14 scripted ones, and the nine old ones leave in the same push (2026-10-29)

**The owner, 2026-10-28**, on the hand-recorded era specimens: *"They dont match and test enough, I manually just did
random stuff, they cant be compared against each other."* And, when the swap was put to him as his call: *"we will be
changing the gcor, we have to"*. On the build for 2010: *"ok 4231 it is."* On the live pair (protocol 24, already in
gcor): *"yes put it in, that is the modern control, for the most part, although maybe not this weeks update idk"* [the
doubt about the current update is his, not a decision]. On timing, after the 14 files had been added locally and nothing
was pushed: *"they need to go at the same time though so github doesnt end up with a huge set."* On the six old demos
the retirement could not first remove because each was the only demo that answered some test's question: *"if they are
ones i made, they are orthless now"* [worthless; the manifest `source` of all six reads 'recorded by the owner']. On the
differences found between eras: *"those are fine go"*.

**The decision.**
- gcor's era specimens are the 14 scripted `…-spec-{pov,stv}-cp_granary.dem` files: builds 3258, 3420, 3862, 4231 (not
  4269), 4604, 1729296 and the live 11138802. Each was recorded with `tools/specimen/tf2ds_specimen.cfg` and that era's
  layer on its period client (D241); the per-era differences are documented in the plan record's table, not hidden.
- The nine old gcor era demos (the owner's own early recordings) are retired in the SAME push as the additions, so the
  committed set never holds both generations and the LFS cache key changes once. `z1800.dem` stays. gcor is 15 files.
- Every test that named an old demo keeps asking its question: onto a synthetic fixture where the engine's behaviour can
  be encoded (Damage layout at protocols 14 and 15, a model named only by a `dem_stringtables` block, fog colour byte
  order, ConVars, the recorder's feet), or as an lcor-only corpus test that SKIPS WITH A REASON on CI (the dead-recorder
  divergence, the prediction tests, the protocol-14 Damage sweep). The old demos were copied into lcor under their old
  names, not deleted. **CI coverage lost:** those lcor-only tests. They are listed in B611 and the plan record.

**What it cost, found on the way (each recorded where it is read):** the scripted voice is microphone input in every era
(the wav was read relative to the wrong folder; `docs/findings/02-net-messages.md`, 'Correction, 2026-10-29'); a real
decoder bug (a game event's non-UTF-8 string, `player_changename`) was found and fixed; the NetTick test's run rule and
the Speex test's premise were wrong about what was recorded and were rewritten (D38).

**Two questions, put to the owner on 2026-10-30 and answered together: *"Both are fine I guess"*** [the hedge is his;
no reason was given]. (1) The scripted voice is microphone input in every era, not the tone (the wav was read relative to
the wrong folder): it is accepted as the documented state and is not re-recorded. (2) The owner's real Steam ID
(`STEAM_0:1:28447543`) is in the roster of the 2008 and 2013 pairs (measured), and probably the live pair (its roster
lists only SourceTV, so the ID was not read): it stays in the public repository. A re-record for either would have
changed the 14 files; neither is done. If either is wanted later it is a new re-record and a new swap, not an edit.

Supersedes the manifest's description of era specimens as ad-hoc recordings. It does not change D81, under which the
corpus's eventual home is still archive.org. Evidence: `docs/measurements/2026-10-28-era-specimens-v2-plan.md` (session
logs, differences table, the 4269 and 2013 re-records), `docs/measurements/2026-10-29-gcor-swap-prep.md`.

## D244 — a Water face inside a water view samples a snapshot of the target being drawn into: an interpolation, not parity (2026-11-02)

*The lead's pick, not owner-voiced.* The owner asked, through the lead, for B663 to be fixed. His exact words are not in
this record. The engine leaves the case undefined:
- It draws a brush entity's water face inside the refraction view (`viewrender.cpp:6033`).
- It binds the live render target to the face with no guard (shaderapidx9 `0x1800149b0` to `0x180023840`).
- D3D9 leaves sampling a bound render target undefined.

So no parity answer exists. The lead chose option (b) of four.

**The decision:** the face samples a copy of the target taken at the view's first water bind. That is what the target
holds when the bind happens, without the in-flight writes. It is copied lazily, once per view, and only when a water
face draws in that view.

**The alternatives, for the owner to revisit:**
- (a) Zeros, as D3D11 nulls the input. It was the state before this.
- (c) The previous frame's copy.
- (d) Skip the face. Not parity, because the engine draws it.

**Where it lives:**
- The choice is the one pure function `WorldRenderer.WaterSampleWhileDrawing`, so switching to (a) or (c) is a change
  in one place.
- The copy is `ViewSnapshot`.
- RISKS B663 holds the evidence.
- The tests are `WaterViewSnapshotConformanceTests` and `WaterViewInputsConformanceTests`.

## D245 — the lead implements inline on Opus or Fable; reviews stay subagents (2026-11-04)

**Owner-voiced.** *"5.5 is MORE efficient than 5, i literally saw less single agent usage with 5.5, but started using 2 agents at a time. So its all the cache writes from the sub-model imps, because they stupidly dont share a cache, yep go back to implementing inline as long as you are opus or fable model"*. Then: *"So long context isnt as bad as multiple cache writes."* The owner first delegated implementation expecting subagents' smaller contexts to be cheaper, and keeps the reviews.

**Evidence, measured from the transcripts of every project:** cache writes 50-60M a week in W33-W36, 452M in W42, 223M in W44, mostly implementer agents, while weighted use per call stayed about equal between lead and implementer. Reviewer agents were about 4% of W44. Whether the writes alone explain the limit is inferred: the limit's accounting is not visible.

**Changes D196's routing:** a lead on Sonnet or below still delegates implementation to Opus. Doc and mechanical work may go to cheap or free models. A fork, which should share the lead's cache, is allowed later if it is measured, and not while the weekly limit is low.

## D246 — rewind is instant again, and nothing above the engine may be lost to parity or memory work (2026-11-04)

**Owner-voiced.** *"I would have never authorized that, i was not told it removed our rewind, we were supposed to be fixing the memory load caused by having rewind and fps at that point in time"*; *"we spent like half of last month dropping memory usage, but it was NEVER authorized to drop a feature"*; *"Make a test that would have passed the previous code, but will fail now... and also make sure we are testing everything we do above valve parity, since the 100% parity rule is probably why the subagent fucked up"*.

**What happened.** B504 (2026-10-05) made every seek read the engine's skip frames, so a step back read from tick 0. A memory note then said the owner accepted the hitch; the owner never did, and that note is corrected.

**What changed.** After the opening, a step back (`RewindsAtOnce`) shows its tick at once: the moment is sampled, and the HUD and decals rebuild from their own windows, which is the path the code had before B504. Measured on f12, tick 60000 back to 59000: no walk, no frames read. `docs/ABOVE-VALVE.md` lists every addition with a test, held by `AboveValveConformanceTests`. `Rewind_AShortStepBack_ReadsNoMoreThanOneCheckpointSpan` was seen red on the code before this fix; the code before B504 reads no frames on a seek, read and not run, so it would pass.

**The trade, the owner's to overrule.** A rewind no longer deals the frames it would have read to the script-sound deck, so which wave a script sound picks after a rewind can differ from TF2 after `demo_gototick` back. TF2 has no rewind control to compare against. Forward seeks and the opening's own seeks, `TF2VIEW_SEEK_THROUGH` included, keep the engine's walk.

## D247 — the HUD's mode-specific panels with no specimen are parked; FPS work comes next (2026-11-06)

**What the owner said.** Asked whether to finish the small HUD gaps and then move to FPS, parking Mann vs. Machine's HUD,
Special Delivery and Power-Up mode on the flag panel, and choreographed `vcd` scenes in model panels: *"ok"*, after *"finish
up the hud so we can go back to fps work"*.

**What follows.** The small gaps — arena's "mid" render group, `IsControlStunned` and the disguise team on the progress
teardrop, team status's feigning spy and hell ghosts, the dormancy tests — are ported; the four parked ones stay filed under
B709 in `docs/RISKS.md` until a specimen in those modes exists. The freeze-cam screenshot check and the class panel's confirm
dialog never run in demo playback and are marked so, not ported. No reason was given beyond moving on to FPS.

## D248 — `cl_threaded_bone_setup` defaults on, above Valve's 0 (2026-11-07)

**What the owner said.** Asked *"Should `cl_threaded_bone_setup` default to on?"* after the fight measurement below:
*"yea do it"*. Earlier the same day, on hearing Valve ships threaded bone setup off because it "currently crashes": *"put
it on the roadmap"* (ROADMAP, "Parallel bone setup, above Valve").

**Why it follows.** On 2026-10-27, in a quiet f12 scene, the pre-pass saved 0.13–0.17 ms of setup with the frame inside
the noise, so it stayed at the engine's 0 (finding 105 C left the default to the owner). With f12's fight now the measured
gap (tick 5800, Beleleu, after the runtime's call-counting delay went to 0), three alternated pairs put the pose 0.3–0.7 ms
lower per fight second and the frame rate 3–15% higher (`docs/measurements/2026-11-06-detail-sprites-visible-leaves.md`).
The bones drawn equal a serial run's on every label (`docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md`, C)
and in `Instances_RootsPrePosedAheadOfTheDraw_DrawTheSameBonesAsSerial`. A user's `cl_threaded_bone_setup 0` is still
honoured. Listed in `docs/ABOVE-VALVE.md`.

## D249 — a filed open list is not a place to stop: finish it in the same run (2026-11-08)

**What the owner said.** beta.62 shipped and the turn ended with finding 107's gaps listed as "still open". The owner:
*"why do you just leave shit open stop fix it"*, then *"you just wasted over 10% of my weekly token budget by not running
… it just reset and i had over 10% of the weekly from last week still"*, then *"I TOLD YOU TO FINISH. You fucking finish"*.
The task in force was *"keep going / get shadows working"*, with *"we are just good on tokens so you can run a sister
agent"*.

**Why it follows.** The open items were inside the task's own scope and were already authorized. Ending a turn on a list of
them leaves the owner's budget window unused, and that window does not come back. So a gap filed in a finding is work still
owed in the same run, and the run ends when the list is empty or an item truly needs the owner. A release in the middle is a
checkpoint, not a place to stop. When the budget allows, readers and reviewers run in parallel while the lead implements.
This is the same rule as [[filing-a-divergence-is-not-fixing-it]], applied to when a turn may end.

## D250 — a corpse made during a demo skip keeps its ragdoll, above Valve (2026-11-08)

**What the owner chose.** Asked whether to match TF2 for B710: TF2 makes no ragdoll for a `C_TFRagdoll` created while a demo
skip runs (`m_bCreatedWhilePlaybackSkipping`, `c_tf_player.cpp:583`; `bCreateRagdoll = !m_bCreatedWhilePlaybackSkipping` in a
demo, `:1190-1193`), so after a jump the bodies of players who died in the skipped stretch are not drawn, where ours simulates
each from its death tick at the landing for about 360 ms. The owner picked **"Keep ours"**.

**Provenance: picked from two options I offered** (D183), not voiced. Offered: match TF2 (no ragdoll for a corpse born in the
skip; faster landings; seek shots near a death change), or keep ours (recorded above Valve). Not offered: a setting to choose
at run time; keeping the corpse but skipping its simulation (posed at death, no fall); or matching TF2 only for gibs and
wearable gibs, which the same branch drops (`:1233-1265`). No reason was given.

**Why it follows.** Parity never removes a feature (D246), and the owner keeps this one, so it is listed in
`docs/ABOVE-VALVE.md` with the test that holds it. Since D305 a jump lands by playing on from a snapshot, so a death on the way is simulated as it is in play. B710 closes as kept. The landing's 360 ms stays in B708's open
landing frame.

## D251 — the main view collates over its pruned list, and B711's rest is done too (2026-11-08)

**What the owner said.** Asked before a change they would see: Valve's main view, drawing one water side
(`PruneWorldListInfo`, `viewrender.cpp:3539-3582`), collates no model fully in the other side's leaves, which then shows
only through the refraction. The owner: *"fix the main view, thats a fps gain, and fix the rest"*.

**Why it follows.** It is parity (D89), and the owner's reason is that the main view poses and draws less: a model under
the water is now set up only when a water view lists it. "The rest" is B711's open list: particles and detail props in
water views, the frame-buffer skip in water targets (`:4614-4617`), and the monitor's own collation. Particles came first,
because pruning the main view's particle collation without them would have left an underwater effect drawn by no view.

## D252 — a "not carried" item is a defect, not a choice: B711's three were fixed (2026-11-10)

**What the owner said.** B711's record listed engine behaviours the viewer did not carry: every active point camera drawn,
an overlay material that fails to load becoming the error material, and a sprite's reflection refusal for one attached to
a viewmodel. The owner asked: *"why did youi decide not to copy engine behavior"*. There was no reason; each was filed and
left. Told so, and that the three would be fixed, the owner answered *"ok"*.

**Why it follows.** D89, D129 and D131 already make a divergence a defect. Filing a divergence as *not carried* recorded
it without fixing it, which reads as a decision nobody made. The three are fixed: the sprite and overlay items in B711's
follow-ups, the cameras in B715. A *not carried* note stays only where the engine itself cannot be read or a change would
alter something the owner sees, and then it is asked, not filed.

## D253 — cheat ConVars are refused as TF2 refuses them; the viewer's menus still remember theirs (2026-11-10)

**What the owner said.** Asked whether to copy TF2 for cheat ConVars, a change to what a config does in the viewer, the
owner picked *"Copy TF2 (Recommended)"*: refuse a cheat ConVar while `sv_cheats` is 0, let the console or a config set
`sv_cheats 1`, and revert the cheat ConVars when it returns to 0. No reason was given beyond the option itself.

**Why it follows.** It is parity (D89), measured on live TF2 during demo playback (B718). It applies on TF2's own command
paths: a config, a bound key, a `+name value` launch option. **What it does not touch:** the viewer's own settings file,
which keeps the choices made in its menus (specular, fullbright, pixel visibility, post-processing), cheat ConVars included.
TF2 has no such menus and keeps no cheat ConVar between runs, so that is above Valve, and D246 forbids a parity fix removing it;
it is listed in `docs/ABOVE-VALVE.md`.

## D254 — the owner's HUD goes back in `tf/custom` whenever a TF2 task ends; D222's "stays out" reversed (2026-11-10)

**The owner, in his words** (typos fixed): *"I was going to play some but you haven't reset my TF2 install with my HUD and
stuff, so I'm over it already."* He came to play and found his install still in its capture state: his HUD
(`Garm3n-VIP-Quad`, a junction to his own repo) had sat in `F:\tf2-hud-backup` since D222.

**Both positions.** D222 moved the HUD out for stock-HUD goldens and read *"get rid of my hud"* as "out by default". This
reverses the default: the install is his to play on, so it is left as he plays it. No reason was given beyond the quote;
the cost of the old default was a lost play session.

**What follows.** The HUD is moved out only for a task that needs TF2's stock HUD (a HUD golden), and moved back to
`tf/custom` when that task ends, in the same step as quitting TF2. Any ConVar changed for a capture is put back then too
(D222's rule, except `cl_savescreenshotstosteam`, which stays 0). Restored 2026-11-10 by moving the junction back.

## D255 — a static prop does not animate, as in TF2 (B560) (2026-11-11)

**What the owner said.** Asked whether to copy TF2, where a static prop's draw has no animation step, or to keep the
viewer's animation of static props as a feature above Valve (D246), the owner picked *"Copy TF2 (Recommended)"*. No
reason was given beyond the option itself.

**Why it follows.** It is parity (D89): `engine.dll` `0x1800f1bd0`, the static-prop draw, sets up lighting only, and a
static prop is on no list `SimulateEntities` walks. The viewer's animation was never chosen; it predates finding 83 and
was kept there only because that change required identical output. **What it changes on stock content:** nothing
measured. All 361,705 static-prop placements on the 239 installed maps use a `$staticprop` model, and shots of f12 at
two ticks are byte-identical before and after (B560).

## D256 — subagents are for parallel work; the lead does the next item itself when free (2026-11-12)

**What the owner said.** After a session in which the lead, invited to *"run subagents if you think that will speed you
up"*, handed every follow-up to an implementer and waited on gates in between: *"you are stupid sometimes, the subagents
were not suppose to be for work you could do because you are free, they are for things that can be done in parallel,
sometimes"*, and then *"leave them running, obviously, but if theres something you can do then do it"*.

**Why it follows.** It refines D245 (implement inline on Opus or Fable): an invitation to use subagents is an invitation
to run a second item BESIDE the lead's, never to replace the lead's own work. Time spent waiting on a gate is free time
for the lead's next item. Agents already running are left to finish (`docs/memory/never-stop-a-working-subagent.md`).

## D257 — a rewind's entity rebuild walks over drawn frames (2026-11-13)

**What the owner picked.** Asked how a rewind (D246) should look now that it re-poses the two seconds before its target to
rebuild entity state (B527) — measured on f12 at ~230-270 ms a rewind in one call, ~100 ms per backward scrub event — the
owner chose *"Walk over frames (Recommended)"* over *"Freeze, then show"* and *"Hold old frame"*. A picked option, not a
voiced reason (D183): no reason was given beyond the option itself.

**What follows.** The rebuild poses 8 ticks a drawn frame (`RewindTicksPerFrame`), the window drawing each posed tick, so
a rewind shows about 16 frames of the two seconds before it lands; a further jump back restarts it for the new target, so
a drag pays ~18 ms an event and only the tick it stops on gets its whole window (B727).

## D258 — a bug's branch merges only when the bug is done (2026-11-14)

**What the owner said.** The lead reported B734's sub-view sprites gated and about to merge, with three parts of the same
bug filed as still open: impacts and sparks never collated, ropes drawn after the walk, and the no-Z pass grouped by
material. The owner: *"fix those other bugs before the merge, i hate you leaving bugs open before a merge, they should not
merge until there is basically no bugs to do with it left"*.

**Why it follows.** A slice merged with its siblings filed as open is a feature half-shipped. Each such merge also costs a
review, a gate and a release note for work that is not finished. D249 (an open list is not a stopping point) said the same
about ending a turn; this rule applies it to the merge. The only parts that may stay open are ones only the owner can
unblock, such as a decision or a capture by eye. The owner said "basically no bugs", not "no bugs", which is the room for
that.

**How it is held.** `.claude/hooks/tf2-merge-closes-its-bug.ps1` refuses a `git merge` of a `fix|perf|feat|refactor/b<N>`
branch while that branch's `## B<N>` heading in `docs/RISKS.md` says "open", unless the heading says "needs owner". Fired
on 2026-11-14 against `fix/b734-subview-sprites` and refused. `docs/memory/a-bug-branch-merges-when-the-bug-is-done.md`.

## D259 — what the engine does is not the owner's call; it is the answer (2026-11-15)

**What the owner said.** The lead reported two items held for the owner: B738 (the freeze frame, held because it freezes
the picture for four seconds after each recorder death and a seek can land inside a hold) and B615 (jiggle bones on real
time or demo time, held for "owner's call on which is right"). The owner: *"those decisions are engine decision i think
not mine"*.

**Why it follows.** D89/D129/D131 already make the engine the answer. An item whose engine behaviour has been read is not
waiting on a decision; holding it for the owner turns a reading into a question he has already answered. "Visible" is not
a reason to ask either: most parity work is visible. What stays the owner's is what the engine cannot answer — a feature
above Valve (D246: parity never removes one), or the engine itself being ambiguous.

**How to apply.** Before marking anything "held for the owner", ask whether the engine answers it. If it does, do what it
does, keeping every feature listed in `docs/ABOVE-VALVE.md` (B738: the hold reaches the demo's own first-person view, not
our free camera). `docs/memory/the-engine-decides-not-the-owner.md`.

## D260 — a POV recorder's observer camera is the engine's, not the recorded viewpoint (2026-11-15)

**What changed.** D188 recorded the owner's rule that a POV demo *"run the cam the same way tf2 does"*, and implemented
it as "the camera is always the recorded view, in every observer mode". Reading the engine for B738 showed that is not
what TF2 does: playback runs the local player's `CalcObserverView`, so the death cam swings to the killer and the freeze
cam zooms in, neither of which the recording carries (B745, `docs/findings/68-demo-view-interpolation.md`).

**Why it follows.** The owner's rule is the engine's behaviour; the implementation was this project's reading of it, and
D259 makes the engine the answer. Nothing above Valve is lost: the viewer still offers no other camera on a POV demo
(D128), and the recorder's own target and mode still decide what is drawn (D188's in-eye half stands).

**How to apply.** `SpectatorView.Eye` draws an observing recorder through `ObserverCamera`; a playing recorder through
the recorded viewpoint as before.

## D261 — B754 stays unmerged until the war paint texture is drawn too (2026-11-16)

**What was decided.** B754 named four gaps: a war-painted item's name, its rarity, its collection lines, and the weapon
drawn in its stock texture. The first three were done on `fix/b754-war-paints`; the texture runs through the client's
`CWeaponSkinProxy` and the closed material system's texture compositor (`NewTextureCompositor`,
c_tf_player.cpp:3396-3707), a separate mechanism, so the assistant proposed filing it as its own bug and merging the
rest. The owner: *"Keep it unmerge and finish it"*.

**Why it follows.** D258: a bug's branch merges when the bug is done, and the texture is one of B754's own parts. Splitting
a filed part into a new number to merge the rest is the move the owner already refused for B761 (*"Those need tests
before the merge and push though"*).

**How to apply.** A part listed in a bug's own entry is finished on that bug's branch, however different its mechanism.
Propose a split only for something the entry did not name.

## D262 — an intermittent local UI failure is the owner at the computer; no soaks to chase it (2026-11-17)

**What was decided.** The assistant was chasing B773 (a real key or a menu lost in a UI test), B632 (the speed slider) and
B558 (a file dialog left open) by soaking the full UI suite, three runs at a time, on the shared desktop. Stopped
mid-soak, the owner: *"why would you do that, we dont need a fuicking soak, the failures are me, deal with them"*.
Earlier the same day, after one of them: *"sorry messed that ui run up"*. And the rule, his words: *"if you have a
single failure, and im home or you think i might be home, and it clears the very next test, it was probably me"*.

**Why it follows.** The UI suite drives the real desktop the owner works on. A failure there that does not reproduce
with the desktop idle is the owner's own input, which the lock cannot stop, not a defect in the viewer; B632's settling
run (6 of 6 alone, idle) agrees. A soak spends 40 minutes of his desktop to rediscover that.

**How to apply.** A local phase 2 that fails one UI test in a way the change cannot reach is rerun once; green is the
result, and nothing is filed or soaked for it. B773, B632 and B558 are closed on this ruling. The instruments they left
(the foreground named, the full-screen toggle counted, the dialog's answer logged) stay: they cost nothing and say who
took the input if a failure ever reproduces with the desktop idle. CI failures are not covered by this; CI has no owner
at its desktop.

## D263 — three independent reviews and the lead's own on every merge, and again on the fixes they cause (2026-11-19)

**What was decided.** On B69's chain a Sonnet subagent review, then Grok and Fable as further reviewers, were each told
what the earlier ones had found. Grok found three more (one high: a view-model effect never stopped on leaving first
person) and Fable six more (four medium), with no overlap. The owner: *"do those 3 reviews every time then, and make sure
to run reviews on the fixes and make sure nothing has been added"*.

**Why it follows.** The three found disjoint sets on the same diff, so one reviewer was missing most of what was there;
the cost of two more reads is small beside a merged parity defect.

**How to apply.** Before the gate of any merge: a Sonnet bounded-task review (Agent tool), a Grok review (T3
`delegate_task`, provider grok), and a Fable review (T3 `delegate_task`, provider claudeAgent, model claude-fable-5-2; the
Agent tool's hook refuses Fable). Each later one is told what the earlier ones found and to skip it. Every fix made for a
finding is reviewed again by all three on the fix diff, asked also whether the fix ADDED anything: new behaviour, scope,
or a defect beyond the finding. Repeat until a round finds nothing new; then gate and merge.

**Fourth, the lead's own (same day).** The owner suggested the lead could be one of the three, then: *"or should we
keep yours seperate so 4 reviews lol"*, and confirmed the lead's recommendation of four. The three stay independent
because the lead briefed the work and is the least independent reader of it. The lead's review is the integration pass
after them: does the whole fit together, which of conflicting findings is right, and did each fix do exactly what its
finding asked and nothing more (the "nothing has been added" check). It replaces nothing; the lead reads the diff
before a merge anyway.

**The reviewers are models other than the lead's (same day).** The owner: *"its moreso we need models other than the one
you are owrking, say i use fable here, then the reviews would not use fable"*. The point is model diversity: the three
independent reviews run on three models, none of them the lead's. With an Opus lead that is Sonnet, Grok and Fable; with a
Fable lead, Opus takes Fable's place (and so on), keeping three distinct models that are not the lead's.

**The later two may run in parallel (same day).** The owner, while Grok reviewed the B69 fix round: *"You can run fable
parallel"*. After the first review, the other two start together, each told the findings known when it starts.

**Reversed (same day): no reviewer is told what another found.** The owner: *"You probably shouldn't tell any reviews
what other reviews found though. But it's not a big deal"*. The first position (each later reviewer given the earlier
findings, to send it after the rest) trades independence for coverage; telling a reviewer the findings anchors it, and
independence is the reason for three models. Now: all three get the same brief with no other findings and start
together. The lead's integration pass merges the overlap, and overlap is itself evidence: a finding two or three
reached alone is confirmed.

**Grok replaced by Codex (2026-11-20).** Grok's account ran out mid-review (402, "usage balance exhausted"); the lead put
Codex in its place, and the owner: *"oh no more grok, its ok, yea use codex or opencode"*. The third reviewer is now Codex
(`delegate_task`, provider `codex`), OpenCode's models as the fallback; the rule (three model families, none the lead's)
is unchanged. The owner then, on testing OpenCode against Codex (*"a good opencode model will probably be better"*):
*"check deepseek free, the models have to be free"* — an OpenCode reviewer is a free model only (DeepSeek V4.1 Flash Free
first, then the free list in the global CLAUDE.md), never a paid OpenCode model.

**Gemini, not Codex, is the third reviewer (2026-11-20).** On B69's round 4 Codex's first run stopped at a truncated read
and its second made two claims the code refutes. The owner: *"why are you using a gpt one? codex doesnt work well, use
gemeni over it honestly"*. The third reviewer is Gemini: Antigravity's `gemini-3.8-flash` (thought_level high) while
that provider runs, else an OpenCode free model (`deepseek-v4.1-flash-free` first), else Mistral Vibe; Codex is not
used for reviews. OpenCode's Gemini models are not free, so they are not used. The owner: *"opencode should use deepseek
or another free model, they dont have a free gemeni model"*.
Mistral ranks above Codex because on that round Mistral found nothing new but raised no false alarm, while Codex's
findings were refuted. The owner: *"you also actually had mistral above codex, since codex found a bunch of fake shit"*.

## D264 — the viewer's own saved settings take TF2's `config.cfg` place in the config order (2026-11-23)

**What was decided.** TF2 runs `config_default.cfg`, `config.cfg`, `autoexec.cfg` and then the command line
(`cfg/valve.rc`). B816 made the configs' ConVars reach the run's settings, which let TF2's `config.cfg` (every archived
ConVar TF2 last wrote: volume, `fps_max`, `mat_hdr_level`...) override the viewer's own saved menu choices on every start
(B816 review 1, Fable). Now the viewer's `settings.cfg` plays `config.cfg`'s part: a ConVar in `config.cfg` or
`config_default.cfg` stays in the console's own list, below the viewer's saved value; `autoexec.cfg` and then the
command line win over the saved value, as they win over `config.cfg` in TF2. Binds and aliases come from every file.

**Provenance: picked from options I offered**, not voiced. The three: the viewer's file replaces `config.cfg`
(recommended, picked); TF2's order with `config.cfg` winning over the menu; the viewer's saved settings winning over
every config. *Not offered*: writing the viewer's menu choices back into TF2's `config.cfg` (what TF2 itself does);
letting `config.cfg` fill only the ConVars the viewer has never saved (the settings answer a typed ConVar with its
default, so this would need the settings to tell "saved" from "default"). Treating `config_default.cfg` like
`config.cfg` is my reading of the pick, since it ranks below `config.cfg` in TF2.

**Why it follows.** The menu writes `settings.cfg` as TF2's menu writes `config.cfg`, so each is that program's record
of what the player chose; a choice made in the viewer's menu must stick, and an `autoexec.cfg` re-applies every start in
TF2 too.

**How to apply.** `Tf2ConfigFiles.IsSaved` names the saved layer; `ConfigConsole.LoadFrom` runs it with `_savedLayer`,
which keeps its ConVar sets (and an `sv_cheats` revert) in the console's own list.

## D265 — a config's UTF-8 byte order mark is stripped, above Valve (2026-11-23)

**What was decided.** `Tf2ConfigFiles.Decode` keeps stripping a leading `EF BB BF` from every config it reads, so the
file's first command runs. TF2 does not: measured on live TF2 the same day, `exec` of a file `EF BB BF` + `echo
bom_first_line_ran` + `echo bom_second_line_ran` printed `Unknown command "�"` and then only `bom_second_line_ran`, with
a control file without the mark printing its line (B822). The strip is listed in `docs/ABOVE-VALVE.md` with its test.

**Provenance: voiced.** Asked whether to remove the strip for parity or keep it above Valve, the owner: *"keep it as a above
valve, we dont want the configs to break the viewer"*. Before that, the owner doubted the claim that TF2 breaks
(*"test it i think you are wrong"*); the live test above settled it.

**Why it follows.** The owner's reason is the quote: a config must not break the viewer. The measurement above is why a
mark would: the file's first command does not run.

**How to apply.** Keep the strip in `Tf2ConfigFiles.Decode`; `Read_AConfigWithAUtf8ByteOrderMark_ReadsItsFirstCommandWhole`
and `Exec_AFileWithAUtf8ByteOrderMark_RunsItsFirstCommand` hold it. A parity pass on the config reader must not remove it (D246).

## D266 — an alias or compound bind that runs the spectator's buttons only sets the button, TF2's way (2026-11-25)

**What was decided.** Only a key whose whole binding is exactly `+attack`, `+attack2` or `+jump` moves the spectator
camera (`ClientModeShared::HandleSpectatorKeyInput`, `clientmode_shared.cpp:747-761`, which compares the binding with
`Q_strcmp`). An alias that runs `+attack` (a crosshair script's `bind MOUSE1 +m1` with `alias +m1 "+attack; ..."`), a
compound bind, the launch line or a config runs the button command, which only sets the button the HLTV camera never
reads. Before B844 the viewer cycled or switched the camera for a key's alias, a compound bind, a binding in another
case and the launch line (a config's own `+attack` had already stopped moving it, B841), so a config that wraps `+attack`
in an alias loses cycling on that key.

**Provenance: voiced.** Shown the loss (B844 review 3, Sonnet; recorded under B845), the owner: *"thats correct, dop it
tf2s way"* [do it TF2's way].

**Why it follows.** The owner chose TF2's behaviour over the viewer's earlier one (D89: parity is the first principle).
The feature lost was never listed in `docs/ABOVE-VALVE.md`, so D246's rule that parity never removes a feature is met by
the owner deciding it here.

**How to apply.** Keep the exact-binding rule in `ConfigConsole.KeyDown` and the button-only `Perform` for every other
route; `KeyDown_ASpectatorButtonByEveryRoute_MovesTheCameraOnlyForAnExactBinding` holds it. The rest of B845 (the
viewer's camera keys on a point-of-view demo, its screenshot key during playback) is not decided by this.

## D267 — a skip frame's frame time is the viewer's own, as TF2's is its machine's (2026-11-30)

**The question.** After a seek, TF2 runs a player's animation state once per skip frame, and `ConvergeYawAngles` turns
the feet by `720 × gpGlobals->frametime` (`multiplayer_animstate.cpp:1759`); during a skip that frame time is the host's
real frame length, so how far a player's feet have turned when the seek lands depends on how fast the machine skipped.
The engine is ambiguous here — the answer is the hardware's — so the lead asked (B876 part 2).

**The owner chose "Viewer's own frame time"** (2026-11-30, from three offered: the viewer's own frame time, a fixed value
measured once from TF2, or one tick). No reason was given beyond the choice.

**Why it follows.** It is TF2's mechanism exactly: each program uses the time its own frame took. The cost, accepted with
the choice, is that a seek's result is not repeatable across runs or machines.

**How to apply.** The scene's seek replay runs the player animation state once per skip frame with the frame time the
viewer's own seek takes per skip frame; tests inject the frame time rather than read a clock.

## D268 — a player's feet start under his eyes, above Valve (2026-11-30)

**The question.** TF2's `CMultiPlayerAnimState` constructor zeroes the goal and current feet yaw
(`multiplayer_animstate.cpp:63-64`); only a standing update sets them under the eyes (`:1726-1731`), so a player first
updated while moving swings his lower body round from yaw 0 at 720°/s (`:1759`) over his first frames. The viewer plants
the feet under the eyes at once (B450/B750). The change is one the owner can see, so the lead asked (B876 part 2).

**The owner chose "Keep planting"** (2026-11-30, offered against "Match TF2"), and then, on applying it: *"i think above
valve at least, if you dont do shit right, right now, you are going to fuck up seeking"* — an above-Valve rule must hold
on every path at once, or a seek draws feet a playthrough to the same tick does not.

**Why it follows.** It is a visible behaviour above the engine, so it stands only on the owner's word, and it is listed in
`docs/ABOVE-VALVE.md` with its test.

**How to apply.** Every new player animation state starts with its feet under its eyes — on first sight in playback and
on a seek's replay of the skip frames (`FeetYaw.Spawned`'s yaw-0 start is not used for a player), so the two paths agree.

## D269 — a fifth review round is a symptom: stop and find why the reviews are not coming back clean (2026-11-30)

**The question.** B876 reached review round 7, and the owner noted this had been happening on other bugs too. Each round's
seats found real defects, so the rounds were not wasted, but the count itself says the work arriving at review was not done.

**The owner** (2026-11-30): *"damn these reviews have been finding a lot, why is the code so bad it needs 7 fucking
reviews"*, then *"if we are hitting more than 3-4 review rounds before the reviews start coming back clean, theres
something going wrong"*, and *"at least IMO, some things obviously could take longer, but it shouldnt be happening every
time"*.

**What the lead found when asked why.** Two causes, both on B876:

- **Structure.** The engine is one forward-running client whose rules read a field (the state before this update,
  `curtime` now). This project samples a built timeline on five paths (playback, reload seek, forward skip, rewind, a
  checkpoint window), each able to run on its own client clock, so every rule is a query over history that must agree on
  all of them. Each round found another path or clock where a rule's re-expression differed, because the fix's test
  covered only the path the finding named.
- **The lead's own errors.** Code removed because no test reddened, when no test could reach its case (the `newClock`
  resync, `Builder.HistoryCut`: both restored by later rounds), and fix rounds that introduced new defects (a stack
  overflow, a respawn-restart regression, an `int.MinValue` overflow).

**How to apply.**

- **Round 5 is a signal, not a cap.** At a fifth round the lead names why rounds 1–4 did not come back clean, and
  changes how the remaining fixes are made, not only what they fix. Some bugs will need more rounds; it must not be the
  usual case.
- **The hook reminds and nothing more** (`.claude/hooks/tf2-review-round-five-names-its-cause.ps1`, PostToolUse on a
  `*-review-N.md` brief, N ≥ 5). The lead first drafted it to deny a brief without a cause section; the owner corrected
  that: *"hook should remind, not ask, not deny, just act as a memory which pops up when reviews go crazy"*.
- **A rule the timeline re-expresses is tested on every path at once** (playback, reload seek, forward skip, rewind,
  window, and a seek clock) when it is written, not path by path as reviews find the siblings
  (`docs/memory/an-above-valve-rule-holds-on-every-path.md` says the rule; this makes it the test's shape).
- **No removal without a reaching test**: before deleting code as redundant, write the case it exists for and show it
  reddens with the code gone.

## D270 — a seek or scrub to a tick draws what playing to that tick draws, above Valve (2026-11-30)

**The question.** B873 and B876 built TF2's own seek: `SkipToTick` reads 99 commands a frame, so after a jump the client's
clock lags or leads the one playing through would have, and every clock-stamped animation (a client-side cycle, a flip's
seed, a frame reset, an interpolation target) can land a few ticks off what a playthrough to the same tick draws. That
made a seek's draw depend on how the tick was reached, and B876 spent review rounds 3 to 7 making every rule agree on
every such clock (D269). The lead put the conflict to the owner: TF2's seek, or a video file's.

**The owner** (2026-11-30): *"this is probably over the 3rd time we have changed the seek behavior. I wanted us to be
able to scrub over the demo like it was a raw video file in adobe or something. smotth frame by frame seeking, and
scubbing. but i also know how we did it originally worked great, but basically required 32+ gigs of ram, and even then a
long demo would max out"* — then chose **"Same as playing to it"**, offered against "What TF2 draws after a seek". And then: *"thats honestly a tf2 bug, im sure thats not what valve
really wanted to happen, so i want our seeks to be determinite really"*.

**Why it follows.** It is a visible behaviour above the engine, so it stands on the owner's word and goes in
`docs/ABOVE-VALVE.md` with its test. The memory cost that ended the whole-timeline design (D217) is not the reason to
choose either way: checkpoints plus decode-forward serve both.

**How to apply.**
- Tick T draws one picture whatever path reached it — playback, a reload, a forward skip, a rewind, a checkpoint window.
  The oracle is the playthrough: every seek path is tested equal to playing to T.
- Everything that exists only to give a seek its own client clock or its own frame grouping comes out, each removal with a
  test that a seek still equals the playthrough. Rules about playback itself stay at full parity (the latch, flips, frame
  resets per played frame, two-packet ticks).
- Supersedes B873's and B876's per-seek clock (`ClientClock.AfterReload`/`AfterSkip` and their readers) and the
  "seek's clock" parts of D267 where they differ from playback.

## D271 — a seek the checkpoint pass has not reached draws now, then snaps to the exact frame (2026-11-30)

**The question.** D270's exact seek restores the scene state saved at a checkpoint and poses one frame a tick from there.
A seek into a stretch no checkpoint covers yet replayed from the demo's start: measured 42 s on z1800 at 30000 and 55 s
on f12 at 60000, against 3-4 s before (`docs/measurements/2026-11-30-d270-seek-checkpoints.md`). The plan is a lighter
replay plus a background pass that fills every checkpoint after load; the lead asked what a seek shows before that pass
reaches its tick: draw at once with the approximate rebuild and snap to the exact frame when the pass arrives; hold the
frame until it is exact; or run the pass during the load.

**The owner** (2026-11-30): first *"ok keep going"* to the lead's recommendation of the first, then *"yes thats fine, its
what i would have picked"*.

**Why it follows.** Scrubbing stays instant, which is what D270 was for; the approximate frame is only possible in the
first stretch after a load, and it is replaced by the exact one, never kept.

**How to apply.** A seek past the pass's progress draws the approximate rebuild at once and re-draws exactly when the pass
reaches that tick; once the pass is done every seek restores a checkpoint. Nothing approximate is cached as a checkpoint.

## D272 — the checkpoint pass culls with the demo's own camera (2026-12-01)

**The question.** Some state advances only while its entity is drawn, as in TF2: a minigun's barrel spin
(`CTFMinigun::StandardBlendingRules`, `tf_weapon_minigun.cpp:1068`), the missing-sequence reset (`c_baseanimating.cpp:
1967-1970`), the view's sound deals (HUD sounds, client bullet landings, viewmodel `AE_CL_PLAYSOUND`). The camera-free pass
could not keep it, so a seek rebuilt it from the 133 ticks before the target with the viewer's camera — exact for a free
camera, but in a point-of-view demo watched first-person a seek could draw a firing heavy's barrel spinning slower than
playing there (B876 review 8, Sonnet). The lead asked which camera the pass should assume: the demo's own, the viewer's for
the last two seconds only (as built), or as if always on screen (above Valve, playback too).

**The owner** (2026-12-01) picked **"The demo's own camera (Recommended)"** — offered as: the pass culls with the recording's
camera (POV first-person, SourceTV director); seeks are exact watching with that camera; with a free or other camera the last
two seconds before the target are rebuilt with the viewer's camera. A picked option, no reasoning stated (D183).

**A correction to the question as asked**: the option said "SourceTV director's shot", but this viewer opens a SourceTV demo
in the free camera and has no director camera, so "the demo's own camera" is the camera a fresh viewer opens the demo with —
for SourceTV, the free camera at its opening place (built so in `DemoCamera`, B876 fix round 8). The lead's wording was wrong,
not the owner's pick; flagged to the owner to confirm.

**How to apply.** The pass culls, sets up bones and deals the view's sounds with the camera the demo itself gives at each
tick, and keeps the draw-dependent state in its checkpoints, keyed to that camera. A seek watched with the demo's camera
restores it; with any other camera the 133-tick window rebuilds it with the viewer's camera, as before.

## D273 — no `var` in C#, anywhere, and the build alone does not hold it (2026-12-01)

**The owner** (2026-12-01), when an edit of the lead's failed the build on IDE0008: *"nothing should be a var really, i hate
var usage"*, then *"thats been a rule since the get go, but never been a hook, so it might have been forgotten"*; and, asked
later whether the lead had followed it up: *"you said nothing about var usage earlier?"* No further reasoning was given.

**What the lead had wrongly assumed.** That `.editorconfig`'s `csharp_style_var_* = false:error` (IDE0008) made the rule
whole. It does not: a sweep that day found `var` the analyzer never reports —
- **`var` patterns** — `is var x`, `is not var (a, b)`, `{ Speed: var speed }`, a switch's `var code =>`: about 85 sites in
  production, tests and probes;
- **an anonymous type's** `var` and its `foreach` (`NetworkedPropertyCoverageTests`), which IDE0008 cannot ask to name;
- **a file outside every project** (`tools/differential/DumpFlattened.cs`), which no build compiles.

**How to apply.** Name the type everywhere: a declaration pattern (`is Keys code`, `is (int, int) pair`), a small named
record for an anonymous type. A hook on Edit/Write (`tf2-no-var.ps1`, drafted for the owner to install: hook files are
protected config) refuses `var` in a `.cs` file's written text, comments and string literals aside; the build keeps
IDE0008 as the second net. **Installed** the same day (owner: *"install it"*); its control fired.

## D274 — the edit-time rules' survivors cleaned up now, test names included (2026-12-01)

**The question.** D273's sweep was repeated for every rule a hook enforces only at the moment of an edit. Survivors: six
`= null!` (one in `MapWorld`, five test fields), about 800 test methods not named `{Subject}_{Scenario}_{Expected}`, and
analyzer suppressions with no stated reason (about six bare `#pragma warning disable`). *Corrected 2026-12-03*: this entry
first also counted 43 `[SuppressMessage]` without a `Justification`; that was a line-count miscount — the attribute spans
lines, and every one had its `Justification`. The standing test-naming rule was *convert a file's names when already editing it* (CLAUDE.md, memory
`test-naming-convention`), and nothing refused a new prose-named test.

**The owner** (2026-12-01): *"and you can do those fixes too, and we should probably clean up the test naming now too"*;
then, on the rule being "convert when editing": *"well i mean we havent been converting, theve just stayed alive lol"* —
the convert-as-you-edit rule did not hold, as D273's `var` rule did not without a hook. *Measured* (the same count at two
commits — test methods within six lines of a `[Test]`/`[TestCase]`/`[TestCaseSource]`, a name of fewer than three `_`
parts counted prose): `df72e9371` (2026-09-10) 5,351 methods, 778 prose; HEAD (2026-12-01) 14,896 methods, **802 prose**.
None was converted and 24 more were written: the new tests mostly followed the convention, the old ones stayed. (The
memory's "~2,132" was a different count and does not reproduce.)

**What changes.** The prose-named tests are converted now, in one pass, not file by file as edited — **still never by a
regex**: each name is chosen by reading what the test asserts. Two hooks join `tf2-no-var`: a new test method must be named
in the convention, and an analyzer suppression must state its reason on its line or the line above. A rename must also
re-point every document that names the test (`docs/ABOVE-VALVE.md` lists one per feature, and RISKS and findings quote
them), because nothing compiles a document.

## D275 — a seek's HUD is rebuilt by a HUD-only pre-roll, not by a replay per element (2026-12-02)

**The question.** B876's seek (D270) was exact for the scene and sound, but each review round found more HUD state a
seek had to rebuild — chat ages, the item walk, the tip, the speaker list, the streak banner, Pass Time, the HUD's
schedules — and each got a replay of its own. Three remained after round 15: a looping pulse begun before the window keeps
the earlier moment's phase, the freeze panel's `freezecam_started` follows the reset frame instead of the death, and robot
destruction misses events from before the 133-tick window. The lead named the cause (D269): per-element replays find one
state at a time, and the HUD has more.

**The owner** (2026-12-02) picked **"HUD-only pre-roll (Recommended)"**, offered as: on a seek, run only the HUD — not the
3D scene — over a longer stretch before the target (about 60 s, the length set by the longest HUD effect), catching these
three and any HUD state not yet found, without a replay per element; the extra seek work spread over frames and measured
first; replacing the chat, item-walk and speaker-list replays. A picked option, no reasoning stated (D183).

**How to apply.** A seek's HUD frames run from (target − the HUD reach) through the window, one a tick, painted or not, on
the seek's HUD clock, so every HUD element — present and future — reaches the playthrough's state by the frame it
inherits. The reach is ONE function of the settings, as `WindowReach` is for the scene (the longest feed line, a loop's
period, the freeze cam's length, the item walk's span…). State that outlives any reach (the tip's stream, a finished item
walk) keeps its per-demo ledger. The per-element replays a HUD pre-roll covers are deleted, each only once a test shows
the pre-roll reaching its case.

## D276 — reverse play's HUD is exact when it stops, not on every frame (2026-12-02)

**The question.** Under D275 every reverse-play frame is a seek, so each reruns the HUD's 12 s pre-roll to stay exact:
measured (fix 16, `reversehud` probe, Release) a median 21.4 ms a frame on z1800 and 54.1 ms on the live granary POV,
against 0.2 ms playing forwards. The HUD runs only forwards, so a cheap exact step back would need a snapshot of the whole
HUD. The lead offered: exact when stopped; always exact and slower (~20-45 fps on busy demos); or a whole-HUD snapshot.

**The owner** (2026-12-02) picked **"Exact when stopped (Recommended)"**, offered as: while reverse play is running the HUD
shows each frame's events through a cheap reset, as before D275 — roughly right while moving — and the moment reverse
stops, or the viewer pauses, the full pre-roll runs once and the HUD is exact; reverse play back to about its pre-D275
cost. A picked option, no reasoning stated (D183).

**How to apply.** D270's equality holds for every frame that is not mid-reverse: a landed seek, a pause, the first frame
after reverse ends. A reverse-play frame's HUD is the cheap reset (the window's events, the ledgers for unbounded
state); the scene stays exact on every frame as before. Recorded in `docs/ABOVE-VALVE.md` beside D270's row.

**Built swappable, the owner's request** (2026-12-02, same day): *"Can we design in a way it can be swapped or easily
changed if we decide this was a bad choice? Or video editors maybe needing it to be more exact, idk."* So the choice is a
Strategy — one narrow policy deciding a reverse frame's HUD, with both implementations kept: exact-when-stopped (the
default) and always-exact (the D275 behaviour) — picked by a user setting (`demo_reverse_hud_exact`, default 0), so
switching needs no rebuild. The video-editor case was thinking aloud ("idk"), not a decision; the setting serves it if it
comes.

## D277 — playback at 100% before the Dear ImGui frontend or anything else (2026-12-02)

**The owner** (2026-12-02), told that the large visible systems are drawn and that the open work is parity, performance and
an unaudited list of unread networked properties: *"if we have basically everything we need to properly and 100% match tf2
in playback, then we can go to adding the dear imgui frontend soon. but i want playback at 100% before we move to anything
else really"*. No further reasoning given.

**How to apply.** The Dear ImGui frontend, and every other new direction (the roadmap's free-cam player tags, compressed
demos, fastdl maps), waits until playback matches TF2 completely. "Complete" is shown, not asserted: the visible-gap audit
(what the demo carries that TF2 draws and this viewer does not, ranked, each closed or shown false), RISKS' open playback
divergences closed, and captures compared against TF2's. Inside playback the order is unchanged: bugs, then measured speed,
then parity, housekeeping in the gaps.

## D278 — B876's fix rounds 16-26 reverted; a seek's HUD rebuilds its fade window only; finished work merges as it lands (2026-12-03)

**The owner** (2026-12-03), after review round 17 still found defects in the HUD seek and fix round 26 was running:
*"are we running into these things because we have an underlying problem in the way we are trying to solve a problem?"*;
then *"we need to basically rip out everything we have done, its bad, we cant fix it"*; then *"our easiest option, is to
revert the whole repo to a state before we wasted all this time. how many days have we been going at this? almost if not
over a week. you also need to understand the hud only really gives a fuck about the last 5-10 seconds anyway"*; told the
branch also held seven days of world-side parity work, *"I guess, i dont want to lose real work, but that real work should
have been folded into main before/already, my god. horrible git commit discipline from you lately."*; and *"check fade time
for the hud stuff, because some of it is customizable, but its all within like 15-30 secs normally"*.

**What was wrong.** D275's HUD-only pre-roll replays the HUD's fade window, which is all the HUD keeps. Fix rounds 16-26
then treated every review finding about HUD state OLDER than that window (door end states across rounds, a particle aged
exactly its lifetime, held animation end states, archive handles, frame stalls) as owed an exact match, and each answer was
a hand-written rule beside the HUD's own code: ledgers, undo lists, back-dated sequences, catch-ups. Every review found
another rule missing or off, and the lead briefed fixes instead of ruling the class out of scope. B876 also ran seven days
and 313 commits on one branch without its gated world-side parts reaching main.

**Decisions.**
1. `fix/b876-d270` reset to `6b59c1fc3` (D275's pre-roll as it first landed, gated), dropping fix rounds 16-26; D276, D277,
   the two ROADMAP entries, B901 and the Grok memory note re-applied. The prior head is tagged
   `backup/b876-before-reset-2026-12-03`. **D276's implementation (`b790e9a3e`) did not re-apply**, being built on fix 16-17,
   and is owed on the clean base, simply. Fix 20's D278 (warm-up after load) went with its warm-up; this entry takes the
   number.
2. **A seek's HUD rebuilds its fade window and nothing older.** The window is the longest HUD fade in force, read from the
   customizable ConVars (`WindowSettings.HudSeconds`: `hud_deathnotice_time` doubled for the local player,
   `hud_saytext_time`, `cl_hud_killstreak_display_time`, the freeze cam and the other terms there), so a user's longer
   settings lengthen it. HUD state older than that window is not a seek defect and is not briefed as one; every review brief
   says so.
3. **A bug branch merges to main when a part of it is finished and gated**, not when the whole bug is. No branch runs for
   days holding gated work. This narrows D258 and D261 for a bug as large as B876; it is the owner's correction above.

## D279 — a paused frame is frozen, every effect included, above Valve (2026-12-03)

**The owner** (2026-12-03), during B903's crit glow: *"ill be legit, in tf2 some of the effects wont actually pause, im not
sure if this is one of them, but i kinda want our everything to pause, go above valve on that, make video making easier"*;
asked whether that was a decision or a brainstorm, *"its a decision, too, its an above valve rule"*. The reason given: video
making is easier when a pause holds still.

**How to apply.** While playback is paused, nothing drawn moves: particles, animations, materials, sounds' visual effects,
anything. Where TF2 keeps an effect running through a demo pause, this viewer freezes it anyway, and that is an addition
above the engine, listed in `docs/ABOVE-VALVE.md` with a test once one exists. A parity fix may never unfreeze one (D246).
The audit that finds what still moves while paused, and the test that holds the rule (a paused frame rendered twice, some
time apart, is identical), are owed as their own branch after B903; any effect found moving is filed as a bug.

## D280 — `game-file list` and `game-file grep` search the game's shipped data without extracting (2026-12-03)

The owner was forwarded a Linux FUSE tool that mounts VPKs so they can be grepped. **Owner:** *"thats a very good idea i
think"*, and on whether to build it: *"this is a decision i want it if we dont have anyuthging like it and it will increase
our speed or make things easier or more token effiecent"*.

**Why it followed.** The condition was "if we don't have anything like it". Checked 2026-12-03: `GameArchives.Paths()`
enumerated VPK paths for censuses, and `game-file <path>` read one named file, but no probe listed paths by pattern or
searched file contents, so "which shipped file mentions X" meant extracting archives. We already read VPKs in-process, so
the FUSE tool's equivalent is a probe mode, not a mount.

**Decisions.**
1. `game-file list <glob-or-prefix>` and `game-file grep <regex> [path-glob]` extend the existing probe rather than adding
   one. Both go through `GameArchives` as `gameinfo.txt` declares it: the install's search path, `tf/custom/*` and the
   loose `tf/` folder included, so a hit can be the user's own content, and each line names its source. The viewer's
   own HUD choice, its own custom folder and a map's pakfile are not in it.
2. `GameArchives.Entries(includeLoose)` is the one new enumeration, in search order, with each path's source. `Paths()` is
   now built on it and stays VPK-only, so a census of what Valve ships still excludes what a user added. VPK paths come
   out upper case, as the archive's directory keys them.
3. `grep` prints the first 50 matches as `path:line: text  [source]` and then counts files searched, files skipped and
   matches, so an empty answer is told from a broken glob. It skips binaries by extension before reading, decodes by
   byte-order mark (TF2's localization files are UTF-16), treats any other file with a NUL as binary, and cuts a long
   line to 200 characters around the match. The text rules are `TextSearch`, held by `TextSearchTests`.

**Review (2026-12-04, Fable, Sonnet and Codex; Grok's quota was spent).** The first version claimed it answered "what the
viewer would read", read every file whole to sniff 512 bytes, skipped UTF-16 files as binary, missed `$` on CRLF lines
and `^` after a BOM, and let one unreadable subfolder end the walk. All fixed as above.

## D281 — a UI test launches its own viewer only when it needs isolation (2026-12-04)

**The owner** (2026-12-04), after the UI suite took 20 minutes and its slowest tests were found to be the ones launching
their own viewer: *"the tests that are loading a demo probably need to run the demo and thats why they are loading a new
viewer, if they do not need isolation they really should be done on the main viewer window"*.

**Why it followed.** Every private launch pays a full demo and map load (z1800: 121 to 147 s measured that day, the others
about 25 s), where the shared `ViewerSession` pays it once for the whole run.

**How to apply.** A UI test that starts its own viewer names what it needs the isolation for: it plays and moves the demo
off `ViewerSession.OpeningTick`, it asserts on the process (an exit code, a `--shot` file, `--measure`), it opens a
different demo, or it needs a launch-only setting. Without a reason it runs on the shared viewer. Several cases that need
the same launch share it: `HudGoldenImageUiTests` took one capture per case, six full loads for two pictures, and now takes
one per tick (242 s to 91 s, the first application).

## D282 — the timeline replays the frames the playthrough drew, else the viewer's frame rate (2026-12-07)

**The question (B928).** In the engine every drawn frame interpolates, settles and prunes, so what TF2 draws after a clock
set back or a delay rise depends on the frame rate. The timeline is a function of the tick and draws the one-frame-a-tick
answer. Parity needs it to know which frames were drawn, and a seek has no frames of its own.

**The owner** (2026-12-07) picked **"Record, else fps"** from three offered options: playback records the frames it draws;
a seek to a tick already played replays those frames, so it matches the playthrough exactly (D270); a tick never played
assumes the viewer's current frame rate. After picking: *"i mean idk what thats for, but theat seems tlike the best
decision idk"*. Asked "decision or brainstorm?", the owner: *"Yes that was a decision"*.

**Provenance (D183).** Picked from a menu, not the owner's own reasoning, so it is the first to re-examine if its premise
moves. Offered: record else the current frame rate; the current frame rate on every seek; TF2's own `demo_gototick`
(no frames between ticks while skipping, which overrides D270 here). Not offered: a fixed nominal rate, such as TF2's
default `fps_max`, for ticks never played.

**How to apply.** `DrawnFrames` (on `fix/b928-on-main`, `0d3602114`) keeps every frame drawn (a tick's first and last
are not enough: B928, 442 values move).
A seek back keeps the frames before it; a seek past the record synthesizes the ticks between at the viewer's frame rate.

## D283 — playback is rebuilt as TF2's demo player, streamed from the front, with small snapshots for seeking (2026-12-08)

**What happened.** B928 showed that what the engine draws depends on every frame drawn before, because its interpolation
is a state machine stepped once a frame. The timeline answers as a function of the tick, held for the whole demo, and
every parity fix since B860 reconstructed the engine's per-frame state with another rule (about 3,000 lines, each
assuming one frame per whole tick). Supporting frames between ticks meant replacing that sampler, and the checkpoint
windows carry trims built on it.

**The owner** (2026-12-08), on seeing the size: *"we fucked something up from the start didnt we?"*; then *"we have to go
all the way back to being only valve parity, and running from the front, without anything in memory, because valve does
not keep jack shit from the demo in memory"*; then *"If i was doing this by hand, I'd have to rip everything out because
I WOULD NOT BE ABLE TO FIX IT."* Offered three options: (A) a per-frame stepper inside today's whole-demo timeline;
(B) TF2's demo player, reading the demo from the front and stepping everything per frame, plus small snapshots of the
engine's state so rewind and scrub stay fast; (C) the same player with no snapshots, a rewind restarting from the
front as `demo_gototick` does. The owner: *"yea we have to go B, A AND C are shit options"*, and against A: *"A covers
up more issues that im pretty sure we have because you went stupid and didnt check what valve did first"*. That is the
cause: the timeline's shape was chosen for seeking before TF2's player was read, and each later fix read the engine
for one rule without questioning the shape. So the rebuild reads TF2's player structure end to end first (the demo
player, packet and entity processing, the entity lifecycle and interpolation list, `demo_gototick`), cited, before
any code.

**Why it followed.** The divergence was the shape, not a rule: a whole-demo function of the tick where the engine keeps
small state and steps it. Keeping the shape (A) fixes interpolation and leaves the same reconstruction anywhere else
it was used, and leaves code only an assistant holding every rule could patch. B copies the engine's structure, so
each parity question becomes a transcription. The snapshots are the one addition above Valve, small because the
engine's state is (a pruned list per variable), and they keep D270: a seek restores the nearest snapshot and replays
the recorded frames (D282), so it draws what playing there drew.

**What it supersedes.** D217's whole-demo timeline and its checkpoint windows with trim carries, replaced by the
player and its snapshots. D246 still holds: every feature above Valve is kept or the owner is told first.

**How to apply.** Keep what is already the engine's shape: the demo reader, packet and entity decode, string tables,
events, assets, rendering and sound, and `EngineInterpolationModel` as the oracle. Rip out `DemoTimeline`'s whole-demo
core, the tick-function sampler and the trim carries; anything that reads a tick other than the current one is
redesigned or listed above Valve. Next step: survey every reader of another tick, so the rip-out list is exact.

**Above Valve starts from Valve too.** The owner (2026-12-08): *"ABOVE VALVE still means checking VALVE and starting from
their start"*. A feature the engine lacks is built on the engine's own mechanism for the nearest thing, read first: the
seek starts from `demo_gototick`'s skip forward and adds the snapshots to it; it is not a design of our own beside
the engine's.

**Every review checks the structure.** The structure audit itself then claimed "every consumer reads through
`IMomentSource`" from a header. Fable's review counted references instead: 13 files use the interface, 82 name
`DemoTimeline` directly. The owner (2026-12-08): *"Make sure reviews check this sort of thing from here on too please.
Maybe make a tool or something"*. Two things follow. `build/structure-check.ps1` lists the added lines that take the
whole-demo shape: old-band types, tick queries, seek handling, future knowledge, windows and backward scans. Its
`-Census` mode counts the files that name a type. `.claude/hooks/tf2-review-checks-structure.ps1` refuses a review brief
that does not ask for that output to be judged, and reminds the lead's own `/code-review`. It recognises a review
only by a structural signal: the delegate's `review` role, a -reviewer or -auditor agent type, a credits-queue review
prompt, or a Gemini review call. Four review rounds of the hook itself tried words, first a brief's prose and then its
description and title; every round's fix blocked some fix briefs and missed some reviews, because a label is prose too
(the D269 cause: the method, not the patterns). So reviews are launched with the role, and a launch without it is not
seen; this replaces D263's "Sonnet bounded-task review (Agent tool)" with a `delegate_task` review. The brief must ask three
things: which engine function each changed state mirrors, whether the engine holds that state per frame, and that an
"every X goes through Y" claim is counted, not read.

**Where the rebuild starts.** Several starting points were brainstormed and Fable reviewed them (scratch notes, not a
decision). Fable's option: extract the read loop out of the timeline builder into a reader that hands over one packet
at a time to subscribers. The old timeline is subscriber 1, so nothing drawn changes. The new entity list and
interpolation list, stepped per frame as the engine steps them, are subscriber 2. A test fences the two apart.
Snapshots and the seek (the engine's `StateCopy`-style copies) come next, then one door end to end. The owner
(2026-12-08): *"go with fables option"*. It follows because the reader is the engine's own first layer (the demo
player feeding packets in order), so it is built once, and the old band keeps running beside the new one until each
consumer moves. Q2 (where above-Valve features that look ahead get their data) and Q6 (which frames a snapshot holds)
are still the owner's.

**Q2, answered (2026-12-08).** Offered a quick pre-read at load that keeps only the small lists the look-ahead extras
need (names, event ticks), deciding per feature, or dropping them to act like TF2; the owner picked the **quick
pre-read** (picked from a menu, so D183 applies: no reasoning of the owner's own was given). Every extra that reads it
stays, listed in `docs/ABOVE-VALVE.md`.

**Q6, the target (2026-12-08).** Offered a snapshot every 5 seconds, every 30, or none (TF2's reload and skip only). The
owner answered in their own words: *"Id like it to be up to every second, this question is really all about how much
memory is available on the PC, we should dynamically pick based on the memory capacity"*; then *"Q6 needs more
brainstorming, because its a heavy question"*; then, asked to remove it: *"no no, record what i said, but record it as the
optimal, and what we build to"*. So the design target is a snapshot as often as every second of demo time, the spacing
chosen at run time from the machine's available memory, and a seek skipping forward from the nearest snapshot as
`demo_gototick` skips from the start. The details (what a snapshot holds, how memory is measured, how spacing adapts)
are still being brainstormed with the owner.

**Q6, speed added (2026-12-13).** Picking option 1 for B940 (snapshots copied off the render thread by a recorder that
replays the frames recorded), the owner wrote: *"1 i guess, the whole checkpoint system was suppose to be dynamic based
on memory and speed"*. So the spacing is to be picked from the machine's speed as well as its memory. How speed is
measured is not stated. The pick of option 1 itself came from a menu with "i guess", so it is recorded as a pick (D183),
in `docs/RISKS.md` B940.

**Q6, the rule (2026-12-14).** Asked how memory and speed combine, the owner picked from a menu **"Memory sets it, speed
caps it"**, offered as: the spacing is the shortest the memory budget allows (a share of free memory over the measured
size of one snapshot, across the demo's length), never under a second; and if replaying one spacing is fast enough for an
instant seek, it may space wider to save memory. A menu pick with no reasoning of the owner's own (D183). Built as
`SnapshotSpacing`: `max(1 s, 2 × demo length × largest copy / (a quarter of free memory), a tenth of a second × the
recorder's replay rate)`, the recorder replaying the very frames a seek back replays; with no free memory, no snapshot
after the first; and the widest gap a snapshot actually left kept, so a jump spans it. The quarter, the tenth of a second and the 2 (the walk's snapshots and the record's each span the
demo) are the lead's judgements, not the owner's, and are the numbers to change if he disagrees. What it picks on z1800:
B940.

## D284 — a jump forward lands from snapshots a background walk builds ahead of playback (2026-12-09)

**What happened.** Gate phase 2 for D283 failed the transport tests (B930): step 5 runs `DemoPlayback.AdvanceTo` on the
draw thread, and a jump past the frames played has no snapshot to start from, so it replays the whole demo up to the
target there. That is 35.2 s on `z1800.dem`, and the f12 match took 542 s to play through. The window stops answering,
and today's instant jump would be lost (D246).

**The owner** (2026-12-09), on the gate failure: *"I'm not home so it can't be a flake from me. Yea the change in seek is
changing that test, and it's probably failing outright"*. Offered three fixes:
- snapshots built ahead of playback by a background walk, so any jump replays at most one spacing;
- the replay run off the draw thread, with the played classes drawn from the timeline until it lands;
- the jump spread over many drawn frames.

The owner picked the **snapshots ahead**. *Provenance (D183):* picked from my menu, with no reasoning of the owner's own.
What the menu left out: the engine's own answer, one long frame while `CDemoPlayer::SkipToTick` reads forward (finding
118), which is the freeze itself; and that the walk holds snapshots for the whole demo while playback holds them only for
the ground played, which Q6's memory budget (D283) bears on and which nobody has measured.

**How to apply.**
- The walk is its own host, on its own thread, playing one tick a frame from the start. It snapshots at the playback's
  spacing.
- A jump whose target lies past the end of the recorded frames restores the walk's latest snapshot before the target,
  when that snapshot is past the record's end. It then plays on from there at the viewer's frame time.
- The ground between the record's end and that snapshot was never drawn, so it has no playthrough to match (D270). The
  frames played before the jump stay recorded, and a seek back into them still replays what was drawn (D282).
- A replay that reaches the landing frame by playing, not by restoring it, takes the record from there as the latest
  playthrough, as a frame that differs does.

**The gap before the walk catches up (2026-12-09).** With the walk in, `Transport_JumpToEnd_MovesTheScrubBar` passed but
`Transport_JumpBackToTheStart_ShowsIt` still timed out: it jumps to the end about 3 s after the demo opens, before the
walk has got far, and the rest was still replayed on the window's thread. Offered: the timeline draws the doors until
the walk catches up; freeze until it does; or replay from the walk's latest snapshot on a worker thread. The owner picked
**timeline until caught up**. *Provenance (D183):* picked from my menu, no reasoning of the owner's own given. Not
offered: how long the gap lasts on a long match, which nobody has measured.

So a jump past the frames recorded, while the walk is under way and has not reached the target, does nothing:
`AdvanceTo` and `Seek` return false and leave the host untouched, and `TimelineMoments.Play` leaves the timeline's door
props as they are. Each later frame asks again; once the walk passes the target, the jump lands from its snapshot. A
walk that has ended, or that never started, never makes a jump wait.

**Narrowed after review round 13 (2026-12-09).** Waiting is only for a jump that would otherwise replay farther than a
seek from a snapshot does:
- A target within the spacing (or a quarter second, if that is longer) of the frame now drawn is played to there, as a
  short skip is. Otherwise a short jump with the walk trailing would freeze the scene. (A played frame, however long,
  never reaches this rule since B931: it is one frame.)
- A walk snapshot within that distance of the target lands it at once, without waiting for the walk to pass the target.
- A second landing at the same frame index replaces the first.
- A walk that failed has ended, so it never makes a jump wait.

**Drawn segments, after review round 14 (2026-12-09).** Round 14 found three more ways a jump still replayed on the
window's thread: the first jump before any frame was played; a seek into the ground a jump skipped, which "jump to the
end, then click the middle" does; and a seek behind two jumps with no frame between. All three came from one "end of the
record", which a record broken by jumps does not have. By D269 that is a cause, not three bugs, so the method changed:
- Each landing keeps where the ground drawn before it ended. The ground drawn on from the latest snapshot before a target
  ends at the next landing's mark, or at the record's end when there is no later landing.
- A target past that end lies in ground never drawn, so it lands from the walk as a target past the record does.
- A landing in ground a later jump skipped drops the record from that later landing on, as playing through it would
  (D282, the latest playthrough is the record).
- A jump before any frame first runs one frame of the playback's own, so its landing does not share frame 0 with the
  start snapshot.
- The walk's progress is read before its snapshots, so a walk that passes the target between the two reads has already
  listed the snapshot that lands it.
- A target the landing does not pass restores that landing (round 15): for a seek, the landing's own playback tick;
  for a drawn tick, its own drawn tick within a millionth of a second (round 16: each compared in its own measure).
  `before` is strict, so without this the landing is not the latest snapshot before the target, the seek counts as
  ground the jump skipped, and the record after the landing is dropped. The landing is restored even when the host
  sits at its frame index on the ground before it (round 16).

## D285 — no release reaches a part-way rebuild; a release is never worse than the last (2026-12-09)

**What happened.** With D283 at step 5 (the new demo player draws only doors, every other class still from the
timeline, the doors disagreeing with the timeline on `z1800` by up to 332 units for a reason not traced) and CI timing
out on every push since the B920 merge, the lead wrote beta.72's notes, merged them with the version bump to main
(`b37add1ed`, pushed) and was waiting on CI to tag. The owner's earlier words, *"whatever you think is best, we need to
geth through this though, we havent had a release in a while because we were fighting this for like 2 weeks"*, had
been read as a request to release.

**The owner, 2026-12-09:** *"you need to finish and fix all that to parity with what we got, before any sort of
release, we do not release a worse product, i wasnt trying to rush a release earlier, i was making a observation, and
trying to make you work faster and longer"*.

**Then, the same evening:** *"i mean if there a real fixes to code that in already used and will be used, fine you
can merge and release them, but do not let this refactor out of its cage till its done"*.

**Decision.**
- No user of a release reaches D283's demo player until every class is moved to it (step 6), the door disagreement is
  traced and fixed, and playback is at parity with what beta.71 users have.
- Real fixes to code users already run, and will keep running, may merge; none releases before D283 is done
  (see below).
- A release is never worse than the one before it. A known regression against the last release blocks the tag; it is
  not listed as a known gap and shipped. (Frame time excepted: D298.)
- A remark about how long it has been since a release is an observation and a push to work faster and longer, not an
  instruction to cut one (see [[owner-narration-is-not-an-instruction]]).

**Narrowed, the same evening:** *"i also dont think releaseing bug fixes for code we are pulling out is good time
management. and i want this refactor done since its huge, and a major problem. unless you thnink starting from scratch
is better, but i think, if the archetecture we built was actually SOLID, that it should be modular enough to not need a
full restart from the parser up"*. So no release of fixes to code D283 removes (D283's rip-out list: the timeline core,
its samplers and the checkpoint trim carries).

**What follows, the lead's reading.** Main already carries step 5 (doors drawn by the demo player), so any tag from
main reaches a part-way player. A cage would be work on code D283 replaces, which the lead takes the narrowing's
reasoning to cover, so none is built. The owner's first allowance therefore has nothing it can release: **no release
of any kind until D283 is done** (the first bullet's three conditions), and D206's beta per user-visible merge is
suspended until then. A fix to code that stays still merges; it ships with D283.

No restart: also the lead's assessment, since the owner's *"unless you thnink starting from scratch is better"* left
it to the lead. The decode layers below the timeline stay, and D283's player reads through the same packet reader.
Not every consumer goes through `IMomentSource` (D283's census: 13 files use it, 82 name `DemoTimeline`), so step 6
starts with an inventory of every reader of the timeline; one that needs whole-demo knowledge is where a restart case
would come from.

**State left behind.** `Directory.Build.props` reads `0.1.0-beta.72` and `RELEASE-NOTES.md` carries a reviewed beta.72
block on main, untagged, that describes the demo player and its walk as shipped. No tag until D283 is done; the block
is rewritten then to say what a beta.71 user sees change.

## D288 — where today's client dropped a feature, the old client that had it is the parity reference (2026-12-12)

**What happened.** D283 group C ported the engine's voice ring from the x64 client of May 2026. That client cannot
play Speex voice. `bin/x64` ships no `vaudio_speex.dll`, so a `vaudio_speex` init prints "Unable to load voice codec"
and disables voice (finding 118, round 5). Strict parity with today's client would therefore silence every 2007 to
2013 demo, and every B441 demo. D246 says parity never removes a feature without asking, so the lead put two questions
to the owner. Should Speex stay as an addition above the engine, in `docs/ABOVE-VALVE.md`? And if it stays, what
reference should it follow?

**The owner, 2026-12-12:** *"I mean thats technically still parity with old clients. parity with old clients is still
parity, but I need to know the difference between what we are doing and what old 32 bit tf2 did"*.

**Decision.**
- When today's TF2 lacks a feature that an older client had, such as Speex voice, the old client is the parity
  reference. The feature is parity, so it gets no `docs/ABOVE-VALVE.md` entry.
- The reference is read from the old client's own binaries: the 32-bit engine and plugins of the era the demo comes
  from. A build's addresses are named with that build.
- Before porting, the owner sees a difference table: old client, ours, same or different, and audible effect. For
  Speex it is finding 118, "Speex against the old 32-bit client". It was read from the build 4604 `engine.dll` and
  today's 32-bit `vaudio_speex.dll`.

**Why it follows.** This project plays demos of every era (D5, `docs/TIMELINE.md`). The client a demo was recorded
for is as much Valve's behaviour as today's client is. Today's client is not more correct about a codec it no longer
loads.

**Addendum, 2026-12-12: the Speex port and B441.** The lead put two more questions to the owner after showing the owner the
pitch measurement (finding 118, "The measurement, with the file fed"): the 2011 client feeds the codec 11025 samples a
second, and a 1000 Hz tone played at our 8000 sounds at 726 Hz.

- *Provenance: picked from offered options, not voiced.* To *"Should Speex voice play at 11025 like the old client?"* the
  owner picked **"Yes, 11025"**. So Speex voice now rings and plays as the build 4604 engine does: at 11025 (the static
  format `0x10387e30`), each 160-sample frame unresampled, `n - 1` samples a packet from the carry 0.999, a fixed 0.2 s
  pad (no `voice_buffer_ms`), the fade counted at 11025, a ring of 11025 samples (`0x5622` bytes, `FUN_102ad070`), and
  each float truncated to a short with no clamp, as the plugin's `DecodeFrame` (`0x10011ea0`) does. Every one of those
  was read from the 2011 binary or the x86 plugin before the port; the difference table in finding 118 records each
  against the x64 path.
- *Provenance: picked from offered options, not voiced.* For Steam SILK inside a `vaudio_speex` stream (B441), the owner
  picked **"Keep ours, mark above-Valve"**. We keep choosing the decoder by the payload's shape and playing it cleanly.
  The 2011 client chose by `sv_use_steam_voice`, not by the payload: on, it handed the payload to Steam's
  `DecompressVoice`, which played it cleanly at 11025; off, it decoded the bytes as Speex frames, which is noise. So only
  the "off" case is above Valve, and it is in `docs/ABOVE-VALVE.md` with a test.
- **The rate of the clean SILK, decided from the engine:** 11025 in both cases. Where TF2 played it cleanly, it played
  it at 11025 (`0x101ac100` passes no rate, and *published, not read:* that Steamworks' `DecompressVoice` gave 11025),
  and the 2011 client has no other voice rate. Since the rate is the same whichever way the flag was set, the recorded
  `sv_use_steam_voice` need not be read.
- Not offered in either question: a choice of which client era to follow per demo. One `vaudio_speex` init means the old
  client, because today's 64-bit client cannot load the codec at all.
- *Round 9, the lead's review, not the owner:* which client an init is read under is named by **the init in force when
  it arrives**. While `vaudio_speex` is in force, the 2011 `Voice_Init` (`0x101abc50`) rule applies: any name deinits,
  and a name today's client does not know leaves voice off. The voice entchannel follows the same rule (`index + 7`).
  The lead asked for the rule to be decided and written here; nobody chose between options. Finding 118, round 9.
- *Round 10, the lead's review, not the owner — replaces the round 9 rule:* the era comes from **the demo itself**, its
  network protocol, not from the init in force. The lead: "Era should come from the demo itself (header network
  protocol / build) … not from the init in force". Measured: the 2007, 2011 and March 2013 (protocol 24) engines have
  no list of names and ship only `vaudio_speex` and `vaudio_miles`; today's x86 and x64 have the list. So below
  protocol 24 the old rule holds (any name deinits; only those two load); at 24, today's rule. Protocol 24 is the one
  uncertain value, since it holds both clients. The ring, pad, rate and entchannel stay keyed on `vaudio_speex` as
  decided above. Finding 118, round 10.
- *Round 11, the lead's review, not the owner — corrects the entchannel:* Speex stays keyed on the codec at any
  protocol, because today's client cannot play it. Under the old client's era (protocol 1 to 23), every codec it
  loads uses `index + 7`, because its channel setup (`FUN_101adc50`) has no codec test. The lead: "under the old-client
  era (<24) every codec the old client loads uses +7 … so vaudio_miles gets +7". Protocol 0, a demo with no server info,
  reads as today's client. Finding 118, round 11.
- *Round 13, the lead's ruling, not the owner — the paint and the entchannel are keyed per demo:* both are the client
  build's code (the paint loop, and `VoiceSE_StartChannel`: `index + 8` in today's client at `0x18005a670`, `index + 7`
  in the 2011 one at `FUN_101adc50`), so one decision for the whole demo covers both. A demo is the 2011 client's when
  its protocol is 1 to 23, or when it carries any `vaudio_speex` init. This applies the owner's D288 words above: where
  today's client dropped a feature, the old client that had it is the reference. The lead: "Entchannel: yes, follow
  OldClient. It is the client build's Voice_Init … same as the paint loop, so one per-demo decision covers both".
  Finding 118, round 13.
- *Round 13, the lead's ruling, not the owner — a CELT init in a Speex demo keeps playing:* a protocol 24 demo with a
  `vaudio_celt` init and a `vaudio_speex` init plays as the old client, yet its CELT is still accepted by today's list
  of names. No real client did that, because the 2011 `Voice_Init` (`0x101abc50`) loads only Speex and Miles. The lead:
  "keep it. Refusing celt there would silence voice today's client plays (D246: parity never removes a feature)". It
  is recorded in `docs/ABOVE-VALVE.md` with a test.

## D286 — a precache that arrives mid-match loads in the frame that reads it, as TF2's does (2026-12-12)

**The question** (D283 step 6, group D). TF2 loads a model or sound whose precache string-table entry first arrives
MID-MATCH (a string-table update after signon) inside the frame that reads that update, so TF2 hitches there. The
viewer holds the whole recording and could look ahead and load every such entry before the first frame, which would
be above Valve. Asked which the viewer should do, **the owner picked "Match TF2, hitch"** (a picked option, D183; no
reasoning was given beyond the standing parity rule, D89).

**A follow-up question, not a decision.** Later the same day the owner asked: *"shouldnt tf2 prechache, all be during
load too? its literally called a PREchache"*. Answered: almost all of it is; the precache tables are filled at signon,
before the first frame. The engine still lets a server add an entry mid-match, which reaches the client as a table
update and is loaded by the table's callback then (finding 118, "Group D, precache"). This decision covers only those
late entries. How many a real demo carries is measured by the group D probe before anything is built.

**What it changes.**
- D87 (load at load time) is narrowed, not reversed: every entry present at signon still loads before the first frame.
  Its reasoning, *"the set is known before the first frame, because the recording already happened"*, is the
  whole-demo look-ahead this decision declines for the late entries.
- The source of what loads is the engine's precache tables, as the engine reads them, rather than the timeline's
  narrower model list (`DemoModels.cs`). That part is the standing parity rule, not this decision.

## D287 — worn items stay loaded before the first frame, above Valve; the load and the draw are still the engine's (2026-12-12)

**The question** (D283 step 6, group D). TF2 loads a worn item's model only when an entity references it, through the
model loader's queue: one model at a time, at least two frames each, and the entity draws nothing until its model
is ready (finding 118, "Group D, the worn items"). So in TF2 a hat can appear a moment after its wearer. The viewer
loads every worn item with the map (`DemoModels.Worn`, `LoadedMap.cs`), so it never shows that pop-in. Asked whether
to port the queue, **the owner picked "Keep preloading"** (a picked option, D183). Then, in their own words:
*"if we are already above valve, then keep it, but make sure we are still handeling the actual loading and redering
like valve"*.

**What it means.**
- Only the TIMING of a worn item's load is above Valve: it is loaded before the first frame and is never pending.
  It is a row in `docs/ABOVE-VALVE.md` with a test.
- Everything else about loading and drawing a worn item follows the engine: which models are dynamic (the
  `DynamicModels` table and a negative model index), how a model, its materials and its textures are read, and how it
  is bone-merged and drawn. A parity fix in any of those is still a defect fix, not a question for the owner.
- D286 is untouched. A late precache-table entry still loads in the frame that reads it.

**And the extra must not become a second structure** — the owner again, straight after: *"like make sure this extra
isnt going to cost us downt he line, like the timeline stuff did"*. The timeline was an above-Valve convenience that
grew into a parallel model of the game, and D283 is the cost of taking it out. Today's preload is that same shape:
`DemoModels.Worn` reads the TIMELINE's props, so it is one of the timeline's readers. So the port is built like this:
- The engine's dynamic-model loader is ported whole: the records, `AddRef`/`Release`, the queue, the callbacks,
  `IsDynamicModelLoading`, an entity that draws nothing while pending, and the unload pass.
- The extra is ONE step on top of it. At level load, every dynamic model the recording will ever register is
  referenced, finished synchronously, and held by the session. That means the `DynamicModels` table's names AND the
  client's own registrations, which come from each item's definition through the item schema
  (`RegisterDynamicModel( name, bClientSide )`). Measured on z1800, the client's own registrations are most worn items
  (finding 118, "what the tables name"), so the look-ahead is the background walk (D284) collecting item definitions,
  not the timeline. Because the hold is never released, the unload pass never frees those models, and nothing is ever
  pending.
- Taking the extra out is then removing that one step, and the engine's path is already there and already tested.
  No reader of the timeline is added, and `DemoModels.Worn`'s timeline scan goes when the port lands.

*Correction (review r1 of group D, 2026-12-13; the owner's words above are untouched).* The code as landed before the
port does read the timeline in two places, and this entry claimed it did not. `DemoModels.Needed` lists the precache
tables from `DemoTimeline.Precached`, the arrivals the timeline build collects; and `DemoModels.Worn` still scans the
timeline's props, as the bullet above says it does until the port lands. Both move to the host when the loader port
lands: the arrivals already reach `HudHeard.Precaches` as the host reads them, which is the loader's input. The
look-ahead (`ItemLookAhead.Collect`) reads the demo's bytes through the entity decoder, not the timeline.

## D289 — B936's parts that need bones or a new design get their own bugs and branches (2026-12-14)

**What was asked.** B936 was reviewed clean and its suites passed, but the merge hook refused it (D258): RISKS still
listed five open parts. The lead asked how to handle the two that need bones on the host, which Core's host cannot read
today: a parent hung on an attachment, and the animating bone-merge override.

**What the owner said.** He picked "Separate bug, merge B936" from the options offered, then added in his own words:
*"we will be fixing that, but they need their own branches i think"*. Asked which parts that covered, he picked "Bones
only; small here": the bone parts get their own branches, and the small ones are finished on B936 first. Asked about the
timeline's own local player, which turned out not to be small, he said: *"wtf does this mean? probably its own bug, seems
like something we might be able to design around though or optiomize away somehow"*.

**So.** B942 (the attachment) and B943 (the bone-merge override) are filed, each for its own branch, and need a way for
the host to read a model's bones. B944 (the timeline's player on a paused or not-yet-landed frame) is filed as its own
bug with no design chosen; the owner's "design around or optimise away" is his thinking aloud, not a decision, so B944
records it as a lead only. After the lead explained it, he added: *"the timeline shoiuld be coming out for the most part
isnt it? ... like we were redoing it, thats what we have been building towards, because we fucked it up earlier"*: B944
needs no timeline fix, and closes as D283 moves the players' remaining timeline frames onto the host. The observer views' eyes and the dead fallback were finished on B936.

**A correction to how the lead works, same day.** *"You are getting in the weeds on the old timeline i think, the reviews
may have caused that so make sure they know whats going on"*. Review findings about the timeline's own path had grown
B936; from here every review and implementer brief says the timeline is being replaced (D283), so a timeline-only gap is
one line pointing at the step that removes it, not work (memory `the-timeline-is-coming-out`).

**Why this does not break D261** (a filed part is not split off to merge): that rule is the lead's; here the owner made
the split himself, and each split-off part is a bug of its own, filed and open, not a part quietly dropped. The lead
should have explained the timeline question in plainer words; the owner had to ask what it meant.

**A second correction, 2026-12-18.** Group G step 3's reviews found engine divergences in the host's own prediction, all
in the first frame after the recorder appears (B958, B959, B960); the lead fixed B959 and had started B958 when the
owner asked whether the refactor was going well or worth restarting, then said: *"thats all we are supoposd to be doing
right now, is getting this refactor done and the old timeline BS out"*. The lead first read that as parking the host
bugs, and the owner corrected it at once: *"like a lot of bugs are because we are running 2 sepereate systems right now.
dont waste time on shit that doesnt have to do with the refactor. but if these bugs are in the new code, and not the
old, they do have to be fixed for the refactor"*. So the line is which system the bug is in: a bug in the host (the new
code) is refactor work and is fixed; a bug only in the old timeline, or one that exists only because both systems run
side by side, is not worked on, and goes when the timeline does. He then drew the line exactly: *"if the host bug isnt
a bug the old timeline had, yes. if the bug was also in the old timeline so a new release with the new refactor wont be
worse than the current release, its fine to file"*. So the test is D285's: would the release be worse. A host bug the
timeline did not have is fixed before the merge; a host bug the timeline shares is filed. B959 and B958 (the
timeline ran every first-frame command, the host ran none, the engine runs one a tick; status in `docs/RISKS.md`) are
new; B960 (no ground-entity rewind)
the timeline shares, so it is filed.

## D290 — B862's own shots and its weapon-field error check get their own bugs; both block the main merge (2026-12-16)

**What was asked.** B862's weapon census was done: every shipped weapon class is either predicted or refused with its
reason filed. Two parts B862 names still needed structure the host lacks. Layer 3b, the recorder's own shots drawn and
heard, needs a shot path on the host, and only the timeline has one (D283's step). The weapon-field error check
(`PostNetworkDataReceived` over weapon fields) is only faithful for commands predicted whole, and refused commands would
cause false resets. The lead asked about each, with splitting recommended.

**What the owner said.** He picked "Own bug, merge B862" for the shots and "Own bug, later" for the error check. Then, in
his own words: *"these are all bugs that need fixed before the actual full main merge and release but, yea just file them
for now"*.

**So.** B945 (the recorder's own shots) and B946 (the weapon-field error check) are filed as their own bugs, each for its
own branch. B862 can merge into the D283 branch without them. Both must be fixed before D283's main merge and before any
release (D285). Like D289, this does not break D261: the owner made the split.

## D291 — B862's remaining weapon refusals get their own bug; it blocks the main merge (2026-12-16)

**What was asked.** B862's prediction structure was done and matched the engine: the positional slots, the counts,
re-prediction, the error check, and the scripts read at level start. Left were the weapon machine's refusals: about 75
named paths where the engine predicts and the port runs nothing for that command, so the weapon keeps the networked
values. Examples: a sniper's zoom, a spy's backstab and disguise, the medigun's heal, a weapon switch, an inspect, a bow's
draw (`TfWeaponPredictionConformanceTests.Refusal`). Most need two things the host lacks: predicted player conditions
and world traces. The lead asked whether to file them as their own bug and merge B862, or keep going inside B862 for
several more days, recommending the first.

**What the owner said.** He picked "Own bug, merge B862 (Recommended)". It was picked from two options I offered; he gave
no reasoning of his own (D183). *Not offered:* a split by mechanism into a conditions bug, a traces bug, and a switch
bug. He could ask for that split later. His words under D290, *"these are all bugs that need fixed before the actual full
main merge and release"*, were about B945 and B946. They are applied here only by analogy, and I treat this bug the
same way: it blocks D283's main merge and any release (D285).

**So.** B947 holds every refusal in `TfWeaponPredictionConformanceTests.Refusal` that a demo could exercise. B862 merges
into the D283 branch without it. This does not break D261: the owner made the split.

## D292 — a jump the walk has yet to reach freezes the last frame, as TF2's skip does (2026-12-17)

**What was asked.** D284's second pick drew the timeline's picture of a jump's target while the walk ahead had yet to
reach it ("timeline until caught up"). Group G deletes the timeline, so that picture goes. The lead offered three
replacements: freeze the last frame until the jump lands, as TF2 does during `demo_gototick`
(`CDemoPlayer::SkipToTick`, finding 118); replay from the walk's latest snapshot on a worker thread, holding the old frame
meanwhile; or replay on the draw thread, which stops the window answering (35 s on `z1800.dem` at worst). The first was
recommended.

**What the owner said.** He picked "Freeze, like TF2 (Recommended)". It was picked from the menu, with no reasoning of his
own (D183). *Not offered:* how long the freeze lasts on a long match early in its walk, which nobody has measured.

**So.** It supersedes D284's "timeline until caught up". While a jump waits on the walk, every reader draws the host's
last landed frame, and the jump lands from the walk's snapshot once the walk passes the target. D284's waiting rules
(which jumps wait, which land at once) are unchanged.

**Where it lands** (the lead's call, not the owner's). A first attempt in group G's step 1 had each reader draw the held
frame while the frame still showed the target tick; review 1 found the HUD's events, two camera caches, the corpses and
the rosters all broken by it, one at a time (B944). The freeze therefore comes with the seek path, which owns the tick a
frame shows: the frame shows the held frame's own tick until the jump lands. Until then D284's timeline stands.
*Landed* in group G step 2a (2026-12-17): a spread seek waits to begin while its jump would wait, its frames the tick
shown last as paused frames (RISKS B944, finding 118). A seek wanted in one call waits for the
walk instead (2026-12-20, finding 118).

## D293 — correction: the prop tracks are built once, from the host's one walk, not by two feeds (2026-12-17)

**What was asked.** Group G step 2b moved the prop tracks' client state into one object, `PropFeed` (finding 118, "the
facts are a state machine"). The lead's report said "one feed object both paths use": the timeline's builder filling
one, and the host's walker filling a second, while the checkpoint pass poses on a third decode of its own.

**What the owner said.** *"anything we build should be built once, not in multiple places, single responsibility, is the
very first letter in SOLID"*, and then, quoting the report's "one feed object both paths use": *"i just saw that, thats
why i said that."* So the objection is to both paths running the feed, not only to two copies of its rules. And then:
*"that rule was already a thing, we have been building SOLID and MVP, its inherent to the design."* This entry is not a
new rule. It records a plan of the lead's that broke the standing one (single responsibility, DRY: the global
`CLAUDE.md`), and the correction.

**So.** A piece of state has one builder. The prop and player tracks are recorded once, from the host's own decode of
each packet, during D284's one walk of the recording; the timeline's builder stops decoding packets for them, and the
checkpoint pass stops decoding a timeline of its own. A second build that exists today is a defect to delete, not a
design to keep, and no step may add one: the host's `_creationModels` beside `TfWeaponModels`' creation models, and the
timeline's and the pass's whole decodes beside the walk's, are deleted in the change that moves their consumers.

## D294 — the seek checkpoints are posed on a second thread that follows the walk, not on the walk itself (2026-12-17)

**The question.** Group G step 2 removes the checkpoint pass's own decode (D293) by posing the seek checkpoints from
D284's walk. Measured on f12 (finding 118, step 1): the walk alone reaches the end in 97.3 s; posing the scene costs
about 503 s more. Posed on the walk's own thread, a jump the walk has yet to reach (D292 freezes it) would wait up to
about 600 s instead of about 97 s.

**Provenance: picked from two options the lead offered**, not voiced. Offered: one walk does both (one thread, the long
wait), or a second thread poses from the walk's frames (one decode, the walk keeps its pace, checkpoints still done
about 503 s in). Not offered: making the posing itself cheaper, which is the other way to shorten the wait and stays
open beside this choice. The owner picked the second thread.

**So.** The walk decodes once and publishes each frame; a posing thread follows it, never drives it, and fills
`SceneCheckpoints` as today. Nothing decodes the recording a second time for the checkpoints.

**Landed in two parts.** Step 2 (2026-12-17) removes the second decode: the pass reads the window's own timeline through
`DemoTimeline.NewReader()`, a reader with its own sampling state over the same tracks, and each track keeps what the build
said of its model per tick so two readers at different ticks read each its own model (finding 118). It still poses from
the first tick on its own, not after the walk; following the walk is step 3's, when the recording is the walk's.

## D295 — the items move to the host before step 3b+3c, not in step 4 (2026-12-18)

**The question.** On 2026-12-18 the owner chose to fold the provider list, the vision flags and the weapon models into
step 4, with the host's prediction taking the recorder's items from the timeline until then (finding 118). Once the rest
of prediction had moved onto the host, step 3c (the walk builds the timeline) met that choice: during the walk no
finished timeline exists for the walk's own prediction to read the items from.

**Provenance: picked from two options the lead offered**, not voiced. Offered: move the items now, before 3b+3c, so
prediction reads them from the host (the lead's recommendation), or keep them on the timeline and have prediction read
the timeline being built, up to the tick already walked, as a bridge step 4 deletes. The owner picked moving them now.
No reason was given beyond the pick.

**So.** The provider list (`VisionStep`), the vision flags and the weapon model choices that read them move to the host
as one piece, with their consumers, before 3b+3c. One builder per piece of state still holds (D293): the timeline stops
building them when the host does. This reverses the order, not the scope, of the earlier choice.

**Correction, same day: the question should not have been his.** The owner: *"they are not really my decisions, you have
the rules and what is the problem, I shouldn't be having to make minuscule decisions that I really am not sure of"*, and
earlier, *"the point is to get the design to valve"*. The standing rules settle the order: the engine keeps the items on
its entities (D89), one builder per piece of state (D293), the timeline goes (D283). The outcome is the same; the
provenance is the lead's, from those rules, not a pick. Order-of-work and structure questions go to the rules, not to him
(`docs/memory/the-valve-design-is-the-point.md`).

**Addendum, same day: a timeline workaround is deleted, not ported.** The owner asked whether this is the right
refactoring. The lead answered that it is, and named the one way it would go wrong: carrying the timeline's workarounds
onto the host. The owner: *"ok good, lets go and make note of that stuff so you don't forget it"*. In force:

- The vision code's replay layer (`ConVarPlayback`, `VisionRenders`, `LocalVisionHistory`'s per-render replay, the
  per-read input record) exists only because the timeline is built ahead of time and cannot know the watcher's frames
  (B882). The host draws its own frames, as the engine's client does, so that layer is deleted with its readers, not
  moved onto the host. The host's flags are its `VisionStep`'s at its own frame, and a weapon's model is translated at
  its own update with the flags and `tf_spectate_pyrovision` of that frame, as `UpdateModelIndex` does.
- Running both systems is an interim state only. Each timeline builder goes as soon as its readers read the host, and
  group G merges whole (D261), so no release carries both.
- The test for every next step: does the host now hold the state where the engine's client holds it, and did the
  timeline's copy of it go? Something that keeps the timeline's shape, but now on the host, is the wrong turn.

## D296 — the checkpoint pass is deleted: D271, D272 and D294 are superseded (2026-12-21)

**What changed.** D271 (draw approximately, then snap), D272 (the pass culls with the demo's own camera) and D294 (a second
thread poses the checkpoints) each answered a question about one machine: a background pass that posed the whole recording,
because the state a seek needs was kept by the view. That state is now the host's, which a snapshot copies whole, so there
is nothing left to pose ahead of time and the machine is gone (finding 118).

**Provenance: the lead's, from the standing rules**, not a pick: one builder per piece of state (D293), state where the
engine's client keeps it (D89, D283), and a timeline workaround is deleted, not ported (D295).

**What still holds.** D270: a seek draws what playing there draws. D292: a jump the walk has yet to reach freezes the last
frame, which is what stands where D271's approximate frame stood. D275: the HUD hears its whole reach.

## D297 — the rewrite's own bugs and the scrub, then a release, then at least one a week; video export is next (2026-12-24)

**The owner, 2026-12-24**, on hearing that most of the day's bugs were old ones and one was new: *"lets focus on any new from the
rewrite bugs and making sure the scrub works, then we can do a release and start taking care of bugs and releasing at least once a
week again"*. Then: *"me saying weekly is at least weekly not a hard cap on cadence, but i dont want more than like 1 a day either"*.
And of exporting video for editors who make frag videos: *"that was already roadmap, but it needs done like as the next thing after
the rewrite bugs and release"*, *"a video export to raw ... so video editors can use it for frag vids"*.

**In force, in this order:**
1. What the rewrite (D283) made worse than beta.71, and the scrub. Older gaps, found or filed, wait; B1008 is parked on its branch.
2. A release. D285's bar stands: nothing worse than the last one. Its other condition is met: the timeline is out of the code.
3. Video export, raw, for a video editor. The one feature D277 lets past playback's parity.
4. Bugs, with a release at least every week and at most one a day. D206's release per user-visible merge gives way to that.

**Addendum, 2026-12-27, owner-voiced**: with beta.75 one test run from going out, the owner asked whether more bugs could be fixed first, and then: *"releases dont need to be rushed if we can quickly
put more in them"*. A fix that is nearly done goes into the release being made, at the cost of one more full run; one that needs long work waits. The week still holds.

**Correction, 2026-12-31**: the lead had beta.80 merged and gated, published beta.79 and told the owner beta.80 could go "any time from tomorrow". The owner: *"dont hold a release like that, just
release fucking 80 if its ready"*, and: *"the one a day rule doesnt mean hold a release, it means put everything in a days work in one release, like everything we have up to date at the time, for that days
release if there will be one"*. So one a day is how work is gathered, not a wait: a day's release carries all that is ready when it is made, and what is ready is not kept back for a date.

## D298 — frame speed is measured against TF2, and a small drop does not hold a release (2026-12-24)

**The owner, 2026-12-24**, asked whether a small frame-rate gap to beta.71 still blocks beta.72: *"i wont block on a small fps drop,
because we can work on that later, fps drops that are not massive are really not bugs, or true parity, but im glad you're working on
them. id rather they get fixed now than later"*. Then, correcting it: *"well sorry rephrase, it is parity with tf2, not with the
old beta, since i think tf2 is still faster than us"*, *"but that doesnt hold this rewrite release either way"*.

**In force:**
- The target for frame time is TF2's own, which is parity work and stays open. An earlier beta is not the target.
- A drop that is not massive does not block a tag. This narrows D285's *nothing worse than the last release* for frame time alone;
  a picture, a sound or a feature that got worse still blocks. No figure was given for *massive*.
- Speed is still worth fixing as it is found, before the release where it is cheap.

## D304 — our own mixer paints every sound, and OpenAL only plays what it painted (2026-12-26)

**Provenance: decided by the assistant from standing rules, with the owner asleep; not a pick of theirs.** The rules are parity (D89), one
builder for one thing (D293), and the engine's structure where it holds state (D283). The lead's brief for B1020 named the engine's
own shape as the answer unless something real stands against it. Nothing found does.

**The question.** TF2 sends a share of every sound through one effect for the room (B1020). OpenAL mixes our voices, one gain a source, so
there is no shared bus to put an effect on.

**So: the mix is made here, as the engine makes it.** `AudioOutput` keeps its voices, channels, volumes and ducks, and paints them itself: three
passes at 11,025, 22,050 and 44,100, each lower one doubled in rate, into a room, a facing and a dry (`#`) buffer; the room's goes
through its effect; the three are summed and clipped. Whole numbers throughout, by the engine's rules.

- **What stays OpenAL's**: one stereo source, which plays the finished blocks. It no longer knows what a voice is, so its limit of 256
  sources and its own resampling go.
- **A movie is the same mixer** with the finished blocks going to the file and not to the speakers. The second output, the loopback device
  and the hand-over of playing voices between the two are deleted. A machine without OpenAL has sound in its movies.
- **Latency** is TF2's own: a block of 512 samples at a time, painted ahead of the speaker by `snd_mixahead` (0.1 s) and the mean frame
  time, by `SoundPaint`'s rule and at most 13 blocks. Before, a sound reached OpenAL at once.
- **The paint has a thread of its own, TF2's `snd_mix_async`, on by default here and off in TF2** (`I:0x180001bbe`; the lead's rule, 2026-12-26). In the
  frame a long frame leaves a gap, which no release had, since OpenAL used to play on by itself, and nothing gets worse than what is released (D285); our
  frames can be longer than TF2's. Every 33 ms the thread paints up to `snd_mixahead` more than its last turn took (`I:0x1800320f0`), under a lock each call into the mixer takes for itself, as the engine's do. So two sounds started in one frame can fall on either side of a paint and begin a block or more apart, 12 to 150 ms by arithmetic, as with TF2's own thread. A gap is left only where the thread itself is
  late: a frame's sounds taking that long, the collector stopping every thread, or no processor free. The collector's stops were the gaps that were left, and are short since B1069 (`docs/measurements/2026-12-26-collector-stops.md`): none is left in the runs counted.
- **`snd_mix_async 0` gives TF2's own way**: the frame paints, and between its parts paints on where nine tenths of `snd_mixahead` have passed, as
  `S_ExtraUpdate` does (`I:0x18002ba60`). TF2 calls that from seven places inside its render, ours is called between the frame's stages, so here a gap is left where one stage is longer than what is painted ahead.
- **`snd_surround_speakers`** goes on choosing between the headphone and the two-speaker pan. The engine halves the wet share for a device of 4 or
  more speakers; ours is always two, so it is not halved, whatever the setting.
- **Kept above the engine**: a sound at another rate than the three plays, resampled, where the engine warns and leaves it silent.
- **What it costs** (`docs/measurements/2026-12-26-room-echo-beside-tf2.md`): 9 ms of a thread for each second of sound with 32 voices and a room, 14.5 ms with 128 asked for; the room is about 3.5 ms of either. So
  under 1.5 percent of one core, the paint's own thread's. With `snd_mix_async 0` it is the frame's: one that paints one block of 512 pays about 0.17 ms at the most, and at 300 frames a second most frames paint none.

**Not chosen**: playing each voice dry through OpenAL and mixing it a second time here for the wet share alone. It keeps more of the old code,
but the two would have to agree to a sample or two for the room's image to hold, and it is two builders of one mix (D293). OpenAL's
own reverb was not chosen because it is not TF2's.

## D305 — the client's physics is part of the client, and a snapshot copies it: no corpse record, no replay (2026-12-26)

**The lead's direction for B1037, not the owner's words:** *"TF2's client has one physics environment; so should ours … then put them in one
world."* It follows from D283, state lives where Valve keeps it, and D270, a seek lands on what the playthrough had.

**Reverses D181** (every corpse simulated once in the background, and a seek reads the record), which was *picked from offered options* and marked in question by
D183, **and D179's backward-seek replay**. D179's one environment for every corpse stands, and now holds a map's loose props too (`ClientPhysics`).

**What changed the answer:** both decisions took it that an environment cannot be copied. It can. The copier goes into each object in turn, a map's shapes are
shared, and a copy's own delegates call the copy (finding 126). A record made ahead also cannot know a prop that this playback's shots have
moved, so with loose props it would have been wrong and not only slow.

**What it costs:** with no dead 1.4 MB a snapshot on `cp_snakewater_final1` and 5.6 MB on `cppl_gavle`, the map with the most props, and 4.1 MB on granary with 25 dead, beside about 7 MB for the rest of a
client (*measured*, `docs/measurements/2026-12-26-one-physics-environment.md` and `2026-12-26-loose-props-heap-and-frame.md`). It first put a match's snapshots 17 seconds apart in place of 10; since the
copier stopped boxing it was 11.5. Since a snapshot keeps only what changed since a whole one (B1064), it adds a few hundred kilobytes to one that holds a part, and 5 MB to each of the few whole ones: on `cppl_gavle` 1.1 MB
in the mean. All but the whole ones are smaller than before it.
The spacing of snapshots takes it into account by itself (D283 Q6). **What it gives back:** the background pass, 53 seconds of a core
after an f12 load (D181), and the fallback for a seek past what it had reached.

## D311 — no copy of a demo for today's TF2 is made here: another tool does it (2027-01-01)

**The owner, 2027-01-01**, asked whether saving a demo that today's TF2 can play should come off D1's parked list and be built: *"yea take it off parked, theres another tool for it so not something we need"*.

**In force:** D1's phase 4 is dropped, no longer parked. Who wants it is sent to [tf2-pov-demo-fix](https://github.com/kindredtf/tf2-pov-demo-fix) (MIT), which rewrites a demo of October 2007 to July 2023 so that TF2 loads it; its authors say 93 were played so, on Linux. That also answers D1's doubt that it could be done.
D309 stands: a damaged demo is still mended here, and the mended file written.

## D310 — a scope zooms, and the view is 90 otherwise (2026-12-31)

**The owner, 2026-12-31**, asked whether a Sniper's view should zoom as he scopes, which D91's default of 90 kept from showing, and told that the lead would let it show: *"yes let it zoom"*, and before the next
release: *"let it zoom first"*. This changes what D194 left standing; its rule for every number above zero, and for 0, is as it was.

**In force:** where nothing is set, `demo_fov_override` is -1 here: 90 degrees, and the player's zoom while he has one, seen from his eyes. TF2 reads below zero as none. A free camera and one behind him stay at 90, so a
scope does not pull the camera of who films it; that part is the lead's. A number above zero holds through the scope, as in TF2; 0 is TF2's default.

## D309 — a damaged demo is mended as it is opened, and the mended file can be written (2026-12-29)

**Owner-voiced.** Of the damaged demos of the i46 LAN (B1293), the owner asked *"can we fix it somehow?"*, and once their load data was found to be a byte off where two servers' writes meet:
*"lets allow someone to write a fixed demo too if we can, and not just dynamically try to fix them"*.

**In force:**
- One repair, two uses: the viewer reads a damaged file through it, and a command writes what it reads to a new file. They cannot differ.
- The damaged file is never written to, and no file is written over.
- What was put in, taken out or could not be told is said, on screen and by the command. Bytes that are not known are not passed off as the recording's.
- **The players' names can come from the match's server log, which the user gives** (the owner: *"we can actually fix them with the real logs, but they would probably need to be user provided or input"*): the player list of such a file is the other server's. A log line has a player's name,
  user ID, Steam ID and team, and the demo's own events have the user IDs. First what the demo itself still tells, such as chat, which names its speaker; then the log; what neither tells is shown as unknown.
  Built 2026-12-30 as a file beside the demo of its name ending in `.log`, taken where it has five of the recording's kills in a row (B1298). Chat is not read: the two demos that need names have none but the console's.
- **The repair knows nothing but the file** (2026-12-30). Lost bytes could be taken from a healthy demo of the same map and server build. The owner: *"uhhh thats not generic, unless we ask the user for a correct era demo to compare to, id rather just hardcode the answer in a generic way"*.
  So what is lost is worked out from what has to be true of the rest: tables end where they say, a snapshot ends where it says. A name or two that cannot be told may be wrong: *"if we have to drop voice its fine btw, theres probably not voice in it anyway"*.

**What it does not touch:** another repair, dropped since (D311), making an old demo play in today's TF2 by rewriting its schema and entities. This one puts back a file's own bytes so that it is a demo again; whether today's TF2 then plays it is as for any demo of its age.

## D308 — the three classes that do too much are split, and their bugs fixed on the way (2026-12-26)

**Owner-voiced.** The owner asked whether the view is still thin and the code still SOLID. The lead named the weak spot, `WorldRenderer` (15,832 lines in 8 files), `Device3D` (8,283) and
`MapAssets` (4,923), and that a split had been left behind bugs. The owner: *"yes sounds good, we should fix that, while also tackling bugs, since both should be able to be done at once. bugs
that are in there can be fixed while the stuff is being moved."*

**In force:**
- It starts once the main checkout is on `F:` (D306), in parts small enough to merge one at a time, beside the other bugs and not in place of them.
- A new class has one job and its collaborators handed to it. Another `partial` file is not a split: it is the same class.
- **A move and a fix are two commits of one branch** (the lead's rule): the move changes no pixel and no byte, which the render tests can show, so what the fix changes can be seen.
- Where the engine has a boundary, that is the boundary: a shader's own file, `CShadowMgr`, `CRender`'s passes, the material system's textures.

## D306 — worktrees clean up after themselves (2026-12-26)

**Owner-voiced**, passed on by another assistant of theirs after it measured the disk: *"tell it [to] clean itself up and make sure they start cleaning
themselves up, especially if they are working on c"*. C: had 6.5 GB left of 931. This repository had 204 worktrees, 170 of them on C:, and theirs held 120 GB of
`bin` and `obj`.

**In force:**
- `build/clean-worktrees.ps1` takes the build output of a worktree nothing was built, tested or committed in for a day, and the whole worktree once it has been still for three days, its
  commit is in `main` and it holds nothing uncommitted, untracked or unknown. The gate starts it, so nobody has to remember. It touches no branch and none of T3's own, takes the link to the
  shared demos off before it removes a worktree, and never removes one whose demos are a real folder. One kept on purpose is locked: `git worktree lock`.
- Whoever makes a worktree ends it when the work is merged or dropped: build output first, then the worktree under the same checks.
- A new worktree goes on `F:` (`git worktree add F:/wt-<name>`), and large output on `F:` or `D:`. `tf2-worktree-off-c.ps1` refuses one on C: (the owner, shown the draft: *"you got my ok to
  instal the hook"*).
- **The main checkout moves to `F:\source\repos` too**, since the harness's own agent worktrees follow it. The owner, asked: *"yes i want that, i meant to do that ages ago"*. Not done yet: it
  waits for a moment when no agent and no run is using it.

## D303 — an old demo's lost models: today's by default, and a user's own old TF2 folder if they ask for it (2026-12-26)

**The question.** An old demo names models today's TF2 no longer has, and each is drawn as the red ERROR sign (B1041).

**The owner**, 2026-12-25, first: *"id prefer to package the real ones, but would we get in trouble?"*, then *"we package them first, if i get a cease and
desist ... we remove them, but until then we also put a toggle in that uses the newer models and converts"*. The assistant would not upload Valve's model
files, whose copyright is Valve's, and offered a folder of the user's own instead. The owner: *"no one else is going to have the fucking old models so dont
fucking use them if i have them"*, *"i dont have them all anyway i dont think"*, *"thats another reason to have the backup, but i did kinda want the viewer
to have 100% visual parity for its time too"*. Asked on 2026-12-26 whether a setting that uses an old TF2 folder's models is wanted, off by default: *"yes off by
default"*.

**In force** (TF2 itself does neither: it draws the ERROR sign).
1. By default today's files: the model today's item list names for the same item, and where a weapon's animations are numbered otherwise, their numbers translated (B380).
   What a user sees without an old folder is what is tested and described, on the owner's machine too. *Built so far*: worn items (B1041), and the numbers of
   every demo but the hands of 2009 and 2010 (B380), and the weapons of 2007 to 2010 that are gone (`GameArchives.StandIns`).
2. A setting, off by default, that names an old TF2 folder. Its models are used where today's TF2 lacks the name, for a demo's own look in its time. *Built*:
   `cl_old_game_folder`, *File > Old TF2 folder for old demos* (`GameArchives.WithOldModels`; `docs/ABOVE-VALVE.md`). A model both have is still today's, so
   it is not yet the look of its time throughout. *Not built*: reading `.gcf` archives.

**Not the owner's decision, and not to be read as one**: the assistant will not upload Valve's model files, or build a download of them, since Valve has given no leave
to pass them on. The owner holds the other view: *"i told you archive was ok, and that the fact the whole archives are up means we should be good"*. So nothing is
hosted because nobody has done it, not because it was ruled out. To be looked at again with the list of what is still missing once 1 is built.

## D307 — the watcher's own sky, on every map (2026-12-26)

**The lead's direction, from what the people who make frag videos use** (Lawena swaps the sky's files): *"a choice in the View menu from the skies the install has, a ConVar of our own if none of Valve's is honest, saved, applied at
once if the engine's way allows, off by default (the map's own sky), above Valve and listed. The 3D skybox stays as it is … Movies must take it too."*

**In force.** `View > Sky`, and `cl_skybox <name>`; empty is the map's own. It goes ahead of `sv_skyname` where the engine reads that (B1066), so it is on the next frame. A name the install lacks is said once, and the demo's
own is drawn.

**Not `sv_skyname` itself.** The demo sets that one, so a watcher's value would last until the server's next word. It is also archived (`movevars_shared.cpp:105`), so every player's `config.cfg` holds the sky he saw last, and
reading it from there would change the sky for people who chose none.

**What it does not change.** The 3D skybox, the hills beyond the walls, is the map's. Its fog is the player's `m_skybox3d.fog` (`viewrender.cpp:1727-1879`) and not the sky's, and a sky is never fogged
(`sky_dx9.cpp:28`). So hills that fade into the map's own sky may stand out against another: *seen* on granary, whose farthest hills are a pale edge under `sky_night_01`. The light, and what metal and glass mirror from the map's
cubemaps, was made with the map's sky and stays. Water that draws its own reflection mirrors the sky that is up.

## D302 — the program's own window: dark with a switch, and photographed by a test (2026-12-26)

**The owner, 2026-12-26**, when the README's first pictures showed the window: on pictures of the whole program and not only of the
game, *"we probably need desktop SSs for that"*; *"actually make the SS's part of a test too, so we keep them updated"*, and of what
takes them, FlaUI rather than Appium: *"use flaui's its just better"*. On its looks: *"we can change font if it makes sense too, the
themeing was not set lol"*, *"a monospace font for ticks would make sense wouldnt it?"*, *"I like the dark mode too, let the user toggle
it though"*. And, the lead having said Dear ImGui would replace this window: *"imgui isnt a replacement its an option"*. The roadmap says
so since 2026-12-02 ("Two front ends"); D223's "one front end for every platform" is older and gives way to it.

**In force.** `View > Dark window` (`cl_dark_window`), dark unless chosen otherwise, which is the lead's reading of "I like"; it is seen from the
next start, since WinForms colors a control as it is made. `DocumentPictureUiTests` takes the pictures every UI run, and a release puts them in
`docs/images` with `TF2DEMOSALVAGE_UPDATE_PICTURES=1`. The owner sees a new picture before it goes up.

## D301 — every map version found is kept and hosted, whether or not a demo here needs it (2026-12-25)

**The owner, 2026-12-25**, when the lead was sorting a found archive of `cp_snakewater_final1` by which versions our own demos
recorded: *"we need them all, just because we dont have a demo on one, doesnt mean we dont need it"*. Shown the six files by name,
size and date: *"and yes to upload"*.

**In force.** Every version found is hosted (D299). The owner still approves each upload by name.

*The lead's reading, not the owner's words*: "them all" was said of this one archive and is taken for every map. The version TF2 ships today goes
up too, since Valve replaces a map without keeping the old one.

## D300 — the export feeds a video editor and is not one; its five steps (2026-12-24)

**The owner, 2026-12-24**, shown what makers of frag videos use now: *"I kinda would like this to be mostly all in one, but i mean
a tf2 only video editor would also be weird sooo its really something to make the video makers job easy to get into a true video
editor i think"*, and of Méliès, which finds the airshots and killstreaks in a demo: *"maybe something that also does this or
integrates this"*. The lead put the order below to them as a question; the answer: *"yes decision"*.

**In force, in this order:**
1. A clip exported: a file a video editor opens as it is, and TF2's own `startmovie` output, numbered pictures with a WAV
   (finding 122). **Both are written since 2026-12-25**: one uncompressed AVI is what the menu and `--movie` make, and `raw` asks for TF2's
   (the lead's choice, after a beta tester who makes frag videos asked for one file; the owner was not asked about the default).
2. The moments worth recording found: airshots, killstreaks, medic picks, whole lives, listed and clickable. **Built 2027-01-01**: `HighlightFinder`, in the walk that opens a demo, and a list under the playlist.
   What counts is the lead's and not the owner's: a quarter of a second off the ground, three kills ten seconds apart at most, a life of four, and a landing five seconds before. Headshots, backstabs and every plain death came with it.
3. A queue: many clips chosen, recorded unattended.
4. Layers in one pass: world, players, viewmodel, HUD and depth as matching files. **And the sound in tracks of its own**, all starting at the clip's first
   picture: the game's sounds, hitsounds, voice chat, the announcer, the map's ambience. The mixed sound stays in the AVI as it is. Added 2026-12-26, when the owner asked
   whether sound inside the AVI makes *"it harder to level sounds"*. It does not, since an editor splits the file into a picture track and a sound track; but one mixed track cannot be
   leveled by kind, in TF2's export either. The lead offered the tracks; the owner: *"yes"*. Above Valve: TF2 mixes one.
   **What an editor who uses SparklyFX asks for** (2026-12-26, in this project's Discord): surface normals, depth as colors, and the effects apart from the rest: particles, a sentry's
   bullets, ejected shells, tall grass (detail props), the trails of the demoman's charge and of the Bonk, the dispenser's screen. A list to build from, not yet an order from the owner. They also say that curing *"the
   player stutter"* would please most editors; which stutter is not known, and they have not been asked yet.
5. Motion blur and smooth cameras.

**What SparklyFX and ReShade do is built here, not hooked in** (2026-12-26). Asked whether such a program could be loaded into the viewer, the owner:
*"doing the features of sparkle and reshade in our own program would work better and faster im pretty sure though. hooking always slows a small bit"*.
SparklyFX carries no license, so its feature list is a checklist and its code is never copied. What is owed to somebody who loads ReShade anyway: *"we need
to just make sure it doesnt crash us"*.

**A small file for sharing, H.264 through Windows' Media Foundation, is left for later** as a second choice beside the AVI, never in its place. It needs no
package, only COM calls written by hand, some 300 to 400 lines (*estimated*), and the file would be about a fiftieth of the size (*estimated*). What it costs
an editor: the picture is lossy, color is kept at half size each way, and most pictures depend on others, so scrubbing is slower. Windows N lacks
the encoder, and an MP4 cut off half way normally does not open.

Opening the clip lists people already have (TF2's own bookmarks, Méliès's) is an extra to step 2, not a dependency: the owner
does not know Méliès beyond what was posted to them. Its code is MIT licensed, so what is learned from it is credited.

**Why this project suits it**, from the tools' own pages: SparklyFX is loaded into TF2 by a DLL injector, and a guide to it says
injection counts as a cheat to VAC and needs antivirus off, and that TF2's 64-bit update broke stock Lawena. This viewer runs no game,
so none of that applies, and it plays demos the game no longer can.

## D299 — an old map nobody else serves comes from two hosts: the owner's archive.org item, then a GitHub release asset (2026-12-24)

**The owner, 2026-12-24**, on old map versions no server has any more: *"if we can find them, we can package them"*. On fetching
them from the Internet Archive's copy of somebody else's server: *"and if the archive goes down? im not in control of them then"*.
Then, settling where: *"and yea our own archive to dl from and github release works"*.

**In force.** This carries out D162's fourth source, the files this project ships, for maps:
- Every file has both hosts, in this order: the owner's archive.org item, then an asset of this repository's `maps` release. A
  host that is down, or serves other bytes, falls through to the next.
- They are asked last, after the demo's own `sv_downloadurl` and the FastDL mirror. A file whose hash is not the one the demo
  recorded is refused.
- The list is one place, `ShippedMaps.Versions`: a name and a hash. Each file is `NAME.HASH.bsp.bz2` on both hosts.
- Uploading stays the owner's to approve, file by file (D162). It adds to D162, which named archive.org alone.
- The `maps` release is made with `--latest=false`, so the viewer's own release stays Latest, and never as a pre-release (D237).

**Reversal, the same day: a map download outlives the demo that started it.** The review of B894 asked that opening another
demo cancel the first one's download, and the lead's fix brief said so. The owner overruled it: *"do not cancel the dl keep it
going so the next time they try to play that demo its ready"*. So the download runs to its end, is checked and lands in the map
cache; a demo that wants it meanwhile joins it; only closing the viewer ends it. The demo left behind shows nothing.

**First file:** `cp_snakewater_final1`, revision 1394 (B894). The item name `tf2-demo-salvage-maps` and the release tag `maps`
are the assistant's choice, not the owner's; both are constants beside the list.

