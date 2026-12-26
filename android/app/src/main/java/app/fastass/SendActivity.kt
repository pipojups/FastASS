package app.fastass

import android.app.Activity
import android.app.AlertDialog
import android.app.PendingIntent
import android.content.ClipboardManager
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.service.quicksettings.TileService

/** Невидимый экран для отправки в одно касание: «Поделиться», выделенный текст, плитка. */
class SendActivity : Activity() {
    private var done = false

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        when (intent.action) {
            Intent.ACTION_SEND -> {
                val uri = intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
                go(if (uri == null) intent.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString() else null, listOfNotNull(uri))
            }
            Intent.ACTION_SEND_MULTIPLE -> go(null, intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java) ?: emptyList())
            Intent.ACTION_PROCESS_TEXT -> go(intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT)?.toString(), emptyList())
        }
    }

    /** Android отдаёт буфер только окну в фокусе. */
    override fun onWindowFocusChanged(focus: Boolean) {
        super.onWindowFocusChanged(focus)
        if (!focus || intent.action != CLIPBOARD) return
        val item = getSystemService(ClipboardManager::class.java).primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)
        go(if (item?.uri == null) item?.text?.toString() else null, listOfNotNull(item?.uri))
    }

    private fun go(text: String?, uris: List<Uri>) {
        if (done) return
        done = true
        val peers = app.node.peers()
        when {
            peers.isEmpty() -> { startActivity(Intent(this, MainActivity::class.java)); finish() }
            text.isNullOrBlank() && uris.isEmpty() -> { app.toast("Нечего отправлять"); finish() }
            peers.size == 1 -> send(peers[0], text, uris)
            else -> {
                val sorted = peers.sortedByDescending { it.id == app.node.lastPeer }
                AlertDialog.Builder(this).setTitle("Куда отправить?")
                    .setItems(sorted.map { it.name }.toTypedArray()) { _, i -> send(sorted[i], text, uris) }
                    .setOnCancelListener { finish() }.show()
            }
        }
    }

    private fun send(peer: Peer, text: String?, uris: List<Uri>) {
        // Intent ограничен примерно 1 МБ на всё приложение
        if ((text?.length ?: 0) > 200_000) app.toast("Слишком длинный текст, отправь его из приложения")
        else try { NodeService.send(this, peer, text, uris) }
        catch (_: SecurityException) { app.toast("Приложение не дало доступ к файлу") }
        finish()
    }

    companion object { const val CLIPBOARD = "app.fastass.CLIPBOARD" }
}

/** Плитка в шторке: отправляет буфер обмена. */
class ClipTile : TileService() {
    override fun onClick() = if (isLocked) unlockAndRun(::open) else open()

    private fun open() {
        val i = Intent(this, SendActivity::class.java).setAction(SendActivity.CLIPBOARD).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (Build.VERSION.SDK_INT >= 34) startActivityAndCollapse(PendingIntent.getActivity(this, 1, i, PendingIntent.FLAG_IMMUTABLE))
        else @Suppress("DEPRECATION", "StartActivityAndCollapseDeprecated") startActivityAndCollapse(i)
    }
}
