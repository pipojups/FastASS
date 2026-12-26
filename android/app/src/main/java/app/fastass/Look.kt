package app.fastass

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorFilter
import android.graphics.ImageDecoder
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.RectF
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.Drawable
import android.net.Uri
import java.io.File
import java.io.IOException

/** Тема: цвета и фон. Выбор хранится в настройках приложения. */
class Look(ctx: Context) {
    private val prefs = ctx.getSharedPreferences("look", Context.MODE_PRIVATE)
    private val photo: Bitmap? = if (prefs.getString("theme", null) == "photo") try {
        ImageDecoder.decodeBitmap(ImageDecoder.createSource(photoFile(ctx)))
    } catch (_: IOException) { null } else null

    val theme: String = prefs.getString("theme", null)?.takeIf { it in THEMES && (it != "photo" || photo != null) } ?: "glass"
    val accentIndex = prefs.getInt("accent", 0).coerceIn(ACCENTS.indices)
    val accent = ACCENTS[accentIndex]
    val light = theme == "white"

    val text = if (light) Color.rgb(24, 24, 30) else Color.rgb(245, 245, 250)
    val muted = if (light) Color.rgb(100, 100, 112) else Color.rgb(184, 184, 205)
    val error = if (light) Color.rgb(190, 35, 30) else Color.rgb(255, 150, 140)

    /** Фон диалогов: сплошной, чтобы поверх чего угодно читалось. */
    val sheet = when (theme) {
        "white" -> Color.rgb(248, 248, 252)
        "glass" -> Color.rgb(42, 38, 82)
        else -> Color.rgb(28, 28, 33)
    }

    fun panel(radius: Float, line: Float) = when {
        light -> Glass(radius, line, 0xF2FFFFFF.toInt(), 0xE0FFFFFF.toInt(), 36, Color.BLACK)
        theme == "photo" || theme == "clear" -> Glass(radius, line, 0x70000000, 0x90000000.toInt(), 110)
        else -> Glass(radius, line, 0x30FFFFFF, 0x12FFFFFF)
    }

    fun button(radius: Float, line: Float) =
        if (light) Glass(radius, line, 0x0E000000, 0x1C000000, 44, Color.BLACK) else Glass(radius, line, 0x3DFFFFFF, 0x1CFFFFFF, 140)

    fun primary(radius: Float, line: Float, color: Int = accent): Glass {
        fun up(c: Int) = c + (255 - c) / 5
        return Glass(radius, line, Color.argb(235, up(Color.red(color)), up(Color.green(color)), up(Color.blue(color))),
            Color.argb(235, Color.red(color), Color.green(color), Color.blue(color)), 190)
    }

    fun backdrop(): Drawable = when (theme) {
        "black" -> ColorDrawable(Color.BLACK)
        "white" -> ColorDrawable(Color.rgb(240, 240, 246))
        "clear" -> ColorDrawable(0x73000000) // под ним обои телефона
        "photo" -> PhotoBackdrop(photo!!)
        else -> Backdrop()
    }

    companion object {
        val THEMES = listOf("glass", "black", "white", "clear", "photo")
        val ACCENTS = intArrayOf(Color.rgb(91, 91, 235), Color.rgb(20, 120, 240), Color.rgb(20, 150, 90), Color.rgb(220, 60, 135), Color.rgb(225, 100, 25))

        private fun photoFile(ctx: Context) = File(ctx.filesDir, "theme.jpg")

        fun save(ctx: Context, theme: String, accent: Int) =
            ctx.getSharedPreferences("look", Context.MODE_PRIVATE).edit().putString("theme", theme).putInt("accent", accent).apply()

        /** Сохраняет свою уменьшенную копию: исходное фото потом можно удалить. */
        fun savePhoto(ctx: Context, uri: Uri) {
            val b = ImageDecoder.decodeBitmap(ImageDecoder.createSource(ctx.contentResolver, uri)) { d, info, _ ->
                d.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
                val k = minOf(1f, 1600f / maxOf(info.size.width, info.size.height))
                d.setTargetSize(maxOf(1, (info.size.width * k).toInt()), maxOf(1, (info.size.height * k).toInt()))
            }
            val tmp = File(ctx.filesDir, "theme.tmp")
            tmp.outputStream().use { b.compress(Bitmap.CompressFormat.JPEG, 88, it) }
            if (!tmp.renameTo(photoFile(ctx))) throw IOException()
        }
    }
}

/** Фото на весь экран, чуть затемнённое, чтобы текст читался. */
class PhotoBackdrop(private val photo: Bitmap) : Drawable() {
    private val paint = Paint(Paint.FILTER_BITMAP_FLAG)

    override fun draw(c: Canvas) {
        val k = maxOf(bounds.width().toFloat() / photo.width, bounds.height().toFloat() / photo.height)
        val w = photo.width * k
        val h = photo.height * k
        val x = (bounds.width() - w) / 2
        val y = (bounds.height() - h) / 2
        c.save()
        c.clipRect(bounds)
        c.drawBitmap(photo, null, RectF(x, y, x + w, y + h), paint)
        c.drawColor(0x5F000000)
        c.restore()
    }

    override fun setAlpha(a: Int) {}
    override fun setColorFilter(f: ColorFilter?) {}
    @Deprecated("Deprecated in Java") override fun getOpacity() = PixelFormat.OPAQUE
}
