import AppKit
import Carbon.HIToolbox
import ScreenShotXCore

/// Global hotkeys through Carbon's `RegisterEventHotKey`, which needs no
/// accessibility permission and reports conflicts through its status code.
final class HotKeyCenter {
    static let shared = HotKeyCenter()

    private var references: [UInt32: EventHotKeyRef] = [:]
    private var handlers: [UInt32: () -> Void] = [:]
    private var nextIdentifier: UInt32 = 1
    private var handlerInstalled = false
    private let signature: OSType = 0x5353_5858  // 'SSXX'

    /// Registers a hotkey. Returns false when the system refuses it, which
    /// usually means another application already owns the combination.
    @discardableResult
    func register(_ combo: KeyCombo, handler: @escaping () -> Void) -> Bool {
        installHandlerIfNeeded()
        let identifier = nextIdentifier
        nextIdentifier += 1
        var reference: EventHotKeyRef?
        let status = RegisterEventHotKey(
            UInt32(combo.keyCode), carbonModifiers(combo.modifiers),
            EventHotKeyID(signature: signature, id: identifier),
            GetApplicationEventTarget(), 0, &reference)
        guard status == noErr, let reference else {
            Log.warning("Hotkey \(combo.displayString) could not be registered (status \(status))")
            return false
        }
        references[identifier] = reference
        handlers[identifier] = handler
        return true
    }

    func unregisterAll() {
        for reference in references.values { UnregisterEventHotKey(reference) }
        references.removeAll()
        handlers.removeAll()
    }

    fileprivate func fire(_ identifier: UInt32) {
        handlers[identifier]?()
    }

    private func carbonModifiers(_ modifiers: KeyModifiers) -> UInt32 {
        var value: UInt32 = 0
        if modifiers.contains(.command) { value |= UInt32(cmdKey) }
        if modifiers.contains(.shift) { value |= UInt32(shiftKey) }
        if modifiers.contains(.option) { value |= UInt32(optionKey) }
        if modifiers.contains(.control) { value |= UInt32(controlKey) }
        return value
    }

    private func installHandlerIfNeeded() {
        guard !handlerInstalled else { return }
        handlerInstalled = true
        var eventType = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(
            GetApplicationEventTarget(),
            { _, event, _ -> OSStatus in
                var hotKeyID = EventHotKeyID()
                let status = GetEventParameter(
                    event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                    MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
                if status == noErr {
                    let identifier = hotKeyID.id
                    DispatchQueue.main.async { HotKeyCenter.shared.fire(identifier) }
                }
                return noErr
            }, 1, &eventType, nil, nil)
    }
}
