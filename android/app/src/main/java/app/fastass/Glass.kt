package app.fastass

import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorFilter
import android.graphics.LinearGradient
import android.graphics.Outline
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.RadialGradient
import android.graphics.Rect
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.drawable.Drawable

/** «Стекло»: полупрозрачная скруглённая форма с бликом по верхнему краю. */
class Glass(private val radius: Float, private val line: Float, private val top: Int, private val bottom: Int, private val edge: Int = 120, private val rimColor: Int = Color.WHITE) : Drawable() {
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val rim = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeWidth = line }
    private val box = RectF()

    override fun onBoundsChange(b: Rect) {
        box.set(b)
        box.inset(line / 2, line / 2)
        fill.shader = LinearGradient(0f, box.top, 0f, box.bottom, top, bottom, Shader.TileMode.CLAMP)
        rim.shader = LinearGradient(box.left, box.top, box.left + box.width() / 4, box.bottom,
            (edge shl 24) or (rimColor and 0xFFFFFF), ((if (rimColor == Color.WHITE) edge / 5 else edge) shl 24) or (rimColor and 0xFFFFFF), Shader.TileMode.CLAMP)
    }

    private fun corner() = minOf(radius, box.height() / 2)

    override fun draw(c: Canvas) {
        c.drawRoundRect(box, corner(), corner(), fill)
        c.drawRoundRect(box, corner(), corner(), rim)
    }

    override fun getOutline(o: Outline) {
        o.setRoundRect(bounds, minOf(radius, bounds.height() / 2f))
        o.alpha = 0f // только для обрезки, без тени
    }

    override fun setAlpha(a: Int) { fill.alpha = a; rim.alpha = a }
    override fun setColorFilter(f: ColorFilter?) { fill.colorFilter = f }
    @Deprecated("Deprecated in Java") override fun getOpacity() = PixelFormat.TRANSLUCENT
}

/** Фон экрана: тёмный, с мягкими цветными пятнами, которые просвечивают сквозь панели. */
class Backdrop : Drawable() {
    private val paints = ArrayList<Paint>()

    override fun onBoundsChange(b: Rect) {
        val w = b.width().toFloat()
        val h = b.height().toFloat()
        paints.clear()
        if (w <= 0 || h <= 0) return
        fun add(s: Shader) = paints.add(Paint(Paint.DITHER_FLAG).apply { shader = s })
        add(LinearGradient(0f, 0f, w * 0.5f, h, Color.rgb(36, 30, 72), Color.rgb(14, 18, 38), Shader.TileMode.CLAMP))
        fun blob(x: Float, y: Float, r: Float, color: Int) =
            add(RadialGradient(x * w, y * h, r * w, color, color and 0xFFFFFF, Shader.TileMode.CLAMP))
        blob(0.10f, 0.05f, 0.80f, Color.argb(150, 112, 72, 235))
        blob(1.00f, 0.32f, 0.75f, Color.argb(120, 40, 120, 240))
        blob(0.05f, 0.75f, 0.75f, Color.argb(95, 215, 70, 160))
        blob(0.95f, 1.00f, 0.70f, Color.argb(95, 30, 175, 190))
    }

    override fun draw(c: Canvas) = paints.forEach { c.drawRect(bounds, it) }
    override fun setAlpha(a: Int) {}
    override fun setColorFilter(f: ColorFilter?) {}
    @Deprecated("Deprecated in Java") override fun getOpacity() = PixelFormat.OPAQUE
}
