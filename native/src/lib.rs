//! Optional offline classifier. The desktop keeps control of all actions.
use ort::{session::Session, value::Tensor};
use serde::Deserialize;
use sha2::{Digest, Sha256};
use std::{
    collections::HashMap,
    error::Error,
    fs::File,
    io,
    panic::{catch_unwind, AssertUnwindSafe},
    path::Path,
    sync::Mutex,
};
use tokenizers::Tokenizer;

type Result<T> = std::result::Result<T, Box<dyn Error + Send + Sync>>;
type Scores = Vec<(String, f32)>;
const LIMIT: usize = 16384;
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Request {
    text: String,
    options: Vec<[String; 3]>,
}

fn parse(line: &[u8]) -> Result<Request> {
    let req: Request = serde_json::from_slice(line)?;
    if req.text.trim().is_empty()
        || req.text.chars().count() > 160
        || !(1..=6).contains(&req.options.len())
    {
        return Err("invalid query".into());
    }
    for (i, [id, it, en]) in req.options.iter().enumerate() {
        if id.len() > 40
            || !id.starts_with(|c: char| c.is_ascii_lowercase())
            || !id
                .bytes()
                .all(|b| b.is_ascii_lowercase() || b == b'-' || b == b'.')
            || req.options[..i].iter().any(|e| e[0] == *id)
            || [it, en]
                .iter()
                .any(|s| s.trim().is_empty() || s.chars().count() > 128)
        {
            return Err("invalid option".into());
        }
    }
    Ok(req)
}

fn check(path: &Path, hash: &str) -> Result<()> {
    let mut sha = Sha256::new();
    io::copy(&mut File::open(path)?, &mut sha)?;
    if format!("{:x}", sha.finalize()) != hash {
        return Err("incorrect file".into());
    }
    Ok(())
}

struct Encoder {
    tokenizer: Tokenizer,
    session: Session,
    examples: HashMap<String, Vec<f32>>,
}

impl Encoder {
    fn load(root: &Path) -> Result<Self> {
        #[cfg(windows)]
        let (library, hash) = (
            "onnxruntime.dll",
            "1becbd71adbf49609d33195e29c9214969db3c3de69c81425bebe5a4b69aef97",
        );
        #[cfg(not(windows))]
        let (library, hash) = (
            "libonnxruntime.so",
            "13ab8084954fa4a47c777880180b90810d6020f021441395712b48a75b74c68b",
        );
        let lib = root.join("bin").join(library);
        let model = root.join("models/decision/model_quantized.onnx");
        let tokens = root.join("models/decision/tokenizer.json");
        check(&lib, hash)?;
        check(
            &model,
            "66fc00f5f29afcaff34092e1bdd20008ca3918265a82fb9695a551e510cc4ebc",
        )?;
        check(
            &tokens,
            "b60b6b43406a48bf3638526314f3d232d97058bc93472ff2de930d43686fa441",
        )?;
        ort::init_from(lib)?.commit();
        let tokenizer = Tokenizer::from_file(tokens)?;
        let session = Session::builder()?
            .with_intra_threads(2)
            .map_err(|e| e.to_string())?
            .with_inter_threads(1)
            .map_err(|e| e.to_string())?
            .commit_from_file(model)?;
        Ok(Self {
            tokenizer,
            session,
            examples: HashMap::new(),
        })
    }

    fn encode(&mut self, text: &str) -> Result<Vec<f32>> {
        let item = self.tokenizer.encode(text, true)?;
        let n = item.len();
        if !(1..=96).contains(&n) {
            return Err("bad length".into());
        }
        let tensor = |v: &[u32]| {
            Tensor::from_array((
                [1usize, n],
                v.iter().map(|&x| i64::from(x)).collect::<Vec<_>>(),
            ))
        };
        let outputs = self.session.run(ort::inputs! {
            "input_ids" => tensor(item.get_ids())?,
            "attention_mask" => tensor(item.get_attention_mask())?,
            "token_type_ids" => tensor(item.get_type_ids())?
        })?;
        let (shape, values) = outputs[0].try_extract_tensor::<f32>()?;
        if **shape != [1, n as i64, 384] {
            return Err("unexpected shape".into());
        }
        // One sentence per batch, no padding. Mean pool over tokens, then normalize.
        let mut v = vec![0f32; 384];
        for token in values.as_chunks::<384>().0 {
            for (dst, x) in v.iter_mut().zip(token) {
                *dst += x;
            }
        }
        for x in &mut v {
            *x /= n as f32;
        }
        let norm = v.iter().map(|x| x * x).sum::<f32>().sqrt();
        if !norm.is_finite() || norm <= 0. {
            return Err("invalid vector".into());
        }
        for x in &mut v {
            *x /= norm;
        }
        Ok(v)
    }

    fn rank(&mut self, req: Request) -> Result<Scores> {
        let query = self.encode(&req.text)?;
        let mut scores = Scores::new();
        for [id, it, en] in req.options {
            let mut best = -1f32;
            for example in [it, en] {
                // Cache catalog examples only. Never retain a query or write it to logs.
                if !self.examples.contains_key(&example) {
                    if self.examples.len() == 128 {
                        self.examples.clear();
                    }
                    let v = self.encode(&example)?;
                    self.examples.insert(example.clone(), v);
                }
                let score = self.examples[&example]
                    .iter()
                    .zip(&query)
                    .map(|(x, y)| x * y)
                    .sum::<f32>();
                if !score.is_finite() {
                    return Err("invalid score".into());
                }
                best = best.max(score.min(1.));
            }
            scores.push((id, best));
        }
        scores.sort_by(|a, b| b.1.total_cmp(&a.1));
        Ok(scores)
    }
}

static ENGINE: Mutex<Option<Encoder>> = Mutex::new(None);

fn classify(root: &[u8], request: &[u8]) -> Result<Vec<u8>> {
    let root = Path::new(std::str::from_utf8(root)?);
    if !root.is_absolute() || request.len() > LIMIT {
        return Err("invalid request".into());
    }
    let req = parse(request)?;
    let mut slot = ENGINE.lock().map_err(|_| "engine unavailable")?;
    if slot.is_none() {
        *slot = Some(Encoder::load(root)?);
    }
    let scores = slot.as_mut().ok_or("engine unavailable")?.rank(req)?;
    Ok(serde_json::to_vec(&scores)?)
}

/// Return the number of UTF-8 bytes written, or zero to abstain.
///
/// # Safety
/// Caller provides readable root/input and a disjoint writable output buffer
/// of the specified lengths for the duration of this call. No pointers escape.
#[no_mangle]
pub unsafe extern "C" fn lucy_rank(
    root: *const u8,
    root_len: usize,
    input: *const u8,
    input_len: usize,
    output: *mut u8,
    capacity: usize,
) -> usize {
    if root.is_null()
        || root_len > 131072
        || input.is_null()
        || input_len > LIMIT
        || output.is_null()
        || capacity > 2048
    {
        return 0;
    }
    catch_unwind(AssertUnwindSafe(|| {
        let root = unsafe { std::slice::from_raw_parts(root, root_len) };
        let request = unsafe { std::slice::from_raw_parts(input, input_len) };
        match classify(root, request) {
            Ok(data) if data.len() <= capacity => {
                unsafe { std::ptr::copy_nonoverlapping(data.as_ptr(), output, data.len()) };
                data.len()
            }
            _ => 0,
        }
    }))
    .unwrap_or(0)
}

#[no_mangle]
pub extern "C" fn lucy_release() {
    let _ = catch_unwind(|| {
        if let Ok(mut slot) = ENGINE.lock() {
            *slot = None;
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn rejects_invalid_commands() {
        for options in [
            r#"[]"#,
            r#"[["open1","a","b"]]"#,
            r#"[["a","a","b"],["a","c","d"]]"#,
            r#"[["open","","b"]]"#,
        ] {
            let json = format!(r#"{{"text":"help","options":{options}}}"#);
            assert!(parse(json.as_bytes()).is_err());
        }
    }
    #[test]
    fn accepts_utf8() {
        let json = r#"{"text":"dov’è","options":[["help","aiuto","help"]]}"#;
        assert_eq!(parse(json.as_bytes()).unwrap().text, "dov’è");
    }
    #[test]
    fn malformed_input_never_writes_or_loads_models() {
        let root = b"relative";
        let input = b"!";
        let mut output = [7u8; 8];
        let count = unsafe {
            lucy_rank(
                root.as_ptr(),
                root.len(),
                input.as_ptr(),
                input.len(),
                output.as_mut_ptr(),
                output.len(),
            )
        };
        assert_eq!(count, 0);
        assert_eq!(output, [7; 8]);
        lucy_release();
        lucy_release();
    }
}
