import SwiftUI

/// Edits a book's details on the server: title, people, series, genres and tags, publishing details,
/// description and cover. Match fills the form from a provider (Audible, Google Books...) for you to
/// check before saving. Shown from a book's page to accounts the server lets edit.
struct EditItemView: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(AppModel.self) private var model
    let item: LibraryItem
    /// Called after a save, so the book's page reloads.
    var onSaved: () -> Void = {}

    @State private var edit: BookEdit
    // Lists are typed as "A, B" and split when saving, so a comma can be typed mid-entry.
    @State private var authors: String
    @State private var narrators: String
    @State private var genres: String
    @State private var tags: String
    /// A new cover picked from a search or Match, set on the server when saving.
    @State private var newCoverURL: String?
    @State private var showMatch = false
    @State private var showCovers = false
    @State private var saving = false
    @State private var error: String?
    @State private var matchedFrom: String?

    init(item: LibraryItem, onSaved: @escaping () -> Void = {}) {
        self.item = item
        self.onSaved = onSaved
        let edit = BookEdit(item)
        _edit = State(initialValue: edit)
        _authors = State(initialValue: edit.authors.joined(separator: ", "))
        _narrators = State(initialValue: edit.narrators.joined(separator: ", "))
        _genres = State(initialValue: edit.genres.joined(separator: ", "))
        _tags = State(initialValue: edit.tags.joined(separator: ", "))
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    HStack(spacing: 16) {
                        coverPreview.frame(width: 88, height: 88)
                        VStack(alignment: .leading, spacing: 8) {
                            Button { showMatch = true } label: {
                                Label("Match…", systemImage: "sparkle.magnifyingglass")
                            }
                            if model.canChangeCovers {
                                Button { showCovers = true } label: {
                                    Label("Change Cover…", systemImage: "photo")
                                }
                            }
                        }
                        .buttonStyle(.borderless)
                    }
                    if let matchedFrom {
                        Text("Filled in from \(matchedFrom). Check the details, then tap Save.")
                            .font(.footnote).foregroundStyle(.secondary)
                    }
                }

                Section("Book") {
                    TextField("Title", text: $edit.title)
                    TextField("Subtitle", text: $edit.subtitle)
                    TextField("Authors", text: $authors, prompt: Text("Authors, separated by commas"))
                    TextField("Narrators", text: $narrators, prompt: Text("Narrators, separated by commas"))
                }

                Section {
                    ForEach($edit.series) { $entry in
                        HStack {
                            TextField("Series", text: $entry.name)
                            TextField("#", text: $entry.sequence)
                                .frame(width: 56)
                                .multilineTextAlignment(.trailing)
                                #if os(iOS)
                                .keyboardType(.decimalPad)
                                #endif
                        }
                    }
                    .onDelete { edit.series.remove(atOffsets: $0) }
                    Button {
                        edit.series.append(.init(name: "", sequence: ""))
                    } label: { Label("Add Series", systemImage: "plus") }
                } header: {
                    Text("Series")
                } footer: {
                    Text("The number is the book's place in the series, like 1 or 2.5. Swipe to remove a series.")
                }

                Section("Genres and tags") {
                    TextField("Genres", text: $genres, prompt: Text("Genres, separated by commas"))
                    TextField("Tags", text: $tags, prompt: Text("Tags, separated by commas"))
                }

                Section("Details") {
                    TextField("Published year", text: $edit.publishedYear)
                        #if os(iOS)
                        .keyboardType(.numberPad)
                        #endif
                    TextField("Publisher", text: $edit.publisher)
                    TextField("Language", text: $edit.language)
                    TextField("ISBN", text: $edit.isbn)
                    TextField("ASIN", text: $edit.asin)
                    Toggle("Explicit", isOn: $edit.explicit)
                    Toggle("Abridged", isOn: $edit.abridged)
                }

                Section("Description") {
                    TextEditor(text: $edit.description)
                        .frame(minHeight: 140)
                }
            }
            .formStyle(.grouped)
            .navigationTitle("Edit Details")
            .inlineTitle()
            .disabled(saving)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    if saving {
                        ProgressView()
                    } else {
                        Button("Save") { Task { await save() } }
                            .disabled(edit.title.trimmed.isEmpty)
                    }
                }
            }
            .alert("Couldn't save", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {
                Button("OK", role: .cancel) {}
            } message: { Text(error ?? "") }
            .sheet(isPresented: $showMatch) {
                MatchView(itemId: item.id, title: edit.title, author: BookEdit.split(authors).first ?? "") { match, provider in
                    apply(match, from: provider)
                }
            }
            .sheet(isPresented: $showCovers) {
                CoverSearchView(title: edit.title, author: BookEdit.split(authors).first ?? "") { url in
                    newCoverURL = url
                }
            }
        }
        #if os(macOS)
        .frame(minWidth: 520, minHeight: 640)
        #endif
    }

    @ViewBuilder
    private var coverPreview: some View {
        if let newCoverURL, let url = URL(string: newCoverURL) {
            AsyncImage(url: url) { image in
                image.resizable().scaledToFill()
            } placeholder: {
                Rectangle().fill(.quaternary).overlay { ProgressView() }
            }
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(alignment: .bottom) {
                Text("New").font(.caption2.bold()).padding(.horizontal, 6).padding(.vertical, 2)
                    .background(.regularMaterial, in: Capsule()).padding(4)
            }
        } else {
            CoverView(itemId: item.id)
        }
    }

    /// Fills the form with what the provider found, leaving fields it had nothing for as they are.
    private func apply(_ match: BookMatch, from provider: String) {
        if let v = match.title { edit.title = v }
        if let v = match.subtitle { edit.subtitle = v }
        if let v = match.author { authors = BookEdit.split(v).joined(separator: ", ") }
        if let v = match.narrator { narrators = BookEdit.split(v).joined(separator: ", ") }
        if let v = match.series, !v.items.isEmpty { edit.series = v.items }
        if let v = match.genres, !v.items.isEmpty { genres = v.items.joined(separator: ", ") }
        if let v = match.tags, !v.items.isEmpty { tags = v.items.joined(separator: ", ") }
        if let v = match.publishedYear?.value.trimmed.nilIfEmpty { edit.publishedYear = v }
        if let v = match.publisher { edit.publisher = v }
        if let v = match.language { edit.language = v }
        if let v = match.isbn { edit.isbn = v }
        if let v = match.asin { edit.asin = v }
        if let v = match.description { edit.description = v.strippingHTML }
        if let v = match.explicit { edit.explicit = v }
        if let v = match.abridged { edit.abridged = v }
        if model.canChangeCovers, let cover = match.cover { newCoverURL = cover }
        matchedFrom = provider
    }

    private func save() async {
        saving = true
        defer { saving = false }
        var edit = edit
        edit.authors = BookEdit.split(authors)
        edit.narrators = BookEdit.split(narrators)
        edit.genres = BookEdit.split(genres)
        edit.tags = BookEdit.split(tags)
        do {
            try await APIClient.shared.updateItem(item.id, edit)
        } catch {
            self.error = error.localizedDescription
            return
        }
        var coverError: Error?
        if let newCoverURL {
            do {
                try await APIClient.shared.setCover(itemId: item.id, url: newCoverURL)
                await ImageCache.shared.refreshCover(itemId: item.id)
            } catch {
                coverError = error
            }
        }
        NotificationCenter.default.post(name: .exLibrisItemChanged, object: item.id)
        // Home and the library grids reload on this, so they show the new title and cover.
        NotificationCenter.default.post(name: .exLibrisProgressChanged, object: nil)
        onSaved()
        if let coverError {
            // The details are saved; stay open so the cover can be tried again or dropped.
            newCoverURL = nil
            error = "The details were saved, but the cover couldn't be changed: \(coverError.localizedDescription)"
            return
        }
        dismiss()
    }
}

// MARK: - Match

/// Searches a provider for the book and lists what it found. Choosing one fills in the edit form.
private struct MatchView: View {
    @Environment(\.dismiss) private var dismiss
    let itemId: String
    @State var title: String
    @State var author: String
    let onChoose: (BookMatch, String) -> Void

    @AppStorage("matchProvider") private var provider = "audible"
    @State private var providers: [MatchProvider] = []
    @State private var results: [BookMatch] = []
    @State private var searching = false
    @State private var searched = false
    @State private var error: String?

    init(itemId: String, title: String, author: String, onChoose: @escaping (BookMatch, String) -> Void) {
        self.itemId = itemId
        _title = State(initialValue: title)
        _author = State(initialValue: author)
        self.onChoose = onChoose
    }

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Picker("Provider", selection: $provider) {
                        ForEach(providers) { Text($0.text).tag($0.value) }
                        if !providers.contains(where: { $0.value == provider }) { Text(provider).tag(provider) }
                    }
                    TextField("Title", text: $title)
                    TextField("Author", text: $author)
                    Button {
                        Task { await search() }
                    } label: {
                        HStack {
                            Label("Search", systemImage: "magnifyingglass")
                            if searching { Spacer(); ProgressView() }
                        }
                    }
                    .disabled(title.trimmed.isEmpty || searching)
                }

                if let error {
                    Section { Text(error).foregroundStyle(.red) }
                } else if searched && results.isEmpty && !searching {
                    Section { Text("No matches. Try a shorter title or another provider.").foregroundStyle(.secondary) }
                }

                if !results.isEmpty {
                    Section("Results") {
                        ForEach(results) { match in
                            Button {
                                onChoose(match, providerName)
                                dismiss()
                            } label: { MatchRow(match: match) }
                            .buttonStyle(.plain)
                        }
                    }
                }
            }
            .groupedListStyle()
            .navigationTitle("Match")
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
            }
            .task {
                providers = (try? await APIClient.shared.matchProviders().books) ?? []
                await search()
            }
        }
        #if os(macOS)
        .frame(minWidth: 520, minHeight: 600)
        #endif
    }

    private var providerName: String {
        providers.first { $0.value == provider }?.text ?? provider
    }

    private func search() async {
        guard !title.trimmed.isEmpty else { return }
        searching = true
        defer { searching = false; searched = true }
        do {
            results = try await APIClient.shared.searchBooks(title: title.trimmed, author: author.trimmed,
                                                             provider: provider, itemId: itemId)
            error = nil
        } catch {
            results = []
            self.error = error.localizedDescription
        }
    }
}

private struct MatchRow: View {
    let match: BookMatch

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Group {
                if let cover = match.cover, let url = URL(string: cover) {
                    AsyncImage(url: url) { $0.resizable().scaledToFit() } placeholder: { Rectangle().fill(.quaternary) }
                } else {
                    Rectangle().fill(.quaternary).overlay { Image(systemName: "book.closed").foregroundStyle(.secondary) }
                }
            }
            .frame(width: 56, height: 56)
            .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))

            VStack(alignment: .leading, spacing: 3) {
                Text(match.title ?? "Untitled").font(.subheadline.weight(.semibold)).lineLimit(2)
                if let author = match.author { Text(author).font(.caption).lineLimit(1) }
                let extra = [match.narrator.map { "Narrated by \($0)" },
                             match.series?.items.first.map { s in s.sequence.isEmpty ? s.name : "\(s.name) #\(s.sequence)" },
                             match.publishedYear?.value].compactMap { $0 }
                if !extra.isEmpty {
                    Text(extra.joined(separator: " · ")).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                }
            }
            Spacer(minLength: 0)
        }
        .contentShape(Rectangle())
    }
}

// MARK: - Cover search

/// Covers the server finds for the book, or a picture's web address. Choosing one shows it in the
/// edit form; it's set when you save.
private struct CoverSearchView: View {
    @Environment(\.dismiss) private var dismiss
    @State var title: String
    @State var author: String
    let onChoose: (String) -> Void

    @AppStorage("coverProvider") private var provider = "best"
    @State private var providers: [MatchProvider] = []
    @State private var covers: [String] = []
    @State private var searching = false
    @State private var searched = false
    @State private var error: String?
    @State private var address = ""

    init(title: String, author: String, onChoose: @escaping (String) -> Void) {
        _title = State(initialValue: title)
        _author = State(initialValue: author)
        self.onChoose = onChoose
    }

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    VStack(spacing: 10) {
                        Picker("Provider", selection: $provider) {
                            ForEach(providers) { Text($0.text).tag($0.value) }
                            if !providers.contains(where: { $0.value == provider }) { Text(provider).tag(provider) }
                        }
                        TextField("Title", text: $title).textFieldStyle(.roundedBorder)
                        TextField("Author", text: $author).textFieldStyle(.roundedBorder)
                        Button { Task { await search() } } label: {
                            Label("Search", systemImage: "magnifyingglass").frame(maxWidth: .infinity)
                        }
                        .buttonStyle(.borderedProminent)
                        .disabled(title.trimmed.isEmpty || searching)
                    }

                    if searching {
                        ProgressView().frame(maxWidth: .infinity)
                    } else if let error {
                        Text(error).foregroundStyle(.red)
                    } else if searched && covers.isEmpty {
                        Text("No covers found. Try another provider.").foregroundStyle(.secondary)
                    }

                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 100), spacing: 12)], spacing: 12) {
                        ForEach(covers, id: \.self) { cover in
                            Button {
                                onChoose(cover)
                                dismiss()
                            } label: {
                                AsyncImage(url: URL(string: cover)) { $0.resizable().scaledToFit() } placeholder: {
                                    Rectangle().fill(.quaternary).aspectRatio(1, contentMode: .fit)
                                }
                                .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
                            }
                            .buttonStyle(.plain)
                        }
                    }

                    VStack(alignment: .leading, spacing: 8) {
                        Text("Or use a picture's web address").font(.subheadline.weight(.semibold))
                        HStack {
                            TextField("https://…", text: $address)
                                .textFieldStyle(.roundedBorder)
                                .autocorrectionDisabled()
                                #if os(iOS)
                                .textInputAutocapitalization(.never)
                                .keyboardType(.URL)
                                #endif
                            Button("Use") {
                                onChoose(address.trimmed)
                                dismiss()
                            }
                            .disabled(!(address.trimmed.hasPrefix("https://") || address.trimmed.hasPrefix("http://")))
                        }
                    }
                }
                .padding()
            }
            .navigationTitle("Change Cover")
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
            }
            .task {
                providers = (try? await APIClient.shared.matchProviders().covers) ?? []
                await search()
            }
        }
        #if os(macOS)
        .frame(minWidth: 520, minHeight: 600)
        #endif
    }

    private func search() async {
        guard !title.trimmed.isEmpty else { return }
        searching = true
        defer { searching = false; searched = true }
        do {
            covers = try await APIClient.shared.searchCovers(title: title.trimmed, author: author.trimmed, provider: provider)
            error = nil
        } catch {
            covers = []
            self.error = error.localizedDescription
        }
    }
}
