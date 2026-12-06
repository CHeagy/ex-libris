import SwiftUI

extension Notification.Name {
    /// A book's details or cover were edited; `object` is its item ID.
    static let exLibrisItemChanged = Notification.Name("exLibrisItemChanged")
    /// A book's cover was fetched again after a change elsewhere; `object` is its item ID.
    static let exLibrisCoverChanged = Notification.Name("exLibrisCoverChanged")
}

/// Loads and caches cover art and author photos (the image endpoints need the auth header, so AsyncImage won't do).
@MainActor
final class ImageCache {
    static let shared = ImageCache()

    private let memory = NSCache<NSString, PlatformImage>()
    private var inFlight: [String: Task<PlatformImage?, Never>] = [:]
    private let diskDir: URL = {
        let dir = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("covers", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }()

    func cached(itemId: String) -> PlatformImage? { memory.object(forKey: itemId as NSString) }

    /// The soft backdrop for a cover that isn't square (see `tinyCopy`), made once per picture.
    func backdrop(itemId: String, for image: PlatformImage) -> PlatformImage? {
        let key = "backdrop-\(itemId)-\(ObjectIdentifier(image).hashValue)" as NSString
        if let made = memory.object(forKey: key) { return made }
        guard let made = image.tinyCopy() else { return nil }
        memory.setObject(made, forKey: key)
        return made
    }

    /// The cover as uploaded, for viewing full screen. Not saved.
    func fullCover(itemId: String) async -> PlatformImage? {
        guard let data = try? await APIClient.shared.data("GET", "api/items/\(itemId)/cover") else { return nil }
        return PlatformImage(data: data)
    }

    /// After a book's cover was changed: fetches the new one and replaces every saved copy, including
    /// a download's own (so it shows offline too). Keeps the old copies if the new one can't be fetched.
    func refreshCover(itemId: String) async {
        guard let data = try? await APIClient.shared.data("GET", "api/items/\(itemId)/cover",
                                                          query: ["width": "600", "format": "jpeg"]),
              let image = PlatformImage(data: data) else { return }
        try? data.write(to: diskDir.appendingPathComponent("\(itemId.safeFileName).jpg"), options: .atomic)
        let downloaded = DownloadManager.coverURL(itemId: itemId)
        if FileManager.default.fileExists(atPath: downloaded.path) {
            try? data.write(to: downloaded, options: .atomic)
        }
        memory.setObject(image, forKey: itemId as NSString)
    }

    /// A book changed on the server (perhaps its cover). If its cover has been shown since launch,
    /// fetch it again so it's current where it's on screen.
    func refreshCoverIfShown(itemId: String) async {
        guard memory.object(forKey: itemId as NSString) != nil else { return }
        await refreshCover(itemId: itemId)
        NotificationCenter.default.post(name: .exLibrisCoverChanged, object: itemId)
    }

    func cover(itemId: String) async -> PlatformImage? {
        // Downloaded items keep their cover with the download, which iOS never purges.
        await image(key: itemId, path: "api/items/\(itemId)/cover",
                    localFallback: DownloadManager.coverURL(itemId: itemId))
    }

    func authorImage(authorId: String) async -> PlatformImage? {
        await image(key: "author-\(authorId)", path: "api/authors/\(authorId)/image", localFallback: nil)
    }

    private func image(key: String, path: String, localFallback: URL?) async -> PlatformImage? {
        if let image = memory.object(forKey: key as NSString) { return image }
        if let task = inFlight[key] { return await task.value }

        let file = diskDir.appendingPathComponent("\(key.safeFileName).jpg")
        let task = Task<PlatformImage?, Never> { @MainActor in
            for url in [localFallback, file].compactMap({ $0 }) {
                if let data = try? Data(contentsOf: url), let image = PlatformImage(data: data) { return image }
            }
            guard let data = try? await APIClient.shared.data("GET", path, query: ["width": "600", "format": "jpeg"]),
                  let image = PlatformImage(data: data) else { return nil }
            try? data.write(to: file)
            return image
        }
        inFlight[key] = task
        let image = await task.value
        inFlight[key] = nil
        if let image { memory.setObject(image, forKey: key as NSString) }
        return image
    }
}

struct CoverView: View {
    let itemId: String
    var cornerRadius: CGFloat = 8
    @State private var image: PlatformImage?

    var body: some View {
        Rectangle().fill(.quaternary)
            .aspectRatio(1, contentMode: .fit)
            .overlay {
                if let image {
                    CoverImage(itemId: itemId, image: image)
                } else {
                    Image(systemName: "book.closed").font(.title).foregroundStyle(.secondary)
                }
            }
            .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            .task(id: itemId) {
                image = ImageCache.shared.cached(itemId: itemId)
                if image == nil { image = await ImageCache.shared.cover(itemId: itemId) }
            }
            .onReceive(NotificationCenter.default.publisher(for: .exLibrisItemChanged)) { note in
                guard note.object as? String == itemId else { return }
                image = ImageCache.shared.cached(itemId: itemId) ?? image
            }
            .onReceive(NotificationCenter.default.publisher(for: .exLibrisCoverChanged)) { note in
                guard note.object as? String == itemId else { return }
                image = ImageCache.shared.cached(itemId: itemId) ?? image
            }
    }
}

struct AuthorPhoto: View {
    let authorId: String
    let name: String
    /// False when the server has no photo, which skips the request and shows initials.
    var hasImage = true
    @State private var image: PlatformImage?

    var body: some View {
        Circle().fill(.quaternary)
            .overlay {
                if let image {
                    Image(platformImage: image).resizable().scaledToFill()
                } else {
                    Text(initials).font(.system(size: 36, weight: .semibold)).foregroundStyle(.secondary)
                }
            }
            .clipShape(Circle())
            .task(id: authorId) {
                guard hasImage else { return }
                image = await ImageCache.shared.authorImage(authorId: authorId)
            }
    }

    private var initials: String {
        name.split(separator: " ").prefix(2).compactMap(\.first).map(String.init).joined()
    }
}
