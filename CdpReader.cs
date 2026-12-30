using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DoubaoUsageMonitor;

/// <summary>
/// Reads the current conversation's context usage directly from the running Doubao chat page
/// through Chromium remote debugging (DevTools protocol). No popup, no UI automation.
/// The page is a webpack app: we grab its webpack require by pushing a fake chunk into its
/// chunk-loading global, locate the message store module dynamically, then read the latest
/// assistant message's ext.context_window_usage from the store state.
/// </summary>
internal static class CdpReader
{
    public static readonly int DefaultPort = ResolvePort();
    private static readonly HttpClient Http = CreateHttp();

    private static int ResolvePort()
    {
        string? env = Environment.GetEnvironmentVariable("DOUBAO_CDP_PORT");
        if (int.TryParse(env, out int p) && p > 0 && p < 65536) return p;
        return 9222;
    }

    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(450),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1)
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(1200) };
    }

    private sealed class TargetInfo
    {
        public string Id = "";
        public string Type = "";
        public string Title = "";
        public string Url = "";
        public string WsUrl = "";
        public override string ToString() => $"{Type} | {Title} | {Url} | ws={(WsUrl.Length > 0 ? "yes" : "no")}";
    }

    private static async Task<List<TargetInfo>> ListTargetsAsync(CancellationToken ct = default)
    {
        string json = await Http.GetStringAsync($"http://127.0.0.1:{DefaultPort}/json/list", ct);
        var list = new List<TargetInfo>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            string Get(string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
            list.Add(new TargetInfo
            {
                Id = Get("id"),
                Type = Get("type"),
                Title = Get("title"),
                Url = Get("url"),
                WsUrl = Get("webSocketDebuggerUrl")
            });
        }
        return list;
    }

    public static async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            var targets = await ListTargetsAsync(ct);
            return SelectTarget(targets) != null;
        }
        catch { return false; }
    }

    public static async Task<string> DescribeTargetsAsync(CancellationToken ct = default)
    {
        try
        {
            var targets = await ListTargetsAsync(ct);
            return string.Join("\r\n", targets.Select(t => t.ToString()));
        }
        catch (Exception ex) { return "list failed: " + ex.Message; }
    }

    /// <summary>
    /// Pick the actual chat web contents page. The launcher shell (doubao-launcher / title 豆包)
    /// is NOT the webpack app page; the chat page URL contains "doubao-chat".
    /// </summary>
    private static TargetInfo? SelectTarget(List<TargetInfo> targets)
    {
        var pages = targets.Where(t => !string.IsNullOrEmpty(t.WsUrl) && t.Type == "page").ToList();
        if (pages.Count == 0) pages = targets.Where(t => !string.IsNullOrEmpty(t.WsUrl) && t.Type != "browser" && t.Type != "devtools").ToList();
        if (pages.Count == 0) return null;

        TargetInfo? t1 = pages.FirstOrDefault(t => t.Url.IndexOf("doubao-chat", StringComparison.OrdinalIgnoreCase) >= 0);
        if (t1 != null) return t1;
        bool IsAppPage(TargetInfo t) =>
            t.Url.IndexOf("launcher", StringComparison.OrdinalIgnoreCase) < 0 &&
            t.Url.IndexOf("background", StringComparison.OrdinalIgnoreCase) < 0 &&
            !t.Url.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) &&
            !t.Url.StartsWith("devtools://", StringComparison.OrdinalIgnoreCase);
        TargetInfo? t2 = pages.FirstOrDefault(t => IsAppPage(t) && t.Title.Contains("豆包", StringComparison.Ordinal));
        if (t2 != null) return t2;
        TargetInfo? t3 = pages.FirstOrDefault(t => IsAppPage(t) && t.Url.IndexOf("doubao", StringComparison.OrdinalIgnoreCase) >= 0);
        return t3;
    }

    private static string BuildExpression(string conversationId)
    {
        string convLit = JsonSerializer.Serialize(conversationId ?? "");
        return @"(() => {
  try {
    const conv = " + convLit + @";
    if (!conv) return JSON.stringify({ ok: false, err: 'no-conv' });
    function tryCapture(key) {
      const g = self[key];
      if (!g || typeof g.push !== 'function') return null;
      try {
        self.__doubaoCap = null;
        g.push([['__doubao_usage_probe_' + Date.now()], {}, function (r) { self.__doubaoCap = r; }]);
        const r = self.__doubaoCap;
        if (r && r.m) { self.__doubaoUsageReq = r; return r; }
      } catch (e) {}
      return null;
    }
    let req = self.__doubaoUsageReq;
    if (!req || !req.m) {
      const names = ['chunk_@flow-web/desktop', 'webpackChunkflow_web_extension'];
      for (const k of Object.keys(self)) if (/^chunk_|^webpackChunk/.test(k) && !names.includes(k)) names.push(k);
      for (const name of names) { req = tryCapture(name); if (req) break; }
    }
    if (!req || !req.m) return JSON.stringify({ ok: false, err: 'no-require' });

    let storeId = self.__doubaoStoreId;
    if (!storeId || !req.m[storeId]) {
      const ids = Object.keys(req.m);
      for (const id of ids) {
        let s = '';
        try { s = String(req.m[id]); } catch (e) { continue; }
        if (s.includes('initMessageStore') && s.includes('useMessageStore') && s.includes('Object.defineProperties')) { storeId = id; break; }
      }
      self.__doubaoStoreId = storeId;
    }
    if (!storeId) return JSON.stringify({ ok: false, err: 'no-store-module' });

    let mod = null;
    try { mod = req(storeId); } catch (e) { return JSON.stringify({ ok: false, err: 'store-require-fail:' + e }); }
    const store = mod && mod.useMessageStore;
    const st = store && typeof store.getState === 'function' ? store.getState() : null;
    if (!st) return JSON.stringify({ ok: false, err: 'no-store-state' });

    const linksMap = st.messageLinkMap || {};
    const mapIds = Object.keys(linksMap);
    const order = [];
    const bare = conv.replace(/^conversation_/, '');
    const variants = [conv, bare, 'conversation_' + bare];
    for (const v of variants) if (v && !order.includes(v)) order.push(v);

    for (const id of order) {
      const links = linksMap[id];
      if (!links || !links.length) continue;
      const lm = (st.localMessageMap || {})[id] || {};
      const mm = (st.messageMap || {})[id] || {};
      const getMsg = (l) => {
        if (!l) return null;
        if (typeof l === 'string') return lm[l] || mm[l] || null;
        const mid = l.messageId !== undefined ? l.messageId : (l.message_id !== undefined ? l.message_id : l.id);
        if (mid === undefined) return l;
        if (l.isLocalMessage) return lm[mid] || null;
        return mm[mid] || lm[mid] || null;
      };
      let found = null, foundIdx = -1;
      for (let i = links.length - 1; i >= 0; i--) {
        const m = getMsg(links[i]);
        if (!m || !m.ext) continue;
        const u = m.ext.context_window_usage;
        if (!u) continue;
        found = typeof u === 'string' ? u : JSON.stringify(u);
        foundIdx = i;
        break;
      }
      if (!found) {
        const maps = [mm, lm];
        for (const map of maps) {
          const ks = Object.keys(map);
          for (let j = ks.length - 1; j >= 0; j--) {
            const m = map[ks[j]];
            const u = m && m.ext && m.ext.context_window_usage;
            if (u) { found = typeof u === 'string' ? u : JSON.stringify(u); break; }
          }
          if (found) break;
        }
      }
      if (found) return JSON.stringify({ ok: true, conv: id, raw: found, keys: mapIds, links: links.length, idx: foundIdx });
    }
    return JSON.stringify({ ok: false, err: 'no-usage', keys: mapIds, conv: conv });
  } catch (e) {
    return JSON.stringify({ ok: false, err: String(e && e.message || e) });
  }
})()";
    }

    private static List<string>? ParseRawUsage(string raw, out string err)
    {
        err = "";
        try
        {
            using var d = JsonDocument.Parse(raw);
            var r = d.RootElement;
            double Get(string n)
            {
                if (!r.TryGetProperty(n, out var v)) return double.NaN;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var dv)) return dv;
                if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sv)) return sv;
                return double.NaN;
            }
            double sys = Get("system_prompt");
            double msg = Get("messages");
            double tools = Get("tools");
            double skills = Get("skills");
            double total = Get("total_window_size");
            if (double.IsNaN(sys) || double.IsNaN(msg) || double.IsNaN(tools) || double.IsNaN(skills) || double.IsNaN(total) || total <= 0)
            {
                err = "raw fields invalid";
                return null;
            }
            return new List<string> { sys.ToString("0", CultureInfo.InvariantCulture), msg.ToString("0", CultureInfo.InvariantCulture), tools.ToString("0", CultureInfo.InvariantCulture), skills.ToString("0", CultureInfo.InvariantCulture), total.ToString("0", CultureInfo.InvariantCulture) };
        }
        catch (Exception ex) { err = ex.Message; return null; }
    }

    private static string FormatTok(double v)
    {
        if (v >= 1_000_000) return (v / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "M";
        if (v >= 1000) return (v / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "K";
        return v.ToString("0", CultureInfo.InvariantCulture);
    }

    public static async Task<CollectResult> ReadAsync(string conversationId, CancellationToken ct = default)
    {
        var res = new CollectResult();
        try
        {
            var targets = await ListTargetsAsync(ct);
            var target = SelectTarget(targets);
            if (target == null) { res.Log = "no-cdp-page-target"; return res; }

            string convId = (conversationId ?? "").Trim();
            if (convId.StartsWith("conversation_", StringComparison.OrdinalIgnoreCase))
                convId = convId.Substring("conversation_".Length);
            if (convId.Length == 0)
            {
                var m = Regex.Match(target.Url, @"/chat/([A-Za-z0-9_\-]+)");
                if (m.Success) convId = m.Groups[1].Value;
            }
            if (convId.Length == 0) { res.Log = "cdp-no-conv"; return res; }

            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.Zero;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await ws.ConnectAsync(new Uri(target.WsUrl), cts.Token);

            string expr = BuildExpression(convId);
            string payload = JsonSerializer.Serialize(new
            {
                id = 1,
                method = "Runtime.evaluate",
                @params = new { expression = expr, returnByValue = true, awaitPromise = true, userGesture = false }
            });
            byte[] sendBuf = Encoding.UTF8.GetBytes(payload);
            await ws.SendAsync(new ArraySegment<byte>(sendBuf), WebSocketMessageType.Text, true, cts.Token);

            var ms = new System.IO.MemoryStream();
            byte[] recv = new byte[16384];
            string? reply = null;
            while (!cts.Token.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult rr;
                do
                {
                    rr = await ws.ReceiveAsync(new ArraySegment<byte>(recv), cts.Token);
                    if (rr.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(recv, 0, rr.Count);
                } while (!rr.EndOfMessage);
                if (rr.MessageType == WebSocketMessageType.Close) break;
                string text = Encoding.UTF8.GetString(ms.ToArray());
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.GetInt32() == 1)
                {
                    reply = text;
                    break;
                }
            }
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
            if (reply == null) { res.Log = "cdp-timeout"; return res; }

            using (var doc = JsonDocument.Parse(reply))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var errEl))
                {
                    res.Log = "cdp-error:" + errEl.ToString();
                    return res;
                }
                if (!root.TryGetProperty("result", out var resultEl) || !resultEl.TryGetProperty("result", out var inner) || !inner.TryGetProperty("value", out var valEl) || valEl.ValueKind != JsonValueKind.String)
                {
                    res.Log = "cdp-bad-response:" + reply[..Math.Min(400, reply.Length)];
                    return res;
                }
                string outer = valEl.GetString() ?? "";
                using var outerDoc = JsonDocument.Parse(outer);
                var or = outerDoc.RootElement;
                bool ok = or.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                if (!ok)
                {
                    string e = or.TryGetProperty("err", out var eEl) ? eEl.ToString() : "unknown";
                    string keys = or.TryGetProperty("keys", out var kEl) ? kEl.ToString() : "";
                    res.Log = $"cdp-js-fail:{e} keys={keys}";
                    return res;
                }
                string raw = or.TryGetProperty("raw", out var rawEl) ? (rawEl.ValueKind == JsonValueKind.String ? (rawEl.GetString() ?? "") : rawEl.GetRawText()) : "";
                string conv = or.TryGetProperty("conv", out var convEl) ? convEl.ToString() : "";
                var parts = ParseRawUsage(raw, out string perr);
                if (parts == null) { res.Log = "cdp-raw-invalid:" + perr + " raw=" + raw; return res; }
                double sys = double.Parse(parts[0], CultureInfo.InvariantCulture);
                double msg = double.Parse(parts[1], CultureInfo.InvariantCulture);
                double tools = double.Parse(parts[2], CultureInfo.InvariantCulture);
                double skills = double.Parse(parts[3], CultureInfo.InvariantCulture);
                double total = double.Parse(parts[4], CultureInfo.InvariantCulture);
                double used = sys + msg + tools + skills;
                if (used <= 0) { res.Log = "cdp-zero-usage raw=" + raw; return res; }
                res.Data = new UsageData
                {
                    Used = FormatTok(used),
                    Total = FormatTok(total),
                    Percent = used / total * 100.0,
                    MsgPct = msg / total * 100.0,
                    SysPct = sys / total * 100.0,
                    ToolPct = tools / total * 100.0,
                    SkillPct = skills / total * 100.0,
                    UpdatedAt = DateTime.Now
                };
                res.Log = $"cdp-ok target={target.Url} conv={conv} raw={raw}";
                return res;
            }
        }
        catch (Exception ex)
        {
            res.Log = "cdp-ex:" + ex.Message;
            return res;
        }
    }

    private static string BuildTurnStateExpression(string conversationId)
    {
        string convLit = JsonSerializer.Serialize(conversationId ?? "");
        return @"(() => {
  try {
    let conv = " + convLit + @";
    if (!conv) {
      const mm = location.href.match(/\/chat\/([A-Za-z0-9_\-]+)/);
      if (mm) conv = mm[1];
    }
    if (!conv) return JSON.stringify({ ok: false, err: 'no-conv' });
    if (!window.__dumBreakHook) {
      window.__dumBreakHook = true;
      window.__dumStopAt = 0;
      const markStop = (e) => {
        const el = e && e.target && e.target.closest ? e.target.closest('[data-testid=""chat_input_local_break_button""]') : null;
        if (el) window.__dumStopAt = Date.now();
      };
      document.addEventListener('pointerdown', markStop, true);
      document.addEventListener('click', markStop, true);
    }
    const stopRecent = !!(window.__dumStopAt && (Date.now() - window.__dumStopAt < 1500));
    const breakBtn = document.querySelector('[data-testid=""chat_input_local_break_button""]');
    const br = breakBtn ? breakBtn.getBoundingClientRect() : null;
    const domBusy = !!(br && br.width > 0 && br.height > 0);
    function tryCapture(key) {
      const g = self[key];
      if (!g || typeof g.push !== 'function') return null;
      try {
        self.__doubaoCap = null;
        g.push([['__doubao_usage_probe_' + Date.now()], {}, function (r) { self.__doubaoCap = r; }]);
        const r = self.__doubaoCap;
        if (r && r.m) { self.__doubaoUsageReq = r; return r; }
      } catch (e) {}
      return null;
    }
    let req = self.__doubaoUsageReq;
    if (!req || !req.m) {
      const names = ['chunk_@flow-web/desktop', 'webpackChunkflow_web_extension'];
      for (const k of Object.keys(self)) if (/^chunk_|^webpackChunk/.test(k) && !names.includes(k)) names.push(k);
      for (const name of names) { req = tryCapture(name); if (req) break; }
    }
    if (!req || !req.m) return JSON.stringify({ ok: false, err: 'no-require' });

    let storeId = self.__doubaoStoreId;
    if (!storeId || !req.m[storeId]) {
      for (const id of Object.keys(req.m)) {
        let s = '';
        try { s = String(req.m[id]); } catch (e) { continue; }
        if (s.includes('initMessageStore') && s.includes('useMessageStore') && s.includes('Object.defineProperties')) { storeId = id; break; }
      }
      self.__doubaoStoreId = storeId;
    }
    if (!storeId) return JSON.stringify({ ok: false, err: 'no-store-module' });

    const mod = req(storeId);
    const st = mod && mod.useMessageStore && typeof mod.useMessageStore.getState === 'function' ? mod.useMessageStore.getState() : null;
    if (!st) return JSON.stringify({ ok: false, err: 'no-store-state' });

    const linksMap = st.messageLinkMap || {};
    const bare = conv.replace(/^conversation_/, '');
    let links = null, id = '';
    for (const v of [conv, bare, 'conversation_' + bare]) {
      if (linksMap[v] && linksMap[v].length) { links = linksMap[v]; id = v; break; }
    }
    if (!links) return JSON.stringify({ ok: true, conv: conv, hasAssistant: false, messageId: '', generating: false, domBusy: domBusy, stopRecent: stopRecent, finished: false, success: false, reason: '' });

    const lm = (st.localMessageMap || {})[id] || {};
    const mm = (st.messageMap || {})[id] || {};
    const getMsg = (l) => {
      if (!l) return null;
      if (typeof l === 'string') return lm[l] || mm[l] || null;
      const mid = l.messageId !== undefined ? l.messageId : (l.message_id !== undefined ? l.message_id : l.id);
      if (mid === undefined) return l;
      if (l.isLocalMessage) return lm[mid] || null;
      return mm[mid] || lm[mid] || null;
    };

    let target = null;
    for (let i = links.length - 1; i >= 0; i--) {
      const m = getMsg(links[i]);
      if (!m) continue;
      if (m.user_type !== 2) continue;
      target = m;
      break;
    }
    if (!target) return JSON.stringify({ ok: true, conv: id, hasAssistant: false, messageId: '', generating: false, domBusy: domBusy, stopRecent: stopRecent, finished: false, success: false, reason: '' });

    const e = target.ext || {};
    const msgId = String(target.message_id || target.local_message_id || target.unique_id || '');
    const fin = e.is_finish;
    const finalOk = target.final_status && target.final_status.message === 'Success';
    const isFinish = fin === true || fin === 1 || fin === '1' || target.status === 1 || finalOk;
    const generating = !isFinish || target.status === 4;
    const reason = String(e.finish_reason_chat || '');
    let success = false;
    if (!generating) {
      if (reason) success = /^succeed/i.test(reason) || reason === 'completion';
      else success = target.status === 1 || isFinish;
      if (/stop|cancel|abort|interrupt/i.test(reason)) success = false;
    }
    return JSON.stringify({
      ok: true, conv: id, hasAssistant: true, messageId: msgId,
      generating: generating, domBusy: domBusy, stopRecent: stopRecent, finished: isFinish, success: success,
      reason: reason, status: target.status === undefined ? null : target.status,
      isFinish: fin === undefined ? null : fin
    });
  } catch (e) {
    return JSON.stringify({ ok: false, err: String(e && e.message || e) });
  }
})()";
    }

    public static async Task<TurnStateResult> ReadTurnStateAsync(string conversationId, CancellationToken ct = default)
    {
        var res = new TurnStateResult();
        try
        {
            var targets = await ListTargetsAsync(ct);
            var target = SelectTarget(targets);
            if (target == null) { res.Log = "no-cdp-page-target"; return res; }

            string convId = (conversationId ?? "").Trim();
            if (convId.StartsWith("conversation_", StringComparison.OrdinalIgnoreCase))
                convId = convId.Substring("conversation_".Length);
            if (convId.Length == 0)
            {
                var m = Regex.Match(target.Url, @"/chat/([A-Za-z0-9_\-]+)");
                if (m.Success) convId = m.Groups[1].Value;
            }

            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.Zero;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await ws.ConnectAsync(new Uri(target.WsUrl), cts.Token);

            string expr = BuildTurnStateExpression(convId);
            string payload = JsonSerializer.Serialize(new
            {
                id = 1,
                method = "Runtime.evaluate",
                @params = new { expression = expr, returnByValue = true, awaitPromise = true, userGesture = false }
            });
            byte[] sendBuf = Encoding.UTF8.GetBytes(payload);
            await ws.SendAsync(new ArraySegment<byte>(sendBuf), WebSocketMessageType.Text, true, cts.Token);

            var ms = new System.IO.MemoryStream();
            byte[] recv = new byte[16384];
            string? reply = null;
            while (!cts.Token.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult rr;
                do
                {
                    rr = await ws.ReceiveAsync(new ArraySegment<byte>(recv), cts.Token);
                    if (rr.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(recv, 0, rr.Count);
                } while (!rr.EndOfMessage);
                if (rr.MessageType == WebSocketMessageType.Close) break;
                string text = Encoding.UTF8.GetString(ms.ToArray());
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.GetInt32() == 1)
                {
                    reply = text;
                    break;
                }
            }
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
            if (reply == null) { res.Log = "cdp-timeout"; return res; }

            using (var doc = JsonDocument.Parse(reply))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var errEl))
                {
                    res.Log = "cdp-error:" + errEl.ToString();
                    return res;
                }
                if (!root.TryGetProperty("result", out var resultEl) || !resultEl.TryGetProperty("result", out var inner) || !inner.TryGetProperty("value", out var valEl) || valEl.ValueKind != JsonValueKind.String)
                {
                    res.Log = "cdp-bad-response";
                    return res;
                }
                string outer = valEl.GetString() ?? "";
                using var outerDoc = JsonDocument.Parse(outer);
                var or = outerDoc.RootElement;
                bool ok = or.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                if (!ok)
                {
                    string e = or.TryGetProperty("err", out var eEl) ? eEl.ToString() : "unknown";
                    res.Log = "turn-js-fail:" + e;
                    return res;
                }
                bool GetBool(string name) => or.TryGetProperty(name, out var el) && (el.ValueKind == JsonValueKind.True || (el.ValueKind == JsonValueKind.String && el.GetString() == "1") || (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int n) && n != 0));
                string GetStr(string name) => or.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : (or.TryGetProperty(name, out el) && el.ValueKind != JsonValueKind.Null ? el.ToString() : "");
                res.Ok = true;
                res.Conv = GetStr("conv");
                res.HasAssistant = GetBool("hasAssistant");
                res.MessageId = GetStr("messageId");
                res.Generating = GetBool("generating");
                res.DomBusy = GetBool("domBusy");
                res.StopRecent = GetBool("stopRecent");
                res.Finished = GetBool("finished");
                res.Success = GetBool("success");
                res.Reason = GetStr("reason");
                res.Log = "turn-ok";
                return res;
            }
        }
        catch (Exception ex)
        {
            res.Log = "turn-ex:" + ex.Message;
            return res;
        }
    }
}