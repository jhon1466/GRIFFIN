use tauri::{Manager, WebviewUrl, WebviewWindow, WebviewWindowBuilder};

const LABEL: &str = "inventory";

pub fn close(app: &tauri::AppHandle) {
    if let Some(view) = app.get_webview_window(LABEL) {
        let _ = view.destroy();
    }
}

fn restore(view: &WebviewWindow) -> tauri::Result<()> {
    view.set_ignore_cursor_events(false)?;
    view.show()?;
    view.eval("window.dispatchEvent(new Event('inventory-restore'))")
}

// Register only while the viewer exists. A failed registration (e.g. another
// app owns the shortcut) must not leave a click-through window inaccessible.
#[cfg(windows)]
fn register_shortcut(view: &WebviewWindow) -> bool {
    use std::{ptr::null_mut, sync::mpsc, thread};
    use windows_sys::Win32::{
        System::Threading::GetCurrentThreadId,
        UI::{
            Input::KeyboardAndMouse::{
                RegisterHotKey, UnregisterHotKey, MOD_CONTROL, MOD_NOREPEAT, MOD_SHIFT, VK_F8,
            },
            WindowsAndMessaging::{GetMessageW, PostThreadMessageW, MSG, WM_HOTKEY, WM_QUIT},
        },
    };

    let (sender, receiver) = mpsc::channel();
    let viewer = view.clone();
    thread::spawn(move || unsafe {
        if RegisterHotKey(null_mut(), 1, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_F8.into()) == 0 {
            return;
        }
        let mut msg: MSG = std::mem::zeroed();
        if sender.send(GetCurrentThreadId()).is_ok() {
            while GetMessageW(&mut msg, null_mut(), 0, 0) > 0 {
                if msg.message == WM_HOTKEY && msg.wParam == 1 {
                    if viewer.is_visible().unwrap_or(false) {
                        let _ = viewer.hide();
                    } else {
                        let _ = restore(&viewer);
                    }
                }
            }
        }
        UnregisterHotKey(null_mut(), 1);
    });
    let Ok(id) = receiver.recv() else {
        return false;
    };
    view.on_window_event(move |event| {
        if matches!(event, tauri::WindowEvent::Destroyed) {
            unsafe { PostThreadMessageW(id, WM_QUIT, 0, 0) };
        }
    });
    true
}

#[cfg(not(windows))]
fn register_shortcut(_: &WebviewWindow) -> bool {
    false
}

#[tauri::command]
pub async fn inventory_window(
    window: WebviewWindow,
    action: String,
    session: Option<String>,
    height: Option<f64>,
) -> Result<bool, String> {
    let app = window.app_handle();
    match (window.label(), action.as_str()) {
        ("main", "open") => {
            if let Some(view) = app.get_webview_window(LABEL) {
                restore(&view).map_err(|e| e.to_string())?;
                view.set_focus().map_err(|e| e.to_string())?;
                return Ok(true);
            }
            let key = session.ok_or("Missing inventory session")?;
            if key.len() != 36 || !key.bytes().all(|b| b.is_ascii_hexdigit() || b == b'-') {
                return Err("Invalid inventory session".into());
            }
            let page = if cfg!(dev) { "inventory/" } else { "inventory/index.html" };
            WebviewWindowBuilder::new(app, LABEL, WebviewUrl::App(page.into()))
                .title("Griffin GM Tools · Inventory")
                .initialization_script(format!("window.name = '{key}'"))
                .inner_size(446.0, 536.0)
                .min_inner_size(354.0, 280.0)
                .decorations(false)
                .always_on_top(true)
                .resizable(true)
                .transparent(true)
                .center()
                .prevent_overflow()
                .build()
                .map_err(|e| e.to_string())?;
        }
        ("main" | LABEL, "close") => close(app),
        (LABEL, "shortcut") => return Ok(register_shortcut(&window)),
        (LABEL, "drag") => window.start_dragging().map_err(|e| e.to_string())?,
        (LABEL, "pass") => window.set_ignore_cursor_events(true).map_err(|e| e.to_string())?,
        (LABEL, "resize") => {
            let h = height.ok_or("Missing height")?;
            let width = window.inner_size().map_err(|e| e.to_string())?.width as f64
                / window.scale_factor().map_err(|e| e.to_string())?;
            let min = if h <= 48.0 { 48.0 } else { 280.0 };
            window.set_min_size(Some(tauri::LogicalSize::new(354.0, min))).map_err(|e| e.to_string())?;
            window.set_size(tauri::LogicalSize::new(width, h.max(min))).map_err(|e| e.to_string())?;
        }
        _ => return Err("Unknown inventory action".into()),
    }
    Ok(true)
}
