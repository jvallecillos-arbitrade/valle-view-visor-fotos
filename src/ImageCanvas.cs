using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace VisorFotos
{
    partial class ImageCanvas : Control
    {
        public Bitmap Image { get; private set; }
        public List<Annot> Annots = new List<Annot>();
        // historial: cada paso guarda la foto y las anotaciones de ese momento (la foto solo cambia al editarla)
        class Snap { public Bitmap Img; public List<Annot> Annots; public int Ver; }
        int ver, savedVer, verCounter; // versión actual y la que está guardada: deshacerlo todo deja la foto sin cambios
        readonly List<Snap> undo = new List<Snap>();
        readonly List<Snap> redo = new List<Snap>();
        // fotos creadas por las ediciones: se liberan cuando ya no están en el historial (la original es de MainForm)
        readonly HashSet<Bitmap> owned = new HashSet<Bitmap>();

        public float Zoom = 1f;
        PointF offset;
        public bool FitMode = true;
        public bool Dirty;
        public string Message;

        Tool tool = Tool.Pan;
        public Color DrawColor = Color.FromArgb(232, 17, 35);
        public float StrokeWidth = 4f;

        public event EventHandler ViewChanged;
        public event EventHandler AnnotsChanged;

        Bitmap cache; float cacheZoom;
        readonly Timer hqTimer = new Timer();

        bool panning; Point panStart; PointF offsetStart;
        Annot current; bool erasing; Annot hover;
        TextBox editor; PointF editorImgPos; float editorImgSize;

        public ImageCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Bg;
            hqTimer.Interval = 140;
            hqTimer.Tick += (s, e) => BuildCache();
            InitOverlays();
        }

        public Tool Tool
        {
            get { return tool; }
            set
            {
                CommitText();
                tool = value; hover = null;
                ApplyCursor();
                Invalidate();
            }
        }

        public bool IsEditingText { get { return editor != null; } }
        public bool CanUndo { get { return undo.Count > 0 || HasPendingAdjust; } }
        public bool CanRedo { get { return redo.Count > 0; } }

        // ---------- imagen ----------
        public void SetImage(Bitmap bmp)
        {
            CommitText();
            EndEditModes();
            Image = bmp;
            Backdrop.Analyze(bmp, out hasAlpha, out darkContent);
            Annots = new List<Annot>();
            undo.Clear(); redo.Clear();
            foreach (var b in owned) if (b != bmp) b.Dispose();
            owned.Clear();
            ver = savedVer = ++verCounter;
            Dirty = false; current = null; hover = null;
            DropCache();
            Fit();
            RaiseAnnots();
        }

        // cambia la foto por una editada (se puede deshacer); las anotaciones se copian y se llevan con «map»
        public void ReplaceImage(Bitmap nb, Func<PointF, PointF> map, float scale, bool refit = true)
        {
            bool sameSize = Image != null && Image.Width == nb.Width && Image.Height == nb.Height;
            CommitText();
            PushUndo();
            owned.Add(nb);
            var list = new List<Annot>();
            foreach (var a in Annots)
            {
                var c = a.Clone();
                if (map != null) c.Transform(map);
                if (scale != 1f) c.ScaleBy(scale);
                list.Add(c);
            }
            Annots = list;
            SwapImage(nb);
            KeepTextsInside();
            Dirty = ver != savedVer;
            if (refit || !sameSize) Fit(); else Invalidate();
            RaiseAnnots();
            RaiseEdit();
        }

        void SwapImage(Bitmap nb)
        {
            Image = nb;
            Backdrop.Analyze(nb, out hasAlpha, out darkContent);
            DropCache();
            DropPreview();
        }

        // el texto sigue horizontal al girar: se mantiene dentro de la foto
        void KeepTextsInside()
        {
            foreach (var a in Annots)
            {
                var t = a as TextAnnot;
                if (t == null) continue;
                var b = t.Bounds;
                float dx = 0, dy = 0;
                if (b.Right > Image.Width) dx = Image.Width - b.Right;
                if (b.Left + dx < 0) dx = -b.Left;
                if (b.Bottom > Image.Height) dy = Image.Height - b.Bottom;
                if (b.Top + dy < 0) dy = -b.Top;
                t.Pos = new PointF(t.Pos.X + dx, t.Pos.Y + dy);
            }
        }

        bool InHistory(Bitmap b)
        {
            foreach (var s in undo) if (s.Img == b) return true;
            foreach (var s in redo) if (s.Img == b) return true;
            return false;
        }

        void Release(Bitmap b)
        {
            if (b == null || b == Image || !owned.Contains(b) || InHistory(b)) return;
            owned.Remove(b);
            b.Dispose();
        }

        // no se guardan más de unas cuantas versiones de la foto, para no llenar la memoria
        void TrimHistory()
        {
            while (undo.Count > 0)
            {
                var seen = new HashSet<Bitmap>();
                long bytes = 0;
                foreach (var s in undo) if (s.Img != null && s.Img != Image && seen.Add(s.Img)) bytes += (long)s.Img.Width * s.Img.Height * 4;
                foreach (var s in redo) if (s.Img != null && s.Img != Image && seen.Add(s.Img)) bytes += (long)s.Img.Width * s.Img.Height * 4;
                if (seen.Count <= 12 && bytes <= 900L * 1024 * 1024) break;
                // se quitan los pasos más antiguos hasta soltar una versión de la foto
                var first = undo[0].Img;
                while (undo.Count > 0 && undo[0].Img == first) undo.RemoveAt(0);
                Release(first);
            }
        }

        public void MarkSaved() { savedVer = ver; Dirty = false; RaiseAnnots(); }

        // transparencia de la imagen actual (para el fondo de cuadros, ver Backdrop)
        bool hasAlpha, darkContent;
        public bool HasTransparency { get { return hasAlpha; } }
        public bool ShowsLightBackdrop { get { return Backdrop.WantsLight(hasAlpha, darkContent); } }

        public void Rotate(bool clockwise)
        {
            if (Image == null) return;
            if (CropActive) CancelCrop();
            CommitAdjust();
            int W = Image.Width, H = Image.Height;
            Func<PointF, PointF> f;
            if (clockwise) f = p => new PointF(H - p.Y, p.X);
            else f = p => new PointF(p.Y, W - p.X);
            Bitmap nb;
            if (!TryEdit(() => ImageOps.Rotate90(Image, clockwise), out nb)) return;
            ReplaceImage(nb, f, 1f);
        }

        void DropCache()
        {
            if (cache != null) { cache.Dispose(); cache = null; }
            hqTimer.Stop();
        }

        // ---------- vista ----------
        float FitZoom()
        {
            if (Image == null || Width < 10 || Height < 10) return 1f;
            int m = Math.Max(FitMargin, CropActive ? Theme.S(28) : 0);
            float aw = Math.Max(10, Width - 2 * m), ah = Math.Max(10, Height - 2 * m - BottomReserve);
            float z = Math.Min(aw / Image.Width, ah / Image.Height);
            return Math.Min(1f, z);
        }

        // alto reservado abajo para la barra de recorte (la foto se centra en el resto)
        public int BottomReserve;

        public void Fit()
        {
            CommitText();
            FitMode = true;
            if (Image == null) { Invalidate(); return; }
            Zoom = FitZoom();
            offset = new PointF((Width - Image.Width * Zoom) / 2f, (Height - BottomReserve - Image.Height * Zoom) / 2f);
            RaiseView(); Invalidate();
        }

        public void ActualSize() { ZoomAt(1f, new PointF(Width / 2f, Height / 2f)); }

        public void ZoomStep(int dir)
        {
            ZoomAt(dir > 0 ? Zoom * 1.25f : Zoom / 1.25f, new PointF(Width / 2f, Height / 2f));
        }

        public void ZoomAt(float z, PointF anchor)
        {
            if (Image == null) return;
            CommitText();
            float fz = FitZoom();
            if (z <= fz && Zoom > fz) { Fit(); return; }
            z = Math.Min(32f, Math.Max(fz * 0.5f, z));
            float ix = (anchor.X - offset.X) / Zoom, iy = (anchor.Y - offset.Y) / Zoom;
            Zoom = z;
            offset = new PointF(anchor.X - ix * z, anchor.Y - iy * z);
            FitMode = false;
            ClampOffset();
            RaiseView(); Invalidate();
        }

        void ClampOffset()
        {
            if (Image == null) return;
            float w = Image.Width * Zoom, h = Image.Height * Zoom;
            float x = offset.X, y = offset.Y;
            if (w <= Width) x = (Width - w) / 2f; else x = Math.Min(0, Math.Max(Width - w, x));
            if (h <= Height) y = (Height - h) / 2f; else y = Math.Min(0, Math.Max(Height - h, y));
            offset = new PointF(x, y);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (FitMode) Fit(); else { ClampOffset(); Invalidate(); }
        }

        public PointF ToImage(Point p) { return new PointF((p.X - offset.X) / Zoom, (p.Y - offset.Y) / Zoom); }
        Point ToScreen(PointF p) { return new Point((int)Math.Round(p.X * Zoom + offset.X), (int)Math.Round(p.Y * Zoom + offset.Y)); }

        void RaiseView() { if (ViewChanged != null) ViewChanged(this, EventArgs.Empty); }
        void RaiseAnnots() { if (AnnotsChanged != null) AnnotsChanged(this, EventArgs.Empty); }

        void BuildCache()
        {
            hqTimer.Stop();
            if (Image == null || Zoom >= 0.999f) return;
            int cw = Math.Max(1, (int)Math.Round(Image.Width * Zoom));
            int ch = Math.Max(1, (int)Math.Round(Image.Height * Zoom));
            if ((long)cw * ch > 60000000L) return;
            var c = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(c))
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(Image, new Rectangle(0, 0, cw, ch), 0, 0, Image.Width, Image.Height, GraphicsUnit.Pixel, ia);
            }
            if (cache != null) cache.Dispose();
            cache = c; cacheZoom = Zoom;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintContent(e.Graphics);
            PaintOverlays(e.Graphics);
        }

        void PaintContent(Graphics g)
        {
            g.Clear(BackColor);
            if (Image == null)
            {
                using (var f = new Font("Segoe UI Light", 16f))
                using (var f2 = new Font("Segoe UI", 9.5f))
                using (var b = new SolidBrush(Theme.TextDim))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    var r = new RectangleF(0, 0, Width, Height - Theme.S(40));
                    if (Message != null)
                    {
                        using (var wb = new SolidBrush(Theme.Warn)) g.DrawString(Message, f2, wb, new RectangleF(0, 0, Width, Height), sf);
                        return;
                    }
                    g.DrawString("Abre una foto o arrástrala aquí", f, b, r, sf);
                    r.Offset(0, Theme.S(44));
                    g.DrawString("Ctrl+O para abrir   ·   Ctrl+P para imprimir", f2, b, r, sf);
                }
                return;
            }

            if (CropActive) { PaintCrop(g); return; }
            float w = Image.Width * Zoom, h = Image.Height * Zoom;
            if (PhotoShadow) PaintShadow(g, w, h);
            if (ShowsLightBackdrop)
                Backdrop.Paint(g, RectangleF.Intersect(new RectangleF(offset.X, offset.Y, w, h), new RectangleF(0, 0, Width, Height)));
            var pv = PreviewBitmap();
            if (pv != null)
            {
                g.InterpolationMode = Zoom * Image.Width / pv.Width >= 2f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(pv, new RectangleF(offset.X, offset.Y, w, h));
            }
            else if (Zoom < 0.999f)
            {
                if (cache != null && Math.Abs(cacheZoom - Zoom) < 1e-5f)
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.DrawImage(cache, new Rectangle((int)Math.Round(offset.X), (int)Math.Round(offset.Y), cache.Width, cache.Height));
                }
                else
                {
                    g.InterpolationMode = cache != null ? InterpolationMode.Bilinear : InterpolationMode.Low;
                    g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                    g.DrawImage(cache ?? Image, new RectangleF(offset.X, offset.Y, w, h));
                    hqTimer.Stop(); hqTimer.Start();
                }
            }
            else
            {
                int sx0 = Math.Max(0, (int)Math.Floor(-offset.X / Zoom) - 1);
                int sy0 = Math.Max(0, (int)Math.Floor(-offset.Y / Zoom) - 1);
                int sx1 = Math.Min(Image.Width, (int)Math.Ceiling((Width - offset.X) / Zoom) + 1);
                int sy1 = Math.Min(Image.Height, (int)Math.Ceiling((Height - offset.Y) / Zoom) + 1);
                if (sx1 > sx0 && sy1 > sy0)
                {
                    var src = new Rectangle(sx0, sy0, sx1 - sx0, sy1 - sy0);
                    var dst = new RectangleF(offset.X + sx0 * Zoom, offset.Y + sy0 * Zoom, src.Width * Zoom, src.Height * Zoom);
                    if (Zoom >= 2f) { g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; }
                    else { g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half; }
                    g.DrawImage(Image, dst, src, GraphicsUnit.Pixel);
                }
            }
            g.PixelOffsetMode = PixelOffsetMode.Default;

            if (Annots.Count > 0 || current != null)
            {
                var st = g.Save();
                g.SetClip(new RectangleF(offset.X, offset.Y, w, h)); // lo que se sale de la foto no se guarda: tampoco se ve
                g.TranslateTransform(offset.X, offset.Y);
                g.ScaleTransform(Zoom, Zoom);
                Annot.DrawAll(g, Annots);
                if (current != null) Annot.DrawAll(g, new[] { current });
                g.Restore(st);
            }

            if (hover != null && tool == Tool.Eraser)
            {
                var b = hover.Bounds;
                var r = new RectangleF(b.X * Zoom + offset.X, b.Y * Zoom + offset.Y, b.Width * Zoom, b.Height * Zoom);
                using (var p = new Pen(Theme.Accent, 1.5f) { DashStyle = DashStyle.Dash })
                    g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            }
            PaintRedactDrag(g);
        }

        // ---------- ratón ----------
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (OverlayMouseDown(e)) return;
            if (editor != null) { CommitText(); if (tool == Tool.Text) return; }
            Focus();
            if (Image == null) return;
            if (CropActive) { CropMouseDown(e); return; }
            var ip = ToImage(e.Location);
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && tool == Tool.Pan))
            {
                panning = true; panStart = e.Location; offsetStart = offset;
                Cursor = Cursors.SizeAll;
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            switch (tool)
            {
                case Tool.Pen:
                case Tool.Highlighter:
                    {
                        var s = new StrokeAnnot();
                        s.Color = DrawColor;
                        s.Highlighter = tool == Tool.Highlighter;
                        s.Width = (s.Highlighter ? StrokeWidth * 4 + 6 : StrokeWidth) / Zoom;
                        s.Points.Add(ip);
                        current = s;
                        break;
                    }
                case Tool.Line:
                case Tool.Arrow:
                case Tool.Rect:
                case Tool.Ellipse:
                    current = new ShapeAnnot { Kind = tool, P1 = ip, P2 = ip, Color = DrawColor, Width = StrokeWidth / Zoom };
                    break;
                case Tool.Text:
                    BeginText(e.Location);
                    break;
                case Tool.Eraser:
                    erasing = true; EraseAt(ip);
                    break;
                case Tool.Redact:
                    RedactDown(ip);
                    break;
            }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (OverlayMouseMove(e)) return;
            if (Image == null) return;
            if (CropActive && !panning) { CropMouseMove(e); return; }
            if (redacting) { RedactMove(ToImage(e.Location)); return; }
            if (panning)
            {
                offset = new PointF(offsetStart.X + e.X - panStart.X, offsetStart.Y + e.Y - panStart.Y);
                FitMode = false;
                ClampOffset(); Invalidate();
                return;
            }
            var ip = ToImage(e.Location);
            var stroke = current as StrokeAnnot;
            if (stroke != null)
            {
                var last = stroke.Points[stroke.Points.Count - 1];
                float dx = (ip.X - last.X) * Zoom, dy = (ip.Y - last.Y) * Zoom;
                if (dx * dx + dy * dy >= 2.5f) { stroke.Points.Add(ip); Invalidate(); }
                return;
            }
            var shape = current as ShapeAnnot;
            if (shape != null)
            {
                if ((ModifierKeys & Keys.Shift) != 0) ip = Constrain(shape.Kind, shape.P1, ip);
                shape.P2 = ip; Invalidate();
                return;
            }
            if (tool == Tool.Eraser)
            {
                if (erasing) EraseAt(ip);
                var h = HitTest(ip);
                if (h != hover) { hover = h; Invalidate(); }
            }
        }

        static PointF Constrain(Tool kind, PointF a, PointF b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            if (kind == Tool.Rect || kind == Tool.Ellipse)
            {
                float m = Math.Max(Math.Abs(dx), Math.Abs(dy));
                return new PointF(a.X + Math.Sign(dx) * m, a.Y + Math.Sign(dy) * m);
            }
            double ang = Math.Atan2(dy, dx);
            double snap = Math.Round(ang / (Math.PI / 4)) * (Math.PI / 4);
            double len = Math.Sqrt(dx * dx + dy * dy);
            return new PointF(a.X + (float)(Math.Cos(snap) * len), a.Y + (float)(Math.Sin(snap) * len));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (OverlayMouseUp(e)) return;
            if (CropActive && !panning) { CropMouseUp(e); return; }
            if (redacting) { RedactUp(); return; }
            if (panning) { panning = false; Tool = tool; return; }
            erasing = false;
            if (current != null)
            {
                bool ok = true;
                var shape = current as ShapeAnnot;
                if (shape != null)
                {
                    float dx = (shape.P2.X - shape.P1.X) * Zoom, dy = (shape.P2.Y - shape.P1.Y) * Zoom;
                    ok = dx * dx + dy * dy > 9;
                }
                if (ok) { PushUndo(); Annots.Add(current); Changed(); }
                current = null;
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (OverlayHit(e.Location) != null) return;
            if (CropActive) return;
            if (Image == null || tool != Tool.Pan || e.Button != MouseButtons.Left) return;
            if (FitMode && FitZoom() < 1f) ZoomAt(1f, e.Location);
            else Fit();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Image == null) return;
            double steps = e.Delta / 120.0;
            ZoomAt((float)(Zoom * Math.Pow(1.2, steps)), e.Location);
        }

        Annot HitTest(PointF ip)
        {
            float tol = 6f / Zoom;
            for (int i = Annots.Count - 1; i >= 0; i--)
                if (Annots[i].Hit(ip, tol)) return Annots[i];
            return null;
        }

        void EraseAt(PointF ip)
        {
            var a = HitTest(ip);
            if (a == null) return;
            PushUndo();
            Annots.Remove(a);
            hover = null;
            Changed();
            Invalidate();
        }

        // ---------- texto ----------
        float TextScreenPx { get { return Theme.SF(12 + StrokeWidth * 3); } }

        void BeginText(Point screen)
        {
            float px = TextScreenPx;
            editorImgSize = px / Zoom;
            editorImgPos = ToImage(screen);
            var tb = new TextBox();
            tb.Multiline = true;
            tb.WordWrap = false;
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = Color.FromArgb(45, 45, 45);
            tb.ForeColor = DrawColor;
            tb.Font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            tb.Location = screen;
            tb.Size = new Size(Theme.S(60), (int)(px * 1.45f));
            tb.KeyDown += (s, ev) =>
            {
                if (ev.KeyCode == Keys.Enter && !ev.Shift) { ev.SuppressKeyPress = true; CommitText(); }
                else if (ev.KeyCode == Keys.Escape) { ev.SuppressKeyPress = true; tb.Text = ""; CommitText(); }
            };
            tb.TextChanged += (s, ev) =>
            {
                var sz = TextRenderer.MeasureText(tb.Text + "W", tb.Font);
                int lines = Math.Max(1, tb.Lines.Length);
                tb.Size = new Size(Math.Max(Theme.S(60), sz.Width + Theme.S(10)), (int)(px * 1.45f * lines));
            };
            tb.LostFocus += (s, ev) => { if (editor == tb) BeginInvoke(new Action(CommitText)); };
            editor = tb;
            Controls.Add(tb);
            tb.Focus();
        }

        public void CommitText()
        {
            if (editor == null) return;
            var tb = editor;
            editor = null;
            string text = tb.Text.TrimEnd();
            Controls.Remove(tb);
            tb.Dispose();
            if (text.Length > 0)
            {
                PushUndo();
                Annots.Add(new TextAnnot { Pos = editorImgPos, Text = text, Size = editorImgSize, Color = DrawColor, Width = 1 });
                Changed();
            }
            Invalidate();
        }

        // ---------- deshacer ----------
        void PushUndo()
        {
            undo.Add(new Snap { Img = Image, Annots = new List<Annot>(Annots), Ver = ver });
            ver = ++verCounter;
            var gone = new List<Snap>(redo);
            redo.Clear();
            foreach (var s in gone) Release(s.Img);
            TrimHistory();
        }

        void Changed() { Dirty = ver != savedVer; RaiseAnnots(); }

        public void Undo()
        {
            CommitText();
            if (CropActive) { CancelCrop(); return; }
            if (HasPendingAdjust) { DiscardAdjust(); return; }
            if (undo.Count == 0) return;
            redo.Add(new Snap { Img = Image, Annots = Annots, Ver = ver });
            var s = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            Restore(s);
        }

        public void Redo()
        {
            CommitText();
            if (CropActive) CancelCrop();
            if (redo.Count == 0) return;
            DiscardAdjust();
            undo.Add(new Snap { Img = Image, Annots = Annots, Ver = ver });
            var s = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            Restore(s);
        }

        void Restore(Snap s)
        {
            Annots = s.Annots;
            ver = s.Ver;
            if (s.Img != Image)
            {
                bool sameSize = s.Img.Width == Image.Width && s.Img.Height == Image.Height;
                SwapImage(s.Img);
                if (!sameSize) Fit();
            }
            Changed(); Invalidate(); RaiseEdit();
        }

        public void ClearAnnots()
        {
            CommitText();
            if (Annots.Count == 0) return;
            PushUndo();
            Annots = new List<Annot>();
            Changed(); Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { DropCache(); hqTimer.Dispose(); hideTimer.Dispose(); tip.Dispose(); if (glyphFont != null) glyphFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
