namespace ComicDeck.Core.Input;

/// <summary>
/// Tracks controller snapshots over time to emit edge-triggered button presses and
/// hold-to-repeat directional events for comfortable UI and reader navigation.
/// </summary>
public sealed class GamepadInputTracker
{
    public const long DefaultRepeatDelayMs = 380;
    public const long DefaultRepeatIntervalMs = 110;

    private readonly long _repeatDelayMs;
    private readonly long _repeatIntervalMs;

    private GamepadButton _previousButtons;
    private GamepadDirection _heldDirection;
    private long _nextRepeatMs;

    public GamepadInputTracker(
        long repeatDelayMs = DefaultRepeatDelayMs,
        long repeatIntervalMs = DefaultRepeatIntervalMs)
    {
        _repeatDelayMs = repeatDelayMs;
        _repeatIntervalMs = repeatIntervalMs;
    }

    public GamepadInputEvents Update(GamepadSnapshot current, long timestampMs)
    {
        var pressed = current.Buttons & ~_previousButtons;
        _previousButtons = current.Buttons;

        var (direction, fromDpad) = GamepadNormalization.DominantDirectionWithSource(current.Buttons, current.LeftX, current.LeftY);
        var emittedDirection = GamepadDirection.None;

        if (direction == GamepadDirection.None)
        {
            _heldDirection = GamepadDirection.None;
            _nextRepeatMs = 0;
        }
        else if (direction != _heldDirection)
        {
            _heldDirection = direction;
            _nextRepeatMs = timestampMs + _repeatDelayMs;
            emittedDirection = direction;
        }
        else if (timestampMs >= _nextRepeatMs)
        {
            _nextRepeatMs = timestampMs + _repeatIntervalMs;
            emittedDirection = direction;
        }

        return new GamepadInputEvents(pressed, emittedDirection, emittedDirection != GamepadDirection.None && fromDpad);
    }

    /// <summary>Clears held state (for example when the app window loses focus).</summary>
    public void Reset()
    {
        _previousButtons = GamepadButton.None;
        _heldDirection = GamepadDirection.None;
        _nextRepeatMs = 0;
    }
}
