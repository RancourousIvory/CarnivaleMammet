using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Windowing;

namespace CarnivaleMammet;

/// <summary>Small borderless widget: this week's three targets, their conditions, and what's done.</summary>
public sealed class Widget : Window
{
    public static readonly Vector4 Green = new(0.45f, 0.85f, 0.45f, 1f);
    public static readonly Vector4 Amber = new(1f, 0.75f, 0.3f, 1f);
    public static readonly Vector4 Red = new(1f, 0.45f, 0.4f, 1f);
    public static readonly Vector4 Grey = new(0.65f, 0.65f, 0.65f, 1f);
    public static readonly Vector4 Gold = new(0.95f, 0.8f, 0.45f, 1f);
    public static readonly Vector4 Blue = new(0.5f, 0.75f, 1f, 1f);

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoDocking;

    private readonly Plugin plugin;
    private readonly MainWindow mainWindow;

    public Widget(Plugin plugin, MainWindow mainWindow) : base("Carnivale Mammet###CarnivaleMammetWidget", BaseFlags)
    {
        this.plugin = plugin;
        this.mainWindow = mainWindow;
        IsOpen = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        Position = new Vector2(80, 520);
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public override bool DrawConditions()
    {
        var c = plugin.Config;
        var s = plugin.State;
        if (!Plugin.ClientState.IsLoggedIn || !s.Valid || !c.ShowWidget)
            return false;
        if (c.WidgetOnlyAsBlueMage && !s.IsBlueMage && !s.InArena)
            return false;
        var cond = Plugin.Condition;
        if (c.HideInCombat && cond[ConditionFlag.InCombat])
            return false;
        if (c.HideInCutscene && (cond[ConditionFlag.OccupiedInCutSceneEvent] || cond[ConditionFlag.WatchingCutscene] || cond[ConditionFlag.WatchingCutscene78]))
            return false;
        return true;
    }

    public override void PreDraw()
    {
        Flags = BaseFlags;
        if (plugin.Config.WidgetLocked)
            Flags |= ImGuiWindowFlags.NoMove;
        BgAlpha = plugin.Config.WidgetOpacity;
    }

    public override void Draw()
    {
        var now = DateTime.UtcNow;
        var weekly = plugin.State.Weekly(now);

        ImGui.TextColored(Gold, "Carnivale weekly");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Click: open Carnivale Mammet");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                mainWindow.IsOpen = true;
        }
        ImGui.SameLine();
        ImGui.TextColored(Grey, $"{(weekly != null ? $"{weekly.DoneCount}/3 · " : "")}resets in {Weekly.Until(now)}");

        ImGui.Separator();
        if (weekly == null)
        {
            ImGui.TextColored(Amber, "Targets not loaded yet.");
            ImGui.TextColored(Grey, "Open the Masked Carnivale briefing once\n(Ul'dah - Steps of Thal).");
            return;
        }

        foreach (var t in weekly.Targets)
        {
            if (plugin.Config.WidgetHideDone && t.Done)
                continue;
            var stage = plugin.Data.StageById.GetValueOrDefault(t.StageId);
            ImGui.TextColored(t.Done ? Green : t.ClearedUnconfirmed ? Amber : new Vector4(1, 1, 1, 1), $"{(t.Done ? "✓" : t.ClearedUnconfirmed ? "◐" : "○")} {t.Tier,-8}");
            if (t.ClearedUnconfirmed && ImGui.IsItemHovered())
                ImGui.SetTooltip("You cleared this stage this week. The game only counts it if every condition was met:\nopen the Masked Carnivale briefing to confirm.");
            ImGui.SameLine();
            ImGui.TextColored(t.Done ? Grey : Blue, stage?.Title ?? $"Stage {t.StageId}");
            if (ImGui.IsItemHovered() && stage != null)
                ImGui.SetTooltip(TargetView.StageTooltip(stage));
            var conds = t.Requirements.Select(r => plugin.Data.ConditionFor(r)).Where(c => c != null).ToList();
            var lo = stage == null || t.Done ? null : plugin.LoadoutFor(stage, t.Requirements);
            ImGui.Indent();
            if (lo != null)
            {
                var must = lo.Slots.Where(x => x.Reason != SlotReason.Useful).Select(x => x.Spell.Name).ToList();
                if (must.Count > 0)
                    TargetView.SpellRow(plugin, "Bring", must, true, wrap: false);
                if (lo.Conflicts.Count > 0)
                {
                    ImGui.TextColored(Red, $"✗ {lo.Conflicts[0]}");
                    if (lo.Conflicts.Count > 1 && ImGui.IsItemHovered())
                        ImGui.SetTooltip(string.Join("\n", lo.Conflicts));
                }
            }
            foreach (var c in conds)
            {
                var check = lo?.Checks.FirstOrDefault(k => k.Condition.Id == c!.Id);
                var (mark, col) = t.Done ? ("", Grey) : check == null ? ("", Amber) : check.Met ? ("✓ ", Green) : check.Uncertain ? ("? ", Amber) : ("✗ ", Red);
                ImGui.TextColored(col, mark + c!.Name);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(check?.Note is { Length: > 0 } n ? $"{c.Description}\n{n}" : c.Description);
            }
            ImGui.Unindent();
        }
    }
}
