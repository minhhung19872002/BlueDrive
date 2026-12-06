import FileProvider
import Foundation

// bluedrive-fp: the BlueDrive Desktop app (.NET) manages its File Provider domains through this small tool inside the app bundle
// (Contents/MacOS), because NSFileProviderManager is an Objective-C API of the app containing the extension.
//   bluedrive-fp add <account-id> <display name>   the account appears in Finder (Vị trí → BlueDrive - <name>)
//   bluedrive-fp remove <account-id>                sign out / remote wipe: the domain and its local copies go
//   bluedrive-fp signal <account-id>                the tree changed: the system asks the extension for the changes
// Exit code 0 on success, 1 on a File Provider error (printed on stderr), 2 on bad arguments.

func wait(_ body: (@escaping (Error?) -> Void) -> Void) -> Error? {
    let done = DispatchSemaphore(value: 0)
    var failure: Error?
    body { error in
        failure = error
        done.signal()
    }
    done.wait()
    return failure
}

let args = CommandLine.arguments
guard args.count >= 3 else {
    FileHandle.standardError.write(Data("usage: bluedrive-fp add|remove|signal <account-id> [display name]\n".utf8))
    exit(2)
}
let id = NSFileProviderDomainIdentifier(args[2])
let error: Error?
switch args[1] {
case "add":
    let name = args.count > 3 ? args[3] : "BlueDrive"
    error = wait { NSFileProviderManager.add(NSFileProviderDomain(identifier: id, displayName: name), completionHandler: $0) }
case "remove":
    error = wait { NSFileProviderManager.remove(NSFileProviderDomain(identifier: id, displayName: ""), completionHandler: $0) }
case "signal":
    if let manager = NSFileProviderManager(for: NSFileProviderDomain(identifier: id, displayName: "")) {
        error = wait { manager.signalEnumerator(for: .workingSet, completionHandler: $0) }
    } else {
        error = NSFileProviderError(.providerNotFound)
    }
default:
    FileHandle.standardError.write(Data("unknown command \(args[1])\n".utf8))
    exit(2)
}
if let error {
    FileHandle.standardError.write(Data("\(error.localizedDescription)\n".utf8))
    exit(1)
}
