using System.Runtime.InteropServices;

namespace BenchAutoClicker;

/// <summary>
/// Notices when the person moves the real mouse, so a macro that has only mouse motion left to play
/// can hand the mouse back at once. Injected input has no device handle and is not counted.
/// Also reports the side and middle buttons, which cannot be global hotkeys in Windows; they still
/// reach the window under the cursor. Runs only while somebody is watching.
/// </summary>
internal static class UserMouse
{
    /// <summary>Device counts in one continuous movement that mean "I am using the mouse", not desk vibration.</summary>
    private const int TakeoverCounts = 30;
    private const int BurstGapMilliseconds = 100;
    private const uint WmQuit = 0x0012;
    private const uint WmInput = 0x00FF;
    private static readonly object Gate = new();
    private static int s_watchers;
    private static uint s_threadId;
    private static Thread? s_thread;
    private static int s_takeovers;

    /// <summary>Grows each time the person makes a deliberate movement.</summary>
    public static int Takeovers => Volatile.Read(ref s_takeovers);

    /// <summary>A real middle (4) or side (5, 6) button was pressed; the value is its virtual-key code. Raised on the listener thread.</summary>
    public static event Action<int>? ButtonPressed;

    public static IDisposable Watch()
    {
        lock (Gate)
        {
            if (s_watchers++ == 0) Start();
        }
        return new Watcher();
    }

    private static void Start()
    {
        using var ready = new ManualResetEventSlim();
        s_thread = new Thread(() => Listen(ready)) { IsBackground = true, Name = "Bench user mouse" };
        s_thread.Start();
        ready.Wait();
    }

    private static void Listen(ManualResetEventSlim ready)
    {
        s_threadId = GetCurrentThreadId();
        var window = CreateWindowEx(0, "STATIC", string.Empty, 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        var registered = window != IntPtr.Zero && Register(0x100, window);
        ready.Set();
        var moved = 0;
        var buffer = new byte[8 + 2 * IntPtr.Size + 24];
        uint last = 0;
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Id == WmInput && Read(message.LParam, buffer) is var motion and > 0)
            {
                if (unchecked(message.Time - last) > BurstGapMilliseconds) moved = 0;
                last = message.Time;
                moved += motion;
                if (moved >= TakeoverCounts)
                {
                    moved = 0;
                    Interlocked.Increment(ref s_takeovers);
                }
            }
            DispatchMessage(ref message);
        }
        if (registered) Register(0x1, IntPtr.Zero);
        if (window != IntPtr.Zero) DestroyWindow(window);
    }

    private static bool Register(uint flags, IntPtr window) =>
        RegisterRawInputDevices([new DEVICE { Page = 1, Usage = 2, Flags = flags, Target = window }], 1, (uint)Marshal.SizeOf<DEVICE>());

    private static int Read(IntPtr handle, byte[] buffer)
    {
        var header = 8 + 2 * IntPtr.Size;
        var size = (uint)buffer.Length;
        if (GetRawInputData(handle, 0x10000003, buffer, ref size, (uint)header) is 0 or uint.MaxValue) return 0;
        var device = IntPtr.Size == 8 ? BitConverter.ToInt64(buffer, 8) : BitConverter.ToInt32(buffer, 8);
        var isMouse = BitConverter.ToUInt32(buffer, 0) == 0;
        if (isMouse && device != 0 && PressedButton(BitConverter.ToUInt16(buffer, header + 4)) is var button and > 0)
            ButtonPressed?.Invoke(button);
        var absolute = (BitConverter.ToUInt16(buffer, header) & 1) != 0;
        if (!isMouse || device == 0 || absolute) return 0;
        return Math.Abs(BitConverter.ToInt32(buffer, header + 12)) + Math.Abs(BitConverter.ToInt32(buffer, header + 16));
    }

    /// <summary>Maps RI_MOUSE_* "button down" flags to virtual-key codes; 0 for anything else.</summary>
    internal static int PressedButton(ushort flags) =>
        (flags & 0x0040) != 0 ? 5 : (flags & 0x0100) != 0 ? 6 : (flags & 0x0010) != 0 ? 4 : 0;

    private sealed class Watcher : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            lock (Gate)
            {
                if (--s_watchers > 0) return;
                PostThreadMessage(s_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
                s_thread?.Join(1000);
                s_thread = null;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE
    {
        public ushort Page;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(DEVICE[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, byte[] data, ref uint size, uint headerSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string name, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG message, IntPtr window, uint first, uint last);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG message);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
