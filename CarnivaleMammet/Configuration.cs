using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace CarnivaleMammet;

/// <summary>What Carnivale Mammet remembers about one character between sessions.</summary>
[Serializable]
public class CharacterMemory
{
    public string Name { get; set; } = "";

    /// <summary>The last good read of the weekly targets; used until the next reset when the game hasn't loaded them.</summary>
    public WeeklyTargets? Weekly { get; set; }
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // Widget (small borderless window, like the other Mammets).
    public bool ShowWidget = true;
    public bool WidgetLocked = false;
    public float WidgetOpacity { get; set; } = 0.6f;
    public bool HideInCombat = true;
    public bool HideInCutscene = true;

    /// <summary>Only show the widget while on Blue Mage or inside the Carnivale arena.</summary>
    public bool WidgetOnlyAsBlueMage = true;

    /// <summary>Hide targets already done this week from the widget.</summary>
    public bool WidgetHideDone = false;

    public bool ShowServerInfoBar = true;

    /// <summary>Spellbook tab: only spells you haven't learned.</summary>
    public bool MissingSpellsOnly = false;

    public Dictionary<ulong, CharacterMemory> Characters { get; set; } = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
