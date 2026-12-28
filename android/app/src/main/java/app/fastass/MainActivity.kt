package app.fastass

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.app.LocaleManager
import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.ImageDecoder
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.InsetDrawable
import android.graphics.drawable.RippleDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.LocaleList
import android.os.PowerManager
import android.provider.DocumentsContract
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
import android.view.WindowInsetsController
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
    private lateinit var look: Look
    private val muted get() = look.muted
    private val attached = ArrayList<Uri>()
    private var busy = false

    private lateinit var device: Button
    private lateinit var input: EditText
    private lateinit var files: TextView
    private lateinit var status: TextView
    private lateinit var send: Button
    private lateinit var lists: LinearLayout

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun glass(radius: Int = 22) = look.panel(dp(radius).toFloat(), dp(1).toFloat())

    /** Кнопка-капля, по нажатию светлеет. */
    private fun drop(primary: Boolean) = RippleDrawable(
        ColorStateList.valueOf(if (look.light && !primary) 0x30000000 else 0x40FFFFFF),
        if (primary) look.primary(dp(24).toFloat(), dp(1).toFloat()) else look.button(dp(24).toFloat(), dp(1).toFloat()), null
    )

    private fun button(text: String, primary: Boolean = false, click: () -> Unit) = Button(this, null, android.R.attr.borderlessButtonStyle).apply {
        this.text = text
        isAllCaps = false
        setTextColor(if (primary) Color.WHITE else look.text)
        background = drop(primary)
        stateListAnimator = null
        isSingleLine = true
        ellipsize = TextUtils.TruncateAt.END
        setPadding(dp(12), 0, dp(12), 0)
        setOnClickListener { click() }
    }

    private fun icon(image: Int, name: Int, click: () -> Unit) = ImageButton(this).apply {
        setImageResource(image)
        setColorFilter(look.text)
        background = drop(false)
        stateListAnimator = null
        contentDescription = getString(name)
        setOnClickListener { click() }
    }

    private fun label(text: CharSequence, color: Int = look.text, size: Float = 15f) = TextView(this).apply {
        this.text = text
        setTextColor(color)
        textSize = size
    }

    private fun row(vararg v: View) = LinearLayout(this).apply {
        v.forEachIndexed { i, x -> addView(x, LinearLayout.LayoutParams(0, dp(46), 1f).apply { if (i > 0) marginStart = dp(8) }) }
    }

    private fun LinearLayout.put(v: View, top: Int = 8) = addView(v, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(top) })

    override fun onCreate(state: Bundle?) {
        look = Look(this)
        if (look.theme == "clear") setTheme(R.style.Clear) // за окном видны обои телефона
        super.onCreate(state)
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        device = button("") { chooseDevice() }
        col.put(LinearLayout(this).apply {
            addView(device, LinearLayout.LayoutParams(0, dp(48), 1f))
            addView(icon(R.drawable.ic_folder, R.string.open_folder) { openFolder() }, LinearLayout.LayoutParams(dp(48), dp(48)).apply { marginStart = dp(8) })
            addView(icon(R.drawable.ic_settings, R.string.settings) { openSettings() }, LinearLayout.LayoutParams(dp(48), dp(48)).apply { marginStart = dp(8) })
        }, 0)

        input = EditText(this).apply {
            id = android.R.id.input // по нему Android сам сохраняет текст при смене языка
            hint = getString(R.string.hint)
            setHintTextColor(muted)
            setTextColor(look.text)
            background = glass()
            setPadding(dp(16), dp(14), dp(16), dp(14))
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
        send = button(getString(R.string.send), true) { sendAll() }
        col.put(row(button(getString(R.string.photo)) { pickPhotos() }, button(getString(R.string.file)) { pickFiles() }, send))
        status = label("", muted, 14f)
        col.put(status)
        lists = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        col.put(lists, 0)

        window.setDecorFitsSystemWindows(false) // на Android 15+ так всегда
        val scroll = ScrollView(this).apply { addView(col); clipToPadding = false; background = look.backdrop() }
        scroll.setOnApplyWindowInsetsListener { v, ins ->
            val i = ins.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime())
            v.setPadding(i.left + dp(16), i.top + dp(16), i.right + dp(16), i.bottom + dp(16))
            WindowInsets.CONSUMED
        }
        setContentView(scroll)
        val bars = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS or WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
        window.insetsController?.setSystemBarsAppearance(if (look.light) bars else 0, bars)
        state?.getParcelableArrayList("attached", Uri::class.java)?.let { attached.addAll(it); showFiles() }
        if (state == null) debugPair(intent)
        if (reopen) { reopen = false; openSettings() } // тема или язык сменились из настроек: вернуться туда же
    }

    override fun onSaveInstanceState(out: Bundle) {
        super.onSaveInstanceState(out)
        out.putParcelableArrayList("attached", attached)
    }

    // ---------- настройки ----------

    private fun dialog() = AlertDialog.Builder(this, if (look.light) R.style.DialogLight else R.style.Dialog)

    private fun AlertDialog.Builder.open(): AlertDialog = show().apply {
        window?.setBackgroundDrawable(InsetDrawable(GradientDrawable().apply {
            setColor(look.sheet)
            cornerRadius = dp(28).toFloat()
            setStroke(dp(1), if (look.light) 0x20000000 else 0x40FFFFFF)
        }, dp(16)))
    }

    private fun setLook(theme: String, accent: Int) {
        Look.save(this, theme, accent)
        reopen = true
        recreate()
    }

    private fun openSettings() {
        val ru = resources.configuration.locales[0].language == "ru"
        lateinit var dialog: AlertDialog
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(24), dp(12), dp(24), dp(20)) }
        fun head(id: Int, top: Int = 20) = col.put(label(getString(id), muted, 14f), top)

        head(R.string.save_to, 0)
        col.put(LinearLayout(this).apply {
            gravity = Gravity.CENTER_VERTICAL
            addView(label(SaveFolder.name(context)).apply { maxLines = 2; ellipsize = TextUtils.TruncateAt.START }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            addView(button(getString(R.string.change)) { dialog.dismiss(); pickFolder() }, LinearLayout.LayoutParams(WRAP_CONTENT, dp(42)).apply { marginStart = dp(8) })
        })

        head(R.string.theme)
        val names = listOf("Liquid Glass", getString(R.string.theme_black), getString(R.string.theme_white), getString(R.string.theme_clear), getString(R.string.theme_photo))
        val themes = names.mapIndexed { i, name ->
            val id = Look.THEMES[i]
            button(name, id == look.theme) {
                dialog.dismiss()
                if (id == "photo") startActivityForResult(Intent(MediaStore.ACTION_PICK_IMAGES).setType("image/*"), PHOTO) else setLook(id, look.accentIndex)
            }
        }
        themes.chunked(2).forEach { col.put(row(*it.toTypedArray())) }

        head(R.string.accent)
        val colors = intArrayOf(R.string.violet, R.string.blue, R.string.green, R.string.pink, R.string.orange)
        col.put(LinearLayout(this).apply {
            Look.ACCENTS.forEachIndexed { i, c ->
                val dot = button(if (i == look.accentIndex) "✓" else "", true) { dialog.dismiss(); setLook(look.theme, i) }
                dot.background = look.primary(dp(20).toFloat(), dp(1).toFloat(), c)
                dot.contentDescription = getString(colors[i])
                dot.minWidth = 0
                dot.minimumWidth = 0
                dot.setPadding(0, 0, 0, 0)
                addView(dot, LinearLayout.LayoutParams(dp(40), dp(40)).apply { if (i > 0) marginStart = dp(10) })
            }
        })

        head(R.string.language)
        // Android запоминает язык сам и пересоздаёт экран. Тот же выбор есть в настройках телефона.
        fun use(tag: String) {
            dialog.dismiss()
            reopen = true
            if (!busy) getSystemService(LocaleManager::class.java).applicationLocales = LocaleList.forLanguageTags(tag)
        }
        col.put(row(button("Русский", ru) { use("ru") }, button("English", !ru) { use("en") }))

        val peers = app.node.peers()
        if (peers.isNotEmpty()) head(R.string.devices)
        peers.forEach { p ->
            col.put(LinearLayout(this).apply {
                gravity = Gravity.CENTER_VERTICAL
                addView(label(p.name).apply { isSingleLine = true; ellipsize = TextUtils.TruncateAt.END }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(button(getString(R.string.unlink)) { dialog.dismiss(); unpair(p) }, LinearLayout.LayoutParams(WRAP_CONTENT, dp(42)))
            })
        }
        val awake = getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(packageName)
        if (awake) col.put(label(getString(R.string.background_on), muted, 14f), 20)
        else col.put(row(button(getString(R.string.background_off), true) { dialog.dismiss(); keepAwake() }), 20)
        col.put(row(button(getString(R.string.permissions)) {
            startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName")))
        }))
        col.put(label("FastASS ${BuildConfig.VERSION_NAME}", muted, 13f), 16)
        dialog = dialog().setTitle(R.string.settings).setView(ScrollView(this).apply { addView(col) }).open()
    }

    // ---------- папка сохранения ----------

    private fun pickFolder() = try {
        startActivityForResult(Intent(Intent.ACTION_OPEN_DOCUMENT_TREE).putExtra(DocumentsContract.EXTRA_INITIAL_URI, SaveFolder.document(this)), FOLDER)
    } catch (_: ActivityNotFoundException) { say(getString(R.string.no_files_app), true) }

    private fun openFolder() {
        SaveFolder.prepare(this)
        try {
            startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(SaveFolder.document(this), DocumentsContract.Document.MIME_TYPE_DIR))
        } catch (_: ActivityNotFoundException) { say(getString(R.string.no_files_app), true) }
    }

    private fun unpair(p: Peer) {
        dialog().setMessage(getString(R.string.unlink_ask, p.name)).setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.unlink) { _, _ ->
                app.node.removePeer(p.id)
                if (app.node.peers().isEmpty()) stopService(Intent(this, NodeService::class.java))
                refresh()
            }.open()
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
        dialog().setTitle(R.string.devices)
            .setItems(peers.map { it.name }.toTypedArray()) { _, i -> app.node.lastPeer = peers[i].id; refresh() }
            .setPositiveButton(R.string.link_new) { _, _ -> startPairing() }.open()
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
            say(getString(R.string.no_local_network), true)
        else scan()
    }

    private fun scan() {
        IntentIntegrator(this).setDesiredBarcodeFormats(IntentIntegrator.QR_CODE)
            .setPrompt(getString(R.string.scan)).setBeepEnabled(false).setOrientationLocked(false).initiateScan()
    }

    private fun pair(qr: String) {
        say(getString(R.string.linking))
        app.work.execute {
            val error = try { app.node.pair(qr); null } catch (e: SendException) { e.message }
            app.main.post {
                if (error != null) say(error, true) else {
                    app.startNode()
                    say(getString(R.string.linked))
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
        if (code == FOLDER) {
            val uri = data?.data ?: return
            try { SaveFolder.choose(this, uri); say(getString(R.string.folder_set, SaveFolder.name(this))) }
            catch (_: SecurityException) { say(getString(R.string.folder_lost), true) }
        } else if (code == PHOTO) {
            val uri = data?.data ?: return
            app.work.execute {
                val ok = try { Look.savePhoto(this, uri); true } catch (_: IOException) { false } catch (_: SecurityException) { false }
                app.main.post { if (ok) setLook("photo", look.accentIndex) else say(getString(R.string.bad_photo), true) }
            }
        } else if (code == PICK) {
            if (result != RESULT_OK || data == null || busy) return
            val clip = data.clipData
            if (clip != null) for (i in 0 until clip.itemCount) clip.getItemAt(i).uri?.let(attached::add)
            else data.data?.let(attached::add)
            showFiles()
        } else IntentIntegrator.parseActivityResult(code, result, data)?.contents?.let { pair(it) }
    }

    private fun showFiles() {
        files.visibility = if (attached.isEmpty()) View.GONE else View.VISIBLE
        files.text = getString(R.string.attached, attached.size)
    }

    private fun say(s: String, error: Boolean = false) {
        status.setTextColor(if (error) look.error else muted)
        status.text = s
    }

    private fun sendAll() {
        if (busy) return
        val peer = current() ?: return startPairing()
        val text = input.text.toString()
        if (text.isBlank() && attached.isEmpty()) return say(getString(R.string.nothing))
        busy = true
        send.isEnabled = false
        say(getString(R.string.sending))
        val queue = attached.toList()
        app.work.execute {
            var textSent = false
            var sent = 0
            val error = try {
                if (text.isNotBlank()) { app.node.sendText(peer, text); textSent = true }
                queue.forEachIndexed { i, uri ->
                    app.node.sendUri(peer, uri) { pct -> app.main.post { if (busy) say(getString(R.string.progress, i + 1, queue.size, pct)) } }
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
                if (error == null) say(getString(R.string.sent_to, peer.name)) else say(error, true)
                refresh()
            }
        }
    }

    // ---------- пришло и история ----------

    fun refresh() {
        val peer = current()
        device.text = if (peer == null) getString(R.string.link_pc) else "${peer.name}  ▾"
        device.background = drop(peer == null)
        if (peer == null && status.text.isEmpty()) say(getString(R.string.start_hint))

        lists.removeAllViews()
        val items = app.node.inbox.newest()
        lists.put(label(if (items.isEmpty()) getString(R.string.empty) else getString(R.string.received)).apply { typeface = Typeface.DEFAULT_BOLD }, 20)
        items.forEach { lists.put(card(it)) }
        val history = app.node.history()
        if (history.isNotEmpty()) lists.put(label(getString(R.string.history)).apply { typeface = Typeface.DEFAULT_BOLD }, 20)
        history.forEach {
            lists.put(label("${DateFormat.getTimeFormat(this).format(it.time)}  ${if (it.outgoing) "→" else "←"}  ${it.name}", muted, 14f).apply {
                isSingleLine = true
                ellipsize = TextUtils.TruncateAt.END
            }, 4)
        }
    }

    private fun card(it: Item): View = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        background = glass()
        setPadding(dp(14), dp(14), dp(14), dp(14))
        if (it.kind == "photo") thumb(it)?.let { b ->
            addView(ImageView(context).apply { setImageBitmap(b); scaleType = ImageView.ScaleType.CENTER_CROP; clipToOutline = true; background = glass(14) },
                LinearLayout.LayoutParams(MATCH_PARENT, dp(160)).apply { bottomMargin = dp(8) })
        }
        val title = if (it.kind == "text") it.text().take(2000) else it.name + "\n" + Formatter.formatShortFileSize(context, it.size)
        addView(LinearLayout(context).apply {
            addView(label(title).apply { maxLines = 6; ellipsize = TextUtils.TruncateAt.END }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            addView(ImageButton(context, null, android.R.attr.borderlessButtonStyle).apply {
                setImageResource(R.drawable.ic_delete)
                setColorFilter(muted)
                contentDescription = getString(R.string.delete)
                setOnClickListener { _ -> app.node.inbox.remove(it); say(getString(R.string.deleted)); refresh() }
            }, LinearLayout.LayoutParams(dp(44), dp(44)))
        })
        val save = button(getString(R.string.save), true) { save(it) }
        val copy = button(getString(R.string.copy)) { copy(it) }
        put(if (it.kind == "text") row(save, copy) else row(save))
    }

    private fun thumb(it: Item): Bitmap? = try {
        ImageDecoder.decodeBitmap(ImageDecoder.createSource(it.data)) { d, info, _ ->
            d.setTargetSampleSize(maxOf(1, minOf(info.size.width, info.size.height) / 400))
        }
    } catch (_: IOException) { null }

    private fun save(it: Item) {
        app.work.execute {
            val r = try { getString(R.string.saved_to, app.node.inbox.save(this, it)) to false }
            catch (e: IOException) { getString(R.string.save_failed, e.message) to true }
            catch (e: IllegalArgumentException) { getString(R.string.save_failed, e.message) to true }
            app.main.post { say(r.first, r.second); refresh() }
        }
    }

    private fun copy(it: Item) {
        val t = it.text()
        if (t.length > 200_000) return say(getString(R.string.too_long_copy), true)
        getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("FastASS", t))
        say(getString(R.string.copied))
    }

    companion object {
        private const val PICK = 7
        private const val PHOTO = 8
        private const val FOLDER = 9
        private var reopen = false
        private const val LOCAL_NETWORK = "android.permission.ACCESS_LOCAL_NETWORK"
    }
}
