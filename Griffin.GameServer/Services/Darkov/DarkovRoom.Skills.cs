using Serilog;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Raid-local survival and recovery. Client reports and the 20 Hz clock must never both grant a pulse.</summary>
    public sealed partial class DarkovRoom
    {
        private const uint FatalListener = 320030201, FatalShield = 320030202;
        private const uint Breath = 320030101, BreathLock = 320030103;
        private const uint QuietSteps = 320030602, FreeRoll = 320030702, AimDamage = 320020302;
        private readonly HashSet<uint> talentListeners = [];
        private readonly Dictionary<uint, uint> weaponOwners = [];
        private readonly Dictionary<uint, uint> weaponCallbacks = [];
        private readonly Dictionary<uint, uint> skillStacks = [];
        private readonly Dictionary<uint, uint> skillExpiry = [];
        private uint lastFirepowerPulse;
        private readonly Dictionary<uint, (long X, long Y, long Z)> combatPositions = [];
        private readonly Dictionary<uint, List<(uint AttrId, long Delta)>> skillModifiers = [];
        private readonly Dictionary<uint, uint> pulseDue = [];
        private uint lastActiveCast, lastActiveFrame;

        // SeasonTalentNode.f7 is a SKILL, not a buff. Follow f18 -> result type 6 -> f3[0].
        private static IEnumerable<uint> ListenerBuffs(uint skillId)
        {
            var skill = RawTables.ById("DarkovSkillConfigData").GetValueOrDefault(skillId);
            if (skill == null) yield break;
            foreach (string token in skill.Str(18).Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!token.StartsWith("2:", StringComparison.Ordinal) || !uint.TryParse(token.AsSpan(2), out uint id)) continue;
                var result = RawTables.ById("DarkovResultConfigData").GetValueOrDefault(id);
                if (result == null || result.U(2) != 6) continue;
                uint buff = (uint)result.Nums(3).FirstOrDefault();
                if (buff != 0 && RawTables.ById("DarkovBuffConfigData").ContainsKey(buff)) yield return buff;
            }
        }

        private void InitSkillListeners()
        {
            if (Preset != 0) return;
            foreach (var hero in roomHeroes)
            {
                var gun = RawTables.ById("DarkovGunConfigData").GetValueOrDefault(hero.WeaponCfg);
                uint skill = (uint)(gun?.U(60) ?? 0);
                if (skill == 0) continue;
                foreach (uint listener in ListenerBuffs(skill))
                {
                    weaponOwners.TryAdd(listener, hero.HeroId);
                    uint callback = (uint)RawTables.ById("DarkovBuffConfigData")[listener].U(16);
                    if (callback != 0) weaponCallbacks.TryAdd(callback, listener);
                }
            }
            if (Profile.SeasonTalents.Count == 0) return;
            foreach (var row in RawTables.Rows("SeasonTalentNodeData"))
            {
                if (row.U(6) != 2 || row.U(4) == 0 || Profile.SeasonTalents.GetValueOrDefault((uint)row.U(2)) != row.U(4)) continue;
                if (uint.TryParse(row.Str(7), out uint skill))
                    foreach (uint buff in ListenerBuffs(skill)) talentListeners.Add(buff);
            }
        }

        private bool HasTalent(uint listener) => talentListeners.Contains(listener);
        private bool IsSkillActive(uint id) => skillExpiry.ContainsKey(id);
        private static bool ManagedSkillBuff(uint id) => id is
            320020301 or 320020302 or 320020501 or 320030101 or 320030102 or 320030103
            or 320030201 or 320030202 or 320030203 or 320030301 or 320030302 or 320030501 or 320030502
            or 320030601 or 320030602 or 320030701 or 320030702 or 320030801
            or 310091101 or 310091201 or 310091301 or 331306021 or 331306081 or 331307011
            or 331306111 or 331306121 or 331306131 or 331306141 or 331306151 or 331306161
            or 331306171 or 331306181 or 331306182 or 331306191
            or 310341101 or 310341201 or 310341301 or 310561101 or 310561301
            or 310093102 or 310093202 or 310093302 or 310173102 or 310173202 or 310173302;

        private static uint BuffFrames(uint id, uint fallbackMs)
        {
            ulong ms = RawTables.ById("DarkovBuffConfigData").GetValueOrDefault(id)?.U(6) ?? 0;
            return (uint)(((ms == 0 ? fallbackMs : ms) + 49) / 50);
        }

        private static PbW SkillEntry(uint id, uint start, uint end, uint stacks = 1)
        {
            var detail = new PbW().V(2, end == 0 ? ulong.MaxValue : (end - start) * 50UL).V(4, start);
            if (end != 0) detail.V(5, end);
            return new PbW().V(1, id).V(2, stacks).M(3, detail.V(7, 1)).V(5, PlayerUnitId);
        }

        private long WithSkillModifiers(uint id, long value)
        {
            foreach (var list in skillModifiers.Values)
                foreach (var mod in list)
                    if (mod.AttrId == id)
                        value = id >= 8000 ? value | mod.Delta : value + mod.Delta;
            return value;
        }

        // Hero attribute deltas are carried by component 12. Keep zero-valued clears
        // explicit so a short-lived effect cannot survive a swap or a reconnect.
        private static readonly uint[] HeroSkillAttrs =
        [
            3004, 3005, 3023, 4001, 4002, 4020, 4021, 4022, 4023, 4024, 4030, 4031,
            5014, 5044, 5045, 5046, 5047, 5048, 5060, 6004, 6005, 6006, 6014, 7056, 7057, 7059
        ];
        private static bool IsHeroSkillAttr(uint id) => id is 5011 or 5012 || HeroSkillAttrs.Contains(id);

        private void PublishSkillAttrs(List<(uint AttrId, long Delta)> mods, List<PbW> comps)
        {
            if (mods.Count == 0) return;
            var player = new List<uint>();
            foreach (uint attr in mods.Select(m => m.AttrId).Distinct())
                if (IsHeroSkillAttr(attr))
                {
                    foreach (var hero in roomHeroes)
                        comps.Add(Comp(12, BuildHeroAttrsComp(hero, attr)));
                }
                else player.Add(attr);
            if (player.Count > 0) comps.Add(Comp(6, Attrs(player)));
        }

        private void StartSkillBuff(uint id, uint frame, List<PbW> comps, uint fallbackMs = 0, uint stacks = 1)
        {
            uint ticks = BuffFrames(id, fallbackMs);
            uint end = ticks == 0 ? 0 : frame + ticks;
            if (skillExpiry.TryGetValue(id, out uint previous) && previous == end && skillStacks.GetValueOrDefault(id) == stacks) return;
            skillExpiry[id] = end;
            skillStacks[id] = stacks;
            var mods = BuffAttrModifiers(id);
            if (RawTables.ById("DarkovBuffConfigData").TryGetValue(id, out var cfg))
                foreach (ulong effect in cfg.Nums(11))
                    if (RawTables.ById("DarkovAttrConfigData").TryGetValue(effect, out var attr) && attr.U(2) != 0)
                        mods.Add(((uint)attr.U(2), attr.I(3) * stacks));
            if (id == FatalShield) mods.Add((5055, 1)); // 220030202; 220030207 subtracts it on expiry.
            skillModifiers[id] = mods;
            comps.Add(Comp(17, new PbW().M(13, SkillEntry(id, frame, end, stacks))));
            PublishSkillAttrs(mods, comps);
        }

        private void StopSkillBuff(uint id, List<PbW>? comps)
        {
            if (!skillExpiry.Remove(id)) return;
            pulseDue.Remove(id);
            skillStacks.Remove(id);
            skillModifiers.Remove(id, out var mods);
            if (comps == null) return;
            if (mods != null) PublishSkillAttrs(mods, comps);
            comps.Add(Comp(18, new PbW().Packed(1, [id])));
        }

        private void RefreshQuietSteps(uint frame, List<PbW> comps)
        {
            if (!HasTalent(320030601)) return;
            long hp = attrs.GetValueOrDefault(1001u);
            if (hp > 0 && hp * 5 < attrs.GetValueOrDefault(3001u))
                StartSkillBuff(QuietSteps, frame, comps);
            else
                StopSkillBuff(QuietSteps, comps);
        }

        // Resolve the recovery item to its skill before looking up the payload. f4
        // on EsRecoverData is a cast time, unrelated to the amount recovered.
        private void ApplyRecovery(uint cfg, uint frame, List<PbW> comps)
        {
            uint skill = (uint)(RawTables.ById("EsRecoverData").GetValueOrDefault(cfg)?.U(3) ?? 0);
            if (skill == 0) return;
            var result = RawTables.ById("DarkovResultConfigData").GetValueOrDefault(200000001u + skill * 10);
            if (result == null) return;
            var args = result.Nums(3);
            if (args.Count < 2) return;
            switch (result.U(2))
            {
                case 3 when args[0] == 1023:
                    RestoreStability((long)args[1], comps);
                    break;
                case 3 when args[0] is 1003 or 1005:
                    uint stat = (uint)args[0];
                    long limit = attrs.GetValueOrDefault(stat == 1003 ? 5002u : 5004u, 100000);
                    attrs[stat] = Math.Clamp(attrs.GetValueOrDefault(stat) + (long)args[1], 0, limit);
                    comps.Add(Comp(6, Attrs([stat])));
                    break;
                case 4 when args[0] is 30500 or 30800:
                    HealPlayer(0, (int)(args[0] - 30000), frame, comps);
                    break;
                case 5:
                    HealPlayer((long)args[0] * 1000, 0, frame, comps);
                    break;
                case 6 when ManagedSkillBuff((uint)args[0]):
                    uint buff = (uint)args[0];
                    StartSkillBuff(buff, frame, comps);
                    if (buff == 331306021) pulseDue[buff] = frame + TicksPerSecond;
                    break;
            }
        }

        private void RestoreStability(long perMille, List<PbW> comps)
        {
            long current = attrs.GetValueOrDefault(1023u);
            long next = Math.Clamp(current + perMille, 0L, 1000L);
            if (next == current) return;
            attrs[1023] = next;
            comps.Add(Comp(6, Attrs([1023])));
        }

        private void HealPlayer(long fixedHp, int maxHpPerMille, uint frame, List<PbW> comps)
        {
            long hp = attrs.GetValueOrDefault(1001u), max = attrs.GetValueOrDefault(3001u);
            if (hp <= 0 || hp >= max || PlayerAttr(8001) != 0 || Finished) return;
            long bonus = Math.Max(0L, 1000L + PlayerAttr(2002));
            long gain = (long)Math.Min(max - hp, (fixedHp + (decimal)max * maxHpPerMille / 1000) * bonus / 1000);
            if (gain <= 0) return;
            attrs[1001] = hp + gain;
            comps.Add(Comp(6, Attrs([1001])));
            RefreshQuietSteps(frame, comps);
        }

        private void RebaseSkillClocks(uint frame)
        {
            foreach (var (id, end) in skillExpiry.ToArray())
                if (end != 0 && frame >= end) StopSkillBuff(id, null);
            // A new snapshot must not award healing for time spent disconnected.
            foreach (uint id in pulseDue.Keys.ToArray())
                if (pulseDue[id] <= frame) pulseDue[id] = frame + TicksPerSecond;
        }

        private void AdvanceSkillClocks(uint frame, List<(ushort, byte[])> packets)
        {
            if (pulseDue.Count == 0 && skillExpiry.Count == 0) return;
            if (pulseDue.Count != 0)
            {
                foreach (var (id, at) in pulseDue.ToArray())
                {
                    uint end = skillExpiry.GetValueOrDefault(id);
                    if (frame < at || (end != 0 && at > end)) continue;
                    if (pauseFlags.Count > 0) { pulseDue[id] = frame + TicksPerSecond; continue; }
                    var pulse = new List<PbW>();
                    // AdvanceTo calls at least once per second. An end-frame pulse precedes removal.
                    if (id == 331306182)
                    {
                        attrs[1003] = Math.Max(0L, attrs.GetValueOrDefault(1003u) - 5000);
                        pulse.Add(Comp(6, Attrs([1003])));
                    }
                    else if (id == Breath) HealPlayer(300, 0, at, pulse);
                    else HealPlayer(0, id == 331306021 ? 20 : 80, at, pulse);
                    if (pulse.Count > 0) packets.Add(Update(at, pulse.ToArray()));
                    pulseDue[id] = at + TicksPerSecond;
                    if (id == Breath && attrs.GetValueOrDefault(1001u) >= attrs.GetValueOrDefault(3001u))
                        pulseDue.Remove(id);
                }
            }
            if (skillExpiry.Count == 0) return;
            List<uint>? expired = null;
            foreach (var (id, end) in skillExpiry)
                if (end != 0 && end <= frame) (expired ??= []).Add(id);
            if (expired == null) return;
            foreach (uint id in expired)
            {
                uint end = skillExpiry[id];
                var comps = new List<PbW>();
                StopSkillBuff(id, comps);
                if (id == 331306181)
                {
                    StartSkillBuff(331306182, end, comps);
                    pulseDue[331306182] = end + TicksPerSecond;
                }
                packets.Add(Update(end, comps.ToArray()));
            }
        }

        // The equipped weapon registers the callback on one hero. Both of the
        // resulting effects are squad-wide in the captured component-12 deltas.
        private void WeaponCallback(uint skill, uint listener, uint frame, List<PbW> comps)
        {
            if (skill is not (1009311 or 1009321 or 1009331 or 1017311 or 1017321 or 1017331)) return;
            uint effect = listener + 1;
            if (!RawTables.ById("DarkovBuffConfigData").TryGetValue(effect, out var cfg)) return;
            uint max = (uint)cfg.U(7);
            if (max == 0) return;
            if (skill < 1010000)
            {
                // Explicit treatment callback only. The hot itself never adds a second stack.
                if (lastFirepowerPulse == frame && IsSkillActive(effect)) return;
                lastFirepowerPulse = frame;
                StartSkillBuff(effect, frame, comps, stacks: Math.Min(max, skillStacks.GetValueOrDefault(effect) + 1));
                return;
            }
            // Result type 16: effect, stacks per unit, radius in centimetres.
            var result = RawTables.ById("DarkovResultConfigData").GetValueOrDefault(effect - 100000000u);
            if (result == null || result.U(2) != 16) return;
            var args = result.Nums(3);
            if (args.Count < 3 || args[0] != effect) return;
            double radius = args[2];
            uint count = 0;
            foreach (var enemy in units.Values)
            {
                if (!enemy.Enemy || deadEnemies.Contains(enemy.Id)) continue;
                var pos = combatPositions.GetValueOrDefault(enemy.Id, (enemy.X, enemy.Y, enemy.Z));
                double dx = (double)pos.Item1 - playerPos.X, dy = (double)pos.Item2 - playerPos.Y, dz = (double)pos.Item3 - playerPos.Z;
                if (dx * dx + dy * dy + dz * dz > radius * radius) continue;
                if (++count == max) break;
            }
            if (count == 0) StopSkillBuff(effect, comps);
            else StartSkillBuff(effect, frame, comps, stacks: count);
        }

        private void HandlePlayerSkill(uint skill, uint frame, List<(ushort, byte[])> packets)
        {
            if (Finished || Suspended || skill == 0) return;
            var comps = new List<PbW>();
            // Only accept explicit aim/crit callbacks for a learned listener. Hit.f4 is a body part.
            if (weaponCallbacks.TryGetValue(skill, out uint listener)) WeaponCallback(skill, listener, frame, comps);
            else if (skill == 2002031 && HasTalent(320020301)) StartSkillBuff(AimDamage, frame, comps);
            else if (skill == 2002032 && HasTalent(320020301)) StopSkillBuff(AimDamage, comps);
            else if (skill == 2002051 && HasTalent(320020501))
            {
                long before = attrs.GetValueOrDefault(1005u);
                attrs[1005] = Math.Min(attrs.GetValueOrDefault(5004u, 100000), before + 1000);
                if (attrs[1005] != before) comps.Add(Comp(6, Attrs([1005])));
            }
            else if (RawTables.ById("DarkovSkillConfigData").TryGetValue(skill, out var row)
                && row.U(4) == 1 && row.U(20) == 1 && row.U(2) != 0)
            {
                if (lastActiveCast == skill && lastActiveFrame == frame) return;
                lastActiveCast = skill;
                lastActiveFrame = frame;
                if (HasTalent(320030801)) RestoreStability(100, comps);
                if (skill is 100911 or 100912 or 100913)
                {
                    uint buff = 310091101 + (skill - 100911) * 100;
                    foreach (uint old in new uint[] {310091101,310091201,310091301})
                        if (old != buff) StopSkillBuff(old, comps);
                    StartSkillBuff(buff, frame, comps, skill == 100911 ? 7000u : 10000u);
                    pulseDue[buff] = frame + TicksPerSecond;
                }
                else if (skill is 103411 or 103412 or 103413)
                {
                    uint buff = 310341101 + (skill - 103411) * 100;
                    foreach (uint old in new uint[] {310341101,310341201,310341301})
                        if (old != buff) StopSkillBuff(old, comps);
                    StartSkillBuff(buff, frame, comps);
                }
                else if (skill is 105611 or 105612 or 105613)
                {
                    StopSkillBuff(skill == 105613 ? 310561101u : 310561301u, comps);
                    StartSkillBuff(skill == 105613 ? 310561301u : 310561101u, frame, comps);
                }
            }
            if (comps.Count > 0) packets.Add(Update(frame, comps.ToArray()));
        }

        private void ApplyPlayerDamage(uint actor, long damage, List<(uint Id, long Delta)> deltas, uint frame,
            List<(ushort, byte[])> packets, PbMsg? bullet = null)
        {
            if (Finished || Suspended || PlayerInvulnerable(frame)) return;
            long oldHp = attrs.GetValueOrDefault(1001u);
            long oldStability = attrs.GetValueOrDefault(1023u);
            if (oldHp <= 0) return;
            decimal wearScale = 1m;
            bool raidHit = false;
            if (actor != 0 && actor != PlayerUnitId && units.TryGetValue(actor, out DUnit? attacker) && attacker.Enemy)
            {
                if (balance != null)
                {
                    raidHit = true;
                    uint now = Math.Max(frame, Frame);
                    if (activeTimedBuffs.Any(b => b.BuffId == 100009 && b.ExpireFrame > now))
                        return;

                    long hpLimit = Math.Max(1, attrs.GetValueOrDefault(3001u, oldHp));
                    // Consume HP and stability losses once. Keep other deltas, including positive effects.
                    long rawHp = Math.Max(0, damage), rawShield = 0;
                    foreach (var (id, delta) in deltas)
                    {
                        if (delta >= 0) continue;
                        if (id == 1001) rawHp = Math.Max(rawHp, -delta);
                        if (id == 1023) rawShield -= delta;
                    }
                    deltas.RemoveAll(p => p.Item2 < 0 && p.Item1 is 1001 or 1023);
                    var loss = balance.Limit(now, CombatRank(attacker), hpLimit, oldStability > 0,
                        bullet?.U(4) == 1, bullet == null, rawHp, rawShield);
                    damage = loss.Hp;
                    if (rawShield > 0) deltas.Add((1023, -Math.Min(oldStability, loss.Shield)));

                    decimal before = 1000m * rawHp + (decimal)hpLimit * rawShield;
                    decimal after = 1000m * Math.Min(oldHp, damage) + (decimal)hpLimit * Math.Min(oldStability, loss.Shield);
                    wearScale = before > 0 ? Math.Clamp(after / before, 0m, 1m) : 0m;
                    if (after <= 0 && deltas.Count == 0) return;
                }
                if (!raidHit || wearScale > 0) lastKillerCfg = attacker.Cfg;
            }

            var changed = new List<uint>{1001};
            var comps = new List<PbW>();
            // Hit.f3 and SkillHit.entry.f2 contain the final damage. DamageTakenRate is
            // sent to the client via state deltas; applying that multiplier again doubles it.
            attrs[1001] = Math.Max(0L, oldHp - Math.Max(0L, damage));
            foreach (var (id, delta) in deltas)
            {
                attrs[id] = attrs.GetValueOrDefault(id) + delta;
                changed.Add(id);
            }
            long maxHp = Math.Max(1L, attrs.GetValueOrDefault(3001u, oldHp));
            attrs[1001] = Math.Clamp(attrs[1001], 0L, maxHp);
            attrs[1023] = Math.Clamp(attrs.GetValueOrDefault(1023u), 0L, 1000L);
            bool broken = oldStability > 0 && attrs[1023] == 0;
            bool hurt = attrs[1001] < oldHp || attrs[1023] < oldStability;

            if (bullet != null && hurt && wearScale > 0)
            {
                int slot = bullet.U(4) == 1 ? 0 : 1;
                if (slot < Profile.Equip.Count && Profile.Equip[slot] is { HasDur: true, DurCur: > 0 } worn)
                {
                    long basis = bullet.U(10) != 0 ? (long)bullet.U(10) : bullet.I(3);
                    uint wear = (uint)Math.Clamp(Math.Floor(basis * 1.2459m * wearScale), 1m, uint.MaxValue);
                    worn.DurCur = worn.DurCur > wear ? worn.DurCur - wear : 0;
                    var entry = new PbW();
                    if (slot != 0) entry.V(1, (ulong)slot);
                    comps.Add(Comp(4, new PbW().M(1, entry.M(2, worn.Write()))));
                }
            }
            if (attrs[1001] == 0 && Preset == 0 && !cheatDeathUsed && HasTalent(FatalListener))
            {
                cheatDeathUsed = true;
                // 30200 uses current recovery power. Official 75,000 max HP with
                // +150 / +200 per mille recovers to 17,250 / 18,000 respectively.
                decimal power = Math.Max(0m, 1000m + PlayerAttr(2002));
                attrs[1001] = (long)Math.Clamp(maxHp * power / 5000m, 1m, Math.Max(1L, maxHp));
                attrs[1023] = Math.Min(1000L, attrs[1023] + 200);
                changed.Add(1023);
                StartSkillBuff(FatalShield, frame, comps, 3000);
                comps.Add(Comp(18, new PbW().Packed(1, [FatalListener])));
                Log.Information("Darkov: talent 2030401 triggered, HP {Hp}/{Max}, stability {Stability}, protection {Ticks} ticks.",
                    attrs[1001], maxHp, attrs[1023], skillExpiry[FatalShield] - frame);
            }
            else if (attrs[1001] == 0 && Preset == 0 && !cheatDeathUsed && Profile.GeneralTalents.Contains(101039u))
            {
                // The general talent promises survival only. Both talents share one charge.
                cheatDeathUsed = true;
                attrs[1001] = 1;
                shieldUntil = frame + 3 * TicksPerSecond;
                changed.AddRange(ShieldFlags);
                comps.Add(Comp(17, new PbW().M(13, SkillEntry(100009, frame, shieldUntil))));
            }
            if (hurt && attrs[1001] > 0)
            {
                if (HasTalent(Breath))
                {
                    StartSkillBuff(BreathLock, frame, comps, 10000);
                    pulseDue[Breath] = skillExpiry[BreathLock] + TicksPerSecond;
                }
                if (HasTalent(320030501)) StartSkillBuff(320030502, frame, comps, 2000);
                if (broken && HasTalent(320030701)) StartSkillBuff(FreeRoll, frame, comps, 3000);
                RefreshQuietSteps(frame, comps);
            }
            comps.Add(Comp(6, Attrs(changed.Distinct())));
            packets.Add(Update(frame, comps.ToArray()));
            if (attrs[1001] == 0) Finish(false, frame, packets);
        }
    }
}
