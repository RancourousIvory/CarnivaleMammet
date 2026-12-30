using System;
using System.Collections.Generic;
using System.Linq;

namespace CarnivaleMammet;

public enum SlotReason { GuideRun, Core, Need, Condition, Useful }

public sealed record Slot(Spell Spell, SlotReason Reason, string Why);

/// <summary>Uncertain = only met if effects we can't confirm also count (shown amber).</summary>
public sealed record ConditionCheck(Condition Condition, bool Met, string Note, bool PlayOnly, bool Uncertain = false);

/// <summary>What the solver suggests for one stage and set of conditions.</summary>
public sealed class Loadout
{
    public List<Slot> Slots { get; } = new();
    public List<ConditionCheck> Checks { get; } = new();

    /// <summary>Things that stop the guide's plan or a condition from working with this set: say so plainly.</summary>
    public List<string> Conflicts { get; } = new();

    /// <summary>Spells the plan wants that you haven't learned (with where to learn them).</summary>
    public List<Spell> Missing { get; } = new();

    /// <summary>How to play for conditions that aren't about the set (no damage, no Sprint, time).</summary>
    public List<string> PlayNotes { get; } = new();

    public List<string> RoleActions { get; } = new();

    /// <summary>The guide video that cleared exactly this stage with these conditions, if any.</summary>
    public WeeklyRun? Run { get; set; }

    /// <summary>Swaps made from the guides' substitution list, and core spells set aside because a guide run replaces them.</summary>
    public List<string> GuideNotes { get; } = new();

    public bool Viable => Conflicts.Count == 0 && Checks.All(c => c.Met);
    public bool Contains(Spell s) => Slots.Any(x => x.Spell.AozRow == s.AozRow);

    /// <summary>The spells the plan depends on (everything but the "Useful" extras), split by whether they're in the active set.</summary>
    public (List<Spell> Add, List<Spell> Set) CompareWith(IEnumerable<uint> activeActions)
    {
        var active = activeActions.Where(a => a != 0).ToHashSet();
        var must = Slots.Where(x => x.Reason != SlotReason.Useful).Select(x => x.Spell).ToList();
        return (must.Where(s => !active.Contains(s.ActionId)).ToList(), must.Where(s => active.Contains(s.ActionId)).ToList());
    }
}

/// <summary>
/// Builds a 24-spell set for a stage: the guide's core spells, then whatever the stage and the weekly conditions need,
/// then the guide's useful spells, all from the spells you have learned. Conditions are hard rules (a weekly target only
/// counts when all of them are met), so a core spell that breaks one is reported as a conflict, not quietly dropped.
/// Pure logic: no game access, so the harness can run it.
/// </summary>
public static class Solver
{
    public const int SetSize = 24;

    public static readonly string[] Elements = { "Fire", "Ice", "Wind", "Earth", "Lightning", "Water" };
    public static readonly string[] PhysicalTypes = { "Blunt", "Piercing", "Slashing" };

    /// <summary>Spells that restore HP (Ain't Got Time to Bleed): the guide heals plus Devour, which the wiki says breaks it.</summary>
    public static readonly HashSet<string> RestoresHp = new(Playbook.HealSpells.Append("Devour"), StringComparer.OrdinalIgnoreCase);

    /// <summary>Unusual enfeeblements the wiki names (they count for Enfeeble Me Tender and aren't in the status flags).</summary>
    private static readonly Dictionary<string, string> ExtraEnfeebles = new(StringComparer.OrdinalIgnoreCase)
        { ["Song of Torment"] = "Bleeding", ["Feather Rain"] = "Windburn" };

    /// <summary>
    /// Other debuffs the spell tooltips show. Nobody documents whether they count for Enfeeble Me Tender, so a set that
    /// needs them to reach the target is marked uncertain.
    /// </summary>
    private static readonly Dictionary<string, string[]> PossibleEnfeebles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bad Breath"] = new[] { "Poison", "Damage Down" },
        ["Off-guard"] = new[] { "Off-guard" },
        ["Peculiar Light"] = new[] { "Peculiar Light" },
        ["Magic Hammer"] = new[] { "INT/MND Down" },
        ["Mortal Flame"] = new[] { "Mortal Flame (DoT)" },
        ["Breath of Magic"] = new[] { "Breath of Magic (DoT)" },
    };

    public static IEnumerable<string> PossibleEnfeeblesOf(Spell s) => PossibleEnfeebles.TryGetValue(s.Name, out var p) ? p : Enumerable.Empty<string>();

    // AOZScore rows.
    public const uint ElementalMastery = 15, TotalMastery = 16;
    private const uint TooFast = 1, SlowAndSteady = 2, TenWays = 3, FourWays = 4, CantTouch = 5, NoBleed = 6, Interruptus = 7,
        WalkInPark = 8, Enfeeble6 = 17, Enfeeble9 = 18, Physical = 19,
        AdvancedCasting = 20, BeginnerCasting = 21, FourFaced = 22, EightFaced = 29, HookedOnHealing = 30;

    private static readonly Dictionary<uint, string> MasteryElement = new()
        { [9] = "Fire", [10] = "Water", [11] = "Earth", [12] = "Wind", [13] = "Ice", [14] = "Lightning" };

    public static IEnumerable<string> ElementsOf(Spell s)
    {
        foreach (var e in Elements)
            if (s.Aspect.Equals(e, StringComparison.OrdinalIgnoreCase) || s.DamageType.Contains(e, StringComparison.OrdinalIgnoreCase))
                yield return e;
    }

    /// <summary>Each "Mastery of ..." condition with its element and the spells that count for it.</summary>
    public static IReadOnlyList<(Condition Condition, string Element, IReadOnlyList<Spell> Spells)> ElementMasteries(CarnivaleData data) =>
        MasteryElement.OrderBy(kv => kv.Key).Where(kv => data.Conditions.ContainsKey(kv.Key))
            .Select(kv => (data.Conditions[kv.Key], kv.Value, (IReadOnlyList<Spell>)data.Spells.Where(s => ElementsOf(s).Contains(kv.Value)).ToList())).ToList();

    /// <summary>The three damage types Total Mastery asks for on top of the elements, with their spells.</summary>
    public static IReadOnlyList<(string Type, IReadOnlyList<Spell> Spells)> TotalMasteryTypes(CarnivaleData data) =>
        PhysicalTypes.Select(t => (t, (IReadOnlyList<Spell>)data.Spells.Where(s => PhysicalTypesOf(s).Contains(t)).ToList())).ToList();

    public static IEnumerable<string> PhysicalTypesOf(Spell s) => PhysicalTypes.Where(t => s.DamageType.Contains(t, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<string> EnfeeblesOf(Spell s)
    {
        foreach (var i in s.Inflicts.Where(i => i is not ("Interrupt" or "Instant death")))
            yield return i;
        if (ExtraEnfeebles.TryGetValue(s.Name, out var extra))
            yield return extra;
    }

    public static Loadout Solve(CarnivaleData data, Playbook playbook, Stage stage, IEnumerable<int> conditionIds, Func<Spell, bool> learned, Guides? guides = null)
    {
        var lo = new Loadout();
        var pb = playbook.For(stage.Id);
        var conds = conditionIds.Where(c => c > 0).Select(c => data.ConditionFor(c)).Where(c => c != null).Select(c => c!).ToList();
        var ids = conds.Select(c => c.Id).ToHashSet();
        var mastery = ids.Where(MasteryElement.ContainsKey).Select(i => MasteryElement[i]).ToList();

        // --- What the conditions forbid -------------------------------------------------------------------------
        string? Forbidden(Spell s)
        {
            if (ids.Contains(Physical) && s.Type != "Physical")
                return "Let's Get Physical (physical actions only)";
            if (ids.Contains(AdvancedCasting) && s.Rank is < 4)
                return "Advanced Spellcasting (rank 4-5 only)";
            if (ids.Contains(BeginnerCasting) && s.Rank is > 2)
                return "Beginner Spellcasting (rank 1-2 only)";
            if (ids.Contains(NoBleed) && RestoresHp.Contains(s.Name))
                return "Ain't Got Time to Bleed (no healing)";
            foreach (var m in mastery)
                if (ElementsOf(s).Any(e => e != m))
                    return $"Mastery of {m} ({string.Join("/", ElementsOf(s))}-aspected)";
            return null;
        }

        var frozen = false; // set once the plan is cut to size: checks may then only look, not add
        bool Usable(Spell s) => !frozen && learned(s) && Forbidden(s) == null;

        void Add(Spell s, SlotReason reason, string why)
        {
            if (!lo.Contains(s))
                lo.Slots.Add(new Slot(s, reason, why));
        }

        void Want(Spell s)
        {
            if (!learned(s) && !lo.Missing.Contains(s))
                lo.Missing.Add(s);
        }

        // Spells a need or condition can pick from: learned, allowed, guide's picks first, then higher rank.
        var recommended = pb == null ? new HashSet<string>() : pb.Core.Concat(pb.Recommended).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IEnumerable<Spell> Candidates(Func<Spell, bool> fits) => data.Spells.Where(s => fits(s) && Usable(s))
            .OrderByDescending(s => recommended.Contains(s.Name)).ThenByDescending(s => s.Rank);

        // For an element: a spell that deals that element's damage, magic first (physical spells barely hurt slimes and
        // puddings even when they carry an element), then the guide's picks.
        IEnumerable<Spell> ElementCandidates(string el) => data.Spells.Where(s => ElementsOf(s).Contains(el) && s.Damages && Usable(s))
            .OrderByDescending(s => s.Type == "Magic").ThenByDescending(s => recommended.Contains(s.Name)).ThenByDescending(s => s.Rank);

        IEnumerable<Spell> NeedCandidates(string need) => Elements.Contains(need)
            ? ElementCandidates(need)
            : need is "Physical" or "Magic"
                ? Candidates(c => Playbook.Fills(c, need) && c.Damages)
                : Candidates(c => Playbook.Fills(c, need));

        // A guide substitution for a spell you can't use here (not learned, or it breaks a condition).
        Substitute? SubRule(Spell s) => guides?.SubstitutesFor(s).FirstOrDefault(x => x.Use.Any(Usable));
        bool TrySubstitute(Spell s, string why, SlotReason reason)
        {
            var rule = SubRule(s);
            var use = rule?.Use.FirstOrDefault(Usable);
            if (rule == null || use == null)
                return false;
            Add(use, reason, $"instead of {s.Name} ({why})");
            lo.GuideNotes.Add($"{use.Name} instead of {s.Name}: {rule.Note}");
            return true;
        }

        // --- 0. A guide's run of exactly this target -------------------------------------------------------------
        var run = guides?.RunFor(stage.Id, ids);
        lo.Run = run;
        if (run != null)
            foreach (var s in run.Spells)
            {
                var why = Forbidden(s);
                if (why != null)
                {
                    if (!TrySubstitute(s, why, SlotReason.GuideRun))
                        lo.Conflicts.Add($"The guide's run uses {s.Name}, which breaks {why}.");
                    continue;
                }
                if (!learned(s))
                {
                    if (TrySubstitute(s, "not learned", SlotReason.GuideRun))
                        continue;
                    Want(s);
                    // If it was there for one of the run's needs (e.g. Sonic Boom as the wind spell), another spell can do that job.
                    var job = run.Needs.FirstOrDefault(n => Playbook.Fills(s, n));
                    if (job != null)
                        lo.GuideNotes.Add($"The guide used {s.Name} as {NeedText(job)}; you haven't learned it, so another one is picked.");
                    else
                        lo.Conflicts.Add($"The guide's run uses {s.Name}, which you haven't learned (learn at {s.Source}).");
                    continue;
                }
                Add(s, SlotReason.GuideRun, "used in the guide's run of this target");
            }

        // --- 1. The stage plan's core spells ----------------------------------------------------------------------
        // A guide run that names spells or needs is the lead plan: the stage plan's spells still go in when allowed (as
        // extras under 4 / 10 Ways to Die, which cap how many you may cast), and ones that break a condition are set aside,
        // not conflicts. A run with only notes (e.g. "an AoE spell helps") leaves the stage plan in charge.
        var runLeads = run != null && (run.Spells.Count > 0 || run.Needs.Count > 0);
        var capped = ids.Contains(FourWays) || ids.Contains(TenWays);
        if (pb != null)
        {
            foreach (var name in pb.Core)
            {
                var s = playbook.Spell(name);
                if (s == null || lo.Contains(s))
                    continue;
                var why = Forbidden(s);
                if (runLeads)
                {
                    if (why == null && learned(s))
                        Add(s, capped ? SlotReason.Useful : SlotReason.Core, "the stage plan");
                    else if (why != null)
                        lo.GuideNotes.Add($"Leaving out {s.Name} (breaks {why}): the guide's run doesn't need it.");
                    else
                    {
                        Want(s);
                        lo.GuideNotes.Add($"The stage plan uses {s.Name} (learn at {s.Source}); the guide's run manages without it.");
                    }
                    continue;
                }
                if (why != null)
                {
                    if (TrySubstitute(s, why, SlotReason.Core))
                        continue;
                    // A core spell that also fills one of the stage's needs can be swapped for another spell filling it.
                    var need = pb.Needs.FirstOrDefault(n => Playbook.Fills(s, n));
                    var sub = need == null ? null : NeedCandidates(need).FirstOrDefault();
                    if (sub != null)
                        Add(sub, SlotReason.Core, $"instead of {s.Name} ({why})");
                    else
                        lo.Conflicts.Add($"The guide's plan uses {s.Name}, which breaks {why}.");
                    continue;
                }
                if (!learned(s))
                {
                    if (TrySubstitute(s, "not learned", SlotReason.Core))
                        continue;
                    Want(s);
                    lo.Conflicts.Add($"The guide's plan uses {s.Name}, which you haven't learned (learn at {s.Source}).");
                    continue;
                }
                Add(s, SlotReason.Core, "the guide's plan");
            }

            // --- 2. What the stage needs (an element, physical or magic damage, a status, a heal) ---------------------
            foreach (var need in runLeads ? run!.Needs : pb.Needs.Concat(run?.Needs ?? (IReadOnlyList<string>)Array.Empty<string>()).Distinct())
            {
                if (lo.Slots.Any(x => x.Reason != SlotReason.Useful && Playbook.Fills(x.Spell, need)))
                    continue;
                if (need == "Heal" && ids.Contains(NoBleed))
                {
                    lo.Conflicts.Add("The guide heals through this stage, but Ain't Got Time to Bleed forbids healing: you must take no unhealed damage you can't afford.");
                    continue;
                }
                var pick = NeedCandidates(need).FirstOrDefault();
                if (pick != null)
                {
                    Add(pick, SlotReason.Need, NeedText(need));
                    continue;
                }
                var anyLearned = data.Spells.Where(c => Playbook.Fills(c, need) && learned(c)).ToList();
                var blocked = anyLearned.Select(Forbidden).FirstOrDefault(f => f != null);
                if (blocked != null)
                    lo.Conflicts.Add($"The stage needs {NeedText(need)}, but every one you have breaks {blocked}.");
                else
                {
                    var learnable = data.Spells.Where(c => Playbook.Fills(c, need) && Forbidden(c) == null).OrderByDescending(c => c.Rank).FirstOrDefault();
                    if (learnable != null)
                        Want(learnable);
                    lo.Conflicts.Add($"The stage needs {NeedText(need)} and you have none{(learnable != null ? $" (e.g. {learnable.Name}, learn at {learnable.Source})" : "")}.");
                }
            }
            lo.RoleActions.AddRange(pb.Roles.Where(r => !ids.Contains(Physical)));
        }
        else
            lo.Conflicts.Add("No guide plan for this stage yet.");

        // --- 3. What each condition needs -----------------------------------------------------------------------
        var vulnerable = stage.Acts.SelectMany(a => a.Enemies).SelectMany(e => e.Vulnerable).ToHashSet();
        var enemyDataComplete = stage.Acts.All(a => !a.IsBoss);

        // The spell-count conditions go last, so they count what the other conditions added; shown in the original order.
        void RunChecks()
        {
            lo.Checks.Clear();
            lo.PlayNotes.Clear();
            lo.Checks.AddRange(conds.OrderBy(c => c.Id is FourWays or TenWays).Select(Check).ToList().OrderBy(k => conds.IndexOf(k.Condition)));
        }
        RunChecks();

        ConditionCheck Check(Condition c)
        {
            var set = () => lo.Slots.Select(x => x.Spell).ToList();
            switch (c.Id)
            {
                case var m when MasteryElement.ContainsKey(m):
                {
                    var el = MasteryElement[m];
                    if (!set().Any(s => ElementsOf(s).Contains(el)))
                    {
                        var pick = ElementCandidates(el).FirstOrDefault();
                        if (pick != null)
                            Add(pick, SlotReason.Condition, $"{Article(el)} {el} spell for {c.Name}");
                    }
                    var ok = set().Any(s => ElementsOf(s).Contains(el));
                    return new(c, ok, ok ? $"Cast at least one {el} spell and no other element." : $"You have no usable {el} spell.", false);
                }
                case ElementalMastery:
                case TotalMastery:
                {
                    var missing = new List<string>();
                    foreach (var el in Elements)
                    {
                        if (set().Any(s => ElementsOf(s).Contains(el)))
                            continue;
                        var pick = ElementCandidates(el).FirstOrDefault();
                        if (pick != null) Add(pick, SlotReason.Condition, $"{el} for {c.Name}");
                        else missing.Add(el);
                    }
                    if (c.Id == TotalMastery)
                        foreach (var t in PhysicalTypes)
                        {
                            if (set().Any(s => PhysicalTypesOf(s).Contains(t)))
                                continue;
                            var pick = Candidates(s => PhysicalTypesOf(s).Contains(t)).FirstOrDefault();
                            if (pick != null) Add(pick, SlotReason.Condition, $"{t} for {c.Name}");
                            else missing.Add(t);
                        }
                    return new(c, missing.Count == 0, missing.Count == 0 ? "Cast each of them at least once." : $"No usable spell for: {string.Join(", ", missing)}.", false);
                }
                case Enfeeble6:
                case Enfeeble9:
                {
                    var need = c.Id == Enfeeble6 ? 6 : 9;
                    bool Lands(string e) => !enemyDataComplete || e is "Bleeding" or "Windburn" || vulnerable.Contains(e);
                    var addle = !ids.Contains(Physical);
                    if (addle && !lo.RoleActions.Contains("Addle"))
                        lo.RoleActions.Add("Addle");
                    var sure = set().SelectMany(EnfeeblesOf).Where(Lands).ToHashSet();
                    if (addle) sure.Add("Addle");
                    foreach (var s in Candidates(s => EnfeeblesOf(s).Any(Lands)).ToList())
                    {
                        if (sure.Count >= need) break;
                        var fresh = EnfeeblesOf(s).Where(e => Lands(e) && !sure.Contains(e)).ToList();
                        if (fresh.Count == 0) continue;
                        Add(s, SlotReason.Condition, $"{string.Join(", ", fresh)} for {c.Name}");
                        sure.UnionWith(fresh);
                    }
                    var maybe = set().SelectMany(PossibleEnfeeblesOf).ToHashSet();
                    if (sure.Count < need)
                        foreach (var s in Candidates(s => PossibleEnfeeblesOf(s).Any()).ToList())
                        {
                            if (sure.Count + maybe.Count >= need) break;
                            var fresh = PossibleEnfeeblesOf(s).Where(e => !maybe.Contains(e)).ToList();
                            if (fresh.Count == 0) continue;
                            Add(s, SlotReason.Condition, $"{string.Join(", ", fresh)} (may count) for {c.Name}");
                            maybe.UnionWith(fresh);
                        }
                    var where = enemyDataComplete ? "" : " Boss stats aren't in the game data: check the briefing for what lands.";
                    var text = $"{sure.Count} that count: {(sure.Count == 0 ? "none" : string.Join(", ", sure.Order()))}.";
                    if (sure.Count >= need)
                        return new(c, true, text + where, false);
                    if (sure.Count + maybe.Count >= need)
                        return new(c, false, text + $" Reaching {need} also needs {string.Join(", ", maybe.Order())}, which may or may not count (not documented).{where}", false, Uncertain: true);
                    return new(c, false, text + $" {need} needed; this stage's enemies resist the rest.{where}", false);
                }
                case Physical:
                    return new(c, lo.Slots.All(x => x.Spell.Type == "Physical"), "Only damaging physical spells; no Whistle, Off-guard, heals or role actions.", false);
                case AdvancedCasting:
                case BeginnerCasting:
                    return new(c, true, "Only spells of that rank inside the stage; Aetheric Mimicry can be cast before entering.", false);
                case FourFaced:
                case EightFaced:
                {
                    var need = c.Id == FourFaced ? 4 : 8;
                    foreach (var s in playbook.FaceSpells.Where(Usable).OrderByDescending(s => recommended.Contains(s.Name)))
                    {
                        if (set().Count(x => playbook.FaceSpells.Contains(x)) >= need) break;
                        Add(s, SlotReason.Condition, $"face spell for {c.Name}");
                    }
                    var n = set().Count(x => playbook.FaceSpells.Contains(x));
                    return new(c, n >= need, $"{n} face spells in the set; cast {need} different ones.", false);
                }
                case HookedOnHealing:
                {
                    var missing = new List<string>();
                    foreach (var name in new[] { "Pom Cure", "Exuviation", "White Wind" })
                    {
                        var s = playbook.Spell(name);
                        if (s != null && lo.Contains(s)) continue;
                        if (s != null && Usable(s)) Add(s, SlotReason.Condition, c.Name);
                        else missing.Add(name);
                    }
                    return new(c, missing.Count == 0, missing.Count == 0 ? "Cast all three." : $"Missing or not allowed: {string.Join(", ", missing)}.", false);
                }
                case Interruptus:
                {
                    if (!set().Any(s => s.Inflicts.Contains("Interrupt")))
                    {
                        var pick = Candidates(s => s.Inflicts.Contains("Interrupt")).FirstOrDefault();
                        if (pick != null) Add(pick, SlotReason.Condition, c.Name);
                    }
                    var ok = set().Any(s => s.Inflicts.Contains("Interrupt"));
                    return new(c, ok, ok ? "Interrupt a cast at least once." : "You have no usable interrupt.", false);
                }
                case FourWays:
                case TenWays:
                {
                    var max = c.Id == FourWays ? 4 : 10;
                    var core = lo.Slots.Count(x => x.Reason is SlotReason.GuideRun or SlotReason.Core or SlotReason.Need or SlotReason.Condition);
                    lo.PlayNotes.Add($"{c.Name}: cast between 2 and {max} different spells in the whole stage.");
                    return new(c, core <= max, core <= max ? $"Cast only 2-{max} different spells; the set is ordered so the first ones matter most."
                        : $"The plan already uses {core} different spells, more than {max}.", false);
                }
                case CantTouch:
                    lo.PlayNotes.Add("Can't Touch This: take no damage at all, including auto-attacks; bring mitigation and dodge everything.");
                    return new(c, true, "Take no damage.", true);
                case NoBleed:
                    return new(c, true, "No HP restored: healing spells are left out of the set.", false);
                case WalkInPark:
                    lo.PlayNotes.Add("A Walk in the Park: don't use Sprint.");
                    return new(c, true, "Don't Sprint.", true);
                case TooFast:
                    lo.PlayNotes.Add($"Too Fast, Too Furious: clear under {Time(stage.IdealSeconds)}.");
                    return new(c, true, $"Clear under {Time(stage.IdealSeconds)}.", true);
                case SlowAndSteady:
                    lo.PlayNotes.Add($"Slow and Steady: clear under {Time(stage.StandardSeconds)}.");
                    return new(c, true, $"Clear under {Time(stage.StandardSeconds)}.", true);
                default:
                    return new(c, true, c.Description, true);
            }
        }

        // Rules on the whole set, re-checked after condition picks.
        if (ids.Contains(Physical) && lo.RoleActions.Count > 0)
            lo.RoleActions.Clear();

        // --- 4. Fill with the guide's useful spells ---------------------------------------------------------------
        if (pb != null && !ids.Contains(FourWays))
            foreach (var name in pb.Recommended)
            {
                var s = playbook.Spell(name);
                if (s == null || lo.Slots.Count >= SetSize)
                    continue;
                if (Usable(s))
                    Add(s, SlotReason.Useful, "suggested by the guide");
                else if (!learned(s) && Forbidden(s) == null)
                    Want(s);
            }

        if (lo.Slots.Count > SetSize)
        {
            // Optional spells make room first. If that isn't enough the plan is cut, and the conditions are checked again.
            for (var i = lo.Slots.Count - 1; i >= 0 && lo.Slots.Count > SetSize; i--)
                if (lo.Slots[i].Reason == SlotReason.Useful)
                    lo.Slots.RemoveAt(i);
            if (lo.Slots.Count > SetSize)
            {
                lo.Conflicts.Add($"The plan wants {lo.Slots.Count} spells; only {SetSize} fit. The last ones are cut.");
                lo.Slots.RemoveRange(SetSize, lo.Slots.Count - SetSize);
                frozen = true;
                RunChecks();
            }
        }
        return lo;
    }

    private static string Article(string word) => "AEIOUaeiou".Contains(word[0]) ? "an" : "a";

    private static string Time(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    private static string NeedText(string need) => need switch
    {
        "Physical" => "a physical damage spell",
        "Magic" => "a magic damage spell",
        "Heal" => "a heal",
        "Fire" or "Ice" or "Wind" or "Earth" or "Lightning" or "Water" => $"{Article(need)} {need} damage spell",
        _ => $"a spell that inflicts {need}",
    };
}
