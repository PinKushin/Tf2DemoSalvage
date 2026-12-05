using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// The bloom hold the device is handed each frame (D279, above Valve; B915): none while the viewer plays; while it is paused,
/// held where pausing left it, or — on a tick the viewer did not play to, a paused seek's or a load's — landed on the amount
/// a playthrough has there (D270, <see cref="BloomAmount.Walked"/>).
/// </summary>
internal sealed class PausedBloom
{
    private DemoTimeline? _timeline;
    private int? _tick;
    private bool _wasPaused;
    private int _jumps;
    private int _landings;
    private float _amount;

    /// <summary>This frame's hold.</summary>
    /// <param name="viewerPaused">Whether the viewer is paused.</param>
    /// <param name="tick">The tick drawn.</param>
    /// <param name="timeline">The demo, or null.</param>
    /// <param name="jumps">The transport's count of jumps (<c>PlaybackPresenter.Jumps</c>): a seek, a scrub or a load.</param>
    /// <returns>The hold.</returns>
    /// <remarks>
    /// **A landing is a paused tick the viewer did not play to**: a new demo paused, a jump since the last frame (one with
    /// `demo_gototick`'s pause, or a pause and a scrub before a frame: review 2, Sonnet and Fable), or a tick that moved
    /// while the frame before was paused too. A pause that stops on a new tick the frame before played to — one set inside
    /// the advance, or the demo's end — holds the amount playing left (review, Fable): the walk would replace it.
    /// </remarks>
    public BloomHold Next(bool viewerPaused, int tick, DemoTimeline? timeline, int jumps)
    {
        bool newDemo = !ReferenceEquals(timeline, _timeline);
        bool jumped = jumps != _jumps;

        _jumps = jumps;

        if (viewerPaused && timeline is { } demo && (newDemo || jumped || (_wasPaused && _tick != tick)))
        {
            _landings++;
            _amount = BloomAmount.Walked(demo.Tonemap.At, demo.FirstTick, tick);
        }

        _timeline = timeline;
        _tick = tick;
        _wasPaused = viewerPaused;

        return new BloomHold(viewerPaused, _landings, _amount);
    }
}
