import AppKit
import ScreenShotXCore

// Entry point. One process owns the status item and the pins; any later
// invocation hands its command to that process and exits (spec 04, 4.4).

/// Launch Services adds arguments of its own (e.g. `-psn_…`, `-NSDocument…`)
/// that are not commands.
let arguments = CommandLine.arguments.dropFirst().filter { !$0.hasPrefix("-psn") && !$0.hasPrefix("-NS") && !$0.hasPrefix("-Apple") }

if arguments.contains("--help") || arguments.contains("-h") {
    print(CommandParser.usage)
    exit(0)
}
if arguments.contains("--version") {
    print("\(AppInfo.name) \(AppInfo.version)")
    exit(0)
}

var command: Command?
if !arguments.isEmpty {
    do {
        command = try CommandParser.parse(Array(arguments))
            .resolvingPaths(relativeTo: FileManager.default.currentDirectoryPath)
    } catch {
        FileHandle.standardError.write("screenshotx: \(error)\n\n\(CommandParser.usage)\n".data(using: .utf8)!)
        exit(2)
    }
}

/// An advisory lock held for the life of the first instance.
func acquireInstanceLock() -> Bool {
    let descriptor = open(AppInfo.lockURL.path, O_CREAT | O_RDWR, 0o600)
    guard descriptor >= 0 else { return true }
    // The descriptor is deliberately never closed: the lock lives as long as
    // the process does and is released by the kernel when it exits.
    return flock(descriptor, LOCK_EX | LOCK_NB) == 0
}

if !acquireInstanceLock() {
    guard let command else {
        print("\(AppInfo.name) is already running.")
        exit(0)
    }
    guard let data = try? JSONEncoder().encode(command), let json = String(data: data, encoding: .utf8) else {
        exit(1)
    }
    DistributedNotificationCenter.default().postNotificationName(
        AppInfo.commandNotification, object: nil, userInfo: ["command": json], deliverImmediately: true)
    // Give the notification a moment to leave this process before exiting.
    RunLoop.current.run(until: Date().addingTimeInterval(0.15))
    exit(0)
}

if case .quit = command {
    // Nothing is running, so there is nothing to quit.
    exit(0)
}

// Top-level code runs on the main thread; say so to the compiler.
MainActor.assumeIsolated {
    let application = NSApplication.shared
    let delegate = AppDelegate()
    delegate.launchCommand = command
    application.delegate = delegate
    // No Dock icon and no main menu: the app lives in the menu bar.
    application.setActivationPolicy(.accessory)
    application.run()
}
