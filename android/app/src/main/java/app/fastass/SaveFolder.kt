package app.fastass

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Environment
import android.provider.DocumentsContract
import java.io.File

/** Куда сохранять. Пока папку не выбрали, это Download/FastASS. */
object SaveFolder {
    const val DEFAULT = "Download/FastASS"
    private const val STORAGE = "com.android.externalstorage.documents"
    private const val ACCESS = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION

    private fun prefs(ctx: Context) = ctx.getSharedPreferences("folder", Context.MODE_PRIVATE)

    /** Выбранная папка или null. */
    fun tree(ctx: Context): Uri? = prefs(ctx).getString("uri", null)?.let(Uri::parse)

    fun name(ctx: Context): String = prefs(ctx).getString("name", null) ?: DEFAULT

    /** Адрес папки для системного приложения «Файлы». */
    fun document(ctx: Context): Uri = tree(ctx)?.let { DocumentsContract.buildDocumentUri(it.authority, DocumentsContract.getTreeDocumentId(it)) }
        ?: DocumentsContract.buildDocumentUri(STORAGE, "primary:$DEFAULT")

    fun choose(ctx: Context, uri: Uri) {
        val cr = ctx.contentResolver
        cr.takePersistableUriPermission(uri, ACCESS) // доступ остаётся и после перезагрузки
        tree(ctx)?.let { old ->
            if (old != uri) try { cr.releasePersistableUriPermission(old, ACCESS) } catch (_: SecurityException) { }
        }
        val id = DocumentsContract.getTreeDocumentId(uri)
        val path = if (uri.authority == STORAGE) id.substringAfter(':') else ""
        prefs(ctx).edit().putString("uri", uri.toString()).putString("name", path.ifEmpty { title(ctx, uri, id) }).apply()
    }

    private fun title(ctx: Context, uri: Uri, id: String): String = ctx.contentResolver.query(
        DocumentsContract.buildDocumentUriUsingTree(uri, id), arrayOf(DocumentsContract.Document.COLUMN_DISPLAY_NAME), null, null, null
    )?.use { if (it.moveToFirst()) it.getString(0) else null } ?: id

    /** До первого сохранения папки ещё нет, и открывать было бы нечего. */
    fun prepare(ctx: Context) {
        if (tree(ctx) == null) File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "FastASS").mkdirs()
    }
}