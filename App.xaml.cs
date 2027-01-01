using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;

namespace DoubaoUsageMonitor;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (Array.IndexOf(e.Args, "--turn-bench") >= 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Task.Run(async () =>
            {
                var lines = new List<string>();
                for (int i = 0; i < 12; i++)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var r = await CdpReader.ReadTurnStateAsync("", default);
                    sw.Stop();
                    lines.Add($"{i}: {sw.ElapsedMilliseconds}ms ok={r.Ok} gen={r.Generating} msg={r.MessageId}");
                }
                File.WriteAllLines(Path.Combine(Path.GetTempPath(), "DoubaoUsageMonitor_bench.txt"), lines);
                Dispatcher.Invoke(() => Shutdown(0));
            });
            return;
        }

        if (Array.IndexOf(e.Args, "--turn-test") >= 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Task.Run(async () =>
            {
                var r = await CdpReader.ReadTurnStateAsync("", default);
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "DoubaoUsageMonitor_turn.json"),
                    System.Text.Json.JsonSerializer.Serialize(r, new System.Text.Json.JsonSerializerOptions { IncludeFields = true }));
                Dispatcher.Invoke(() => Shutdown(0));
            });
            return;
        }

        if (Array.IndexOf(e.Args, "--sound-test") >= 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            AnswerSound.Play();
            var st = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            st.Tick += (_, _) => { st.Stop(); Shutdown(0); };
            st.Start();
            return;
        }

        if (Array.IndexOf(e.Args, "--notify-test") >= 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ToastWindow.ShowNotification("已自动重启豆包并启用静默读取", true);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4300) };
            t.Tick += (_, _) => { t.Stop(); Shutdown(0); };
            t.Start();
            return;
        }

        if (Array.IndexOf(e.Args, "--cdp-test") >= 0 || Array.IndexOf(e.Args, "--restart-doubao-debug") >= 0)
        {
            bool restart = Array.IndexOf(e.Args, "--restart-doubao-debug") >= 0;
            string outPath = Path.Combine(Path.GetTempPath(), restart ? "doubao_silent_restart.txt" : "doubao_cdp_test.txt");
            for (int i = 0; i < e.Args.Length - 1; i++)
                if (e.Args[i] == "--out") outPath = e.Args[i + 1];

            Task.Run(() =>
            {
                var sb = new StringBuilder();
                try
                {
                    if (restart)
                    {
                        sb.AppendLine("=== restart ===");
                        bool rok = SilentLauncher.RestartDoubaoWithDebugPort(out string rlog);
                        sb.AppendLine("restart ok=" + rok);
                        sb.AppendLine(rlog);
                        sb.AppendLine("=== probe ===");
                        sb.AppendLine(SilentLauncher.RunProbe(outPath + ".probe.txt", 15000));
                        File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
                    }
                    else
                    {
                        File.WriteAllText(outPath, SilentLauncher.RunProbe(outPath, 12000), Encoding.UTF8);
                    }
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(outPath, sb + "\r\nEX: " + ex, Encoding.UTF8); } catch { }
                }
                Dispatcher.Invoke(() => Shutdown(0));
            });
            return;
        }

        if (Array.IndexOf(e.Args, "--selftest") >= 0 || Array.IndexOf(e.Args, "--anchoronly") >= 0)
        {
            bool anchorOnly = Array.IndexOf(e.Args, "--anchoronly") >= 0;
            string outPath = Path.Combine(Path.GetTempPath(), "dubao_monitor_selftest.json");
            for (int i = 0; i < e.Args.Length - 1; i++)
                if (e.Args[i] == "--out") outPath = e.Args[i + 1];

            Task.Run(() =>
            {
                var sb = new StringBuilder();
                try
                {
                    var hwnd = DoubaoFinder.FindMainWindow(out uint pid);
                    sb.AppendLine($"hwnd={hwnd} pid={pid} title={DoubaoFinder.GetTitle(hwnd)} fgOurs={DoubaoFinder.IsForegroundOrOurs(hwnd)} fg={Native.GetForegroundWindow()}");
                    bool anchorOk = UiaReader.TryGetAnchor(hwnd, out var a);
                    sb.AppendLine($"anchor={anchorOk} gap={a.GapLeft}..{a.GapRight} rowTop={a.RowTop} rowH={a.RowHeight} inputTop={a.InputTop} inputRight={a.InputRight}");
                    sb.AppendLine($"inputEmpty={UiaReader.InputIsEmpty(hwnd)} busy={UiaReader.IsBusy(hwnd)} menuOpen={UiaReader.HasOpenMenu(hwnd)} idleMs={Native.IdleMilliseconds()}");
                    sb.AppendLine("--- ui dump ---");
                    sb.AppendLine(UiaReader.DumpInputButtons(hwnd));
                    if (!anchorOnly)
                    {
                        var t0 = DateTime.Now;
                        var r = UiaReader.Collect(hwnd, pid);
                        sb.AppendLine($"collect={(r.Ok ? "OK" : "FAIL")} log={r.Log} tookMs={(int)(DateTime.Now - t0).TotalMilliseconds}");
                        if (r.Data != null)
                            sb.AppendLine(JsonSerializer.Serialize(r.Data, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                        sb.AppendLine("tokens: " + string.Join(" | ", r.Tokens));
                        sb.AppendLine($"after: menuOpen={UiaReader.HasOpenMenu(hwnd)} inputEmpty={UiaReader.InputIsEmpty(hwnd)}");
                    }
                }
                catch (Exception ex) { sb.AppendLine("EX: " + ex); }
                File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
                Dispatcher.Invoke(() => Shutdown(0));
            });
            return;
        }

        // normal startup handled by controller (added below)
        try
        {
            var controller = new MainController();
            controller.Start();
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "dubao_monitor_fatal.txt"), ex.ToString());
            Shutdown(1);
        }
    }
}