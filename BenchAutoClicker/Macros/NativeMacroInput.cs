using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace BenchAutoClicker;

/// <summary>SendInput-based macro input. Presses aimed at Bench Auto Clicker itself are refused.</summary>
internal sealed class NativeMacroInput : IMacroInput
{
    public static NativeMacroInput Instance { get; } = new();

    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint KeyEventExtended = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventUnicode = 0x0004;
    private const uint KeyEventScanCode = 0x0008;
    private const uint MouseMove = 0x0001;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008;
    private const uint MouseRightUp = 0x0010;
    private const uint MouseMiddleDown = 0x0020;
    private const uint MouseMiddleUp = 0x0040;
    private const uint MouseXDown = 0x0080;
    private const uint MouseXUp = 0x0100;
    private const uint MouseWheel = 0x0800;
    private const uint MouseHWheel = 0x1000;
    private const uint MouseVirtualDesk = 0x4000;
    private const uint MouseAbsolute = 0x8000;
    private const uint GaRoot = 2;

    public bool Key(ushort virtualKey, bool down)
    {
        if (down && ForegroundIsOwnProcess()) return false;
        Send([KeyInput(virtualKey, !down)], !down);
        return true;
    }

    public bool TypeText(string text)
    {
        if (ForegroundIsOwnProcess()) return false;
        var inputs = new List<INPUT>(text.Length * 2);
        foreach (var character in text.Replace("\r\n", "\n"))
        {
            if (character == '\n' || character == '\t')
            {
                var key = character == '\n' ? (ushort)0x0D : (ushort)0x09;
                inputs.Add(KeyInput(key, false));
                inputs.Add(KeyInput(key, true));
                continue;
            }
            inputs.Add(UnicodeInput(character, false));
            inputs.Add(UnicodeInput(character, true));
        }
        if (inputs.Count > 0) Send(inputs.ToArray(), false);
        return true;
    }

    public void MoveTo(Point point) => Send([MoveInput(point)], false);

    public void MoveBy(int dx, int dy) => Send([new INPUT
    {
        Type = InputMouse,
        Data = new InputUnion { Mouse = new MOUSEINPUT { Dx = dx, Dy = dy, Flags = MouseMove } }
    }], false);

    public bool IsPointerLocked() => CursorLock.IsLocked();

    public IDisposable? WatchUser() => UserMouse.Watch();

    public int UserTakeovers => UserMouse.Takeovers;

    public Point GetCursor() => NativeInterop.GetCursorPosition();

    public bool Button(MacroButton button, bool down)
    {
        if (down && PointIsOwnProcess(GetCursor())) return false;
        var (flags, data) = button switch
        {
            MacroButton.Right => (down ? MouseRightDown : MouseRightUp, 0u),
            MacroButton.Middle => (down ? MouseMiddleDown : MouseMiddleUp, 0u),
            MacroButton.X1 => (down ? MouseXDown : MouseXUp, 1u),
            MacroButton.X2 => (down ? MouseXDown : MouseXUp, 2u),
            _ => (down ? MouseLeftDown : MouseLeftUp, 0u)
        };
        Send([new INPUT { Type = InputMouse, Data = new InputUnion { Mouse = new MOUSEINPUT { Flags = flags, MouseData = data } } }], !down);
        return true;
    }

    public bool Wheel(int delta, bool horizontal)
    {
        if (PointIsOwnProcess(GetCursor())) return false;
        Send([new INPUT
        {
            Type = InputMouse,
            Data = new InputUnion { Mouse = new MOUSEINPUT { Flags = horizontal ? MouseHWheel : MouseWheel, MouseData = unchecked((uint)delta) } }
        }], false);
        return true;
    }

    public int GetPixel(Point point)
    {
        var deviceContext = GetDC(IntPtr.Zero);
        if (deviceContext == IntPtr.Zero) return -1;
        try
        {
            var color = GetPixel(deviceContext, point.X, point.Y);
            if (color == 0xFFFFFFFF) return -1;
            // COLORREF is 0x00BBGGRR.
            return (int)(((color & 0xFF) << 16) | (color & 0xFF00) | ((color >> 16) & 0xFF));
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, deviceContext);
        }
    }

    public string GetForegroundTitle() => WindowTitle(GetForegroundWindow());

    public bool Focus(string titleContains)
    {
        var target = IntPtr.Zero;
        var ownProcess = (uint)Environment.ProcessId;
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window)) return true;
            GetWindowThreadProcessId(window, out var processId);
            if (processId == ownProcess) return true;
            if (!WindowTitle(window).Contains(titleContains, StringComparison.OrdinalIgnoreCase)) return true;
            target = window;
            return false;
        }, IntPtr.Zero);
        if (target == IntPtr.Zero) return false;
        if (IsIconic(target)) ShowWindow(target, 9);

        // Windows only lets the foreground thread change focus; join its input queue briefly.
        var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var currentThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != currentThread &&
            AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            BringWindowToTop(target);
            SetForegroundWindow(target);
        }
        finally
        {
            if (attached) AttachThreadInput(currentThread, foregroundThread, false);
        }
        return GetForegroundWindow() == target;
    }

    private static string WindowTitle(IntPtr window)
    {
        if (window == IntPtr.Zero) return string.Empty;
        var length = GetWindowTextLength(window);
        if (length <= 0) return string.Empty;
        var builder = new StringBuilder(length + 1);
        GetWindowText(window, builder, builder.Capacity);
        return builder.ToString();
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
        var window = GetAncestor(WindowFromPoint(new POINT(point.X, point.Y)), GaRoot);
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    private static INPUT KeyInput(ushort virtualKey, bool up)
    {
        var scan = (ushort)MapVirtualKey(virtualKey, 0);
        var flags = up ? KeyEventKeyUp : 0;
        if (MacroKeys.IsExtended(virtualKey)) flags |= KeyEventExtended;
        // Scan codes reach games that ignore virtual keys. Numpad keys keep their virtual
        // key because their scan codes collide with navigation keys when NumLock is off.
        var useScanCode = scan != 0 && virtualKey is not (>= 0x60 and <= 0x6F);
        if (useScanCode) flags |= KeyEventScanCode;
        return new INPUT
        {
            Type = InputKeyboard,
            Data = new InputUnion
            {
                Keyboard = new KEYBDINPUT { VirtualKey = useScanCode ? (ushort)0 : virtualKey, ScanCode = scan, Flags = flags }
            }
        };
    }

    private static INPUT UnicodeInput(char character, bool up) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion
        {
            Keyboard = new KEYBDINPUT { ScanCode = character, Flags = KeyEventUnicode | (up ? KeyEventKeyUp : 0) }
        }
    };

    private static INPUT MoveInput(Point point)
    {
        var left = GetSystemMetrics(76);
        var top = GetSystemMetrics(77);
        var width = Math.Max(2, GetSystemMetrics(78));
        var height = Math.Max(2, GetSystemMetrics(79));
        var x = Math.Clamp(point.X, left, left + width - 1);
        var y = Math.Clamp(point.Y, top, top + height - 1);
        return new INPUT
        {
            Type = InputMouse,
            Data = new InputUnion
            {
                Mouse = new MOUSEINPUT
                {
                    // Windows maps n to pixel ⌊n·size/65536⌋: the smallest n of the wanted pixel lands exactly on it.
                    Dx = Math.Min(65535, (int)Math.Ceiling((x - left) * 65536d / width)),
                    Dy = Math.Min(65535, (int)Math.Ceiling((y - top) * 65536d / height)),
                    Flags = MouseMove | MouseAbsolute | MouseVirtualDesk
                }
            }
        };
    }

    private static void Send(INPUT[] inputs, bool bestEffort)
    {
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent == inputs.Length || bestEffort) return;
        throw new Win32Exception(Marshal.GetLastWin32Error(), MacroText.T(
            "Windows не приняла ввод макроса. Возможно, целевое окно запущено от администратора.",
            "Windows did not accept the macro input. The target app may be running as administrator."));
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, INPUT[] inputs, int inputSize);



    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr deviceContext);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr deviceContext, int x, int y);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maximum);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool doAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct POINT(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT Mouse;
        [FieldOffset(0)] public KEYBDINPUT Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }
}
