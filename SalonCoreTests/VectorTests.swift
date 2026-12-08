import XCTest
@testable import SalonCore

// The shared, language-neutral test vectors in Fixtures/Vectors/*.json. The Windows
// tests (windows/tests/Salon.Core.Tests) run the same files, so a behaviour change on
// one platform fails the other's tests until it is ported too. See docs/behaviour.md.

/// One case: `{ "name", "input", "expected", "tolerance"? }`.
struct VectorCase {
    let name: String
    let input: [String: Any]
    let expected: Any
    let tolerance: Double?
}

enum Vectors {
    /// Every case in `Fixtures/Vectors/<file>.json`. Fails the calling test when the file is missing or empty.
    static func load(_ file: String, file sourceFile: StaticString = #filePath, line: UInt = #line) -> [VectorCase] {
        let url = Fixtures.directory.appendingPathComponent("Vectors").appendingPathComponent("\(file).json")
        guard let data = try? Data(contentsOf: url),
              let array = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]],
              !array.isEmpty else {
            XCTFail("Missing or empty vector file \(file).json", file: sourceFile, line: line)
            return []
        }
        return array.map { item in
            VectorCase(
                name: item["name"] as? String ?? "?",
                input: item["input"] as? [String: Any] ?? [:],
                expected: item["expected"] ?? NSNull(),
                tolerance: (item["tolerance"] as? NSNumber)?.doubleValue
            )
        }
    }

    /// ISO 8601 with an offset or Z, with or without fractional seconds.
    static func date(_ iso: String) -> Date {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime]
        if let date = formatter.date(from: iso) { return date }
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = formatter.date(from: iso) { return date }
        XCTFail("Bad ISO 8601 date in a vector: \(iso)")
        return .distantPast
    }

    /// A JSON value (e.g. a raw settings document) serialised back to Data.
    static func data(_ value: Any) -> Data {
        (try? JSONSerialization.data(withJSONObject: value, options: [.fragmentsAllowed])) ?? Data()
    }
}

/// |actual − expected| ≤ tolerance (1e-6 when the vector gives none).
func XCTAssertNear(_ expected: Double, _ actual: Double, _ tolerance: Double?, _ message: String,
                   file: StaticString = #filePath, line: UInt = #line) {
    let tolerance = tolerance ?? 1e-6
    XCTAssertLessThanOrEqual(abs(expected - actual), tolerance,
                             "\(message): expected \(expected) ± \(tolerance), got \(actual)", file: file, line: line)
}

// MARK: - Rendering vectors (layout.json, color.json, palette.json)

private func vectorPixelSize(_ value: Any?) -> PixelSize {
    let dict = value as? [String: Any] ?? [:]
    return PixelSize(width: (dict["width"] as? Int) ?? -1, height: (dict["height"] as? Int) ?? -1)
}

private func vectorHex(_ value: Any?) -> SRGBColor {
    SRGBColor(hex: (value as? String) ?? "") ?? SRGBColor(red: -1, green: -1, blue: -1)
}

final class LayoutVectorTests: XCTestCase {
    func testLayoutVectors() {
        for c in Vectors.load("layout") {
            let input = c.input
            let fn = input["fn"] as? String ?? ""
            switch fn {
            case "cropFraction":
                let actual = WallpaperLayout.cropFraction(image: vectorPixelSize(input["image"]), display: vectorPixelSize(input["display"]))
                XCTAssertNear((c.expected as? Double) ?? .nan, actual, c.tolerance, c.name)
            case "fillScale":
                let actual = WallpaperLayout.fillScale(image: vectorPixelSize(input["image"]), display: vectorPixelSize(input["display"]))
                if let text = c.expected as? String {
                    XCTAssertEqual(text, "Infinity", c.name)
                    XCTAssertTrue(actual.isInfinite && actual > 0, "\(c.name): expected infinity, got \(actual)")
                } else {
                    XCTAssertNear((c.expected as? Double) ?? .nan, actual, c.tolerance, c.name)
                }
            case "presentation":
                guard let fit = WorkFit(rawValue: input["fit"] as? String ?? "") else {
                    XCTFail("\(c.name): bad fit"); continue
                }
                let actual = WallpaperLayout.presentation(image: vectorPixelSize(input["image"]), display: vectorPixelSize(input["display"]), fit: fit)
                XCTAssertEqual(c.expected as? String, actual == .fullBleed ? "fullBleed" : "mat", c.name)
            case "matRect":
                guard let margin = MatMargin(rawValue: input["margin"] as? String ?? "") else {
                    XCTFail("\(c.name): bad margin"); continue
                }
                let rect = WallpaperLayout.matRect(image: vectorPixelSize(input["image"]), canvas: vectorPixelSize(input["canvas"]),
                                                   topInset: (input["topInset"] as? Double) ?? .nan,
                                                   bottomInset: (input["bottomInset"] as? Double) ?? .nan,
                                                   margin: margin)
                let expected = c.expected as? [String: Any] ?? [:]
                XCTAssertEqual(Double(rect.minX), expected["x"] as? Double, "\(c.name) x")
                XCTAssertEqual(Double(rect.minY), expected["y"] as? Double, "\(c.name) y")
                XCTAssertEqual(Double(rect.width), expected["width"] as? Double, "\(c.name) width")
                XCTAssertEqual(Double(rect.height), expected["height"] as? Double, "\(c.name) height")
            default:
                XCTFail("\(c.name): unknown fn \(fn)")
            }
        }
    }
}

final class ColorVectorTests: XCTestCase {
    func testColorVectors() {
        for c in Vectors.load("color") {
            let input = c.input
            let expected = c.expected as? [String: Any] ?? [:]
            func num(_ key: String) -> Double { (input[key] as? Double) ?? .nan }
            func exp(_ key: String) -> Double { (expected[key] as? Double) ?? .nan }
            let fn = input["fn"] as? String ?? ""
            switch fn {
            case "oklab":
                let lab = vectorHex(input["hex"]).oklab
                XCTAssertNear(exp("l"), lab.l, c.tolerance, "\(c.name) l")
                XCTAssertNear(exp("a"), lab.a, c.tolerance, "\(c.name) a")
                XCTAssertNear(exp("b"), lab.b, c.tolerance, "\(c.name) b")
            case "oklch":
                let lch = vectorHex(input["hex"]).oklch
                XCTAssertNear(exp("l"), lch.l, c.tolerance, "\(c.name) l")
                XCTAssertNear(exp("c"), lch.c, c.tolerance, "\(c.name) c")
                XCTAssertNear(exp("h"), lch.h, c.tolerance, "\(c.name) h")
            case "roundTrip":
                XCTAssertEqual(vectorHex(input["hex"]).oklab.rgb.hex, c.expected as? String, c.name)
            case "lchToHex":
                XCTAssertEqual(OKLCH(l: num("l"), c: num("c"), h: num("h")).rgb.hex, c.expected as? String, c.name)
            case "labToHex":
                XCTAssertEqual(OKLab(l: num("l"), a: num("a"), b: num("b")).rgb.hex, c.expected as? String, c.name)
            case "autoMat":
                XCTAssertEqual(PaletteRules.autoMat(edge: vectorHex(input["edge"])).hex, c.expected as? String, c.name)
            case "matColor":
                let style: MatStyle
                switch input["style"] as? String {
                case "auto": style = .auto
                case "neutral": style = .neutral
                case "custom": style = .custom(vectorHex(input["color"]))
                default: XCTFail("\(c.name): bad style"); continue
                }
                let dark = (input["darkAppearance"] as? Bool) ?? false
                XCTAssertEqual(PaletteRules.matColor(style: style, edge: vectorHex(input["edge"]), darkAppearance: dark).hex,
                               c.expected as? String, c.name)
            default:
                XCTFail("\(c.name): unknown fn \(fn)")
            }
        }
    }
}

final class PaletteVectorTests: XCTestCase {
    func testPaletteVectors() {
        for c in Vectors.load("palette") {
            let input = c.input
            let pixels = (input["pixels"] as? [Any] ?? []).map { vectorHex($0) }
            let fn = input["fn"] as? String ?? ""
            switch fn {
            case "edgeColor":
                let width = (input["width"] as? Int) ?? -1, height = (input["height"] as? Int) ?? -1
                XCTAssertEqual(pixels.count, width * height, "\(c.name): pixel count")
                guard pixels.count == width * height else { continue }
                XCTAssertEqual(PaletteRules.edgeColor(pixels: pixels, width: width, height: height).hex, c.expected as? String, c.name)
            case "accent":
                let accent = PaletteRules.accent(pixels: pixels)
                if c.expected is NSNull {
                    XCTAssertNil(accent, c.name)
                } else {
                    let expected = c.expected as? [String: Any] ?? [:]
                    XCTAssertNotNil(accent, c.name)
                    XCTAssertEqual(accent?.light.hex, expected["light"] as? String, "\(c.name) light")
                    XCTAssertEqual(accent?.dark.hex, expected["dark"] as? String, "\(c.name) dark")
                }
            default:
                XCTFail("\(c.name): unknown fn \(fn)")
            }
        }
    }
}

// MARK: - Storage, schedule, health and text vectors (schedule.json, backoff.json, health.json, text.json, settings.json)

final class ScheduleVectorTests: XCTestCase {
    func testScheduleVectors() {
        for c in Vectors.load("schedule") {
            let input = c.input
            guard let zoneName = input["timeZone"] as? String, let zone = TimeZone(identifier: zoneName) else {
                XCTFail("\(c.name): bad timeZone"); continue
            }
            guard let frequency = ChangeFrequency(rawValue: input["frequency"] as? String ?? "") else {
                XCTFail("\(c.name): bad frequency"); continue
            }
            let time = input["time"] as? [String: Any] ?? [:]
            var calendar = Calendar(identifier: .gregorian)
            calendar.timeZone = zone
            let schedule = ChangeSchedule(frequency: frequency,
                                          time: TimeOfDay(hour: (time["hour"] as? Int) ?? -1, minute: (time["minute"] as? Int) ?? -1),
                                          calendar: calendar)
            let lastChange = (input["lastChange"] as? String).map(Vectors.date)
            let notBefore = (input["notBefore"] as? String).map(Vectors.date)
            let now = (input["now"] as? String).map(Vectors.date)

            let fn = input["fn"] as? String ?? ""
            switch fn {
            case "dueDate":
                let due = schedule.dueDate(lastChange: lastChange, notBefore: notBefore)
                if c.expected is NSNull {
                    XCTAssertNil(due, c.name)
                } else if let text = c.expected as? String, text == "distantPast" {
                    XCTAssertEqual(due, Date.distantPast, c.name)
                } else {
                    XCTAssertEqual(due, Vectors.date(c.expected as? String ?? ""), c.name)
                }
            case "isChangeDue":
                guard let now else { XCTFail("\(c.name): missing now"); continue }
                XCTAssertEqual(schedule.isChangeDue(lastChange: lastChange, notBefore: notBefore, now: now), c.expected as? Bool, c.name)
            case "nextTime":
                guard let now else { XCTFail("\(c.name): missing now"); continue }
                XCTAssertEqual(schedule.nextTime(after: now), Vectors.date(c.expected as? String ?? ""), c.name)
            default:
                XCTFail("\(c.name): unknown fn \(fn)")
            }
        }
    }
}

final class BackoffVectorTests: XCTestCase {
    func testBackoffVectors() {
        for c in Vectors.load("backoff") {
            let failures = (c.input["failures"] as? Int) ?? -999
            XCTAssertNear((c.expected as? Double) ?? .nan, RetryBackoff.delay(afterFailures: failures), c.tolerance, c.name)
        }
    }
}

final class HealthVectorTests: XCTestCase {
    func testHealthVectors() {
        for c in Vectors.load("health") {
            var health = SourceHealth()
            for event in c.input["events"] as? [[String: Any]] ?? [] {
                let latency = event["latency"] as? Double
                switch event["event"] as? String {
                case "success":
                    health.recordSuccess(latency: latency ?? .nan)
                case "failure":
                    health.recordFailure(SourceError.http(status: 500), latency: latency)
                default:
                    XCTFail("\(c.name): unknown event")
                }
            }
            let expected = c.expected as? [String: Any] ?? [:]
            XCTAssertEqual(health.status.rawValue, expected["status"] as? String, "\(c.name) status")
            XCTAssertEqual(health.consecutiveFailures, expected["consecutiveFailures"] as? Int, "\(c.name) consecutiveFailures")
            XCTAssertEqual(health.lastError != nil, expected["hasError"] as? Bool, "\(c.name) hasError")
            if let latency = expected["lastLatency"] as? Double {
                XCTAssertNear(latency, health.lastLatency ?? .nan, c.tolerance, "\(c.name) lastLatency")
            } else {
                XCTAssertNil(health.lastLatency, "\(c.name) lastLatency")
            }
        }
    }
}

final class TextVectorTests: XCTestCase {
    func testTextVectors() {
        for c in Vectors.load("text") {
            let value = c.input["value"] as? String
            let fn = c.input["fn"] as? String ?? ""
            switch fn {
            case "plain":
                XCTAssertEqual(Text.plain(value), c.expected as? String, c.name)
            case "splitArtist":
                let expected = c.expected as? [String: Any] ?? [:]
                let split = Text.splitArtist(value)
                XCTAssertEqual(split.name, expected["name"] as? String, "\(c.name) name")
                XCTAssertEqual(split.details, expected["details"] as? String, "\(c.name) details")
            case "years":
                XCTAssertEqual(Text.years(in: value), (c.expected as? [Int]) ?? [-1], c.name)
            case "artistDetails":
                let expected = c.expected as? [String: Any] ?? [:]
                let details = ArtistDetails(value)
                XCTAssertEqual(details.lifespan, expected["lifespan"] as? String, "\(c.name) lifespan")
                XCTAssertEqual(details.nationality, expected["nationality"] as? String, "\(c.name) nationality")
            case "csvField":
                XCTAssertEqual(FavoritesExporter.csvField(value), c.expected as? String, c.name)
            default:
                XCTFail("\(c.name): unknown fn \(fn)")
            }
        }
    }
}

/// Decodes each raw document, re-encodes the settings with JSONEncoder.salon and compares the whole tree with
/// `expected`. `"nextShortcut": "platformDefault"` stands for this platform's `GlobalShortcut.defaultNext`.
final class SettingsVectorTests: XCTestCase {
    func testSettingsVectors() throws {
        let platformDefault = try JSONSerialization.jsonObject(with: JSONEncoder.salon.encode(GlobalShortcut.defaultNext))
        for c in Vectors.load("settings") {
            guard let document = c.input["document"] else { XCTFail("\(c.name): missing document"); continue }
            guard var expected = c.expected as? [String: Any] else { XCTFail("\(c.name): expected is not an object"); continue }
            if expected["nextShortcut"] as? String == "platformDefault" { expected["nextShortcut"] = platformDefault }
            do {
                let settings = try JSONDecoder.salon.decode(AppSettings.self, from: Vectors.data(document))
                let encoded = try JSONEncoder.salon.encode(settings)
                let actual = try JSONSerialization.jsonObject(with: encoded) as? NSDictionary
                XCTAssertEqual(actual, expected as NSDictionary,
                               "\(c.name): got \(String(decoding: encoded, as: UTF8.self))")
            } catch {
                XCTFail("\(c.name): \(error)")
            }
        }
    }
}

// MARK: - Sources area: cache.json (ImageCache) and picker.json (ArtworkPicker.candidateOrder)

/// "FFD8FF" → Data([0xFF, 0xD8, 0xFF]); "" → empty.
private func vectorHexData(_ hex: String) -> Data {
    var data = Data()
    var index = hex.startIndex
    while index < hex.endIndex {
        let next = hex.index(index, offsetBy: 2)
        data.append(UInt8(hex[index..<next], radix: 16)!)
        index = next
    }
    return data
}

final class CacheVectorTests: XCTestCase {
    func testCacheVectors() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("salon-cache-vectors-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: directory) }
        let cache = ImageCache(directory: directory)

        for c in Vectors.load("cache") {
            let expected = c.expected as? String
            switch c.input["fn"] as? String {
            case "fileExtension":
                let hex = c.input["hex"] as? String ?? ""
                XCTAssertEqual(ImageCache.fileExtension(of: vectorHexData(hex)), expected, c.name)
            case "baseName":
                let id = c.input["id"] as? String ?? ""
                XCTAssertEqual(cache.baseName(for: id), expected, c.name)
            default:
                XCTFail("\(c.name): unknown fn")
            }
        }
    }
}

/// A source that only carries the facts candidateOrder reads.
private struct PickerVectorSource: ArtSource {
    let id: SourceID
    let info: SourceInfo

    init(id: String, types: Set<ObjectType>, requiresAPIKey: Bool) {
        self.id = SourceID(id)
        self.info = SourceInfo(
            name: id, shortName: id, supportedTypes: types, hasQualityFlag: false, requiresAPIKey: requiresAPIKey,
            credit: "", homepage: URL(string: "https://example.org")!, website: URL(string: "https://example.org")!
        )
    }

    func randomArtwork(for query: ArtworkQuery) async throws -> Artwork { throw SourceError.noMatchingWorks }
    func healthCheck(apiKey: String?) async throws {}
}

final class PickerVectorTests: XCTestCase {
    func testPickerVectors() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("salon-picker-vectors-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: directory) }

        for c in Vectors.load("picker") {
            let sourceRows = c.input["sources"] as? [[String: Any]] ?? []
            let sources: [ArtSource] = sourceRows.map { row in
                PickerVectorSource(
                    id: row["id"] as? String ?? "",
                    types: Set((row["supportedTypes"] as? [String] ?? []).compactMap { ObjectType(rawValue: $0) }),
                    requiresAPIKey: row["requiresApiKey"] as? Bool ?? false
                )
            }
            let r = c.input["request"] as? [String: Any] ?? [:]
            func sourceIDs(_ key: String) -> Set<SourceID> { Set((r[key] as? [String] ?? []).map { SourceID($0) }) }
            var apiKeys: [SourceID: String] = [:]
            for (key, value) in r["apiKeys"] as? [String: String] ?? [:] { apiKeys[SourceID(key)] = value }
            let preferred = (r["preferredSource"] as? String).map { SourceID($0) }
            let request = ArtworkPicker.Request(
                objectTypes: Set((r["objectTypes"] as? [String] ?? []).compactMap { ObjectType(rawValue: $0) }),
                highlightsOnly: false,
                enabledSources: sourceIDs("enabledSources"),
                excludedIDs: [],
                apiKeys: apiKeys,
                preferredSource: preferred,
                avoidedSources: sourceIDs("avoidedSources"),
                failingSources: sourceIDs("failingSources")
            )
            let picker = ArtworkPicker(sources: sources, http: FixtureHTTPClient(), cache: ImageCache(directory: directory))

            let order = picker.candidateOrder(for: request).map { $0.id.rawValue }

            let expected = c.expected as? [String: Any] ?? [:]
            // The order is shuffled: compare the eligible set, sorted.
            XCTAssertEqual(order.sorted(), expected["eligible"] as? [String] ?? ["<missing>"], c.name)
            if let first = expected["first"] {
                if let firstID = first as? String {
                    XCTAssertEqual(order.first, firstID, "\(c.name): preferred source first")
                } else {
                    // No preference: the preferred source isn't eligible, so it isn't in the order at all.
                    XCTAssertFalse(order.contains { $0 == preferred?.rawValue }, "\(c.name): preferred source left out")
                }
            }
        }
    }
}
