use crate::{Failure, status};
use idevice::afc::{AfcClient, opcode::AfcFopenMode};
use sha2::{Digest, Sha256};
use std::{path::{Path, PathBuf}, io::Read};
use tokio::io::AsyncReadExt;

// This boundary permits failure-injection tests without a phone or account.
pub trait Remote {
    async fn list(&mut self, path: &str) -> Result<Vec<String>, Failure>;
    async fn mkdir(&mut self, path: &str) -> Result<(), Failure>;
    async fn upload_verified(&mut self, local: &Path, remote: &str) -> Result<(), Failure>;
    async fn rename(&mut self, from: &str, to: &str) -> Result<(), Failure>;
}
fn document_path(path: &str) -> Result<String, Failure> {
    if !path.starts_with('/') || path.split('/').any(|p|p == ".." || p == ".") {return Err("Unsafe remote path".into());}
    Ok(format!("/Documents{}", path.trim_end_matches('/')))
}
impl Remote for AfcClient {
    async fn list(&mut self, path: &str) -> Result<Vec<String>, Failure> {Ok(self.list_dir(document_path(path)?).await?)}
    async fn mkdir(&mut self, path: &str) -> Result<(), Failure> {Ok(self.mk_dir(document_path(path)?).await?)}
    async fn rename(&mut self, from: &str, to: &str) -> Result<(), Failure> {Ok(AfcClient::rename(self, document_path(from)?, document_path(to)?).await?)}
    async fn upload_verified(&mut self, local: &Path, remote: &str) -> Result<(), Failure> {
        let remote = document_path(remote)?;
        let mut input = std::fs::File::open(local)?;
        let size = input.metadata()?.len();
        let mut expected = Sha256::new();
        let mut buffer = vec![0u8; 1024 * 1024];
        let mut file = self.open(&remote, AfcFopenMode::WrOnly).await?;
        loop {
            let count = input.read(&mut buffer)?;
            if count == 0 {break;}
            expected.update(&buffer[..count]);
            file.write_entire(&buffer[..count]).await?;
        }
        file.close().await?;
        if self.get_file_info(&remote).await?.size as u64 != size {return Err("Transferred size mismatch".into());}
        // Read back and hash in bounded chunks. A folder is never published
        // until all its files have passed this check.
        let mut actual = Sha256::new();
        let mut file = self.open(&remote, AfcFopenMode::RdOnly).await?;
        let mut remaining = size;
        while remaining > 0 {
            let request = (remaining as usize).min(buffer.len());
            let count = file.read(&mut buffer[..request]).await?;
            if count == 0 {return Err("Short read during verification".into());}
            actual.update(&buffer[..count]);
            remaining -= count as u64;
        }
        file.close().await?;
        if expected.finalize() != actual.finalize() {return Err("Transferred checksum mismatch".into());}
        Ok(())
    }
}

pub fn files(root: &Path) -> Result<Vec<(PathBuf, String, bool)>, Failure> {
    fn walk(root: &Path, relative: &Path, out: &mut Vec<(PathBuf, String, bool)>) -> Result<(), Failure> {
        for entry in std::fs::read_dir(root.join(relative))? {
            let entry = entry?;
            let name = entry.file_name().into_string().map_err(|_| "Non-UTF8 game filename")?;
            if name.contains(['/', '\\', '\0']) || name == "." || name == ".." {return Err("Unsafe game filename".into());}
            let rel = relative.join(name);
            let kind = entry.file_type()?;
            if kind.is_symlink() || (!kind.is_file() && !kind.is_dir()) {return Err("Unsupported game file type".into());}
            let remote = rel.components().map(|p|p.as_os_str().to_str().unwrap()).collect::<Vec<_>>().join("/");
            out.push((entry.path(), remote, kind.is_dir()));
            if kind.is_dir() {walk(root, &rel, out)?;}
        }
        Ok(())
    }
    if std::fs::symlink_metadata(root)?.file_type().is_symlink() {return Err("Symlink content root".into());}
    let mut out = Vec::new();
    walk(root, Path::new(""), &mut out)?;
    Ok(out)
}

pub async fn transfer(remote: &mut impl Remote, root: &Path, operation: &str) -> Result<(), Failure> {
    if operation.is_empty() || !operation.chars().all(|c| c.is_ascii_alphanumeric() || c == '-') {return Err("Invalid transfer identifier".into());}
    // Validate ALL local files before creating anything on the device.
    let names = ["Terraria", "tModLoader", "tModLoader-1.3"].into_iter().filter(|name|root.join(name).is_dir()).collect::<Vec<_>>();
    if !names.contains(&"tModLoader-1.3") && !(names.contains(&"Terraria") && names.contains(&"tModLoader")) {
        return Err("Missing prepared game directory".into());
    }
    let plans = names.into_iter().map(|name| {
        let directory = root.join(name);
        if !directory.is_dir() {return Err("Missing prepared game directory".into());}
        Ok((name, files(&directory)?))
    }).collect::<Result<Vec<_>, Failure>>()?;
    if !remote.list("/").await?.iter().any(|p|p == "Games") {remote.mkdir("/Games").await?;}
    let existing = remote.list("/Games").await?;
    let pending = plans.into_iter().filter(|(name,_)| {
        if existing.iter().any(|e|e == name) {status(&format!("Keeping existing {name} folder unchanged.")); false} else {true}
    }).collect::<Vec<_>>();
    if pending.is_empty() {return Ok(());}
    let staging = format!("/.ather-transfer-{operation}");
    if remote.list("/").await?.iter().any(|p|format!("/{p}") == staging) {return Err("Transfer staging already exists".into());}
    remote.mkdir(&staging).await?;
    let count = pending.iter().flat_map(|(_,f)|f).filter(|(_,_,dir)| !dir).count();
    let mut completed = 0;
    for (name, files) in &pending {
        remote.mkdir(&format!("{staging}/{name}")).await?;
        for (local, relative, directory) in files {
            let target = format!("{staging}/{name}/{relative}");
            if *directory {remote.mkdir(&target).await?;}
            else {
                remote.upload_verified(local, &target).await?;
                completed += 1;
                if completed == 1 || completed % 50 == 0 || completed == count {
                    status(&format!("Verified {completed} of {count} game files over USB."));
                }
            }
        }
    }
    // No files are ever copied into an existing game, mod, player or world
    // directory. Publish only fully verified folders with same-volume rename.
    for (name, _) in &pending {
        if remote.list("/Games").await?.iter().any(|p|p == name) {return Err("Destination appeared during transfer; preserved without replacement".into());}
        remote.rename(&format!("{staging}/{name}"), &format!("/Games/{name}")).await?;
    }
    // Leave the empty staging directory (or partial data after interruption).
    // Never invoke recursive deletion on a user's device.
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashSet;
    #[test]
    fn house_arrest_paths_stay_in_documents() {
        assert_eq!(document_path("/").unwrap(), "/Documents");
        assert_eq!(document_path("/Games/Terraria").unwrap(), "/Documents/Games/Terraria");
        assert!(document_path("/../Library").is_err());
    }
    struct Fake {dirs: HashSet<String>, published: Vec<String>, writes: usize, fail: bool}
    impl Remote for Fake {
        async fn list(&mut self, path: &str) -> Result<Vec<String>, Failure> {
            let prefix = if path == "/" {"/".into()} else {format!("{path}/")};
            Ok(self.dirs.iter().filter_map(|p|p.strip_prefix(&prefix)).filter(|s|!s.contains('/')).map(String::from).collect())
        }
        async fn mkdir(&mut self, path: &str) -> Result<(), Failure> {self.dirs.insert(path.into()); Ok(())}
        async fn upload_verified(&mut self, _: &Path, _: &str) -> Result<(), Failure> {
            self.writes += 1;
            if self.fail {Err("Injected USB disconnect".into())} else {Ok(())}
        }
        async fn rename(&mut self, _: &str, to: &str) -> Result<(), Failure> {self.published.push(to.into()); self.dirs.insert(to.into()); Ok(())}
    }
    fn fixture() -> PathBuf {
        let root = std::env::temp_dir().join(format!("ather-transfer-test-{}-{}", std::process::id(), crate::COUNTER.fetch_add(1,std::sync::atomic::Ordering::Relaxed)));
        for name in ["Terraria", "tModLoader"] {std::fs::create_dir_all(root.join(name)).unwrap(); std::fs::write(root.join(name).join("game.bin"), b"test").unwrap();}
        root
    }
    #[tokio::test]
    async fn disconnect_never_publishes_partial_games() {
        let root = fixture();
        let mut fake = Fake {dirs: HashSet::new(), published: vec![], writes: 0, fail: true};
        assert!(transfer(&mut fake, &root, "test").await.is_err());
        assert!(fake.published.is_empty());
        std::fs::remove_dir_all(root).unwrap();
    }
    #[tokio::test]
    async fn existing_games_are_preserved_and_missing_game_is_published() {
        let root = fixture();
        let mut fake = Fake {dirs: ["/Games", "/Games/Terraria"].into_iter().map(String::from).collect(), published: vec![], writes: 0, fail: false};
        transfer(&mut fake, &root, "test").await.unwrap();
        assert_eq!(fake.writes,1);
        assert_eq!(fake.published,vec!["/Games/tModLoader"]);
        std::fs::remove_dir_all(root).unwrap();
    }
    #[tokio::test]
    async fn legacy_uses_its_own_folder_without_replacing_modern() {
        let root = fixture();
        std::fs::rename(root.join("tModLoader"), root.join("tModLoader-1.3")).unwrap();
        std::fs::remove_dir_all(root.join("Terraria")).unwrap();
        let mut fake = Fake {dirs: ["/Games", "/Games/Terraria", "/Games/tModLoader"].into_iter().map(String::from).collect(), published: vec![], writes: 0, fail: false};
        transfer(&mut fake, &root, "legacy").await.unwrap();
        assert_eq!(fake.published,vec!["/Games/tModLoader-1.3"]);
        std::fs::remove_dir_all(root).unwrap();
    }
    #[cfg(unix)]
    #[test]
    fn symlink_escape_is_rejected_before_upload() {
        let root = fixture();
        std::os::unix::fs::symlink("/etc", root.join("Terraria/escape")).unwrap();
        assert!(files(&root.join("Terraria")).is_err());
        std::fs::remove_dir_all(root).unwrap();
    }
}
