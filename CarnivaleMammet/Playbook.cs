using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarnivaleMammet;

public sealed class PlaybookAct
{
    public int Act { get; set; }
    public string Foes { get; set; } = "";
    public List<string> Steps { get; set; } = new();
}

/// <summary>How to clear one stage, from the written guides (Data/stages.json).</summary>
public sealed class StagePlaybook
{
    public uint Stage { get; set; }
    public List<string> Core { get; set; } = new();
    public List<string> Recommended { get; set; } = new();
    public List<string> Needs { get; set; } = new();
    public List<string> Roles { get; set; } = new();
    public List<PlaybookAct> Acts { get; set; } = new();
    public List<string> Dangers { get; set; } = new();
    public List<string> Alternatives { get; set; } = new();
    public List<string> Sources { get; set; } = new();

    public PlaybookAct? ActFor(int act) => Acts.FirstOrDefault(a => a.Act == act);
}

public sealed class SourcedList
{
    public string Source { get; set; } = "";
    public List<string> Spells { get; set; } = new();
    public List<string> Lines { get; set; } = new();
}

public sealed class PlaybookFile
{
    public List<StagePlaybook> Stages { get; set; } = new();
    public SourcedList FaceSpells { get; set; } = new();
    public SourcedList Tips { get; set; } = new();
}

/// <summary>
/// The stage playbooks plus lookups against the game data. Spell names in the JSON are matched to the game's
/// names case-insensitively ("the Ram's Voice"); anything that doesn't match is listed in <see cref="Problems"/>.
/// </summary>
public sealed class Playbook
{
    /// <summary>Kinds of spell a stage can say it needs; the solver (phase 3) fills them from the spellbook.</summary>
    public static readonly string[] NeedKinds =
        { "Fire", "Ice", "Wind", "Earth", "Lightning", "Water", "Physical", "Magic", "Interrupt", "Stun", "Sleep", "Slow", "Blind", "Bind", "Heavy", "Petrify", "Paralysis", "Heal" };

    /// <summary>Role and general actions a playbook may name (not blue magic, so not in the spellbook).</summary>
    public static readonly string[] RoleActions = { "Swiftcast", "Surecast", "Sleep", "Addle", "Lucid Dreaming", "Sprint" };

    public IReadOnlyDictionary<uint, StagePlaybook> ByStage { get; }
    public IReadOnlyList<Spell> FaceSpells { get; }
    public string FaceSource { get; }
    public IReadOnlyList<string> Tips { get; }
    public string TipsSource { get; }
    public List<string> Problems { get; } = new();

    private readonly Dictionary<string, Spell> byName;

    public Playbook(Stream json, CarnivaleData data)
    {
        var file = JsonSerializer.Deserialize<PlaybookFile>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        }) ?? new PlaybookFile();

        byName = data.Spells.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        ByStage = file.Stages.GroupBy(s => s.Stage).ToDictionary(g => g.Key, g => g.First());

        foreach (var s in file.Stages)
        {
            foreach (var n in s.Core.Concat(s.Recommended))
                if (!byName.ContainsKey(n))
                    Problems.Add($"stage {s.Stage}: '{n}' is not a blue magic spell");
            foreach (var n in s.Needs.Where(n => !NeedKinds.Contains(n)))
                Problems.Add($"stage {s.Stage}: unknown need '{n}'");
            foreach (var n in s.Roles.Where(n => !RoleActions.Contains(n)))
                Problems.Add($"stage {s.Stage}: unknown role action '{n}'");
            if (!data.StageById.TryGetValue(s.Stage, out var stage))
                Problems.Add($"stage {s.Stage}: no such stage");
            else
                foreach (var a in s.Acts.Where(a => stage.Acts.All(x => x.Number != a.Act)))
                    Problems.Add($"stage {s.Stage}: act {a.Act} isn't in the game data ({stage.Acts.Count} acts)");
        }
        foreach (var st in data.Stages.Where(st => !ByStage.ContainsKey(st.Id)))
            Problems.Add($"stage {st.Id}: no playbook");

        FaceSpells = file.FaceSpells.Spells.Select(n => byName.GetValueOrDefault(n)).Where(s => s != null).Select(s => s!).ToList();
        foreach (var n in file.FaceSpells.Spells.Where(n => !byName.ContainsKey(n)))
            Problems.Add($"face spells: '{n}' is not a blue magic spell");
        FaceSource = file.FaceSpells.Source;
        Tips = file.Tips.Lines;
        TipsSource = file.Tips.Source;
    }

    public Spell? Spell(string name) => byName.GetValueOrDefault(name);

    public StagePlaybook? For(uint stage) => ByStage.GetValueOrDefault(stage);

    /// <summary>Does this spell fill a need kind? Elements from the spell's aspect/damage, statuses from its Inflicts.</summary>
    public static bool Fills(Spell s, string need) => need switch
    {
        "Physical" => s.Type == "Physical",
        "Magic" => s.Type == "Magic",
        "Heal" => HealSpells.Contains(s.Name),
        "Fire" or "Ice" or "Wind" or "Earth" or "Lightning" or "Water" =>
            s.Aspect.Equals(need, StringComparison.OrdinalIgnoreCase) || s.DamageType.Contains(need, StringComparison.OrdinalIgnoreCase),
        _ => s.Inflicts.Contains(need),
    };

    /// <summary>
    /// Self-heals named by the guides (Hooked on a Healing's Pom Cure / Exuviation / White Wind, plus Angel's Snack and Stotram).
    /// Phase 3 will check these against the action tooltips.
    /// </summary>
    public static readonly HashSet<string> HealSpells = new(StringComparer.OrdinalIgnoreCase)
        { "White Wind", "Pom Cure", "Exuviation", "Angel's Snack", "Stotram" };
}
