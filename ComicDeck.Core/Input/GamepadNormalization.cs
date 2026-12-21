namespace ComicDeck.Core.Input;

/// <summary>
/// Normalizes analog deadzones and converts raw HID / DirectInput readings from third-party
/// controllers (PlayStation, Switch Pro, generic USB/Bluetooth gamepads) into <see cref="GamepadSnapshot"/>.
/// </summary>
public static class GamepadNormalization
{
    public const double StickDeadzone = 0.22;
    public const double TriggerDeadzone = 0.05;
    public const double TriggerPressThreshold = 0.5;

    public const ushort SonyVendorId = 0x054C;
    public const ushort NintendoVendorId = 0x057E;

    /// <summary>
    /// Applies a per-axis deadzone and rescales the remaining range smoothly to [0, 1] (signed).
    /// </summary>
    public static double ApplyDeadzone(double value, double deadzone = StickDeadzone)
    {
        var clamped = Math.Clamp(value, -1.0, 1.0);
        var abs = Math.Abs(clamped);
        if (abs <= deadzone) return 0.0;
        var scaled = (abs - deadzone) / (1.0 - deadzone);
        return Math.Sign(clamped) * Math.Clamp(scaled, 0.0, 1.0);
    }

    /// <summary>Applies a radial deadzone to a 2D stick pair while preserving direction.</summary>
    public static (double X, double Y) ApplyRadialDeadzone(double x, double y, double deadzone = StickDeadzone)
    {
        var magnitude = Math.Sqrt(x * x + y * y);
        if (magnitude <= deadzone) return (0.0, 0.0);

        var scaled = Math.Min((magnitude - deadzone) / (1.0 - deadzone), 1.0);
        var factor = scaled / magnitude;
        return (Math.Clamp(x * factor, -1.0, 1.0), Math.Clamp(y * factor, -1.0, 1.0));
    }

    /// <summary>Normalizes a trigger axis in [0, 1] with a small deadzone.</summary>
    public static double ApplyTriggerDeadzone(double value, double deadzone = TriggerDeadzone)
    {
        var clamped = Math.Clamp(value, 0.0, 1.0);
        if (clamped <= deadzone) return 0.0;
        return Math.Clamp((clamped - deadzone) / (1.0 - deadzone), 0.0, 1.0);
    }

    /// <summary>
    /// Converts a HID axis value (reported by RawGameController in [0, 1] with 0.5 center)
    /// into signed [-1, 1]. Pass <paramref name="invert"/> = true for Y axes where 0 is up.
    /// </summary>
    public static double FromUnitAxis(double value, bool invert = false)
    {
        var signed = Math.Clamp(value * 2.0 - 1.0, -1.0, 1.0);
        return invert ? -signed : signed;
    }

    /// <summary>Maps an 8-way HID hat switch value (0 = neutral, 1..8 clockwise starting at Up) to D-pad flags.</summary>
    public static GamepadButton FromSwitchPosition(int switchPosition) => switchPosition switch
    {
        1 => GamepadButton.DPadUp,
        2 => GamepadButton.DPadUp | GamepadButton.DPadRight,
        3 => GamepadButton.DPadRight,
        4 => GamepadButton.DPadDown | GamepadButton.DPadRight,
        5 => GamepadButton.DPadDown,
        6 => GamepadButton.DPadDown | GamepadButton.DPadLeft,
        7 => GamepadButton.DPadLeft,
        8 => GamepadButton.DPadUp | GamepadButton.DPadLeft,
        _ => GamepadButton.None
    };

    /// <summary>
    /// Determines the dominant cardinal direction from D-pad buttons, falling back to the left stick.
    /// </summary>
    public static (GamepadDirection Direction, bool FromDpad) DominantDirectionWithSource(
        GamepadButton buttons,
        double leftX,
        double leftY,
        double stickThreshold = 0.55)
    {
        if (buttons.HasFlag(GamepadButton.DPadUp)) return (GamepadDirection.Up, true);
        if (buttons.HasFlag(GamepadButton.DPadDown)) return (GamepadDirection.Down, true);
        if (buttons.HasFlag(GamepadButton.DPadLeft)) return (GamepadDirection.Left, true);
        if (buttons.HasFlag(GamepadButton.DPadRight)) return (GamepadDirection.Right, true);

        var ax = Math.Abs(leftX);
        var ay = Math.Abs(leftY);
        if (Math.Max(ax, ay) < stickThreshold) return (GamepadDirection.None, false);

        var dir = ax >= ay
            ? (leftX > 0 ? GamepadDirection.Right : GamepadDirection.Left)
            : (leftY > 0 ? GamepadDirection.Up : GamepadDirection.Down);
        return (dir, false);
    }

    public static GamepadDirection DominantDirection(GamepadButton buttons, double leftX, double leftY, double stickThreshold = 0.55) =>
        DominantDirectionWithSource(buttons, leftX, leftY, stickThreshold).Direction;

    /// <summary>
    /// Maps a raw HID/DirectInput controller reading to a normalized <see cref="GamepadSnapshot"/>.
    /// Supports DualShock 4 / DualSense, Nintendo Switch Pro Controller, and generic HID gamepads.
    /// </summary>
    public static GamepadSnapshot FromRaw(
        ushort vendorId,
        ReadOnlySpan<bool> buttons,
        ReadOnlySpan<int> switches,
        ReadOnlySpan<double> axes)
    {
        var mapped = vendorId switch
        {
            SonyVendorId => MapSonyButtons(buttons),
            NintendoVendorId => MapNintendoButtons(buttons),
            _ => MapGenericButtons(buttons)
        };

        if (switches.Length > 0)
            mapped |= FromSwitchPosition(switches[0]);

        double rawLx = axes.Length > 0 ? FromUnitAxis(axes[0]) : 0.0;
        double rawLy = axes.Length > 1 ? FromUnitAxis(axes[1], invert: true) : 0.0;

        double rawRx = 0.0;
        double rawRy = 0.0;
        double lt = 0.0;
        double rt = 0.0;

        if (vendorId == SonyVendorId)
        {
            // DS4 / DualSense over RawGameController expose axes as:
            // [0]=LX, [1]=LY, [2]=RX, [3]=L2, [4]=R2, [5]=RY
            if (axes.Length >= 6)
            {
                rawRx = FromUnitAxis(axes[2]);
                rawRy = FromUnitAxis(axes[5], invert: true);
                lt = ApplyTriggerDeadzone(axes[3]);
                rt = ApplyTriggerDeadzone(axes[4]);
            }
            else if (axes.Length >= 4)
            {
                rawRx = FromUnitAxis(axes[2]);
                rawRy = FromUnitAxis(axes[3], invert: true);
            }
        }
        else if (axes.Length >= 6)
        {
            // Common 6-axis DirectInput layout: [0]=LX, [1]=LY, [2]=RX, [3]=RY, [4]=LT, [5]=RT
            rawRx = FromUnitAxis(axes[2]);
            rawRy = FromUnitAxis(axes[3], invert: true);
            lt = ApplyTriggerDeadzone(axes[4]);
            rt = ApplyTriggerDeadzone(axes[5]);
        }
        else if (axes.Length >= 4)
        {
            rawRx = FromUnitAxis(axes[2]);
            rawRy = FromUnitAxis(axes[3], invert: true);
        }

        // Fall back to digital trigger buttons when the controller doesn't expose analog trigger axes.
        if (lt == 0.0 && mapped.HasFlag(GamepadButton.LeftTrigger)) lt = 1.0;
        if (rt == 0.0 && mapped.HasFlag(GamepadButton.RightTrigger)) rt = 1.0;

        if (lt >= TriggerPressThreshold) mapped |= GamepadButton.LeftTrigger;
        if (rt >= TriggerPressThreshold) mapped |= GamepadButton.RightTrigger;

        var (lx, ly) = ApplyRadialDeadzone(rawLx, rawLy);
        var (rx, ry) = ApplyRadialDeadzone(rawRx, rawRy);

        return new GamepadSnapshot(mapped, lx, ly, rx, ry, lt, rt);
    }

    private static GamepadButton MapSonyButtons(ReadOnlySpan<bool> b)
    {
        // Standard DS4 / DualSense HID order:
        // 0=Square, 1=Cross, 2=Circle, 3=Triangle, 4=L1, 5=R1, 6=L2, 7=R2,
        // 8=Share/Create, 9=Options, 10=L3, 11=R3
        var result = GamepadButton.None;
        if (Pressed(b, 0)) result |= GamepadButton.X;
        if (Pressed(b, 1)) result |= GamepadButton.A;
        if (Pressed(b, 2)) result |= GamepadButton.B;
        if (Pressed(b, 3)) result |= GamepadButton.Y;
        if (Pressed(b, 4)) result |= GamepadButton.LeftShoulder;
        if (Pressed(b, 5)) result |= GamepadButton.RightShoulder;
        if (Pressed(b, 6)) result |= GamepadButton.LeftTrigger;
        if (Pressed(b, 7)) result |= GamepadButton.RightTrigger;
        if (Pressed(b, 8)) result |= GamepadButton.View;
        if (Pressed(b, 9)) result |= GamepadButton.Menu;
        if (Pressed(b, 10)) result |= GamepadButton.LeftThumbstick;
        if (Pressed(b, 11)) result |= GamepadButton.RightThumbstick;
        return result;
    }

    private static GamepadButton MapNintendoButtons(ReadOnlySpan<bool> b)
    {
        // Switch Pro Controller HID order (mapped positionally to match Xbox South/East/West/North):
        // 0=Y (West), 1=B (South), 2=A (East), 3=X (North), 4=L, 5=R, 6=ZL, 7=ZR,
        // 8=Minus, 9=Plus, 10=L3, 11=R3
        var result = GamepadButton.None;
        if (Pressed(b, 0)) result |= GamepadButton.X;
        if (Pressed(b, 1)) result |= GamepadButton.A;
        if (Pressed(b, 2)) result |= GamepadButton.B;
        if (Pressed(b, 3)) result |= GamepadButton.Y;
        if (Pressed(b, 4)) result |= GamepadButton.LeftShoulder;
        if (Pressed(b, 5)) result |= GamepadButton.RightShoulder;
        if (Pressed(b, 6)) result |= GamepadButton.LeftTrigger;
        if (Pressed(b, 7)) result |= GamepadButton.RightTrigger;
        if (Pressed(b, 8)) result |= GamepadButton.View;
        if (Pressed(b, 9)) result |= GamepadButton.Menu;
        if (Pressed(b, 10)) result |= GamepadButton.LeftThumbstick;
        if (Pressed(b, 11)) result |= GamepadButton.RightThumbstick;
        return result;
    }

    private static GamepadButton MapGenericButtons(ReadOnlySpan<bool> b)
    {
        // Common DirectInput / XInput-like HID order:
        // 0=A, 1=B, 2=X, 3=Y, 4=LB, 5=RB, 6=View, 7=Menu, 8=L3, 9=R3
        // (12+ button pads often put triggers at 6/7 and View/Menu at 8/9.)
        var result = GamepadButton.None;
        if (Pressed(b, 0)) result |= GamepadButton.A;
        if (Pressed(b, 1)) result |= GamepadButton.B;
        if (Pressed(b, 2)) result |= GamepadButton.X;
        if (Pressed(b, 3)) result |= GamepadButton.Y;
        if (Pressed(b, 4)) result |= GamepadButton.LeftShoulder;
        if (Pressed(b, 5)) result |= GamepadButton.RightShoulder;

        if (b.Length >= 12)
        {
            if (Pressed(b, 6)) result |= GamepadButton.LeftTrigger;
            if (Pressed(b, 7)) result |= GamepadButton.RightTrigger;
            if (Pressed(b, 8)) result |= GamepadButton.View;
            if (Pressed(b, 9)) result |= GamepadButton.Menu;
            if (Pressed(b, 10)) result |= GamepadButton.LeftThumbstick;
            if (Pressed(b, 11)) result |= GamepadButton.RightThumbstick;
        }
        else
        {
            if (Pressed(b, 6)) result |= GamepadButton.View;
            if (Pressed(b, 7)) result |= GamepadButton.Menu;
            if (Pressed(b, 8)) result |= GamepadButton.LeftThumbstick;
            if (Pressed(b, 9)) result |= GamepadButton.RightThumbstick;
        }

        return result;
    }

    private static bool Pressed(ReadOnlySpan<bool> buttons, int index) =>
        index >= 0 && index < buttons.Length && buttons[index];
}
