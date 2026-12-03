import AppKit
import ApplicationServices

/// Finds the UI element under a point through the Accessibility API
/// (spec 01, 1.5).
///
/// Asking another application about its interface is a round trip into that
/// application and can be slow or never answer, so every query runs off the
/// main thread with a short timeout, and only the newest answer is delivered.
final class ElementDetector {
    static var isTrusted: Bool { AXIsProcessTrusted() }

    /// Shows the system prompt that leads to the Accessibility settings.
    static func requestTrust() {
        let key = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
        _ = AXIsProcessTrustedWithOptions([key: true] as CFDictionary)
    }

    private let queue = DispatchQueue(label: "screenshotx.accessibility", qos: .userInitiated)
    private var busy = false
    private var waiting: (point: CGPoint, pid: pid_t)?
    private var generation = 0
    /// Called on the main thread with the element's frame in global
    /// top-left-origin points, or nil when there is none.
    var onResult: ((CGRect?) -> Void)?

    /// Asks for the element of application `pid` at `point`. A query made
    /// while another is running replaces any that is still waiting.
    func query(at point: CGPoint, pid: pid_t) {
        if busy {
            waiting = (point, pid)
            return
        }
        busy = true
        generation += 1
        let token = generation
        queue.async {
            let frame = Self.elementFrame(at: point, pid: pid)
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.busy = false
                if let next = self.waiting {
                    self.waiting = nil
                    self.query(at: next.point, pid: next.pid)
                } else if token == self.generation {
                    self.onResult?(frame)
                }
            }
        }
    }

    /// Drops any answer still on its way.
    func cancel() {
        generation += 1
        waiting = nil
    }

    private static func elementFrame(at point: CGPoint, pid: pid_t) -> CGRect? {
        let application = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(application, 0.2)
        var found: AXUIElement?
        guard AXUIElementCopyElementAtPosition(application, Float(point.x), Float(point.y), &found) == .success,
            let element = found
        else { return nil }
        AXUIElementSetMessagingTimeout(element, 0.2)
        var positionValue: CFTypeRef?, sizeValue: CFTypeRef?
        guard
            AXUIElementCopyAttributeValue(element, kAXPositionAttribute as CFString, &positionValue) == .success,
            AXUIElementCopyAttributeValue(element, kAXSizeAttribute as CFString, &sizeValue) == .success,
            let positionValue, let sizeValue,
            CFGetTypeID(positionValue) == AXValueGetTypeID(), CFGetTypeID(sizeValue) == AXValueGetTypeID()
        else { return nil }
        var position = CGPoint.zero, size = CGSize.zero
        // swiftlint:disable force_cast
        guard AXValueGetValue(positionValue as! AXValue, .cgPoint, &position),
            AXValueGetValue(sizeValue as! AXValue, .cgSize, &size), size.width >= 2, size.height >= 2
        else { return nil }
        // swiftlint:enable force_cast
        return CGRect(origin: position, size: size)
    }
}
