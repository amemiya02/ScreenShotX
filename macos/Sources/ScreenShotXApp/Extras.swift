import AppKit
import ScreenShotXCore
import ServiceManagement
import SwiftUI

/// Runs a command when the pointer rests in a screen corner (spec 04, 4.6).
final class HotCornerMonitor {
    private var monitors: [Any] = []
    private var pending: DispatchWorkItem?
    private var armedCorner: ScreenCorner?
    /// A corner fires once per visit.
    private var firedCorner: ScreenCorner?
    private var commands: [ScreenCorner: Command] = [:]
    var perform: ((Command) -> Void)?
    private static let dwell: TimeInterval = 0.45

    /// Parses the configured command lines. Corners with nothing usable are
    /// left out; with none at all the monitor stays off and costs nothing.
    func configure(_ configuration: [String: String], enabled: Bool) {
        stop()
        commands.removeAll()
        guard enabled else { return }
        for (name, line) in configuration {
            guard let corner = ScreenCorner(rawValue: name) else { continue }
            let words = line.split(separator: " ").map(String.init)
            guard !words.isEmpty else { continue }
            do {
                commands[corner] = try CommandParser.parse(words)
            } catch {
                Log.warning("Hot corner \(name): \(error)")
            }
        }
        guard !commands.isEmpty else { return }
        let handler: (NSEvent) -> Void = { [weak self] _ in self?.pointerMoved() }
        if let global = NSEvent.addGlobalMonitorForEvents(matching: [.mouseMoved], handler: handler) {
            monitors.append(global)
        }
        if let local = NSEvent.addLocalMonitorForEvents(
            matching: [.mouseMoved],
            handler: { event in
                handler(event)
                return event
            })
        {
            monitors.append(local)
        }
    }

    func stop() {
        for monitor in monitors { NSEvent.removeMonitor(monitor) }
        monitors.removeAll()
        pending?.cancel()
        pending = nil
        armedCorner = nil
        firedCorner = nil
    }

    private func pointerMoved() {
        let point = Coordinates.pointer
        let corner = NSScreen.screens.lazy.compactMap { ScreenCorner.corner(at: point, in: $0.cgFrame) }.first
        guard corner != armedCorner else { return }
        armedCorner = corner
        pending?.cancel()
        pending = nil
        guard let corner else {
            firedCorner = nil
            return
        }
        guard corner != firedCorner, let command = commands[corner] else { return }
        let work = DispatchWorkItem { [weak self] in
            guard let self, self.armedCorner == corner else { return }
            // A drag into the corner is something else.
            guard NSEvent.pressedMouseButtons == 0 else { return }
            self.firedCorner = corner
            self.perform?(command)
        }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.dwell, execute: work)
    }
}

/// Start at login, through the system's own login-item list.
enum LoginItem {
    static var isEnabled: Bool { SMAppService.mainApp.status == .enabled }

    /// Returns an error message when the system refuses.
    static func setEnabled(_ enabled: Bool) -> String? {
        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
            return nil
        } catch {
            Log.warning("Login item: \(error.localizedDescription)")
            return error.localizedDescription
        }
    }
}

/// The custom capture dialog: a region and a delay typed in before the
/// capture starts (spec 01, 1.1).
final class CustomCaptureWindowController {
    private var window: NSWindow?
    private var focus: FocusKeeper?

    func show(lastRegion: CGRect?, start: @escaping (CaptureRequest) -> Void) {
        if let window {
            NSApp.activate(ignoringOtherApps: true)
            window.makeKeyAndOrderFront(nil)
            return
        }
        focus = FocusKeeper()
        let view = CustomCaptureView(region: lastRegion ?? CGRect(x: 100, y: 100, width: 800, height: 600)) {
            [weak self] request in
            self?.close()
            // Wait until the dialog is off the screen and the previous app is
            // in front again, so neither ends up in the frozen picture.
            guard let request else { return }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { start(request) }
        }
        let hosting = NSHostingController(rootView: view)
        // The title follows the interface language while the dialog is open.
        hosting.sceneBridgingOptions = [.title]
        let window = NSWindow(contentViewController: hosting)
        window.title = L("Custom Capture")
        window.styleMask = [.titled, .closable, .fullSizeContentView]
        window.titlebarAppearsTransparent = true
        window.isReleasedWhenClosed = false
        window.level = .floating
        window.center()
        self.window = window
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    private func close() {
        window?.orderOut(nil)
        window = nil
        focus?.restore()
        focus = nil
    }
}

private struct CustomCaptureView: View {
    enum Kind: String, CaseIterable, Identifiable {
        case interactive = "Choose on screen"
        case area = "Position and size"
        case size = "Size at the pointer"
        case screen = "Screen under the pointer"
        case full = "All screens"
        case window = "Front window"
        var id: String { rawValue }

        var symbol: String {
            switch self {
            case .interactive: return "cursorarrow.and.square.on.square.dashed"
            case .area: return "square.dashed"
            case .size: return "arrow.up.left.and.arrow.down.right"
            case .screen: return "display"
            case .full: return "rectangle.on.rectangle"
            case .window: return "macwindow"
            }
        }
    }

    @ObservedObject private var localization = Localization.shared
    @State private var kind: Kind = .area
    @State private var x: Double
    @State private var y: Double
    @State private var width: Double
    @State private var height: Double
    @State private var delay: Double = 0
    @State private var copy = false
    let finish: (CaptureRequest?) -> Void

    init(region: CGRect, finish: @escaping (CaptureRequest?) -> Void) {
        _x = State(initialValue: Double(region.minX))
        _y = State(initialValue: Double(region.minY))
        _width = State(initialValue: Double(region.width))
        _height = State(initialValue: Double(region.height))
        self.finish = finish
    }

    var body: some View {
        VStack(spacing: 0) {
            Form {
                Section {
                    Picker(L("Region"), selection: $kind) {
                        ForEach(Kind.allCases) { Label(L($0.rawValue), systemImage: $0.symbol).tag($0) }
                    }
                    if kind == .area {
                        numberRow(L("Position"), ("X", $x), ("Y", $y), unit: "pt")
                    }
                    if kind == .area || kind == .size {
                        numberRow(L("Size"), ("W", $width), ("H", $height), unit: "pt")
                    }
                } footer: {
                    Text(L("Positions and sizes are in points, measured from the top-left corner of the main display."))
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Section {
                    LabeledContent(L("Delay")) {
                        HStack(spacing: 8) {
                            TextField(L("Delay"), value: $delay, format: .number.grouping(.never))
                                .labelsHidden().multilineTextAlignment(.trailing).frame(width: 56)
                            Text(L("s")).foregroundStyle(.secondary)
                            Stepper(L("Delay"), value: $delay, in: 0...3600).labelsHidden()
                        }
                    }
                    Toggle(L("Copy at once, without the capture screen"), isOn: $copy).disabled(kind == .interactive)
                }
            }
            .formStyle(.grouped)
            .scrollDisabled(true)
            .animation(.snappy(duration: 0.2), value: kind)
            HStack {
                Spacer()
                Button(L("Cancel")) { finish(nil) }
                    .keyboardShortcut(.cancelAction)
                    .controlSize(.large)
                Button {
                    finish(request)
                } label: {
                    Label(L("Capture"), systemImage: "camera.viewfinder")
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
            }
            .padding(.horizontal, 20)
            .padding(.bottom, 18)
        }
        .frame(width: 440)
        .fixedSize(horizontal: false, vertical: true)
        .navigationTitle(L("Custom Capture"))
    }

    private func numberRow(
        _ title: String, _ first: (String, Binding<Double>), _ second: (String, Binding<Double>), unit: String
    ) -> some View {
        LabeledContent(title) {
            HStack(spacing: 10) {
                numberField(first.0, first.1)
                numberField(second.0, second.1)
                Text(unit).foregroundStyle(.secondary)
            }
        }
    }

    private func numberField(_ title: String, _ value: Binding<Double>) -> some View {
        HStack(spacing: 4) {
            Text(title).font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            TextField(title, value: value, format: .number.grouping(.never))
                .labelsHidden().multilineTextAlignment(.trailing).frame(width: 64)
        }
    }

    private var request: CaptureRequest {
        let size = CGSize(width: max(1, width.rounded()), height: max(1, height.rounded()))
        let region: CaptureRequest.Region
        switch kind {
        case .interactive: region = .interactive
        case .area: region = .area(CGRect(origin: CGPoint(x: x.rounded(), y: y.rounded()), size: size))
        case .size: region = .size(size)
        case .screen: region = .activeScreen
        case .full: region = .full
        case .window: region = .activeWindow
        }
        return CaptureRequest(
            region: region, delay: min(max(delay, 0), 3600), outputs: copy && kind != .interactive ? [.clipboard] : [])
    }
}

/// The key list window (spec 04, 4.2: a built-in shortcut list that can be
/// copied).
final class ShortcutListWindowController {
    private var window: NSWindow?

    /// The key of the translated list in the strings table.
    static let textKey = "@shortcut-list"

    static let text = """
        Capture screen, before a region is chosen
          Drag                    Choose a region (⇧: square, Space: move it)
          Click / Space           Take the highlighted window or element
          Tab                     Switch between windows and interface elements
          W A S D                 Move the pointer by one pixel
          ⌘A                      This screen, then all screens
          R / ⇧R                  Reuse a previous region
          , / .                   Replay capture history
          `                       Show or hide the captured pointer
          C                       Copy the color under the pointer (⇧: switch format)
          ⌥                       Show the magnifier

        Capture screen, with a region
          Arrow keys              Move the region by one point
          ⌘ / ⇧ + arrow key       Grow / shrink one edge
          ↩ or ⌘C                 Copy and close
          ⌘T                      Pin to screen
          ⌘S / ⇧⌘S                Save / quick save
          ⌘P                      Print
          V                       Copy the region's size
          T / B / E               Text / pencil / eraser
          Space                   Hide or show the toolbar
          Right click             Choose again; without a region, close
          Esc                     Close

        While annotating (capture screen and pins)
          Wheel, 1 / 2, [ / ]     Stroke size, font size or effect strength
          Tab                     The other shape of the pair
          ⌥C                      Take the color under the pointer as the pen color
          ⌘Z / ⇧⌘Z                Undo / redo
          Right click             Finish the shape or text in progress

        Pins
          Drag (⇧: snap)          Move
          Arrow keys              Move by one point
          Wheel, + / -            Zoom
          ⌘ wheel, ⌘+ / ⌘-        Opacity
          1 / 2                   Rotate
          3 / 4                   Flip
          Middle click            Back to 100 % and opaque
          Space                   Annotate
          ⇧ double-click          Thumbnail
          ⌘C / ⇧⌘C                Copy image / copy text
          ⌘V                      Replace with the clipboard
          ⌘S / ⇧⌘S / ⌘P           Save / quick save / print
          Double-click, Esc, ⌘W   Close (the pin key brings it back)
          ⇧Esc                    Destroy
          ⌘,                      Settings
        """

    func show() {
        if window == nil {
            let hosting = NSHostingController(rootView: ShortcutListView())
            hosting.sceneBridgingOptions = [.toolbars, .title]
            let window = NSWindow(contentViewController: hosting)
            window.styleMask = [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView]
            window.toolbarStyle = .unified
            window.title = L("ScreenShotX Shortcuts")
            window.setContentSize(NSSize(width: 620, height: 600))
            window.isReleasedWhenClosed = false
            window.center()
            self.window = window
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }
}

/// The key list as sections of key caps, filtered by a search field. The plain
/// text stays the one that is copied.
private struct ShortcutListView: View {
    struct Entry: Identifiable {
        let id: Int
        let keys: [String]
        let meaning: String
    }

    struct Group: Identifiable {
        let id: Int
        let title: String
        let entries: [Entry]
    }

    @ObservedObject private var localization = Localization.shared
    @State private var query = ""
    @State private var copied = false

    /// The list in the interface language; the same layout as the English.
    private var text: String {
        Localization.shared.string(ShortcutListWindowController.textKey, default: ShortcutListWindowController.text)
    }

    private var groups: [Group] { Self.parse(text) }

    /// Section titles start in the first column; entries are indented, with
    /// the keys and their meaning parted by a run of spaces.
    static func parse(_ text: String) -> [Group] {
        var groups: [Group] = []
        var title = ""
        var entries: [Entry] = []
        var counter = 0
        func flush() {
            if !title.isEmpty { groups.append(Group(id: groups.count, title: title, entries: entries)) }
            entries = []
        }
        for line in text.components(separatedBy: "\n") {
            if line.trimmingCharacters(in: .whitespaces).isEmpty { continue }
            if !line.hasPrefix(" ") {
                flush()
                title = line
                continue
            }
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            guard let gap = trimmed.range(of: "   ") else { continue }
            let keys = String(trimmed[..<gap.lowerBound])
            let meaning = trimmed[gap.upperBound...].trimmingCharacters(in: .whitespaces)
            let parts = keys.components(separatedBy: " / ").flatMap { $0.components(separatedBy: ", ") }
            entries.append(Entry(id: counter, keys: parts, meaning: meaning))
            counter += 1
        }
        flush()
        return groups
    }

    private var filtered: [Group] {
        let needle = query.trimmingCharacters(in: .whitespaces)
        guard !needle.isEmpty else { return groups }
        return groups.compactMap { group in
            let entries = group.entries.filter {
                $0.meaning.localizedCaseInsensitiveContains(needle)
                    || $0.keys.contains { $0.localizedCaseInsensitiveContains(needle) }
            }
            return entries.isEmpty ? nil : Group(id: group.id, title: group.title, entries: entries)
        }
    }

    var body: some View {
        List {
            ForEach(filtered) { group in
                Section(group.title) {
                    ForEach(group.entries) { entry in
                        HStack(alignment: .firstTextBaseline, spacing: 16) {
                            Text(entry.meaning)
                            Spacer(minLength: 12)
                            HStack(spacing: 4) {
                                ForEach(Array(entry.keys.enumerated()), id: \.offset) { _, key in
                                    KeyCap(text: key)
                                }
                            }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }
        }
        .listStyle(.inset(alternatesRowBackgrounds: false))
        .overlay {
            if filtered.isEmpty {
                ContentUnavailableView.search(text: query)
            }
        }
        .searchable(text: $query, placement: .toolbar, prompt: L("Search shortcuts"))
        .navigationTitle(L("Shortcuts"))
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(text, forType: .string)
                    copied = true
                    DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { copied = false }
                } label: {
                    Label(L(copied ? "Copied" : "Copy as Text"), systemImage: copied ? "checkmark" : "doc.on.doc")
                        .contentTransition(.symbolEffect(.replace))
                }
                .help(L("Copy the whole list as plain text"))
            }
        }
    }
}
