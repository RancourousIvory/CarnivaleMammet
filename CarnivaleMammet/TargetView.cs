using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using RancourousIvory.Theme;

namespace CarnivaleMammet;

/// <summary>Draws one stage (and, for a weekly target, its conditions): times, rewards, the guide's plan, acts and enemies.</summary>
public static class TargetView
{
    public static string Time(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    public static string StageTooltip(Stage s) =>
        $"{s.Title}\nIdeal {Time(s.IdealSeconds)} · standard {Time(s.StandardSeconds)}\n" +
        string.Join("\n", s.Acts.Select(a => $"Act {a.Number}: {ActSummary(a)}"));

    public static string ActSummary(Act a) => a.IsBoss
        ? "boss fight"
        : string.Join(", ", a.Enemies.GroupBy(e => e.Name).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));

    public static void DrawTarget(Plugin plugin, WeeklyTarget t)
    {
        var stage = plugin.Data.StageById.GetValueOrDefault(t.StageId);
        ImGui.TextColored(Widget.Gold, $"{t.Tier}: {stage?.Title ?? $"Stage {t.StageId}"}");
        ImGui.SameLine();
        if (t.Done)
            ImGui.TextColored(Widget.Green, "✓ done this week");
        else if (t.ClearDidNotCount)
            ImGui.TextColored(Widget.Red, $"✗ cleared {t.ClearedUtc!.Value.ToLocalTime():ddd t}, but it didn't count: a condition was missed");
        else if (t.ClearedUnconfirmed)
            ImGui.TextColored(Widget.Amber, $"◐ cleared {t.ClearedUtc!.Value.ToLocalTime():ddd t}: open the Carnivale briefing to confirm it counted");
        else
            ImGui.TextColored(Widget.Amber, "not done");
        if (t.Gil + t.Seals + t.Tomes > 0)
            ImGui.TextColored(Widget.Grey, $"Weekly reward: {t.Gil:N0} gil · {t.Seals:N0} Allied Seals · {t.Tomes:N0} tomestones");
        if (t.Title != "" && stage != null && !t.Title.Contains(stage.Name, StringComparison.OrdinalIgnoreCase))
            ImGui.TextColored(Widget.Grey, $"Game's label: {t.Title}");

        if (stage != null)
        {
            ImGui.Spacing();
            DrawStage(plugin, stage, t.Requirements);
        }
    }

    public static void DrawStage(Plugin plugin, Stage s, IReadOnlyList<int> conditions)
    {
        var unlocked = plugin.State.UnlockedStages.Contains(s.Id);
        ImGui.TextColored(Widget.Grey,
            $"Ideal {Time(s.IdealSeconds)} · standard {Time(s.StandardSeconds)} · first clear {s.Gil:N0} gil / {s.Seals} seals / {s.Tomes} tomes · {(unlocked ? "unlocked" : "not unlocked yet")}");
        var pb = plugin.Playbook.For(s.Id);
        DrawLoadout(plugin, s, conditions);

        foreach (var a in s.Acts)
        {
            ImGui.Spacing();
            var pa = pb?.ActFor(a.Number);
            ImGui.TextColored(Widget.Blue, $"Act {a.Number}");
            ImGui.SameLine();
            ImGui.TextColored(Widget.Grey, pa != null && pa.Foes != "" ? pa.Foes : a.IsBoss ? "boss fight" : ActSummary(a));
            if (pa != null)
                foreach (var step in pa.Steps)
                    Bullet(step);
            if (!a.IsBoss)
                DrawEnemies(a, $"act{s.Id}_{a.Number}");
        }

        if (pb == null)
            return;
        if (pb.Dangers.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Widget.Red, "Watch out");
            foreach (var d in pb.Dangers)
                Bullet(d);
        }
        if (pb.Alternatives.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Widget.Blue, "Alternatives");
            foreach (var d in pb.Alternatives)
                Bullet(d);
        }
        if (plugin.Guides.StageTips.TryGetValue(s.Id, out var tips) && tips.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Widget.Gold, "Blue Academy's stage guide");
            foreach (var t in tips)
                Bullet(t);
            Link("Source: Blue Academy", string.Format(Guides.StageGuideUrl, s.Id));
        }
        foreach (var src in pb.Sources)
            Link("Source: Console Games Wiki", src);
    }

    /// <summary>
    /// The conditions (each ticked against the suggested set), the suggested set itself grouped by why each spell is in it,
    /// what stops the plan working, spells to learn, and how to play for conditions that aren't about the set.
    /// </summary>
    private static void DrawLoadout(Plugin plugin, Stage s, IReadOnlyList<int> conditions)
    {
        var lo = plugin.LoadoutFor(s, conditions);
        ImGui.Spacing();

        ImGui.TextColored(Widget.Blue, "Conditions");
        ImGui.SameLine();
        ImGui.TextColored(Widget.Grey, "(all must be met in the same clear for the weekly to count)");
        if (lo.Checks.Count == 0)
            ImGui.TextColored(Widget.Grey, "None: just clear the stage.");
        foreach (var c in lo.Checks)
        {
            var (mark, col) = c.Met ? ("✓", Widget.Green) : c.Uncertain ? ("?", Widget.Amber) : ("✗", Widget.Red);
            ImGui.TextColored(col, $"{mark} {c.Condition.Name}");
            if (ImGui.IsItemHovered() && c.Condition.Description != "")
                ImGui.SetTooltip(c.Condition.Description);
            ImGui.SameLine();
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Widget.Grey, c.Note);
            ImGui.PopTextWrapPos();
            if (c.Condition.Id is 22 or 29) // Four-faced / Eight-faced
            {
                ImGui.Indent();
                SpellRow(plugin, "Face spells", plugin.Playbook.FaceSpells.Select(f => f.Name), false);
                ImGui.Unindent();
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(Widget.Gold, $"Suggested set ({lo.Slots.Count}/{Solver.SetSize})");
        ImGui.SameLine();
        if (lo.Viable)
            ImGui.TextColored(Widget.Green, lo.Checks.Count > 0 ? "meets every condition" : "covers the guide's plan");
        else if (lo.Conflicts.Count == 0 && lo.Checks.Any(c => c.Uncertain) && lo.Checks.All(c => c.Met || c.Uncertain))
            ImGui.TextColored(Widget.Amber, "may meet every condition (see ?)");
        else
            ImGui.TextColored(Widget.Red, "can't meet everything with your spells");

        foreach (var (reason, label) in new[] { (SlotReason.GuideRun, "Guide run"), (SlotReason.Core, "Plan"), (SlotReason.Need, "Stage"), (SlotReason.Condition, "Conditions"), (SlotReason.Useful, "Useful") })
        {
            var slots = lo.Slots.Where(x => x.Reason == reason).ToList();
            if (slots.Count == 0)
                continue;
            ImGui.TextColored(Widget.Blue, label);
            var first = true;
            foreach (var x in slots)
            {
                var text = x.Spell.Name + (x == slots[^1] ? "" : ",");
                SameLineIfFits(text, first);
                ImGui.TextColored(reason == SlotReason.Useful ? MammetTheme.Soft : Widget.Green, text);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"#{x.Spell.Number} {x.Spell.Name} · rank {x.Spell.Rank} · {x.Spell.Type} {(x.Spell.Type == "Physical" ? x.Spell.DamageType : x.Spell.Aspect)}\nWhy: {x.Why}");
                first = false;
            }
        }
        if (lo.RoleActions.Count > 0)
        {
            ImGui.TextColored(Widget.Blue, "Role actions");
            ImGui.SameLine();
            ImGui.TextUnformatted(string.Join(", ", lo.RoleActions));
        }
        foreach (var c in lo.Conflicts)
        {
            ImGui.TextColored(Widget.Red, "✗");
            ImGui.SameLine();
            ImGui.TextWrapped(c);
        }
        if (lo.Missing.Count > 0)
        {
            ImGui.TextColored(Widget.Amber, "Learn");
            foreach (var m in lo.Missing)
                Bullet($"{m.Name} (#{m.Number}): {m.Source}");
        }
        if (lo.Run != null)
        {
            ImGui.Spacing();
            ImGui.TextColored(Widget.Gold, "Guides say");
            ImGui.SameLine();
            ImGui.TextColored(Widget.Grey, "Blue Academy cleared this exact target:");
            foreach (var n in lo.Run.Notes)
                Bullet(n);
            foreach (var src in lo.Run.Sources)
                Link($"Video: {src}", src);
        }
        foreach (var n in lo.GuideNotes)
        {
            ImGui.TextColored(Widget.Blue, "↺");
            ImGui.SameLine();
            ImGui.TextWrapped(n);
        }
        foreach (var n in lo.PlayNotes)
        {
            ImGui.TextColored(Widget.Amber, "!");
            ImGui.SameLine();
            ImGui.TextWrapped(n);
        }
    }

    /// <summary>A labelled run of spells. inActiveSet says how they compare with the active set (null: not compared).</summary>
    public static void SpellRow(Plugin plugin, string label, IEnumerable<string> names, bool strong, float wrapAt = 0, bool? inActiveSet = null)
    {
        var list = names.ToList();
        ImGui.TextColored(Widget.Blue, label);
        for (var i = 0; i < list.Count; i++)
        {
            var n = list[i];
            var spell = plugin.Playbook.Spell(n);
            var have = spell != null && plugin.State.Learned.Contains(spell.AozRow);
            var text = (spell?.Name ?? n) + (i == list.Count - 1 ? "" : ",");
            SameLineIfFits(text, i == 0, wrapAt);
            var col = !have ? Widget.Red : inActiveSet == false ? Widget.Amber : strong ? Widget.Green : MammetTheme.Soft;
            ImGui.TextColored(col, text);
            if (spell != null && ImGui.IsItemHovered())
                ImGui.SetTooltip($"#{spell.Number} {spell.Name} · rank {spell.Rank} · {spell.Type} {(spell.Type == "Physical" ? spell.DamageType : spell.Aspect)}\n" +
                                 (have ? "Learned" : $"Not learned. Learn at: {spell.Source}") +
                                 (inActiveSet switch { true => "\nIn your active set", false => "\nNot in your active set", null => "" }));
        }
    }

    /// <summary>
    /// Keeps a run of items on one line, wrapping when the next one doesn't fit. Auto-sized windows have no edge of their
    /// own to wrap at, so they pass one.
    /// </summary>
    private static void SameLineIfFits(string text, bool afterLabel, float wrapAt = 0)
    {
        var w = ImGui.CalcTextSize(text).X;
        var x = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetStyle().ItemSpacing.X;
        if (afterLabel || x + w < (wrapAt > 0 ? wrapAt : ImGui.GetWindowContentRegionMax().X))
            ImGui.SameLine();
    }

    private static void Bullet(string text)
    {
        ImGui.Bullet();
        ImGui.SameLine();
        ImGui.TextWrapped(text);
    }

    public static void Link(string label, string url)
    {
        ImGui.TextColored(Widget.Grey, label);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(url);
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                Dalamud.Utility.Util.OpenLink(url);
        }
    }

    private static void DrawEnemies(Act a, string id)
    {
        var distinct = a.Enemies.GroupBy(e => e.BriefingId).Select(g => (e: g.First(), n: g.Count())).ToList();
        if (distinct.Count == 0 || !ImGui.BeginTable(id, 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Enemy");
        ImGui.TableSetupColumn("Weak to");
        ImGui.TableSetupColumn("Resists");
        ImGui.TableSetupColumn("Vulnerable to");
        ImGui.TableHeadersRow();
        foreach (var (e, n) in distinct)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(n > 1 ? $"{e.Name} ×{n}" : e.Name);
            ImGui.TableNextColumn();
            ImGui.TextColored(Widget.Green, string.Join(", ", e.WeakTo));
            ImGui.TableNextColumn();
            ImGui.TextColored(Widget.Red, string.Join(", ", e.Resists.Concat(e.OtherCodes)));
            ImGui.TableNextColumn();
            ImGui.TextWrapped(string.Join(", ", e.Vulnerable));
        }
        ImGui.EndTable();
    }
}
