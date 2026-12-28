//! Offline classifier. stdin is a bounded, line-delimited protocol, stdout contains scores only.
use base64::{engine::general_purpose::STANDARD, Engine};
use ort::{session::Session, value::Tensor};
use serde::Deserialize;
use sha2::{Digest, Sha256};
use std::{
    collections::HashMap,
    error::Error,
    fs::File,
    io::{self, BufRead, Read, Write},
    path::Path,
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
    // .NET Framework can prefix redirected stdin with the UTF-8 preamble
    // when the parent console uses code page 65001. Keep base64 strict.
    let line = line.strip_prefix(b"\xef\xbb\xbf").unwrap_or(line);
    let req: Request = serde_json::from_slice(&STANDARD.decode(line)?)?;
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
    fn load() -> Result<Self> {
        let exe = std::env::current_exe()?;
        let root = exe.parent().ok_or("missing directory")?;
        #[cfg(windows)]
        let (library, hash) = (
            "onnxruntime.dll",
            "dec964ab1ee36cc9b0ae247d13b376627992fc57dec0454354017ab8fd84f1ea",
        );
        #[cfg(not(windows))]
        let (library, hash) = (
            "libonnxruntime.so",
            "13ab8084954fa4a47c777880180b90810d6020f021441395712b48a75b74c68b",
        );
        let lib = root.join(library);
        let model = Path::new("models/decision/model_quantized.onnx");
        let tokens = Path::new("models/decision/tokenizer.json");
        check(&lib, hash)?;
        check(
            model,
            "66fc00f5f29afcaff34092e1bdd20008ca3918265a82fb9695a551e510cc4ebc",
        )?;
        check(
            tokens,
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

fn serve(
    mut input: impl BufRead,
    mut out: impl Write,
    mut rank: impl FnMut(Request) -> Result<Scores>,
) -> io::Result<()> {
    let mut line = Vec::new();
    loop {
        line.clear();
        if input
            .by_ref()
            .take((LIMIT + 1) as u64)
            .read_until(b'\n', &mut line)?
            == 0
        {
            return Ok(());
        }
        let scores = if line.len() > LIMIT {
            if !line.ends_with(b"\n") {
                input.skip_until(b'\n')?;
            }
            vec![]
        } else {
            parse(line.trim_ascii_end())
                .and_then(&mut rank)
                .unwrap_or_default()
        };
        serde_json::to_writer(&mut out, &scores)?;
        out.write_all(b"\n")?;
        out.flush()?;
    }
}

fn main() -> Result<()> {
    let mut encoder = Encoder::load()?;
    serve(io::stdin().lock(), io::stdout().lock(), |q| encoder.rank(q))?;
    Ok(())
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
            assert!(parse(STANDARD.encode(json).as_bytes()).is_err());
        }
    }
    #[test]
    fn windows_utf8_preamble_and_crlf() {
        let good = STANDARD.encode(r#"{"text":"aiuto","options":[["help","aiuto","help"]]}"#);
        let input = format!("\u{feff}{good}\r\n{good}\r\n");
        let mut out = vec![];
        serve(input.as_bytes(), &mut out, |q| {
            Ok(vec![(q.options[0][0].clone(), 1.)])
        })
        .unwrap();
        assert_eq!(out, b"[[\"help\",1.0]]\n[[\"help\",1.0]]\n");
    }
    #[test]
    fn oversized_and_malformed_lines_do_not_desynchronize() {
        let good = STANDARD.encode(r#"{"text":"aiuto","options":[["help","aiuto","help"]]}"#);
        let input = format!("{}\n!\n{good}\r\n", "X".repeat(LIMIT * 4));
        let mut out = vec![];
        serve(input.as_bytes(), &mut out, |q| {
            Ok(vec![(q.options[0][0].clone(), 1.)])
        })
        .unwrap();
        assert_eq!(out, b"[]\n[]\n[[\"help\",1.0]]\n");
    }
}
