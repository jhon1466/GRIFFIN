# Darkov · Android event fixtures

Eight event streams rebuilt from Android PCAPdroid sessions. They cover depths 2–3 only. Use them to check event order, container contents and room transitions. They do not identify the official probability tables. There are no desktop or emulator captures here.

These are **event-only PCAPs** with link type USER0 (147). Each packet contains a single ASCII JSON array. The PCAP timestamps are synthetic (zero seconds, zero-based packet index in the microseconds field). They preserve order, never elapsed time. No IP or transport headers, raw protocol buffers, login traffic, player/room IDs, coordinates, messages, original timestamps or device details are included. They cannot be replayed as network traffic or parsed as original game packets.

## Read and check

Run from this directory with Python 3.9 or later. No packages are required.

```sh
python read_events.py
python read_events.py --dump android-07.pcap
```

The first command validates the packet headers, order, event schema and canonical JSON for all eight files. The second emits JSON Lines. For example, filter for `boss_action`, `state` and `loot` to follow the boss encounter. Do not use this reader as a general sanitizer for other captures.

## Session guide · 内容索引

| File | Events | Loot samples | Recorded gameplay · 游玩内容 |
| --- | ---: | ---: | --- |
| [01](android-01.pcap) | 122 | 34 | Depth 2, Nest. Armor, weapon and ammo crates, elite corpses, crafting and repairs. 钢铁栖巢，防具、武器、弹药箱、精英掉落和制作维修。 |
| [02](android-02.pcap) | 121 | 24 | Depth 2, Nest. Two loads, two weather codes, purchases, sales and weapon upgrades. 栖巢两次加载、天气、交易和武器升级。 |
| [03](android-03.pcap) | 91 | 30 | Depth 2, Nest. Single load, four ammo boxes, a vault and an airdrop-type supply. 栖巢单次加载，四个弹药箱、密藏和武造储藏。 |
| [04](android-04.pcap) | 113 | 36 | Depth 2, Nest. Three loads, weather codes 1/3/5, vault and two elite corpses. 栖巢多次加载、天气、密藏及两份精英掉落。 |
| [05](android-05.pcap) | 11 | 0 | Depth 2. Temporary exit and reply with flag 2, then march mode 2 and protection. 暂离及恢复，适合检查重入顺序。 |
| [06](android-06.pcap) | 312 | 90 | Depth 2, stages 1001 and 1101. Object transitions, transfer, crafting, trade and results. 栖巢与特殊场景，装置交互、转场、制造、交易及结算。 |
| [07](android-07.pcap) | 181 | 38 | Depth 2 into 3. Boss actions 616918/616919, gate 333 → 306, boss loot, five weather codes, fatal protection. 掠夺者激活、闸机解锁、头目掉落、天气和锋芒未折。 |
| [08](android-08.pcap) | 117 | 28 | Depth 3. Three transfers into the mine, weather changes, fatal protection and item sources. 钢铁栖巢至赤海矿场三次过图、天气、免死和物资。 |

## Event schema

Field numbers below refer to the original game messages. The event labels and arrays are an export format. Repeated starts may include reconnects and transitions. A transition is a state change, not proof of an item debit. Events from the same update have a deterministic export order.

| JSON array | Source and meaning |
| --- | --- |
| `["march", mode]` | 26003 field 6. Missing values are shown as 0. |
| `["start", stage, depth]` | 26007, nested stage and world level. 1001 is 钢铁栖巢, 1002 is 赤海矿场. |
| `["exit", message, flag]` | 26004 or 26005 field 1. A missing flag is 0. |
| `["request", message]` | Only the message type. 26018 sell, 26022 craft, 26024 upgrade weapon, 26026 repair, 26042 buy, 26068 collect craft. A request does not confirm success. |
| `["result"]` | 26014 observed. The outcome and settlement data are omitted. |
| `["boss_action", skill]` | 26012, actor event 14. Only the two listed action types are retained. |
| `["weather", code]` | 26015 component 23, first weather value only. |
| `["state", from, to]` | 26015 component 22. Public interaction-state numbers, with no instance or location. |
| `["transfer"]` | 26015 component 39. Cross-check the next available start. |
| `["protection", kind]` | 26015 component 17. Export code 1 means buff 320030202, code 2 means buff 100009. |
| `["passive_consumed"]` | 26015 component 18, removal of buff 320030201. |
| `["loot", kind, [[item, quality, quantity], ...]]` | 26015 component 9. Static item and container configuration numbers, ranks 1–6 (white to red), stack sizes. No item instance IDs. |

The 280 loot records retain the first eligible contents of interacted containers and generated enemy corpses. Repeated item instances, player recovery/drop bags, fixed starting supplies and quest-only items were excluded. Each static item number and rank was checked against the game tables during export. Only the Android subset is represented. The samples are useful as regression examples, not as a distribution target for late-game balance.
