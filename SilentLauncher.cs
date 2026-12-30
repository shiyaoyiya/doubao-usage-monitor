using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace DoubaoUsageMonitor;

internal static class SilentLauncher
{
    public static string FindDoubaoExe()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("Doubao"))
            {
                try
                {
                    string? path = p.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }
        catch { }
        string[] candidates =
        {
            @"D:\Doubao\app\Doubao.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Doubao\Doubao.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Doubao\Doubao.exe")
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        return "";
    }

    public static bool RestartDoubaoWithDebugPort(out string log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("restart begin " + DateTime.Now.ToString("HH:mm:ss") + " session=" + Process.GetCurrentProcess().SessionId);
        string exe = FindDoubaoExe();
        if (string.IsNullOrEmpty(exe))
        {
            log = "doubao-exe-not-found";
            return false;
        }
        sb.AppendLine("exe=" + exe);
        try
        {
            var procs = Process.GetProcessesByName("Doubao");
            sb.AppendLine("kill count=" + procs.Length);
            foreach (var p in procs)
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception ex) { sb.AppendLine("kill pid " + p.Id + " err=" + ex.Message); }
                try { p.Dispose(); } catch { }
            }
        }
        catch (Exception ex) { sb.AppendLine("kill EX: " + ex.Message); }

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 12000)
        {
            int n = 0;
            try { n = Process.GetProcessesByName("Doubao").Length; } catch { }
            if (n == 0) break;
            // second pass in case a subprocess respawned
            try
            {
                foreach (var p in Process.GetProcessesByName("Doubao"))
                {
                    try { p.Kill(entireProcessTree: true); } catch { }
                }
            }
            catch { }
            Thread.Sleep(250);
        }
        sb.AppendLine("killed in " + sw.ElapsedMilliseconds + "ms");

        bool launched = LaunchDoubao(exe, "--remote-debugging-port=" + CdpReader.DefaultPort + " --remote-allow-origins=*", sb, "debug");
        if (!launched)
        {
            Thread.Sleep(800);
            launched = LaunchDoubao(exe, "", sb, "normal-fallback");
        }
        if (!launched)
        {
            sb.AppendLine("relaunch failed");
            log = sb.ToString();
            return false;
        }

        // Wait for the process to stay alive and the debug port to respond.
        var swAlive = Stopwatch.StartNew();
        bool alive = false;
        while (swAlive.ElapsedMilliseconds < 4000)
        {
            try
            {
                if (Process.GetProcessesByName("Doubao").Length > 0) { alive = true; break; }
            }
            catch { }
            Thread.Sleep(250);
        }
        sb.AppendLine("doubao process alive=" + alive + " after " + swAlive.ElapsedMilliseconds + "ms");
        if (!alive)
        {
            // Debug launch died immediately; retry with a normal launch so the app still comes back.
            LaunchDoubao(exe, "", sb, "normal-fallback-dead");
            log = sb.ToString();
            return false;
        }

        bool up = false;
        var sw2 = Stopwatch.StartNew();
        while (sw2.ElapsedMilliseconds < 15000)
        {
            try
            {
                if (CdpReader.IsAvailableAsync().GetAwaiter().GetResult()) { up = true; break; }
            }
            catch { }
            Thread.Sleep(350);
        }
        sb.AppendLine("cdpAvailable=" + up + " after " + sw2.ElapsedMilliseconds + "ms");
        log = sb.ToString();
        return up;
    }

    private static bool LaunchDoubao(string exe, string args, StringBuilder sb, string tag)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
                UseShellExecute = true
            };
            var p = Process.Start(psi);
            sb.AppendLine($"launched[{tag}] pid={(p != null ? p.Id.ToString() : "?")} args=[{args}]");
            return p != null;
        }
        catch (Exception ex)
        {
            sb.AppendLine($"launch[{tag}] EX: " + ex.Message);
            return false;
        }
    }

    public static string RunProbe(string outPath, int waitMs = 12000)
    {
        var sb = new StringBuilder();
        try
        {
            sb.AppendLine("=== targets ===");
            sb.AppendLine(CdpReader.DescribeTargetsAsync().GetAwaiter().GetResult());
            sb.AppendLine("=== probe ===");
            var sw = Stopwatch.StartNew();
            int attempts = 0;
            while (sw.ElapsedMilliseconds < waitMs)
            {
                attempts++;
                IntPtr hwnd = DoubaoFinder.FindMainWindow(out uint pid);
                string conv = "";
                if (hwnd != IntPtr.Zero) UiaReader.TryGetActiveConversationId(hwnd, out conv);
                sb.AppendLine($"attempt={attempts} hwnd={hwnd} pid={pid} title=[{(hwnd != IntPtr.Zero ? DoubaoFinder.GetTitle(hwnd) : "")}] conv={conv}");
                var r = CdpReader.ReadAsync(conv).GetAwaiter().GetResult();
                sb.AppendLine($"cdp ok={r.Ok} log={r.Log}");
                if (r.Ok && r.Data != null)
                {
                    sb.AppendLine(JsonSerializer.Serialize(r.Data, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                    break;
                }
                // if page not loaded yet or store not ready, retry
                if (sw.ElapsedMilliseconds > 1500 && r.Log.Contains("no-cdp-page-target")) Thread.Sleep(400);
                else Thread.Sleep(900);
            }
            sb.AppendLine("probe elapsed=" + sw.ElapsedMilliseconds + "ms");
        }
        catch (Exception ex) { sb.AppendLine("probe EX: " + ex); }
        try { File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8); } catch { }
        return sb.ToString();
    }
}