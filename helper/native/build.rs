fn main() {
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("windows") {
        winresource::WindowsResource::new()
            .set_icon("icon.ico")
            .set("ProductName", "Ather2D")
            .set("FileDescription", "Ather2D desktop companion")
            .set("LegalCopyright", "GPL-3.0-only")
            .compile()
            .expect("Windows executable resources");
    }
}
