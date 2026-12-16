package io.github.lingshf.pianocoach.score

/**
 * Kotlin handle to a Verovio toolkit in libverovio.so (via the thin libpianocoach_score.so bridge).
 * Not thread-safe: use one instance from one thread. After [close] every call throws, never reaching native code.
 */
class VerovioToolkit(resourcePath: String) : AutoCloseable {
    private var ptr: Long = nativeCreate(resourcePath)

    init {
        check(ptr != 0L) { "Verovio could not start" }
    }

    private val handle: Long get() = ptr.also { check(it != 0L) { "The Verovio toolkit is closed" } }

    val version: String get() = nativeVersion(handle)

    fun setOptions(json: String): Boolean = nativeSetOptions(handle, json)

    fun loadData(data: String): Boolean = nativeLoadData(handle, data)

    fun redoLayout(json: String) = nativeRedoLayout(handle, json)

    val pageCount: Int get() = nativePageCount(handle)

    fun renderToSvg(page: Int): String = nativeRenderToSvg(handle, page)

    fun renderToTimemap(json: String): String = nativeRenderToTimemap(handle, json)

    fun getMei(json: String = "{}"): String = nativeGetMei(handle, json)

    fun getMidiValuesForElement(id: String): String = nativeGetMidiValues(handle, id)

    fun pageWithElement(id: String): Int = nativePageWithElement(handle, id)

    override fun close() {
        if (ptr != 0L) nativeDestroy(ptr)
        ptr = 0L
    }

    private companion object {
        init {
            System.loadLibrary("verovio")
            System.loadLibrary("pianocoach_score")
        }

        @JvmStatic external fun nativeCreate(resourcePath: String): Long

        @JvmStatic external fun nativeDestroy(ptr: Long)

        @JvmStatic external fun nativeVersion(ptr: Long): String

        @JvmStatic external fun nativeSetOptions(ptr: Long, json: String): Boolean

        @JvmStatic external fun nativeLoadData(ptr: Long, data: String): Boolean

        @JvmStatic external fun nativeRedoLayout(ptr: Long, json: String)

        @JvmStatic external fun nativePageCount(ptr: Long): Int

        @JvmStatic external fun nativeRenderToSvg(ptr: Long, page: Int): String

        @JvmStatic external fun nativeRenderToTimemap(ptr: Long, json: String): String

        @JvmStatic external fun nativeGetMei(ptr: Long, json: String): String

        @JvmStatic external fun nativeGetMidiValues(ptr: Long, id: String): String

        @JvmStatic external fun nativePageWithElement(ptr: Long, id: String): Int
    }
}
