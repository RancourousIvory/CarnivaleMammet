# Carnivale Mammet

> [!NOTE]
> **AI disclosure:** This plugin was created with the use of AI (Anthropic's Claude).

A Dalamud plugin (API 15) for the Masked Carnivale. It reads this week's three weekly targets (Novice, Moderate, Advanced), the conditions each one asks for and whether it's done, and shows each stage's enemies with their weaknesses and vulnerabilities, next to your blue magic spellbook.

Phases 1-4 of [DESIGN.md](DESIGN.md) are done: the reads, the screens, a written playbook for all 32 stages (Console Games Wiki), a solver that builds a 24-spell set from your learned spells around each weekly target's conditions, and guide suggestions from Blue Academy (its weekly-target videos, 50 different stage and condition sets from the 20-week rotation, its stage guides, and substitution rules).

Everything is read-only. It reads the game's own state and never sends anything to the server or changes your spell set.

## Commands

- `/carnivale`: open the window.
- `/carnivale widget`: show or hide the widget.
- `/carnivale config`: open the settings.

## What it shows

- **Widget** (while on Blue Mage or in the arena): the three targets, the solver's spells to bring compared with your active set (**Add** = not in it yet, **Set** = already in it), the first thing that stops a target being met (red), each condition ticked ✓ / ? / ✗ against the set, done ticks, time until reset.
- **This week**: each target's stage, weekly reward, ideal/standard times, each condition ticked against the suggested set (face spells listed for Four-/Eight-faced), the **suggested set** grouped by why each spell is in it (Plan / Stage / Conditions / Useful; hover for the reason), role actions, conflicts, spells to learn and where, play notes (no damage, no Sprint, time), act-by-act steps, every act's enemies (weak to, resists, vulnerable to), dangers, alternatives and the source link. General tips at the bottom.
- **Stages**: the same view for any of the 32 stages, with a "Try conditions" picker to plan ahead.
- **Spellbook**: all 124 spells with rank, type, aspect or damage type, what they inflict, where they're learned, and whether you have them / have them in the active set.
- **Mastery**: which spells count for each "Mastery of ..." condition (Fire, Water, Earth, Wind, Ice, Lightning), plus the blunt, piercing and slashing spells Total Mastery also asks for, with what you have learned and set.
- **Checks**: the raw reads, for troubleshooting.
- **Server info bar**: `Carnivale n/3`.

## What it reads

| What | Where it comes from | When it's available |
| --- | --- | --- |
| Weekly stages, conditions, completion, rewards | `AgentAozContentBriefing` | at login. Remembered per character until the Tuesday 08:00 UTC reset |
| Learned spells | Dalamud `IUnlockState.IsAozActionUnlocked` | always |
| Active 24-spell set | `ActionManager.GetActiveBlueMageActionInSlot` | always |
| Unlocked stages | `IUnlockState.IsInstanceContentUnlocked` (InstanceContent 35000 + stage) | always |
| Stages, acts, enemies, conditions, spells | AOZContent, AOZArrangement, AOZContentBriefingBNpc, AOZScore, AozAction(Transient), ContentFinderCondition | game data |

Reads happen on events: login, zone change, job change, unlocks, a duty ending, the briefing (`AOZBriefing`), result (`AOZContentsResult`) and spellbook (`AOZNotebook`) windows, and opening the main window, plus a 60-second fallback. While the widget is on and you are a Blue Mage, the active set is also re-read every second.

## Confirmed in game (2026-11-30)

1. The weekly stage ids are in the agent at login, before opening the briefing.
2. The requirement bytes are AOZScore rows (the conditions match the briefing).
3. Enemy resistance codes: 20 = weak, 21 = resists.
4. Completion: the game refreshes its weekly flags only when the Masked Carnivale briefing opens, not when you finish a stage. So a clear shows as ◐ "cleared, open the briefing to confirm" (read from the stage result screen) until you next open the briefing, then ✓ if every condition was met, or ✗ if it didn't count.
5. A weekly target only counts when the clear meets all its conditions; a plain clear doesn't.

## Guide data

`CarnivaleMammet/Data/guides.json` (embedded): `weekly` = how Blue Academy cleared each stage + condition set in its weekly videos (spells, needs, notes, video link); `substitutes` = "if you can't use X, use Y" (e.g. Level 5 Petrify for the ice-aspected Ram's Voice under other masteries); `stages` = tips from Blue Academy's stage guides; `basics` = its base bar. When this week's target matches a run, the set is led by that run's spells ("Guide run") and the window shows "Guides say" with the video link.

## Playbook data

`CarnivaleMammet/Data/stages.json` (embedded in the DLL). One entry per stage: `core` (spells the plan depends on), `recommended`, `needs` (Fire/Ice/Wind/Earth/Lightning/Water, Physical/Magic, a status such as Interrupt or Stun, or Heal), `roles` (role actions), `acts` with `foes` and `steps`, `dangers`, `alternatives`, `sources`. Plus the face-spell list and general tips. Paraphrased from the Console Games Wiki stage pages, read 2026-11-30. Icy Veins' guide refused automated reads (HTTP 403), so it isn't used yet.

To edit: change the JSON, run the harness (it checks every spell name against the game and that each need can be filled), rebuild.

## Language support

English game clients only, for now. Want another language? [Open an issue](https://github.com/RancourousIvory/CarnivaleMammet/issues/new) and say which one you play in.

## Install

Carnivale Mammet isn't in the official Dalamud plugin list. Add the Mammet Plugins custom repository instead:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into an empty row, click **+**, tick **Enabled**, and **Save**:
   ```
   https://raw.githubusercontent.com/RancourousIvory/MammetPlugins/main/repo.json
   ```
3. Type `/xlplugins`, search for **Carnivale Mammet** and install it. Updates arrive through the plugin installer like any other plugin.

Custom repositories aren't reviewed by the Dalamud team. Only add repositories you trust.

## Building from source

1. From the root of your clone: `dotnet build CarnivaleMammet/CarnivaleMammet.csproj -c Release` (needs the .NET 10 SDK and XIVLauncher installed).
2. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations** → add
   the full path to `CarnivaleMammet\bin\Release\CarnivaleMammet.dll` in your clone → Save.
3. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable **Carnivale Mammet**.

After a rebuild, disable and re-enable the plugin (or turn on auto-reload in the dev plugin list).

## Releasing

First add a `## <version>` section to [CHANGELOG.md](CHANGELOG.md) saying what changed for players. They see it in Dalamud's plugin installer, and a release without one fails.

Push a version tag such as `v0.1.0.0`. The Release workflow builds the plugin with that version, attaches `latest.zip` to a GitHub release, and updates `repo.json` on `main`. The [MammetPlugins](https://github.com/RancourousIvory/MammetPlugins) repository picks the new version up from there.

## Tests

- `tests\CarnivaleHarness`: builds the tables from the installed game, checks the playbook against them, and checks the weekly-reset maths (`dotnet run`).
- `tests\Explore`: one-off game-data explorer used while designing.

## License

Carnivale Mammet is licensed under the [GNU Affero General Public License v3.0](LICENSE).
