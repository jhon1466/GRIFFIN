using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Database.Entities;
using Griffin.Database.Services;
using Griffin.GameServer.Services;
using Griffin.GameServer.Services.Darkov;
using Griffin.Common.Table;
using Serilog;
using Griffin.Common.Manager;

namespace Griffin.GameServer.Handlers
{
    public sealed class LoginHandler(
        IGuildService guildService,
        IInventoryService inventoryService,
        IAccountService accountService,
        ITableService tableService,
        IResourceService resourceService,
        IProfileService profileService,
        IAccountStateService accountState,
        IProvisioningService provisioning,
        ILobbyProgressService lobbyProgress,
        IStaminaService staminaService,
        IPlayerLevelService playerLevel,
        IMonthCardService monthCards,
        IRewardService rewardService,
        IGunService gunService,
        IGuildWarService guildWar,
        ConnectionManager connections
        ) : LoginHandlerBase
    {
        public override void HandleLogin(CS_Login req, Connection connection)
        {
            var session = PlayerSessionManager.Instance.GetSession(req.Token);
            if (session == null)
            {
                Log.Warning("Invalid or expired token during login; closing {Id} so the client can re-authenticate.", connection.Id);
                connection.Close();
                return;
            }

            connection.Session = session;

            var account = accountService.GetByUid(session.Uid);
            if (account == null)
            {
                Log.Warning("Account not found for uid {Uid}; closing {Id}.", session.Uid, connection.Id);
                connection.Close();
                return;
            }

            connection.Account = account;

            // Evict any stale half-open main connection for the same account so GM pushes and room commits
            // target the active socket (secondary ChatNode / DarkovRoom sockets have Account == null and stay untouched).
            foreach (Connection stale in connections.Connections.Where(c => !ReferenceEquals(c, connection) && c.Account?.Uid == account.Uid).ToList())
            {
                Log.Information("Closing stale duplicate connection {OldId} for account {Uid} replaced by {NewId}.", stale.Id, account.Uid, connection.Id);
                try { stale.Close(); } catch { }
            }

            // The progression mode is per account: one with no characters yet is new and starts from zero; one that already played keeps
            // the complete account it had (veteran). Decided once and stored.
            bool? storedMode = accountState.Get<bool?>(account.Uid, FreshStartOptions.StateKey);
            bool freshAccount = storedMode ?? (account.Guns.Count == 0 && FreshStartOptions.NewAccountsFresh);
            if (storedMode is null)
            {
                // This is the first login, not a migration of an existing floor.
                if (freshAccount) lobbyProgress.InitializeNew(account.Uid);
                accountState.Set<bool?>(account.Uid, FreshStartOptions.StateKey, freshAccount);
            }
            FreshStartOptions.Remember(account.Uid, freshAccount);
            using IDisposable modeScope = FreshStartOptions.Enter(account.Uid);

            // if this is the first login, give player default guns
            // (this is not the correct place to do this, better to be done at tutorial login instead of normal, not implemented yet)
            if (account.Guns.Count == 0)
            {
                List<GunData> gunData = tableService.GetTable<GunData>();
                if (FreshStartOptions.IsEnabled)
                {
                    HashSet<uint> starterIds = FreshStartOptions.InitialGunIds.ToHashSet();
                    int initLv = (int)FreshStartOptions.InitialLevel;
                    foreach (GunData g in gunData.Where(gun => starterIds.Contains(gun.Id)))
                    {
                        inventoryService.Add<GunEntity>(account.Uid, GunService.CreateDefault(g, level: initLv, grade: 0));
                    }
                }
                else
                {
                    List<InitItemCsData> initItemData = tableService.GetTable<InitItemCsData>();
                    GunData[] defaultGuns = gunData.Where(gun => initItemData.Select(item => item.Id).Contains(gun.Id)).ToArray();

                    foreach (var defaultGunData in defaultGuns)
                    {
                        inventoryService.Add<GunEntity>(account.Uid, GunService.CreateDefault(defaultGunData, level: 1));
                    }
                }
            }

            gunService.RepairWeaponOwners(account.Uid);
            bool fresh = FreshStartOptions.IsEnabled;
            if (fresh)
            {
                playerLevel.EnsureInitialized(account.Uid);
                if (accountState.Get<bool?>(account.Uid, "fresh.starter-grade-reset.v1") != true)
                {
                    HashSet<uint> starterIds = FreshStartOptions.InitialGunIds.ToHashSet();
                    bool changed = false;
                    foreach (GunEntity g in gunService.GetPlayerGuns(account.Uid))
                    {
                        if (starterIds.Contains(g.GunId) && g.Grade == 6)
                        {
                            g.Grade = 0;
                            changed = true;
                        }
                    }
                    if (changed)
                        gunService.Save();
                    accountState.Set<bool?>(account.Uid, "fresh.starter-grade-reset.v1", true);
                }
            }
            uint commanderLevel = fresh ? playerLevel.GetLevel(account.Uid) : 60u;
            uint commanderExp = fresh ? playerLevel.GetExp(account.Uid) : 0u;

            SC_Login endgame_acc_scLogin = new()
            {
                User = new User
                {
                    Uid = account.Uid,
                    Name = fresh ? FreshStartOptions.InitialName : "griffin",
                    Level = commanderLevel,
                    // Level 60 is the cap (PlayerLevelData has 60 rows): the experience INSIDE the level is 0. The client reads level and
                    // exp of this message only (RolePublicCmdData); a missing exp left the experience bar and level checks undefined.
                    Exp = commanderExp,
                    Sex = fresh ? FreshStartOptions.InitialSex : Sex.Female,
                    Birthday = 101,
                    Portrait = fresh ? 21999u : 21089u, // avatar PlayerAvatarData
                    PortraitFrame = fresh ? 0u : 24164u, // frame HeadFrameData
                    Motto = "",
                    JKOCEOKNAOL = 0,
                    Title = fresh ? 25001u : 25000u,
                    Medal = fresh ? 22001u : 22010u,
                    MaxStage = fresh ? 10106u : 31065u,
                    AchievementLevel = fresh ? 1u : 16843009u,
                    CreatTime = 123213123,
                    GunNum = 55,
                    MonthCard = { },
                    NewMedal = { 22081, 22082, 22083, 22084 },
                    AchievementNum = { 73, 95, 120, 108, 78 },
                    Status = new User.Types.LoginStatus
                    {
                        Online = false,
                        LoginTime = 1780801750,
                        LogoutTime = 1780801908,
                        SyncTime = 1780802125,
                        Client = 0
                    },
                    Assistant = null,
                    // the real guild of the account (R-78); none until the player creates or joins one
                    GuildId = guildService.Of(account.Uid)?.Id ?? 0,
                    GuildName = guildService.Of(account.Uid)?.Name ?? string.Empty,
                    GuildNextJoinTime = 0,
                    BKIPIIMKNCF = 3,
                    JNLHINHBEIE = 4,
                    COGLOCMDFOH = false,
                    IDMOCOHNLDO = new User.Types.JMMLGEDCIGB() { JBMNHBBGAHP = true, OHPHNKCEGCM = 1162, GPJEDMDBIIJ = 40 },
                    NBGNEBFEPON = "",
                    DELPACHDBFG =
                    {
                
                    },
                    AGMEOHPHANG =
                    {
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 11044,
                           GunId = 4134104,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20116453, GunId = 7332824 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10112353, GunId = 7331055 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120115353, GunId = 7335814 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30111353, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10523,
                           GunId = 4134085,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20113453, GunId = 7332345 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10112353, GunId = 7231355 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120116353, GunId = 6315664 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30116353, GunId = 6313484 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10002,
                           GunId = 4132084,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20127453, GunId = 6312264 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10126353, GunId = 7331055 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120127353, GunId = 7335814 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30125353, GunId = 6313514 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 11038,
                           GunId = 4134104,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20117453, GunId = 7332824 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10115353, GunId = 7331055 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120117353, GunId = 7335814 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30115353, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 11044,
                           GunId = 0,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10333,
                           GunId = 0,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10333,
                           GunId = 0,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 0,
                           GunId = 0,
                           Mods = {}
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 0,
                           GunId = 0,
                           Mods = {}
                       }
                    },
                    MPDCKNHELFH = (POAMOPPDEJC)16,
                    KPGENCJDIFM =
                    {
                          false,
                          false,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true
                    },
                    OAIMENKAOEO = 25001,
                    OBMLMKKHBIA = new LAHOFDCJGEM()
                    {
                        NBONFIHFCBE =
                        {
                            1647247360,
                            1645478144,
                            1638859520,
                            1640563712,
                            1645678848,
                            1645744386,
                            1649742336,
                            1646723584,
                            1646724352,
                            1645413888,
                            1645545216,
                            1645611008,
                            1645807872,
                            1645873664,
                            1646136064,
                            1646201856,
                            1647447296,
                            1647513088,
                            1647578880,
                            1647710208,
                            1647841282,
                            1647907330,
                            1648300800,
                            1648366592
                        },
                        FJFCNNNPACN = 1335002,
                        ELANFNLJCFM = 1335101
                    },
                    DKCAABLJBND = new IHNPFJGBPJB()
                    {
                        FEPOFIOMNDB = 1780963200,
                        KKLABAKPAPI = 0.9f
                    },
                    HEEDJKIDCLI = new User.Types.KEKFMLHLAMN()
                    {
                        EPCCANNLACO = 26,
                        GPJEDMDBIIJ = 120
                    },
                    LPLPBLGJMEG = 0,
                    BPCOAAEMFIB = 2294,
                    HOLPILIHFIK = 0,
                    PMJNEPPFAKF = null
                },
                NormalGacha = 0,
                SimCombat = { },
                BroadcastSign = "",
                PrivateSign = "0",
                CliResCropty = "abcdefghabcdefgh",
                Status = UserStatus.StatusNormal,
                DzStatus = LIJEDJGNKBD.Types.Status.Normal,
                OFLLLHEJEDO = 8,
                JNJEOPFIHJP = true,
                DHMOAKCALLG = ""
            };

            SC_ActivityBackDailyRefresh scActivityBackDailyRefresh = new SC_ActivityBackDailyRefresh()
            {
                Info = new IGHEKKLGNLA()
                {
                    IAPDLJKLLNM = 1,
                    OpenTime = connection.GameClockSeconds() - 18800,
                    HNAKPBEGGFK = 3,
                    HPABIPEOBKN = connection.GameClockSeconds(),
                    IEHFGOMCBCN = false,
                    CJOINHJCPII = 0,
                    CheckinDone = false,
                    Version = 2,
                            ANGHCINLCJO = new OCLANMMGEGA()
                    {
                        Type = IFIMADGKJOO.Normal,
                        Level = 0,
                        LMNBPEBDCKG = { },
                        IMMBMDAPFEN = { },
                    },
                },
            };
            SC_Login scLogin = new SC_Login()
            {
                User = new User()
                {
                    Uid = 2225766,
                    Name = "kebjgw",
                    Level = 60,
                    Sex = Sex.Female,
                    Birthday = 101,
                    Portrait = 21999,
                    PortraitFrame = 0,
                    Motto = "",
                    JKOCEOKNAOL = 0,
                    Title = 23001,
                    Medal = 22001,
                    MaxStage = 10110,
                    AchievementLevel = 16843009,
                    CreatTime = 1703592104,
                    GunNum = 4,
                    MonthCard = { },
                    Status = new User.Types.LoginStatus()
                    {
                        Online = false,
                        LoginTime = 1779501594,
                        LogoutTime = 1779501613,
                        SyncTime = 1779501613,
                        Client = 0,
                    },
                    Assistant = null,
                    GuildId = 0,
                    GuildName = "",
                    GuildNextJoinTime = 0,
                    BKIPIIMKNCF = 0,
                    JNLHINHBEIE = 0,
                    COGLOCMDFOH = false,
                    IDMOCOHNLDO = new User.Types.JMMLGEDCIGB()
                    {
                        JBMNHBBGAHP = false,
                        OHPHNKCEGCM = 0,
                        GPJEDMDBIIJ = 0,
                    },
                    NBGNEBFEPON = "",
                    NewMedal = { 22023, 22020, 22019, 22022 },
                    AchievementNum = { 0, 7, 28, 79, 1 },
                    DELPACHDBFG = { },
                    Assistants = { },
                    AGMEOHPHANG =
                    {
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                    },
                    MPDCKNHELFH = (POAMOPPDEJC)16,
                    KPGENCJDIFM =
                    {
                        false,
                        false,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                    },
                    OAIMENKAOEO = 0,
                    OBMLMKKHBIA = new LAHOFDCJGEM()
                    {
                        NBONFIHFCBE = { },
                        FJFCNNNPACN = 1335001,
                        ELANFNLJCFM = 1335101,
                    },
                    DKCAABLJBND = null,
                    HEEDJKIDCLI = new User.Types.KEKFMLHLAMN()
                    {
                        EPCCANNLACO = 0,
                        GPJEDMDBIIJ = 0,
                    },
                    LPLPBLGJMEG = 0,
                    BPCOAAEMFIB = commanderLevel,
                    HOLPILIHFIK = 0,
                    PMJNEPPFAKF = null,
                },
                NormalGacha = 0,
                SimCombat = { },
                BroadcastSign = "",
                PrivateSign = "0",
                CliResCropty = "abcdefghabcdefgh",
                Status = UserStatus.StatusNormal,
                DzStatus = LIJEDJGNKBD.Types.Status.Normal,
                OFLLLHEJEDO = 8,
                JNJEOPFIHJP = true,
                DHMOAKCALLG = "",
            };

            //scLogin = PcapUtils.GetPacketFromPcap<SC_Login>(MsgId.MsgScLogin, PacketType.RESPONSE);

            // changes made in the player-card screens (name, avatar, frame, motto, sex, birthday, medal, title)
            profileService.ApplyTo(account.Uid, endgame_acc_scLogin.User);
            if (NameCardHandler.EquippedLobby(accountState, account.Uid) is { } lobbyCard)
                (endgame_acc_scLogin.User.GAACAOPBGKO ??= new()).BAJGPCCGEAK.AddRange(lobbyCard.BAJGPCCGEAK);
            // the number of characters shown on the player card is the one the account owns (it was the fixed 55 of the capture)
            endgame_acc_scLogin.User.GunNum = (uint)inventoryService.GetPlayerInventory<GunEntity>(account.Uid).Length;
            // The name card theme chosen with SetNameCardTheme (stored by PreferenceResponder) travels in User.theme_id.
            if (PreferenceResponder.Recall<CS_SetNameCardTheme>(accountState, account.Uid, "SetNameCardTheme") is { ThemeId: not 0 } theme)
                endgame_acc_scLogin.User.ThemeId = theme.ThemeId;

            // The mission handlers charge this same persisted type-resource balance. Returning a
            // capture's fixed value here makes the lobby show energy the server cannot spend.
            StaminaBalance stamina101 = staminaService.GetOrSeed(
                account.Uid, StaminaService.StartingValue, connection.GameClockSeconds());

            SC_Resource scResource = new()
            {
                Res = new Resource()
                {
                    ResourceEx =
                    {
                        0,
                        10555,
                        30919838,
                        0,
                        500,
                        1500,
                        240,
                        3,
                        167,
                        3,
                        260,
                        0,
                        253,
                        35520,
                        0,
                        0,
                        4725,
                        0,
                        0,
                        0,
                        0,
                        0,
                        1800,
                        0,
                        0,
                        12208280,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        1500,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        126,
                        0,
                        4758,
                        0,
                        161605,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        5,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0
                    },
                    StaminaTypeResource =
                    {
                        [101] = new()
                        {
                            RefreshTime = stamina101.RefreshTime,
                            Value = stamina101.Value
                        },
                        [102] = new()
                        {
                            RefreshTime = 1779163939,
                            Value = 3
                        },
                        [106] = new()
                        {
                            RefreshTime = 1779163939,
                            Value = 5
                        }
                    },

                    MonthCard =
                    {
                    },

                    OFHIHPPKKJP =
                    {
                        [261] = new JIDLNNFNGGF()
                        {
                            TsLimit = new POOPHBNGGBK()
                            {
                                ExpireTime = { 1730214970 }
                            }
                        }
                    }
                }
            };

            if (fresh)
            {
                while (scResource.Res.ResourceEx.Count <= 99)
                    scResource.Res.ResourceEx.Add(0);
                for (int idx = 0; idx < scResource.Res.ResourceEx.Count; idx++)
                    scResource.Res.ResourceEx[idx] = 0;

                foreach ((uint itemId, int amount) in FreshStartOptions.InitialResources)
                {
                    while (scResource.Res.ResourceEx.Count <= (int)itemId)
                        scResource.Res.ResourceEx.Add(0);
                    scResource.Res.ResourceEx[(int)itemId] = amount;
                }
            }
            else
            {
                scResource.Res.ResourceEx[1] = 123456789;
                scResource.Res.ResourceEx[10] = 123456789;
                scResource.Res.ResourceEx[12] = 123456789;
                scResource.Res.ResourceEx[45] = 123456789;
            }

            // Balances are persisted per account: a new account starts with the values above, afterwards the stored
            // balances (changed by shop, gacha...) are what the client sees.
            resourceService.SeedMissing(
                account.Uid,
                scResource.Res.ResourceEx.Select((amount, itemId) => new KeyValuePair<uint, int>((uint)itemId, amount)));

            List<(uint ItemId, uint Count)> monthCardDaily = monthCards.ApplyOnLogin(
                account.Uid,
                endgame_acc_scLogin.User,
                scResource.Res,
                connection.GameClockSeconds());
            foreach ((uint itemId, uint count) in monthCardDaily)
                rewardService.Grant(account.Uid, itemId, checked((int)count), []);

            resourceService.ApplyTo(account.Uid, scResource.Res);

            SC_Sync scSync = new SC_Sync()
            {
                Timestamp = connection.GameClockSeconds(),
                ActiveTime = 0,
            };
            SC_Record scRecord = new SC_Record()
            {
                Gacha = { },
                Exp = { true, true, true, true, true },
                Limit = { },
                Guarantee =
                {
                    { 1001, 79 },
                    { 1101, 79 },
                    { 2001, 70 },
                    { 3001, 80 },
                    { 4001, 50 },
                    { 4101, 50 },
                    { 5001, 70 },
                    { 6001, 80 },
                    { 7001, 80 },
                    { 8001, 70 },
                    { 9001, 80 },
                    { 10001, 70 },
                    { 11001, 80 },
                    { 12001, 70 },
                    { 13001, 80 },
                    { 14001, 70 },
                    { 15001, 80 },
                    { 16001, 70 },
                    { 17001, 80 },
                    { 18001, 70 },
                    { 19001, 80 },
                    { 20001, 70 },
                    { 21001, 80 },
                    { 22001, 70 },
                    { 23001, 80 },
                    { 24001, 70 },
                    { 25001, 80 },
                    { 26001, 70 },
                    { 27001, 80 },
                    { 28001, 70 },
                    { 29001, 80 },
                    { 30001, 70 },
                    { 31001, 80 },
                    { 32001, 70 },
                    { 33001, 80 },
                    { 34001, 70 },
                    { 35001, 80 },
                    { 36001, 70 },
                    { 37001, 80 },
                    { 38001, 70 },
                    { 39001, 80 },
                    { 40001, 70 },
                    { 41001, 80 },
                    { 42001, 70 },
                    { 43001, 80 },
                    { 44001, 70 },
                    { 45001, 80 },
                    { 46001, 70 },
                    { 47001, 80 },
                    { 48001, 70 },
                    { 49001, 80 },
                    { 50001, 70 },
                    { 51001, 80 },
                    { 52001, 70 },
                    { 53001, 80 },
                    { 54001, 70 },
                    { 55001, 80 },
                    { 56001, 70 },
                    { 57001, 80 },
                    { 58001, 70 },
                    { 59001, 80 },
                    { 60001, 70 },
                    { 61001, 80 },
                    { 62001, 70 },
                    { 63001, 80 },
                    { 64001, 70 },
                    { 65001, 80 },
                    { 66001, 70 },
                    { 67001, 80 },
                    { 68001, 70 },
                    { 69001, 80 },
                    { 70001, 70 },
                    { 71001, 80 },
                    { 72001, 70 },
                    { 73001, 80 },
                    { 74001, 70 },
                    { 75001, 80 },
                    { 76001, 70 },
                    { 77001, 80 },
                    { 78001, 70 },
                    { 79001, 80 },
                    { 80001, 70 },
                    { 81001, 80 },
                    { 82001, 70 },
                    { 83001, 80 },
                    { 84001, 70 },
                    { 85001, 80 },
                    { 86001, 70 },
                    { 87001, 80 },
                    { 88001, 70 },
                    { 90001, 80 },
                    { 90011, 80 },
                    { 90021, 80 },
                    { 90031, 80 },
                    { 91001, 70 },
                    { 91011, 70 },
                    { 91021, 70 },
                    { 91031, 70 },
                    { 98001, 100 },
                    { 100001, 80 },
                    { 101001, 70 },
                    { 102001, 80 },
                    { 103001, 70 },
                    { 104001, 80 },
                    { 105001, 70 },
                    { 106001, 80 },
                    { 107001, 70 },
                    { 108001, 80 },
                    { 109001, 70 },
                    { 110001, 80 },
                    { 111001, 70 },
                    { 112001, 80 },
                    { 113001, 70 },
                    { 114001, 80 },
                    { 115001, 70 },
                    { 116001, 80 },
                    { 117001, 70 },
                    { 118001, 80 },
                    { 119001, 70 },
                    { 120001, 80 },
                    { 121001, 70 },
                    { 122001, 80 },
                    { 123001, 70 },
                    { 124001, 80 },
                    { 125001, 70 },
                    { 126001, 80 },
                    { 127001, 70 },
                    { 128001, 80 },
                    { 129001, 70 },
                    { 130001, 80 },
                    { 131001, 70 },
                    { 132001, 80 },
                    { 133001, 70 },
                    { 134001, 80 },
                    { 135001, 70 },
                    { 136001, 80 },
                    { 137001, 70 },
                    { 138001, 80 },
                    { 139001, 70 },
                    { 140001, 80 },
                    { 141001, 70 },
                    { 142001, 80 },
                    { 143001, 70 },
                    { 144001, 80 },
                    { 145001, 70 },
                    { 146001, 80 },
                    { 147001, 70 },
                    { 148001, 80 },
                    { 149001, 70 },
                    { 150001, 80 },
                    { 151001, 70 },
                    { 152001, 80 },
                    { 153001, 70 },
                    { 154001, 80 },
                    { 155001, 70 },
                    { 156001, 80 },
                    { 157001, 70 },
                    { 158001, 80 },
                    { 159001, 70 },
                    { 160001, 80 },
                    { 161001, 70 },
                    { 162001, 80 },
                    { 163001, 70 },
                    { 164001, 80 },
                    { 165001, 70 },
                    { 166001, 80 },
                    { 167001, 70 },
                    { 168001, 80 },
                    { 169001, 70 },
                    { 170001, 80 },
                    { 171001, 70 },
                    { 172001, 80 },
                    { 173001, 70 },
                    { 174001, 80 },
                    { 175001, 70 },
                    { 176001, 80 },
                    { 177001, 70 },
                    { 178001, 80 },
                    { 179001, 70 },
                    { 180001, 80 },
                    { 181001, 70 },
                    { 182001, 80 },
                    { 183001, 70 },
                    { 184001, 80 },
                    { 185001, 70 },
                    { 186001, 80 },
                    { 187001, 70 },
                    { 188001, 100 },
                    { 189001, 80 },
                    { 190001, 70 },
                    { 191001, 80 },
                    { 192001, 70 },
                    { 193001, 80 },
                    { 194001, 70 },
                    { 195001, 80 },
                    { 196001, 70 },
                    { 197001, 80 },
                    { 198001, 70 },
                    { 199001, 80 },
                    { 200001, 70 },
                    { 201001, 80 },
                    { 202001, 70 },
                    { 203001, 80 },
                    { 204001, 70 },
                    { 205001, 80 },
                    { 206001, 70 },
                    { 207001, 80 },
                    { 208001, 70 },
                    { 209001, 80 },
                    { 210001, 70 },
                    { 211001, 80 },
                    { 212001, 70 },
                    { 213001, 80 },
                    { 214001, 70 },
                    { 215001, 80 },
                    { 216001, 70 },
                    { 217001, 80 },
                    { 218001, 70 },
                    { 219001, 80 },
                    { 220001, 70 },
                    { 221001, 100 },
                    { 222001, 80 },
                    { 223001, 70 },
                    { 224001, 80 },
                    { 225001, 70 },
                    { 226001, 80 },
                    { 227001, 70 },
                    { 228001, 80 },
                    { 229001, 70 },
                    { 230001, 80 },
                    { 231001, 70 },
                    { 232001, 80 },
                    { 233001, 70 },
                    { 234001, 80 },
                    { 235001, 70 },
                    { 236001, 80 },
                    { 237001, 70 },
                    { 238001, 80 },
                    { 239001, 70 },
                },
                OBJIBOMKEKD = 1,
                NJHKLBALAJA =
                {
                    { 4101, new RecordRoomDetail() { DetailIdx = 1027, State = false } },
                },
            };
            SC_DarkZoneStep1RoomBasicInfo scDarkZoneStep1RoomBasicInfo = new SC_DarkZoneStep1RoomBasicInfo()
            {
                Room = new DarkZoneRoom()
                {
                    RoomStcId = 0,
                    RoomId = 0,
                    MapId = 0,
                    QuestId = 0,
                    DzType = 0,
                    GroupId = 0,
                },
                RecnnFuncType = SC_DarkZoneStep1RoomBasicInfo.Types.RecnnFuncType.Enable,
                OEPFKCENLIK = null,
            };
            SC_HotfixNoticeSync scHotfixNoticeSync = new SC_HotfixNoticeSync()
            {
                MGDPMAGKADP =
                {
                    {
                        1,
                        new NNAJHDNAMOB()
                        {
                            Id = 1,
                            BeginTime = 1774266600,
                            FGBHHHIHBPO = 10,
                            KNENOHBINPG = 0,
                        }
                    },
                    {
                        2,
                        new NNAJHDNAMOB()
                        {
                            Id = 2,
                            BeginTime = 1774266900,
                            FGBHHHIHBPO = 5,
                            KNENOHBINPG = 0,
                        }
                    },
                    {
                        3,
                        new NNAJHDNAMOB()
                        {
                            Id = 3,
                            BeginTime = 1774267140,
                            FGBHHHIHBPO = 1,
                            KNENOHBINPG = 0,
                        }
                    },
                },
            };


            // Pull counters of the banners the account has used (client: Record.Limit = pulls made, used by the pull-limit text, and Record.Guarantee = pulls
            // left until the guaranteed 5-star, the number the banner shows). Before this the counters restarted at every login.
            foreach (GachaData banner in tableService.GetTable<GachaData>())
            {
                // A banner never pulled counts its whole pity (the banner showed "0 pulls to the guaranteed orange" because only used banners had an entry; A-100)
                GachaPity? pity = accountState.Get<GachaPity>(account.Uid, $"gacha.pity.{banner.Id}");
                if (pity is { Total: > 0 })
                    scRecord.Limit[banner.Id] = (uint)pity.Total;
                if (banner.SsrTimes > 0)
                    scRecord.Guarantee[banner.Id] = (uint)Math.Max(0, (int)banner.SsrTimes - (pity?.SinceSsr ?? 0));
                // the rate-up the player picked (CS_GachaSelectUp) travels in Record field 8, banner -> {item, true}, as the official sends it
                // (capture: 1001 -> 10493): it was saved but never sent, so after a restart the banner showed its default pick again (R-119)
                uint picked = accountState.Get<uint>(account.Uid, $"gacha.select.{banner.Id}");
                if (picked != 0)
                    scRecord.NJHKLBALAJA[banner.Id] = new RecordRoomDetail { DetailIdx = picked, State = true };
            }

            // the "0/260" of the standard banner and whether its doll was already picked (GachaOptional)
            scRecord.OBJIBOMKEKD = GachaOptional.StandardPulls(accountState, tableService, account.Uid);
            while (scRecord.Exp.Count < 6)
                scRecord.Exp.Add(true);
            scRecord.Exp[5] = GachaOptional.Claimed(accountState, account.Uid);

            SC_GuildWarPhaseUpdateV2? phase = null;
            if (guildWar.Plan() is { } warPlan && guildWar.Phase() is { } warPhase)
            {
                // The lobby needs an active guild war phase before it will request guild data.
                phase = new SC_GuildWarPhaseUpdateV2
                {
                    EPCCANNLACO = warPlan.Id,
                    PhaseId = warPhase.Id,
                };
            }

            SendLoginResponses(connection, req, endgame_acc_scLogin, scResource, scSync,
                scRecord, scDarkZoneStep1RoomBasicInfo, scHotfixNoticeSync, phase);
        }

        internal static void SendLoginResponses(Connection connection, CS_Login request, SC_Login login,
            SC_Resource resource, SC_Sync sync, SC_Record record, SC_DarkZoneStep1RoomBasicInfo darkZone,
            SC_HotfixNoticeSync hotfix, SC_GuildWarPhaseUpdateV2? phase)
        {
            // Android 4.0.5137: all ten reconnects in the captures use 10100 on the
            // original request sequence. Only the three cold logins use 10002.
            const uint Android = 1;
            bool resume = request.Platform == Android && request.Reconnect;
            bool resumingRoom = resume && connection.Account is { } account
                && DarkovRooms.Active.TryGetValue(account.Uid, out var room) && !room.Finished;
            Log.Information("Login response platform={Platform} reconnect={Reconnect} reply={Reply} activeRoom={ActiveRoom}",
                request.Platform, request.Reconnect, resume ? nameof(SC_ReLogin) : nameof(SC_Login), resumingRoom);

            connection.Send(new SC_RecordStatisticUpdate { CHEOLEADCCB = 1, MDAIIFCGJMO = 1 });
            var social = new SC_GetGamePlayStatus
            {
                CMOBODHPHOC = new LFBPPCEEHFH { SocialBrief = new HIFMACANJNL() }
            };
            List<IMessage> bundle = [];
            if (phase is not null)
                bundle.Add(phase);

            // No fabricated SC_ActivityBackDailyRefresh: an open return event changes the lobby scene.
            if (resume)
            {
                // SC_ReLogin deliberately has fewer fields than SC_Login. Populate it
                // from this account after profile, inventory and progression updates.
                bundle.Add(social);
                var reply = new SC_ReLogin
                {
                    User = login.User,
                    NormalGacha = login.NormalGacha,
                    BroadcastSign = login.BroadcastSign,
                    PrivateSign = login.PrivateSign,
                    Status = login.Status,
                };
                reply.SimCombat.Add(login.SimCombat);
                bundle.Add(reply);
            }
            else
            {
                bundle.Add(login);
            }

            bundle.Add(resource);
            bundle.Add(sync);
            if (!resume)
            {
                bundle.Add(Counter(40011, 8));
                bundle.Add(Counter(1581, 8));
            }
            bundle.Add(record);
            // A live Darkov room is restored by 26060/26061. In the four captured
            // room resumes the login bundle omits the empty 20029 room announcement.
            if (!resumingRoom)
                bundle.Add(darkZone);
            bundle.Add(hotfix);
            connection.SendAutoEncrypted(bundle.ToArray());

            connection.Send(new SC_GetGamePlayStatus
            {
                CMOBODHPHOC = new LFBPPCEEHFH
                {
                    NrtPvpBrief = new OILOODNPDEK
                    {
                        MMHJJHLFCPA = new NrtPvpSeason
                        {
                            LevelType = 1,
                            SeasonId = 30034,
                            LastSeasonId = 20137
                        }
                    }
                }
            });

            var moment = new SC_MomentFetch();
            if (resume)
            {
                // Unsolicited social data belongs to sequence 0, not the login request.
                connection.SendBackgroundPush(moment);
            }
            else
            {
                connection.SendEncrypted(0, Counter(1321, 0), social);
                connection.Send(moment);
            }

            static SC_PlayerStatusCounterSync Counter(uint id, uint count) => new()
            {
                Num = count,
                Watchers = { new PELLFAAPKOL { SystemId = 63, UniqueId = id } }
            };
        }
    }
}
