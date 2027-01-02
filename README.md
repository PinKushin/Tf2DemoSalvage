# Tf2DemoSalvage

A standalone parser, text decompiler/compiler and 3D viewer for Team Fortress 2 `.dem` files — built to work on demos from any era of TF2's 18-year history, including ones Valve's own client updates have broken.

![The viewer's window: a rocket fight on cp_process through a soldier's eyes, with the playback bar below and the list of demos at the right](docs/images/viewer.jpg)

Independent project, not affiliated with Valve. Its goal is exact parity with the game, so it is
written from Valve's published Source SDK 2013, the game's own shipped data, and disassembly of the
shipped binaries — never leaked source — with the engine behavior it ports cited in the code. It is
not a clean-room implementation. Ships no Valve-authored game assets — maps and models are read from
your own TF2 install or a source you configure, not bundled (see `docs/DECISIONS.md` D9).

## Using it

For players. Developers: skip to *Status* below.

1. Download the release zip and unzip it anywhere. Nothing else to install (`RELEASE-NOTES.md` has
   the requirements and known gaps).
2. Run `viewer/tf2demoview.exe`.
3. **Open a demo:** File > Open demo (Ctrl+O). The dialog allows selecting several `.dem` files at
   once. A demo can also be passed on the command line; `tf2demoview --help` lists every option.

**Your TF2 install.** The viewer reads maps and game content from your own Team Fortress 2 install.
It finds Steam where Steam records itself — the registry value `SteamPath` under
`HKEY_CURRENT_USER\Software\Valve\Steam` (or the machine-wide `InstallPath`), falling back to
Program Files (x86)\Steam; a recorded folder with no `steamapps\libraryfolders.vdf` is skipped for
the next — then reads that library list and picks the library that lists TF2 (app 440). So Steam and
TF2 may each live on any drive. If it is not found, the viewer opens a folder picker at startup: choose
your `tf` folder (for example `E:\Games\Team Fortress 2\tf`). **File > TF2 folder...** changes it later.
The choice is saved as `cl_game_folder` in `%LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg`, and maps,
models, materials, sounds and configs all come from it. If you cancel the picker, the viewer asks no
more on later launches (`cl_game_folder_ask 0`) and still plays the demo, without the game's maps and
models; a map that is missing from your install, or that has changed since the demo was recorded, is
looked for online and downloaded into `%LOCALAPPDATA%\Tf2DemoSalvage\maps`.
No environment variable is needed. To try a folder for one run without saving it, start the viewer
with `+cl_game_folder <path>`; `TF2_FOLDER` exists as a script and CI override and beats both the
command-line value and the saved folder (`docs/DECISIONS.md` D210).

**Keys.** Bindings from your TF2 config (`config.cfg`, `autoexec.cfg`, or a mastercomfig-style
`.vpk`) are used as they are, and commands the viewer does not implement are ignored (D69).
Without a config, defaults are: Space switch camera mode, Mouse1/Mouse2 next/previous player,
O play/pause, Home normal speed, Tab scoreboard (held), W/A/S/D with `'` and `/` fly the free camera
(up and down), Shift slows it, Ctrl+E first person, Ctrl+B third person, Ctrl+G free camera, Ctrl+R reset camera, F5
screenshot, F8 frame rate, F11 full screen. The full table is `KeyBindings.Defaults` in
`managed/Tf2DemoSalvage.Presentation/ViewerAction.cs`.

**The good moments.** Under the list of demos stands a list of the open one's airshots, kill streaks, medic picks, headshots,
backstabs and big lives. Double-click one to go to just before it. See *Find the good moments* in `docs/USER-GUIDE.md`.

**A demo that TF2 will not play right.** A SourceTV demo that stutters, that two servers wrote into, or that broke in a pause is
mended as it opens, and File > Save mended copy writes the mended demo for other programs.

**A clip for a video editor.** View > Start or stop recording a movie writes one uncompressed AVI, every frame
and the sound. `ffmpeg` and Windows' own readers open it; no editor has been tried yet.
`tf2demoview <demo> --movie <name> <from tick> <to tick>` does the same without you watching. TF2's own
numbered pictures and WAV are there too. See *Export a clip for a video editor* in `docs/USER-GUIDE.md`.

**Assembly text.** File > Export assembly writes the open demo as text; File > Compile assembly
turns such a text file back into a `.dem`. The rebuilt demo is byte-identical to the original.

**Command line.** `cli/tf2demosalvage.exe`:

```
tf2demosalvage <demo> -t [-e] -o out.txt     readable trace (-e expands entities)
tf2demosalvage <demo> -a -o out.txt          assembly text
tf2demosalvage out.txt -c -o rebuilt.dem     compile assembly back to a demo
tf2demosalvage <demo> -m -o mended.dem       mended copy of a damaged demo
tf2demosalvage --help                        every option
```

A file that is not a demo prints one line, `error: <path>: <reason>`, and exits 1. In the viewer, `--shot` and
`--measure` exit 1 with the reason on standard error for such a file (`tf2demoview --help`).

**Reporting a bug.** The viewer writes one log per run to `%LOCALAPPDATA%\Tf2DemoSalvage` (named
`viewer-<date>-<time>-<process id>.log`; the newest 50 are kept). Send the newest log, the demo's
file name (and the demo itself if you can), and what you did and saw. The command-line tool writes
no log file; send its console output. Open an issue from the **Issues** tab (the forms ask for exactly
that); questions go in **Discussions** or the project's [Discord](https://discord.gg/8wbXjXrAHR), where each
release is also announced, and a security problem goes through **Security** > **Report a vulnerability**
(see `SECURITY.md`).

## Credits

This project stands on other people's work.

**Smooth playback of demos a player recorded**: [kindredtf](https://github.com/kindredtf) worked out why such a demo still stalls once its packets
are evenly spaced. Your position follows the last of your *commands* the server had run, and your aim the last of your inputs, so both have to
be laid out evenly by command number. The viewer does it that way since beta.81. Their
[tf2-pov-demo-fix](https://github.com/kindredtf/tf2-pov-demo-fix) repairs the demo file itself, for playing in TF2, and, with work by
[Thespikedballofdoom](https://github.com/Thespikedballofdoom), makes demos from 2007 to 2023 load in today's TF2, which this project does not do.
Go there for that.

**How demos and TF2 work**:
- Valve's [Source SDK 2013](https://github.com/ValveSoftware/source-sdk-2013), whose behavior this ports to C#, cited function by function in the code.
- For understanding the format, with no code taken from them: [demostf/parser](https://codeberg.org/demostf/parser), the parser behind [demos.tf](https://demos.tf) (Rust, MIT OR Apache-2.0).
- [UntitledParser](https://github.com/UncraftedName/UntitledParser), the Portal and Half-Life 2 speedrunners' parser (C#, MIT).
- [demboyz](https://git.botox.bz/CSSZombieEscape/demboyz)'s `DemFormat.md`, the demo container as of 2015.
- AlliedModders' [hl2sdk](https://github.com/alliedmodders/hl2sdk), which keeps the headers of each era.
- The [Valve Developer Community](https://developer.valvesoftware.com) and [Team Fortress](https://wiki.teamfortress.com) wikis.

**What it was tested with**: above all the demos of **Beater**, who makes frag videos, gave a whole collection of old, broken and laggy
LAN and league demos, and says what a movie maker needs. Beater's Discord has been a godsend too: many of the demos here are ones players
posted in its channel for submitting them, so thanks to everybody who did. And to the big **BenRoads**, who gave a bunch as well. Also demos
of **TheFragile**, **Seccedonien** and **Spiked**, found along the way, and many from [demos.tf](https://demos.tf); TF2 clients of 2007 to 2013 kept on
[archive.org](https://archive.org), with which the old specimens were recorded; maps kept by [Fakkelbrigade](http://fakkelbrigade.eu);
the HUDs [JumpHUD](https://github.com/itsmmarc/jumphud), [tf2-hud-speedometer](https://github.com/fishcrit/tf2-hud-speedometer)
and [tf2-hud-inputdisplay](https://github.com/fishcrit/tf2-hud-inputdisplay).

**What is in the program**: [Opus](https://opus-codec.org), [CELT](https://gitlab.xiph.org/xiph/celt), [Speex](https://www.speex.org) and SILK for the voices,
[OpenAL Soft](https://openal-soft.org) for sound, [NLayer](https://github.com/naudio/NLayer) for MP3, [Silk.NET](https://github.com/dotnet/Silk.NET)
for Direct3D and OpenAL, [SharpZipLib](https://github.com/icsharpcode/SharpZipLib) and the [LZMA SDK](https://www.7-zip.org/sdk.html) for packed
maps, and .NET. The licenses that ask for it are in the download's `licenses` folder.

**What it is built and checked with**: [NUnit](https://nunit.org), [Shouldly](https://github.com/shouldly/shouldly), [FlaUI](https://github.com/FlaUI/FlaUI),
[CsCheck](https://github.com/AnthonyLloyd/CsCheck), [SharpFuzz](https://github.com/Metalnem/sharpfuzz), [Stryker.NET](https://stryker-mutator.io),
[BenchmarkDotNet](https://benchmarkdotnet.org), [SonarAnalyzer](https://github.com/SonarSource/sonar-dotnet), and
[Ghidra](https://ghidra-sre.org) for what the SDK leaves out.

Something of yours missing or wrong here? Open an issue and it gets fixed.

## Status

**Phase 1 is substantially complete.** Every demo in the corpus decodes end to end across nine
network protocols — 11, 14, 15, 16, 18, 19, 21, 22 and 24, spanning October 2007 to 2013 and the modern game
(18, 19, 21 and 22 on local-corpus demos; committed specimens for them await short recordings on period clients) —
and every message body those demos contain is decoded rather than stepped over.

| Layer | State |
|---|---|
| Bit reader, varint decoding | Done. Unit tested, mutation tested, fuzzed. |
| Demo header, command stream | Done. Re-encodes byte-for-byte on every demo held here. |
| Net messages (layer 2) | Done for every type the corpus contains, across every protocol with a specimen. |
| Entity schema (layer 3) | Done. `dem_datatables` parses and flattens; entity deltas, instance baselines and cross-tick state all decode. |
| Sounds, temp entities, user messages | Done. These were the last bodies consumed without being read. |
| Text dump, Quake-style trace, JSON Lines, CLI | Done. |
| Text compile (assembly back to a `.dem`) | Done. Byte-identical round trip, in the CLI and the viewer's File menu. |
| 3D viewer | Beta. Known gaps: `RELEASE-NOTES.md`. |

### How much of the codec is actually deciphered

The honest measure is not "decodes without stopping" — a reader that steps over a body it does
not understand stays perfectly aligned and looks identical to one that reads it. So a corpus test
counts payload bits in two buckets: **modelled**, meaning every field became a value, and
**opaque**, meaning consumed at a known length and discarded.

```
tf2-2007-build3258-stv-cp_granary.dem     192 of  1,966,872 payload bits opaque (0.01%)
tf2-2009-build3862-pov-cp_badlands.dem    879 of    685,560 payload bits opaque (0.13%)
tf2-2013-build1729296-stv-cp_foundry.dem   88 of  2,264,584 payload bits opaque (0.00%)
z1800.dem                                 357 of 14,932,648 payload bits opaque (0.00%)
```

*Of these four, only `z1800.dem` is still in the repository. The other three were the owner's early recordings and left
the committed corpus on 2026-10-29, replaced by the scripted era specimens; their rows are kept as the figures measured
at the time, not re-measured, and no test prints them now.*

0.00–0.19% per demo. What remains is `svc_EntityMessage`, whose body is laid out by the receiving
entity's class and has no generic reading, and voice payloads, which are a codec. The test reports
and does not gate — a gate would be set to today's number and then defended.

### Whether the decode is lossless

A different question from the one above, and the sharper one. A field can be read and thrown away
without anything noticing: the reader stays aligned, the trace looks complete, the length check
passes. So the parser re-encodes what it decoded and compares against the demo's own bytes.

- **Every message**, on every demo held here, comes back bit for bit — 87,733 of them across five
  protocols. That is a gate, not a report.
- **Entity snapshots**, rebuilt from decoded property values rather than replayed, are exact on
  13,942 of 13,973. Every demo recorded before 2013 is at 100%; the 31 exceptions are modern and
  are documented in `docs/RISKS.md` B25 rather than smoothed over.
- **Sound bodies** are exact on all 11,989, which matters because `svc_Sounds` is the one decoder
  with no second implementation anywhere to check it against.

Building that found four things nothing else could: a temp entity count of zero meaning one
reliable effect, three messages discarding their bodies, `svc_VoiceInit` overwriting a quality with
a sample rate, and `svc_BspDecal` decoding a position and then dropping it.

The assembly text (`-a`) compiles back into a byte-identical `.dem` (`-c`), the Quake demo tools
standard; `RELEASE-NOTES.md` says what holds that.

### Corpus

**Want the demos? Take them from [archive.org](https://archive.org/details/tf2-demo-salvage-demos)**, all fifteen, free to
use in your own project (please link there, not here: GitHub's download limit for them is small). They are a matched
POV and SourceTV pair recorded on each of seven TF2 clients of their time, from the 2007 launch through 2008, 2009, 2010, 2011 and 2013
to a current one, and a SourceTV recording of a 2021 match.

The same files are committed here (Git LFS) for the tests. To clone without them: `GIT_LFS_SKIP_SMUDGE=1 git clone …`.
A larger local corpus is used for testing and deliberately not committed; `docs/DECISIONS.md` D31 has the split and the
reason.

Old demos turned out to be genuinely scarce, so the route that worked was acquiring old *clients*
and recording new demos on them, which gives dated specimens instead of undated ones.
`docs/TIMELINE.md` is the era table and `docs/RECORDING_CHECKLIST.md` is what to do while
recording, so two eras differ only by era.

### Testing

Zero build warnings. Test counts per assembly are in `docs/verification/README.md`.

Layered deliberately, because each layer answers a different question: unit tests (right answer on
input we thought of), CsCheck properties (right across the whole input space), Stryker mutation
testing (would the tests notice if the code were wrong), SharpFuzz (does it survive input nobody
would write), corpus tests (does it work on bytes TF2 actually produced), and cross-parser
differential tests (does an independent implementation agree — the only check that can catch a
self-consistent misunderstanding). See `docs/DECISIONS.md` D6, D8 and D12, and
`docs/DIFFERENTIAL.md`.

Three bugs found in one session were unreachable from every demo held here — a temp entity count
of zero, a class-id width, a string table width — because the corpus contains no input where the
right and wrong answers differ. A corpus is evidence about the demos in it, and silence from it is
not agreement.

```
tf2demosalvage <demo.dem>              # readable summary and command listing
tf2demosalvage <demo.dem> -s           # header, counts, players and events only
tf2demosalvage <demo.dem> -t           # decompile to text, message by message
tf2demosalvage <demo.dem> -t -e        # ... with entity snapshots expanded
tf2demosalvage <demo.dem> -j           # one JSON object per line
tf2demosalvage <demo.dem> -o out.txt   # write to a file
```

Entities are off by default because expanding them turns a 39 MB demo into gigabytes of text;
`--entity-limit <n>` is the practical way to look at them.

### Documentation map

- `ROADMAP.md` — the phased plan.
- `docs/DECISIONS.md` — every architectural choice and why, numbered.
- `docs/findings/README.md` — which document answers what; the reverse-engineering history.
- `docs/SPEC.md` — the format spec, with every claim tagged by how it is known (CONFIRMED
  against real bytes / DOCUMENTED / UNDOCUMENTED / OPEN).
- `docs/RISKS.md` — anticipated blockers, ordered by when they bite.
- `docs/FORMAT_NOTES.md` — findings per corpus demo, including corrections to earlier claims.
- `docs/TIMELINE.md` — the era axis: which protocol each build shipped, measured rather than
  assumed, and what changes at each boundary.
- `docs/RECORDING_CHECKLIST.md` — what to do while recording on a period client, so two eras
  differ only by era.
- `docs/FUZZING.md`, `docs/RENDERING_NOTES.md` — D8 and Phase 2/3 groundwork.
- `docs/DIFFERENTIAL.md` — comparing output against an independent parser, and how to set the
  optional oracle up.
- `docs/memory/` — the AI assistant's working memory, committed so it survives a machine
  wipe. Includes the findings that cost the most to establish, and the corrections to
  earlier wrong ones.
- `CLAUDE.md` — handoff brief.

### Prior art

Listed under [Credits](#credits). The parsers' licenses permit copying; this project's own rule against porting is an engineering
preference — the point is to understand the format — not a legal constraint.

## Why

TF2 demos are self-contained — the network entity schema (`SendTables`) that describes how to decode a demo's data is embedded in the file itself, so a demo doesn't actually need to match the *current* game client's schema to be readable. The client crashes on old demos because it validates against its own live schema; a standalone parser that only reads what the file provides sidesteps that entirely. See `ROADMAP.md` §1 for the full explanation, and `docs/FORMAT_NOTES.md` for a real example (`z1800.dem`, a modern demo that fails in the live client but is intact).

## Plan at a glance

1. **Parse** — decode any-era `.dem` into structured/readable output (the actual "restore lost demos" deliverable).
2. **2D viewer** — scrub a match on a top-down map.
3. **3D viewer** — starts at primitive geometry (spheres/capsules, same shapes TF2's hitboxes already use), fidelity work comes later and isn't scoped yet.

Pure C# (`managed/`) — decode engine, CLI, and both viewers all live there. `native/libtf2dem` is a placeholder only; native code is a last resort, revisited only if Phase 3 profiling proves C# genuinely isn't enough for something. Full reasoning in `docs/DECISIONS.md`.

## Repo layout

```
native/libtf2dem/     placeholder — not used unless Phase 3 proves it necessary
managed/               decode engine (Tf2DemoSalvage.Core), CLI, viewers — all C#
tools/corpus/          reference demos (Git LFS) + manifest
docs/                  decisions, spec, risks, format notes
tests/                 unit, corpus regression, and fuzz-property tests
```
