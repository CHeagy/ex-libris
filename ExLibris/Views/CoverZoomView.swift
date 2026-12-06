import SwiftUI

/// A cover in a square: filling it when the cover is square (or nearly), otherwise shown whole
/// over a blurred wash of its own colours, as the Audiobookshelf web app does.
struct CoverImage: View {
    let itemId: String
    let image: PlatformImage

    var body: some View {
        let size = image.size
        let ratio = size.height > 0 ? size.width / size.height : 1
        if abs(ratio - 1) < 0.04 {
            Image(platformImage: image).resizable().scaledToFill()
        } else {
            // Sized by the square it's given (Color.clear), not by the backdrop: a filled image
            // in a ZStack would grow the stack past the square and the cover would be cropped.
            Color.clear
                .overlay {
                    if let backdrop = ImageCache.shared.backdrop(itemId: itemId, for: image) {
                        Image(platformImage: backdrop)
                            .resizable()
                            .interpolation(.high)
                            .scaledToFill()
                            .blur(radius: 12, opaque: true)
                            .overlay(Color.black.opacity(0.15))
                    }
                }
                .overlay {
                    Image(platformImage: image).resizable().scaledToFit()
                }
                .clipped()
        }
    }
}

/// A book's cover full screen: pinch or double-tap to zoom, drag to look around, and tap Done (or
/// swipe down when not zoomed in) to close. Shows the saved cover at once, then the full-size one.
struct CoverZoomView: View {
    let itemId: String
    @Environment(\.dismiss) private var dismiss
    @State private var image: PlatformImage?
    @State private var scale: CGFloat = 1
    @State private var lastScale: CGFloat = 1
    @State private var offset: CGSize = .zero
    @State private var lastOffset: CGSize = .zero

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()
            if let image {
                Image(platformImage: image)
                    .resizable()
                    .scaledToFit()
                    .scaleEffect(scale)
                    .offset(offset)
                    .gesture(magnify.simultaneously(with: drag))
                    .onTapGesture(count: 2) {
                        withAnimation(.spring(duration: 0.3)) {
                            if scale > 1 { reset() } else { scale = 2.5; lastScale = 2.5 }
                        }
                    }
                    .accessibilityLabel("Cover")
            } else {
                ProgressView().tint(.white)
            }
        }
        .overlay(alignment: .topTrailing) {
            Button("Done") { dismiss() }
                .buttonStyle(.borderedProminent)
                .tint(.white.opacity(0.2))
                .foregroundStyle(.white)
                .keyboardShortcut(.cancelAction)
                .padding()
        }
        .task {
            image = ImageCache.shared.cached(itemId: itemId)
            if image == nil { image = await ImageCache.shared.cover(itemId: itemId) }
            if let full = await ImageCache.shared.fullCover(itemId: itemId) { image = full }
        }
        #if os(macOS)
        .frame(minWidth: 520, minHeight: 600)
        #endif
    }

    private var magnify: some Gesture {
        MagnifyGesture()
            .onChanged { value in scale = min(6, max(1, lastScale * value.magnification)) }
            .onEnded { _ in
                lastScale = scale
                if scale <= 1.01 { withAnimation(.spring(duration: 0.3)) { reset() } }
            }
    }

    private var drag: some Gesture {
        DragGesture()
            .onChanged { value in
                if scale > 1 {
                    offset = CGSize(width: lastOffset.width + value.translation.width,
                                    height: lastOffset.height + value.translation.height)
                } else {
                    // Not zoomed in: follows a downward swipe, which closes it.
                    offset = CGSize(width: 0, height: max(0, value.translation.height))
                }
            }
            .onEnded { value in
                if scale > 1 {
                    lastOffset = offset
                } else if value.translation.height > 120 {
                    dismiss()
                } else {
                    withAnimation(.spring(duration: 0.3)) { offset = .zero }
                }
            }
    }

    private func reset() {
        scale = 1
        lastScale = 1
        offset = .zero
        lastOffset = .zero
    }
}
