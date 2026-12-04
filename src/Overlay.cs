using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VisorFotos
{
    enum OverlayAnchor { BottomCenter, LeftMiddle, RightMiddle, TopLeft }

    // Botón dibujado encima de la foto (barras flotantes de la vista inmersiva y flechas)
    class OverlayItem
    {
        public string Glyph;            // carácter de la fuente de iconos
        public Image Icon, IconOn;      // alternativa al glifo (IconOn: versión para fondo claro)
        public string Text;
        public Func<string> TextFunc;
        public string Tip;
        public Action Click;
        public Func<bool> IsChecked;
        public Func<bool> IsEnabled;
        public Func<Color> Dot;         // punto de color
        public bool Separator;
        public Rectangle Bounds;

        public string CurrentText { get { return TextFunc != null ? TextFunc() : Text; } }
        public bool Checked { get { return IsChecked != null && IsChecked(); } }
        public bool Enabled { get { return IsEnabled == null || IsEnabled(); } }
        public bool HasIcon { get { return Glyph != null || Icon != null || Dot != null; } }
    }

    class OverlayBar
    {
        public readonly List<OverlayItem> Items = new List<OverlayItem>();
        public OverlayAnchor Anchor;
        public int Margin;              // distancia al borde, en píxeles ya escalados
        public bool Round;              // botón circular (flechas)
        public bool IsLabel;            // texto sin fondo (nombre de la foto)
        public bool HoverOnly;          // solo cuando el ratón está sobre la foto
        public bool AutoHide = true;    // se oculta con el resto si no se mueve el ratón
        public Func<bool> When;
        public Rectangle Bounds;

        public OverlayItem Add(OverlayItem it) { Items.Add(it); return it; }
        public void Sep() { Items.Add(new OverlayItem { Separator = true }); }
    }

    partial class ImageCanvas
    {
        public readonly List<OverlayBar> Overlays = new List<OverlayBar>();
        public bool AutoHideOverlays;
        public bool ForceShowOverlays;   // para las capturas de prueba
        public int FitMargin;
        public bool PhotoShadow;

        bool overlaysHidden, mouseInside;
        int lastMove;
        OverlayItem hoverItem, pressItem;
        readonly Timer hideTimer = new Timer();
        readonly ToolTip tip = new ToolTip();
        Font glyphFont;

        void InitOverlays()
        {
            hideTimer.Interval = 250;
            hideTimer.Tick += (s, e) =>
            {
                if (!AutoHideOverlays || overlaysHidden || ForceShowOverlays) return;
                if (hoverItem != null || current != null || panning || editor != null) return;
                if (unchecked(Environment.TickCount - lastMove) < 2500) return;
                overlaysHidden = true;
                Invalidate();
            };
            hideTimer.Start();
            tip.InitialDelay = 500;
            lastMove = Environment.TickCount;
        }

        void ApplyCursor()
        {
            switch (tool)
            {
                case Tool.Pan: Cursor = Cursors.Default; break;
                case Tool.Text: Cursor = Cursors.IBeam; break;
                default: Cursor = Cursors.Cross; break;
            }
            if (CropActive) Cursor = Cursors.Default;
        }

        public void ShowOverlaysNow()
        {
            lastMove = Environment.TickCount;
            if (overlaysHidden) { overlaysHidden = false; Invalidate(); }
        }

        bool BarVisible(OverlayBar b)
        {
            if (b.When != null && !b.When()) return false;
            if (CropActive) return false; // al recortar solo se ve la barra de recorte
            if (ForceShowOverlays) return true;
            if (b.AutoHide && AutoHideOverlays && overlaysHidden) return false;
            if (b.HoverOnly && !mouseInside) return false;
            return true;
        }

        Font GlyphFont
        {
            get
            {
                if (glyphFont == null) glyphFont = new Font(Theme.IconFont, Theme.SF(15), GraphicsUnit.Pixel);
                return glyphFont;
            }
        }

        // ---------- disposición ----------
        void LayoutBar(Graphics g, OverlayBar b)
        {
            int pad = Theme.S(5), h = Theme.S(36), gap = Theme.S(2);
            if (b.IsLabel)
            {
                int y0 = b.Margin, w = 0;
                foreach (var it in b.Items)
                {
                    var f = it == b.Items[0] ? Theme.UIBold : Theme.UISmall;
                    var sz = TextRenderer.MeasureText(g, it.CurrentText ?? "", f);
                    it.Bounds = new Rectangle(b.Margin, y0, sz.Width, sz.Height);
                    y0 += sz.Height; w = Math.Max(w, sz.Width);
                }
                b.Bounds = new Rectangle(b.Margin, b.Margin, w, y0 - b.Margin);
                return;
            }
            if (b.Round)
            {
                int d = Theme.S(44);
                int x = b.Anchor == OverlayAnchor.LeftMiddle ? b.Margin : Width - b.Margin - d;
                b.Bounds = new Rectangle(x, (Height - d) / 2, d, d);
                foreach (var it in b.Items) it.Bounds = b.Bounds;
                return;
            }
            var widths = new List<int>();
            int total = 0;
            foreach (var it in b.Items)
            {
                int w;
                if (it.Separator) w = Theme.S(9);
                else if (it.Dot != null && it.CurrentText == null) w = Theme.S(24);
                else
                {
                    string t = it.CurrentText;
                    w = it.HasIcon ? h : 0;
                    if (!string.IsNullOrEmpty(t))
                        w += TextRenderer.MeasureText(g, t, Theme.UI).Width + (it.HasIcon ? Theme.S(6) : Theme.S(14));
                    w = Math.Max(w, h);
                }
                widths.Add(w); total += w + gap;
            }
            total -= gap;
            int bw = total + 2 * pad, bh = h + 2 * pad;
            int bx, by;
            switch (b.Anchor)
            {
                case OverlayAnchor.LeftMiddle: bx = b.Margin; by = (Height - bh) / 2; break;
                case OverlayAnchor.RightMiddle: bx = Width - b.Margin - bw; by = (Height - bh) / 2; break;
                case OverlayAnchor.TopLeft: bx = b.Margin; by = b.Margin; break;
                default: bx = (Width - bw) / 2; by = Height - b.Margin - bh; break;
            }
            b.Bounds = new Rectangle(bx, by, bw, bh);
            int cx = bx + pad;
            for (int i = 0; i < b.Items.Count; i++)
            {
                b.Items[i].Bounds = new Rectangle(cx, by + pad, widths[i], h);
                cx += widths[i] + gap;
            }
        }

        // ---------- dibujo ----------
        void PaintShadow(Graphics g, float w, float h)
        {
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float step = Theme.SF(2f);
            for (int i = 6; i >= 1; i--)
            {
                var r = new RectangleF(offset.X - i * step, offset.Y - i * step + Theme.SF(4), w + 2 * i * step, h + 2 * i * step);
                using (var path = Theme.RoundRect(r, i * step))
                using (var b = new SolidBrush(Color.FromArgb(16, 0, 0, 0))) g.FillPath(b, path);
            }
            g.Restore(st);
        }

        void PaintOverlays(Graphics g)
        {
            if (Overlays.Count == 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            foreach (var b in Overlays)
            {
                if (!BarVisible(b)) continue;
                LayoutBar(g, b);
                if (b.IsLabel) { PaintLabel(g, b); continue; }
                using (var bg = new SolidBrush(Color.FromArgb(205, 30, 32, 36)))
                using (var border = new Pen(Color.FromArgb(34, 255, 255, 255)))
                {
                    if (b.Round)
                    {
                        g.FillEllipse(bg, b.Bounds);
                        g.DrawEllipse(border, b.Bounds);
                    }
                    else
                    {
                        using (var path = Theme.RoundRect(b.Bounds, Theme.SF(13)))
                        {
                            g.FillPath(bg, path);
                            g.DrawPath(border, path);
                        }
                    }
                }
                foreach (var it in b.Items) PaintItem(g, b, it);
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        void PaintLabel(Graphics g, OverlayBar b)
        {
            for (int i = 0; i < b.Items.Count; i++)
            {
                var it = b.Items[i];
                var f = i == 0 ? Theme.UIBold : Theme.UISmall;
                var r = it.Bounds;
                r.Offset(1, 1);
                TextRenderer.DrawText(g, it.CurrentText, f, r, Color.FromArgb(10, 10, 10), TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, it.CurrentText, f, it.Bounds, i == 0 ? Color.White : Color.FromArgb(200, 200, 200), TextFormatFlags.NoPrefix);
            }
        }

        void PaintItem(Graphics g, OverlayBar b, OverlayItem it)
        {
            var r = it.Bounds;
            if (it.Separator)
            {
                using (var p = new Pen(Color.FromArgb(46, 255, 255, 255)))
                    g.DrawLine(p, r.X + r.Width / 2, r.Y + Theme.S(8), r.X + r.Width / 2, r.Bottom - Theme.S(8));
                return;
            }
            bool on = it.Checked, enabled = it.Enabled;
            bool hot = enabled && it == hoverItem && it.Click != null;
            if (it.Dot != null && it.CurrentText == null)
            {
                int d = Theme.S(16);
                var dr = new Rectangle(r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
                using (var br = new SolidBrush(it.Dot())) g.FillEllipse(br, dr);
                using (var p = new Pen(Color.FromArgb(90, 255, 255, 255))) g.DrawEllipse(p, dr);
                if (on || hot)
                {
                    var rr = Rectangle.Inflate(dr, Theme.S(3), Theme.S(3));
                    using (var p = new Pen(on ? Color.White : Color.FromArgb(140, 255, 255, 255), Theme.SF(1.6f))) g.DrawEllipse(p, rr);
                }
                return;
            }
            if (on || hot || pressItem == it)
            {
                Color c = on ? Color.FromArgb(240, 242, 244) : Color.FromArgb(pressItem == it ? 70 : 42, 255, 255, 255);
                if (b.Round) using (var br = new SolidBrush(c)) g.FillEllipse(br, r);
                else using (var path = Theme.RoundRect(r, Theme.SF(9))) using (var br = new SolidBrush(c)) g.FillPath(br, path);
            }
            Color fg = !enabled ? Color.FromArgb(95, 255, 255, 255) : on ? Color.FromArgb(17, 17, 17) : Color.FromArgb(238, 238, 238);
            int h = r.Height;
            string text = it.CurrentText;
            int iconW = it.HasIcon ? h : 0;
            if (it.HasIcon && string.IsNullOrEmpty(text)) iconW = r.Width;
            var ir = new Rectangle(r.X, r.Y, iconW, h);
            if (it.Glyph != null)
            {
                using (var br = new SolidBrush(fg))
                using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(it.Glyph, GlyphFont, br, ir, sf);
                }
            }
            else if (it.Icon != null)
            {
                var img = on && it.IconOn != null ? it.IconOn : it.Icon;
                int s = Theme.S(18);
                g.DrawImage(img, new Rectangle(ir.X + (ir.Width - s) / 2, ir.Y + (ir.Height - s) / 2, s, s));
            }
            else if (it.Dot != null)
            {
                int d = Theme.S(14);
                using (var br = new SolidBrush(it.Dot())) g.FillEllipse(br, ir.X + (ir.Width - d) / 2, ir.Y + (ir.Height - d) / 2, d, d);
            }
            if (!string.IsNullOrEmpty(text))
            {
                var tr = it.HasIcon ? new Rectangle(r.X + iconW - Theme.S(4), r.Y, r.Width - iconW + Theme.S(4), h) : r;
                TextRenderer.DrawText(g, text, Theme.UI, tr, fg,
                    (it.HasIcon ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        // ---------- ratón ----------
        public OverlayItem OverlayHit(Point p)
        {
            for (int i = Overlays.Count - 1; i >= 0; i--)
            {
                var b = Overlays[i];
                if (b.IsLabel || !BarVisible(b) || !b.Bounds.Contains(p)) continue;
                foreach (var it in b.Items)
                    if (!it.Separator && it.Click != null && it.Bounds.Contains(p)) return it;
                return new OverlayItem(); // fondo de la barra: no dibuja debajo
            }
            return null;
        }

        bool OverlayMouseMove(MouseEventArgs e)
        {
            lastMove = Environment.TickCount;
            if (overlaysHidden) { overlaysHidden = false; Invalidate(); }
            if (panning || current != null || erasing || pressItem != null) return pressItem != null;
            var hit = OverlayHit(e.Location);
            if (hit != null && hit.Click == null) hit = null;
            if (hit != hoverItem)
            {
                hoverItem = hit;
                if (hit != null && hit.Tip != null) tip.SetToolTip(this, hit.Tip); else tip.SetToolTip(this, null);
                Invalidate();
            }
            if (OverlayHit(e.Location) != null) { Cursor = hit != null ? Cursors.Hand : Cursors.Default; return true; }
            ApplyCursor();
            return false;
        }

        bool OverlayMouseDown(MouseEventArgs e)
        {
            var hit = OverlayHit(e.Location);
            if (hit == null) return false;
            if (editor != null) CommitText();
            Focus();
            if (e.Button == MouseButtons.Left && hit.Click != null && hit.Enabled) { pressItem = hit; Invalidate(); }
            return true;
        }

        bool OverlayMouseUp(MouseEventArgs e)
        {
            if (pressItem == null) return false;
            var it = pressItem;
            pressItem = null;
            Invalidate();
            if (it.Bounds.Contains(e.Location) && it.Enabled) it.Click();
            return true;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            mouseInside = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            mouseInside = false;
            hoverItem = null;
            tip.SetToolTip(this, null);
            Invalidate();
        }
    }
}
