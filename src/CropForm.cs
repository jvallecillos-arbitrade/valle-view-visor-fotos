using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VisorFotos
{
    class CropForm : Form
    {
        public Rectangle Crop { get { return Rectangle.Round(view.Crop); } }
        public float Aspect { get { return view.Aspect; } }

        readonly CropView view = new CropView();
        readonly ComboBox cbAspect = new ComboBox();
        readonly Button btnVert, btnHorz;
        readonly Label lblInfo = new Label();
        bool landscape;

        public static readonly string[] AspectNames = {
            "Libre", "Original de la foto", "Cuadrado 1:1", "10 × 15 cm (3:2)", "13 × 18 cm (7:5)", "15 × 20 cm (4:3)",
            "20 × 25 cm (5:4)", "Panorámica 16:9", "A4 / A5 (1:1,41)", "Carné 3,5 × 4,5 cm"
        };
        static readonly float[] AspectValues = { 0, -1, 1f, 1.5f, 1.4f, 4f / 3f, 1.25f, 16f / 9f, 297f / 210f, 4.5f / 3.5f };

        public CropForm(Bitmap img, Rectangle crop, float aspect)
        {
            Text = "Recortar foto";
            Icon = Program.AppIcon;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.UI;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(Theme.S(1000), Theme.S(720));
            MinimumSize = new Size(Theme.S(640), Theme.S(480));
            ShowInTaskbar = false;
            KeyPreview = true;

            view.Dock = DockStyle.Fill;
            view.Image = img;
            view.Crop = crop.Width > 0 ? crop : new Rectangle(0, 0, img.Width, img.Height);
            view.CropChanged += (s, e) => UpdateInfo();

            var top = new Panel { Dock = DockStyle.Top, Height = Theme.S(52), BackColor = Theme.Panel };
            var lbl = new Label { Text = "Proporción", AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(Theme.S(16), Theme.S(17)) };
            Theme.DarkCombo(cbAspect);
            cbAspect.Items.AddRange(AspectNames);
            cbAspect.Location = new Point(Theme.S(96), Theme.S(13));
            cbAspect.Width = Theme.S(210);
            btnVert = Theme.MakeButton("Vertical", false);
            btnHorz = Theme.MakeButton("Horizontal", false);
            btnVert.SetBounds(Theme.S(318), Theme.S(12), Theme.S(86), Theme.S(28));
            btnHorz.SetBounds(Theme.S(406), Theme.S(12), Theme.S(86), Theme.S(28));
            btnVert.Click += (s, e) => { landscape = false; ApplyAspect(); };
            btnHorz.Click += (s, e) => { landscape = true; ApplyAspect(); };
            lblInfo.AutoSize = true; lblInfo.ForeColor = Theme.TextDim;
            lblInfo.Location = new Point(Theme.S(510), Theme.S(17));
            top.Controls.AddRange(new Control[] { lbl, cbAspect, btnVert, btnHorz, lblInfo });

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(60), BackColor = Theme.Panel };
            var hint = new Label { Text = "Arrastra las esquinas o bordes para ajustar, y el centro para mover el recorte.", AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(Theme.S(16), Theme.S(21)) };
            var ok = Theme.MakeButton("Aceptar", true);
            var cancel = Theme.MakeButton("Cancelar", false);
            var reset = Theme.MakeButton("Toda la foto", false);
            ok.Size = cancel.Size = reset.Size = new Size(Theme.S(110), Theme.S(34));
            ok.Anchor = cancel.Anchor = reset.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            bottom.Controls.AddRange(new Control[] { hint, reset, cancel, ok });
            bottom.Layout += (s, e) =>
            {
                ok.Location = new Point(bottom.Width - Theme.S(16) - ok.Width, Theme.S(13));
                cancel.Location = new Point(ok.Left - Theme.S(8) - cancel.Width, Theme.S(13));
                reset.Location = new Point(cancel.Left - Theme.S(8) - reset.Width, Theme.S(13));
            };
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            reset.Click += (s, e) => { cbAspect.SelectedIndex = 0; view.Crop = new RectangleF(0, 0, img.Width, img.Height); view.Invalidate(); UpdateInfo(); };
            AcceptButton = ok; CancelButton = cancel;

            Controls.Add(view); Controls.Add(top); Controls.Add(bottom);

            landscape = view.Crop.Width >= view.Crop.Height;
            int sel = 0;
            if (aspect > 0)
            {
                float r = aspect >= 1 ? aspect : 1 / aspect;
                landscape = aspect >= 1;
                for (int i = 2; i < AspectValues.Length; i++)
                    if (Math.Abs(AspectValues[i] - r) < 0.01f) { sel = i; break; }
            }
            cbAspect.SelectedIndex = sel;
            cbAspect.SelectedIndexChanged += (s, e) =>
            {
                if (cbAspect.SelectedIndex == 9) landscape = false;
                else if (cbAspect.SelectedIndex == 1) landscape = view.Image.Width >= view.Image.Height;
                ApplyAspect();
            };
            if (sel > 0)
            {
                float r0 = AspectValues[sel]; view.Aspect = landscape ? r0 : 1 / r0;
                if (Math.Abs(view.Crop.Width / view.Crop.Height - view.Aspect) > 0.01f) view.FitAspect();
            }
            UpdateOrientationButtons();
            UpdateInfo();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }

        void ApplyAspect()
        {
            int i = cbAspect.SelectedIndex;
            float r = i < 0 ? 0 : AspectValues[i];
            if (i == 1) r = (float)view.Image.Width / view.Image.Height;
            if (r > 0)
            {
                if (r < 1) r = 1 / r;
                view.Aspect = landscape ? r : 1 / r;
                view.FitAspect();
            }
            else view.Aspect = 0;
            UpdateOrientationButtons();
            view.Invalidate();
            UpdateInfo();
        }

        void UpdateOrientationButtons()
        {
            bool free = cbAspect.SelectedIndex <= 0;
            btnVert.Enabled = btnHorz.Enabled = !free;
            btnVert.BackColor = !free && !landscape ? Theme.AccentDark : Theme.Input;
            btnHorz.BackColor = !free && landscape ? Theme.AccentDark : Theme.Input;
        }

        void UpdateInfo()
        {
            var c = view.Crop;
            lblInfo.Text = Math.Round(c.Width) + " × " + Math.Round(c.Height) + " px";
        }
    }

    class CropView : Control
    {
        public Bitmap Image;
        public RectangleF Crop;
        public float Aspect; // ancho/alto, 0 = libre
        public event EventHandler CropChanged;

        float scale; PointF origin;
        int mode; // 0 nada, 1 mover, 2 nuevo, 3+ asas
        int hx, hy; // asa: -1 izq/arriba, 0 centro, 1 der/abajo
        PointF startMouse; RectangleF startCrop;

        public CropView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }

        void Layout_()
        {
            int pad = Theme.S(24);
            scale = Math.Min((Width - 2f * pad) / Image.Width, (Height - 2f * pad) / Image.Height);
            if (scale <= 0) scale = 0.01f;
            origin = new PointF((Width - Image.Width * scale) / 2f, (Height - Image.Height * scale) / 2f);
        }

        RectangleF ToScr(RectangleF r) { return new RectangleF(origin.X + r.X * scale, origin.Y + r.Y * scale, r.Width * scale, r.Height * scale); }
        PointF ToImg(Point p) { return new PointF((p.X - origin.X) / scale, (p.Y - origin.Y) / scale); }

        public void FitAspect()
        {
            if (Aspect <= 0 || Image == null) return;
            float cx = Crop.X + Crop.Width / 2, cy = Crop.Y + Crop.Height / 2;
            // el mayor recorte posible con esa proporción, centrado donde estaba
            float w = Image.Width, h = w / Aspect;
            if (h > Image.Height) { h = Image.Height; w = h * Aspect; }
            var r = new RectangleF(cx - w / 2, cy - h / 2, w, h);
            Crop = ClampMove(r);
            if (CropChanged != null) CropChanged(this, EventArgs.Empty);
        }

        RectangleF ClampMove(RectangleF r)
        {
            if (r.Width > Image.Width) r.Width = Image.Width;
            if (r.Height > Image.Height) r.Height = Image.Height;
            r.X = Math.Max(0, Math.Min(Image.Width - r.Width, r.X));
            r.Y = Math.Max(0, Math.Min(Image.Height - r.Height, r.Y));
            return r;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Image == null) return;
            Layout_();
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            var imgR = new RectangleF(origin.X, origin.Y, Image.Width * scale, Image.Height * scale);
            g.DrawImage(Image, imgR);
            var c = ToScr(Crop);
            using (var reg = new Region(imgR))
            {
                reg.Exclude(c);
                using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRegion(b, reg);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Color.FromArgb(110, 255, 255, 255), 1))
            {
                for (int i = 1; i <= 2; i++)
                {
                    g.DrawLine(p, c.X + c.Width * i / 3, c.Y, c.X + c.Width * i / 3, c.Bottom);
                    g.DrawLine(p, c.X, c.Y + c.Height * i / 3, c.Right, c.Y + c.Height * i / 3);
                }
            }
            using (var p = new Pen(Color.White, Theme.SF(1.5f))) g.DrawRectangle(p, c.X, c.Y, c.Width, c.Height);
            float hl = Theme.SF(18), ht = Theme.SF(4);
            using (var b = new SolidBrush(Color.White))
            {
                foreach (var cx in new[] { -1, 1 })
                    foreach (var cy in new[] { -1, 1 })
                    {
                        float x = cx < 0 ? c.X : c.Right, y = cy < 0 ? c.Y : c.Bottom;
                        float sx = cx < 0 ? x - ht / 2 : x - hl + ht / 2, sy = cy < 0 ? y - ht / 2 : y - hl + ht / 2;
                        g.FillRectangle(b, sx, y - ht / 2, hl, ht);
                        g.FillRectangle(b, x - ht / 2, sy, ht, hl);
                    }
                if (Aspect <= 0)
                {
                    float m = Theme.SF(10);
                    g.FillRectangle(b, c.X + c.Width / 2 - m, c.Y - ht / 2, 2 * m, ht);
                    g.FillRectangle(b, c.X + c.Width / 2 - m, c.Bottom - ht / 2, 2 * m, ht);
                    g.FillRectangle(b, c.X - ht / 2, c.Y + c.Height / 2 - m, ht, 2 * m);
                    g.FillRectangle(b, c.Right - ht / 2, c.Y + c.Height / 2 - m, ht, 2 * m);
                }
            }
        }

        void HitHandle(Point p, out int ax, out int ay)
        {
            var c = ToScr(Crop);
            float tol = Theme.SF(12);
            ax = Math.Abs(p.X - c.X) <= tol ? -1 : Math.Abs(p.X - c.Right) <= tol ? 1 : 0;
            ay = Math.Abs(p.Y - c.Y) <= tol ? -1 : Math.Abs(p.Y - c.Bottom) <= tol ? 1 : 0;
            bool inX = p.X >= c.X - tol && p.X <= c.Right + tol, inY = p.Y >= c.Y - tol && p.Y <= c.Bottom + tol;
            if (!inX || !inY) { ax = ay = 0; return; }
            if (Aspect > 0 && (ax == 0 || ay == 0)) { ax = ay = 0; } // con proporción fija solo esquinas
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Image == null || e.Button != MouseButtons.Left) return;
            Layout_();
            HitHandle(e.Location, out hx, out hy);
            startMouse = ToImg(e.Location); startCrop = Crop;
            if (hx != 0 || hy != 0) mode = 3;
            else if (ToScr(Crop).Contains(e.Location)) mode = 1;
            else mode = 2;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Image == null) return;
            Layout_();
            if (mode == 0)
            {
                int ax, ay; HitHandle(e.Location, out ax, out ay);
                if (ax != 0 && ay != 0) Cursor = ax == ay ? Cursors.SizeNWSE : Cursors.SizeNESW;
                else if (ax != 0) Cursor = Cursors.SizeWE;
                else if (ay != 0) Cursor = Cursors.SizeNS;
                else if (ToScr(Crop).Contains(e.Location)) Cursor = Cursors.SizeAll;
                else Cursor = Cursors.Cross;
                return;
            }
            var m = ToImg(e.Location);
            m = new PointF(Math.Max(0, Math.Min(Image.Width, m.X)), Math.Max(0, Math.Min(Image.Height, m.Y)));
            float min = Math.Max(8f, 16f / scale);
            if (mode == 1)
            {
                var r = startCrop;
                r.X += m.X - startMouse.X; r.Y += m.Y - startMouse.Y;
                Crop = ClampMove(r);
            }
            else
            {
                int ax = hx, ay = hy;
                PointF anchor;
                if (mode == 2) { anchor = startMouse; ax = m.X >= anchor.X ? 1 : -1; ay = m.Y >= anchor.Y ? 1 : -1; }
                else anchor = new PointF(ax < 0 ? startCrop.Right : startCrop.X, ay < 0 ? startCrop.Bottom : startCrop.Y);
                float x1 = startCrop.X, x2 = startCrop.Right, y1 = startCrop.Y, y2 = startCrop.Bottom;
                if (mode == 2 || ax != 0) { x1 = Math.Min(anchor.X, m.X); x2 = Math.Max(anchor.X, m.X); }
                if (mode == 2 || ay != 0) { y1 = Math.Min(anchor.Y, m.Y); y2 = Math.Max(anchor.Y, m.Y); }
                float w = Math.Max(min, x2 - x1), h = Math.Max(min, y2 - y1);
                if (Aspect > 0)
                {
                    if (w / h > Aspect) h = w / Aspect; else w = h * Aspect;
                    // limitar dentro de la foto desde el ancla
                    float maxW = ax > 0 ? Image.Width - anchor.X : anchor.X;
                    float maxH = ay > 0 ? Image.Height - anchor.Y : anchor.Y;
                    if (w > maxW) { w = maxW; h = w / Aspect; }
                    if (h > maxH) { h = maxH; w = h * Aspect; }
                    x1 = ax > 0 ? anchor.X : anchor.X - w;
                    y1 = ay > 0 ? anchor.Y : anchor.Y - h;
                }
                else
                {
                    if (ax != 0 || mode == 2) x1 = ax > 0 ? anchor.X : anchor.X - w; else w = startCrop.Width;
                    if (ay != 0 || mode == 2) y1 = ay > 0 ? anchor.Y : anchor.Y - h; else h = startCrop.Height;
                }
                Crop = ClampMove(new RectangleF(x1, y1, w, h));
            }
            if (CropChanged != null) CropChanged(this, EventArgs.Empty);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            mode = 0;
        }
    }
}
