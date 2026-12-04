using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace VisorFotos
{
    // Ajustes de luz y color pendientes de aplicar (vista estudio › Editar). Todo a 0 = sin cambios.
    class Adjust
    {
        public float Exposure, Contrast, Highlights, Shadows, Saturation, Temperature; // −100…100
        public float Sharpness;                                                       // 0…100
        public int Filter;                                                            // Filters.All; 0 = ninguno
        public int Black, White = 255;                                                // niveles (entrada)
        public float Gamma = 1f;                                                      // medios: >1 aclara
        public List<PointF>[] Curves = { Line(), Line(), Line(), Line() };            // RGB, R, G, B (0…255)
        public float[] BalanceLo = { 0, 0, 0 }, BalanceHi = { 255, 255, 255 };        // mejora automática

        public static List<PointF> Line() { return new List<PointF> { new PointF(0, 0), new PointF(255, 255) }; }

        static bool IsLine(List<PointF> c)
        {
            return c.Count == 2 && c[0].X == 0 && c[0].Y == 0 && c[1].X == 255 && c[1].Y == 255;
        }

        public bool CurvesIdentity { get { return Curves.All(IsLine); } }

        public bool IsIdentity
        {
            get
            {
                return Exposure == 0 && Contrast == 0 && Highlights == 0 && Shadows == 0 && Saturation == 0 && Temperature == 0 &&
                       Sharpness == 0 && Filter == 0 && Black == 0 && White == 255 && Math.Abs(Gamma - 1f) < 0.005f && CurvesIdentity &&
                       BalanceLo.All(v => v == 0) && BalanceHi.All(v => v == 255);
            }
        }

        public Adjust Clone()
        {
            var a = (Adjust)MemberwiseClone();
            a.Curves = Curves.Select(c => new List<PointF>(c)).ToArray();
            a.BalanceLo = (float[])BalanceLo.Clone();
            a.BalanceHi = (float[])BalanceHi.Clone();
            return a;
        }

        // ---------- tablas por canal ----------
        // Curva monótona suave por los puntos (interpolación de Fritsch–Carlson), de 0…255 a 0…255
        public static float[] CurveTable(List<PointF> pts)
        {
            var p = pts.OrderBy(q => q.X).ToList();
            var t = new float[256];
            int n = p.Count;
            if (n < 2) { for (int i = 0; i < 256; i++) t[i] = i; return t; }
            var d = new float[n - 1]; var m = new float[n];
            for (int i = 0; i < n - 1; i++) d[i] = (p[i + 1].Y - p[i].Y) / Math.Max(0.001f, p[i + 1].X - p[i].X);
            m[0] = d[0]; m[n - 1] = d[n - 2];
            for (int i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2f;
            for (int i = 0; i < n - 1; i++)
            {
                if (d[i] == 0) { m[i] = 0; m[i + 1] = 0; continue; }
                float a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b;
                if (s > 9) { float k = 3f / (float)Math.Sqrt(s); m[i] = k * a * d[i]; m[i + 1] = k * b * d[i]; }
            }
            int seg = 0;
            for (int x = 0; x < 256; x++)
            {
                if (x <= p[0].X) { t[x] = p[0].Y; continue; }
                if (x >= p[n - 1].X) { t[x] = p[n - 1].Y; continue; }
                while (seg < n - 2 && x > p[seg + 1].X) seg++;
                float h = p[seg + 1].X - p[seg].X, u = (x - p[seg].X) / h;
                float h00 = (1 + 2 * u) * (1 - u) * (1 - u), h10 = u * (1 - u) * (1 - u), h01 = u * u * (3 - 2 * u), h11 = u * u * (u - 1);
                t[x] = h00 * p[seg].Y + h10 * h * m[seg] + h01 * p[seg + 1].Y + h11 * h * m[seg + 1];
            }
            for (int x = 0; x < 256; x++) t[x] = Math.Max(0, Math.Min(255, t[x]));
            return t;
        }

        // canal 0 = R, 1 = G, 2 = B
        public byte[] ChannelTable(int ch)
        {
            var lut = new byte[256];
            float ev = (float)Math.Pow(2, Exposure / 100f * 2f);
            float tt = Temperature / 100f;
            float gain = ch == 0 ? 1 + 0.18f * tt : ch == 2 ? 1 - 0.18f * tt : 1 + 0.03f * tt;
            float k = Contrast / 100f;
            float lo = BalanceLo[ch], hi = Math.Max(lo + 1, BalanceHi[ch]);
            float black = Black, white = Math.Max(Black + 1, White);
            var master = CurveTable(Curves[0]);
            var own = CurveTable(Curves[ch + 1]);
            for (int i = 0; i < 256; i++)
            {
                float v = (i - lo) / (hi - lo);
                v = Clamp01(v);
                if (ev != 1f) { double lin = Math.Pow(v, 2.2) * ev; v = (float)Math.Pow(Math.Min(1.0, lin), 1 / 2.2); }
                v = Clamp01(v * gain);
                v = Clamp01((v * 255f - black) / (white - black));
                if (Gamma != 1f) v = (float)Math.Pow(v, 1f / Gamma);
                if (k > 0) { float s = v * v * (3 - 2 * v); s = s * s * (3 - 2 * s); v = v + k * (s - v) * 0.8f; }
                else if (k < 0) v = v + (-k) * ((0.5f + (v - 0.5f) * 0.45f) - v);
                float x = Clamp01(v) * 255f;
                x = Sample(master, x);
                x = Sample(own, x);
                lut[i] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(x)));
            }
            return lut;
        }

        static float Sample(float[] t, float x)
        {
            int i = (int)x; if (i >= 255) return t[255];
            float f = x - i; return t[i] + (t[i + 1] - t[i]) * f;
        }

        static float Clamp01(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }

        // ganancia según la luminancia (0…255) para recuperar luces y levantar sombras
        public float[] ToneTable()
        {
            var t = new float[256];
            float sh = Shadows / 100f, hl = Highlights / 100f;
            for (int i = 0; i < 256; i++)
            {
                float L = i / 255f;
                float ws = 4f * L * (1 - L) * (1 - L) * 1.7f; // máximo hacia 1/3
                float wh = 4f * (1 - L) * L * L * 1.7f;       // máximo hacia 2/3
                float nl = L + sh * 0.32f * ws + hl * 0.32f * wh;
                t[i] = L < 0.004f ? 1f + Math.Max(0, sh) * 0.6f : Math.Max(0, nl) / L;
            }
            return t;
        }
    }

    // Filtros rápidos: matriz de color 3×3 más desplazamiento
    class Filter
    {
        public string Name;
        public float[] M;      // fila a fila: R', G', B'
        public float Offset;   // se suma a los tres canales (0…255)

        static float[] Id() { return new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }; }

        static float[] Mul(float[] a, float[] b)
        {
            var r = new float[9];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++)
                    r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
            return r;
        }

        static float[] Sat(float s)
        {
            float lr = 0.2126f * (1 - s), lg = 0.7152f * (1 - s), lb = 0.0722f * (1 - s);
            return new float[] { lr + s, lg, lb, lr, lg + s, lb, lr, lg, lb + s };
        }

        static float[] Diag(float r, float g, float b) { return new float[] { r, 0, 0, 0, g, 0, 0, 0, b }; }

        static float[] Mix(float[] a, float[] b, float t) { var r = new float[9]; for (int i = 0; i < 9; i++) r[i] = a[i] + (b[i] - a[i]) * t; return r; }

        static readonly float[] SepiaM = { 0.393f, 0.769f, 0.189f, 0.349f, 0.686f, 0.168f, 0.272f, 0.534f, 0.131f };

        // contraste c alrededor de 128: M·c y desplazamiento 128·(1−c)
        static Filter Make(string name, float[] m, float contrast, float fade)
        {
            var f = new Filter { Name = name, M = new float[9] };
            for (int i = 0; i < 9; i++) f.M[i] = m[i] * contrast * (1 - fade / 255f);
            f.Offset = 128f * (1 - contrast) * (1 - fade / 255f) + fade;
            return f;
        }

        public static readonly Filter[] All = {
            new Filter { Name = "Original", M = Id() },
            Make("Vívido", Sat(1.45f), 1.08f, 0),
            Make("Cálido", Mul(Diag(1.08f, 1.0f, 0.86f), Sat(1.08f)), 1.0f, 0),
            Make("Frío", Mul(Diag(0.9f, 1.0f, 1.1f), Sat(0.95f)), 1.0f, 0),
            Make("Suave", Sat(0.85f), 0.88f, 14),
            Make("Dramático", Sat(0.72f), 1.32f, 0),
            Make("Blanco y negro", Sat(0f), 1.06f, 0),
            Make("Cine negro", Sat(0f), 1.4f, 0),
            Make("Sepia", SepiaM, 1.0f, 0),
            Make("Antiguo", Mix(Id(), SepiaM, 0.55f), 0.92f, 18),
        };

        public bool IsIdentity { get { return Offset == 0 && M.SequenceEqual(Id()); } }
    }

    static class ImageOps
    {
        // ---------- píxeles ----------
        public static byte[] Read(Bitmap b, out int stride)
        {
            var r = new Rectangle(0, 0, b.Width, b.Height);
            var d = b.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            stride = d.Stride;
            var px = new byte[stride * b.Height];
            Marshal.Copy(d.Scan0, px, 0, px.Length);
            b.UnlockBits(d);
            return px;
        }

        public static Bitmap Write(byte[] px, int w, int h, int stride, Bitmap like)
        {
            var o = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            if (like != null) o.SetResolution(like.HorizontalResolution, like.VerticalResolution);
            var d = o.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            if (d.Stride == stride) Marshal.Copy(px, 0, d.Scan0, px.Length);
            else for (int y = 0; y < h; y++) Marshal.Copy(px, y * stride, d.Scan0 + y * d.Stride, Math.Min(stride, d.Stride));
            o.UnlockBits(d);
            return o;
        }

        public static Bitmap Copy(Bitmap src)
        {
            var o = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            o.SetResolution(src.HorizontalResolution, src.VerticalResolution);
            using (var g = Graphics.FromImage(o))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
            }
            return o;
        }

        // ---------- geometría ----------
        public static Bitmap Flip(Bitmap src, bool horizontal)
        {
            var o = Copy(src);
            o.RotateFlip(horizontal ? RotateFlipType.RotateNoneFlipX : RotateFlipType.RotateNoneFlipY);
            return o;
        }

        public static Bitmap Rotate90(Bitmap src, bool clockwise)
        {
            var o = Copy(src);
            o.RotateFlip(clockwise ? RotateFlipType.Rotate90FlipNone : RotateFlipType.Rotate270FlipNone);
            return o;
        }

        // gira la foto «angle» grados alrededor de su centro y se queda con «rect» (en ese espacio girado)
        public static Bitmap CropRotated(Bitmap src, float angle, RectangleF rect)
        {
            int w = Math.Max(1, (int)Math.Round(rect.Width)), h = Math.Max(1, (int)Math.Round(rect.Height));
            var o = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            o.SetResolution(src.HorizontalResolution, src.VerticalResolution);
            using (var g = Graphics.FromImage(o))
            {
                if (Math.Abs(angle) < 0.001f)
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    int x = (int)Math.Round(rect.X), y = (int)Math.Round(rect.Y);
                    g.DrawImage(src, new Rectangle(0, 0, w, h), x, y, w, h, GraphicsUnit.Pixel);
                }
                else
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    float cx = src.Width / 2f, cy = src.Height / 2f;
                    g.TranslateTransform(-rect.X, -rect.Y);
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(angle);
                    g.TranslateTransform(-cx, -cy);
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY); // sin borde oscuro en los cantos
                        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                    }
                }
            }
            return o;
        }

        public static Bitmap Resize(Bitmap src, int w, int h)
        {
            var o = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb);
            o.SetResolution(src.HorizontalResolution, src.VerticalResolution);
            using (var g = Graphics.FromImage(o))
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, o.Width, o.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            return o;
        }

        // copia reducida para la vista previa y las miniaturas
        public static Bitmap Shrink(Bitmap src, int maxSide)
        {
            float s = Math.Min(1f, (float)maxSide / Math.Max(src.Width, src.Height));
            return Resize(src, Math.Max(1, (int)Math.Round(src.Width * s)), Math.Max(1, (int)Math.Round(src.Height * s)));
        }

        // ---------- color ----------
        public static Bitmap Apply(Bitmap src, Adjust a)
        {
            int stride;
            var px = Read(src, out stride);
            ApplyInPlace(px, src.Width, src.Height, stride, a);
            return Write(px, src.Width, src.Height, stride, src);
        }

        public static void ApplyInPlace(byte[] px, int w, int h, int stride, Adjust a)
        {
            byte[] lr = a.ChannelTable(0), lg = a.ChannelTable(1), lb = a.ChannelTable(2);
            float[] tone = a.Highlights != 0 || a.Shadows != 0 ? a.ToneTable() : null;
            var f = Filter.All[Math.Max(0, Math.Min(Filter.All.Length - 1, a.Filter))];
            float[] m = f.IsIdentity ? null : f.M;
            float off = f.Offset;
            float sat = 1 + a.Saturation / 100f;
            bool doSat = a.Saturation != 0;
            Parallel.For(0, h, y =>
            {
                int i = y * stride;
                for (int x = 0; x < w; x++, i += 4)
                {
                    float b = lb[px[i]], g = lg[px[i + 1]], r = lr[px[i + 2]];
                    if (m != null)
                    {
                        float nr = m[0] * r + m[1] * g + m[2] * b + off;
                        float ng = m[3] * r + m[4] * g + m[5] * b + off;
                        float nb = m[6] * r + m[7] * g + m[8] * b + off;
                        r = nr; g = ng; b = nb;
                    }
                    if (tone != null)
                    {
                        float L = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                        int li = L < 0 ? 0 : L > 255 ? 255 : (int)L;
                        float k = tone[li];
                        r *= k; g *= k; b *= k;
                    }
                    if (doSat)
                    {
                        float L = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                        r = L + (r - L) * sat; g = L + (g - L) * sat; b = L + (b - L) * sat;
                    }
                    px[i] = B(b); px[i + 1] = B(g); px[i + 2] = B(r);
                }
            });
            if (a.Sharpness > 0) Sharpen(px, w, h, stride, a.Sharpness / 100f * 1.4f, Math.Max(1, Math.Min(w, h) / 1400));
        }

        static byte B(float v) { return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5f); }

        // máscara de enfoque: original + cantidad · (original − desenfocado)
        static void Sharpen(byte[] px, int w, int h, int stride, float amount, int radius)
        {
            var blur = (byte[])px.Clone();
            BoxBlur(blur, w, h, stride, radius);
            Parallel.For(0, h, y =>
            {
                int i = y * stride;
                for (int x = 0; x < w; x++, i += 4)
                    for (int c = 0; c < 3; c++)
                    {
                        int o = px[i + c];
                        px[i + c] = B(o + amount * (o - blur[i + c]));
                    }
            });
        }

        // desenfoque de caja separable (horizontal y vertical) sobre los tres canales de color
        static void BoxBlur(byte[] px, int w, int h, int stride, int r)
        {
            var tmp = new byte[px.Length];
            Parallel.For(0, h, y =>
            {
                int row = y * stride;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0, n = 0;
                    for (int x = -r; x <= r; x++) if (x >= 0 && x < w) { sum += px[row + x * 4 + c]; n++; }
                    for (int x = 0; x < w; x++)
                    {
                        tmp[row + x * 4 + c] = (byte)(sum / n);
                        int xo = x - r, xi = x + r + 1;
                        if (xo >= 0) { sum -= px[row + xo * 4 + c]; n--; }
                        if (xi < w) { sum += px[row + xi * 4 + c]; n++; }
                    }
                }
            });
            Parallel.For(0, w, x =>
            {
                int col = x * 4;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0, n = 0;
                    for (int y = -r; y <= r; y++) if (y >= 0 && y < h) { sum += tmp[y * stride + col + c]; n++; }
                    for (int y = 0; y < h; y++)
                    {
                        px[y * stride + col + c] = (byte)(sum / n);
                        int yo = y - r, yi = y + r + 1;
                        if (yo >= 0) { sum -= tmp[yo * stride + col + c]; n--; }
                        if (yi < h) { sum += tmp[yi * stride + col + c]; n++; }
                    }
                }
            });
        }

        // histogramas de R, G, B y luminancia (a partir de una muestra)
        public static int[][] Histogram(Bitmap b)
        {
            var hist = new int[4][];
            for (int i = 0; i < 4; i++) hist[i] = new int[256];
            int stride;
            var px = Read(b, out stride);
            long total = (long)b.Width * b.Height;
            int step = Math.Max(1, (int)Math.Sqrt(total / 250000.0));
            for (int y = 0; y < b.Height; y += step)
                for (int x = 0; x < b.Width; x += step)
                {
                    int i = y * stride + x * 4;
                    if (px[i + 3] < 16) continue;
                    int bl = px[i], gr = px[i + 1], rd = px[i + 2];
                    hist[0][rd]++; hist[1][gr]++; hist[2][bl]++;
                    hist[3][(rd * 54 + gr * 183 + bl * 19) >> 8]++;
                }
            return hist;
        }

        static int Percentile(int[] h, double q)
        {
            long total = h.Sum(v => (long)v);
            if (total == 0) return q < 0.5 ? 0 : 255;
            long want = (long)(total * q), acc = 0;
            for (int i = 0; i < 256; i++) { acc += h[i]; if (acc > want) return i; }
            return 255;
        }

        // mejora automática: estira el rango de cada canal (en parte, para no inventar dominantes),
        // corrige los medios hacia un gris medio y añade un poco de contraste y saturación
        public static Adjust AutoEnhance(Bitmap b)
        {
            var hist = Histogram(b);
            var a = new Adjust();
            int llo = Percentile(hist[3], 0.004), lhi = Percentile(hist[3], 0.996);
            for (int c = 0; c < 3; c++)
            {
                int lo = Percentile(hist[c], 0.004), hi = Percentile(hist[c], 0.996);
                float blo = llo + (lo - llo) * 0.6f, bhi = lhi + (hi - lhi) * 0.6f;
                blo = Math.Min(blo, 60); bhi = Math.Max(bhi, 190);
                if (bhi - blo < 80) { blo = 0; bhi = 255; }
                a.BalanceLo[c] = (float)Math.Round(blo);
                a.BalanceHi[c] = (float)Math.Round(bhi);
            }
            // luminancia media después de estirar
            double sum = 0; long n = 0;
            float slo = (a.BalanceLo[0] + a.BalanceLo[1] + a.BalanceLo[2]) / 3f, shi = (a.BalanceHi[0] + a.BalanceHi[1] + a.BalanceHi[2]) / 3f;
            for (int i = 0; i < 256; i++)
            {
                double v = Math.Max(0, Math.Min(1, (i - slo) / Math.Max(1, shi - slo)));
                sum += v * hist[3][i]; n += hist[3][i];
            }
            double mean = n > 0 ? sum / n : 0.5;
            if (mean > 0.02 && mean < 0.98)
            {
                double gamma = Math.Log(mean) / Math.Log(0.46);
                a.Gamma = (float)Math.Round(Math.Max(0.75, Math.Min(1.45, gamma)), 2);
            }
            a.Contrast = 8;
            a.Saturation = 12;
            return a;
        }

        // ---------- tapar zonas ----------
        public static Bitmap Redact(Bitmap src, Rectangle r, bool blur)
        {
            r.Intersect(new Rectangle(0, 0, src.Width, src.Height));
            var o = Copy(src);
            if (r.Width < 2 || r.Height < 2) return o;
            if (!blur)
            {
                int bs = Math.Max(6, Math.Min(r.Width, r.Height) / 10);
                bs = Math.Max(bs, Math.Max(src.Width, src.Height) / 120);
                int stride;
                var px = Read(o, out stride);
                for (int by = r.Top; by < r.Bottom; by += bs)
                    for (int bx = r.Left; bx < r.Right; bx += bs)
                    {
                        int ex = Math.Min(r.Right, bx + bs), ey = Math.Min(r.Bottom, by + bs);
                        long sb = 0, sg = 0, sr = 0, sa = 0, cnt = 0;
                        for (int y = by; y < ey; y++)
                            for (int x = bx, i = y * stride + bx * 4; x < ex; x++, i += 4) { sb += px[i]; sg += px[i + 1]; sr += px[i + 2]; sa += px[i + 3]; cnt++; }
                        byte cb = (byte)(sb / cnt), cg = (byte)(sg / cnt), cr = (byte)(sr / cnt), ca = (byte)(sa / cnt);
                        for (int y = by; y < ey; y++)
                            for (int x = bx, i = y * stride + bx * 4; x < ex; x++, i += 4) { px[i] = cb; px[i + 1] = cg; px[i + 2] = cr; px[i + 3] = ca; }
                    }
                var res = Write(px, o.Width, o.Height, stride, o);
                o.Dispose();
                return res;
            }
            // desenfoque fuerte: se reduce la zona mucho y se vuelve a ampliar con suavizado, dos veces
            // la zona se reduce a unos pocos píxeles de lado: no se puede leer nada, sea del tamaño que sea
            int small = Math.Max(3, Math.Min(10, Math.Min(r.Width, r.Height) / 24));
            float s = (float)small / Math.Min(r.Width, r.Height);
            int sw = Math.Max(2, (int)(r.Width * s)), sh = Math.Max(2, (int)(r.Height * s));
            using (var part = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(part))
                    g.DrawImage(src, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
                Bitmap cur = part;
                for (int pass = 0; pass < 2; pass++)
                {
                    using (var tiny = Resize(cur, sw, sh))
                    {
                        var big = Resize(tiny, r.Width, r.Height);
                        if (cur != part) cur.Dispose();
                        cur = big;
                    }
                }
                using (var g = Graphics.FromImage(o))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(cur, r.X, r.Y, r.Width, r.Height);
                }
                if (cur != part) cur.Dispose();
            }
            return o;
        }
    }
}
