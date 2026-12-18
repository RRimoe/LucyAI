// Pure helpers of the panel, kept free of Tauri so they can be tested anywhere.
use std::{fs, io::{Read, Write}, net::{SocketAddr, TcpStream}, path::Path, time::Duration};

/// The only messages the panel may send to the desktop host.
pub fn allowed(message: &str) -> bool {
    matches!(message,
        "if_sara" | "im_nicola" | "af_heart" | "am_michael" | "mute" | "duplex" | "single" | "preview" | "stop"
        | "install" | "mode-observe" | "mode-guide" | "mode-act" | "log")
}

/// Operating mode from LUCY_MODE: "observe", "guide" (default) or "act".
pub fn mode(value: Option<&str>) -> &'static str {
    match value {
        Some("observe") => "observe",
        Some("act") => "act",
        _ => "guide",
    }
}

#[derive(serde::Serialize, Default, Debug, PartialEq)]
pub struct Llm {
    /// models/llm.json exists with a loopback url.
    pub configured: bool,
    /// Lucy starts the bundled llama-server itself (llm.json has "server").
    pub managed: bool,
    pub model: String,
    pub profile: String,
    /// GET {url}/models answered 200 just now.
    pub reachable: bool,
}

/// (port, path) of an http URL on 127.0.0.1 or localhost, with a plain path. Anything else is None.
pub fn loopback_target(url: &str) -> Option<(u16, String)> {
    let rest = url.strip_prefix("http://")?;
    let (authority, path) = match rest.find('/') {
        Some(i) => (&rest[..i], rest[i..].trim_end_matches('/')),
        None => (rest, ""),
    };
    if !path.chars().all(|c| c.is_ascii_alphanumeric() || "/._-".contains(c)) {
        return None;
    }
    let (host, port) = match authority.rsplit_once(':') {
        Some((host, port)) => (host, port.parse::<u16>().ok().filter(|p| *p > 0)?),
        None => (authority, 80),
    };
    if host != "127.0.0.1" && !host.eq_ignore_ascii_case("localhost") {
        return None;
    }
    Some((port, path.to_string()))
}

/// Raw HTTP/1.1 GET {url}/models on 127.0.0.1 with short timeouts: true on a 200 answer.
pub fn probe(url: &str, timeout: Duration) -> bool {
    let Some((port, path)) = loopback_target(url) else { return false };
    let address = SocketAddr::from(([127, 0, 0, 1], port));
    let Ok(mut stream) = TcpStream::connect_timeout(&address, timeout) else { return false };
    if stream.set_read_timeout(Some(timeout)).is_err() || stream.set_write_timeout(Some(timeout)).is_err() {
        return false;
    }
    let request = format!("GET {path}/models HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n");
    if stream.write_all(request.as_bytes()).is_err() {
        return false;
    }
    let mut head = [0u8; 16];
    let mut have = 0;
    while have < head.len() {
        match stream.read(&mut head[have..]) {
            Ok(0) | Err(_) => break,
            Ok(n) => have += n,
        }
    }
    let status = String::from_utf8_lossy(&head[..have]);
    status.starts_with("HTTP/1.1 200") || status.starts_with("HTTP/1.0 200")
}

/// Status of the optional local model. Reads only models/llm.json; probes only loopback.
pub fn llm_status(root: &Path, timeout: Duration) -> Llm {
    let Ok(text) = fs::read_to_string(root.join("models").join("llm.json")) else { return Llm::default() };
    if text.len() > 64 * 1024 {
        return Llm::default();
    }
    let Ok(serde_json::Value::Object(config)) = serde_json::from_str::<serde_json::Value>(&text) else {
        return Llm::default();
    };
    let field = |key: &str| config.get(key).and_then(|v| v.as_str()).unwrap_or("").to_string();
    let url = field("url");
    if loopback_target(&url).is_none() {
        return Llm::default();
    }
    let short = |value: String| value.chars().filter(|c| !c.is_control()).take(64).collect::<String>();
    Llm {
        configured: true,
        managed: config.contains_key("server"),
        model: short(field("model")),
        profile: short(field("profile")),
        reachable: probe(&url, timeout),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::{net::TcpListener, thread};

    #[test]
    fn only_known_events() {
        assert!(allowed("if_sara") && allowed("stop") && allowed("log"));
        assert!(allowed("mode-observe") && allowed("mode-guide") && allowed("mode-act"));
        assert!(!allowed("stop\ninstall") && !allowed("run") && !allowed("") && !allowed("mode-") && !allowed("mode-root"));
    }

    #[test]
    fn mode_defaults_to_guide() {
        assert_eq!(mode(Some("observe")), "observe");
        assert_eq!(mode(Some("act")), "act");
        assert_eq!(mode(Some("guide")), "guide");
        assert_eq!(mode(Some("ACT")), "guide");
        assert_eq!(mode(None), "guide");
    }

    #[test]
    fn loopback_only() {
        assert_eq!(loopback_target("http://127.0.0.1:8080/v1"), Some((8080, "/v1".into())));
        assert_eq!(loopback_target("http://localhost:8081/v1/"), Some((8081, "/v1".into())));
        assert_eq!(loopback_target("http://127.0.0.1/v1"), Some((80, "/v1".into())));
        for url in ["https://127.0.0.1:8080/v1", "http://10.0.0.2:8080/v1", "http://127.0.0.1.evil.com:80/v1",
                    "http://user@127.0.0.1:8080/v1", "http://127.0.0.1:0/v1", "http://127.0.0.1:99999/v1",
                    "http://127.0.0.1:8080/v1\r\nX: y", "http://127.0.0.1:8080/v 1", "", "127.0.0.1:8080"] {
            assert_eq!(loopback_target(url), None, "{url}");
        }
    }

    fn serve_once(answer: &'static str) -> (u16, thread::JoinHandle<String>) {
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let port = listener.local_addr().unwrap().port();
        let handle = thread::spawn(move || {
            let (mut socket, _) = listener.accept().unwrap();
            let mut buffer = [0u8; 512];
            let n = socket.read(&mut buffer).unwrap();
            socket.write_all(answer.as_bytes()).unwrap();
            String::from_utf8_lossy(&buffer[..n]).into_owned()
        });
        (port, handle)
    }

    #[test]
    fn probe_reads_the_status_line() {
        let (port, server) = serve_once("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n{}");
        assert!(probe(&format!("http://127.0.0.1:{port}/v1"), Duration::from_secs(2)));
        assert!(server.join().unwrap().starts_with("GET /v1/models HTTP/1.1\r\n"));
        let (port, server) = serve_once("HTTP/1.1 503 Loading\r\n\r\n");
        assert!(!probe(&format!("http://127.0.0.1:{port}/v1"), Duration::from_secs(2)));
        server.join().unwrap();
        let closed = TcpListener::bind("127.0.0.1:0").unwrap().local_addr().unwrap().port();
        assert!(!probe(&format!("http://127.0.0.1:{closed}/v1"), Duration::from_millis(300)));
    }

    #[test]
    fn llm_status_from_config() {
        let root = std::env::temp_dir().join(format!("lucy-panel-test-{}", std::process::id()));
        let models = root.join("models");
        fs::create_dir_all(&models).unwrap();
        assert_eq!(llm_status(&root, Duration::from_millis(100)), Llm::default());
        fs::write(models.join("llm.json"), r#"{"url":"http://10.0.0.1:8080/v1","model":"x"}"#).unwrap();
        assert!(!llm_status(&root, Duration::from_millis(100)).configured);
        fs::write(models.join("llm.json"), "not json").unwrap();
        assert!(!llm_status(&root, Duration::from_millis(100)).configured);
        let closed = TcpListener::bind("127.0.0.1:0").unwrap().local_addr().unwrap().port();
        fs::write(models.join("llm.json"), format!(
            r#"{{"url":"http://127.0.0.1:{closed}/v1","model":"qwen3.5-4b","server":"tools\\llama\\llama-server.exe","profile":"standard","ctx":8192}}"#)).unwrap();
        let status = llm_status(&root, Duration::from_millis(200));
        assert_eq!(status, Llm { configured: true, managed: true, model: "qwen3.5-4b".into(),
                                 profile: "standard".into(), reachable: false });
        fs::remove_dir_all(&root).unwrap();
    }
}
