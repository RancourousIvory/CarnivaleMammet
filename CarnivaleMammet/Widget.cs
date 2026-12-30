using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using RancourousIvory.Theme;

namespace CarnivaleMammet;

/// <summary>Small borderless widget: this week's three targets, their conditions, and what's done.</summary>
public sealed class Widget : ThemedWindow
{
    public static readonly Vector4 Green = MammetTheme.Good;
    public static readonly Vector4 Amber = MammetTheme.Warn;
    public static readonly Vector4 Red = MammetTheme.Bad;
    public static readonly Vector4 Grey = MammetTheme.Muted;
    public static readonly Vector4 Gold = MammetTheme.Accent;
    public static readonly Vector4 Blue = MammetTheme.Info;

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoDocking;

    /// <summary>The widget sizes itself to its text, so long lines wrap here.</summary>
    private const float WrapWidth = 420;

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
        base.PreDraw();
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

        var wrapAt = WrapWidth * ImGuiHelpers.GlobalScale;
        foreach (var t in weekly.Targets)
        {
            if (plugin.Config.WidgetHideDone && t.Done)
                continue;
            var stage = plugin.Data.StageById.GetValueOrDefault(t.StageId);
            ImGui.TextColored(t.Done ? Green : t.ClearDidNotCount ? Red : t.ClearedUnconfirmed ? Amber : MammetTheme.Text,
                $"{(t.Done ? "✓" : t.ClearDidNotCount ? "✗" : t.ClearedUnconfirmed ? "◐" : "○")} {t.Tier}");
            if (t.ClearDidNotCount && ImGui.IsItemHovered())
                ImGui.SetTooltip("You cleared this stage, but the briefing says it didn't count: a condition was missed.");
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
                var (add, set) = lo.CompareWith(plugin.State.ActiveSet);
                if (!plugin.State.ActiveSetKnown)
                {
                    if (add.Count > 0)
                        TargetView.SpellRow(plugin, "Bring", add.Select(x => x.Name), true, wrapAt);
                }
                else
                {
                    if (add.Count > 0)
                        TargetView.SpellRow(plugin, "Add", add.Select(x => x.Name), true, wrapAt, inActiveSet: false);
                    if (set.Count > 0)
                        TargetView.SpellRow(plugin, add.Count == 0 ? "✓ All set" : "Set", set.Select(x => x.Name), true, wrapAt, inActiveSet: true);
                }
                if (lo.Conflicts.Count > 0)
                {
                    ImGui.PushTextWrapPos(wrapAt);
                    ImGui.TextColored(Red, $"✗ {lo.Conflicts[0]}");
                    ImGui.PopTextWrapPos();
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
