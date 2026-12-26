package app.fastass

import android.app.Application
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.ClipData
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.Uri
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.widget.Toast
import java.util.concurrent.Executors

class App : Application() {
    val node by lazy { Node(this) }
    val work = Executors.newSingleThreadExecutor()!!
    val main = Handler(Looper.getMainLooper())

    /** Экран, который сейчас открыт, и число непросмотренного */
    var screen: MainActivity? = null
    var unread = 0

    fun toast(s: String) = main.post { Toast.makeText(this, s, Toast.LENGTH_SHORT).show() }

    fun startNode() {
        if (node.peers().isNotEmpty()) startForegroundService(Intent(this, NodeService::class.java))
    }
}

val Context.app get() = applicationContext as App

/** Держит приём включённым. Уведомление тихое, без звука и без содержимого полученного. */
class NodeService : Service() {
    private val cm by lazy { getSystemService(ConnectivityManager::class.java) }
    private val announce = Runnable { app.work.execute { app.node.announce() } }
    private val onNetwork = object : ConnectivityManager.NetworkCallback() {
        override fun onLinkPropertiesChanged(n: Network, p: LinkProperties) {
            app.main.removeCallbacks(announce)
            app.main.postDelayed(announce, 2000)
        }
    }

    override fun onCreate() {
        super.onCreate()
        channel(this)
        startForeground(1, notification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        app.node.onReceived = {
            app.main.post {
                if (app.screen == null) app.unread++ else app.screen?.refresh()
                notify(this)
            }
        }
        app.work.execute { app.node.start() }
        cm.registerNetworkCallback(
            NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build(), onNetwork
        )
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val peer = intent?.getStringExtra("peer")?.let { id -> app.node.peers().find { it.id == id } }
        if (peer != null) {
            val text = intent.getStringExtra("text")
            val uris = intent.clipData?.let { c -> (0 until c.itemCount).mapNotNull { c.getItemAt(it).uri } } ?: emptyList()
            app.work.execute {
                try {
                    if (text != null) app.node.sendText(peer, text)
                    uris.forEach { app.node.sendUri(peer, it) }
                    app.toast(getString(R.string.sent_to, peer.name))
                } catch (e: SendException) { app.toast(e.message!!) }
                app.main.post { app.screen?.refresh() }
            }
        }
        return START_STICKY
    }

    private fun notification(): Notification = notification(this)

    override fun onDestroy() {
        cm.unregisterNetworkCallback(onNetwork)
        app.main.removeCallbacks(announce)
        app.node.stop()
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        /** Повторный вызов только обновляет название: оно меняется вместе с языком. */
        private fun channel(ctx: Context) = ctx.getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel("node", ctx.getString(R.string.channel), NotificationManager.IMPORTANCE_LOW).apply { setShowBadge(false) }
        )

        private fun notification(ctx: Context): Notification = Notification.Builder(ctx, "node")
            .setSmallIcon(R.drawable.ic_bolt)
            .setContentTitle(if (ctx.app.unread > 0) ctx.getString(R.string.new_items, ctx.app.unread) else ctx.getString(R.string.ready))
            .setContentIntent(PendingIntent.getActivity(ctx, 0, Intent(ctx, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE))
            .setOngoing(true)
            .setShowWhen(false)
            .setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE)
            .build()

        fun notify(ctx: Context) {
            channel(ctx)
            ctx.getSystemService(NotificationManager::class.java).notify(1, notification(ctx))
        }

        /** Отправка через службу: она живёт дольше экрана, который её начал, и доступ к файлам переходит к ней. */
        fun send(ctx: Context, peer: Peer, text: String?, uris: List<Uri>) {
            val i = Intent(ctx, NodeService::class.java).putExtra("peer", peer.id).putExtra("text", text)
            if (uris.isNotEmpty()) {
                i.clipData = ClipData.newRawUri(null, uris[0]).apply { uris.drop(1).forEach { addItem(ClipData.Item(it)) } }
                i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            ctx.startForegroundService(i)
        }
    }
}

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == Intent.ACTION_BOOT_COMPLETED || intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) context.app.startNode()
    }
}
