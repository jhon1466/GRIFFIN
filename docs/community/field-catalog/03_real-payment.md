# 03 · 真支付接入（字段级实现 + 全线覆盖方案）

> 结论先行：GRIFFIN 1.0.30 的 SDKServer **没有任何支付端点**；
> 本方案是在 NTRSimulator 上**已实测通过**的字段级实现，可直接移植。
> 这里不是"假装成功"，是**按客户端反汇编要求返回字段**，客户端会真正走完购买流程并触发发货。

## 1. 客户端到底要什么（反汇编实证）

### 1.1 下单：`POST /alipay/create_order_qr`（或 `weixin`）

客户端 `CreateOrderByQR` 的成功回调要求响应 `data` 内层**同时存在三个 key**：

```csharp
var inner = data["data"];        // get_Item：缺 key 直接 KeyNotFoundException
var limit    = inner["limit"];   // 若为对象 → 走限流回调（失败）
var param    = inner["param"];   // 字符串 = 二维码内容
var order_id = inner["order_id"];// 字符串 = 订单号
if (param/order_id 是字符串) onCreateQROrderSucc(param, order_id);
```

### 1.2 轮询：`/order/qr_confirm`

```csharp
var d = data["data"];
if ((int)d == 1) onOrderPaySuccess.Invoke();
```

### 1.3 服务端最小正确响应

```json
POST /alipay/create_order_qr
{ "code": 0, "msg": "ok",
  "data": { "limit": 0, "param": "https://gf2-zonepay.sunborngame.com/mock/qr?order=<id>",
            "order_id": "<id>" } }

POST /order/qr_confirm
{ "code": 0, "msg": "ok", "data": 1 }
```

> `limit` 必须是**非对象值**（0 即可），否则客户端按"限流"处理；
> `param` 必须是能解析的二维码 URL 字符串；`order_id` 任意唯一字符串。

## 2. 请求体里有什么（用于映射商品）

```json
{
  "device_num": "<设备指纹>",
  "request_id": "<uuid>",
  "product_id": "com.sunborn.SnqxExilium.cn.diamond1",
  "channel_openid": "<openid>",
  "amount": 600,
  "os": 3,
  "subject": "信用币×60",
  "mac": "",
  "monetary_unit": "CNY",
  "reyun_channel_id": "1038",
  "game_channel_id": 5,
  "sub_id": "1038",
  "language": "cn"
}
```
请求头：`Authorization: base64({"openid","expires","is_guest","uid"}) + "." + 签名`

**不校验签名**（客户端只签不验），所以服务端不用实现签名校验。

## 3. 已实现范围（NTRSimulator 改造版）

| 文件 | 作用 |
|---|---|
| `SDKController.cs` | 拦截 `create_order_qr` / `qr_confirm`，返回上面的精确结构 |
| `PurchaseGrantWorker.cs` | 后台每秒扫描 `pending_purchase.txt` → 按商品表发货 → 推 `SC_Index` / `SC_Items` |

发货链路：
```
create_order_qr 请求 → 写 pending_purchase.txt（product_id / amount / subject / 时间）
PurchaseGrantWorker（BackgroundService，1s 轮询）
  → StorePayData 匹配商品
  → StoreGoodData.reward 取奖励
  → ItemData.IconPath 解析出时装 id
  → 写 CostumeEntity（只这一件）
  → 主动推 SC_Index（拥有列表）+ SC_Items（背包）
```

**当前只接入了服装（Costume）一条分支**，其他商品类型未接。

## 4. 全线覆盖方案（要补的部分）

### 4.1 按 reward 类型分支

`StoreGoodData.reward` 是"类型 + id + 数量"的结构（具体编码以客户端表为准），需要按类型分发：

| reward 类型 | 目标实体 | 推送 |
|---|---|---|
| Costume（时装） | `CostumeEntity` | `SC_Index` + `SC_Items` |
| Item（道具） | `ItemEntity`（数量累加） | `SC_Items` |
| Weapon（武器） | `WeaponEntity` | `SC_Index` + `SC_Weapon`（若有） |
| Currency（信用币/钻石等） | 账号货币字段 | `SC_Items` / 对应货币消息 |
| 礼包（多奖励） | 逐条拆开按上面分发 | 合并推送一次 |

### 4.2 幂等与去重

- 客户端会**重复轮询** `qr_confirm`（成功前每秒一次），必须保证**只发货一次**：
  以 `order_id` 为主键记录已处理订单（内存 Set + 落盘 `granted_orders.txt`）。
- 订单写入时带 `request_id`，同一 `request_id` 重复下单只登记一次。

### 4.3 失败与回滚

- 商品匹配不到 → 不发货，记录 `unmatched_products.txt`（含 product_id/subject/amount），
  便于后续补映射，而不是静默丢单。
- 发货异常 → 订单标记 `failed`，下轮重试；连续失败 3 次落 `failed_orders.txt`。

### 4.4 移植到 GRIFFIN 的具体位置

| GRIFFIN 侧 | 要做的事 |
|---|---|
| `Griffin.SDKServer/Controllers/` | 新增 `PaymentController`（或加到 `SDKController`），实现两个路由 |
| `Griffin.SDKServer/Program.cs` | 注册控制器（默认已启用 Controller 路由） |
| `Griffin.GameServer/Services/` | 新增 `PurchaseGrantWorker : BackgroundService`，注册为 HostedService |
| `Griffin.Database` | 复用现有实体（Costume/Item/Weapon/账号货币）；若 reward 需要新表，按现有迁移方式加 |
| 推送 | 用 GRIFFIN 现有的 connection.Send / 广播接口推 `SC_Index`、`SC_Items` |

> GRIFFIN 的 SDKServer 是标准 ASP.NET Core 控制器风格，
> 不需要 NTRSimulator 那种 `catchAll` 路由；把上面两段 JSON 原样返回即可。

## 5. 验证方法（可重复）

1. 启动服务端，客户端登录进大厅；
2. 打开商城 → 点现金商品 → 应弹二维码（说明下单字段正确）；
3. 不扫码，客户端轮询 `qr_confirm` → 返回 `data=1` 后应弹"购买成功"；
4. 查 `pending_purchase.txt` 是否有记录；
5. 查角色背包/时装列表是否到账；
6. 重复点同一商品 → 确认不会重复发货（幂等）。

## 6. 与"假支付"的区别

| | 假支付 | 本方案 |
|---|---|---|
| 响应字段 | 随便回 `{code:0}` | 严格按反汇编要求（`limit/param/order_id`、`data==1`） |
| 客户端表现 | 报错 / 卡住 / 静默失败 | 正常弹二维码、正常显示购买成功 |
| 发货 | 无 | 按商品表真实写实体并推送 |
| 可维护性 | 改客户端 | 只改服务端，客户端原版 |
