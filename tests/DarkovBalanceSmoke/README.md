# Darkov raid balance checks

Run against the game tables used by your server. A .NET 8 SDK with a recent Roslyn compiler is required. The smoke project has no external test framework and does not start a listener or connect to the database.

```sh
dotnet run --project tests/DarkovBalanceSmoke -- /path/to/Resources
```

The sweep forces every equipment percentile once at each of six depths and three risk levels for fourteen sources. It also checks independent crafting-supply and ammunition draws, instantiates a room, and exercises player damage through public room operations.

[Android event samples and offline reader](fixtures/android/README.md) are independent of the server checks. They include gameplay observations through depth 3. Later depths are tuning proposals.

## Tuning assumptions

Each eligible container rolls its maximum equipment rank once. Other equipment is capped at purple and cannot exceed that roll. An empty equipment roll still permits non-equipment stacks. The five-point steps refer to the direct tables. Corpse spawn chances and extraction remain separate.

| Depth | Reference rifle damage | Standard enemy HP ceiling | Boss red at regular / +1 / +2 risk | Matched second ammo stack with mixed calibers | Extra crafting bundle |
| --- | ---: | ---: | --- | ---: | ---: |
| 1 | 500 | 5,000 | 0 / 0 / 0% | 0% | 0% |
| 2 | 886 | 8,000 | 0 / 0 / 0% | 0% | 0% |
| 3 | 1,197 | 10,773 | 0 / 0 / 0% | 50% | 10% |
| 4 | 2,207 | 16,758 | 10 / 15 / 20% | 60% | 20% |
| 5 | 3,299 | 26,392 | 35 / 45 / 55% | 70% | 30% |
| 6 | 4,149 | 33,192 | 70 / 80 / 90% | 75% | 40% |

Depth 3 and later transfer 5 points per risk step from the lowest available equipment rank to the highest, or 10 points when the highest starts at 30% or more. The mine, the local level ceiling and high-risk maps supply up to two steps. On a single-caliber squad both guaranteed ammo stacks match at every depth. The crafting bundle covers the ingredients for 20 top-tier armor-breaking rounds. Single sale valuables can move up one tier if the next item sells for more in the same currency. Item prices, crafting times and repair formulas are unchanged.

The health curve uses a fixed progression of the 1010170–1010173 rifle series. The previous tier of that progression places a second limit on health for players arriving with older weapons. Elites and bosses have five and twelve times the normal budget, respectively. Incoming enemy bullets retain the lower half of the damage band, then scale down to per-hit ceilings. Enemy skills share the rolling one-second budget with bullets. Environmental effects, scripted presets, starting crates and quest-specific additions stay outside these rolls.
