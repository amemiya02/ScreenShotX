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
    private let history = CaptureHistory()
    private let hotCorners = HotCornerMonitor()
    private let customCapture = CustomCaptureWindowController()
    private let shortcutList = ShortcutListWindowController()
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
        Localization.shared.apply(setting: InterfaceLanguage.systemSetting)
        do {
            settings = try settingsStore.load()
            Localization.shared.apply(setting: settings.language)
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
            let kept =
                settingsWritable
                ? L("A copy was kept as %@.", backup.lastPathComponent)
                : L("Changes will not be saved until the file is fixed.")
            notifyUser(
                title: L("Settings could not be read"),
                text: L("ScreenShotX is using default settings.") + " \(kept)\n\(AppInfo.settingsURL.path)")
        }
        Output.onExtensionChosen = { [weak self] chosen in
            self?.changeSettings { $0.lastExtension = chosen }
        }
        state.regionHistory.limit = settings.maxHistoryAreas
        // Annotation styles are remembered across launches (spec 02, 2.5).
        for (name, style) in state.styles {
            if let tool = AnnotationTool(rawValue: name) { AnnotationStyles.byTool[tool] = style }
        }
        AnnotationStyles.onChange = { [weak self] in
            guard let self else { return }
            self.state.styles = Dictionary(
                uniqueKeysWithValues: AnnotationStyles.byTool.map { ($0.key.rawValue, $0.value) })
            self.state.save()
        }
        Notifier.shared.start()
        buildMainMenu()
        NotificationCenter.default.addObserver(
            forName: Localization.didChange, object: nil, queue: .main
        ) { [weak self] _ in
            // Menus and the status item tooltip are built from text once;
            // everything else looks its text up when it is drawn or opened.
            MainActor.assumeIsolated {
                self?.buildMainMenu()
                self?.refreshStatusItem()
            }
        }

        pins = PinManager(settings: settings)
        pins.onChange = { [weak self] in self?.refreshStatusItem() }
        pins.onOpenSettings = { [weak self] in self?.openSettings() }
        buildStatusItem()
        registerHotkeys()
        pins.restoreSession()
        history.cleanUp(limit: settings.maxHistoryRecords)
        hotCorners.perform = { [weak self] command in
            // A corner must not end a capture the pointer merely passes through.
            guard let self, self.session == nil else { return }
            self.perform(command)
        }
        hotCorners.configure(settings.hotCorners, enabled: settings.hotCornersEnabled)
        Notifier.shared.onAction = { [weak self] action in
            if action == "update", let release = self?.availableUpdate { self?.offerUpdate(release) }
        }
        scheduleUpdateCheck()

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
            history.clear()
            Toast.show(L("Capture history cleared"))
        case .setHotkeysEnabled(let enabled):
            changeSettings { $0.hotkeysEnabled = enabled ?? !$0.hotkeysEnabled }
            registerHotkeys()
            refreshStatusItem()
        case .openPreferences: openSettings()
        case .quit: NSApp.terminate(nil)
        case .whiteboard: startWhiteboard()
        case .customCapture:
            customCapture.show(lastRegion: state.regionHistory.region(at: 0, loop: false)) { [weak self] request in
                self?.perform(.capture(request))
            }
        case .group(let group):
            switch group {
            case .create(let name): pins.createGroup(name)
            case .switchTo(let name): pins.switchGroup(name)
            case .next: pins.switchToNextGroup()
            case .close(let name): pins.closeGroup(name)
            case .rename(let old, let new): pins.renameGroup(old, to: new)
            }
        case .clickThrough(let mode): pins.toggleClickThrough(forceOff: mode == false)
        case .restoreOffscreenPins: pins.restoreOffscreenPins()
        case .checkForUpdates: checkForUpdates(silent: false)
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
        // The window list is taken first so it matches the frozen frames. The
        // app's own pins are targets too, in front of everything else
        // (spec 01, 1.5).
        let ownPID = ProcessInfo.processInfo.processIdentifier
        let windows =
            pins.visibleFrames.map { DetectedWindow(frame: $0, ownerPID: ownPID, title: nil) }
            + ScreenCapturer.visibleWindows()
        // The pointer is recorded apart from the picture, so it can be shown
        // or left out afterwards (spec 01, 1.7).
        let cursor = CursorLayer.current()
        Task { @MainActor in
            do {
                let shots = try await self.capturer.captureAll(showCursor: false)
                guard self.session == nil else { return }
                self.present(
                    CaptureSession(
                        shots: shots, windows: windows, settings: settings, regionHistory: state.regionHistory,
                        pins: pins, history: history, request: request, cursorLayer: cursor, startedAt: startedAt
                    ) { [weak self] result in
                        self?.captureEnded(result)
                    })
            } catch CaptureError.permissionDenied {
                explainScreenRecordingPermission()
            } catch {
                Log.error("Capture failed: \(error)")
                notifyUser(title: L("The screen could not be captured"), text: String(describing: error))
            }
        }
    }

    private func present(_ session: CaptureSession) {
        session.onNeedsAccessibility = { [weak self] in self?.explainAccessibilityPermission() }
        self.session = session
        session.present()
    }

    /// A blank screen to draw on. It shows nothing of the screen, so it needs
    /// no screen recording permission.
    private func startWhiteboard() {
        guard session == nil, pendingDelay == nil else { return }
        let shots = ScreenCapturer.blankShots()
        guard !shots.isEmpty else { return }
        present(
            CaptureSession(
                shots: shots, windows: [], settings: settings, regionHistory: state.regionHistory, pins: pins,
                history: history, request: CaptureRequest(), mode: .whiteboard, startedAt: CFAbsoluteTimeGetCurrent()
            ) { [weak self] _ in
                self?.session = nil
            })
    }

    /// Element detection asks other applications about their interface, which
    /// macOS allows only with the Accessibility permission (spec 06, 6.3).
    private func explainAccessibilityPermission() {
        ElementDetector.requestTrust()
        let alert = NSAlert()
        alert.messageText = L("Detecting interface elements needs the Accessibility permission")
        alert.informativeText = L(
            "Open System Settings → Privacy & Security → Accessibility and turn on ScreenShotX. "
                + "Then start a capture and press Tab again. Everything else works without it.")
        alert.addButton(withTitle: L("Open System Settings"))
        alert.addButton(withTitle: L("Not Now"))
        NSApp.activate(ignoringOtherApps: true)
        if alert.runModal() == .alertFirstButtonReturn,
            let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")
        {
            NSWorkspace.shared.open(url)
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
        alert.messageText = L("ScreenShotX needs permission to record the screen")
        alert.informativeText = L(
            "Without it, a capture would show only the desktop picture and none of your windows.\n\n"
                + "Open System Settings → Privacy & Security → Screen & System Audio Recording, turn on ScreenShotX, "
                + "then quit and reopen ScreenShotX.")
        alert.addButton(withTitle: L("Open System Settings"))
        alert.addButton(withTitle: L("Not Now"))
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
            (.customCapture, .customCapture),
            (.pin, .pin(PinRequest())),
            (.togglePins, .togglePins),
            (.switchGroup, .group(.next)),
            (.toggleClickThrough, .clickThrough(nil)),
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
            guard settings.hotkeysEnabled, let combo = settings.hotkey(for: action) else { return L("none") }
            return failedHotkeys.contains(action)
                ? L("%@ (unavailable)", combo.displayString) : combo.displayString
        }
        statusItem.button?.toolTip =
            "\(AppInfo.name) \(AppInfo.version)\n"
            + L("Capture: %@", shortcut(.capture)) + "\n" + L("Pin: %@", shortcut(.pin)) + "\n"
            + L("Pins: %d [%@]", pins.visibleCount, pins.currentGroup) + (pins.allHidden ? L(" (hidden)") : "")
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
        func add(
            _ title: String, _ action: HotkeyAction? = nil, symbol: String? = nil, checked: Bool = false,
            _ handler: @escaping () -> Void
        ) {
            let item = ClosureMenuItem(title: L(title), handler: handler)
            item.state = checked ? .on : .off
            if let symbol { item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil) }
            if let action, settings.hotkeysEnabled, let combo = settings.hotkey(for: action),
                !failedHotkeys.contains(action)
            {
                // Shown as text; the real binding is the global hotkey.
                item.title = "\(L(title))    \(combo.displayString)"
            }
            menu.addItem(item)
        }
        add("Capture", .capture, symbol: "viewfinder") { [weak self] in self?.perform(.capture(CaptureRequest())) }
        add("Capture and Copy", .captureAndCopy, symbol: "doc.on.doc") { [weak self] in
            self?.perform(.capture(CaptureRequest(outputs: [.clipboard])))
        }
        add("Custom Capture…", .customCapture, symbol: "slider.horizontal.3") { [weak self] in self?.perform(.customCapture) }
        add("Whiteboard", symbol: "rectangle.and.pencil.and.ellipsis") { [weak self] in self?.perform(.whiteboard) }
        add("Pin (from Clipboard)", .pin, symbol: "pin") { [weak self] in self?.perform(.pin(PinRequest())) }
        add(pins.allHidden ? "Show All Pins" : "Hide All Pins", .togglePins, symbol: pins.allHidden ? "eye" : "eye.slash") { [weak self] in
            self?.perform(.togglePins)
        }
        add("Switch to Another Pin Group", .switchGroup, symbol: "square.stack.3d.up") { [weak self] in self?.perform(.group(.next)) }
        if pins.hasClickThroughPins {
            add("Turn Off Click-Through for All Pins", symbol: "cursorarrow.click") { [weak self] in self?.perform(.clickThrough(false)) }
        }
        add("Restore Off-Screen Pins", symbol: "arrow.down.forward.and.arrow.up.backward") { [weak self] in self?.perform(.restoreOffscreenPins) }
        add("Clear Capture History", symbol: "clock.arrow.circlepath") { [weak self] in self?.perform(.clearHistory) }
        menu.addItem(.separator())
        add("Disable Hotkeys", symbol: "keyboard", checked: !settings.hotkeysEnabled) { [weak self] in
            self?.perform(.setHotkeysEnabled(nil))
        }
        menu.addItem(.separator())

        // Pin groups (spec 03, 3.5).
        let groupMenu = NSMenu()
        for group in pins.groups {
            let item = ClosureMenuItem(title: "\(group)  (\(pins.count(inGroup: group)))") { [weak self] in
                self?.perform(.group(.switchTo(group)))
            }
            item.state = group == pins.currentGroup ? .on : .off
            groupMenu.addItem(item)
        }
        groupMenu.addItem(.separator())
        groupMenu.addItem(ClosureMenuItem(title: L("Create New Group…")) { [weak self] in self?.promptNewGroup() })
        groupMenu.addItem(ClosureMenuItem(title: L("Rename “%@”…", pins.currentGroup)) { [weak self] in self?.promptRenameGroup() })
        let closeItem = ClosureMenuItem(title: L("Close “%@”…", pins.currentGroup)) { [weak self] in self?.confirmCloseGroup() }
        closeItem.isEnabled = pins.groups.count > 1
        groupMenu.addItem(closeItem)
        groupMenu.addItem(ClosureMenuItem(title: L("Destroy All Pins in This Group")) { [weak self] in self?.confirmClearGroup() })
        groupMenu.autoenablesItems = false
        let groupItem = NSMenuItem(title: L("Pin Groups"), action: nil, keyEquivalent: "")
        groupItem.image = NSImage(systemSymbolName: "square.stack", accessibilityDescription: nil)
        groupItem.submenu = groupMenu
        menu.addItem(groupItem)
        menu.addItem(.separator())

        add("Settings…", symbol: "gearshape") { [weak self] in self?.openSettings() }
        add("Shortcuts", symbol: "command") { [weak self] in self?.shortcutList.show() }
        add("Open Settings File", symbol: "doc.text") { [weak self] in self?.openSettingsFile() }
        add("Open Log", symbol: "list.bullet.rectangle") { NSWorkspace.shared.open(AppInfo.logURL) }
        add("Help", symbol: "questionmark.circle") { if let url = URL(string: AppInfo.helpPage) { NSWorkspace.shared.open(url) } }
        if let update = availableUpdate {
            add(L("Install Version %@…", update.version), symbol: "arrow.down.circle") { [weak self] in self?.offerUpdate(update) }
        }
        add("Check for Updates…", symbol: "arrow.triangle.2.circlepath") { [weak self] in self?.perform(.checkForUpdates) }
        menu.addItem(.separator())
        add("Quit ScreenShotX", symbol: "power") { NSApp.terminate(nil) }

        statusItem.menu = menu
        statusItem.button?.performClick(nil)
        // Detach again so that a left click goes back to starting a capture.
        statusItem.menu = nil
    }

    private func confirmClearGroup() {
        guard pins.visibleCount > 0 else { return }
        if pins.visibleCount > 1 {
            let alert = NSAlert()
            alert.messageText = L("Destroy all %d pins?", pins.visibleCount)
            alert.informativeText = L("Destroyed pins cannot be brought back.")
            alert.addButton(withTitle: L("Destroy"))
            alert.addButton(withTitle: L("Cancel"))
            NSApp.activate(ignoringOtherApps: true)
            guard alert.runModal() == .alertFirstButtonReturn else { return }
        }
        pins.clearGroup()
    }

    // MARK: Pin groups

    private func askForName(title: String, text: String, initial: String, button: String) -> String? {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = text
        let field = NSTextField(string: initial)
        field.frame = NSRect(x: 0, y: 0, width: 240, height: 24)
        alert.accessoryView = field
        alert.addButton(withTitle: button)
        alert.addButton(withTitle: L("Cancel"))
        alert.window.initialFirstResponder = field
        NSApp.activate(ignoringOtherApps: true)
        guard alert.runModal() == .alertFirstButtonReturn else { return nil }
        let name = PinManifest.normalized(field.stringValue)
        return name.isEmpty ? nil : name
    }

    private func promptNewGroup() {
        guard
            let name = askForName(
                title: L("New pin group"), text: L("Only the pins of the current group are shown."),
                initial: L("Group %d", pins.groups.count + 1), button: L("Create"))
        else { return }
        if !pins.createGroup(name) {
            notifyUser(title: L("The group was not created"), text: L("A group named “%@” already exists.", name))
        }
    }

    private func promptRenameGroup() {
        let old = pins.currentGroup
        guard let name = askForName(title: L("Rename “%@”", old), text: "", initial: old, button: L("Rename")), name != old
        else { return }
        if !pins.renameGroup(old, to: name) {
            notifyUser(title: L("The group was not renamed"), text: L("A group named “%@” already exists.", name))
        }
    }

    private func confirmCloseGroup() {
        let name = pins.currentGroup
        let count = pins.count(inGroup: name)
        if count > 0 {
            let alert = NSAlert()
            alert.messageText = count == 1 ? L("Close “%@” and destroy its pin?", name) : L("Close “%@” and destroy its %d pins?", name, count)
            alert.informativeText = L("Destroyed pins cannot be brought back.")
            alert.addButton(withTitle: L("Close Group"))
            alert.addButton(withTitle: L("Cancel"))
            NSApp.activate(ignoringOtherApps: true)
            guard alert.runModal() == .alertFirstButtonReturn else { return }
        }
        pins.closeGroup(name)
    }

    // MARK: Updates

    /// A newer release found by the last check.
    private var availableUpdate: ReleaseInfo?
    private var installingUpdate = false

    /// A quiet check at start-up, at most once a day (spec 06, 6.7).
    private func scheduleUpdateCheck() {
        guard settings.checkForUpdates else { return }
        if let last = state.lastUpdateCheck, Date().timeIntervalSince(last) < 24 * 3600 { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 8) { [weak self] in self?.checkForUpdates(silent: true) }
    }

    private func checkForUpdates(silent: Bool) {
        Updater.check { [weak self] outcome in
            guard let self else { return }
            self.state.lastUpdateCheck = Date()
            self.state.save()
            switch outcome {
            case .newer(let release):
                Log.info("Update available: \(release.version)")
                self.availableUpdate = release
                if silent {
                    let canInstall = Updater.obstacle(for: release) == nil
                    Notifier.shared.post(
                        title: L("ScreenShotX %@ is available", release.version),
                        body: canInstall
                            ? L("You have %@. Click to install it.", AppInfo.version)
                            : L("You have %@. Click to open the download page.", AppInfo.version),
                        action: "update")
                } else {
                    self.offerUpdate(release)
                }
            case .upToDate:
                self.availableUpdate = nil
                if !silent {
                    self.notifyUser(
                        title: L("ScreenShotX is up to date"), text: L("Version %@ is the newest release.", AppInfo.version))
                }
            case .failed(let reason):
                Log.warning("Update check failed: \(reason)")
                if !silent { self.notifyUser(title: L("The update check did not finish"), text: reason) }
            }
        }
    }

    /// Asks whether to install a release. A copy that cannot replace itself
    /// offers the download page instead (spec 06, 6.7).
    private func offerUpdate(_ release: ReleaseInfo) {
        guard !installingUpdate else { return }
        let page = release.htmlURL.flatMap { URL(string: $0) } ?? URL(string: AppInfo.releasesPage)
        let obstacle = Updater.obstacle(for: release)
        let alert = NSAlert()
        alert.messageText = L("ScreenShotX %@ is available", release.version)
        alert.informativeText =
            obstacle.map { L("You have %@. It cannot be installed from here: %@", AppInfo.version, $0) }
            ?? L(
                "You have %@. ScreenShotX will download the new version, check it and start again. Your pins are kept.",
                AppInfo.version)
        if obstacle == nil { alert.addButton(withTitle: L("Install and Restart")) }
        alert.addButton(withTitle: obstacle == nil ? L("Release Notes") : L("Open Download Page"))
        alert.addButton(withTitle: L("Later"))
        NSApp.activate(ignoringOtherApps: true)
        let answer = alert.runModal()
        let pageButton: NSApplication.ModalResponse = obstacle == nil ? .alertSecondButtonReturn : .alertFirstButtonReturn
        if obstacle == nil, answer == .alertFirstButtonReturn {
            installUpdate(release)
        } else if answer == pageButton, let page {
            NSWorkspace.shared.open(page)
        }
    }

    private func installUpdate(_ release: ReleaseInfo) {
        guard !installingUpdate else { return }
        guard session == nil else {
            notifyUser(
                title: L("Finish the capture first"), text: L("The update can be installed once the capture is closed."))
            return
        }
        installingUpdate = true
        Toast.show(L("Downloading ScreenShotX %@…", release.version), seconds: 4)
        Updater.install(release) { [weak self] result in
            guard let self else { return }
            self.installingUpdate = false
            switch result {
            case .success:
                Log.info("Update installed, restarting")
                Updater.relaunch()
            case .failure(let failure):
                Log.warning("Update failed: \(failure.message)")
                self.notifyUser(title: L("The update was not installed"), text: failure.message)
            }
        }
    }

    // MARK: Main menu

    /// The app has no menu bar of its own, but text fields in its windows
    /// find Cut, Copy, Paste and Undo through the main menu's key equivalents.
    private func buildMainMenu() {
        let main = NSMenu()
        let edit = NSMenu(title: L("Edit"))
        edit.addItem(withTitle: L("Undo"), action: Selector(("undo:")), keyEquivalent: "z")
        let redo = edit.addItem(withTitle: L("Redo"), action: Selector(("redo:")), keyEquivalent: "z")
        redo.keyEquivalentModifierMask = [.command, .shift]
        edit.addItem(.separator())
        edit.addItem(withTitle: L("Cut"), action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: L("Copy"), action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: L("Paste"), action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: L("Select All"), action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        let editItem = NSMenuItem(title: L("Edit"), action: nil, keyEquivalent: "")
        editItem.submenu = edit
        main.addItem(editItem)
        let window = NSMenu(title: L("Window"))
        window.addItem(withTitle: L("Close"), action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        let windowItem = NSMenuItem(title: L("Window"), action: nil, keyEquivalent: "")
        windowItem.submenu = window
        main.addItem(windowItem)
        NSApp.mainMenu = main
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
        Localization.shared.apply(setting: edited.language)
        state.regionHistory.limit = edited.maxHistoryAreas
        pins?.settings = edited
        hotCorners.configure(edited.hotCorners, enabled: edited.hotCornersEnabled)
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
            notifyUser(title: L("Settings could not be saved"), text: String(describing: error))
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
            let cornersChanged =
                updated.hotCorners != self.settings.hotCorners
                || updated.hotCornersEnabled != self.settings.hotCornersEnabled
            self.settings = updated
            Localization.shared.apply(setting: updated.language)
            self.state.regionHistory.limit = updated.maxHistoryAreas
            self.saveSettings()
            if cornersChanged { self.hotCorners.configure(updated.hotCorners, enabled: updated.hotCornersEnabled) }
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
