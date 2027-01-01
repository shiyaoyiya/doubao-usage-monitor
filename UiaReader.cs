using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace DoubaoUsageMonitor;

internal static class UiaReader
{
    private static readonly Regex BusyRegex = new(
        @"^[\s●•·]*(继续处理任务中|正在处理中?|处理中|正在思考中?|思考中|正在生成中?|生成中|正在执行中?|执行中|正在规划中?|规划中|正在分析中?|分析中|正在搜索中?|搜索中|正在调用工具中?|调用工具中|停止生成)[\s.。…·]*$",
        RegexOptions.Compiled);

    private static AutomationElement? FindInputContainer(IntPtr hwnd)
    {
        var win = AutomationElement.FromHandle(hwnd);
        return win.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "input-engine-container"));
    }

    private static Rect SafeRect(AutomationElement el)
    {
        var r = el.Current.BoundingRectangle;
        if (double.IsNaN(r.X) || double.IsInfinity(r.X) || double.IsNaN(r.Width) || double.IsInfinity(r.Width) || r.Width <= 0 || r.Height <= 0)
            return Rect.Empty;
        return r;
    }

    public static bool TryGetAnchor(IntPtr hwnd, out AnchorInfo info)
    {
        info = new AnchorInfo();
        try
        {
            var container = FindInputContainer(hwnd);
            if (container == null) return false;
            var cr = SafeRect(container);
            if (cr.IsEmpty) return false;

            var buttons = container.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            var rows = new List<(AutomationElement El, Rect R, string Name)>();
            foreach (AutomationElement b in buttons)
            {
                string name = (b.Current.Name ?? "").Trim();
                var r = SafeRect(b);
                if (r.IsEmpty) continue;
                if (b.Current.IsOffscreen) continue;
                rows.Add((b, r, name));
            }
            // 新版工作模式底栏：工作 / 本地运行 / 豆包插件(或当前项目名) / 技能·插件 / 全部允许 / 模型名
            // 旧版底栏：插件 / 模型名。首页新任务页的模型按钮不在这一行，自然匹配失败。
            var controlNames = new HashSet<string> { "工作", "本地运行", "豆包插件", "插件", "技能·插件", "全部允许" };
            var workMarkers = rows.Where(x => x.Name == "工作" || x.Name == "本地运行" || x.Name == "豆包插件" || x.Name == "插件").ToList();
            if (workMarkers.Count == 0) return false;

            bool matched = false;
            (AutomationElement El, Rect R, string Name) model = default;
            Rect leftAnchor = Rect.Empty;
            foreach (var marker in workMarkers)
            {
                double centerY = marker.R.Top + marker.R.Height / 2.0;
                // 模型按钮是同一行最右侧的宽按钮；如果最右宽按钮本身就是控制按钮（如首页只有「全部允许」），说明这一行没有模型按钮
                var sameRowWide = rows.Where(x =>
                {
                    double cy = x.R.Top + x.R.Height / 2.0;
                    return Math.Abs(cy - centerY) <= 14 && x.R.Width >= 80 && x.R.Width <= 600
                           && x.R.Left > marker.R.Right + 12;
                }).ToList();
                if (sameRowWide.Count == 0) continue;
                var candidate = sameRowWide.OrderByDescending(x => x.R.Left).First();
                if (controlNames.Contains(candidate.Name)) continue;

                Rect? la = null;
                foreach (var (el, r, name) in rows)
                {
                    if (ReferenceEquals(el, candidate.El)) continue;
                    if (r.Right > candidate.R.Left - 8) continue;
                    double cy = r.Top + r.Height / 2.0;
                    if (Math.Abs(cy - centerY) > 14) continue;
                    if (r.Width < 20 || r.Height < 12) continue;
                    if (la == null || r.Right > la.Value.Right) la = r;
                }
                if (la == null) continue;
                model = candidate;
                leftAnchor = la.Value;
                matched = true;
                break;
            }
            if (!matched) return false;

            if (!Native.GetWindowRect(hwnd, out var wr)) return false;
            info.WinLeft = wr.Left;
            info.WinTop = wr.Top;
            info.WinRight = wr.Right;
            info.WinBottom = wr.Bottom;

            info.GapLeft = (int)Math.Round(leftAnchor.Right) - wr.Left;
            info.GapRight = (int)Math.Round(model.R.Left) - wr.Left;
            info.RowTop = (int)Math.Round(model.R.Top) - wr.Top;
            info.RowHeight = (int)Math.Round(model.R.Height);
            info.InputTop = (int)Math.Round(cr.Top) - wr.Top;
            info.InputLeft = (int)Math.Round(cr.Left) - wr.Left;
            info.InputRight = (int)Math.Round(cr.Right) - wr.Left;
            info.Valid = info.GapRight - info.GapLeft > 40 && info.RowHeight > 10;
            return info.Valid;
        }
        catch
        {
            return false;
        }
    }

    public static string DumpInputButtons(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            var container = FindInputContainer(hwnd);
            sb.AppendLine("container=" + (container == null ? "null" : SafeRect(container).ToString()));
            var scope = container ?? AutomationElement.FromHandle(hwnd);
            var buttons = scope.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement b in buttons)
            {
                var r = SafeRect(b);
                if (r.IsEmpty) continue;
                sb.AppendLine($"btn name=[{b.Current.Name}] aid=[{b.Current.AutomationId}] class=[{b.Current.ClassName}] rect={r.Left:0},{r.Top:0},{r.Width:0}x{r.Height:0} off={b.Current.IsOffscreen}");
            }
        }
        catch (Exception ex) { sb.AppendLine("dump EX: " + ex.Message); }
        return sb.ToString();
    }

    public static bool InputIsEmpty(IntPtr hwnd)
    {
        try
        {
            var container = FindInputContainer(hwnd);
            if (container == null) return true;
            var groups = container.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group));
            foreach (AutomationElement g in groups)
            {
                string cls = g.Current.ClassName ?? "";
                if (!cls.Contains("ProseMirror")) continue;
                if (!g.TryGetCurrentPattern(TextPattern.Pattern, out var p)) continue;
                var text = ((TextPattern)p).DocumentRange.GetText(-1) ?? "";
                text = text.Replace("\r", "").Replace("\n", "").Trim();
                if (text.Length == 0) return true;
                if (text.StartsWith("发消息或创建任务", StringComparison.Ordinal)) return true;
                if (text.Contains("使用技能 @ 添加资料") && text.Length < 60) return true;
                return false;
            }
            return true;
        }
        catch
        {
            return true;
        }
    }

    public static bool IsBusy(IntPtr hwnd)
    {
        try
        {
            var win = AutomationElement.FromHandle(hwnd);
            var texts = win.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
            foreach (AutomationElement t in texts)
            {
                string name = (t.Current.Name ?? "").Trim();
                if (name.Length == 0 || name.Length > 40) continue;
                if (BusyRegex.IsMatch(name))
                {
                    var r = SafeRect(t);
                    if (!r.IsEmpty && !t.Current.IsOffscreen) return true;
                }
            }
        }
        catch { }
        return false;
    }

    public static bool HasOpenMenu(IntPtr hwnd)
    {
        try
        {
            var win = AutomationElement.FromHandle(hwnd);
            var all = win.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
            foreach (AutomationElement e in all)
            {
                string n = e.Current.Name ?? "";
                if (n.StartsWith("快捷功能 (", StringComparison.Ordinal)) return true;
            }
        }
        catch { }
        return false;
    }

    private static AutomationElement? FindUsagePopup(AutomationElement win, uint pid, int waitMs = 0)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(waitMs);
        var localCond = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
            new PropertyCondition(AutomationElement.NameProperty, "用量"));
        while (true)
        {
            try
            {
                var el = win.FindFirst(TreeScope.Descendants, localCond);
                if (el != null && el.Current.Name == "用量") return el;
            }
            catch { }
            if (DateTime.UtcNow >= deadline) return null;
            Thread.Sleep(40);
        }
    }

    private static void CollectTexts(AutomationElement el, List<string> texts, int depth)
    {
        if (depth > 24) return;
        try
        {
            var c = el.Current;
            if (c.ControlType == ControlType.Text)
            {
                string n = (c.Name ?? "").Trim();
                if (n.Length > 0) texts.Add(n);
            }
            var walker = TreeWalker.RawViewWalker;
            var child = walker.GetFirstChild(el);
            while (child != null)
            {
                CollectTexts(child, texts, depth + 1);
                child = walker.GetNextSibling(child);
            }
        }
        catch { }
    }

    private static bool TryParseNumber(string s, out double v)
    {
        s = s.Replace(",", "").Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    private static bool IsUnitToken(string s)
    {
        s = s.Trim();
        return Regex.IsMatch(s, @"^\d+(\.\d+)?\s*[KMGTkmgt万亿]$");
    }

    private static UsageData? ParsePopupTexts(List<string> texts)
    {
        int idx = texts.FindIndex(t => t == "上下文用量");
        if (idx < 0) return null;
        string used = "", total = "";
        double pct = double.NaN;
        for (int j = idx + 1; j < texts.Count; j++)
        {
            string t = texts[j].Trim();
            if (t == "%") break;
            if (t.Length == 0 || t == "/" || t == "·" || t == "." || t == "·") continue;
            if (IsUnitToken(t))
            {
                if (used.Length == 0) used = t.Replace(" ", "");
                else if (total.Length == 0) total = t.Replace(" ", "");
            }
            else if (TryParseNumber(t, out var d))
            {
                pct = d;
            }
        }
        if (used.Length == 0 || total.Length == 0 || double.IsNaN(pct)) return null;

        double ReadLabelPct(string label)
        {
            int i = texts.IndexOf(label);
            if (i < 0) return 0;
            for (int j = i + 1; j < texts.Count; j++)
            {
                string t = texts[j].Trim();
                if (t == "%") break;
                if (TryParseNumber(t, out var d)) return d;
            }
            return 0;
        }

        var data = new UsageData
        {
            Used = used,
            Total = total,
            Percent = pct,
            MsgPct = ReadLabelPct("对话消息"),
            SysPct = ReadLabelPct("系统提示词"),
            ToolPct = ReadLabelPct("工具及子智能体"),
            SkillPct = ReadLabelPct("技能"),
            UpdatedAt = DateTime.Now
        };

        int qi = texts.IndexOf("可用额度");
        if (qi >= 0)
        {
            for (int j = qi + 1; j < texts.Count && j <= qi + 3; j++)
            {
                string t = texts[j].Trim();
                if (Regex.IsMatch(t, @"^[\d,]+$")) { data.Quota = t; break; }
            }
        }
        int gi = texts.IndexOf("赠送");
        if (gi >= 0)
        {
            string joined = string.Join(" ", texts.Skip(gi + 1).Take(4));
            data.GiftText = joined.Trim();
            var m = Regex.Match(joined, @"(\d[\d,]*)\s*/\s*(\d[\d,]*)");
            if (m.Success)
            {
                if (TryParseNumber(m.Groups[1].Value, out var gu)) data.GiftUsed = gu;
                if (TryParseNumber(m.Groups[2].Value, out var gt)) data.GiftTotal = gt;
            }
        }
        return data;
    }

    /// <summary>If the official usage popup is currently open, read it without closing it.</summary>
    public static UsageData? TryReadOpenPopup(IntPtr hwnd, uint pid)
    {
        try
        {
            var win = AutomationElement.FromHandle(hwnd);
            var popup = FindUsagePopup(win, pid, 0);
            if (popup == null) return null;
            var texts = new List<string>();
            CollectTexts(popup, texts, 0);
            return ParsePopupTexts(texts);
        }
        catch { return null; }
    }

    /// <summary>Read the active conversation id from the sidebar item's AutomationId (conversation_xxx).</summary>
    public static bool TryGetActiveConversationId(IntPtr hwnd, out string convId)
    {
        convId = "";
        try
        {
            var win = AutomationElement.FromHandle(hwnd);
            var links = win.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
            foreach (AutomationElement e in links)
            {
                string aid = e.Current.AutomationId ?? "";
                if (!aid.StartsWith("conversation_", StringComparison.Ordinal)) continue;
                string cls = e.Current.ClassName ?? "";
                if (cls.IndexOf("e2e-test-active", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    convId = aid.Substring("conversation_".Length);
                    return convId.Length > 0;
                }
            }
        }
        catch { }
        return false;
    }

    private static AutomationElement? FindUsageButton(AutomationElement win)
    {
        try
        {
            var buttons = win.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement b in buttons)
            {
                string n = b.Current.Name ?? "";
                if (n.StartsWith("用量", StringComparison.Ordinal) && n.Contains("上下文用量"))
                {
                    var r = SafeRect(b);
                    if (!r.IsEmpty && !b.Current.IsOffscreen && r.Top > 150) return b;
                }
            }
        }
        catch { }
        return null;
    }

    /// <summary>Open the official 用量 popup through the skills menu, read it, then close it again.</summary>
    public static CollectResult Collect(IntPtr hwnd, uint pid)
    {
        var res = new CollectResult();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var marks = new List<string>();
        AutomationElement? popup = null;
        bool openedPopup = false;
        bool openedMenu = false;
        AutomationElement? skillsBtn = null;
        try
        {
            var win = AutomationElement.FromHandle(hwnd);

            var existing = FindUsagePopup(win, pid, 0);
            if (existing != null)
            {
                // The user opened it; just read it and leave it open.
                CollectTexts(existing, res.Tokens, 0);
                res.Data = ParsePopupTexts(res.Tokens);
                res.Log = res.Data != null ? "read-open-popup" : "open-popup-parse-failed";
                return res;
            }

            var container = FindInputContainer(hwnd);
            marks.Add($"container={sw.ElapsedMilliseconds}");
            if (container == null) { res.Log = "no-input-container"; return res; }
            skillsBtn = container.FindFirst(TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.NameProperty, "技能")));
            marks.Add($"skillsBtn={sw.ElapsedMilliseconds}");
            if (skillsBtn == null) { res.Log = "no-skills-button"; return res; }

            // open skills menu
            if (skillsBtn.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var ecp))
            {
                var ec = (ExpandCollapsePattern)ecp;
                if (ec.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                {
                    ec.Expand();
                    openedMenu = true;
                }
            }
            else if (skillsBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var ipp))
            {
                ((InvokePattern)ipp).Invoke();
                openedMenu = true;
            }
            marks.Add($"expand={sw.ElapsedMilliseconds}");

            AutomationElement? usageBtn = null;
            Thread.Sleep(260);
            for (int i = 0; i < 6 && usageBtn == null; i++)
            {
                usageBtn = FindUsageButton(win);
                if (usageBtn == null) Thread.Sleep(130);
            }
            marks.Add($"usageBtn={sw.ElapsedMilliseconds}");
            if (usageBtn == null)
            {
                res.Log = "usage-item-not-found";
                return res;
            }

            if (usageBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var uip))
            {
                ((InvokePattern)uip).Invoke();
            }
            else
            {
                res.Log = "usage-item-no-invoke";
                return res;
            }
            marks.Add($"invoke={sw.ElapsedMilliseconds}");

            popup = FindUsagePopup(win, pid, 1800);
            marks.Add($"popup={sw.ElapsedMilliseconds}");
            if (popup == null) { res.Log = "popup-timeout " + string.Join(",", marks); return res; }
            openedPopup = true;

            CollectTexts(popup, res.Tokens, 0);
            res.Data = ParsePopupTexts(res.Tokens);
            marks.Add($"parsed={sw.ElapsedMilliseconds}");
            res.Log = (res.Data != null ? "ok " : "parse-failed ") + string.Join(",", marks);
            return res;
        }
        catch (Exception ex)
        {
            res.Log = "exception: " + ex.Message + " " + string.Join(",", marks);
            return res;
        }
        finally
        {
            if (openedPopup)
            {
                try
                {
                    bool doubaoForeground;
                    var fg0 = Native.GetForegroundWindow();
                    Native.GetWindowThreadProcessId(fg0, out uint fg0Pid);
                    doubaoForeground = fg0Pid == pid;
                    if (doubaoForeground)
                    {
                        Native.SendEscape();
                        Thread.Sleep(60);
                    }
                    if (!doubaoForeground || FindUsagePopup(winFromHandleSafe(hwnd), pid, 0) != null)
                    {
                        var closeBtn = popup?.FindFirst(TreeScope.Descendants,
                            new AndCondition(
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                                new PropertyCondition(AutomationElement.NameProperty, "Close")));
                        if (closeBtn != null && closeBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var cp))
                            ((InvokePattern)cp).Invoke();
                        Thread.Sleep(120);
                    }
                }
                catch { }
            }
            if (openedMenu)
            {
                // make sure the skills menu is not left open
                try
                {
                    Thread.Sleep(50);
                    var fg = Native.GetForegroundWindow();
                    Native.GetWindowThreadProcessId(fg, out uint fgPid);
                    if (fgPid == pid)
                    {
                        if (FindUsageButton(winFromHandleSafe(hwnd)) != null) Native.SendEscape();
                    }
                    else if (skillsBtn != null && skillsBtn.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var c2))
                    {
                        var ec2 = (ExpandCollapsePattern)c2;
                        try { if (ec2.Current.ExpandCollapseState != ExpandCollapseState.Collapsed) ec2.Collapse(); } catch { }
                    }
                    Thread.Sleep(40);
                }
                catch { }
            }
        }
    }

    private static AutomationElement winFromHandleSafe(IntPtr hwnd)
    {
        return AutomationElement.FromHandle(hwnd);
    }
}