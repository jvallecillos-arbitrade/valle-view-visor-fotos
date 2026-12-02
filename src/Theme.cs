using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VisorFotos
{
    static class Theme
    {
        // Paleta «Grafito»: grises con un leve tono azulado
        public static readonly Color Bg = Color.FromArgb(27, 29, 33);
        public static readonly Color Panel = Color.FromArgb(37, 40, 45);
        public static readonly Color Panel2 = Color.FromArgb(46, 50, 56);
        public static readonly Color Input = Color.FromArgb(52, 56, 63);
        public static readonly Color Border = Color.FromArgb(62, 67, 75);
        public static readonly Color Line = Color.FromArgb(44, 48, 54);
        public static readonly Color CanvasBg = Color.FromArgb(20, 22, 25);
        public static readonly Color Text = Color.FromArgb(230, 232, 235);
        public static readonly Color TextDim = Color.FromArgb(154, 161, 171);
        public static readonly Color Accent = Color.FromArgb(76, 194, 255);
        public static readonly Color AccentDark = Color.FromArgb(0, 103, 192);
        public static readonly Color OnAccent = Color.FromArgb(10, 26, 36);
        public static readonly Color FileGroup = Color.FromArgb(22, 52, 74);
        public static readonly Color FileGroupBorder = Color.FromArgb(38, 92, 130);
        public static readonly Color Hover = Color.FromArgb(58, 63, 70);
        public static readonly Color Pressed = Color.FromArgb(72, 78, 87);
        public static readonly Color Warn = Color.FromArgb(255, 185, 70);

        public static float Scale = 1f;
        public static Font UI, UISmall, UIBold, UITitle;
        public static string IconFont = "Segoe MDL2 Assets";

        public static void Init()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
            UI = new Font("Segoe UI", 9f);
            UISmall = new Font("Segoe UI", 8f);
            UIBold = new Font("Segoe UI Semibold", 9f);
            UITitle = new Font("Segoe UI Semibold", 10.5f);
            using (var fonts = new InstalledFontCollection())
            {
                foreach (var f in fonts.Families)
                    if (f.Name == "Segoe Fluent Icons") { IconFont = f.Name; break; }
            }
        }

        public static int S(int v) { return (int)Math.Round(v * Scale); }
        public static float SF(float v) { return v * Scale; }

        // Glifo de la fuente de iconos de Windows renderizado como imagen
        public static Bitmap Glyph(string ch, int px, Color c)
        {
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            using (var f = new Font(IconFont, px * 0.78f, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(ch, f, b, new RectangleF(0, 0, px, px), sf);
            }
            return bmp;
        }

        public static Bitmap Swatch(Color c, int px)
        {
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int m = Math.Max(1, px / 8);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, m, m, px - 2 * m - 1, px - 2 * m - 1);
                using (var p = new Pen(Color.FromArgb(200, 255, 255, 255), Math.Max(1f, px / 14f))) g.DrawEllipse(p, m, m, px - 2 * m - 1, px - 2 * m - 1);
            }
            return bmp;
        }

        public static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        public static void DarkTitleBar(IntPtr hwnd)
        {
            try { int v = 1; DwmSetWindowAttribute(hwnd, 20, ref v, 4); } catch { }
        }

        public static void DarkScrollbars(Control c)
        {
            try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { }
        }

        public static void DarkCombo(ComboBox c)
        {
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Input; c.ForeColor = Text;
            c.DrawMode = DrawMode.OwnerDrawFixed;
            c.ItemHeight = S(22);
            c.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                using (var b = new SolidBrush(sel ? AccentDark : Input)) e.Graphics.FillRectangle(b, e.Bounds);
                var r = new Rectangle(e.Bounds.X + S(4), e.Bounds.Y, e.Bounds.Width - S(4), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), c.Font, r, Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
        }

        // Los botones de solo icono toman como nombre accesible el texto de su ayuda emergente
        public static void NameIconButtons(Control root)
        {
            var ts = root as ToolStrip;
            if (ts != null) foreach (ToolStripItem it in ts.Items) NameItem(it);
            foreach (Control c in root.Controls) NameIconButtons(c);
        }

        static void NameItem(ToolStripItem it)
        {
            if (string.IsNullOrEmpty(it.AccessibleName))
            {
                string n = !string.IsNullOrEmpty(it.Text) ? it.Text : it.ToolTipText;
                if (!string.IsNullOrEmpty(n)) it.AccessibleName = n.Replace("&", "");
            }
            var dd = it as ToolStripDropDownItem;
            if (dd != null && dd.HasDropDownItems) foreach (ToolStripItem sub in dd.DropDownItems) NameItem(sub);
        }

        public static Button MakeButton(string text, bool primary)
        {
            var b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.Font = primary ? UIBold : UI;
            b.ForeColor = primary ? Color.Black : Text;
            b.BackColor = primary ? Accent : Input;
            b.FlatAppearance.BorderColor = primary ? Accent : Border;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(120, 210, 255) : Hover;
            b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(60, 160, 220) : Pressed;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }
    }

    class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin { get { return Theme.Panel; } }
        public override Color ToolStripGradientMiddle { get { return Theme.Panel; } }
        public override Color ToolStripGradientEnd { get { return Theme.Panel; } }
        public override Color ToolStripBorder { get { return Theme.Panel; } }
        public override Color ToolStripDropDownBackground { get { return Theme.Panel2; } }
        public override Color ToolStripContentPanelGradientBegin { get { return Theme.Panel; } }
        public override Color ToolStripContentPanelGradientEnd { get { return Theme.Panel; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Panel2; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Panel2; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Panel2; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Theme.Hover; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.Pressed; } }
        public override Color MenuItemPressedGradientMiddle { get { return Theme.Pressed; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.Pressed; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
        public override Color StatusStripGradientBegin { get { return Theme.Panel; } }
        public override Color StatusStripGradientEnd { get { return Theme.Panel; } }
        public override Color OverflowButtonGradientBegin { get { return Theme.Panel; } }
        public override Color OverflowButtonGradientMiddle { get { return Theme.Panel; } }
        public override Color OverflowButtonGradientEnd { get { return Theme.Panel; } }
        public override Color CheckBackground { get { return Theme.Pressed; } }
        public override Color CheckSelectedBackground { get { return Theme.Pressed; } }
        public override Color CheckPressedBackground { get { return Theme.Pressed; } }
        public override Color ButtonSelectedHighlight { get { return Theme.Hover; } }
        public override Color ButtonSelectedBorder { get { return Theme.Hover; } }
        public override Color ButtonCheckedHighlight { get { return Theme.Pressed; } }
        public override Color ButtonPressedHighlight { get { return Theme.Pressed; } }
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Color.FromArgb(105, 105, 105) : IsPrimary(e.Item) ? Theme.OnAccent : Theme.Text;
            base.OnRenderItemText(e);
        }

        public static bool IsPrimary(ToolStripItem item) { return (item.Tag as string) == "primary"; }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.TextDim;
            base.OnRenderArrow(e);
        }

        void PaintBg(Graphics g, ToolStripItem item, bool isChecked)
        {
            if (!item.Enabled) return;
            Color c = Color.Empty;
            if (IsPrimary(item))
            {
                c = item.Pressed ? Color.FromArgb(60, 160, 220) : item.Selected ? Color.FromArgb(125, 212, 255) : Theme.Accent;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pp = Theme.RoundRect(new RectangleF(1, 1, item.Width - 2, item.Height - 2), Theme.SF(5)))
                using (var bb = new SolidBrush(c)) g.FillPath(bb, pp);
                g.SmoothingMode = SmoothingMode.None;
                return;
            }
            if (item.Pressed) c = Theme.Pressed;
            else if (isChecked) c = Color.FromArgb(0, 84, 150);
            else if (item.Selected) c = Theme.Hover;
            if (isChecked && item.Selected) c = Color.FromArgb(0, 100, 175);
            if (c == Color.Empty) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, item.Width - 2, item.Height - 2);
            using (var p = Theme.RoundRect(r, Theme.SF(4)))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
            g.SmoothingMode = SmoothingMode.None;
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var btn = e.Item as ToolStripButton;
            PaintBg(e.Graphics, e.Item, btn != null && btn.Checked);
        }

        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
        {
            PaintBg(e.Graphics, e.Item, false);
        }

        protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e)
        {
            PaintBg(e.Graphics, e.Item, false);
            var sb = (ToolStripSplitButton)e.Item;
            DrawArrow(new ToolStripArrowRenderEventArgs(e.Graphics, sb, sb.DropDownButtonBounds, Theme.TextDim, ArrowDirection.Down));
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var r = e.Item.ContentRectangle;
            using (var p = new Pen(Theme.Border))
            {
                if (e.Vertical)
                {
                    int x = r.Width / 2;
                    e.Graphics.DrawLine(p, x, r.Top + Theme.S(6), x, r.Bottom - Theme.S(6));
                }
                else
                {
                    int y = r.Height / 2;
                    e.Graphics.DrawLine(p, r.Left + Theme.S(4), y, r.Right - Theme.S(4), y);
                }
            }
        }
    }

    // Barra con los botones agrupados en bloques redondeados (los separadores marcan los grupos).
    // El grupo que contiene un elemento con Tag "file" o "primary" se destaca.
    class GroupRenderer : DarkRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(e.ToolStrip.BackColor)) g.FillRectangle(b, e.AffectedBounds);
            var groups = new List<List<ToolStripItem>>();
            var cur = new List<ToolStripItem>();
            foreach (ToolStripItem it in e.ToolStrip.Items)
            {
                if (!it.Visible || it.Placement != ToolStripItemPlacement.Main) continue;
                string tag = it.Tag as string;
                if (cur.Count > 0 && cur[0].Alignment != it.Alignment) { groups.Add(cur); cur = new List<ToolStripItem>(); }
                if (it is ToolStripSeparator || tag == "nogroup")
                {
                    if (cur.Count > 0) groups.Add(cur);
                    cur = new List<ToolStripItem>();
                    continue;
                }
                cur.Add(it);
            }
            if (cur.Count > 0) groups.Add(cur);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var grp in groups)
            {
                Rectangle u = grp[0].Bounds;
                bool file = false;
                foreach (var it in grp)
                {
                    u = Rectangle.Union(u, it.Bounds);
                    string tag = it.Tag as string;
                    if (tag == "file" || tag == "primary") file = true;
                }
                var r = new RectangleF(u.X - Theme.SF(3), u.Y - Theme.SF(3), u.Width + Theme.SF(6), u.Height + Theme.SF(6));
                using (var path = Theme.RoundRect(r, Theme.SF(8)))
                {
                    using (var b = new SolidBrush(file ? Theme.FileGroup : Theme.Panel)) g.FillPath(b, path);
                    if (file) using (var p = new Pen(Theme.FileGroupBorder)) g.DrawPath(p, path);
                }
            }
            g.SmoothingMode = SmoothingMode.None;
            using (var p = new Pen(Theme.Line))
            {
                var ts = e.ToolStrip;
                if (ts.LayoutStyle == ToolStripLayoutStyle.VerticalStackWithOverflow) g.DrawLine(p, ts.Width - 1, 0, ts.Width - 1, ts.Height);
                else g.DrawLine(p, 0, ts.Height - 1, ts.Width, ts.Height - 1);
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { }
    }

    // Barra de estado con una línea fina arriba
    class StatusRenderer : DarkRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(e.ToolStrip.BackColor)) e.Graphics.FillRectangle(b, e.AffectedBounds);
            using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, e.ToolStrip.Width, 0);
        }
    }
}