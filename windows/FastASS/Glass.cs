using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FastASS
{
    /// <summary>Темы и рисование «стекла»: фон, полупрозрачные скруглённые формы, блик по верхнему краю.</summary>
    static class Ui
    {
        public static readonly string[] Themes = { "glass", "black", "white", "clear", "photo" };
        public static readonly Color[] Accents =
        {
            Color.FromArgb(91, 91, 235), Color.FromArgb(20, 120, 240), Color.FromArgb(20, 150, 90), Color.FromArgb(220, 60, 135), Color.FromArgb(225, 100, 25)
        };

        public static string Theme { get; private set; }
        public static Color Accent { get; private set; }
        static Image photo;

        public static bool Light => Theme == "white";
        /// <summary>Прозрачная тема просвечивает целиком: это работает и в Windows 10.</summary>
        public static double Opacity => Theme == "clear" ? 0.86 : 1;
        public static Color Text => Light ? Color.FromArgb(24, 24, 30) : Color.FromArgb(245, 245, 250);
        public static Color Muted => Light ? Color.FromArgb(100, 100, 112) : Color.FromArgb(178, 178, 200);
        public static Color Error => Light ? Color.FromArgb(190, 35, 30) : Color.FromArgb(255, 150, 140);
        public static Color Back => Light ? Color.FromArgb(240, 240, 246) : Theme == "glass" ? Color.FromArgb(22, 20, 40) : Color.Black;
        public static Color Well => Light ? Color.White : Theme == "glass" ? Color.FromArgb(33, 31, 56) : Color.FromArgb(24, 24, 28);
        public static Color Hover => Light ? Color.FromArgb(224, 224, 236) : Theme == "glass" ? Color.FromArgb(70, 66, 120) : Color.FromArgb(60, 60, 68);
        public static Color Line => Light ? Color.FromArgb(205, 205, 215) : Theme == "glass" ? Color.FromArgb(80, 78, 120) : Color.FromArgb(70, 70, 78);
        public static Color Rim => Light ? Color.Black : Color.White;

        static Color A(int alpha, Color c) => Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c);
        public static Color PanelTop => Light ? A(235, Color.White) : Theme == "photo" ? A(120, Color.Black) : A(40, Color.White);
        public static Color PanelBottom => Light ? A(215, Color.White) : Theme == "photo" ? A(150, Color.Black) : A(16, Color.White);
        public static Color ButtonTop(int more) => Light ? A(14 + more, Color.Black) : A(52 + more, Color.White);
        public static Color ButtonBottom(int more) => Light ? A(24 + more, Color.Black) : A(24 + more / 2, Color.White);
        public static int Edge(int dark) => Light ? dark / 3 : dark;

        public static void Use(string theme, int accent, string photoPath)
        {
            Accent = Accents[accent >= 0 && accent < Accents.Length ? accent : 0];
            photo?.Dispose();
            photo = null;
            if (theme == "photo") photo = LoadPhoto(photoPath, 1600);
            Theme = Array.IndexOf(Themes, theme) < 0 || theme == "photo" && photo == null ? "glass" : theme;
        }

        /// <summary>Читает фото через память, чтобы не держать файл открытым, и уменьшает. null, если это не картинка.</summary>
        public static Image LoadPhoto(string path, int max)
        {
            try
            {
                using (var ms = new System.IO.MemoryStream(System.IO.File.ReadAllBytes(path)))
                using (var img = Image.FromStream(ms))
                {
                    // Телефоны пишут поворот в EXIF, а не поворачивают сами пиксели.
                    if (Array.IndexOf(img.PropertyIdList, 274) >= 0)
                        switch (img.GetPropertyItem(274).Value[0])
                        {
                            case 3: img.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                            case 6: img.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                            case 8: img.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
                        }
                    float k = Math.Min(1f, (float)max / Math.Max(img.Width, img.Height));
                    return new Bitmap(img, Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k)));
                }
            }
            catch (Exception e) when (e is ArgumentException || e is System.IO.IOException || e is UnauthorizedAccessException || e is OutOfMemoryException || e is ExternalException) { return null; }
        }

        public static GlassButton Button(string text, bool primary = false, bool plain = false) =>
            new GlassButton { Text = text, Primary = primary, Plain = plain };

        public static string Size(long n) =>
            n < 1024 ? n + L.T(" Б", " B") : n < 1024 * 1024 ? (n / 1024.0).ToString("0") + L.T(" КБ", " KB") :
            n < 1024L * 1024 * 1024 ? (n / 1048576.0).ToString("0.0") + L.T(" МБ", " MB") : (n / 1073741824.0).ToString("0.0") + L.T(" ГБ", " GB");

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Glass(Graphics g, Size size, float radius, Color top, Color bottom, int edge)
        {
            if (size.Width < 4 || size.Height < 4) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, size.Width - 2, size.Height - 2);
            var whole = new RectangleF(-1, -1, size.Width + 2, size.Height + 2);
            using (var path = Round(r, radius))
            using (var fill = new LinearGradientBrush(whole, top, bottom, 90f))
            using (var rim = new LinearGradientBrush(whole, Color.FromArgb(Edge(edge), Rim), Color.FromArgb(Edge(edge) / (Light ? 1 : 5), Rim), 75f))
            using (var pen = new Pen(rim, 1.2f))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
        }

        /// <summary>Фон окна. У стекла: тёмный, с мягкими цветными пятнами, которые просвечивают сквозь панели.</summary>
        public static Bitmap Backdrop(Size s)
        {
            var b = new Bitmap(Math.Max(1, s.Width), Math.Max(1, s.Height));
            using (var g = Graphics.FromImage(b))
            {
                if (Theme == "photo")
                {
                    float k = Math.Max((float)b.Width / photo.Width, (float)b.Height / photo.Height);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(photo, (b.Width - photo.Width * k) / 2, (b.Height - photo.Height * k) / 2, photo.Width * k, photo.Height * k);
                    using (var shade = new SolidBrush(Color.FromArgb(95, Color.Black))) g.FillRectangle(shade, 0, 0, b.Width, b.Height); // чтобы текст читался
                    return b;
                }
                if (Theme != "glass") { g.Clear(Back); return b; }
                using (var fill = new LinearGradientBrush(new Rectangle(-1, -1, b.Width + 2, b.Height + 2), Color.FromArgb(36, 30, 72), Color.FromArgb(14, 18, 38), 65f))
                    g.FillRectangle(fill, 0, 0, b.Width, b.Height);
                void Blob(float x, float y, float size, Color c)
                {
                    float d = size * b.Width;
                    using (var p = new GraphicsPath())
                    {
                        p.AddEllipse(x * b.Width - d / 2, y * b.Height - d / 2, d, d);
                        using (var br = new PathGradientBrush(p) { CenterColor = c, SurroundColors = new[] { Color.FromArgb(0, c) } }) g.FillPath(br, p);
                    }
                }
                Blob(0.10f, 0.05f, 1.3f, Color.FromArgb(150, 112, 72, 235));
                Blob(1.00f, 0.32f, 1.2f, Color.FromArgb(120, 40, 120, 240));
                Blob(0.05f, 0.75f, 1.2f, Color.FromArgb(95, 215, 70, 160));
                Blob(0.95f, 1.00f, 1.1f, Color.FromArgb(95, 30, 175, 190));
            }
            return b;
        }

        /// <summary>Скруглённые углы и тёмный заголовок. Windows 10 просто не знает этих атрибутов.</summary>
        public static void Soften(IntPtr window)
        {
            int round = 2, dark = Light ? 0 : 1;
            DwmSetWindowAttribute(window, 33, ref round, 4);
            DwmSetWindowAttribute(window, 20, ref dark, 4);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

        public static ContextMenuStrip Menu()
        {
            var m = new ContextMenuStrip { Renderer = new MenuRenderer(), ForeColor = Text, Font = new Font("Segoe UI", 9.5f) };
            m.HandleCreated += (s, e) => Soften(m.Handle);
            return m;
        }

        sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            public MenuRenderer() : base(new MenuColors()) { RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = Text; base.OnRenderItemText(e); }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) =>
                TextRenderer.DrawText(e.Graphics, "✓", e.Item.Font, e.ImageRectangle, Text);
        }

        sealed class MenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Well;
            public override Color ImageMarginGradientBegin => Well;
            public override Color ImageMarginGradientMiddle => Well;
            public override Color ImageMarginGradientEnd => Well;
            public override Color MenuBorder => Line;
            public override Color MenuItemBorder => Hover;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemSelectedGradientBegin => Hover;
            public override Color MenuItemSelectedGradientEnd => Hover;
            public override Color SeparatorDark => Line;
            public override Color SeparatorLight => Well;
        }
    }

    /// <summary>Кнопка-капля. Наследует обычную кнопку, поэтому клавиатура и экранный диктор работают.</summary>
    sealed class GlassButton : Button
    {
        public bool Primary, Plain, Dim;
        /// <summary>Кружок выбора цвета вместо надписи.</summary>
        public Color? Swatch;
        bool over, down;

        public GlassButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        public override Size GetPreferredSize(Size proposed)
        {
            float k = DeviceDpi / 96f;
            var t = TextRenderer.MeasureText(Text, Font);
            return new Size(t.Width + (int)(20 * k), t.Height + (int)(13 * k));
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            OnPaintBackground(e); // то, что за кнопкой
            int more = !Enabled ? -20 : down ? -14 : over ? 26 : 0;
            bool focus = Focused && ShowFocusCues;
            if (Primary || Swatch != null)
            {
                var c = Swatch ?? Ui.Accent;
                var up = Color.FromArgb(c.R + (255 - c.R) / 5, c.G + (255 - c.G) / 5, c.B + (255 - c.B) / 5);
                Ui.Glass(e.Graphics, Size, Height / 2f, Color.FromArgb(225 + more, up), Color.FromArgb(225 + more, c), focus ? 255 : 190);
            }
            else if (!Plain || over || focus) Ui.Glass(e.Graphics, Size, Height / 2f, Ui.ButtonTop(more), Ui.ButtonBottom(more), focus ? 255 : 130);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, !Enabled || Dim ? Ui.Muted : Primary || Swatch != null ? Color.White : Ui.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>Стеклянная панель. Solid нужен под текстовым полем: оно не умеет быть прозрачным.</summary>
    sealed class GlassPanel : Panel
    {
        public Color? Solid;
        public float Radius = 16;

        public GlassPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            Ui.Glass(e.Graphics, Size, Radius, Solid ?? Ui.PanelTop, Solid ?? Ui.PanelBottom, 110);
        }
    }

    sealed class GlassFlow : FlowLayoutPanel
    {
        public GlassFlow()
        {
            DoubleBuffered = true;
            BackColor = Color.Transparent;
        }

        // Фон неподвижен, а Windows при прокрутке сдвигает готовую картинку вместе с ним, поэтому рисуем заново.
        protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(true); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(true); }
    }

    /// <summary>Прячет системную полосу прокрутки за правый край и рисует вместо неё тонкую.</summary>
    sealed class GlassScroll : Panel
    {
        readonly GlassFlow list;
        readonly Bar bar;

        public GlassScroll(GlassFlow list)
        {
            this.list = list;
            BackColor = Color.Transparent;
            bar = new Bar(list);
            Controls.Add(bar);
            Controls.Add(list);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int w = 8 * DeviceDpi / 96;
            list.SetBounds(0, 0, Width - w + SystemInformation.VerticalScrollBarWidth, Height);
            bar.SetBounds(Width - w, 0, w, Height);
            base.OnLayout(e);
        }

        sealed class Bar : Control
        {
            readonly GlassFlow list;
            int grab = -1;

            public Bar(GlassFlow list)
            {
                this.list = list;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
                list.Invalidated += (s, e) => Invalidate();
                list.Layout += (s, e) => Invalidate();
            }

            int Total => list.DisplayRectangle.Height;
            int Thumb => Math.Max(Width * 4, (int)((long)Height * Height / Math.Max(1, Total)));
            int Top0 => (int)((long)(Height - Thumb) * -list.AutoScrollPosition.Y / Math.Max(1, Total - Height));

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Total <= Height) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float w = Width / 2f;
                using (var p = Ui.Round(new RectangleF(Width - w - 1, Top0, w, Thumb - 1), w / 2))
                using (var b = new SolidBrush(Color.FromArgb(grab >= 0 ? 170 : 100, Ui.Rim))) e.Graphics.FillPath(b, p);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (Total <= Height) return;
                grab = e.Y >= Top0 && e.Y < Top0 + Thumb ? e.Y - Top0 : Thumb / 2;
                Drag(e.Y);
            }
            protected override void OnMouseMove(MouseEventArgs e) { if (grab >= 0) Drag(e.Y); }
            protected override void OnMouseUp(MouseEventArgs e) { grab = -1; Invalidate(); }

            void Drag(int y)
            {
                list.AutoScrollPosition = new Point(0, (int)((long)(y - grab) * (Total - Height) / Math.Max(1, Height - Thumb)));
                list.Invalidate(true);
            }
        }
    }
}
