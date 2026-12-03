// Prints the highest build number App Store Connect has for Ex Libris (iPhone and Mac together,
// since they share one app record), or 0 if there are none. Used by release.sh to stop before
// archiving a build number that's already been uploaded.
//
// Reads ASC_KEY_ID, ASC_ISSUER_ID and ASC_KEY_PATH from the environment (release.sh sets them).
// Run from the repository root: swift scripts/testflight-latest.swift

import CryptoKit
import Foundation

let bundleId = "in.lyfa.exlibris"

func fail(_ message: String) -> Never {
    FileHandle.standardError.write(Data("testflight-latest: \(message)\n".utf8))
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

// A short-lived token for the App Store Connect API (ES256 JWT).
func base64url(_ data: Data) -> String {
    data.base64EncodedString().replacingOccurrences(of: "+", with: "-")
        .replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
}
let now = Int(Date().timeIntervalSince1970)
let header = try JSONSerialization.data(withJSONObject: ["alg": "ES256", "kid": keyId, "typ": "JWT"])
let claims = try JSONSerialization.data(withJSONObject: [
    "iss": issuerId, "iat": now, "exp": now + 600, "aud": "appstoreconnect-v1",
] as [String: Any])
let signingInput = base64url(header) + "." + base64url(claims)
let signature = try key.signature(for: Data(signingInput.utf8)).rawRepresentation
let token = signingInput + "." + base64url(signature)

func get(_ path: String) async -> [String: Any] {
    guard let url = URL(string: "https://api.appstoreconnect.apple.com" + path) else { fail("bad URL \(path)") }
    var request = URLRequest(url: url)
    request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
    guard let (data, response) = try? await URLSession.shared.data(for: request) else {
        fail("couldn't reach App Store Connect")
    }
    let status = (response as? HTTPURLResponse)?.statusCode ?? 0
    guard status == 200, let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
        fail("App Store Connect answered \(status): \(String(decoding: data, as: UTF8.self).prefix(300))")
    }
    return json
}

let apps = await get("/v1/apps?filter[bundleId]=\(bundleId)&fields[apps]=bundleId")
guard let appId = (apps["data"] as? [[String: Any]])?.first?["id"] as? String else {
    fail("no app with bundle ID \(bundleId) on this account")
}
// Newest uploads first; build numbers only ever go up, so the highest is among the latest few.
let builds = await get("/v1/builds?filter[app]=\(appId)&sort=-uploadedDate&limit=50&fields[builds]=version")
let numbers = (builds["data"] as? [[String: Any]] ?? []).compactMap {
    (($0["attributes"] as? [String: Any])?["version"] as? String).flatMap { Int($0) }
}
print(numbers.max() ?? 0)
