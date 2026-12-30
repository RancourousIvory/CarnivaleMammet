using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using GamePlayerState = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;

namespace CarnivaleMammet;

[Flags]
public enum ReadParts
{
    None = 0,
    Weekly = 1,
    Spells = 2,
    ActiveSet = 4,
    Stages = 8,
    All = Weekly | Spells | ActiveSet | Stages,
}

/// <summary>Raw AgentAozContentBriefing fields from the latest read, for the Checks tab.</summary>
public sealed class RawWeekly
{
    public byte[] Ids = new byte[3];
    public byte Completion;
    public byte[][] Requirements = { new byte[3], new byte[3], new byte[3] };
    public byte[] UnkBytes = new byte[3];
    public string[] Titles = { "", "", "" };
    public bool HasContentData;
    public int[][] Rewards = { new int[3], new int[3], new int[3] };
    public bool? FunctionAvailable;
    public bool[] FunctionDone = new bool[3];
}

/// <summary>
/// Read-only view of the character's Carnivale state: this week's targets (AgentAozContentBriefing), learned blue magic,
/// the active 24-spell set and which stages are unlocked. Nothing is sent to the server and nothing in the game is changed.
/// </summary>
public sealed unsafe class GameState
{
    private readonly CarnivaleData data;
    private readonly Configuration config;
    private readonly Dictionary<uint, AozAction> aozRows;
    private readonly Dictionary<uint, InstanceContent> stageContent;

    public bool Valid { get; private set; }
    public ulong ContentId { get; private set; }
    public uint Territory { get; private set; }
    public uint ClassJobId { get; private set; }
    public bool InArena => Territory == CarnivaleData.ArenaTerritory;
    public bool IsBlueMage => ClassJobId == CarnivaleData.BlueMage;

    /// <summary>Targets from this session's agent read, when the agent held any.</summary>
    public WeeklyTargets? LiveWeekly { get; private set; }

    /// <summary>What the windows show: the live read, else the remembered one if it's from this week.</summary>
    public WeeklyTargets? Weekly(DateTime nowUtc)
    {
        if (LiveWeekly != null && LiveWeekly.IsCurrent(nowUtc))
            return LiveWeekly;
        var m = Memory.Weekly;
        return m != null && m.IsCurrent(nowUtc) ? m : null;
    }

    public RawWeekly Raw { get; } = new();
    public HashSet<uint> Learned { get; } = new();

    /// <summary>Goes up whenever the learned set changes, so cached loadouts know to rebuild.</summary>
    public int LearnedVersion { get; private set; }
    public uint[] ActiveSet { get; } = new uint[24];

    /// <summary>
    /// Whether ActiveSet can be compared against. On another job an all-empty set may just mean the game isn't holding one.
    /// </summary>
    public bool ActiveSetKnown => IsBlueMage || ActiveSet.Any(a => a != 0);
    public HashSet<uint> UnlockedStages { get; } = new();
    public int WeeklyReads { get; private set; }
    public int WeeklyEmptyReads { get; private set; }

    /// <summary>Reads thrown away because the game still held an earlier week's targets.</summary>
    public int WeeklyLeftoverReads { get; private set; }

    /// <summary>When this character last opened the briefing this session: that's when the game refreshes its weekly data.</summary>
    private DateTime? briefingUtc;

    /// <summary>How long after the briefing opens its "not done" is trusted over what we remember.</summary>
    public static readonly TimeSpan BriefingSettle = TimeSpan.FromSeconds(3);

    public void BriefingOpened(DateTime nowUtc) => briefingUtc = nowUtc;

    /// <summary>Logged out: nothing read so far belongs to whoever logs in next.</summary>
    public void Reset()
    {
        Valid = false;
        ContentId = 0;
        LiveWeekly = null;
        briefingUtc = null;
    }

    /// <summary>The last stage result screen read, for the Checks tab.</summary>
    public string LastResult { get; private set; } = "none yet";

    public CharacterMemory Memory => config.Characters.TryGetValue(ContentId, out var m) ? m : config.Characters[ContentId] = new CharacterMemory();

    public GameState(CarnivaleData data, Configuration config)
    {
        this.data = data;
        this.config = config;
        var aoz = Plugin.DataManager.GetExcelSheet<AozAction>();
        aozRows = data.Spells.Where(s => aoz.HasRow(s.AozRow)).ToDictionary(s => s.AozRow, s => aoz.GetRow(s.AozRow));
        var ic = Plugin.DataManager.GetExcelSheet<InstanceContent>();
        stageContent = data.Stages.Where(s => ic.HasRow(s.InstanceContent)).ToDictionary(s => s.Id, s => ic.GetRow(s.InstanceContent));
    }

    /// <summary>Reads the parts asked for. Returns false when not logged in.</summary>
    public bool Read(ReadParts parts, DateTime nowUtc)
    {
        var ps = GamePlayerState.Instance();
        if (ps == null || ps->ContentId == 0)
        {
            Valid = false;
            return false;
        }
        if (ps->ContentId != ContentId)
        {
            ContentId = ps->ContentId;
            LiveWeekly = null;
            briefingUtc = null;
            parts = ReadParts.All; // another character: nothing read so far is theirs
        }
        Valid = true;
        var mem = Memory;
        Territory = Plugin.ClientState.TerritoryType;
        ClassJobId = Plugin.PlayerState.ClassJob.RowId;

        if (parts.HasFlag(ReadParts.Weekly))
            ReadWeekly(mem, nowUtc);
        if (parts.HasFlag(ReadParts.Spells))
            ReadSpells();
        if (parts.HasFlag(ReadParts.ActiveSet))
            ReadActiveSet();
        if (parts.HasFlag(ReadParts.Stages))
            ReadStages();
        return true;
    }

    private void ReadWeekly(CharacterMemory mem, DateTime nowUtc)
    {
        var agent = AgentAozContentBriefing.Instance();
        if (agent == null)
            return;
        WeeklyReads++;

        var ids = agent->WeeklyAozContentIds;
        for (var i = 0; i < 3; i++)
            Raw.Ids[i] = ids[i];
        Raw.Completion = (byte)agent->WeeklyCompletion;
        CopyTo(agent->NoviceRequirements, Raw.Requirements[0]);
        CopyTo(agent->ModerateRequirements, Raw.Requirements[1]);
        CopyTo(agent->AdvancedRequirements, Raw.Requirements[2]);
        CopyTo(agent->UnkBytes, Raw.UnkBytes);
        Raw.Titles[0] = agent->WeeklyNoviceTitle.ToString();
        Raw.Titles[1] = agent->WeeklyModerateTitle.ToString();
        Raw.Titles[2] = agent->WeeklyAdvancedTitle.ToString();

        var cd = agent->AozContentData;
        Raw.HasContentData = cd != null;
        if (cd != null)
        {
            var rewards = cd->WeeklyRewards;
            for (var i = 0; i < 3; i++)
                Raw.Rewards[i] = new int[] { rewards[i].Gil, rewards[i].Seals, rewards[i].Tomes };
        }

        // The game's own "is this target done" check. Only called when ClientStructs found it in this game version.
        Raw.FunctionAvailable = AgentAozContentBriefing.Addresses.IsWeeklyChallengeComplete.Value != 0;
        if (Raw.FunctionAvailable == true)
            for (var i = 0; i < 3; i++)
                Raw.FunctionDone[i] = agent->IsWeeklyChallengeComplete((AozWeeklyChallenge)i);

        // An unloaded agent holds zeros; only a full set of real stage ids counts as a read.
        if (Raw.Ids.Any(id => !data.StageById.ContainsKey(id)))
        {
            WeeklyEmptyReads++;
            return;
        }

        var weekly = new WeeklyTargets { WeekStartUtc = CarnivaleMammet.Weekly.WeekStart(nowUtc), ReadUtc = nowUtc };
        for (var i = 0; i < 3; i++)
        {
            var flag = (byte)(2 << i); // Novice = 2, Moderate = 4, Advanced = 8
            weekly.Targets.Add(new WeeklyTarget
            {
                Tier = (Tier)i,
                StageId = Raw.Ids[i],
                Title = Raw.Titles[i],
                Requirements = Raw.Requirements[i].Select(b => (int)b).ToArray(),
                Done = (Raw.Completion & flag) != 0 || Raw.FunctionDone[i],
                Gil = Raw.HasContentData ? Raw.Rewards[i][0] : 0,
                Seals = Raw.HasContentData ? Raw.Rewards[i][1] : 0,
                Tomes = Raw.HasContentData ? Raw.Rewards[i][2] : 0,
            });
        }

        // After the reset the agent keeps last week's targets until the game loads new ones; don't take those for this week's.
        // An open briefing settles it either way.
        var briefingSettled = briefingUtc >= weekly.WeekStartUtc && nowUtc - briefingUtc >= BriefingSettle;
        if (!briefingSettled && CarnivaleMammet.Weekly.IsLeftover(weekly, config.Characters.Values.Select(c => c.Weekly)))
        {
            WeeklyLeftoverReads++;
            return;
        }

        // Keep rewards remembered from an earlier read when this one has none.
        var old = mem.Weekly;
        if (old != null && old.WeekStartUtc == weekly.WeekStartUtc)
            for (var i = 0; i < 3 && i < old.Targets.Count; i++)
            {
                var t = weekly.Targets[i];
                if (t.Gil == 0 && t.Seals == 0 && old.Targets[i].StageId == t.StageId)
                    (t.Gil, t.Seals, t.Tomes) = (old.Targets[i].Gil, old.Targets[i].Seals, old.Targets[i].Tomes);
                if (old.Targets[i].StageId != t.StageId)
                    continue;
                // Done doesn't go back within a week, unless an open briefing says otherwise (it's the game's own answer).
                t.Done |= old.Targets[i].Done && !briefingSettled;
                t.ClearedUtc = old.Targets[i].ClearedUtc;
                t.CheckedUtc = old.Targets[i].CheckedUtc;
                if (briefingSettled && !t.Done && briefingUtc > t.ClearedUtc && !t.ClearDidNotCount)
                    t.CheckedUtc = briefingUtc;
            }

        LiveWeekly = weekly;
        if (old == null || !Same(old, weekly))
        {
            mem.Weekly = weekly;
            config.Save();
        }
    }

    private static bool Same(WeeklyTargets a, WeeklyTargets b) =>
        a.WeekStartUtc == b.WeekStartUtc && a.Targets.Count == b.Targets.Count &&
        a.Targets.Zip(b.Targets).All(p => p.First.StageId == p.Second.StageId && p.First.Done == p.Second.Done && p.First.ClearedUtc == p.Second.ClearedUtc && p.First.CheckedUtc == p.Second.CheckedUtc &&
            p.First.Gil == p.Second.Gil && p.First.Seals == p.Second.Seals && p.First.Tomes == p.Second.Tomes && p.First.Requirements.SequenceEqual(p.Second.Requirements) && p.First.Title == p.Second.Title);

    /// <summary>
    /// Reads the stage result screen (AgentAozContentResult) and, if the stage is one of this week's targets, marks it
    /// cleared. Called straight from the result addon's setup, while its data is still there.
    /// </summary>
    public void ReadResult(DateTime nowUtc)
    {
        var agent = AgentAozContentResult.Instance();
        if (agent == null || agent->AozContentResultData == null)
        {
            LastResult = "result agent had no data";
            return;
        }
        var r = agent->AozContentResultData;
        var name = r->StageName.ToString();
        var stage = data.Stages.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? data.Stages.FirstOrDefault(s => name.Contains(s.Name, StringComparison.OrdinalIgnoreCase));
        LastResult = $"{nowUtc.ToLocalTime():t} \"{name}\" → stage {(stage == null ? "?" : stage.Id.ToString())}, score {r->Score}, time {r->ClearTime}";
        if (stage == null || ContentId == 0)
            return;
        var changed = false;
        foreach (var w in new[] { Memory.Weekly, LiveWeekly }.Where(w => w != null && w.IsCurrent(nowUtc)).Distinct())
            foreach (var t in w!.Targets.Where(t => t.StageId == stage.Id && !t.Done))
            {
                t.ClearedUtc = nowUtc;
                changed = true;
            }
        if (changed)
            config.Save();
    }

    private static void CopyTo(Span<byte> from, byte[] to)
    {
        for (var i = 0; i < to.Length && i < from.Length; i++)
            to[i] = from[i];
    }

    private void ReadSpells()
    {
        var now = aozRows.Where(kv => Plugin.UnlockState.IsAozActionUnlocked(kv.Value)).Select(kv => kv.Key).ToHashSet();
        if (now.SetEquals(Learned))
            return;
        Learned.Clear();
        Learned.UnionWith(now);
        LearnedVersion++;
    }

    /// <summary>Re-reads just the active set, so a spell swap shows without waiting for a full read.</summary>
    public void RefreshActiveSet()
    {
        if (Valid)
            ReadActiveSet();
    }

    private void ReadActiveSet()
    {
        var am = ActionManager.Instance();
        if (am == null)
            return;
        for (var i = 0; i < ActiveSet.Length; i++)
            ActiveSet[i] = am->GetActiveBlueMageActionInSlot(i);
    }

    private void ReadStages()
    {
        UnlockedStages.Clear();
        foreach (var (id, row) in stageContent)
            if (Plugin.UnlockState.IsInstanceContentUnlocked(row))
                UnlockedStages.Add(id);
    }
}
