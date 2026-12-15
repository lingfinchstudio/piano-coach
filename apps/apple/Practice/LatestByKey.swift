/// Request generations per key (e.g. a profile and piece): a result is applied only if its request is still the
/// key's latest, so a slower earlier read or change never replaces what a later one brought back.
@MainActor
public final class LatestByKey {
    private var latest: [String: Int] = [:]

    public init() {}

    /// Starts a request for `key`; its token is the key's new latest.
    public func begin(_ key: String) -> Int {
        let token = latest[key, default: 0] + 1
        latest[key] = token
        return token
    }

    public func isLatest(_ token: Int, for key: String) -> Bool {
        latest[key] == token
    }
}
