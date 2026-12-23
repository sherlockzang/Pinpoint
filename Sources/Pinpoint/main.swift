import AppKit
import Foundation
import PinpointCore

let args = CommandLine.arguments

// Every process reads the language first, before any menu or view creates its text.
do {
    let store = PinpointConfigStore()
    store.keepChineseWhenUpdating(hasEarlierCaptures: !CaptureStorage().loadHistory().isEmpty)
    store.applyLanguage()
}

if args.contains("--settings") {
    MainActor.assumeIsolated {
        let app = NSApplication.shared
        let delegate = SettingsProcessDelegate()
        app.delegate = delegate
        app.run()
    }
} else if args.contains("--capture") {
    MainActor.assumeIsolated {
        let app = NSApplication.shared
        let delegate = CaptureSessionDelegate(mode: .newCapture)
        app.delegate = delegate
        app.run()
    }
} else if let editIndex = args.firstIndex(of: "--edit"),
          editIndex + 1 < args.count,
          let sessionID = UUID(uuidString: args[editIndex + 1]) {
    MainActor.assumeIsolated {
        let app = NSApplication.shared
        let delegate = CaptureSessionDelegate(mode: .reopen(sessionID))
        app.delegate = delegate
        app.run()
    }
} else {
    // Single-instance guard for the resident menu bar daemon.
    if PinpointIPC.readLiveMainPID(excluding: getpid()) != nil {
        DistributedNotificationCenter.default().postNotificationName(
            PinpointIPC.reopenNotification,
            object: nil,
            userInfo: nil,
            deliverImmediately: true
        )
        exit(0)
    }

    MainActor.assumeIsolated {
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.delegate = delegate
        app.run()
    }
}
