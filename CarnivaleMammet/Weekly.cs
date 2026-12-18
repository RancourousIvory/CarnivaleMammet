using System;
using System.Collections.Generic;
using System.Linq;

namespace CarnivaleMammet;

public enum Tier { Novice = 0, Moderate = 1, Advanced = 2 }

/// <summary>One weekly target as the game holds it in AgentAozContentBriefing.</summary>
[Serializable]
public class WeeklyTarget
{
    public Tier Tier { get; set; }

    /// <summary>AOZContent row = stage number (1-32).</summary>
    public uint StageId { get; set; }

    /// <summary>The game's own display string for this target (WeeklyNoviceTitle etc.).</summary>
    public string Title { get; set; } = "";

    /// <summary>Raw requirement bytes. Assumed to be AOZScore rows (conditions); 0 = unused slot.</summary>
    public int[] Requirements { get; set; } = Array.Empty<int>();

    public bool Done { get; set; }

    /// <summary>
    /// When we saw you clear this stage this week (result screen). The game only refreshes its own weekly flags when the
    /// briefing opens (confirmed in game 2026-11-30), and only counts the clear if every condition was met, so until then this is "cleared, unconfirmed".
    /// </summary>
    public DateTime? ClearedUtc { get; set; }

    public bool ClearedUnconfirmed => !Done && ClearedUtc != null;
    public int Gil { get; set; }
    public int Seals { get; set; }
    public int Tomes { get; set; }
}

/// <summary>This week's three targets, as read (or remembered) for one character.</summary>
[Serializable]
public class WeeklyTargets
{
    /// <summary>The reset this read belongs to (see <see cref="Weekly.WeekStart"/>).</summary>
    public DateTime WeekStartUtc { get; set; }
    public DateTime ReadUtc { get; set; }
    public List<WeeklyTarget> Targets { get; set; } = new();

    public int DoneCount => Targets.Count(t => t.Done);
    public bool IsCurrent(DateTime nowUtc) => WeekStartUtc == Weekly.WeekStart(nowUtc);
}

public static class Weekly
{
    /// <summary>Weekly content resets Tuesday 08:00 UTC.</summary>
    public static readonly TimeSpan ResetTime = TimeSpan.FromHours(8);

    /// <summary>The most recent Tuesday 08:00 UTC at or before <paramref name="nowUtc"/>.</summary>
    public static DateTime WeekStart(DateTime nowUtc)
    {
        var day = nowUtc.Date;
        var back = ((int)day.DayOfWeek - (int)DayOfWeek.Tuesday + 7) % 7;
        var start = day.AddDays(-back) + ResetTime;
        if (start > nowUtc)
            start = start.AddDays(-7);
        return DateTime.SpecifyKind(start, DateTimeKind.Utc);
    }

    public static DateTime NextReset(DateTime nowUtc) => WeekStart(nowUtc).AddDays(7);

    public static string Until(DateTime nowUtc)
    {
        var left = NextReset(nowUtc) - nowUtc;
        return left.TotalDays >= 1 ? $"{(int)left.TotalDays}d {left.Hours}h" : $"{left.Hours}h {left.Minutes}m";
    }
}
