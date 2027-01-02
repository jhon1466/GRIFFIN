#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use reqwest::{Client, Method, StatusCode};
use serde_json::{json, Value};
use std::net::IpAddr;
use tauri::State;
use url::Url;

mod apk_patcher;
mod inventory_window;
mod manager;
mod player_addresses;
mod darkov_story;

pub(crate) const GM_TOKEN_TARGET: &str = "Griffin.GMTools.AdminToken";

/// Where a token is kept: the local server's token (also given to the local Griffin at start) under the base name, the token of a remote
/// server under the base name + "@" + its address, so connecting to the Pixel never replaces the local server's token.
fn token_target(address: Option<&str>) -> String {
    match address.map(str::trim).map(|a| a.trim_end_matches('/')).filter(|a| !a.is_empty()) {
        Some(a) if Url::parse(a).map(|u| !is_loopback_ip(&u) && u.host_str() != Some("localhost")).unwrap_or(false) => format!("{GM_TOKEN_TARGET}@{a}"),
        _ => GM_TOKEN_TARGET.to_string(),
    }
}

#[tauri::command]
fn save_gm_token(token: String, address: Option<String>) -> Result<(), String> {
    if token.trim().len() < 24 {
        return Err("El token GM debe tener al menos 24 caracteres.".to_string());
    }
    credential_store::write(&token_target(address.as_deref()), token.as_bytes())
}

#[tauri::command]
fn load_saved_gm_token(address: Option<String>) -> Result<Option<String>, String> {
    credential_store::read(&token_target(address.as_deref()))?
        .map(|bytes| {
            String::from_utf8(bytes)
                .map_err(|_| "La credencial guardada no contiene texto válido.".to_string())
        })
        .transpose()
}

#[cfg(windows)]
pub(crate) mod credential_store {
    use std::{ffi::c_void, mem::zeroed, ptr};

    #[repr(C)]
    struct FileTime {
        low: u32,
        high: u32,
    }

    #[repr(C)]
    struct CredentialW {
        flags: u32,
        kind: u32,
        target_name: *mut u16,
        comment: *mut u16,
        last_written: FileTime,
        credential_blob_size: u32,
        credential_blob: *mut u8,
        persist: u32,
        attribute_count: u32,
        attributes: *mut c_void,
        target_alias: *mut u16,
        user_name: *mut u16,
    }

    #[link(name = "Advapi32")]
    unsafe extern "system" {
        fn CredWriteW(credential: *const CredentialW, flags: u32) -> i32;
        fn CredReadW(
            target: *const u16,
            kind: u32,
            flags: u32,
            credential: *mut *mut CredentialW,
        ) -> i32;
        #[cfg(test)]
        fn CredDeleteW(target: *const u16, kind: u32, flags: u32) -> i32;
        fn CredFree(buffer: *mut c_void);
    }

    fn wide(value: &str) -> Vec<u16> {
        value.encode_utf16().chain(Some(0)).collect()
    }

    pub fn write(target: &str, secret: &[u8]) -> Result<(), String> {
        if secret.len() > 2560 {
            return Err(
                "El token supera el tamaño permitido por Windows Credential Manager.".into(),
            );
        }
        let target_name = wide(target);
        let user_name = wide("Griffin GM Tools");
        let credential = CredentialW {
            flags: 0,
            kind: 1,
            target_name: target_name.as_ptr() as *mut u16,
            comment: ptr::null_mut(),
            last_written: unsafe { zeroed() },
            credential_blob_size: secret.len() as u32,
            credential_blob: secret.as_ptr() as *mut u8,
            persist: 2,
            attribute_count: 0,
            attributes: ptr::null_mut(),
            target_alias: ptr::null_mut(),
            user_name: user_name.as_ptr() as *mut u16,
        };
        let ok = unsafe { CredWriteW(&credential, 0) };
        if ok == 0 {
            return Err(format!(
                "Windows no pudo guardar el token (código {}).",
                std::io::Error::last_os_error()
                    .raw_os_error()
                    .unwrap_or_default()
            ));
        }
        Ok(())
    }

    pub fn read(target: &str) -> Result<Option<Vec<u8>>, String> {
        let target_name = wide(target);
        let mut credential = ptr::null_mut();
        let ok = unsafe { CredReadW(target_name.as_ptr(), 1, 0, &mut credential) };
        if ok == 0 {
            let error = std::io::Error::last_os_error();
            if error.raw_os_error() == Some(1168) {
                return Ok(None);
            }
            return Err(format!(
                "Windows no pudo leer la credencial guardada (código {}).",
                error.raw_os_error().unwrap_or_default()
            ));
        }
        let entry = unsafe { &*credential };
        let bytes = if entry.credential_blob_size == 0 || entry.credential_blob.is_null() {
            Vec::new()
        } else {
            unsafe {
                std::slice::from_raw_parts(
                    entry.credential_blob,
                    entry.credential_blob_size as usize,
                )
                .to_vec()
            }
        };
        unsafe {
            CredFree(credential.cast());
        }
        Ok(Some(bytes))
    }

    #[cfg(test)]
    pub fn delete_for_test(target: &str) {
        let target_name = wide(target);
        unsafe {
            CredDeleteW(target_name.as_ptr(), 1, 0);
        }
    }
}

#[cfg(not(windows))]
pub(crate) mod credential_store {
    pub fn write(_: &str, _: &[u8]) -> Result<(), String> {
        Err("El almacenamiento seguro solo está disponible en Windows.".into())
    }
    pub fn read(_: &str) -> Result<Option<Vec<u8>>, String> {
        Ok(None)
    }
}

struct GmHttp(Client);

#[tauri::command]
async fn gm_request(
    state: State<'_, GmHttp>,
    base_url: String,
    method: String,
    path: String,
    token: String,
    body: Option<Value>,
    pin: Option<String>,
) -> Result<Value, String> {
    if token.trim().len() < 24 {
        return Err("El token GM debe tener al menos 24 caracteres.".to_string());
    }

    let base = parse_base(&base_url)?;
    let remote = !is_loopback_ip(&base);
    // a remote server (the Pixel behind the VPS) is reached only with the certificate the user trusted: the token is never sent elsewhere
    let pinned = if remote {
        let pin = pin
            .filter(|p| p.len() == 64)
            .ok_or_else(|| "Confía primero en el certificado de este servidor (huella).".to_string())?;
        Some(pinning::client(Some(pin))?.0)
    } else {
        None
    };

    let method = match method.as_str() {
        "GET" => Method::GET,
        "POST" => Method::POST,
        "DELETE" => Method::DELETE,
        _ => return Err("Método no permitido.".to_string()),
    };
    if !is_allowed_route(&method, &path) || (remote && path.split('?').next().unwrap_or("").ends_with("/loadouts")) {
        return Err("La ruta no pertenece a las operaciones GM permitidas.".to_string());
    }

    let endpoint = base
        .join(&format!("api/gm/{path}"))
        .map_err(|_| "La ruta GM no es válida.".to_string())?;
    if endpoint.origin() != base.origin() {
        return Err("La ruta solicitada sale del servidor.".to_string());
    }

    let client = pinned.as_ref().unwrap_or(&state.0);
    let mut request = client
        .request(method, endpoint)
        .header("X-GM-Token", token)
        .header("Accept", "application/json");
    if let Some(payload) = body {
        request = request.json(&payload);
    }

    let response = request
        .send()
        .await
        .map_err(|e| format!("No se pudo contactar Griffin: {e}"))?;
    let status = response.status();
    let text = response
        .text()
        .await
        .map_err(|e| format!("No se pudo leer la respuesta de Griffin: {e}"))?;
    let value: Value = serde_json::from_str(&text)
        .unwrap_or_else(|_| json!({ "message": text, "httpStatus": status.as_u16() }));

    if !status.is_success() {
        let message = value
            .get("error")
            .and_then(Value::as_str)
            .or_else(|| value.get("message").and_then(Value::as_str))
            .unwrap_or_else(|| StatusCode::canonical_reason(&status).unwrap_or("Error de Griffin"));
        return Err(format!(
            "Griffin respondió {}: {}",
            status.as_u16(),
            message
        ));
    }
    Ok(value)
}

fn parse_base(base_url: &str) -> Result<Url, String> {
    let base =
        Url::parse(base_url).map_err(|_| "La dirección del servidor no es válida.".to_string())?;
    if base.scheme() != "https"
        || base.username() != ""
        || base.password().is_some()
        || base.query().is_some()
        || base.fragment().is_some()
        || !base.path().trim_matches('/').is_empty()
        || base.host_str().is_none()
    {
        return Err("Solo se permite HTTPS a la dirección de un servidor Griffin (https://host:puerto).".to_string());
    }
    Ok(base)
}

/// The SHA-256 of the certificate a remote Griffin presents, to show it to the user before trusting it. No token is sent.
#[tauri::command]
async fn gm_server_fingerprint(base_url: String) -> Result<String, String> {
    let base = parse_base(&base_url)?;
    let (client, seen) = pinning::client(None)?;
    let endpoint = base.join("api/gm/status").map_err(|_| "La dirección no es válida.".to_string())?;
    let _ = client.get(endpoint).send().await;
    let fingerprint = seen.lock().map_err(|_| "error interno".to_string())?.clone();
    fingerprint.ok_or_else(|| "No se pudo leer el certificado del servidor (¿dirección o puerto incorrectos?).".to_string())
}

/// Certificate pinning for a remote Griffin: its certificate is self-signed, so instead of a CA the client accepts exactly the certificate
/// whose SHA-256 the user trusted (trust on first use). With no pin it accepts any certificate and only records its fingerprint.
mod pinning {
    use rustls::client::danger::{HandshakeSignatureValid, ServerCertVerified, ServerCertVerifier};
    use rustls::crypto::{ring, CryptoProvider};
    use rustls::pki_types::{CertificateDer, ServerName, UnixTime};
    use rustls::{DigitallySignedStruct, Error, SignatureScheme};
    use sha2::{Digest, Sha256};
    use std::sync::{Arc, Mutex};

    #[derive(Debug)]
    struct Pin {
        pin: Option<String>,
        seen: Arc<Mutex<Option<String>>>,
        provider: Arc<CryptoProvider>,
    }

    impl ServerCertVerifier for Pin {
        fn verify_server_cert(&self, end_entity: &CertificateDer<'_>, _: &[CertificateDer<'_>], _: &ServerName<'_>, _: &[u8], _: UnixTime)
            -> Result<ServerCertVerified, Error> {
            let hex: String = Sha256::digest(end_entity.as_ref()).iter().map(|b| format!("{b:02X}")).collect();
            if let Ok(mut seen) = self.seen.lock() {
                *seen = Some(hex.clone());
            }
            match &self.pin {
                Some(pin) if !pin.eq_ignore_ascii_case(&hex) => Err(Error::General("el certificado del servidor no coincide con el de confianza".into())),
                _ => Ok(ServerCertVerified::assertion()),
            }
        }

        fn verify_tls12_signature(&self, message: &[u8], cert: &CertificateDer<'_>, dss: &DigitallySignedStruct) -> Result<HandshakeSignatureValid, Error> {
            rustls::crypto::verify_tls12_signature(message, cert, dss, &self.provider.signature_verification_algorithms)
        }

        fn verify_tls13_signature(&self, message: &[u8], cert: &CertificateDer<'_>, dss: &DigitallySignedStruct) -> Result<HandshakeSignatureValid, Error> {
            rustls::crypto::verify_tls13_signature(message, cert, dss, &self.provider.signature_verification_algorithms)
        }

        fn supported_verify_schemes(&self) -> Vec<SignatureScheme> {
            self.provider.signature_verification_algorithms.supported_schemes()
        }
    }

    pub fn client(pin: Option<String>) -> Result<(reqwest::Client, Arc<Mutex<Option<String>>>), String> {
        let provider = Arc::new(ring::default_provider());
        let seen = Arc::new(Mutex::new(None));
        let config = rustls::ClientConfig::builder_with_provider(provider.clone())
            .with_safe_default_protocol_versions()
            .map_err(|e| e.to_string())?
            .dangerous()
            .with_custom_certificate_verifier(Arc::new(Pin { pin, seen: seen.clone(), provider }))
            .with_no_client_auth();
        let client = reqwest::Client::builder()
            .use_preconfigured_tls(config)
            .redirect(reqwest::redirect::Policy::none())
            .timeout(std::time::Duration::from_secs(20))
            .build()
            .map_err(|e| e.to_string())?;
        Ok((client, seen))
    }
}

fn is_loopback_ip(url: &Url) -> bool {
    url.host_str()
        .map(|host| host.trim_start_matches('[').trim_end_matches(']'))
        .and_then(|host| host.parse::<IpAddr>().ok())
        .is_some_and(|ip| ip.is_loopback())
}

fn is_allowed_route(method: &Method, path: &str) -> bool {
    if path.is_empty() || path.starts_with('/') || path.contains('\\') || path.contains("..") {
        return false;
    }
    let (route, _) = path.split_once('?').unwrap_or((path, ""));
    let parts: Vec<&str> = route.split('/').collect();
    match (method, parts.as_slice()) {
        (&Method::GET, ["status"])
        | (&Method::GET, ["accounts"])
        | (&Method::GET, ["commands"])
        | (&Method::GET, ["catalog"])
        | (&Method::GET, ["events"]) => true,
        (&Method::POST, ["events", id]) | (&Method::DELETE, ["events", id]) => id.parse::<u32>().is_ok_and(|v| v > 0),
        (&Method::GET, ["accounts", uid]) => uid.parse::<u32>().is_ok_and(|id| id > 0),
        (&Method::DELETE, ["accounts", uid]) => uid.parse::<u32>().is_ok_and(|id| id > 0),
        (&Method::POST, ["commands"]) => true,
        (&Method::GET | &Method::POST, ["accounts", uid, "loadouts"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::POST, ["accounts", uid, operation]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
                && matches!(*operation, "items" | "characters" | "weapons" | "costumes" | "weapon-skins" | "clean" | "give-all" | "commander-level" | "password" | "love-max" | "helix-max")
        }
        (&Method::POST, ["accounts", uid, "inventory", "add-all"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        // Remoulding (traits by slot): read equipped cores, read slot contents, save traits.
        (&Method::GET, ["accounts", uid, "remoulding", "characters"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::GET, ["accounts", uid, "remoulding", "slots", gun_id]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0) && gun_id.parse::<u32>().is_ok_and(|g| g > 0)
        }
        (&Method::GET, ["accounts", uid, "remoulding", "plugins"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::POST, ["accounts", uid, "remoulding", "traits"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::GET, ["remoulding", "traits-catalog"]) => true,
        (&Method::POST, ["accounts", uid, "remoulding", "core-level"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        // Weapon & attachments editor: list weapons/mods, save weapon stats, save attachment affixes/calibration/set effect.
        (&Method::GET, ["accounts", uid, "weapon-mods"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::POST, ["accounts", uid, "weapon-mods", mod_uid]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
                && mod_uid.parse::<u64>().is_ok_and(|m| m > 0)
        }
        (&Method::POST, ["accounts", uid, "weapons", weapon_id, "stats"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
                && weapon_id.parse::<u32>().is_ok_and(|w| w > 0)
        }
        // Darkov (危区探遗) GM endpoints: catalog, inspect profile/containers, grant/update/remove items, currencies & kits.
        (&Method::GET, ["darkov", "catalog"]) => true,
        (&Method::GET, ["accounts", uid, "darkov"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::POST, ["accounts", uid, "darkov", op]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
                && matches!(*op, "items" | "profile" | "kit")
        }
        (&Method::POST, ["accounts", uid, "darkov", "items", sub]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
                && matches!(*sub, "update" | "remove")
        }
        (&Method::GET, ["accounts", uid, "darkov", "quests"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::POST, ["accounts", uid, "darkov", "quests", "jump"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        // Control Room (调度室) GM endpoints: inspect state, finish active dispatches, complete assessments, update level/weekly count/production.
        (&Method::GET, ["accounts", uid, "controlroom"]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
        }
        (&Method::POST, ["accounts", uid, "controlroom", op]) => {
            uid.parse::<u32>().is_ok_and(|id| id > 0)
                && matches!(*op, "finish-dispatches" | "complete-examine" | "update")
        }
        _ => false,
    }
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    let http = Client::builder()
        // TLS errors are ignored only for requests that the command has already
        // constrained to a numeric loopback IP and HTTPS.
        .danger_accept_invalid_certs(true)
        .redirect(reqwest::redirect::Policy::none())
        .build()
        .expect("could not create Griffin GM local HTTP client");

    tauri::Builder::default()
        .manage(GmHttp(http))
        .manage(manager::Manager::default())
        .setup(|app| {
            manager::spawn_auto_updater(app.handle().clone());
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            inventory_window::inventory_window,
            gm_request,
            gm_server_fingerprint,
            save_gm_token,
            load_saved_gm_token,
            manager::manager_status,
            manager::darkov_story,
            manager::manager_update,
            manager::manager_start,
            manager::manager_stop,
            manager::manager_set_settings,
            manager::manager_set_player_addresses,
            manager::manager_set_game_dir,
            manager::manager_play,
            manager::manager_log_tail,
            manager::manager_open_folder,
            manager::manager_saved_token,
            apk_patcher::apk_patcher_status,
            apk_patcher::apk_patcher_pick,
            apk_patcher::apk_patcher_patch,
            apk_patcher::apk_patcher_install,
            apk_patcher::apk_patcher_reveal
        ])
        .build(tauri::generate_context!())
        .expect("error while building Griffin GM Tools")
        .run(|app, event| {
            if let tauri::RunEvent::WindowEvent {
                label, event: tauri::WindowEvent::Destroyed, ..
            } = &event
            {
                if label == "main" {
                    inventory_window::close(app);
                }
            }
            if let tauri::RunEvent::Exit = event {
                use tauri::Manager;
                manager::shutdown(&app.state::<manager::Manager>());
            }
        });
}

fn main() {
    run();
}

#[cfg(test)]
mod tests {
    use super::{is_allowed_route, is_loopback_ip};
    use reqwest::Method;
    use url::Url;

    #[test]
    fn accepts_only_numeric_loopback_hosts() {
        assert!(is_loopback_ip(&Url::parse("https://127.0.0.1").unwrap()));
        assert!(is_loopback_ip(&Url::parse("https://[::1]").unwrap()));
        assert!(!is_loopback_ip(&Url::parse("https://localhost").unwrap()));
        assert!(!is_loopback_ip(
            &Url::parse("https://example.test").unwrap()
        ));
    }

    #[test]
    fn route_allowlist_covers_only_exposed_gm_operations() {
        assert!(is_allowed_route(&Method::GET, "status"));
        assert!(is_allowed_route(&Method::GET, "catalog"));
        assert!(is_allowed_route(&Method::GET, "accounts?q=123&limit=30"));
        assert!(is_allowed_route(&Method::GET, "accounts/123"));
        assert!(is_allowed_route(&Method::DELETE, "accounts/123"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/items"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/characters"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/weapons"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/costumes"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/weapon-skins"));
        assert!(is_allowed_route(&Method::GET, "events"));
        assert!(is_allowed_route(&Method::POST, "events/61810"));
        assert!(is_allowed_route(&Method::DELETE, "events/61810"));
        assert!(!is_allowed_route(&Method::POST, "events/abc"));
        assert!(is_allowed_route(
            &Method::POST,
            "accounts/123/inventory/add-all"
        ));
        assert!(is_allowed_route(&Method::POST, "accounts/123/clean"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/love-max"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/helix-max"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/remoulding/core-level"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/remoulding/characters"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/remoulding/slots/1074"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/remoulding/plugins"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/remoulding/traits"));
        assert!(is_allowed_route(&Method::GET, "remoulding/traits-catalog"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/weapon-mods"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/loadouts"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/loadouts"));
        assert!(!is_allowed_route(&Method::POST, "accounts/0/loadouts"));
        assert!(!is_allowed_route(&Method::DELETE, "accounts/123/loadouts"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/weapon-mods/456"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/weapons/789/stats"));
        assert!(!is_allowed_route(&Method::POST, "accounts/123/weapon-mods/0"));
        assert!(!is_allowed_route(&Method::POST, "accounts/123/weapons/0/stats"));
        assert!(is_allowed_route(&Method::GET, "darkov/catalog"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/darkov"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/darkov/items"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/darkov/items/update"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/darkov/items/remove"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/darkov/profile"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/darkov/kit"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/darkov/quests"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/darkov/quests/jump"));
        assert!(!is_allowed_route(&Method::GET, "accounts/0/darkov/quests"));
        assert!(!is_allowed_route(&Method::POST, "accounts/123/darkov/quests/other"));
        assert!(!is_allowed_route(&Method::DELETE, "accounts/123/darkov/quests"));
        assert!(!is_allowed_route(&Method::POST, "accounts/0/darkov/items"));
        assert!(!is_allowed_route(&Method::DELETE, "accounts/123/darkov/items"));
        assert!(is_allowed_route(&Method::GET, "accounts/123/controlroom"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/controlroom/finish-dispatches"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/controlroom/complete-examine"));
        assert!(is_allowed_route(&Method::POST, "accounts/123/controlroom/update"));
        assert!(!is_allowed_route(&Method::POST, "accounts/0/controlroom/finish-dispatches"));
        assert!(!is_allowed_route(&Method::POST, "accounts/123/controlroom/other"));
        assert!(!is_allowed_route(&Method::POST, "accounts/abc/remoulding/traits"));
        assert!(!is_allowed_route(&Method::POST, "accounts/123/remoulding/characters"));
        assert!(is_allowed_route(&Method::POST, "commands"));
        assert!(!is_allowed_route(&Method::GET, "accounts/abc"));
        assert!(!is_allowed_route(&Method::DELETE, "accounts/0"));
        assert!(!is_allowed_route(&Method::DELETE, "accounts/abc"));
        assert!(!is_allowed_route(&Method::DELETE, "accounts/123/items"));
        assert!(!is_allowed_route(&Method::POST, "accounts/123/ban"));
        assert!(!is_allowed_route(&Method::GET, "../status"));
        assert!(!is_allowed_route(&Method::GET, "accounts/123/items"));
    }

    #[cfg(windows)]
    #[test]
    fn windows_credential_store_round_trips_and_cleans_up() {
        let target = format!("Griffin.GMTools.Test.{}", std::process::id());
        let secret = b"dummy-test-secret-never-a-real-token";
        super::credential_store::write(&target, secret).unwrap();
        assert_eq!(
            super::credential_store::read(&target).unwrap().as_deref(),
            Some(secret.as_slice())
        );
        super::credential_store::delete_for_test(&target);
        assert!(super::credential_store::read(&target).unwrap().is_none());
    }
}
