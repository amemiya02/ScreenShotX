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
    /// Start at login is kept by the system, not in the settings file.
    @Published var launchAtLogin = LoginItem.isEnabled
    @Published var loginItemError: String?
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
            generalTab.tabItem { Label("General", systemImage: "gearshape") }
            captureTab.tabItem { Label("Capture", systemImage: "viewfinder") }
            pinTab.tabItem { Label("Pins", systemImage: "pin") }
            outputTab.tabItem { Label("Output", systemImage: "square.and.arrow.down") }
            hotkeyTab.tabItem { Label("Hotkeys", systemImage: "keyboard") }
        }
        .frame(width: 540, height: 480)
        .padding(12)
    }

    private static let cornerCommands: [(title: String, line: String)] = [
        ("Nothing", ""), ("Capture", "capture"), ("Capture and copy the screen", "capture --screen -o clipboard"),
        ("Pin from the clipboard", "pin"), ("Hide / show all pins", "toggle-pins"),
        ("Switch pin group", "group next"), ("Whiteboard", "whiteboard"),
    ]

    private var generalTab: some View {
        Form {
            Section("Start-up") {
                Toggle(
                    "Open ScreenShotX at login",
                    isOn: Binding(
                        get: { model.launchAtLogin },
                        set: { wanted in
                            model.loginItemError = LoginItem.setEnabled(wanted)
                            model.launchAtLogin = LoginItem.isEnabled
                        }))
                if let error = model.loginItemError {
                    Text(error).font(.caption).foregroundStyle(.red)
                }
                Toggle("Look for a newer version once a day", isOn: $model.settings.checkForUpdates)
            }
            Section("Data") {
                Toggle("Keep pins across restarts", isOn: $model.settings.autoBackup)
                Stepper(
                    "Captures kept in the history: \(model.settings.maxHistoryRecords)",
                    value: $model.settings.maxHistoryRecords, in: 0...200)
                Text("Captures and pins are stored only on this Mac, in ~/Library/Application Support/ScreenShotX.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section("Hot corners") {
                Toggle("Run a command when the pointer rests in a corner", isOn: $model.settings.hotCornersEnabled)
                ForEach(ScreenCorner.allCases, id: \.rawValue) { corner in
                    Picker(Self.cornerTitle(corner), selection: cornerBinding(corner)) {
                        ForEach(cornerChoices(for: corner), id: \.line) { Text($0.title).tag($0.line) }
                    }
                    .disabled(!model.settings.hotCornersEnabled)
                }
            }
        }
        .formStyle(.grouped)
    }

    private static func cornerTitle(_ corner: ScreenCorner) -> String {
        switch corner {
        case .topLeft: return "Top left"
        case .topRight: return "Top right"
        case .bottomLeft: return "Bottom left"
        case .bottomRight: return "Bottom right"
        }
    }

    private func cornerBinding(_ corner: ScreenCorner) -> Binding<String> {
        Binding(
            get: { model.settings.hotCorners[corner.rawValue] ?? "" },
            set: { model.settings.hotCorners[corner.rawValue] = $0.isEmpty ? nil : $0 })
    }

    /// The presets, plus whatever command was typed into the settings file.
    private func cornerChoices(for corner: ScreenCorner) -> [(title: String, line: String)] {
        let current = model.settings.hotCorners[corner.rawValue] ?? ""
        if Self.cornerCommands.contains(where: { $0.line == current }) { return Self.cornerCommands }
        return Self.cornerCommands + [(current, current)]
    }

    private var captureTab: some View {
        Form {
            Section("Detection") {
                Toggle("Detect windows under the pointer", isOn: $model.settings.detectWindows)
                Toggle("Detect interface elements (needs the Accessibility permission)", isOn: $model.settings.detectElements)
                Text("Tab switches between the two during a capture.").font(.caption).foregroundStyle(.secondary)
                Toggle("Show the captured mouse pointer", isOn: $model.settings.captureCursor)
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
                ForEach(ColorFormat.allCases, id: \.rawValue) { format in
                    Toggle(
                        Self.formatTitle(format),
                        isOn: Binding(
                            get: { model.settings.colorFormats.contains(format) },
                            set: { on in
                                var formats = model.settings.colorFormats.filter { $0 != format }
                                if on { formats.append(format) }
                                // At least one format must stay.
                                if !formats.isEmpty {
                                    model.settings.colorFormats = ColorFormat.allCases.filter(formats.contains)
                                }
                            }))
                }
                Toggle("HEX in uppercase", isOn: $model.settings.uppercaseHex)
                Toggle("Copy HEX without '#'", isOn: $model.settings.omitHexHash)
            }
        }
        .formStyle(.grouped)
    }

    private static func formatTitle(_ format: ColorFormat) -> String {
        switch format {
        case .rgb: return "RGB (0–255)"
        case .rgbFloat: return "RGB (0–1)"
        case .hex: return "HEX"
        case .hsv: return "HSV"
        case .hsl: return "HSL"
        case .hsi: return "HSI"
        }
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
                Toggle("Flash the pins when switching groups", isOn: $model.settings.pinFlashOnGroupSwitch)
                Toggle("Keep the pin when an image is dropped on it", isOn: $model.settings.pinKeepOriginalOnDrop)
                Stepper(
                    "Thumbnail size: \(model.settings.thumbnailSize) pt", value: $model.settings.thumbnailSize,
                    in: 10...500, step: 10)
                Stepper(
                    "Snap distance (⇧ drag): \(model.settings.pinSnapDistance) pt",
                    value: $model.settings.pinSnapDistance, in: 0...200, step: 5)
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
                Stepper(
                    "Font size: \(Int(model.settings.textPinFontSize)) pt", value: $model.settings.textPinFontSize,
                    in: 6...72)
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
                Toggle("Show a notification with the saved path", isOn: $model.settings.quickSaveNotification)
                Toggle("Play a sound", isOn: $model.settings.playSoundOnQuickSave)
            }
            Section("Clipboard") {
                Toggle("Play a sound when a capture is copied", isOn: $model.settings.playSoundOnCopy)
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
                hotkeyRow("Custom capture", .customCapture)
                hotkeyRow("Pin", .pin)
                hotkeyRow("Hide / show all pins", .togglePins)
                hotkeyRow("Switch to another pin group", .switchGroup)
                hotkeyRow("Toggle click-through", .toggleClickThrough)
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
