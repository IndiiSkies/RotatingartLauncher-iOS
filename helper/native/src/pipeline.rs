use crate::{auth::Session, ui::Event};
use anyhow::{Context, Result, bail, ensure};
use serde_json::Value;
use sha2::{Digest, Sha256};
use std::{
    collections::HashSet,
    fs::{self, File},
    io::{BufRead, BufReader, Read, Write},
    path::{Path, PathBuf},
    process::{Command, Stdio},
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
        mpsc::{self, Receiver, Sender},
    },
    time::Duration,
};
use tempfile::TempDir;
use walkdir::WalkDir;
#[derive(Clone, Copy, PartialEq)]
pub enum Version {
    Modern,
    Legacy,
}
impl Version {
    pub fn label(self) -> &'static str {
        match self {
            Self::Modern => "tModLoader 2026.03.3.0",
            Self::Legacy => "1.3 Legacy · v0.11.8.11",
        }
    }
    fn tag(self) -> &'static str {
        match self {
            Self::Modern => "v2026.03.3.0",
            Self::Legacy => "v0.11.8.11",
        }
    }
    fn asset(self) -> &'static str {
        match self {
            Self::Modern => "tModLoader.zip",
            Self::Legacy => "tModLoader.Mac.v0.11.8.11.zip",
        }
    }
    fn folder(self) -> &'static str {
        match self {
            Self::Modern => "tModLoader",
            Self::Legacy => "tModLoader-1.3",
        }
    }
}
pub struct Build {
    pub job: TempDir,
    pub ipa: PathBuf,
    pub content: PathBuf,
    pub bundle: String,
}
pub fn data_dir() -> PathBuf {
    directories::ProjectDirs::from("com", "ather2d", "Ather2D")
        .expect("user directory")
        .data_local_dir()
        .to_path_buf()
}
pub fn resource_dir() -> PathBuf {
    let exe = std::env::current_exe().unwrap_or_default();
    let parent = exe.parent().unwrap_or(Path::new("."));
    let options = [
        parent.join("../Resources"),
        parent.join("resources"),
        parent.to_path_buf(),
    ];
    for p in options {
        if p.join("runtime/launcher-manifest.json").is_file() {
            return p;
        }
    }
    #[cfg(debug_assertions)]
    {
        Path::new(env!("CARGO_MANIFEST_DIR")).join("..")
    }
    #[cfg(not(debug_assertions))]
    {
        parent.join("resources")
    }
}
fn log(tx: &Sender<Event>, s: impl Into<String>) {
    let _ = tx.send(Event::Log(s.into()));
}
fn cancelled(cancel: &AtomicBool) -> Result<()> {
    if cancel.load(Ordering::Relaxed) {
        bail!("Operation cancelled")
    };
    Ok(())
}
pub fn hash(file: &Path) -> Result<String> {
    let mut f = File::open(file)?;
    let mut h = Sha256::new();
    let mut b = [0; 65536];
    loop {
        let n = f.read(&mut b)?;
        if n == 0 {
            break;
        };
        h.update(&b[..n]);
    }
    Ok(hex::encode(h.finalize()))
}
fn personal(name: &str) -> bool {
    let n = name.to_lowercase();
    let s = n.as_str();
    [
        "player",
        "players",
        "world",
        "worlds",
        "mods",
        "modconfigs",
        "resourcepacks",
        "resource packs",
        "save",
        "saves",
        "logs",
        "crashlogs",
        "screenshots",
        "backups",
        "favorites",
    ]
    .contains(&s)
        || ["plr", "tplr", "wld", "twld", "tmod", "map", "bak"]
            .iter()
            .any(|e| n.split('.').skip(1).any(|x| x == *e))
}
pub fn copy_clean(from: &Path, to: &Path, prepared: bool, cancel: &AtomicBool) -> Result<()> {
    ensure!(
        !fs::symlink_metadata(from)?.file_type().is_symlink(),
        "Symlink game root is unsupported"
    );
    fs::create_dir_all(to)?;
    for e in fs::read_dir(from)? {
        cancelled(cancel)?;
        let e = e?;
        let name = e.file_name();
        let name = name.to_string_lossy();
        if personal(&name) {
            continue;
        };
        let lower = name.to_lowercase();
        let ft = e.file_type()?;
        let allowed = if ft.is_dir() {
            lower == "content" || (prepared && lower == "libraries")
        } else if prepared {
            lower == ".ral-tmodloader"
                || [
                    ".dll",
                    ".exe",
                    ".config",
                    ".deps.json",
                    ".runtimeconfig.json",
                ]
                .iter()
                .any(|s| lower.ends_with(s))
        } else {
            [
                "terraria.exe",
                "terraria.exe.config",
                "fna.dll",
                "relogic.dll",
                "newtonsoft.json.dll",
                "ionic.zip.cf.dll",
                "ionic.zip.dll",
                "monogame.framework.dll",
            ]
            .contains(&lower.as_str())
        };
        if !allowed {
            if ft.is_symlink() && (lower == "content" || lower == "libraries") {
                bail!("Symlink in required game content")
            };
            continue;
        };
        ensure!(!ft.is_symlink(), "Symlink in required game content");
        if ft.is_dir() {
            copy_tree(&e.path(), &to.join(name.as_ref()), true, cancel)?
        } else {
            copy_file(&e.path(), &to.join(name.as_ref()))?;
        }
    }
    Ok(())
}
fn copy_file(from: &Path, to: &Path) -> Result<()> {
    let mut input = File::open(from)?;
    let mut output = fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(to)?;
    std::io::copy(&mut input, &mut output)?;
    ensure!(
        hash(from)? == hash(to)?,
        "Copy verification failed; original retained"
    );
    Ok(())
}
fn copy_tree(from: &Path, to: &Path, filter: bool, cancel: &AtomicBool) -> Result<()> {
    fs::create_dir_all(to)?;
    for e in fs::read_dir(from)? {
        cancelled(cancel)?;
        let e = e?;
        if filter && personal(&e.file_name().to_string_lossy()) {
            continue;
        }
        let ft = e.file_type()?;
        ensure!(!ft.is_symlink(), "Symlink in copied content");
        if ft.is_dir() {
            copy_tree(&e.path(), &to.join(e.file_name()), filter, cancel)?
        } else if ft.is_file() {
            copy_file(&e.path(), &to.join(e.file_name()))?;
        } else {
            bail!("Unsupported content entry")
        }
    }
    Ok(())
}
fn safe_entry(name: &str) -> bool {
    !name.is_empty()
        && !name.starts_with('/')
        && !name.contains(['\\', ':', '\0', '<', '>', '"', '|', '?', '*'])
        && !name.contains("//")
        && name.trim_end_matches('/').split('/').all(|p| {
            !p.is_empty()
                && p != "."
                && p != ".."
                && !p.ends_with(['.', ' '])
                && !matches!(
                    p.split('.')
                        .next()
                        .unwrap_or("")
                        .to_ascii_lowercase()
                        .as_str(),
                    "con"
                        | "prn"
                        | "aux"
                        | "nul"
                        | "com1"
                        | "com2"
                        | "com3"
                        | "com4"
                        | "com5"
                        | "com6"
                        | "com7"
                        | "com8"
                        | "com9"
                        | "lpt1"
                        | "lpt2"
                        | "lpt3"
                        | "lpt4"
                        | "lpt5"
                        | "lpt6"
                        | "lpt7"
                        | "lpt8"
                        | "lpt9"
                )
        })
}
fn archive(file: &Path) -> Result<zip::ZipArchive<File>> {
    let mut z = zip::ZipArchive::new(File::open(file)?)?;
    ensure!(z.len() < 100000, "Archive entry limit exceeded");
    let (mut seen, mut bytes) = (HashSet::new(), 0u64);
    for i in 0..z.len() {
        let f = z.by_index(i)?;
        ensure!(safe_entry(f.name()), "Unsafe archive name");
        ensure!(
            f.unix_mode().unwrap_or(0) & 0o170000 != 0o120000,
            "Symlink archive entry"
        );
        ensure!(
            seen.insert(f.name().trim_end_matches('/').to_lowercase()),
            "Duplicate archive path"
        );
        bytes = bytes
            .checked_add(f.size())
            .context("Archive size overflow")?;
        ensure!(
            bytes <= 2 * 1024 * 1024 * 1024,
            "Archive expands beyond size limit"
        );
    }
    Ok(z)
}
fn extract(file: &Path, to: &Path, cancel: &AtomicBool) -> Result<()> {
    let mut z = archive(file)?;
    for i in 0..z.len() {
        cancelled(cancel)?;
        let mut f = z.by_index(i)?;
        let output = to.join(f.enclosed_name().context("Unsafe archive path")?);
        if f.is_dir() {
            fs::create_dir_all(output)?
        } else {
            fs::create_dir_all(output.parent().unwrap())?;
            let mut out = fs::OpenOptions::new()
                .create_new(true)
                .write(true)
                .open(output)?;
            std::io::copy(&mut f, &mut out)?;
        }
    }
    Ok(())
}
fn read_ipa(file: &Path) -> Result<String> {
    let mut z = archive(file)?;
    let mut infos = vec![];
    for i in 0..z.len() {
        let f = z.by_index(i)?;
        let n = f.name();
        ensure!(
            !n.split('/').any(|p| p == "BundledGames" || {
                let n = p.to_lowercase();
                n == "terraria"
                    || n == "tmodloader"
                    || n.starts_with("terraria.")
                    || n.starts_with("tmodloader.")
            }),
            "Game content found in IPA"
        );
        let p = n.split('/').collect::<Vec<_>>();
        if p.len() == 3 && p[0] == "Payload" && p[1].ends_with(".app") && p[2] == "Info.plist" {
            infos.push(i)
        }
    }
    ensure!(infos.len() == 1, "Expected one app in IPA");
    let mut f = z.by_index(infos[0])?;
    ensure!(f.size() < 2 * 1024 * 1024, "IPA plist too large");
    let mut b = vec![];
    f.read_to_end(&mut b)?;
    let v = plist::Value::from_reader(std::io::Cursor::new(b))?;
    let id = v
        .as_dictionary()
        .and_then(|v| v.get("CFBundleIdentifier"))
        .and_then(|v| v.as_string())
        .context("IPA bundle identifier missing")?;
    ensure!(
        id.contains('.')
            && id
                .chars()
                .all(|c| c.is_ascii_alphanumeric() || c == '.' || c == '-'),
        "Invalid bundle identifier"
    );
    Ok(id.into())
}
struct ChildGuard(std::process::Child);
impl ChildGuard {
    fn terminate(&mut self) {
        #[cfg(unix)]
        unsafe {
            libc::kill(-(self.0.id() as i32), libc::SIGKILL);
        }
        let _ = self.0.kill();
        let _ = self.0.wait();
    }
}
impl std::ops::Deref for ChildGuard {
    type Target = std::process::Child;
    fn deref(&self) -> &Self::Target {
        &self.0
    }
}
impl std::ops::DerefMut for ChildGuard {
    fn deref_mut(&mut self) -> &mut Self::Target {
        &mut self.0
    }
}
impl Drop for ChildGuard {
    fn drop(&mut self) {
        if !matches!(self.0.try_wait(), Ok(Some(_))) {
            #[cfg(unix)]
            unsafe {
                libc::kill(-(self.0.id() as i32), libc::SIGKILL);
            }
            let _ = self.0.kill();
            let _ = self.0.wait();
        }
    }
}
fn configure_group(cmd: &mut Command) {
    #[cfg(unix)]
    {
        use std::os::unix::process::CommandExt;
        cmd.process_group(0);
    }
}
fn run(cmd: &mut Command, cancel: &AtomicBool, tx: &Sender<Event>) -> Result<()> {
    cmd.stdout(Stdio::piped()).stderr(Stdio::piped());
    #[cfg(target_os = "windows")]
    {
        use std::os::windows::process::CommandExt;
        cmd.creation_flags(0x08000000);
    }
    configure_group(cmd);
    let mut child = ChildGuard(
        cmd.spawn()
            .context("Unable to start preparation/build tool")?,
    );
    let mut readers = vec![];
    for pipe in [
        child
            .stdout
            .take()
            .map(|p| Box::new(p) as Box<dyn Read + Send>),
        child
            .stderr
            .take()
            .map(|p| Box::new(p) as Box<dyn Read + Send>),
    ]
    .into_iter()
    .flatten()
    {
        let tx = tx.clone();
        readers.push(std::thread::spawn(move || {
            for line in BufReader::new(pipe).lines().map_while(Result::ok) {
                log(&tx, line);
            }
        }));
    }
    let result = loop {
        if cancel.load(Ordering::Relaxed) {
            child.terminate();
            break Err(anyhow::anyhow!("Operation cancelled"));
        }
        if let Some(s) = child.try_wait()? {
            break if s.success() {
                Ok(())
            } else {
                Err(anyhow::anyhow!("Preparation/build tool exited with {s}"))
            };
        }
        std::thread::sleep(Duration::from_millis(100));
    };
    for r in readers {
        let _ = r.join();
    }
    result
}
pub fn prepare(
    v: Version,
    vanilla: PathBuf,
    source: Option<PathBuf>,
    resources: PathBuf,
    session: Arc<Session>,
    cancel: Arc<AtomicBool>,
    tx: Sender<Event>,
) -> Result<Build> {
    session.require()?;
    let runtime = resources.join("runtime");
    let manifest: Value =
        serde_json::from_slice(&fs::read(runtime.join("launcher-manifest.json"))?)?;
    ensure!(
        manifest["schema"] == 1 && manifest["gameContentInIpa"] == false,
        "Invalid runtime manifest"
    );
    ensure!(
        hash(&runtime.join("launcher.ipa"))? == manifest["ipaSha256"].as_str().unwrap_or(""),
        "IPA checksum mismatch"
    );
    ensure!(
        read_ipa(&runtime.join("launcher.ipa"))? == manifest["bundleId"].as_str().unwrap_or(""),
        "IPA bundle identity mismatch"
    );
    ensure!(
        hash(&runtime.join("preparer/PrepareTModLoader.dll"))?
            == manifest["preparerSha256"].as_str().unwrap_or(""),
        "Preparer checksum mismatch"
    );
    let rid = format!(
        "{}-{}",
        if cfg!(target_os = "macos") {
            "osx"
        } else if cfg!(target_os = "windows") {
            "win"
        } else {
            "linux"
        },
        if cfg!(target_arch = "aarch64") {
            "arm64"
        } else {
            "x64"
        }
    );
    ensure!(
        manifest["preparerRuntimeId"] == rid,
        "Install the matching platform runtime"
    );
    let host = if cfg!(target_os = "windows") {
        "PrepareTModLoader.exe"
    } else {
        "PrepareTModLoader"
    };
    ensure!(
        manifest["preparerHost"] == host
            && hash(&runtime.join("preparer").join(host))?
                == manifest["preparerHostSha256"].as_str().unwrap_or(""),
        "Preparation host integrity mismatch"
    );
    if v == Version::Modern {
        ensure!(
            hash(&vanilla.join("Terraria.exe"))?
                .eq_ignore_ascii_case(manifest["terrariaSha256"].as_str().unwrap_or("")),
            "Modern requires the pinned macOS Terraria executable. Use a supported installation or Legacy."
        );
    }
    let base = data_dir().join("personal-builds");
    fs::create_dir_all(&base)?;
    let job = tempfile::Builder::new()
        .prefix("personal-")
        .tempdir_in(base)?;
    fs::write(job.path().join(".ather-owned-job"), "ather-native")?;
    let temp = tempfile::Builder::new()
        .prefix("ather-download-")
        .tempdir()?;
    fs::write(temp.path().join(".ather-owned-temp"), "ather-native")?;
    fs::write(
        job.path().join(".ather-temp-path"),
        temp.path().to_string_lossy().as_bytes(),
    )?;
    log(
        &tx,
        "Copying clean Terraria files into temporary storage; originals stay unchanged…",
    );
    let clean = temp.path().join("Terraria");
    copy_clean(&vanilla, &clean, false, &cancel)?;
    let client = reqwest::blocking::Client::builder()
        .user_agent("Ather2D/0.2.0")
        .timeout(Duration::from_secs(30))
        .build()?;
    let release: Value = client
        .get(format!(
            "https://api.github.com/repos/tModLoader/tModLoader/releases/tags/{}",
            v.tag()
        ))
        .send()?
        .error_for_status()?
        .json()?;
    ensure!(release["tag_name"] == v.tag(), "Release tag mismatch");
    let asset = release["assets"]
        .as_array()
        .and_then(|a| a.iter().find(|a| a["name"] == v.asset()))
        .context("Supported release asset missing")?;
    let size = asset["size"].as_u64().context("Release size missing")?;
    ensure!(
        size > 0 && size <= 512 * 1024 * 1024,
        "Release exceeds size limit"
    );
    let url = format!(
        "https://github.com/tModLoader/tModLoader/releases/download/{}/{}",
        v.tag(),
        v.asset()
    );
    ensure!(
        asset["browser_download_url"] == url,
        "Unexpected release download URL"
    );
    log(
        &tx,
        format!("Downloading {} from official GitHub Releases…", v.label()),
    );
    let mut response = reqwest::blocking::Client::builder()
        .timeout(Duration::from_secs(30))
        .user_agent("Ather2D/0.2.0")
        .build()?
        .get(url)
        .send()?
        .error_for_status()?;
    let zip = temp.path().join("release.zip");
    let mut out = File::create(&zip)?;
    let mut bytes = 0u64;
    let mut buffer = [0; 65536];
    loop {
        cancelled(&cancel)?;
        let n = response.read(&mut buffer)?;
        if n == 0 {
            break;
        }
        bytes += n as u64;
        ensure!(bytes <= size, "Release download exceeded size");
        out.write_all(&buffer[..n])?;
    }
    ensure!(bytes == size, "Incomplete release download");
    drop(out);
    if let Some(digest) = asset["digest"].as_str() {
        ensure!(
            digest.eq_ignore_ascii_case(&format!("sha256:{}", hash(&zip)?)),
            "GitHub checksum mismatch"
        );
    }
    let extracted = temp.path().join("release");
    extract(&zip, &extracted, &cancel)?;
    let entry = if v == Version::Legacy {
        "tModLoader.exe"
    } else {
        "tModLoader.dll"
    };
    let roots = WalkDir::new(&extracted)
        .into_iter()
        .collect::<std::result::Result<Vec<_>, _>>()?
        .into_iter()
        .filter(|e| e.file_type().is_file() && e.file_name() == entry)
        .map(|e| e.path().parent().unwrap().to_path_buf())
        .collect::<Vec<_>>();
    ensure!(roots.len() == 1, "Unexpected release layout");
    let prepared = temp.path().join("prepared");
    log(&tx, "Preparing selected tModLoader version…");
    let mut cmd = Command::new(runtime.join("preparer").join(host));
    if v == Version::Legacy {
        cmd.arg("--legacy");
    }
    cmd.arg(&roots[0]).arg(&clean).arg(&prepared);
    run(&mut cmd, &cancel, &tx)?;
    let ipa = job.path().join("Ather2D-game-free.ipa");
    if let Some(source) = source {
        ensure!(
            !job.path()
                .canonicalize()?
                .starts_with(source.canonicalize()?),
            "Build staging must be outside the selected source folder"
        );
        ensure!(
            cfg!(target_os = "macos"),
            "Source compilation requires macOS"
        );
        ensure!(
            source.join("RotatingArtLauncher.iOS.csproj").is_file(),
            "Choose the iOS source checkout"
        );
        log(&tx, "Copying source into an isolated build directory…");
        let work = job.path().join("source");
        fs::create_dir_all(&work)?;
        for e in WalkDir::new(&source).into_iter().filter_entry(|e| {
            !e.path()
                .strip_prefix(&source)
                .unwrap_or(e.path())
                .components()
                .any(|p| {
                    [
                        ".git",
                        ".artifacts",
                        "bin",
                        "obj",
                        "helper",
                        "node_modules",
                        "dist",
                    ]
                    .contains(&p.as_os_str().to_string_lossy().as_ref())
                })
        }) {
            cancelled(&cancel)?;
            let e = e?;
            ensure!(!e.file_type().is_symlink(), "Symlink in source checkout");
            let rel = e.path().strip_prefix(&source)?;
            let out = work.join(rel);
            if e.file_type().is_dir() {
                fs::create_dir_all(out)?
            } else {
                fs::copy(e.path(), out)?;
            }
        }
        run(
            Command::new("/bin/bash")
                .arg(work.join("scripts/build-ios.sh"))
                .args([
                    "ios-arm64",
                    "-p:EnableCodeSigning=false",
                    "-p:BuildIpa=true",
                ])
                .env_remove("RAL_TERRARIA_EXE")
                .current_dir(&work),
            &cancel,
            &tx,
        )?;
        let files = WalkDir::new(work.join("bin/Release/net10.0-ios/ios-arm64"))
            .into_iter()
            .filter_map(|e| e.ok())
            .filter(|e| e.file_type().is_file() && e.path().extension().is_some_and(|x| x == "ipa"))
            .collect::<Vec<_>>();
        ensure!(files.len() == 1, "Expected one compiled IPA");
        read_ipa(files[0].path())?;
        fs::copy(files[0].path(), &ipa)?;
        fs::remove_dir_all(work)?;
    } else {
        log(&tx, "Using bundled game-free IPA.");
        fs::copy(runtime.join("launcher.ipa"), &ipa)?;
    }
    let bundle = read_ipa(&ipa)?;
    let content = job.path().join("personal-content");
    fs::create_dir_all(&content)?;
    if v == Version::Modern {
        copy_clean(&clean, &content.join("Terraria"), false, &cancel)?;
    }
    copy_clean(&prepared, &content.join(v.folder()), true, &cancel)?;
    log(
        &tx,
        "Ready to install. Download and build intermediates removed.",
    );
    Ok(Build {
        job,
        ipa,
        content,
        bundle,
    })
}
fn bridge_message(
    line: &str,
    installed: &mut bool,
    prompt: &mut Option<String>,
    tx: &Sender<Event>,
) {
    if let Ok(v) = serde_json::from_str::<Value>(&line) {
        match v["type"].as_str() {
            Some("prompt") => {
                *prompt = v["id"].as_str().map(str::to_owned);
                let _ = tx.send(Event::Prompt(v));
            }
            Some("installed") => {
                *installed = true;
                log(&tx, "Installation and content transfer complete.")
            }
            Some("status") | Some("error") => {
                if let Some(s) = v["message"].as_str() {
                    log(&tx, s)
                }
            }
            _ => {}
        }
    }
}

pub fn install(
    build: Build,
    resources: PathBuf,
    session: Arc<Session>,
    cancel: Arc<AtomicBool>,
    tx: Sender<Event>,
    answers: Receiver<(String, String)>,
) -> Result<()> {
    session.require()?;
    let temp = build.job.path().join("signer-temp");
    fs::create_dir_all(&temp)?;
    let binary = resources.join(if cfg!(target_os = "windows") {
        "ather-sideload.exe"
    } else {
        "ather-sideload"
    });
    let binary = if binary.is_file() {
        binary
    } else {
        resources.join("sideload/target/release/ather-sideload")
    };
    let mut cmd = Command::new(binary);
    cmd.arg("install")
        .arg(&build.ipa)
        .arg(&build.content)
        .arg(&build.bundle)
        .env("TMPDIR", &temp)
        .env("TEMP", &temp)
        .env("TMP", &temp)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::null());
    #[cfg(target_os = "windows")]
    {
        use std::os::windows::process::CommandExt;
        cmd.creation_flags(0x08000000);
    }
    configure_group(&mut cmd);
    let mut child = ChildGuard(cmd.spawn().context("USB signing bridge unavailable")?);
    let mut stdin = child.stdin.take().unwrap();
    let stdout = child.stdout.take().unwrap();
    let (lines_tx, lines) = mpsc::channel();
    let mut reader = Some(std::thread::spawn(move || {
        for line in BufReader::new(stdout).lines().map_while(Result::ok) {
            let _ = lines_tx.send(line);
        }
    }));
    let (mut installed, mut prompt) = (false, None::<String>);
    let result = loop {
        if cancel.load(Ordering::Relaxed) {
            child.terminate();
            break Err(anyhow::anyhow!(
                "Installation cancelled; staged files deleted"
            ));
        }
        while let Ok((id, value)) = answers.try_recv() {
            let value = zeroize::Zeroizing::new(value);
            if prompt.as_ref() == Some(&id) {
                writeln!(stdin, "{}", serde_json::json!({"id":id,"value":&*value}))?;
                stdin.flush()?;
                prompt = None;
            }
        }
        while let Ok(line) = lines.try_recv() {
            bridge_message(&line, &mut installed, &mut prompt, &tx);
        }
        if let Some(s) = child.try_wait()? {
            // The child can exit before the stdout reader gets CPU time. Join
            // it and drain the final event before deciding whether transfer won.
            if let Some(reader) = reader.take() {
                let _ = reader.join();
            }
            while let Ok(line) = lines.try_recv() {
                bridge_message(&line, &mut installed, &mut prompt, &tx);
            }
            break if s.success() && installed {
                Ok(())
            } else {
                Err(anyhow::anyhow!(
                    "Installation did not complete. Rebuild to retry; staged files deleted."
                ))
            };
        }
        std::thread::sleep(Duration::from_millis(50));
    };
    let _ = tx.send(Event::PromptClosed);
    result
}
pub fn prune() -> Result<()> {
    let base = data_dir().join("personal-builds");
    if !base.is_dir() {
        return Ok(());
    }
    for e in fs::read_dir(base)? {
        let e = e?;
        if e.file_type()?.is_dir()
            && e.file_name().to_string_lossy().starts_with("personal-")
            && fs::read_to_string(e.path().join(".ather-owned-job")).unwrap_or_default()
                == "ather-native"
        {
            if let Ok(path) = fs::read_to_string(e.path().join(".ather-temp-path")) {
                let path = PathBuf::from(path);
                let safe = path
                    .file_name()
                    .is_some_and(|n| n.to_string_lossy().starts_with("ather-download-"))
                    && path.parent().and_then(|p| p.canonicalize().ok())
                        == std::env::temp_dir().canonicalize().ok()
                    && fs::symlink_metadata(&path)
                        .is_ok_and(|m| m.is_dir() && !m.file_type().is_symlink())
                    && fs::read_to_string(path.join(".ather-owned-temp")).unwrap_or_default()
                        == "ather-native";
                if safe {
                    fs::remove_dir_all(path)?;
                }
            }
            fs::remove_dir_all(e.path())?;
        }
    }
    Ok(())
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn paths() {
        for bad in [
            "../x",
            "/x",
            "A/../../x",
            "A\\x",
            "A/con.txt",
            "a//b",
            "a/../b",
            "a/b.\",",
            "a/b ",
        ] {
            assert!(!safe_entry(bad), "{bad}")
        }
        assert!(safe_entry("Libraries/a.dll"));
    }
    #[test]
    fn clean_copy() {
        let t = tempfile::tempdir().unwrap();
        let source = t.path().join("source");
        fs::create_dir_all(source.join("Content")).unwrap();
        fs::write(source.join("Terraria.exe"), "game").unwrap();
        fs::write(source.join("Content/a.xnb"), "asset").unwrap();
        fs::write(source.join("Content/a.wld"), "save").unwrap();
        fs::create_dir_all(source.join("Mods")).unwrap();
        fs::write(source.join("Mods/x.tmod"), "mod").unwrap();
        let out = t.path().join("out");
        copy_clean(&source, &out, false, &AtomicBool::new(false)).unwrap();
        assert!(out.join("Terraria.exe").is_file());
        assert!(!out.join("Content/a.wld").exists());
        assert!(!out.join("Mods").exists());
        assert!(source.join("Mods/x.tmod").exists());
    }
}
