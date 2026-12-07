# 01 · Cómo se obtuvo el catálogo de campos (método reproducible)

> Objetivo: que cualquiera pueda regenerar el catálogo de campos desde **cualquier versión**
> del cliente de GF2 con el mismo procedimiento, sin depender del dump de otra persona.
> Los pasos están verificados sobre CN PC 4.0.5136.

## 0. Herramientas

| Herramienta | Uso |
|---|---|
| Il2CppDumper (v6.7.46 probado) | con metadatos + GameAssembly.dll genera `dump.cs` / `script.json` / `stringliteral.json` |
| capstone (Python o C) | desensamblar una RVA y leer constantes `[rip+disp]` |
| lectura de memoria del proceso (ReadProcessMemory) | extraer el `global-metadata.dat` ya descifrado en tiempo de ejecución |
| editor hexadecimal | corregir el campo de versión de los metadatos |

Herramientas propias del autor (C, Windows, se compilan directamente):
`gf2_memsnap.c`, `gf2_il2dump.c`, `gf2_memfind.c`, `gf2_readhook.c`, `gf2_luahook.c`.

## 1. Por qué no sirve el `global-metadata.dat` del disco

- El archivo `GF2_Exilium_Data/il2cpp_data/Metadata/global-metadata.dat` está **cifrado**;
  Il2CppDumper responde `invalid metadata`.
- En tiempo de ejecución el juego deja una copia descifrada en memoria: en la prueba,
  región `VA=0x2A60DCF9000`, tamaño **17.924.096 bytes**, magia `0xFAB11BAF` en `+64` dentro de la región.
- Esa VA cambia en cada arranque: hay que **buscar por la magia**, no fijar la dirección.

## 2. Extraer los metadatos descifrados

```
1) arrancar el cliente hasta la pantalla de login/lobby (metadatos ya descifrados)
2) localizar el proceso GF2_Exilium.exe
3) recorrer regiones legibles con VirtualQueryEx y buscar 0xFAB11BAF (a +64 del inicio de bloque)
4) al encontrarla, leer el bloque completo usando el campo de longitud de la cabecera
   (en la prueba: 17.924.096 bytes) y guardarlo como global-metadata.dec.dat
```

## 3. Corregir el campo de versión de los metadatos (★ imprescindible con Unity modificado)

> Esto es lo que más bloquea a la gente: **nuestro cliente es una compilación con Unity modificado**;
> su cabecera de metadatos il2cpp no coincide con la oficial y Il2CppDumper falla con los parámetros por defecto.

- El campo de versión de la cabecera descifrada está alterado (valor original `0x01117CE8`).
- Hay que escribir **24** en ese campo (la versión que acepta Il2CppDumper; en la prueba resolvió como v24.4),
  dejando el resto intacto.
- Sin ese cambio, Il2CppDumper da `invalid metadata` o genera resultados corruptos.
- Si 24 no funciona, **prueba números de versión dentro de un rango razonable** hasta que `dump.cs` salga bien.
- El "Unity modificado" también implica que el runtime de Unity no es el oficial: las conclusiones
  de campos deben etiquetarse como obtenidas sobre **"cliente con Unity modificado"**, porque el cliente
  oficial puede diferir ligeramente.

## 4. Ejecutar Il2CppDumper

```
Il2CppDumper.exe GameAssembly.dll global-metadata.dec.dat out/
```

Salidas:
- `out/dump.cs` — todas las clases/métodos/campos (38,7 MB en la prueba)
- `out/script.json` — RVA → nombre de método
- `out/stringliteral.json` — literales de cadena + dirección (1,6 MB)

## 5. Desensamblar para saber qué campos exige el cliente

El cliente lee JSON con `get_Item` (si falta una clave, excepción), así que basta con ver
**qué claves lee** para saber qué debe devolver el servidor.

```
1) buscar el método en dump.cs (p. ej. CreateOrderByQR, RequestQROrderState)
2) sacar su RVA de script.json
3) desensamblar esa función con capstone (ImageBase 0x180000000)
4) convertir las instrucciones [rip+disp] a dirección absoluta
5) buscar esa dirección en stringliteral.json → nombre de campo / constante de comparación
```

Dos conclusiones verificadas para el pago:

```
CreateOrderByQR:
  inner = data["data"];
  limit    = inner["limit"];      // debe existir; si es objeto → callback de límite (fallo)
  param    = inner["param"];      // string = contenido del QR
  order_id = inner["order_id"];   // string = número de pedido
  → solo si los tres existen y param/order_id son string, se llama onCreateQROrderSucc

RequestQROrderState (order/qr_confirm):
  d = data["data"];
  if ((int)d == 1) onOrderPaySuccess.Invoke();
```

## 6. Extraer el listado de campos (el CSV de este directorio)

- Cruza las definiciones de mensaje de `dump.cs` con los números/tipos de `GF2_deobfuscated.proto`.
- Los 288 mensajes faltantes de este catálogo se obtuvieron así: id, nombre, campos de petición,
  campos de respuesta.
- Regeneración: `python tools/build_catalog.py` (cambia la ruta al informe crudo por tu salida de dump).

## 7. Norma de etiquetado de versiones

Cada conclusión de campos debe poder responder:

1. versión del cliente (ej. CN PC 4.0.5136)
2. versión de tablas STC (ej. 1152911)
3. evidencia (método de dump.cs + RVA / línea del proto / instrucción desensamblada)

Todo el catálogo sigue esta norma; al integrarlo en GRIFFIN conviene mantenerla,
porque mezclar campos de dos versiones distintas lleva a errores.
