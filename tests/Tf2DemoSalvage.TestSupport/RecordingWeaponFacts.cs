using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// Fixed facts that name one item model for every weapon — null for an install that cannot say — and record what they
/// were asked (B873).
/// </summary>
/// <param name="itemModel">The model every weapon question answers; null for none.</param>
/// <param name="facts">Each model's facts.</param>
internal sealed class RecordingWeaponFacts(string? itemModel, IReadOnlyDictionary<string, ModelFacts> facts) : IModelFacts
{
    /// <summary>Every question `GetWorldModel` was asked, in order.</summary>
    public List<WeaponModelQuestion> Questions { get; } = [];

    /// <summary>The item, weapon class and owner class of each question.</summary>
    public List<(int? Item, string? WeaponClass, int? PlayerClass)> Asked =>
        [.. Questions.Select(question => (question.Item, question.WeaponClass, question.OwnerClass))];

    /// <summary>Every model whose facts the build asked — once per `OnNewModel`.</summary>
    public List<string> FactsAsked { get; } = [];

    /// <summary>Every question `CreatedViewModel` was asked.</summary>
    public List<WeaponModelQuestion> ViewModelQuestions { get; } = [];

    /// <summary>An answer computed per question, in place of the one item model.</summary>
    public Func<WeaponModelQuestion, WeaponModelAnswer?>? Answer { get; init; }

    /// <summary>What a builder's creation names for its viewmodel; null for no override.</summary>
    public string? Built { get; init; }

    /// <summary>Each taunt item's prop, by item; none for the rest.</summary>
    public IReadOnlyDictionary<int, string> Props { get; init; } = new Dictionary<int, string>();

    /// <summary>The items whose attributes hook `set_weapon_mode` to the rainbow mode, 3.</summary>
    public IReadOnlySet<int> Rainbow { get; init; } = new HashSet<int>();

    /// <summary>The items whose attributes hook `vision_opt_in_flags` to Pyrovision, 1.</summary>
    public IReadOnlySet<int> Pyrovision { get; init; } = new HashSet<int>();

    /// <summary>The items whose attributes hook `minigun_no_spin_sounds` to 1.</summary>
    public IReadOnlySet<int> Silent { get; init; } = new HashSet<int>();

    /// <summary>The items whose attributes hook `mod_minigun_can_holster_while_spinning` to 1.</summary>
    public IReadOnlySet<int> HolstersSpinning { get; init; } = new HashSet<int>();

    /// <summary>The items whose attributes OR `vision_opt_in_flags` with 2, the Halloween bit alone.</summary>
    public IReadOnlySet<int> HalloweenBit { get; init; } = new HashSet<int>();

    /// <summary>The same facts, naming another item model.</summary>
    public RecordingWeaponFacts Naming(string? other) =>
        new(other, facts)
        {
            Answer = Answer, Built = Built, Props = Props, Rainbow = Rainbow, Pyrovision = Pyrovision, HalloweenBit = HalloweenBit,
            Holiday = Holiday,
        };

    /// <summary>The same facts, answering each question as <paramref name="answer"/> does.</summary>
    public RecordingWeaponFacts Answering(Func<WeaponModelQuestion, WeaponModelAnswer?> answer) =>
        new(itemModel, facts)
        {
            Answer = answer, Built = Built, Props = Props, Rainbow = Rainbow, Pyrovision = Pyrovision, HalloweenBit = HalloweenBit,
            Holiday = Holiday,
        };

    /// <summary>The same facts, a builder's creation naming <paramref name="viewModel"/>.</summary>
    public RecordingWeaponFacts Building(string? viewModel) =>
        new(itemModel, facts)
        {
            Answer = Answer, Built = viewModel, Props = Props, Rainbow = Rainbow, Pyrovision = Pyrovision, HalloweenBit = HalloweenBit,
            Holiday = Holiday,
        };

    public ModelFacts? FactsOf(string modelPath)
    {
        FactsAsked.Add(modelPath);
        return facts.GetValueOrDefault(modelPath);
    }

    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question)
    {
        Questions.Add(question);

        if (Answer is { } answer)
        {
            return answer(question);
        }

        return itemModel is null ? null : new WeaponModelAnswer(itemModel, FromScript: false);
    }

    public string? CreatedViewModel(WeaponModelQuestion question)
    {
        ViewModelQuestions.Add(question);
        return Built;
    }

    public string? TauntProp(int tauntItem, int playerClass) => Props.GetValueOrDefault(tauntItem);

    /// <summary>The items each `vision_opt_in_flags` hook was handed, in the order handed: the providers' order.</summary>
    public List<int?[]> VisionSources { get; } = [];

    /// <summary>The items whose attributes hook `provide_on_active` to 1.</summary>
    public IReadOnlySet<int> ProvidesOnActive { get; init; } = new HashSet<int>();

    /// <summary>What a hook by this name multiplies its value by, whoever provides it.</summary>
    public IReadOnlyDictionary<string, float> Multiplies { get; init; } = new Dictionary<string, float>();

    public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources)
    {
        if (Multiplies.TryGetValue(attributeClass, out float factor))
        {
            return value * factor;
        }

        if (attributeClass == "vision_opt_in_flags")
        {
            VisionSources.Add([.. sources.Skip(1).Select(source => source.Item)]);
        }

        if (attributeClass == "provide_on_active")
        {
            return sources.Any(source => source.Item is { } item && ProvidesOnActive.Contains(item)) ? 1f : value;
        }

        if (attributeClass == "vision_opt_in_flags" && sources.Any(source => source.Item is { } halloween && HalloweenBit.Contains(halloween)))
        {
            // `value_is_or`: the Halloween bit, beside Pyrovision when that is granted too.
            value = (int)value | 2 | (sources.Any(source => source.Item is { } pyro && Pyrovision.Contains(pyro)) ? 1 : 0);
            return value;
        }

        IReadOnlySet<int> granting = attributeClass switch
        {
            "set_weapon_mode" => Rainbow,
            "vision_opt_in_flags" => Pyrovision,
            "minigun_no_spin_sounds" => Silent,
            "mod_minigun_can_holster_while_spinning" => HolstersSpinning,
            _ => new HashSet<int>(),
        };

        if (!sources.Any(source => source.Item is { } item && granting.Contains(item)))
        {
            return value;
        }

        return attributeClass == "set_weapon_mode" ? 3f : 1f;
    }

    /// <summary>Whether `IsHolidayActive( kHoliday_HalloweenOrFullMoon )` answers true; false by default.</summary>
    public bool Holiday { get; init; }

    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) => Holiday;

    public int LoadoutSlot(int item, int playerClass) => 0;

    public string? EyeGlow(int effect, int count, int team) => null;

    /// <summary>The same facts, recording afresh: one copy per build, for a test that builds many times.</summary>
    public RecordingWeaponFacts Copy() =>
        new(itemModel, facts)
        {
            Answer = Answer, Built = Built, Props = Props, Rainbow = Rainbow, Pyrovision = Pyrovision, HalloweenBit = HalloweenBit,
            Holiday = Holiday, ProvidesOnActive = ProvidesOnActive,
        };
}
