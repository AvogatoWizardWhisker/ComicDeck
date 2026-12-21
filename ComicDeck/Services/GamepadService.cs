using ComicDeck.Core.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.Gaming.Input;

namespace ComicDeck.Services;

public sealed class GamepadAxisEventArgs(GamepadSnapshot snapshot, double deltaSeconds) : EventArgs
{
    public GamepadSnapshot Snapshot { get; } = snapshot;
    public double DeltaSeconds { get; } = deltaSeconds;
}

public sealed class GamepadDirectionEventArgs(GamepadDirection direction, bool fromDpad) : EventArgs
{
    public GamepadDirection Direction { get; } = direction;
    public bool FromDpad { get; } = fromDpad;
}

/// <summary>
/// Polls Xbox (XInput) and third-party HID/DirectInput controllers via <see cref="Windows.Gaming.Input"/>
/// only while the app window is active and at least one controller is connected.
/// </summary>
public sealed class GamepadService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(16);

    private readonly GamepadInputTracker _tracker = new();
    private readonly ReaderSettings _settings;
    private readonly Dictionary<string, RawBuffers> _rawBuffers = new();

    private DispatcherQueue? _dispatcher;
    private DispatcherQueueTimer? _timer;
    private Window? _window;

    private bool _enabled;
    private bool _windowActive = true;
    private long _lastPollMs;
    private bool _disposed;
    private int _lastCount = -1;
    private string? _lastPrimaryName;
    private bool _eventsHooked;

    public GamepadService(ReaderSettings settings)
    {
        _settings = settings;
        _enabled = settings.GamepadEnabled;
    }

    /// <summary>Raised on the UI thread when a button transitions from released to pressed.</summary>
    public event EventHandler<GamepadButton>? ButtonPressed;

    /// <summary>Raised on the UI thread on directional press and hold-to-repeat (D-pad or left stick).</summary>
    public event EventHandler<GamepadDirectionEventArgs>? DirectionPressed;

    /// <summary>Raised on the UI thread each poll while any stick or trigger is active.</summary>
    public event EventHandler<GamepadAxisEventArgs>? AxesUpdated;

    /// <summary>Raised on the UI thread when controllers are connected or disconnected.</summary>
    public event EventHandler? ControllersChanged;

    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _settings.GamepadEnabled = value;
            if (!value) _tracker.Reset();
            UpdatePolling();
        }
    }

    public int ControllerCount { get; private set; }
    public string? PrimaryControllerName { get; private set; }

    public void Attach(Window window)
    {
        if (_window is not null) return;

        _window = window;
        _dispatcher = window.DispatcherQueue;

        _timer = _dispatcher.CreateTimer();
        _timer.Interval = PollInterval;
        _timer.Tick += OnPollTick;

        window.Activated += OnWindowActivated;
        window.Closed += OnWindowClosed;

        if (!_eventsHooked)
        {
            Gamepad.GamepadAdded += OnDeviceChanged;
            Gamepad.GamepadRemoved += OnDeviceChanged;
            RawGameController.RawGameControllerAdded += OnDeviceChanged;
            RawGameController.RawGameControllerRemoved += OnDeviceChanged;
            _eventsHooked = true;
        }

        RefreshControllers();
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        _windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        if (!_windowActive) _tracker.Reset();
        UpdatePolling();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args) => Dispose();

    private void OnDeviceChanged<T>(object? sender, T e)
    {
        if (_disposed) return;
        _dispatcher?.TryEnqueue(RefreshControllers);
    }

    private void RefreshControllers()
    {
        if (_disposed) return;

        var gamepads = Gamepad.Gamepads;
        var rawControllers = RawGameController.RawGameControllers;

        var count = 0;
        string? primaryName = null;
        var activeRawIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var pad in gamepads)
        {
            count++;
            if (primaryName is null)
            {
                var raw = RawGameController.FromGameController(pad);
                primaryName = ResolveName(raw, "Xbox-compatible controller");
            }
        }

        foreach (var raw in rawControllers)
        {
            if (Gamepad.FromGameController(raw) is not null) continue;
            count++;
            activeRawIds.Add(raw.NonRoamableId);
            primaryName ??= ResolveName(raw, DefaultNameForVendor(raw.HardwareVendorId));
        }

        // Release cached buffers for disconnected raw controllers.
        foreach (var stale in _rawBuffers.Keys.Where(id => !activeRawIds.Contains(id)).ToList())
            _rawBuffers.Remove(stale);

        ControllerCount = count;
        PrimaryControllerName = primaryName;

        if (count != _lastCount || !string.Equals(primaryName, _lastPrimaryName, StringComparison.Ordinal))
        {
            _lastCount = count;
            _lastPrimaryName = primaryName;
            ControllersChanged?.Invoke(this, EventArgs.Empty);
        }

        UpdatePolling();
    }

    private void UpdatePolling()
    {
        if (_timer is null) return;

        var shouldPoll = !_disposed && _enabled && _windowActive && ControllerCount > 0;
        if (shouldPoll && !_timer.IsRunning)
        {
            _lastPollMs = Environment.TickCount64;
            _timer.Start();
        }
        else if (!shouldPoll && _timer.IsRunning)
        {
            _timer.Stop();
            _tracker.Reset();
        }
    }

    private void OnPollTick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || !_enabled || !_windowActive)
        {
            UpdatePolling();
            return;
        }

        var nowMs = Environment.TickCount64;
        var dt = Math.Clamp((nowMs - _lastPollMs) / 1000.0, 0.0, 0.05);
        _lastPollMs = nowMs;

        var snapshot = ReadMergedSnapshot();
        var events = _tracker.Update(snapshot, nowMs);

        if (!events.IsEmpty)
            EnsureHighVisibilityFocus();

        if (events.Direction != GamepadDirection.None)
            DirectionPressed?.Invoke(this, new GamepadDirectionEventArgs(events.Direction, events.DirectionFromDpad));

        if (events.PressedButtons != GamepadButton.None)
        {
            for (var bit = 0; bit < 16; bit++)
            {
                var button = (GamepadButton)(1 << bit);
                if (events.PressedButtons.HasFlag(button))
                    ButtonPressed?.Invoke(this, button);
            }
        }

        if (snapshot.LeftX != 0 || snapshot.LeftY != 0
            || snapshot.RightX != 0 || snapshot.RightY != 0
            || snapshot.LeftTrigger != 0 || snapshot.RightTrigger != 0)
        {
            AxesUpdated?.Invoke(this, new GamepadAxisEventArgs(snapshot, dt));
        }
    }

    private GamepadSnapshot ReadMergedSnapshot()
    {
        var merged = GamepadSnapshot.Empty;

        foreach (var pad in Gamepad.Gamepads)
        {
            var r = pad.GetCurrentReading();
            var (lx, ly) = GamepadNormalization.ApplyRadialDeadzone(r.LeftThumbstickX, r.LeftThumbstickY);
            var (rx, ry) = GamepadNormalization.ApplyRadialDeadzone(r.RightThumbstickX, r.RightThumbstickY);
            var lt = GamepadNormalization.ApplyTriggerDeadzone(r.LeftTrigger);
            var rt = GamepadNormalization.ApplyTriggerDeadzone(r.RightTrigger);

            var buttons = MapGamepadButtons(r.Buttons);
            if (lt >= GamepadNormalization.TriggerPressThreshold) buttons |= GamepadButton.LeftTrigger;
            if (rt >= GamepadNormalization.TriggerPressThreshold) buttons |= GamepadButton.RightTrigger;

            merged = GamepadSnapshot.Merge(merged, new GamepadSnapshot(buttons, lx, ly, rx, ry, lt, rt));
        }

        foreach (var raw in RawGameController.RawGameControllers)
        {
            // Skip controllers already handled through the typed XInput Gamepad path.
            if (Gamepad.FromGameController(raw) is not null) continue;

            var buffers = GetBuffers(raw);
            raw.GetCurrentReading(buffers.Buttons, buffers.Switches, buffers.Axes);

            for (var i = 0; i < buffers.Switches.Length; i++)
                buffers.SwitchInts[i] = (int)buffers.Switches[i];

            var snap = GamepadNormalization.FromRaw(
                raw.HardwareVendorId,
                buffers.Buttons,
                buffers.SwitchInts,
                buffers.Axes);

            merged = GamepadSnapshot.Merge(merged, snap);
        }

        return merged;
    }

    private RawBuffers GetBuffers(RawGameController raw)
    {
        if (!_rawBuffers.TryGetValue(raw.NonRoamableId, out var buffers))
        {
            buffers = new RawBuffers(raw.ButtonCount, raw.SwitchCount, raw.AxisCount);
            _rawBuffers[raw.NonRoamableId] = buffers;
        }
        return buffers;
    }

    private static GamepadButton MapGamepadButtons(GamepadButtons b)
    {
        var result = GamepadButton.None;
        if (b.HasFlag(GamepadButtons.A)) result |= GamepadButton.A;
        if (b.HasFlag(GamepadButtons.B)) result |= GamepadButton.B;
        if (b.HasFlag(GamepadButtons.X)) result |= GamepadButton.X;
        if (b.HasFlag(GamepadButtons.Y)) result |= GamepadButton.Y;
        if (b.HasFlag(GamepadButtons.LeftShoulder)) result |= GamepadButton.LeftShoulder;
        if (b.HasFlag(GamepadButtons.RightShoulder)) result |= GamepadButton.RightShoulder;
        if (b.HasFlag(GamepadButtons.DPadUp)) result |= GamepadButton.DPadUp;
        if (b.HasFlag(GamepadButtons.DPadDown)) result |= GamepadButton.DPadDown;
        if (b.HasFlag(GamepadButtons.DPadLeft)) result |= GamepadButton.DPadLeft;
        if (b.HasFlag(GamepadButtons.DPadRight)) result |= GamepadButton.DPadRight;
        if (b.HasFlag(GamepadButtons.View)) result |= GamepadButton.View;
        if (b.HasFlag(GamepadButtons.Menu)) result |= GamepadButton.Menu;
        if (b.HasFlag(GamepadButtons.LeftThumbstick)) result |= GamepadButton.LeftThumbstick;
        if (b.HasFlag(GamepadButtons.RightThumbstick)) result |= GamepadButton.RightThumbstick;
        return result;
    }

    private static string ResolveName(RawGameController? raw, string fallback) =>
        raw is not null && !string.IsNullOrWhiteSpace(raw.DisplayName) ? raw.DisplayName.Trim() : fallback;

    private static string DefaultNameForVendor(ushort vendorId) => vendorId switch
    {
        GamepadNormalization.SonyVendorId => "PlayStation Controller",
        GamepadNormalization.NintendoVendorId => "Nintendo Controller",
        _ => "Game Controller"
    };

    private static void EnsureHighVisibilityFocus()
    {
        try
        {
            if (Application.Current.FocusVisualKind != FocusVisualKind.HighVisibility)
                Application.Current.FocusVisualKind = FocusVisualKind.HighVisibility;
        }
        catch (Exception) { } // cosmetic only
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _timer?.Stop();
        _timer = null;

        if (_window is not null)
        {
            _window.Activated -= OnWindowActivated;
            _window.Closed -= OnWindowClosed;
            _window = null;
        }

        if (_eventsHooked)
        {
            Gamepad.GamepadAdded -= OnDeviceChanged;
            Gamepad.GamepadRemoved -= OnDeviceChanged;
            RawGameController.RawGameControllerAdded -= OnDeviceChanged;
            RawGameController.RawGameControllerRemoved -= OnDeviceChanged;
            _eventsHooked = false;
        }

        _rawBuffers.Clear();
    }

    private sealed class RawBuffers(int buttons, int switches, int axes)
    {
        public bool[] Buttons { get; } = new bool[buttons];
        public GameControllerSwitchPosition[] Switches { get; } = new GameControllerSwitchPosition[switches];
        public int[] SwitchInts { get; } = new int[switches];
        public double[] Axes { get; } = new double[axes];
    }
}
