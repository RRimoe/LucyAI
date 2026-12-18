// The panel has no shell or file plugin. Only these messages can reach the desktop host.
use std::{env, io::{self, Write}, path::Path, time::Duration};

mod logic;
use logic::{allowed, Llm};

#[derive(serde::Serialize)]
struct State {
    installed: bool,
    voice: String,
    duplex: bool,
    english: bool,
    mode: &'static str,
}

fn installed(root: &Path) -> bool {
    [".voice/Scripts/python.exe", "voice/worker.py", "models/ready",
     "models/silero_vad.onnx", "models/kokoro-v1.0.onnx", "models/voices-v1.0.bin",
     "models/parakeet/tokens.txt", "models/parakeet/encoder.int8.onnx",
     "models/parakeet/decoder.int8.onnx", "models/parakeet/joiner.int8.onnx"]
        .iter().all(|file| root.join(file).is_file())
}

#[tauri::command]
fn state() -> Result<State, String> {
    let root = env::current_dir().map_err(|e| e.to_string())?;
    Ok(State {
        installed: installed(&root),
        voice: env::var("LUCY_VOICE").unwrap_or_else(|_| "if_sara".into()),
        duplex: env::var("LUCY_DUPLEX").as_deref() == Ok("1"),
        english: env::var("LUCY_LANG").as_deref() == Ok("en"),
        mode: logic::mode(env::var("LUCY_MODE").ok().as_deref()),
    })
}

// Optional local model: reads models/llm.json and asks the loopback server for /models.
// Async, so the short network probe never blocks the window.
#[tauri::command]
async fn llm() -> Result<Llm, String> {
    let root = env::current_dir().map_err(|e| e.to_string())?;
    Ok(logic::llm_status(&root, Duration::from_millis(400)))
}

#[tauri::command]
fn send(message: String) -> Result<(), String> {
    if !allowed(&message) {
        return Err("Unknown command".into());
    }
    if env::var_os("LUCY_VOICE").is_none() {
        return Err("Open this panel from LucyAI.".into());
    }
    let mut pipe = io::stdout().lock();
    writeln!(pipe, "lucy:{message}").and_then(|_| pipe.flush()).map_err(|e| e.to_string())
}

fn main() {
    tauri::Builder::default()
        .invoke_handler(tauri::generate_handler![state, llm, send])
        .run(tauri::generate_context!())
        .expect("Starting LucyAI");
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn only_known_events() {
        assert!(allowed("if_sara") && allowed("stop") && allowed("mode-act") && allowed("log"));
        assert!(!allowed("stop\ninstall") && !allowed("run") && !allowed(""));
    }
    #[test]
    fn incomplete_installation_is_not_ready() {
        assert!(!installed(Path::new("missing")));
    }
}
