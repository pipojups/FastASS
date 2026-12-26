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
            Text = "Связать телефон";
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            ForeColor = Color.Black;
            ClientSize = new Size(S(340), S(400));

            Bitmap qr;
            using (var gen = new QRCodeGenerator())
            using (var data = gen.CreateQrCode(payload, QRCodeGenerator.ECCLevel.L))
            using (var code = new QRCode(data))
                qr = code.GetGraphic(8);
            Controls.Add(new PictureBox { Image = qr, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(S(10), S(10)), Size = new Size(S(320), S(320)) });
            Controls.Add(new Label
            {
                Text = "Открой FastASS на телефоне и нажми\n«Связать с ПК». Телефон и ПК должны быть в одной сети.",
                Location = new Point(S(10), S(335)), Size = new Size(S(320), S(60)), TextAlign = ContentAlignment.MiddleCenter
            });
            timer.Tick += (s, e) => Close();
            timer.Start();
            FormClosed += (s, e) => { timer.Dispose(); qr.Dispose(); };
        }
    }
}
