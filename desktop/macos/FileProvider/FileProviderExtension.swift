import FileProvider
import Foundation

/// BlueDrive's File Provider (Sync-Phase 10, files on demand on macOS like OneDrive): the folder in Finder's sidebar ("Vị trí" →
/// BlueDrive) lists every file of the account; contents download when a file is opened and can be freed ("Xoá bản tải về"). Every
/// operation goes to the BlueDrive Desktop agent through BridgeClient; the agent does the HTTP calls with the account's sign-in.
final class FileProviderExtension: NSObject, NSFileProviderReplicatedExtension {
    private let domain: NSFileProviderDomain
    private let bridge: BridgeClient
    private let queue = DispatchQueue(label: "vn.bluestar.bluedrive.fileprovider", qos: .userInitiated, attributes: .concurrent)

    required init(domain: NSFileProviderDomain) {
        self.domain = domain
        bridge = BridgeClient(domain: domain)
        super.init()
    }

    func invalidate() {}

    /// Runs a bridge call off the caller's thread; the returned progress lets the system cancel and show progress.
    private func run(_ work: @escaping () -> Void) -> Progress {
        let progress = Progress(totalUnitCount: 1)
        queue.async {
            work()
            progress.completedUnitCount = 1
        }
        return progress
    }

    private func object(_ value: Any?) throws -> [String: Any] {
        guard let o = value as? [String: Any] else { throw NSFileProviderError(.noSuchItem) }
        return o
    }

    func item(for identifier: NSFileProviderItemIdentifier, request: NSFileProviderRequest,
              completionHandler: @escaping (NSFileProviderItem?, Error?) -> Void) -> Progress {
        run {
            do { completionHandler(FileProviderItem(try self.object(self.bridge.call("item", ["item": FileProviderItem.raw(identifier)]))), nil) }
            catch { completionHandler(nil, error) }
        }
    }

    func fetchContents(for itemIdentifier: NSFileProviderItemIdentifier, version requestedVersion: NSFileProviderItemVersion?,
                       request: NSFileProviderRequest, completionHandler: @escaping (URL?, NSFileProviderItem?, Error?) -> Void) -> Progress {
        run {
            do {
                let dir = try NSFileProviderManager(for: self.domain)?.temporaryDirectoryURL() ?? FileManager.default.temporaryDirectory
                let url = dir.appendingPathComponent(UUID().uuidString)
                let item = FileProviderItem(try self.object(self.bridge.call("fetch", ["item": itemIdentifier.rawValue, "path": url.path])))
                completionHandler(url, item, nil)
            } catch {
                completionHandler(nil, nil, error)
            }
        }
    }

    func createItem(basedOn itemTemplate: NSFileProviderItem, fields: NSFileProviderItemFields, contents url: URL?,
                    options: NSFileProviderCreateItemOptions = [], request: NSFileProviderRequest,
                    completionHandler: @escaping (NSFileProviderItem?, NSFileProviderItemFields, Bool, Error?) -> Void) -> Progress {
        run {
            do {
                let folder = itemTemplate.contentType == .folder
                var args: [String: Any] = ["parent": FileProviderItem.raw(itemTemplate.parentItemIdentifier), "name": itemTemplate.filename, "folder": folder]
                if let url, !folder { args["path"] = url.path }
                let created = FileProviderItem(try self.object(self.bridge.call("create", args)))
                completionHandler(created, [], false, nil)
            } catch {
                completionHandler(nil, [], false, error)
            }
        }
    }

    func modifyItem(_ item: NSFileProviderItem, baseVersion version: NSFileProviderItemVersion, changedFields: NSFileProviderItemFields,
                    contents newContents: URL?, options: NSFileProviderModifyItemOptions = [], request: NSFileProviderRequest,
                    completionHandler: @escaping (NSFileProviderItem?, NSFileProviderItemFields, Bool, Error?) -> Void) -> Progress {
        run {
            do {
                // The server revision the change is based on (If-Match): a newer server version is a conflict, never overwritten.
                let revision = version.contentVersion.count == 8 ? version.contentVersion.withUnsafeBytes { Int64(bigEndian: $0.loadUnaligned(as: Int64.self)) } : 0
                var args: [String: Any] = ["item": item.itemIdentifier.rawValue, "revision": revision]
                if changedFields.contains(.contents), let newContents { args["path"] = newContents.path }
                if changedFields.contains(.filename) { args["name"] = item.filename }
                if changedFields.contains(.parentItemIdentifier) { args["parent"] = FileProviderItem.raw(item.parentItemIdentifier) }
                let updated = FileProviderItem(try self.object(self.bridge.call("modify", args)))
                // Other fields (tags, last used date…) stay on the Mac only.
                completionHandler(updated, changedFields.subtracting([.contents, .filename, .parentItemIdentifier]), false, nil)
            } catch {
                completionHandler(nil, [], false, error)
            }
        }
    }

    func deleteItem(identifier: NSFileProviderItemIdentifier, baseVersion version: NSFileProviderItemVersion,
                    options: NSFileProviderDeleteItemOptions = [], request: NSFileProviderRequest,
                    completionHandler: @escaping (Error?) -> Void) -> Progress {
        run {
            do {
                let revision = version.contentVersion.count == 8 ? version.contentVersion.withUnsafeBytes { Int64(bigEndian: $0.loadUnaligned(as: Int64.self)) } : 0
                _ = try self.bridge.call("delete", ["item": identifier.rawValue, "revision": revision])
                completionHandler(nil)
            } catch {
                completionHandler(error)
            }
        }
    }

    func enumerator(for containerItemIdentifier: NSFileProviderItemIdentifier, request: NSFileProviderRequest) throws -> NSFileProviderEnumerator {
        FileProviderEnumerator(container: containerItemIdentifier, bridge: bridge)
    }
}
