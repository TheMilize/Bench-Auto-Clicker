using System.Runtime.InteropServices;

namespace BenchAutoClicker;

/// <summary>
/// Whether the foreground app has taken the cursor for itself, as a game does while the mouse turns the
/// camera: the cursor is hidden, or held in a tiny area (usually the centre). A cursor merely kept inside
/// a game window (menus) is not locked: there, positions still mean something.
/// </summary>
internal static class CursorLock
{
    private const int CursorShowing = 0x1;
    private const int TinyClip = 32;

    public static bool IsLocked()
    {
        var info = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
        if (GetCursorInfo(ref info) && (info.Flags & CursorShowing) == 0) return true;
        return GetClipCursor(out var clip) && clip.Right - clip.Left <= TinyClip && clip.Bottom - clip.Top <= TinyClip;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorInfo(ref CURSORINFO info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClipCursor(out RECT rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int Size;
        public int Flags;
        public IntPtr Cursor;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
