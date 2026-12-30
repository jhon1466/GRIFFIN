# Café features and tests

[Español](cafe.md) · **English** · [中文](cafe.zh.md)

On `fix/cafe`, players can save favorite drinks, unlock special recipes, complete six conversation topics per guest and earn drink bonuses in battles and sweeps. The changes run on the server and in the protocol test tool. Players can use the original client.

> **AI disclosure**
>
> The contributor reports that **GPT 6.3 (Astra)** generated the code, automated tests and documentation for this café patch through OpenAI Codex.

## What each commit changes

| Commit | What players see |
| --- | --- |
| [`84b7586`](https://github.com/WhiskyGF2/GRIFFIN/commit/84b75869e22c234e1666772977aa599a13256fe8) Café basics | Fresh-start accounts begin at level 1 and can upgrade to level 5. Existing saves retain their levels, recipes and topic progress. Favorites and unlocked specials survive a reconnect. The shop observes the sale dates for guest recipes. |
| [`bf599a7`](https://github.com/WhiskyGF2/GRIFFIN/commit/bf599a76bc86effe9255fb6edc64e576176d64a8) Quests and achievements | Each guest has a separate record of topics. A repeated choice counts once, and conversations leave the daily drink available. Drink counts, heat, bedroom milestones and profile counters stay in sync. Individual and bulk claims share the same claim history. |
| [`68c9a1b`](https://github.com/WhiskyGF2/GRIFFIN/commit/68c9a1bce54706dff0cd4721f18c9cc6e87182c1) Battles and sweeps | Eligibility depends on the drink active when stamina was spent. Drinking after starting a battle cannot add a bonus to that battle. Losses, exits and battles resumed after the daily reset give no drink bonus. An unfinished battle in an older save without a payment timestamp still grants its base rewards. |
| [`eafe820`](https://github.com/WhiskyGF2/GRIFFIN/commit/eafe82061c2c30e071949e827593a69ef10d7129) Automated tests | Scenarios cover fresh and older saves, reconnects, weekly rotation, duplicate claims, battle rewards and the daily reset. See [CafeSmoke.cs](../Griffin.ProtocolSmoke/CafeSmoke.cs) for the account setup each scenario needs. |

## Three cases worth checking

- **The menu stays open at reset.** The day changes at 05:00 (UTC+8). If opening the menu or finishing an old conversation has already refreshed the panel, the next heartbeat skips the duplicate update.
- **The next guest's assets are missing.** The [schedule](../Griffin.GameServer/Services/CafeSchedule.cs) keeps that week empty. For up to one week, a player who saw the previous guest on the same connection can close the old scene without gaining topic progress. Once the table ends, only the final uninterrupted sequence of full weeks repeats.
- **The two rewards use different stamina thresholds.** In table version `1238494`, drink 67 gives the café level reward every 10 stamina and rolls for a drink reward every 60. Partial progress carries across victories and sweeps for the same drink.

## What was verified

- **Final protocol run** at `eafe820` with table version `1238494` covered all 32 café scenarios in 34 runs. All 395 café assertions passed. The total was 769 including login, reconnect and other shared checks. A separate local service test passed 15,186 checks.
- **Save compatibility** used a minimal older save with all six topics for guest 1001 and no claim field. The topics survived login and the reward could be claimed once.
- **PC client 4.0.5136** checks on earlier builds covered favorites, recipes, drink upgrades, conversations and claims. The final rerun used the protocol tool and simulated game time. Android UI and a natural weekly rollover remain untested. If the PC button still shows yesterday's label, switching drinks refreshes it.
- **Other tests** previously found the same 10 failing general checks on the mainline at `0d5b005` and the café branch at that time. The final café run did not repeat that suite.

## Reproduce the daily reset

Start an isolated local server in the default veteran mode with table version `1238494`. Set `GRIFFIN_SMOKE_EMAIL` and `GRIFFIN_SMOKE_PASSWORD` for an unused test account. Run this command from the repository root.

```sh
dotnet run --project Griffin.ProtocolSmoke -- --scenario cafe-reset
```

The scenario writes drink and topic progress to the test account. It uses `/timewarp` to change the game clock for that connection only. Expect one menu refresh, no extra credit for the old conversation and a rejection if the player retries it once the next guest arrives.
