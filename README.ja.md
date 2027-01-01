<div align="center">

<img src="assets/logo.png" alt="Griffin" width="160" />

# Griffin

**ドールズフロントライン2：エクシリウム プライベートサーバー（GM Tools、言語パッチ、Android 対応）**

[![Release](https://img.shields.io/github/v/release/jhon1466/GRIFFIN?style=for-the-badge&color=b91c1c&label=release)](https://github.com/jhon1466/GRIFFIN/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/jhon1466/GRIFFIN/total?style=for-the-badge&color=52525b)](https://github.com/jhon1466/GRIFFIN/releases)
[![Last commit](https://img.shields.io/github/last-commit/jhon1466/GRIFFIN?style=for-the-badge&color=a3a3a3)](https://github.com/jhon1466/GRIFFIN/commits)

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C#-server-239120?style=for-the-badge)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-12+-4169E1?style=for-the-badge&logo=postgresql&logoColor=white)
![Rust](https://img.shields.io/badge/Rust-patcher-B7410E?style=for-the-badge&logo=rust&logoColor=white)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=for-the-badge)
![Android](https://img.shields.io/badge/Android-client-3DDC84?style=for-the-badge&logo=android&logoColor=white)

<a href="https://github.com/jhon1466/GRIFFIN/releases/latest"><img src="https://img.shields.io/badge/Griffin%20GM%20Tools%20をダウンロード-b91c1c?style=for-the-badge&logo=github&logoColor=white" alt="Griffin GM Tools をダウンロード" /></a>
<a href="https://discord.gg/sfPVdxpv98"><img src="https://img.shields.io/badge/Discord%20%E3%81%AB%E5%8F%82%E5%8A%A0-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Discord" /></a>
<a href="https://ko-fi.com/jhon1466"><img src="https://img.shields.io/badge/Ko--fi%20%E3%81%A7%E6%94%AF%E6%8F%B4-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white" alt="Ko-fi で支援" /></a>

[Español](README.md) · [English](README.en.md) · [中文](README.zh.md) · **日本語**

</div>

> **Griffin は無料・非商用のプロジェクトです。** 閑魚（Xianyu）や淘宝などで購入した場合、それは詐欺です。返金を求め、販売者を通報してください。公式の配布はこのリポジトリのみです。


---

## 💬 コミュニティ

<div align="center">

<a href="https://discord.gg/sfPVdxpv98"><img src="https://img.shields.io/badge/Discord-Discord%20%E3%81%AB%E5%8F%82%E5%8A%A0-5865F2?style=for-the-badge&logo=discord&logoColor=white&labelColor=404EED" alt="Discord" height="40" /></a>

質問・不具合・アイデアがあれば **Discord サーバー** へどうぞ。最新情報の告知、不具合の報告、導入のサポートを行っています。

</div>

---

**ドールズフロントライン2：エクシリウム** のプライベートサーバーです（中国版 PC クライアント **4.0.5136** と Android **4.0.5137**、テーブル `1195672`）。C#（.NET 8）と PostgreSQL で作られています。
[NTRSimulator](https://github.com/raphaeIl/NTRSimulator) を参考にしています（[クレジット](#クレジット)を参照）。

---

## 関連プロジェクト

| プロジェクト | 用途 |
|---|---|
| [**GRIFFIN-ES-EN**](https://github.com/jhon1466/GRIFFIN-ES-EN) | 言語パッチ：ゲームを**スペイン語**または**英語**にします。Android（Shizuku アプリ）と PC に対応。 |
| [`griffin tools/`](griffin%20tools) | **Griffin GM Tools**：サーバーのインストール・起動・管理を行うデスクトップアプリ（人形・武器・アイテムの付与、アカウント管理、イベント開始など）。2026-12-18 からこのリポジトリに統合され、このリポジトリの Release で配布されます。[GRIFFIN-TOOLS](griffin%20tools) リポジトリはアーカイブとして残り、更新されません。 |

> 非営利・教育および保存目的のプロジェクトです。SunBorn やゲームの運営会社とは無関係で、**ゲームのファイルは含まれていません**。ご自身でクライアントをインストールする必要があります。

---

## おすすめの方法：Griffin GM Tools

**サーバーを自分でビルドする必要はなくなりました。** [Griffin GM Tools](https://github.com/jhon1466/GRIFFIN/releases/latest) がこのリポジトリの最新 Release（ビルド済みサーバー＋パッチ）をダウンロードし、PostgreSQL をインストールし、サーバーを起動して自動で最新に保ち、パッチをゲームフォルダにコピーします。手順は次のとおりです：

1. `Griffin-GM-Tools.exe` をダウンロードして開きます。
2. **ローカルサーバー** で **すべてインストール** を押し、続けて **サーバー起動** を押します。
3. ゲームフォルダを選び、**パッチをインストール** を押してから **プレイ** を押します。

ゲームの起動中、ランチャーはクライアントのコードにもパッチを当て、過去イベントのメニューを修正します。ゲームを閉じると公式のファイルに戻します。

以下の内容は、サーバーを自分でビルドしたい場合にのみ必要です。

---

## 必要なもの（手動ビルド）

| 項目 | 詳細 |
|---|---|
| OS | Windows 10/11（パッチとランチャーは Windows x64 専用） |
| [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) | サーバーのビルドと実行に使用 |
| [PostgreSQL](https://www.postgresql.org/download/) 12 以上 | `localhost:5432`、ユーザー `postgres`、パスワード `password`（`Griffin/appsettings.json` の `ConnectionStrings:Postgres` で変更可能）。`griffin` データベースは自動で作成されます |
| 中国版 GF2 エクシリウム クライアント **4.0.5136** | `C:\Program Files\GF2Exilium\GF2 Game` にインストール |
| Griffin Patcher | `griffin_patcher.dll` + `griffin_launcher.exe`。[Releases](../../releases) からダウンロード（任意：[Rust](https://rustup.rs) で自分でビルド可能、コードは `GriffinPatcher/`） |

クライアントのテーブル（`Resources/Tables`）はサーバーの初回起動時に自動で準備されます。同じバージョンならクライアントのキャッシュ（または `GRIFFIN_CLIENT_TABLES_DIR` で指定したパス）からコピーし、そうでなければダウンロードします。

---

## 起動方法

1. リポジトリを**クローン**します：
   ```powershell
   git clone https://github.com/jhon1466/GRIFFIN.git
   cd GRIFFIN
   ```
2. **パッチをインストール**します（初回のみ）：[Releases](../../releases) から `griffin-patcher-win-x64.zip` をダウンロードし、`griffin_patcher.dll` と `griffin_launcher.exe` をゲームフォルダ（`GF2Exilium\GF2 Game\`）にコピーします。
3. **サーバーを起動**します：
   ```powershell
   .\scripts\start-server.ps1
   ```
   Release でビルドし、PostgreSQL の応答とポート 80・443・7001 の空きを確認してからサーバーを起動します。開いたままにしておき、`Ctrl+C` で停止します。
4. ゲームフォルダから `griffin_launcher.exe` を**管理者として**実行して**ゲームを起動**します。パッチが `*.sunborngame.com` の HTTP を `https://127.0.0.1` へ転送し、ローカル証明書を受け入れるため、mitmproxy は不要です。
5. アカウントを作成／ログインし、ロビーで内蔵の連絡先とのチャットを開いて入力します：
   - `/inventory provision`：テーブルにある通貨、ギフト、食材、鍵、アイテム。
   - `/inventory addall`：すべての人形、武器、モジュール、スキン、衣装、背景。
   - `/help`：コマンド一覧。

任意の環境変数（`GRIFFIN_*`）：`GRIFFIN_CLIENT_TABLES_DIR`、`GRIFFIN_STAMINA=full`（スタミナ常に満タン、テスト用）、`GRIFFIN_FREE_STAGES=1`（ステージ無料、テスト用）。

---

## Android

サーバーは中国版 **Android 4.0.5137** クライアントにも、PC 版と同時に対応しています。接続してきたクライアントを判別し、それぞれのバージョンで応答します。

| | PC | Android |
|---|---|---|
| クライアント | 4.0.5136 | 4.0.5137 |
| リソース（`ResVersion`） | 4.0.5136.14945.29000 | 4.0.5137.14945.29001 |
| バイナリバージョン | 4.0.5136.3257 | 4.0.5137.3257 |
| テーブル | 1195672 | 1195672 |

### スマホで自宅のサーバーに接続する

**自宅では**、スマホを自宅の Wi-Fi または PC のホットスポットに接続し、GM Tools の「プレイヤー接続先」から「ローカルネットワーク」のアドレスをコピーします。

**外出先では**、モバイルデータ通信や別の Wi-Fi でも遊べます。初回はサーバー PC とスマホの両方で [Tailscale を設定](https://tailscale.com/docs/how-to/quickstart)し、同じ tailnet に参加してスマホから PC への接続を許可します。PC の「Tailscale VPN」アドレスを使います。設定後は、自宅の PC がスリープしないようにしてサーバーを起動しておき、両端末で Tailscale に接続しておけば利用できます。

1. GM Tools でローカルサーバーを起動します。自動検出された 2 つのアドレスは個別にコピー、変更、自動検出への復帰ができます。「アドレスを保存」を押すと次回の接続から反映されます。両方の経路を同時に使えます。手動で起動する場合は、`GameServer:Host` に PC の到達可能な LAN または Tailscale の IPv4 アドレスを指定します。
2. ゲーム内の「Settings」で、選んだアドレスを使って `http://<PC の IP>` を指定します。このリポジトリには APK は含まれません。お手持ちの APK には [Griffin GM Tools](griffin%20tools) の「APK パッチ」タブで LSPatch と AnimeGamesProxy を適用できます。
3. スマホから選んだネットワーク経由で PC の TCP ポート 80 と 7001 に接続できることを確認します。ルーターでインターネット向けのポート転送を設定する必要はありません。
4. 初回起動時に公式 CDN から約 **44 GB** のリソースをダウンロードするため、空き容量とモバイル通信量にご注意ください。

APK の新バージョンが出た場合は、`GRIFFIN_ANDROID_CLIENT_VERSION`、`GRIFFIN_ANDROID_AB_RESOURCE_VERSION`、`GRIFFIN_ANDROID_BINARY_VERSION`、`GRIFFIN_ANDROID_GAME_CLIENT_VERSION` で再ビルドせずに Android の値を変更できます。

---

## 現状とロードマップ

サーバーはクライアントの約 1020 種類のリクエストのうち約 430 種類に独自の処理で応答します。残りは画面が壊れないよう、空の応答またはクライアント標準のエラーを返します。

### 動作するもの
- [x] ログイン、ローカル SDK（HTTPS 443）、サーバー一覧、ゲーム接続（TCP 7001）
- [x] 所持品：人形、武器、武器モジュール、スキン、衣装、パーツ、背景、アイテム、通貨
- [x] チャットからの管理コマンド（`/inventory`、`/help`、`/timewarp`）
- [x] ガチャ（人形・武器・スキンのバナー）、天井カウントを保存
- [x] メインストーリー全体：テーブルの全ステージ（5000 以上）を開始・プレイ・精算でき、報酬、星、実績による章や過去イベントストーリーの解放に対応
- [x] 時間で回復し、購入もできるスタミナ
- [x] 人形：レベル、クラス、グレード、才能ツリー（キーノードを含む）、マインドスパイラル、共通の才能キー、改造コア（レベル 55）
- [x] 武器：レベル、ロック、突破、分解
- [x] 宿舎と 3D ロビー：衣装、衣装パーツ、レベルで解放されるポーズ、キッチン、庭、ギフト
- [x] 人形の好感度：好みによるボーナス付きのギフト、レベルイベント（依頼と共同作戦）と報酬
- [x] メール、デイリーミッション、実績、バトルパス、ショップ、プロフィール
- [x] コントロールルームと遠征
- [x] フレンドと内蔵の連絡先とのチャット
- [x] プロキシなしで SDK を転送する独自パッチ（Griffin Patcher）
- [x] サーバーで検証される戦闘（クライアントが戦闘をシミュレートし、サーバーが結果を受け入れる）
- [x] 独自の管理パネル：[Griffin GM Tools](griffin%20tools)（チャットのコマンドも利用可能）
- [x] 好感度：誓約（レベル 8）とレベル 5–7 の共同作戦
- [x] 改造コア：プラグイン（チップ所持品）と実際のコスト

### 一部のみ／実機クライアントで未検証
- [ ] 練習・シミュレーションモード（多くのリクエストは空の応答のみ）
- [ ] 季節イベントとアクティビティ（大半はサンプルデータのみ）

### まだ動作しないもの
- [ ] PvP とマルチプレイ戦闘（バトルサーバーが必要）
- [ ] 小隊／ギルド
- [ ] ダークゾーンなどのオンライン探索モード
- [ ] グローバルサーバーと他のクライアントバージョン（PC 4.0.5136 と Android 4.0.5137 は対応済み）

---

## 構成

| フォルダ | 内容 |
|---|---|
| `Griffin/` | 実行プロジェクト（ホスト、`appsettings.json`） |
| `Griffin.GameServer/` | ゲームのハンドラー、サービス、コマンド |
| `Griffin.SDKServer/` | HTTPS SDK サーバー |
| `Griffin.Common/` | TCP 通信、暗号化、パケット振り分け |
| `Griffin.Common.Proto/` | プロトコルとテーブルの `.proto` 定義 |
| `Griffin.Common.Table/` | クライアントテーブルの読み込み |
| `Griffin.Database/` | Entity Framework Core + PostgreSQL |
| `Griffin.Command/` | コマンドエンジン |
| `Griffin.ProtocolSmoke/` | プロトコルのテストクライアント |
| `GriffinPatcher/` | パッチのコード（Rust）。バイナリは Releases にあります |
| `scripts/` | `start-server.ps1` |
| `tools/` | コード生成ツール（下記参照） |

---

## コード生成ツール

サーバーのコードの一部は `.proto` とクライアントのテーブルから生成されます。**生成済みのコードはリポジトリに含まれているため、サーバーを使うだけならこれらを実行する必要はありません。** `.proto` を変更したり、テーブルを別のクライアントバージョンに更新したりする場合のみ必要です（[Python 3](https://www.python.org/downloads/) が必要）：

| スクリプト | 生成するもの | 実行するタイミング |
|---|---|---|
| `python tools/gen-handlers.py` | `Griffin.Common.Proto/Handlers/PacketHandlerBases.g.cs`（各リクエストのハンドラー基底クラス） | `Griffin.Common.Proto/protos/GF2_deobfuscated.proto` を変更したとき |
| `python tools/gen-achievements.py` | `Griffin.GameServer/Services/AchievementConditions.g.cs`（章・ポーズ・才能ツリーを解放する実績の条件） | クライアントのテーブルのバージョンが変わったとき |
| `python tools/gen-cores.py` | `Griffin.GameServer/Services/RemouldingCores.g.cs`（各人形の改造コア） | クライアントのテーブルのバージョンが変わったとき |

後の 2 つは `Griffin/bin/Release/net8.0/Resources/Tables` のテーブルを読み込みます（引数で別のフォルダを指定可能）。`tools/tabledeep.py` はそれらが使うテーブル読み込みツールで、テーブルを手動で確認するのにも使えます。

---

## よくある問題

- **ビルドできない／パッケージが足りない**：`dotnet restore Griffin.sln` を実行してから再ビルドしてください。
- **入る時に「客户端数据异常」（クライアントデータ異常）**：PostgreSQL が応答しないか、アカウントデータを読み込めていません。サービスが動いているか、接続文字列が正しいか確認してください。
- **Android：「当前客户端版本已过时」（クライアントが古い）または「解析错误提示」（解析エラー）**：APK が 4.0.5137 ではないか、サーバーが Android と認識していません。`GRIFFIN_ANDROID_*` 変数をお使いの APK のバージョンに合わせてください。
- **Android：「下载时发生未知错误」（ダウンロードエラー）**：スマホが公式 CDN からリソースをダウンロードするためのインターネット接続がありません。
- **ゲームが接続できない**：サーバーを起動した状態で `griffin_launcher.exe` を管理者として実行し、ポート 80・443・7001 を他のプログラムが使っていないか確認してください。

---

## クレジット

- **[NTRSimulator](https://github.com/raphaeIl/NTRSimulator)**（raphaeIl）：Griffin はこのプロジェクトを参考にし、その一部を基にしています。

---

## ライセンス

[PolyForm Noncommercial 1.0.0](LICENSE)：非商用目的での使用・複製・改変は自由です。**本プロジェクトやそのアクセス権の販売は禁止です。** 2026-12-08 より前に公開された版は MIT ライセンスです。
