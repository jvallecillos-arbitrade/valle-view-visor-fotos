using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace VisorFotos
{
    // Lee la imagen combinada que Photoshop guarda dentro de los PSD y PSB («Maximizar compatibilidad», activo por defecto).
    // Admite RGB, CMYK, escala de grises, duotono e indexado, de 8 o 16 bits, sin comprimir o con RLE.
    static class Psd
    {
        public static bool Handles(string ext) { return ext == ".psd" || ext == ".psb"; }

        public static Bitmap Load(byte[] d)
        {
            int pos = 0;
            if (U32(d, ref pos) != 0x38425053) throw new InvalidDataException("No es un archivo de Photoshop.");
            int version = U16(d, ref pos);
            if (version != 1 && version != 2) throw new InvalidDataException("Versión de PSD desconocida.");
            bool big = version == 2;
            pos += 6;
            int channels = U16(d, ref pos);
            int height = (int)U32(d, ref pos), width = (int)U32(d, ref pos);
            int depth = U16(d, ref pos), mode = U16(d, ref pos);
            if (width <= 0 || height <= 0 || channels <= 0) throw new InvalidDataException("PSD vacío.");
            if (depth != 8 && depth != 16) throw new NotSupportedException("PSD de " + depth + " bits.");

            long cmLen = U32(d, ref pos);
            int palette = pos;
            pos = Checked(pos + cmLen, d);
            long resLen = U32(d, ref pos);
            pos = Checked(pos + resLen, d);
            long lmLen = big ? (long)U64(d, ref pos) : U32(d, ref pos);
            int lmEnd = Checked(pos + lmLen, d);
            int layerCount = 0;
            if (lmLen >= (big ? 10 : 6))
            {
                long liLen = big ? (long)U64(d, ref pos) : U32(d, ref pos);
                if (liLen >= 2) layerCount = (short)U16(d, ref pos);
            }
            pos = lmEnd;
            int comp = U16(d, ref pos);

            int colorCh;
            switch (mode)
            {
                case 3: colorCh = 3; break;           // RGB
                case 4: colorCh = 4; break;           // CMYK
                case 1: case 8: case 2: colorCh = 1; break; // grises, duotono, indexado
                default: throw new NotSupportedException("Modo de color de PSD no admitido (" + mode + ").");
            }
            if (channels < colorCh) throw new InvalidDataException("Faltan canales en el PSD.");
            if (mode == 2 && cmLen < 768) throw new InvalidDataException("Falta la paleta del PSD.");
            // con capas, un número de capas negativo indica que el primer canal extra es la transparencia de la imagen combinada
            bool alpha = layerCount < 0 && channels > colorCh;
            int need = colorCh + (alpha ? 1 : 0);

            int bpc = depth / 8;
            int rowBytes = width * bpc;
            var planes = new byte[need][];
            for (int c = 0; c < need; c++) planes[c] = new byte[width * height];
            var row = new byte[rowBytes];

            if (comp == 0)
            {
                for (int c = 0; c < channels && c < need; c++)
                    for (int y = 0; y < height; y++)
                    {
                        if (pos + rowBytes > d.Length) throw new InvalidDataException("PSD incompleto.");
                        Reduce(d, pos, planes[c], y * width, width, bpc);
                        pos += rowBytes;
                    }
            }
            else if (comp == 1)
            {
                int countSize = big ? 4 : 2;
                int table = pos;
                long total = (long)channels * height;
                pos = Checked(pos + total * countSize, d);
                for (int c = 0; c < need; c++)
                    for (int y = 0; y < height; y++)
                    {
                        int ti = table + (c * height + y) * countSize;
                        int len = big ? (int)BE32(d, ti) : BE16(d, ti);
                        if (pos + len > d.Length) throw new InvalidDataException("PSD incompleto.");
                        UnpackBits(d, pos, len, row);
                        Reduce(row, 0, planes[c], y * width, width, bpc);
                        pos += len;
                    }
            }
            else throw new NotSupportedException("PSD comprimido con ZIP.");

            var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            bmp.SetResolution(96, 96);
            var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var line = new byte[width * 4];
                for (int y = 0; y < height; y++)
                {
                    int o = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        int i = o + x;
                        int r, g, b;
                        if (mode == 3) { r = planes[0][i]; g = planes[1][i]; b = planes[2][i]; }
                        else if (mode == 4)
                        {
                            // Photoshop guarda el CMYK invertido (255 = sin tinta)
                            int k = planes[3][i];
                            r = planes[0][i] * k / 255; g = planes[1][i] * k / 255; b = planes[2][i] * k / 255;
                        }
                        else if (mode == 2)
                        {
                            int p = planes[0][i];
                            r = d[palette + p]; g = d[palette + 256 + p]; b = d[palette + 512 + p];
                        }
                        else { r = g = b = planes[0][i]; }
                        int a = alpha ? planes[colorCh][i] : 255;
                        if (a < 255) { r = r * a / 255; g = g * a / 255; b = b * a / 255; }
                        int q = x * 4;
                        line[q] = (byte)b; line[q + 1] = (byte)g; line[q + 2] = (byte)r; line[q + 3] = (byte)a;
                    }
                    Marshal.Copy(line, 0, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), line.Length);
                }
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        // pasa una fila a 8 bits (de 16 bits se queda con el byte alto)
        static void Reduce(byte[] src, int at, byte[] dst, int to, int width, int bpc)
        {
            if (bpc == 1) { Buffer.BlockCopy(src, at, dst, to, width); return; }
            for (int x = 0; x < width; x++) dst[to + x] = src[at + x * 2];
        }

        // compresión PackBits de cada fila
        static void UnpackBits(byte[] src, int at, int len, byte[] dst)
        {
            int end = at + len, o = 0;
            while (at < end && o < dst.Length)
            {
                int n = (sbyte)src[at++];
                if (n >= 0)
                {
                    int cnt = Math.Min(n + 1, Math.Min(dst.Length - o, end - at));
                    Buffer.BlockCopy(src, at, dst, o, cnt);
                    at += n + 1; o += cnt;
                }
                else if (n != -128)
                {
                    if (at >= end) break;
                    byte v = src[at++];
                    int cnt = Math.Min(1 - n, dst.Length - o);
                    for (int i = 0; i < cnt; i++) dst[o++] = v;
                }
            }
            while (o < dst.Length) dst[o++] = 0;
        }

        static int Checked(long p, byte[] d)
        {
            if (p < 0 || p > d.Length) throw new InvalidDataException("PSD incompleto.");
            return (int)p;
        }

        static int U16(byte[] d, ref int p) { if (p + 2 > d.Length) throw new InvalidDataException("PSD incompleto."); int v = BE16(d, p); p += 2; return v; }
        static uint U32(byte[] d, ref int p) { if (p + 4 > d.Length) throw new InvalidDataException("PSD incompleto."); uint v = BE32(d, p); p += 4; return v; }
        static ulong U64(byte[] d, ref int p)
        {
            if (p + 8 > d.Length) throw new InvalidDataException("PSD incompleto.");
            ulong v = ((ulong)BE32(d, p) << 32) | BE32(d, p + 4);
            p += 8;
            return v;
        }
        static int BE16(byte[] d, int p) { return (d[p] << 8) | d[p + 1]; }
        static uint BE32(byte[] d, int p) { return (uint)((d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3]); }
    }
}
