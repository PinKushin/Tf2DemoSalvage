using System.Collections.Generic;

namespace Tf2DemoSalvage.Presentation;

/// <summary>One speaker's span in <see cref="VoicePresenter.Speaking"/>, as a playthrough from the start has it.</summary>
/// <param name="Entity">The speaker.</param>
/// <param name="StartTick">The first tick whose pass leaves it speaking.</param>
/// <param name="EndTick">The first tick whose pass does not.</param>
public sealed record VoiceSpeech(int Entity, int StartTick, int EndTick);

/// <summary>What <see cref="VoicePresenter.LaySpeakers"/> laid out.</summary>
/// <param name="Speech">Every span, in order of start.</param>
/// <param name="Refusal">Why the channels refused a packet, or null.</param>
public sealed record VoiceSpeakers(IReadOnlyList<VoiceSpeech> Speech, string? Refusal);
