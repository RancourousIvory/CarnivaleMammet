using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using CarnivaleMammet;
using Lumina;
using Lumina.Excel;

// Usage: CarnivaleHarness [sqpack dir]
// Prints what Carnivale Mammet reads from the game data and checks the weekly-reset maths.
var sqpack = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
var data = new CarnivaleData(new LuminaSheets(new GameData(sqpack)));
var fails = 0;
void Check(bool ok, string what) { if (!ok) { fails++; Console.WriteLine($"!! FAIL {what}"); } }

Console.WriteLine($"Stages: {data.Stages.Count}");
foreach (var s in data.Stages)
{
    Console.WriteLine($"  {s.Title,-52} cfc {s.ContentFinderCondition,4}  std {s.StandardSeconds,3}s ideal {s.IdealSeconds,3}s  {s.Gil} gil/{s.Seals} seals/{s.Tomes} tomes");
    foreach (var a in s.Acts)
        Console.WriteLine($"      act {a.Number} {(a.IsBoss ? $"boss (type {a.FightType}, ref {a.Ref})" : string.Join(", ", a.Enemies.GroupBy(e => e.Name).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key)))}");
}
Check(data.Stages.Count == 32, "32 stages");
Check(data.Stages.All(s => s.ContentFinderCondition != 0), "every stage has a duty name");
Check(data.StageById[9].Name == "To Kill a Mockingslime", "stage 9 name");
// Vulnerabilities as the in-game briefing / wiki list them.
string Vuln(uint stage, string enemy) => string.Join(",", data.StageById[stage].Acts.SelectMany(x => x.Enemies).First(e => e.Name.StartsWith(enemy, StringComparison.OrdinalIgnoreCase)).Vulnerable);
foreach (var (stage, enemy, want) in new[] {
    (10u, "Crom Dubh", "Slow,Interrupt,Blind"),            // seen in game
    (5u, "Brotherly gil turtle", "Petrify,Instant death"),  // wiki: Petrification, Doom
    (1u, "Arena dullahan", "Slow,Petrify,Paralysis,Blind,Stun,Instant death"), // wiki
    (6u, "Arena catoblepas", "Slow,Bind,Heavy"),            // wiki
    (16u, "Arena cyclops", "Paralysis,Blind,Sleep,Heavy"),  // wiki
})
{
    var got = Vuln(stage, enemy);
    Console.WriteLine($"  vuln stage {stage} {enemy}: {got}");
    Check(got == want, $"stage {stage} {enemy} vulnerable to {want}, got {got}");
}

Console.WriteLine($"\nConditions: {data.Conditions.Count}");
foreach (var c in data.Conditions.Values.OrderBy(c => c.Id))
    Console.WriteLine($"  {c.Id,2} {(c.Visible ? " " : "h")} {c.Score,6} {c.Name,-28} {c.Description}");

Console.WriteLine($"\nSpells: {data.Spells.Count}");
foreach (var g in data.Spells.GroupBy(s => s.Type)) Console.WriteLine($"  type '{g.Key}': {g.Count()}");
foreach (var g in data.Spells.GroupBy(s => s.Aspect)) Console.WriteLine($"  aspect '{g.Key}': {g.Count()}");
foreach (var g in data.Spells.GroupBy(s => s.DamageType)) Console.WriteLine($"  damage '{g.Key}': {g.Count()}");
foreach (var g in data.Spells.GroupBy(s => s.Source.StartsWith("Open") || s.Source.StartsWith("Other") || s.Source.StartsWith("Blue") ? s.Source : "Duty")) Console.WriteLine($"  source {g.Key}: {g.Count()}");
foreach (var s in data.Spells.Take(8)) Console.WriteLine($"  #{s.Number,3} {s.Name,-20} r{s.Rank} {s.Type,-8} {s.Aspect,-9} {s.DamageType,-9} [{string.Join(",", s.Inflicts)}] {s.Source}");
Check(data.Spells.Count >= 124, "at least 124 spells");

Console.WriteLine("\nMastery conditions:");
var masteries = Solver.ElementMasteries(data);
foreach (var (c, el, spells) in masteries)
{
    Console.WriteLine($"  {c.Name}: {string.Join(", ", spells.Select(s => s.Name))}");
    Check(c.Name == $"Mastery of {el}", $"condition {c.Id} is Mastery of {el}");
    Check(spells.Count > 0, $"{c.Name} has spells");
}
Check(masteries.Count == 6, "six Mastery of ... conditions");
Check(data.Conditions[Solver.ElementalMastery].Name == "Elemental Mastery" && data.Conditions[Solver.TotalMastery].Name == "Total Mastery", "Elemental and Total Mastery rows");
foreach (var (type, spells) in Solver.TotalMasteryTypes(data))
{
    Console.WriteLine($"  Total Mastery, {type}: {string.Join(", ", spells.Select(s => s.Name))}");
    Check(spells.Count > 0, $"{type} has spells");
}
// Every aspect or damage type the game lists must be in exactly the lists it names.
foreach (var s in data.Spells)
{
    var want = (s.Aspect is "" or "None" ? "" : s.Aspect).Split('/').Concat(s.DamageType.Split('/')).Where(x => x != "").Order().ToList();
    var got = masteries.Where(m => m.Spells.Contains(s)).Select(m => m.Element).Concat(Solver.TotalMasteryTypes(data).Where(t => t.Spells.Contains(s)).Select(t => t.Type)).Order().ToList();
    Check(want.SequenceEqual(got), $"{s.Name}: listed under [{string.Join(",", got)}], the game says [{string.Join(",", want)}]");
}
Check(data.Spells.All(s => s.Type is "Magic" or "Physical"), "every spell parses a Type");

Console.WriteLine("\nPlaybook:");
var jsonPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "CarnivaleMammet", "Data", "stages.json");
using (var f = File.OpenRead(jsonPath))
{
    var pb = new Playbook(f, data);
    Console.WriteLine($"  {pb.ByStage.Count} stages, {pb.ByStage.Values.Sum(s => s.Acts.Sum(a => a.Steps.Count))} steps, {pb.FaceSpells.Count} face spells, {pb.Tips.Count} tips");
    foreach (var p in pb.Problems) Console.WriteLine($"  !! {p}");
    Check(pb.Problems.Count == 0, "playbook names and stages all match the game data");
    foreach (var s in pb.ByStage.Values.OrderBy(s => s.Stage))
    {
        var unfilled = s.Needs.Where(n => !data.Spells.Any(sp => Playbook.Fills(sp, n))).ToList();
        Console.WriteLine($"  {s.Stage,2} core [{string.Join(", ", s.Core)}] needs [{string.Join(", ", s.Needs.Select(n => $"{n}:{data.Spells.Count(sp => Playbook.Fills(sp, n))}"))}]");
        Check(unfilled.Count == 0, $"stage {s.Stage} needs {string.Join(",", unfilled)} that no spell fills");
    }

    Console.WriteLine("\nSolver (everything learned), every stage x every visible condition:");
    var visible = data.Conditions.Values.Where(c => c.Visible).Select(c => (int)c.Id).ToList();
    var runs = 0;
    foreach (var stage in data.Stages)
    {
        var bad = new List<string>();
        foreach (var cid in visible.Prepend(0))
        {
            var lo = Solver.Solve(data, pb, stage, new[] { cid }, _ => true);
            runs++;
            Check(lo.Slots.Count <= Solver.SetSize, $"stage {stage.Id} cond {cid}: set over 24");
            if (cid is 3 or 4 && lo.Checks.Single().Met) Check(lo.Slots.Count(x => x.Reason != SlotReason.Useful) <= (cid == 4 ? 4 : 10), $"stage {stage.Id} cond {cid}: more spells than the cap");
            Check(lo.Slots.Select(x => x.Spell.AozRow).Distinct().Count() == lo.Slots.Count, $"stage {stage.Id} cond {cid}: duplicate slot");
            if (cid == 0) Check(lo.Viable, $"stage {stage.Id} with no conditions and every spell should be viable: {string.Join(" | ", lo.Conflicts)}");
            if (!lo.Viable) bad.Add(data.Conditions[(uint)cid].Name);
        }
        Console.WriteLine($"  {stage.Id,2} not viable with: {(bad.Count == 0 ? "-" : string.Join(", ", bad))}");
    }
    Console.WriteLine($"  {runs} solves");

    // Pairs of conditions: the spell caps must count what the other condition added, and ticks must match the final set.
    foreach (var stage in data.Stages)
        foreach (var a in visible)
            foreach (var b in visible.Where(b => b > a))
            {
                var lo = Solver.Solve(data, pb, stage, new[] { a, b }, _ => true);
                Check(lo.Slots.Count <= Solver.SetSize, $"stage {stage.Id} conds {a},{b}: set over 24");
                Check(lo.Checks.Select(c => (int)c.Condition.Id).SequenceEqual(new[] { a, b }), $"stage {stage.Id} conds {a},{b}: checks out of order");
                foreach (var c in lo.Checks.Where(c => c.Met && c.Condition.Id is 3 or 4))
                    if (c.Met) Check(lo.Slots.Count(x => x.Reason != SlotReason.Useful) <= (c.Condition.Id == 4 ? 4 : 10), $"stage {stage.Id} conds {a},{b}: more spells than the cap");
            }

    // The widget's comparison with the active set.
    {
        // Any set with both needed spells and extras will do.
        var lo = data.Stages.Select(s => Solver.Solve(data, pb, s, Array.Empty<int>(), _ => true))
            .First(l => l.Slots.Any(x => x.Reason == SlotReason.Useful) && l.Slots.Count(x => x.Reason != SlotReason.Useful) >= 2);
        var must = lo.Slots.Where(x => x.Reason != SlotReason.Useful).Select(x => x.Spell).ToList();
        var useful = lo.Slots.First(x => x.Reason == SlotReason.Useful).Spell;
        var (add, set) = lo.CompareWith(new uint[24]);
        Check(add.SequenceEqual(must) && set.Count == 0, "empty active set: every needed spell is still to add");
        (add, set) = lo.CompareWith(new[] { 0u, must[0].ActionId, useful.ActionId });
        Check(set.SequenceEqual(must.Take(1)) && add.SequenceEqual(must.Skip(1)), "one needed spell set: only that one counts as set");
        (add, set) = lo.CompareWith(lo.Slots.Select(x => x.Spell.ActionId));
        Check(add.Count == 0 && set.SequenceEqual(must), "the whole suggested set active: nothing to add");
        Check(data.Spells.Select(s => s.ActionId).Distinct().Count() == data.Spells.Count, "every spell has its own action id");
    }

    void Show(uint stageId, int[] conds, Func<Spell, bool> learned, string who)
    {
        var lo = Solver.Solve(data, pb, data.StageById[stageId], conds, learned);
        Console.WriteLine($"\n  Stage {stageId} + [{string.Join(", ", conds.Select(c => data.ConditionFor(c)!.Name))}] ({who}): viable={lo.Viable}");
        foreach (var x in lo.Slots) Console.WriteLine($"     {x.Reason,-9} {x.Spell.Name,-20} {x.Why}");
        foreach (var c in lo.Checks) Console.WriteLine($"     {(c.Met ? "ok" : "NO")} {c.Condition.Name}: {c.Note}");
        foreach (var c in lo.Conflicts) Console.WriteLine($"     !! {c}");
        if (lo.RoleActions.Count > 0) Console.WriteLine($"     roles: {string.Join(", ", lo.RoleActions)}");
        if (lo.Missing.Count > 0) Console.WriteLine($"     missing: {string.Join(", ", lo.Missing.Select(m => m.Name))}");
    }
    Show(1, new[] { 13 }, _ => true, "all learned");                      // Mastery of Ice: Ram's Voice is ice, Ultravibration unaspected
    Show(1, new[] { 9 }, _ => true, "all learned");                       // Mastery of Fire: Ram's Voice breaks it
    Show(10, new[] { 17, 19 }, _ => true, "all learned");                 // Enfeeble + Physical
    Show(16, new[] { 20 }, _ => true, "all learned");                     // Advanced spellcasting vs Self-destruct rank 1
    Show(3, new[] { 6, 22 }, s => s.Rank <= 2, "rank 1-2 only learned");  // no heal + four-faced
    Show(8, new[] { 15 }, _ => true, "all learned");                      // Elemental mastery
    Show(10, new[] { 17 }, _ => true, "all learned");                     // Enfeeble on Crom Dubh (Slow, Blind only)
    Show(2, new[] { 18 }, _ => true, "all learned");                      // Enfeeble Tenderer on puddings (vulnerable to all)

    Console.WriteLine("\nGuides:");
    using var gf = File.OpenRead(Path.Combine(Path.GetDirectoryName(jsonPath)!, "guides.json"));
    var guides = new Guides(gf, data, pb);
    Console.WriteLine($"  {guides.Weekly.Count} weekly runs, {guides.Substitutes.Count} substitutions, {guides.StageTips.Count} stages with tips");
    foreach (var p in guides.Problems) Console.WriteLine($"  !! {p}");
    Check(guides.Problems.Count == 0, "guide names all match the game data");
    Check(guides.Weekly.Select(r => r.Stage).Distinct().Count() >= 17, "weekly runs cover the rotation's stages");
    foreach (var r in guides.Weekly.OrderBy(r => r.Stage).ThenBy(r => r.Conditions.Count))
    {
        var lo = Solver.Solve(data, pb, data.StageById[r.Stage], r.Conditions.Select(c => (int)c), _ => true, guides);
        var bad = lo.Conflicts.Concat(lo.Checks.Where(c => !c.Met && !c.Uncertain).Select(c => $"{c.Condition.Name}: {c.Note}")).ToList();
        Console.WriteLine($"  {r.Stage,2} [{string.Join(", ", r.Conditions.Select(c => data.Conditions[c].Name))}] -> {(lo.Viable ? "viable" : lo.Checks.Any(c => c.Uncertain) && bad.Count == 0 ? "uncertain" : "NOT viable: " + string.Join(" | ", bad))}");
        Check(bad.Count == 0, $"guide run stage {r.Stage} [{string.Join(",", r.Conditions)}] should be solvable with every spell");
    }

    void ShowG(uint stageId, int[] conds, Func<Spell, bool> learned, string who)
    {
        var lo = Solver.Solve(data, pb, data.StageById[stageId], conds, learned, guides);
        Console.WriteLine($"\n  Stage {stageId} + [{string.Join(", ", conds.Select(c => data.ConditionFor(c)!.Name))}] with guides ({who}): viable={lo.Viable} run={(lo.Run != null)}");
        foreach (var x in lo.Slots) Console.WriteLine($"     {x.Reason,-9} {x.Spell.Name,-20} {x.Why}");
        foreach (var c in lo.Checks) Console.WriteLine($"     {(c.Met ? "ok" : c.Uncertain ? "??" : "NO")} {c.Condition.Name}: {c.Note}");
        foreach (var c in lo.Conflicts) Console.WriteLine($"     !! {c}");
        foreach (var n in lo.GuideNotes) Console.WriteLine($"     guide: {n}");
    }
    ShowG(4, new[] { 14 }, _ => true, "all learned");                     // Mastery of Lightning: Level 5 Petrify vibe check
    ShowG(10, new[] { 4 }, _ => true, "all learned");                     // 4 Ways to Die: exactly four spells
    ShowG(1, new[] { 9 }, _ => true, "all learned");                      // no run; Ram's Voice -> Level 5 Petrify substitution
    ShowG(7, new[] { 1, 5, 12 }, s => s.Name != "Sonic Boom", "no Sonic Boom");
    ShowG(16, new[] { 3 }, _ => true, "all learned");                    // this week: 10 Ways to Die (guide run has no spells)
    ShowG(16, Array.Empty<int>(), _ => true, "all learned");
}

Console.WriteLine("\nWeekly reset:");
var cases = new (string now, string start)[]
{
    ("2026-11-30T12:00:00", "2026-11-24T08:00:00"), // Monday
    ("2026-12-01T07:59:59", "2026-11-24T08:00:00"), // Tuesday before reset
    ("2026-12-01T08:00:00", "2026-12-01T08:00:00"), // Tuesday at reset
    ("2026-12-01T23:00:00", "2026-12-01T08:00:00"),
    ("2026-12-06T00:00:00", "2026-12-01T08:00:00"), // Sunday
};
foreach (var (now, start) in cases)
{
    var got = Weekly.WeekStart(DateTime.SpecifyKind(DateTime.Parse(now), DateTimeKind.Utc));
    Console.WriteLine($"  {now} -> {got:yyyy-MM-dd HH:mm} {got.DayOfWeek}");
    Check(got == DateTime.Parse(start), $"WeekStart({now})");
}

Console.WriteLine("\nLeftover targets after the reset:");
{
    var week = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    WeeklyTargets Targets(DateTime start, params uint[] stages) => new()
        { WeekStartUtc = start, Targets = stages.Select((s, i) => new WeeklyTarget { Tier = (Tier)i, StageId = s, Requirements = new[] { i, 0, 0 } }).ToList() };
    var read = Targets(week, 1, 2, 3);
    Check(Weekly.IsLeftover(read, new[] { null, Targets(week.AddDays(-7), 1, 2, 3) }), "last week's targets are a leftover");
    Check(Weekly.IsLeftover(read, new[] { Targets(week.AddDays(-14), 1, 2, 3) }), "targets from two weeks ago are a leftover");
    Check(!Weekly.IsLeftover(read, new[] { Targets(week, 1, 2, 3) }), "this week's own targets are not a leftover");
    Check(!Weekly.IsLeftover(read, new[] { Targets(week.AddDays(-7), 1, 2, 4) }), "different targets are not a leftover");
    Check(!Weekly.IsLeftover(read, new[] { Targets(week.AddDays(-140), 1, 2, 3) }), "the same targets a full rotation ago are not a leftover");

    var t = new WeeklyTarget { ClearedUtc = week };
    Check(t.ClearedUnconfirmed && !t.ClearDidNotCount, "a clear starts unconfirmed");
    t.CheckedUtc = week.AddMinutes(5);
    Check(!t.ClearedUnconfirmed && t.ClearDidNotCount, "a briefing after the clear that says not done means it didn't count");
    t.ClearedUtc = week.AddMinutes(10);
    Check(t.ClearedUnconfirmed && !t.ClearDidNotCount, "a newer clear is unconfirmed again");
}

Console.WriteLine(fails == 0 ? "\nAll checks passed." : $"\n{fails} check(s) failed.");
return fails == 0 ? 0 : 1;

sealed class LuminaSheets(GameData gd) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => gd.GetExcelSheet<T>()!;
    public SubrowExcelSheet<T> Subrows<T>() where T : struct, IExcelSubrow<T> => gd.GetSubrowExcelSheet<T>()!;
}
