# Carnivale Mammet — design

A Dalamud plugin that reads this week's three Masked Carnivale weekly targets
(Novice / Moderate / Advanced) and, for each one, tells you **which blue magic to
bring** and **roughly what to do, act by act**, checked against the spells you
have actually learned.

Same shape as the other Mammets (Bozja, Leve, Island, Society): a small widget,
a main window, a DTR bar entry, `/carnivale`, no chat spam, event-driven reads.

---

## 1. What the game already gives us

Checked on 2026-11-30 against the installed game data (Lumina) and the
FFXIVClientStructs that ships with the current Dalamud dev build.
Explorer: `tests/Explore` (`dotnet run -- sheets|score|content|arr|spells|type …`).

### Weekly targets (game memory): `AgentAozContentBriefing`

| Field | Meaning |
|---|---|
| `WeeklyAozContentIds[3]` | AOZContent row (stage 1–32) for Novice, Moderate, Advanced |
| `WeeklyNoviceTitle` / `…Moderate…` / `…Advanced…` | display strings |
| `WeeklyCompletion` (flags 2/4/8) + `IsWeeklyChallengeComplete()` | done this week? |
| `NoviceRequirements[3]`, `ModerateRequirements[3]`, `AdvancedRequirements[3]` | AOZScore row ids (confirmed) — the bonus conditions the target asks for (see below) |
| `AozContentData->WeeklyRewards[3]` | gil / Allied Seals / tomes per target |
| `AozContentData->Arrangements[3]` | enemy list + positions for the selected stage |

Confirmed in game (2026-11-30): the agent holds the targets at login; the
requirement bytes are AOZScore rows; completion flags tick after a clear. The
result is still cached per character until the Tuesday 08:00 UTC reset.

### Stage data (sheets)

- **AOZContent** (32 rows): standard and ideal finish times, rewards, 1–3 acts
  with fight type and arena type per act.
- **AOZArrangement → AOZContentBriefingBNpc**: every enemy in each stage, with
  endurance, resistance values for 6 elements + slashing/piercing/blunt/magic, and
  vulnerability flags (Slow, Petrify, Paralysis, Interrupt, Blind, Stun, Sleep,
  Bind, Heavy, Instant death / flat damage). 163 enemy placements.
- **AOZScore** (34 rows): the bonus conditions. The visible ones include
  Too Fast Too Furious, Can't Touch This (zero damage), Ain't Got Time to Bleed
  (no healing), Mastery of Fire/Water/Earth/Wind/Ice/Lightning, Elemental
  Mastery, Total Mastery, Enfeeble Me Tender(er), Let's Get Physical,
  Advanced/Beginner Spellcasting (rank 4–5 / 1–2 only), Four-/Eight-faced,
  Hooked on a Healing, 4 Ways to Die, Modus Interruptus, A Walk in the Park.
- **AozAction + AozActionTransient** (124 spells): number, rank, the Action row,
  what it inflicts (Slow…Death flags), and a stats line we can parse for
  type (Magic/Physical), aspect (element) and damage type. Also where it is learned.

Resistance encoding: 20 = weak, 21 = resistant (confirmed in game).

### Your spellbook

Learned spells come from the blue mage unlock state (Action `UnlockLink` via
`UIState.IsUnlockLinkUnlocked`), and the current 24-slot loadout from
`ActionManager` / `AozNoteModule` active sets. Both are read only.

---

## 2. What the game does *not* give us (we have to write it)

The data tells you *what* is in each stage, not *how* to win it. Stages are won
by mechanics: kill the slimes before they split, use flat damage on the gil
turtles, interrupt a specific cast, survive a known one-shot. So the plugin
needs a hand-written **stage playbook**, one entry per stage (32), shipped as
`Data/stages.json`:

```jsonc
{
  "stage": 5,
  "name": "Bang Bang You're Dead",   // taken from game data at runtime; here for readability
  "core": ["1000 Needles"],          // must bring; the stage is not cleared without these
  "recommended": ["Mighty Guard", "Bad Breath", "Off-guard"],
  "acts": [
    { "act": 1, "steps": [
      "Pull all three turtles together.",
      "Mighty Guard, then 1000 Needles x2." ] }
  ],
  "danger": ["Turtles do nothing dangerous; it is purely a damage check."],
  "sources": ["…guide URL / video…"]
}
```

(The example's spell and step text is a placeholder, not checked strategy.
Every entry gets written from sourced guides; see Phase 2.)

Plus a small **spell tag table** for things not in the sheets: "fired from the
face" (Four-/Eight-faced), heals (for Ain't Got Time to Bleed and Hooked on a
Healing), mitigation, and gap-closers/movement.

---

## 3. The solver

For each of the three targets:

1. **Stage** → stage playbook + enemy data from the sheets.
2. **Conditions** → the AOZScore ids from the requirements bytes, each mapped to
   a predicate over a spell or over the run:

   | Condition | Rule on the loadout | Rule on how you play |
   |---|---|---|
   | Mastery of *element* | no spell with another aspect | — |
   | Elemental / Total Mastery | cover all 6 aspects (+3 physical damage types) | cast each one |
   | Let's Get Physical | physical spells only | — |
   | Advanced / Beginner Spellcasting | rank 4–5 only / rank 1–2 only | — |
   | Can't Touch This | bring mitigation and invulnerability | step notes on what to dodge |
   | Ain't Got Time to Bleed | no heal spells in the set | — |
   | Enfeeble Me Tender(er) | ≥6 / ≥9 distinct enfeeblements, picked to match the enemies' vulnerability flags | cast list |
   | Four-/Eight-faced | ≥4 / ≥8 "face" spells | cast list |
   | Too Fast… / Slow and Steady | favour burst; shows ideal/standard time | timer target |
   | 4 Ways to Die | 2–4 distinct spells only; trims the set | — |

3. **Build the set**: start with the playbook's `core`, then add spells that
   satisfy the conditions, then fill from `recommended`. Any core spell that
   breaks a condition is a **conflict**: the plugin says so plainly ("Stage 5
   needs 1000 Needles, which is unaspected — Mastery of Ice cannot be met here
   with your spells") instead of guessing. Spells you have not learned are
   flagged with where to learn them.
4. **Output**: the 24-slot set (≤ 24, ordered by when you cast them), the
   act-by-act steps, the conditions with a tick per condition the set satisfies,
   and the rewards.

The solver aims at the target's conditions first and clear speed second.
(Confirmed in game: the weekly target counts only when those conditions are
met in the clear; a plain clear doesn't count. So a set that can't meet a
condition is a failure, not a lesser result.)

---

## 4. UI

- **Widget** (small, movable, hides in duties other than the Carnivale):
  three rows — tier, stage, conditions in short form, done tick, missing-spell
  warning.
- **Main window** (`/carnivale`): one tab per target.
  - header: stage name, rewards, ideal/standard time, done state
  - **Bring**: the spell set as icons (learned = normal, missing = red with
    "learn at …"), each with why it is there (core / condition / recommended)
  - **Plan**: act-by-act steps from the playbook
  - **Enemies**: name, weaknesses, vulnerabilities (from the sheets)
  - **Conditions**: each requirement with ✓/✗ for the proposed set
  - Checks tab (as in Bozja Mammet): raw agent bytes, cache age, unlock counts,
    for troubleshooting the reads.
- **In the stage** (territory = Carnivale arena): widget switches to the current
  act's steps for the target you entered.
- **DTR**: `Carnivale 1/3` (targets done this week); click opens the window.

Optional, later: a "Load this set" button that writes the set into one of the
game's blue mage active-set slots. Not in v1, because it writes game state.

---

## 5. Events (no constant polling)

- `AddonLifecycle` PostSetup/PostRefresh on `AOZContentBriefing` → read agent, cache.
- Login → try agent; otherwise use cache if same week.
- Duty complete in a Carnivale territory / `AOZContentResult` shown → refresh
  completion flags.
- `IUnlockState`/action unlock → refresh learned spells.
- Weekly reset time passes → mark cache stale.

---

## 6. Phases

1. **Skeleton + reads**: agent read, sheet loaders, spellbook, Checks tab,
   widget showing stage + conditions + done. Deploy as a dev plugin and confirm the reads in game
   (especially: is the requirements byte an AOZScore id; when does the agent fill;
   resistance 20/21).
2. **Playbook** (done 2026-11-30): `Data/stages.json` for all 32 stages + face
   spells + general tips, from the Console Games Wiki stage pages (Icy Veins
   refused automated reads). Video transcripts move to phase 4.
3. **Solver + main window** (done 2026-11-30): `Solver.cs` builds the set in
   this order: the guide's core spells (a core spell that breaks a condition is
   swapped for another spell filling the same stage need, else reported as a
   conflict), then stage needs (element needs take damaging spells, magic
   first), then condition picks (mastery element, all elements / damage types,
   enfeeblements the enemies are vulnerable to, face spells, Hooked on a
   Healing, an interrupt), then the guide's useful spells, capped at 24.
   Enfeeblements: status flags + Bleeding / Windburn / Addle count; tooltip
   debuffs (Poison, Damage Down, Off-guard, ...) are "may count" and make the
   condition amber, not green.
4. **Guide suggestions**: fold in what written guides and videos recommend
   per stage and per condition (alternative sets, cheese strategies,
   "if you lack X, use Y" substitutions, common failure points), each tied to
   its source. Shown in the window as a "Guides say" section next to the
   solver's set, and used by the solver as ranked fallbacks when a core spell
   is missing or conflicts with a condition.
   Done 2026-11-30 (`Data/guides.json`, `Guides.cs`): Blue Academy's weekly
   target videos (one per week; the 20-week rotation = 50 distinct stage +
   condition runs, from video descriptions plus 6 auto-caption transcripts;
   YouTube blocked the rest without a JS runtime), Blue Academy's 32 written
   stage guides and basics page (patch 7.5), and 8 substitution rules. When a
   run matches the target exactly, its spells lead the set and the stage plan's
   core becomes extras; otherwise substitutions are tried before reporting a
   conflict.
5. **Polish**: in-stage act tracker, optional set loading.

## 7. Open questions

- How strict should conflicts be: show "can't be met" only, or offer the
  closest set that clears and meets the most conditions?
