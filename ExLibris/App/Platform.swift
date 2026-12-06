import SwiftUI

// Small differences between the iPhone and Mac builds, kept in one place so the
// shared code reads the same on both.

extension PlatformImage {
    var cgImageForDrawing: CGImage? {
        #if os(iOS)
        cgImage
        #else
        cgImage(forProposedRect: nil, context: nil, hints: nil)
        #endif
    }

    /// The picture shrunk to a few pixels across. Stretched back up, it's a soft wash of the
    /// picture's own colours, used behind covers that aren't square.
    func tinyCopy(width: Int = 8) -> PlatformImage? {
        guard let cg = cgImageForDrawing, cg.width > 0, cg.height > 0 else { return nil }
        let height = max(1, Int((Double(width) * Double(cg.height) / Double(cg.width)).rounded()))
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.interpolationQuality = .medium
        context.draw(cg, in: CGRect(x: 0, y: 0, width: width, height: height))
        guard let small = context.makeImage() else { return nil }
        #if os(iOS)
        return UIImage(cgImage: small)
        #else
        return NSImage(cgImage: small, size: NSSize(width: width, height: height))
        #endif
    }
}

#if os(iOS)
import UIKit
typealias PlatformImage = UIImage

extension Image {
    init(platformImage: UIImage) { self.init(uiImage: platformImage) }
}

enum Device {
    static var model: String { UIDevice.current.model }
    static let clientName = "Ex Libris iOS"
    /// "iPhone" / "Mac", for messages about downloads.
    static let kind = "iPhone"
    /// How to open a title's shortcut menu.
    static let menuGesture = "Long-press"
}
#else
import AppKit
typealias PlatformImage = NSImage

extension Image {
    init(platformImage: NSImage) { self.init(nsImage: platformImage) }
}

extension NSImage {
    /// Same as UIImage's, so the download code can save covers on either platform.
    func jpegData(compressionQuality: CGFloat) -> Data? {
        guard let cg = cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        return NSBitmapImageRep(cgImage: cg).representation(using: .jpeg, properties: [.compressionFactor: compressionQuality])
    }
}

enum Device {
    static let model = "Mac"
    static let clientName = "Ex Libris macOS"
    static let kind = "Mac"
    static let menuGesture = "Right-click"
}
#endif

extension ToolbarItemPlacement {
    /// Top-left on iPhone; the navigation area on Mac.
    static var leadingBar: ToolbarItemPlacement {
        #if os(iOS)
        .topBarLeading
        #else
        .navigation
        #endif
    }

    /// Top-right on iPhone; the trailing end of the window toolbar on Mac.
    static var trailingBar: ToolbarItemPlacement {
        #if os(iOS)
        .topBarTrailing
        #else
        .primaryAction
        #endif
    }
}

extension View {
    /// Small navigation titles on iPhone. The Mac has only one title style.
    func inlineTitle() -> some View {
        #if os(iOS)
        navigationBarTitleDisplayMode(.inline)
        #else
        self
        #endif
    }

    /// Grouped rounded sections on iPhone; the standard inset list on Mac.
    func groupedListStyle() -> some View {
        #if os(iOS)
        listStyle(.insetGrouped)
        #else
        listStyle(.inset)
        #endif
    }
}
