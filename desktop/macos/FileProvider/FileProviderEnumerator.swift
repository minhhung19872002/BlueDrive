import FileProvider

/// Lists a folder (its children) or the working set (every item, then the changes since an anchor). The bridge answers from the account's
/// remote tree, kept current from the server's change feed; when it changes, the Desktop app signals the working set.
final class FileProviderEnumerator: NSObject, NSFileProviderEnumerator {
    private let container: NSFileProviderItemIdentifier
    private let bridge: BridgeClient

    init(container: NSFileProviderItemIdentifier, bridge: BridgeClient) {
        self.container = container
        self.bridge = bridge
    }

    func invalidate() {}

    func enumerateItems(for observer: NSFileProviderEnumerationObserver, startingAt page: NSFileProviderPage) {
        do {
            let items: [[String: Any]]
            if container == .workingSet {
                items = (try bridge.call("all") as? [String: Any])?["items"] as? [[String: Any]] ?? []
            } else if container == .trashContainer {
                items = [] // deleted items go to BlueDrive's own trash (on the web)
            } else {
                items = try bridge.call("list", ["parent": FileProviderItem.raw(container)]) as? [[String: Any]] ?? []
            }
            // Pages of 500: large folders do not arrive as one huge message to the system.
            let first = page.rawValue == NSFileProviderPage.initialPageSortedByName as Data || page.rawValue == NSFileProviderPage.initialPageSortedByDate as Data
            let start = first ? 0 : (Int(String(decoding: page.rawValue, as: UTF8.self)) ?? 0)
            let end = min(start + 500, items.count)
            observer.didEnumerate(items[start..<end].map { FileProviderItem($0) })
            observer.finishEnumerating(upTo: end < items.count ? NSFileProviderPage(rawValue: Data(String(end).utf8)) : nil)
        } catch {
            observer.finishEnumeratingWithError(error)
        }
    }

    func enumerateChanges(for observer: NSFileProviderChangeObserver, from anchor: NSFileProviderSyncAnchor) {
        do {
            let since = String(decoding: anchor.rawValue, as: UTF8.self)
            let changes = try bridge.call("changes", ["since": since]) as? [String: Any] ?? [:]
            let updated = (changes["updated"] as? [[String: Any]] ?? []).map { FileProviderItem($0) }
            let deleted = (changes["deleted"] as? [String] ?? []).map { NSFileProviderItemIdentifier($0) }
            if !updated.isEmpty { observer.didUpdate(updated) }
            if !deleted.isEmpty { observer.didDeleteItems(withIdentifiers: deleted) }
            let next = changes["anchor"] as? String ?? since
            observer.finishEnumeratingChanges(upTo: NSFileProviderSyncAnchor(rawValue: Data(next.utf8)), moreComing: false)
        } catch {
            observer.finishEnumeratingWithError(error)
        }
    }

    func currentSyncAnchor(completionHandler: @escaping (NSFileProviderSyncAnchor?) -> Void) {
        let anchor = (try? bridge.call("anchor")) as? String
        completionHandler(anchor.map { NSFileProviderSyncAnchor(rawValue: Data($0.utf8)) })
    }
}
