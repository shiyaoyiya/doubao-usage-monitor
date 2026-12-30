using System;
using System.Diagnostics;
using System.Text;

namespace DoubaoUsageMonitor;

internal static class DoubaoFinder
{
    public static IntPtr FindMainWindow(out uint pid)
    {
        IntPtr best = IntPtr.Zero;
        uint bestPid = 0;
        long bestArea = 0;

        Native.EnumWindows((h, l) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            var cls = new StringBuilder(128);
            Native.GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() != "Chrome_WidgetWin_1") return true;

            Native.GetWindowThreadProcessId(h, out uint p);
            string pname = "";
            try { using var proc = Process.GetProcessById((int)p); pname = proc.ProcessName; } catch { return true; }
            if (!string.Equals(pname, "Doubao", StringComparison.OrdinalIgnoreCase)) return true;

            if (!Native.GetWindowRect(h, out var r)) return true;
            long area = (long)r.Width * r.Height;
            if (area < 500 * 400) return true; // skip hidden helper windows
            var title = new StringBuilder(256);
            Native.GetWindowText(h, title, title.Capacity);
            if (title.Length == 0) return true;

            if (area > bestArea)
            {
                bestArea = area;
                best = h;
                bestPid = p;
            }
            return true;
        }, IntPtr.Zero);

        pid = bestPid;
        return best;
    }

    public static string GetTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        Native.GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static bool IsForegroundOrOurs(IntPtr doubaoHwnd)
    {
        IntPtr fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (fg == doubaoHwnd) return true;
        Native.GetWindowThreadProcessId(fg, out uint fgPid);
        Native.GetWindowThreadProcessId(doubaoHwnd, out uint dbPid);
        if (fgPid == dbPid) return true; // Doubao popups/dialogs
        if (fgPid == (uint)Environment.ProcessId) return true; // our tray menu/windows
        return false;
    }
}