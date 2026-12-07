# 02 · 字段需求 vs GRIFFIN 现状（对照表）

> 基准：本目录数据 = CN PC **4.0.5136** / STC 表 **1152911**（2026-11-11 反汇编整理）
> 对照对象：GRIFFIN **1.0.30**（源码 commit d361c23，STC 表 **1214807**）
> 结论：GRIFFIN 不是"按客户端字段需求逐条填"，而是"按流程需要选择性填"。
> 下表把差异列清楚，方便按需补。

## 1. 总体差异

| 维度 | 本目录（NTRSimulator 改造版） | GRIFFIN 1.0.30 |
|---|---|---|
| 客户端上行消息 | 1020 条 | 以其 proto 为准（更全） |
| 已实现 handler | 176 / 960（18%） | 约 430 / 1020（42%） |
| 字段填充策略 | 逐字段对齐（本目录目标） | 够用优先，缺的走别的机制绕 |
| 战斗模型 | 客户端算 + 服务端重放（依赖字段完整） | 客户端算 + **服务端校验结果**（不需要字段完整） |
| 表版本 | 1152911 | 1214807（启动时从官方 CDN 下载） |

## 2. 典型例：`SC_StageStart.StageBattle`（26 字段）

| # | 字段 | 本目录结论 | GRIFFIN `CreateBattle` |
|---|---|---|---|
| 1 | `id` | 未填 | **填**（随机 long） |
| 2 | `stc_stage_id` | 已填 | **填** |
| 3 | `stage_class` | 未填 | **填**（由 StageData 转枚举） |
| 4 | `random_seed` | 未填 | **填**（随机） |
| 5 | `battle_level` | 未填 | **填**（关卡推荐等级 / 英雄模式等级） |
| 6 | `battle_enchantments` | 未填 | 未填 |
| 7 | `side` | 未填（建议优先补） | **填**（PlayerSide） |
| 8 | `user_sides` | 未填 | **填**（uid → PlayerSide） |
| 9 | `camps` | 默认不发（环境变量开关） | 未填 |
| 10 | `result` | 未填（结算阶段才用） | 未填 |
| 11 | `auto` | 未填 | **填** |
| 12 | `events` | 未填 | 未填 |
| 13 | `monster_offensive` | 未填 | 未填 |
| 14 | `extra_slg_undo_times` | 未填 | 未填 |
| 15 | `dz_property_value` | 未填 | 未填 |
| 16 | `predeployment_complated` | 未填 | 未填 |
| 17 | `leader_id` | 已填 | 未填（`FormationId = 0`） |
| 18 | `battle_type` | 未填 | 未填 |
| 19 | `weapon_weak` | 未填 | 未填 |
| 20 | `element_weak` | 未填 | 未填 |
| 21 | `formation_id` | 已填（固定 1） | **填 0** |
| 22 | `need_sync_formation` | 未填 | 未填 |
| 23 | `sp_buff_choosen` | 未填 | 未填 |
| 24 | `is_pass` | 未填 | 未填 |
| 25 | `killed_chest_monster` | 未填 | 未填 |
| 26 | `vice_battle_info` | 未填 | 未填 |

计数：本目录 **4 / 26**，GRIFFIN **9 / 26**。
GRIFFIN 多填的是 `id / stage_class / random_seed / battle_level / side / user_sides / auto`，
少的只有 `leader_id`；两边都没填的是跟 SLG/暗区/弱点/副战斗相关的 13 个字段。

> 为什么 GRIFFIN 可以不填：它的战斗结算由客户端上报、服务端校验，
> 不需要服务端生成完整战斗对象；本目录所在的实现需要客户端重放，所以字段必须齐。

## 3. 典型例：`Dorm`（宿舍，9 条）

- 本目录（4.0.5136 / 1152911）：11600 `CS_Dorm` 起共 9 条，响应在 proto 中无定义，
  需要从 dump.cs 里按字段需求补。
- GRIFFIN（1214807）：proto 里 `MSG_SC_Dorm = 11601` 存在，但**没有 `message SC_Dorm` 定义**；
  生成的 `DormHandlerBase` 只有 4 个方法：
  `HandleDormSkinChange / HandleDormGetCharacterReward / HandleDormInfo / HandleDormSetLove`。
  → 11600 主消息没有对应实现，和本目录"响应 proto 中无定义"的结论一致。

## 4. 字段对照怎么用（给 GRIFFIN 的建议流程）

1. 以 `data/field_catalog_4.0.5136_t1152911.csv` 为索引，按功能族挑要做的消息；
2. 在 GRIFFIN 的 `Griffin.Common.Proto/protos/GF2_deobfuscated.proto`（1214807 版）
   里确认同名 message 是否存在、字段号是否变化；
3. 字段存在 → 在对应 handler 里按本目录的"请求/响应"清单填充；
4. 字段已在新版删除/改名 → 以新版 proto 为准，并把差异记录到本目录（便于回溯）；
5. 每次补完，在 `README.md` 的版本矩阵里注明"基于哪个客户端/表版本验证"。

## 5. 优先级建议（按对玩家的可见影响）

| 优先级 | 功能族 | 原因 |
|---|---|---|
| P0 | Stage（`SC_StageStart` 的 `side/user_sides/camps`） | 战斗能否正常开场 |
| P0 | Store / 支付（见 `03_支付真接入.md`） | 现金商品能否购买 |
| P1 | Dorm（宿舍 9 条） | 玩家高频界面，GRIFFIN 目前无主响应 |
| P1 | Lounge / Love | 大厅互动与好感度展示 |
| P2 | Rouge / Sand / Guild / Monopoly | 玩法扩展，工作量大 |
| P3 | 其余（Theme/Activity/Battle/Support…） | 按需 |
