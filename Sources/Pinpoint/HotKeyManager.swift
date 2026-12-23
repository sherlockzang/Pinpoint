import Carbon.HIToolbox
import Foundation
import PinpointCore

/// Global hotkey registration via Carbon `RegisterEventHotKey`.
/// Requires zero Accessibility permissions and minimal memory overhead.
@MainActor
final class HotKeyManager {
    private static let signature: OSType = 0x504E5054 // 'PNPT'
    private static let captureHotKeyID: UInt32 = 1

    private var hotKeyRef: EventHotKeyRef?
    private var eventHandlerRef: EventHandlerRef?
    private var handler: (@MainActor () -> Void)?

    private static weak var sharedInstance: HotKeyManager?

    init() {
        Self.sharedInstance = self
    }

    @discardableResult
    func register(shortcut: HotKeyShortcut, handler: @escaping @MainActor () -> Void) -> Bool {
        unregister()
        self.handler = handler
        guard shortcut.isValid else { return false }

        if eventHandlerRef == nil {
            var eventType = EventTypeSpec(
                eventClass: OSType(kEventClassKeyboard),
                eventKind: UInt32(kEventHotKeyPressed)
            )
            let callback: EventHandlerUPP = { _, event, _ in
                guard let event else { return OSStatus(eventNotHandledErr) }
                var hotKeyID = EventHotKeyID()
                let status = GetEventParameter(
                    event,
                    EventParamName(kEventParamDirectObject),
                    EventParamType(typeEventHotKeyID),
                    nil,
                    MemoryLayout<EventHotKeyID>.size,
                    nil,
                    &hotKeyID
                )
                guard status == noErr,
                      hotKeyID.signature == HotKeyManager.signature,
                      hotKeyID.id == HotKeyManager.captureHotKeyID else {
                    return OSStatus(eventNotHandledErr)
                }

                DispatchQueue.main.async {
                    MainActor.assumeIsolated {
                        HotKeyManager.sharedInstance?.handler?()
                    }
                }
                return noErr
            }

            let installStatus = InstallEventHandler(
                GetApplicationEventTarget(),
                callback,
                1,
                &eventType,
                nil,
                &eventHandlerRef
            )
            if installStatus != noErr {
                eventHandlerRef = nil
                return false
            }
        }

        let hotKeyID = EventHotKeyID(signature: Self.signature, id: Self.captureHotKeyID)
        var ref: EventHotKeyRef?
        let regStatus = RegisterEventHotKey(
            shortcut.keyCode,
            shortcut.carbonModifiers,
            hotKeyID,
            GetApplicationEventTarget(),
            0,
            &ref
        )

        if regStatus == noErr, let ref {
            hotKeyRef = ref
            return true
        }
        hotKeyRef = nil
        return false
    }

    func unregister() {
        if let ref = hotKeyRef {
            UnregisterEventHotKey(ref)
            hotKeyRef = nil
        }
    }

    func teardown() {
        unregister()
        if let handlerRef = eventHandlerRef {
            RemoveEventHandler(handlerRef)
            eventHandlerRef = nil
        }
        handler = nil
    }
}
