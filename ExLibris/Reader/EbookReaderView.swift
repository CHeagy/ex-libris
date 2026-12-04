import PDFKit
import SwiftUI
import WebKit

/// Reads a book's EPUB or PDF. Opens where you left off (here or in the Audiobookshelf web reader)
/// and saves your place as you go. On the iPhone, tap the middle of the page to show or hide the
/// controls; swipe or tap the edges to turn pages. On the Mac, use the arrow keys or click the edges.
struct EbookReaderView: View {
    let itemId: String
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.openURL) private var openURL

    /// "auto" follows the system's light or dark mode.
    @AppStorage("readerTheme") private var theme = "auto"
    @AppStorage("readerFontSize") private var fontSize = 100.0

    @State private var title = ""
    @State private var author: String?
    @State private var file: URL?
    @State private var error: String?
    @State private var showControls = true
    @State private var chapter: String?
    @State private var progress: Double?
    @State private var pageLabel: String?
    @State private var toc: [TocEntry] = []
    @State private var showContents = false
    @State private var showAppearance = false
    @State private var epub = EpubCommands()

    private var isPDF: Bool { file?.pathExtension.lowercased() == "pdf" }

    var body: some View {
        Group {
            #if os(macOS)
            VStack(spacing: 0) {
                topBar
                Divider()
                reader.frame(maxWidth: .infinity, maxHeight: .infinity)
                Divider()
                bottomBar
            }
            #else
            ZStack {
                reader.ignoresSafeArea()
                if showControls {
                    VStack(spacing: 0) {
                        topBar.background(.bar)
                        Spacer()
                        bottomBar.background(.bar)
                    }
                    .transition(.opacity)
                }
            }
            .statusBarHidden(!showControls)
            #endif
        }
        .background(pageColor.ignoresSafeArea())
        .task { await load() }
        .onDisappear {
            Task {
                await EbookStore.shared.flushPending()
                await AppModel.shared.refreshProgress() // the book's page and Home show how far you read
            }
        }
        .onChange(of: resolvedTheme) { epub.run("window.reader.setTheme('\(resolvedTheme)')") }
        .onChange(of: fontSize) { epub.run("window.reader.setFontSize(\(Int(fontSize)))") }
        .sheet(isPresented: $showContents) { contents }
        #if os(macOS)
        .frame(minWidth: 760, minHeight: 640)
        #endif
    }

    // MARK: Reader

    @ViewBuilder
    private var reader: some View {
        if let error {
            ContentUnavailableView {
                Label("Couldn't open the book", systemImage: "book.closed")
            } description: {
                Text(error)
            } actions: {
                Button("Close") { dismiss() }
            }
        } else if let file {
            if isPDF {
                PDFReader(url: file, startPage: startPage, onPage: { page, count in
                    pageLabel = "Page \(page) of \(count)"
                    let fraction = count > 1 ? Double(page - 1) / Double(count) : 0
                    progress = fraction
                    EbookStore.shared.save(itemId: itemId, location: String(page), progress: fraction)
                }, onTap: toggleControls)
            } else {
                EpubReader(
                    book: file,
                    options: epubOptions,
                    commands: epub,
                    onMessage: handle)
            }
        } else {
            ProgressView("Opening…").frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private var startPage: Int {
        guard let position = EbookStore.shared.startPosition(itemId: itemId), let page = Int(position.location) else { return 1 }
        return max(1, page)
    }

    private var epubOptions: [String: Any] {
        var options: [String: Any] = [
            "url": "\(ReaderSchemeHandler.scheme)://app/book.epub",
            "theme": resolvedTheme,
            "fontSize": Int(fontSize),
            "spread": spread,
        ]
        // A page number saved by the PDF reader isn't a place in an EPUB.
        if let position = EbookStore.shared.startPosition(itemId: itemId), position.location.hasPrefix("epubcfi") {
            options["location"] = position.location
        }
        if let locations = EbookStore.shared.epubLocations(itemId: itemId) { options["locations"] = locations }
        return options
    }

    /// Two pages side by side when there's room (the Mac); one on the iPhone.
    private var spread: Bool {
        #if os(macOS)
        true
        #else
        false
        #endif
    }

    private var resolvedTheme: String {
        theme == "auto" ? (colorScheme == .dark ? "dark" : "light") : theme
    }

    private var pageColor: Color {
        if isPDF { return Color(white: colorScheme == .dark ? 0.12 : 0.93) }
        switch resolvedTheme {
        case "dark": return Color(red: 0.07, green: 0.07, blue: 0.07)
        case "sepia": return Color(red: 0.957, green: 0.925, blue: 0.847)
        default: return Color(red: 1, green: 0.996, blue: 0.98)
        }
    }

    private func toggleControls() {
        #if os(iOS)
        withAnimation(.easeInOut(duration: 0.2)) { showControls.toggle() }
        #endif
    }

    private func handle(_ message: [String: Any]) {
        switch message["type"] as? String {
        case "relocated":
            chapter = message["chapter"] as? String
            if let fraction = message["progress"] as? Double { progress = fraction }
            if let cfi = message["cfi"] as? String {
                EbookStore.shared.save(itemId: itemId, location: cfi, progress: progress ?? 0)
            }
        case "toc":
            toc = ((message["items"] as? [[String: Any]]) ?? []).compactMap(TocEntry.init)
        case "locations":
            if let data = message["data"] as? String { EbookStore.shared.saveEpubLocations(data, itemId: itemId) }
        case "toggleControls":
            toggleControls()
        case "openLink":
            if let href = message["href"] as? String, let url = URL(string: href) { openURL(url) }
        case "error":
            if error == nil { error = (message["message"] as? String) ?? "The file may be damaged." }
        default:
            break
        }
    }

    // MARK: Bars

    private var topBar: some View {
        HStack(spacing: 16) {
            Button("Done") { dismiss() }
                .keyboardShortcut(.cancelAction)
            Spacer(minLength: 0)
            VStack(spacing: 1) {
                Text(title).font(.subheadline.weight(.semibold)).lineLimit(1)
                if let author { Text(author).font(.caption).foregroundStyle(.secondary).lineLimit(1) }
            }
            Spacer(minLength: 0)
            if !isPDF {
                Button { showContents = true } label: { Image(systemName: "list.bullet") }
                    .disabled(toc.isEmpty)
                    .help("Contents")
                Button { showAppearance = true } label: { Image(systemName: "textformat.size") }
                    .help("Text and page colour")
                    .popover(isPresented: $showAppearance) { appearance }
            }
        }
        .font(.body)
        .buttonStyle(.borderless)
        .padding(.horizontal)
        .padding(.vertical, 10)
    }

    private var bottomBar: some View {
        HStack {
            Text(chapter ?? pageLabel ?? " ").lineLimit(1)
            Spacer()
            if let progress { Text(progress.formatted(.percent.precision(.fractionLength(0)))).monospacedDigit() }
        }
        .font(.caption)
        .foregroundStyle(.secondary)
        .padding(.horizontal)
        .padding(.vertical, 10)
    }

    private var appearance: some View {
        VStack(alignment: .leading, spacing: 16) {
            Picker("Page", selection: $theme) {
                Text("Auto").tag("auto")
                Text("Light").tag("light")
                Text("Sepia").tag("sepia")
                Text("Dark").tag("dark")
            }
            .pickerStyle(.segmented)
            HStack(spacing: 14) {
                Button { fontSize = max(70, fontSize - 10) } label: { Image(systemName: "textformat.size.smaller") }
                    .disabled(fontSize <= 70)
                Text("\(Int(fontSize))%").monospacedDigit().frame(minWidth: 48)
                Button { fontSize = min(200, fontSize + 10) } label: { Image(systemName: "textformat.size.larger") }
                    .disabled(fontSize >= 200)
            }
            .font(.title3)
            .buttonStyle(.bordered)
            .frame(maxWidth: .infinity)
        }
        .padding()
        .frame(width: 300)
        .presentationCompactAdaptation(.popover)
    }

    private var contents: some View {
        NavigationStack {
            List(toc) { entry in
                Button {
                    epub.run("window.reader.goTo(\(jsString(entry.href)))")
                    showContents = false
                } label: {
                    Text(entry.label.isEmpty ? "Untitled" : entry.label)
                        .padding(.leading, CGFloat(entry.depth) * 16)
                        .fontWeight(entry.label == chapter ? .semibold : .regular)
                }
                .tint(.primary)
            }
            .navigationTitle("Contents")
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .confirmationAction) { Button("Done") { showContents = false } }
            }
        }
        #if os(macOS)
        .frame(minWidth: 380, minHeight: 480)
        #endif
    }

    // MARK: Loading

    private func load() async {
        let store = EbookStore.shared
        if let entry = store.saved[itemId] {
            title = entry.title
            author = entry.author
        }
        // Offline, a saved copy opens at once, without waiting on the server.
        if !NetworkMonitor.shared.isOnline, let saved = store.savedFile(itemId: itemId) {
            file = saved
        } else {
            do {
                let loaded = try await APIClient.shared.item(itemId)
                title = loaded.title
                author = loaded.author
                file = try await store.file(for: loaded)
            } catch {
                // Offline or the server didn't answer: an older copy is better than nothing.
                if let saved = store.savedFile(itemId: itemId) { file = saved } else { self.error = error.localizedDescription }
            }
        }
        if let file, file.pathExtension.lowercased() == "pdf", PDFDocument(url: file) == nil {
            error = "The PDF couldn't be opened. The file may be damaged."
        }
        progress = store.progress(itemId: itemId)
    }
}

private struct TocEntry: Identifiable {
    let id = UUID()
    let label: String
    let href: String
    let depth: Int

    init?(_ dict: [String: Any]) {
        guard let href = dict["href"] as? String else { return nil }
        self.href = href
        label = (dict["label"] as? String) ?? ""
        depth = (dict["depth"] as? Int) ?? 0
    }
}

/// A JavaScript string literal for `value`.
private func jsString(_ value: String) -> String {
    let data = (try? JSONSerialization.data(withJSONObject: [value])) ?? Data("[\"\"]".utf8)
    let array = String(decoding: data, as: UTF8.self)
    return String(array.dropFirst().dropLast())
}

// MARK: - EPUB

/// Lets the reader's buttons call into the page.
@MainActor
final class EpubCommands {
    weak var webView: WKWebView?
    func run(_ script: String) { webView?.evaluateJavaScript(script) }
}

/// Serves the reader page, its two libraries and the book from inside the app, at one address, so
/// the page can load the book without any network access.
final class ReaderSchemeHandler: NSObject, WKURLSchemeHandler {
    static let scheme = "exlibris-reader"
    let book: URL

    init(book: URL) { self.book = book }

    func webView(_ webView: WKWebView, start task: WKURLSchemeTask) {
        guard let url = task.request.url else { return task.didFailWithError(URLError(.badURL)) }
        let file: URL?
        let type: String
        switch url.lastPathComponent {
        case "book.epub": file = book; type = "application/epub+zip"
        case "reader.html": file = Bundle.main.url(forResource: "reader", withExtension: "html"); type = "text/html"
        case "epub.min.js": file = Bundle.main.url(forResource: "epub.min", withExtension: "js"); type = "text/javascript"
        case "jszip.min.js": file = Bundle.main.url(forResource: "jszip.min", withExtension: "js"); type = "text/javascript"
        default: file = nil; type = ""
        }
        guard let file, let data = try? Data(contentsOf: file),
              let response = HTTPURLResponse(url: url, statusCode: 200, httpVersion: "HTTP/1.1",
                                             headerFields: ["Content-Type": type, "Content-Length": "\(data.count)"]) else {
            return task.didFailWithError(URLError(.fileDoesNotExist))
        }
        task.didReceive(response)
        task.didReceive(data)
        task.didFinish()
    }

    func webView(_ webView: WKWebView, stop task: WKURLSchemeTask) {}
}

/// Passes the page's messages on without the web view keeping the reader alive.
private final class WeakMessageHandler: NSObject, WKScriptMessageHandler {
    weak var target: EpubReaderCoordinator?
    init(_ target: EpubReaderCoordinator) { self.target = target }
    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        target?.received(message)
    }
}

@MainActor
final class EpubReaderCoordinator: NSObject, WKNavigationDelegate {
    var options: [String: Any] = [:]
    var onMessage: ([String: Any]) -> Void = { _ in }
    weak var webView: WKWebView?

    nonisolated func received(_ message: WKScriptMessage) {
        MainActor.assumeIsolated {
            guard let body = message.body as? [String: Any] else { return }
            if body["type"] as? String == "loaded" { open() } else { onMessage(body) }
        }
    }

    private func open() {
        guard let data = try? JSONSerialization.data(withJSONObject: options),
              let json = String(data: data, encoding: .utf8) else { return }
        webView?.evaluateJavaScript("window.reader.open(\(json))")
    }

    /// The page and the book's own frames stay inside the app; anything else is refused.
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction) async -> WKNavigationActionPolicy {
        let scheme = action.request.url?.scheme?.lowercased() ?? ""
        return [ReaderSchemeHandler.scheme, "blob", "about", "data"].contains(scheme) ? .allow : .cancel
    }
}

@MainActor
private func makeEpubWebView(book: URL, coordinator: EpubReaderCoordinator, commands: EpubCommands) -> WKWebView {
    let config = WKWebViewConfiguration()
    config.setURLSchemeHandler(ReaderSchemeHandler(book: book), forURLScheme: ReaderSchemeHandler.scheme)
    config.userContentController.add(WeakMessageHandler(coordinator), name: "reader")
    config.websiteDataStore = .nonPersistent()
    let webView = WKWebView(frame: .zero, configuration: config)
    webView.navigationDelegate = coordinator
    #if os(iOS)
    webView.isOpaque = false
    webView.backgroundColor = .clear
    webView.scrollView.isScrollEnabled = false
    webView.scrollView.contentInsetAdjustmentBehavior = .never
    #else
    webView.setValue(false, forKey: "drawsBackground")
    #endif
    coordinator.webView = webView
    commands.webView = webView
    webView.load(URLRequest(url: URL(string: "\(ReaderSchemeHandler.scheme)://app/reader.html")!))
    return webView
}

#if os(iOS)
private struct EpubReader: UIViewRepresentable {
    let book: URL
    let options: [String: Any]
    let commands: EpubCommands
    let onMessage: ([String: Any]) -> Void

    func makeCoordinator() -> EpubReaderCoordinator { EpubReaderCoordinator() }

    func makeUIView(context: Context) -> WKWebView {
        context.coordinator.options = options
        context.coordinator.onMessage = onMessage
        return makeEpubWebView(book: book, coordinator: context.coordinator, commands: commands)
    }

    func updateUIView(_ view: WKWebView, context: Context) {
        context.coordinator.onMessage = onMessage
    }

    static func dismantleUIView(_ view: WKWebView, coordinator: EpubReaderCoordinator) {
        view.configuration.userContentController.removeScriptMessageHandler(forName: "reader")
    }
}
#else
private struct EpubReader: NSViewRepresentable {
    let book: URL
    let options: [String: Any]
    let commands: EpubCommands
    let onMessage: ([String: Any]) -> Void

    func makeCoordinator() -> EpubReaderCoordinator { EpubReaderCoordinator() }

    func makeNSView(context: Context) -> WKWebView {
        context.coordinator.options = options
        context.coordinator.onMessage = onMessage
        return makeEpubWebView(book: book, coordinator: context.coordinator, commands: commands)
    }

    func updateNSView(_ view: WKWebView, context: Context) {
        context.coordinator.onMessage = onMessage
    }

    static func dismantleNSView(_ view: WKWebView, coordinator: EpubReaderCoordinator) {
        view.configuration.userContentController.removeScriptMessageHandler(forName: "reader")
    }
}
#endif

// MARK: - PDF

@MainActor
final class PDFReaderCoordinator: NSObject {
    var onPage: (Int, Int) -> Void = { _, _ in }
    var onTap: () -> Void = {}

    @objc func pageChanged(_ note: Notification) {
        guard let view = note.object as? PDFView, let document = view.document, let page = view.currentPage else { return }
        onPage(document.index(for: page) + 1, document.pageCount)
    }

    @objc func tapped() { onTap() }
}

@MainActor
private func makePDFView(url: URL, startPage: Int, coordinator: PDFReaderCoordinator) -> PDFView {
    let view = PDFView()
    view.autoScales = true
    view.displayMode = .singlePageContinuous
    view.displayDirection = .vertical
    view.document = PDFDocument(url: url)
    NotificationCenter.default.addObserver(coordinator, selector: #selector(PDFReaderCoordinator.pageChanged(_:)),
                                           name: .PDFViewPageChanged, object: view)
    if let document = view.document, startPage > 1, let page = document.page(at: min(startPage, document.pageCount) - 1) {
        DispatchQueue.main.async { view.go(to: page) }
    } else if let document = view.document {
        coordinator.onPage(1, document.pageCount)
    }
    return view
}

#if os(iOS)
private struct PDFReader: UIViewRepresentable {
    let url: URL
    let startPage: Int
    let onPage: (Int, Int) -> Void
    let onTap: () -> Void

    func makeCoordinator() -> PDFReaderCoordinator { PDFReaderCoordinator() }

    func makeUIView(context: Context) -> PDFView {
        context.coordinator.onPage = onPage
        context.coordinator.onTap = onTap
        let view = makePDFView(url: url, startPage: startPage, coordinator: context.coordinator)
        let tap = UITapGestureRecognizer(target: context.coordinator, action: #selector(PDFReaderCoordinator.tapped))
        tap.cancelsTouchesInView = false
        view.addGestureRecognizer(tap)
        return view
    }

    func updateUIView(_ view: PDFView, context: Context) {
        context.coordinator.onPage = onPage
        context.coordinator.onTap = onTap
    }

    static func dismantleUIView(_ view: PDFView, coordinator: PDFReaderCoordinator) {
        NotificationCenter.default.removeObserver(coordinator)
    }
}
#else
private struct PDFReader: NSViewRepresentable {
    let url: URL
    let startPage: Int
    let onPage: (Int, Int) -> Void
    let onTap: () -> Void

    func makeCoordinator() -> PDFReaderCoordinator { PDFReaderCoordinator() }

    func makeNSView(context: Context) -> PDFView {
        context.coordinator.onPage = onPage
        return makePDFView(url: url, startPage: startPage, coordinator: context.coordinator)
    }

    func updateNSView(_ view: PDFView, context: Context) {
        context.coordinator.onPage = onPage
    }

    static func dismantleNSView(_ view: PDFView, coordinator: PDFReaderCoordinator) {
        NotificationCenter.default.removeObserver(coordinator)
    }
}
#endif
