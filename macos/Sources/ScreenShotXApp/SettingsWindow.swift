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
        // SwiftUI fills in the window's toolbar and title from the view.
        hosting.sceneBridgingOptions = [.toolbars, .title]
        let window = NSWindow(contentViewController: hosting)
        window.title = L("ScreenShotX Settings")
        window.styleMask = [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
        window.toolbarStyle = .unified
        window.isReleasedWhenClosed = false
        window.setContentSize(NSSize(width: 760, height: 560))
        window.contentMinSize = NSSize(width: 680, height: 440)
        window.center()
        self.window = window
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    func update(failedHotkeys: [HotkeyAction]) {
        model?.failedHotkeys = Set(failedHotkeys.map(\.rawValue))
    }
}

private enum SettingsPane: String, CaseIterable, Identifiable {
    case general, capture, pins, output, hotkeys
    var id: String { rawValue }

    var title: String {
        switch self {
        case .general: return L("General")
        case .capture: return L("Capture")
        case .pins: return L("Pins")
        case .output: return L("Output")
        case .hotkeys: return L("Hotkeys")
        }
    }

    var symbol: String {
        switch self {
        case .general: return "gearshape.fill"
        case .capture: return "viewfinder"
        case .pins: return "pin.fill"
        case .output: return "square.and.arrow.down.fill"
        case .hotkeys: return "command"
        }
    }

    var tint: Color {
        switch self {
        case .general: return .gray
        case .capture: return .blue
        case .pins: return .orange
        case .output: return .green
        case .hotkeys: return .purple
        }
    }
}

private struct SettingsView: View {
    @ObservedObject var model: SettingsModel
    @ObservedObject private var localization = Localization.shared
    @State private var pane: SettingsPane = .general

    var body: some View {
        NavigationSplitView {
            List(SettingsPane.allCases, selection: $pane) { pane in
                Label {
                    Text(pane.title)
                } icon: {
                    SymbolTile(symbol: pane.symbol, color: pane.tint, size: 22)
                }
                .tag(pane)
            }
            .navigationSplitViewColumnWidth(min: 180, ideal: 200, max: 240)
            .safeAreaInset(edge: .bottom) { versionFooter }
        } detail: {
            detail
                .navigationTitle(pane.title)
                .frame(minWidth: 460, maxWidth: .infinity, maxHeight: .infinity)
        }
        .navigationSplitViewStyle(.balanced)
    }

    private var versionFooter: some View {
        HStack(spacing: 8) {
            Image(nsImage: NSApp.applicationIconImage)
                .resizable()
                .frame(width: 22, height: 22)
            VStack(alignment: .leading, spacing: 0) {
                Text(AppInfo.name).font(.caption.weight(.semibold))
                Text(L("Version %@", AppInfo.version)).font(.caption2).foregroundStyle(.secondary)
            }
            Spacer()
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
    }

    @ViewBuilder
    private var detail: some View {
        switch pane {
        case .general: generalPane
        case .capture: capturePane
        case .pins: pinPane
        case .output: outputPane
        case .hotkeys: hotkeyPane
        }
    }

    // MARK: Rows

    /// A whole number with its unit and a stepper.
    private func numberRow(
        _ title: String, _ value: Binding<Int>, in range: ClosedRange<Int>, step: Int = 1, unit: String = "",
        display: ((Int) -> String)? = nil
    ) -> some View {
        LabeledContent(title) {
            HStack(spacing: 8) {
                Text(display?(value.wrappedValue) ?? "\(value.wrappedValue)\(unit.isEmpty ? "" : " \(unit)")")
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
                    .contentTransition(.numericText(value: Double(value.wrappedValue)))
                    .animation(.snappy, value: value.wrappedValue)
                Stepper(title, value: value, in: range, step: step).labelsHidden()
            }
        }
    }

    private func numberRow(
        _ title: String, _ value: Binding<Double>, in range: ClosedRange<Double>, unit: String
    ) -> some View {
        numberRow(
            title,
            Binding(get: { Int(value.wrappedValue.rounded()) }, set: { value.wrappedValue = Double($0) }),
            in: Int(range.lowerBound)...Int(range.upperBound), unit: unit)
    }

    private func footnote(_ text: String) -> some View {
        Text(text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
    }

    // MARK: General

    private static let knownLanguageSettings =
        Set([InterfaceLanguage.systemSetting] + InterfaceLanguage.allCases.map(\.rawValue))

    private static let cornerCommands: [(title: String, line: String)] = [
        ("Nothing", ""), ("Capture", "capture"), ("Capture and copy the screen", "capture --screen -o clipboard"),
        ("Pin from the clipboard", "pin"), ("Hide / show all pins", "toggle-pins"),
        ("Switch pin group", "group next"), ("Whiteboard", "whiteboard"),
    ]

    private var generalPane: some View {
        Form {
            Section {
                Picker(selection: $model.settings.language) {
                    Text(L("System (%@)", localization.systemLanguage.nativeName))
                        .tag(InterfaceLanguage.systemSetting)
                    ForEach(InterfaceLanguage.allCases, id: \.rawValue) { language in
                        Text(language.nativeName).tag(language.rawValue)
                    }
                    if !Self.knownLanguageSettings.contains(model.settings.language) {
                        // A value from a newer version or the file: kept, and
                        // it follows the system meanwhile.
                        Text(model.settings.language).tag(model.settings.language)
                    }
                } label: {
                    Label(L("Language"), systemImage: "globe")
                }
            } header: {
                Text(L("Language"))
            }
            Section {
                Toggle(
                    L("Open ScreenShotX at login"),
                    isOn: Binding(
                        get: { model.launchAtLogin },
                        set: { wanted in
                            model.loginItemError = LoginItem.setEnabled(wanted)
                            model.launchAtLogin = LoginItem.isEnabled
                        }))
                if let error = model.loginItemError {
                    Label(error, systemImage: "exclamationmark.triangle.fill")
                        .font(.callout).foregroundStyle(.red)
                }
                Toggle(L("Look for a newer version once a day"), isOn: $model.settings.checkForUpdates)
            } header: {
                Text(L("Start-up"))
            }
            Section {
                Toggle(L("Keep pins across restarts"), isOn: $model.settings.autoBackup)
                numberRow(L("Captures kept in the history"), $model.settings.maxHistoryRecords, in: 0...200)
            } header: {
                Text(L("Data"))
            } footer: {
                footnote(L("Captures and pins are stored only on this Mac, in ~/Library/Application Support/ScreenShotX."))
            }
            Section {
                Toggle(L("Run a command when the pointer rests in a corner"), isOn: $model.settings.hotCornersEnabled)
                ForEach(ScreenCorner.allCases, id: \.rawValue) { corner in
                    Picker(selection: cornerBinding(corner)) {
                        ForEach(cornerChoices(for: corner), id: \.line) { Text(L($0.title)).tag($0.line) }
                    } label: {
                        Label(Self.cornerTitle(corner), systemImage: Self.cornerSymbol(corner))
                    }
                    .disabled(!model.settings.hotCornersEnabled)
                }
            } header: {
                Text(L("Hot corners"))
            }
        }
        .formStyle(.grouped)
    }

    private static func cornerTitle(_ corner: ScreenCorner) -> String {
        switch corner {
        case .topLeft: return L("Top left")
        case .topRight: return L("Top right")
        case .bottomLeft: return L("Bottom left")
        case .bottomRight: return L("Bottom right")
        }
    }

    private static func cornerSymbol(_ corner: ScreenCorner) -> String {
        switch corner {
        case .topLeft: return "arrow.up.left"
        case .topRight: return "arrow.up.right"
        case .bottomLeft: return "arrow.down.left"
        case .bottomRight: return "arrow.down.right"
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

    // MARK: Capture

    private var capturePane: some View {
        Form {
            Section {
                Toggle(L("Detect windows under the pointer"), isOn: $model.settings.detectWindows)
                Toggle(isOn: $model.settings.detectElements) {
                    Text(L("Detect interface elements"))
                    Text(L("Needs the Accessibility permission."))
                }
                Toggle(L("Show the captured mouse pointer"), isOn: $model.settings.captureCursor)
            } header: {
                Text(L("Detection"))
            } footer: {
                footnote(L("Tab switches between windows and interface elements during a capture."))
            }
            Section(L("Behavior")) {
                Toggle(L("Cancel the capture when another app becomes active"), isOn: $model.settings.cancelOnDeactivate)
                numberRow(L("Remembered regions"), $model.settings.maxHistoryAreas, in: 1...100)
            }
            Section(L("Appearance")) {
                numberRow(L("Selection border"), $model.settings.selectionBorderWidth, in: 1...10, unit: "pt")
                Toggle(L("Show handles on the selection"), isOn: $model.settings.showAnchors)
                Toggle(L("Show key tips"), isOn: $model.settings.showKeyTips)
            }
            Section {
                LabeledContent(L("Formats")) {
                    HStack(spacing: 6) {
                        ForEach(ColorFormat.allCases, id: \.rawValue) { format in
                            Toggle(Self.formatTitle(format), isOn: formatBinding(format))
                                .toggleStyle(.button)
                                .controlSize(.small)
                        }
                    }
                }
                Toggle(L("HEX in uppercase"), isOn: $model.settings.uppercaseHex)
                Toggle(L("Copy HEX without '#'"), isOn: $model.settings.omitHexHash)
            } header: {
                Text(L("Color values"))
            } footer: {
                footnote(L("Shift switches between the chosen formats in the magnifier."))
            }
        }
        .formStyle(.grouped)
    }

    private func formatBinding(_ format: ColorFormat) -> Binding<Bool> {
        Binding(
            get: { model.settings.colorFormats.contains(format) },
            set: { on in
                var formats = model.settings.colorFormats.filter { $0 != format }
                if on { formats.append(format) }
                // At least one format must stay.
                if !formats.isEmpty {
                    model.settings.colorFormats = ColorFormat.allCases.filter(formats.contains)
                }
            })
    }

    private static func formatTitle(_ format: ColorFormat) -> String {
        switch format {
        case .rgb: return "RGB"
        case .rgbFloat: return "RGB 0–1"
        case .hex: return "HEX"
        case .hsv: return "HSV"
        case .hsl: return "HSL"
        case .hsi: return "HSI"
        }
    }

    // MARK: Pins

    private var pinPane: some View {
        Form {
            Section(L("New pins")) {
                Toggle(L("Window shadow"), isOn: $model.settings.pinShadow)
                Toggle(L("Smooth scaling"), isOn: $model.settings.pinSmoothScaling)
                Toggle(L("Take keyboard focus"), isOn: $model.settings.pinActivateOnCreate)
                Toggle(L("Place a captured pin where it was captured"), isOn: $model.settings.pinUseCapturePosition)
                LabeledContent(L("Default opacity")) {
                    HStack(spacing: 10) {
                        Slider(
                            value: Binding(
                                get: { Double(model.settings.pinDefaultOpacity) },
                                set: { model.settings.pinDefaultOpacity = Int(($0 / 10).rounded() * 10) }),
                            in: 10...100, step: 10
                        )
                        .frame(width: 160)
                        Text("\(model.settings.pinDefaultOpacity)%")
                            .monospacedDigit().foregroundStyle(.secondary).frame(width: 40, alignment: .trailing)
                    }
                }
            }
            Section(L("Behavior")) {
                Toggle(L("Zoom at the pointer"), isOn: $model.settings.pinZoomAtPointer)
                Toggle(L("Show pins on all desktops"), isOn: $model.settings.pinOnAllSpaces)
                Toggle(L("Flash the pins when switching groups"), isOn: $model.settings.pinFlashOnGroupSwitch)
                Toggle(L("Keep the pin when an image is dropped on it"), isOn: $model.settings.pinKeepOriginalOnDrop)
                numberRow(L("Thumbnail size"), $model.settings.thumbnailSize, in: 10...500, step: 10, unit: "pt")
                numberRow(L("Snap distance (⇧ drag)"), $model.settings.pinSnapDistance, in: 0...200, step: 5, unit: "pt")
                numberRow(L("Closed pins that can be brought back"), $model.settings.maxRecoverableClosedPins, in: 0...100)
            }
            Section(L("Text")) {
                Toggle(L("Pin text as an image"), isOn: $model.settings.textToImage)
                Toggle(L("Never pin file paths"), isOn: $model.settings.neverPinFilePaths)
                numberRow(L("Maximum width"), $model.settings.textPinMaxWidth, in: 100...4000, step: 50, unit: "pt")
                numberRow(L("Margin"), $model.settings.textPinMargin, in: 0...100, unit: "pt")
                numberRow(L("Font size"), $model.settings.textPinFontSize, in: 6...72, unit: "pt")
            }
        }
        .formStyle(.grouped)
    }

    // MARK: Output

    private var outputPane: some View {
        Form {
            Section {
                TextField(L("Template"), text: $model.settings.fileNameTemplate)
                    .font(.body.monospaced())
                LabeledContent(L("Preview")) {
                    Text(FileNameTemplate(model.settings.fileNameTemplate).render(date: Date(), windowTitle: L("Window")))
                        .font(.callout.monospaced())
                        .foregroundStyle(.secondary)
                        .textSelection(.enabled)
                }
                Toggle(L("Remember the last used image format"), isOn: $model.settings.rememberLastExtension)
            } header: {
                Text(L("File name"))
            } footer: {
                footnote(L("Use $…$ for a date pattern, e.g. $yyyy-MM-dd_HH-mm-ss$, and %title% for the window title."))
            }
            Section(L("Quick save")) {
                folderRow(L("Folder"), path: $model.settings.quickSaveFolder)
                Toggle(L("Show a notification with the saved path"), isOn: $model.settings.quickSaveNotification)
                Toggle(L("Play a sound"), isOn: $model.settings.playSoundOnQuickSave)
            }
            Section(L("Clipboard")) {
                Toggle(L("Play a sound when a capture is copied"), isOn: $model.settings.playSoundOnCopy)
            }
            Section(L("Auto save")) {
                Toggle(L("Save every successful capture"), isOn: $model.settings.autoSave)
                folderRow(L("Folder"), path: $model.settings.autoSaveFolder).disabled(!model.settings.autoSave)
            }
            Section {
                numberRow(
                    L("JPEG quality"), $model.settings.imageQuality, in: -1...100,
                    display: { $0 < 0 ? L("Automatic") : "\($0)" })
            } footer: {
                footnote(L("−1 lets ScreenShotX decide. Applies to saved files only, not to the clipboard."))
            }
        }
        .formStyle(.grouped)
    }

    private func folderRow(_ title: String, path: Binding<String>) -> some View {
        LabeledContent(title) {
            HStack(spacing: 8) {
                Label {
                    Text(path.wrappedValue).lineLimit(1).truncationMode(.middle)
                } icon: {
                    Image(systemName: "folder.fill").foregroundStyle(.tint)
                }
                .foregroundStyle(.secondary)
                Button(L("Choose…")) {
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
    }

    // MARK: Hotkeys

    private var hotkeyPane: some View {
        Form {
            Section {
                Toggle(L("Enable global hotkeys"), isOn: $model.settings.hotkeysEnabled)
            }
            Section(L("Shortcuts")) {
                hotkeyRow(L("Capture"), "viewfinder", .capture)
                hotkeyRow(L("Capture and copy"), "doc.on.doc", .captureAndCopy)
                hotkeyRow(L("Custom capture"), "slider.horizontal.3", .customCapture)
                hotkeyRow(L("Pin"), "pin", .pin)
                hotkeyRow(L("Hide / show all pins"), "eye.slash", .togglePins)
                hotkeyRow(L("Switch to another pin group"), "square.stack.3d.up", .switchGroup)
                hotkeyRow(L("Toggle click-through"), "cursorarrow.click", .toggleClickThrough)
            }
            .disabled(!model.settings.hotkeysEnabled)
            Section {
                Toggle(L("Allow single keys as global hotkeys"), isOn: $model.settings.allowSimpleHotkeys)
            } footer: {
                footnote(
                    L(
                        "Click a shortcut and press the new keys. Delete clears it, Esc cancels. "
                            + "A shortcut marked unavailable is already taken by the system or another app."))
            }
        }
        .formStyle(.grouped)
    }

    private func hotkeyRow(_ title: String, _ symbol: String, _ action: HotkeyAction) -> some View {
        LabeledContent {
            HStack(spacing: 8) {
                if model.failedHotkeys.contains(action.rawValue), model.settings.hotkeys[action.rawValue] != nil {
                    Label(L("Unavailable"), systemImage: "exclamationmark.triangle.fill")
                        .font(.caption).foregroundStyle(.red)
                }
                HotkeyField(
                    combo: Binding(
                        get: { model.settings.hotkeys[action.rawValue] },
                        set: { model.settings.hotkeys[action.rawValue] = $0 }),
                    allowSimple: model.settings.allowSimpleHotkeys)
            }
        } label: {
            Label(title, systemImage: symbol)
        }
    }
}

/// A field that records the next key press as a shortcut.
private struct HotkeyField: View {
    @ObservedObject private var localization = Localization.shared
    @Binding var combo: KeyCombo?
    let allowSimple: Bool
    @State private var recording = false
    @State private var monitor: Any?
    @State private var rejected = false

    var body: some View {
        Button(action: toggle) {
            Group {
                if recording {
                    Text(rejected ? L("Add a modifier") : L("Press shortcut…"))
                        .foregroundStyle(rejected ? AnyShapeStyle(.red) : AnyShapeStyle(.tint))
                } else if let combo {
                    Text(combo.displayString).fontWeight(.medium)
                } else {
                    Text(L("Record Shortcut")).foregroundStyle(.secondary)
                }
            }
            .font(.system(size: 12, design: .rounded))
            .monospacedDigit()
            .frame(minWidth: 116, minHeight: 22)
            .padding(.horizontal, 8)
            .background {
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(recording ? AnyShapeStyle(Color.accentColor.opacity(0.12)) : AnyShapeStyle(.quaternary))
            }
            .overlay {
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .strokeBorder(recording ? Color.accentColor : Color.primary.opacity(0.08), lineWidth: recording ? 1.5 : 1)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .animation(.snappy(duration: 0.2), value: recording)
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
