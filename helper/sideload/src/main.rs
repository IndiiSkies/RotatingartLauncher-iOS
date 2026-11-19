// Integration follows isideload's MIT-licensed minimal example, pinned in Cargo.toml.
// Copyright (c) 2025 nab138. See ../../THIRD_PARTY_NOTICES.md.
use idevice::usbmuxd::{UsbmuxdAddr, UsbmuxdConnection};
use isideload::{
    anisette::remote_v3::RemoteV3AnisetteProvider,
    auth::apple_account::{AppleAccount, TwoFactorCallbackParams, TwoFactorCallbackResponse},
    dev::{certificates::DevelopmentCertificate, developer_session::DeveloperSession, teams::DeveloperTeam},
    sideload::{SideloaderBuilder, TeamSelection, builder::MaxCertsBehavior},
    util::{callbacks::ExtensionsBehaviorCallbackBox, keyring_storage::KeyringStorage},
};
use serde_json::{json, Value};
use std::{io::{self, Write}, path::PathBuf, sync::atomic::{AtomicU64, Ordering}};
use zeroize::Zeroizing;
type Failure = Box<dyn std::error::Error>;
static COUNTER: AtomicU64 = AtomicU64::new(1);

fn emit(value: Value) { println!("{value}"); let _ = io::stdout().flush(); }
fn prompt(title: &str, message: &str, secret: bool) -> Result<String, Failure> {
    let id = COUNTER.fetch_add(1, Ordering::Relaxed).to_string();
    emit(json!({"type":"prompt", "id":id, "title":title, "message":message, "secret":secret}));
    let mut line = Zeroizing::new(String::new());
    if io::stdin().read_line(&mut line)? == 0 { return Err("Authentication cancelled".into()); }
    let response: Value = serde_json::from_str(&line)?;
    if response["id"] != id { return Err("Unexpected response".into()); }
    Ok(response["value"].as_str().ok_or("Missing response")?.to_string())
}
fn status(message: &str) { emit(json!({"type":"status", "message":message})); }

#[tokio::main]
async fn main() {
    if let Err(error) = execute().await {
        // Don't expose upstream errors containing HTTP bodies or account data.
        let _ = error;
        emit(json!({"type":"error", "message":"Apple signing or device installation failed. Check credentials, device trust, account limits and network access."}));
        std::process::exit(1);
    }
}
async fn execute() -> Result<(), Failure> {
    rustls::crypto::ring::default_provider().install_default().map_err(|_| "TLS initialization failed")?;
    isideload::init().map_err(|_| "Error reporting initialization failed")?;
    let ipa = PathBuf::from(std::env::args().nth(1).ok_or("Missing IPA")?);
    if !ipa.is_file() || ipa.extension().and_then(|e| e.to_str()) != Some("ipa") {return Err("Invalid IPA".into());}
    status("Looking for a connected iPhone. Unlock it and accept Trust This Computer.");
    let mut usb = UsbmuxdConnection::default().await?;
    let devices = usb.get_devices().await?;
    if devices.is_empty() {status("No USB devices found. Connect, unlock and trust your iPhone."); return Err("No device".into());}
    let selected = if devices.len() == 1 {0} else {
        let choices = devices.iter().enumerate().map(|(i, d)| format!("{}: {:?}", i + 1, d)).collect::<Vec<_>>().join("\n");
        let n = prompt("Choose iPhone", &choices, false)?.parse::<usize>()?;
        if n == 0 || n > devices.len() {return Err("Invalid device".into());} n - 1
    };
    let provider = devices[selected].to_provider(UsbmuxdAddr::from_env_var()?, "ather-helper");
    let apple_id = prompt("Apple Account", "Enter the Apple Account email used to sign your personal IPA.", false)?;
    let password = Zeroizing::new(prompt("Apple password", "Enter your Apple Account password. It is not saved by this helper.", true)?);
    let two_factor = async |params: TwoFactorCallbackParams| {
        let numbers = params.numbers.iter().map(|n| format!("p{}: {}", n.id, n.number_with_dial_code)).collect::<Vec<_>>().join("\n");
        let message = format!("Enter the verification code, d to send to trusted devices, r to resend, or a phone selection below.\n{numbers}");
        let response = prompt("Apple verification", &message, true).map_err(|_| root_error())?;
        if response == "d" {return Ok(TwoFactorCallbackResponse::SendToDevices);}
        if response == "r" && !params.unknown {return Ok(TwoFactorCallbackResponse::ResendCode);}
        if let Some(number) = response.strip_prefix('p').and_then(|s| s.parse::<u32>().ok()) {
            if params.numbers.iter().any(|n| n.id == number) {return Ok(TwoFactorCallbackResponse::SendSms(number));}
        }
        Ok(TwoFactorCallbackResponse::SubmitCode(response))
    };
    status("Authenticating with Apple using isideload's remote anisette provider…");
    let mut account = AppleAccount::builder(&apple_id)
        .anisette_provider(RemoteV3AnisetteProvider::default().map_err(|_| "Anisette initialization failed")?.set_serial_number("2".to_string()))
        .login(&password, two_factor).await.map_err(|_| "Apple authentication failed")?;
    drop(password);
    let session = DeveloperSession::from_account(&mut account).await.map_err(|_| "Developer session failed")?;
    let team_prompt = |teams: &Vec<DeveloperTeam>| {
        if teams.len() == 1 {return Some(teams[0].team_id.clone());}
        let text = teams.iter().enumerate().map(|(i,t)| format!("{}: {} ({})",i+1,t.name.as_deref().unwrap_or("Unnamed"),t.team_id)).collect::<Vec<_>>().join("\n");
        let index = prompt("Choose signing team", &text, false).ok()?.parse::<usize>().ok()?.checked_sub(1)?;
        teams.get(index).map(|t| t.team_id.clone())
    };
    let certificate_prompt = async |certs: Vec<DevelopmentCertificate>| {
        let choices = certs.iter().enumerate().map(|(i,c)| format!("{}: {}",i+1,c.name.as_deref().unwrap_or("Unnamed"))).collect::<Vec<_>>().join("\n");
        let text = format!("Apple's certificate limit was reached. Revoking a certificate can stop other sideloaded apps working. Enter comma-separated certificate numbers to revoke, or cancel the operation.\n{choices}");
        let input = prompt("Certificate revocation approval", &text, false).map_err(|_| root_error())?;
        let mut serials = Vec::new();
        for token in input.split(',') {
            let index = token.trim().parse::<usize>().ok().and_then(|n|n.checked_sub(1));
            let Some(cert) = index.and_then(|i|certs.get(i)) else {return Ok(None);};
            let Some(serial) = &cert.serial_number else {return Ok(None);};
            serials.push(serial.clone());
        }
        Ok(Some(serials))
    };
    let mut sideloader = SideloaderBuilder::<_, ExtensionsBehaviorCallbackBox>::new(session, apple_id)
        .team_selection(TeamSelection::PromptOnce(team_prompt))
        .max_certs_behavior(MaxCertsBehavior::Prompt(certificate_prompt))
        .storage(Box::new(KeyringStorage::new("ather-helper".to_string())))
        .machine_name("Ather Helper".to_string()).build();
    status("Signing the merged IPA and installing it on your selected device…");
    sideloader.install_app(&provider, ipa, true, None::<fn(f32) -> std::future::Ready<()>>, None).await.map_err(|_| "Installation failed")?;
    emit(json!({"type":"installed"}));
    Ok(())
}
// Callback errors use isideload's rootcause error type; inference keeps that
// implementation detail out of the desktop JSON protocol.
fn root_error() -> rootcause::Report {rootcause::report!("Authentication cancelled")}
