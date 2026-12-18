package io.github.lingshf.pianocoach.history

import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import pianocoach.drill.SightFile
import pianocoach.drill.SightRecord
import java.io.File
import java.io.IOException

/** One profile's sight-reading excerpts, newest first (AN50, docs/ux.md "Sight-reading"). Local only. */
interface SightStore {
    /** Empty if none are saved yet. Throws [UnreadableHistoryException] if the saved excerpts cannot be read. */
    suspend fun load(): List<SightRecord>

    suspend fun save(records: List<SightRecord>)
}

/** Keeps nothing on disk; for tests. */
class MemorySightStore(
    var records: List<SightRecord> = emptyList(),
) : SightStore {
    override suspend fun load() = records

    override suspend fun save(records: List<SightRecord>) {
        this.records = records
    }
}

/** `sightreading-<id>.json`, written like [FileIntervalStore]: replaced through a temporary file, an unreadable one moved aside. */
class FileSightStore(
    private val file: File,
    private val io: CoroutineDispatcher = Dispatchers.IO,
) : SightStore {
    /** Guards the file against a save landing after its profile was deleted. */
    internal val lock = Any()

    /** Set, under [lock], when the profile is deleted: no save writes the file again. */
    internal var retired = false

    override suspend fun load(): List<SightRecord> =
        withContext(io) {
            if (!file.exists()) return@withContext emptyList()
            try {
                SightFile.decode(file.readText())
            } catch (e: IllegalArgumentException) {
                val aside =
                    generateSequence(0) { it + 1 }
                        .map { File(file.path + if (it == 0) ".unreadable" else ".unreadable-$it") }
                        .first { !it.exists() }
                if (!file.renameTo(aside)) throw UnreadableHistoryException("Your sight-reading could not be read", false, e)
                throw UnreadableHistoryException("Your sight-reading could not be read; it was kept as ${aside.name}", true, e)
            }
        }

    override suspend fun save(records: List<SightRecord>) =
        withContext(io) {
            synchronized(lock) {
                if (retired) return@withContext
                file.parentFile?.mkdirs()
                val tmp = File(file.path + ".tmp")
                tmp.writeText(SightFile.encode(records))
                if (!tmp.renameTo(file) && !(file.delete() && tmp.renameTo(file))) {
                    tmp.delete()
                    throw IOException("Could not save the sight-reading excerpt")
                }
            }
        }
}
