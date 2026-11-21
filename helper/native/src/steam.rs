use anyhow::{Context, Result, bail};
use serde_json::{Map, Value};
use std::{
    collections::BTreeSet,
    fs,
    path::{Path, PathBuf},
};

pub fn parse_vdf(text: &str) -> Result<Value> {
    let mut tokens = Vec::new();
    let mut chars = text.chars().peekable();
    while let Some(c) = chars.next() {
        match c {
            '"' => {
                let mut s = String::new();
                let mut closed = false;
                while let Some(c) = chars.next() {
                    if c == '"' {
                        closed = true;
                        break;
                    }
                    if c == '\\' {
                        let n = chars.next().context("Incomplete Steam escape")?;
                        s.push(n);
                    } else {
                        s.push(c)
                    }
                }
                if !closed {
                    bail!("Incomplete Steam string")
                };
                tokens.push(s)
            }
            '{' | '}' => tokens.push(c.to_string()),
            _ => {}
        }
    }
    fn object(t: &[String], i: &mut usize, nested: bool) -> Result<Value> {
        let mut o = Map::new();
        while *i < t.len() {
            let k = t[*i].clone();
            *i += 1;
            if k == "}" {
                if nested {
                    return Ok(Value::Object(o));
                }
                bail!("Invalid Steam manifest")
            };
            if k == "{" || *i >= t.len() {
                bail!("Invalid Steam manifest")
            };
            let v = t[*i].clone();
            *i += 1;
            let v = if v == "{" {
                object(t, i, true)?
            } else if v == "}" {
                bail!("Invalid Steam manifest")
            } else {
                Value::String(v)
            };
            o.insert(k, v);
        }
        if nested {
            bail!("Incomplete Steam manifest")
        };
        Ok(Value::Object(o))
    }
    object(&tokens, &mut 0, false)
}
pub fn default_root() -> PathBuf {
    let home = directories::BaseDirs::new()
        .map(|d| d.home_dir().to_path_buf())
        .unwrap_or_default();
    let candidates = if cfg!(target_os = "windows") {
        vec![
            PathBuf::from(
                std::env::var_os("ProgramFiles(x86)").unwrap_or("C:\\Program Files (x86)".into()),
            )
            .join("Steam"),
            PathBuf::from("C:\\Program Files\\Steam"),
        ]
    } else if cfg!(target_os = "macos") {
        vec![home.join("Library/Application Support/Steam")]
    } else {
        [
            ".local/share/Steam",
            ".steam/steam",
            ".steam/root",
            ".var/app/com.valvesoftware.Steam/.local/share/Steam",
        ]
        .map(|s| home.join(s))
        .to_vec()
    };
    candidates
        .iter()
        .find(|p| p.join("steamapps").is_dir())
        .cloned()
        .unwrap_or_else(|| candidates[0].clone())
}
pub fn resources(dir: &Path) -> Option<PathBuf> {
    [
        dir.join("Terraria.app/Contents/Resources"),
        dir.to_path_buf(),
    ]
    .into_iter()
    .find(|p| {
        p.join("Terraria.exe").is_file()
            && p.join("FNA.dll").is_file()
            && p.join("Content").is_dir()
    })
}
pub fn find(root: &Path) -> Result<Option<PathBuf>> {
    let mut roots = BTreeSet::from([root.to_path_buf()]);
    if let Ok(text) = fs::read_to_string(root.join("steamapps/libraryfolders.vdf")) {
        if let Some(m) = parse_vdf(&text)?["libraryfolders"].as_object() {
            for v in m.values() {
                if let Some(p) = v["path"].as_str() {
                    roots.insert(PathBuf::from(p));
                }
            }
        }
    }
    for root in roots {
        if let Some(p) = resources(&root.join("steamapps/content/app_105600/depot_105603")) {
            return Ok(Some(p));
        }
        if let Ok(text) = fs::read_to_string(root.join("steamapps/appmanifest_105600.acf")) {
            let v = parse_vdf(&text)?;
            let s = &v["AppState"];
            if s["appid"] != "105600" || s["StateFlags"] != "4" {
                continue;
            }
            if let Some(name) = s["installdir"].as_str() {
                let common = fs::canonicalize(root.join("steamapps/common"))?;
                let path = fs::canonicalize(common.join(name))?;
                if !path.starts_with(&common) || path == common {
                    bail!("Unsafe Steam install path")
                };
                if let Some(p) = resources(&path) {
                    return Ok(Some(p));
                }
            }
        }
    }
    Ok(None)
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn vdf() {
        assert_eq!(
            parse_vdf("\"libraryfolders\" { \"0\" { \"path\" \"C:\\\\Steam\" } }").unwrap()["libraryfolders"]
                ["0"]["path"],
            "C:\\Steam"
        );
        assert!(parse_vdf("\"x\" {").is_err());
    }
}
