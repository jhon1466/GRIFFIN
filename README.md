<div align="center">

<img src="assets/logo.png" alt="Griffin" width="160" />

# Griffin

**Servidor privado de Girls' Frontline 2: Exilium con GM Tools, parche de idioma y soporte para Android**

[![Release](https://img.shields.io/github/v/release/jhon1466/GRIFFIN?style=for-the-badge&color=b91c1c&label=release)](https://github.com/jhon1466/GRIFFIN/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/jhon1466/GRIFFIN/total?style=for-the-badge&color=52525b)](https://github.com/jhon1466/GRIFFIN/releases)
[![Last commit](https://img.shields.io/github/last-commit/jhon1466/GRIFFIN?style=for-the-badge&color=a3a3a3)](https://github.com/jhon1466/GRIFFIN/commits)

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C#-server-239120?style=for-the-badge)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-12+-4169E1?style=for-the-badge&logo=postgresql&logoColor=white)
![Rust](https://img.shields.io/badge/Rust-patcher-B7410E?style=for-the-badge&logo=rust&logoColor=white)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=for-the-badge)
![Android](https://img.shields.io/badge/Android-client-3DDC84?style=for-the-badge&logo=android&logoColor=white)

<a href="https://github.com/jhon1466/GRIFFIN/releases/latest"><img src="https://img.shields.io/badge/Descargar%20Griffin%20GM%20Tools-b91c1c?style=for-the-badge&logo=github&logoColor=white" alt="Descargar Griffin GM Tools" /></a>
<a href="https://discord.gg/sfPVdxpv98"><img src="https://img.shields.io/badge/%C3%9Anete%20a%20Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Discord" /></a>
<a href="https://ko-fi.com/jhon1466"><img src="https://img.shields.io/badge/Ap%C3%B3yame%20en%20Ko--fi-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white" alt="Apóyame en Ko-fi" /></a>

**Español** · [English](README.en.md) · [中文](README.zh.md) · [日本語](README.ja.md)

</div>

> **Griffin es gratuito y no comercial.** Si alguien te lo vendió (Xianyu, Taobao u otra tienda), te estafaron: pide el reembolso y denuncia al vendedor. La única descarga oficial es este repositorio.

> **Cafetería** · `fix/cafe` guarda las recetas y los temas de conversación por cuenta y aplica las bonificaciones de las bebidas en las victorias y los barridos.
>
> Según el autor de la contribución, **GPT 6.3 (Astra)** generó el código, las pruebas automatizadas y la documentación de este cambio en la cafetería mediante OpenAI Codex.
>
> [Guía de la cafetería](docs/cafe.md) · [Café guide](docs/cafe.en.md) · [咖啡厅说明](docs/cafe.zh.md)


---

## 💬 Comunidad

<div align="center">

<a href="https://discord.gg/sfPVdxpv98"><img src="https://img.shields.io/badge/Discord-%C3%9Anete%20a%20Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white&labelColor=404EED" alt="Discord" height="40" /></a>

¿Dudas, errores o ideas? Únete al **servidor de Discord**: ahí se anuncian las novedades, se reportan fallos y se ayuda con la instalación.

</div>

---

Servidor privado de **Girls' Frontline 2: Exilium** (cliente CN de PC **4.0.5136** y de Android **4.0.5137**, tablas `1195672`), escrito en C# (.NET 8) con PostgreSQL.
Inspirado en [NTRSimulator](https://github.com/raphaeIl/NTRSimulator) (ver [Créditos](#créditos)).

---

## Proyectos relacionados

| Proyecto | Para qué sirve |
|---|---|
| [**GRIFFIN-ES-EN**](https://github.com/jhon1466/GRIFFIN-ES-EN) | Parche de idioma: pone el juego en **español** o **inglés**, en Android (app con Shizuku) y PC. |
| [`griffin tools/`](griffin%20tools) | **Griffin GM Tools**: app de escritorio para administrar el servidor (dar dolls, armas, objetos, gestionar cuentas…). Desde el 18/12/2026 vive en este repositorio y se publica en sus releases; el repo [GRIFFIN-TOOLS](griffin%20tools) queda como archivo y ya no se actualiza. |

> Proyecto sin ánimo de lucro, hecho con fines educativos y de preservación. No está afiliado a SunBorn ni a ningún editor del juego y **no incluye archivos del juego**: necesitas tu propio cliente instalado.

---

## Forma recomendada: Griffin GM Tools

**Ya no hace falta compilar el servidor.** [Griffin GM Tools](https://github.com/jhon1466/GRIFFIN/releases/latest) descarga la última release de este repositorio (servidor ya compilado + parche), instala PostgreSQL, arranca el servidor, lo mantiene actualizado y copia el parche a la carpeta del juego. Solo hay que:

1. Descargar y abrir `Griffin-GM-Tools.exe`.
2. En **Servidor local**, pulsar **Instalar todo** y luego **Iniciar servidor**.
3. Elegir la carpeta del juego, pulsar **Instalar parche** y después **Jugar**.

El launcher aplica además, solo mientras el juego está abierto, un parche del código del cliente que arregla los menús de los eventos antiguos, y al cerrar el juego deja el archivo oficial como estaba.

Las secciones siguientes solo hacen falta si quieres compilar el servidor tú mismo.

---

## Requisitos (compilar a mano)

| Requisito | Detalle |
|---|---|
| Sistema | Windows 10/11 (el parche y el lanzador son solo para Windows x64) |
| [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) | para compilar y ejecutar el servidor |
| [PostgreSQL](https://www.postgresql.org/download/) 12 o superior | en `localhost:5432`, usuario `postgres`, contraseña `password` (se cambia en `Griffin/appsettings.json`, clave `ConnectionStrings:Postgres`). La base `griffin` se crea sola |
| Cliente CN de GF2 Exilium **4.0.5136** | instalado en `C:\Program Files\GF2Exilium\GF2 Game` |
| Griffin Patcher | `griffin_patcher.dll` + `griffin_launcher.exe`, descargables en [Releases](../../releases) (opcional: [Rust](https://rustup.rs) si quieres compilarlo tú, código en `GriffinPatcher/`) |

Las tablas del cliente (`Resources/Tables`) se preparan solas la primera vez que arranca el servidor: las copia de la caché de tu cliente si es la misma versión (o de la ruta que pongas en la variable `GRIFFIN_CLIENT_TABLES_DIR`) y, si no, las descarga.

---

## Cómo iniciar

1. **Clona** el repositorio:
   ```powershell
   git clone https://github.com/jhon1466/GRIFFIN.git
   cd GRIFFIN
   ```
2. **Instala el parche** (una sola vez): descarga `griffin-patcher-win-x64.zip` de [Releases](../../releases) y copia `griffin_patcher.dll` y `griffin_launcher.exe` a la carpeta del juego (`GF2Exilium\GF2 Game\`).
3. **Inicia el servidor**:
   ```powershell
   .\scripts\start-server.ps1
   ```
   Compila en Release, comprueba que PostgreSQL responde y que los puertos 80, 443 y 7001 están libres, y arranca el servidor. Déjalo abierto; se detiene con `Ctrl+C`.
4. **Inicia el juego** con `griffin_launcher.exe` (**como administrador**) desde la carpeta del juego. El parche redirige el HTTP de `*.sunborngame.com` a `https://127.0.0.1` y acepta el certificado local, así que no hace falta mitmproxy.
5. Crea tu cuenta/entra y, ya en el lobby, abre el chat con el contacto integrado y escribe:
   - `/inventory provision`: monedas, regalos, ingredientes, llaves y objetos de las tablas.
   - `/inventory addall`: todos los personajes, armas, módulos, aspectos, trajes y fondos.
   - `/help`: lista de comandos.

Variables de entorno opcionales (`GRIFFIN_*`): `GRIFFIN_CLIENT_TABLES_DIR`, `GRIFFIN_STAMINA=full` (energía siempre llena, solo para pruebas), `GRIFFIN_FREE_STAGES=1` (misiones sin coste, solo para pruebas).

---

## Android

El servidor también admite el cliente CN de **Android 4.0.5137**, y a la vez que el de PC: detecta qué cliente le habla y responde a cada uno con su versión.

| | PC | Android |
|---|---|---|
| Cliente | 4.0.5136 | 4.0.5137 |
| Recursos (`ResVersion`) | 4.0.5136.14945.29000 | 4.0.5137.14945.29001 |
| Versión binaria | 4.0.5136.3257 | 4.0.5137.3257 |
| Tablas | 1195672 | 1195672 |

### Jugar desde el móvil

**En casa**, conecta el móvil a la wifi de casa o al punto de acceso del PC. Copia la dirección de **Red local** en **Direcciones de acceso** de GM Tools.

**Fuera de casa**, puedes jugar con datos móviles o desde otra red wifi. La primera vez, [configura Tailscale](https://tailscale.com/docs/how-to/quickstart) en el PC del servidor y en el móvil. Conéctalos a la misma red de Tailscale y permite que el móvil acceda al PC. Usa la dirección **Tailscale VPN** del PC. Después basta con mantener el PC encendido y sin suspender, el servidor en marcha y Tailscale conectado en ambos dispositivos.

1. Inicia el servidor local en GM Tools. Las dos direcciones se detectan automáticamente. Puedes copiar, editar o restablecer cada una por separado. **Guardar direcciones** aplica los cambios a las conexiones nuevas. Ambas rutas pueden usarse a la vez. Si inicias el servidor manualmente, asigna a `GameServer:Host` una dirección IPv4 accesible del PC en la red local o en Tailscale.
2. En «Settings» del juego, introduce `http://<IP del PC>` con la dirección elegida. El repositorio no incluye ningún APK. Puedes parchear el tuyo en «Parchear APK» de [Griffin GM Tools](griffin%20tools) con LSPatch y AnimeGamesProxy.
3. Comprueba que el móvil pueda acceder a los puertos TCP 80 y 7001 del PC por la red elegida. No hace falta redirigir puertos públicos en el router.
4. La primera vez el juego descarga unos **44 GB** del CDN oficial. Comprueba el espacio libre y los datos disponibles en tu tarifa móvil.

Si sale una versión nueva del APK, los valores de Android se cambian sin recompilar con `GRIFFIN_ANDROID_CLIENT_VERSION`, `GRIFFIN_ANDROID_AB_RESOURCE_VERSION`, `GRIFFIN_ANDROID_BINARY_VERSION` y `GRIFFIN_ANDROID_GAME_CLIENT_VERSION`.

---

## Estado y hoja de ruta

El servidor responde a unos 430 de los ~1020 mensajes de petición del cliente con comportamiento propio; el resto devuelve respuestas vacías o errores nativos del cliente para que las pantallas no se rompan.

### Funciona
- [x] Inicio de sesión, SDK local (HTTPS 443), lista de servidores y conexión de juego (TCP 7001)
- [x] Inventario: personajes, armas, módulos de arma, aspectos, trajes, piezas, fondos, objetos y monedas
- [x] Comandos de administración desde el chat (`/inventory`, `/help`, `/timewarp`)
- [x] Gacha (banners de personajes, armas y aspectos) con pity guardado
- [x] Campaña completa: todas las fases de las tablas (más de 5000) se pueden iniciar, jugar y resolver, con recompensas, estrellas y desbloqueo de capítulos y de historias de eventos anteriores por logros
- [x] Energía que se recupera con el tiempo y se compra
- [x] Personajes: nivel, clase, grado, árbol de talentos (incluido el nodo clave), Espiral Mental, llaves de talento públicas y núcleo de remodelación (a nivel 55)
- [x] Armas: nivel, bloqueo, ruptura y desmontaje
- [x] Dormitorio y lobby 3D: trajes, piezas de ropa, poses desbloqueadas por nivel, cocina, jardín, regalos
- [x] Afecto de personajes: regalos con bonificación por preferencia, eventos por nivel (petición y batalla conjunta) y recompensas
- [x] Correo, misiones diarias, logros, pase de batalla, tienda y perfil
- [x] Sala de control y expediciones
- [x] Amigos y chat con un contacto integrado
- [x] Parche propio (Griffin Patcher) que redirige el SDK sin proxy
- [x] Combate validado por el servidor (el cliente simula la batalla y el servidor acepta el resultado)
- [x] Panel de administración propio: [Griffin GM Tools](griffin%20tools) (además de los comandos del chat)
- [x] Afecto: juramento (nivel 8) y batalla conjunta de los niveles 5–7
- [x] Núcleo de remodelación: sus plugins (inventario de chips) y su coste real

### Parcial / sin verificar en el cliente real
- [ ] Modos de práctica y simulación (muchas peticiones solo devuelven una respuesta vacía)
- [ ] Eventos de temporada y actividades (la mayoría solo responde con datos de ejemplo)

### Todavía no funciona
- [ ] PvP y combate multijugador (requieren un servidor de batalla)
- [ ] Banda / Gremio
- [ ] Zona oscura y otros modos de exploración en línea
- [ ] Soporte para el servidor global y otras versiones del cliente (ya funcionan PC 4.0.5136 y Android 4.0.5137)

---

## Estructura

| Carpeta | Contenido |
|---|---|
| `Griffin/` | proyecto ejecutable (host, `appsettings.json`) |
| `Griffin.GameServer/` | handlers del juego, servicios y comandos |
| `Griffin.SDKServer/` | servidor HTTPS del SDK |
| `Griffin.Common/` | red TCP, cifrado, despacho de paquetes |
| `Griffin.Common.Proto/` | definiciones `.proto` del protocolo y de las tablas |
| `Griffin.Common.Table/` | lector de las tablas del cliente |
| `Griffin.Database/` | Entity Framework Core + PostgreSQL |
| `Griffin.Command/` | motor de comandos |
| `Griffin.ProtocolSmoke/` | cliente de pruebas del protocolo |
| `GriffinPatcher/` | código (Rust) del parche; los binarios van en Releases |
| `scripts/` | `start-server.ps1` |
| `tools/` | generadores de código (ver más abajo) |

---

## Generadores de código

Parte del código del servidor se genera a partir de los `.proto` y de las tablas del cliente. **El código generado ya está en el repositorio, así que para usar el servidor no hace falta ejecutar nada de esto.** Solo se necesita (con [Python 3](https://www.python.org/downloads/)) si cambias los `.proto` o actualizas las tablas a otra versión del cliente:

| Script | Genera | Cuándo ejecutarlo |
|---|---|---|
| `python tools/gen-handlers.py` | `Griffin.Common.Proto/Handlers/PacketHandlerBases.g.cs` (las clases base de los handlers de cada petición) | al cambiar `Griffin.Common.Proto/protos/GF2_deobfuscated.proto` |
| `python tools/gen-achievements.py` | `Griffin.GameServer/Services/AchievementConditions.g.cs` (condiciones de los logros que desbloquean capítulos, poses y árboles de talento) | al cambiar de versión de las tablas del cliente |
| `python tools/gen-cores.py` | `Griffin.GameServer/Services/RemouldingCores.g.cs` (núcleo de remodelación de cada personaje) | al cambiar de versión de las tablas del cliente |

Los dos últimos leen las tablas de `Griffin/bin/Release/net8.0/Resources/Tables` (se pueden indicar otra carpeta como argumento). `tools/tabledeep.py` es el lector de tablas que usan; también sirve para inspeccionar una tabla a mano.

---

## Problemas frecuentes

- **No compila / faltan paquetes**: ejecuta `dotnet restore Griffin.sln` y vuelve a compilar.
- **«datos del cliente anormales» al entrar**: PostgreSQL no responde o los datos de la cuenta no cargan; comprueba que el servicio está activo y que la cadena de conexión es correcta.
- **Android: «当前客户端版本已过时» (cliente desactualizado) o «解析错误提示» (error de análisis)**: el APK no es el 4.0.5137, o el servidor no lo reconoce como Android; ajusta las variables `GRIFFIN_ANDROID_*` a la versión de tu APK.
- **Android: «下载时发生未知错误» (error al descargar)**: el teléfono no tiene salida a internet para bajar los recursos del CDN oficial.
- **El juego no conecta**: abre `griffin_launcher.exe` como administrador con el servidor ya encendido y comprueba que nada más usa los puertos 80, 443 y 7001.

---

## Créditos

- **[NTRSimulator](https://github.com/raphaeIl/NTRSimulator)** (raphaeIl): Griffin está inspirado en este proyecto y parte de su base.

---

## Licencia

[PolyForm Noncommercial 1.0.0](LICENSE): uso, copia y modificación libres para fines no comerciales; **no se permite venderlo** ni vender el acceso. Las versiones publicadas antes del 2026-12-08 se distribuyeron con licencia MIT.