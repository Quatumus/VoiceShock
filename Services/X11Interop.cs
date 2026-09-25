using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace VoiceShock.Services;

/// <summary>
/// Minimal X11 interop used to make a window non-activating (no focus steal).
///
/// On X11 and XWayland, a newly mapped window can steal keyboard focus from
/// whatever window the user is working in, depending on the window manager's
/// focus policy. Two standard mechanisms tell the window manager "do not
/// activate this window":
///
///  - EWMH: <c>_NET_WM_USER_TIME</c> set to 0 explicitly asks that the window
///    must not get focus when it is mapped (window managers such as KWin read
///    this on every map).
///  - ICCCM: <c>WM_HINTS.input = 0</c> declares that the window does not
///    accept input, which also disqualifies it from focus.
///
/// Both properties are set from a separate, long-lived X11 connection (the
/// same pattern xprop/xdotool use), so no Avalonia internals are needed. The
/// connection is opened lazily on first use and intentionally never closed:
/// it is only relevant for the lifetime of the process, and closing it would
/// not affect the properties that were already stored server-side.
///
/// All of this is a no-op on non-Linux platforms (Windows and macOS honor
/// <c>ShowActivated = false</c> natively).
/// </summary>
internal static partial class X11Interop
{
    private const string X11Library = "libX11.so.6";

    // X11 property modes (PropModeReplace) and WM_HINTS flag bits.
    private const int PropertyModeReplace = 0;
    private static readonly IntPtr WmHintsInputHint = new(0x2);
    private static readonly IntPtr WmHintsStateHint = new(0x4);

    // X11 initial window state: NormalState (1).
    private const int NormalState = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct XwmHints
    {
        public IntPtr flags;
        public int input;
        public int initial_state;
        public IntPtr icon_pixmap;
        public IntPtr icon_window;
        public int icon_x;
        public int icon_y;
    }

    private static readonly Lazy<IntPtr> Display = new(() => OpenDisplay(null));
    private static readonly Lazy<IntPtr> NetWmUserTimeAtom = new(
        () => InternAtom(Display.Value, "_NET_WM_USER_TIME", true));
    private static readonly Lazy<IntPtr> CardinalAtom = new(
        () => InternAtom(Display.Value, "CARDINAL", true));
    private static readonly Lazy<IntPtr> WmHintsAtom = new(
        () => InternAtom(Display.Value, "WM_HINTS", true));

    [LibraryImport(X11Library, EntryPoint = "XOpenDisplay", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr OpenDisplay(string? display);

    [LibraryImport(X11Library, EntryPoint = "XInternAtom", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr InternAtom(
        IntPtr display, string name, [MarshalAs(UnmanagedType.U1)] bool onlyIfExists);

    [LibraryImport(X11Library, EntryPoint = "XChangeProperty")]
    private static partial void ChangeProperty(
        IntPtr display,
        IntPtr window,
        IntPtr property,
        IntPtr type,
        int format,
        int mode,
        IntPtr data,
        int nelements);

    [LibraryImport(X11Library, EntryPoint = "XSetWMHints")]
    private static partial void SetWmHints(IntPtr display, IntPtr window, ref XwmHints hints);

    [LibraryImport(X11Library, EntryPoint = "XGetWindowProperty")]
    private static partial int GetWindowProperty(
        IntPtr display,
        IntPtr window,
        IntPtr property,
        IntPtr longOffset,
        IntPtr longLength,
        [MarshalAs(UnmanagedType.U1)] bool deleteProperty,
        IntPtr reqType,
        out IntPtr actualType,
        out uint actualFormat,
        out uint nItems,
        out uint bytesAfter,
        out IntPtr data);

    [LibraryImport(X11Library, EntryPoint = "XFree")]
    private static partial void Free(IntPtr data);

    /// <summary>
    /// Marks the given X11 window as non-activating so that mapping it does
    /// not steal keyboard focus from the currently focused window.
    /// </summary>
    /// <param name="x11WindowId">
    /// The XID of the window (the <c>Handle</c> from the window's platform
    /// handle). Must be valid before the window is mapped, which for an
    /// Avalonia window is the case right after construction.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the properties were set,
    /// <see langword="false"/> when there is nothing to do (not on Linux,
    /// invalid window id, or no X11 display available).
    /// </returns>
    public static bool MarkNonActivating(IntPtr x11WindowId)
    {
        if (!OperatingSystem.IsLinux() || x11WindowId == IntPtr.Zero)
        {
            Console.WriteLine($"[X11] skip: linux={OperatingSystem.IsLinux()} xid={x11WindowId}");
            return false;
        }

        var display = Display.Value;
        if (display == IntPtr.Zero)
        {
            // No X11 display (e.g. a pure Wayland session without XWayland).
            Console.WriteLine("[X11] skip: no display");
            return false;
        }

        Console.WriteLine($"[X11] xid={x11WindowId} display={display}");

        try
        {
            // EWMH: explicitly ask the window manager not to activate this
            // window (user time of 0 means "do not focus on map").
            var zero = new byte[4];
            var pinned = GCHandle.Alloc(zero, GCHandleType.Pinned);
            try
            {
                ChangeProperty(
                    display,
                    x11WindowId,
                    NetWmUserTimeAtom.Value,
                    CardinalAtom.Value,
                    32,
                    PropertyModeReplace,
                    pinned.AddrOfPinnedObject(),
                    1);
            }
            finally
            {
                pinned.Free();
            }

            Console.WriteLine(
                $"[X11] userTimeAtom={NetWmUserTimeAtom.Value} cardinalAtom={CardinalAtom.Value}");

            // ICCCM: the window does not accept input. XSetWMHints flushes
            // the connection, so both requests reach the server before the
            // window is mapped.
            var hints = new XwmHints
            {
                flags = WmHintsInputHint | WmHintsStateHint,
                input = 0,
                initial_state = NormalState
            };
            SetWmHints(display, x11WindowId, ref hints);
            Console.WriteLine("[X11] properties set");

            // Diagnostic: read back from our own connection.
            int rc1 = GetWindowProperty(display, x11WindowId, NetWmUserTimeAtom.Value, IntPtr.Zero, 1,
                false, IntPtr.Zero, out var at1, out var af1, out var n1, out var ba1, out var d1);
            Console.WriteLine($"[X11] readback user_time rc={rc1} type={at1} fmt={af1} n={n1} d={d1}");
            if (d1 != IntPtr.Zero)
            {
                Free(d1);
            }
            int rc2 = GetWindowProperty(display, x11WindowId, WmHintsAtom.Value, IntPtr.Zero, 8,
                false, IntPtr.Zero, out var at2, out var af2, out var n2, out var ba2, out var d2);
            var items = new int[8];
            if (d2 != IntPtr.Zero)
            {
                for (var i = 0; i < 8; i++)
                {
                    items[i] = Marshal.ReadInt32(d2, i * 4);
                }
                Free(d2);
            }
            Console.WriteLine(
                $"[X11] readback wm_hints rc={rc2} type={at2} fmt={af2} n={n2} items=[{string.Join(",", items)}]");

            // The read-back round-trip guarantees the server processed our
            // property requests before this method returns.
            return rc1 == 0 && n1 == 1 && rc2 == 0 && n2 == 8;
        }
        catch (Exception ex)
        {
            // Focus-steal protection is best-effort; never break the toast.
            Console.WriteLine($"[X11] exception: {ex}");
            return false;
        }
    }
}