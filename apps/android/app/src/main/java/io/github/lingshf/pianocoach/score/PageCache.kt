package io.github.lingshf.pianocoach.score

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.EOFException
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.zip.CRC32

/**
 * Engraved pages kept on disk between opens (perf pass): a score engraved again at the same size and
 * zoom, with the same fingering, skips Verovio's layout and drawing. Entries are keyed by everything
 * the SVG depends on ([key]); the folder is kept under [maxBytes], least recently used out first. An
 * entry that cannot be read back whole is removed and the score engraved again. Stores from one
 * thread only; [ScoreEngine] reads on its Verovio thread and stores and sweeps on one other.
 */
class PageCache(
    private val dir: File,
    private val maxBytes: Long = MAX_BYTES,
) {
    /** The pages stored under [key], or null when there are none or they cannot be read back whole. */
    fun get(key: String): List<String>? {
        val file = File(dir, key + SUFFIX)
        if (!file.isFile) return null
        return try {
            read(file).also { file.setLastModified(System.currentTimeMillis()) }
        } catch (e: IOException) {
            file.delete()
            null
        }
    }

    /** Whether pages are stored under [key]; [get] may still find them unreadable. */
    fun has(key: String): Boolean = File(dir, key + SUFFIX).isFile

    /** Stores [pages] under [key], replacing what was there whole, then keeps the folder under its size. */
    fun put(
        key: String,
        pages: List<String>,
    ) {
        dir.mkdirs()
        val tmp = File.createTempFile(TMP_PREFIX, TMP_SUFFIX, dir)
        try {
            DataOutputStream(tmp.outputStream().buffered()).use { out ->
                val crc = CRC32()
                out.writeInt(MAGIC)
                out.writeInt(pages.size)
                for (page in pages) {
                    val bytes = page.encodeToByteArray()
                    out.writeInt(bytes.size)
                    out.write(bytes)
                    crc.update(bytes)
                }
                out.writeLong(crc.value)
            }
            if (!tmp.renameTo(File(dir, key + SUFFIX))) throw IOException("could not store $key")
        } finally {
            tmp.delete()
        }
        sweep()
    }

    /** Removes every entry. */
    fun clear() {
        dir.listFiles()?.forEach { it.delete() }
    }

    private fun read(file: File): List<String> {
        val size = file.length()
        DataInputStream(file.inputStream().buffered()).use { input ->
            try {
                if (input.readInt() != MAGIC) throw IOException("not a page cache entry")
                val count = input.readInt()
                // A torn or foreign file must not make us allocate more than the file holds.
                if (count < 0 || count > size / 4) throw IOException("bad page count $count")
                val crc = CRC32()
                val pages =
                    List(count) {
                        val length = input.readInt()
                        if (length < 0 || length > size) throw IOException("bad page length $length")
                        val bytes = ByteArray(length)
                        input.readFully(bytes)
                        crc.update(bytes)
                        bytes.decodeToString()
                    }
                if (input.readLong() != crc.value || input.read() != -1) throw IOException("damaged entry")
                return pages
            } catch (e: EOFException) {
                throw IOException("truncated entry", e)
            }
        }
    }

    /**
     * Removes the temporary files a killed store left and keeps the folder under its size. A temporary file
     * is only taken as left once it is [STALE_TMP_MS] old, as another engine may still be writing it.
     */
    fun sweep() {
        val stale = System.currentTimeMillis() - STALE_TMP_MS
        dir.listFiles { f -> f.name.endsWith(TMP_SUFFIX) && f.lastModified() < stale }?.forEach { it.delete() }
        val files =
            dir
                .listFiles { f -> f.isFile && f.name.endsWith(SUFFIX) }
                .orEmpty()
                .sortedByDescending { it.lastModified() }
        var total = 0L
        for (f in files) {
            total += f.length()
            if (total > maxBytes) f.delete()
        }
    }

    companion object {
        /** About ten long scores at two zooms; the system may also clear the cache folder itself. */
        const val MAX_BYTES = 48L * 1024 * 1024
        private const val MAGIC = 0x50434731 // "PCG1"
        private const val SUFFIX = ".pages"
        private const val TMP_PREFIX = "pages-"
        private const val TMP_SUFFIX = ".tmp"

        /** Longer than any store takes; a temporary file this old belongs to no store still running. */
        const val STALE_TMP_MS = 60_000L

        /** Off in the benchmark's cold rounds, so an open there always engraves; writes still happen. */
        @Volatile var reads = true

        /** A key for everything in [parts], in order. */
        fun key(vararg parts: String): String {
            val digest = MessageDigest.getInstance("SHA-256")
            for (part in parts) {
                digest.update(part.encodeToByteArray())
                digest.update(0.toByte())
            }
            return digest.digest().joinToString("") { "%02x".format(it) }
        }
    }
}
