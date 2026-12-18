using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace CarnivaleMammet;

/// <summary>Where the game data comes from: Dalamud in game, Lumina in the test harness.</summary>
public interface ISheets
{
    ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T>;
    SubrowExcelSheet<T> Subrows<T>() where T : struct, IExcelSubrow<T>;
}

#if !CARNIVALE_HARNESS
public sealed class DalamudSheets(Dalamud.Plugin.Services.IDataManager data) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => data.GetExcelSheet<T>();
    public SubrowExcelSheet<T> Subrows<T>() where T : struct, IExcelSubrow<T> => data.GetSubrowExcelSheet<T>();
}
#endif

/// <summary>Resistance columns of AOZContentBriefingBNpc, in sheet order.</summary>
public static class Damage
{
    public static readonly string[] Kinds = { "Fire", "Ice", "Wind", "Earth", "Lightning", "Water", "Slashing", "Piercing", "Blunt", "Magic" };

    /// <summary>
    /// Values seen in the sheet are 0, 20 and 21: 20 = weak, 21 = resistant (confirmed in game 2026-11-30
    /// against the briefing icons).
    /// </summary>
    public const int Weak = 20, Resists = 21;
}

public sealed record Enemy(uint BriefingId, string Name, int Endurance, int[] Resist, string[] Vulnerable)
{
    public IEnumerable<string> WeakTo => Damage.Kinds.Where((_, i) => Resist[i] == Damage.Weak);
    public IEnumerable<string> Resists => Damage.Kinds.Where((_, i) => Resist[i] == Damage.Resists);
    public IEnumerable<string> OtherCodes => Damage.Kinds.Select((k, i) => (k, v: Resist[i])).Where(x => x.v is not (0 or Damage.Weak or Damage.Resists)).Select(x => $"{x.k}={x.v}");
}

/// <summary>
/// One act of a stage. FightType 1 acts point at an AOZArrangement row (the enemy line-up shown in the briefing);
/// other fight types (2 = boss, 3 = the stage 32 fight) point somewhere the sheets don't name, so their enemies are empty.
/// </summary>
public sealed record Act(int Number, int FightType, uint Ref, IReadOnlyList<Enemy> Enemies)
{
    public bool IsBoss => FightType != 1;
}

public sealed record Stage(
    uint Id, string Name, uint ContentFinderCondition, uint InstanceContent,
    int StandardSeconds, int IdealSeconds, int Gil, int Seals, int Tomes, IReadOnlyList<Act> Acts)
{
    public string Title => $"Stage {Id}: {Name}";
}

/// <summary>An AOZScore row: a bonus condition such as "Mastery of Ice" or "Can't Touch This".</summary>
public sealed record Condition(uint Id, string Name, string Description, int Score, bool Visible);

public sealed record Spell(
    uint AozRow, int Number, uint ActionId, string Name, int Rank,
    string Type, string Aspect, string DamageType, string[] Inflicts, bool TargetsEnemy,
    uint Icon, int LocationKey, uint LocationRef, string Source, string Description, string Tooltip)
{
    /// <summary>The action tooltip says it deals damage ("Deals ... damage").</summary>
    public bool Damages => Tooltip.Contains("Deals ", StringComparison.Ordinal) || Tooltip.Contains("deals ", StringComparison.Ordinal);
}

/// <summary>Static Masked Carnivale tables, all from the game data (see tests/CarnivaleHarness for what it reads).</summary>
public sealed class CarnivaleData
{
    /// <summary>The Masked Carnivale arena territory (every stage uses it).</summary>
    public const uint ArenaTerritory = 796;

    /// <summary>Blue Mage ClassJob row.</summary>
    public const uint BlueMage = 36;

    /// <summary>Stage n is InstanceContent 35000 + n (ContentFinderCondition with ContentLinkType 1).</summary>
    public const uint InstanceContentBase = 35000;

    public IReadOnlyList<Stage> Stages { get; }
    public IReadOnlyDictionary<uint, Stage> StageById { get; }
    public IReadOnlyDictionary<uint, Condition> Conditions { get; }
    public IReadOnlyList<Spell> Spells { get; }
    public IReadOnlyDictionary<uint, Spell> SpellByAction { get; }

    public CarnivaleData(ISheets sheets)
    {
        var cfcByContent = sheets.Sheet<ContentFinderCondition>()
            .Where(c => c.ContentLinkType == 1 && c.Content.RowId > InstanceContentBase && c.Content.RowId < InstanceContentBase + 200)
            .GroupBy(c => c.Content.RowId).ToDictionary(g => g.Key, g => g.First());

        var arrangement = sheets.Subrows<AOZArrangement>();
        var lineups = new Dictionary<uint, List<Enemy>>();
        foreach (var row in arrangement)
        {
            var list = new List<Enemy>();
            foreach (var a in row)
            {
                if (a.AOZContentBriefingBNpc.RowId == 0 || !a.AOZContentBriefingBNpc.IsValid)
                    continue;
                var b = a.AOZContentBriefingBNpc.Value;
                var name = b.BNpcName.IsValid ? b.BNpcName.Value.Singular.ExtractText() : "";
                if (name == "")
                    continue;
                list.Add(new Enemy(
                    a.AOZContentBriefingBNpc.RowId, Capitalise(name), b.Endurance,
                    new[] { (int)b.Fire, b.Ice, b.Wind, b.Earth, b.Thunder, b.Water, b.Slashing, b.Piercing, b.Blunt, b.Magic },
                    Vulns(b)));
            }
            lineups[row.RowId] = list;
        }

        var stages = new List<Stage>();
        foreach (var c in sheets.Sheet<AOZContent>())
        {
            if (c.RowId == 0)
                continue;
            var ic = InstanceContentBase + c.RowId;
            var cfc = cfcByContent.GetValueOrDefault(ic);
            var acts = new List<Act>();
            var refs = new[] { (c.Act1.RowId, c.Act1FightType), (c.Act2.RowId, c.Act2FightType), (c.Act3.RowId, c.Act3FightType) };
            for (var i = 0; i < 3; i++)
            {
                var (r, type) = refs[i];
                if (r == 0 && type == 0)
                    continue;
                var enemies = type == 1 ? lineups.GetValueOrDefault(r) ?? new List<Enemy>() : new List<Enemy>();
                acts.Add(new Act(i + 1, type, r, enemies));
            }
            stages.Add(new Stage(
                c.RowId, cfc.RowId == 0 ? $"Stage {c.RowId}" : cfc.Name.ExtractText(), cfc.RowId, ic,
                c.StandardFinishTime, c.IdealFinishTime, c.GilReward, c.AlliedSealsReward, c.TomestonesReward, acts));
        }
        Stages = stages.OrderBy(s => s.Id).ToList();
        StageById = Stages.ToDictionary(s => s.Id);

        Conditions = sheets.Sheet<AOZScore>().Where(s => s.RowId != 0)
            .ToDictionary(s => s.RowId, s => new Condition(s.RowId, s.Name.ExtractText(), s.Description.ExtractText(), s.Score, s.IsVisible));

        var transient = sheets.Sheet<AozActionTransient>();
        var cfcSheet = sheets.Sheet<ContentFinderCondition>();
        var tips = sheets.Sheet<ActionTransient>();
        var spells = new List<Spell>();
        foreach (var a in sheets.Sheet<AozAction>())
        {
            if (a.Action.RowId == 0 || !a.Action.IsValid || !transient.HasRow(a.RowId))
                continue;
            var t = transient.GetRow(a.RowId);
            var stats = ParseStats(t.Stats.ExtractText());
            var loc = t.Location.RowId;
            var source = t.LocationKey switch
            {
                4 when cfcSheet.HasRow(loc) => cfcSheet.GetRow(loc).Name.ExtractText() is var n && n != "" ? Capitalise(n) : $"duty {loc}",
                3 => "Blue Mage starting spell",
                1 => "Open world",
                2 => "Other (not a duty)",
                _ => $"location key {t.LocationKey}",
            };
            spells.Add(new Spell(
                a.RowId, t.Number, a.Action.RowId, a.Action.Value.Name.ExtractText(), a.Rank,
                stats.GetValueOrDefault("Type", ""), stats.GetValueOrDefault("Aspect", ""), stats.GetValueOrDefault("Damage", ""),
                Causes(t), t.TargetsEnemy, t.Icon, t.LocationKey, loc, source, t.Description.ExtractText(),
                tips.HasRow(a.Action.RowId) ? tips.GetRow(a.Action.RowId).Description.ExtractText() : ""));
        }
        Spells = spells.OrderBy(s => s.Number).ToList();
        SpellByAction = Spells.GroupBy(s => s.ActionId).ToDictionary(g => g.Key, g => g.First());
    }

    public Condition? ConditionFor(int id) => id > 0 && Conditions.TryGetValue((uint)id, out var c) ? c : null;

    /// <summary>"Type: Magic\nAspect: Wind\nRank: ★★★★" → { Type: Magic, Aspect: Wind, Rank: ★★★★ }.</summary>
    public static Dictionary<string, string> ParseStats(string stats)
    {
        var d = new Dictionary<string, string>();
        foreach (var line in stats.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = line.IndexOf(':');
            if (i > 0)
                d[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        return d;
    }

    /// <summary>
    /// The sheet's *Vuln flags are set for effects the enemy is IMMUNE to; the briefing's "vulnerable to" list is the rest.
    /// (Crom Dubh: flags Petrify..Instant death, so vulnerable to Slow, Interrupt, Blind. Confirmed in game 2026-11-30.)
    /// HideStats enemies (Azulmagia, Siegfried, Gogo, Goldor) show nothing in the briefing, so nothing here either.
    /// </summary>
    private static string[] Vulns(AOZContentBriefingBNpc b)
    {
        if (b.HideStats)
            return Array.Empty<string>();
        var v = new List<string>();
        if (!b.SlowVuln) v.Add("Slow");
        if (!b.PetrificationVuln) v.Add("Petrify");
        if (!b.ParalysisVuln) v.Add("Paralysis");
        if (!b.InterruptionVuln) v.Add("Interrupt");
        if (!b.BlindVuln) v.Add("Blind");
        if (!b.StunVuln) v.Add("Stun");
        if (!b.SleepVuln) v.Add("Sleep");
        if (!b.BindVuln) v.Add("Bind");
        if (!b.HeavyVuln) v.Add("Heavy");
        if (!b.FlatOrDeathVuln) v.Add("Instant death");
        return v.ToArray();
    }

    private static string[] Causes(AozActionTransient t)
    {
        var v = new List<string>();
        if (t.CauseSlow) v.Add("Slow");
        if (t.CausePetrify) v.Add("Petrify");
        if (t.CauseParalysis) v.Add("Paralysis");
        if (t.CauseInterrupt) v.Add("Interrupt");
        if (t.CauseBlind) v.Add("Blind");
        if (t.CauseStun) v.Add("Stun");
        if (t.CauseSleep) v.Add("Sleep");
        if (t.CauseBind) v.Add("Bind");
        if (t.CauseHeavy) v.Add("Heavy");
        if (t.CauseDeath) v.Add("Instant death");
        return v.ToArray();
    }

    public static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
