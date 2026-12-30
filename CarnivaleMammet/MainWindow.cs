using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using RancourousIvory.Theme;

namespace CarnivaleMammet;

/// <summary>/carnivale window: this week's targets, every stage, the spellbook, settings and raw checks.</summary>
public sealed class MainWindow : ThemedWindow
{
    private readonly Plugin plugin;
    private readonly IReadOnlyList<(Condition Condition, string Element, IReadOnlyList<Spell> Spells)> masteries;
    private readonly IReadOnlyList<(string Type, IReadOnlyList<Spell> Spells)> masteryTypes;
    private bool openSettings;
    private int stagePick = 1;
    private readonly List<int> conditionPick = new();

    public MainWindow(Plugin plugin) : base("Carnivale Mammet###CarnivaleMammetMain")
    {
        this.plugin = plugin;
        masteries = Solver.ElementMasteries(plugin.Data);
        masteryTypes = Solver.TotalMasteryTypes(plugin.Data);
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(480, 320), MaximumSize = new Vector2(1600, 1400) };
        Size = new Vector2(720, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>Opening the window refreshes everything, so it never shows stale data.</summary>
    public override void OnOpen() => plugin.Request(ReadParts.All, "window opened");

    public void OpenSettings()
    {
        IsOpen = true;
        openSettings = true;
    }

    public override void Draw()
    {
        if (!plugin.State.Valid)
        {
            ImGui.TextColored(Widget.Grey, "Log in to a character to see the Masked Carnivale.");
            return;
        }
        if (!Plugin.EnglishClient)
            ImGui.TextColored(Widget.Amber, "Only English game clients are supported for now: the plans and spell sets won't work on this one.");
        if (!ImGui.BeginTabBar("tabs"))
            return;
        Tab("This week", DrawWeek);
        Tab("Stages", DrawStages);
        Tab("Spellbook", DrawSpellbook);
        Tab("Mastery", DrawMastery);
        var flags = openSettings ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        openSettings = false;
        if (ImGui.BeginTabItem("Settings", flags))
        {
            DrawSettings();
            ImGui.EndTabItem();
        }
        Tab("Checks", DrawChecks);
        ImGui.EndTabBar();
    }

    private static void Tab(string name, Action draw)
    {
        if (!ImGui.BeginTabItem(name))
            return;
        if (ImGui.BeginChild($"##{name}", Vector2.Zero))
            draw();
        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    private void DrawWeek()
    {
        var now = DateTime.UtcNow;
        var weekly = plugin.State.Weekly(now);
        ImGui.TextColored(Widget.Grey, $"Resets Tuesday 08:00 UTC, in {Weekly.Until(now)}.");
        if (weekly == null)
        {
            ImGui.TextColored(Widget.Amber, "This week's targets aren't loaded yet.");
            ImGui.TextWrapped("Talk to the Masked Carnivale counter in Ul'dah - Steps of Thal and open the stage briefing once. " +
                              "Carnivale Mammet remembers the targets until the next reset, so you only need to do this once a week.");
            return;
        }
        var live = plugin.State.LiveWeekly == weekly;
        ImGui.TextColored(Widget.Grey, live ? $"Read from the game {weekly.ReadUtc.ToLocalTime():t}." : $"Remembered from {weekly.ReadUtc.ToLocalTime():ddd t}.");
        foreach (var t in weekly.Targets)
        {
            ImGui.Separator();
            ImGui.PushID((int)t.Tier);
            TargetView.DrawTarget(plugin, t);
            ImGui.PopID();
        }
        DrawTips();
    }

    private void DrawTips()
    {
        ImGui.Separator();
        if (!ImGui.CollapsingHeader("General tips"))
            return;
        foreach (var tip in plugin.Playbook.Tips)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextWrapped(tip);
        }
        TargetView.Link("Source: Console Games Wiki, The Masked Carnivale", plugin.Playbook.TipsSource);
        ImGui.Spacing();
        ImGui.TextColored(Widget.Blue, "Blue Academy's basics");
        foreach (var line in plugin.Guides.Basics)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextWrapped(line);
        }
        TargetView.Link("Source: Blue Academy, Basics & Spell Recommendations", plugin.Guides.BasicsSource);
    }

    private void DrawStages()
    {
        var stages = plugin.Data.Stages;
        var current = plugin.Data.StageById.GetValueOrDefault((uint)stagePick) ?? stages[0];
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Stage", current.Title))
        {
            foreach (var s in stages)
            {
                var label = s.Title + (plugin.State.UnlockedStages.Contains(s.Id) ? "" : "  (locked)");
                if (ImGui.Selectable(label, s.Id == current.Id))
                    stagePick = (int)s.Id;
            }
            ImGui.EndCombo();
        }
        ImGui.SetNextItemWidth(420);
        var condLabel = conditionPick.Count == 0 ? "no conditions" : string.Join(", ", conditionPick.Select(c => plugin.Data.ConditionFor(c)?.Name));
        if (ImGui.BeginCombo("Try conditions", condLabel))
        {
            foreach (var c in plugin.Data.Conditions.Values.Where(c => c.Visible).OrderBy(c => c.Id))
            {
                var on = conditionPick.Contains((int)c.Id);
                if (ImGui.Checkbox(c.Name, ref on))
                {
                    if (on) conditionPick.Add((int)c.Id);
                    else conditionPick.Remove((int)c.Id);
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(c.Description);
            }
            ImGui.EndCombo();
        }
        ImGui.Separator();
        TargetView.DrawStage(plugin, current, conditionPick);
        DrawTips();
    }

    private void DrawSpellbook()
    {
        var st = plugin.State;
        var spells = plugin.Data.Spells;
        ImGui.TextColored(Widget.Grey, $"Learned {spells.Count(s => st.Learned.Contains(s.AozRow))} of {spells.Count}. Active set: {st.ActiveSet.Count(a => a != 0)} of 24 slots.");
        if (ImGui.Checkbox("Missing only", ref plugin.Config.MissingSpellsOnly))
            plugin.Config.Save();
        SpellTable("spells", spells.Where(s => !plugin.Config.MissingSpellsOnly || !st.Learned.Contains(s.AozRow)), ImGuiTableFlags.ScrollY);
    }

    /// <summary>Which spells count for each "Mastery of ..." condition, then the damage types Total Mastery adds.</summary>
    private void DrawMastery()
    {
        var data = plugin.Data;
        ImGui.TextWrapped("For a Mastery condition, cast at least one spell from its list and none from the other elements' lists. Spells on none of the six element lists are always fine.");
        foreach (var id in new[] { Solver.ElementalMastery, Solver.TotalMastery })
            if (data.Conditions.TryGetValue(id, out var c))
            {
                ImGui.TextColored(Widget.Blue, c.Name);
                ImGui.SameLine();
                ImGui.TextWrapped(c.Description);
            }
        ImGui.Spacing();
        foreach (var (c, _, spells) in masteries)
            MasterySection(c.Name, c.Description, spells);
        var total = data.Conditions.GetValueOrDefault(Solver.TotalMastery);
        foreach (var (type, spells) in masteryTypes)
            MasterySection($"{type} ({total?.Name ?? "Total Mastery"})", total?.Description ?? "", spells);
    }

    private void MasterySection(string title, string description, IReadOnlyList<Spell> spells)
    {
        var learned = spells.Count(s => plugin.State.Learned.Contains(s.AozRow));
        var open = ImGui.CollapsingHeader($"{title}: {learned} of {spells.Count} learned###{title}", ImGuiTreeNodeFlags.DefaultOpen);
        if (description != "" && ImGui.IsItemHovered())
            ImGui.SetTooltip(description);
        if (open)
            SpellTable("mastery", spells); // one id for every section, so their columns line up
    }

    private void SpellTable(string id, IEnumerable<Spell> spells, ImGuiTableFlags extra = ImGuiTableFlags.None)
    {
        var st = plugin.State;
        var active = st.ActiveSet.Where(a => a != 0).ToHashSet();
        if (!ImGui.BeginTable(id, 8, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | extra))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 30);
        ImGui.TableSetupColumn("Spell");
        ImGui.TableSetupColumn("Rank", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Type");
        ImGui.TableSetupColumn("Aspect / damage");
        ImGui.TableSetupColumn("Inflicts");
        ImGui.TableSetupColumn("Learned at");
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, 45);
        ImGui.TableHeadersRow();
        foreach (var s in spells)
        {
            var have = st.Learned.Contains(s.AozRow);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(s.Number.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(s.Name);
            if (ImGui.IsItemHovered() && s.Description != "")
            {
                ImGui.BeginTooltip();
                ImGui.PushTextWrapPos(400);
                ImGui.TextUnformatted(s.Description);
                ImGui.PopTextWrapPos();
                ImGui.EndTooltip();
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(new string('★', Math.Clamp(s.Rank, 0, 5)));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(s.Type);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(s.Type == "Physical" ? s.DamageType : s.Aspect);
            ImGui.TableNextColumn();
            ImGui.TextWrapped(string.Join(", ", s.Inflicts));
            ImGui.TableNextColumn();
            ImGui.TextWrapped(s.Source);
            ImGui.TableNextColumn();
            if (have)
                ImGui.TextColored(Widget.Green, active.Contains(s.ActionId) ? "✓ set" : "✓");
            else
                ImGui.TextColored(Widget.Red, "—");
        }
        ImGui.EndTable();
    }

    private void DrawSettings()
    {
        var c = plugin.Config;
        var changed = false;
        changed |= ImGui.Checkbox("Show the widget", ref c.ShowWidget);
        changed |= ImGui.Checkbox("Only while on Blue Mage or in the Carnivale", ref c.WidgetOnlyAsBlueMage);
        changed |= ImGui.Checkbox("Hide targets already done", ref c.WidgetHideDone);
        changed |= ImGui.Checkbox("Lock widget position", ref c.WidgetLocked);
        changed |= ImGui.Checkbox("Hide in combat", ref c.HideInCombat);
        changed |= ImGui.Checkbox("Hide in cutscenes", ref c.HideInCutscene);
        var opacity = c.WidgetOpacity;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderFloat("Widget background", ref opacity, 0f, 1f))
        {
            c.WidgetOpacity = opacity;
            changed = true;
        }
        changed |= ImGui.Checkbox("Show 'Carnivale n/3' in the server info bar", ref c.ShowServerInfoBar);
        if (changed)
            c.Save();
    }

    private void DrawChecks()
    {
        var st = plugin.State;
        var r = st.Raw;
        ImGui.TextWrapped("Raw reads, for troubleshooting. Compare with the Carnivale briefing window.");
        ImGui.Separator();
        ImGui.TextUnformatted($"Reads: {plugin.ReadCount}, last: {plugin.LastReadReason}");
        ImGui.TextUnformatted($"Weekly agent reads: {st.WeeklyReads}, of which empty (no stage ids): {st.WeeklyEmptyReads}, left over from an earlier week: {st.WeeklyLeftoverReads}");
        ImGui.TextUnformatted($"Territory {st.Territory} (arena = {CarnivaleData.ArenaTerritory}), job {st.ClassJobId}");
        ImGui.Separator();
        ImGui.TextColored(Widget.Blue, "AgentAozContentBriefing");
        ImGui.TextUnformatted($"WeeklyAozContentIds: {string.Join(", ", r.Ids)}");
        ImGui.TextUnformatted($"WeeklyCompletion: 0x{r.Completion:X2} (Novice 2, Moderate 4, Advanced 8)");
        ImGui.TextUnformatted($"IsWeeklyChallengeComplete: {(r.FunctionAvailable switch { true => string.Join(", ", r.FunctionDone), false => "not found in this game version", null => "not read yet" })}");
        for (var i = 0; i < 3; i++)
        {
            var names = r.Requirements[i].Where(b => b != 0).Select(b => plugin.Data.ConditionFor(b)?.Name ?? "?");
            ImGui.TextUnformatted($"{(Tier)i} requirements: [{string.Join(", ", r.Requirements[i])}] → {string.Join("; ", names)}");
            ImGui.TextUnformatted($"   title: \"{r.Titles[i]}\"   reward: {(r.HasContentData ? string.Join("/", r.Rewards[i]) : "no content data")}");
        }
        ImGui.TextUnformatted($"Unk bytes: [{string.Join(", ", r.UnkBytes)}]");
        ImGui.Separator();
        var mem = st.Memory.Weekly;
        ImGui.TextUnformatted(mem == null ? "Remembered: nothing" : $"Remembered: week of {mem.WeekStartUtc:yyyy-MM-dd}, read {mem.ReadUtc:u}, stages {string.Join(", ", mem.Targets.Select(t => t.StageId))}, done {mem.DoneCount}");
        ImGui.TextUnformatted($"Week start now: {Weekly.WeekStart(DateTime.UtcNow):u}");
        ImGui.TextUnformatted($"Last stage result: {st.LastResult}");
        ImGui.Separator();
        ImGui.TextUnformatted($"Learned spells: {st.Learned.Count} / {plugin.Data.Spells.Count}");
        ImGui.TextWrapped($"Active set: {string.Join(", ", st.ActiveSet.Select(a => a == 0 ? "-" : plugin.Data.SpellByAction.TryGetValue(a, out var s) ? s.Name : a.ToString()))}");
        ImGui.TextUnformatted($"Unlocked stages: {st.UnlockedStages.Count} / {plugin.Data.Stages.Count}");
        ImGui.TextUnformatted($"Playbook: {plugin.Playbook.ByStage.Count} stages, {plugin.Playbook.Problems.Count} problems; guides: {plugin.Guides.Weekly.Count} weekly runs, {plugin.Guides.Problems.Count} problems");
        foreach (var p in plugin.Guides.Problems)
            ImGui.TextColored(Widget.Red, p);
        foreach (var p in plugin.Playbook.Problems)
            ImGui.TextColored(Widget.Red, p);
        ImGui.Separator();
        ImGui.TextWrapped("Confirmed in game 2026-11-30: stage ids at login, requirement bytes = AOZScore rows, 20 = weak / 21 = resists, completion ticks, " +
                          "and a target only counts when its conditions are met in the clear.");
    }
}
