# 04 · Lista de integración en GRIFFIN (paso a paso)

> Objetivo: llevar las dos partes de este directorio (campos y pago real) a la estructura de GRIFFIN 1.0.30.
> Rutas desde la raíz del repo; los números de línea corresponden al commit `d361c23`,
> si cambia la versión guíate por el nombre de clase/método.

## A. Integrar el catálogo de campos

### A1. Fijar primero el ancla de versión (evitar mezclar dos versiones)

| Ubicación | Contenido |
|---|---|
| `Griffin.Common.Proto/protos/GF2_deobfuscated.proto` | definiciones versión 1214807 |
| `data/field_catalog_4.0.5136_t1152911.csv` de este directorio | requisitos versión 1152911 |
| Sugerencia | añadir `data/field_catalog_1214807.csv` generado desde el proto de GRIFFIN y mantener ambas versiones |

### A2. Dónde rellenar los campos

| Familia | Archivo de GRIFFIN | Nota |
|---|---|---|
| Stage | `Griffin.GameServer/Handlers/StageHandler.cs` → `CreateBattle(...)` | hoy rellena 9/26; los 13 que faltan están en `02_gap-analysis.es.md` §2 |
| Dorm | `Griffin.GameServer/Handlers/` (hoy no hay `DormHandler`) | el proto no tiene `SC_Dorm`; `PacketHandlerBases.g.cs` solo tiene 4 métodos (DormInfo/SetLove...) |
| Store | `Griffin.GameServer/Handlers/StoreHandler.cs` / `RubyShopHandler.cs` | comparte tablas con la entrega del pago |
| Love / Lounge | handlers equivalentes | prioridad P1 |

### A3. Criterio para completar campos

1. Clave que el cliente lee con `get_Item` → **debe existir** (si no, excepción/fallo silencioso);
2. Clave con `TryGet` o valor por defecto → puede faltar;
3. Anota en el commit el síntoma de cada campo ausente (ej.: sin `side` → no aparece tu facción al empezar).

## B. Integrar el pago real (en orden)

### B1. Lado SDK (`Griffin.SDKServer`)

Añadir `Controllers/PaymentController.cs`:

```csharp
[ApiController, Route("/")]
public class PaymentController : ControllerBase
{
    // Crear pedido: devolver limit / param / order_id a la vez
    [HttpPost("alipay/create_order_qr")]
    [HttpPost("weixin/create_order_qr")]
    public IResult CreateOrderQr([FromBody] JsonElement body) {
        var orderId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        // 1) registrar pendiente (product_id / amount / subject / request_id / orderId)
        // 2) devolver la estructura exacta
        return Results.Json(new {
            code = 0, msg = "ok",
            data = new { limit = 0,
                         param = $"https://gf2-zonepay.sunborngame.com/mock/qr?order={orderId}",
                         order_id = orderId }
        });
    }

    // Consulta: data == 1 dispara onOrderPaySuccess
    [HttpPost("order/qr_confirm")]
    public IResult QrConfirm([FromBody] JsonElement body)
        => Results.Json(new { code = 0, msg = "ok", data = 1 });
}
```

Puntos clave:
- `limit` debe ser **no objeto** (0); si es objeto se activa la rama de límite;
- `param` / `order_id` deben ser string;
- no valides la firma de `Authorization` (el cliente firma pero no verifica).

### B2. Lado de entrega (`Griffin.GameServer`)

Añadir `Services/PurchaseGrantWorker.cs` (`BackgroundService`, sondeo cada 1 s):

```
pending_purchase.txt
  → coincide StorePayData / StoreGoodData
  → parsea reward (tipo + id + cantidad)
  → escribe la entidad según tipo: Costume / Item / Weapon / Currency
  → empuja SC_Index + SC_Items (un push combinado)
  → marca el pedido como procesado (idempotencia: claves order_id / request_id)
```

### B3. Tres problemas obligatorios

| Problema | Solución |
|---|---|
| El cliente consulta `qr_confirm` repetidamente | deduplicar por `order_id`, entregar una sola vez |
| Artículo sin mapeo | anotar en `unmatched_products.txt`, no perder el pedido en silencio |
| Error en la entrega | marcar fallo y reintentar; tras 3 intentos, `failed_orders.txt` |

## C. Forma recomendada de enviarlo al upstream

1. **Issue**: pega `02_gap-analysis.es.md` §2/§3 + el CSV de `data/`, explicando "origen y versión de los requisitos";
2. **PR**:
   - `feat(sdk): real payment endpoints (create_order_qr / qr_confirm)`
   - `feat(shop): purchase delivery worker (costume first, then item/weapon/currency)`
   - `docs: field catalog v4.0.5136/t1152911 + how it was extracted`
3. **Adjunta**: `01_extraction-method.es.md` (si otros pueden reproducirlo, es más fácil que lo acepte).

## D. Lista de verificación antes de enviar

- [ ] Tienda → artículo de pago → muestra QR
- [ ] Sin escanear → el cliente muestra "compra exitosa"
- [ ] Inventario/lista de trajes con el artículo
- [ ] Repetir la misma compra → no entrega dos veces
- [ ] Artículo sin mapear → queda registro y no rompe
- [ ] Tras reiniciar el servidor → los pedidos ya procesados no se entregan otra vez
- [ ] El combate empieza con unidades propias (tras completar `side/user_sides/camps`)
- [ ] El dormitorio entra sin errores (tras completar `SC_Dorm`)
