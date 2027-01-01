namespace Griffin.GameServer.Services.Darkov
{
    public sealed partial class DarkovRoom
    {
        // Only the two confirmed non-damaging skies for the depth-3 mine. Table
        // durations and transition weights are estimates; don't infer a storm
        // or a damaging effect from a notification in a different stage.
        // V4..6 have the same transitions, weights and intervals as V3. Keep using
        // only verified non-damaging states until the hazard event order is captured.
        private bool MineClimate => Stage == 1002 && World.Variant is >= 3 and <= 6 && Preset == 0;
        private uint mineSky = 1;
        private uint mineClockFrame, forecastFrame, forecastSeconds;
        private uint mineClock = TimeLimit;
        private const uint GameDay = 86400;
        private const uint GameSecondsPerRealSecond = 30;
        private uint MineTime(uint frame)
        {
            uint delta = frame > mineClockFrame ? frame - mineClockFrame : 0;
            return (uint)((mineClock + (ulong)(delta / TicksPerSecond) * GameSecondsPerRealSecond) % GameDay);
        }

        private void PrepareMineClimate()
        {
            if (!MineClimate) return;
            mineClockFrame = Frame;
            if (loadedOnce) mineClock = (uint)((TimeLimit + (ulong)((Frame - loadedFrame) / TicksPerSecond)
                * GameSecondsPerRealSecond) % GameDay);
            // Transfer between maps retains player effects, not old weather.
            foreach (uint buff in new uint[] {320001100,320001101,320001102,320001103,320001104,320001105,320001106,320002100})
            {
                activeTimedBuffs.RemoveAll(b => b.BuffId == buff);
                RemovePlayerBuffAttrs(buff, Frame, []);
            }
        }

        private PbMsg? MineForecastRow() => RawTables.Rows("DarkovWeatherDurationData")
            .FirstOrDefault(row => row.U(2) == Stage && row.U(3) == World.Variant && row.U(4) == mineSky);

        private void ScheduleMineForecast(uint frame, bool initial)
        {
            var hours = MineForecastRow()?.Nums(7);
            int min = hours is { Count: >= 2 } ? Math.Clamp((int)hours[0], 1, 12) : 1;
            int max = hours is { Count: >= 2 } ? Math.Clamp((int)hours[1], min, 12) : min;
            // First notification may be part-way through a weather interval.
            uint duration = initial ? (uint)(3600 - MineTime(frame) % 3600) : (uint)rng.Next(min,max+1) * 3600;
            forecastFrame = frame + duration / GameSecondsPerRealSecond * TicksPerSecond;
            forecastSeconds = (MineTime(frame) + duration) % GameDay;
        }

        private PbW SceneWeather() => MineClimate
            ? new PbW().Packed(1, [mineSky, forecastSeconds, 0UL])
            : new PbW().Packed(1, [1UL, 40680UL, 0UL]);

        private void AdvanceMineWeather(uint frame, List<(ushort, byte[])> packets)
        {
            if (!MineClimate || forecastFrame == 0 || frame < forecastFrame) return;
            var row = MineForecastRow();
            var next = row?.Nums(8);
            var weights = row?.Nums(9);
            if (next != null && weights != null && next.Count == weights.Count)
            {
                var allowed = Enumerable.Range(0, next.Count).Where(i => next[i] is 1 or 5).ToArray();
                int total = allowed.Sum(i => (int)weights[i]);
                if (total > 0)
                {
                    int roll = rng.Next(total);
                    foreach (int i in allowed)
                    {
                        roll -= (int)weights[i];
                        if (roll < 0) { mineSky = (uint)next[i]; break; }
                    }
                }
            }
            ScheduleMineForecast(frame, false);
            packets.Add(Update(frame, Comp(23, SceneWeather())));
        }
    }
}
