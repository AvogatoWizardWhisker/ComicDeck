namespace ComicDeck.Core.Input;

/// <summary>Normalized gamepad buttons using standard Xbox-style positional names.</summary>
[Flags]
public enum GamepadButton
{
    None = 0,
    A = 1 << 0,              // South (Cross on PlayStation, B on Switch)
    B = 1 << 1,              // East (Circle on PlayStation, A on Switch)
    X = 1 << 2,              // West (Square on PlayStation, Y on Switch)
    Y = 1 << 3,              // North (Triangle on PlayStation, X on Switch)
    LeftShoulder = 1 << 4,   // LB / L1 / L
    RightShoulder = 1 << 5,  // RB / R1 / R
    LeftTrigger = 1 << 6,    // LT / L2 / ZL (digital threshold)
    RightTrigger = 1 << 7,   // RT / R2 / ZR (digital threshold)
    DPadUp = 1 << 8,
    DPadDown = 1 << 9,
    DPadLeft = 1 << 10,
    DPadRight = 1 << 11,
    View = 1 << 12,          // Back / View / Share / Minus
    Menu = 1 << 13,          // Start / Menu / Options / Plus
    LeftThumbstick = 1 << 14,
    RightThumbstick = 1 << 15
}

public enum GamepadDirection
{
    None = 0,
    Up,
    Down,
    Left,
    Right
}

/// <summary>
/// Normalized controller state. Stick axes are in [-1, 1] with +X right and +Y up.
/// Triggers are in [0, 1].
/// </summary>
public readonly record struct GamepadSnapshot(
    GamepadButton Buttons,
    double LeftX,
    double LeftY,
    double RightX,
    double RightY,
    double LeftTrigger,
    double RightTrigger)
{
    public static readonly GamepadSnapshot Empty = default;

    public bool HasActiveInput =>
        Buttons != GamepadButton.None
        || LeftX != 0
        || LeftY != 0
        || RightX != 0
        || RightY != 0
        || LeftTrigger != 0
        || RightTrigger != 0;

    /// <summary>
    /// Combines two controller snapshots so any connected controller can drive the app.
    /// Buttons are OR'd; analog inputs take the larger magnitude reading.
    /// </summary>
    public static GamepadSnapshot Merge(GamepadSnapshot a, GamepadSnapshot b) => new(
        a.Buttons | b.Buttons,
        Math.Abs(a.LeftX) >= Math.Abs(b.LeftX) ? a.LeftX : b.LeftX,
        Math.Abs(a.LeftY) >= Math.Abs(b.LeftY) ? a.LeftY : b.LeftY,
        Math.Abs(a.RightX) >= Math.Abs(b.RightX) ? a.RightX : b.RightX,
        Math.Abs(a.RightY) >= Math.Abs(b.RightY) ? a.RightY : b.RightY,
        Math.Max(a.LeftTrigger, b.LeftTrigger),
        Math.Max(a.RightTrigger, b.RightTrigger));
}

/// <summary>Discrete events emitted when polling transitions between controller snapshots.</summary>
public readonly record struct GamepadInputEvents(
    GamepadButton PressedButtons,
    GamepadDirection Direction,
    bool DirectionFromDpad = false)
{
    public bool IsEmpty => PressedButtons == GamepadButton.None && Direction == GamepadDirection.None;
}
