import FileProvider
import Foundation

/// The app group shared by BlueDrive.app and this extension (the bridge's socket lives in its container). Set at build time with
/// BLUEDRIVE_APP_GROUP (build-fileprovider.sh writes it into Info.plist as BlueDriveAppGroup).
let appGroup = (Bundle.main.object(forInfoDictionaryKey: "BlueDriveAppGroup") as? String) ?? "group.vn.bluestar.bluedrive"

/// Talks to the BlueDrive Desktop agent's File Provider bridge (FileProviderBridge.cs): one JSON object per line each way over a Unix
/// socket in the app group container. The socket name derives from the domain identifier (the account id) exactly like
/// FileProviderBridge.SocketPathFor: "fp-" + the first 8 hex digits + ".sock" (macOS limits socket paths to 104 bytes).
final class BridgeClient {
    private let socketPath: String
    private var nextId = 0
    private let lock = NSLock()

    init(domain: NSFileProviderDomain) {
        let container = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: appGroup)
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Group Containers/\(appGroup)")
        let id = domain.identifier.rawValue.replacingOccurrences(of: "-", with: "").lowercased()
        socketPath = container.appendingPathComponent("fp-\(id.prefix(8)).sock").path
    }

    /// One request, one answer (a connection per call: the extension is started and stopped by the system at any time).
    func call(_ op: String, _ args: [String: Any] = [:]) throws -> Any? {
        lock.lock()
        nextId += 1
        let id = nextId
        lock.unlock()
        var request = args
        request["id"] = id
        request["op"] = op
        var line = try JSONSerialization.data(withJSONObject: request)
        line.append(0x0A)

        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { throw NSFileProviderError(.serverUnreachable) }
        defer { close(fd) }
        var address = sockaddr_un()
        address.sun_family = sa_family_t(AF_UNIX)
        let pathBytes = Array(socketPath.utf8)
        guard pathBytes.count < MemoryLayout.size(ofValue: address.sun_path) else { throw NSFileProviderError(.serverUnreachable) }
        withUnsafeMutableBytes(of: &address.sun_path) { raw in
            raw.copyBytes(from: pathBytes)
            raw[pathBytes.count] = 0
        }
        let connected = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
        // The agent is not running (BlueDrive closed, signed out): the system shows the domain as unreachable and retries later.
        guard connected == 0 else { throw NSFileProviderError(.serverUnreachable) }

        try line.withUnsafeBytes { raw in
            var sent = 0
            while sent < raw.count {
                let n = write(fd, raw.baseAddress!.advanced(by: sent), raw.count - sent)
                if n <= 0 { throw NSFileProviderError(.serverUnreachable) }
                sent += n
            }
        }
        var answer = Data()
        var buffer = [UInt8](repeating: 0, count: 64 * 1024)
        while true {
            let n = read(fd, &buffer, buffer.count)
            if n <= 0 { break }
            answer.append(contentsOf: buffer[0..<n])
            if buffer[n - 1] == 0x0A { break }
        }
        guard let object = try JSONSerialization.jsonObject(with: answer) as? [String: Any] else { throw NSFileProviderError(.serverUnreachable) }
        if object["ok"] as? Bool == true { return object["result"] is NSNull ? nil : object["result"] }
        let error = object["error"] as? [String: Any]
        throw BridgeClient.map(code: error?["code"] as? String ?? "failed", message: error?["message"] as? String ?? "")
    }

    /// The bridge's error codes as the errors the File Provider framework knows how to show and retry.
    static func map(code: String, message: String) -> Error {
        switch code {
        case "no_such_item": return NSFileProviderError(.noSuchItem)
        case "name_conflict": return NSFileProviderError(.filenameCollision)
        case "anchor_expired": return NSFileProviderError(.syncAnchorExpired)
        case "server_unreachable": return NSFileProviderError(.serverUnreachable)
        case "not_allowed": return NSError(domain: NSCocoaErrorDomain, code: NSFeatureUnsupportedError, userInfo: [NSLocalizedDescriptionKey: message])
        case "version_conflict": return NSFileProviderError(.cannotSynchronize)
        default: return NSError(domain: "vn.bluestar.bluedrive", code: 1, userInfo: [NSLocalizedDescriptionKey: message])
        }
    }
}
