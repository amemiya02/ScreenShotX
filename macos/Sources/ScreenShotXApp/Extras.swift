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

/// Looks for a newer release (spec 06, 6.7). The only thing sent is an
/// ordinary request for the public release page; nothing about the user or
/// the machine goes with it.
enum UpdateChecker {
    private struct Release: Decodable {
        let tagName: String
        let htmlURL: String?

        enum CodingKeys: String, CodingKey {
            case tagName = "tag_name"
            case htmlURL = "html_url"
        }
    }

    enum Outcome {
        case newer(version: String, page: String)
        case upToDate
        case failed(String)
    }

    static func check(completion: @escaping (Outcome) -> Void) {
        guard let url = URL(string: AppInfo.releasesAPI) else { return }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("ScreenShotX-update-check", forHTTPHeaderField: "User-Agent")
        URLSession.shared.dataTask(with: request) { data, response, error in
            let outcome: Outcome
            if let error {
                outcome = .failed(error.localizedDescription)
            } else if let http = response as? HTTPURLResponse, http.statusCode == 404 {
                // No release has been published yet.
                outcome = .upToDate
            } else if let data, let release = try? JSONDecoder().decode(Release.self, from: data) {
                outcome =
                    VersionNumber.isNewer(release.tagName, than: AppInfo.version)
                    ? .newer(version: release.tagName, page: release.htmlURL ?? AppInfo.releasesPage) : .upToDate
            } else {
                outcome = .failed("The answer from the release server could not be read.")
            }
            DispatchQueue.main.async { completion(outcome) }
        }.resume()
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
        let window = NSWindow(contentViewController: NSHostingController(rootView: view))
        window.title = "Custom Capture"
        window.styleMask = [.titled, .closable]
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
    }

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
        VStack(alignment: .leading, spacing: 12) {
            Picker("Region", selection: $kind) {
                ForEach(Kind.allCases) { Text($0.rawValue).tag($0) }
            }
            if kind == .area {
                HStack {
                    numberField("X", $x)
                    numberField("Y", $y)
                }
            }
            if kind == .area || kind == .size {
                HStack {
                    numberField("Width", $width)
                    numberField("Height", $height)
                }
            }
            HStack {
                numberField("Delay (seconds)", $delay)
                Spacer()
            }
            Toggle("Copy at once, without the capture screen", isOn: $copy).disabled(kind == .interactive)
            Text("Positions and sizes are in points, measured from the top-left corner of the main display.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            HStack {
                Spacer()
                Button("Cancel") { finish(nil) }.keyboardShortcut(.cancelAction)
                Button("Capture") { finish(request) }.keyboardShortcut(.defaultAction)
            }
        }
        .padding(18)
        .frame(width: 380)
    }

    private func numberField(_ title: String, _ value: Binding<Double>) -> some View {
        HStack(spacing: 6) {
            Text(title)
            TextField(title, value: value, format: .number.grouping(.never)).frame(width: 72).labelsHidden()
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
            let scroll = NSTextView.scrollableTextView()
            scroll.frame = CGRect(x: 0, y: 0, width: 560, height: 520)
            if let textView = scroll.documentView as? NSTextView {
                textView.isEditable = false
                textView.font = .monospacedSystemFont(ofSize: 12, weight: .regular)
                textView.textContainerInset = NSSize(width: 12, height: 12)
                textView.string = Self.text
            }
            let window = NSWindow(
                contentRect: scroll.frame, styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
            window.title = "ScreenShotX Shortcuts"
            window.contentView = scroll
            window.isReleasedWhenClosed = false
            window.center()
            self.window = window
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }
}
