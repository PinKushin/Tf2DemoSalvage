using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a model's studio header says that `C_BaseAnimating::OnNewModel` and the interpolator read (B870).</summary>
/// <param name="PoseParameterLoops">
/// One entry per pose parameter the model declares, in its order, true where `Pose.loop != 0.0f`. Its COUNT is a fact of
/// its own: `m_iv_flPoseParameter.SetMaxCount( hdr->GetNumPoseParameters() )` (`c_baseanimating.cpp:1124`).
/// </param>
/// <param name="StaticProp">Whether the header carries `STUDIOHDR_FLAGS_STATIC_PROP` (`c_baseanimating.cpp:4745`).</param>
/// <param name="SequenceLoops">
/// Whether a sequence loops as the model plays it — `IsSequenceLooping` (`c_baseanimating.cpp:4471-4472`); null when the
/// model cannot say, which is the engine's no-model answer, nothing loops.
/// </param>
public sealed record ModelFacts(IReadOnlyList<bool> PoseParameterLoops, bool StaticProp, Func<int, bool>? SequenceLoops)
{
    /// <summary>The root model's bone controllers in declaration order (B876): `hdr->pBonecontroller( i )`.</summary>
    /// <remarks>
    /// Their COUNT sizes `m_iv_flEncodedController`, at most `MAXSTUDIOBONECTRLS` (`c_baseanimating.cpp:1140-1142`); each
    /// one's type decides whether element i loops (`:1146-1147`), and `SetBoneController( i, 0.0 )` reads the one whose input
    /// is i (`:1148`, `Studio_SetController`, `bone_setup.cpp:4994-5044`). `CStudioHdr::numbonecontrollers` reads the root
    /// header alone, so an `$includemodel`'s controllers are not among them.
    /// </remarks>
    public IReadOnlyList<ModelBoneController> BoneControllers { get; init; } = [];

    /// <summary>
    /// `IsSequenceLooping( hdr, sequence )` as written (`game/shared/animation.cpp:572-580`): false for a sequence the model
    /// does not have — unlike <see cref="SequenceLoops"/>, which answers for the sequence the model PLAYS. Read by the
    /// layers' guard (`c_baseanimatingoverlay.cpp:258`, `:277`); null is the engine's no-model answer, nothing loops (B876).
    /// </summary>
    public Func<int, bool>? SequenceLooping { get; init; }

    /// <summary>
    /// `GetSequenceCycleRate( hdr, sequence )` with the pose parameters given (`c_baseanimating.cpp:5258-5267`): the
    /// reciprocal of `Studio_Duration`, which `Studio_CPS` blends by the pose parameters (`bone_setup.cpp:5532-5564`), so it
    /// depends on the pose drawn that frame (B876 session 5e). Arguments: the sequence as the entity holds it, and its
    /// normalised pose parameters. Null when the model cannot say.
    /// </summary>
    public Func<int, IReadOnlyList<float>, float>? SequenceCycleRate { get; init; }
}

/// <summary>One bone controller of a model, as `OnNewModel` and `Studio_SetController` read it (B876).</summary>
/// <param name="Type">`mstudiobonecontroller_t::type`: the axis, and whether it is a rotation.</param>
/// <param name="Start">The value an encoded 0 means.</param>
/// <param name="End">The value an encoded 1 means.</param>
/// <param name="InputField">Which element of `m_flEncodedController` drives it.</param>
public readonly record struct ModelBoneController(int Type, float Start, float End, int InputField)
{
    /// <summary>`STUDIO_XR | STUDIO_YR | STUDIO_ZR` (`studio.h`): the rotation types, which wrap.</summary>
    public const int Rotations = 0x0008 | 0x0010 | 0x0020;

    /// <summary>Whether it rotates: `type &amp; (STUDIO_XR | STUDIO_YR | STUDIO_ZR)` (`c_baseanimating.cpp:1146`).</summary>
    public bool Rotates => (Type & Rotations) != 0;

    /// <summary>
    /// `Studio_SetController( hdr, input, 0.0, ctlValue )`'s encoding of zero (`bone_setup.cpp:4994-5044`): what
    /// `SetBoneController( input, 0.0 )` writes into `m_flEncodedController[input]` (`c_baseanimating.cpp:5971-5982`).
    /// </summary>
    /// <param name="controllers">The model's controllers, in declaration order.</param>
    /// <param name="input">The element.</param>
    /// <returns>The encoded value: 0 when no controller reads that input (`FindController`, `:4975-4985`, `:5000-5004`).</returns>
    public static float EncodedZero(IReadOnlyList<ModelBoneController> controllers, int input)
    {
        ArgumentNullException.ThrowIfNull(controllers);

        foreach (ModelBoneController controller in controllers)
        {
            // `FindController`: the first controller whose input matches.
            if (controller.InputField == input)
            {
                return controller.EncodeZero();
            }
        }

        return 0f;
    }

    /// <summary>`Studio_SetController( hdr, input, 0.0, ctlValue )`'s encoding, transcribed (`bone_setup.cpp:5006-5032`).</summary>
    /// <remarks>
    /// **Zero is the only value `OnNewModel` passes**, so only the arms zero can reach are written (B876 review 1): the
    /// "ugly hack" inversion for `end &lt; start` makes it −0, which every comparison and the encoding read as 0; a wrapping
    /// controller (`start + 359.0 &lt; end`) moves only a value above 360 or below 0, which zero is not. A non-wrapping one
    /// moves zero by 360 when its range's middle is past ±180. The comparisons promote to double where the engine writes
    /// `359.0`, `2.0` and `360.0`, and every assignment narrows back.
    /// </remarks>
    private float EncodeZero()
    {
        float angle = 0f;

        // "does the controller not wrap?"
        if (Rotates && Start + 359.0 >= End)
        {
            if (angle > ((Start + End) / 2.0) + 180)
            {
                angle -= 360f;
            }

            if (angle < ((Start + End) / 2.0) - 180)
            {
                angle += 360f;
            }
        }

        float encoded = (angle - Start) / (End - Start);

        if (encoded < 0f)
        {
            encoded = 0f;
        }

        if (encoded > 1f)
        {
            encoded = 1f;
        }

        return encoded;
    }
}

/// <summary>Answers <see cref="ModelFacts"/> for a model path, which only the game's own files can (B870).</summary>
/// <remarks>
/// **Handed to the build because the engine reads these when the recording SETS the model** — `OnNewModel` runs inside the
/// update that changed it (`c_baseentity.cpp:2609`, `:1782-1791`) — and Core cannot open a model. The install implements
/// it, as it does <see cref="IClassAnimationScripts"/>.
/// </remarks>
public interface IModelFacts
{
    /// <summary>The model's facts, or null when the install has none for it — the file is absent, unreadable or not a
    /// studio model. The build tells the two kinds of null apart by path (B870): a brush model or a sprite has no studio
    /// header, which is the engine's early return before `SetMaxCount` (`c_baseanimating.cpp:1042-1043`); a `.mdl` without
    /// facts is unknown (B873).</summary>
    /// <param name="modelPath">The model, as the precache table names it.</param>
    /// <returns>The facts, or null.</returns>
    public ModelFacts? FactsOf(string modelPath);
}
