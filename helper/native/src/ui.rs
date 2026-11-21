use crate::{
    auth::Session,
    pipeline::{self, Build, Version},
    steam,
};
use eframe::egui::{self, Color32, RichText};
use serde_json::Value;
use std::{
    path::PathBuf,
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
        mpsc::{self, Receiver, Sender},
    },
    thread::JoinHandle,
    time::Duration,
};
pub enum Event {
    Log(String),
    Prompt(Value),
    PromptClosed,
    Auth(Arc<Session>),
    Prepared(Build),
    Finished(Result<(), String>),
}
pub struct App {
    steam: PathBuf,
    resources: Option<PathBuf>,
    source: Option<PathBuf>,
    source_mode: bool,
    version: Version,
    session: Option<Arc<Session>>,
    cancel: Arc<AtomicBool>,
    worker: Option<JoinHandle<()>>,
    tx: Sender<Event>,
    rx: Receiver<Event>,
    answers: Option<Sender<(String, String)>>,
    build: Option<Build>,
    prompt: Option<Value>,
    answer: String,
    log: String,
    status: String,
    steam_signed: bool,
    anisette: bool,
    icon: egui::TextureHandle,
}
impl App {
    pub fn new(cc: &eframe::CreationContext<'_>) -> Self {
        cc.egui_ctx.set_visuals(egui::Visuals::dark());
        let mut style = (*cc.egui_ctx.style()).clone();
        style.spacing.item_spacing = egui::vec2(12., 12.);
        style.spacing.button_padding = egui::vec2(16., 10.);
        style.visuals.selection.bg_fill = Color32::from_rgb(24, 105, 117);
        style.visuals.panel_fill = Color32::from_rgb(12, 19, 31);
        style.visuals.window_fill = Color32::from_rgb(20, 31, 45);
        cc.egui_ctx.set_style(style);
        let img = image::load_from_memory(include_bytes!("../../assets/icon.png"))
            .unwrap()
            .into_rgba8();
        let icon = cc.egui_ctx.load_texture(
            "lantern",
            egui::ColorImage::from_rgba_unmultiplied(
                [img.width() as usize, img.height() as usize],
                &img,
            ),
            Default::default(),
        );
        let (tx, rx) = mpsc::channel();
        let cleanup = pipeline::prune().err().map(|e| e.to_string());
        Self {
            steam: steam::default_root(),
            resources: None,
            source: None,
            source_mode: false,
            version: Version::Modern,
            session: None,
            cancel: Arc::new(AtomicBool::new(false)),
            worker: None,
            tx,
            rx,
            answers: None,
            build: None,
            prompt: None,
            answer: String::new(),
            log: cleanup.unwrap_or_default(),
            status: "Ready".into(),
            steam_signed: false,
            anisette: false,
            icon,
        }
    }
    fn busy(&self) -> bool {
        self.worker.is_some()
    }
    fn task(
        &mut self,
        f: impl FnOnce(Sender<Event>, Arc<AtomicBool>) -> anyhow::Result<()> + Send + 'static,
    ) {
        self.cancel.store(false, Ordering::Relaxed);
        let tx = self.tx.clone();
        let cancel = self.cancel.clone();
        self.status = "Working…".into();
        self.worker = Some(std::thread::spawn(move || {
            let result =
                std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| f(tx.clone(), cancel)))
                    .map_err(|_| {
                        "Operation stopped unexpectedly; temporary files will be cleaned.".into()
                    })
                    .and_then(|r| r.map_err(|e| format!("{e:#}")));
            let _ = tx.send(Event::Finished(result));
        }));
    }
    fn append(&mut self, text: &str) {
        self.log.push_str(text);
        self.log.push('\n');
        if self.log.len() > 80000 {
            let cut = self
                .log
                .char_indices()
                .find(|(i, _)| *i >= self.log.len() - 70000)
                .map(|(i, _)| i)
                .unwrap_or(0);
            self.log.drain(..cut);
        }
    }
    fn open(url: &str) {
        let _ = open::that(url);
    }
    fn choose(title: &str) -> Option<PathBuf> {
        rfd::FileDialog::new().set_title(title).pick_folder()
    }
}
impl eframe::App for App {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        ctx.request_repaint_after(Duration::from_millis(100));
        while let Ok(event) = self.rx.try_recv() {
            match event {
                Event::Log(s) => self.append(&s),
                Event::Prompt(v) => {
                    self.answer.clear();
                    self.prompt = Some(v)
                }
                Event::PromptClosed => {
                    use zeroize::Zeroize;
                    self.answer.zeroize();
                    self.prompt = None
                }
                Event::Auth(s) => {
                    self.session = Some(s);
                    self.append("Purchase verified. One desktop session per Gumroad account; sign-in expires after one hour.")
                }
                Event::Prepared(b) => {
                    self.build = Some(b);
                    self.append("Game-free IPA and clean content are ready for USB installation.")
                }
                Event::Finished(r) => {
                    if let Some(h) = self.worker.take() {
                        let _ = h.join();
                    }
                    self.answers = None;
                    self.status = match r {
                        Ok(()) => "Ready".into(),
                        Err(e) => {
                            self.append(&e);
                            "Needs attention".into()
                        }
                    }
                }
            }
        }
        egui::TopBottomPanel::bottom("footer").show(ctx, |ui| {
            ui.horizontal_wrapped(|ui| {
                ui.label(&self.status);
                if self.busy() && ui.button("Cancel").clicked() {
                    self.cancel.store(true, Ordering::Relaxed);
                }
                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    if ui.button("ⓘ About").clicked() {
                        Self::open("https://ather2d.com/info")
                    }
                    for (name, anchor) in [
                        ("Privacy", "Privacy"),
                        ("Terms", "Terms"),
                        ("Licenses", "ThirdPartyLicenses"),
                    ] {
                        if ui.small_button(name).clicked() {
                            Self::open(&format!("https://ather2d.com/info#{anchor}"));
                        }
                    }
                });
            });
        });
        egui::CentralPanel::default().show(ctx,|ui|{egui::ScrollArea::vertical().show(ui,|ui|{
   ui.horizontal(|ui|{ui.image((self.icon.id(),egui::vec2(94.,94.)));ui.vertical(|ui|{ui.label(RichText::new("ATHER2D · DESKTOP COMPANION").color(Color32::from_rgb(111,219,224)));ui.heading("Your games. Your iPhone.");ui.label("Prepare a personal tModLoader launcher, then install and transfer over USB.");});});ui.separator();
   ui.heading("Your Ather2D purchase");ui.label("Sign in through Gumroad in your browser. No shared license key is needed.");let mut disabled="Manual license keys are disabled".to_string();ui.add_enabled(false,egui::TextEdit::singleline(&mut disabled).desired_width(360.));
   let busy=self.busy();ui.add_enabled_ui(!busy,|ui|{ui.horizontal(|ui|{if ui.button(if self.session.is_some(){"Sign in again"}else{"Sign in with Gumroad"}).clicked(){self.build=None;self.session=None;self.task(|tx,cancel|{let s=Session::login(&cancel,|s|{let _=tx.send(Event::Log(s.into()));})?;let _=tx.send(Event::Auth(Arc::new(s)));Ok(())});}if self.session.is_some(){ui.colored_label(Color32::LIGHT_GREEN,"Purchase session active");if ui.button("Sign out").clicked(){self.build=None;if let Some(s)=self.session.take(){self.task(move|_,_|{s.logout();Ok(())});}}}else{if ui.link("Get Ather2D").clicked(){Self::open("https://2899384973083.gumroad.com/l/ather2d")}}});});ui.separator();
   ui.heading("1. Get your game files");ui.label("Steam handles sign-in, ownership checks and downloads. Your original folders remain unchanged.");ui.add_enabled_ui(!busy,|ui|{
    ui.horizontal(|ui|{if ui.button("Open Steam").clicked(){Self::open("steam://open/main")}if ui.button("Get Steam").clicked(){Self::open("https://store.steampowered.com/about/")}});
    ui.checkbox(&mut self.steam_signed,"I signed into the Steam account that owns Terraria.");ui.horizontal_wrapped(|ui|{if ui.add_enabled(self.steam_signed,egui::Button::new("Install Terraria in Steam")).clicked(){Self::open("steam://install/105600")}if ui.add_enabled(self.steam_signed,egui::Button::new("Get compatible files in Steam")).clicked(){ctx.copy_text("download_depot 105600 105603".into());Self::open("steam://open/console");self.append("Copied download_depot 105600 105603. Paste into Steam’s console. Wait for the depot download-complete message, then check files.");}if ui.button("Check installed files").clicked(){match steam::find(&self.steam){Ok(p)=>{self.build=None;self.resources=p;self.append(if self.resources.is_some(){"Compatible Terraria files found."}else{"Compatible macOS depot not found. Use Get compatible files in Steam."});},Err(e)=>self.append(&e.to_string())}}});
    ui.horizontal_wrapped(|ui|{if ui.button("Choose Steam folder").clicked(){if let Some(p)=Self::choose("Choose Steam folder containing steamapps"){self.steam=p;self.resources=None;self.build=None;}}if ui.button("Choose downloaded Terraria resources").clicked(){if let Some(p)=Self::choose("Choose macOS Terraria depot or Contents/Resources"){self.build=None;self.resources=steam::resources(&p);if self.resources.is_none(){self.append("Folder must contain Terraria.exe, FNA.dll and Content.");}}}});ui.small(self.steam.display().to_string());if let Some(p)=&self.resources{ui.small(format!("Ready: {}",p.display()));}
   });ui.separator();
   ui.heading("2. Prepare your launcher");ui.label("Both supported versions download directly from official tModLoader GitHub Releases into temporary storage. Saves, worlds, mods and resource packs are excluded.");ui.add_enabled_ui(!busy,|ui|{
    let old=self.version;egui::ComboBox::from_id_salt("version").selected_text(self.version.label()).show_ui(ui,|ui|{ui.selectable_value(&mut self.version,Version::Modern,Version::Modern.label());ui.selectable_value(&mut self.version,Version::Legacy,Version::Legacy.label());});if old!=self.version{self.build=None;}
    if cfg!(target_os="macos"){if ui.checkbox(&mut self.source_mode,"Compile game-free IPA from local source (Xcode/.NET required)").changed(){self.build=None;}if self.source_mode{if ui.button("Choose iOS source checkout").clicked(){self.source=Self::choose("Choose launcher source checkout");self.build=None;}if let Some(p)=&self.source{ui.small(p.display().to_string());}}}
    let allowed=self.session.is_some()&&self.resources.is_some()&&(!self.source_mode||self.source.is_some());if ui.add_enabled(allowed,egui::Button::new("Prepare launcher + game files")).clicked(){self.build=None;let s=self.session.as_ref().unwrap().clone();let v=self.version;let vanilla=self.resources.clone().unwrap();let source=if self.source_mode{self.source.clone()}else{None};self.task(move|tx,cancel|{let b=pipeline::prepare(v,vanilla,source,pipeline::resource_dir(),s,cancel,tx.clone())?;let _=tx.send(Event::Prepared(b));Ok(())});}
    if let Some(b)=&self.build{let ipa=b.ipa.clone();ui.horizontal(|ui|{if ui.button("Show game-free IPA").clicked(){if let Some(p)=ipa.parent(){let _=open::that(p);}}if ui.button("Discard staged files").clicked(){self.build=None;}});}
   });ui.separator();
   ui.heading("3. Install, then transfer");ui.label(if cfg!(target_os="linux"){"Install/start usbmuxd and iPhone udev support. Connect over USB and trust this computer."}else if cfg!(target_os="windows"){"Install Apple device drivers (iTunes/Apple Mobile Device Support). Connect over USB and trust this computer."}else{"Connect your iPhone over USB and trust this computer. Keep the iOS launcher closed during transfer."});
   ui.add_enabled_ui(!busy,|ui|{ui.checkbox(&mut self.anisette,"Use isideload’s remote anisette provider for Apple authentication.");ui.label("Apple credentials stay in the local signing process. Game content transfers separately from the game-free IPA. Staged files are deleted after success, failure or cancellation.");if ui.add_enabled(self.build.is_some()&&self.session.is_some()&&self.anisette,egui::Button::new("Sign in to Apple, install & transfer")).clicked(){let build=self.build.take().unwrap();let session=self.session.as_ref().unwrap().clone();let (atx,arx)=mpsc::channel();self.answers=Some(atx);self.task(move|tx,cancel|pipeline::install(build,pipeline::resource_dir(),session,cancel,tx,arx));}});
   ui.separator();ui.label("Activity");egui::ScrollArea::vertical().id_salt("log").max_height(210.).stick_to_bottom(true).show(ui,|ui|{ui.add(egui::Label::new(RichText::new(&self.log).monospace()).wrap());});ui.small("Ather2D is independent of Valve, Re-Logic, Apple, Gumroad and iLoader.");
  });});
        if let Some(p) = self.prompt.clone() {
            egui::Window::new(p["title"].as_str().unwrap_or("Apple sign-in"))
                .collapsible(false)
                .resizable(false)
                .anchor(egui::Align2::CENTER_CENTER, [0., 0.])
                .show(ctx, |ui| {
                    ui.label(p["message"].as_str().unwrap_or(""));
                    ui.add(
                        egui::TextEdit::singleline(&mut self.answer)
                            .password(p["secret"].as_bool().unwrap_or(true)),
                    );
                    ui.horizontal(|ui| {
                        if ui.button("Continue").clicked() {
                            if let (Some(tx), Some(id)) = (&self.answers, p["id"].as_str()) {
                                let _ = tx.send((id.into(), std::mem::take(&mut self.answer)));
                            }
                            self.prompt = None;
                        }
                        if ui.button("Cancel").clicked() {
                            use zeroize::Zeroize;
                            self.answer.zeroize();
                            self.prompt = None;
                            self.cancel.store(true, Ordering::Relaxed);
                        }
                    });
                });
        }
    }
    fn on_exit(&mut self, _gl: Option<&eframe::glow::Context>) {
        self.cancel.store(true, Ordering::Relaxed);
        if let Some(h) = self.worker.take() {
            let _ = h.join();
        }
        self.build = None;
        let _ = pipeline::prune();
    }
}
