use anyhow::{Result, bail};
use base64::{Engine, engine::general_purpose::URL_SAFE_NO_PAD};
use rand::RngCore;
use reqwest::blocking::Client;
use serde_json::{Value, json};
use sha2::{Digest, Sha256};
use std::{
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
    },
    time::{Duration, Instant},
};
use zeroize::Zeroizing;
const BASE: &str = "https://ather2d.com/api/auth";
pub struct Session {
    token: Zeroizing<String>,
    verifier: Zeroizing<String>,
}
fn client() -> Result<Client> {
    Ok(Client::builder()
        .timeout(Duration::from_secs(20))
        .redirect(reqwest::redirect::Policy::none())
        .build()?)
}
impl Session {
    pub fn login(cancel: &Arc<AtomicBool>, status: impl Fn(&str)) -> Result<Self> {
        let mut random = [0u8; 32];
        rand::thread_rng().fill_bytes(&mut random);
        let verifier = Zeroizing::new(URL_SAFE_NO_PAD.encode(random));
        let challenge = URL_SAFE_NO_PAD.encode(Sha256::digest(verifier.as_bytes()));
        let c = client()?;
        let r = c
            .post(format!("{BASE}/start"))
            .json(&json!({"challenge":challenge}))
            .send()?;
        if !r.status().is_success() {
            bail!(
                "Purchase sign-in service is not configured or unavailable. Please try again later."
            )
        }
        let v: Value = r.json()?;
        let url = v["url"]
            .as_str()
            .ok_or_else(|| anyhow::anyhow!("Invalid sign-in response"))?;
        if !url.starts_with("https://app.gumroad.com/oauth/authorize?") {
            bail!("Unexpected sign-in destination")
        }
        open::that(url)?;
        status(
            "Finish signing into Gumroad in your browser. Use the account associated with your Ather2D purchase.",
        );
        let end = Instant::now() + Duration::from_secs(600);
        while Instant::now() < end && !cancel.load(Ordering::Relaxed) {
            std::thread::sleep(Duration::from_secs(3));
            let r = c
                .post(format!("{BASE}/poll"))
                .json(&json!({"verifier":&*verifier}))
                .send()?;
            if r.status() == reqwest::StatusCode::ACCEPTED {
                continue;
            }
            if !r.status().is_success() {
                bail!(
                    "Sign-in was declined, expired, or no active Ather2D purchase was found. Check the browser for details."
                )
            }
            let v: Value = r.json()?;
            let token = v["token"]
                .as_str()
                .ok_or_else(|| anyhow::anyhow!("Invalid purchase session"))?;
            return Ok(Self {
                token: Zeroizing::new(token.into()),
                verifier,
            });
        }
        bail!("Sign-in cancelled or timed out.")
    }
    pub fn require(&self) -> Result<()> {
        let r = client()?
            .post(format!("{BASE}/session"))
            .bearer_auth(&*self.token)
            .json(&json!({"verifier":&*self.verifier}))
            .send()?;
        if !r.status().is_success() {
            bail!("Purchase session expired or signed in on another computer. Sign in again.")
        };
        Ok(())
    }
    pub fn logout(&self) {
        if let Ok(c) = client() {
            let _ = c
                .post(format!("{BASE}/logout"))
                .bearer_auth(&*self.token)
                .json(&json!({"verifier":&*self.verifier}))
                .send();
        }
    }
}
