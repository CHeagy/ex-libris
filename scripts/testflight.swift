// Usage: swift scripts/testflight.swift latest
//        swift scripts/testflight.swift public <build> [notes]
// Needs ASC_KEY_ID, ASC_ISSUER_ID and ASC_KEY_PATH.

import CryptoKit
import Foundation

let bundleId = "in.lyfa.exlibris"
let publicGroup = "Public"

func fail(_ message: String) -> Never {
    FileHandle.standardError.write(Data("testflight: \(message)\n".utf8))
    exit(1)
}

let env = ProcessInfo.processInfo.environment
guard let keyId = env["ASC_KEY_ID"], let issuerId = env["ASC_ISSUER_ID"], let keyPath = env["ASC_KEY_PATH"] else {
    fail("ASC_KEY_ID, ASC_ISSUER_ID and ASC_KEY_PATH must be set")
}
guard let pem = try? String(contentsOfFile: keyPath, encoding: .utf8),
      let key = try? P256.Signing.PrivateKey(pemRepresentation: pem) else {
    fail("couldn't read the API key at \(keyPath)")
}

func base64url(_ data: Data) -> String {
    data.base64EncodedString().replacingOccurrences(of: "+", with: "-")
        .replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
}

func token() -> String {
    let now = Int(Date().timeIntervalSince1970)
    let header = try! JSONSerialization.data(withJSONObject: ["alg": "ES256", "kid": keyId, "typ": "JWT"])
    let claims = try! JSONSerialization.data(withJSONObject: [
        "iss": issuerId, "iat": now, "exp": now + 600, "aud": "appstoreconnect-v1",
    ] as [String: Any])
    let signingInput = base64url(header) + "." + base64url(claims)
    let signature = try! key.signature(for: Data(signingInput.utf8)).rawRepresentation
    return signingInput + "." + base64url(signature)
}

typealias JSON = [String: Any]

@discardableResult
func call(_ method: String, _ path: String, _ body: JSON? = nil, allow: Set<Int> = []) async -> (Int, JSON) {
    guard let url = URL(string: "https://api.appstoreconnect.apple.com" + path) else { fail("bad URL \(path)") }
    var request = URLRequest(url: url)
    request.httpMethod = method
    request.setValue("Bearer \(token())", forHTTPHeaderField: "Authorization")
    if let body {
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try? JSONSerialization.data(withJSONObject: body)
    }
    guard let (data, response) = try? await URLSession.shared.data(for: request) else {
        fail("couldn't reach App Store Connect")
    }
    let status = (response as? HTTPURLResponse)?.statusCode ?? 0
    let json = (try? JSONSerialization.jsonObject(with: data)) as? JSON ?? [:]
    guard status < 300 || allow.contains(status) else {
        fail("\(method) \(path) answered \(status): \(String(decoding: data, as: UTF8.self).prefix(400))")
    }
    return (status, json)
}

func items(_ json: JSON) -> [JSON] { json["data"] as? [JSON] ?? [] }
func attributes(_ item: JSON) -> JSON { item["attributes"] as? JSON ?? [:] }

func appId() async -> String {
    let (_, apps) = await call("GET", "/v1/apps?filter[bundleId]=\(bundleId)&fields[apps]=bundleId")
    guard let id = items(apps).first?["id"] as? String else { fail("no app with bundle ID \(bundleId) on this account") }
    return id
}

func latest() async {
    let app = await appId()
    let (_, builds) = await call("GET", "/v1/builds?filter[app]=\(app)&sort=-uploadedDate&limit=50&fields[builds]=version")
    let numbers = items(builds).compactMap { (attributes($0)["version"] as? String).flatMap { Int($0) } }
    print(numbers.max() ?? 0)
}

func publish(build: String, notes: String) async {
    let app = await appId()

    print("Waiting for App Store Connect to process build \(build)…")
    var buildId: String?
    let deadline = Date().addingTimeInterval(60 * 60)
    while Date() < deadline {
        let (_, found) = await call("GET", "/v1/builds?filter[app]=\(app)&filter[version]=\(build)"
            + "&filter[preReleaseVersion.platform]=IOS&fields[builds]=processingState")
        if let item = items(found).first {
            switch attributes(item)["processingState"] as? String {
            case "VALID": buildId = item["id"] as? String
            case "FAILED", "INVALID": fail("App Store Connect couldn't process build \(build)")
            default: break
            }
        }
        if buildId != nil { break }
        try? await Task.sleep(for: .seconds(30))
    }
    guard let buildId else { fail("build \(build) still isn't processed after an hour; run this again later") }

    if !notes.isEmpty {
        let (_, localizations) = await call("GET", "/v1/builds/\(buildId)/betaBuildLocalizations")
        if let existing = items(localizations).first(where: { attributes($0)["locale"] as? String == "en-US" }),
           let id = existing["id"] as? String {
            await call("PATCH", "/v1/betaBuildLocalizations/\(id)", ["data": [
                "type": "betaBuildLocalizations", "id": id, "attributes": ["whatsNew": notes],
            ]])
        } else {
            await call("POST", "/v1/betaBuildLocalizations", ["data": [
                "type": "betaBuildLocalizations",
                "attributes": ["locale": "en-US", "whatsNew": notes],
                "relationships": ["build": ["data": ["type": "builds", "id": buildId]]],
            ]])
        }
    }

    let (_, groups) = await call("GET", "/v1/apps/\(app)/betaGroups?fields[betaGroups]=name,publicLink")
    guard let group = items(groups).first(where: { attributes($0)["name"] as? String == publicGroup }),
          let groupId = group["id"] as? String else {
        fail("there's no beta group named \(publicGroup)")
    }
    // The group-side route (betaGroups/…/relationships/builds) answers 404 for builds of a new version.
    await call("POST", "/v1/builds/\(buildId)/relationships/betaGroups", ["data": [["type": "betaGroups", "id": groupId]]])

    let link = attributes(group)["publicLink"] as? String ?? ""
    let (_, detail) = await call("GET", "/v1/builds/\(buildId)/buildBetaDetail")
    let state = attributes(detail["data"] as? JSON ?? [:])["externalBuildState"] as? String ?? ""
    switch state {
    case "READY_FOR_BETA_SUBMISSION", "MISSING_EXPORT_COMPLIANCE":
        await call("POST", "/v1/betaAppReviewSubmissions", ["data": [
            "type": "betaAppReviewSubmissions",
            "relationships": ["build": ["data": ["type": "builds", "id": buildId]]],
        ]])
        print("Build \(build) is in the \(publicGroup) group and submitted for beta review. Testers get it once Apple approves it. \(link)")
    case "BETA_APPROVED", "IN_BETA_TESTING":
        print("Build \(build) is in the \(publicGroup) group and already approved. \(link)")
    case "WAITING_FOR_BETA_REVIEW", "IN_BETA_REVIEW":
        print("Build \(build) is in the \(publicGroup) group and already waiting for beta review.")
    default:
        fail("build \(build) is in the \(publicGroup) group, but its beta review state is \(state), so it wasn't submitted")
    }
}

let args = CommandLine.arguments
switch args.count > 1 ? args[1] : "" {
case "latest":
    await latest()
case "public":
    guard args.count > 2, Int(args[2]) != nil else { fail("usage: testflight.swift public <build> [notes]") }
    await publish(build: args[2], notes: args.count > 3 ? args[3] : "")
default:
    fail("usage: testflight.swift latest | public <build> [notes]")
}
