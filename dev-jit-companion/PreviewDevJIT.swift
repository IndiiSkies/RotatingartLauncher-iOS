import SwiftUI
import AppKit
import UniformTypeIdentifiers

struct Device: Identifiable {
    let id: String
    let name: String
    let model: String
    let transport: String
    let developer: Bool
    var label: String { "\(name) · \(model) · \(transport == "wired" ? "USB" : "Wi-Fi")" }
}

@MainActor final class Companion: ObservableObject {
    @Published var devices: [Device] = []
    @Published var selectedDevice = UserDefaults.standard.string(forKey: "device") ?? ""
    @Published var appPath: String
    @Published var state = "idle"
    @Published var message = "Connect and unlock your iPhone by USB, then enable development JIT."
    @Published var log = ""
    @Published var discovering = false
    private var session: Process?
    private var input: FileHandle?
    private var activity: NSObjectProtocol?
    private var tasks: [Process] = []

    init() {
        let bundled = Bundle.main.resourceURL!.appendingPathComponent("DeviceSupport/Preview.app").path
        let saved = UserDefaults.standard.string(forKey: "developmentApp")
        appPath = saved.flatMap { FileManager.default.fileExists(atPath: $0) ? $0 : nil } ?? bundled
    }
    var active: Bool { session?.isRunning == true }
    var canEnable: Bool { !active && !selectedDevice.isEmpty && !discovering }
    var buildLabel: String {
        if appPath == Bundle.main.resourceURL!.appendingPathComponent("DeviceSupport/Preview.app").path {
            return "Bundled Preview development symbols · v0.1.27 (48)"
        }
        return URL(fileURLWithPath: appPath).lastPathComponent
    }
    var color: Color { state == "ready" ? .green : (state == "error" || state == "paused" ? .orange : .secondary) }
    var title: String {
        switch state {
        case "ready": return "JIT enabled"
        case "connected": return "Debugger connected"
        case "connecting": return "Connecting"
        case "stopping": return "Stopping"
        case "paused": return "Game paused"
        case "error": return "Needs attention"
        default: return "Not connected"
        }
    }
    func append(_ text: String) {
        log += text + "\n"
        if log.count > 80000 { log = String(log.suffix(60000)) }
    }
    func launch(_ arguments: [String], sessionMode: Bool) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/xcrun")
        process.arguments = ["python3", "-B", "-u", Bundle.main.resourceURL!.appendingPathComponent("bridge.py").path] + arguments
        let output = Pipe(), errors = Pipe(), stdin = Pipe()
        process.standardOutput = output
        process.standardError = errors
        process.standardInput = stdin
        let lines = LineReader { [weak self] line in
            Task { @MainActor in self?.receive(line, sessionMode: sessionMode) }
        }
        output.fileHandleForReading.readabilityHandler = { handle in
            let data = handle.availableData
            if !data.isEmpty { lines.consume(data) }
        }
        errors.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            if let text = String(data: data, encoding: .utf8), !text.isEmpty {
                Task { @MainActor in self?.append(text.trimmingCharacters(in: .whitespacesAndNewlines)) }
            }
        }
        process.terminationHandler = { [weak self] ended in
            output.fileHandleForReading.readabilityHandler = nil
            errors.fileHandleForReading.readabilityHandler = nil
            Task { @MainActor in
                guard let self = self else { return }
                self.tasks.removeAll { $0 === ended }
                if sessionMode {
                    self.session = nil; self.input = nil
                    if let activity = self.activity { ProcessInfo.processInfo.endActivity(activity); self.activity = nil }
                    if self.state != "error" {
                        self.state = "ended"
                        self.message = "Session ended. Enable JIT again after reopening Preview."
                    }
                } else { self.discovering = false }
            }
        }
        do {
            try process.run()
            tasks.append(process)
            if sessionMode {
                session = process; input = stdin.fileHandleForWriting
                activity = ProcessInfo.processInfo.beginActivity(options: .userInitiatedAllowingIdleSystemSleep, reason: "Maintaining development JIT connection")
            }
        } catch {
            state = "error"; message = "Couldn’t start Xcode tools: \(error.localizedDescription)"
            discovering = false
        }
    }
    func receive(_ line: String, sessionMode: Bool) {
        guard let data = line.data(using: .utf8), let event = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { append(line); return }
        switch event["event"] as? String {
        case "devices":
            devices = (event["devices"] as? [[String: Any]] ?? []).compactMap { item in
                guard let id = item["id"] as? String, let name = item["name"] as? String else { return nil }
                return Device(id: id, name: name, model: item["model"] as? String ?? "", transport: item["transport"] as? String ?? "", developer: item["developer"] as? Bool ?? false)
            }
            if !devices.contains(where: { $0.id == selectedDevice }) { selectedDevice = devices.first?.id ?? "" }
            if devices.isEmpty { message = "No paired iOS device found. Connect by USB, unlock, and trust this Mac." }
        case "state":
            let next = event["state"] as? String ?? "error"
            // Device refresh errors must not overwrite an active JIT session.
            if sessionMode || !active { state = next; message = event["message"] as? String ?? "" }
            if let text = event["message"] as? String { append(text) }
        case "log":
            if let text = event["text"] as? String, !text.contains("RAL_COMPANION_PROBE_OK") { append(text) }
        default: break
        }
    }
    func refresh() {
        guard !discovering && !active else { return }
        discovering = true
        launch(["devices"], sessionMode: false)
    }
    func chooseBuild() {
        let panel = NSOpenPanel()
        panel.title = "Choose the matching Preview development app or IPA"
        panel.allowedContentTypes = [.applicationBundle, UTType(filenameExtension: "ipa") ?? .data]
        panel.canChooseDirectories = false; panel.canChooseFiles = true; panel.allowsMultipleSelection = false
        if panel.runModal() == .OK, let url = panel.url {
            appPath = url.path
            UserDefaults.standard.set(appPath, forKey: "developmentApp")
        }
    }
    func enable() {
        guard canEnable else { return }
        UserDefaults.standard.set(selectedDevice, forKey: "device")
        state = "connecting"; message = "Opening Preview and attaching the debugger…"; log = ""
        launch(["session", "--device", selectedDevice, "--app", appPath], sessionMode: true)
    }
    func command(_ value: String) {
        guard let data = try? JSONSerialization.data(withJSONObject: ["command": value]) else { return }
        do { try input?.write(contentsOf: data + Data([10])) }
        catch { append("Couldn’t contact the JIT session: \(error.localizedDescription)") }
    }
    @discardableResult func confirmStop() -> Bool {
        guard active else { return true }
        let alert = NSAlert()
        alert.messageText = "Stop Preview and disconnect JIT?"
        alert.informativeText = "This closes the iPhone app. Use Save & Exit in the game first to preserve your current progress. Keep the companion open while playing with development JIT."
        alert.addButton(withTitle: "Keep Connected")
        alert.addButton(withTitle: "Stop Preview")
        if alert.runModal() == .alertSecondButtonReturn {
            state = "stopping"; message = "Stopping Preview and disconnecting…"; command("stop"); return true
        }
        return false
    }
}

final class LineReader: @unchecked Sendable {
    private var buffer = Data()
    private let lock = NSLock()
    private let receive: (String) -> Void
    init(_ receive: @escaping (String) -> Void) { self.receive = receive }
    func consume(_ data: Data) {
        lock.lock(); defer { lock.unlock() }
        buffer.append(data)
        while let newline = buffer.firstIndex(of: 10) {
            let line = String(decoding: buffer[..<newline], as: UTF8.self)
            buffer.removeSubrange(...newline); receive(line)
        }
    }
}

@MainActor final class AppDelegate: NSObject, NSApplicationDelegate {
    weak var companion: Companion?
    private var quitting = false
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard let companion = companion, companion.active else { return .terminateNow }
        if quitting { return .terminateLater }
        guard companion.confirmStop() else { return .terminateCancel }
        quitting = true
        Task { @MainActor in
            while companion.active { try? await Task.sleep(nanoseconds: 200_000_000) }
            NSApplication.shared.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
}

struct ContentView: View {
    @ObservedObject var model: Companion
    var body: some View {
        VStack(alignment: .leading, spacing: 20) {
            HStack(spacing: 12) {
                Image(systemName: "bolt.fill").font(.system(size: 28)).foregroundStyle(.tint)
                VStack(alignment: .leading, spacing: 3) {
                    Text("Preview Dev JIT").font(.title2.bold())
                    Text("Development builds · USB connection recommended").font(.subheadline).foregroundStyle(.secondary)
                }
                Spacer()
                Label(model.title, systemImage: "circle.fill").font(.caption.weight(.semibold)).foregroundStyle(model.color)
                    .padding(.horizontal, 12).padding(.vertical, 8).background(model.color.opacity(0.10), in: Capsule())
            }
            GroupBox {
                VStack(alignment: .leading, spacing: 14) {
                    HStack {
                        Picker("Device", selection: $model.selectedDevice) {
                            if model.devices.isEmpty { Text("Connect an iPhone or iPad").tag("") }
                            ForEach(model.devices) { Text($0.label).tag($0.id) }
                        }.disabled(model.active)
                        Button { model.refresh() } label: { Image(systemName: "arrow.clockwise") }
                            .help("Refresh devices").disabled(model.active || model.discovering)
                    }
                    if let device = model.devices.first(where: { $0.id == model.selectedDevice }), !device.developer {
                        Text("Enable Developer Mode in iPhone Settings → Privacy & Security.").font(.caption).foregroundStyle(.orange)
                    }
                    HStack {
                        VStack(alignment: .leading, spacing: 4) {
                            Text("Development build").font(.caption).foregroundStyle(.secondary)
                            Text(model.buildLabel).font(.callout).lineLimit(2).textSelection(.enabled)
                        }
                        Spacer()
                        Button("Choose App / IPA…") { model.chooseBuild() }.disabled(model.active)
                    }
                }.padding(8)
            }
            HStack(alignment: .top, spacing: 12) {
                Image(systemName: model.state == "paused" ? "exclamationmark.triangle.fill" : "info.circle").foregroundStyle(model.color)
                Text(model.message).font(.callout).fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
                Spacer(minLength: 0)
            }.frame(minHeight: 36, alignment: .top)
            HStack {
                Button("Enable Dev JIT") { model.enable() }.buttonStyle(.borderedProminent).disabled(!model.canEnable)
                if model.state == "paused" { Button("Resume Test") { model.command("resume") } }
                Button("Stop Preview & Disconnect") { model.confirmStop() }.disabled(!model.active || model.state == "stopping")
                Spacer()
            }
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("Session log").font(.caption.weight(.semibold))
                    Spacer()
                    Button("Copy") { NSPasteboard.general.clearContents(); NSPasteboard.general.setString(model.log, forType: .string) }.buttonStyle(.link)
                }
                ScrollViewReader { proxy in
                    ScrollView {
                        Text(model.log.isEmpty ? "Connection and authorization details appear here." : model.log)
                            .font(.system(size: 11, design: .monospaced)).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                        Color.clear.frame(height: 1).id("end")
                    }.padding(10).background(.quaternary.opacity(0.35), in: RoundedRectangle(cornerRadius: 8))
                        .onChange(of: model.log) { _ in proxy.scrollTo("end", anchor: .bottom) }
                }
            }.frame(minHeight: 150)
            Text("Requires full Xcode and a matching, debugger-enabled Preview build. This companion is for development; release JIT activation will use AltServer.")
                .font(.caption).foregroundStyle(.secondary)
        }.padding(24).frame(minWidth: 680, minHeight: 560)
    }
}

@main struct PreviewDevJITApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var delegate
    @StateObject private var model = Companion()
    var body: some Scene {
        WindowGroup {
            ContentView(model: model).onAppear { delegate.companion = model; model.refresh() }
        }.defaultSize(width: 760, height: 650)
        .commands { CommandGroup(replacing: .newItem) {} }
    }
}
