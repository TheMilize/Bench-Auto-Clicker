using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace BenchAutoClicker;

/// <summary>
/// Captures physical keyboard and mouse input with low-level hooks. Injected input (including
/// macro playback) and input aimed at Bench Auto Clicker are ignored. The stop key is swallowed.
/// </summary>
internal sealed class MacroHookRecorder : IDisposable
{
    public const ushort StopKey = 0x77; // F8

    private const int KeyboardHook = 13;
    private const int MouseHook = 14;
    private const uint KeyboardInjected = 0x10;
    private const uint MouseInjected = 0x01;
    private const uint GaRoot = 2;

    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private readonly List<RecordedEvent> _events = [];
    private readonly Stopwatch _clock = new();
    private readonly HashSet<MacroButton> _skippedButtons = [];
    private readonly SynchronizationContext? _context;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private bool _stopRaised;

    public MacroHookRecorder()
    {
        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
        _context = SynchronizationContext.Current;
    }

    public event Action? StopRequested;

    public IReadOnlyList<RecordedEvent> Events => _events;
    public bool IsRecording => _keyboardHook != IntPtr.Zero;
    public TimeSpan Elapsed => _clock.Elapsed;

    public void Start()
    {
        if (IsRecording) return;
        _events.Clear();
        _skippedButtons.Clear();
        _stopRaised = false;
        var module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(KeyboardHook, _keyboardProc, module, 0);
        if (_keyboardHook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        _mouseHook = SetWindowsHookEx(MouseHook, _mouseProc, module, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            Stop();
            throw new Win32Exception(error);
        }
        _clock.Restart();
    }

    public void Stop()
    {
        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = IntPtr.Zero;
        _mouseHook = IntPtr.Zero;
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
                if (!ForegroundIsOwnProcess() && info.VirtualKey is > 0 and < 255)
                {
                    _events.Add(new RecordedEvent(Now, down ? RecordedKind.KeyDown : RecordedKind.KeyUp, (ushort)info.VirtualKey));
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
                switch ((int)message)
                {
                    case 0x0200:
                        _events.Add(new RecordedEvent(Now, RecordedKind.Move, Position: point));
                        break;
                    case 0x0201: Button(MacroButton.Left, true, point); break;
                    case 0x0202: Button(MacroButton.Left, false, point); break;
                    case 0x0204: Button(MacroButton.Right, true, point); break;
                    case 0x0205: Button(MacroButton.Right, false, point); break;
                    case 0x0207: Button(MacroButton.Middle, true, point); break;
                    case 0x0208: Button(MacroButton.Middle, false, point); break;
                    case 0x020B: Button(high == 2 ? MacroButton.X2 : MacroButton.X1, true, point); break;
                    case 0x020C: Button(high == 2 ? MacroButton.X2 : MacroButton.X1, false, point); break;
                    case 0x020A:
                    case 0x020E:
                        if (!PointIsOwnProcess(point))
                            _events.Add(new RecordedEvent(Now, RecordedKind.Wheel, Position: point, Delta: high, Horizontal: (int)message == 0x020E));
                        break;
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private void Button(MacroButton button, bool down, Point point)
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
        _events.Add(new RecordedEvent(Now, down ? RecordedKind.ButtonDown : RecordedKind.ButtonUp, Button: button, Position: point));
    }

    private long Now => _clock.ElapsedMilliseconds;

    private void Raise()
    {
        // Hook callbacks must return quickly; handle the stop request after this message.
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
