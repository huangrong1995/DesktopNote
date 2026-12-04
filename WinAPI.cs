using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace DesktopNote
{
    class WinAPI
    {
        #region ToolWindow
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_APPWINDOW = 0x00040000;

        public static int SetToolWindow(Window win)
        {
            var handle = new WindowInteropHelper(win).Handle;
            return SetWindowLong(handle, GWL_EXSTYLE, GetWindowLong(handle, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
        }
        #endregion

        #region WindowPosition
        public static IntPtr
            HWND_NOTOPMOST = new IntPtr(-2),
            HWND_TOPMOST = new IntPtr(-1),
            HWND_TOP = new IntPtr(0),
            HWND_BOTTOM = new IntPtr(1);

        public static readonly int
            NOSIZE = 0x0001,
            NOMOVE = 0x0002,
            NOZORDER = 0x0004,
            NOREDRAW = 0x0008,
            NOACTIVATE = 0x0010,
            DRAWFRAME = 0x0020,
            FRAMECHANGED = 0x0020,
            SHOWWINDOW = 0x0040,
            HIDEWINDOW = 0x0080,
            NOCOPYBITS = 0x0100,
            NOOWNERZORDER = 0x0200,
            NOREPOSITION = 0x0200,
            NOSENDCHANGING = 0x0400,
            DEFERERASE = 0x2000,
            ASYNCWINDOWPOS = 0x4000;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, int uFlags);

        public static bool BringToTop(Window win)
        {
            var handle = new WindowInteropHelper(win).Handle;
            return SetWindowPos(handle, HWND_TOP, 0, 0, 0, 0, NOACTIVATE | NOMOVE | NOSIZE);
        }

        /// <summary>
        /// Force the window into (or out of) the topmost band. Window.Topmost is not reliable on a
        /// borderless transparent window, and a note hidden at a screen edge has to stay reachable.
        /// </summary>
        public static bool SetTopmost(Window win, bool topmost)
        {
            var handle = new WindowInteropHelper(win).Handle;
            if (handle == IntPtr.Zero) return false;
            return SetWindowPos(handle, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, NOACTIVATE | NOMOVE | NOSIZE);
        }
        #endregion

        #region CursorAndMonitor
        //Floating panels are positioned from the real cursor and the monitor it sits on.
        //Asking WPF for the mouse position relative to a window that may currently be hidden
        //gives garbage, and a single cached screen rect breaks on multi-monitor setups.

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        public const int MONITOR_DEFAULTTONEAREST = 0x2;

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, int dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;

        /// <summary>
        /// Cursor position in physical pixels. Returns false when the call fails.
        /// </summary>
        public static bool TryGetCursorPos(out POINT pt)
        {
            try { return GetCursorPos(out pt); }
            catch { pt = new POINT(); return false; }
        }

        /// <summary>
        /// Work area (taskbar excluded) of the monitor that contains the given physical point,
        /// in physical pixels. Falls back to the primary monitor work area.
        /// </summary>
        public static RECT GetWorkAreaAt(POINT pt)
        {
            var fallback = new RECT {
                Left = 0,
                Top = 0,
                Right = GetSystemMetrics(SM_CXSCREEN),
                Bottom = GetSystemMetrics(SM_CYSCREEN),
            };

            try {
                var hmon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                if (hmon == IntPtr.Zero) return fallback;

                var mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!GetMonitorInfo(hmon, ref mi)) return fallback;
                return mi.rcWork;
            }
            catch {
                return fallback;
            }
        }
        #endregion
    }
}
