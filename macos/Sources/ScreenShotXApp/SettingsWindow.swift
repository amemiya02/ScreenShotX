import AppKit
import ScreenShotXCore
import SwiftUI

/// Holds the settings being edited and reports every change.
final class SettingsModel: ObservableObject {
    @Published var settings: AppSettings {
        didSet { if settings != oldValue { onChange(settings) } }
    }
    /// Hotkey actions the system refused to register, shown next to the field.
    @Published var failedHotkeys: Set<String> = []
    private let onChange: (AppSettings) -> Void

    init(settings: AppSettings, onChange: @escaping (AppSettings) -> Void) {
        self.settings = settings
        self.onChange = onChange
    }
}

/// The settings window (spec 05, 5.1). Changes apply immediately; there is no
/// OK or Apply button.
final class SettingsWindowController {
    private var window: NSWindow?
    private(set) var model: SettingsModel?

    func show(settings: AppSettings, failedHotkeys: [HotkeyAction], onChange: @escaping (AppSettings) -> Void) {
        if let window {
            model?.failedHotkeys = Set(failedHotkeys.map(\.rawValue))
            NSApp.activate(ignoringOtherApps: true)
            window.makeKeyAndOrderFront(nil)
            return
        }
        let model = SettingsModel(settings: settings, onChange: onChange)
        model.failedHotkeys = Set(failedHotkeys.map(\.rawValue))
        self.model = model
        let hosting = NSHostingController(rootView: SettingsView(model: model))
        let window = NSWindow(contentViewController: hosting)
        window.title = "ScreenShotX Settings"
        window.styleMask = [.titled, .closable, .miniaturizable]
        window.isReleasedWhenClosed = false
        window.center()
        self.window = window
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    func update(failedHotkeys: [HotkeyAction]) {
        model?.failedHotkeys = Set(failedHotkeys.map(\.rawValue))
    }
}

private struct SettingsView: View {
    @ObservedObject var model: SettingsModel

    var body: some View {
        TabView {
            captureTab.tabItem { Label("Capture", systemImage: "viewfinder") }
            pinTab.tabItem { Label("Pins", systemImage: "pin") }
            outputTab.tabItem { Label("Output", systemImage: "square.and.arrow.down") }
            hotkeyTab.tabItem { Label("Hotkeys", systemImage: "keyboard") }
        }
        .frame(width: 520, height: 430)
        .padding(12)
    }

    private var captureTab: some View {
        Form {
            Section("Detection") {
                Toggle("Detect windows under the pointer", isOn: $model.settings.detectWindows)
                Toggle("Capture the mouse pointer", isOn: $model.settings.captureCursor)
            }
            Section("Behavior") {
                Toggle("Cancel the capture when another app becomes active", isOn: $model.settings.cancelOnDeactivate)
                Stepper(
                    "Remembered regions: \(model.settings.maxHistoryAreas)", value: $model.settings.maxHistoryAreas,
                    in: 1...100)
            }
            Section("Appearance") {
                Stepper(
                    "Selection border: \(Int(model.settings.selectionBorderWidth)) pt",
                    value: $model.settings.selectionBorderWidth, in: 1...10)
                Toggle("Show handles on the selection", isOn: $model.settings.showAnchors)
                Toggle("Show key tips", isOn: $model.settings.showKeyTips)
            }
            Section("Color values") {
                Toggle("HEX in uppercase", isOn: $model.settings.uppercaseHex)
                Toggle("Copy HEX without '#'", isOn: $model.settings.omitHexHash)
            }
        }
        .formStyle(.grouped)
    }

    private var pinTab: some View {
        Form {
            Section("New pins") {
                Toggle("Window shadow", isOn: $model.settings.pinShadow)
                Toggle("Smooth scaling", isOn: $model.settings.pinSmoothScaling)
                Toggle("Take keyboard focus", isOn: $model.settings.pinActivateOnCreate)
                Toggle("Place a captured pin where it was captured", isOn: $model.settings.pinUseCapturePosition)
                Stepper(
                    "Default opacity: \(model.settings.pinDefaultOpacity)%", value: $model.settings.pinDefaultOpacity,
                    in: 10...100, step: 10)
            }
            Section("Behavior") {
                Toggle("Zoom at the pointer", isOn: $model.settings.pinZoomAtPointer)
                Toggle("Show pins on all desktops", isOn: $model.settings.pinOnAllSpaces)
                Toggle("Keep pins across restarts", isOn: $model.settings.autoBackup)
                Stepper(
                    "Closed pins that can be brought back: \(model.settings.maxRecoverableClosedPins)",
                    value: $model.settings.maxRecoverableClosedPins, in: 0...100)
            }
            Section("Text") {
                Toggle("Pin text as an image", isOn: $model.settings.textToImage)
                Toggle("Never pin file paths", isOn: $model.settings.neverPinFilePaths)
                Stepper(
                    "Maximum width: \(model.settings.textPinMaxWidth) pt", value: $model.settings.textPinMaxWidth,
                    in: 100...4000, step: 50)
                Stepper("Margin: \(model.settings.textPinMargin) pt", value: $model.settings.textPinMargin, in: 0...100)
            }
        }
        .formStyle(.grouped)
    }

    private var outputTab: some View {
        Form {
            Section("File name") {
                TextField("Template", text: $model.settings.fileNameTemplate)
                LabeledContent(
                    "Preview", value: FileNameTemplate(model.settings.fileNameTemplate).render(date: Date(), windowTitle: "Window"))
                Text("Use $…$ for a date pattern, e.g. $yyyy-MM-dd_HH-mm-ss$, and %title% for the window title.")
                    .font(.caption).foregroundStyle(.secondary)
                Toggle("Remember the last used image format", isOn: $model.settings.rememberLastExtension)
            }
            Section("Quick save") {
                folderRow("Folder", path: $model.settings.quickSaveFolder)
            }
            Section("Auto save") {
                Toggle("Save every successful capture", isOn: $model.settings.autoSave)
                folderRow("Folder", path: $model.settings.autoSaveFolder).disabled(!model.settings.autoSave)
            }
            Section("JPEG quality") {
                Stepper(
                    model.settings.imageQuality < 0 ? "Automatic" : "\(model.settings.imageQuality)",
                    value: $model.settings.imageQuality, in: -1...100)
                Text("−1 lets ScreenShotX decide. Applies to saved files only, not to the clipboard.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }

    private func folderRow(_ title: String, path: Binding<String>) -> some View {
        HStack {
            Text(title)
            Spacer()
            Text(path.wrappedValue).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
            Button("Choose…") {
                let panel = NSOpenPanel()
                panel.canChooseDirectories = true
                panel.canChooseFiles = false
                panel.canCreateDirectories = true
                panel.directoryURL = Output.expand(path.wrappedValue)
                if panel.runModal() == .OK, let url = panel.url {
                    path.wrappedValue = (url.path as NSString).abbreviatingWithTildeInPath
                }
            }
        }
    }

    private var hotkeyTab: some View {
        Form {
            Section("Global hotkeys") {
                Toggle("Enable global hotkeys", isOn: $model.settings.hotkeysEnabled)
                hotkeyRow("Capture", .capture)
                hotkeyRow("Capture and copy", .captureAndCopy)
                hotkeyRow("Pin", .pin)
                hotkeyRow("Hide / show all pins", .togglePins)
            }
            Section {
                Toggle("Allow single keys as global hotkeys", isOn: $model.settings.allowSimpleHotkeys)
                Text(
                    "Click a field and press the new shortcut. Delete clears it, Esc cancels. "
                        + "A shortcut marked unavailable is already taken by the system or another app."
                ).font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }

    private func hotkeyRow(_ title: String, _ action: HotkeyAction) -> some View {
        HStack {
            Text(title)
            Spacer()
            if model.failedHotkeys.contains(action.rawValue), model.settings.hotkeys[action.rawValue] != nil {
                Text("unavailable").font(.caption).foregroundStyle(.red)
            }
            HotkeyField(
                combo: Binding(
                    get: { model.settings.hotkeys[action.rawValue] },
                    set: { model.settings.hotkeys[action.rawValue] = $0 }),
                allowSimple: model.settings.allowSimpleHotkeys)
        }
    }
}

/// A field that records the next key press as a shortcut.
private struct HotkeyField: View {
    @Binding var combo: KeyCombo?
    let allowSimple: Bool
    @State private var recording = false
    @State private var monitor: Any?
    @State private var rejected = false

    var body: some View {
        Button(action: toggle) {
            Text(recording ? (rejected ? "Add a modifier" : "Press shortcut…") : (combo?.displayString ?? "None"))
                .frame(minWidth: 110)
        }
        .overlay(RoundedRectangle(cornerRadius: 6).stroke(recording ? Color.accentColor : .clear, lineWidth: 2))
        .onDisappear(perform: stop)
    }

    private func toggle() {
        if recording { stop() } else { start() }
    }

    private func start() {
        recording = true
        rejected = false
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            let modifiers = KeyModifiers(event.modifierFlags)
            if event.keyCode == KeyCode.escape && modifiers.isEmpty {
                stop()
                return nil
            }
            if event.keyCode == KeyCode.delete && modifiers.isEmpty {
                combo = nil
                stop()
                return nil
            }
            let candidate = KeyCombo(keyCode: event.keyCode, modifiers: modifiers)
            if candidate.isSimple && !allowSimple {
                rejected = true
                return nil
            }
            combo = candidate
            stop()
            return nil
        }
    }

    private func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        recording = false
    }
}
