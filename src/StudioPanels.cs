using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VisorFotos
{
    // Panel derecho de la vista Estudio: color, grosor, deshacer e información de la foto
    class StudioSide : Control
    {
        public Color[] Colors;
        public Func<Color> GetColor;
        public Action<Color> SetColor;
        public Action MoreColors;
        public float[] Widths;
        public Func<float> GetWidth;
        public Action<float> SetWidth;
        public Action Undo, Redo, ClearAll;
        public Func<bool> CanUndo, CanRedo;
        public List<KeyValuePair<string, string>> Info = new List<KeyValuePair<string, string>>();

        class Hot { public Rectangle R; public Action A; public Func<bool> Enabled; }
        readonly List<Hot> hots = new List<Hot>();
        Hot hover;
        Rectangle slider;
        bool dragging;

        public StudioSide()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Width = Theme.S(236);
        }

        int Pad { get { return Theme.S(16); } }

        void Title(Graphics g, string text, ref int y)
        {
            TextRenderer.DrawText(g, text.ToUpperInvariant(), Theme.UISmall, new Point(Pad - Theme.S(2), y), Theme.TextDim, TextFormatFlags.NoPrefix);
            y += Theme.S(22);
        }

        void Button(Graphics g, Rectangle r, string glyph, string text, Action a, Func<bool> enabled)
        {
            var h = new Hot { R = r, A = a, Enabled = enabled };
            hots.Add(h);
            bool en = enabled == null || enabled();
            bool hot = en && hover != null && hover.R == r;
            using (var path = Theme.RoundRect(r, Theme.SF(6)))
            using (var b = new SolidBrush(hot ? Theme.Hover : Theme.Panel)) g.FillPath(b, path);
            Color fg = en ? Theme.Text : Color.FromArgb(105, 105, 105);
            int gx = r.X + Theme.S(8);
            if (glyph != null)
            {
                using (var img = Theme.Glyph(glyph, Theme.S(16), fg))
                    g.DrawImage(img, text == null ? r.X + (r.Width - img.Width) / 2 : gx, r.Y + (r.Height - img.Height) / 2);
                gx += Theme.S(22);
            }
            if (text != null)
                TextRenderer.DrawText(g, text, Theme.UI, new Rectangle(gx, r.Y, r.Right - gx, r.Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, 0, 0, Height);
            hots.Clear();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int y = Theme.S(14), inner = Width - 2 * Pad;

            // Color
            Title(g, "Color", ref y);
            int cols = 6, d = Theme.S(24);
            int gapX = (inner - cols * d) / (cols - 1);
            Color cur = GetColor != null ? GetColor() : Color.Red;
            int n = Colors.Length + 1;
            for (int i = 0; i < n; i++)
            {
                int cx = Pad + (i % cols) * (d + gapX), cy = y + (i / cols) * (d + Theme.S(10));
                var r = new Rectangle(cx, cy, d, d);
                if (i < Colors.Length)
                {
                    var c = Colors[i];
                    hots.Add(new Hot { R = r, A = () => SetColor(c) });
                    using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
                    using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawEllipse(pen, r);
                    if (c.ToArgb() == cur.ToArgb())
                        using (var pen = new Pen(Theme.Accent, Theme.SF(2))) g.DrawEllipse(pen, Rectangle.Inflate(r, Theme.S(4), Theme.S(4)));
                }
                else
                {
                    hots.Add(new Hot { R = r, A = MoreColors });
                    bool hot = hover != null && hover.R == r;
                    using (var b = new SolidBrush(hot ? Theme.Hover : Theme.Panel)) g.FillEllipse(b, r);
                    TextRenderer.DrawText(g, "+", Theme.UIBold, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
            y += ((n + cols - 1) / cols) * (d + Theme.S(10)) + Theme.S(12);

            // Grosor
            float w = GetWidth != null ? GetWidth() : 4f;
            Title(g, "Grosor · " + w + " px", ref y);
            int idx = Array.IndexOf(Widths, w); if (idx < 0) idx = 3;
            slider = new Rectangle(Pad, y, inner, Theme.S(20));
            int ty = slider.Y + slider.Height / 2;
            float frac = (float)idx / (Widths.Length - 1);
            using (var b = new SolidBrush(Theme.Border)) g.FillRectangle(b, slider.X, ty - Theme.S(2), slider.Width, Theme.S(4));
            using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, slider.X, ty - Theme.S(2), slider.Width * frac, Theme.S(4));
            int kx = slider.X + (int)(slider.Width * frac);
            using (var b = new SolidBrush(Color.FromArgb(240, 242, 245))) g.FillEllipse(b, kx - Theme.S(7), ty - Theme.S(7), Theme.S(14), Theme.S(14));
            y += Theme.S(34);

            // Deshacer / rehacer
            int half = (inner - Theme.S(8)) / 2, bh = Theme.S(32);
            Button(g, new Rectangle(Pad, y, half, bh), "", "Deshacer", Undo, CanUndo);
            Button(g, new Rectangle(Pad + half + Theme.S(8), y, half, bh), "", "Rehacer", Redo, CanRedo);
            y += bh + Theme.S(8);
            Button(g, new Rectangle(Pad, y, inner, bh), "", "Borrar anotaciones", ClearAll, CanUndo);
            y += bh + Theme.S(22);

            // Información
            Title(g, "Información", ref y);
            foreach (var kv in Info)
            {
                var lr = new Rectangle(Pad, y, inner, Theme.S(22));
                TextRenderer.DrawText(g, kv.Key, Theme.UI, lr, Theme.TextDim, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                var vr = new Rectangle(Pad + Theme.S(92), y, inner - Theme.S(92), Theme.S(22));
                TextRenderer.DrawText(g, kv.Value, Theme.UI, vr, Theme.Text, TextFormatFlags.Right | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                y += Theme.S(24);
            }
        }

        Hot HitAt(Point p)
        {
            foreach (var h in hots) if (h.R.Contains(p)) return h;
            return null;
        }

        void SlideTo(int x)
        {
            float frac = Math.Max(0, Math.Min(1, (x - slider.X) / (float)Math.Max(1, slider.Width)));
            int idx = (int)Math.Round(frac * (Widths.Length - 1));
            if (SetWidth != null && Widths[idx] != GetWidth()) { SetWidth(Widths[idx]); Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (Rectangle.Inflate(slider, 0, Theme.S(6)).Contains(e.Location)) { dragging = true; SlideTo(e.X); return; }
            var h = HitAt(e.Location);
            if (h != null && h.A != null && (h.Enabled == null || h.Enabled())) { h.A(); Invalidate(); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) { SlideTo(e.X); return; }
            var h = HitAt(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            bool en = h != null && (h.Enabled == null || h.Enabled());
            Cursor = en || slider.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = null; Invalidate(); }
    }

    // Tira de miniaturas de las fotos de la carpeta
    class Filmstrip : Control
    {
        List<string> files = new List<string>();
        int index = -1, scroll, hoverIdx = -1;
        public Action<int> Pick;

        public Filmstrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(24, 26, 30);
            Height = Theme.S(92);
            ShellThumbs.Ready += OnThumbReady;
        }

        void OnThumbReady()
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(new Action(Invalidate)); } catch { }
        }

        int Pad { get { return Theme.S(10); } }
        int ThumbH { get { return Height - 2 * Pad - Theme.S(4); } }
        int ThumbW { get { return (int)(ThumbH * 1.5f); } }
        int Gap { get { return Theme.S(8); } }
        int CountW { get { return Theme.S(90); } }
        int StripW { get { return Width - CountW; } }
        int ContentW { get { return files.Count * (ThumbW + Gap) - Gap + 2 * Pad; } }

        public void SetFiles(List<string> list, int idx)
        {
            bool same = list == files || (list.Count == files.Count && list.Count > 0 && files.Count > 0 && list[0] == files[0]);
            files = list;
            index = idx;
            if (!same) scroll = 0;
            CenterCurrent();
            Invalidate();
        }

        void CenterCurrent()
        {
            if (index < 0) return;
            int x = Pad + index * (ThumbW + Gap);
            scroll = x + ThumbW / 2 - StripW / 2;
            ClampScroll();
        }

        void ClampScroll() { scroll = Math.Max(0, Math.Min(Math.Max(0, ContentW - StripW), scroll)); }

        protected override void OnResize(EventArgs e) { base.OnResize(e); CenterCurrent(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, 0, Width, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            int tw = ThumbW, th = ThumbH, y = Pad + Theme.S(2);
            g.SetClip(new Rectangle(0, 0, StripW, Height));
            int first = Math.Max(0, (scroll - Pad) / (tw + Gap));
            var want = new List<string>();
            for (int i = first; i < files.Count; i++)
            {
                int x = Pad + i * (tw + Gap) - scroll;
                if (x > StripW) break;
                var box = new Rectangle(x, y, tw, th);
                using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, box);
                var bmp = ShellThumbs.Get(files[i]);
                if (bmp != null)
                {
                    float z = Math.Min((float)tw / bmp.Width, (float)th / bmp.Height);
                    int w = (int)(bmp.Width * z), h = (int)(bmp.Height * z);
                    var dr = new Rectangle(x + (tw - w) / 2, y + (th - h) / 2, w, h);
                    g.DrawImage(bmp, dr);
                    if (i != index)
                        using (var b = new SolidBrush(Color.FromArgb(i == hoverIdx ? 0 : 70, 0, 0, 0))) g.FillRectangle(b, dr);
                }
                else want.Add(files[i]);
                if (i == index)
                    using (var p = new Pen(Theme.Accent, Theme.SF(2))) g.DrawRectangle(p, Rectangle.Inflate(box, Theme.S(2), Theme.S(2)));
                else if (i == hoverIdx)
                    using (var p = new Pen(Theme.TextDim)) g.DrawRectangle(p, Rectangle.Inflate(box, 1, 1));
            }
            g.ResetClip();
            if (want.Count > 0) ShellThumbs.Request(want, Theme.S(160));
            string count = files.Count > 0 && index >= 0 ? (index + 1) + " de " + files.Count : "";
            TextRenderer.DrawText(g, count, Theme.UI, new Rectangle(StripW, 0, CountW - Theme.S(12), Height), Theme.TextDim,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        int HitIndex(Point p)
        {
            if (p.X >= StripW) return -1;
            int x = p.X + scroll - Pad;
            if (x < 0) return -1;
            int i = x / (ThumbW + Gap);
            if (x % (ThumbW + Gap) > ThumbW || i >= files.Count) return -1;
            return i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = HitIndex(e.Location);
            if (i != hoverIdx) { hoverIdx = i; Invalidate(); }
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverIdx = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = HitIndex(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && i != index && Pick != null) Pick(i);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            scroll -= e.Delta * (ThumbW + Gap) / 120;
            ClampScroll();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            ShellThumbs.Ready -= OnThumbReady;
            base.Dispose(disposing);
        }
    }

    // Miniaturas de Windows (las mismas que usa el Explorador), en un hilo aparte
    static class ShellThumbs
    {
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly List<string> queue = new List<string>();
        static readonly object sync = new object();
        static Thread worker;
        static int size = 160;
        public static event Action Ready;

        public static Bitmap Get(string path)
        {
            lock (sync) { Bitmap b; return cache.TryGetValue(path, out b) ? b : null; }
        }

        public static void Request(List<string> paths, int px)
        {
            lock (sync)
            {
                size = px;
                queue.Clear();
                foreach (var p in paths) if (!cache.ContainsKey(p) && !failed.Contains(p)) queue.Add(p);
                if (queue.Count == 0) return;
                if (worker == null)
                {
                    worker = new Thread(Work) { IsBackground = true, Name = "Miniaturas" };
                    worker.SetApartmentState(ApartmentState.STA);
                    worker.Start();
                }
                Monitor.Pulse(sync);
            }
        }

        static void Work()
        {
            while (true)
            {
                string p; int px;
                lock (sync)
                {
                    while (queue.Count == 0) Monitor.Wait(sync);
                    p = queue[0]; queue.RemoveAt(0); px = size;
                }
                Bitmap bmp = null;
                try { bmp = Load(p, px); } catch { }
                lock (sync)
                {
                    if (bmp != null)
                    {
                        if (cache.Count > 800) cache.Clear();
                        cache[p] = bmp;
                    }
                    else failed.Add(p);
                }
                var h = Ready; if (h != null) h();
            }
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx, cy; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr h);

        static Bitmap Load(string path, int px)
        {
            if (!File.Exists(path)) return null;
            IShellItemImageFactory f;
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f);
            try
            {
                IntPtr hbm;
                // SIIGBF_BIGGERSIZEOK (1): acepta una miniatura mayor ya calculada
                if (f.GetImage(new SIZE { cx = px, cy = px }, 1, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                try
                {
                    using (var tmp = Image.FromHbitmap(hbm))
                    {
                        float z = Math.Min(1f, Math.Min((float)px / tmp.Width, (float)px / tmp.Height));
                        int w = Math.Max(1, (int)(tmp.Width * z)), h = Math.Max(1, (int)(tmp.Height * z));
                        var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.DrawImage(tmp, 0, 0, w, h);
                        }
                        return bmp;
                    }
                }
                finally { DeleteObject(hbm); }
            }
            finally { Marshal.ReleaseComObject(f); }
        }
    }
}
