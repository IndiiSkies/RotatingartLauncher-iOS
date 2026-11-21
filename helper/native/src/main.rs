#![cfg_attr(target_os = "windows", windows_subsystem = "windows")]
mod auth;
mod pipeline;
mod steam;
mod ui;
fn main() -> eframe::Result {
    let _instance = {
        use fs2::FileExt;
        let dir = pipeline::data_dir();
        std::fs::create_dir_all(&dir).expect("app data directory");
        let file = std::fs::OpenOptions::new()
            .create(true)
            .read(true)
            .write(true)
            .open(dir.join("instance.lock"))
            .expect("instance lock");
        if file.try_lock_exclusive().is_err() {
            return Ok(());
        }
        file
    };
    let icon = image::load_from_memory(include_bytes!("../../assets/icon.png"))
        .expect("icon")
        .into_rgba8();
    let (width, height) = icon.dimensions();
    let options = eframe::NativeOptions {
        viewport: eframe::egui::ViewportBuilder::default()
            .with_inner_size([980., 850.])
            .with_min_inner_size([760., 620.])
            .with_icon(eframe::egui::IconData {
                rgba: icon.into_raw(),
                width,
                height,
            }),
        ..Default::default()
    };
    eframe::run_native(
        "Ather2D",
        options,
        Box::new(|cc| Ok(Box::new(ui::App::new(cc)))),
    )
}
