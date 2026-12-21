using System.Runtime.InteropServices;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Contracts;

namespace DroidDesk.Windows.Input;

/// <summary>
/// Win32 SendInput-backed injector for mouse, scroll, and keyboard events.
/// Rejects all input unless an authorized remote session is active and coordinates are within display bounds.
/// </summary>
public sealed class WindowsInputInjector : IInputInjector
{
    private readonly object _stateLock = new();
    private Guid? _activeSessionId;
    private int _displayWidth = 1280;
    private int _displayHeight = 720;
    private readonly bool _enableNativeSendInput;
    private readonly HashSet<Guid> _revokedSessions = [];
    private readonly HashSet<ushort> _pressedKeys = [];
    private bool _leftButtonDown;
    private int _lastPointerX;
    private int _lastPointerY;
    private long _totalReleasedOnCleanup;

    public WindowsInputInjector(bool enableNativeSendInput = true)
    {
        _enableNativeSendInput = enableNativeSendInput;
    }

    public bool IsSupported => OperatingSystem.IsWindows();
    public bool HasActiveSession { get { lock (_stateLock) { return _activeSessionId.HasValue; } } }
    public Guid? ActiveSessionId { get { lock (_stateLock) { return _activeSessionId; } } }
    public int DisplayWidth { get { lock (_stateLock) { return _displayWidth; } } }
    public int DisplayHeight { get { lock (_stateLock) { return _displayHeight; } } }
    public bool IsLeftButtonDown { get { lock (_stateLock) { return _leftButtonDown; } } }
    public int PressedKeyCount { get { lock (_stateLock) { return _pressedKeys.Count; } } }
    public long TotalReleasedOnCleanup { get { lock (_stateLock) { return _totalReleasedOnCleanup; } } }

    public bool IsSessionRevoked(Guid sessionId)
    {
        lock (_stateLock)
        {
            return _revokedSessions.Contains(sessionId);
        }
    }

    public void ActivateSession(Guid sessionId, int displayWidth, int displayHeight)
    {
        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException("SessionId cannot be empty.", nameof(sessionId));
        }

        if (displayWidth <= 0 || displayHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(displayWidth), "Display dimensions must be positive.");
        }

        lock (_stateLock)
        {
            if (_revokedSessions.Contains(sessionId))
            {
                throw new UnauthorizedAccessException("Cannot activate a revoked session.");
            }

            if (_activeSessionId.HasValue && _activeSessionId.Value != sessionId)
            {
                ReleaseAllPressedInputsLocked();
            }

            _activeSessionId = sessionId;
            _displayWidth = displayWidth;
            _displayHeight = displayHeight;
        }
    }

    public void RevokeSession(Guid sessionId)
    {
        if (sessionId == Guid.Empty)
        {
            return;
        }

        lock (_stateLock)
        {
            _revokedSessions.Add(sessionId);
            if (_activeSessionId == sessionId)
            {
                ReleaseAllPressedInputsLocked();
                _activeSessionId = null;
            }
        }
    }

    public void DeactivateSession()
    {
        lock (_stateLock)
        {
            ReleaseAllPressedInputsLocked();
            _activeSessionId = null;
        }
    }

    public void ReleaseAllPressedInputs()
    {
        lock (_stateLock)
        {
            ReleaseAllPressedInputsLocked();
        }
    }

    private void ReleaseAllPressedInputsLocked()
    {
        if (_leftButtonDown)
        {
            if (_enableNativeSendInput && OperatingSystem.IsWindows())
            {
                int absX = (int)((_lastPointerX * 65535.0) / Math.Max(1, _displayWidth - 1));
                int absY = (int)((_lastPointerY * 65535.0) / Math.Max(1, _displayHeight - 1));
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTUP, 0);
            }
            _leftButtonDown = false;
            _totalReleasedOnCleanup++;
        }

        if (_pressedKeys.Count > 0)
        {
            foreach (var vk in _pressedKeys)
            {
                if (_enableNativeSendInput && OperatingSystem.IsWindows())
                {
                    SendVirtualKeyState(vk, isDown: false);
                }
                _totalReleasedOnCleanup++;
            }
            _pressedKeys.Clear();
        }
    }

    public Task DispatchInputAsync(RemoteInputEventDto input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!Enum.IsDefined(input.InputType))
        {
            throw new ArgumentOutOfRangeException(nameof(input), "Unsupported remote input type.");
        }

        lock (_stateLock)
        {
            if (!_activeSessionId.HasValue ||
                _activeSessionId.Value != input.SessionId ||
                _revokedSessions.Contains(input.SessionId))
            {
                throw new UnauthorizedAccessException("Input rejected: no matching active authorized session.");
            }

            if (input.X < 0 || input.X >= _displayWidth || input.Y < 0 || input.Y >= _displayHeight)
            {
                throw new ArgumentOutOfRangeException(nameof(input), "Input coordinates are outside active display bounds.");
            }

            if (input.InputType is RemoteInputType.KeyCode or RemoteInputType.KeyDown or RemoteInputType.KeyUp)
            {
                if (input.VirtualKeyCode < 1 || input.VirtualKeyCode > 254)
                {
                    throw new ArgumentOutOfRangeException(nameof(input), "Virtual key code must be in range 1..254.");
                }
            }

            if (input.InputType == RemoteInputType.Scroll)
            {
                if (input.ScrollDelta == 0 || input.ScrollDelta < -1200 || input.ScrollDelta > 1200)
                {
                    throw new ArgumentOutOfRangeException(nameof(input), "Scroll delta must be non-zero and in range -1200..1200.");
                }
            }

            UpdateTrackedInputStateLocked(input);

            if (_enableNativeSendInput && OperatingSystem.IsWindows())
            {
                DispatchWin32Input(input);
            }
        }

        return Task.CompletedTask;
    }

    private void UpdateTrackedInputStateLocked(RemoteInputEventDto input)
    {
        _lastPointerX = input.X;
        _lastPointerY = input.Y;

        switch (input.InputType)
        {
            case RemoteInputType.LeftDown:
                _leftButtonDown = true;
                break;
            case RemoteInputType.LeftUp:
                _leftButtonDown = false;
                break;
            case RemoteInputType.KeyDown:
                _pressedKeys.Add((ushort)input.VirtualKeyCode);
                break;
            case RemoteInputType.KeyUp:
                _pressedKeys.Remove((ushort)input.VirtualKeyCode);
                break;
        }
    }

    private void DispatchWin32Input(RemoteInputEventDto input)
    {
        int absX = (int)((input.X * 65535.0) / Math.Max(1, _displayWidth - 1));
        int absY = (int)((input.Y * 65535.0) / Math.Max(1, _displayHeight - 1));

        switch (input.InputType)
        {
            case RemoteInputType.MouseMove:
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE, 0);
                break;
            case RemoteInputType.LeftClick:
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTDOWN, 0);
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTUP, 0);
                break;
            case RemoteInputType.RightClick:
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_RIGHTDOWN, 0);
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_RIGHTUP, 0);
                break;
            case RemoteInputType.DoubleClick:
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTDOWN, 0);
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTUP, 0);
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTDOWN, 0);
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTUP, 0);
                break;
            case RemoteInputType.Scroll:
                SendMouse(absX, absY, MOUSEEVENTF_WHEEL, input.ScrollDelta);
                break;
            case RemoteInputType.KeyText when !string.IsNullOrEmpty(input.Text):
                foreach (var ch in input.Text)
                {
                    SendUnicodeChar(ch);
                }
                break;
            case RemoteInputType.KeyCode:
                SendVirtualKey((ushort)input.VirtualKeyCode);
                break;
            case RemoteInputType.LeftDown:
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTDOWN, 0);
                break;
            case RemoteInputType.LeftUp:
                SendMouse(absX, absY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTUP, 0);
                break;
            case RemoteInputType.KeyDown:
                SendVirtualKeyState((ushort)input.VirtualKeyCode, isDown: true);
                break;
            case RemoteInputType.KeyUp:
                SendVirtualKeyState((ushort)input.VirtualKeyCode, isDown: false);
                break;
        }
    }

    private static void SendMouse(int dx, int dy, uint flags, int mouseData)
    {
        var inputs = new INPUT[]
        {
            new()
            {
                type = INPUT_MOUSE,
                U = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = mouseData, dwFlags = flags } }
            }
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendUnicodeChar(char ch)
    {
        var inputs = new INPUT[]
        {
            new() { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } },
            new() { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } }
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendVirtualKey(ushort vk)
    {
        var inputs = new INPUT[]
        {
            new() { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = 0 } } },
            new() { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP } } }
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendVirtualKeyState(ushort vk, bool isDown)
    {
        var inputs = new INPUT[]
        {
            new() { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = isDown ? 0 : KEYEVENTF_KEYUP } } }
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [MarshalAs(UnmanagedType.LPArray), In] INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public int mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
}
