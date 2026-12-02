using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VisorFotos
{
    // Fondo de las imágenes con transparencia (logotipos, iconos, SVG, PNG recortados).
    // Sobre el gris oscuro de la app, un logotipo negro no se ve: en «auto» se pone detrás un
    // fondo claro de cuadros si lo que se ve de la imagen es oscuro. «light» lo pone siempre y
    // «dark» nunca. Se guarda en view.alphaBg; la tecla F cambia entre claro y oscuro.
    static class Backdrop
    {
        public static string Mode
        {
            get
            {
                string m = Settings.Get("view.alphaBg", "auto");
                return m == "light" || m == "dark" ? m : "auto";
            }
        }

        public static bool WantsLight(bool hasAlpha, bool dark)
        {
            if (!hasAlpha) return false;
            string m = Mode;
            return m == "light" || (m == "auto" && dark);
        }

        // ¿Tiene zonas transparentes de verdad? ¿Lo que se ve es oscuro?
        // Se mira una muestra de píxeles (como mucho unos 250.000), así que es rápido.
        public static void Analyze(Bitmap bmp, out bool hasAlpha, out bool dark)
        {
            hasAlpha = false; dark = false;
            if (bmp == null || !Image.IsAlphaPixelFormat(bmp.PixelFormat)) return;
            int w = bmp.Width, h = bmp.Height;
            int step = Math.Max(1, (int)Math.Sqrt((double)w * h / 250000.0));
            var rect = new Rectangle(0, 0, w, h);
            BitmapData bd;
            try { bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb); }
            catch (Exception) { return; }
            long samples = 0, clear = 0;
            double lum = 0, weight = 0;
            var row = new byte[w * 4];
            try
            {
                for (int y = 0; y < h; y += step)
                {
                    Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, w * 4);
                    for (int x = 0; x < w; x += step)
                    {
                        int i = x * 4;
                        int a = row[i + 3];
                        samples++;
                        if (a < 250) clear++;
                        if (a < 40) continue;
                        double l = (0.114 * row[i] + 0.587 * row[i + 1] + 0.299 * row[i + 2]) / 255.0;
                        lum += l * a; weight += a;
                    }
                }
            }
            finally { bmp.UnlockBits(bd); }
            // unas esquinas redondeadas no cuentan: hace falta al menos un 2 % transparente
            hasAlpha = samples > 0 && clear * 50 >= samples;
            dark = weight > 0 && lum / weight < 0.42;
        }

        // Cuadros claros, como en los programas de diseño
        public static void Paint(Graphics g, RectangleF r)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            int c = Theme.S(8);
            using (var tile = new Bitmap(c * 2, c * 2))
            {
                using (var tg = Graphics.FromImage(tile))
                {
                    tg.Clear(Color.White);
                    using (var b = new SolidBrush(Color.FromArgb(226, 228, 232)))
                    {
                        tg.FillRectangle(b, c, 0, c, c);
                        tg.FillRectangle(b, 0, c, c, c);
                    }
                }
                using (var brush = new TextureBrush(tile, WrapMode.Tile))
                {
                    brush.TranslateTransform(r.X, r.Y);
                    var old = g.SmoothingMode;
                    g.SmoothingMode = SmoothingMode.None;
                    g.FillRectangle(brush, r);
                    g.SmoothingMode = old;
                }
            }
        }
    }
}
