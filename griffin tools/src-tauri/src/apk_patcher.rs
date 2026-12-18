//! "Patch APK" tab: patches the official GF2 Android APK with LSPatch (integrated mode) and the AnimeGamesProxy module, the same as
//! patching on the phone with the LSPatch app, then optionally installs it with adb. The server address is set once in the game
//! (proxy Settings), so no address is written here. Java (Temurin JRE 21), LSPatch, adb and the module are downloaded from their
//! official sources the first time into %LOCALAPPDATA%\GriffinServer\apk-patcher.

use crate::manager::{base_dir, download, e, hidden, progress, unzip};
use serde::Serialize;
use std::fs;
use std::io::{BufRead, BufReader};
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};
use tauri::{AppHandle, Emitter};

/// AnimeGamesProxy (Xuoos) has no license, so it is not redistributed: it is downloaded from the author's release.
const MODULE_URL: &str = "https://github.com/Xuoos/AnimeGamesProxy/releases/download/4.6/AnimeGamesProxy-release_4.6.apk";
const MODULE_SHA256: &str = "7d275ba78ecbf1e0a3eac924407ae948e70e9bce93ea2d0df4a3719e4549d040";
const JRE_URL: &str = "https://api.adoptium.net/v3/binary/latest/21/ga/windows/x64/jre/hotspot/normal/eclipse";
const LSPATCH_URL: &str = "https://github.com/JingMatrix/LSPatch/releases/download/canary-492/lspatch-v1.2-492-release.jar";
const LSPATCH_SHA256: &str = "576e6ef5a9023b0ab585ef1427a10fd12c15dbb89e1483a6234e821d9163cb41";
const ADB_URL: &str = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";
/// MuMu 12 (16384, 7555), LDPlayer / BlueStacks (5555, 5556), Nox (62001).
const EMULATOR_PORTS: [u16; 5] = [16384, 7555, 5555, 5556, 62001];

fn dir() -> PathBuf {
    base_dir().join("apk-patcher")
}

fn log(app: &AppHandle, line: impl Into<String>) {
    let _ = app.emit("apk-patcher-log", line.into());
}

fn find(root: &Path, name: &str) -> Option<PathBuf> {
    for entry in fs::read_dir(root).ok()?.flatten() {
        let path = entry.path();
        if path.is_dir() {
            if let Some(found) = find(&path, name) {
                return Some(found);
            }
        } else if path.file_name().is_some_and(|n| n.eq_ignore_ascii_case(name)) {
            return Some(path);
        }
    }
    None
}

fn java() -> Option<PathBuf> {
    find(&dir().join("jre"), "java.exe")
}
fn adb() -> Option<PathBuf> {
    find(&dir().join("platform-tools"), "adb.exe")
}
fn lspatch() -> PathBuf {
    dir().join("lspatch.jar")
}
fn module() -> PathBuf {
    dir().join("animegamesproxy.apk")
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PatcherStatus {
    ready: bool,
    adb: bool,
}

#[tauri::command]
pub fn apk_patcher_status() -> PatcherStatus {
    PatcherStatus { ready: java().is_some() && lspatch().exists() && module().exists(), adb: adb().is_some() }
}

async fn fetch_zip(app: &AppHandle, url: &str, folder: &str, label: &str) -> Result<(), String> {
    let zip = dir().join(format!("{folder}.zip"));
    download(app, url, &zip, None, label).await?;
    let dest = dir().join(folder);
    let _ = fs::remove_dir_all(&dest);
    progress(app, "extract", 100.0, format!("Extrayendo {label}…"));
    unzip(&zip, &dest)?;
    let _ = fs::remove_file(&zip);
    Ok(())
}

async fn ensure_tools(app: &AppHandle, with_adb: bool) -> Result<(), String> {
    fs::create_dir_all(dir()).map_err(e)?;
    if !module().exists() {
        log(app, "Descargando AnimeGamesProxy (Xuoos)…");
        download(app, MODULE_URL, &module(), Some(MODULE_SHA256), "AnimeGamesProxy").await?;
    }
    if java().is_none() {
        log(app, "Descargando Java (Eclipse Temurin 21, ~50 MB)…");
        fetch_zip(app, JRE_URL, "jre", "Java").await?;
    }
    if !lspatch().exists() {
        log(app, "Descargando LSPatch…");
        download(app, LSPATCH_URL, &lspatch(), Some(LSPATCH_SHA256), "LSPatch").await?;
    }
    if with_adb && adb().is_none() {
        log(app, "Descargando adb (Android platform-tools)…");
        fetch_zip(app, ADB_URL, "platform-tools", "adb").await?;
    }
    Ok(())
}

/// "ok", "patched" (already patched by LSPatch: the official APK is inside), or why it is not a GF2 APK.
fn inspect(apk: &Path) -> Result<&'static str, String> {
    let file = fs::File::open(apk).map_err(e)?;
    let zip = match zip::ZipArchive::new(file) {
        Ok(zip) => zip,
        Err(_) => return Err("El archivo está dañado o incompleto. / The file is damaged or incomplete.".into()),
    };
    let names: Vec<&str> = zip.file_names().collect();
    if names.contains(&"assets/lspatch/origin.apk") {
        return Ok("patched");
    }
    if !names.contains(&"AndroidManifest.xml") {
        return Err("No es un APK. / Not an APK.".into());
    }
    if !names.iter().any(|n| n.starts_with("assets/ClientRes_Android/")) {
        return Err("No parece el APK de GF2. / Does not look like the GF2 APK.".into());
    }
    Ok("ok")
}

/// Runs a tool, sending every output line to the log; returns the exit code and the output.
fn run(app: &AppHandle, exe: &Path, args: &[&str], quiet: bool) -> Result<(i32, String), String> {
    let mut child = hidden(Command::new(exe).args(args))
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .map_err(|x| format!("{}: {x}", exe.display()))?;
    let stderr = child.stderr.take().unwrap();
    let app2 = app.clone();
    let errors = std::thread::spawn(move || {
        let mut all = String::new();
        for line in BufReader::new(stderr).lines().map_while(Result::ok) {
            if !quiet {
                log(&app2, line.clone());
            }
            all.push_str(&line);
            all.push('\n');
        }
        all
    });
    let mut all = String::new();
    for line in BufReader::new(child.stdout.take().unwrap()).lines().map_while(Result::ok) {
        if !quiet {
            log(app, line.clone());
        }
        all.push_str(&line);
        all.push('\n');
    }
    all.push_str(&errors.join().unwrap_or_default());
    let code = child.wait().map_err(e)?.code().unwrap_or(-1);
    Ok((code, all))
}

#[tauri::command]
pub async fn apk_patcher_pick() -> Option<String> {
    rfd::AsyncFileDialog::new()
        .add_filter("APK", &["apk"])
        .set_title("GF2 APK")
        .pick_file()
        .await
        .map(|f| f.path().display().to_string())
}

#[tauri::command]
pub async fn apk_patcher_patch(app: AppHandle, apk: String) -> Result<String, String> {
    let input = PathBuf::from(&apk);
    let size = fs::metadata(&input).map_err(e)?.len();
    let kind = inspect(&input)?;
    ensure_tools(&app, false).await?;

    let parent = input.parent().ok_or("Ruta inválida.")?.to_path_buf();
    let work = parent.join("griffin-patch-tmp");
    let _ = fs::remove_dir_all(&work);
    fs::create_dir_all(&work).map_err(e)?;
    log(&app, format!("APK: {apk} ({} MB)", size / 1_048_576));

    let app2 = app.clone();
    let work2 = work.clone();
    let result = tauri::async_runtime::spawn_blocking(move || -> Result<PathBuf, String> {
        let app = app2;
        let mut source = input.clone();
        if kind == "patched" {
            log(&app, "El APK ya estaba parcheado; se usa el original que lleva dentro. / Already patched; using the original inside.");
            source = work2.join("original.apk");
            let mut zip = zip::ZipArchive::new(fs::File::open(&input).map_err(e)?).map_err(e)?;
            let mut entry = zip.by_name("assets/lspatch/origin.apk").map_err(e)?;
            std::io::copy(&mut entry, &mut fs::File::create(&source).map_err(e)?).map_err(e)?;
        }

        log(&app, "Parcheando (2-5 minutos)… / Patching (2-5 minutes)…");
        let out = work2.join("out");
        let (code, _) = run(&app, &java().ok_or("Java no está instalado.")?, &[
            "-jar",
            &lspatch().display().to_string(),
            &source.display().to_string(),
            "-m",
            &module().display().to_string(),
            "-l",
            "2",
            "-o",
            &out.display().to_string(),
            "-f",
        ], false)?;
        let produced = fs::read_dir(&out)
            .ok()
            .and_then(|d| d.flatten().map(|f| f.path()).find(|p| p.extension().is_some_and(|x| x == "apk")));
        let produced = match (code, produced) {
            (0, Some(p)) => p,
            _ => return Err(format!("LSPatch falló (código {code}). / LSPatch failed.")),
        };
        let stem = input.file_stem().map(|s| s.to_string_lossy().to_string()).unwrap_or_else(|| "GF2".into());
        let target = parent.join(format!("{stem}-Griffin.apk"));
        let _ = fs::remove_file(&target);
        fs::rename(&produced, &target).map_err(e)?;
        Ok(target)
    })
    .await
    .map_err(e)?;
    let _ = fs::remove_dir_all(&work);
    let target = result?;
    log(&app, format!("LISTO / DONE / 完成: {}", target.display()));
    Ok(target.display().to_string())
}

fn has_device(app: &AppHandle, adb: &Path) -> bool {
    run(app, adb, &["devices"], true)
        .map(|(_, out)| out.lines().skip(1).any(|l| l.trim_end().ends_with("\tdevice")))
        .unwrap_or(false)
}

#[tauri::command]
pub async fn apk_patcher_install(app: AppHandle, apk: String) -> Result<(), String> {
    ensure_tools(&app, true).await?;
    tauri::async_runtime::spawn_blocking(move || {
        let adb = adb().ok_or("adb no está instalado.")?;
        let _ = run(&app, &adb, &["start-server"], true);
        if !has_device(&app, &adb) {
            for port in EMULATOR_PORTS {
                let _ = run(&app, &adb, &["connect", &format!("127.0.0.1:{port}")], true);
                if has_device(&app, &adb) {
                    break;
                }
            }
        }
        if !has_device(&app, &adb) {
            return Err("No se encontró emulador ni teléfono. Abre el emulador o activa la depuración USB. / No emulator or phone found.".into());
        }
        log(&app, "Instalando (puede tardar)… / Installing (may take a while)…");
        let (code, out) = run(&app, &adb, &["install", "-r", &apk], false)?;
        if code == 0 && out.contains("Success") {
            log(&app, "Instalado. / Installed. / 已安装。");
            Ok(())
        } else if out.contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE") {
            Err("Desinstala antes el juego oficial (tiene otra firma) y repite. / Uninstall the official game first (different signature) and retry.".into())
        } else {
            Err(format!("No se pudo instalar (código {code}). / Install failed."))
        }
    })
    .await
    .map_err(e)?
}

#[tauri::command]
pub fn apk_patcher_reveal(path: String) {
    let _ = Command::new("explorer.exe").arg(format!("/select,{path}")).spawn();
}
