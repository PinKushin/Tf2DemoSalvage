using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What a model is made of: its meshes, its body parts and its skin families.
/// </summary>
/// <remarks>
/// **Written to settle a question reading could not.** A spy's mask appeared in the viewer log as
/// <c>[4] part 1 alt 1 … mask_spy</c>, and "which alternative is the default" decides whether the
/// mask can be drawn at all — <c>StudioModelInfo.Shows</c> is
/// <c>mesh.BodyModel == ( body / place ) % count</c>, so a mesh at alternative 1 needs a body number
/// that selects it and never draws at <c>m_nBody = 0</c>.
///
/// <code>
///   model models/player/spy.mdl
///   model models/player/spy.mdl 9        # what skin family 9 paints each mesh with
/// </code>
///
/// The skin row is the interesting half for a disguise: `C_TFPlayer::GetSkin` adds
/// <c>4 + ( ( disguiseClass - TF_FIRST_NORMAL_CLASS ) * 2 )</c>, so a friendly spy disguised as a
/// soldier draws family 9 — and whether that family paints the mask mesh with a soldier mask is a
/// fact about the shipped model rather than about this project.
/// </remarks>
public sealed class ModelProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "model";

    /// <inheritdoc/>
    public string Summary => "a model's meshes, body parts and skin families: model <path> [skin]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            output.WriteLine("model <path> [skin] — for example: model models/player/spy.mdl 9");
            return;
        }

        string path = arguments[0];
        int skin = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 0;

        // **A file on disk is read as it is** (B380), so a period client's loose model can be set beside
        // the one TF2 ships today. The archive lookup below reads the install `ProbeInstall` finds, which
        // `TF2_FOLDER` names only when that folder EXISTS: one that does not falls through to Steam's library
        // (`SteamInstall.GameFolder`), so a run pointed at a missing folder still prints today's model — which
        // is how a "2008" table that was really today's got read as a refutation. So the folder read is printed.
        byte[]? bytes = File.Exists(path) ? File.ReadAllBytes(path) : null;

        if (bytes is null)
        {
            if (ProbeInstall.Folder(output) is null)
            {
                output.WriteLine("The game is not installed, so no model can be read.");
                return;
            }

            GameContent game = ProbeInstall.Game(output);

            if (game.Archives.Read(path) is not { } found)
            {
                output.WriteLine($"'{path}' is not in the game's content.");
                return;
            }

            bytes = found;
        }

        StudioModelInfo model = StudioModel.Read(bytes);
        short[] table = StudioSkins.Read(bytes);
        int references = StudioSkins.References(bytes);
        int families = StudioSkins.Families(bytes);

        output.WriteLine(
            $"{path}: {model.Meshes.Count.ToString(CultureInfo.InvariantCulture)} meshes, "
            + $"{model.BodyParts.Count.ToString(CultureInfo.InvariantCulture)} body parts, "
            + $"{families.ToString(CultureInfo.InvariantCulture)} skin families over "
            + $"{references.ToString(CultureInfo.InvariantCulture)} references");

        // **The bone NAMES, for the same reason the IK chains are here.** The engine looks bones up
        // by name at runtime — `m_iBarrelBone = LookupBone("barrel")`
        // (`tf_weapon_minigun.cpp:1048`) is one of several — so "does this model have that bone" is
        // a question about a model chosen by name, which no demo-driven census can answer. The
        // `bone-flags` one reports the 14 skinned models at a tick, and a weapon is not among them.
        IReadOnlyList<StudioBone> bones = StudioBones.Read(bytes);

        output.WriteLine(
            $"    bones {bones.Count.ToString(CultureInfo.InvariantCulture)}: "
            + string.Join(", ", bones.Take(24).Select(bone => bone.Name))
            + (bones.Count > 24 ? ", …" : string.Empty));

        // By name, as `LookupAttachment( "muzzle" )` asks: one a model lacks gives an effect the entity's own origin (B1032).
        output.WriteLine("    attachments: " + string.Join(", ", StudioAttachment.Read(bytes).Select(static one => one.Name)));

        // **Which bones are NOT aligned to identity in the bind pose** (B349). Valve's barrel
        // override replaces a bone's whole local rotation with a pure Z one, guarded by a comment
        // saying "Weapon happens to be aligned to (0,0,0)" — so whether that holds for a given
        // model decides whether a flat assign and a read-modify-write are the same thing. It is a
        // fact about the FILE, which is why it belongs to a probe that takes a model by name.
        List<string> turned = [];

        for (int bone = 0; bone < bones.Count; bone++)
        {
            (float X, float Y, float Z, float W) rest = bones[bone].Rotation;

            if (MathF.Abs(rest.X) > 1e-4f || MathF.Abs(rest.Y) > 1e-4f ||
                MathF.Abs(rest.Z) > 1e-4f || MathF.Abs(MathF.Abs(rest.W) - 1f) > 1e-4f)
            {
                turned.Add(
                    $"{bones[bone].Name} ({rest.X:0.###} {rest.Y:0.###} {rest.Z:0.###} {rest.W:0.###})");
            }
        }

        // **Which bones each animation actually MOVES, and whether it moves them off the Z axis**
        // (B349). The barrel overrides replace a bone's whole local rotation on the world path and
        // only its Z on the viewmodel path, so the two agree exactly while the animation leaves X
        // and Y alone. That is a question about the model's own tracks, not about any demo.
        for (int animation = 0; animation < StudioAnimation.Count(bytes); animation++)
        {
            // **Two frames, because one is a claim about a frame and not about the TRACKS.** A
            // bone the animation never lists cannot appear at any frame, so the counts agreeing is
            // the control that says this is a property of the animation rather than of frame zero.
            IReadOnlyList<StudioBonePose> posed =
                StudioAnimation.Pose(bytes, bones, animation, 0);

            IReadOnlyList<StudioBonePose> later =
                StudioAnimation.Pose(bytes, bones, animation, 3);

            List<string> offAxis = [];

            foreach (StudioBonePose moved in posed)
            {
                (float X, float Y, float Z, float W) turn = moved.Rotation;

                if (MathF.Abs(turn.X) > 1e-4f || MathF.Abs(turn.Y) > 1e-4f)
                {
                    offAxis.Add(bones[moved.Bone].Name);
                }
            }

            string axis = offAxis.Count == 0
                ? "none off the Z axis"
                : $"OFF-AXIS: {string.Join(", ", offAxis.Take(6))}";

            output.WriteLine(
                $"    anim {animation.ToString(CultureInfo.InvariantCulture)} moves "
                + $"{posed.Count.ToString(CultureInfo.InvariantCulture)} bones at frame 0 and "
                + $"{later.Count.ToString(CultureInfo.InvariantCulture)} at frame 3, {axis}");
        }

        string more = turned.Count > 6 ? ", …" : string.Empty;

        output.WriteLine(
            turned.Count == 0
                ? "    bind rotations: every bone is at identity"
                : $"    bind rotations NOT identity, {turned.Count} of {bones.Count}: "
                    + string.Join(", ", turned.Take(6)) + more);

        // **IK chains, so the question can be asked of a model chosen by NAME.** The `bone-flags`
        // census walks a demo's networked props, which are weapons, cosmetics and buildings — a
        // player's body is not among them, and feet are exactly where IK lives. A zero from that
        // census is a fact about its denominator until a player model has been asked directly.
        IReadOnlyList<StudioIkChain> chains = StudioIkChains.Read(bytes);

        output.WriteLine(
            $"    ik chains {chains.Count.ToString(CultureInfo.InvariantCulture)}"
            + (chains.Count == 0
                ? string.Empty
                : ": " + string.Join(
                    ", ",
                    chains.Select(chain =>
                        $"{chain.Name} ({chain.Links.Count.ToString(CultureInfo.InvariantCulture)} links)"))));

        // **A chain and a RULE are different claims** (B296). The chain says a limb can be solved;
        // a rule inside an animation is what asks for it at a cycle, and the solver is only ever
        // reached through one. A model can declare four chains and no animation ask for any.
        int animations = StudioAnimation.Count(bytes);
        int asking = 0;
        int rules = 0;

        for (int animation = 0; animation < animations; animation++)
        {
            int count = StudioAnimation.IkRules(bytes, animation);

            if (count <= 0)
            {
                continue;
            }

            asking++;
            rules += count;
        }

        output.WriteLine(
            $"    ik rules: {asking.ToString(CultureInfo.InvariantCulture)} of "
            + $"{animations.ToString(CultureInfo.InvariantCulture)} animations ask, "
            + $"{rules.ToString(CultureInfo.InvariantCulture)} rules total");

        // **The TYPE distribution, which decides how much of the solver ever runs.** A rule is not
        // automatically work: IK_RELEASE tells a chain to let go and solves nothing, so a model
        // whose rules are all releases asks for no solving at all. Counting rules without counting
        // types would have made "705 animations ask" mean more than it does.
        Dictionary<int, int> byType = [];
        int withError = 0;

        for (int animation = 0; animation < animations; animation++)
        {
            foreach (StudioIkRule rule in StudioIkRules.Read(bytes, animation))
            {
                byType[rule.Type] = byType.GetValueOrDefault(rule.Type) + 1;

                if (rule.HasError)
                {
                    withError++;
                }
            }
        }

        string[] kinds = ["none", "SELF", "WORLD", "GROUND", "RELEASE", "ATTACHMENT", "UNLATCH"];

        foreach ((int type, int count) in byType.OrderBy(entry => entry.Key))
        {
            string kind = type >= 0 && type < kinds.Length
                ? kinds[type]
                : $"unknown {type.ToString(CultureInfo.InvariantCulture)}";

            output.WriteLine(
                $"      type {kind,-12} {count.ToString(CultureInfo.InvariantCulture),6}");
        }

        output.WriteLine(
            $"      with error tracks: {withError.ToString(CultureInfo.InvariantCulture)} of "
            + $"{rules.ToString(CultureInfo.InvariantCulture)}");

        // **The rules themselves, for the first few.** A 152-byte stride or a field order that is
        // wrong reads as plausible numbers rather than as an error: an envelope of 0/0.3/0.7/1 with
        // a chain in 0..3 and a type in 1..6 is what an authored rule looks like, and a chain of
        // 1.4e9 is a misread. The same check that verified the jiggle reader.
        int shown = 0;

        for (int animation = 0; animation < animations && shown < 6; animation++)
        {
            IReadOnlyList<StudioIkRule> declared = StudioIkRules.Read(bytes, animation);

            for (int index = 0; index < declared.Count && shown < 6; index++)
            {
                StudioIkRule rule = declared[index];

                // **The ones that DO something.** Ninety per cent of TF2's rules are releases with
                // no error track, so an unfiltered listing shows six releases and says nothing
                // about whether the track decode works.
                if (!rule.HasError)
                {
                    continue;
                }

                shown++;

                // **The animation's NAME, because "zero SELF rules are playing" needs to be told
                // apart from "the sequence resolved to the wrong animation".** If the rules that do
                // work sit on poses nobody plays, zero is honest; if they sit on `a_runN`, it is a
                // resolution fault. The name is the only thing that distinguishes them.
                string named = StudioAnimation.Name(bytes, animation);

                output.WriteLine(
                    $"      rule '{named}' anim {animation.ToString(CultureInfo.InvariantCulture)} "
                    + $"type {rule.Type.ToString(CultureInfo.InvariantCulture)} "
                    + $"chain {rule.Chain.ToString(CultureInfo.InvariantCulture)} "
                    + $"bone {rule.Bone.ToString(CultureInfo.InvariantCulture)} "
                    + $"slot {rule.Slot.ToString(CultureInfo.InvariantCulture)} "
                    + $"window {rule.Start:0.###}/{rule.Peak:0.###}/{rule.Tail:0.###}/{rule.End:0.###} "
                    + $"iStart {rule.FirstFrame.ToString(CultureInfo.InvariantCulture)} "
                    + $"error {(rule.HasError ? "yes" : "NONE")}");

                // **The decoded error itself, because a wrong track offset reads as numbers.** An
                // IK correction is a small nudge — a hand a few units from where the animation put
                // it — so single digits are what a correct read looks like and thousands are not.
                if (rule.CompressedError != 0 &&
                    StudioIkRules.Error(
                        bytes,
                        animation,
                        index,
                        rule.FirstFrame,
                        0f,
                        out (float X, float Y, float Z) at,
                        out (float X, float Y, float Z, float W) turn))
                {
                    output.WriteLine(
                        $"        error pos ({at.X:0.###}, {at.Y:0.###}, {at.Z:0.###}) "
                        + $"q ({turn.X:0.###}, {turn.Y:0.###}, {turn.Z:0.###}, {turn.W:0.###})");
                }
            }
        }

        // **The models this one includes**, because a sequence list read from the root alone is
        // only half the answer for anything that animates — and "the root has no events" reads
        // identically to "this model has no events" until the include list is on screen (B275).
        foreach (string included in StudioModelGroups.Read(bytes))
        {
            output.WriteLine($"INCLUDE '{included}'");
        }

        // **The pose parameters, with their RANGE**, because the range decides what a missing value
        // looks like. The wire sends `m_flPoseParameter` normalised 0..1
        // (`baseanimating.cpp:243`); this project fills an uncomputed one with a raw zero and
        // normalises afterwards, so a symmetric range like a sentry's −180..180 `aim_yaw` puts it
        // dead centre — plausible, and never what the entity was actually doing.
        foreach ((StudioPoseParameter parameter, int at) in StudioSequences.PoseParameters(bytes)
            .Select((parameter, at) => (parameter, at)))
        {
            output.WriteLine(
                $"POSE {at.ToString(CultureInfo.InvariantCulture),2} "
                + $"'{parameter.Name}' {parameter.Start:0.##} to {parameter.End:0.##}"
                + (parameter.Loop != 0f ? $" loops at {parameter.Loop:0.##}" : string.Empty));
        }

        // **The bone controllers, for the same reason as the pose parameters above**: the wire
        // sends `m_flEncodedController` as a fraction over 0..1 and the model says what the
        // fraction spans, so neither half means anything alone (`CalcBoneAdj`). Printed because the
        // claim "TF2 models declare none" was measured on three PLAYER models, and a player is not
        // the denominator that decides whether the mechanism matters.
        foreach ((StudioBoneController controller, int at) in StudioBoneControllers.Read(bytes)
            .Select((controller, at) => (controller, at)))
        {
            output.WriteLine(
                $"CTRL {at.ToString(CultureInfo.InvariantCulture),2} "
                + $"bone {controller.Bone.ToString(CultureInfo.InvariantCulture)} "
                + $"type 0x{controller.Type:X} "
                + $"{controller.Start:0.##} to {controller.End:0.##}");
        }

        // **Sequences with their LOOP flag**, because that flag decides what a finished animation
        // holds. `ClampCycle` (`c_baseanimating.cpp:1431`) wraps a looping sequence and clamps a
        // one-shot to 0.999, so a `close` marked looping never stops closing — it reopens.
        foreach ((StudioSequence sequence, int at) in StudioSequences.Read(bytes)
            .Select((sequence, at) => (sequence, at)))
        {
            output.WriteLine(
                $"SEQ {at.ToString(CultureInfo.InvariantCulture),3} "
                + $"'{sequence.Label}' "
                + $"{(sequence.Loops ? "LOOPS" : "one-shot")} "
                + $"flags 0x{sequence.Flags:X}"
                + (sequence.Activity.Length > 0 ? $" act {sequence.Activity}" : string.Empty)
                + (sequence.FiredEvents.Count > 0
                    ? $" events {sequence.FiredEvents.Count}"
                    : string.Empty));

            // **The events, and WHICH SIDE fires each**, because the filter is the whole question:
            // `DoAnimationEvents` skips anything that is not the client's, so a sequence full of
            // server events gives a demo viewer nothing to do. Printed with the cycle so the
            // firing arithmetic can be checked against a real model rather than a synthetic one.
            foreach (StudioEvent fired in sequence.FiredEvents)
            {
                output.WriteLine(
                    $"      event {fired.Id,5} at cycle {fired.Cycle:0.###} "
                    + $"type 0x{fired.Type:X} "
                    + $"{(fired.FiresOnTheClient() ? "CLIENT" : "server")}"
                    + (fired.Options.Length > 0 ? $" '{fired.Options}'" : string.Empty));
            }
        }

        for (int part = 0; part < model.BodyParts.Count; part++)
        {
            (int place, int count) = model.BodyParts[part];

            output.WriteLine(
                $"PART {part.ToString(CultureInfo.InvariantCulture)} "
                + $"'{(part < model.BodyPartNames.Count ? model.BodyPartNames[part] : "?")}': "
                + $"place {place.ToString(CultureInfo.InvariantCulture)}, "
                + $"{count.ToString(CultureInfo.InvariantCulture)} alternatives");
        }

        foreach (StudioMesh mesh in model.Meshes)
        {
            // **Both the family asked for and family zero**, because the interesting answer is
            // whether they differ: a mesh painted identically in every family is not what a skin
            // is for, and a mesh that changes is how a mask or a team colour is done.
            output.WriteLine(
                $"MESH part {mesh.BodyPart.ToString(CultureInfo.InvariantCulture)} "
                + $"alt {mesh.BodyModel.ToString(CultureInfo.InvariantCulture)} "
                + $"skinref {mesh.MaterialIndex.ToString(CultureInfo.InvariantCulture)} "
                + $"-> skin0 '{Material(model, table, references, families, mesh.MaterialIndex, 0)}' "
                + $"skin{skin.ToString(CultureInfo.InvariantCulture)} "
                + $"'{Material(model, table, references, families, mesh.MaterialIndex, skin)}' "
                + $"shownAtBody0 {model.Shows(mesh, 0)}");
        }
    }

    /// <summary>Which material a family paints one skinref with.</summary>
    private static string Material(
        StudioModelInfo model,
        short[] table,
        int references,
        int families,
        int skinref,
        int skin)
    {
        if (references <= 0 || families <= 0 || skinref < 0 || skinref >= references)
        {
            return "?";
        }

        // `g_skinref[skin][skinref]`, a row-major table of shorts — the same arithmetic
        // `StudioSkins.TextureFor` does, spelled out here so the probe reports the raw answer
        // rather than a helper's interpretation of it.
        int row = skin >= 0 && skin < families ? skin : 0;
        int at = (row * references) + skinref;

        if (at < 0 || at >= table.Length)
        {
            return "?";
        }

        int texture = table[at];

        return texture >= 0 && texture < model.Materials.Count
            ? model.Materials[texture]
            : $"#{texture.ToString(CultureInfo.InvariantCulture)}";
    }
}
