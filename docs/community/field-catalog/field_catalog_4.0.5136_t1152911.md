# 字段需求目录（客户端 CN 4.0.5136 / STC 表 1152911）

> 本文由 `GF2服务端缺失功能与字段需求报告_20261111.txt` 机器重整而来，每条保留原始消息号、名称、请求/响应字段说明。
> 版本：PC 客户端 4.0.5136 · 表版本 1152911 · 协议消息总数 1020(CS) / 2294(SC)

| 功能族 | 缺失条数 |
|---|---|
| Lounge | 15 |
| Rouge | 14 |
| Kitty | 12 |
| Get | 11 |
| Sand | 11 |
| Guild | 10 |
| Mod | 9 |
| Dorm | 9 |
| Client | 9 |
| Monopoly | 7 |
| Theme | 6 |
| Activity | 6 |
| Battle | 6 |
| Support | 6 |
| Rich | 6 |
| Take | 5 |
| Geopolitical | 5 |
| Afk | 5 |
| Difficult | 4 |
| Set | 4 |
| Store | 4 |
| Uav | 4 |
| Unlock | 4 |
| Tps | 4 |
| Shootspace | 4 |
| Love | 4 |
| Other | 3 |
| Social | 3 |
| Gun | 3 |
| Moment | 3 |
| Mini | 3 |
| Dark | 3 |
| Jigsaw | 3 |
| Operation | 3 |
| Lobby | 3 |
| Dev | 2 |
| Test | 2 |
| LeaderBoard | 2 |
| Use | 2 |
| Common | 2 |
| Multi | 2 |
| Add | 2 |
| Inspiration | 2 |
| Bingo | 2 |
| Open | 2 |
| Event | 2 |
| Geopolitic | 2 |
| Geo | 2 |
| Newbee | 2 |
| Pazzle | 2 |
| Gain | 2 |
| Change | 2 |
| Free | 2 |
| Async | 2 |
| Heart | 1 |
| Gm | 1 |
| Init | 1 |
| Cdk | 1 |
| Preface | 1 |
| Group | 1 |
| Raid | 1 |
| Broadcast | 1 |
| Assistant | 1 |
| Display | 1 |
| RealRanking | 1 |
| Delete | 1 |
| Update | 1 |
| Third | 1 |
| Quest | 1 |
| Back | 1 |
| Npcs | 1 |
| Npc | 1 |
| Lock | 1 |
| Resource | 1 |
| Achievement | 1 |
| Nrt | 1 |
| Pvp | 1 |
| Active | 1 |
| Cancel | 1 |
| Exchange | 1 |
| Refresh | 1 |
| Confirm | 1 |
| Treasure | 1 |
| Dismantle | 1 |
| Naming | 1 |
| Online | 1 |
| Enter | 1 |
| Interact | 1 |
| Leave | 1 |
| Join | 1 |
| Time | 1 |
| Ex | 1 |
| Formation | 1 |

**合计 288 条**

## Lounge（15 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12000 | `CS_Lounge` | (空消息) | (proto 中无定义) |
| 12008 | `CS_LoungeDatingAction` | (空消息) | (proto 中无定义) |
| 12010 | `CS_LoungeSendLetter` | (空消息) | (proto 中无定义) |
| 12013 | `CS_LoungeTouch` | (空消息) | (proto 中无定义) |
| 12015 | `CS_LoungeStartAction` | (空消息) | (proto 中无定义) |
| 12017 | `CS_LoungePlaceFurniture` | (空消息) | (proto 中无定义) |
| 12020 | `CS_LoungeGetFurnitures` | (空消息) | (proto 中无定义) |
| 12022 | `CS_LoungeInviteLeave` | (空消息) | (proto 中无定义) |
| 12024 | `CS_LoungeMark` | (空消息) | (proto 中无定义) |
| 12029 | `CS_LoungeGetGiftTask` | (空消息) | (proto 中无定义) |
| 12031 | `CS_LoungeDatingGift` | (空消息) | (proto 中无定义) |
| 12033 | `CS_LoungeInviteState` | (空消息) | (proto 中无定义) |
| 12036 | `CS_LoungeChangeClothes` | (空消息) | (proto 中无定义) |
| 12038 | `CS_LoungeInteraction` | (空消息) | (proto 中无定义) |
| 12040 | `CS_LoungeUnlockRoom` | (空消息) | (proto 中无定义) |

## Rouge（14 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21720 | `CS_RougeMapSync` | (空消息) | (proto 中无定义) |
| 21725 | `CS_RougeSelectNodeChoose` | (空消息) | (proto 中无定义) |
| 21727 | `CS_RougeSupplyNodeChoose` | (空消息) | (proto 中无定义) |
| 21729 | `CS_RougeBattleNodeChoose` | (空消息) | (proto 中无定义) |
| 21731 | `CS_RougeShopNodeChoose` | (空消息) | (proto 中无定义) |
| 21733 | `CS_RougeGetReward` | (空消息) | (proto 中无定义) |
| 21736 | `CS_RougeChooseChipReward` | (空消息) | (proto 中无定义) |
| 21739 | `CS_RougeEnterNode` | (空消息) | (proto 中无定义) |
| 21741 | `CS_RougeExitNode` | (空消息) | (proto 中无定义) |
| 21743 | `CS_RougeGameReward` | (空消息) | (proto 中无定义) |
| 21744 | `CS_RougeStartMap` | (空消息) | (proto 中无定义) |
| 23107 | `CS_RougeNodeOpen` | uint32 id = 1;; uint32 plan_id = 2; | ODFMONHCBIO GCMADDJNGMI = 1;; uint32 plan_id = 2; |
| 23109 | `CS_RougeNodeInteract` | uint32 id = 1;; uint32 LJJEFHEDHLB = 2;; uint32 KBJHHBCEPLB = 3;; uint32 plan_id = 4; | ODFMONHCBIO GCMADDJNGMI = 1;; uint32 plan_id = 2; |
| 23123 | `CS_RougeNodePreview` | uint32 id = 1;; uint32 plan_id = 2; | ODFMONHCBIO GCMADDJNGMI = 1;; uint32 plan_id = 2; |

## Kitty（12 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 23130 | `CS_KittyCafeInfo` | uint32 theme_id = 1; | uint32 theme_id = 1;; NPJAMJCBFHJ info = 2; |
| 23132 | `CS_KittyCafeMakeCoffee` | uint32 theme_id = 1;; uint32 npc_id = 2; | uint32 theme_id = 1;; uint32 npc_id = 2; |
| 23134 | `CS_KittyCafeUnlockCat` | uint32 theme_id = 1;; uint32 NPBMHHBMDOB = 2;; repeated int32 items = 3; | uint32 theme_id = 1;; uint32 IAJBKCDNMHP = 2; |
| 23136 | `CS_KittyCafeSetStaff` | uint32 theme_id = 1;; repeated uint32 JGDCACENMLA = 2; | uint32 theme_id = 1;; repeated uint32 JGDCACENMLA = 2; |
| 23140 | `CS_KittyCafe2Info` | uint32 theme_id = 1; | uint32 theme_id = 1;; CEPAACNIEFJ info = 2; |
| 23142 | `CS_KittyCafe2UnlockCat` | uint32 theme_id = 1;; uint32 NPBMHHBMDOB = 2; | uint32 theme_id = 1;; uint32 IAJBKCDNMHP = 2; |
| 23144 | `CS_KittyCafe2SetStaff` | uint32 theme_id = 1;; map<uint32, uint32> PHBAIKNKJHD = 2; | uint32 theme_id = 1;; map<uint32, uint32> PHBAIKNKJHD = 2; |
| 23147 | `CS_KittyCafe2SettleLevel` | uint32 theme_id = 1;; uint32 MCKEKMMKFFA = 2;; repeated uint32 GELKILFIPIJ = 3;; map<uint32, GADPAFDKNBH> OELCKIGPJMB = 4; | uint32 theme_id = 1;; uint32 MCKEKMMKFFA = 2;; repeated uint32 EPLMNDJKKMP = 3; |
| 23149 | `CS_KittyCafe2CollectionReward` | uint32 theme_id = 1;; repeated uint32 BBLDGAPOFBO = 2; | uint32 theme_id = 1;; map<uint32, bool> OEPHLBHMBCM = 2;; map<uint32, uint32> LKKDJMINFOG = 3; |
| 23152 | `CS_KittyCafe2SettleDailyLevel` | uint32 theme_id = 1;; uint32 CAMJNNMNMMG = 2;; repeated uint32 OELCKIGPJMB = 3;; double DIIMKPBOHAF = 4; | uint32 theme_id = 1; |
| 23154 | `CS_KittyCafe2AllCollectionReward` | uint32 theme_id = 1; | uint32 theme_id = 1; |
| 23163 | `CS_KittyCafe2InterfaceWithCat` | uint32 theme_id = 1;; uint32 NPBMHHBMDOB = 2; | uint32 theme_id = 1;; uint32 NPBMHHBMDOB = 2;; int64 INIGCPPONHP = 3;; map<uint32, uint32> rewards = 4; |

## Get（11 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10159 | `CS_GetCareRewards` | uint32 reward_id = 1; | uint32 reward_id = 1; |
| 10485 | `CS_GetGachaOptionalReward` | uint32 id = 1; | uint32 id = 1; |
| 10927 | `CS_GetAvgRewards` | uint32 avg_id = 1; | uint32 avg_id = 1;; map<uint32, uint32> rewards = 2; |
| 11715 | `CS_GetRobotChat` | (空消息) | RobotChats robot_chat = 1; |
| 12302 | `CS_GetBattlepassReward` | BattlepassType type = 1;; uint32 reward_level = 2;; BpRewardGetType reward_type = 4;; map<uint32, JMAEFBJLBAC> OOHCIIFGABF = 5;; map<uint32, JMAEFBJLBAC> EDKCBGOCEGB = 6; | BattlepassType type = 1;; uint32 reward_level = 2;; uint32 left_reward_num = 4;; BpRewardGetType reward_type = 5; |
| 12331 | `CS_GetBattlepassInfoTimeLimit` | (空消息) | Battlepass battlepass = 1;; int64 share_expire = 2 [deprecated = true]; |
| 12333 | `CS_GetBattlepassRewardTimeLimit` | BattlepassType type = 1;; uint32 reward_level = 2;; BpRewardGetType reward_type = 4;; map<uint32, JMAEFBJLBAC> OOHCIIFGABF = 5;; map<uint32, JMAEFBJLBAC> EDKCBGOCEGB = 6; | BattlepassType type = 1;; uint32 reward_level = 2;; uint32 left_reward_num = 4;; BpRewardGetType reward_type = 5; |
| 12556 | `CS_GetMiniGameInfo` | uint32 id = 1; | NIPCKNMLFAK DMANPLMCCPG = 1;; map<uint32, CIPEIDNGGEJ> DAJJGHEKODD = 2; |
| 12572 | `CS_GetDispatchReward` | uint32 id = 1;; uint32 task_id = 2;; int32 index = 3; | Store task = 1; |
| 21701 | `CS_GetGradeInfo` | (空消息) | (proto 中无定义) |
| 22210 | `CS_GetDungeonInfo` | option deprecated = true;; uint32 theme_id = 1;; uint32 OHPHNKCEGCM = 2; | option deprecated = true;; NDAENPPJNIB KPDINJGFBDG = 1; |

## Sand（11 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21400 | `CS_SandBoxInfo` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; BGHIBIHAHGM info = 1 [deprecated = true]; |
| 21402 | `CS_SandBoxSetContract` | option deprecated = true;; uint32 theme_id = 1;; repeated uint32 GGOLBAILKIO = 2;; uint32 LBNHBMFFFJI = 3; | option deprecated = true;; repeated uint32 GGOLBAILKIO = 1 [deprecated = true];; uint32 LBNHBMFFFJI = 2;; int64 end_time = 3 [deprecated = true];; OperationPlan PCNAGEAAFIJ = 4; |
| 21404 | `CS_SandBoxOccupyGrid` | option deprecated = true;; uint32 theme_id = 1;; repeated uint32 LBNHBMFFFJI = 2; | option deprecated = true;; uint32 theme_id = 1;; repeated uint32 LBNHBMFFFJI = 2; |
| 21406 | `CS_SandBoxTicketMove` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2;; repeated uint32 KAONDFBDDLD = 3; | option deprecated = true;; uint32 theme_id = 1;; repeated FAKJNAIKMGJ KAONDFBDDLD = 2;;     message EMCAKNNGKEN {;     enum NEIDFFCOMKP {;     message NPNAPNLOPCC {;     message KFOJEKJENEI {;     message LLJNKJJLEPL { |
| 21408 | `CS_SandBoxRaid` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2;; uint32 IIJGACGAEAO = 3; | option deprecated = true;; StageTotalDrop drop = 1; |
| 21410 | `CS_SandBoxContractSettle` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2; | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2; |
| 21413 | `CS_SandBoxTicketStart` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2; | option deprecated = true;; DGJCCKEODNN JEKAHKHMHJM = 1; |
| 21415 | `CS_SandBoxTicketReset` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2; | option deprecated = true;; DGJCCKEODNN JEKAHKHMHJM = 1; |
| 21418 | `CS_SandBoxTakeChallengeReward` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2;; repeated uint32 task_id = 3 [deprecated = true];; repeated uint32 MLOGHBFDFLI = 4; | option deprecated = true;; repeated uint32 task_id = 1 [deprecated = true];; uint32 theme_id = 2;; uint32 LBNHBMFFFJI = 3;; repeated uint32 MLOGHBFDFLI = 4; |
| 21426 | `CS_SandBoxGetRank` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2;; bool JDLBJCFHJNN = 3;; uint32 LLJNHLLCBIP = 4;; uint32 JIPOFLLIHOJ = 5; | option deprecated = true;; uint64 uid = 1 [deprecated = true];; uint32 IKDMNOBMIFE = 2 [deprecated = true];; uint32 LBNHBMFFFJI = 3;; BLKLIJGMNCG GCLDHPJODII = 4;; repeated BLKLIJGMNCG DNPAFOIANGG = 5;; uint32 LLJNHLLCBIP = 6; |
| 21428 | `CS_SandBoxTakeRankReward` | option deprecated = true;; uint32 theme_id = 1;; uint32 LBNHBMFFFJI = 2; | option deprecated = true;; uint32 LBNHBMFFFJI = 1; |

## Guild（10 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21970 | `CS_GuildWarChooseInfo` | uint32 EPCCANNLACO = 1; | uint32 EPCCANNLACO = 1;; uint32 phase_id = 2;; uint32 AELCJIDJPCB = 3;; uint32 MLHNBJOHAHK = 4;; map<uint32, uint32> PCDNOLBEHOM = 5;; map<uint32, uint32> DPBEBMJHFLO = 6;; map<uint32, DECPDDBMLKB> MPBPMJOCFFM = 7;; repeated DPFFHEHCAFF GAHKOGOCKLE = 8; |
| 21972 | `CS_GuildWarChooseUpdate` | uint32 EPCCANNLACO = 1;; uint32 AELCJIDJPCB = 2; | uint32 EPCCANNLACO = 1;; uint32 phase_id = 2;; uint32 AELCJIDJPCB = 3;; uint32 MLHNBJOHAHK = 4;; map<uint32, uint32> PCDNOLBEHOM = 5; |
| 21980 | `CS_GuildWarExploreInfo` | uint32 EPCCANNLACO = 1; | uint32 EPCCANNLACO = 1;; bool CKHBBAMNGDF = 2;; uint32 area_id = 3;; repeated uint32 CGIECIHKEBP = 4;; map<uint32, uint32> GPHMGKGKOMI = 6; |
| 21982 | `CS_GuildWarExploreStart` | uint32 EPCCANNLACO = 1;; uint32 area_id = 2;; bool KIINPNOKMII = 3; | uint32 EPCCANNLACO = 1;; BGPDHBGLJCG KCFKDMINJKI = 2; |
| 21984 | `CS_GuildWarExploreOp` | uint32 EPCCANNLACO = 1;; COCFIHHCPFM op = 2; | uint32 EPCCANNLACO = 1;; HBDFMLJCDCE.LJPDGAGOLOB code = 2;; repeated HBDFMLJCDCE ODHHLKDKIPH = 3; |
| 22089 | `CS_GuildWarExploreStartV2` | uint32 EPCCANNLACO = 1;; uint32 area_id = 2;; bool KIINPNOKMII = 3; | uint32 EPCCANNLACO = 1;; BGPDHBGLJCG KCFKDMINJKI = 2;; bool CILFANIMAPD = 3; |
| 22091 | `CS_GuildWarExploreOpV2` | uint32 EPCCANNLACO = 1;; COCFIHHCPFM op = 2; | uint32 EPCCANNLACO = 1;; HBDFMLJCDCE.LJPDGAGOLOB code = 2;; repeated HBDFMLJCDCE ODHHLKDKIPH = 3; |
| 22121 | `CS_GuildWarChooseInfoV2` | uint32 EPCCANNLACO = 1; | uint32 EPCCANNLACO = 1;; uint32 phase_id = 2;; uint32 AELCJIDJPCB = 3;; uint32 MLHNBJOHAHK = 4;; map<uint32, uint32> PCDNOLBEHOM = 5;; map<uint32, uint32> DPBEBMJHFLO = 6;; map<uint32, DECPDDBMLKB> MPBPMJOCFFM = 7;; repeated DPFFHEHCAFF GAHKOGOCKLE = 8; |
| 22123 | `CS_GuildWarChooseUpdateV2` | uint32 EPCCANNLACO = 1;; uint32 AELCJIDJPCB = 2; | uint32 EPCCANNLACO = 1;; uint32 phase_id = 2;; uint32 AELCJIDJPCB = 3;; uint32 MLHNBJOHAHK = 4;; map<uint32, uint32> PCDNOLBEHOM = 5; |
| 22131 | `CS_GuildWarExploreInfoV2` | uint32 EPCCANNLACO = 1; | uint32 EPCCANNLACO = 1;; bool CKHBBAMNGDF = 2;; uint32 area_id = 3;; repeated uint32 CGIECIHKEBP = 4;; map<uint32, uint32> GPHMGKGKOMI = 6; |

## Mod（9 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10108 | `CS_ModPortraitFrame` | uint32 portrait_frame = 1; | uint32 portrait_frame = 1; |
| 10112 | `CS_ModPlayerMotto` | string player_motto = 1;; KHLDHBPIANC IPEGJFMEDIM = 10; | string player_motto = 1; |
| 10114 | `CS_ModPortrait` | uint32 portrait = 1; | uint32 portrait = 1; |
| 10116 | `CS_ModName` | string name = 1;; KHLDHBPIANC IPEGJFMEDIM = 10; | string name = 1; |
| 10118 | `CS_ModSex` | Sex sex = 1;; uint32 item_id = 2;; uint32 num = 3; | Sex sex = 2; |
| 10120 | `CS_ModBirthday` | uint32 birthday = 1; | uint32 birthday = 1; |
| 10122 | `CS_ModMetal` | uint32 metal = 1; | uint32 metal = 1; |
| 10135 | `CS_ModBackgroundCard` | uint32 id = 1; | uint32 id = 1; |
| 10155 | `CS_ModBirthdayHide` | bool CJIMFIJEJKL = 1; | bool CJIMFIJEJKL = 1; |

## Dorm（9 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11600 | `CS_Dorm` | (空消息) | (proto 中无定义) |
| 11602 | `CS_DormBindCharacter` | (空消息) | (proto 中无定义) |
| 11604 | `CS_DormUnlock` | (空消息) | (proto 中无定义) |
| 11606 | `CS_DormUpgrade` | (空消息) | (proto 中无定义) |
| 11608 | `CS_DormSendGift` | (空消息) | (proto 中无定义) |
| 11610 | `CS_DormDialogue` | (空消息) | (proto 中无定义) |
| 11612 | `CS_DormCostume` | (空消息) | (proto 中无定义) |
| 11614 | `CS_DormPlotRecord` | (空消息) | (proto 中无定义) |
| 11616 | `CS_DormDecoration` | (空消息) | (proto 中无定义) |

## Client（9 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20201 | `CS_ClientCreateRoom` | (空消息) | (proto 中无定义) |
| 20203 | `CS_ClientJoinRoom` | (空消息) | (proto 中无定义) |
| 20205 | `CS_ClientLeaveRoom` | (空消息) | (proto 中无定义) |
| 20207 | `CS_ClientMemberReady` | (空消息) | (proto 中无定义) |
| 20209 | `CS_ClientMemberKick` | (空消息) | (proto 中无定义) |
| 20211 | `CS_ClientStartBattle` | (空消息) | (proto 中无定义) |
| 20213 | `CS_ClientRoomList` | (空消息) | (proto 中无定义) |
| 20215 | `CS_ClientRoomInfo` | (空消息) | (proto 中无定义) |
| 20219 | `CS_ClientChooseGun` | (空消息) | (proto 中无定义) |

## Monopoly（7 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12408 | `CS_MonopolyInfo` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; AGICECCMFHF DOKKKNPGHLO = 1;; map<uint32, NDOAMGPBNND> BNHACGOIJKN = 2;; uint32 map_id = 3;; repeated uint32 HEEPNEIKFMN = 4;; map<uint32, uint32> PBFALEOCOFE = 5;; repeated Item OEPHLBHMBCM = 6;; map<uint32, AGICECCMFHF> DIPHLGDEIED = 7; |
| 12424 | `CS_MonopolyStart` | option deprecated = true;; uint32 theme_id = 1;; uint32 stage_id = 2;; uint32 map_id = 3;; map<uint32, uint32> PBFALEOCOFE = 4; | option deprecated = true;; uint32 theme_id = 1;; GIGGGLFKCEO room = 2; |
| 12426 | `CS_MonopolyOp` | option deprecated = true;; OADEOIMOHKE op = 1; | option deprecated = true;; OADEOIMOHKE.KNKFOMPPJEG code = 1; |
| 12431 | `CS_MonopolyRestore` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; LANPJCEFNEH map = 2;; GIGGGLFKCEO room = 3; |
| 12433 | `CS_MonopolyClose` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true; |
| 12437 | `CS_MonopolySettle` | option deprecated = true;; uint32 theme_id = 1;; uint32 stage_id = 2; | option deprecated = true;; uint32 theme_id = 1;; uint32 stage_id = 2;; GIGGGLFKCEO.EBICDIFODLB status = 3;; map<uint32, bool> GLDOPDIBPDJ = 4;; map<uint32, uint32> ONEDHEFENHD = 5;; bool OBPJDCNHENB = 6;; uint32 AMIGAEOGLJC = 7; |
| 12438 | `CS_MonopolyRaid` | option deprecated = true;; uint32 stage_id = 1;; uint32 PBJFCONNMBB = 3;; uint32 theme_id = 4; | option deprecated = true;; uint32 stage_id = 1;; map<uint32, uint32> drops = 2;; uint32 PBJFCONNMBB = 3; |

## Theme（6 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12398 | `CS_ThemeCheckInQuestionInfo` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; repeated uint32 questions = 1;; uint32 points_summary = 2;; map<uint32, bool> phase_reward = 3;; uint32 theme_id = 4; |
| 12400 | `CS_ThemeActivityInfo` | option deprecated = true;; uint32 id = 1; | option deprecated = true;; repeated uint32 questions = 1;; uint32 points_summary = 2;; map<uint32, bool> phase_reward = 3;; uint32 LCBAIHPPGOI = 4;; map<uint32, uint32> record = 5;; repeated HFKKJLDANMK LNMPPMMMBLH = 6;; uint32 theme_id = 7; |
| 12402 | `CS_ThemeAnswerQuestion` | option deprecated = true;; uint32 id = 1;; map<uint32, bool> question = 2; | option deprecated = true;; uint32 id = 1;; map<uint32, bool> question = 2; |
| 23254 | `CS_ThemeMiniGameFinish` | uint32 theme_id = 1;; uint32 FNEFKKLJMDN = 2;; uint32 stage_id = 3;; uint32 duration = 4;; uint32 score = 5;;     oneof ACCAAKAHCAF {;     message GJNLNJJFOLC {;     message EMFFKBDBBLP { | uint32 theme_id = 1;; uint32 FNEFKKLJMDN = 2;; uint32 stage_id = 3;; uint32 score = 4;; uint32 CGFMBCCDFPG = 5;; repeated uint32 unlock_stage = 6;;     oneof IGAHJGMJKFF {;     message NCFKOINMGGF { |
| 23258 | `CS_ThemeMiniGameRank` | uint32 theme_id = 1;; uint32 FNEFKKLJMDN = 2;; FINOMBLLHHG OCGNAONELAA = 3;; repeated uint64 IBOOHICHJGC = 4;;     enum FINOMBLLHHG { | uint32 theme_id = 1;; uint32 FNEFKKLJMDN = 2;; IGHPEHHAANA OCGNAONELAA = 3;; repeated NEOMHANHBEM JADNNNNIIMB = 4;;     enum IGHPEHHAANA { |
| 23262 | `CS_ThemeMiniGameRecordRedPoint` | uint32 theme_id = 1;; uint32 FNEFKKLJMDN = 2;;     oneof AKIOBMAEOBG { | uint32 theme_id = 1;; uint32 FNEFKKLJMDN = 2;;     oneof PABFPJKFKEJ { |

## Activity（6 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12605 | `CS_ActivityPaidSigninGetInfo` | repeated uint32 BDINMNMOOGL = 1; | repeated NJBCAAHOLBO HBNFOKFOOMO = 1; |
| 12609 | `CS_ActivityPaidSigninClaimReward` | uint32 IKDMNOBMIFE = 1;; uint32 reward_id = 2; | NJBCAAHOLBO HBNFOKFOOMO = 1; |
| 12611 | `CS_ActivityPaidSigninClaimAllRewards` | uint32 IKDMNOBMIFE = 1; | NJBCAAHOLBO HBNFOKFOOMO = 1; |
| 12618 | `CS_ActivityThreeDimensionsAmoGetInfo` | uint32 IKDMNOBMIFE = 1; | uint32 IKDMNOBMIFE = 1;; JOBMDFAEAEE OFLLFNJOIOA = 2; |
| 12620 | `CS_ActivityThreeDimensionsAmoGetReward` | uint32 IKDMNOBMIFE = 1;; uint32 KNMAPOCKMCJ = 2; | uint32 IKDMNOBMIFE = 1;; uint32 KNMAPOCKMCJ = 2; |
| 12622 | `CS_ActivityThreeDimensionsAmoGetSpecialReward` | uint32 IKDMNOBMIFE = 1; | uint32 IKDMNOBMIFE = 1; |

## Battle（6 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20701 | `CS_BattleLogin` | uint64 uid = 1;; uint64 battle_id = 2;; string token = 3; | NGMHEFFFKED PPCNJLFKDHA = 1;; int64 MCCLKFALMGM = 2; |
| 20703 | `CS_BattleLoading` | uint64 battle_id = 1;; uint32 KKLABAKPAPI = 2;; bool JONLCAGBGJE = 3; | repeated BINLCPENJBP users = 1; |
| 20707 | `CS_BattleHeartBeat` | (空消息) | (空消息) |
| 20709 | `CS_BattleDeploymentModification` | repeated MCCEAPPDBGA CKLLNOJHKFN = 1;; bool JONLCAGBGJE = 2; | (proto 中无定义) |
| 20712 | `CS_BattlePlayerReadyForAction` | uint64 GNONOPGMIFC = 1; | (proto 中无定义) |
| 20713 | `CS_BattlePlayerAction` | uint64 GNONOPGMIFC = 1;; NBCOP op = 2; | (proto 中无定义) |

## Support（6 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22047 | `CS_SupportFormationModify` | uint32 id = 1;; uint32 slot = 2;; uint32 COCHLPMJPOJ = 3; | uint32 id = 1;; OMBHFHECHOO FOAHOCCEHMB = 2; |
| 22049 | `CS_SupportFormationModifyName` | uint32 id = 1;; string name = 2;; KHLDHBPIANC IPEGJFMEDIM = 3; | uint32 id = 1;; string name = 2; |
| 22051 | `CS_SupportFormationAmmunitionSequence` | uint32 id = 1;; uint32 slot = 2;; repeated uint32 JIHKJNEPGBB = 3; | uint32 id = 1;; uint32 slot = 2;; repeated uint32 JIHKJNEPGBB = 3; |
| 22053 | `CS_SupportFormationModifyBaseChip` | uint32 id = 1;; map<uint32, DKIBNBANDLM> JELCIHPBECA = 2; | uint32 id = 1;; map<uint32, DKIBNBANDLM> JELCIHPBECA = 2; |
| 22055 | `CS_SupportFormationModifyCoreChip` | uint32 id = 1;; repeated uint32 JHCLPBBJDFH = 4; | uint32 id = 1;; repeated uint32 ENFCKIOLJNM = 2; |
| 22081 | `CS_SupportFormationSetBattleFormationId` | uint32 id = 1; | uint32 id = 1; |

## Rich（6 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 23000 | `CS_RichManData` | uint32 theme_id = 1; | uint32 theme_id = 1;; KMOMJFOFEDD.IGCLEIEPMLE data = 2; |
| 23002 | `CS_RichManStartGame` | uint32 theme_id = 1;; uint32 stage_id = 2;; uint32 gun_id = 3 [deprecated = true];; uint32 MPKEPPDEGEE = 4; | uint32 theme_id = 1;; KMOMJFOFEDD.MKDBDBMAKDH room = 2; |
| 23004 | `CS_RichManResume` | uint32 theme_id = 1; | uint32 theme_id = 1;; KMOMJFOFEDD.MKDBDBMAKDH room = 2; |
| 23006 | `CS_RichManSettleGame` | uint32 theme_id = 1; | uint32 theme_id = 1;; int32 LPGIKNAIEMB = 2;; int32 score = 3 [deprecated = true];; uint32 stage_id = 4;; uint32 gun_id = 5 [deprecated = true];; int32 rank = 6 [deprecated = true];; int32 HGNPJOLACNN = 7;; map<uint32, int32> NBMABIMGIMJ = 8; |
| 23008 | `CS_RichManCmd` | uint32 theme_id = 1;; KMOMJFOFEDD.IMEGLPCEECE op = 2; | KMOMJFOFEDD.LIBHFHIMBHF code = 1; |
| 23012 | `CS_RichManRank` | uint32 theme_id = 1;; repeated uint64 HGFFGBMBIOD = 2; | uint32 theme_id = 1;; repeated NEOMHANHBEM GDCGGJHIAKH = 2; |

## Take（5 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11302 | `CS_TakeAchieveRewards` | (空消息) | (proto 中无定义) |
| 11306 | `CS_TakeAchieveTagReward` | (空消息) | (proto 中无定义) |
| 12404 | `CS_TakeWarmUpPhaseReward` | option deprecated = true;; uint32 theme_id = 1;; repeated uint32 ids = 2; | option deprecated = true;; uint32 theme_id = 1;; repeated uint32 ids = 2; |
| 12543 | `CS_TakeBingoExtraReward` | uint32 ONMNEMDCEIJ = 1;; uint32 PAGNJJKGIDA = 2;; CFKNEMOKCJB.FKMLNKOFMJL reward_type = 3; | (空消息) |
| 21703 | `CS_TakeGradeReward` | (空消息) | (proto 中无定义) |

## Geopolitical（5 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20505 | `CS_GeopoliticalOp` | option deprecated = true;; AOANKMGNKJA op = 1; | option deprecated = true;; AOANKMGNKJA.FFNAADNFIMB code = 1; |
| 20508 | `CS_GeopoliticalQuit` | option deprecated = true;; uint32 APKPGIIILDA = 1; | option deprecated = true; |
| 20510 | `CS_GeopoliticalSettle` | option deprecated = true;; uint32 APKPGIIILDA = 1; | option deprecated = true;; IGEHNGMBAKF result = 1; |
| 20516 | `CS_GeopoliticalCardPreset` | option deprecated = true;; uint32 theme_id = 1;; uint32 KNNLHDNENDH = 2;; map<uint32, uint32> LHLLCBJLMOE = 3;; string name = 4; | option deprecated = true;; uint32 KNNLHDNENDH = 1;; map<uint32, uint32> LHLLCBJLMOE = 2;; string name = 3; |
| 20518 | `CS_GeopoliticalStageRaid` | option deprecated = true;; uint32 theme_id = 1;; uint32 stage_id = 2;; uint32 PBJFCONNMBB = 3; | option deprecated = true;; uint32 theme_id = 1;; uint32 PBJFCONNMBB = 2;; map<uint32, uint32> drops = 3; |

## Afk（5 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 29241 | `CS_AfkAssistantStart` | (空消息) | (空消息) |
| 29243 | `CS_AfkAssistantEnd` | uint32 reason = 1; | map<uint32, IHAAKGFOEGK> NLHOADMCIEL = 4; |
| 29245 | `CS_AfkAssistantInfo` | (空消息) | LBMHFNEHFCP data = 1; |
| 29247 | `CS_AfkAssistantSetInfo` | uint32 id = 1;; ABAHIONHKPP info = 2; | (空消息) |
| 29249 | `CS_AfkAssistantSetSeq` | repeated uint32 LEKFONGLCIJ = 1; | repeated uint32 LEKFONGLCIJ = 1; |

## Difficult（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10348 | `CS_DifficultStoryRaid` | uint32 stage_id = 1;; uint32 num = 2; | uint32 stage_id = 1;; uint32 num = 2;; StageTotalDrop drop = 3; |
| 10350 | `CS_DifficultStoryTakeReward` | (空消息) | (proto 中无定义) |
| 10354 | `CS_DifficultChapterRaid` | uint32 chapter = 1;; uint32 num = 2; | uint32 chapter = 1;; uint32 total_num = 2;; uint32 total_raid = 3; |
| 10356 | `CS_DifficultChapterTakeReward` | uint32 chapter_id = 1;; repeated uint32 reward_ids = 3; | uint32 chapter_id = 1;; repeated uint32 reward_ids = 3; |

## Set（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10445 | `CS_SetPersonalInformationSetting` | repeated EGEHKAKKDJO PHEEPJIDFHB = 1; | repeated EGEHKAKKDJO PHEEPJIDFHB = 1; |
| 10447 | `CS_SetNameCardGameplaySlots` | repeated uint32 GPDFKEMELKI = 1; | repeated uint32 GPDFKEMELKI = 1; |
| 10469 | `CS_SetNameCardCollectionSlots` | HLCNGJHKDDO IMABPMACCPJ = 1;; repeated uint32 NNIHIEBCAGA = 2; | HLCNGJHKDDO IMABPMACCPJ = 1;; repeated uint32 NNIHIEBCAGA = 2; |
| 10475 | `CS_SetNameCardTheme` | uint32 theme_id = 1; | uint32 theme_id = 1; |

## Store（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10524 | `CS_StoreCartGoodChange` | uint32 BFOLFKPANIA = 1;; bool NDIFHJLLMHL = 2; | uint32 BFOLFKPANIA = 1;; bool NDIFHJLLMHL = 2; |
| 10526 | `CS_StoreCartGoodSelected` | uint32 BFOLFKPANIA = 1; | uint32 BFOLFKPANIA = 1;; bool LFBPBCHGCIH = 2; |
| 10528 | `CS_StoreCartBatchGoodSelected` | repeated uint32 OLJMKIIKCCH = 1;; bool LFBPBCHGCIH = 2; | repeated uint32 OLJMKIIKCCH = 1;; bool LFBPBCHGCIH = 2; |
| 10924 | `CS_StoreTouchGelinna` | (空消息) | (proto 中无定义) |

## Uav（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11900 | `CS_UavRevelant` | option deprecated = true; | option deprecated = true;; UavRevelant uav_revelant = 1 [deprecated = true]; |
| 11904 | `CS_UavArmLevelUp` | option deprecated = true;; uint32 id = 1; | option deprecated = true;; UavArm arm = 1 [deprecated = true]; |
| 11906 | `CS_UavArmInstall` | option deprecated = true;; uint32 position = 1;; uint32 arm_id = 2; | option deprecated = true;; repeated uint32 uav_equips = 1; |
| 11910 | `CS_UavUpGrade` | option deprecated = true; | option deprecated = true;; uint32 grade = 1; |

## Unlock（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11908 | `CS_UnlockUavArm` | option deprecated = true;; uint32 arm_id = 1; | option deprecated = true;; UavArm arm = 1 [deprecated = true]; |
| 11938 | `CS_UnlockFinalMode` | option deprecated = true; | option deprecated = true;; bool PKDEDLNABOI = 1; |
| 12540 | `CS_UnlockAdvancedReward` | uint32 ONMNEMDCEIJ = 1; | (空消息) |
| 21705 | `CS_UnlockTalent` | (空消息) | (proto 中无定义) |

## Tps（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21751 | `CS_TpsShootInfo` | uint32 theme_id = 1; | uint32 theme_id = 1;; map<uint32, NIADMJDPIDM> KNMAKEJFGDK = 2;; repeated uint32 JHONJAGOIHM = 3;; repeated uint32 LKEFGIDEOLJ = 4; |
| 21753 | `CS_TpsShootStart` | uint32 theme_id = 1;; uint32 stage_id = 2;; uint32 gun_id = 3;; uint32 weapon_id = 4;; uint32 OAHJPGGOKKI = 5; | (空消息) |
| 21755 | `CS_TpsShootFinish` | uint32 theme_id = 1;; uint32 stage_id = 2;; uint32 duration = 3;; uint32 rank = 4;; uint32 result = 5;; uint32 CHBFHIPAOIE = 6;; uint32 score = 7; | uint32 rank = 1;; uint32 duration = 2;; uint32 unlock_stage = 3;; repeated uint32 JHONJAGOIHM = 4;; repeated uint32 LKEFGIDEOLJ = 5;; uint32 theme_id = 6;; uint32 stage_id = 7;; uint32 DBOELJHEODN = 8; |
| 21757 | `CS_TpsShootRank` | uint32 theme_id = 1;; ICNGPLIGIGK OCGNAONELAA = 2;; repeated uint64 IBOOHICHJGC = 3;;     enum ICNGPLIGIGK { | uint32 theme_id = 1;; CNFJFPEBJLA OCGNAONELAA = 2;; repeated NEOMHANHBEM JADNNNNIIMB = 3;;     enum CNFJFPEBJLA { |

## Shootspace（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21761 | `CS_ShootspaceInfo` | uint32 theme_id = 1; | uint32 theme_id = 1;; map<uint32, CFGNAOGCNNF> FDPOAJJJKGC = 2;; repeated uint32 IMOHEBMLOBE = 3;; uint32 DEGNALHNOMI = 4;; map<uint32, uint32> CPGHILACOBD = 5; |
| 21763 | `CS_ShootspaceStart` | uint32 theme_id = 1;; uint32 PKIHMDBPBBD = 2;; uint32 gun_id = 3; | uint32 theme_id = 1;; uint32 PKIHMDBPBBD = 2; |
| 21765 | `CS_ShootspaceFinish` | uint32 theme_id = 1;; uint32 PKIHMDBPBBD = 2;; uint32 duration = 3;; uint32 score = 4;; map<uint32, uint32> DPIODNMOADH = 5;; map<uint32, uint32> IFDNNGFHCKK = 6; | uint32 theme_id = 1;; uint32 PKIHMDBPBBD = 2;; uint32 DEGNALHNOMI = 3;; uint32 CGFMBCCDFPG = 4;; uint32 score = 5;; map<uint32, uint32> DPIODNMOADH = 6;; uint32 OOIEOPBGJBD = 7;; uint32 times = 8; |
| 21767 | `CS_ShootspaceGetTalent` | uint32 theme_id = 1;; uint32 talent_id = 2; | uint32 theme_id = 1;; repeated uint32 IMOHEBMLOBE = 2;; map<uint32, uint32> CPGHILACOBD = 3; |

## Love（4 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21801 | `CS_LoveSendGift` | uint32 gun_id = 1;; map<uint32, uint32> MLDDFFDLNHD = 2; | uint32 gun_id = 1;; uint32 JLHFICPMAEI = 2;; uint32 FDKIHAPHHPD = 3;; int64 JKGBIKEDACK = 4; |
| 21803 | `CS_LoveSendEventGift` | uint32 gun_id = 1; | uint32 gun_id = 1;; uint32 FDKIHAPHHPD = 2;; uint32 JLHFICPMAEI = 3; |
| 21806 | `CS_LoveVow` | uint32 gun_id = 1; | uint32 gun_id = 1;; int64 PCPEAMOJPCF = 2; |
| 21808 | `CS_LoveUpgradeDirectly` | uint32 gun_id = 1; | uint32 gun_id = 1;; uint32 FDKIHAPHHPD = 2;; uint32 JLHFICPMAEI = 3; |

## Other（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10594 | `CS_OtherUserBriefList` | repeated uint64 uid = 1; | map<uint64, BinaryUser> users = 1;; bool MIIPLLAKJKI = 2; |
| 10596 | `CS_OtherUserDisplayBoard` | uint64 uid = 1; | uint64 uid = 1;; bool DKDGKJJMFJH = 2;; IPMBHDNIJAG.HNNCLKHPLDN OANKLPINLFB = 3; |
| 10598 | `CS_OtherUserBrief` | uint64 uid = 1; | uint64 uid = 1;; bool DKDGKJJMFJH = 2;; BinaryUser user = 3; |

## Social（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10638 | `CS_SocialBlackList` | (空消息) | map<uint64, BinaryUser> PJLJILBMLCO = 1; |
| 10640 | `CS_SocialBlackSet` | uint64 uid = 1; | uint64 uid = 1; |
| 10642 | `CS_SocialBlackRemove` | uint64 uid = 1; | uint64 uid = 1; |

## Gun（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11122 | `CS_GunLevelUpFinish` | (空消息) | (proto 中无定义) |
| 11124 | `CS_GunLevelUpReduceCd` | (空消息) | (proto 中无定义) |
| 11126 | `CS_GunLevelUpExit` | (空消息) | (proto 中无定义) |

## Moment（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11727 | `CS_MomentFetch` | (空消息) | repeated GJOMFOACDKM KCMDKLFKKGM = 1;; uint32 IEKMOJNONDP = 2; |
| 11730 | `CS_MomentBless` | uint64 JEHNONBAMEO = 1;; string content = 2;; KHLDHBPIANC IPEGJFMEDIM = 3; | uint32 IEKMOJNONDP = 1;; map<uint32, uint32> reward = 2; |
| 11732 | `CS_MomentBlessAll` | (空消息) | uint32 IEKMOJNONDP = 1;; repeated GJOMFOACDKM KCMDKLFKKGM = 2;; map<uint32, uint32> reward = 3; |

## Mini（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12558 | `CS_MiniGameStart` | uint32 id = 1; | (空消息) |
| 12560 | `CS_MiniGameFinish` | uint32 id = 1;; uint32 score = 2;; uint64 duration = 3;; map<uint32, uint32> IFDNNGFHCKK = 4;; map<uint32, uint32> EMPHGJBAHBP = 5; | NIPCKNMLFAK DMANPLMCCPG = 1; |
| 12562 | `CS_MiniGameStageFinish` | uint32 id = 1;; uint32 stage_id = 3;; uint64 duration = 4;; map<uint32, uint32> EMPHGJBAHBP = 5; | uint32 HNLHNMNDCMA = 1 [deprecated = true];; map<uint32, CIPEIDNGGEJ> DAJJGHEKODD = 2; |

## Dark（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20002 | `CS_DarkZonePlayerUpdate` | (空消息) | uint64 seq = 1;; repeated DarkZonePlayer.Update player = 2;; repeated DLJLAHEPBLI.Update map = 3; |
| 20030 | `CS_DarkZoneStep2MapInfo` | (空消息) | (proto 中无定义) |
| 20032 | `CS_DarkZoneStep3MapDynInfo` | (空消息) | (proto 中无定义) |

## Jigsaw（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21651 | `CS_JigsawInfo` | uint32 theme_id = 1; | uint32 theme_id = 1;; map<uint32, bool> FPDKCBNKCAB = 2; |
| 21653 | `CS_JigsawCompleteOnePic` | uint32 theme_id = 1;; uint32 HFGNEPFLJMD = 2; | uint32 theme_id = 1;; uint32 HFGNEPFLJMD = 2; |
| 21655 | `CS_JigsawClaimReward` | uint32 theme_id = 1;; uint32 HFGNEPFLJMD = 2; | uint32 theme_id = 1;; uint32 HFGNEPFLJMD = 2; |

## Operation（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22322 | `CS_OperationMiniGameInfo` | uint32 IKDMNOBMIFE = 1; | uint32 IKDMNOBMIFE = 1;;     oneof PEGBAOBPIJE { |
| 22324 | `CS_OperationMiniGameStart` | uint32 IKDMNOBMIFE = 1;; uint32 stage_id = 3; | uint32 IKDMNOBMIFE = 1;; uint32 stage_id = 3; |
| 22326 | `CS_OperationMiniGameFinish` | uint32 IKDMNOBMIFE = 1;; uint32 stage_id = 3;; uint32 duration = 4;; uint32 score = 5;;     oneof GENIPLCCHHG {;     message MIGIACELIJJ { | uint32 IKDMNOBMIFE = 1;; uint32 stage_id = 3;; uint32 score = 4;; uint32 CGFMBCCDFPG = 5;; repeated uint32 unlock_stage = 6;;     oneof FKBIHGJPIKL {;     message GachaCounter {;     message GKIFHAMPMKP { |

## Lobby（3 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 29700 | `CS_LobbyGameInfo` | GGIHCININON type = 1; | GGIHCININON type = 1;;     oneof BMAMNIIDFCL { |
| 29702 | `CS_LobbyGameStart` | GGIHCININON type = 1;;     oneof OLLMDFLKENG { | GGIHCININON type = 1;;     oneof FDENBPCPKEO { |
| 29706 | `CS_LobbyGameClaimUltimateRewards` | GGIHCININON type = 1;;     oneof FGCLKLEKEDE { | GGIHCININON type = 1;;     oneof NFJCCOPCNKF { |

## Dev（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10000 | `CS_DevLogin` | uint64 uid = 1;; bool test = 2;; bool reconnect = 10;; string stc_version = 11;; uint32 platform = 20;; OssClientParam oss_param = 30;; string NEPCNGPCCKE = 40; | (proto 中无定义) |
| 10008 | `CS_DevIsLogin` | uint64 uid = 1; | bool logged = 1; |

## Test（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10006 | `CS_Test` | bytes data = 1; | bytes data = 1; |
| 10050 | `CS_TestProtocol` | bytes data = 1; | bytes data = 1; |

## LeaderBoard（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10433 | `CS_LeaderBoard` | uint32 plan_id = 1;; uint32 idx = 2; | uint32 plan_id = 1;; uint32 idx = 2;; repeated LeaderBoardStep_2.Elem elems = 3;; int64 timestamp = 4; |
| 10435 | `CS_LeaderBoardDetail` | uint32 plan_id = 1;; uint32 idx = 2;; uint32 elem_idx = 3;; int64 timestamp = 4; | bytes data = 1; |

## Use（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10452 | `CS_UseGiftPick` | uint32 item = 1;; repeated uint32 select = 2;; uint32 num = 3; | uint32 item = 1;; uint32 num = 3; |
| 11219 | `CS_UseCustomizedGift` | uint32 id = 1;; uint32 JGPCKFBCLBP = 2;; uint32 HKEJMFJDEBB = 3;; uint32 num = 4; | uint32 id = 1;; uint32 num = 2; |

## Common（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10821 | `CS_CommonQuestTakeReward` | CommonQuestCounters.Type type = 1;; repeated uint32 quest_id = 2; | CommonQuestCounters.Type type = 1;; repeated uint32 quest_id = 2; |
| 10823 | `CS_CommonQuestTakePhaseReward` | CommonQuestCounters.Type type = 1;; repeated uint32 phase_id = 2; | CommonQuestCounters.Type type = 1;; repeated uint32 phase_id = 2; |

## Multi（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10831 | `CS_MultiQuestTypeTakeReward` | repeated CommonQuestCounters.Type types_ = 1; | repeated CommonQuestCounters.Type types_ = 1; |
| 21301 | `CS_MultiWaveInfo` | uint32 theme_id = 1; | uint32 theme_id = 1;; map<uint32, uint32> BPJANAFAHDO = 2; |

## Add（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11717 | `CS_AddRobotChat` | repeated AMessage message_list = 1; | repeated RobotChatMessageForClient message_list = 1;; uint32 uid = 2; |
| 12414 | `CS_AddInspirationOrder` | option deprecated = true;; uint32 theme_id = 1;; uint32 MGOMIAPJDMF = 2;; uint32 IFPPJGAPBHP = 3; | option deprecated = true;; HFKKJLDANMK JLNNIMBCOME = 1; |

## Inspiration（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12412 | `CS_InspirationOrders` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; repeated KMIEEHGCEJB GCHKAOPFPJF = 1; |
| 12440 | `CS_InspirationInfo` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; uint32 LCBAIHPPGOI = 1;; map<uint32, uint32> record = 2;; uint32 theme_id = 3; |

## Bingo（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12443 | `CS_BingoInfo` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; GCFCPFCBMGO info = 1; |
| 12445 | `CS_BingoScratch` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; repeated uint32 PACIJNCJNCN = 1;; repeated uint32 MAGGDJHGLDD = 2; |

## Open（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12538 | `CS_OpenBingoCard` | uint32 id = 1;; uint32 ONMNEMDCEIJ = 2; | map<uint32, uint32> reward = 1;; repeated CFKNEMOKCJB DKGALENHPGJ = 2; |
| 22204 | `CS_OpenGrid` | option deprecated = true;; uint32 theme_id = 1;; uint32 OHPHNKCEGCM = 2;; uint32 LBNHBMFFFJI = 3; | option deprecated = true;; NDAENPPJNIB KPDINJGFBDG = 1; |

## Event（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12627 | `CS_EventGetEventSigninBpInfo` | uint32 IKDMNOBMIFE = 1; | GDPBHBFMBMJ BNLAGAGNIEA = 1; |
| 12629 | `CS_EventSigninBpGetReward` | uint32 IKDMNOBMIFE = 1;; uint32 idx = 2;; bool MPNGHAKGLDM = 3;; bool KEDKPPDFAHD = 4; | uint32 IKDMNOBMIFE = 1;; uint32 idx = 2;; bool MPNGHAKGLDM = 3;; bool KEDKPPDFAHD = 4; |

## Geopolitic（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20501 | `CS_GeopoliticStart` | option deprecated = true;; uint32 theme_id = 1;; uint32 stage_id = 2; | option deprecated = true;; uint32 APKPGIIILDA = 1;; KJPOHLCCMNP DMANPLMCCPG = 2; |
| 20503 | `CS_GeopoliticRestore` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; KJPOHLCCMNP DMANPLMCCPG = 1; |

## Geo（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20512 | `CS_GeoWarmUpInfo` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; MDKEPKEFKFE NOFCDNDEEEK = 1;; MBJMMEPDLIO room = 2; |
| 20514 | `CS_GeoFormalInfo` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; LFNFHOKCAGF MKDFMMEOCGH = 1;; MBJMMEPDLIO room = 2; |

## Newbee（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21503 | `CS_NewbeeTakeFirstRewardV2` | uint32 ONMNEMDCEIJ = 1; | uint32 ONMNEMDCEIJ = 1; |
| 21505 | `CS_NewbeeTakeStepRewardV2` | uint32 ONMNEMDCEIJ = 1;; uint32 reward_id = 2; | uint32 ONMNEMDCEIJ = 1;; uint32 reward_id = 2; |

## Pazzle（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21601 | `CS_PazzleStageInfo` | uint32 theme_id = 1; | uint32 theme_id = 1;; repeated uint32 FPDKCBNKCAB = 2; |
| 21603 | `CS_PazzleStageGetReward` | uint32 theme_id = 1;; uint32 KNAHJGMNKIL = 2; | uint32 theme_id = 1;; uint32 KNAHJGMNKIL = 2; |

## Gain（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21938 | `CS_GainSupply` | uint64 HBJDLKNJMCE = 1;; bool JMCPOOICGIF = 2; | repeated IMOIGLKCFPI JOKLGHEGECD = 1; |
| 21948 | `CS_GainIndividualScoreReward` | uint32 id = 1;; bool JMCPOOICGIF = 2; | repeated uint32 ILDJDPKPOFE = 1; |

## Change（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 21940 | `CS_ChangeLeader` | uint64 ENNGLKNAAOI = 1; | (空消息) |
| 22100 | `CS_ChangeLanguage` | string NEPCNGPCCKE = 1; | string NEPCNGPCCKE = 1; |

## Free（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22300 | `CS_FreeSkinInfo` | uint32 IKDMNOBMIFE = 1 [deprecated = true]; | uint32 IKDMNOBMIFE = 1 [deprecated = true];; repeated uint32 CFOCLIHKKJL = 2 [deprecated = true];; map<uint32, OEJOKJAACAO> BDMFDKACPPI = 3; |
| 22302 | `CS_FreeSkinGetReward` | uint32 IKDMNOBMIFE = 1;; uint32 reward_id = 2; | uint32 IKDMNOBMIFE = 1; |

## Async（2 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22968 | `CS_AsyncDefendSequence` | repeated uint32 queue = 1; | (proto 中无定义) |
| 22970 | `CS_AsyncModifyDefend` | JJBIMDPMPJF.QuestTag used = 1; | (空消息) |

## Heart（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10004 | `CS_HeartBeat` | (空消息) | (空消息) |

## Gm（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10054 | `CS_GmOperation` | oneof AGKFNICNJAB { | (proto 中无定义) |

## Init（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10110 | `CS_InitUser` | string name = 1;; Sex sex = 2;; uint32 birthday = 3;; KHLDHBPIANC IPEGJFMEDIM = 10; | (空消息) |

## Cdk（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10146 | `CS_CdkRedeem` | string cdk_code = 1; | int32 redeem_result = 1; |

## Preface（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10153 | `CS_PrefacePass` | (空消息) | bool preface = 1; |

## Group（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10210 | `CS_GroupMailReceive` | (空消息) | (空消息) |

## Raid（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10337 | `CS_Raid` | uint32 stc_stage_id = 1;; uint32 raid_times = 2; | StageTotalDrop drops = 1;; uint32 stc_stage_id = 2;; uint32 raid_times = 3;; SpecialDrop special_drop = 4; |

## Broadcast（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10403 | `CS_Broadcast` | (空消息) | map<uint32, Broadcast> broadcasts = 1; |

## Assistant（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10424 | `CS_AssistantRewardPick` | (空消息) | (空消息) |

## Display（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10426 | `CS_DisplaySetting` | repeated uint32 GGOLBAILKIO = 1 [deprecated = true];; repeated MKMAFGIOPAN KODBGINIGOL = 2;;     message MKMAFGIOPAN { | repeated HLDHKCBIDLJ DELPACHDBFG = 1; |

## RealRanking（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10437 | `CS_RealRanking` | uint32 plan_id = 1; | uint32 plan_id = 1;; RealRankingElem elem = 10; |

## Delete（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10454 | `CS_DeleteTimeLimitItems` | repeated uint32 items = 1; | repeated uint32 items = 1; |

## Update（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10494 | `CS_UpdateSettingEndlessTowerShare` | bool FKBNIHBEJME = 1; | bool FKBNIHBEJME = 1; |

## Third（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10644 | `CS_ThirdPartSocialBlackSync` | repeated uint64 uid = 1; | map<uint64, HNINDAOJCKP> PJLJILBMLCO = 1;; bool MIIPLLAKJKI = 2; |

## Quest（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10804 | `CS_QuestTakeReward` | (空消息) | (proto 中无定义) |

## Back（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10905 | `CS_BackAdjutantSet` | repeated uint32 adjutants = 1; | (空消息) |

## Npcs（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10920 | `CS_Npcs` | (空消息) | map<uint32, Npc> npc_list = 1; |

## Npc（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 10922 | `CS_NpcChangeCostume` | uint32 npc_id = 1;; uint32 costume_id = 2; | (proto 中无定义) |

## Lock（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11152 | `CS_LockGunWeaponModLockPlan` | repeated uint32 ids = 1;; uint32 BEFHELAINLN = 2; | repeated uint32 ids = 1;; bool locked = 2; |

## Resource（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11200 | `CS_Resource` | (空消息) | Resource res = 1; |

## Achievement（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11300 | `CS_Achievement` | (空消息) | (proto 中无定义) |

## Nrt（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11520 | `CS_NrtPvpSeasonSettleUpdate` | (空消息) | NrtPvpSeasonSettle settle = 1; |

## Pvp（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 11538 | `CS_PvpCycleReward` | repeated uint32 IGCMBNIFNKC = 1; | repeated uint32 IGCMBNIFNKC = 1; |

## Active（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12410 | `CS_ActiveInspiration` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; uint32 LCBAIHPPGOI = 1;; map<uint32, uint32> record = 2; |

## Cancel（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12416 | `CS_CancelInspirationOrder` | option deprecated = true;; uint32 theme_id = 1;; uint64 NFBNKJFLJGP = 2; | option deprecated = true;; uint64 NFBNKJFLJGP = 1; |

## Exchange（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12418 | `CS_ExchangeInspiration` | option deprecated = true;; uint32 theme_id = 1;; uint64 NFBNKJFLJGP = 2; | option deprecated = true;; uint64 NFBNKJFLJGP = 1; |

## Refresh（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12420 | `CS_RefreshInspirationOrder` | option deprecated = true;; uint32 theme_id = 1; | option deprecated = true;; repeated KMIEEHGCEJB GCHKAOPFPJF = 2; |

## Confirm（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12422 | `CS_ConfirmExchange` | option deprecated = true;; uint32 theme_id = 1;; uint64 NFBNKJFLJGP = 2;; uint64 HBAMJGHAFIF = 3; | option deprecated = true;; uint64 NFBNKJFLJGP = 1; |

## Treasure（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 12534 | `CS_TreasureLvUp` | uint32 ONMNEMDCEIJ = 1; | uint32 level = 1;; uint32 exp = 2; |

## Dismantle（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20026 | `CS_DismantleEntities` | repeated uint64 ids = 1; | repeated uint64 ids = 1; |

## Naming（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20520 | `CS_NamingCardGroup` | option deprecated = true;; uint32 theme_id = 1;; uint32 KNNLHDNENDH = 2;; string name = 3; | option deprecated = true;; uint32 KNNLHDNENDH = 1;; string name = 4; |

## Online（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 20705 | `CS_OnlineGameStageInfo` | uint64 battle_id = 1; | uint64 battle_id = 1;; int64 MCCLKFALMGM = 2;; EBDCGENPBFM info = 3; |

## Enter（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22202 | `CS_EnterDungeon` | option deprecated = true;; uint32 theme_id = 1;; uint32 OHPHNKCEGCM = 2;; repeated DEGPONJCLFF NDKGOAHEAMJ = 3 [deprecated = true];; repeated uint32 IPCNPGBIKHK = 4; | option deprecated = true;; NDAENPPJNIB KPDINJGFBDG = 1; |

## Interact（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22206 | `CS_InteractWithGrid` | option deprecated = true;; uint32 theme_id = 1;; uint32 OHPHNKCEGCM = 2;; uint32 LBNHBMFFFJI = 3; | option deprecated = true;; NDAENPPJNIB KPDINJGFBDG = 1; |

## Leave（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22208 | `CS_LeaveDungeon` | option deprecated = true;; uint32 theme_id = 1;; uint32 OHPHNKCEGCM = 2;; uint32 reason = 3; | option deprecated = true; |

## Join（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 22950 | `CS_JoinBattleGroup` | (空消息) | uint64 group_id = 1;; JJBIMDPMPJF.NDJKGEJJDPP KHKDOADBMPI = 2; |

## Time（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 23014 | `CS_TimeZone` | (空消息) | int32 OFLLLHEJEDO = 1; |

## Ex（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 23023 | `CS_ExPickThemeReward` | uint32 theme_id = 1; | map<uint32, uint32> rewards = 1; |

## Formation（1 条）

| 消息号 | 名称 | 请求字段 | 响应字段 |
|---|---|---|---|
| 23208 | `CS_FormationAiPresetModify` | uint32 preset_id = 1;; repeated BattleAiGun OGNHICHKFAD = 2; | uint32 preset_id = 1;; repeated BattleAiGun OGNHICHKFAD = 2; |

