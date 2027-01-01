namespace Griffin.GameServer.Services.Darkov
{
    public sealed partial class DarkovRoom
    {
        [Flags]
        private enum StoryOption : byte
        {
            None = 0, Immune = 1, Stealth = 2, FastKill = 4, Magazine = 8, Stamina = 16, Light = 32
        }

        private StoryOption storyMode;
        private long nextStoryRead;
        private uint refreshStoryFrame;
        private const uint StoryDuration = 60 * TicksPerSecond;
        private bool StoryHas(StoryOption option) => (storyMode & option) != 0;
        private bool StoryStealth => StoryHas(StoryOption.Stealth);
        private bool Concealed => Camouflaged || StoryStealth;
        private bool FullStamina => StoryHas(StoryOption.Stamina);
        private bool FullMagazine => StoryHas(StoryOption.Magazine);

        // GM writes one complete per-UID snapshot by atomic rename. F00..F63 are
        // decimal masks. Read the older single-character presets on upgrade.
        private StoryOption ReadStorySetting()
        {
            if (Uid == 0 || Stage == 9002 || Preset != 0) return StoryOption.None;
            var root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrWhiteSpace(root)) return StoryOption.None;
            var file = Path.Combine(root, "GriffinServer", "darkov-story", $"{Uid}.mode");
            try
            {
                if (!File.Exists(file)) return StoryOption.None;
                using var input = new FileStream(file, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 1);
                if (input.Length == 1)
                    return input.ReadByte() switch
                    {
                        '1' => StoryOption.Immune | StoryOption.Stealth,
                        '2' => StoryOption.Immune | StoryOption.Stealth | StoryOption.FastKill,
                        _ => StoryOption.None
                    };
                if (input.Length != 3) return StoryOption.None;
                Span<byte> buf = stackalloc byte[3];
                input.ReadExactly(buf);
                int hi = buf[1] - '0', lo = buf[2] - '0';
                if (buf[0] != 'F' || hi is < 0 or > 6 || lo is < 0 or > 9 || hi * 10 + lo > 63)
                    return StoryOption.None;
                return (StoryOption)(hi * 10 + lo);
            }
            catch (IOException) { return StoryOption.None; }
            catch (UnauthorizedAccessException) { return StoryOption.None; }
        }

        private PbW StoryEntry(uint frame)
        {
            refreshStoryFrame = frame + StoryDuration - 10 * TicksPerSecond;
            return TimedEntry(DarkovCorpseDeploy.ArrivalBuff, frame, StoryDuration);
        }

        private static readonly uint[] StoryHeatAttrs = [1002, 5033, 5034, 8017];
        private void ResetStoryHeat(uint frame)
        {
            attrs[1002u] = attrs.GetValueOrDefault(5001u, 100000L);
            staminaFrac = 0;
            staminaExhausted = false;
            lastStaminaFrame = Math.Max(frame, lastStaminaFrame);
        }

        // Project a full magazine into room snapshots and shot replies. Leave the
        // real stack alone so disabling, death, extraction and weight use real rounds.
        private readonly Dictionary<uint,uint> storyCapacities = [];
        private readonly Dictionary<uint,uint> storyAmmo = [];
        private uint StoryAmmoType(DHero h) => FullMagazine
            ? storyAmmo.GetValueOrDefault(h.HeroId, h.Magazine is { Cfg: > 0 } mag ? mag.Cfg : h.AmmoCfg)
            : h.AmmoCfg;
        private DItem? DisplayMagazine(DHero h)
        {
            if (!FullMagazine) return h.Magazine;
            if (!storyCapacities.TryGetValue(h.HeroId, out uint capacity))
            {
                capacity = (uint)Math.Max(1L, GunOverrides(h).GetValueOrDefault(7004u, (long)EffectiveMagSize(h)));
                storyCapacities[h.HeroId] = capacity;
            }
            var view = h.Magazine?.Clone() ?? new DItem { Uid = h.WeaponUid };
            view.Cfg = StoryAmmoType(h);
            view.Count = capacity;
            return view;
        }

        private PbW MagazineUpdate(DHero h)
        {
            var entry = new PbW().V(1, h.HeroId);
            if (DisplayMagazine(h) is { Count: > 0 } mag) entry.M(2, mag.Write());
            return Comp(16, new PbW().M(1, entry));
        }

        private void SelectStoryAmmo(DHero h, uint cfg, uint frame, List<(ushort, byte[])> packets)
        {
            // Ignore an empty reload. For a deliberate change, require owned ammo.
            if (cfg != 0 && cfg / 10000 == 307 &&
                (cfg == h.Magazine?.Cfg || Profile.Bag.Any(s => s is {Count: > 0} && s.Cfg == cfg)))
                storyAmmo[h.HeroId] = cfg;
            packets.Add(Update(frame, Comp(12, BuildHeroAttrsComp(h)), MagazineUpdate(h)));
        }

        private void PollStory(uint frame, List<(ushort, byte[])> packets)
        {
            if (Uid == 0 && storyMode == StoryOption.None) return;
            StoryOption previous = storyMode;
            long now = Environment.TickCount64;
            if (now >= nextStoryRead)
            {
                storyMode = ReadStorySetting();
                nextStoryRead = now + 250;
            }
            StoryOption changed = previous ^ storyMode;
            bool cloakChanged = (changed & StoryOption.Stealth) != 0;
            bool ammoChanged = (changed & StoryOption.Magazine) != 0;
            bool refresh = StoryStealth && frame >= refreshStoryFrame;
            if (changed == 0 && !refresh) return;
            var parts = new List<PbW>();
            if (cloakChanged || refresh)
            {
                if (StoryStealth || camouflageUntil > frame)
                {
                    var entry = StoryStealth ? StoryEntry(frame)
                        : TimedEntry(DarkovCorpseDeploy.ArrivalBuff, frame, camouflageUntil - frame);
                    parts.Add(Comp(17, new PbW().M(13, entry)));
                }
                else parts.Add(Comp(18, new PbW().Packed(1, [DarkovCorpseDeploy.ArrivalBuff])));
                parts.Add(Comp(6, Attrs(CamouflageFlags)));
            }
            if ((changed & StoryOption.Immune) != 0) parts.Add(Comp(6, Attrs([8007u])));
            if ((changed & StoryOption.Stamina) != 0)
            {
                if (FullStamina) ResetStoryHeat(frame);
                else lastStaminaFrame = Math.Max(frame, lastStaminaFrame);
                parts.Add(Comp(6, Attrs(StoryHeatAttrs)));
            }
            if ((changed & StoryOption.Light) != 0) UpdateWeightState(frame, parts);
            if (ammoChanged)
            {
                storyCapacities.Clear();
                storyAmmo.Clear();
            }
            if (cloakChanged || ammoChanged)
                foreach (var h in roomHeroes)
                {
                    parts.Add(Comp(12, BuildHeroAttrsComp(h)));
                    if (ammoChanged) parts.Add(MagazineUpdate(h));
                }
            if (parts.Count > 0) packets.Add(Update(frame, parts.ToArray()));
        }
    }
}
