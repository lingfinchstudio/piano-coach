package io.github.lingshf.pianocoach.practice

import io.github.lingshf.pianocoach.history.SightStore
import io.github.lingshf.pianocoach.history.UnreadableHistoryException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import pianocoach.drill.SightRecord
import java.io.IOException
import java.util.IdentityHashMap

/**
 * The active profile's sight-reading excerpts (AN50, docs/ux.md "Sight-reading"), read and saved like
 * [IntervalController]'s sets: none is made before they were read, a failed read is never taken as none, nothing is
 * written after one, and a read finishing for a profile left meanwhile changes nothing. Everything runs on [scope].
 */
class SightShelf(
    private val scope: CoroutineScope,
) {
    private val _records = MutableStateFlow<List<SightRecord>>(emptyList())

    /** The active profile's excerpts, newest first. */
    val records: StateFlow<List<SightRecord>> = _records.asStateFlow()

    private val _historyRead = MutableStateFlow(HistoryRead.READY)

    /** Whether the active profile's excerpts are known: Start is off until they are, Try again is offered after a failure. */
    val historyRead: StateFlow<HistoryRead> = _historyRead.asStateFlow()

    private val _error = MutableStateFlow<String?>(null)

    /** A file set aside on reading, or an excerpt that could not be saved. */
    val error: StateFlow<String?> = _error.asStateFlow()

    private var store: SightStore? = null
    private var storeId: String? = null
    private var storeToken = 0
    private var loaded = false

    private class Saving {
        val lock = Mutex()
        val pending = mutableListOf<SightRecord>()
        var committed: List<SightRecord>? = null
    }

    private val saving = IdentityHashMap<SightStore, Saving>()
    private val saves = mutableMapOf<String?, MutableSet<Job>>()

    /** Shows [store]'s excerpts: profile [profileId]'s, or none when no profile is active. */
    fun setStore(
        store: SightStore?,
        profileId: String? = null,
    ) {
        this.store = store
        storeId = profileId
        loaded = false
        _records.value = emptyList()
        _error.value = null
        val token = ++storeToken
        _historyRead.value = if (store == null) HistoryRead.READY else HistoryRead.LOADING
        if (store != null) scope.launch { load(store, token) }
    }

    /** Try again after the excerpts could not be read. */
    fun retryRead() {
        val target = store ?: return
        if (_historyRead.value != HistoryRead.FAILED) return
        _error.value = null
        _historyRead.value = HistoryRead.LOADING
        val token = storeToken
        scope.launch { load(target, token) }
    }

    private suspend fun load(
        store: SightStore,
        token: Int,
    ) {
        val read =
            try {
                store.load()
            } catch (e: UnreadableHistoryException) {
                if (token != storeToken) return
                loaded = e.setAside
                if (loaded) _error.value = e.message
                _historyRead.value = if (loaded) HistoryRead.READY else HistoryRead.FAILED
                return
            } catch (e: IOException) {
                if (token == storeToken) _historyRead.value = HistoryRead.FAILED
                return
            }
        if (token != storeToken) return
        loaded = true
        _records.value = merge(_records.value, read)
        _historyRead.value = HistoryRead.READY
    }

    /** Profile [profileId] is being deleted: a save still on its way for it is dropped, not written. */
    fun forget(profileId: String) {
        saves.remove(profileId)?.forEach { it.cancel() }
    }

    /** Saves a finished excerpt for the active profile; nothing is saved while its excerpts are not read. */
    fun add(record: SightRecord) {
        val target = store ?: return
        if (!loaded) return
        _records.value = merge(listOf(record), _records.value)
        val token = storeToken
        val id = storeId
        val state = saving.getOrPut(target) { Saving() }
        state.pending += record
        val job =
            scope.launch(start = CoroutineStart.LAZY) {
                try {
                    state.lock.withLock {
                        val shown = if (token == storeToken) _records.value else emptyList()
                        val all = merge(state.pending, merge(state.committed.orEmpty(), shown))
                        target.save(all)
                        state.committed = all
                        state.pending.removeAll(all)
                    }
                } catch (e: IOException) {
                    if (token == storeToken) _error.value = SAVE_ERROR
                }
            }
        saves.getOrPut(id) { mutableSetOf() } += job
        job.invokeOnCompletion { saves[id]?.remove(job) }
        job.start()
    }

    fun dismissError() {
        _error.value = null
    }

    private fun merge(
        a: List<SightRecord>,
        b: List<SightRecord>,
    ): List<SightRecord> = (a + b).distinct().sortedByDescending { it.finishedAtMs }.take(MAX_RECORDS)

    companion object {
        const val MAX_RECORDS = 500
        const val SAVE_ERROR = "This excerpt could not be saved; the excerpts on this device were left as they were."
    }
}
