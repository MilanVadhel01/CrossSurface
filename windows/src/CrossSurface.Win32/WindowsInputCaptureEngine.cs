using System.Runtime.InteropServices;
using System.Threading.Channels;
using CrossSurface.Core.Input;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Settings;

namespace CrossSurface.Win32;

/// <summary>
/// Captures global Windows mouse and keyboard input via low-level hooks and Raw Input (WM_INPUT)
/// on a dedicated Win32 message-pump thread. Hooks remain strictly O(1) and never block on I/O.
/// </summary>
public sealed class WindowsInputCaptureEngine : IDisposable
{
    private const uint WM_PARK_CURSOR = NativeMethods.WM_APP + 1;
    private const uint WM_UNPARK_CURSOR = NativeMethods.WM_APP + 2;

    private readonly Channel<CapturedInputEvent> _events = Channel.CreateUnbounded<CapturedInputEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private readonly object _lifecycleLock = new();
    private Thread? _hookThread;
    private uint _hookThreadId;
    private IntPtr _mouseHook;
    private IntPtr _keyboardHook;
    private IntPtr _parkWindow;
    private IntPtr _rawInputWindow;
    private IntPtr _rawInputBuffer = IntPtr.Zero;
    private int _rawInputBufferSize;

    // Keep delegates rooted so GC never collects native callback thunks.
    private NativeMethods.LowLevelProc? _mouseProc;
    private NativeMethods.LowLevelProc? _keyboardProc;
    private NativeMethods.WndProcDelegate? _parkWndProc;
    private NativeMethods.WndProcDelegate? _rawWndProc;

    private volatile bool _isCapturingToAndroid;
    private volatile bool _suppressUntilParked;
    private volatile bool _disposed;
    private volatile bool _suppressNextToggleKeyUp;
    private PhysicalPoint _savedExitPoint;
    private PhysicalPoint _parkCenterPoint;

    public ChannelReader<CapturedInputEvent> Events => _events.Reader;

    public bool IsCapturingToAndroid => _isCapturingToAndroid;

    public EmergencyHotkeyPreset EmergencyHotkey { get; set; } = EmergencyHotkeyPreset.CtrlAltShiftEsc;

    /// <summary>
    /// Fast O(1) synchronous predicate evaluated on Windows mouse movement when Windows owns input.
    /// Return true to transition into Android capture immediately on the crossed event.
    /// </summary>
    public Func<PhysicalPoint, bool>? CheckSpatialEntry { get; set; }

    public event Action? EmergencyReleaseRequested;
    public event Action? ToggleCaptureRequested;
    public event Action<string>? DiagnosticLog;

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(WindowsInputCaptureEngine));
            if (_hookThread != null) return;

            using var ready = new ManualResetEventSlim(false);
            Exception? startupError = null;

            _hookThread = new Thread(() =>
            {
                try
                {
                    _hookThreadId = NativeMethods.GetCurrentThreadId();
                    CreateParkWindow();
                    CreateRawInputWindow();
                    InstallHooks();
                    ready.Set();
                    RunMessageLoop();
                }
                catch (Exception ex)
                {
                    startupError = ex;
                    ready.Set();
                }
                finally
                {
                    CleanupNativeResources();
                }
            })
            {
                IsBackground = true,
                Name = "CrossSurface.Win32HookPump",
                Priority = ThreadPriority.AboveNormal
            };

            _hookThread.SetApartmentState(ApartmentState.STA);
            _hookThread.Start();
            ready.Wait();

            if (startupError != null)
            {
                throw new InvalidOperationException("Failed to initialize Win32 input capture hooks.", startupError);
            }
        }
    }

    public HidModifierMask CaptureAndReleaseHeldWindowsModifiers()
    {
        (ushort Vk, bool Extended, HidModifierMask Mask)[] modifiers =
        [
            (0xA2, false, HidModifierMask.LeftControl),
            (0xA3, true, HidModifierMask.RightControl),
            (0xA0, false, HidModifierMask.LeftShift),
            (0xA1, false, HidModifierMask.RightShift),
            (0xA4, false, HidModifierMask.LeftAlt),
            (0xA5, true, HidModifierMask.RightAlt),
            (0x5B, true, HidModifierMask.LeftGui),
            (0x5C, true, HidModifierMask.RightGui)
        ];

        var held = HidModifierMask.None;
        var inputs = new List<NativeMethods.INPUT>();

        foreach (var (vk, extended, mask) in modifiers)
        {
            if ((NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                held |= mask;
                inputs.Add(new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_KEYBOARD,
                    u = new NativeMethods.INPUTUNION
                    {
                        ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = vk,
                            dwFlags = NativeMethods.KEYEVENTF_KEYUP | (extended ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0)
                        }
                    }
                });
            }
        }

        if (inputs.Count > 0)
        {
            NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<NativeMethods.INPUT>());
        }

        return held;
    }

    public void EnterAndroidControl(PhysicalPoint? exitRestorePoint = null)
    {
        if (_hookThreadId == 0) return;

        if (exitRestorePoint.HasValue)
        {
            _savedExitPoint = exitRestorePoint.Value;
        }
        else if (NativeMethods.GetCursorPos(out var current))
        {
            _savedExitPoint = new PhysicalPoint(current.X, current.Y);
        }

        var monitors = DpiMonitorEnumerator.GetMonitors();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        _parkCenterPoint = primary is not null
            ? new PhysicalPoint(primary.Bounds.X + primary.Bounds.Width / 2, primary.Bounds.Y + primary.Bounds.Height / 2)
            : new PhysicalPoint(400, 400);

        _suppressUntilParked = true;
        NativeMethods.PostThreadMessageW(_hookThreadId, WM_PARK_CURSOR, IntPtr.Zero, IntPtr.Zero);
        DiagnosticLog?.Invoke($"Cursor parked; restore point ({_savedExitPoint.X},{_savedExitPoint.Y}).");
    }

    public void ExitAndroidControl(PhysicalPoint? overrideRestorePoint = null)
    {
        if (overrideRestorePoint.HasValue)
        {
            _savedExitPoint = overrideRestorePoint.Value;
        }

        _suppressUntilParked = false;
        _isCapturingToAndroid = false;
        if (_hookThreadId != 0)
        {
            NativeMethods.PostThreadMessageW(_hookThreadId, WM_UNPARK_CURSOR, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void CreateParkWindow()
    {
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        string className = $"CrossSurfaceCursorPark_{Environment.ProcessId}";
        _parkWndProc = ParkWndProc;

        var wc = new NativeMethods.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            lpfnWndProc = _parkWndProc,
            hInstance = hInstance,
            hCursor = IntPtr.Zero,
            lpszClassName = className
        };

        NativeMethods.RegisterClassExW(ref wc);

        _parkWindow = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
            className,
            "CrossSurfacePark",
            NativeMethods.WS_POPUP,
            0, 0, 1, 1,
            IntPtr.Zero,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
    }

    private void CreateRawInputWindow()
    {
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        string className = $"CrossSurfaceRawInput_{Environment.ProcessId}";
        _rawWndProc = RawWndProc;

        var wc = new NativeMethods.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            lpfnWndProc = _rawWndProc,
            hInstance = hInstance,
            hCursor = IntPtr.Zero,
            lpszClassName = className
        };

        NativeMethods.RegisterClassExW(ref wc);

        _rawInputWindow = NativeMethods.CreateWindowExW(
            0,
            className,
            "CrossSurfaceRawInput",
            0,
            0, 0, 0, 0,
            NativeMethods.HWND_MESSAGE,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (_rawInputWindow == IntPtr.Zero)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx(HWND_MESSAGE) failed.");
        }

        var devices = new[]
        {
            new NativeMethods.RAWINPUTDEVICE
            {
                usUsagePage = 0x01, // Generic Desktop
                usUsage = 0x02,     // Mouse
                dwFlags = NativeMethods.RIDEV_INPUTSINK,
                hwndTarget = _rawInputWindow
            }
        };

        if (!NativeMethods.RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>()))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "RegisterRawInputDevices failed.");
        }
    }

    private IntPtr ParkWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_SETCURSOR)
        {
            NativeMethods.SetCursor(IntPtr.Zero);
            return new IntPtr(1);
        }

        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private IntPtr RawWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_INPUT)
        {
            if (_isCapturingToAndroid)
            {
                ProcessRawMouseInput(lParam);
            }
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ProcessRawMouseInput(IntPtr hRawInput)
    {
        uint headerSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>();
        uint size = 0;
        if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size == 0)
        {
            return;
        }

        if (size > _rawInputBufferSize)
        {
            if (_rawInputBuffer != IntPtr.Zero) Marshal.FreeHGlobal(_rawInputBuffer);
            _rawInputBuffer = Marshal.AllocHGlobal((int)size);
            _rawInputBufferSize = (int)size;
        }

        if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, _rawInputBuffer, ref size, headerSize) != size)
        {
            return;
        }

        var header = Marshal.PtrToStructure<NativeMethods.RAWINPUTHEADER>(_rawInputBuffer);
        if (header.dwType != NativeMethods.RIM_TYPEMOUSE)
        {
            return;
        }

        var mouse = Marshal.PtrToStructure<NativeMethods.RAWMOUSE>(IntPtr.Add(_rawInputBuffer, (int)headerSize));
        if ((mouse.usFlags & NativeMethods.MOUSE_MOVE_ABSOLUTE) != 0)
        {
            return;
        }

        if (mouse.lLastX != 0 || mouse.lLastY != 0)
        {
            uint ts = unchecked((uint)Environment.TickCount);
            _events.Writer.TryWrite(new MouseMoveDeltaEvent(mouse.lLastX, mouse.lLastY, _parkCenterPoint.X, _parkCenterPoint.Y, ts));
        }
    }

    private void InstallHooks()
    {
        IntPtr hMod = NativeMethods.GetModuleHandleW(null);
        _mouseProc = MouseHookCallback;
        _keyboardProc = KeyboardHookCallback;

        _mouseHook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_MOUSE_LL, _mouseProc, hMod, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_MOUSE_LL) failed.");
        }

        _keyboardHook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, hMod, 0);
        if (_keyboardHook == IntPtr.Zero)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_KEYBOARD_LL) failed.");
        }
    }

    private void RunMessageLoop()
    {
        while (NativeMethods.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WM_PARK_CURSOR)
            {
                if (_parkWindow != IntPtr.Zero)
                {
                    NativeMethods.SetWindowPos(
                        _parkWindow,
                        NativeMethods.HWND_TOPMOST,
                        _parkCenterPoint.X,
                        _parkCenterPoint.Y,
                        1,
                        1,
                        NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
                }
                NativeMethods.SetCursorPos(_parkCenterPoint.X, _parkCenterPoint.Y);
                _suppressUntilParked = false;
                _isCapturingToAndroid = true;
                continue;
            }

            if (msg.message == WM_UNPARK_CURSOR)
            {
                if (_parkWindow != IntPtr.Zero)
                {
                    NativeMethods.ShowWindow(_parkWindow, NativeMethods.SW_HIDE);
                }
                NativeMethods.SetCursorPos(_savedExitPoint.X, _savedExitPoint.Y);
                continue;
            }

            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessageW(ref msg);
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
        if ((info.flags & NativeMethods.LLMHF_INJECTED) != 0)
        {
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        int msg = wParam.ToInt32();

        if (!_isCapturingToAndroid)
        {
            if (_suppressUntilParked)
            {
                return new IntPtr(1);
            }

            if (msg == NativeMethods.WM_MOUSEMOVE && CheckSpatialEntry != null)
            {
                if (CheckSpatialEntry(new PhysicalPoint(info.pt.X, info.pt.Y)))
                {
                    return new IntPtr(1);
                }
            }

            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        switch (msg)
        {
            case NativeMethods.WM_MOUSEMOVE:
                // Deltas come exclusively from Raw Input (WM_INPUT), immune to SetCursorPos jumps.
                return new IntPtr(1);
            case NativeMethods.WM_LBUTTONDOWN:
                _events.Writer.TryWrite(new MouseButtonEvent(MouseButtonKind.Left, InputAction.Down, info.time));
                return new IntPtr(1);
            case NativeMethods.WM_LBUTTONUP:
                _events.Writer.TryWrite(new MouseButtonEvent(MouseButtonKind.Left, InputAction.Up, info.time));
                return new IntPtr(1);
            case NativeMethods.WM_RBUTTONDOWN:
                _events.Writer.TryWrite(new MouseButtonEvent(MouseButtonKind.Right, InputAction.Down, info.time));
                return new IntPtr(1);
            case NativeMethods.WM_RBUTTONUP:
                _events.Writer.TryWrite(new MouseButtonEvent(MouseButtonKind.Right, InputAction.Up, info.time));
                return new IntPtr(1);
            case NativeMethods.WM_MBUTTONDOWN:
                _events.Writer.TryWrite(new MouseButtonEvent(MouseButtonKind.Middle, InputAction.Down, info.time));
                return new IntPtr(1);
            case NativeMethods.WM_MBUTTONUP:
                _events.Writer.TryWrite(new MouseButtonEvent(MouseButtonKind.Middle, InputAction.Up, info.time));
                return new IntPtr(1);
            case NativeMethods.WM_XBUTTONDOWN:
            {
                ushort xBtn = (ushort)(info.mouseData >> 16);
                var kind = xBtn == 1 ? MouseButtonKind.XButton1 : MouseButtonKind.XButton2;
                _events.Writer.TryWrite(new MouseButtonEvent(kind, InputAction.Down, info.time));
                return new IntPtr(1);
            }
            case NativeMethods.WM_XBUTTONUP:
            {
                ushort xBtn = (ushort)(info.mouseData >> 16);
                var kind = xBtn == 1 ? MouseButtonKind.XButton1 : MouseButtonKind.XButton2;
                _events.Writer.TryWrite(new MouseButtonEvent(kind, InputAction.Up, info.time));
                return new IntPtr(1);
            }
            case NativeMethods.WM_MOUSEWHEEL:
            {
                short wheel = unchecked((short)(info.mouseData >> 16));
                _events.Writer.TryWrite(new MouseScrollEvent(wheel, 0, info.time));
                return new IntPtr(1);
            }
            case NativeMethods.WM_MOUSEHWHEEL:
            {
                short hWheel = unchecked((short)(info.mouseData >> 16));
                _events.Writer.TryWrite(new MouseScrollEvent(0, hWheel, info.time));
                return new IntPtr(1);
            }
            default:
                return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
        if ((info.flags & NativeMethods.LLKHF_INJECTED) != 0)
        {
            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        int msg = wParam.ToInt32();
        bool isDown = msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
        bool isUp = msg is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;

        // Evaluate safety & mode hotkeys BEFORE any Android forwarding.
        if (isDown)
        {
            if (IsEmergencyHotkeyPressed(info.vkCode))
            {
                ExitAndroidControl();
                EmergencyReleaseRequested?.Invoke();
                return new IntPtr(1);
            }

            if (AreCtrlAltShiftHeld() && info.vkCode == NativeMethods.VK_A)
            {
                _suppressNextToggleKeyUp = true;
                ToggleCaptureRequested?.Invoke();
                return new IntPtr(1);
            }
        }

        if (isUp && _suppressNextToggleKeyUp && info.vkCode == NativeMethods.VK_A)
        {
            _suppressNextToggleKeyUp = false;
            return new IntPtr(1);
        }

        if (!_isCapturingToAndroid)
        {
            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        if (isDown || isUp)
        {
            bool isExtended = (info.flags & NativeMethods.LLKHF_EXTENDED) != 0;
            _events.Writer.TryWrite(new KeyInputEvent(
                (ushort)info.vkCode,
                (ushort)info.scanCode,
                isExtended,
                isDown ? InputAction.Down : InputAction.Up,
                info.time));
            return new IntPtr(1);
        }

        return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private bool IsEmergencyHotkeyPressed(uint vkCode)
    {
        bool ctrl = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
        bool alt = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
        bool shift = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;

        return EmergencyHotkey switch
        {
            EmergencyHotkeyPreset.CtrlAltPause => ctrl && alt && vkCode == NativeMethods.VK_PAUSE,
            EmergencyHotkeyPreset.CtrlShiftF12 => ctrl && shift && vkCode == NativeMethods.VK_F12,
            _ => ctrl && alt && shift && vkCode == NativeMethods.VK_ESCAPE
        };
    }

    private static bool AreCtrlAltShiftHeld()
    {
        bool ctrl = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
        bool alt = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
        bool shift = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;
        return ctrl && alt && shift;
    }

    private void CleanupNativeResources()
    {
        _isCapturingToAndroid = false;
        _suppressUntilParked = false;

        if (_mouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        if (_keyboardHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_rawInputWindow != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_rawInputWindow);
            _rawInputWindow = IntPtr.Zero;
        }

        if (_parkWindow != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_parkWindow);
            _parkWindow = IntPtr.Zero;
        }

        if (_rawInputBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_rawInputBuffer);
            _rawInputBuffer = IntPtr.Zero;
            _rawInputBufferSize = 0;
        }
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            _disposed = true;
            _isCapturingToAndroid = false;
            _suppressUntilParked = false;

            if (_hookThreadId != 0)
            {
                NativeMethods.PostThreadMessageW(_hookThreadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
        }

        _hookThread?.Join(TimeSpan.FromSeconds(2));
        _events.Writer.TryComplete();
    }
}
