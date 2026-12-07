# 04 · GRIFFIN 接入清单（照着改就行）

> 目标：把本目录的两块内容（字段需求 + 真支付）落到 GRIFFIN 1.0.30 的代码结构里。
> 所有路径以仓库根为起点；行号基于 commit `d361c23`，改版后请以类名/方法名为准。

## A. 字段需求目录的接入

### A1. 先建立版本锚点（避免两版字段混用）

| 位置 | 内容 |
|---|---|
| `Griffin.Common.Proto/protos/GF2_deobfuscated.proto` | 1214807 版字段定义 |
| 本目录 `data/field_catalog_4.0.5136_t1152911.csv` | 1152911 版字段需求 |
| 建议 | 新增 `data/field_catalog_1214807.csv`（由 GRIFFIN 的 proto 自动生成），两版并存 |

### A2. 补字段的落点

| 消息族 | GRIFFIN 文件 | 说明 |
|---|---|---|
| Stage | `Griffin.GameServer/Handlers/StageHandler.cs` → `CreateBattle(...)` | 当前填 9/26；缺的 13 个字段见 `02_与GRIFFIN对照.md` 第 2 节 |
| Dorm | `Griffin.GameServer/Handlers/`（当前无 `DormHandler`） | proto 无 `SC_Dorm`；`PacketHandlerBases.g.cs` 只有 DormInfo/SetLove 等 4 个 |
| Store | `Griffin.GameServer/Handlers/StoreHandler.cs` / `RubyShopHandler.cs` | 与支付发货共用商品表 |
| Love / Lounge | 同类 handler | 优先级 P1 |

### A3. 补字段的判断标准

1. 客户端用 `get_Item` 读的 key → **必须存在**（否则异常/静默失败）；
2. 客户端用 `TryGet` / 有默认值的 → 可缺省；
3. 缺字段导致的症状写进提交说明（例：`side` 缺失 → 开场无己方阵营）。

## B. 真支付的接入（按顺序）

### B1. SDK 侧（`Griffin.SDKServer`）

新增 `Controllers/PaymentController.cs`：

```csharp
[ApiController, Route("/")]
public class PaymentController : ControllerBase
{
    // 下单：必须同时给 limit / param / order_id
    [HttpPost("alipay/create_order_qr")]
    [HttpPost("weixin/create_order_qr")]
    public IResult CreateOrderQr([FromBody] JsonElement body) {
        var orderId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        // 1) 记录 pending（product_id / amount / subject / request_id / orderId）
        // 2) 返回精确结构
        return Results.Json(new {
            code = 0, msg = "ok",
            data = new { limit = 0,
                         param = $"https://gf2-zonepay.sunborngame.com/mock/qr?order={orderId}",
                         order_id = orderId }
        });
    }

    // 轮询：data == 1 才会触发 onOrderPaySuccess
    [HttpPost("order/qr_confirm")]
    public IResult QrConfirm([FromBody] JsonElement body)
        => Results.Json(new { code = 0, msg = "ok", data = 1 });
}
```

要点：
- `limit` 必须是**非对象**（0）；给对象会走限流分支；
- `param` / `order_id` 必须是字符串；
- 不校验 `Authorization` 签名（客户端只签不验）。

### B2. 发货侧（`Griffin.GameServer`）

新增 `Services/PurchaseGrantWorker.cs`（`BackgroundService`，1 秒轮询）：

```
pending_purchase.txt
  → 匹配 StorePayData / StoreGoodData
  → 解析 reward（类型 + id + 数量）
  → 按类型写实体：Costume / Item / Weapon / Currency
  → 推送 SC_Index + SC_Items（一次合并推）
  → 订单标记已处理（幂等：order_id / request_id 双键）
```

### B3. 必须处理的三个坑

| 坑 | 处理 |
|---|---|
| 客户端重复轮询 `qr_confirm` | 按 `order_id` 去重，只发一次货 |
| 商品映射缺失 | 记录 `unmatched_products.txt`，不静默丢单 |
| 发货异常 | 标记失败并重试，3 次后落 `failed_orders.txt` |

## C. 提交给上游的建议形态

1. **Issue**：贴 `02_与GRIFFIN对照.md` 第 2/3 节 + `data/` 里的 CSV，说明"字段级需求来源与版本"；
2. **PR**：
   - `feat(sdk): real payment endpoints (create_order_qr / qr_confirm)`
   - `feat(shop): purchase delivery worker (costume first, then item/weapon/currency)`
   - `docs: field catalog v4.0.5136/t1152911 + how it was extracted`
3. **附**：`docs/01_字段表来源与复现.md`（别人能复现，才敢合）。

## D. 验收清单（提交前自测）

- [ ] 商城点现金商品 → 弹二维码
- [ ] 不扫码 → 客户端显示"购买成功"
- [ ] 背包/时装列表到账
- [ ] 同一商品重复购买 → 不重复发货
- [ ] 未映射商品 → 有记录、不崩
- [ ] 服务端重启后 → 已处理订单不重复发货
- [ ] 战斗开场有己方单位（补 `side/user_sides/camps` 后）
- [ ] 宿舍界面能进且不报错（补 `SC_Dorm` 后）
