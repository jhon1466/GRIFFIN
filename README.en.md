<div align="center">

<img src="assets/logo.png" alt="Griffin" width="160" />

# Griffin

**Girls' Frontline 2: Exilium private server with GM Tools, language patch and Android support**

[![Release](https://img.shields.io/github/v/release/jhon1466/GRIFFIN?style=for-the-badge&color=b91c1c&label=release)](https://github.com/jhon1466/GRIFFIN/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/jhon1466/GRIFFIN/total?style=for-the-badge&color=52525b)](https://github.com/jhon1466/GRIFFIN/releases)
[![Last commit](https://img.shields.io/github/last-commit/jhon1466/GRIFFIN?style=for-the-badge&color=a3a3a3)](https://github.com/jhon1466/GRIFFIN/commits)

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C#-server-239120?style=for-the-badge)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-12+-4169E1?style=for-the-badge&logo=postgresql&logoColor=white)
![Rust](https://img.shields.io/badge/Rust-patcher-B7410E?style=for-the-badge&logo=rust&logoColor=white)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=for-the-badge)
![Android](https://img.shields.io/badge/Android-client-3DDC84?style=for-the-badge&logo=android&logoColor=white)

<a href="https://github.com/jhon1466/GRIFFIN/releases/latest"><img src="https://img.shields.io/badge/Download%20Griffin%20GM%20Tools-b91c1c?style=for-the-badge&logo=github&logoColor=white" alt="Download Griffin GM Tools" /></a>
<a href="https://discord.gg/sfPVdxpv98"><img src="https://img.shields.io/badge/Join%20Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Discord" /></a>
<a href="https://ko-fi.com/jhon1466"><img src="https://img.shields.io/badge/Support%20me%20on%20Ko--fi-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white" alt="Support me on Ko-fi" /></a>

[Español](README.md) · **English** · [中文](README.zh.md) · [日本語](README.ja.md)

</div>

> **Griffin is free and non-commercial.** If someone sold it to you (Xianyu, Taobao or any other shop), you were scammed: ask for a refund and report the seller. The only official download is this repository.

> **Café** · `fix/cafe` saves recipes and guest conversations per account and applies drink bonuses to victories and sweeps.
>
> The contributor reports that **GPT 6.3 (Astra)** generated the code, automated tests and documentation for this café patch through OpenAI Codex.
>
> [Guía de la cafetería](docs/cafe.md) · [Café guide](docs/cafe.en.md) · [咖啡厅说明](docs/cafe.zh.md)


---

## 💬 Community

<div align="center">

<a href="https://discord.gg/sfPVdxpv98"><img src="https://img.shields.io/badge/Discord-Join%20Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white&labelColor=404EED" alt="Discord" height="40" /></a>

Questions, bugs or ideas? Join the **Discord server**: news are announced there, bugs get reported and you can get help with the setup.

</div>

---

Private server for **Girls' Frontline 2: Exilium** (CN PC client **4.0.5136** and Android **4.0.5137**, tables `1195672`), written in C# (.NET 8) with PostgreSQL.
Inspired by [NTRSimulator](https://github.com/raphaeIl/NTRSimulator) (see [Credits](#credits)).

---

## Related projects

| Project | What it is for |
|---|---|
| [**GRIFFIN-ES-EN**](https://github.com/jhon1466/GRIFFIN-ES-EN) | Language patch: puts the game in **Spanish** or **English**, on Android (Shizuku app) and PC. |
| [`griffin tools/`](griffin%20tools) | **Griffin GM Tools**: desktop app that installs, runs and administers the server (grant dolls, weapons, items, manage accounts, open events…). Since 2026-12-18 it lives in this repository and ships in its releases; the [GRIFFIN-TOOLS](griffin%20tools) repo is kept as an archive and no longer updated. |

> Non-profit project made for educational and preservation purposes. It is not affiliated with SunBorn or any publisher of the game and **includes no game files**: you need your own installed client.

---

## Recommended way: Griffin GM Tools

**You no longer need to build the server.** [Griffin GM Tools](https://github.com/jhon1466/GRIFFIN/releases/latest) downloads the latest release of this repository (prebuilt server + patch), installs PostgreSQL, starts the server, keeps it up to date and copies the patch into the game folder. You only have to:

1. Download and open `Griffin-GM-Tools.exe`.
2. In **Local server**, press **Install everything** and then **Start server**.
3. Choose the game folder, press **Install patch** and then **Play**.

While the game is open, the launcher also applies a patch to the client code that fixes the menus of old events; when the game closes it puts the official file back.

The following sections are only needed if you want to build the server yourself.

---

## Requirements (manual build)

| Requirement | Details |
|---|---|
| System | Windows 10/11 (the patch and the launcher are Windows x64 only) |
| [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) | to build and run the server |
| [PostgreSQL](https://www.postgresql.org/download/) 12 or newer | on `localhost:5432`, user `postgres`, password `password` (changed in `Griffin/appsettings.json`, key `ConnectionStrings:Postgres`). The `griffin` database is created automatically |
| CN GF2 Exilium client **4.0.5136** | installed in `C:\Program Files\GF2Exilium\GF2 Game` |
| Griffin Patcher | `griffin_patcher.dll` + `griffin_launcher.exe`, from [Releases](../../releases) (optional: [Rust](https://rustup.rs) to build it yourself, code in `GriffinPatcher/`) |

The client tables (`Resources/Tables`) are prepared automatically the first time the server starts: they are copied from your client cache if it is the same version (or from the path in `GRIFFIN_CLIENT_TABLES_DIR`), otherwise they are downloaded.

---

## How to start

1. **Clone** the repository:
   ```powershell
   git clone https://github.com/jhon1466/GRIFFIN.git
   cd GRIFFIN
   ```
2. **Install the patch** (once): download `griffin-patcher-win-x64.zip` from [Releases](../../releases) and copy `griffin_patcher.dll` and `griffin_launcher.exe` into the game folder (`GF2Exilium\GF2 Game\`).
3. **Start the server**:
   ```powershell
   .\scripts\start-server.ps1
   ```
   It builds in Release, checks that PostgreSQL answers and that ports 80, 443 and 7001 are free, and starts the server. Leave it open; stop it with `Ctrl+C`.
4. **Start the game** with `griffin_launcher.exe` (**as administrator**) from the game folder. The patch redirects the HTTP of `*.sunborngame.com` to `https://127.0.0.1` and accepts the local certificate, so no mitmproxy is needed.
5. Create your account / log in and, in the lobby, open the chat with the built-in contact and type:
   - `/inventory provision`: currencies, gifts, ingredients, keys and items from the tables.
   - `/inventory addall`: every character, weapon, module, skin, outfit and background.
   - `/help`: list of commands.

Optional environment variables (`GRIFFIN_*`): `GRIFFIN_CLIENT_TABLES_DIR`, `GRIFFIN_STAMINA=full` (always full stamina, testing only), `GRIFFIN_FREE_STAGES=1` (free stages, testing only).

---

## Android

The server also supports the CN **Android 4.0.5137** client, at the same time as the PC one: it detects which client is talking and answers each with its own version.

| | PC | Android |
|---|---|---|
| Client | 4.0.5136 | 4.0.5137 |
| Resources (`ResVersion`) | 4.0.5136.14945.29000 | 4.0.5137.14945.29001 |
| Binary version | 4.0.5136.3257 | 4.0.5137.3257 |
| Tables | 1195672 | 1195672 |

### Play on your phone

**At home**, connect to your home Wi-Fi or the PC's hotspot. Copy **Local network** from **Player addresses** in GM Tools.

**Away from home**, you can play over mobile data or another Wi-Fi network. [Set up Tailscale](https://tailscale.com/docs/how-to/quickstart) on the server PC and phone, join the same tailnet and allow the phone to reach the PC. Use the PC's **Tailscale VPN** address. After setup, keep the PC awake, the server running and Tailscale connected on both devices.

1. Start the local server in GM Tools. Both addresses are detected automatically. You can copy, edit or reset each one independently. **Save addresses** applies to new connections. Both routes can be used at once. If you start the server manually, set `GameServer:Host` to a reachable LAN or Tailscale IPv4 address on the PC.
2. In the game's **Settings**, enter `http://<PC IP>` using the address you selected. This repository includes no APK. You can patch your own in **Patch APK** in [Griffin GM Tools](griffin%20tools) with LSPatch and AnimeGamesProxy.
3. Make sure the phone can reach TCP ports 80 and 7001 on the PC over the selected network. This setup needs no public port forwarding on your router.
4. The first launch downloads about **44 GB** from the official CDN. Check free space and your mobile data allowance first.

If a new APK version comes out, the Android values are changed without rebuilding with `GRIFFIN_ANDROID_CLIENT_VERSION`, `GRIFFIN_ANDROID_AB_RESOURCE_VERSION`, `GRIFFIN_ANDROID_BINARY_VERSION` and `GRIFFIN_ANDROID_GAME_CLIENT_VERSION`.

---

## Status and roadmap

The server answers about 430 of the client's ~1020 request messages with its own behaviour; the rest return empty replies or native client errors so screens do not break.

### Works
- [x] Login, local SDK (HTTPS 443), server list and game connection (TCP 7001)
- [x] Inventory: characters, weapons, weapon modules, skins, outfits, pieces, backgrounds, items and currencies
- [x] Admin commands from the chat (`/inventory`, `/help`, `/timewarp`)
- [x] Gacha (character, weapon and skin banners) with saved pity
- [x] Full campaign: every stage in the tables (over 5000) can be started, played and resolved, with rewards, stars and unlocking of chapters and of past event stories through achievements
- [x] Stamina that regenerates over time and can be bought
- [x] Characters: level, class, grade, talent tree (including the key node), Mind Spiral, public talent keys and remoulding core (at level 55)
- [x] Weapons: level, lock, breakthrough and dismantling
- [x] Dorm and 3D lobby: outfits, clothing pieces, poses unlocked by level, kitchen, garden, gifts
- [x] Character affection: gifts with preference bonus, level events (request and joint battle) and rewards
- [x] Mail, daily missions, achievements, battle pass, shop and profile
- [x] Control room and expeditions
- [x] Friends and chat with a built-in contact
- [x] Own patch (Griffin Patcher) that redirects the SDK without a proxy
- [x] Server-validated combat (the client simulates the battle and the server accepts the result)
- [x] Own admin panel: [Griffin GM Tools](griffin%20tools) (besides the chat commands)
- [x] Affection: oath (level 8) and joint battle of levels 5–7
- [x] Remoulding core: its plugins (chip inventory) and its real cost

### Partial / not verified on the real client
- [ ] Practice and simulation modes (many requests only return an empty reply)
- [ ] Seasonal events and activities (most only answer with sample data)

### Does not work yet
- [ ] PvP and multiplayer combat (they need a battle server)
- [ ] Band / Guild
- [ ] Dark zone and other online exploration modes
- [ ] Support for the global server and other client versions (PC 4.0.5136 and Android 4.0.5137 already work)

---

## Structure

| Folder | Contents |
|---|---|
| `Griffin/` | executable project (host, `appsettings.json`) |
| `Griffin.GameServer/` | game handlers, services and commands |
| `Griffin.SDKServer/` | HTTPS SDK server |
| `Griffin.Common/` | TCP networking, encryption, packet dispatch |
| `Griffin.Common.Proto/` | `.proto` definitions of the protocol and tables |
| `Griffin.Common.Table/` | client table reader |
| `Griffin.Database/` | Entity Framework Core + PostgreSQL |
| `Griffin.Command/` | command engine |
| `Griffin.ProtocolSmoke/` | protocol test client |
| `GriffinPatcher/` | patch code (Rust); the binaries are in Releases |
| `scripts/` | `start-server.ps1` |
| `tools/` | code generators (see below) |

---

## Code generators

Part of the server code is generated from the `.proto` files and the client tables. **The generated code is already in the repository, so nothing here has to be run to use the server.** It is only needed (with [Python 3](https://www.python.org/downloads/)) if you change the `.proto` files or update the tables to another client version:

| Script | Generates | When to run it |
|---|---|---|
| `python tools/gen-handlers.py` | `Griffin.Common.Proto/Handlers/PacketHandlerBases.g.cs` (handler base classes of every request) | when `Griffin.Common.Proto/protos/GF2_deobfuscated.proto` changes |
| `python tools/gen-achievements.py` | `Griffin.GameServer/Services/AchievementConditions.g.cs` (achievement conditions that unlock chapters, poses and talent trees) | when the client table version changes |
| `python tools/gen-cores.py` | `Griffin.GameServer/Services/RemouldingCores.g.cs` (remoulding core of each character) | when the client table version changes |

The last two read the tables from `Griffin/bin/Release/net8.0/Resources/Tables` (another folder can be given as an argument). `tools/tabledeep.py` is the table reader they use; it can also inspect a table by hand.

---

## Common problems

- **Does not build / missing packages**: run `dotnet restore Griffin.sln` and build again.
- **"abnormal client data" when entering**: PostgreSQL does not answer or the account data does not load; check that the service is running and the connection string is correct.
- **Android: "当前客户端版本已过时" (outdated client) or "解析错误提示" (parse error)**: the APK is not 4.0.5137, or the server does not recognize it as Android; set the `GRIFFIN_ANDROID_*` variables to your APK version.
- **Android: "下载时发生未知错误" (download error)**: the phone has no internet access to download the resources from the official CDN.
- **The game does not connect**: open `griffin_launcher.exe` as administrator with the server already running and check that nothing else uses ports 80, 443 and 7001.

---

## Credits

- **[NTRSimulator](https://github.com/raphaeIl/NTRSimulator)** (raphaeIl): Griffin is inspired by this project and builds on part of its base.

---

## License

[PolyForm Noncommercial 1.0.0](LICENSE): free to use, copy and modify for non-commercial purposes; **selling it, or access to it, is not permitted**. Versions published before 2026-12-08 were released under the MIT License.
