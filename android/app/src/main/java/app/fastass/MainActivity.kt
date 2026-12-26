package app.fastass

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.ImageDecoder
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.provider.MediaStore
import android.provider.Settings
import android.text.TextUtils
import android.text.format.DateFormat
import android.text.format.Formatter
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowInsets
import android.widget.Button
import android.widget.EditText
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import com.google.zxing.integration.android.IntentIntegrator
import java.io.IOException

class MainActivity : Activity() {
    private val panel = Color.rgb(42, 42, 48)
    private val muted = Color.rgb(160, 160, 170)
    private val accent = Color.rgb(91, 91, 235)
    private val attached = ArrayList<Uri>()
    private var busy = false

    private lateinit var device: Button
    private lateinit var input: EditText
    private lateinit var files: TextView
    private lateinit var status: TextView
    private lateinit var send: Button
    private lateinit var lists: LinearLayout

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun round(color: Int) = GradientDrawable().apply { setColor(color); cornerRadius = dp(12).toFloat() }

    private fun button(text: String, color: Int = panel, click: () -> Unit) = Button(this, null, android.R.attr.borderlessButtonStyle).apply {
        this.text = text
        isAllCaps = false
        setTextColor(Color.WHITE)
        background = round(color)
        setPadding(dp(14), 0, dp(14), 0)
        setOnClickListener { click() }
    }

    private fun label(text: CharSequence, color: Int = Color.WHITE, size: Float = 15f) = TextView(this).apply {
        this.text = text
        setTextColor(color)
        textSize = size
    }

    private fun row(vararg v: View) = LinearLayout(this).apply {
        v.forEachIndexed { i, x -> addView(x, LinearLayout.LayoutParams(0, dp(46), 1f).apply { if (i > 0) marginStart = dp(8) }) }
    }

    private fun LinearLayout.put(v: View, top: Int = 8) = addView(v, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(top) })

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        device = button("") { chooseDevice() }
        col.put(row(device), 0)

        input = EditText(this).apply {
            hint = "Напиши или вставь текст"
            setHintTextColor(muted)
            setTextColor(Color.WHITE)
            background = round(panel)
            setPadding(dp(14), dp(12), dp(14), dp(12))
            minLines = 3
            maxLines = 8
            gravity = Gravity.TOP
        }
        col.put(input)
        files = label("", muted).apply {
            visibility = View.GONE
            setPadding(dp(4), dp(8), 0, dp(4))
            setOnClickListener { if (!busy) { attached.clear(); showFiles() } }
        }
        col.put(files, 0)
        send = button("Отправить", accent) { sendAll() }
        col.put(row(button("Фото") { pickPhotos() }, button("Файл") { pickFiles() }, send))
        status = label("", muted, 14f)
        col.put(status)
        lists = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        col.put(lists, 0)

        window.setDecorFitsSystemWindows(false) // на Android 15+ так всегда
        val scroll = ScrollView(this).apply { addView(col); clipToPadding = false }
        scroll.setOnApplyWindowInsetsListener { v, ins ->
            val i = ins.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime())
            v.setPadding(i.left + dp(16), i.top + dp(16), i.right + dp(16), i.bottom + dp(16))
            WindowInsets.CONSUMED
        }
        setContentView(scroll)
        debugPair(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        debugPair(intent)
    }

    /** Только проверочные сборки: в эмуляторе нечем сканировать QR. */
    private fun debugPair(i: Intent) {
        if (BuildConfig.QR_EXTRA) i.getStringExtra("pair")?.let { pair(it) }
    }

    override fun onStart() {
        super.onStart()
        app.screen = this
        app.unread = 0
        app.startNode()
        if (app.node.peers().isNotEmpty()) NodeService.notify(this)
        refresh()
    }

    override fun onStop() {
        app.screen = null
        super.onStop()
    }

    // ---------- устройства ----------

    private fun current() = app.node.peers().let { p -> p.find { it.id == app.node.lastPeer } ?: p.firstOrNull() }

    private fun chooseDevice() {
        val peers = app.node.peers()
        if (peers.isEmpty()) return startPairing()
        AlertDialog.Builder(this).setTitle("Устройства")
            .setItems(peers.map { it.name }.toTypedArray()) { _, i -> app.node.lastPeer = peers[i].id; refresh() }
            .setPositiveButton("Связать новое") { _, _ -> startPairing() }
            .setNegativeButton("Отвязать " + current()?.name) { _, _ ->
                current()?.let { app.node.removePeer(it.id) }
                if (app.node.peers().isEmpty()) stopService(Intent(this, NodeService::class.java))
                refresh()
            }.show()
    }

    private fun startPairing() {
        val need = buildList {
            if (Build.VERSION.SDK_INT >= 37) add(LOCAL_NETWORK)
            add(Manifest.permission.POST_NOTIFICATIONS)
        }.filter { checkSelfPermission(it) != PackageManager.PERMISSION_GRANTED }
        if (need.isEmpty()) scan() else requestPermissions(need.toTypedArray(), 1)
    }

    override fun onRequestPermissionsResult(code: Int, names: Array<String>, results: IntArray) {
        super.onRequestPermissionsResult(code, names, results)
        if (Build.VERSION.SDK_INT >= 37 && checkSelfPermission(LOCAL_NETWORK) != PackageManager.PERMISSION_GRANTED)
            say("Без доступа к устройствам поблизости FastASS не увидит ПК. Разреши его в настройках приложения", true)
        else scan()
    }

    private fun scan() {
        IntentIntegrator(this).setDesiredBarcodeFormats(IntentIntegrator.QR_CODE)
            .setPrompt("Наведи на QR-код на экране ПК").setBeepEnabled(false).setOrientationLocked(false).initiateScan()
    }

    private fun pair(qr: String) {
        say("Связываю…")
        app.work.execute {
            val error = try { app.node.pair(qr); null } catch (e: SendException) { e.message }
            app.main.post {
                if (error != null) say(error, true) else {
                    app.startNode()
                    say("Связано")
                    keepAwake()
                }
                refresh()
            }
        }
    }

    /** Без этого Samsung и другие со временем усыпляют приём. */
    @SuppressLint("BatteryLife")
    private fun keepAwake() {
        if (!getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(packageName))
            startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
    }

    // ---------- отправка ----------

    private fun pickPhotos() = startActivityForResult(
        Intent(MediaStore.ACTION_PICK_IMAGES).putExtra(MediaStore.EXTRA_PICK_IMAGES_MAX, minOf(20, MediaStore.getPickImagesMaxLimit())), PICK
    )

    private fun pickFiles() = startActivityForResult(
        Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true), PICK
    )

    override fun onActivityResult(code: Int, result: Int, data: Intent?) {
        super.onActivityResult(code, result, data)
        if (code == PICK) {
            if (result != RESULT_OK || data == null || busy) return
            val clip = data.clipData
            if (clip != null) for (i in 0 until clip.itemCount) clip.getItemAt(i).uri?.let(attached::add)
            else data.data?.let(attached::add)
            showFiles()
        } else IntentIntegrator.parseActivityResult(code, result, data)?.contents?.let { pair(it) }
    }

    private fun showFiles() {
        files.visibility = if (attached.isEmpty()) View.GONE else View.VISIBLE
        files.text = "✕  Прикреплено: ${attached.size}"
    }

    private fun say(s: String, error: Boolean = false) {
        status.setTextColor(if (error) Color.rgb(255, 130, 120) else muted)
        status.text = s
    }

    private fun sendAll() {
        if (busy) return
        val peer = current() ?: return startPairing()
        val text = input.text.toString()
        if (text.isBlank() && attached.isEmpty()) return say("Нечего отправлять")
        busy = true
        send.isEnabled = false
        say("Отправляю…")
        val queue = attached.toList()
        app.work.execute {
            var textSent = false
            var sent = 0
            val error = try {
                if (text.isNotBlank()) { app.node.sendText(peer, text); textSent = true }
                queue.forEachIndexed { i, uri ->
                    app.node.sendUri(peer, uri) { pct -> app.main.post { if (busy) say("${i + 1} из ${queue.size}: $pct%") } }
                    sent++
                }
                null
            } catch (e: SendException) { e.message }
            app.main.post {
                busy = false
                send.isEnabled = true
                if (textSent) input.text.clear()
                repeat(sent) { attached.removeAt(0) } // неотправленное остаётся, можно повторить
                showFiles()
                if (error == null) say("Отправлено на ${peer.name}") else say(error, true)
                refresh()
            }
        }
    }

    // ---------- пришло и история ----------

    fun refresh() {
        val peer = current()
        device.text = if (peer == null) "Связать с ПК" else "→  ${peer.name}"
        device.background = round(if (peer == null) accent else panel)
        if (peer == null && status.text.isEmpty()) say("На ПК открой FastASS, нажми «+» и отсканируй код")

        lists.removeAllViews()
        val items = app.node.inbox.newest()
        lists.put(label(if (items.isEmpty()) "Пока ничего не пришло" else "Пришло").apply { typeface = Typeface.DEFAULT_BOLD }, 20)
        items.forEach { lists.put(card(it)) }
        val history = app.node.history()
        if (history.isNotEmpty()) lists.put(label("История").apply { typeface = Typeface.DEFAULT_BOLD }, 20)
        history.forEach {
            lists.put(label("${DateFormat.getTimeFormat(this).format(it.time)}  ${if (it.outgoing) "→" else "←"}  ${it.name}", muted, 14f).apply {
                isSingleLine = true
                ellipsize = TextUtils.TruncateAt.END
            }, 4)
        }
    }

    private fun card(it: Item): View = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        background = round(panel)
        setPadding(dp(12), dp(12), dp(12), dp(12))
        if (it.kind == "photo") thumb(it)?.let { b ->
            addView(ImageView(context).apply { setImageBitmap(b); scaleType = ImageView.ScaleType.CENTER_CROP; clipToOutline = true; background = round(panel) },
                LinearLayout.LayoutParams(MATCH_PARENT, dp(160)).apply { bottomMargin = dp(8) })
        }
        val title = if (it.kind == "text") it.text().take(2000) else it.name + "\n" + Formatter.formatShortFileSize(context, it.size)
        addView(LinearLayout(context).apply {
            addView(label(title).apply { maxLines = 6; ellipsize = TextUtils.TruncateAt.END }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            addView(ImageButton(context, null, android.R.attr.borderlessButtonStyle).apply {
                setImageResource(R.drawable.ic_delete)
                contentDescription = "Удалить"
                setOnClickListener { _ -> app.node.inbox.remove(it); say("Удалено"); refresh() }
            }, LinearLayout.LayoutParams(dp(44), dp(44)))
        })
        val save = button("Сохранить", accent) { save(it) }
        val copy = button("Копировать", Color.rgb(28, 28, 32)) { copy(it) }
        put(if (it.kind == "text") row(save, copy) else row(save))
    }

    private fun thumb(it: Item): Bitmap? = try {
        ImageDecoder.decodeBitmap(ImageDecoder.createSource(it.data)) { d, info, _ ->
            d.setTargetSampleSize(maxOf(1, minOf(info.size.width, info.size.height) / 400))
        }
    } catch (_: IOException) { null }

    private fun save(it: Item) {
        app.work.execute {
            val r = try { "Сохранено в " + app.node.inbox.save(app, it) to false }
            catch (e: IOException) { "Не удалось сохранить: ${e.message}" to true }
            catch (e: IllegalArgumentException) { "Не удалось сохранить: ${e.message}" to true }
            app.main.post { say(r.first, r.second); refresh() }
        }
    }

    private fun copy(it: Item) {
        val t = it.text()
        if (t.length > 200_000) return say("Слишком длинный текст, сохрани его файлом", true)
        getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("FastASS", t))
        say("Скопировано")
    }

    companion object {
        private const val PICK = 7
        private const val LOCAL_NETWORK = "android.permission.ACCESS_LOCAL_NETWORK"
    }
}
