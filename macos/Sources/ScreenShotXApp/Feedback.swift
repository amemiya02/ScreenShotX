import AppKit
import UserNotifications

/// System notifications (spec 01, 1.11: the quick-save notification shows the
/// path, and clicking it reveals the file).
final class Notifier: NSObject, UNUserNotificationCenterDelegate {
    static let shared = Notifier()
    private var authorized: Bool?
    /// Notifications need a bundle identity; a bare executable has none.
    private var available: Bool { Bundle.main.bundleIdentifier != nil }

    func start() {
        guard available else { return }
        UNUserNotificationCenter.current().delegate = self
    }

    /// Called on the main thread when a notification posted with an `action`
    /// is clicked.
    var onAction: ((String) -> Void)?

    /// Posts a notification. `revealPath` is a file to show in Finder when the
    /// notification is clicked; `link` is a page to open instead; `action` is
    /// handed to `onAction`.
    func post(title: String, body: String, revealPath: String? = nil, link: String? = nil, action: String? = nil) {
        guard available else {
            Log.info("Notification (not shown, no bundle): \(title)")
            return
        }
        let center = UNUserNotificationCenter.current()
        let send = {
            let content = UNMutableNotificationContent()
            content.title = title
            content.body = body
            if let revealPath { content.userInfo["reveal"] = revealPath }
            if let link { content.userInfo["link"] = link }
            if let action { content.userInfo["action"] = action }
            center.add(UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)) { error in
                if let error { Log.warning("Notification not delivered: \(error.localizedDescription)") }
            }
        }
        if authorized == true {
            send()
            return
        }
        center.requestAuthorization(options: [.alert]) { [weak self] granted, _ in
            DispatchQueue.main.async {
                self?.authorized = granted
                if granted {
                    send()
                } else {
                    Log.info("Notifications are turned off for ScreenShotX in System Settings")
                }
            }
        }
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter, willPresent notification: UNNotification,
        withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void
    ) {
        // The app is always "in front" as far as the system is concerned.
        completionHandler([.banner])
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse,
        withCompletionHandler completionHandler: @escaping () -> Void
    ) {
        let info = response.notification.request.content.userInfo
        DispatchQueue.main.async {
            if let action = info["action"] as? String {
                self.onAction?(action)
            } else if let path = info["reveal"] as? String {
                NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: path)])
            } else if let link = info["link"] as? String, let url = URL(string: link) {
                NSWorkspace.shared.open(url)
            }
        }
        completionHandler()
    }
}

/// A one-line message that appears on screen for a moment and takes no input
/// (spec 03, 3.3: toggling click-through shows a text hint).
enum Toast {
    private static var panel: NSPanel?
    private static var generation = 0

    static func show(_ message: String, near point: CGPoint? = nil, seconds: TimeInterval = 1.4) {
        panel?.orderOut(nil)
        let label = NSTextField(labelWithString: message)
        label.font = .systemFont(ofSize: 13, weight: .medium)
        label.textColor = .labelColor
        label.sizeToFit()
        let size = CGSize(width: ceil(label.frame.width) + 36, height: ceil(label.frame.height) + 20)
        label.frame.origin = CGPoint(x: 18, y: (size.height - label.frame.height) / 2)
        let content: NSView
        if #available(macOS 26.0, *) {
            // Liquid Glass, as the system's own transient messages.
            let glass = NSGlassEffectView(frame: CGRect(origin: .zero, size: size))
            glass.cornerRadius = size.height / 2
            let inner = NSView(frame: glass.bounds)
            inner.addSubview(label)
            glass.contentView = inner
            content = glass
        } else {
            let effect = NSVisualEffectView(frame: CGRect(origin: .zero, size: size))
            effect.material = .hudWindow
            effect.blendingMode = .behindWindow
            effect.state = .active
            effect.wantsLayer = true
            effect.layer?.cornerRadius = size.height / 2
            effect.layer?.masksToBounds = true
            effect.addSubview(label)
            content = effect
        }

        let screen =
            NSScreen.screens.first { $0.cgFrame.contains(point ?? Coordinates.pointer) } ?? NSScreen.screens.first
        let visible = screen?.cgFrame ?? CGRect(x: 0, y: 0, width: 1440, height: 900)
        var origin = CGPoint(x: visible.midX - size.width / 2, y: visible.minY + visible.height * 0.78)
        if let point {
            origin = CGPoint(x: point.x - size.width / 2, y: point.y + 24)
            origin.x = min(max(origin.x, visible.minX + 8), visible.maxX - size.width - 8)
            origin.y = min(max(origin.y, visible.minY + 8), visible.maxY - size.height - 8)
        }
        let toast = NSPanel(
            contentRect: Coordinates.toAppKit(CGRect(origin: origin, size: size)),
            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        toast.isOpaque = false
        toast.backgroundColor = .clear
        toast.hasShadow = true
        toast.level = .statusBar
        toast.ignoresMouseEvents = true
        toast.isReleasedWhenClosed = false
        toast.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle, .stationary]
        toast.contentView = content
        toast.alphaValue = 0
        toast.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.16
            toast.animator().alphaValue = 1
        }
        panel = toast
        generation += 1
        let token = generation
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds) {
            guard token == generation, let shown = panel else { return }
            panel = nil
            NSAnimationContext.runAnimationGroup(
                { context in
                    context.duration = 0.22
                    shown.animator().alphaValue = 0
                }, completionHandler: { shown.orderOut(nil) })
        }
    }
}

/// Remembers which application was in front before one of our dialogs made
/// this app active, and gives it the keyboard back afterwards. The app has no
/// Dock icon, so without this the user would be left with nothing active.
struct FocusKeeper {
    private let previous: NSRunningApplication?

    init() {
        let front = NSWorkspace.shared.frontmostApplication
        previous = front?.processIdentifier == ProcessInfo.processInfo.processIdentifier ? nil : front
    }

    func restore() {
        guard NSApp.isActive, let previous, !previous.isTerminated else { return }
        previous.activate()
    }
}

enum Sounds {
    /// A short system sound for a finished capture (spec 01, 1.11).
    static func playCapture() {
        NSSound(named: "Tink")?.play()
    }
}

enum Printing {
    /// Sends an image to the print panel (spec 04: Mod+P).
    static func print(_ output: OutputImage) {
        let size = output.pointSize
        let view = NSImageView(frame: CGRect(origin: .zero, size: size))
        view.image = NSImage(cgImage: output.image, size: size)
        view.imageScaling = .scaleProportionallyUpOrDown
        let info = NSPrintInfo.shared.copy() as? NSPrintInfo ?? NSPrintInfo.shared
        info.horizontalPagination = .fit
        info.verticalPagination = .fit
        info.isHorizontallyCentered = true
        info.isVerticallyCentered = true
        let focus = FocusKeeper()
        NSApp.activate(ignoringOtherApps: true)
        let operation = NSPrintOperation(view: view, printInfo: info)
        operation.showsPrintPanel = true
        operation.run()
        focus.restore()
    }
}
