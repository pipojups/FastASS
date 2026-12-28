package app.fastass

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import android.provider.MediaStore
import android.webkit.MimeTypeMap
import java.io.EOFException
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class Item(val dir: File, val kind: String, val name: String, val from: String, val time: Long) {
    val data get() = File(dir, "data")
    val size get() = data.length()
    fun text() = data.readText()
}

class HistoryEntry(val outgoing: Boolean, val name: String, val time: Long = System.currentTimeMillis())

/** Несохранённое: максимум 5 элементов, шестой вытесняет самый старый. */
class Inbox(private val root: File) {
    private val items = ArrayList<Item>() // от старых к новым

    init {
        root.mkdirs()
        root.listFiles()?.sortedBy { it.name }?.forEach { d ->
            val meta = File(d, "meta")
            if (!meta.exists() || !File(d, "data").exists()) d.deleteRecursively() // недокачанное
            else formDecode(meta.readText()).let {
                items.add(Item(d, it["kind"] ?: "file", it["name"] ?: "file", it["from"] ?: "", meta.lastModified()))
            }
        }
        trim()
    }

    fun newest(): List<Item> = synchronized(items) { items.reversed() }

    /** Принимает ровно size байт. При обрыве ничего не остаётся. */
    fun receive(body: InputStream, size: Long, kind: String, name: String, from: String): Item {
        val now = System.currentTimeMillis()
        val it = Item(File(root, "${now}_${randomHex(4)}"), kind, safeName(name), from, now)
        it.dir.mkdirs()
        try {
            it.data.outputStream().use { out ->
                val buf = ByteArray(65536)
                var left = size
                while (left > 0) {
                    val n = body.read(buf, 0, minOf(buf.size.toLong(), left).toInt())
                    if (n <= 0) throw EOFException()
                    out.write(buf, 0, n)
                    left -= n
                }
            }
            File(it.dir, "meta").writeText(formEncode("kind" to it.kind, "name" to it.name, "from" to it.from))
        } catch (e: IOException) {
            it.dir.deleteRecursively()
            throw e
        }
        synchronized(items) { items.add(it) }
        trim()
        return it
    }

    private fun trim() = synchronized(items) {
        while (items.size > MAX) items.removeAt(0).dir.deleteRecursively()
    }

    /** Переносит элемент в папку сохранения и убирает из кэша. Возвращает папку. */
    fun save(ctx: Context, it: Item): String {
        val name = if (it.kind == "text") ctx.getString(R.string.text_file, SimpleDateFormat("yyyy-MM-dd HH-mm-ss", Locale.ROOT).format(Date(it.time))) else it.name
        val mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substringAfterLast('.', "").lowercase()) ?: "application/octet-stream"
        val tree = SaveFolder.tree(ctx)
        if (tree == null) saveDefault(ctx, it, name, mime) else saveTo(ctx, tree, it, name, mime)
        remove(it)
        return SaveFolder.name(ctx)
    }

    private fun write(ctx: Context, it: Item, uri: Uri) =
        (ctx.contentResolver.openOutputStream(uri) ?: throw IOException(ctx.getString(R.string.no_storage))).use { out -> it.data.inputStream().use { i -> i.copyTo(out) } }

    private fun saveDefault(ctx: Context, it: Item, name: String, mime: String) {
        val values = ContentValues().apply {
            put(MediaStore.MediaColumns.DISPLAY_NAME, name)
            put(MediaStore.MediaColumns.MIME_TYPE, mime)
            put(MediaStore.MediaColumns.RELATIVE_PATH, SaveFolder.DEFAULT)
            put(MediaStore.MediaColumns.IS_PENDING, 1)
        }
        val cr = ctx.contentResolver
        val uri = cr.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: throw IOException(ctx.getString(R.string.no_storage))
        try {
            write(ctx, it, uri)
            cr.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
        } catch (e: IOException) {
            cr.delete(uri, null, null)
            throw e
        }
    }

    private fun saveTo(ctx: Context, tree: Uri, it: Item, name: String, mime: String) {
        val cr = ctx.contentResolver
        val uri = try {
            DocumentsContract.createDocument(cr, DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree)), mime, name)
        } catch (_: Exception) { null } // папку удалили или забрали доступ: у каждого хранилища своё исключение
            ?: throw IOException(ctx.getString(R.string.folder_lost))
        try { write(ctx, it, uri) } catch (e: IOException) {
            try { DocumentsContract.deleteDocument(cr, uri) } catch (_: Exception) { }
            throw e
        }
    }

    /** Удаляет несохранённый элемент из кэша. */
    fun remove(it: Item) {
        synchronized(items) { items.remove(it) }
        it.dir.deleteRecursively()
    }

    companion object {
        const val MAX = 5

        fun safeName(raw: String): String {
            var n = raw.replace('\\', '/').substringAfterLast('/')
            n = n.map { if (it.code < 32 || it in ":*?\"<>|") '_' else it }.joinToString("").trim(' ', '.')
            if (n.length > 120) {
                val ext = n.substringAfterLast('.', "").let { if (it.isEmpty() || it.length > 19) "" else ".$it" }
                n = n.take(120 - ext.length) + ext
            }
            return n.ifEmpty { "file" }
        }
    }
}
