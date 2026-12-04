using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VisorFotos
{
    // Edición de la foto en el lienzo: recortar y enderezar, voltear, tamaño, ajustes con vista previa y tapar zonas
    partial class ImageCanvas
    {
        public event EventHandler EditChanged;
        void RaiseEdit() { if (EditChanged != null) EditChanged(this, EventArgs.Empty); }

        // hay cambios que aún no se han guardado (también ajustes sin aplicar)
        public bool Modified { get { return Dirty || HasPendingAdjust; } }

        bool TryEdit(Func<Bitmap> f, out Bitmap nb)
        {
            nb = null;
            var old = Cursor;
            try
            {
                Cursor = Cursors.WaitCursor;
                nb = f();
                return nb != null;
            }
            catch (Exception ex)
            {
                Log.Error("Editar la foto", ex);
                bool mem = ex is OutOfMemoryException || ex is ArgumentException;
                MessageBox.Show(FindForm(), mem ? "No hay memoria suficiente para editar una foto tan grande." : "No se pudo editar la foto:\n" + ex.Message,
                    Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            finally { Cursor = old; }
        }

        // termina lo que esté a medias para guardar, copiar o imprimir lo que se ve
        public void FinishEdits()
        {
            CommitText();
            if (CropActive) ApplyCrop();
            CommitAdjust();
        }

        void EndEditModes()
        {
            bool was = cropOn || pending != null || redacting;
            cropOn = false; pending = null; redacting = false;
            ShowOriginal = false;
            DropPreview();
            if (was) RaiseEdit();
        }

        // ---------- voltear, tamaño, mejora automática ----------
        public void Flip(bool horizontal)
        {
            if (Image == null) return;
            CommitAdjust();
            int W = Image.Width, H = Image.Height;
            Bitmap nb;
            if (!TryEdit(() => ImageOps.Flip(Image, horizontal), out nb)) return;
            Func<PointF, PointF> map;
            if (horizontal) map = p => new PointF(W - p.X, p.Y); else map = p => new PointF(p.X, H - p.Y);
            ReplaceImage(nb, map, 1f, false);
            if (cropOn)
            {
                if (horizontal) cropRect.X = W - cropRect.Right; else cropRect.Y = H - cropRect.Bottom;
                cropAngle = -cropAngle;
                Invalidate(); RaiseEdit();
            }
        }

        public void ResizeTo(int w, int h)
        {
            if (Image == null || w < 1 || h < 1 || (w == Image.Width && h == Image.Height)) return;
            if (CropActive) CancelCrop();
            CommitAdjust();
            float sx = (float)w / Image.Width, sy = (float)h / Image.Height;
            Bitmap nb;
            if (!TryEdit(() => ImageOps.Resize(Image, w, h), out nb)) return;
            ReplaceImage(nb, p => new PointF(p.X * sx, p.Y * sy), (sx + sy) / 2f);
        }

        // ajustes que propone la mejora automática para esta foto (se calculan sobre una copia pequeña)
        public Adjust AutoEnhanceSettings()
        {
            if (Image == null) return new Adjust();
            using (var small = ImageOps.Shrink(Image, 900)) return ImageOps.AutoEnhance(small);
        }

        public void AutoEnhanceNow()
        {
            if (Image == null) return;
            if (CropActive) CancelCrop();
            CommitAdjust();
            var a = AutoEnhanceSettings();
            Bitmap nb;
            if (!TryEdit(() => ImageOps.Apply(Image, a), out nb)) return;
            ReplaceImage(nb, null, 1f, false);
        }

        // ---------- ajustes con vista previa ----------
        Adjust pending;
        Bitmap previewBase, previewOut;
        bool showOriginal;

        public bool HasPendingAdjust { get { return pending != null && !pending.IsIdentity; } }
        public Adjust PendingAdjust { get { return pending != null ? pending.Clone() : new Adjust(); } }

        // mientras se mantiene pulsado «Comparar», se ve la foto sin los ajustes
        public bool ShowOriginal
        {
            get { return showOriginal; }
            set { if (showOriginal != value) { showOriginal = value; Invalidate(); } }
        }

        public void SetPendingAdjust(Adjust a)
        {
            if (Image == null) return;
            if (CropActive) ApplyCrop();
            pending = a == null ? null : a.Clone();
            if (previewOut != null) { previewOut.Dispose(); previewOut = null; }
            Invalidate();
            RaiseAnnots(); // título con ● y botones de deshacer
            RaiseEdit();
        }

        public void CommitAdjust()
        {
            if (!HasPendingAdjust) { if (pending != null) { pending = null; RaiseEdit(); } return; }
            var a = pending;
            pending = null;
            Bitmap nb;
            if (!TryEdit(() => ImageOps.Apply(Image, a), out nb)) { pending = a; return; }
            ReplaceImage(nb, null, 1f, false);
        }

        public void DiscardAdjust()
        {
            if (pending == null) return;
            pending = null;
            if (previewOut != null) { previewOut.Dispose(); previewOut = null; }
            Invalidate();
            RaiseAnnots();
            RaiseEdit();
        }

        void DropPreview()
        {
            if (previewOut != null) { previewOut.Dispose(); previewOut = null; }
            if (previewBase != null) { previewBase.Dispose(); previewBase = null; }
        }

        Bitmap PreviewBase
        {
            get
            {
                if (previewBase == null && Image != null)
                {
                    int max = Math.Min(2000, Math.Max(1200, Math.Max(Width, Height)));
                    previewBase = Math.Max(Image.Width, Image.Height) <= max ? ImageOps.Copy(Image) : ImageOps.Shrink(Image, max);
                }
                return previewBase;
            }
        }

        Bitmap PreviewBitmap()
        {
            if (!HasPendingAdjust || showOriginal || Image == null) return null;
            if (previewOut == null)
            {
                try { previewOut = ImageOps.Apply(PreviewBase, pending); }
                catch (Exception ex) { Log.Error("Vista previa de los ajustes", ex); return null; }
            }
            return previewOut;
        }

        // histograma de lo que se ve (con los ajustes)
        public int[][] ViewHistogram()
        {
            if (Image == null) return null;
            var b = PreviewBitmap() ?? PreviewBase;
            return b != null ? ImageOps.Histogram(b) : null;
        }

        // copia pequeña de la foto para las miniaturas de los filtros
        public Bitmap SmallCopy(int maxSide)
        {
            var b = PreviewBase;
            return b != null ? ImageOps.Shrink(b, maxSide) : null;
        }

        // ---------- tapar zonas (pixelar o desenfocar) ----------
        public bool RedactBlur;
        bool redacting;
        PointF redactA, redactB;

        void RedactDown(PointF ip)
        {
            if (HasPendingAdjust) CommitAdjust();
            redacting = true;
            redactA = redactB = Clamp(ip);
        }

        void RedactMove(PointF ip) { redactB = Clamp(ip); Invalidate(); }

        PointF Clamp(PointF p) { return new PointF(Math.Max(0, Math.Min(Image.Width, p.X)), Math.Max(0, Math.Min(Image.Height, p.Y))); }

        RectangleF RedactRect { get { return RectangleF.FromLTRB(Math.Min(redactA.X, redactB.X), Math.Min(redactA.Y, redactB.Y), Math.Max(redactA.X, redactB.X), Math.Max(redactA.Y, redactB.Y)); } }

        void RedactUp()
        {
            redacting = false;
            var r = Rectangle.Round(RedactRect);
            Invalidate();
            if (r.Width * Zoom < 4 || r.Height * Zoom < 4) return;
            bool blur = RedactBlur;
            Bitmap nb;
            if (!TryEdit(() => ImageOps.Redact(Image, r, blur), out nb)) return;
            ReplaceImage(nb, null, 1f, false);
        }

        void PaintRedactDrag(Graphics g)
        {
            if (!redacting) return;
            var r = RedactRect;
            var sr = new RectangleF(r.X * Zoom + offset.X, r.Y * Zoom + offset.Y, r.Width * Zoom, r.Height * Zoom);
            using (var hb = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(110, 255, 255, 255), Color.FromArgb(110, 0, 0, 0)))
                g.FillRectangle(hb, sr);
            using (var p = new Pen(Theme.Accent, 1.5f) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(p, sr.X, sr.Y, sr.Width, sr.Height);
        }

        // ---------- recortar y enderezar ----------
        bool cropOn, cropTouched;
        RectangleF cropRect;      // en el espacio de la foto ya girada (mismo tamaño y centro que la foto)
        float cropAngle;          // grados, positivo = en el sentido de las agujas del reloj
        float cropAspect;         // ancho / alto; 0 = libre
        int cropHandle = -1;      // 0…7 esquinas y lados, 8 = mover
        PointF cropStartIp; RectangleF cropStartRect;
        public bool CropFineGrid;

        // para las pruebas: pulsaciones del ratón sin mover el ratón de verdad (0 bajar, 1 mover, 2 soltar)
        public void TestMouse(int kind, Point p)
        {
            var e = new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0);
            if (kind == 0) OnMouseDown(e); else if (kind == 1) OnMouseMove(e); else OnMouseUp(e);
        }

        public RectangleF TestCropScreen { get { return CropScreen; } }
        public RectangleF TestCropRect { get { return cropRect; } }

        public bool CropActive { get { return cropOn; } }
        public float CropAngle { get { return cropAngle; } }
        public float CropAspect { get { return cropAspect; } }
        public Size CropSize { get { return new Size((int)Math.Round(cropRect.Width), (int)Math.Round(cropRect.Height)); } }

        public void BeginCrop()
        {
            if (Image == null || cropOn) return;
            CommitText();
            CommitAdjust();
            cropOn = true; cropTouched = false;
            cropAngle = 0; cropAspect = 0;
            cropRect = new RectangleF(0, 0, Image.Width, Image.Height);
            ApplyCursor();
            RaiseEdit();
            Fit();
        }

        public void CancelCrop()
        {
            if (!cropOn) return;
            cropOn = false; cropHandle = -1;
            ApplyCursor();
            RaiseEdit();
            Fit();
        }

        public void ApplyCrop()
        {
            if (!cropOn) return;
            var r = cropRect;
            float ang = cropAngle;
            int W = Image.Width, H = Image.Height;
            if (Math.Abs(ang) < 0.001f)
            {
                var ri = Rectangle.Round(r);
                ri.Intersect(new Rectangle(0, 0, W, H));
                r = ri;
            }
            cropOn = false; cropHandle = -1;
            ApplyCursor();
            bool whole = Math.Abs(ang) < 0.001f && r.X < 0.5f && r.Y < 0.5f && Math.Abs(r.Width - W) < 0.5f && Math.Abs(r.Height - H) < 0.5f;
            if (whole || r.Width < 1 || r.Height < 1) { RaiseEdit(); Fit(); return; }
            Bitmap nb;
            if (!TryEdit(() => ImageOps.CropRotated(Image, ang, r), out nb)) { RaiseEdit(); Fit(); return; }
            float cx = W / 2f, cy = H / 2f;
            double rad = ang * Math.PI / 180, cs = Math.Cos(rad), sn = Math.Sin(rad);
            ReplaceImage(nb, p =>
            {
                double dx = p.X - cx, dy = p.Y - cy;
                return new PointF((float)(cx + dx * cs - dy * sn - r.X), (float)(cy + dx * sn + dy * cs - r.Y));
            }, 1f);
        }

        public void SetCropAngle(float deg)
        {
            if (!cropOn) return;
            cropAngle = Math.Max(-45, Math.Min(45, deg));
            if (!cropTouched) cropRect = MaxRect(cropAspect > 0 ? cropAspect : (float)Image.Width / Image.Height);
            else if (!Valid(cropRect))
            {
                // se encoge alrededor de su centro lo justo para no salirse de la foto
                var c = new PointF(cropRect.X + cropRect.Width / 2, cropRect.Y + cropRect.Height / 2);
                float lo = 0, hi = 1;
                for (int i = 0; i < 18; i++) { float m = (lo + hi) / 2; if (Valid(Scale(cropRect, c, m))) lo = m; else hi = m; }
                if (lo * Math.Min(cropRect.Width, cropRect.Height) < MinCrop) cropRect = MaxRect(cropRect.Width / cropRect.Height);
                else cropRect = Scale(cropRect, c, lo);
            }
            Invalidate(); RaiseEdit();
        }

        // aspect: ancho / alto (0 = libre)
        public void SetCropAspect(float aspect)
        {
            if (!cropOn) return;
            cropAspect = aspect;
            if (aspect > 0)
            {
                // el mayor recorte con esa proporción, centrado donde estaba el actual si cabe
                var max = MaxRect(aspect);
                var c = new PointF(cropRect.X + cropRect.Width / 2, cropRect.Y + cropRect.Height / 2);
                var moved = new RectangleF(c.X - max.Width / 2, c.Y - max.Height / 2, max.Width, max.Height);
                cropRect = Valid(moved) ? moved : max;
                cropTouched = true;
            }
            Invalidate(); RaiseEdit();
        }

        public void ResetCrop()
        {
            if (!cropOn) return;
            cropAngle = 0; cropTouched = false;
            cropRect = cropAspect > 0 ? MaxRect(cropAspect) : new RectangleF(0, 0, Image.Width, Image.Height);
            Invalidate(); RaiseEdit();
        }

        float MinCrop { get { return Math.Max(8f, 24f / Math.Max(0.0001f, Zoom)); } }

        static RectangleF Scale(RectangleF r, PointF c, float s)
        {
            return new RectangleF(c.X - (c.X - r.X) * s, c.Y - (c.Y - r.Y) * s, r.Width * s, r.Height * s);
        }

        bool Inside(PointF p)
        {
            float cx = Image.Width / 2f, cy = Image.Height / 2f;
            double rad = -cropAngle * Math.PI / 180, cs = Math.Cos(rad), sn = Math.Sin(rad);
            double dx = p.X - cx, dy = p.Y - cy;
            double x = cx + dx * cs - dy * sn, y = cy + dx * sn + dy * cs;
            const double e = 0.01;
            return x >= -e && y >= -e && x <= Image.Width + e && y <= Image.Height + e;
        }

        bool Valid(RectangleF r)
        {
            return r.Width > 0 && r.Height > 0 &&
                   Inside(new PointF(r.Left, r.Top)) && Inside(new PointF(r.Right, r.Top)) &&
                   Inside(new PointF(r.Right, r.Bottom)) && Inside(new PointF(r.Left, r.Bottom));
        }

        // el mayor rectángulo de esa proporción, centrado, que cabe en la foto girada
        RectangleF MaxRect(float a)
        {
            float W = Image.Width, H = Image.Height;
            double rad = cropAngle * Math.PI / 180, cs = Math.Abs(Math.Cos(rad)), sn = Math.Abs(Math.Sin(rad));
            double hh = Math.Min((W / 2) / (a * cs + sn), (H / 2) / (a * sn + cs)) * 0.9999;
            float hw = (float)(a * hh), h2 = (float)hh;
            return new RectangleF(W / 2 - hw, H / 2 - h2, 2 * hw, 2 * h2);
        }

        RectangleF CropScreen
        {
            get { return new RectangleF(cropRect.X * Zoom + offset.X, cropRect.Y * Zoom + offset.Y, cropRect.Width * Zoom, cropRect.Height * Zoom); }
        }

        int CropHit(Point p)
        {
            var r = CropScreen;
            float t = Theme.SF(12);
            float[] xs = { r.Left, r.Left + r.Width / 2, r.Right, r.Right, r.Right, r.Left + r.Width / 2, r.Left, r.Left };
            float[] ys = { r.Top, r.Top, r.Top, r.Top + r.Height / 2, r.Bottom, r.Bottom, r.Bottom, r.Top + r.Height / 2 };
            int best = -1; float bd = t * t;
            for (int i = 0; i < 8; i++)
            {
                float dx = p.X - xs[i], dy = p.Y - ys[i], d = dx * dx + dy * dy;
                if (i % 2 == 0 ? d <= bd * 1.4f : d <= bd) { if (best < 0 || i % 2 == 0) { best = i; bd = d; } }
            }
            if (best >= 0) return best;
            // los lados enteros también sirven para estirar
            if (p.Y > r.Top + t && p.Y < r.Bottom - t)
            {
                if (Math.Abs(p.X - r.Left) <= t * 0.7f) return 7;
                if (Math.Abs(p.X - r.Right) <= t * 0.7f) return 3;
            }
            if (p.X > r.Left + t && p.X < r.Right - t)
            {
                if (Math.Abs(p.Y - r.Top) <= t * 0.7f) return 1;
                if (Math.Abs(p.Y - r.Bottom) <= t * 0.7f) return 5;
            }
            return r.Contains(p) ? 8 : -1;
        }

        static Cursor CursorFor(int h)
        {
            switch (h)
            {
                case 0: case 4: return Cursors.SizeNWSE;
                case 2: case 6: return Cursors.SizeNESW;
                case 1: case 5: return Cursors.SizeNS;
                case 3: case 7: return Cursors.SizeWE;
                case 8: return Cursors.SizeAll;
            }
            return Cursors.Default;
        }

        void CropMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Middle)
            {
                panning = true; panStart = e.Location; offsetStart = offset; Cursor = Cursors.SizeAll;
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            cropHandle = CropHit(e.Location);
            cropStartIp = ToImage(e.Location);
            cropStartRect = cropRect;
        }

        void CropMouseMove(MouseEventArgs e)
        {
            if (cropHandle < 0) { Cursor = CursorFor(CropHit(e.Location)); return; }
            var ip = ToImage(e.Location);
            float dx = ip.X - cropStartIp.X, dy = ip.Y - cropStartIp.Y;
            var s = cropStartRect;
            if (cropHandle == 8)
            {
                // se mueve lo que se pueda en cada dirección
                var r = s;
                r.X = s.X + dx * Fit01(t => Valid(new RectangleF(s.X + dx * t, s.Y, s.Width, s.Height)));
                float x = r.X;
                r.Y = s.Y + dy * Fit01(t => Valid(new RectangleF(x, s.Y + dy * t, s.Width, s.Height)));
                cropRect = r;
            }
            else
            {
                var want = Resized(s, cropHandle, dx, dy);
                if (Valid(want)) cropRect = want;
                else
                {
                    float t = Fit01(k => Valid(Lerp(s, want, k)));
                    cropRect = Lerp(s, want, t);
                }
            }
            cropTouched = true;
            Invalidate(); RaiseEdit();
        }

        void CropMouseUp(MouseEventArgs e)
        {
            if (panning) { panning = false; Cursor = CursorFor(CropHit(e.Location)); return; }
            cropHandle = -1;
            Invalidate();
        }

        static float Fit01(Func<float, bool> ok)
        {
            if (ok(1)) return 1;
            float lo = 0, hi = 1;
            for (int i = 0; i < 16; i++) { float m = (lo + hi) / 2; if (ok(m)) lo = m; else hi = m; }
            return lo;
        }

        static RectangleF Lerp(RectangleF a, RectangleF b, float t)
        {
            return RectangleF.FromLTRB(a.Left + (b.Left - a.Left) * t, a.Top + (b.Top - a.Top) * t, a.Right + (b.Right - a.Right) * t, a.Bottom + (b.Bottom - a.Bottom) * t);
        }

        RectangleF Resized(RectangleF s, int h, float dx, float dy)
        {
            float l = s.Left, t = s.Top, r = s.Right, b = s.Bottom, min = MinCrop;
            bool left = h == 0 || h == 6 || h == 7, right = h == 2 || h == 3 || h == 4;
            bool top = h == 0 || h == 1 || h == 2, bottom = h == 4 || h == 5 || h == 6;
            if (left) l = Math.Min(r - min, l + dx);
            if (right) r = Math.Max(l + min, r + dx);
            if (top) t = Math.Min(b - min, t + dy);
            if (bottom) b = Math.Max(t + min, b + dy);
            float a = cropAspect;
            if (a <= 0) return RectangleF.FromLTRB(l, t, r, b);
            float w = r - l, hgt = b - t;
            if (h == 1 || h == 5)
            {
                // lado de arriba o abajo: el ancho sigue al alto, centrado
                float nw = hgt * a, cx = (s.Left + s.Right) / 2;
                return RectangleF.FromLTRB(cx - nw / 2, t, cx + nw / 2, b);
            }
            if (h == 3 || h == 7)
            {
                float nh = w / a, cy = (s.Top + s.Bottom) / 2;
                return RectangleF.FromLTRB(l, cy - nh / 2, r, cy + nh / 2);
            }
            // esquina: manda el lado que más ha cambiado (en proporción); la esquina contraria queda fija
            float rw = Math.Abs(w - s.Width) / Math.Max(1f, s.Width), rh = Math.Abs(hgt - s.Height) / Math.Max(1f, s.Height);
            if (rw >= rh) hgt = w / a; else w = hgt * a;
            if (w < min || hgt < min) { float k = Math.Max(min / Math.Max(1f, w), min / Math.Max(1f, hgt)); w *= k; hgt *= k; }
            if (left) l = r - w; else r = l + w;
            if (top) t = b - hgt; else b = t + hgt;
            return RectangleF.FromLTRB(l, t, r, b);
        }

        void PaintCrop(Graphics g)
        {
            float W = Image.Width, H = Image.Height;
            var st = g.Save();
            g.TranslateTransform(offset.X + W / 2 * Zoom, offset.Y + H / 2 * Zoom);
            g.RotateTransform(cropAngle);
            g.TranslateTransform(-W / 2 * Zoom, -H / 2 * Zoom);
            var dest = new RectangleF(0, 0, W * Zoom, H * Zoom);
            if (ShowsLightBackdrop) Backdrop.Paint(g, dest);
            bool cached = cache != null && Math.Abs(cacheZoom - Zoom) < 1e-5f;
            if (!cached && Zoom < 0.999f) { hqTimer.Stop(); hqTimer.Start(); }
            g.InterpolationMode = cached ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(cached ? cache : Image, dest);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            if (Annots.Count > 0)
            {
                g.ScaleTransform(Zoom, Zoom);
                Annot.DrawAll(g, Annots);
            }
            g.Restore(st);

            var r = CropScreen;
            g.SmoothingMode = SmoothingMode.None;
            using (var outside = new Region(new Rectangle(0, 0, Width, Height)))
            {
                outside.Exclude(r);
                using (var b = new SolidBrush(Color.FromArgb(cropHandle >= 0 ? 150 : 175, 8, 9, 11))) g.FillRegion(b, outside);
            }
            // rejilla: tercios, y más fina mientras se endereza
            int n = CropFineGrid ? 8 : 3;
            using (var p = new Pen(Color.FromArgb(CropFineGrid ? 90 : 70, 255, 255, 255), 1f))
                    for (int i = 1; i < n; i++)
                    {
                        float x = r.X + r.Width * i / n, y = r.Y + r.Height * i / n;
                        g.DrawLine(p, x, r.Top, x, r.Bottom);
                        g.DrawLine(p, r.Left, y, r.Right, y);
                    }
            using (var p = new Pen(Color.FromArgb(220, 255, 255, 255), 1f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            // asas: esquinas en L y marcas en el centro de cada lado
            float L = Theme.SF(18), th = Theme.SF(3.5f);
            using (var b = new SolidBrush(Color.White))
            {
                g.FillRectangle(b, r.Left - th, r.Top - th, L, th); g.FillRectangle(b, r.Left - th, r.Top - th, th, L);
                g.FillRectangle(b, r.Right - L + th, r.Top - th, L, th); g.FillRectangle(b, r.Right, r.Top - th, th, L);
                g.FillRectangle(b, r.Left - th, r.Bottom, L, th); g.FillRectangle(b, r.Left - th, r.Bottom - L + th, th, L);
                g.FillRectangle(b, r.Right - L + th, r.Bottom, L, th); g.FillRectangle(b, r.Right, r.Bottom - L + th, th, L);
                float mx = r.X + r.Width / 2, my = r.Y + r.Height / 2, ml = Theme.SF(14);
                g.FillRectangle(b, mx - ml / 2, r.Top - th, ml, th); g.FillRectangle(b, mx - ml / 2, r.Bottom, ml, th);
                g.FillRectangle(b, r.Left - th, my - ml / 2, th, ml); g.FillRectangle(b, r.Right, my - ml / 2, th, ml);
            }
            // tamaño del recorte
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var sz = CropSize;
            string txt = sz.Width + " × " + sz.Height + " px" + (Math.Abs(cropAngle) >= 0.05f ? "  ·  " + cropAngle.ToString("0.0") + "°" : "");
            var ts = TextRenderer.MeasureText(txt, Theme.UISmall);
            var pill = new RectangleF(r.X + (r.Width - ts.Width - Theme.S(16)) / 2, r.Top - ts.Height - Theme.S(16), ts.Width + Theme.S(16), ts.Height + Theme.S(6));
            if (pill.Top < Theme.S(4)) pill.Y = r.Top + Theme.S(10);
            using (var path = Theme.RoundRect(pill, pill.Height / 2))
            using (var b = new SolidBrush(Color.FromArgb(200, 20, 22, 25))) g.FillPath(b, path);
            TextRenderer.DrawText(g, txt, Theme.UISmall, Rectangle.Round(pill), Color.FromArgb(235, 235, 235),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
