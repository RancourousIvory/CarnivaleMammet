using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace CarnivaleMammet;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IUnlockState UnlockState { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;

    /// <summary>The Carnivale briefing window (ui/uld/AOZBriefing.uld): opening it fills AgentAozContentBriefing.</summary>
    private const string BriefingAddon = "AOZBriefing";

    /// <summary>The stage result window (ui/uld/AOZContentsResult.uld): a clear may tick off a weekly target.</summary>
    private const string ResultAddon = "AOZContentsResult";

    /// <summary>The blue magic spellbook (ui/uld/AOZNotebook.uld): where the active set is changed.</summary>
    private const string NotebookAddon = "AOZNotebook";

    /// <summary>Catches anything no event reported. Every read here is a handful of fields.</summary>
    private static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(60);

    /// <summary>Events come in bursts; wait this long after the first before reading.</summary>
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);

    private const string Command = "/carnivale";

    /// <summary>The plans and conditions are matched by their English names.</summary>
    public static bool EnglishClient => DataManager.Language == ClientLanguage.English;

    public Configuration Config { get; }
    public CarnivaleData Data { get; }
    public Playbook Playbook { get; }
    public Guides Guides { get; }
    public GameState State { get; }

    private readonly WindowSystem windows = new("CarnivaleMammet");
    private readonly MainWindow mainWindow;
    private readonly Widget widget;
    private readonly IDtrBarEntry dtrEntry;
    private ReadParts pending = ReadParts.All;
    private DateTime pendingSince = DateTime.MinValue;
    private DateTime lastFull = DateTime.MinValue;
    private DateTime lastDtr = DateTime.MinValue;
    private bool readFailed;

    /// <summary>For the Checks tab: how many reads happened and why the last one ran.</summary>
    public int ReadCount { get; private set; }
    public string LastReadReason { get; private set; } = "";

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Data = new CarnivaleData(new DalamudSheets(DataManager));
        using (var json = typeof(Plugin).Assembly.GetManifestResourceStream("CarnivaleMammet.stages.json")
                          ?? throw new InvalidOperationException("stages.json is missing from the plugin"))
            Playbook = new Playbook(json, Data);
        using (var json = typeof(Plugin).Assembly.GetManifestResourceStream("CarnivaleMammet.guides.json")
                          ?? throw new InvalidOperationException("guides.json is missing from the plugin"))
            Guides = new Guides(json, Data, Playbook);
        if (!EnglishClient)
            Log.Warning($"Only English game clients are supported for now; this one is {DataManager.Language}.");
        else
            foreach (var p in Playbook.Problems.Concat(Guides.Problems))
                Log.Warning($"Plan data: {p}");
        State = new GameState(Data, Config);
        Log.Information($"Carnivale Mammet: {Data.Stages.Count} stages, {Data.Conditions.Count} conditions, {Data.Spells.Count} spells");

        mainWindow = new MainWindow(this);
        widget = new Widget(this, mainWindow);
        windows.AddWindow(mainWindow);
        windows.AddWindow(widget);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Carnivale Mammet. '/carnivale widget' shows or hides the widget, '/carnivale config' opens the settings.",
        });

        dtrEntry = DtrBar.Get("Carnivale Mammet");
        dtrEntry.OnClick = _ => mainWindow.Toggle();

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += mainWindow.OpenSettings;
        Framework.Update += OnUpdate;
        ClientState.Login += OnLogin;
        ClientState.Logout += OnLogout;
        ClientState.TerritoryChanged += OnTerritoryChanged;
        ClientState.ClassJobChanged += OnClassJobChanged;
        UnlockState.Unlock += OnUnlock;
        Condition.ConditionChange += OnConditionChange;
        foreach (var ev in new[] { AddonEvent.PostSetup, AddonEvent.PostRefresh, AddonEvent.PostRequestedUpdate })
        {
            AddonLifecycle.RegisterListener(ev, BriefingAddon, OnBriefingAddon);
            AddonLifecycle.RegisterListener(ev, NotebookAddon, OnNotebookAddon);
        }
        AddonLifecycle.RegisterListener(AddonEvent.PostSetup, ResultAddon, OnResultAddon);
        AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, ResultAddon, OnResultAddon);
        AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, NotebookAddon, OnNotebookAddon);
    }

    public void Dispose()
    {
        AddonLifecycle.UnregisterListener(OnBriefingAddon);
        AddonLifecycle.UnregisterListener(OnResultAddon);
        AddonLifecycle.UnregisterListener(OnNotebookAddon);
        Condition.ConditionChange -= OnConditionChange;
        UnlockState.Unlock -= OnUnlock;
        ClientState.ClassJobChanged -= OnClassJobChanged;
        ClientState.TerritoryChanged -= OnTerritoryChanged;
        ClientState.Login -= OnLogin;
        ClientState.Logout -= OnLogout;
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= mainWindow.OpenSettings;
        CommandManager.RemoveHandler(Command);
        dtrEntry.Remove();
        windows.RemoveAllWindows();
        Config.Save();
    }

    private readonly Dictionary<string, Loadout> loadouts = new();
    private int loadoutsVersion = -1;

    /// <summary>The solver's set for a stage and conditions, from the spells you've learned (cached until that changes).</summary>
    public Loadout LoadoutFor(Stage stage, IEnumerable<int> conditions)
    {
        if (loadoutsVersion != State.LearnedVersion || loadouts.Count > 200)
        {
            loadouts.Clear();
            loadoutsVersion = State.LearnedVersion;
        }
        var conds = conditions.Where(c => c > 0).OrderBy(c => c).ToArray();
        var key = $"{stage.Id}:{string.Join(",", conds)}";
        if (!loadouts.TryGetValue(key, out var lo))
            loadouts[key] = lo = Solver.Solve(Data, Playbook, stage, conds, s => State.Learned.Contains(s.AozRow), Guides);
        return lo;
    }

    /// <summary>Asks for a read of these parts on a coming frame (after the debounce).</summary>
    public void Request(ReadParts parts, string reason)
    {
        if (pending == ReadParts.None)
            pendingSince = DateTime.UtcNow;
        pending |= parts;
        pendingReason = reason;
    }

    private string pendingReason = "startup";

    private void OnLogin() => Request(ReadParts.All, "login");
    private void OnLogout(int type, int code)
    {
        State.Reset();
        briefingReadAt = null;
    }
    private void OnTerritoryChanged(uint territory) => Request(ReadParts.Weekly | ReadParts.ActiveSet, "zone change");
    private void OnClassJobChanged(uint classJobId) => Request(ReadParts.ActiveSet, "job change");
    private void OnUnlock(Lumina.Excel.RowRef rowRef) => Request(ReadParts.Spells | ReadParts.Stages, "unlock");

    /// <summary>When to read once more after the briefing opened, by which time its completion flags can be trusted.</summary>
    private DateTime? briefingReadAt;

    private void OnBriefingAddon(AddonEvent type, AddonArgs args)
    {
        if (type == AddonEvent.PostSetup)
        {
            var now = DateTime.UtcNow;
            State.BriefingOpened(now);
            briefingReadAt = now + GameState.BriefingSettle;
        }
        Request(ReadParts.Weekly | ReadParts.Stages, $"{args.AddonName} {type}");
    }

    /// <summary>A stage was cleared: note it against this week's targets now, while the result data is there.</summary>
    private void OnResultAddon(AddonEvent type, AddonArgs args)
    {
        try
        {
            if (State.Valid)
                State.ReadResult(DateTime.UtcNow);
        }
        catch (Exception e)
        {
            Log.Error(e, "Failed to read the Carnivale result");
        }
        Request(ReadParts.Weekly, $"{args.AddonName} {type}");
    }
    private void OnNotebookAddon(AddonEvent type, AddonArgs args) => Request(ReadParts.ActiveSet | ReadParts.Spells, $"{args.AddonName} {type}");

    private void OnConditionChange(ConditionFlag flag, bool value)
    {
        if (!value && flag is ConditionFlag.BoundByDuty or ConditionFlag.BoundByDuty56 or ConditionFlag.BoundByDuty95)
            Request(ReadParts.Weekly, "duty ended");
    }

    private void OnUpdate(IFramework framework)
    {
        if (!ClientState.IsLoggedIn)
        {
            dtrEntry.Shown = false;
            return;
        }

        var now = DateTime.UtcNow;
        if (now >= briefingReadAt)
        {
            briefingReadAt = null;
            Request(ReadParts.Weekly, "briefing settled");
        }
        var parts = ReadParts.None;
        var reason = "";
        if (pending != ReadParts.None && now - pendingSince >= Debounce)
        {
            parts = pending;
            reason = pendingReason;
            pending = ReadParts.None;
        }
        if (now - lastFull >= FallbackInterval)
        {
            parts = ReadParts.All;
            reason = reason == "" ? "60 s fallback" : reason;
        }
        if (parts != ReadParts.None)
        {
            if (parts == ReadParts.All)
                lastFull = now;
            try
            {
                if (State.Read(parts, now))
                {
                    ReadCount++;
                    LastReadReason = $"{reason} ({parts})";
                }
                readFailed = false;
            }
            catch (Exception e)
            {
                if (!readFailed)
                    Log.Error(e, "Failed to read Carnivale state");
                readFailed = true;
            }
        }

        // The text only changes after a read, a settings change or as the countdown ticks: once a second is plenty.
        if (parts == ReadParts.None && now - lastDtr < TimeSpan.FromSeconds(1))
            return;
        lastDtr = now;
        // The widget compares its spells with the active set, and not every way of changing the set raises an event.
        if (Config.ShowWidget && State.IsBlueMage && !readFailed)
        {
            try
            {
                State.RefreshActiveSet();
            }
            catch (Exception e)
            {
                Log.Error(e, "Failed to read the active spell set");
                readFailed = true;
            }
        }
        var weekly = State.Valid ? State.Weekly(now) : null;
        dtrEntry.Shown = Config.ShowServerInfoBar && State.Valid && (State.IsBlueMage || State.InArena || weekly != null);
        if (dtrEntry.Shown)
        {
            dtrEntry.Text = weekly != null ? $"Carnivale {weekly.DoneCount}/3" : "Carnivale ?/3";
            dtrEntry.Tooltip = (weekly != null
                    ? $"Weekly targets done: {weekly.DoneCount}/3" + (weekly.Targets.Any(t => t.ClearedUnconfirmed) ? "\nCleared but not confirmed yet: open the Carnivale briefing" : "")
                    : "Weekly targets not loaded yet: open the Masked Carnivale briefing once.")
                + $"\nResets in {Weekly.Until(now)}\nClick: open Carnivale Mammet";
        }
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("widget", StringComparison.OrdinalIgnoreCase))
        {
            Config.ShowWidget = !Config.ShowWidget;
            Config.Save();
            return;
        }
        if (args.Trim().ToLowerInvariant() is "config" or "settings")
        {
            mainWindow.OpenSettings();
            return;
        }
        mainWindow.Toggle();
    }
}
