using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace BenchAutoClicker;

/// <summary>
/// Captures physical keyboard and mouse input with low-level hooks. Injected input (including
/// macro playback) and input aimed at Bench Auto Clicker are ignored. The stop key is swallowed.
/// </summary>
/// <remarks>
/// The hooks run on their own thread with its own message loop. Windows calls a low-level hook on the
/// thread that installed it; on a busy UI thread callbacks arrive late and, past the system timeout,
/// are skipped. A missed key-up made a key look held until the end of the recording. Timestamps come
/// from the input event itself, not from when the callback ran, so hold durations stay exact.
/// Mouse motion is also read through Raw Input: games lock the cursor and turn the camera from the
/// device's relative motion, which the cursor position does not show.
/// </remarks>
internal sealed class MacroHookRecorder : IDisposable
{
    public const ushort StopKey = 0x77; // F8

    private const int KeyboardHook = 13;
    private const int MouseHook = 14;
    private const uint KeyboardInjected = 0x10;
    private const uint MouseInjected = 0x01;
    private const uint GaRoot = 2;
    private const uint WmQuit = 0x0012;
    private const uint WmInput = 0x00FF;
    private const uint RidevInputSink = 0x00000100;
    private const uint RidevRemove = 0x00000001;
    private const uint RidInput = 0x10000003;
    private const uint RimTypeMouse = 0;
    private const ushort MouseMoveAbsolute = 0x01;
    private static readonly IntPtr MessageOnlyParent = new(-3);

    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private readonly object _gate = new();
    private readonly List<RecordedEvent> _events = [];
    private readonly Stopwatch _clock = new();
    private readonly HashSet<MacroButton> _skippedButtons = [];
    private readonly HashSet<uint> _recordedKeys = [];
    private readonly SynchronizationContext? _context;
    private Thread? _thread;
    private uint _threadId;
    private uint _startTick;
    private bool _stopRaised;

    public MacroHookRecorder()
    {
        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
        _context = SynchronizationContext.Current;
    }

    public event Action? StopRequested;

    /// <summary>Number of events recorded so far (cheap, for a live counter).</summary>
    public int EventCount
    {
        get
        {
            lock (_gate) return _events.Count;
        }
    }

    /// <summary>A snapshot of the events recorded so far.</summary>
    public IReadOnlyList<RecordedEvent> Events
    {
        get
        {
            lock (_gate) return _events.ToArray();
        }
    }

    public bool IsRecording => _thread is not null;
    public TimeSpan Elapsed => _clock.Elapsed;

    public void Start()
    {
        if (IsRecording) return;
        lock (_gate) _events.Clear();
        _skippedButtons.Clear();
        _recordedKeys.Clear();
        _stopRaised = false;
        using var ready = new ManualResetEventSlim();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var keyboard = IntPtr.Zero;
            var mouse = IntPtr.Zero;
            var rawWindow = IntPtr.Zero;
            var rawRegistered = false;
            try
            {
                _threadId = GetCurrentThreadId();
                var module = GetModuleHandle(null);
                keyboard = SetWindowsHookEx(KeyboardHook, _keyboardProc, module, 0);
                if (keyboard == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                mouse = SetWindowsHookEx(MouseHook, _mouseProc, module, 0);
                if (mouse == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                // Optional: without Raw Input only the cursor position is recorded.
                rawWindow = CreateWindowEx(0, "STATIC", string.Empty, 0, 0, 0, 0, 0, MessageOnlyParent, IntPtr.Zero, module, IntPtr.Zero);
                if (rawWindow != IntPtr.Zero)
                {
                    RAWINPUTDEVICE[] devices = [new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = RidevInputSink, Target = rawWindow }];
                    rawRegistered = RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
                }
                _startTick = unchecked((uint)Environment.TickCount);
                _clock.Restart();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            ready.Set();
            try
            {
                if (failure is null)
                {
                    while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                    {
                        if (message.Message == WmInput) ReadRawInput(message.LParam, message.Time);
                        TranslateMessage(ref message);
                        DispatchMessage(ref message);
                    }
                }
            }
            finally
            {
                if (keyboard != IntPtr.Zero) UnhookWindowsHookEx(keyboard);
                if (mouse != IntPtr.Zero) UnhookWindowsHookEx(mouse);
                if (rawRegistered)
                {
                    RAWINPUTDEVICE[] remove = [new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = RidevRemove, Target = IntPtr.Zero }];
                    RegisterRawInputDevices(remove, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
                }
                if (rawWindow != IntPtr.Zero) DestroyWindow(rawWindow);
            }
        })
        {
            IsBackground = true,
            Name = "Bench macro recorder",
            Priority = ThreadPriority.AboveNormal
        };
        thread.Start();
        ready.Wait();
        if (failure is not null)
        {
            thread.Join(1000);
            throw failure as Win32Exception ?? new Win32Exception(failure.Message);
        }
        _thread = thread;
    }

    public void Stop()
    {
        var thread = _thread;
        if (thread is null) return;
        _thread = null;
        PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        thread.Join(2000);
        _clock.Stop();
    }

    private IntPtr KeyboardCallback(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
            var down = message is 0x0100 or 0x0104;
            if ((info.Flags & KeyboardInjected) == 0)
            {
                if (info.VirtualKey == StopKey)
                {
                    if (down && !_stopRaised)
                    {
                        _stopRaised = true;
                        Raise();
                    }
                    return 1;
                }
                if (info.VirtualKey is > 0 and < 255)
                {
                    // A release always pairs with its recorded press, even if the focus moved to
                    // Bench meanwhile; presses aimed at Bench itself are not recorded.
                    var record = down
                        ? _recordedKeys.Contains(info.VirtualKey) || (!ForegroundIsOwnProcess() && _recordedKeys.Add(info.VirtualKey))
                        : _recordedKeys.Remove(info.VirtualKey);
                    if (record) Add(new RecordedEvent(Time(info.Time), down ? RecordedKind.KeyDown : RecordedKind.KeyUp, (ushort)info.VirtualKey));
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private IntPtr MouseCallback(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data);
            if ((info.Flags & MouseInjected) == 0)
            {
                var point = new Point(info.Point.X, info.Point.Y);
                var high = (short)((info.MouseData >> 16) & 0xFFFF);
                var time = Time(info.Time);
                switch ((int)message)
                {
                    case 0x0200:
                        Add(new RecordedEvent(time, RecordedKind.Move, Position: point, Locked: CursorLock.IsLocked()));
                        break;
                    case 0x0201: Button(MacroButton.Left, true, point, time); break;
                    case 0x0202: Button(MacroButton.Left, false, point, time); break;
                    case 0x0204: Button(MacroButton.Right, true, point, time); break;
                    case 0x0205: Button(MacroButton.Right, false, point, time); break;
                    case 0x0207: Button(MacroButton.Middle, true, point, time); break;
                    case 0x0208: Button(MacroButton.Middle, false, point, time); break;
                    case 0x020B: Button(high == 2 ? MacroButton.X2 : MacroButton.X1, true, point, time); break;
                    case 0x020C: Button(high == 2 ? MacroButton.X2 : MacroButton.X1, false, point, time); break;
                    case 0x020A:
                    case 0x020E:
                        if (!PointIsOwnProcess(point))
                            Add(new RecordedEvent(time, RecordedKind.Wheel, Position: point, Delta: high, Horizontal: (int)message == 0x020E));
                        break;
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    /// <summary>Relative motion of a physical mouse (no device handle means injected input: skipped).</summary>
    private void ReadRawInput(IntPtr handle, uint time)
    {
        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(handle, RidInput, IntPtr.Zero, ref size, headerSize) != 0 || size == 0) return;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(handle, RidInput, buffer, ref size, headerSize) != size) return;
            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (header.Type != RimTypeMouse || header.Device == IntPtr.Zero) return;
            var mouse = buffer + (int)headerSize;
            var flags = (ushort)Marshal.ReadInt16(mouse);
            if ((flags & MouseMoveAbsolute) != 0) return; // tablets and remote desktops report positions, not motion
            var dx = Marshal.ReadInt32(mouse, 12);
            var dy = Marshal.ReadInt32(mouse, 16);
            if (dx == 0 && dy == 0) return;
            Add(new RecordedEvent(Time(time), RecordedKind.RawMove, Position: new Point(dx, dy), Locked: CursorLock.IsLocked()));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void Button(MacroButton button, bool down, Point point, long time)
    {
        if (down)
        {
            if (PointIsOwnProcess(point))
            {
                _skippedButtons.Add(button);
                return;
            }
        }
        else if (_skippedButtons.Remove(button))
        {
            return;
        }
        Add(new RecordedEvent(time, down ? RecordedKind.ButtonDown : RecordedKind.ButtonUp, Button: button, Position: point, Locked: CursorLock.IsLocked()));
    }

    private void Add(RecordedEvent item)
    {
        lock (_gate) _events.Add(item);
    }

    /// <summary>Milliseconds since the recording started, from the event's own timestamp.</summary>
    private long Time(uint eventTick)
    {
        var elapsed = unchecked((int)(eventTick - _startTick));
        // A missing or bogus timestamp (0, or far from now) falls back to the recorder clock.
        var now = _clock.ElapsedMilliseconds;
        return elapsed < 0 || elapsed > now + 1000 ? now : elapsed;
    }

    private void Raise()
    {
        // Hook callbacks must return quickly; handle the stop request on the UI thread.
        if (_context is not null) _context.Post(_ => StopRequested?.Invoke(), null);
        else StopRequested?.Invoke();
    }

    private static bool ForegroundIsOwnProcess()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    private static bool PointIsOwnProcess(Point point)
    {
        var window = GetAncestor(WindowFromPoint(new POINT { X = point.X, Y = point.Y }), GaRoot);
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    public void Dispose() => Stop();

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int hookType, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG message, IntPtr window, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG message);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr Window;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public POINT Point;
        public uint Private;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }
}
