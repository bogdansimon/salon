import Foundation

/// The museum's artist line, split for the wall label: life years go next to the
/// name, the nationality goes under it.
///
///     "Dutch, Zundert 1853–1890 Auvers-sur-Oise" → "1853–1890", "Dutch"
///     "Danish, born 1843"                         → "born 1843", "Danish"
///     "Flemish, active 1620–1650"                 → "active 1620–1650", "Flemish"
///     "Dutch, ca. 1600–1650"                      → "c. 1600–1650", "Dutch"
///     "Canadian, 1850–1920"                       → "1850–1920", "Canadian"
///     "French"                                    → nil, "French"
public struct ArtistDetails: Equatable, Sendable {
    public var lifespan: String?
    public var nationality: String?

    public init(_ details: String?) {
        guard let details = Text.clean(details) else { return }
        let years = Text.years(in: details)
        guard let first = years.first else {
            nationality = details
            return
        }

        let lower = details.lowercased()
        let range = years.count >= 2 ? "\(first)–\(years[1])" : "\(first)"
        if ["active", "fl.", "working", "documented"].contains(where: lower.contains) {
            lifespan = "active \(range)"
        } else if years.count == 1, lower.contains("born") {
            lifespan = "born \(first)"
        } else if years.count == 1, lower.contains("died") {
            lifespan = "died \(first)"
        } else {
            let circa = lower.contains(/\b(c\.|ca\.?|circa|about)\s*\d/)
            lifespan = (circa ? "c. " : "") + range
        }

        // The nationality is the first part before any date ("Dutch" of "Dutch, Zundert 1853…").
        let head = Text.clean(details.prefix { !$0.isNumber }.split(separator: ",").first.map(String.init))
        if let head, !Self.startsWithDateWord(head) {
            nationality = head
        }
    }

    private static let dateWords = ["born", "died", "active", "fl.", "working", "documented", "c.", "ca", "circa", "about"]

    /// Whether `head` opens with a whole date word: "ca. 1600", "ca", "born Paris", "fl.1620" do;
    /// "Canadian", "Catalan", "Cambodian" don't — the word must not run on into more letters.
    private static func startsWithDateWord(_ head: String) -> Bool {
        let lower = head.lowercased()
        return dateWords.contains { word in
            guard lower.hasPrefix(word) else { return false }
            guard let next = lower.dropFirst(word.count).first else { return true }
            return !next.isLetter
        }
    }
}
