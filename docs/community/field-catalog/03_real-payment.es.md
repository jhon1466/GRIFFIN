# 03 · Pago real (implementación a nivel de campo + plan de cobertura total)

> Resumen: el SDKServer de GRIFFIN 1.0.30 **no tiene ningún endpoint de pago**.
> Esta solución está **probada** en un servidor basado en NTRSimulator y se puede portar directamente.
> No es "simular que se pagó": se devuelven **los campos que el cliente exige** (según desensamblado),
> el cliente completa la compra de verdad y se entrega el artículo.

## 1. Qué exige el cliente (evidencia por desensamblado)

### 1.1 Crear pedido: `POST /alipay/create_order_qr` (o `weixin`)

La callback de éxito de `CreateOrderByQR` exige que `data` contenga **las tres claves a la vez**:

```csharp
var inner = data["data"];        // get_Item: si falta la clave → KeyNotFoundException
var limit    = inner["limit"];   // si es objeto → callback de límite (fallo)
var param    = inner["param"];   // string = contenido del QR
var order_id = inner["order_id"];// string = número de pedido
if (param/order_id son string) onCreateQROrderSucc(param, order_id);
```

### 1.2 Consulta: `/order/qr_confirm`

```csharp
var d = data["data"];
if ((int)d == 1) onOrderPaySuccess.Invoke();
```

### 1.3 Respuesta mínima correcta del servidor

```json
POST /alipay/create_order_qr
{ "code": 0, "msg": "ok",
  "data": { "limit": 0, "param": "https://gf2-zonepay.sunborngame.com/mock/qr?order=<id>",
            "order_id": "<id>" } }

POST /order/qr_confirm
{ "code": 0, "msg": "ok", "data": 1 }
```

> `limit` debe ser un **valor no objeto** (0), si no el cliente lo trata como límite de frecuencia;
> `param` debe ser un string con URL de QR parseable; `order_id` cualquier string único.

## 2. Qué trae el cuerpo de la petición (para mapear el artículo)

```json
{
  "device_num": "<huella del dispositivo>",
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
Cabecera: `Authorization: base64({"openid","expires","is_guest","uid"}) + "." + firma`

**No se valida la firma** (el cliente firma pero no verifica), así que el servidor no necesita implementarla.

## 3. Alcance implementado (servidor NTRSimulator modificado)

| Archivo | Función |
|---|---|
| `SDKController.cs` | intercepta `create_order_qr` / `qr_confirm` y devuelve la estructura exacta |
| `PurchaseGrantWorker.cs` | worker en segundo plano: cada segundo lee `pending_purchase.txt` → entrega según la tabla → empuja `SC_Index` / `SC_Items` |

Cadena de entrega:
```
petición create_order_qr → escribe pending_purchase.txt (product_id / amount / subject / hora)
PurchaseGrantWorker (BackgroundService, sondeo 1 s)
  → coincide StorePayData
  → StoreGoodData.reward como recompensa
  → ItemData.IconPath → id de traje
  → escribe CostumeEntity (solo ese)
  → empuja SC_Index (lista de posesión) + SC_Items (inventario)
```

**Actualmente solo está implementada la rama de trajes (Costume)**; el resto de tipos no está conectado.

## 4. Plan de cobertura total (lo que falta)

### 4.1 Ramificar por tipo de recompensa

`StoreGoodData.reward` tiene estructura "tipo + id + cantidad"; hay que repartir por tipo:

| Tipo de recompensa | Entidad destino | Push |
|---|---|---|
| Costume (traje) | `CostumeEntity` | `SC_Index` + `SC_Items` |
| Item (objeto) | `ItemEntity` (acumular cantidad) | `SC_Items` |
| Weapon (arma) | `WeaponEntity` | `SC_Index` + `SC_Weapon` (si existe) |
| Currency (crédito/diamante) | campo de moneda de la cuenta | `SC_Items` / mensaje de moneda correspondiente |
| Pack (varias recompensas) | separar y repartir según lo anterior | un solo push combinado |

### 4.2 Idempotencia y duplicados

- El cliente **consulta `qr_confirm` repetidamente** (cada segundo hasta el éxito): hay que entregar **una sola vez**.
  Usa `order_id` como clave (Set en memoria + `granted_orders.txt` en disco).
- Al registrar el pedido guarda también `request_id`; el mismo `request_id` no debe registrarse dos veces.

### 4.3 Fallos y reintentos

- Artículo sin mapear → no entregar y anotar en `unmatched_products.txt` (product_id/subject/amount),
  para completar el mapeo después, en lugar de perder el pedido en silencio.
- Error al entregar → marcar `failed` y reintentar en la siguiente vuelta; tras 3 fallos, `failed_orders.txt`.

### 4.4 Dónde encaja en GRIFFIN

| En GRIFFIN | Qué hacer |
|---|---|
| `Griffin.SDKServer/Controllers/` | añadir `PaymentController` (o ampliar `SDKController`) con las dos rutas |
| `Griffin.SDKServer/Program.cs` | registrar el controlador (el routing de controllers ya está activo) |
| `Griffin.GameServer/Services/` | añadir `PurchaseGrantWorker : BackgroundService` y registrarlo como HostedService |
| `Griffin.Database` | reutilizar entidades existentes (Costume/Item/Weapon/moneda); si hace falta una tabla nueva, seguir las migraciones existentes |
| Push | usar la interfaz de envío/broadcast actual de GRIFFIN para `SC_Index`, `SC_Items` |

> El SDKServer de GRIFFIN usa controladores ASP.NET Core estándar; no hace falta el routing `catchAll`
> de NTRSimulator. Basta con devolver los dos JSON tal cual.

## 5. Cómo verificar (reproducible)

1. arrancar el servidor y entrar al lobby con el cliente;
2. abrir la tienda → pulsar un artículo de pago → debe salir el QR (campos de pedido correctos);
3. sin escanear, el cliente consulta `qr_confirm` → al devolver `data=1` debe salir "compra exitosa";
4. comprobar que `pending_purchase.txt` tiene el registro;
5. comprobar inventario/lista de trajes;
6. repetir la compra del mismo artículo → no debe entregar dos veces (idempotencia).

## 6. Diferencia con un "pago falso"

| | Pago falso | Esta solución |
|---|---|---|
| Campos de respuesta | cualquier `{code:0}` | exactos según desensamblado (`limit/param/order_id`, `data==1`) |
| Comportamiento del cliente | error / bloqueo / fallo silencioso | QR normal y "compra exitosa" normal |
| Entrega | ninguna | escribe entidades reales y hace push |
| Mantenimiento | hay que modificar el cliente | solo servidor; cliente original |
