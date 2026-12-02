using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VisorFotos
{
    // Controles dibujados a mano para que los diálogos encajen con el tema «Grafito»:
    // esquinas redondeadas, sin los cuadros blancos de las flechas de Windows.

    static class Paint2
    {
        public static Color ParentBack(Control c)
        {
            var p = c.Parent;
            while (p != null && p.BackColor.A < 255) p = p.Parent;
            return p != null ? p.BackColor : Theme.Panel;
        }

        public static void Chevron(Graphics g, PointF center, float size, bool up, Color c, float width)
        {
            float h = size / 2f;
            var pts = up
                ? new[] { new PointF(center.X - h, center.Y + h / 2), new PointF(center.X, center.Y - h / 2), new PointF(center.X + h, center.Y + h / 2) }
                : new[] { new PointF(center.X - h, center.Y - h / 2), new PointF(center.X, center.Y + h / 2), new PointF(center.X + h, center.Y - h / 2) };
            using (var p = new Pen(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, pts);
        }

        public static RectangleF Inset(Rectangle r) { return new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f); }
    }

    // Botón redondeado. Primary = acción principal (azul claro), Ghost = sin relleno, Checked = opción elegida.
    class RoundButton : Button
    {
        public bool Primary, Ghost;
        public Action<Graphics, Rectangle, Color> Glyph; // contenido propio en lugar del texto
        bool hover, down, isChecked;

        public bool Checked { get { return isChecked; } set { if (isChecked != value) { isChecked = value; Invalidate(); } } }

        public RoundButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Input;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Paint2.ParentBack(this))) g.FillRectangle(b, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill, border, text;
            if (!Enabled)
            {
                fill = Primary ? Color.FromArgb(52, 78, 96) : Ghost ? Paint2.ParentBack(this) : Theme.Panel2;
                border = Primary ? fill : Theme.Line;
                text = Color.FromArgb(110, 116, 125);
            }
            else if (Primary)
            {
                fill = down ? Color.FromArgb(60, 160, 220) : hover ? Color.FromArgb(120, 210, 255) : Theme.Accent;
                border = fill; text = Theme.OnAccent;
            }
            else if (isChecked)
            {
                fill = down ? Color.FromArgb(0, 74, 135) : hover ? Color.FromArgb(0, 100, 175) : Color.FromArgb(0, 84, 150);
                border = Color.FromArgb(38, 120, 190); text = Color.White;
            }
            else if (Ghost)
            {
                fill = down ? Theme.Pressed : hover ? Theme.Hover : Paint2.ParentBack(this);
                border = Theme.Border; text = Theme.Text;
            }
            else
            {
                fill = down ? Theme.Pressed : hover ? Theme.Hover : BackColor;
                border = hover ? Color.FromArgb(78, 84, 93) : Theme.Border; text = Theme.Text;
            }

            var r = Paint2.Inset(ClientRectangle);
            using (var path = Theme.RoundRect(r, Theme.SF(5)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(border)) g.DrawPath(p, path);
            }
            if (Focused && ShowFocusCues)
            {
                var fr = new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4);
                using (var path = Theme.RoundRect(fr, Theme.SF(4)))
                using (var p = new Pen(Primary ? Theme.OnAccent : Theme.Accent, 1f)) g.DrawPath(p, path);
            }

            if (Glyph != null) Glyph(g, ClientRectangle, text);
            else
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.HidePrefix);
        }
    }

    // Selector de opciones en una sola pieza (Vertical | Horizontal)
    class Segmented : Control
    {
        readonly string[] items;
        int selected, hover = -1;
        public event EventHandler SelectedIndexChanged;

        public Segmented(params string[] items)
        {
            this.items = items;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Font = Theme.UI;
            AccessibleRole = AccessibleRole.PageTabList;
        }

        // al asignarla desde el código no se lanza el evento
        public int SelectedIndex { get { return selected; } set { if (selected != value) { selected = value; Invalidate(); } } }

        int IndexAt(int x) { return Math.Max(0, Math.Min(items.Length - 1, x * items.Length / Math.Max(1, Width))); }

        void Pick(int i)
        {
            if (i == selected) return;
            selected = i; Invalidate();
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e) { int h = IndexAt(e.X); if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) Pick(IndexAt(e.X)); base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Pick(Math.Max(0, selected - 1));
            else if (e.KeyCode == Keys.Right) Pick(Math.Min(items.Length - 1, selected + 1));
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Paint2.ParentBack(this))) g.FillRectangle(b, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = Paint2.Inset(ClientRectangle);
            using (var path = Theme.RoundRect(r, Theme.SF(6)))
            {
                using (var b = new SolidBrush(Theme.Bg)) g.FillPath(b, path);
                using (var p = new Pen(Focused && ShowFocusCues ? Theme.Accent : Theme.Line)) g.DrawPath(p, path);
            }
            float pad = Theme.SF(3), segW = (r.Width - 2 * pad) / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                var sr = new RectangleF(r.X + pad + i * segW, r.Y + pad, segW, r.Height - 2 * pad);
                if (i == selected)
                    using (var path = Theme.RoundRect(sr, Theme.SF(4)))
                    {
                        using (var b = new SolidBrush(Theme.Input)) g.FillPath(b, path);
                        using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
                    }
                else if (i == hover)
                    using (var path = Theme.RoundRect(sr, Theme.SF(4)))
                    using (var b = new SolidBrush(Color.FromArgb(34, 37, 42))) g.FillPath(b, path);
                Color tc = !Enabled ? Color.FromArgb(110, 116, 125) : i == selected ? Theme.Text : i == hover ? Theme.Text : Theme.TextDim;
                TextRenderer.DrawText(g, items[i], i == selected ? Theme.UIBold : Font, Rectangle.Round(sr), tc,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    // Casilla con un cuadro redondeado; marcada, en el azul de la app
    class DarkCheck : CheckBox
    {
        bool hover;

        public DarkCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            ForeColor = Theme.Text;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            return new Size(Theme.S(26) + t.Width, Math.Max(Theme.S(24), t.Height + Theme.S(4)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Paint2.ParentBack(this))) g.FillRectangle(b, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float bs = Theme.SF(16);
            var box = new RectangleF(0.5f, (Height - bs) / 2f, bs, bs);
            bool on = Checked;
            Color fill = !Enabled ? Theme.Panel2 : on ? (hover ? Color.FromArgb(120, 210, 255) : Theme.Accent) : Theme.Input;
            Color edge = !Enabled ? Theme.Line : on ? fill : hover ? Theme.TextDim : Color.FromArgb(96, 103, 113);
            if (!Enabled && on) fill = Color.FromArgb(52, 78, 96);
            using (var path = Theme.RoundRect(box, Theme.SF(4)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(edge)) g.DrawPath(p, path);
            }
            if (on)
            {
                var pts = new[] {
                    new PointF(box.X + bs * 0.24f, box.Y + bs * 0.52f),
                    new PointF(box.X + bs * 0.42f, box.Y + bs * 0.70f),
                    new PointF(box.X + bs * 0.77f, box.Y + bs * 0.32f) };
                using (var p = new Pen(Enabled ? Theme.OnAccent : Color.FromArgb(130, 140, 150), Theme.SF(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, pts);
            }
            if (Focused && ShowFocusCues)
                using (var path = Theme.RoundRect(new RectangleF(box.X - 2, box.Y - 2, bs + 4, bs + 4), Theme.SF(5)))
                using (var p = new Pen(Theme.Accent)) g.DrawPath(p, path);
            var tr = new Rectangle(Theme.S(26), 0, Width - Theme.S(26), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Enabled ? ForeColor : Color.FromArgb(110, 116, 125),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    // Desplegable oscuro con flecha propia (el de Windows deja un cuadro blanco)
    class DarkComboBox : ComboBox
    {
        bool hover;

        public DarkComboBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Theme.DarkCombo(this);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnDropDownClosed(EventArgs e) { Invalidate(); base.OnDropDownClosed(e); }
        protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Paint2.ParentBack(this))) g.FillRectangle(b, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = Paint2.Inset(ClientRectangle);
            Color fill = !Enabled ? Theme.Panel2 : hover || DroppedDown ? Theme.Hover : Theme.Input;
            Color edge = !Enabled ? Theme.Line : Focused || DroppedDown ? Theme.Accent : hover ? Color.FromArgb(78, 84, 93) : Theme.Border;
            using (var path = Theme.RoundRect(r, Theme.SF(5)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(edge)) g.DrawPath(p, path);
            }
            float aw = Theme.SF(28);
            Color tc = Enabled ? Theme.Text : Color.FromArgb(110, 116, 125);
            Paint2.Chevron(g, new PointF(r.Right - aw / 2, r.Y + r.Height / 2), Theme.SF(9), false, Enabled ? Theme.TextDim : tc, Theme.SF(1.5f));
            string txt = SelectedIndex >= 0 ? GetItemText(SelectedItem) : "";
            var tr = new Rectangle(Theme.S(10), 0, Width - Theme.S(10) - (int)aw, Height);
            TextRenderer.DrawText(g, txt, Font, tr, tc, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    // Caja redondeada alrededor de un NumericUpDown, con las flechas en oscuro
    class NumField : Control
    {
        public readonly NumericUpDown Box;
        readonly Control spin;
        int spinHot = -1; bool spinDown;

        public NumField(NumericUpDown n)
        {
            Box = n;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            n.BorderStyle = BorderStyle.None;
            n.BackColor = Theme.Input; n.ForeColor = Theme.Text;
            Controls.Add(n);
            spin = n.Controls.Count > 0 ? n.Controls[0] : null;
            if (spin != null)
            {
                spin.Paint += PaintSpin;
                spin.Cursor = Cursors.Hand;
                spin.MouseMove += (s, e) => { int h = e.Y < spin.Height / 2 ? 0 : 1; if (h != spinHot) { spinHot = h; spin.Invalidate(); } };
                spin.MouseLeave += (s, e) => { spinHot = -1; spinDown = false; spin.Invalidate(); };
                spin.MouseDown += (s, e) => { spinDown = true; spin.Invalidate(); };
                spin.MouseUp += (s, e) => { spinDown = false; spin.Invalidate(); };
            }
            n.Enter += (s, e) => Invalidate();
            n.Leave += (s, e) => Invalidate();
            n.EnabledChanged += (s, e) => { n.BackColor = n.Enabled ? Theme.Input : Theme.Panel2; Invalidate(); };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int px = Theme.S(4);
            Box.SetBounds(px + Theme.S(2), (Height - Box.Height) / 2, Width - 2 * px - Theme.S(2), Box.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Paint2.ParentBack(this))) g.FillRectangle(b, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = Paint2.Inset(ClientRectangle);
            bool en = Box.Enabled && Enabled;
            Color edge = !en ? Theme.Line : Box.ContainsFocus ? Theme.Accent : Theme.Border;
            using (var path = Theme.RoundRect(r, Theme.SF(5)))
            {
                using (var b = new SolidBrush(en ? Theme.Input : Theme.Panel2)) g.FillPath(b, path);
                using (var p = new Pen(edge)) g.DrawPath(p, path);
            }
        }

        void PaintSpin(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            bool en = Box.Enabled && Enabled;
            int w = spin.Width, h = spin.Height;
            using (var b = new SolidBrush(en ? Theme.Input : Theme.Panel2)) g.FillRectangle(b, 0, 0, w, h);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < 2; i++)
            {
                var hr = new RectangleF(1, i == 0 ? 1 : h / 2f, w - 2, h / 2f - 1);
                if (en && spinHot == i)
                    using (var path = Theme.RoundRect(hr, Theme.SF(3)))
                    using (var b = new SolidBrush(spinDown ? Theme.Pressed : Theme.Hover)) g.FillPath(b, path);
                Color c = !en ? Color.FromArgb(90, 96, 105) : spinHot == i ? Theme.Text : Theme.TextDim;
                Paint2.Chevron(g, new PointF(w / 2f, hr.Y + hr.Height / 2f), Theme.SF(7), i == 0, c, Theme.SF(1.3f));
            }
        }
    }

    // Botón de alineación: una hoja en miniatura con la foto en la posición que pone
    static class AlignGlyph
    {
        public static Action<Graphics, Rectangle, Color> For(int col, int row)
        {
            return (g, r, c) =>
            {
                float pw = Theme.SF(14), ph = Theme.SF(16);
                var page = new RectangleF(r.X + (r.Width - pw) / 2f, r.Y + (r.Height - ph) / 2f, pw, ph);
                using (var p = new Pen(Color.FromArgb(150, c), 1f)) g.DrawRectangle(p, page.X, page.Y, page.Width, page.Height);
                float s = Theme.SF(6), m = Theme.SF(2);
                float x = col == 0 ? page.X + m : col == 1 ? page.X + (pw - s) / 2f : page.Right - m - s;
                float y = row == 0 ? page.Y + m : row == 1 ? page.Y + (ph - s) / 2f : page.Bottom - m - s;
                using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y, s, s);
            };
        }
    }
}
