import FileProvider
import UniformTypeIdentifiers

/// An item of the bridge's tree ({"id","parent","name","folder","revision","size","modified","canEdit","canDownload"}).
final class FileProviderItem: NSObject, NSFileProviderItem {
    let itemIdentifier: NSFileProviderItemIdentifier
    let parentItemIdentifier: NSFileProviderItemIdentifier
    let filename: String
    let isFolder: Bool
    let revision: Int64
    let size: Int64
    let modified: Date?
    let canEdit: Bool
    let canDownload: Bool

    init(_ json: [String: Any]) {
        itemIdentifier = FileProviderItem.identifier(json["id"] as? String ?? "root")
        parentItemIdentifier = FileProviderItem.identifier(json["parent"] as? String ?? "root")
        filename = json["name"] as? String ?? "BlueDrive"
        isFolder = json["folder"] as? Bool ?? false
        revision = (json["revision"] as? NSNumber)?.int64Value ?? 1
        size = (json["size"] as? NSNumber)?.int64Value ?? 0
        let ms = (json["modified"] as? NSNumber)?.doubleValue ?? 0
        modified = ms > 0 ? Date(timeIntervalSince1970: ms / 1000) : nil
        canEdit = json["canEdit"] as? Bool ?? false
        canDownload = json["canDownload"] as? Bool ?? true
    }

    /// The bridge names the root container "root"; everything else keeps its id ("r:<root>" for a workspace, the server id otherwise).
    static func identifier(_ raw: String) -> NSFileProviderItemIdentifier { raw == "root" ? .rootContainer : NSFileProviderItemIdentifier(raw) }
    static func raw(_ identifier: NSFileProviderItemIdentifier) -> String { identifier == .rootContainer ? "root" : identifier.rawValue }

    var contentType: UTType {
        isFolder ? .folder : (UTType(filenameExtension: (filename as NSString).pathExtension) ?? .data)
    }

    var documentSize: NSNumber? { isFolder ? nil : NSNumber(value: size) }
    var contentModificationDate: Date? { modified }

    /// A revision of the server is both the content and the metadata version (a rename makes a new revision too).
    var itemVersion: NSFileProviderItemVersion {
        let v = withUnsafeBytes(of: revision.bigEndian) { Data($0) }
        return NSFileProviderItemVersion(contentVersion: v, metadataVersion: v + Data(filename.utf8))
    }

    /// "Chỉ xem" items are read only on the Mac; a view-only file (no download right) cannot be opened from the disk at all.
    var capabilities: NSFileProviderItemCapabilities {
        var c: NSFileProviderItemCapabilities = isFolder ? [.allowsReading, .allowsContentEnumerating] : (canDownload ? [.allowsReading] : [])
        if canEdit {
            c.formUnion([.allowsRenaming, .allowsReparenting, .allowsDeleting])
            c.formUnion(isFolder ? [.allowsAddingSubItems] : [.allowsWriting])
        }
        return c
    }
}
