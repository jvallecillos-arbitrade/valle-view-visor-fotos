using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace VisorFotos
{
    class LoadedImage
    {
        public Bitmap Bitmap;
        public PropertyItem[] Props = new PropertyItem[0];
        public long FileSize;
    }

    static class ImageIO
    {
        public static readonly string[] Extensions = {
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff",
            ".ico", ".webp", ".heic", ".heif", ".avif", ".jxr", ".wdp", ".psd", ".psb", ".svg", ".svgz"
        };
        public static readonly string[] WritableExtensions = { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".tif", ".tiff", ".gif" };

        public static bool IsImage(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return Extensions.Contains(ext);
        }

        public static bool IsWritable(string path)
        {
            return WritableExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        public static string OpenFilter
        {
            get
            {
                string pats = string.Join(";", Extensions.Select(e => "*" + e).ToArray());
                return "Imágenes|" + pats + "|Todos los archivos|*.*";
            }
        }

        public static LoadedImage Load(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            var li = new LoadedImage();
            li.FileSize = data.LongLength;
            if (Psd.Handles(Path.GetExtension(path).ToLowerInvariant()))
            {
                li.Bitmap = Psd.Load(data);
                return li;
            }
            if (Svg.Handles(Path.GetExtension(path).ToLowerInvariant()))
            {
                li.Bitmap = Svg.Load(data);
                return li;
            }
            try
            {
                using (var ms = new MemoryStream(data))
                using (var img = Image.FromStream(ms, false, false))
                {
                    int orient = 1;
                    var keep = new List<PropertyItem>();
                    foreach (var pi in img.PropertyItems)
                    {
                        if (pi.Id == 0x0112) { if (pi.Value != null && pi.Value.Length >= 2) orient = BitConverter.ToUInt16(pi.Value, 0); continue; }
                        if (pi.Id == 0x501B || pi.Id == 0x5090 || pi.Id == 0x5091 || pi.Id == 0x0201 || pi.Id == 0x0202) continue; // miniaturas
                        if (pi.Id == 0xA002 || pi.Id == 0xA003) continue; // dimensiones
                        keep.Add(pi);
                    }
                    li.Props = keep.ToArray();
                    li.Bitmap = ToPArgb(img);
                    ApplyOrientation(li.Bitmap, orient);
                    return li;
                }
            }
            catch (Exception)
            {
                li.Bitmap = LoadWic(data);
                return li;
            }
        }

        static Bitmap ToPArgb(Image img)
        {
            var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppPArgb);
            bmp.SetResolution(96, 96);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
            }
            return bmp;
        }

        static void ApplyOrientation(Bitmap bmp, int o)
        {
            switch (o)
            {
                case 2: bmp.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                case 3: bmp.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                case 4: bmp.RotateFlip(RotateFlipType.RotateNoneFlipY); break;
                case 5: bmp.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                case 6: bmp.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                case 7: bmp.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                case 8: bmp.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
            }
        }

        // Formatos modernos (WebP, HEIC, AVIF...) a través de los códecs WIC de Windows
        static Bitmap LoadWic(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(ms,
                    System.Windows.Media.Imaging.BitmapCreateOptions.None,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var frame = dec.Frames[0];
                var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight;
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                bmp.SetResolution(96, 96);
                var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try { conv.CopyPixels(System.Windows.Int32Rect.Empty, bd.Scan0, bd.Stride * h, bd.Stride); }
                finally { bmp.UnlockBits(bd); }
                try
                {
                    var meta = frame.Metadata as System.Windows.Media.Imaging.BitmapMetadata;
                    if (meta != null)
                    {
                        object o = meta.GetQuery("System.Photo.Orientation");
                        if (o != null) ApplyOrientation(bmp, Convert.ToInt32(o));
                    }
                }
                catch { }
                return bmp;
            }
        }

        public static void Save(Bitmap bmp, PropertyItem[] props, string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string tmp = path + ".tmp-visor";
            if (ext == ".jpg" || ext == ".jpeg" || ext == ".jpe" || ext == ".jfif")
            {
                using (var rgb = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb))
                {
                    rgb.SetResolution(bmp.HorizontalResolution, bmp.VerticalResolution);
                    using (var g = Graphics.FromImage(rgb))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    }
                    if (props != null) foreach (var p in props) { try { rgb.SetPropertyItem(p); } catch { } }
                    var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    using (var ep = new EncoderParameters(1))
                    {
                        ep.Param[0] = new EncoderParameter(Encoder.Quality, 95L);
                        rgb.Save(tmp, codec, ep);
                    }
                }
            }
            else
            {
                ImageFormat fmt = ImageFormat.Png;
                if (ext == ".bmp") fmt = ImageFormat.Bmp;
                else if (ext == ".tif" || ext == ".tiff") fmt = ImageFormat.Tiff;
                else if (ext == ".gif") fmt = ImageFormat.Gif;
                using (var argb = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(argb))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.DrawImage(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    }
                    argb.Save(tmp, fmt);
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);

        public static List<string> SiblingImages(string file)
        {
            var list = new List<string>();
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(file));
                foreach (var f in Directory.GetFiles(dir))
                    if (IsImage(f)) list.Add(f);
                list.Sort((a, b) => StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)));
            }
            catch { }
            return list;
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }
    }
}
