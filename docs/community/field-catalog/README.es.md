# Catálogo de campos + pago real (material para GRIFFIN)

> Hola 👋 Soy un jugador/desarrollador chino y me gusta este proyecto.
> He hecho este material **para ayudar a mejorar GRIFFIN**, no para criticar.
> Está todo verificado sobre el cliente y el servidor; si algo no encaja en tu
> implementación, dímelo y lo ajusto.

Este PR añade **solo documentación** (no toca código):

1. **Catálogo de campos a nivel de cliente**: qué campos exige realmente el cliente,
   con la versión anotada.
2. **Pago real**: GRIFFIN 1.0.30 **no tiene ningún endpoint de pago** en el SDKServer
   (`order` / `create_order_qr` / `qr_confirm` / `recharge` / `purchase` / `goods` = 0),
   así que los artículos de pago no se pueden comprar. Aquí está la implementación
   mínima verificada (no es "pago falso": el cliente recibe los campos que exige y
   dispara la compra de verdad).

## Matriz de versiones (importante)

| Elemento | Estos datos | GRIFFIN 1.0.30 |
|---|---|---|
| Cliente | CN PC **4.0.5136** | anuncia 4.0.5136 / 4.0.5137 / 4.0.5171 |
| Tablas STC | **1152911** (bv 1151806) | **1214807** (se descargan al arrancar) |
| Versión ab/recursos | 4.0.5136.**15157.29186** | anuncia 4.0.5136.**15428.29758** |
| Tipo de cliente | **compilación con Unity modificado** | oficial o modificada |
| Metadatos | cifrados en disco; hay que **cambiar el campo de versión a 24 (v24.4)** para poder dumpear | no aplica |

> Los nombres de campos pueden cambiar entre revisiones. Al aplicarlo, cruza
> **número de mensaje + nombre de campo**, no solo el nombre.

## Cómo se obtuvo el catálogo (reproducible)

```
global-metadata.dat del disco está cifrado
→ copia descifrada desde la memoria del proceso (17.924.096 bytes, magia 0xFAB11BAF)
→ cambiar el campo de versión de los metadatos a 24 (v24.4)
→ Il2CppDumper genera dump.cs
→ desensamblar GameAssembly.dll con capstone y resolver [rip+disp] a cadenas
→ se obtienen las claves que el cliente lee de verdad (get_Item: si falta una, excepción)
```

El cliente es una **versión con Unity modificado**: el runtime de Unity no es el oficial,
por eso el campo de versión de los metadatos es no estándar (`0x01117CE8`).
Sin cambiarlo, Il2CppDumper falla con `invalid metadata`. Si 24 no funciona,
prueba números de versión dentro de un rango razonable hasta que `dump.cs` salga bien.

## Pago: lo que exige el cliente (desensamblado)

```
CreateOrderByQR: response.data debe contener limit / param / order_id
  - limit    : valor NO objeto (0); si es objeto se dispara el callback de límite
  - param    : string (contenido del QR)
  - order_id : string
RequestQROrderState (/order/qr_confirm): (int)response.data == 1 → onOrderPaySuccess
```

Respuestas mínimas correctas:

```json
POST /alipay/create_order_qr
{"code":0,"msg":"ok","data":{"limit":0,"param":"https://gf2-zonepay.sunborngame.com/mock/qr?order=<id>","order_id":"<id>"}}

POST /order/qr_confirm
{"code":0,"msg":"ok","data":1}
```

El cliente firma pero **no verifica** `Authorization`, así que no hace falta validar la firma.

## Entrega

Actualmente **solo la rama de trajes (Costume)** está implementada en el worker de entrega;
falta Items / Armas / Moneda / Packs, más idempotencia por `order_id`/`request_id`
(el cliente consulta `qr_confirm` repetidamente). El plan completo está en `03_real-payment.md`.

## Archivos

```
INDEX.md                                  índice rápido: id → nombre → línea del proto → nº de campos
proto_fields_4.0.5136_t1152911.csv        todos los campos de 3.841 mensajes (nº/nombre/tipo/cardinalidad)
field_tables_4.0.5136_t1152911.md         tablas por mensaje agrupadas por familia
proto_diff_1152911_vs_1214807.csv        60 diferencias de campos vs el proto de GRIFFIN
field_catalog_4.0.5136_t1152911.csv        mensajes faltantes (familia, id, nombre, req, resp)
field_catalog_4.0.5136_t1152911.md         lo mismo agrupado en 93 familias
01_extraction-method.md / .es.md           método completo y reproducible (EN/CN + ES)
02_gap-analysis.md / .es.md                comparación campo por campo con GRIFFIN (EN/CN + ES)
03_real-payment.md / .es.md                pago real + plan de cobertura total (EN/CN + ES)
04_integration-checklist.md / .es.md       archivos/clases concretos a tocar (EN/CN + ES)
tools/build_catalog.py                     regenera el catálogo

Todas las guías están además en español con el sufijo `.es.md` (por si el chino o el inglés resultan incómodos).
```

Si prefieres, lo divido en dos PRs (`docs: catálogo` y `docs: pago`) o traduzco
cualquier parte al español. ¡Gracias por mantener el proyecto!
