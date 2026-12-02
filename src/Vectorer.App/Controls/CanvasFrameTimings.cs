using System.Diagnostics;

namespace Vectorer.App.Controls;

/// <summary>Measures the elapsed time from a canvas input event through submission of the draw command.</summary>
internal sealed class CanvasFrameTimings
{
    internal enum Action { Zoom, Pan, Drag }

    private const int SampleCount = 60;
    private readonly Dictionary<Action, List<double>> _samples = [];
    private (Action Action, long Started)? _pending;

    public static CanvasFrameTimings? Create() =>
        Environment.GetEnvironmentVariable("VECTORER_CANVAS_PERF") == "1" ? new CanvasFrameTimings() : null;

    public void Input(Action action, long? started = null)
    {
        if (_pending?.Action != action) _pending = (action, started ?? Stopwatch.GetTimestamp());
    }

    public void FrameSubmitted()
    {
        if (_pending is not { } input) return;
        _pending = null;
        if (!_samples.TryGetValue(input.Action, out var times))
            _samples.Add(input.Action, times = new List<double>(SampleCount));
        times.Add(Stopwatch.GetElapsedTime(input.Started).TotalMilliseconds);
        if (times.Count < SampleCount) return;
        times.Sort();
        var line = $"[PERF] canvas {input.Action}: p50={times[29]:F2} ms, p95={times[56]:F2} ms, n={SampleCount}";
        Trace.WriteLine(line);
        Console.WriteLine(line);
        times.Clear();
    }
}
