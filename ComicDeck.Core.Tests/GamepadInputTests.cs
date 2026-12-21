using ComicDeck.Core.Input;

namespace ComicDeck.Core.Tests;

public class GamepadInputTests
{
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.20, 0.0)]
    [InlineData(-0.22, 0.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(-1.0, -1.0)]
    public void Axis_deadzone_zeros_drift_and_preserves_extremes(double input, double expected)
    {
        Assert.Equal(expected, GamepadNormalization.ApplyDeadzone(input), precision: 5);
    }

    [Fact]
    public void Radial_deadzone_zeros_small_magnitude_and_scales_full_deflection()
    {
        Assert.Equal((0.0, 0.0), GamepadNormalization.ApplyRadialDeadzone(0.1, 0.1));

        var (x, y) = GamepadNormalization.ApplyRadialDeadzone(1.0, 0.0);
        Assert.Equal(1.0, x, precision: 5);
        Assert.Equal(0.0, y, precision: 5);
    }

    [Fact]
    public void Sony_raw_mapping_normalizes_face_buttons_triggers_and_axes()
    {
        var buttons = new bool[12];
        buttons[1] = true; // Cross -> A
        buttons[4] = true; // L1 -> LeftShoulder
        buttons[9] = true; // Options -> Menu

        var switches = new[] { 3 }; // Right
        var axes = new[] { 0.5, 0.0, 1.0, 0.8, 0.0, 0.5 }; // LY up, RX right, L2 0.8

        var snap = GamepadNormalization.FromRaw(GamepadNormalization.SonyVendorId, buttons, switches, axes);

        Assert.True(snap.Buttons.HasFlag(GamepadButton.A));
        Assert.True(snap.Buttons.HasFlag(GamepadButton.LeftShoulder));
        Assert.True(snap.Buttons.HasFlag(GamepadButton.Menu));
        Assert.True(snap.Buttons.HasFlag(GamepadButton.DPadRight));
        Assert.True(snap.Buttons.HasFlag(GamepadButton.LeftTrigger));
        Assert.False(snap.Buttons.HasFlag(GamepadButton.RightTrigger));
        Assert.Equal(0.0, snap.LeftX, precision: 5);
        Assert.Equal(1.0, snap.LeftY, precision: 5);
        Assert.Equal(1.0, snap.RightX, precision: 5);
        Assert.Equal(0.0, snap.RightY, precision: 5);
        Assert.True(snap.LeftTrigger > 0.7);
    }

    [Fact]
    public void Nintendo_raw_mapping_uses_positional_face_buttons()
    {
        var buttons = new bool[12];
        buttons[1] = true; // B (South) -> A
        buttons[2] = true; // A (East) -> B
        buttons[0] = true; // Y (West) -> X
        buttons[3] = true; // X (North) -> Y

        var snap = GamepadNormalization.FromRaw(GamepadNormalization.NintendoVendorId, buttons, [0], [0.5, 0.5]);

        Assert.True(snap.Buttons.HasFlag(GamepadButton.A));
        Assert.True(snap.Buttons.HasFlag(GamepadButton.B));
        Assert.True(snap.Buttons.HasFlag(GamepadButton.X));
        Assert.True(snap.Buttons.HasFlag(GamepadButton.Y));
    }

    [Fact]
    public void Generic_raw_mapping_handles_10_button_and_12_button_pads()
    {
        var pad10 = new bool[10];
        pad10[6] = true; // View
        pad10[7] = true; // Menu
        var snap10 = GamepadNormalization.FromRaw(0x1234, pad10, [0], [0.5, 0.5]);
        Assert.True(snap10.Buttons.HasFlag(GamepadButton.View));
        Assert.True(snap10.Buttons.HasFlag(GamepadButton.Menu));

        var pad12 = new bool[12];
        pad12[6] = true; // LT
        pad12[7] = true; // RT
        pad12[8] = true; // View
        pad12[9] = true; // Menu
        var snap12 = GamepadNormalization.FromRaw(0x1234, pad12, [0], [0.5, 0.5]);
        Assert.True(snap12.Buttons.HasFlag(GamepadButton.LeftTrigger));
        Assert.True(snap12.Buttons.HasFlag(GamepadButton.RightTrigger));
        Assert.True(snap12.Buttons.HasFlag(GamepadButton.View));
        Assert.True(snap12.Buttons.HasFlag(GamepadButton.Menu));
    }

    [Fact]
    public void Tracker_emits_buttons_once_and_repeats_held_directions()
    {
        var tracker = new GamepadInputTracker(repeatDelayMs: 400, repeatIntervalMs: 100);
        var held = new GamepadSnapshot(GamepadButton.A | GamepadButton.DPadDown, 0, 0, 0, 0, 0, 0);

        var e0 = tracker.Update(held, timestampMs: 0);
        Assert.Equal(GamepadButton.A | GamepadButton.DPadDown, e0.PressedButtons);
        Assert.Equal(GamepadDirection.Down, e0.Direction);

        var e1 = tracker.Update(held, timestampMs: 200);
        Assert.Equal(GamepadButton.None, e1.PressedButtons);
        Assert.Equal(GamepadDirection.None, e1.Direction);

        var e2 = tracker.Update(held, timestampMs: 400);
        Assert.Equal(GamepadButton.None, e2.PressedButtons);
        Assert.Equal(GamepadDirection.Down, e2.Direction);

        var e3 = tracker.Update(held, timestampMs: 500);
        Assert.Equal(GamepadDirection.Down, e3.Direction);

        tracker.Reset();
        var e4 = tracker.Update(held, timestampMs: 600);
        Assert.Equal(GamepadButton.A | GamepadButton.DPadDown, e4.PressedButtons);
        Assert.Equal(GamepadDirection.Down, e4.Direction);
    }

    [Fact]
    public void Merge_combines_buttons_and_picks_strongest_analog_input()
    {
        var a = new GamepadSnapshot(GamepadButton.A, 0.2, -0.8, 0.0, 0.3, 0.1, 0.9);
        var b = new GamepadSnapshot(GamepadButton.B, -0.9, 0.1, 0.5, -0.1, 0.6, 0.2);

        var merged = GamepadSnapshot.Merge(a, b);

        Assert.Equal(GamepadButton.A | GamepadButton.B, merged.Buttons);
        Assert.Equal(-0.9, merged.LeftX);
        Assert.Equal(-0.8, merged.LeftY);
        Assert.Equal(0.5, merged.RightX);
        Assert.Equal(0.3, merged.RightY);
        Assert.Equal(0.6, merged.LeftTrigger);
        Assert.Equal(0.9, merged.RightTrigger);
    }
}
