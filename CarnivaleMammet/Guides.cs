using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarnivaleMammet;

public sealed class WeeklyRunJson
{
    public uint Stage { get; set; }
    public List<string> Conditions { get; set; } = new();
    public List<string> Spells { get; set; } = new();
    public List<string> Needs { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    public string Source { get; set; } = "";
}

public sealed class SubstituteJson
{
    public string For { get; set; } = "";
    public List<string> Use { get; set; } = new();
    public string Note { get; set; } = "";
    public string Source { get; set; } = "";
}

public sealed class StageTipsJson
{
    public uint Stage { get; set; }
    public List<string> Tips { get; set; } = new();
}

public sealed class BasicsJson
{
    public string Source { get; set; } = "";
    public List<string> Lines { get; set; } = new();
    public List<string> Spells { get; set; } = new();
}

public sealed class GuidesFile
{
    public BasicsJson Basics { get; set; } = new();
    public List<SubstituteJson> Substitutes { get; set; } = new();
    public List<WeeklyRunJson> Weekly { get; set; } = new();
    public List<StageTipsJson> Stages { get; set; } = new();
}

/// <summary>How a guide cleared one stage with one exact set of conditions (merged across videos that repeat it).</summary>
public sealed record WeeklyRun(uint Stage, IReadOnlySet<uint> Conditions, IReadOnlyList<Spell> Spells, IReadOnlyList<string> Needs,
    IReadOnlyList<string> Notes, IReadOnlyList<string> Sources);

public sealed record Substitute(Spell For, IReadOnlyList<Spell> Use, string Note, string Source);

/// <summary>
/// Guide suggestions (Data/guides.json): Blue Academy's runs of each weekly target in the 20-week rotation, substitutions,
/// per-stage tips and the base bar. Names are checked against the game data; problems go to <see cref="Problems"/>.
/// </summary>
public sealed class Guides
{
    public const string StageGuideUrl = "https://blue-academy.pages.dev/masked-carnivale/stages/{0:00}/";

    public IReadOnlyList<WeeklyRun> Weekly { get; }
    public IReadOnlyList<Substitute> Substitutes { get; }
    public IReadOnlyDictionary<uint, IReadOnlyList<string>> StageTips { get; }
    public IReadOnlyList<string> Basics { get; }
    public string BasicsSource { get; }
    public List<string> Problems { get; } = new();

    public Guides(Stream json, CarnivaleData data, Playbook playbook)
    {
        var file = JsonSerializer.Deserialize<GuidesFile>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        }) ?? new GuidesFile();

        var condByName = data.Conditions.Values.ToDictionary(c => c.Name, c => c.Id, StringComparer.OrdinalIgnoreCase);

        Spell? Find(string name, string where)
        {
            var s = playbook.Spell(name);
            if (s == null)
                Problems.Add($"{where}: '{name}' is not a blue magic spell");
            return s;
        }

        var runs = new Dictionary<string, (uint stage, HashSet<uint> conds, List<Spell> spells, List<string> needs, List<string> notes, List<string> sources)>();
        foreach (var w in file.Weekly)
        {
            var where = $"weekly stage {w.Stage} [{string.Join(", ", w.Conditions)}]";
            if (!data.StageById.ContainsKey(w.Stage))
                Problems.Add($"{where}: no such stage");
            var conds = new HashSet<uint>();
            foreach (var c in w.Conditions)
                if (condByName.TryGetValue(c, out var id)) conds.Add(id);
                else Problems.Add($"{where}: unknown condition '{c}'");
            foreach (var n in w.Needs.Where(n => !Playbook.NeedKinds.Contains(n)))
                Problems.Add($"{where}: unknown need '{n}'");
            var key = Key(w.Stage, conds);
            if (!runs.TryGetValue(key, out var r))
                runs[key] = r = (w.Stage, conds, new(), new(), new(), new());
            foreach (var n in w.Spells)
                if (Find(n, where) is { } s && !r.spells.Contains(s)) r.spells.Add(s);
            foreach (var n in w.Needs.Where(n => !r.needs.Contains(n))) r.needs.Add(n);
            foreach (var n in w.Notes.Where(n => !r.notes.Contains(n))) r.notes.Add(n);
            if (w.Source != "" && !r.sources.Contains(w.Source)) r.sources.Add(w.Source);
        }
        Weekly = runs.Values.Select(r => new WeeklyRun(r.stage, r.conds, r.spells, r.needs, r.notes, r.sources)).ToList();

        var subs = new List<Substitute>();
        foreach (var s in file.Substitutes)
            if (Find(s.For, "substitute") is { } f)
                subs.Add(new Substitute(f, s.Use.Select(u => Find(u, $"substitute for {s.For}")).Where(u => u != null).Select(u => u!).ToList(), s.Note, s.Source));
        Substitutes = subs;

        StageTips = file.Stages.ToDictionary(s => s.Stage, s => (IReadOnlyList<string>)s.Tips);
        Basics = file.Basics.Lines;
        BasicsSource = file.Basics.Source;
        foreach (var n in file.Basics.Spells)
            Find(n, "basics");
    }

    private static string Key(uint stage, IEnumerable<uint> conds) => $"{stage}:{string.Join(",", conds.OrderBy(c => c))}";

    /// <summary>The guide run for exactly this stage and these conditions, if a video covered it.</summary>
    public WeeklyRun? RunFor(uint stage, IEnumerable<uint> conds)
    {
        var set = conds.ToHashSet();
        return Weekly.FirstOrDefault(r => r.Stage == stage && r.Conditions.SetEquals(set));
    }

    public IEnumerable<Substitute> SubstitutesFor(Spell s) => Substitutes.Where(x => x.For.AozRow == s.AozRow);
}
