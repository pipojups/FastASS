using System;
using System.Drawing;
using System.Windows.Forms;
using QRCoder;

namespace FastASS
{
    /// <summary>QR-код для связи с телефоном. Закрывается сам через 2 минуты, когда код истекает.</summary>
    sealed class PairForm : Form
    {
        readonly Timer timer = new Timer { Interval = 120000 };

        public PairForm(string payload, float scale)
        {
            int S(int px) => (int)(px * scale);
            Text = L.T("Связать телефон", "Link a phone");
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            ForeColor = Ui.Text;
            Opacity = Ui.Opacity;
            ClientSize = new Size(S(340), S(410));
            BackgroundImage = Ui.Backdrop(ClientSize);
            DoubleBuffered = true;
            HandleCreated += (s, e) => Ui.Soften(Handle);

            Bitmap qr;
            using (var gen = new QRCodeGenerator())
            using (var data = gen.CreateQrCode(payload, QRCodeGenerator.ECCLevel.L))
            using (var code = new QRCode(data))
                qr = code.GetGraphic(8);
            // Под кодом сплошной белый: иначе камера читает его хуже.
            var card = new GlassPanel { Solid = Color.White, Radius = S(22), Location = new Point(S(14), S(14)), Size = new Size(S(312), S(312)), Padding = new Padding(S(8)) };
            card.Controls.Add(new PictureBox { Image = qr, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill, BackColor = Color.White });
            Controls.Add(card);
            Controls.Add(new Label
            {
                Text = L.T("Открой FastASS на телефоне и нажми\n«Связать с ПК». Телефон и ПК должны быть в одной сети.",
                    "Open FastASS on your phone and tap\n“Link to PC”. Both must be on the same network."),
                BackColor = Color.Transparent,
                Location = new Point(S(10), S(335)), Size = new Size(S(320), S(60)), TextAlign = ContentAlignment.MiddleCenter
            });
            timer.Tick += (s, e) => Close();
            timer.Start();
            FormClosed += (s, e) => { timer.Dispose(); qr.Dispose(); BackgroundImage.Dispose(); };
        }
    }
}
