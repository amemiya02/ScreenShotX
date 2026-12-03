import AppKit
import ScreenShotXCore

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var settings = AppSettings()
    private var state = AppState.load()
    private let settingsStore = SettingsStore(url: AppInfo.settingsURL)
    private let capturer = ScreenCapturer()
    private var pins: PinManager!
    private var statusItem: NSStatusItem!
    private var session: CaptureSession?
    private var pendingDelay: DispatchWorkItem?
    private var failedHotkeys: [HotkeyAction] = []
    private let settingsWindow = SettingsWindowController()
    /// False after the settings file failed to parse and could not be set
    /// aside; saving is then refused so the user's file is never overwritten.
    private var settingsWritable = true
    private var settingsModified: Date?
    /// A command given on the command line of the first instance.
    var launchCommand: Command?

    // MARK: Launch

    func applicationDidFinishLaunching(_ notification: Notification) {
        let launchStart = CFAbsoluteTimeGetCurrent()
        Log.info("\(AppInfo.name) \(AppInfo.version) starting")
        // Listen before anything slow happens, so a command sent while this
        // instance is still starting is not lost. Delivery is on the main
        // queue, which runs it after launch has finished.
        DistributedNotificationCenter.default().addObserver(
            self, selector: #selector(receiveCommand(_:)), name: AppInfo.commandNotification, object: nil,
            suspensionBehavior: .deliverImmediately)
        do {
            settings = try settingsStore.load()
            settingsModified = modificationDate(of: AppInfo.settingsURL)
        } catch {
            // Run on defaults, and copy the unreadable file aside so that a
            // later save cannot destroy it (spec 05, 5.1).
            Log.error("Settings could not be read: \(error)")
            let backup = AppInfo.settingsURL.deletingPathExtension()
                .appendingPathExtension("unreadable-\(Int(Date().timeIntervalSince1970)).json")
            do {
                try FileManager.default.copyItem(at: AppInfo.settingsURL, to: backup)
            } catch {
                settingsWritable = false
            }
            let kept = settingsWritable ? "A copy was kept as \(backup.lastPathComponent)." : "Changes will not be saved until the file is fixed."
            notifyUser(
                title: "Settings could not be read",
                text: "ScreenShotX is using default settings. \(kept)\n\(AppInfo.settingsURL.path)")
        }
        Output.onExtensionChosen = { [weak self] chosen in
            self?.changeSettings { $0.lastExtension = chosen }
        }
        state.regionHistory.limit = settings.maxHistoryAreas

        pins = PinManager(settings: settings)
        pins.onChange = { [weak self] in self?.refreshStatusItem() }
        buildStatusItem()
        registerHotkeys()
        pins.restoreSession()

        Task { await capturer.prewarm() }
        let elapsed = (CFAbsoluteTimeGetCurrent() - launchStart) * 1000
        Log.info("Launch time: \(Int(elapsed.rounded())) ms, displays: \(NSScreen.screens.count)")
        Log.info("Screen recording permission: \(ScreenCapturer.hasPermission ? "granted" : "not granted")")

        if let launchCommand { perform(launchCommand) }
    }

    func applicationWillTerminate(_ notification: Notification) {
        pins.discardClosed()
        pins.persist()
        state.save()
        Log.info("Normal exit")
    }

    func applicationDidResignActive(_ notification: Notification) {
        session?.applicationDidResignActive()
    }

    // MARK: Commands

    @objc private func receiveCommand(_ notification: Notification) {
        guard let json = notification.userInfo?["command"] as? String, let data = json.data(using: .utf8),
            let command = try? JSONDecoder().decode(Command.self, from: data)
        else {
            Log.warning("Ignored a malformed command notification")
            return
        }
        DispatchQueue.main.async { self.perform(command) }
    }

    func perform(_ command: Command) {
        // While the capture screen is up nothing else may run (spec 01, 1.12):
        // a pin created now would sit hidden under the frozen picture and take
        // the keyboard away from it. The capture command itself cancels the
        // capture, which is also a way out that does not depend on the capture
        // screen responding.
        if let session {
            switch command {
            case .quit: break
            case .capture:
                session.cancel()
                return
            default:
                Log.info("Command ignored while capturing")
                return
            }
        }
        switch command {
        case .capture(let request): startCapture(request)
        case .pin(let request):
            switch request.source {
            case .clipboard:
                if let position = request.position {
                    pins.pinClipboard(at: position)
                } else {
                    pins.pinFromClipboardOrRestore()
                }
            case .text(let text): pins.pinText(text, at: request.position)
            case .files(let paths): pins.pinFiles(paths, at: request.position)
            }
        case .showPins: pins.setAllHidden(false)
        case .hidePins: pins.setAllHidden(true)
        case .togglePins: pins.setAllHidden(nil)
        case .clearGroup: pins.clearGroup()
        case .clearHistory:
            state.regionHistory = RegionHistory(limit: settings.maxHistoryAreas)
            state.save()
        case .setHotkeysEnabled(let enabled):
            changeSettings { $0.hotkeysEnabled = enabled ?? !$0.hotkeysEnabled }
            registerHotkeys()
            refreshStatusItem()
        case .openPreferences: openSettings()
        case .quit: NSApp.terminate(nil)
        }
    }

    // MARK: Capture

    private func startCapture(_ request: CaptureRequest) {
        // While a capture is on screen, further capture requests are ignored
        // rather than stacked (spec 01, 1.12).
        guard session == nil, pendingDelay == nil else { return }
        guard ScreenCapturer.hasPermission else {
            explainScreenRecordingPermission()
            return
        }
        if request.delay > 0 {
            let work = DispatchWorkItem { [weak self] in
                self?.pendingDelay = nil
                self?.beginCapture(request)
            }
            pendingDelay = work
            DispatchQueue.main.asyncAfter(deadline: .now() + request.delay, execute: work)
        } else {
            beginCapture(request)
        }
    }

    private func beginCapture(_ request: CaptureRequest) {
        let startedAt = CFAbsoluteTimeGetCurrent()
        // The window list is taken first so it matches the frozen frames.
        let windows = settings.detectWindows ? ScreenCapturer.visibleWindows() : []
        Task { @MainActor in
            do {
                let shots = try await self.capturer.captureAll(showCursor: self.settings.captureCursor)
                guard self.session == nil else { return }
                let session = CaptureSession(
                    shots: shots, windows: windows, settings: settings, regionHistory: state.regionHistory,
                    pins: pins, request: request, startedAt: startedAt
                ) { [weak self] result in
                    self?.captureEnded(result)
                }
                self.session = session
                session.present()
            } catch CaptureError.permissionDenied {
                explainScreenRecordingPermission()
            } catch {
                Log.error("Capture failed: \(error)")
                notifyUser(title: "The screen could not be captured", text: String(describing: error))
            }
        }
    }

    private func captureEnded(_ result: CaptureResult) {
        session = nil
        if case .completed(let region) = result {
            state.regionHistory.record(region)
            state.save()
        }
    }

    /// Without the permission the system returns only the desktop picture, so
    /// the app refuses to capture and says why (spec 06, 6.3).
    private func explainScreenRecordingPermission() {
        Log.warning("Capture refused: no screen recording permission")
        // Registers the app in System Settings and shows the system prompt the
        // first time.
        CGRequestScreenCaptureAccess()
        let alert = NSAlert()
        alert.messageText = "ScreenShotX needs permission to record the screen"
        alert.informativeText =
            "Without it, a capture would show only the desktop picture and none of your windows.\n\n"
            + "Open System Settings → Privacy & Security → Screen & System Audio Recording, turn on ScreenShotX, "
            + "then quit and reopen ScreenShotX."
        alert.addButton(withTitle: "Open System Settings")
        alert.addButton(withTitle: "Not Now")
        NSApp.activate(ignoringOtherApps: true)
        if alert.runModal() == .alertFirstButtonReturn,
            let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture")
        {
            NSWorkspace.shared.open(url)
        }
    }

    // MARK: Hotkeys

    private func registerHotkeys() {
        HotKeyCenter.shared.unregisterAll()
        failedHotkeys.removeAll()
        guard settings.hotkeysEnabled else { return }
        let actions: [(HotkeyAction, Command)] = [
            (.capture, .capture(CaptureRequest())),
            (.captureAndCopy, .capture(CaptureRequest(outputs: [.clipboard]))),
            (.pin, .pin(PinRequest())),
            (.togglePins, .togglePins),
        ]
        for (action, command) in actions {
            guard let combo = settings.hotkey(for: action) else { continue }
            if combo.isSimple && !settings.allowSimpleHotkeys {
                Log.warning("Hotkey \(combo.displayString) for \(action.rawValue) is a simple key and was skipped")
                failedHotkeys.append(action)
                continue
            }
            let registered = HotKeyCenter.shared.register(combo) { [weak self] in self?.perform(command) }
            if !registered { failedHotkeys.append(action) }
        }
        if !failedHotkeys.isEmpty {
            Log.warning("Hotkeys not registered: \(failedHotkeys.map(\.rawValue).joined(separator: ", "))")
        }
    }

    // MARK: Status item

    private func buildStatusItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = statusItem.button {
            button.image = Self.statusImage()
            button.target = self
            button.action = #selector(statusItemClicked(_:))
            button.sendAction(on: [.leftMouseUp, .rightMouseUp, .otherMouseUp])
        }
        refreshStatusItem()
    }

    /// Our own mark: four corner brackets around a dot, drawn in code.
    private static func statusImage() -> NSImage {
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { rect in
            let inset = rect.insetBy(dx: 2.5, dy: 2.5)
            let arm: CGFloat = 4.5
            let path = NSBezierPath()
            path.lineWidth = 1.6
            path.lineCapStyle = .round
            let corners: [(CGPoint, CGFloat, CGFloat)] = [
                (CGPoint(x: inset.minX, y: inset.minY), 1, 1), (CGPoint(x: inset.maxX, y: inset.minY), -1, 1),
                (CGPoint(x: inset.maxX, y: inset.maxY), -1, -1), (CGPoint(x: inset.minX, y: inset.maxY), 1, -1),
            ]
            for (corner, sx, sy) in corners {
                path.move(to: CGPoint(x: corner.x + arm * sx, y: corner.y))
                path.line(to: corner)
                path.line(to: CGPoint(x: corner.x, y: corner.y + arm * sy))
            }
            NSColor.black.setStroke()
            path.stroke()
            NSColor.black.setFill()
            NSBezierPath(ovalIn: CGRect(x: rect.midX - 2, y: rect.midY - 2, width: 4, height: 4)).fill()
            return true
        }
        image.isTemplate = true
        return image
    }

    private func refreshStatusItem() {
        guard let statusItem, let pins else { return }
        func shortcut(_ action: HotkeyAction) -> String {
            guard settings.hotkeysEnabled, let combo = settings.hotkey(for: action) else { return "none" }
            return failedHotkeys.contains(action) ? "\(combo.displayString) (unavailable)" : combo.displayString
        }
        statusItem.button?.toolTip =
            "\(AppInfo.name) \(AppInfo.version)\nCapture: \(shortcut(.capture))\nPin: \(shortcut(.pin))\n"
            + "Pins: \(pins.visibleCount)\(pins.allHidden ? " (hidden)" : "")"
    }

    @objc private func statusItemClicked(_ sender: NSStatusBarButton) {
        guard let event = NSApp.currentEvent else { return }
        switch event.type {
        case .rightMouseUp:
            showMenu()
        case .otherMouseUp:
            perform(.pin(PinRequest()))
        default:
            if event.modifierFlags.contains(.control) {
                showMenu()
            } else if let session {
                // Escape hatch: clicking the status item during a capture ends
                // it, in case the capture screen ever stops responding.
                session.cancel()
            } else {
                perform(.capture(CaptureRequest()))
            }
        }
    }

    private func showMenu() {
        reloadSettingsIfEdited()
        let menu = NSMenu()
        func add(_ title: String, _ action: HotkeyAction? = nil, checked: Bool = false, _ handler: @escaping () -> Void) {
            let item = ClosureMenuItem(title: title, handler: handler)
            item.state = checked ? .on : .off
            if let action, settings.hotkeysEnabled, let combo = settings.hotkey(for: action),
                !failedHotkeys.contains(action)
            {
                // Shown as text; the real binding is the global hotkey.
                item.title = "\(title)    \(combo.displayString)"
            }
            menu.addItem(item)
        }
        add("Capture", .capture) { [weak self] in self?.perform(.capture(CaptureRequest())) }
        add("Capture and Copy", .captureAndCopy) { [weak self] in
            self?.perform(.capture(CaptureRequest(outputs: [.clipboard])))
        }
        add("Pin", .pin) { [weak self] in self?.perform(.pin(PinRequest())) }
        add(pins.allHidden ? "Show All Pins" : "Hide All Pins", .togglePins) { [weak self] in
            self?.perform(.togglePins)
        }
        add("Destroy All Pins") { [weak self] in self?.confirmClearGroup() }
        menu.addItem(.separator())
        add("Disable Hotkeys", checked: !settings.hotkeysEnabled) { [weak self] in
            self?.perform(.setHotkeysEnabled(nil))
        }
        menu.addItem(.separator())
        add("Settings…") { [weak self] in self?.openSettings() }
        add("Open Settings File") { [weak self] in self?.openSettingsFile() }
        add("Open Log") { NSWorkspace.shared.open(AppInfo.logURL) }
        menu.addItem(.separator())
        add("Quit ScreenShotX") { NSApp.terminate(nil) }

        statusItem.menu = menu
        statusItem.button?.performClick(nil)
        // Detach again so that a left click goes back to starting a capture.
        statusItem.menu = nil
    }

    private func confirmClearGroup() {
        guard pins.visibleCount > 0 else { return }
        if pins.visibleCount > 1 {
            let alert = NSAlert()
            alert.messageText = "Destroy all \(pins.visibleCount) pins?"
            alert.informativeText = "Destroyed pins cannot be brought back."
            alert.addButton(withTitle: "Destroy")
            alert.addButton(withTitle: "Cancel")
            NSApp.activate(ignoringOtherApps: true)
            guard alert.runModal() == .alertFirstButtonReturn else { return }
        }
        pins.clearGroup()
    }

    // MARK: Settings

    private func modificationDate(of url: URL) -> Date? {
        (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date
    }

    /// Picks up edits made to the file by hand since it was last read, so the
    /// next save does not undo them.
    private func reloadSettingsIfEdited() {
        guard let onDisk = modificationDate(of: AppInfo.settingsURL), onDisk != settingsModified else { return }
        guard let edited = try? settingsStore.load() else {
            Log.warning("The settings file was edited but cannot be parsed; keeping the settings in memory")
            return
        }
        settings = edited
        settingsModified = onDisk
        state.regionHistory.limit = edited.maxHistoryAreas
        pins?.settings = edited
    }

    /// The one way to change a setting from code.
    private func changeSettings(_ change: (inout AppSettings) -> Void) {
        reloadSettingsIfEdited()
        change(&settings)
        saveSettings()
    }

    private func saveSettings() {
        guard settingsWritable else {
            Log.warning("Settings not saved: the file on disk is unreadable and was left untouched")
            pins?.settings = settings
            return
        }
        do {
            try settingsStore.save(settings)
            settingsModified = modificationDate(of: AppInfo.settingsURL)
        } catch {
            Log.error("Settings could not be saved: \(error)")
            notifyUser(title: "Settings could not be saved", text: String(describing: error))
        }
        pins?.settings = settings
    }

    private func openSettings() {
        reloadSettingsIfEdited()
        settingsWindow.show(settings: settings, failedHotkeys: failedHotkeys) { [weak self] updated in
            guard let self else { return }
            let hotkeysChanged =
                updated.hotkeys != self.settings.hotkeys || updated.hotkeysEnabled != self.settings.hotkeysEnabled
                || updated.allowSimpleHotkeys != self.settings.allowSimpleHotkeys
            self.settings = updated
            self.state.regionHistory.limit = updated.maxHistoryAreas
            self.saveSettings()
            if hotkeysChanged {
                self.registerHotkeys()
                self.settingsWindow.update(failedHotkeys: self.failedHotkeys)
            }
            self.refreshStatusItem()
        }
    }

    /// Options that have no control in the settings window can be edited in
    /// the JSON file, which is written out with every key.
    private func openSettingsFile() {
        reloadSettingsIfEdited()
        if !FileManager.default.fileExists(atPath: AppInfo.settingsURL.path) { saveSettings() }
        NSWorkspace.shared.open(AppInfo.settingsURL)
    }

    private func notifyUser(title: String, text: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = text
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
    }
}
