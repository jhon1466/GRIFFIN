# 字段大全（客户端 4.0.5136 / STC 1152911）

> 数据源：`GF2_deobfuscated.proto`（1152911 版，3677 个消息）+ 字段需求报告。
> 用途：按消息号快速定位字段；`_proto 中无定义_` 表示该版本 proto 里没有该消息，需要从客户端行为/截图补。

## 快速索引

| 消息号 | 名称 | 功能族 | 请求字段 | 响应 |
|---|---|---|---|---|
| 11300 | `CS_Achievement` | Achievement | 无定义 | 无定义 |
| 12410 | `CS_ActiveInspiration` | Active | 1 个 | 2 个 |
| 12605 | `CS_ActivityPaidSigninGetInfo` | Activity | 1 个 | 1 个 |
| 12609 | `CS_ActivityPaidSigninClaimReward` | Activity | 2 个 | 1 个 |
| 12611 | `CS_ActivityPaidSigninClaimAllRewards` | Activity | 1 个 | 1 个 |
| 12618 | `CS_ActivityThreeDimensionsAmoGetInfo` | Activity | 1 个 | 2 个 |
| 12620 | `CS_ActivityThreeDimensionsAmoGetReward` | Activity | 2 个 | 2 个 |
| 12622 | `CS_ActivityThreeDimensionsAmoGetSpecialReward` | Activity | 1 个 | 1 个 |
| 11717 | `CS_AddRobotChat` | Add | 1 个 | 2 个 |
| 12414 | `CS_AddInspirationOrder` | Add | 3 个 | 1 个 |
| 29241 | `CS_AfkAssistantStart` | Afk | 0 个 | 0 个 |
| 29243 | `CS_AfkAssistantEnd` | Afk | 1 个 | 1 个 |
| 29245 | `CS_AfkAssistantInfo` | Afk | 0 个 | 1 个 |
| 29247 | `CS_AfkAssistantSetInfo` | Afk | 2 个 | 0 个 |
| 29249 | `CS_AfkAssistantSetSeq` | Afk | 1 个 | 1 个 |
| 10424 | `CS_AssistantRewardPick` | Assistant | 0 个 | 0 个 |
| 22968 | `CS_AsyncDefendSequence` | Async | 1 个 | 无定义 |
| 22970 | `CS_AsyncModifyDefend` | Async | 1 个 | 0 个 |
| 10905 | `CS_BackAdjutantSet` | Back | 1 个 | 0 个 |
| 20701 | `CS_BattleLogin` | Battle | 3 个 | 2 个 |
| 20703 | `CS_BattleLoading` | Battle | 3 个 | 1 个 |
| 20707 | `CS_BattleHeartBeat` | Battle | 0 个 | 0 个 |
| 20709 | `CS_BattleDeploymentModification` | Battle | 2 个 | 无定义 |
| 20712 | `CS_BattlePlayerReadyForAction` | Battle | 1 个 | 无定义 |
| 20713 | `CS_BattlePlayerAction` | Battle | 2 个 | 无定义 |
| 12443 | `CS_BingoInfo` | Bingo | 1 个 | 1 个 |
| 12445 | `CS_BingoScratch` | Bingo | 1 个 | 2 个 |
| 10403 | `CS_Broadcast` | Broadcast | 0 个 | 1 个 |
| 12416 | `CS_CancelInspirationOrder` | Cancel | 2 个 | 1 个 |
| 10146 | `CS_CdkRedeem` | Cdk | 1 个 | 1 个 |
| 21940 | `CS_ChangeLeader` | Change | 1 个 | 0 个 |
| 22100 | `CS_ChangeLanguage` | Change | 1 个 | 1 个 |
| 20201 | `CS_ClientCreateRoom` | Client | 无定义 | 无定义 |
| 20203 | `CS_ClientJoinRoom` | Client | 无定义 | 无定义 |
| 20205 | `CS_ClientLeaveRoom` | Client | 无定义 | 无定义 |
| 20207 | `CS_ClientMemberReady` | Client | 无定义 | 无定义 |
| 20209 | `CS_ClientMemberKick` | Client | 无定义 | 无定义 |
| 20211 | `CS_ClientStartBattle` | Client | 无定义 | 无定义 |
| 20213 | `CS_ClientRoomList` | Client | 无定义 | 无定义 |
| 20215 | `CS_ClientRoomInfo` | Client | 无定义 | 无定义 |
| 20219 | `CS_ClientChooseGun` | Client | 无定义 | 无定义 |
| 10821 | `CS_CommonQuestTakeReward` | Common | 2 个 | 2 个 |
| 10823 | `CS_CommonQuestTakePhaseReward` | Common | 2 个 | 2 个 |
| 12422 | `CS_ConfirmExchange` | Confirm | 3 个 | 1 个 |
| 20002 | `CS_DarkZonePlayerUpdate` | Dark | 无定义 | 3 个 |
| 20030 | `CS_DarkZoneStep2MapInfo` | Dark | 无定义 | 无定义 |
| 20032 | `CS_DarkZoneStep3MapDynInfo` | Dark | 无定义 | 无定义 |
| 10454 | `CS_DeleteTimeLimitItems` | Delete | 1 个 | 1 个 |
| 10000 | `CS_DevLogin` | Dev | 7 个 | 无定义 |
| 10008 | `CS_DevIsLogin` | Dev | 1 个 | 1 个 |
| 10348 | `CS_DifficultStoryRaid` | Difficult | 2 个 | 3 个 |
| 10350 | `CS_DifficultStoryTakeReward` | Difficult | 无定义 | 无定义 |
| 10354 | `CS_DifficultChapterRaid` | Difficult | 2 个 | 3 个 |
| 10356 | `CS_DifficultChapterTakeReward` | Difficult | 2 个 | 2 个 |
| 20026 | `CS_DismantleEntities` | Dismantle | 1 个 | 1 个 |
| 10426 | `CS_DisplaySetting` | Display | 4 个 | 1 个 |
| 11600 | `CS_Dorm` | Dorm | 无定义 | 无定义 |
| 11602 | `CS_DormBindCharacter` | Dorm | 无定义 | 无定义 |
| 11604 | `CS_DormUnlock` | Dorm | 无定义 | 无定义 |
| 11606 | `CS_DormUpgrade` | Dorm | 无定义 | 无定义 |
| 11608 | `CS_DormSendGift` | Dorm | 无定义 | 无定义 |
| 11610 | `CS_DormDialogue` | Dorm | 无定义 | 无定义 |
| 11612 | `CS_DormCostume` | Dorm | 无定义 | 无定义 |
| 11614 | `CS_DormPlotRecord` | Dorm | 无定义 | 无定义 |
| 11616 | `CS_DormDecoration` | Dorm | 无定义 | 无定义 |
| 22202 | `CS_EnterDungeon` | Enter | 4 个 | 1 个 |
| 12627 | `CS_EventGetEventSigninBpInfo` | Event | 1 个 | 1 个 |
| 12629 | `CS_EventSigninBpGetReward` | Event | 4 个 | 4 个 |
| 23023 | `CS_ExPickThemeReward` | Ex | 1 个 | 1 个 |
| 12418 | `CS_ExchangeInspiration` | Exchange | 2 个 | 1 个 |
| 23208 | `CS_FormationAiPresetModify` | Formation | 2 个 | 2 个 |
| 22300 | `CS_FreeSkinInfo` | Free | 1 个 | 3 个 |
| 22302 | `CS_FreeSkinGetReward` | Free | 2 个 | 1 个 |
| 21938 | `CS_GainSupply` | Gain | 2 个 | 1 个 |
| 21948 | `CS_GainIndividualScoreReward` | Gain | 2 个 | 1 个 |
| 20512 | `CS_GeoWarmUpInfo` | Geo | 1 个 | 2 个 |
| 20514 | `CS_GeoFormalInfo` | Geo | 1 个 | 2 个 |
| 20501 | `CS_GeopoliticStart` | Geopolitic | 2 个 | 2 个 |
| 20503 | `CS_GeopoliticRestore` | Geopolitic | 1 个 | 1 个 |
| 20505 | `CS_GeopoliticalOp` | Geopolitical | 1 个 | 1 个 |
| 20508 | `CS_GeopoliticalQuit` | Geopolitical | 1 个 | 0 个 |
| 20510 | `CS_GeopoliticalSettle` | Geopolitical | 1 个 | 1 个 |
| 20516 | `CS_GeopoliticalCardPreset` | Geopolitical | 4 个 | 3 个 |
| 20518 | `CS_GeopoliticalStageRaid` | Geopolitical | 3 个 | 3 个 |
| 10159 | `CS_GetCareRewards` | Get | 1 个 | 1 个 |
| 10485 | `CS_GetGachaOptionalReward` | Get | 1 个 | 1 个 |
| 10927 | `CS_GetAvgRewards` | Get | 1 个 | 2 个 |
| 11715 | `CS_GetRobotChat` | Get | 0 个 | 1 个 |
| 12302 | `CS_GetBattlepassReward` | Get | 5 个 | 4 个 |
| 12331 | `CS_GetBattlepassInfoTimeLimit` | Get | 0 个 | 2 个 |
| 12333 | `CS_GetBattlepassRewardTimeLimit` | Get | 5 个 | 4 个 |
| 12556 | `CS_GetMiniGameInfo` | Get | 1 个 | 2 个 |
| 12572 | `CS_GetDispatchReward` | Get | 3 个 | 1 个 |
| 21701 | `CS_GetGradeInfo` | Get | 无定义 | 无定义 |
| 22210 | `CS_GetDungeonInfo` | Get | 2 个 | 1 个 |
| 10054 | `CS_GmOperation` | Gm | 2 个 | 无定义 |
| 10210 | `CS_GroupMailReceive` | Group | 0 个 | 0 个 |
| 21970 | `CS_GuildWarChooseInfo` | Guild | 1 个 | 12 个 |
| 21972 | `CS_GuildWarChooseUpdate` | Guild | 2 个 | 5 个 |
| 21980 | `CS_GuildWarExploreInfo` | Guild | 1 个 | 5 个 |
| 21982 | `CS_GuildWarExploreStart` | Guild | 3 个 | 2 个 |
| 21984 | `CS_GuildWarExploreOp` | Guild | 2 个 | 3 个 |
| 22089 | `CS_GuildWarExploreStartV2` | Guild | 3 个 | 3 个 |
| 22091 | `CS_GuildWarExploreOpV2` | Guild | 2 个 | 3 个 |
| 22121 | `CS_GuildWarChooseInfoV2` | Guild | 1 个 | 12 个 |
| 22123 | `CS_GuildWarChooseUpdateV2` | Guild | 2 个 | 5 个 |
| 22131 | `CS_GuildWarExploreInfoV2` | Guild | 1 个 | 5 个 |
| 11122 | `CS_GunLevelUpFinish` | Gun | 无定义 | 无定义 |
| 11124 | `CS_GunLevelUpReduceCd` | Gun | 无定义 | 无定义 |
| 11126 | `CS_GunLevelUpExit` | Gun | 无定义 | 无定义 |
| 10004 | `CS_HeartBeat` | Heart | 0 个 | 0 个 |
| 10110 | `CS_InitUser` | Init | 4 个 | 0 个 |
| 12412 | `CS_InspirationOrders` | Inspiration | 1 个 | 1 个 |
| 12440 | `CS_InspirationInfo` | Inspiration | 1 个 | 3 个 |
| 22206 | `CS_InteractWithGrid` | Interact | 3 个 | 1 个 |
| 21651 | `CS_JigsawInfo` | Jigsaw | 1 个 | 2 个 |
| 21653 | `CS_JigsawCompleteOnePic` | Jigsaw | 2 个 | 2 个 |
| 21655 | `CS_JigsawClaimReward` | Jigsaw | 2 个 | 2 个 |
| 22950 | `CS_JoinBattleGroup` | Join | 0 个 | 2 个 |
| 23130 | `CS_KittyCafeInfo` | Kitty | 1 个 | 2 个 |
| 23132 | `CS_KittyCafeMakeCoffee` | Kitty | 2 个 | 2 个 |
| 23134 | `CS_KittyCafeUnlockCat` | Kitty | 3 个 | 2 个 |
| 23136 | `CS_KittyCafeSetStaff` | Kitty | 2 个 | 2 个 |
| 23140 | `CS_KittyCafe2Info` | Kitty | 1 个 | 2 个 |
| 23142 | `CS_KittyCafe2UnlockCat` | Kitty | 2 个 | 2 个 |
| 23144 | `CS_KittyCafe2SetStaff` | Kitty | 2 个 | 2 个 |
| 23147 | `CS_KittyCafe2SettleLevel` | Kitty | 4 个 | 3 个 |
| 23149 | `CS_KittyCafe2CollectionReward` | Kitty | 2 个 | 3 个 |
| 23152 | `CS_KittyCafe2SettleDailyLevel` | Kitty | 4 个 | 1 个 |
| 23154 | `CS_KittyCafe2AllCollectionReward` | Kitty | 1 个 | 1 个 |
| 23163 | `CS_KittyCafe2InterfaceWithCat` | Kitty | 2 个 | 4 个 |
| 10433 | `CS_LeaderBoard` | LeaderBoard | 2 个 | 4 个 |
| 10435 | `CS_LeaderBoardDetail` | LeaderBoard | 4 个 | 1 个 |
| 22208 | `CS_LeaveDungeon` | Leave | 3 个 | 0 个 |
| 29700 | `CS_LobbyGameInfo` | Lobby | 1 个 | 2 个 |
| 29702 | `CS_LobbyGameStart` | Lobby | 2 个 | 2 个 |
| 29706 | `CS_LobbyGameClaimUltimateRewards` | Lobby | 2 个 | 2 个 |
| 11152 | `CS_LockGunWeaponModLockPlan` | Lock | 2 个 | 2 个 |
| 12000 | `CS_Lounge` | Lounge | 无定义 | 无定义 |
| 12008 | `CS_LoungeDatingAction` | Lounge | 无定义 | 无定义 |
| 12010 | `CS_LoungeSendLetter` | Lounge | 无定义 | 无定义 |
| 12013 | `CS_LoungeTouch` | Lounge | 无定义 | 无定义 |
| 12015 | `CS_LoungeStartAction` | Lounge | 无定义 | 无定义 |
| 12017 | `CS_LoungePlaceFurniture` | Lounge | 无定义 | 无定义 |
| 12020 | `CS_LoungeGetFurnitures` | Lounge | 无定义 | 无定义 |
| 12022 | `CS_LoungeInviteLeave` | Lounge | 无定义 | 无定义 |
| 12024 | `CS_LoungeMark` | Lounge | 无定义 | 无定义 |
| 12029 | `CS_LoungeGetGiftTask` | Lounge | 无定义 | 无定义 |
| 12031 | `CS_LoungeDatingGift` | Lounge | 无定义 | 无定义 |
| 12033 | `CS_LoungeInviteState` | Lounge | 无定义 | 无定义 |
| 12036 | `CS_LoungeChangeClothes` | Lounge | 无定义 | 无定义 |
| 12038 | `CS_LoungeInteraction` | Lounge | 无定义 | 无定义 |
| 12040 | `CS_LoungeUnlockRoom` | Lounge | 无定义 | 无定义 |
| 21801 | `CS_LoveSendGift` | Love | 2 个 | 4 个 |
| 21803 | `CS_LoveSendEventGift` | Love | 1 个 | 3 个 |
| 21806 | `CS_LoveVow` | Love | 1 个 | 2 个 |
| 21808 | `CS_LoveUpgradeDirectly` | Love | 1 个 | 3 个 |
| 12558 | `CS_MiniGameStart` | Mini | 1 个 | 0 个 |
| 12560 | `CS_MiniGameFinish` | Mini | 5 个 | 1 个 |
| 12562 | `CS_MiniGameStageFinish` | Mini | 4 个 | 2 个 |
| 10108 | `CS_ModPortraitFrame` | Mod | 1 个 | 1 个 |
| 10112 | `CS_ModPlayerMotto` | Mod | 2 个 | 1 个 |
| 10114 | `CS_ModPortrait` | Mod | 1 个 | 1 个 |
| 10116 | `CS_ModName` | Mod | 2 个 | 1 个 |
| 10118 | `CS_ModSex` | Mod | 3 个 | 1 个 |
| 10120 | `CS_ModBirthday` | Mod | 1 个 | 1 个 |
| 10122 | `CS_ModMetal` | Mod | 1 个 | 1 个 |
| 10135 | `CS_ModBackgroundCard` | Mod | 1 个 | 1 个 |
| 10155 | `CS_ModBirthdayHide` | Mod | 1 个 | 1 个 |
| 11727 | `CS_MomentFetch` | Moment | 0 个 | 2 个 |
| 11730 | `CS_MomentBless` | Moment | 3 个 | 2 个 |
| 11732 | `CS_MomentBlessAll` | Moment | 0 个 | 3 个 |
| 12408 | `CS_MonopolyInfo` | Monopoly | 1 个 | 8 个 |
| 12424 | `CS_MonopolyStart` | Monopoly | 4 个 | 2 个 |
| 12426 | `CS_MonopolyOp` | Monopoly | 1 个 | 1 个 |
| 12431 | `CS_MonopolyRestore` | Monopoly | 1 个 | 2 个 |
| 12433 | `CS_MonopolyClose` | Monopoly | 1 个 | 0 个 |
| 12437 | `CS_MonopolySettle` | Monopoly | 2 个 | 9 个 |
| 12438 | `CS_MonopolyRaid` | Monopoly | 3 个 | 3 个 |
| 10831 | `CS_MultiQuestTypeTakeReward` | Multi | 1 个 | 1 个 |
| 21301 | `CS_MultiWaveInfo` | Multi | 1 个 | 2 个 |
| 20520 | `CS_NamingCardGroup` | Naming | 3 个 | 2 个 |
| 21503 | `CS_NewbeeTakeFirstRewardV2` | Newbee | 1 个 | 1 个 |
| 21505 | `CS_NewbeeTakeStepRewardV2` | Newbee | 2 个 | 2 个 |
| 10922 | `CS_NpcChangeCostume` | Npc | 2 个 | 无定义 |
| 10920 | `CS_Npcs` | Npcs | 0 个 | 1 个 |
| 11520 | `CS_NrtPvpSeasonSettleUpdate` | Nrt | 无定义 | 1 个 |
| 20705 | `CS_OnlineGameStageInfo` | Online | 1 个 | 3 个 |
| 12538 | `CS_OpenBingoCard` | Open | 2 个 | 2 个 |
| 22204 | `CS_OpenGrid` | Open | 3 个 | 1 个 |
| 22322 | `CS_OperationMiniGameInfo` | Operation | 1 个 | 3 个 |
| 22324 | `CS_OperationMiniGameStart` | Operation | 2 个 | 2 个 |
| 22326 | `CS_OperationMiniGameFinish` | Operation | 5 个 | 7 个 |
| 10594 | `CS_OtherUserBriefList` | Other | 1 个 | 2 个 |
| 10596 | `CS_OtherUserDisplayBoard` | Other | 1 个 | 3 个 |
| 10598 | `CS_OtherUserBrief` | Other | 1 个 | 3 个 |
| 21601 | `CS_PazzleStageInfo` | Pazzle | 1 个 | 2 个 |
| 21603 | `CS_PazzleStageGetReward` | Pazzle | 2 个 | 2 个 |
| 10153 | `CS_PrefacePass` | Preface | 0 个 | 1 个 |
| 11538 | `CS_PvpCycleReward` | Pvp | 1 个 | 1 个 |
| 10804 | `CS_QuestTakeReward` | Quest | 无定义 | 无定义 |
| 10337 | `CS_Raid` | Raid | 2 个 | 4 个 |
| 10437 | `CS_RealRanking` | RealRanking | 1 个 | 2 个 |
| 12420 | `CS_RefreshInspirationOrder` | Refresh | 1 个 | 1 个 |
| 11200 | `CS_Resource` | Resource | 0 个 | 1 个 |
| 23000 | `CS_RichManData` | Rich | 1 个 | 2 个 |
| 23002 | `CS_RichManStartGame` | Rich | 4 个 | 2 个 |
| 23004 | `CS_RichManResume` | Rich | 1 个 | 2 个 |
| 23006 | `CS_RichManSettleGame` | Rich | 1 个 | 10 个 |
| 23008 | `CS_RichManCmd` | Rich | 2 个 | 1 个 |
| 23012 | `CS_RichManRank` | Rich | 2 个 | 2 个 |
| 21720 | `CS_RougeMapSync` | Rouge | 无定义 | 无定义 |
| 21725 | `CS_RougeSelectNodeChoose` | Rouge | 无定义 | 无定义 |
| 21727 | `CS_RougeSupplyNodeChoose` | Rouge | 无定义 | 无定义 |
| 21729 | `CS_RougeBattleNodeChoose` | Rouge | 无定义 | 无定义 |
| 21731 | `CS_RougeShopNodeChoose` | Rouge | 无定义 | 无定义 |
| 21733 | `CS_RougeGetReward` | Rouge | 无定义 | 无定义 |
| 21736 | `CS_RougeChooseChipReward` | Rouge | 无定义 | 无定义 |
| 21739 | `CS_RougeEnterNode` | Rouge | 无定义 | 无定义 |
| 21741 | `CS_RougeExitNode` | Rouge | 无定义 | 无定义 |
| 21743 | `CS_RougeGameReward` | Rouge | 无定义 | 无定义 |
| 21744 | `CS_RougeStartMap` | Rouge | 无定义 | 无定义 |
| 23107 | `CS_RougeNodeOpen` | Rouge | 2 个 | 2 个 |
| 23109 | `CS_RougeNodeInteract` | Rouge | 4 个 | 2 个 |
| 23123 | `CS_RougeNodePreview` | Rouge | 2 个 | 2 个 |
| 21400 | `CS_SandBoxInfo` | Sand | 1 个 | 1 个 |
| 21402 | `CS_SandBoxSetContract` | Sand | 3 个 | 4 个 |
| 21404 | `CS_SandBoxOccupyGrid` | Sand | 2 个 | 2 个 |
| 21406 | `CS_SandBoxTicketMove` | Sand | 3 个 | 8 个 |
| 21408 | `CS_SandBoxRaid` | Sand | 3 个 | 1 个 |
| 21410 | `CS_SandBoxContractSettle` | Sand | 2 个 | 2 个 |
| 21413 | `CS_SandBoxTicketStart` | Sand | 2 个 | 1 个 |
| 21415 | `CS_SandBoxTicketReset` | Sand | 2 个 | 1 个 |
| 21418 | `CS_SandBoxTakeChallengeReward` | Sand | 4 个 | 4 个 |
| 21426 | `CS_SandBoxGetRank` | Sand | 5 个 | 6 个 |
| 21428 | `CS_SandBoxTakeRankReward` | Sand | 2 个 | 1 个 |
| 10445 | `CS_SetPersonalInformationSetting` | Set | 1 个 | 1 个 |
| 10447 | `CS_SetNameCardGameplaySlots` | Set | 1 个 | 1 个 |
| 10469 | `CS_SetNameCardCollectionSlots` | Set | 2 个 | 2 个 |
| 10475 | `CS_SetNameCardTheme` | Set | 1 个 | 1 个 |
| 21761 | `CS_ShootspaceInfo` | Shootspace | 1 个 | 5 个 |
| 21763 | `CS_ShootspaceStart` | Shootspace | 3 个 | 2 个 |
| 21765 | `CS_ShootspaceFinish` | Shootspace | 6 个 | 8 个 |
| 21767 | `CS_ShootspaceGetTalent` | Shootspace | 2 个 | 3 个 |
| 10638 | `CS_SocialBlackList` | Social | 0 个 | 1 个 |
| 10640 | `CS_SocialBlackSet` | Social | 1 个 | 1 个 |
| 10642 | `CS_SocialBlackRemove` | Social | 1 个 | 1 个 |
| 10524 | `CS_StoreCartGoodChange` | Store | 2 个 | 2 个 |
| 10526 | `CS_StoreCartGoodSelected` | Store | 1 个 | 2 个 |
| 10528 | `CS_StoreCartBatchGoodSelected` | Store | 2 个 | 2 个 |
| 10924 | `CS_StoreTouchGelinna` | Store | 无定义 | 无定义 |
| 22047 | `CS_SupportFormationModify` | Support | 3 个 | 2 个 |
| 22049 | `CS_SupportFormationModifyName` | Support | 3 个 | 2 个 |
| 22051 | `CS_SupportFormationAmmunitionSequence` | Support | 3 个 | 3 个 |
| 22053 | `CS_SupportFormationModifyBaseChip` | Support | 2 个 | 2 个 |
| 22055 | `CS_SupportFormationModifyCoreChip` | Support | 2 个 | 2 个 |
| 22081 | `CS_SupportFormationSetBattleFormationId` | Support | 1 个 | 1 个 |
| 11302 | `CS_TakeAchieveRewards` | Take | 无定义 | 无定义 |
| 11306 | `CS_TakeAchieveTagReward` | Take | 无定义 | 无定义 |
| 12404 | `CS_TakeWarmUpPhaseReward` | Take | 2 个 | 2 个 |
| 12543 | `CS_TakeBingoExtraReward` | Take | 3 个 | 0 个 |
| 21703 | `CS_TakeGradeReward` | Take | 无定义 | 无定义 |
| 10006 | `CS_Test` | Test | 1 个 | 1 个 |
| 10050 | `CS_TestProtocol` | Test | 1 个 | 1 个 |
| 12398 | `CS_ThemeCheckInQuestionInfo` | Theme | 1 个 | 4 个 |
| 12400 | `CS_ThemeActivityInfo` | Theme | 1 个 | 7 个 |
| 12402 | `CS_ThemeAnswerQuestion` | Theme | 2 个 | 2 个 |
| 23254 | `CS_ThemeMiniGameFinish` | Theme | 11 个 | 12 个 |
| 23258 | `CS_ThemeMiniGameRank` | Theme | 4 个 | 4 个 |
| 23262 | `CS_ThemeMiniGameRecordRedPoint` | Theme | 3 个 | 3 个 |
| 10644 | `CS_ThirdPartSocialBlackSync` | Third | 1 个 | 2 个 |
| 23014 | `CS_TimeZone` | Time | 0 个 | 1 个 |
| 21751 | `CS_TpsShootInfo` | Tps | 1 个 | 4 个 |
| 21753 | `CS_TpsShootStart` | Tps | 5 个 | 0 个 |
| 21755 | `CS_TpsShootFinish` | Tps | 7 个 | 14 个 |
| 21757 | `CS_TpsShootRank` | Tps | 3 个 | 3 个 |
| 12534 | `CS_TreasureLvUp` | Treasure | 1 个 | 2 个 |
| 11900 | `CS_UavRevelant` | Uav | 0 个 | 1 个 |
| 11904 | `CS_UavArmLevelUp` | Uav | 1 个 | 1 个 |
| 11906 | `CS_UavArmInstall` | Uav | 2 个 | 1 个 |
| 11910 | `CS_UavUpGrade` | Uav | 0 个 | 1 个 |
| 11908 | `CS_UnlockUavArm` | Unlock | 1 个 | 1 个 |
| 11938 | `CS_UnlockFinalMode` | Unlock | 0 个 | 1 个 |
| 12540 | `CS_UnlockAdvancedReward` | Unlock | 1 个 | 0 个 |
| 21705 | `CS_UnlockTalent` | Unlock | 无定义 | 无定义 |
| 10494 | `CS_UpdateSettingEndlessTowerShare` | Update | 1 个 | 1 个 |
| 10452 | `CS_UseGiftPick` | Use | 3 个 | 2 个 |
| 11219 | `CS_UseCustomizedGift` | Use | 4 个 | 2 个 |

## Achievement

### 11300 `CS_Achievement`

**请求 CS_Achievement**

_proto 中无定义_

**响应 SC_Achievement**

_proto 中无定义_

## Active

### 12410 `CS_ActiveInspiration`

**请求 CS_ActiveInspiration**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_ActiveInspiration**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `LCBAIHPPGOI` | `uint32` | singular |
| 2 | `record` | `map<uint32, uint32>` | singular |

## Activity

### 12605 `CS_ActivityPaidSigninGetInfo`

**请求 CS_ActivityPaidSigninGetInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `BDINMNMOOGL` | `uint32` | repeated |

**响应 SC_ActivityPaidSigninGetInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `HBNFOKFOOMO` | `NJBCAAHOLBO` | repeated |

### 12609 `CS_ActivityPaidSigninClaimReward`

**请求 CS_ActivityPaidSigninClaimReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `reward_id` | `uint32` | singular |

**响应 SC_ActivityPaidSigninClaimReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `HBNFOKFOOMO` | `NJBCAAHOLBO` | singular |

### 12611 `CS_ActivityPaidSigninClaimAllRewards`

**请求 CS_ActivityPaidSigninClaimAllRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

**响应 SC_ActivityPaidSigninClaimAllRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `HBNFOKFOOMO` | `NJBCAAHOLBO` | singular |

### 12618 `CS_ActivityThreeDimensionsAmoGetInfo`

**请求 CS_ActivityThreeDimensionsAmoGetInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

**响应 SC_ActivityThreeDimensionsAmoGetInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `OFLLFNJOIOA` | `JOBMDFAEAEE` | singular |

### 12620 `CS_ActivityThreeDimensionsAmoGetReward`

**请求 CS_ActivityThreeDimensionsAmoGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `KNMAPOCKMCJ` | `uint32` | singular |

**响应 SC_ActivityThreeDimensionsAmoGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `KNMAPOCKMCJ` | `uint32` | singular |

### 12622 `CS_ActivityThreeDimensionsAmoGetSpecialReward`

**请求 CS_ActivityThreeDimensionsAmoGetSpecialReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

**响应 SC_ActivityThreeDimensionsAmoGetSpecialReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

## Add

### 11717 `CS_AddRobotChat`

**请求 CS_AddRobotChat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `message_list` | `AMessage` | repeated |

**响应 SC_AddRobotChat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `message_list` | `RobotChatMessageForClient` | repeated |
| 2 | `uid` | `uint32` | singular |

### 12414 `CS_AddInspirationOrder`

**请求 CS_AddInspirationOrder**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `MGOMIAPJDMF` | `uint32` | singular |
| 3 | `IFPPJGAPBHP` | `uint32` | singular |

**响应 SC_AddInspirationOrder**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `JLNNIMBCOME` | `HFKKJLDANMK` | singular |

## Afk

### 29241 `CS_AfkAssistantStart`

**请求 CS_AfkAssistantStart**

_空消息（无字段）_

**响应 SC_AfkAssistantStart**

_空消息（无字段）_

### 29243 `CS_AfkAssistantEnd`

**请求 CS_AfkAssistantEnd**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `reason` | `uint32` | singular |

**响应 SC_AfkAssistantEnd**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 4 | `NLHOADMCIEL` | `map<uint32, IHAAKGFOEGK>` | singular |

### 29245 `CS_AfkAssistantInfo`

**请求 CS_AfkAssistantInfo**

_空消息（无字段）_

**响应 SC_AfkAssistantInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `data` | `LBMHFNEHFCP` | singular |

### 29247 `CS_AfkAssistantSetInfo`

**请求 CS_AfkAssistantSetInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `info` | `ABAHIONHKPP` | singular |

**响应 SC_AfkAssistantSetInfo**

_空消息（无字段）_

### 29249 `CS_AfkAssistantSetSeq`

**请求 CS_AfkAssistantSetSeq**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `LEKFONGLCIJ` | `uint32` | repeated |

**响应 SC_AfkAssistantSetSeq**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `LEKFONGLCIJ` | `uint32` | repeated |

## Assistant

### 10424 `CS_AssistantRewardPick`

**请求 CS_AssistantRewardPick**

_空消息（无字段）_

**响应 SC_AssistantRewardPick**

_空消息（无字段）_

## Async

### 22968 `CS_AsyncDefendSequence`

**请求 CS_AsyncDefendSequence**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `queue` | `uint32` | repeated |

**响应 SC_AsyncDefendSequence**

_proto 中无定义_

### 22970 `CS_AsyncModifyDefend`

**请求 CS_AsyncModifyDefend**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `used` | `JJBIMDPMPJF.QuestTag` | singular |

**响应 SC_AsyncModifyDefend**

_空消息（无字段）_

## Back

### 10905 `CS_BackAdjutantSet`

**请求 CS_BackAdjutantSet**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `adjutants` | `uint32` | repeated |

**响应 SC_BackAdjutantSet**

_空消息（无字段）_

## Battle

### 20701 `CS_BattleLogin`

**请求 CS_BattleLogin**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |
| 2 | `battle_id` | `uint64` | singular |
| 3 | `token` | `string` | singular |

**响应 SC_BattleLogin**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `PPCNJLFKDHA` | `NGMHEFFFKED` | singular |
| 2 | `MCCLKFALMGM` | `int64` | singular |

### 20703 `CS_BattleLoading`

**请求 CS_BattleLoading**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `battle_id` | `uint64` | singular |
| 2 | `KKLABAKPAPI` | `uint32` | singular |
| 3 | `JONLCAGBGJE` | `bool` | singular |

**响应 SC_BattleLoading**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `users` | `BINLCPENJBP` | repeated |

### 20707 `CS_BattleHeartBeat`

**请求 CS_BattleHeartBeat**

_空消息（无字段）_

**响应 SC_BattleHeartBeat**

_空消息（无字段）_

### 20709 `CS_BattleDeploymentModification`

**请求 CS_BattleDeploymentModification**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `CKLLNOJHKFN` | `MCCEAPPDBGA` | repeated |
| 2 | `JONLCAGBGJE` | `bool` | singular |

**响应 SC_BattleDeploymentModification**

_proto 中无定义_

### 20712 `CS_BattlePlayerReadyForAction`

**请求 CS_BattlePlayerReadyForAction**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GNONOPGMIFC` | `uint64` | singular |

**响应 SC_BattlePlayerReadyForAction**

_proto 中无定义_

### 20713 `CS_BattlePlayerAction`

**请求 CS_BattlePlayerAction**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GNONOPGMIFC` | `uint64` | singular |
| 2 | `op` | `NBCOP` | singular |

**响应 SC_BattlePlayerAction**

_proto 中无定义_

## Bingo

### 12443 `CS_BingoInfo`

**请求 CS_BingoInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_BingoInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `info` | `GCFCPFCBMGO` | singular |

### 12445 `CS_BingoScratch`

**请求 CS_BingoScratch**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_BingoScratch**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `PACIJNCJNCN` | `uint32` | repeated |
| 2 | `MAGGDJHGLDD` | `uint32` | repeated |

## Broadcast

### 10403 `CS_Broadcast`

**请求 CS_Broadcast**

_空消息（无字段）_

**响应 SC_Broadcast**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `broadcasts` | `map<uint32, Broadcast>` | singular |

## Cancel

### 12416 `CS_CancelInspirationOrder`

**请求 CS_CancelInspirationOrder**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `NFBNKJFLJGP` | `uint64` | singular |

**响应 SC_CancelInspirationOrder**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `NFBNKJFLJGP` | `uint64` | singular |

## Cdk

### 10146 `CS_CdkRedeem`

**请求 CS_CdkRedeem**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `cdk_code` | `string` | singular |

**响应 SC_CdkRedeem**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `redeem_result` | `int32` | singular |

## Change

### 21940 `CS_ChangeLeader`

**请求 CS_ChangeLeader**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ENNGLKNAAOI` | `uint64` | singular |

**响应 SC_ChangeLeader**

_空消息（无字段）_

### 22100 `CS_ChangeLanguage`

**请求 CS_ChangeLanguage**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `NEPCNGPCCKE` | `string` | singular |

**响应 SC_ChangeLanguage**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `NEPCNGPCCKE` | `string` | singular |

## Client

### 20201 `CS_ClientCreateRoom`

**请求 CS_ClientCreateRoom**

_proto 中无定义_

**响应 SC_ClientCreateRoom**

_proto 中无定义_

### 20203 `CS_ClientJoinRoom`

**请求 CS_ClientJoinRoom**

_proto 中无定义_

**响应 SC_ClientJoinRoom**

_proto 中无定义_

### 20205 `CS_ClientLeaveRoom`

**请求 CS_ClientLeaveRoom**

_proto 中无定义_

**响应 SC_ClientLeaveRoom**

_proto 中无定义_

### 20207 `CS_ClientMemberReady`

**请求 CS_ClientMemberReady**

_proto 中无定义_

**响应 SC_ClientMemberReady**

_proto 中无定义_

### 20209 `CS_ClientMemberKick`

**请求 CS_ClientMemberKick**

_proto 中无定义_

**响应 SC_ClientMemberKick**

_proto 中无定义_

### 20211 `CS_ClientStartBattle`

**请求 CS_ClientStartBattle**

_proto 中无定义_

**响应 SC_ClientStartBattle**

_proto 中无定义_

### 20213 `CS_ClientRoomList`

**请求 CS_ClientRoomList**

_proto 中无定义_

**响应 SC_ClientRoomList**

_proto 中无定义_

### 20215 `CS_ClientRoomInfo`

**请求 CS_ClientRoomInfo**

_proto 中无定义_

**响应 SC_ClientRoomInfo**

_proto 中无定义_

### 20219 `CS_ClientChooseGun`

**请求 CS_ClientChooseGun**

_proto 中无定义_

**响应 SC_ClientChooseGun**

_proto 中无定义_

## Common

### 10821 `CS_CommonQuestTakeReward`

**请求 CS_CommonQuestTakeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `CommonQuestCounters.Type` | singular |
| 2 | `quest_id` | `uint32` | repeated |

**响应 SC_CommonQuestTakeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `CommonQuestCounters.Type` | singular |
| 2 | `quest_id` | `uint32` | repeated |

### 10823 `CS_CommonQuestTakePhaseReward`

**请求 CS_CommonQuestTakePhaseReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `CommonQuestCounters.Type` | singular |
| 2 | `phase_id` | `uint32` | repeated |

**响应 SC_CommonQuestTakePhaseReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `CommonQuestCounters.Type` | singular |
| 2 | `phase_id` | `uint32` | repeated |

## Confirm

### 12422 `CS_ConfirmExchange`

**请求 CS_ConfirmExchange**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `NFBNKJFLJGP` | `uint64` | singular |
| 3 | `HBAMJGHAFIF` | `uint64` | singular |

**响应 SC_ConfirmExchange**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `NFBNKJFLJGP` | `uint64` | singular |

## Dark

### 20002 `CS_DarkZonePlayerUpdate`

**请求 CS_DarkZonePlayerUpdate**

_proto 中无定义_

**响应 SC_DarkZonePlayerUpdate**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `seq` | `uint64` | singular |
| 2 | `player` | `DarkZonePlayer.Update` | repeated |
| 3 | `map` | `DLJLAHEPBLI.Update` | repeated |

### 20030 `CS_DarkZoneStep2MapInfo`

**请求 CS_DarkZoneStep2MapInfo**

_proto 中无定义_

**响应 SC_DarkZoneStep2MapInfo**

_proto 中无定义_

### 20032 `CS_DarkZoneStep3MapDynInfo`

**请求 CS_DarkZoneStep3MapDynInfo**

_proto 中无定义_

**响应 SC_DarkZoneStep3MapDynInfo**

_proto 中无定义_

## Delete

### 10454 `CS_DeleteTimeLimitItems`

**请求 CS_DeleteTimeLimitItems**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `items` | `uint32` | repeated |

**响应 SC_DeleteTimeLimitItems**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `items` | `uint32` | repeated |

## Dev

### 10000 `CS_DevLogin`

**请求 CS_DevLogin**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |
| 2 | `test` | `bool` | singular |
| 10 | `reconnect` | `bool` | singular |
| 11 | `stc_version` | `string` | singular |
| 20 | `platform` | `uint32` | singular |
| 30 | `oss_param` | `OssClientParam` | singular |
| 40 | `NEPCNGPCCKE` | `string` | singular |

**响应 SC_DevLogin**

_proto 中无定义_

### 10008 `CS_DevIsLogin`

**请求 CS_DevIsLogin**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |

**响应 SC_DevIsLogin**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `logged` | `bool` | singular |

## Difficult

### 10348 `CS_DifficultStoryRaid`

**请求 CS_DifficultStoryRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `stage_id` | `uint32` | singular |
| 2 | `num` | `uint32` | singular |

**响应 SC_DifficultStoryRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `stage_id` | `uint32` | singular |
| 2 | `num` | `uint32` | singular |
| 3 | `drop` | `StageTotalDrop` | singular |

### 10350 `CS_DifficultStoryTakeReward`

**请求 CS_DifficultStoryTakeReward**

_proto 中无定义_

**响应 SC_DifficultStoryTakeReward**

_proto 中无定义_

### 10354 `CS_DifficultChapterRaid`

**请求 CS_DifficultChapterRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `chapter` | `uint32` | singular |
| 2 | `num` | `uint32` | singular |

**响应 SC_DifficultChapterRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `chapter` | `uint32` | singular |
| 2 | `total_num` | `uint32` | singular |
| 3 | `total_raid` | `uint32` | singular |

### 10356 `CS_DifficultChapterTakeReward`

**请求 CS_DifficultChapterTakeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `chapter_id` | `uint32` | singular |
| 3 | `reward_ids` | `uint32` | repeated |

**响应 SC_DifficultChapterTakeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `chapter_id` | `uint32` | singular |
| 3 | `reward_ids` | `uint32` | repeated |

## Dismantle

### 20026 `CS_DismantleEntities`

**请求 CS_DismantleEntities**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ids` | `uint64` | repeated |

**响应 SC_DismantleEntities**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ids` | `uint64` | repeated |

## Display

### 10426 `CS_DisplaySetting`

**请求 CS_DisplaySetting**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GGOLBAILKIO` | `uint32` | repeated |
| 1 | `gun_id` | `uint32` | singular |
| 2 | `KODBGINIGOL` | `MKMAFGIOPAN` | repeated |
| 2 | `costume_id` | `uint32` | singular |

**响应 SC_DisplaySetting**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `DELPACHDBFG` | `HLDHKCBIDLJ` | repeated |

## Dorm

### 11600 `CS_Dorm`

**请求 CS_Dorm**

_proto 中无定义_

**响应 SC_Dorm**

_proto 中无定义_

### 11602 `CS_DormBindCharacter`

**请求 CS_DormBindCharacter**

_proto 中无定义_

**响应 SC_DormBindCharacter**

_proto 中无定义_

### 11604 `CS_DormUnlock`

**请求 CS_DormUnlock**

_proto 中无定义_

**响应 SC_DormUnlock**

_proto 中无定义_

### 11606 `CS_DormUpgrade`

**请求 CS_DormUpgrade**

_proto 中无定义_

**响应 SC_DormUpgrade**

_proto 中无定义_

### 11608 `CS_DormSendGift`

**请求 CS_DormSendGift**

_proto 中无定义_

**响应 SC_DormSendGift**

_proto 中无定义_

### 11610 `CS_DormDialogue`

**请求 CS_DormDialogue**

_proto 中无定义_

**响应 SC_DormDialogue**

_proto 中无定义_

### 11612 `CS_DormCostume`

**请求 CS_DormCostume**

_proto 中无定义_

**响应 SC_DormCostume**

_proto 中无定义_

### 11614 `CS_DormPlotRecord`

**请求 CS_DormPlotRecord**

_proto 中无定义_

**响应 SC_DormPlotRecord**

_proto 中无定义_

### 11616 `CS_DormDecoration`

**请求 CS_DormDecoration**

_proto 中无定义_

**响应 SC_DormDecoration**

_proto 中无定义_

## Enter

### 22202 `CS_EnterDungeon`

**请求 CS_EnterDungeon**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OHPHNKCEGCM` | `uint32` | singular |
| 3 | `NDKGOAHEAMJ` | `DEGPONJCLFF` | repeated |
| 4 | `IPCNPGBIKHK` | `uint32` | repeated |

**响应 SC_EnterDungeon**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `KPDINJGFBDG` | `NDAENPPJNIB` | singular |

## Event

### 12627 `CS_EventGetEventSigninBpInfo`

**请求 CS_EventGetEventSigninBpInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

**响应 SC_EventGetEventSigninBpInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `BNLAGAGNIEA` | `GDPBHBFMBMJ` | singular |

### 12629 `CS_EventSigninBpGetReward`

**请求 CS_EventSigninBpGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `idx` | `uint32` | singular |
| 3 | `MPNGHAKGLDM` | `bool` | singular |
| 4 | `KEDKPPDFAHD` | `bool` | singular |

**响应 SC_EventSigninBpGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `idx` | `uint32` | singular |
| 3 | `MPNGHAKGLDM` | `bool` | singular |
| 4 | `KEDKPPDFAHD` | `bool` | singular |

## Ex

### 23023 `CS_ExPickThemeReward`

**请求 CS_ExPickThemeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_ExPickThemeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `rewards` | `map<uint32, uint32>` | singular |

## Exchange

### 12418 `CS_ExchangeInspiration`

**请求 CS_ExchangeInspiration**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `NFBNKJFLJGP` | `uint64` | singular |

**响应 SC_ExchangeInspiration**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `NFBNKJFLJGP` | `uint64` | singular |

## Formation

### 23208 `CS_FormationAiPresetModify`

**请求 CS_FormationAiPresetModify**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `preset_id` | `uint32` | singular |
| 2 | `OGNHICHKFAD` | `BattleAiGun` | repeated |

**响应 SC_FormationAiPresetModify**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `preset_id` | `uint32` | singular |
| 2 | `OGNHICHKFAD` | `BattleAiGun` | repeated |

## Free

### 22300 `CS_FreeSkinInfo`

**请求 CS_FreeSkinInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

**响应 SC_FreeSkinInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `CFOCLIHKKJL` | `uint32` | repeated |
| 3 | `BDMFDKACPPI` | `map<uint32, OEJOKJAACAO>` | singular |

### 22302 `CS_FreeSkinGetReward`

**请求 CS_FreeSkinGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `reward_id` | `uint32` | singular |

**响应 SC_FreeSkinGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

## Gain

### 21938 `CS_GainSupply`

**请求 CS_GainSupply**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `HBJDLKNJMCE` | `uint64` | singular |
| 2 | `JMCPOOICGIF` | `bool` | singular |

**响应 SC_GainSupply**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `JOKLGHEGECD` | `IMOIGLKCFPI` | repeated |

### 21948 `CS_GainIndividualScoreReward`

**请求 CS_GainIndividualScoreReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `JMCPOOICGIF` | `bool` | singular |

**响应 SC_GainIndividualScoreReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ILDJDPKPOFE` | `uint32` | repeated |

## Geo

### 20512 `CS_GeoWarmUpInfo`

**请求 CS_GeoWarmUpInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_GeoWarmUpInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `NOFCDNDEEEK` | `MDKEPKEFKFE` | singular |
| 2 | `room` | `MBJMMEPDLIO` | singular |

### 20514 `CS_GeoFormalInfo`

**请求 CS_GeoFormalInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_GeoFormalInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `MKDFMMEOCGH` | `LFNFHOKCAGF` | singular |
| 2 | `room` | `MBJMMEPDLIO` | singular |

## Geopolitic

### 20501 `CS_GeopoliticStart`

**请求 CS_GeopoliticStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |

**响应 SC_GeopoliticStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `APKPGIIILDA` | `uint32` | singular |
| 2 | `DMANPLMCCPG` | `KJPOHLCCMNP` | singular |

### 20503 `CS_GeopoliticRestore`

**请求 CS_GeopoliticRestore**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_GeopoliticRestore**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `DMANPLMCCPG` | `KJPOHLCCMNP` | singular |

## Geopolitical

### 20505 `CS_GeopoliticalOp`

**请求 CS_GeopoliticalOp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `op` | `AOANKMGNKJA` | singular |

**响应 SC_GeopoliticalOp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `code` | `AOANKMGNKJA.FFNAADNFIMB` | singular |

### 20508 `CS_GeopoliticalQuit`

**请求 CS_GeopoliticalQuit**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `APKPGIIILDA` | `uint32` | singular |

**响应 SC_GeopoliticalQuit**

_空消息（无字段）_

### 20510 `CS_GeopoliticalSettle`

**请求 CS_GeopoliticalSettle**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `APKPGIIILDA` | `uint32` | singular |

**响应 SC_GeopoliticalSettle**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `result` | `IGEHNGMBAKF` | singular |

### 20516 `CS_GeopoliticalCardPreset`

**请求 CS_GeopoliticalCardPreset**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `KNNLHDNENDH` | `uint32` | singular |
| 3 | `LHLLCBJLMOE` | `map<uint32, uint32>` | singular |
| 4 | `name` | `string` | singular |

**响应 SC_GeopoliticalCardPreset**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `KNNLHDNENDH` | `uint32` | singular |
| 2 | `LHLLCBJLMOE` | `map<uint32, uint32>` | singular |
| 3 | `name` | `string` | singular |

### 20518 `CS_GeopoliticalStageRaid`

**请求 CS_GeopoliticalStageRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |
| 3 | `PBJFCONNMBB` | `uint32` | singular |

**响应 SC_GeopoliticalStageRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `PBJFCONNMBB` | `uint32` | singular |
| 3 | `drops` | `map<uint32, uint32>` | singular |

## Get

### 10159 `CS_GetCareRewards`

**请求 CS_GetCareRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `reward_id` | `uint32` | singular |

**响应 SC_GetCareRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `reward_id` | `uint32` | singular |

### 10485 `CS_GetGachaOptionalReward`

**请求 CS_GetGachaOptionalReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

**响应 SC_GetGachaOptionalReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

### 10927 `CS_GetAvgRewards`

**请求 CS_GetAvgRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `avg_id` | `uint32` | singular |

**响应 SC_GetAvgRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `avg_id` | `uint32` | singular |
| 2 | `rewards` | `map<uint32, uint32>` | singular |

### 11715 `CS_GetRobotChat`

**请求 CS_GetRobotChat**

_空消息（无字段）_

**响应 SC_GetRobotChat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `robot_chat` | `RobotChats` | singular |

### 12302 `CS_GetBattlepassReward`

**请求 CS_GetBattlepassReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `BattlepassType` | singular |
| 2 | `reward_level` | `uint32` | singular |
| 4 | `reward_type` | `BpRewardGetType` | singular |
| 5 | `OOHCIIFGABF` | `map<uint32, JMAEFBJLBAC>` | singular |
| 6 | `EDKCBGOCEGB` | `map<uint32, JMAEFBJLBAC>` | singular |

**响应 SC_GetBattlepassReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `BattlepassType` | singular |
| 2 | `reward_level` | `uint32` | singular |
| 4 | `left_reward_num` | `uint32` | singular |
| 5 | `reward_type` | `BpRewardGetType` | singular |

### 12331 `CS_GetBattlepassInfoTimeLimit`

**请求 CS_GetBattlepassInfoTimeLimit**

_空消息（无字段）_

**响应 SC_GetBattlepassInfoTimeLimit**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `battlepass` | `Battlepass` | singular |
| 2 | `share_expire` | `int64` | singular |

### 12333 `CS_GetBattlepassRewardTimeLimit`

**请求 CS_GetBattlepassRewardTimeLimit**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `BattlepassType` | singular |
| 2 | `reward_level` | `uint32` | singular |
| 4 | `reward_type` | `BpRewardGetType` | singular |
| 5 | `OOHCIIFGABF` | `map<uint32, JMAEFBJLBAC>` | singular |
| 6 | `EDKCBGOCEGB` | `map<uint32, JMAEFBJLBAC>` | singular |

**响应 SC_GetBattlepassRewardTimeLimit**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `BattlepassType` | singular |
| 2 | `reward_level` | `uint32` | singular |
| 4 | `left_reward_num` | `uint32` | singular |
| 5 | `reward_type` | `BpRewardGetType` | singular |

### 12556 `CS_GetMiniGameInfo`

**请求 CS_GetMiniGameInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

**响应 SC_GetMiniGameInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `DMANPLMCCPG` | `NIPCKNMLFAK` | singular |
| 2 | `DAJJGHEKODD` | `map<uint32, CIPEIDNGGEJ>` | singular |

### 12572 `CS_GetDispatchReward`

**请求 CS_GetDispatchReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `task_id` | `uint32` | singular |
| 3 | `index` | `int32` | singular |

**响应 SC_GetDispatchReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `task` | `Store` | singular |

### 21701 `CS_GetGradeInfo`

**请求 CS_GetGradeInfo**

_proto 中无定义_

**响应 SC_GetGradeInfo**

_proto 中无定义_

### 22210 `CS_GetDungeonInfo`

**请求 CS_GetDungeonInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OHPHNKCEGCM` | `uint32` | singular |

**响应 SC_GetDungeonInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `KPDINJGFBDG` | `NDAENPPJNIB` | singular |

## Gm

### 10054 `CS_GmOperation`

**请求 CS_GmOperation**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `instruction` | `string` | singular |
| 2 | `macro` | `uint32` | singular |

**响应 SC_GmOperation**

_proto 中无定义_

## Group

### 10210 `CS_GroupMailReceive`

**请求 CS_GroupMailReceive**

_空消息（无字段）_

**响应 SC_GroupMailReceive**

_空消息（无字段）_

## Guild

### 21970 `CS_GuildWarChooseInfo`

**请求 CS_GuildWarChooseInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |

**响应 SC_GuildWarChooseInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `phase_id` | `uint32` | singular |
| 3 | `AELCJIDJPCB` | `uint32` | singular |
| 4 | `MLHNBJOHAHK` | `uint32` | singular |
| 5 | `PCDNOLBEHOM` | `map<uint32, uint32>` | singular |
| 6 | `DPBEBMJHFLO` | `map<uint32, uint32>` | singular |
| 7 | `MPBPMJOCFFM` | `map<uint32, DECPDDBMLKB>` | singular |
| 8 | `GAHKOGOCKLE` | `DPFFHEHCAFF` | repeated |
| 9 | `GGJPIBBBILM` | `JHIKBHEDKHA` | singular |
| 10 | `LHCJFEJKJHN` | `map<uint32, uint32>` | singular |
| 11 | `AHKKMMILPBG` | `map<uint32, uint32>` | singular |
| 12 | `KDANMBKHBNP` | `bool` | singular |

### 21972 `CS_GuildWarChooseUpdate`

**请求 CS_GuildWarChooseUpdate**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `AELCJIDJPCB` | `uint32` | singular |

**响应 SC_GuildWarChooseUpdate**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `phase_id` | `uint32` | singular |
| 3 | `AELCJIDJPCB` | `uint32` | singular |
| 4 | `MLHNBJOHAHK` | `uint32` | singular |
| 5 | `PCDNOLBEHOM` | `map<uint32, uint32>` | singular |

### 21980 `CS_GuildWarExploreInfo`

**请求 CS_GuildWarExploreInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |

**响应 SC_GuildWarExploreInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `CKHBBAMNGDF` | `bool` | singular |
| 3 | `area_id` | `uint32` | singular |
| 4 | `CGIECIHKEBP` | `uint32` | repeated |
| 6 | `GPHMGKGKOMI` | `map<uint32, uint32>` | singular |

### 21982 `CS_GuildWarExploreStart`

**请求 CS_GuildWarExploreStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `area_id` | `uint32` | singular |
| 3 | `KIINPNOKMII` | `bool` | singular |

**响应 SC_GuildWarExploreStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `KCFKDMINJKI` | `BGPDHBGLJCG` | singular |

### 21984 `CS_GuildWarExploreOp`

**请求 CS_GuildWarExploreOp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `op` | `COCFIHHCPFM` | singular |

**响应 SC_GuildWarExploreOp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `code` | `HBDFMLJCDCE.LJPDGAGOLOB` | singular |
| 3 | `ODHHLKDKIPH` | `HBDFMLJCDCE` | repeated |

### 22089 `CS_GuildWarExploreStartV2`

**请求 CS_GuildWarExploreStartV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `area_id` | `uint32` | singular |
| 3 | `KIINPNOKMII` | `bool` | singular |

**响应 SC_GuildWarExploreStartV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `KCFKDMINJKI` | `BGPDHBGLJCG` | singular |
| 3 | `CILFANIMAPD` | `bool` | singular |

### 22091 `CS_GuildWarExploreOpV2`

**请求 CS_GuildWarExploreOpV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `op` | `COCFIHHCPFM` | singular |

**响应 SC_GuildWarExploreOpV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `code` | `HBDFMLJCDCE.LJPDGAGOLOB` | singular |
| 3 | `ODHHLKDKIPH` | `HBDFMLJCDCE` | repeated |

### 22121 `CS_GuildWarChooseInfoV2`

**请求 CS_GuildWarChooseInfoV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |

**响应 SC_GuildWarChooseInfoV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `phase_id` | `uint32` | singular |
| 3 | `AELCJIDJPCB` | `uint32` | singular |
| 4 | `MLHNBJOHAHK` | `uint32` | singular |
| 5 | `PCDNOLBEHOM` | `map<uint32, uint32>` | singular |
| 6 | `DPBEBMJHFLO` | `map<uint32, uint32>` | singular |
| 7 | `MPBPMJOCFFM` | `map<uint32, DECPDDBMLKB>` | singular |
| 8 | `GAHKOGOCKLE` | `DPFFHEHCAFF` | repeated |
| 9 | `GGJPIBBBILM` | `JHIKBHEDKHA` | repeated |
| 10 | `LHCJFEJKJHN` | `map<uint32, uint32>` | singular |
| 11 | `AHKKMMILPBG` | `map<uint32, uint32>` | singular |
| 12 | `KDANMBKHBNP` | `bool` | singular |

### 22123 `CS_GuildWarChooseUpdateV2`

**请求 CS_GuildWarChooseUpdateV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `AELCJIDJPCB` | `uint32` | singular |

**响应 SC_GuildWarChooseUpdateV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `phase_id` | `uint32` | singular |
| 3 | `AELCJIDJPCB` | `uint32` | singular |
| 4 | `MLHNBJOHAHK` | `uint32` | singular |
| 5 | `PCDNOLBEHOM` | `map<uint32, uint32>` | singular |

### 22131 `CS_GuildWarExploreInfoV2`

**请求 CS_GuildWarExploreInfoV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |

**响应 SC_GuildWarExploreInfoV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `EPCCANNLACO` | `uint32` | singular |
| 2 | `CKHBBAMNGDF` | `bool` | singular |
| 3 | `area_id` | `uint32` | singular |
| 4 | `CGIECIHKEBP` | `uint32` | repeated |
| 6 | `GPHMGKGKOMI` | `map<uint32, uint32>` | singular |

## Gun

### 11122 `CS_GunLevelUpFinish`

**请求 CS_GunLevelUpFinish**

_proto 中无定义_

**响应 SC_GunLevelUpFinish**

_proto 中无定义_

### 11124 `CS_GunLevelUpReduceCd`

**请求 CS_GunLevelUpReduceCd**

_proto 中无定义_

**响应 SC_GunLevelUpReduceCd**

_proto 中无定义_

### 11126 `CS_GunLevelUpExit`

**请求 CS_GunLevelUpExit**

_proto 中无定义_

**响应 SC_GunLevelUpExit**

_proto 中无定义_

## Heart

### 10004 `CS_HeartBeat`

**请求 CS_HeartBeat**

_空消息（无字段）_

**响应 SC_HeartBeat**

_空消息（无字段）_

## Init

### 10110 `CS_InitUser`

**请求 CS_InitUser**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `name` | `string` | singular |
| 2 | `sex` | `Sex` | singular |
| 3 | `birthday` | `uint32` | singular |
| 10 | `IPEGJFMEDIM` | `KHLDHBPIANC` | singular |

**响应 SC_InitUser**

_空消息（无字段）_

## Inspiration

### 12412 `CS_InspirationOrders`

**请求 CS_InspirationOrders**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_InspirationOrders**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GCHKAOPFPJF` | `KMIEEHGCEJB` | repeated |

### 12440 `CS_InspirationInfo`

**请求 CS_InspirationInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_InspirationInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `LCBAIHPPGOI` | `uint32` | singular |
| 2 | `record` | `map<uint32, uint32>` | singular |
| 3 | `theme_id` | `uint32` | singular |

## Interact

### 22206 `CS_InteractWithGrid`

**请求 CS_InteractWithGrid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OHPHNKCEGCM` | `uint32` | singular |
| 3 | `LBNHBMFFFJI` | `uint32` | singular |

**响应 SC_InteractWithGrid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `KPDINJGFBDG` | `NDAENPPJNIB` | singular |

## Jigsaw

### 21651 `CS_JigsawInfo`

**请求 CS_JigsawInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_JigsawInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FPDKCBNKCAB` | `map<uint32, bool>` | singular |

### 21653 `CS_JigsawCompleteOnePic`

**请求 CS_JigsawCompleteOnePic**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `HFGNEPFLJMD` | `uint32` | singular |

**响应 SC_JigsawCompleteOnePic**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `HFGNEPFLJMD` | `uint32` | singular |

### 21655 `CS_JigsawClaimReward`

**请求 CS_JigsawClaimReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `HFGNEPFLJMD` | `uint32` | singular |

**响应 SC_JigsawClaimReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `HFGNEPFLJMD` | `uint32` | singular |

## Join

### 22950 `CS_JoinBattleGroup`

**请求 CS_JoinBattleGroup**

_空消息（无字段）_

**响应 SC_JoinBattleGroup**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `group_id` | `uint64` | singular |
| 2 | `KHKDOADBMPI` | `JJBIMDPMPJF.NDJKGEJJDPP` | singular |

## Kitty

### 23130 `CS_KittyCafeInfo`

**请求 CS_KittyCafeInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_KittyCafeInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `info` | `NPJAMJCBFHJ` | singular |

### 23132 `CS_KittyCafeMakeCoffee`

**请求 CS_KittyCafeMakeCoffee**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `npc_id` | `uint32` | singular |

**响应 SC_KittyCafeMakeCoffee**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `npc_id` | `uint32` | singular |

### 23134 `CS_KittyCafeUnlockCat`

**请求 CS_KittyCafeUnlockCat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `NPBMHHBMDOB` | `uint32` | singular |
| 3 | `items` | `int32` | repeated |

**响应 SC_KittyCafeUnlockCat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `IAJBKCDNMHP` | `uint32` | singular |

### 23136 `CS_KittyCafeSetStaff`

**请求 CS_KittyCafeSetStaff**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `JGDCACENMLA` | `uint32` | repeated |

**响应 SC_KittyCafeSetStaff**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `JGDCACENMLA` | `uint32` | repeated |

### 23140 `CS_KittyCafe2Info`

**请求 CS_KittyCafe2Info**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_KittyCafe2Info**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `info` | `CEPAACNIEFJ` | singular |

### 23142 `CS_KittyCafe2UnlockCat`

**请求 CS_KittyCafe2UnlockCat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `NPBMHHBMDOB` | `uint32` | singular |

**响应 SC_KittyCafe2UnlockCat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `IAJBKCDNMHP` | `uint32` | singular |

### 23144 `CS_KittyCafe2SetStaff`

**请求 CS_KittyCafe2SetStaff**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `PHBAIKNKJHD` | `map<uint32, uint32>` | singular |

**响应 SC_KittyCafe2SetStaff**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `PHBAIKNKJHD` | `map<uint32, uint32>` | singular |

### 23147 `CS_KittyCafe2SettleLevel`

**请求 CS_KittyCafe2SettleLevel**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `MCKEKMMKFFA` | `uint32` | singular |
| 3 | `GELKILFIPIJ` | `uint32` | repeated |
| 4 | `OELCKIGPJMB` | `map<uint32, GADPAFDKNBH>` | singular |

**响应 SC_KittyCafe2SettleLevel**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `MCKEKMMKFFA` | `uint32` | singular |
| 3 | `EPLMNDJKKMP` | `uint32` | repeated |

### 23149 `CS_KittyCafe2CollectionReward`

**请求 CS_KittyCafe2CollectionReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `BBLDGAPOFBO` | `uint32` | repeated |

**响应 SC_KittyCafe2CollectionReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OEPHLBHMBCM` | `map<uint32, bool>` | singular |
| 3 | `LKKDJMINFOG` | `map<uint32, uint32>` | singular |

### 23152 `CS_KittyCafe2SettleDailyLevel`

**请求 CS_KittyCafe2SettleDailyLevel**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `CAMJNNMNMMG` | `uint32` | singular |
| 3 | `OELCKIGPJMB` | `uint32` | repeated |
| 4 | `DIIMKPBOHAF` | `double` | singular |

**响应 SC_KittyCafe2SettleDailyLevel**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

### 23154 `CS_KittyCafe2AllCollectionReward`

**请求 CS_KittyCafe2AllCollectionReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_KittyCafe2AllCollectionReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

### 23163 `CS_KittyCafe2InterfaceWithCat`

**请求 CS_KittyCafe2InterfaceWithCat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `NPBMHHBMDOB` | `uint32` | singular |

**响应 SC_KittyCafe2InterfaceWithCat**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `NPBMHHBMDOB` | `uint32` | singular |
| 3 | `INIGCPPONHP` | `int64` | singular |
| 4 | `rewards` | `map<uint32, uint32>` | singular |

## LeaderBoard

### 10433 `CS_LeaderBoard`

**请求 CS_LeaderBoard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `plan_id` | `uint32` | singular |
| 2 | `idx` | `uint32` | singular |

**响应 SC_LeaderBoard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `plan_id` | `uint32` | singular |
| 2 | `idx` | `uint32` | singular |
| 3 | `elems` | `LeaderBoardStep_2.Elem` | repeated |
| 4 | `timestamp` | `int64` | singular |

### 10435 `CS_LeaderBoardDetail`

**请求 CS_LeaderBoardDetail**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `plan_id` | `uint32` | singular |
| 2 | `idx` | `uint32` | singular |
| 3 | `elem_idx` | `uint32` | singular |
| 4 | `timestamp` | `int64` | singular |

**响应 SC_LeaderBoardDetail**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `data` | `bytes` | singular |

## Leave

### 22208 `CS_LeaveDungeon`

**请求 CS_LeaveDungeon**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OHPHNKCEGCM` | `uint32` | singular |
| 3 | `reason` | `uint32` | singular |

**响应 SC_LeaveDungeon**

_空消息（无字段）_

## Lobby

### 29700 `CS_LobbyGameInfo`

**请求 CS_LobbyGameInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `GGIHCININON` | singular |

**响应 SC_LobbyGameInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `GGIHCININON` | singular |
| 2 | `lobby_butt_game_info` | `KFOJNMFIIEB` | singular |

### 29702 `CS_LobbyGameStart`

**请求 CS_LobbyGameStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `GGIHCININON` | singular |
| 2 | `lobby_butt_game_start` | `FJKDCILGCKA` | singular |

**响应 SC_LobbyGameStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `GGIHCININON` | singular |
| 2 | `lobby_butt_game_start` | `FJKDCILGCKA` | singular |

### 29706 `CS_LobbyGameClaimUltimateRewards`

**请求 CS_LobbyGameClaimUltimateRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `GGIHCININON` | singular |
| 2 | `lobby_butt_game_claim_ultimate_rewards` | `ADKDKNOGBJD` | singular |

**响应 SC_LobbyGameClaimUltimateRewards**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `type` | `GGIHCININON` | singular |
| 2 | `lobby_butt_game_claim_ultimate_rewards` | `ADKDKNOGBJD` | singular |

## Lock

### 11152 `CS_LockGunWeaponModLockPlan`

**请求 CS_LockGunWeaponModLockPlan**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ids` | `uint32` | repeated |
| 2 | `BEFHELAINLN` | `uint32` | singular |

**响应 SC_LockGunWeaponModLockPlan**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ids` | `uint32` | repeated |
| 2 | `locked` | `bool` | singular |

## Lounge

### 12000 `CS_Lounge`

**请求 CS_Lounge**

_proto 中无定义_

**响应 SC_Lounge**

_proto 中无定义_

### 12008 `CS_LoungeDatingAction`

**请求 CS_LoungeDatingAction**

_proto 中无定义_

**响应 SC_LoungeDatingAction**

_proto 中无定义_

### 12010 `CS_LoungeSendLetter`

**请求 CS_LoungeSendLetter**

_proto 中无定义_

**响应 SC_LoungeSendLetter**

_proto 中无定义_

### 12013 `CS_LoungeTouch`

**请求 CS_LoungeTouch**

_proto 中无定义_

**响应 SC_LoungeTouch**

_proto 中无定义_

### 12015 `CS_LoungeStartAction`

**请求 CS_LoungeStartAction**

_proto 中无定义_

**响应 SC_LoungeStartAction**

_proto 中无定义_

### 12017 `CS_LoungePlaceFurniture`

**请求 CS_LoungePlaceFurniture**

_proto 中无定义_

**响应 SC_LoungePlaceFurniture**

_proto 中无定义_

### 12020 `CS_LoungeGetFurnitures`

**请求 CS_LoungeGetFurnitures**

_proto 中无定义_

**响应 SC_LoungeGetFurnitures**

_proto 中无定义_

### 12022 `CS_LoungeInviteLeave`

**请求 CS_LoungeInviteLeave**

_proto 中无定义_

**响应 SC_LoungeInviteLeave**

_proto 中无定义_

### 12024 `CS_LoungeMark`

**请求 CS_LoungeMark**

_proto 中无定义_

**响应 SC_LoungeMark**

_proto 中无定义_

### 12029 `CS_LoungeGetGiftTask`

**请求 CS_LoungeGetGiftTask**

_proto 中无定义_

**响应 SC_LoungeGetGiftTask**

_proto 中无定义_

### 12031 `CS_LoungeDatingGift`

**请求 CS_LoungeDatingGift**

_proto 中无定义_

**响应 SC_LoungeDatingGift**

_proto 中无定义_

### 12033 `CS_LoungeInviteState`

**请求 CS_LoungeInviteState**

_proto 中无定义_

**响应 SC_LoungeInviteState**

_proto 中无定义_

### 12036 `CS_LoungeChangeClothes`

**请求 CS_LoungeChangeClothes**

_proto 中无定义_

**响应 SC_LoungeChangeClothes**

_proto 中无定义_

### 12038 `CS_LoungeInteraction`

**请求 CS_LoungeInteraction**

_proto 中无定义_

**响应 SC_LoungeInteraction**

_proto 中无定义_

### 12040 `CS_LoungeUnlockRoom`

**请求 CS_LoungeUnlockRoom**

_proto 中无定义_

**响应 SC_LoungeUnlockRoom**

_proto 中无定义_

## Love

### 21801 `CS_LoveSendGift`

**请求 CS_LoveSendGift**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |
| 2 | `MLDDFFDLNHD` | `map<uint32, uint32>` | singular |

**响应 SC_LoveSendGift**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |
| 2 | `JLHFICPMAEI` | `uint32` | singular |
| 3 | `FDKIHAPHHPD` | `uint32` | singular |
| 4 | `JKGBIKEDACK` | `int64` | singular |

### 21803 `CS_LoveSendEventGift`

**请求 CS_LoveSendEventGift**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |

**响应 SC_LoveSendEventGift**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |
| 2 | `FDKIHAPHHPD` | `uint32` | singular |
| 3 | `JLHFICPMAEI` | `uint32` | singular |

### 21806 `CS_LoveVow`

**请求 CS_LoveVow**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |

**响应 SC_LoveVow**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |
| 2 | `PCPEAMOJPCF` | `int64` | singular |

### 21808 `CS_LoveUpgradeDirectly`

**请求 CS_LoveUpgradeDirectly**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |

**响应 SC_LoveUpgradeDirectly**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `gun_id` | `uint32` | singular |
| 2 | `FDKIHAPHHPD` | `uint32` | singular |
| 3 | `JLHFICPMAEI` | `uint32` | singular |

## Mini

### 12558 `CS_MiniGameStart`

**请求 CS_MiniGameStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

**响应 SC_MiniGameStart**

_空消息（无字段）_

### 12560 `CS_MiniGameFinish`

**请求 CS_MiniGameFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `score` | `uint32` | singular |
| 3 | `duration` | `uint64` | singular |
| 4 | `IFDNNGFHCKK` | `map<uint32, uint32>` | singular |
| 5 | `EMPHGJBAHBP` | `map<uint32, uint32>` | singular |

**响应 SC_MiniGameFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `DMANPLMCCPG` | `NIPCKNMLFAK` | singular |

### 12562 `CS_MiniGameStageFinish`

**请求 CS_MiniGameStageFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 3 | `stage_id` | `uint32` | singular |
| 4 | `duration` | `uint64` | singular |
| 5 | `EMPHGJBAHBP` | `map<uint32, uint32>` | singular |

**响应 SC_MiniGameStageFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `HNLHNMNDCMA` | `uint32` | singular |
| 2 | `DAJJGHEKODD` | `map<uint32, CIPEIDNGGEJ>` | singular |

## Mod

### 10108 `CS_ModPortraitFrame`

**请求 CS_ModPortraitFrame**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `portrait_frame` | `uint32` | singular |

**响应 SC_ModPortraitFrame**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `portrait_frame` | `uint32` | singular |

### 10112 `CS_ModPlayerMotto`

**请求 CS_ModPlayerMotto**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `player_motto` | `string` | singular |
| 10 | `IPEGJFMEDIM` | `KHLDHBPIANC` | singular |

**响应 SC_ModPlayerMotto**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `player_motto` | `string` | singular |

### 10114 `CS_ModPortrait`

**请求 CS_ModPortrait**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `portrait` | `uint32` | singular |

**响应 SC_ModPortrait**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `portrait` | `uint32` | singular |

### 10116 `CS_ModName`

**请求 CS_ModName**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `name` | `string` | singular |
| 10 | `IPEGJFMEDIM` | `KHLDHBPIANC` | singular |

**响应 SC_ModName**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `name` | `string` | singular |

### 10118 `CS_ModSex`

**请求 CS_ModSex**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `sex` | `Sex` | singular |
| 2 | `item_id` | `uint32` | singular |
| 3 | `num` | `uint32` | singular |

**响应 SC_ModSex**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 2 | `sex` | `Sex` | singular |

### 10120 `CS_ModBirthday`

**请求 CS_ModBirthday**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `birthday` | `uint32` | singular |

**响应 SC_ModBirthday**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `birthday` | `uint32` | singular |

### 10122 `CS_ModMetal`

**请求 CS_ModMetal**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `metal` | `uint32` | singular |

**响应 SC_ModMetal**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `metal` | `uint32` | singular |

### 10135 `CS_ModBackgroundCard`

**请求 CS_ModBackgroundCard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

**响应 SC_ModBackgroundCard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

### 10155 `CS_ModBirthdayHide`

**请求 CS_ModBirthdayHide**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `CJIMFIJEJKL` | `bool` | singular |

**响应 SC_ModBirthdayHide**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `CJIMFIJEJKL` | `bool` | singular |

## Moment

### 11727 `CS_MomentFetch`

**请求 CS_MomentFetch**

_空消息（无字段）_

**响应 SC_MomentFetch**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `KCMDKLFKKGM` | `GJOMFOACDKM` | repeated |
| 2 | `IEKMOJNONDP` | `uint32` | singular |

### 11730 `CS_MomentBless`

**请求 CS_MomentBless**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `JEHNONBAMEO` | `uint64` | singular |
| 2 | `content` | `string` | singular |
| 3 | `IPEGJFMEDIM` | `KHLDHBPIANC` | singular |

**响应 SC_MomentBless**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IEKMOJNONDP` | `uint32` | singular |
| 2 | `reward` | `map<uint32, uint32>` | singular |

### 11732 `CS_MomentBlessAll`

**请求 CS_MomentBlessAll**

_空消息（无字段）_

**响应 SC_MomentBlessAll**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IEKMOJNONDP` | `uint32` | singular |
| 2 | `KCMDKLFKKGM` | `GJOMFOACDKM` | repeated |
| 3 | `reward` | `map<uint32, uint32>` | singular |

## Monopoly

### 12408 `CS_MonopolyInfo`

**请求 CS_MonopolyInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_MonopolyInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `DOKKKNPGHLO` | `AGICECCMFHF` | singular |
| 2 | `BNHACGOIJKN` | `map<uint32, NDOAMGPBNND>` | singular |
| 3 | `map_id` | `uint32` | singular |
| 4 | `HEEPNEIKFMN` | `uint32` | repeated |
| 5 | `PBFALEOCOFE` | `map<uint32, uint32>` | singular |
| 6 | `OEPHLBHMBCM` | `Item` | repeated |
| 7 | `DIPHLGDEIED` | `map<uint32, AGICECCMFHF>` | singular |
| 8 | `GPBAMIONBKB` | `map<uint32, uint32>` | singular |

### 12424 `CS_MonopolyStart`

**请求 CS_MonopolyStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |
| 3 | `map_id` | `uint32` | singular |
| 4 | `PBFALEOCOFE` | `map<uint32, uint32>` | singular |

**响应 SC_MonopolyStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `room` | `GIGGGLFKCEO` | singular |

### 12426 `CS_MonopolyOp`

**请求 CS_MonopolyOp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `op` | `OADEOIMOHKE` | singular |

**响应 SC_MonopolyOp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `code` | `OADEOIMOHKE.KNKFOMPPJEG` | singular |

### 12431 `CS_MonopolyRestore`

**请求 CS_MonopolyRestore**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_MonopolyRestore**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 2 | `map` | `LANPJCEFNEH` | singular |
| 3 | `room` | `GIGGGLFKCEO` | singular |

### 12433 `CS_MonopolyClose`

**请求 CS_MonopolyClose**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_MonopolyClose**

_空消息（无字段）_

### 12437 `CS_MonopolySettle`

**请求 CS_MonopolySettle**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |

**响应 SC_MonopolySettle**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |
| 3 | `status` | `GIGGGLFKCEO.EBICDIFODLB` | singular |
| 4 | `GLDOPDIBPDJ` | `map<uint32, bool>` | singular |
| 5 | `ONEDHEFENHD` | `map<uint32, uint32>` | singular |
| 6 | `OBPJDCNHENB` | `bool` | singular |
| 7 | `AMIGAEOGLJC` | `uint32` | singular |
| 8 | `PEJMDPAKNME` | `map<uint32, OIKAMGCNBFP>` | singular |
| 9 | `HJJJLJAHAEK` | `uint32` | singular |

### 12438 `CS_MonopolyRaid`

**请求 CS_MonopolyRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `stage_id` | `uint32` | singular |
| 3 | `PBJFCONNMBB` | `uint32` | singular |
| 4 | `theme_id` | `uint32` | singular |

**响应 SC_MonopolyRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `stage_id` | `uint32` | singular |
| 2 | `drops` | `map<uint32, uint32>` | singular |
| 3 | `PBJFCONNMBB` | `uint32` | singular |

## Multi

### 10831 `CS_MultiQuestTypeTakeReward`

**请求 CS_MultiQuestTypeTakeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `types_` | `CommonQuestCounters.Type` | repeated |

**响应 SC_MultiQuestTypeTakeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `types_` | `CommonQuestCounters.Type` | repeated |

### 21301 `CS_MultiWaveInfo`

**请求 CS_MultiWaveInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_MultiWaveInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `BPJANAFAHDO` | `map<uint32, uint32>` | singular |

## Naming

### 20520 `CS_NamingCardGroup`

**请求 CS_NamingCardGroup**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `KNNLHDNENDH` | `uint32` | singular |
| 3 | `name` | `string` | singular |

**响应 SC_NamingCardGroup**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `KNNLHDNENDH` | `uint32` | singular |
| 4 | `name` | `string` | singular |

## Newbee

### 21503 `CS_NewbeeTakeFirstRewardV2`

**请求 CS_NewbeeTakeFirstRewardV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ONMNEMDCEIJ` | `uint32` | singular |

**响应 SC_NewbeeTakeFirstRewardV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ONMNEMDCEIJ` | `uint32` | singular |

### 21505 `CS_NewbeeTakeStepRewardV2`

**请求 CS_NewbeeTakeStepRewardV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ONMNEMDCEIJ` | `uint32` | singular |
| 2 | `reward_id` | `uint32` | singular |

**响应 SC_NewbeeTakeStepRewardV2**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ONMNEMDCEIJ` | `uint32` | singular |
| 2 | `reward_id` | `uint32` | singular |

## Npc

### 10922 `CS_NpcChangeCostume`

**请求 CS_NpcChangeCostume**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `npc_id` | `uint32` | singular |
| 2 | `costume_id` | `uint32` | singular |

**响应 SC_NpcChangeCostume**

_proto 中无定义_

## Npcs

### 10920 `CS_Npcs`

**请求 CS_Npcs**

_空消息（无字段）_

**响应 SC_Npcs**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `npc_list` | `map<uint32, Npc>` | singular |

## Nrt

### 11520 `CS_NrtPvpSeasonSettleUpdate`

**请求 CS_NrtPvpSeasonSettleUpdate**

_proto 中无定义_

**响应 SC_NrtPvpSeasonSettleUpdate**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `settle` | `NrtPvpSeasonSettle` | singular |

## Online

### 20705 `CS_OnlineGameStageInfo`

**请求 CS_OnlineGameStageInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `battle_id` | `uint64` | singular |

**响应 SC_OnlineGameStageInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `battle_id` | `uint64` | singular |
| 2 | `MCCLKFALMGM` | `int64` | singular |
| 3 | `info` | `EBDCGENPBFM` | singular |

## Open

### 12538 `CS_OpenBingoCard`

**请求 CS_OpenBingoCard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `ONMNEMDCEIJ` | `uint32` | singular |

**响应 SC_OpenBingoCard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `reward` | `map<uint32, uint32>` | singular |
| 2 | `DKGALENHPGJ` | `CFKNEMOKCJB` | repeated |

### 22204 `CS_OpenGrid`

**请求 CS_OpenGrid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OHPHNKCEGCM` | `uint32` | singular |
| 3 | `LBNHBMFFFJI` | `uint32` | singular |

**响应 SC_OpenGrid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `KPDINJGFBDG` | `NDAENPPJNIB` | singular |

## Operation

### 22322 `CS_OperationMiniGameInfo`

**请求 CS_OperationMiniGameInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |

**响应 SC_OperationMiniGameInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 2 | `candy_catch_data` | `IHNLKCLJMDC` | singular |
| 3 | `card_flip_data` | `HGNOJKGKMNH` | singular |

### 22324 `CS_OperationMiniGameStart`

**请求 CS_OperationMiniGameStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 3 | `stage_id` | `uint32` | singular |

**响应 SC_OperationMiniGameStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 3 | `stage_id` | `uint32` | singular |

### 22326 `CS_OperationMiniGameFinish`

**请求 CS_OperationMiniGameFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 3 | `stage_id` | `uint32` | singular |
| 4 | `duration` | `uint32` | singular |
| 5 | `score` | `uint32` | singular |
| 6 | `card_flip` | `MIGIACELIJJ` | singular |

**响应 SC_OperationMiniGameFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IKDMNOBMIFE` | `uint32` | singular |
| 3 | `stage_id` | `uint32` | singular |
| 4 | `score` | `uint32` | singular |
| 5 | `CGFMBCCDFPG` | `uint32` | singular |
| 6 | `unlock_stage` | `uint32` | repeated |
| 7 | `candy_catch` | `GachaCounter` | singular |
| 8 | `card_flip` | `GKIFHAMPMKP` | singular |

## Other

### 10594 `CS_OtherUserBriefList`

**请求 CS_OtherUserBriefList**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | repeated |

**响应 SC_OtherUserBriefList**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `users` | `map<uint64, BinaryUser>` | singular |
| 2 | `MIIPLLAKJKI` | `bool` | singular |

### 10596 `CS_OtherUserDisplayBoard`

**请求 CS_OtherUserDisplayBoard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |

**响应 SC_OtherUserDisplayBoard**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |
| 2 | `DKDGKJJMFJH` | `bool` | singular |
| 3 | `OANKLPINLFB` | `IPMBHDNIJAG.HNNCLKHPLDN` | singular |

### 10598 `CS_OtherUserBrief`

**请求 CS_OtherUserBrief**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |

**响应 SC_OtherUserBrief**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |
| 2 | `DKDGKJJMFJH` | `bool` | singular |
| 3 | `user` | `BinaryUser` | singular |

## Pazzle

### 21601 `CS_PazzleStageInfo`

**请求 CS_PazzleStageInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_PazzleStageInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FPDKCBNKCAB` | `uint32` | repeated |

### 21603 `CS_PazzleStageGetReward`

**请求 CS_PazzleStageGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `KNAHJGMNKIL` | `uint32` | singular |

**响应 SC_PazzleStageGetReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `KNAHJGMNKIL` | `uint32` | singular |

## Preface

### 10153 `CS_PrefacePass`

**请求 CS_PrefacePass**

_空消息（无字段）_

**响应 SC_PrefacePass**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `preface` | `bool` | singular |

## Pvp

### 11538 `CS_PvpCycleReward`

**请求 CS_PvpCycleReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IGCMBNIFNKC` | `uint32` | repeated |

**响应 SC_PvpCycleReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IGCMBNIFNKC` | `uint32` | repeated |

## Quest

### 10804 `CS_QuestTakeReward`

**请求 CS_QuestTakeReward**

_proto 中无定义_

**响应 SC_QuestTakeReward**

_proto 中无定义_

## Raid

### 10337 `CS_Raid`

**请求 CS_Raid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `stc_stage_id` | `uint32` | singular |
| 2 | `raid_times` | `uint32` | singular |

**响应 SC_Raid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `drops` | `StageTotalDrop` | singular |
| 2 | `stc_stage_id` | `uint32` | singular |
| 3 | `raid_times` | `uint32` | singular |
| 4 | `special_drop` | `SpecialDrop` | singular |

## RealRanking

### 10437 `CS_RealRanking`

**请求 CS_RealRanking**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `plan_id` | `uint32` | singular |

**响应 SC_RealRanking**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `plan_id` | `uint32` | singular |
| 10 | `elem` | `RealRankingElem` | singular |

## Refresh

### 12420 `CS_RefreshInspirationOrder`

**请求 CS_RefreshInspirationOrder**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_RefreshInspirationOrder**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 2 | `GCHKAOPFPJF` | `KMIEEHGCEJB` | repeated |

## Resource

### 11200 `CS_Resource`

**请求 CS_Resource**

_空消息（无字段）_

**响应 SC_Resource**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `res` | `Resource` | singular |

## Rich

### 23000 `CS_RichManData`

**请求 CS_RichManData**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_RichManData**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `data` | `KMOMJFOFEDD.IGCLEIEPMLE` | singular |

### 23002 `CS_RichManStartGame`

**请求 CS_RichManStartGame**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |
| 3 | `gun_id` | `uint32` | singular |
| 4 | `MPKEPPDEGEE` | `uint32` | singular |

**响应 SC_RichManStartGame**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `room` | `KMOMJFOFEDD.MKDBDBMAKDH` | singular |

### 23004 `CS_RichManResume`

**请求 CS_RichManResume**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_RichManResume**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `room` | `KMOMJFOFEDD.MKDBDBMAKDH` | singular |

### 23006 `CS_RichManSettleGame`

**请求 CS_RichManSettleGame**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_RichManSettleGame**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LPGIKNAIEMB` | `int32` | singular |
| 3 | `score` | `int32` | singular |
| 4 | `stage_id` | `uint32` | singular |
| 5 | `gun_id` | `uint32` | singular |
| 6 | `rank` | `int32` | singular |
| 7 | `HGNPJOLACNN` | `int32` | singular |
| 8 | `NBMABIMGIMJ` | `map<uint32, int32>` | singular |
| 9 | `EKEBOKKIGKL` | `map<uint32, int32>` | singular |
| 10 | `PBLGMIPDEBP` | `map<int32, int32>` | singular |

### 23008 `CS_RichManCmd`

**请求 CS_RichManCmd**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `op` | `KMOMJFOFEDD.IMEGLPCEECE` | singular |

**响应 SC_RichManCmd**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `code` | `KMOMJFOFEDD.LIBHFHIMBHF` | singular |

### 23012 `CS_RichManRank`

**请求 CS_RichManRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `HGFFGBMBIOD` | `uint64` | repeated |

**响应 SC_RichManRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `GDCGGJHIAKH` | `NEOMHANHBEM` | repeated |

## Rouge

### 21720 `CS_RougeMapSync`

**请求 CS_RougeMapSync**

_proto 中无定义_

**响应 SC_RougeMapSync**

_proto 中无定义_

### 21725 `CS_RougeSelectNodeChoose`

**请求 CS_RougeSelectNodeChoose**

_proto 中无定义_

**响应 SC_RougeSelectNodeChoose**

_proto 中无定义_

### 21727 `CS_RougeSupplyNodeChoose`

**请求 CS_RougeSupplyNodeChoose**

_proto 中无定义_

**响应 SC_RougeSupplyNodeChoose**

_proto 中无定义_

### 21729 `CS_RougeBattleNodeChoose`

**请求 CS_RougeBattleNodeChoose**

_proto 中无定义_

**响应 SC_RougeBattleNodeChoose**

_proto 中无定义_

### 21731 `CS_RougeShopNodeChoose`

**请求 CS_RougeShopNodeChoose**

_proto 中无定义_

**响应 SC_RougeShopNodeChoose**

_proto 中无定义_

### 21733 `CS_RougeGetReward`

**请求 CS_RougeGetReward**

_proto 中无定义_

**响应 SC_RougeGetReward**

_proto 中无定义_

### 21736 `CS_RougeChooseChipReward`

**请求 CS_RougeChooseChipReward**

_proto 中无定义_

**响应 SC_RougeChooseChipReward**

_proto 中无定义_

### 21739 `CS_RougeEnterNode`

**请求 CS_RougeEnterNode**

_proto 中无定义_

**响应 SC_RougeEnterNode**

_proto 中无定义_

### 21741 `CS_RougeExitNode`

**请求 CS_RougeExitNode**

_proto 中无定义_

**响应 SC_RougeExitNode**

_proto 中无定义_

### 21743 `CS_RougeGameReward`

**请求 CS_RougeGameReward**

_proto 中无定义_

**响应 SC_RougeGameReward**

_proto 中无定义_

### 21744 `CS_RougeStartMap`

**请求 CS_RougeStartMap**

_proto 中无定义_

**响应 SC_RougeStartMap**

_proto 中无定义_

### 23107 `CS_RougeNodeOpen`

**请求 CS_RougeNodeOpen**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `plan_id` | `uint32` | singular |

**响应 SC_RougeNodeOpen**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GCMADDJNGMI` | `ODFMONHCBIO` | singular |
| 2 | `plan_id` | `uint32` | singular |

### 23109 `CS_RougeNodeInteract`

**请求 CS_RougeNodeInteract**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `LJJEFHEDHLB` | `uint32` | singular |
| 3 | `KBJHHBCEPLB` | `uint32` | singular |
| 4 | `plan_id` | `uint32` | singular |

**响应 SC_RougeNodeInteract**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GCMADDJNGMI` | `ODFMONHCBIO` | singular |
| 2 | `plan_id` | `uint32` | singular |

### 23123 `CS_RougeNodePreview`

**请求 CS_RougeNodePreview**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `plan_id` | `uint32` | singular |

**响应 SC_RougeNodePreview**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GCMADDJNGMI` | `ODFMONHCBIO` | singular |
| 2 | `plan_id` | `uint32` | singular |

## Sand

### 21400 `CS_SandBoxInfo`

**请求 CS_SandBoxInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_SandBoxInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `info` | `BGHIBIHAHGM` | singular |

### 21402 `CS_SandBoxSetContract`

**请求 CS_SandBoxSetContract**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `GGOLBAILKIO` | `uint32` | repeated |
| 3 | `LBNHBMFFFJI` | `uint32` | singular |

**响应 SC_SandBoxSetContract**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GGOLBAILKIO` | `uint32` | repeated |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |
| 3 | `end_time` | `int64` | singular |
| 4 | `PCNAGEAAFIJ` | `OperationPlan` | singular |

### 21404 `CS_SandBoxOccupyGrid`

**请求 CS_SandBoxOccupyGrid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | repeated |

**响应 SC_SandBoxOccupyGrid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | repeated |

### 21406 `CS_SandBoxTicketMove`

**请求 CS_SandBoxTicketMove**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |
| 3 | `KAONDFBDDLD` | `uint32` | repeated |

**响应 SC_SandBoxTicketMove**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `DKHEDINBGMP` | `int32` | singular |
| 1 | `EEMOOKDBFHN` | `uint32` | singular |
| 1 | `reward` | `map<uint32, uint32>` | singular |
| 1 | `theme_id` | `uint32` | singular |
| 2 | `KAONDFBDDLD` | `FAKJNAIKMGJ` | repeated |
| 2 | `PBDJFFGCGCK` | `int32` | singular |
| 3 | `buff_id` | `uint32` | singular |
| 4 | `ECAFKNMDLGL` | `SC_SandBoxTicketMove.NEIDFFCOMKP` | singular |

### 21408 `CS_SandBoxRaid`

**请求 CS_SandBoxRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |
| 3 | `IIJGACGAEAO` | `uint32` | singular |

**响应 SC_SandBoxRaid**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `drop` | `StageTotalDrop` | singular |

### 21410 `CS_SandBoxContractSettle`

**请求 CS_SandBoxContractSettle**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |

**响应 SC_SandBoxContractSettle**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |

### 21413 `CS_SandBoxTicketStart`

**请求 CS_SandBoxTicketStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |

**响应 SC_SandBoxTicketStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `JEKAHKHMHJM` | `DGJCCKEODNN` | singular |

### 21415 `CS_SandBoxTicketReset`

**请求 CS_SandBoxTicketReset**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |

**响应 SC_SandBoxTicketReset**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `JEKAHKHMHJM` | `DGJCCKEODNN` | singular |

### 21418 `CS_SandBoxTakeChallengeReward`

**请求 CS_SandBoxTakeChallengeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |
| 3 | `task_id` | `uint32` | repeated |
| 4 | `MLOGHBFDFLI` | `uint32` | repeated |

**响应 SC_SandBoxTakeChallengeReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `task_id` | `uint32` | repeated |
| 2 | `theme_id` | `uint32` | singular |
| 3 | `LBNHBMFFFJI` | `uint32` | singular |
| 4 | `MLOGHBFDFLI` | `uint32` | repeated |

### 21426 `CS_SandBoxGetRank`

**请求 CS_SandBoxGetRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |
| 3 | `JDLBJCFHJNN` | `bool` | singular |
| 4 | `LLJNHLLCBIP` | `uint32` | singular |
| 5 | `JIPOFLLIHOJ` | `uint32` | singular |

**响应 SC_SandBoxGetRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |
| 2 | `IKDMNOBMIFE` | `uint32` | singular |
| 3 | `LBNHBMFFFJI` | `uint32` | singular |
| 4 | `GCLDHPJODII` | `BLKLIJGMNCG` | singular |
| 5 | `DNPAFOIANGG` | `BLKLIJGMNCG` | repeated |
| 6 | `LLJNHLLCBIP` | `uint32` | singular |

### 21428 `CS_SandBoxTakeRankReward`

**请求 CS_SandBoxTakeRankReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `LBNHBMFFFJI` | `uint32` | singular |

**响应 SC_SandBoxTakeRankReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `LBNHBMFFFJI` | `uint32` | singular |

## Set

### 10445 `CS_SetPersonalInformationSetting`

**请求 CS_SetPersonalInformationSetting**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `PHEEPJIDFHB` | `EGEHKAKKDJO` | repeated |

**响应 SC_SetPersonalInformationSetting**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `PHEEPJIDFHB` | `EGEHKAKKDJO` | repeated |

### 10447 `CS_SetNameCardGameplaySlots`

**请求 CS_SetNameCardGameplaySlots**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GPDFKEMELKI` | `uint32` | repeated |

**响应 SC_SetNameCardGameplaySlots**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `GPDFKEMELKI` | `uint32` | repeated |

### 10469 `CS_SetNameCardCollectionSlots`

**请求 CS_SetNameCardCollectionSlots**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IMABPMACCPJ` | `HLCNGJHKDDO` | singular |
| 2 | `NNIHIEBCAGA` | `uint32` | repeated |

**响应 SC_SetNameCardCollectionSlots**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `IMABPMACCPJ` | `HLCNGJHKDDO` | singular |
| 2 | `NNIHIEBCAGA` | `uint32` | repeated |

### 10475 `CS_SetNameCardTheme`

**请求 CS_SetNameCardTheme**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_SetNameCardTheme**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

## Shootspace

### 21761 `CS_ShootspaceInfo`

**请求 CS_ShootspaceInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_ShootspaceInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FDPOAJJJKGC` | `map<uint32, CFGNAOGCNNF>` | singular |
| 3 | `IMOHEBMLOBE` | `uint32` | repeated |
| 4 | `DEGNALHNOMI` | `uint32` | singular |
| 5 | `CPGHILACOBD` | `map<uint32, uint32>` | singular |

### 21763 `CS_ShootspaceStart`

**请求 CS_ShootspaceStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `PKIHMDBPBBD` | `uint32` | singular |
| 3 | `gun_id` | `uint32` | singular |

**响应 SC_ShootspaceStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `PKIHMDBPBBD` | `uint32` | singular |

### 21765 `CS_ShootspaceFinish`

**请求 CS_ShootspaceFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `PKIHMDBPBBD` | `uint32` | singular |
| 3 | `duration` | `uint32` | singular |
| 4 | `score` | `uint32` | singular |
| 5 | `DPIODNMOADH` | `map<uint32, uint32>` | singular |
| 6 | `IFDNNGFHCKK` | `map<uint32, uint32>` | singular |

**响应 SC_ShootspaceFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `PKIHMDBPBBD` | `uint32` | singular |
| 3 | `DEGNALHNOMI` | `uint32` | singular |
| 4 | `CGFMBCCDFPG` | `uint32` | singular |
| 5 | `score` | `uint32` | singular |
| 6 | `DPIODNMOADH` | `map<uint32, uint32>` | singular |
| 7 | `OOIEOPBGJBD` | `uint32` | singular |
| 8 | `times` | `uint32` | singular |

### 21767 `CS_ShootspaceGetTalent`

**请求 CS_ShootspaceGetTalent**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `talent_id` | `uint32` | singular |

**响应 SC_ShootspaceGetTalent**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `IMOHEBMLOBE` | `uint32` | repeated |
| 3 | `CPGHILACOBD` | `map<uint32, uint32>` | singular |

## Social

### 10638 `CS_SocialBlackList`

**请求 CS_SocialBlackList**

_空消息（无字段）_

**响应 SC_SocialBlackList**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `PJLJILBMLCO` | `map<uint64, BinaryUser>` | singular |

### 10640 `CS_SocialBlackSet`

**请求 CS_SocialBlackSet**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |

**响应 SC_SocialBlackSet**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |

### 10642 `CS_SocialBlackRemove`

**请求 CS_SocialBlackRemove**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |

**响应 SC_SocialBlackRemove**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | singular |

## Store

### 10524 `CS_StoreCartGoodChange`

**请求 CS_StoreCartGoodChange**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `BFOLFKPANIA` | `uint32` | singular |
| 2 | `NDIFHJLLMHL` | `bool` | singular |

**响应 SC_StoreCartGoodChange**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `BFOLFKPANIA` | `uint32` | singular |
| 2 | `NDIFHJLLMHL` | `bool` | singular |

### 10526 `CS_StoreCartGoodSelected`

**请求 CS_StoreCartGoodSelected**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `BFOLFKPANIA` | `uint32` | singular |

**响应 SC_StoreCartGoodSelected**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `BFOLFKPANIA` | `uint32` | singular |
| 2 | `LFBPBCHGCIH` | `bool` | singular |

### 10528 `CS_StoreCartBatchGoodSelected`

**请求 CS_StoreCartBatchGoodSelected**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `OLJMKIIKCCH` | `uint32` | repeated |
| 2 | `LFBPBCHGCIH` | `bool` | singular |

**响应 SC_StoreCartBatchGoodSelected**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `OLJMKIIKCCH` | `uint32` | repeated |
| 2 | `LFBPBCHGCIH` | `bool` | singular |

### 10924 `CS_StoreTouchGelinna`

**请求 CS_StoreTouchGelinna**

_proto 中无定义_

**响应 SC_StoreTouchGelinna**

_proto 中无定义_

## Support

### 22047 `CS_SupportFormationModify`

**请求 CS_SupportFormationModify**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `slot` | `uint32` | singular |
| 3 | `COCHLPMJPOJ` | `uint32` | singular |

**响应 SC_SupportFormationModify**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `FOAHOCCEHMB` | `OMBHFHECHOO` | singular |

### 22049 `CS_SupportFormationModifyName`

**请求 CS_SupportFormationModifyName**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `name` | `string` | singular |
| 3 | `IPEGJFMEDIM` | `KHLDHBPIANC` | singular |

**响应 SC_SupportFormationModifyName**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `name` | `string` | singular |

### 22051 `CS_SupportFormationAmmunitionSequence`

**请求 CS_SupportFormationAmmunitionSequence**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `slot` | `uint32` | singular |
| 3 | `JIHKJNEPGBB` | `uint32` | repeated |

**响应 SC_SupportFormationAmmunitionSequence**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `slot` | `uint32` | singular |
| 3 | `JIHKJNEPGBB` | `uint32` | repeated |

### 22053 `CS_SupportFormationModifyBaseChip`

**请求 CS_SupportFormationModifyBaseChip**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `JELCIHPBECA` | `map<uint32, DKIBNBANDLM>` | singular |

**响应 SC_SupportFormationModifyBaseChip**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `JELCIHPBECA` | `map<uint32, DKIBNBANDLM>` | singular |

### 22055 `CS_SupportFormationModifyCoreChip`

**请求 CS_SupportFormationModifyCoreChip**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 4 | `JHCLPBBJDFH` | `uint32` | repeated |

**响应 SC_SupportFormationModifyCoreChip**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `ENFCKIOLJNM` | `uint32` | repeated |

### 22081 `CS_SupportFormationSetBattleFormationId`

**请求 CS_SupportFormationSetBattleFormationId**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

**响应 SC_SupportFormationSetBattleFormationId**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

## Take

### 11302 `CS_TakeAchieveRewards`

**请求 CS_TakeAchieveRewards**

_proto 中无定义_

**响应 SC_TakeAchieveRewards**

_proto 中无定义_

### 11306 `CS_TakeAchieveTagReward`

**请求 CS_TakeAchieveTagReward**

_proto 中无定义_

**响应 SC_TakeAchieveTagReward**

_proto 中无定义_

### 12404 `CS_TakeWarmUpPhaseReward`

**请求 CS_TakeWarmUpPhaseReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `ids` | `uint32` | repeated |

**响应 SC_TakeWarmUpPhaseReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `ids` | `uint32` | repeated |

### 12543 `CS_TakeBingoExtraReward`

**请求 CS_TakeBingoExtraReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ONMNEMDCEIJ` | `uint32` | singular |
| 2 | `PAGNJJKGIDA` | `uint32` | singular |
| 3 | `reward_type` | `CFKNEMOKCJB.FKMLNKOFMJL` | singular |

**响应 SC_TakeBingoExtraReward**

_空消息（无字段）_

### 21703 `CS_TakeGradeReward`

**请求 CS_TakeGradeReward**

_proto 中无定义_

**响应 SC_TakeGradeReward**

_proto 中无定义_

## Test

### 10006 `CS_Test`

**请求 CS_Test**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `data` | `bytes` | singular |

**响应 SC_Test**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `data` | `bytes` | singular |

### 10050 `CS_TestProtocol`

**请求 CS_TestProtocol**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `data` | `bytes` | singular |

**响应 SC_TestProtocol**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `data` | `bytes` | singular |

## Theme

### 12398 `CS_ThemeCheckInQuestionInfo`

**请求 CS_ThemeCheckInQuestionInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_ThemeCheckInQuestionInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `questions` | `uint32` | repeated |
| 2 | `points_summary` | `uint32` | singular |
| 3 | `phase_reward` | `map<uint32, bool>` | singular |
| 4 | `theme_id` | `uint32` | singular |

### 12400 `CS_ThemeActivityInfo`

**请求 CS_ThemeActivityInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

**响应 SC_ThemeActivityInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `questions` | `uint32` | repeated |
| 2 | `points_summary` | `uint32` | singular |
| 3 | `phase_reward` | `map<uint32, bool>` | singular |
| 4 | `LCBAIHPPGOI` | `uint32` | singular |
| 5 | `record` | `map<uint32, uint32>` | singular |
| 6 | `LNMPPMMMBLH` | `HFKKJLDANMK` | repeated |
| 7 | `theme_id` | `uint32` | singular |

### 12402 `CS_ThemeAnswerQuestion`

**请求 CS_ThemeAnswerQuestion**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `question` | `map<uint32, bool>` | singular |

**响应 SC_ThemeAnswerQuestion**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `question` | `map<uint32, bool>` | singular |

### 23254 `CS_ThemeMiniGameFinish`

**请求 CS_ThemeMiniGameFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FNEFKKLJMDN` | `uint32` | singular |
| 3 | `stage_id` | `uint32` | singular |
| 4 | `duration` | `uint32` | singular |
| 5 | `score` | `uint32` | singular |
| 6 | `card_flip` | `GJNLNJJFOLC` | singular |
| 7 | `audition` | `EMFFKBDBBLP` | singular |
| 8 | `doodle_jump` | `CacheManager` | singular |
| 9 | `motorcycle` | `OAKEAHLFOMD` | singular |
| 10 | `butt_game` | `OPNLDEDECHH` | singular |
| 11 | `iwanna` | `KFKMJBNENIB` | singular |

**响应 SC_ThemeMiniGameFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FNEFKKLJMDN` | `uint32` | singular |
| 3 | `stage_id` | `uint32` | singular |
| 4 | `score` | `uint32` | singular |
| 5 | `CGFMBCCDFPG` | `uint32` | singular |
| 6 | `unlock_stage` | `uint32` | repeated |
| 7 | `candy_catch` | `NCFKOINMGGF` | singular |
| 8 | `card_flip` | `GOGEBCIACMG` | singular |
| 9 | `audition` | `AEBFCHHCKAI` | singular |
| 10 | `motorcycle` | `DarkZoneRoom` | singular |
| 11 | `butt_game` | `CEHHEGDCEKB` | singular |
| 12 | `iwanna` | `IJIBOJHKFKA` | singular |

### 23258 `CS_ThemeMiniGameRank`

**请求 CS_ThemeMiniGameRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FNEFKKLJMDN` | `uint32` | singular |
| 3 | `OCGNAONELAA` | `FINOMBLLHHG` | singular |
| 4 | `IBOOHICHJGC` | `uint64` | repeated |

**响应 SC_ThemeMiniGameRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FNEFKKLJMDN` | `uint32` | singular |
| 3 | `OCGNAONELAA` | `IGHPEHHAANA` | singular |
| 4 | `JADNNNNIIMB` | `NEOMHANHBEM` | repeated |

### 23262 `CS_ThemeMiniGameRecordRedPoint`

**请求 CS_ThemeMiniGameRecordRedPoint**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FNEFKKLJMDN` | `uint32` | singular |
| 3 | `iwanna_touch` | `DIJGPLAAHGC` | singular |

**响应 SC_ThemeMiniGameRecordRedPoint**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `FNEFKKLJMDN` | `uint32` | singular |
| 3 | `iwanna_touch` | `DIJGPLAAHGC` | singular |

## Third

### 10644 `CS_ThirdPartSocialBlackSync`

**请求 CS_ThirdPartSocialBlackSync**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uid` | `uint64` | repeated |

**响应 SC_ThirdPartSocialBlackSync**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `PJLJILBMLCO` | `map<uint64, HNINDAOJCKP>` | singular |
| 2 | `MIIPLLAKJKI` | `bool` | singular |

## Time

### 23014 `CS_TimeZone`

**请求 CS_TimeZone**

_空消息（无字段）_

**响应 SC_TimeZone**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `OFLLLHEJEDO` | `int32` | singular |

## Tps

### 21751 `CS_TpsShootInfo`

**请求 CS_TpsShootInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |

**响应 SC_TpsShootInfo**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `KNMAKEJFGDK` | `map<uint32, NIADMJDPIDM>` | singular |
| 3 | `JHONJAGOIHM` | `uint32` | repeated |
| 4 | `LKEFGIDEOLJ` | `uint32` | repeated |

### 21753 `CS_TpsShootStart`

**请求 CS_TpsShootStart**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |
| 3 | `gun_id` | `uint32` | singular |
| 4 | `weapon_id` | `uint32` | singular |
| 5 | `OAHJPGGOKKI` | `uint32` | singular |

**响应 SC_TpsShootStart**

_空消息（无字段）_

### 21755 `CS_TpsShootFinish`

**请求 CS_TpsShootFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `stage_id` | `uint32` | singular |
| 3 | `duration` | `uint32` | singular |
| 4 | `rank` | `uint32` | singular |
| 5 | `result` | `uint32` | singular |
| 6 | `CHBFHIPAOIE` | `uint32` | singular |
| 7 | `score` | `uint32` | singular |

**响应 SC_TpsShootFinish**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `rank` | `uint32` | singular |
| 2 | `duration` | `uint32` | singular |
| 3 | `unlock_stage` | `uint32` | singular |
| 4 | `JHONJAGOIHM` | `uint32` | repeated |
| 5 | `LKEFGIDEOLJ` | `uint32` | repeated |
| 6 | `theme_id` | `uint32` | singular |
| 7 | `stage_id` | `uint32` | singular |
| 8 | `DBOELJHEODN` | `uint32` | singular |
| 9 | `OMKDBLAGFCJ` | `uint32` | singular |
| 10 | `ABHMEPBBBOC` | `uint32` | singular |
| 11 | `CHBFHIPAOIE` | `uint32` | singular |
| 12 | `KMOPGGCJEIP` | `uint32` | singular |
| 13 | `score` | `uint32` | singular |
| 14 | `DHPANBJNEIN` | `uint32` | singular |

### 21757 `CS_TpsShootRank`

**请求 CS_TpsShootRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OCGNAONELAA` | `ICNGPLIGIGK` | singular |
| 3 | `IBOOHICHJGC` | `uint64` | repeated |

**响应 SC_TpsShootRank**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `theme_id` | `uint32` | singular |
| 2 | `OCGNAONELAA` | `CNFJFPEBJLA` | singular |
| 3 | `JADNNNNIIMB` | `NEOMHANHBEM` | repeated |

## Treasure

### 12534 `CS_TreasureLvUp`

**请求 CS_TreasureLvUp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ONMNEMDCEIJ` | `uint32` | singular |

**响应 SC_TreasureLvUp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `level` | `uint32` | singular |
| 2 | `exp` | `uint32` | singular |

## Uav

### 11900 `CS_UavRevelant`

**请求 CS_UavRevelant**

_空消息（无字段）_

**响应 SC_UavRevelant**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uav_revelant` | `UavRevelant` | singular |

### 11904 `CS_UavArmLevelUp`

**请求 CS_UavArmLevelUp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |

**响应 SC_UavArmLevelUp**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `arm` | `UavArm` | singular |

### 11906 `CS_UavArmInstall`

**请求 CS_UavArmInstall**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `position` | `uint32` | singular |
| 2 | `arm_id` | `uint32` | singular |

**响应 SC_UavArmInstall**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `uav_equips` | `uint32` | repeated |

### 11910 `CS_UavUpGrade`

**请求 CS_UavUpGrade**

_空消息（无字段）_

**响应 SC_UavUpGrade**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `grade` | `uint32` | singular |

## Unlock

### 11908 `CS_UnlockUavArm`

**请求 CS_UnlockUavArm**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `arm_id` | `uint32` | singular |

**响应 SC_UnlockUavArm**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `arm` | `UavArm` | singular |

### 11938 `CS_UnlockFinalMode`

**请求 CS_UnlockFinalMode**

_空消息（无字段）_

**响应 SC_UnlockFinalMode**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `PKDEDLNABOI` | `bool` | singular |

### 12540 `CS_UnlockAdvancedReward`

**请求 CS_UnlockAdvancedReward**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `ONMNEMDCEIJ` | `uint32` | singular |

**响应 SC_UnlockAdvancedReward**

_空消息（无字段）_

### 21705 `CS_UnlockTalent`

**请求 CS_UnlockTalent**

_proto 中无定义_

**响应 SC_UnlockTalent**

_proto 中无定义_

## Update

### 10494 `CS_UpdateSettingEndlessTowerShare`

**请求 CS_UpdateSettingEndlessTowerShare**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `FKBNIHBEJME` | `bool` | singular |

**响应 SC_UpdateSettingEndlessTowerShare**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `FKBNIHBEJME` | `bool` | singular |

## Use

### 10452 `CS_UseGiftPick`

**请求 CS_UseGiftPick**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `item` | `uint32` | singular |
| 2 | `select` | `uint32` | repeated |
| 3 | `num` | `uint32` | singular |

**响应 SC_UseGiftPick**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `item` | `uint32` | singular |
| 3 | `num` | `uint32` | singular |

### 11219 `CS_UseCustomizedGift`

**请求 CS_UseCustomizedGift**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `JGPCKFBCLBP` | `uint32` | singular |
| 3 | `HKEJMFJDEBB` | `uint32` | singular |
| 4 | `num` | `uint32` | singular |

**响应 SC_UseCustomizedGift**

| # | 字段 | 类型 | 基数 |
|---|---|---|---|
| 1 | `id` | `uint32` | singular |
| 2 | `num` | `uint32` | singular |

