using System;
using System.Collections.Generic;
using System.Linq;

namespace DoubaoUsageMonitor;

public sealed class UsageData
{
    public string Used { get; set; } = "";
    public string Total { get; set; } = "";
    public double Percent { get; set; }
    public double MsgPct { get; set; }
    public double SysPct { get; set; }
    public double ToolPct { get; set; }
    public double SkillPct { get; set; }
    public string Quota { get; set; } = "";
    public string GiftText { get; set; } = "";
    public double? GiftUsed { get; set; }
    public double? GiftTotal { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public string SessionKey { get; set; } = "";
}

public sealed class AnchorInfo
{
    public int WinLeft, WinTop, WinRight, WinBottom;
    // offsets relative to the Doubao window rect (physical pixels)
    public int GapLeft, GapRight, RowTop, RowHeight, InputTop, InputRight, InputLeft;
    public bool Valid;

    public int GapWidth => GapRight - GapLeft;
}

public sealed class CollectResult
{
    public UsageData? Data;
    public List<string> Tokens = new();
    public string Log = "";
    public bool Ok => Data != null;
}

public sealed class TurnStateResult
{
    public bool Ok;
    public string Conv = "";
    public bool HasAssistant;
    public string MessageId = "";
    public bool Generating;
    public bool DomBusy;
    public bool StopRecent;
    public bool Finished;
    public bool Success;
    public string Reason = "";
    public string Log = "";
}