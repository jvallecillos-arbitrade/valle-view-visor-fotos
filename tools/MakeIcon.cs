using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Genera app.ico con varias resoluciones (PNG embebido)
static class MakeIcon
{
    static byte[] Render(int s)
    {
        using (var bmp = new Bitmap(s, s))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float m = Math.Max(1f, s * 0.04f);
                var r = new RectangleF(m, m, s - 2 * m, s - 2 * m);
                float d = s * 0.44f;
                using (var path = new GraphicsPath())
                {
                    path.AddArc(r.X, r.Y, d, d, 180, 90);
                    path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                    path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                    path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    using (var lg = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), Color.FromArgb(76, 194, 255), Color.FromArgb(0, 84, 166)))
                        g.FillPath(lg, path);
                    g.SetClip(path);
                    using (var sun = new SolidBrush(Color.FromArgb(255, 214, 80)))
                        g.FillEllipse(sun, s * 0.60f, s * 0.18f, s * 0.20f, s * 0.20f);
                    using (var w2 = new SolidBrush(Color.FromArgb(160, 255, 255, 255)))
                        g.FillPolygon(w2, new[] { new PointF(s * 0.38f, s), new PointF(s * 0.66f, s * 0.46f), new PointF(s, s * 0.9f), new PointF(s, s) });
                    using (var w1 = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
                        g.FillPolygon(w1, new[] { new PointF(0, s), new PointF(0, s * 0.86f), new PointF(s * 0.34f, s * 0.40f), new PointF(s * 0.78f, s) });
                    g.ResetClip();
                }
            }
            using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
        }
    }

    static void Main(string[] args)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (var s in sizes) pngs.Add(Render(s));
        using (var fs = File.Create(args[0]))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                bw.Write((byte)(s >= 256 ? 0 : s)); bw.Write((byte)(s >= 256 ? 0 : s));
                bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((ushort)1); bw.Write((ushort)32);
                bw.Write((uint)pngs[i].Length); bw.Write((uint)offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) bw.Write(p);
        }
        if (args.Length > 1) using (var b = new Bitmap(new MemoryStream(pngs[pngs.Count - 1]))) b.Save(args[1], ImageFormat.Png);
    }
}
