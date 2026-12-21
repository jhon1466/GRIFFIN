using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.Database.Repositories;
using Griffin.Database.Services;
using Serilog;
using static Griffin.Common.Proto.GunWeaponLite.Types;

namespace Griffin.GameServer.Services
{
    public sealed class GunService(
        IGunRepository gunRepository,
        IAccountService accountService,
        ITableService tableService) : IGunService
    {
        public void AddAllGuns(uint accountUid)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            List<GunData> gunData = tableService.GetTable<GunData>();

            var existingGunIds = new HashSet<uint>(account.Guns.Select(g => g.GunId));
            foreach (GunData gData in gunData.Where(d => d.Id != 0 && !existingGunIds.Contains(d.Id)))
            {
                GunEntity gun = CreateDefault(gData, level: 60);
                account.Guns.Add(gun);

                uint? defaultWeaponId = GetDefaultWeaponId(gData);
                if (defaultWeaponId is uint weaponId)
                {
                    WeaponEntity weapon = CreateDefaultWeapon(weaponId, gData.Id);
                    account.Weapons.Add(weapon);
                    gunRepository.SaveChanges();
                    gun.WeaponId = weapon.Id;

                    Log.Information("AddAllGuns: added gun {GunId} with weapon {WeaponId} (uid {WeaponUid}) for account {AccountUid}",
                        gData.Id, weapon.WeaponId, weapon.Id, accountUid);
                }
                else
                {
                    Log.Information("AddAllGuns: added gun {GunId} without default weapon for account {AccountUid}",
                        gData.Id, accountUid);
                }
            }

            gunRepository.SaveChanges();
        }

        public void Save() => gunRepository.SaveChanges();

        public GunEntity[] GetPlayerGuns(uint accountUid)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            return account.Guns.ToArray();
        }

        public void AddGun(uint accountUid, GunEntity gun)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            GunData? data = tableService.GetTable<GunData>().FirstOrDefault(d => d.Id == gun.GunId);

            account.Guns.Add(gun);

            uint defaultWeaponId = data is null ? 0 : GetDefaultWeaponId(data);
            gunRepository.SaveChanges();
            if (defaultWeaponId == 0)
                return; // no own weapon in the tables: no empty weapon (id 0) is made for her

            WeaponEntity weapon = CreateDefaultWeapon(defaultWeaponId, gun.GunId);
            account.Weapons.Add(weapon);
            gunRepository.SaveChanges();

            gun.WeaponId = weapon.Id;
            gunRepository.SaveChanges();
        }

        public bool RemoveGun(uint accountUid, GunEntity gun)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            if (!account.Guns.Remove(gun))
                return false;

            // The doll's weapons go back to the bag: left owned by a removed doll, adding the doll again made a second weapon
            // with the same owner and the weapon list showed the doll on both.
            foreach (WeaponEntity weapon in account.Weapons.Where(w => w.GunId == gun.GunId))
                weapon.GunId = 0;
            gunRepository.SaveChanges();
            return true;
        }

        /// <summary>
        /// A weapon belongs to a doll only if that doll is owned and carries it (GunEntity.WeaponId). Weapons left pointing to a doll that
        /// carries another one (from removing and adding a doll again) go back to the bag; a doll's carried weapon is marked as hers.
        /// </summary>
        public bool RepairWeaponOwners(uint accountUid)
        {
            var account = accountService.GetByUid(accountUid);
            if (account is null) return false;
            Dictionary<uint, GunEntity> guns = account.Guns.GroupBy(g => g.GunId).ToDictionary(g => g.Key, g => g.First());
            bool changed = false;
            foreach (WeaponEntity weapon in account.Weapons)
            {
                if (weapon.GunId != 0 && (!guns.TryGetValue(weapon.GunId, out GunEntity? owner) || owner.WeaponId != weapon.Id))
                {
                    weapon.GunId = 0;
                    changed = true;
                }
            }
            foreach (GunEntity gun in account.Guns)
            {
                if (gun.WeaponId != 0 && account.Weapons.FirstOrDefault(w => w.Id == gun.WeaponId) is { } carried && carried.GunId != gun.GunId)
                {
                    carried.GunId = gun.GunId;
                    changed = true;
                }
            }
            if (changed)
                gunRepository.SaveChanges();
            return changed;
        }

        public static GunEntity CreateDefault(GunData data, int level, uint grade = 6)
        {
            return new GunEntity
            {
                GunId = data.Id,
                Level = level,
                Exp = 120,
                Energy = 120,
                GunClass = ClassForLevel(level),
                CostumeId = data.GLMMIEHDLEG,
                CostumeParts = 0,
                Grade = grade,
                AuthLevel = 0,
                WeaponId = 0,
                IsGetPublicTalentSkillItem = false,
                IsAllTalentUnlock = false,
                Preset = 0,
                PresetId = 0,
                TalentResetNum = 0,
                PrivateTalentSkillItems = [0, 0, 0],
                PublicTalentSkillItems = [0, 0, 0],
                PublicTalentSkillItemsUid = [0, 0, 0],
                TalentTree = [],
                GunTalentConsume = [],
                LoveLevel = 1,
                LoveExp = 0,
                TimeCreated = DateTime.UtcNow,
            };
        }

        /// <summary>The lowest rank (GunClassData col 6 caps the level at 10 + 10 per rank) that allows the level, so a doll set to a level is not above the cap of its rank.</summary>
        public static uint ClassForLevel(int level) => (uint)Math.Clamp((level - 1) / 10, 1, 5);

        public static uint GetDefaultWeaponId(GunData data)
        {
            if (data.ILMACLKBCFF.Count > 0 && data.ILMACLKBCFF[0] != 0)
                return data.ILMACLKBCFF[0];
            if (data.WeaponPrivate.Count > 0 && data.WeaponPrivate[0] != 0)
                return data.WeaponPrivate[0];
            return 0;
        }

        public static WeaponEntity CreateDefaultWeapon(uint weaponId, uint gunId)
        {
            return new WeaponEntity
            {
                WeaponId = weaponId,
                Level = 1,
                CurExp = 0,
                BreakTimes = 1,
                GunId = gunId,
                Flags = 0,
                EquippedSkinId = 0,
                EquippedModIds = [],
                TimeCreated = DateTime.UtcNow,
            };
        }
    }

    public interface IGunService : IGameService
    {
        GunEntity[] GetPlayerGuns(uint accountUid);
        void AddGun(uint accountUid, GunEntity gun);
        bool RemoveGun(uint accountUid, GunEntity gun);
        bool RepairWeaponOwners(uint accountUid);
        void AddAllGuns(uint accountUid);

        /// <summary>Persists changes made to the tracked <see cref="GunEntity"/> instances (level, class, grade...).</summary>
        void Save();
    }
}
