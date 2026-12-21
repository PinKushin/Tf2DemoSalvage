namespace Tf2DemoSalvage.Presentation;

/// <summary>One speaker's span in <see cref="VoicePresenter.Speaking"/>, as a playthrough from the start has it.</summary>
/// <param name="Entity">The speaker.</param>
/// <param name="StartTick">The first tick whose pass leaves it speaking.</param>
/// <param name="EndTick">The first tick whose pass does not, or <see cref="Open"/> while it goes on.</param>
/// <param name="Speaker">The speaker's name as its packets carry it, which `cl_voice_filter` asks of; null for a slot holding nobody.</param>
public sealed record VoiceSpeech(int Entity, int StartTick, int EndTick, string? Speaker = null)
{
    /// <summary>The end of a span that goes on.</summary>
    public const int Open = int.MaxValue;
}