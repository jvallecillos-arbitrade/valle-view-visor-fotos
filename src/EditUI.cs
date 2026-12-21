using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace VisorFotos
{
    // Piezas dibujadas a mano que comparten la barra de recorte y el panel Editar
    static class EditPaint
    {
        public const string GCrop = "", GFlipH = "", GFlipV = "", GResize = "", GAuto = "",
                            GReset = "", GCompare = "", GSwap = "";

        public static void Button(Graphics g, Rectangle r, string glyph, string text, bool enabled, bool hot, bool down, bool on, bool primary)
        {
            Color fill, edge, fg;
            if (!enabled) { fill = primary ? Color.FromArgb(52, 78, 96) : Theme.Panel2; edge = primary ? fill : Theme.Line; fg = Color.FromArgb(110, 116, 125); }
            else if (primary) { fill = down ? Color.FromArgb(60, 160, 220) : hot ? Color.FromArgb(120, 210, 255) : Theme.Accent; edge = fill; fg = Theme.OnAccent; }
            else if (on) { fill = hot ? Color.FromArgb(0, 100, 175) : Color.FromArgb(0, 84, 150); edge = Color.FromArgb(38, 120, 190); fg = Color.White; }
            else { fill = down ? Theme.Pressed : hot ? Theme.Hover : Theme.Input; edge = hot ? Color.FromArgb(78, 84, 93) : Theme.Border; fg = Theme.Text; }
            var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (var path = Theme.RoundRect(rf, Theme.SF(5)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(edge)) g.DrawPath(p, path);
            }
            int gs = Theme.S(16);
            if (glyph != null && string.IsNullOrEmpty(text))
            {
                using (var img = Theme.Glyph(glyph, gs, fg)) g.DrawImage(img, r.X + (r.Width - img.Width) / 2, r.Y + (r.Height - img.Height) / 2);
                return;
            }
            var font = primary || on ? Theme.UIBold : Theme.UI;
            int tw = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            int total = tw + (glyph != null ? gs + Theme.S(6) : 0);
            int x = r.X + Math.Max(Theme.S(6), (r.Width - total) / 2);
            if (glyph != null)
            {
                using (var img = Theme.Glyph(glyph, gs, fg)) g.DrawImage(img, x, r.Y + (r.Height - img.Height) / 2);
                x += gs + Theme.S(6);
            }
            TextRenderer.DrawText(g, text, font, new Rectangle(x, r.Y, r.Right - x - Theme.S(4), r.Height), fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        // barra de deslizador; «center» = el relleno sale del valor neutro
        public static void Track(Graphics g, Rectangle r, float frac, float zeroFrac, bool active)
        {
            int ty = r.Y + r.Height / 2, th = Theme.S(4);
            using (var b = new SolidBrush(Theme.Border)) g.FillRectangle(b, r.X, ty - th / 2, r.Width, th);
            float x0 = r.X + r.Width * zeroFrac, x1 = r.X + r.Width * frac;
            using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, Math.Min(x0, x1), ty - th / 2, Math.Abs(x1 - x0), th);
            if (zeroFrac > 0 && zeroFrac < 1)
                using (var b = new SolidBrush(Theme.TextDim)) g.FillRectangle(b, x0 - 0.5f, ty - Theme.S(5), 1, Theme.S(10));
            float k = Theme.SF(active ? 15 : 13);
            using (var b = new SolidBrush(Color.FromArgb(240, 242, 245))) g.FillEllipse(b, x1 - k / 2, ty - k / 2, k, k);
        }

        public static string Num(float v, string fmt) { return v.ToString(fmt, new CultureInfo("es-ES")); }
    }

    // Barra que aparece abajo al recortar: proporción, enderezar, voltear, cancelar y aplicar
    class CropBar : Control
    {
        readonly ImageCanvas canvas;
        class Item { public Rectangle R; public string Glyph, Text, Tip; public Action A; public Func<bool> On; public bool Primary; }
        readonly List<Item> items = new List<Item>();
        Item hover, pressed;
        Rectangle slider;
        bool sliding;
        int aspectIndex;
        bool portrait;
        readonly ToolTip tip = new ToolTip();
        static readonly string[] AspectNames = { "Libre", "Original", "1:1", "4:3", "3:2", "16:9" };
        static readonly float[] AspectValues = { 0, -1, 1, 4f / 3f, 1.5f, 16f / 9f };

        public CropBar(ImageCanvas c)
        {
            canvas = c;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.UI;
            Size = new Size(Theme.S(660), Theme.S(98));
            Visible = false;
            canvas.EditChanged += (s, e) => { if (Visible) Invalidate(); };
        }

        public void Reset()
        {
            aspectIndex = 0;
            portrait = canvas.Image != null && canvas.Image.Height > canvas.Image.Width;
        }

        void Layout2()
        {
            items.Clear();
            int pad = Theme.S(12), y1 = Theme.S(12), h = Theme.S(30), gap = Theme.S(6);
            int x = pad;
            for (int i = 0; i < AspectNames.Length; i++)
            {
                int ii = i;
                int w = TextRenderer.MeasureText(AspectNames[i], Theme.UIBold).Width + Theme.S(22);
                items.Add(new Item { R = new Rectangle(x, y1, w, h), Text = AspectNames[i], A = () => PickAspect(ii), On = () => aspectIndex == ii,
                    Tip = i == 1 ? "La proporción de la foto" : i == 0 ? "Recorte libre" : null });
                x += w + gap;
            }
            items.Add(new Item { R = new Rectangle(x + Theme.S(4), y1, Theme.S(36), h), Glyph = EditPaint.GSwap, Tip = "Cambiar entre vertical y horizontal",
                A = () => { portrait = !portrait; if (aspectIndex >= 1) PickAspect(aspectIndex); } });

            int y2 = Theme.S(54);
            int right = Width - pad;
            int bw = Theme.S(92);
            items.Add(new Item { R = new Rectangle(right - bw, y2, bw, h), Text = "Aplicar", Primary = true, A = () => canvas.ApplyCrop(), Tip = "Aplicar el recorte (Intro)" });
            items.Add(new Item { R = new Rectangle(right - 2 * bw - gap, y2, bw, h), Text = "Cancelar", A = () => canvas.CancelCrop(), Tip = "Salir sin recortar (Esc)" });
            int fx = right - 2 * bw - gap - Theme.S(14);
            items.Add(new Item { R = new Rectangle(fx - Theme.S(36), y2, Theme.S(36), h), Glyph = EditPaint.GReset, A = () => { aspectIndex = 0; canvas.SetCropAspect(0); canvas.ResetCrop(); }, Tip = "Volver a toda la foto y sin enderezar" });
            items.Add(new Item { R = new Rectangle(fx - Theme.S(36) * 2 - gap, y2, Theme.S(36), h), Glyph = EditPaint.GFlipV, A = () => canvas.Flip(false), Tip = "Voltear vertical" });
            items.Add(new Item { R = new Rectangle(fx - Theme.S(36) * 3 - gap * 2, y2, Theme.S(36), h), Glyph = EditPaint.GFlipH, A = () => canvas.Flip(true), Tip = "Voltear horizontal (espejo)" });
            int sx = pad + Theme.S(78), sEnd = fx - Theme.S(36) * 3 - gap * 2 - Theme.S(62);
            slider = new Rectangle(sx, y2, Math.Max(Theme.S(60), sEnd - sx), h);
        }

        void PickAspect(int i)
        {
            aspectIndex = i;
            float a = AspectValues[i];
            if (canvas.Image == null) return;
            if (a < 0) a = (float)canvas.Image.Width / canvas.Image.Height;
            if (a > 0 && a != 1)
            {
                bool wide = a > 1;
                if (portrait == wide) a = 1 / a;
            }
            canvas.SetCropAspect(a);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Layout2();
            var g = e.Graphics;
            using (var b = new SolidBrush(Paint2.ParentBack(this))) g.FillRectangle(b, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Theme.SF(10)))
            {
                using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            foreach (var it in items)
                EditPaint.Button(g, it.R, it.Glyph, it.Text, true, Same(it, hover), Same(it, pressed), it.On != null && it.On(), it.Primary);
            // enderezar
            int pad = Theme.S(12);
            TextRenderer.DrawText(g, "Enderezar", Theme.UI, new Rectangle(pad, slider.Y, Theme.S(76), slider.Height), Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            float ang = canvas.CropAngle;
            EditPaint.Track(g, new Rectangle(slider.X, slider.Y, slider.Width, slider.Height), (ang + 45) / 90f, 0.5f, sliding);
            TextRenderer.DrawText(g, EditPaint.Num(ang, "0.0") + "°", Theme.UI, new Rectangle(slider.Right + Theme.S(8), slider.Y, Theme.S(56), slider.Height),
                Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        Item HitAt(Point p) { foreach (var it in items) if (it.R.Contains(p)) return it; return null; }

        // OnPaint vuelve a crear los botones (Layout2), así que se comparan por su sitio y no por el objeto:
        // si no, al repintar entre pulsar y soltar, el botón soltado ya no era «el mismo» y no hacía nada
        static bool Same(Item a, Item b) { return a != null && b != null && a.R == b.R; }

        // pruebas: pulsar un botón con el ratón simulado, repintando entre pulsar y soltar como pasa de verdad
        public bool TestClick(string text)
        {
            Refresh();
            var it = items.FirstOrDefault(x => x.Text == text);
            if (it == null) return false;
            var p = new Point(it.R.X + it.R.Width / 2, it.R.Y + it.R.Height / 2);
            OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0));
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
            Refresh();
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
            return true;
        }

        void SlideTo(int x)
        {
            float f = Math.Max(0, Math.Min(1, (x - slider.X) / (float)Math.Max(1, slider.Width)));
            float a = f * 90 - 45;
            if (Math.Abs(a) < 0.4f) a = 0; // se pega al cero
            a = (float)Math.Round(a * 10) / 10f;
            canvas.SetCropAngle(a);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (Rectangle.Inflate(slider, Theme.S(8), 0).Contains(e.Location))
            {
                if (e.Clicks == 2) { canvas.SetCropAngle(0); Invalidate(); return; }
                sliding = true; canvas.CropFineGrid = true; SlideTo(e.X); canvas.Invalidate();
                return;
            }
            pressed = HitAt(e.Location); Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (sliding) { SlideTo(e.X); return; }
            var h = HitAt(e.Location);
            if (!Same(h, hover) && !(h == null && hover == null))
            {
                hover = h; Invalidate();
                tip.SetToolTip(this, h != null ? h.Tip ?? h.Text : (slider.Contains(e.Location) ? "Gira la foto unos grados para enderezar el horizonte (doble clic: 0°)" : null));
            }
            Cursor = h != null || slider.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (sliding) { sliding = false; canvas.CropFineGrid = false; canvas.Invalidate(); Invalidate(); return; }
            var h = HitAt(e.Location);
            var p = pressed; pressed = null;
            if (Same(h, p) && h.A != null) h.A();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = null; Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!slider.Contains(e.Location) && !ClientRectangle.Contains(e.Location)) return;
            canvas.SetCropAngle((float)Math.Round((canvas.CropAngle + Math.Sign(e.Delta) * 0.1f) * 10) / 10f);
            Invalidate();
        }

        protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }
    }

    // Columna derecha de la vista estudio: pestañas Anotar y Editar
    class SideHost : Control
    {
        public readonly Segmented Tabs = new Segmented("Anotar", "Editar");
        public readonly Control AnnotatePanel, EditPanel;

        public SideHost(Control annotate, Control edit)
        {
            AnnotatePanel = annotate; EditPanel = edit;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Width = Theme.S(256);
            annotate.Dock = DockStyle.None; edit.Dock = DockStyle.None;
            Controls.Add(Tabs); Controls.Add(annotate); Controls.Add(edit);
            Tabs.BackColor = Theme.Bg;
            Tabs.SelectedIndexChanged += (s, e) => ShowTab(Tabs.SelectedIndex);
            ShowTab(1); // la vista estudio abre en Editar

        }

        public bool Editing { get { return Tabs.SelectedIndex == 1; } }

        public void ShowTab(int i)
        {
            Tabs.SelectedIndex = i;
            AnnotatePanel.Visible = i == 0;
            EditPanel.Visible = i == 1;
            if (TabChanged != null) TabChanged(this, EventArgs.Empty);
        }

        public event EventHandler TabChanged;

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = Theme.S(16), top = Theme.S(56);
            Tabs.SetBounds(pad, Theme.S(12), Width - 2 * pad, Theme.S(32));
            AnnotatePanel.SetBounds(0, top, Width, Math.Max(0, Height - top));
            EditPanel.SetBounds(0, top, Width, Math.Max(0, Height - top));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, 0, Height);
        }
    }

    // Pestaña Editar de la vista estudio: recorte, tamaño, mejora, tapar zonas, filtros, luz y color, curvas y niveles
    class EditSide : Control
    {
        readonly ImageCanvas canvas;
        public Action StartCrop, ShowResize, AutoEnhance;
        public Action<bool> Redact;          // true = desenfocar
        public Func<bool> RedactActive;

        Adjust adj = new Adjust();
        int scroll, contentH;
        int curveCh;                         // 0 RGB, 1 R, 2 G, 3 B

        class Hot { public Rectangle R; public Action A; public Func<bool> Enabled; public string Tip; public bool Hold; }
        readonly List<Hot> hots = new List<Hot>();
        Hot hover, pressed;
        readonly ToolTip tip = new ToolTip();

        // deslizadores de luz y color
        class SliderDef { public string Name; public float Min, Max; public Func<Adjust, float> Get; public Action<Adjust, float> Set; }
        static readonly SliderDef[] Sliders = {
            new SliderDef { Name = "Exposición", Min = -100, Max = 100, Get = a => a.Exposure, Set = (a, v) => a.Exposure = v },
            new SliderDef { Name = "Contraste", Min = -100, Max = 100, Get = a => a.Contrast, Set = (a, v) => a.Contrast = v },
            new SliderDef { Name = "Luces", Min = -100, Max = 100, Get = a => a.Highlights, Set = (a, v) => a.Highlights = v },
            new SliderDef { Name = "Sombras", Min = -100, Max = 100, Get = a => a.Shadows, Set = (a, v) => a.Shadows = v },
            new SliderDef { Name = "Saturación", Min = -100, Max = 100, Get = a => a.Saturation, Set = (a, v) => a.Saturation = v },
            new SliderDef { Name = "Temperatura", Min = -100, Max = 100, Get = a => a.Temperature, Set = (a, v) => a.Temperature = v },
            new SliderDef { Name = "Nitidez", Min = 0, Max = 100, Get = a => a.Sharpness, Set = (a, v) => a.Sharpness = v },
        };
        readonly Rectangle[] sliderRects = new Rectangle[Sliders.Length];
        int dragSlider = -1;

        // curvas y niveles
        Rectangle curveBox, levelsBar;
        int dragPoint = -1; bool dragOut;
        int dragLevel = -1; // 0 negro, 1 medios, 2 blanco
        int[][] hist; object histKey; int histVer, adjVer;

        // miniaturas de los filtros
        Bitmap thumbFor; readonly Dictionary<int, Bitmap> thumbs = new Dictionary<int, Bitmap>();
        Bitmap thumbBase;

        public EditSide(ImageCanvas c)
        {
            canvas = c;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Bg;
            canvas.EditChanged += (s, e) => { if (dragSlider < 0 && dragPoint < 0 && dragLevel < 0) { adj = canvas.PendingAdjust; adjVer++; } if (Visible) Invalidate(); };
        }

        int Pad { get { return Theme.S(16); } }
        int FooterH { get { return Theme.S(58); } }

        void Push()
        {
            adjVer++;
            canvas.SetPendingAdjust(adj);
            Invalidate();
        }

        void Title(Graphics g, string text, ref int y)
        {
            TextRenderer.DrawText(g, text.ToUpperInvariant(), Theme.UISmall, new Point(Pad - Theme.S(2), y), Theme.TextDim, TextFormatFlags.NoPrefix);
            y += Theme.S(22);
        }

        void Btn(Graphics g, Rectangle r, string glyph, string text, Action a, Func<bool> enabled, Func<bool> on, string tipText, bool primary = false, bool hold = false)
        {
            var h = new Hot { R = r, A = a, Enabled = enabled, Tip = tipText, Hold = hold };
            hots.Add(h);
            bool en = canvas.Image != null && (enabled == null || enabled());
            EditPaint.Button(g, r, glyph, text, en, en && hover != null && hover.R == r, pressed != null && pressed.R == r, on != null && on(), primary);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, 0, 0, Height);
            hots.Clear();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int inner = Width - 2 * Pad - Theme.S(4);
            int viewH = Height - FooterH;
            if (contentH > 0) scroll = Math.Max(0, Math.Min(scroll, contentH - viewH));
            var clip = g.Save();
            g.SetClip(new Rectangle(0, 0, Width, viewH));
            int y = Theme.S(6) - scroll;
            int half = (inner - Theme.S(8)) / 2, bh = Theme.S(32), gap = Theme.S(8);
            bool img = canvas.Image != null;

            // --- recortar, tamaño y voltear ---
            Title(g, "Recortar y girar", ref y);
            Btn(g, new Rectangle(Pad, y, half, bh), EditPaint.GCrop, "Recortar", () => { if (StartCrop != null) StartCrop(); }, null, () => canvas.CropActive, "Recortar y enderezar (C)");
            Btn(g, new Rectangle(Pad + half + gap, y, half, bh), EditPaint.GResize, "Tamaño…", () => { if (ShowResize != null) ShowResize(); }, null, null, "Cambiar el tamaño en píxeles");
            y += bh + gap;
            Btn(g, new Rectangle(Pad, y, half, bh), EditPaint.GFlipH, "Espejo", () => canvas.Flip(true), null, null, "Voltear horizontal");
            Btn(g, new Rectangle(Pad + half + gap, y, half, bh), EditPaint.GFlipV, "Voltear", () => canvas.Flip(false), null, null, "Voltear vertical (boca abajo)");
            y += bh + gap;
            Btn(g, new Rectangle(Pad, y, inner, bh), EditPaint.GAuto, "Mejora automática", () => { if (AutoEnhance != null) AutoEnhance(); }, null, null,
                "Corrige la luz, el contraste y el color (lo puedes retocar con los deslizadores)");
            y += bh + Theme.S(20);

            // --- tapar zonas ---
            Title(g, "Tapar zonas", ref y);
            bool ra = RedactActive != null && RedactActive();
            Btn(g, new Rectangle(Pad, y, half, bh), null, "Pixelar", () => { if (Redact != null) Redact(false); }, null, () => ra && !canvas.RedactBlur, "Arrastra sobre la foto para pixelar (D)");
            Btn(g, new Rectangle(Pad + half + gap, y, half, bh), null, "Desenfocar", () => { if (Redact != null) Redact(true); }, null, () => ra && canvas.RedactBlur, "Arrastra sobre la foto para desenfocar (D)");
            y += bh + Theme.S(4);
            var hr = new Rectangle(Pad, y, inner, Theme.S(34));
            TextRenderer.DrawText(g, "Arrastra sobre la foto: matrículas, caras, datos…", Theme.UISmall, hr, Theme.TextDim, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            y += Theme.S(34) + Theme.S(10);

            // --- filtros ---
            Title(g, "Filtros", ref y);
            PaintFilters(g, ref y, inner);
            y += Theme.S(14);

            // --- luz y color ---
            Title(g, "Luz y color", ref y);
            for (int i = 0; i < Sliders.Length; i++)
            {
                var d = Sliders[i];
                float v = d.Get(adj);
                var lr = new Rectangle(Pad, y, inner, Theme.S(20));
                TextRenderer.DrawText(g, d.Name, Theme.UI, lr, Theme.Text, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, v == 0 ? "0" : (v > 0 && d.Min < 0 ? "+" : "") + EditPaint.Num(v, "0"), Theme.UI, lr,
                    v == 0 ? Theme.TextDim : Theme.Accent, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                y += Theme.S(20);
                var tr = new Rectangle(Pad + Theme.S(6), y, inner - Theme.S(12), Theme.S(20));
                sliderRects[i] = tr;
                EditPaint.Track(g, tr, (v - d.Min) / (d.Max - d.Min), (0 - d.Min) / (d.Max - d.Min), dragSlider == i);
                y += Theme.S(26);
            }
            y += Theme.S(10);

            // --- curvas y niveles ---
            Title(g, "Curvas y niveles", ref y);
            string[] chs = { "RGB", "R", "G", "B" };
            int cw = (inner - 3 * Theme.S(4)) / 4;
            for (int i = 0; i < 4; i++)
            {
                int ii = i;
                Btn(g, new Rectangle(Pad + i * (cw + Theme.S(4)), y, cw, Theme.S(26)), null, chs[i], () => { curveCh = ii; Invalidate(); }, null, () => curveCh == ii,
                    i == 0 ? "Curva de los tres canales" : "Curva solo del " + (i == 1 ? "rojo" : i == 2 ? "verde" : "azul"));
            }
            y += Theme.S(26) + gap;
            curveBox = new Rectangle(Pad, y, inner, inner);
            PaintCurve(g, curveBox);
            y += inner + Theme.S(10);
            levelsBar = new Rectangle(Pad + Theme.S(6), y, inner - Theme.S(12), Theme.S(26));
            PaintLevels(g, levelsBar);
            y += Theme.S(26) + Theme.S(4);
            string lv = "Negro " + adj.Black + "   ·   Medios " + EditPaint.Num(adj.Gamma, "0.00") + "   ·   Blanco " + adj.White;
            TextRenderer.DrawText(g, lv, Theme.UISmall, new Rectangle(Pad, y, inner, Theme.S(18)), Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            y += Theme.S(24);
            Btn(g, new Rectangle(Pad, y, inner, Theme.S(28)), null, "Restablecer curvas y niveles", () =>
            {
                adj.Curves = new[] { Adjust.Line(), Adjust.Line(), Adjust.Line(), Adjust.Line() };
                adj.Black = 0; adj.White = 255; adj.Gamma = 1f; Push();
            }, () => !adj.CurvesIdentity || adj.Black != 0 || adj.White != 255 || adj.Gamma != 1f, null,
                "Clic en la curva para añadir un punto; arrástralo fuera para quitarlo");
            y += Theme.S(28) + Theme.S(16);

            contentH = y + scroll;
            g.Restore(clip);

            // barra de desplazamiento
            if (contentH > viewH)
            {
                float frac = (float)viewH / contentH;
                int th = Math.Max(Theme.S(30), (int)(viewH * frac));
                int ty = (int)((viewH - th) * (scroll / (float)Math.Max(1, contentH - viewH)));
                using (var path = Theme.RoundRect(new RectangleF(Width - Theme.S(7), ty + Theme.S(2), Theme.S(4), th - Theme.S(4)), Theme.SF(2)))
                using (var b = new SolidBrush(Color.FromArgb(90, 255, 255, 255))) g.FillPath(b, path);
            }

            // pie: comparar, descartar y aplicar
            int fy = viewH;
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, fy, Width, fy);
            using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, 1, fy + 1, Width - 1, FooterH - 1);
            bool pend = canvas.HasPendingAdjust;
            int by = fy + Theme.S(12), bw3 = Theme.S(40), fw = Width - 2 * Pad;
            int bw = (fw - bw3 - 2 * gap) / 2;
            Btn(g, new Rectangle(Pad, by, bw3, Theme.S(34)), EditPaint.GCompare, null, null, () => pend, () => canvas.ShowOriginal, "Mantén pulsado para ver la foto sin los ajustes", false, true);
            Btn(g, new Rectangle(Pad + bw3 + gap, by, bw, Theme.S(34)), null, "Descartar", () => canvas.DiscardAdjust(), () => pend, null, "Quitar los ajustes sin aplicar");
            Btn(g, new Rectangle(Pad + bw3 + gap + bw + gap, by, bw, Theme.S(34)), null, "Aplicar", () => canvas.CommitAdjust(), () => pend, null, "Aplicar los ajustes a la foto (se puede deshacer)", true);
        }

        // ---------- filtros ----------
        void PaintFilters(Graphics g, ref int y, int inner)
        {
            int cols = 3, gap = Theme.S(8);
            int ts = (inner - gap * (cols - 1)) / cols;
            if (canvas.Image != thumbFor) ClearThumbs();
            for (int i = 0; i < Filter.All.Length; i++)
            {
                int ii = i;
                int cx = Pad + (i % cols) * (ts + gap), cy = y + (i / cols) * (ts + Theme.S(22) + gap);
                var r = new Rectangle(cx, cy, ts, ts);
                hots.Add(new Hot { R = new Rectangle(cx, cy, ts, ts + Theme.S(20)), A = () => { adj.Filter = ii; Push(); }, Tip = Filter.All[i].Name });
                var th = Thumb(i, ts);
                using (var path = Theme.RoundRect(new RectangleF(r.X, r.Y, r.Width, r.Height), Theme.SF(6)))
                {
                    if (th != null)
                    {
                        var st = g.Save();
                        g.SetClip(path, CombineMode.Intersect);
                        float s = Math.Max((float)ts / th.Width, (float)ts / th.Height);
                        float w = th.Width * s, h = th.Height * s;
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(th, r.X + (ts - w) / 2, r.Y + (ts - h) / 2, w, h);
                        g.Restore(st);
                    }
                    else using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, path);
                    bool sel = adj.Filter == i;
                    bool hot = hover != null && hover.Tip == Filter.All[i].Name;
                    using (var p = new Pen(sel ? Theme.Accent : hot ? Theme.TextDim : Theme.Border, sel ? Theme.SF(2.5f) : 1f)) g.DrawPath(p, path);
                }
                TextRenderer.DrawText(g, Filter.All[i].Name, Theme.UISmall, new Rectangle(cx - Theme.S(4), cy + ts + Theme.S(2), ts + Theme.S(8), Theme.S(18)),
                    adj.Filter == i ? Theme.Text : Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            int rows = (Filter.All.Length + cols - 1) / cols;
            y += rows * (ts + Theme.S(22) + gap);
        }

        void ClearThumbs()
        {
            foreach (var b in thumbs.Values) b.Dispose();
            thumbs.Clear();
            if (thumbBase != null) { thumbBase.Dispose(); thumbBase = null; }
            thumbFor = canvas.Image;
        }

        Bitmap Thumb(int i, int size)
        {
            if (canvas.Image == null) return null;
            Bitmap b;
            if (thumbs.TryGetValue(i, out b)) return b;
            try
            {
                if (thumbBase == null) thumbBase = canvas.SmallCopy(size * 2);
                if (thumbBase == null) return null;
                b = i == 0 ? ImageOps.Copy(thumbBase) : ImageOps.Apply(thumbBase, new Adjust { Filter = i });
                thumbs[i] = b;
                return b;
            }
            catch (Exception ex) { Log.Error("Miniatura del filtro", ex); return null; }
        }

        // ---------- curvas ----------
        static Color ChannelColor(int ch)
        {
            return ch == 1 ? Color.FromArgb(255, 95, 95) : ch == 2 ? Color.FromArgb(90, 210, 110) : ch == 3 ? Color.FromArgb(90, 150, 255) : Color.FromArgb(235, 235, 235);
        }

        PointF CurveToScreen(PointF p, Rectangle box)
        {
            return new PointF(box.X + p.X / 255f * box.Width, box.Bottom - p.Y / 255f * box.Height);
        }

        PointF ScreenToCurve(Point p, Rectangle box)
        {
            float x = (p.X - box.X) / (float)box.Width * 255f, y = (box.Bottom - p.Y) / (float)box.Height * 255f;
            return new PointF(Math.Max(0, Math.Min(255, x)), Math.Max(0, Math.Min(255, y)));
        }

        void PaintCurve(Graphics g, Rectangle box)
        {
            using (var b = new SolidBrush(Color.FromArgb(22, 24, 27))) g.FillRectangle(b, box);
            // histograma de lo que se ve
            var key = canvas.Image;
            if (canvas.Image != null && (hist == null || histKey != (object)key || histVer != adjVer))
            {
                try { hist = canvas.ViewHistogram(); } catch { hist = null; }
                histKey = key; histVer = adjVer;
            }
            if (hist != null)
            {
                int[] h = hist[curveCh == 0 ? 3 : curveCh - 1];
                int max = 1;
                for (int i = 2; i < 254; i++) max = Math.Max(max, h[i]);
                var pts = new List<PointF> { new PointF(box.X, box.Bottom) };
                for (int i = 0; i < 256; i++)
                {
                    float v = Math.Min(1f, h[i] / (float)max);
                    pts.Add(new PointF(box.X + i / 255f * box.Width, box.Bottom - v * box.Height * 0.92f));
                }
                pts.Add(new PointF(box.Right, box.Bottom));
                var hc = curveCh == 0 ? Color.FromArgb(70, 200, 205, 215) : Color.FromArgb(70, ChannelColor(curveCh));
                using (var b = new SolidBrush(hc)) g.FillPolygon(b, pts.ToArray());
            }
            using (var p = new Pen(Color.FromArgb(40, 255, 255, 255)))
                for (int i = 1; i < 4; i++)
                {
                    float x = box.X + box.Width * i / 4f, y = box.Y + box.Height * i / 4f;
                    g.DrawLine(p, x, box.Y, x, box.Bottom); g.DrawLine(p, box.X, y, box.Right, y);
                }
            using (var p = new Pen(Color.FromArgb(55, 255, 255, 255)) { DashStyle = DashStyle.Dot }) g.DrawLine(p, box.X, box.Bottom, box.Right, box.Y);
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, box);
            var curve = adj.Curves[curveCh];
            var table = Adjust.CurveTable(curve);
            var line = new PointF[256];
            for (int i = 0; i < 256; i++) line[i] = CurveToScreen(new PointF(i, table[i]), box);
            var col = ChannelColor(curveCh);
            using (var p = new Pen(col, Theme.SF(1.8f))) g.DrawLines(p, line);
            float k = Theme.SF(9);
            for (int i = 0; i < curve.Count; i++)
            {
                var s = CurveToScreen(curve[i], box);
                bool act = i == dragPoint;
                using (var b = new SolidBrush(act ? col : Theme.Bg)) g.FillEllipse(b, s.X - k / 2, s.Y - k / 2, k, k);
                using (var p = new Pen(col, Theme.SF(1.6f))) g.DrawEllipse(p, s.X - k / 2, s.Y - k / 2, k, k);
            }
            if (dragOut)
                TextRenderer.DrawText(g, "Suelta para quitar el punto", Theme.UISmall, box, Theme.Warn, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
        }

        int PointAt(Point p, Rectangle box)
        {
            var curve = adj.Curves[curveCh];
            float t = Theme.SF(9);
            for (int i = 0; i < curve.Count; i++)
            {
                var s = CurveToScreen(curve[i], box);
                if (Math.Abs(s.X - p.X) <= t && Math.Abs(s.Y - p.Y) <= t) return i;
            }
            return -1;
        }

        void DragPointTo(Point p)
        {
            var curve = adj.Curves[curveCh];
            if (dragPoint < 0 || dragPoint >= curve.Count) return;
            bool ends = dragPoint == 0 || dragPoint == curve.Count - 1;
            dragOut = !ends && (p.Y < curveBox.Top - Theme.S(24) || p.Y > curveBox.Bottom + Theme.S(24) || p.X < curveBox.Left - Theme.S(24) || p.X > curveBox.Right + Theme.S(24));
            var c = ScreenToCurve(p, curveBox);
            float lo = dragPoint > 0 ? curve[dragPoint - 1].X + 3 : 0;
            float hi = dragPoint < curve.Count - 1 ? curve[dragPoint + 1].X - 3 : 255;
            if (dragPoint == 0) hi = Math.Min(hi, 250);
            if (dragPoint == curve.Count - 1) lo = Math.Max(lo, 5);
            c.X = Math.Max(lo, Math.Min(hi, c.X));
            curve[dragPoint] = new PointF((float)Math.Round(c.X), (float)Math.Round(c.Y));
            Push();
        }

        // ---------- niveles ----------
        float MidFrac { get { return (float)Math.Pow(0.5, adj.Gamma); } }

        float[] LevelXs(Rectangle bar)
        {
            float bx = bar.X + adj.Black / 255f * bar.Width, wx = bar.X + adj.White / 255f * bar.Width;
            return new[] { bx, bx + (wx - bx) * MidFrac, wx };
        }

        void PaintLevels(Graphics g, Rectangle bar)
        {
            var gr = new Rectangle(bar.X, bar.Y, bar.Width, Theme.S(8));
            using (var b = new LinearGradientBrush(new Rectangle(gr.X - 1, gr.Y, gr.Width + 2, gr.Height), Color.Black, Color.White, 0f)) g.FillRectangle(b, gr);
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, gr);
            var xs = LevelXs(bar);
            Color[] fills = { Color.FromArgb(20, 20, 20), Color.FromArgb(128, 128, 128), Color.White };
            float ty = gr.Bottom + Theme.SF(2), tw = Theme.SF(7), th = Theme.SF(11);
            for (int i = 0; i < 3; i++)
            {
                var tri = new[] { new PointF(xs[i], ty), new PointF(xs[i] - tw, ty + th), new PointF(xs[i] + tw, ty + th) };
                using (var b = new SolidBrush(fills[i])) g.FillPolygon(b, tri);
                using (var p = new Pen(dragLevel == i ? Theme.Accent : Color.FromArgb(160, 160, 160), dragLevel == i ? 1.6f : 1f)) g.DrawPolygon(p, tri);
            }
        }

        void DragLevelTo(int x)
        {
            float v = (x - levelsBar.X) / (float)Math.Max(1, levelsBar.Width) * 255f;
            if (dragLevel == 0) adj.Black = (int)Math.Max(0, Math.Min(adj.White - 10, Math.Round(v)));
            else if (dragLevel == 2) adj.White = (int)Math.Min(255, Math.Max(adj.Black + 10, Math.Round(v)));
            else
            {
                float bx = adj.Black, wx = adj.White;
                float f = Math.Max(0.03f, Math.Min(0.97f, (v - bx) / Math.Max(1, wx - bx)));
                adj.Gamma = (float)Math.Round(Math.Max(0.2, Math.Min(5, Math.Log(f) / Math.Log(0.5))), 2);
            }
            Push();
        }

        // ---------- ratón ----------
        Hot HitAt(Point p) { foreach (var h in hots) if (h.R.Contains(p) && h.R.Bottom <= Height) return h; return null; }

        void SlideTo(int i, int x)
        {
            var d = Sliders[i];
            var r = sliderRects[i];
            float f = Math.Max(0, Math.Min(1, (x - r.X) / (float)Math.Max(1, r.Width)));
            float v = (float)Math.Round(d.Min + f * (d.Max - d.Min));
            if (d.Min < 0 && Math.Abs(v) <= 2) v = 0; // se pega al cero
            if (d.Get(adj) == v) return;
            d.Set(adj, v);
            Push();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left || canvas.Image == null) return;
            if (e.Y < Height - FooterH)
            {
                for (int i = 0; i < Sliders.Length; i++)
                    if (Rectangle.Inflate(sliderRects[i], Theme.S(8), Theme.S(4)).Contains(e.Location))
                    {
                        if (e.Clicks == 2) { Sliders[i].Set(adj, 0); Push(); return; }
                        dragSlider = i; SlideTo(i, e.X); return;
                    }
                if (curveBox.Contains(e.Location))
                {
                    int pi = PointAt(e.Location, curveBox);
                    var curve = adj.Curves[curveCh];
                    if (pi >= 0 && e.Clicks == 2 && pi > 0 && pi < curve.Count - 1) { curve.RemoveAt(pi); Push(); return; }
                    if (pi < 0)
                    {
                        var c = ScreenToCurve(e.Location, curveBox);
                        int at = curve.FindIndex(q => q.X > c.X);
                        if (at <= 0) return;
                        if (c.X - curve[at - 1].X < 4 || curve[at].X - c.X < 4) return;
                        curve.Insert(at, c);
                        pi = at;
                    }
                    dragPoint = pi; DragPointTo(e.Location);
                    return;
                }
                if (Rectangle.Inflate(levelsBar, Theme.S(6), Theme.S(2)).Contains(e.Location))
                {
                    var xs = LevelXs(levelsBar);
                    int best = 0; float bd = float.MaxValue;
                    for (int i = 0; i < 3; i++) { float d = Math.Abs(xs[i] - e.X); if (d < bd || (d == bd && i == 1)) { bd = d; best = i; } }
                    if (e.Clicks == 2) { adj.Black = 0; adj.White = 255; adj.Gamma = 1f; Push(); return; }
                    dragLevel = best; DragLevelTo(e.X);
                    return;
                }
            }
            var h = HitAt(e.Location);
            if (h != null && (h.Enabled == null || h.Enabled()))
            {
                pressed = h;
                if (h.Hold) canvas.ShowOriginal = true;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragSlider >= 0) { SlideTo(dragSlider, e.X); return; }
            if (dragPoint >= 0) { DragPointTo(e.Location); return; }
            if (dragLevel >= 0) { DragLevelTo(e.X); return; }
            var h = HitAt(e.Location);
            if (h != hover)
            {
                hover = h; Invalidate();
                tip.SetToolTip(this, h != null ? h.Tip : null);
            }
            bool over = h != null && (h.Enabled == null || h.Enabled());
            bool tracks = sliderRects.Any(r => Rectangle.Inflate(r, Theme.S(8), Theme.S(4)).Contains(e.Location)) || curveBox.Contains(e.Location) || levelsBar.Contains(e.Location);
            Cursor = over || tracks ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragPoint >= 0)
            {
                var curve = adj.Curves[curveCh];
                if (dragOut && dragPoint > 0 && dragPoint < curve.Count - 1) curve.RemoveAt(dragPoint);
                dragPoint = -1; dragOut = false; Push();
                return;
            }
            if (dragSlider >= 0 || dragLevel >= 0) { dragSlider = -1; dragLevel = -1; adj = canvas.PendingAdjust; Invalidate(); return; }
            var p = pressed; pressed = null;
            if (canvas.ShowOriginal) canvas.ShowOriginal = false;
            var h = HitAt(e.Location);
            if (p != null && h != null && p.R == h.R && h.A != null && (h.Enabled == null || h.Enabled())) h.A();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = null; Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int max = Math.Max(0, contentH - (Height - FooterH));
            scroll = Math.Max(0, Math.Min(max, scroll - Math.Sign(e.Delta) * Theme.S(60)));
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int max = Math.Max(0, contentH - (Height - FooterH));
            if (scroll > max) scroll = max;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) { adj = canvas.PendingAdjust; adjVer++; }
        }

        public void TestScroll(int y) { scroll = y; Invalidate(); }

        // para las pruebas: arrastra el deslizador i hasta la fracción f, y añade un punto a la curva en (x, y) de 0…255
        public void TestSlide(int i, float f)
        {
            var r = sliderRects[i];
            int x0 = r.X + r.Width / 2, x1 = r.X + (int)(r.Width * f);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x0, r.Y + r.Height / 2, 0));
            OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, x1, r.Y + r.Height / 2, 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x1, r.Y + r.Height / 2, 0));
        }

        public void TestCurvePoint(float x, float y, float toY)
        {
            var a = CurveToScreen(new PointF(x, y), curveBox);
            var b = CurveToScreen(new PointF(x, toY), curveBox);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, (int)a.X, (int)a.Y, 0));
            OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, (int)b.X, (int)b.Y, 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, (int)b.X, (int)b.Y, 0));
        }

        public Adjust TestAdjust { get { return adj; } }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { ClearThumbs(); tip.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // Cambiar el tamaño en píxeles
    class ResizeForm : Form
    {
        public int NewWidth { get { return (int)nudW.Value; } }
        public int NewHeight { get { return (int)nudH.Value; } }

        readonly NumericUpDown nudW = new NumericUpDown(), nudH = new NumericUpDown(), nudPct = new NumericUpDown();
        readonly CheckBox chkKeep = new DarkCheck();
        readonly ComboBox cbPreset = new DarkComboBox();
        readonly Label lblInfo = new Label();
        readonly int w0, h0;
        bool updating;

        static readonly string[] PresetNames = { "Personalizado", "Para correo (1600 px)", "Para web (1920 px)", "Para redes (1080 px)", "Mitad (50 %)", "Un cuarto (25 %)" };

        public ResizeForm(int width, int height)
        {
            w0 = width; h0 = height;
            Text = "Cambiar tamaño";
            Icon = Program.AppIcon;
            BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.UI;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(400), Theme.S(300));

            int L = Theme.S(20), y = Theme.S(18), W = ClientSize.Width - 2 * L;
            var cur = new Label { Text = "Ahora: " + width + " × " + height + " px", AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(L, y) };
            Controls.Add(cur);
            y += Theme.S(30);
            cbPreset.Items.AddRange(PresetNames);
            cbPreset.SetBounds(L, y, W, Theme.S(30));
            Controls.Add(cbPreset);
            y += Theme.S(44);

            int fw = Theme.S(110);
            AddLabel("Ancho", L, y);
            AddNum(nudW, L + Theme.S(70), y, fw); AddLabel("px", L + Theme.S(70) + fw + Theme.S(8), y);
            y += Theme.S(38);
            AddLabel("Alto", L, y);
            AddNum(nudH, L + Theme.S(70), y, fw); AddLabel("px", L + Theme.S(70) + fw + Theme.S(8), y);
            AddLabel("Escala", L + Theme.S(240), y - Theme.S(38));
            AddNum(nudPct, L + Theme.S(240), y - Theme.S(14), Theme.S(90));
            AddLabel("%", L + Theme.S(240) + Theme.S(98), y - Theme.S(14));
            y += Theme.S(40);
            chkKeep.Text = "Mantener la proporción";
            chkKeep.Checked = true;
            chkKeep.SetBounds(L, y, W, Theme.S(26));
            Controls.Add(chkKeep);
            y += Theme.S(32);
            lblInfo.SetBounds(L, y, W, Theme.S(36));
            lblInfo.ForeColor = Theme.TextDim;
            Controls.Add(lblInfo);

            nudW.Minimum = 1; nudW.Maximum = 40000; nudW.Value = width;
            nudH.Minimum = 1; nudH.Maximum = 40000; nudH.Value = height;
            nudPct.Minimum = 1; nudPct.Maximum = 400; nudPct.Value = 100;

            var ok = Theme.MakeButton("Cambiar tamaño", true);
            var cancel = Theme.MakeButton("Cancelar", false);
            int by = ClientSize.Height - Theme.S(54), bw = Theme.S(140);
            ok.SetBounds(ClientSize.Width - L - bw, by, bw, Theme.S(36));
            cancel.SetBounds(ok.Left - Theme.S(8) - Theme.S(110), by, Theme.S(110), Theme.S(36));
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;

            cbPreset.SelectedIndex = 0;
            cbPreset.SelectedIndexChanged += (s, e) => ApplyPreset();
            nudW.ValueChanged += (s, e) => Changed(0);
            nudH.ValueChanged += (s, e) => Changed(1);
            nudPct.ValueChanged += (s, e) => Changed(2);
            chkKeep.CheckedChanged += (s, e) => { if (chkKeep.Checked) Changed(0); };
            UpdateInfo();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }

        void AddLabel(string t, int x, int y)
        {
            Controls.Add(new Label { Text = t, AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(x, y + Theme.S(6)) });
        }

        void AddNum(NumericUpDown n, int x, int y, int w)
        {
            n.TextAlign = HorizontalAlignment.Right;
            var f = new NumField(n);
            f.SetBounds(x, y, w, Theme.S(30));
            Controls.Add(f);
        }

        void ApplyPreset()
        {
            int i = cbPreset.SelectedIndex;
            if (i <= 0) return;
            float s;
            if (i == 4) s = 0.5f;
            else if (i == 5) s = 0.25f;
            else
            {
                int side = i == 1 ? 1600 : i == 2 ? 1920 : 1080;
                s = (float)side / Math.Max(w0, h0);
            }
            Set(Math.Max(1, (int)Math.Round(w0 * s)), Math.Max(1, (int)Math.Round(h0 * s)), true);
        }

        void Set(int w, int h, bool keepPreset)
        {
            updating = true;
            nudW.Value = Math.Max(nudW.Minimum, Math.Min(nudW.Maximum, w));
            nudH.Value = Math.Max(nudH.Minimum, Math.Min(nudH.Maximum, h));
            nudPct.Value = Math.Max(nudPct.Minimum, Math.Min(nudPct.Maximum, (decimal)Math.Round(100.0 * w / w0)));
            updating = false;
            if (!keepPreset) cbPreset.SelectedIndex = 0;
            UpdateInfo();
        }

        void Changed(int which)
        {
            if (updating) return;
            int w = (int)nudW.Value, h = (int)nudH.Value;
            if (which == 2)
            {
                double s = (double)nudPct.Value / 100.0;
                Set((int)Math.Round(w0 * s), (int)Math.Round(h0 * s), false);
                return;
            }
            if (chkKeep.Checked)
            {
                if (which == 0) h = (int)Math.Round((double)w * h0 / w0);
                else w = (int)Math.Round((double)h * w0 / h0);
            }
            Set(w, h, false);
        }

        void UpdateInfo()
        {
            int w = (int)nudW.Value, h = (int)nudH.Value;
            var es = new CultureInfo("es-ES");
            double wcm = w / 300.0 * 2.54, hcm = h / 300.0 * 2.54;
            string t = "Quedará en " + w + " × " + h + " px · imprime nítida hasta " + wcm.ToString("0.#", es) + " × " + hcm.ToString("0.#", es) + " cm.";
            if (w > w0 || h > h0) t += "\nAl ampliar, la foto no gana detalle.";
            lblInfo.Text = t;
            lblInfo.ForeColor = w > w0 || h > h0 ? Theme.Warn : Theme.TextDim;
        }
    }
}
