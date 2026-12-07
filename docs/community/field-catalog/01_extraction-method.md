# 01 · 字段表是怎么拿到的（可重复步骤）

> 目标：让任何人用同一套步骤，从**任意版本的 GF2 客户端**重新生成字段表，
> 而不是依赖某个人的 dump。以下步骤在 CN PC 4.0.5136 上实测通过。

## 0. 环境与工具

| 工具 | 用途 |
|---|---|
| Il2CppDumper（v6.7.46 实测可用） | 用元数据 + GameAssembly.dll 产出 `dump.cs` / `script.json` / `stringliteral.json` |
| capstone（Python 或 C） | 反汇编指定 RVA，读 `[rip+disp]` 常量 |
| 进程内存读取（ReadProcessMemory） | 抠出运行时解密后的 `global-metadata.dat` |
| 任意十六进制编辑器 | 修元数据版本字段 |

原版工具在 `tools/`（作者自写，C 实现，Windows 直接编译）：
`gf2_memsnap.c`、`gf2_il2dump.c`、`gf2_memfind.c`、`gf2_readhook.c`、`gf2_luahook.c`。

## 1. 为什么不能直接用磁盘上的 global-metadata.dat

- 磁盘文件 `GF2_Exilium_Data/il2cpp_data/Metadata/global-metadata.dat` 是**加密的**，
  Il2CppDumper 直接报 `invalid metadata`。
- 运行时游戏会把解密后的副本放在进程内存：实测区域 `VA=0x2A60DCF9000`，
  长度 **17,924,096 字节**，元数据魔数 `0xFAB11BAF` 位于区内 `+64`。
- 该 VA 每次启动会变，所以要**按魔数扫描**而不是写死地址。

## 2. 抠出解密后的元数据

```
1) 启动客户端到登录/大厅界面（元数据已解密）
2) 找到 GF2_Exilium.exe 进程
3) 用 VirtualQueryEx 遍历可读区域，逐块读 4 字节找 0xFAB11BAF（在块内偏移 64 处）
4) 命中后按头部长度字段读出整块（实测 17,924,096 字节）
5) 存为 global-metadata.dec.dat
```

## 3. 修元数据版本字段（★ 魔改 Unity 客户端必看）

> 这条是最容易卡住别人的地方，先写清楚：**我们这份客户端是魔改过 Unity 的**，
> 它的 il2cpp 元数据头与官方原版不一致，Il2CppDumper 默认参数会直接失败。

- 解密副本头部的版本字段被改过（原始值 `0x01117CE8`）。
- 把该处的**版本号写成 24**（Il2CppDumper 认的版本号，实际解析成功为 v24.4），其余保持原样。
- 不修的话 Il2CppDumper 会报 `invalid metadata` 或产出错乱结果。
- 如果 24 不行，就把版本字段**在一段合理范围内逐个试**（我们就是这么试出 24 的），
  以 `dump.cs` 能正常生成为准。
- 魔改 Unity 还意味着：客户端用的是**改过的 Unity 运行时**（il2cpp 版本不是官方标准值），
  所以元数据头里的版本字段非标准；字段结论要标注是"魔改 Unity 版客户端"上得到的，
  官方原版可能略有差异。

## 4. 跑 Il2CppDumper

```
Il2CppDumper.exe GameAssembly.dll global-metadata.dec.dat out/
```

产出：
- `out/dump.cs` —— 全部类/方法/字段（实测 38.7 MB）
- `out/script.json` —— RVA → 方法名
- `out/stringliteral.json` —— 代码引用的字符串字面量 + 地址（1.6 MB）

## 5. 反汇编拿"客户端到底要什么字段"

关键手法：客户端读 JSON 用的是 `get_Item`（缺失 key 直接抛异常），
所以只要看它**读了哪些 key**，就知道服务端必须给什么。

```
1) 在 dump.cs 里搜方法名（例：CreateOrderByQR、RequestQROrderState）
2) 从 script.json 取该方法的 RVA
3) capstone 反汇编 GameAssembly.dll（ImageBase 0x180000000）该 RVA 起的函数
4) 把 [rip+disp] 指令算成绝对地址
5) 用绝对地址去 stringliteral.json 查字符串 → 得到字段名 / 判定常量
```

实测得到的两个支付结论：

```
CreateOrderByQR：
  inner = data["data"];
  limit    = inner["limit"];      // 必须存在；是对象则走限流失败回调
  param    = inner["param"];      // 字符串 = 二维码内容
  order_id = inner["order_id"];   // 字符串 = 订单号
  → 三者齐备且 param/order_id 为字符串，才进 onCreateQROrderSucc

RequestQROrderState（order/qr_confirm）：
  d = data["data"];
  if ((int)d == 1) onOrderPaySuccess.Invoke();
```

## 6. 提取字段清单（用于本目录的 CSV）

- 用 dump.cs 的 message 定义 + `GF2_deobfuscated.proto` 的字段号/类型做交叉核对。
- 本目录的 288 条缺失消息就是这样逐条整理的：消息号、名称、请求字段、响应字段。
- 重新生成：`python tools/build_catalog.py`（把报告路径改成你的 dump 产物即可）。

## 7. 版本标注规范（给字段表打标签）

每条字段结论必须能回答三个问题：

1. 客户端版本（例：CN PC 4.0.5136）
2. STC 表版本（例：1152911）
3. 依据（dump.cs 方法名 + RVA / proto 行号 / 反汇编指令）

本目录所有字段都按这个规范标注；GRIFFIN 侧对接时也建议沿用，
否则两个不同版本的字段混在一起会互相误导。
