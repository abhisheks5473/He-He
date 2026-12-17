namespace Saraj.Core.Actions;

/// <summary>How quickly Saraj moves the pointer and types. Only the input speed changes, not the model.</summary>
public enum ActionSpeed
{
    Deliberate,
    Balanced,
    Fast,
}

/// <summary>How the live model gives screen positions.</summary>
public enum CoordinateSpace
{
    /// <summary>A 0–1000 grid over the frame, the convention Gemini models use for positions in images.</summary>
    Grid1000,

    /// <summary>Pixels in the frame the model was sent.</summary>
    FramePixels,
}

/// <summary>Action settings saved in settings.json under "actions".</summary>
public sealed class ActionSettings
{
    /// <summary>
    /// Whether the model may act on the PC. Off until you turn it on in Settings → Actions.
    /// </summary>
    public bool Enabled { get; set; }

    public ActionSpeed Speed { get; set; } = ActionSpeed.Balanced;

    /// <summary>After acting in another app, give the keyboard back to Saraj's panel if you were typing there.</summary>
    public bool KeepFocus { get; set; }

    /// <summary>A command that hands a task to a coding agent, with {task} where the task goes; empty for none.</summary>
    public string? HandOffCommand { get; set; }

    /// <summary>Resume by itself after you've left the mouse and keyboard alone for a few seconds. Off: wait for Continue.</summary>
    public bool AutoResume { get; set; }

    /// <summary>Tier 2: before a review card shows, a small model checks the action against what you asked (needs an Anthropic key).</summary>
    public bool SecondCheck { get; set; }

    /// <summary>The model for the second check.</summary>
    public string SecondCheckModel { get; set; } = DefaultSecondCheckModel;

    public const string DefaultSecondCheckModel = "claude-haiku-5-5";

    /// <summary>The live provider's coordinate convention (the turn-based provider always uses screenshot pixels).</summary>
    public CoordinateSpace LiveCoordinates { get; set; } = CoordinateSpace.Grid1000;

    /// <summary>A copy to change and save, so the saved settings are replaced as a whole.</summary>
    public ActionSettings Copy() => (ActionSettings)MemberwiseClone();

    public ActionSettings Normalize()
    {
        if (!Enum.IsDefined(Speed))
        {
            Speed = ActionSpeed.Balanced;
        }

        HandOffCommand = string.IsNullOrWhiteSpace(HandOffCommand) ? null : HandOffCommand.Trim();
        SecondCheckModel = string.IsNullOrWhiteSpace(SecondCheckModel) ? DefaultSecondCheckModel : SecondCheckModel.Trim();
        if (!Enum.IsDefined(LiveCoordinates))
        {
            LiveCoordinates = CoordinateSpace.Grid1000;
        }

        return this;
    }
}

/// <summary>
/// Timings for one speed setting. Pointer moves are animated along an eased path so you can follow them;
/// typing is paced so apps that read keys slowly keep up.
/// </summary>
/// <param name="PointerTravel">Time for one pointer move.</param>
/// <param name="PointerSteps">Points along the way (0 jumps straight there).</param>
/// <param name="KeyInterval">Gap between typed characters and between repeated keys.</param>
/// <param name="ClickHold">How long a button stays down.</param>
/// <param name="DoubleClickGap">Gap between the clicks of a double or triple click (well inside Windows' limit).</param>
/// <param name="ScrollGap">Gap between wheel clicks.</param>
/// <param name="Settle">Pause after each action so the app can catch up before the next one.</param>
public sealed record SpeedProfile(
    TimeSpan PointerTravel,
    int PointerSteps,
    TimeSpan KeyInterval,
    TimeSpan ClickHold,
    TimeSpan DoubleClickGap,
    TimeSpan ScrollGap,
    TimeSpan Settle)
{
    public static SpeedProfile Deliberate { get; } = new(
        TimeSpan.FromMilliseconds(600), 30, TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(60),
        TimeSpan.FromMilliseconds(90), TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(400));

    public static SpeedProfile Balanced { get; } = new(
        TimeSpan.FromMilliseconds(250), 15, TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(40),
        TimeSpan.FromMilliseconds(70), TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(200));

    public static SpeedProfile Fast { get; } = new(
        TimeSpan.FromMilliseconds(60), 4, TimeSpan.FromMilliseconds(6), TimeSpan.FromMilliseconds(20),
        TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(15), TimeSpan.FromMilliseconds(80));

    public static SpeedProfile For(ActionSpeed speed) => speed switch
    {
        ActionSpeed.Deliberate => Deliberate,
        ActionSpeed.Fast => Fast,
        _ => Balanced,
    };
}

/// <summary>The points a pointer passes through on its way, eased in and out so the move reads as deliberate.</summary>
public static class PointerPath
{
    /// <summary>
    /// <paramref name="steps"/> points from just after <paramref name="from"/> to exactly <paramref name="to"/>.
    /// Zero steps (or no distance) is a single jump.
    /// </summary>
    public static IReadOnlyList<ScreenPoint> Plan(ScreenPoint from, ScreenPoint to, int steps)
    {
        if (steps <= 1 || from == to)
        {
            return [to];
        }

        var points = new List<ScreenPoint>(steps);
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (double)steps;
            var eased = t < 0.5 ? 4 * t * t * t : 1 - (Math.Pow((-2 * t) + 2, 3) / 2);
            var point = new ScreenPoint(
                (int)Math.Round(from.X + ((to.X - from.X) * eased)),
                (int)Math.Round(from.Y + ((to.Y - from.Y) * eased)));
            if (points.Count == 0 || points[^1] != point)
            {
                points.Add(point);
            }
        }

        if (points[^1] != to)
        {
            points.Add(to);
        }

        return points;
    }
}
