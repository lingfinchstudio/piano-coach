import Foundation
import ScoreCore

/// Engraves a score's pages after the first, a page per engine call, and adds them under the pages shown a few at a
/// time. If the engine can no longer give more pages of that layout, the score is laid out again whole; if that
/// fails too, the error is the caller's to show, never dropped with the score left short of its pages.
@MainActor
enum ProgressivePages {
    enum Outcome {
        /// Every page is shown.
        case done
        /// A newer layout, another score or a cancel took over: nothing to show or report.
        case stale
        /// More pages failed; this is the score laid out again, whole.
        case replaced(LoadedScore)
        /// More pages and the whole layout both failed; the pages already shown stay.
        case failed(any Error)
    }

    /// - Parameters:
    ///   - current: the score on screen now.
    ///   - more: pages `from` (0-based), one engine call.
    ///   - reload: the score laid out again whole, at its layout width.
    ///   - append: adds pages under those shown.
    static func loadRest(
        current: @MainActor () -> LoadedScore?,
        more: @MainActor (LoadedScore, Int) async throws -> [ScorePage],
        reload: @MainActor (LoadedScore) async throws -> LoadedScore,
        append: @MainActor ([ScorePage]) -> Void
    ) async -> Outcome {
        guard let first = current() else { return .stale }
        func isStill(_ layout: LoadedScore) -> Bool {
            guard !Task.isCancelled, let now = current() else { return false }
            return now.generation == layout.generation && now.layoutWidth == layout.layoutWidth
        }
        var batch: [ScorePage] = []
        while true {
            guard isStill(first), let shown = current() else { return .stale }
            let start = shown.pages.count + batch.count
            guard start < first.pageCount else { break }
            do {
                let pages = try await more(shown, start)
                guard isStill(first), !pages.isEmpty, current()?.pages.count == shown.pages.count else {
                    return .stale
                }
                batch += pages
                if batch.count >= 4 || start + pages.count >= first.pageCount {
                    append(batch)
                    batch = []
                }
            } catch {
                do {
                    let whole = try await reload(first)
                    guard isStill(first), whole.layoutWidth == first.layoutWidth else { return .stale }
                    return .replaced(whole)
                } catch {
                    return isStill(first) ? .failed(error) : .stale
                }
            }
        }
        if !batch.isEmpty { append(batch) }
        return .done
    }
}
