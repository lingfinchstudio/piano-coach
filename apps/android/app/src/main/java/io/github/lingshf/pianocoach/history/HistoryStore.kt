package io.github.lingshf.pianocoach.history

import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import pianocoach.practice.HistoryEntry
import pianocoach.practice.PracticeHistory
import java.io.File
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap

/** Where finished practice sessions are kept (AN10). Local only; the app never uploads them. */
interface HistoryStore {
    /** All saved sessions; empty if there are none yet. Throws if the saved history cannot be read. */
    suspend fun load(): List<HistoryEntry>

    suspend fun save(entries: List<HistoryEntry>)
}

/** The saved history is not a history file. If [setAside], it was moved away and a new one may be written. */
class UnreadableHistoryException(
    message: String,
    val setAside: Boolean,
    cause: Throwable? = null,
) : IOException(message, cause)

/** Keeps nothing on disk; for tests. */
class MemoryHistoryStore(
    var entries: List<HistoryEntry> = emptyList(),
) : HistoryStore {
    override suspend fun load() = entries

    override suspend fun save(entries: List<HistoryEntry>) {
        this.entries = entries
    }
}

/**
 * `history.json` in the app's private files directory. Writes go to a temporary file that then
 * replaces the old one, so a crash never leaves half a file. A file that cannot be read is moved
 * aside to `history.json.unreadable` (or `.unreadable-N` if that name is taken), never overwritten
 * silently.
 */
class FileHistoryStore(
    private val file: File,
    private val io: CoroutineDispatcher = Dispatchers.IO,
) : HistoryStore {
    // Shared by every store on this file in the process: an app instance being closed may still be writing
    // the file when the next one reads it, which then waits for that write.
    private val lock = locks.computeIfAbsent(file.absolutePath) { Mutex() }

    override suspend fun load(): List<HistoryEntry> =
        lock.withLock {
            withContext(io) {
                if (!file.exists()) return@withContext emptyList()
                try {
                    PracticeHistory.decode(file.readText())
                } catch (e: IllegalArgumentException) {
                    // Earlier recovery copies are kept; each unreadable file gets a name of its own.
                    val aside =
                        generateSequence(0) { it + 1 }
                            .map { File(file.path + if (it == 0) ".unreadable" else ".unreadable-$it") }
                            .first { !it.exists() }
                    if (!file.renameTo(aside)) throw UnreadableHistoryException("The practice history could not be read", false, e)
                    throw UnreadableHistoryException("The practice history could not be read; it was kept as ${aside.name} and a new one started", true, e)
                }
            }
        }

    override suspend fun save(entries: List<HistoryEntry>) =
        lock.withLock {
            withContext(io) {
                file.parentFile?.mkdirs()
                val tmp = File(file.path + ".tmp")
                tmp.writeText(PracticeHistory.encode(entries))
                // Some file systems do not replace an existing file on rename.
                if (!tmp.renameTo(file) && !(file.delete() && tmp.renameTo(file))) {
                    tmp.delete()
                    throw IOException("Could not save the practice history")
                }
            }
        }

    private companion object {
        val locks = ConcurrentHashMap<String, Mutex>()
    }
}
