using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace VisorFotos
{
    // Vista simplificada de documentos de Word, Excel y PowerPoint (.docx, .xlsx, .pptx).
    // Se leen directamente (son un ZIP con XML) y se convierten a HTML para el visor:
    // sin Office, sin macros y sin pedir nada a internet (los vínculos e imágenes externas se ignoran).
    // Así se pueden ver los adjuntos que Windows y Office bloquean por venir de internet.
    static class OfficeDoc
    {
        static readonly string[] WordExts = { ".docx", ".docm", ".dotx", ".dotm" };
        static readonly string[] ExcelExts = { ".xlsx", ".xlsm", ".xltx", ".xltm" };
        static readonly string[] PowerPointExts = { ".pptx", ".pptm", ".ppsx", ".ppsm", ".potx", ".potm" };

        public static bool Handles(string ext)
        {
            return WordExts.Contains(ext) || ExcelExts.Contains(ext) || PowerPointExts.Contains(ext);
        }

        public class Result
        {
            public List<string> Names = new List<string>(); // hojas de Excel (una página por hoja); en Word y PowerPoint, una sola
            public List<string> Pages = new List<string>();
            public string Note = "";                        // lo que no se muestra
            public bool Wide;                               // Excel: mejor una ventana ancha
        }

        public static Result Load(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            using (var pkg = new Pkg(path))
            {
                if (WordExts.Contains(ext)) return new WordDoc(pkg).Render();
                if (ExcelExts.Contains(ext)) return new ExcelDoc(pkg).Render();
                return new SlideDoc(pkg).Render();
            }
        }

        // ---------- utilidades comunes ----------

        public static string Enc(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        public static string Attr(XElement e, string local)
        {
            if (e == null) return null;
            foreach (var a in e.Attributes()) if (a.Name.LocalName == local) return a.Value;
            return null;
        }

        public static string Val(XElement e) { return Attr(e, "val"); }

        // r:id (las diapositivas también tienen un «id» numérico sin espacio de nombres)
        public static string RelId(XElement e)
        {
            if (e == null) return null;
            foreach (var a in e.Attributes()) if (a.Name.LocalName == "id" && a.Name.Namespace != XNamespace.None) return a.Value;
            return null;
        }

        public static XElement Child(XElement e, string local)
        {
            if (e == null) return null;
            foreach (var c in e.Elements()) if (c.Name.LocalName == local) return c;
            return null;
        }

        public static IEnumerable<XElement> Children(XElement e, string local)
        {
            if (e == null) yield break;
            foreach (var c in e.Elements()) if (c.Name.LocalName == local) yield return c;
        }

        public static XElement Desc(XElement e, string local)
        {
            if (e == null) return null;
            foreach (var c in e.Descendants()) if (c.Name.LocalName == local) return c;
            return null;
        }

        public static double Num(string s, double def)
        {
            double d;
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : def;
        }

        // <w:b/> = sí; <w:b w:val="0"/> = no
        public static bool On(XElement e)
        {
            if (e == null) return false;
            string v = Val(e);
            return v == null || !(v == "0" || v == "false" || v == "off" || v == "none");
        }

        // atributo booleano: "1", "true" u "on"
        public static bool On2(string v) { return v == "1" || v == "true" || v == "on"; }

        public static string Css(Color c) { return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2"); }

        public static string Hex(string v)
        {
            if (string.IsNullOrEmpty(v) || v == "auto") return null;
            if (v.Length == 8) v = v.Substring(2); // ARGB de Excel
            if (v.Length != 6) return null;
            foreach (char ch in v) if (!Uri.IsHexDigit(ch)) return null;
            return "#" + v.ToLowerInvariant();
        }

        public const string Head =
            "<!DOCTYPE html><html><head><meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\"><meta charset=\"utf-8\">" +
            "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\">";

        // ---------- imágenes: se incrustan como data: (nunca se piden fuera) ----------

        public class Images
        {
            readonly Pkg pkg;
            long total;
            public int Skipped;
            public Images(Pkg pkg) { this.pkg = pkg; }

            public string Tag(string part, double wPx, double hPx)
            {
                string uri = part == null ? null : Uri(part, wPx);
                if (uri == null) { Skipped++; return "<span class=\"ph\">[Imagen]</span>"; }
                string size = wPx > 0 ? "width:" + Math.Round(wPx) + "px;" : "";
                return "<img src=\"" + uri + "\" style=\"" + size + "max-width:100%\">";
            }

            string Uri(string part, double wPx)
            {
                if (total > 60L << 20) return null;
                byte[] data = pkg.Bytes(part, 40L << 20);
                if (data == null) return null;
                try
                {
                    using (var ms = new MemoryStream(data))
                    using (var img = Image.FromStream(ms))
                    {
                        string ext = Path.GetExtension(part).ToLowerInvariant();
                        bool web = ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif";
                        int max = 1600;
                        bool big = img.Width > max || img.Height > max || data.Length > (1 << 20);
                        if (web && !big && !(img is Metafile))
                        {
                            total += data.Length;
                            string mime = ext == ".png" ? "image/png" : ext == ".gif" ? "image/gif" : "image/jpeg";
                            return "data:" + mime + ";base64," + Convert.ToBase64String(data);
                        }
                        // EMF, WMF, TIFF o demasiado grande: se pasa a PNG o JPG de un tamaño razonable
                        double w = img.Width, h = img.Height;
                        if (img is Metafile && wPx > 0) { h = h * (wPx * 2 / w); w = wPx * 2; }
                        double s = Math.Min(1.0, Math.Min(max / w, max / h));
                        int bw = Math.Max(1, (int)(w * s)), bh = Math.Max(1, (int)(h * s));
                        using (var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb))
                        {
                            using (var g = Graphics.FromImage(bmp))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                g.DrawImage(img, 0, 0, bw, bh);
                            }
                            bool alpha = Image.IsAlphaPixelFormat(img.PixelFormat) || img is Metafile || ext == ".png" || ext == ".gif";
                            using (var outMs = new MemoryStream())
                            {
                                if (alpha) bmp.Save(outMs, ImageFormat.Png);
                                else
                                {
                                    var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                                    using (var ps = new EncoderParameters(1))
                                    {
                                        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                                        bmp.Save(outMs, enc, ps);
                                    }
                                }
                                var bytes = outMs.ToArray();
                                total += bytes.Length;
                                return "data:" + (alpha ? "image/png" : "image/jpeg") + ";base64," + Convert.ToBase64String(bytes);
                            }
                        }
                    }
                }
                catch { return null; }
            }
        }

        // ---------- colores del tema (Excel y PowerPoint los usan mucho) ----------

        public static List<Color> ThemeColors(Pkg pkg, string themePart)
        {
            var list = new List<Color>();
            var doc = themePart != null ? pkg.Xml(themePart) : null;
            var scheme = doc != null ? Desc(doc.Root, "clrScheme") : null;
            if (scheme == null) return list;
            foreach (var name in new[] { "dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" })
            {
                var e = Child(scheme, name);
                Color c = Color.Black;
                var srgb = Desc(e, "srgbClr");
                var sys = Desc(e, "sysClr");
                string hex = srgb != null ? Val(srgb) : sys != null ? Attr(sys, "lastClr") : null;
                if (hex != null && hex.Length == 6)
                    try { c = ColorTranslator.FromHtml("#" + hex); } catch { }
                list.Add(c);
            }
            return list;
        }

        public static Color Tint(Color c, double tint)
        {
            if (tint == 0) return c;
            Func<int, int> f = v => tint > 0 ? (int)Math.Round(v + (255 - v) * tint) : (int)Math.Round(v * (1 + tint));
            return Color.FromArgb(Clamp(f(c.R)), Clamp(f(c.G)), Clamp(f(c.B)));
        }

        static int Clamp(int v) { return Math.Max(0, Math.Min(255, v)); }
    }

    // El ZIP del documento: partes XML (sin DTD ni entidades externas) y relaciones
    class Pkg : IDisposable
    {
        readonly FileStream fs;
        readonly ZipArchive zip;
        readonly Dictionary<string, ZipArchiveEntry> entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

        public Pkg(string path)
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try
            {
                zip = new ZipArchive(fs, ZipArchiveMode.Read);
            }
            catch (InvalidDataException)
            {
                fs.Dispose();
                throw new NotSupportedException("no es un documento de Office moderno (puede que esté cifrado con contraseña o sea de una versión antigua)");
            }
            foreach (var e in zip.Entries) entries[e.FullName.TrimStart('/')] = e;
        }

        public bool Has(string part) { return part != null && entries.ContainsKey(part); }

        public byte[] Bytes(string part, long max)
        {
            ZipArchiveEntry e;
            if (part == null || !entries.TryGetValue(part, out e) || e.Length > max) return null;
            using (var s = e.Open())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[81920];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > max) return null; // tamaño declarado falso (bomba ZIP)
                }
                return ms.ToArray();
            }
        }

        public static XmlReaderSettings Safe
        {
            get { return new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true }; }
        }

        public XDocument Xml(string part)
        {
            ZipArchiveEntry e;
            if (part == null || !entries.TryGetValue(part, out e)) return null;
            if (e.Length > (200L << 20)) throw new NotSupportedException("el documento es demasiado grande");
            using (var s = e.Open())
            using (var r = XmlReader.Create(s, Safe))
                return XDocument.Load(r, LoadOptions.PreserveWhitespace);
        }

        public Stream Open(string part)
        {
            ZipArchiveEntry e;
            return part != null && entries.TryGetValue(part, out e) ? e.Open() : null;
        }

        // relaciones de una parte: id → parte de destino (las externas no se devuelven)
        public Dictionary<string, string> Rels(string part)
        {
            var map = new Dictionary<string, string>();
            string dir = part.Contains('/') ? part.Substring(0, part.LastIndexOf('/')) : "";
            string relPart = (dir.Length > 0 ? dir + "/" : "") + "_rels/" + part.Substring(part.LastIndexOf('/') + 1) + ".rels";
            var doc = Xml(relPart);
            if (doc == null) return map;
            foreach (var r in doc.Root.Elements())
            {
                if (OfficeDoc.Attr(r, "TargetMode") == "External") continue;
                string id = OfficeDoc.Attr(r, "Id"), target = OfficeDoc.Attr(r, "Target");
                if (id == null || target == null) continue;
                map[id] = Resolve(dir, target);
            }
            return map;
        }

        public string RelOfType(string part, string typeEnd)
        {
            string dir = part.Contains('/') ? part.Substring(0, part.LastIndexOf('/')) : "";
            string relPart = (dir.Length > 0 ? dir + "/" : "") + "_rels/" + part.Substring(part.LastIndexOf('/') + 1) + ".rels";
            var doc = Xml(relPart);
            if (doc == null) return null;
            foreach (var r in doc.Root.Elements())
            {
                string type = OfficeDoc.Attr(r, "Type") ?? "";
                if (type.EndsWith(typeEnd, StringComparison.OrdinalIgnoreCase) && OfficeDoc.Attr(r, "TargetMode") != "External")
                    return Resolve(dir, OfficeDoc.Attr(r, "Target"));
            }
            return null;
        }

        public static string Resolve(string dir, string target)
        {
            target = Uri.UnescapeDataString(target.Replace('\\', '/'));
            var parts = new List<string>();
            if (!target.StartsWith("/") && dir.Length > 0) parts.AddRange(dir.Split('/'));
            foreach (var p in target.TrimStart('/').Split('/'))
            {
                if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                else if (p != "." && p.Length > 0) parts.Add(p);
            }
            return string.Join("/", parts);
        }

        // la parte principal según [Content_Types] / _rels/.rels
        public string Main()
        {
            var doc = Xml("_rels/.rels");
            if (doc == null) return null;
            foreach (var r in doc.Root.Elements())
                if ((OfficeDoc.Attr(r, "Type") ?? "").EndsWith("/officeDocument"))
                    return Resolve("", OfficeDoc.Attr(r, "Target"));
            return null;
        }

        public void Dispose()
        {
            if (zip != null) zip.Dispose();
            fs.Dispose();
        }
    }

    // =============================================================================================
    // Word
    // =============================================================================================

    class WordDoc
    {
        readonly Pkg pkg;
        readonly StringBuilder sb = new StringBuilder();
        string main;
        Dictionary<string, string> rels;
        OfficeDoc.Images images;
        readonly Dictionary<string, XElement> styles = new Dictionary<string, XElement>();
        string defaultPara;
        XElement defRPr, defPPr;
        readonly Dictionary<string, string> numToAbs = new Dictionary<string, string>();
        readonly Dictionary<string, XElement> absNums = new Dictionary<string, XElement>();
        readonly Dictionary<string, int[]> counters = new Dictionary<string, int[]>();
        List<string> themeFonts = new List<string>(); // menor, mayor
        int charts, depth;

        public WordDoc(Pkg pkg) { this.pkg = pkg; }

        class RunFmt
        {
            public bool B, I, U, S, Caps, Hidden;
            public double Size = 11;
            public string Font = "Calibri", Color, Highlight, Vert;
            public RunFmt Clone() { return (RunFmt)MemberwiseClone(); }
        }

        class ParaFmt
        {
            public string Align;
            public double Before, After = 0, Line = 1.0, LineExact, Left, Right, First;
            public string NumId, Ilvl = "0";
            public string Shading;
        }

        public OfficeDoc.Result Render()
        {
            main = pkg.Main() ?? "word/document.xml";
            var doc = pkg.Xml(main);
            if (doc == null) throw new NotSupportedException("no se encuentra el texto del documento");
            rels = pkg.Rels(main);
            images = new OfficeDoc.Images(pkg);
            LoadTheme();
            LoadStyles();
            LoadNumbering();

            var body = OfficeDoc.Child(doc.Root, "body");
            var sect = OfficeDoc.Child(body, "sectPr");
            double pageW = 816, padL = 96, padR = 96, padT = 96;
            if (sect != null)
            {
                var sz = OfficeDoc.Child(sect, "pgSz");
                var mar = OfficeDoc.Child(sect, "pgMar");
                if (sz != null) pageW = OfficeDoc.Num(OfficeDoc.Attr(sz, "w"), 12240) / 15.0;
                if (mar != null)
                {
                    padL = OfficeDoc.Num(OfficeDoc.Attr(mar, "left"), 1440) / 15.0;
                    padR = OfficeDoc.Num(OfficeDoc.Attr(mar, "right"), 1440) / 15.0;
                    padT = Math.Max(24, OfficeDoc.Num(OfficeDoc.Attr(mar, "top"), 1440) / 15.0);
                }
            }
            pageW = Math.Max(400, Math.Min(1400, pageW));
            var baseRun = BaseRun();

            sb.Append(OfficeDoc.Head).Append("<style>");
            sb.Append("html,body{margin:0;background:#141619}");
            sb.Append(".page{background:#fff;color:#000;width:").Append(Px(pageW - padL - padR)).Append(";max-width:none;margin:20px auto;padding:")
              .Append(Px(padT)).Append(' ').Append(Px(padR)).Append(' ').Append(Px(padT)).Append(' ').Append(Px(padL))
              .Append(";box-shadow:0 2px 14px rgba(0,0,0,.6);font-family:").Append(Family(baseRun.Font)).Append(";font-size:").Append(Pt(baseRun.Size)).Append('}');
            sb.Append(".p{white-space:pre-wrap;word-wrap:break-word;margin:0}");
            sb.Append("table{border-collapse:collapse;margin:2pt 0}td{padding:1pt 5pt;vertical-align:top}");
            sb.Append("td.g{border:1px solid #000}td.l{border:1px dotted #ccc}");
            sb.Append("img{vertical-align:bottom}.ph{color:#777;background:#f1f1f1;border:1px dashed #bbb;padding:1px 6px;font:9pt Segoe UI}");
            sb.Append(".tb{border:1px dashed #ccc;padding:4px 6px;margin:4px 0}.pb{border-top:1px dashed #bbb;margin:12pt 0}");
            sb.Append("</style></head><body><div class=\"page\">");
            Block(body);
            sb.Append("</div></body></html>");

            var res = new OfficeDoc.Result();
            res.Names.Add("Documento");
            res.Pages.Add(sb.ToString());
            var notes = new List<string>();
            if (charts > 0) notes.Add(charts == 1 ? "un gráfico" : charts + " gráficos");
            if (images.Skipped > 0) notes.Add(images.Skipped == 1 ? "una imagen" : images.Skipped + " imágenes");
            if (notes.Count > 0) res.Note = "No se muestran " + string.Join(" ni ", notes) + ".";
            return res;
        }

        static string Px(double v) { return Math.Round(v).ToString(CultureInfo.InvariantCulture) + "px"; }
        static string Pt(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture) + "pt"; }
        static string Family(string f) { return "'" + (f ?? "Calibri").Replace("'", "") + "',Calibri,Arial,sans-serif"; }

        // ---------- estilos ----------

        void LoadTheme()
        {
            var t = pkg.RelOfType(main, "/theme");
            var doc = t != null ? pkg.Xml(t) : null;
            var fs = doc != null ? OfficeDoc.Desc(doc.Root, "fontScheme") : null;
            string minor = null, major = null;
            if (fs != null)
            {
                minor = OfficeDoc.Attr(OfficeDoc.Child(OfficeDoc.Child(fs, "minorFont"), "latin"), "typeface");
                major = OfficeDoc.Attr(OfficeDoc.Child(OfficeDoc.Child(fs, "majorFont"), "latin"), "typeface");
            }
            themeFonts = new List<string> { minor ?? "Calibri", major ?? "Calibri Light" };
        }

        void LoadStyles()
        {
            var part = pkg.RelOfType(main, "/styles");
            var doc = part != null ? pkg.Xml(part) : null;
            if (doc == null) return;
            var dd = OfficeDoc.Child(doc.Root, "docDefaults");
            defRPr = OfficeDoc.Child(OfficeDoc.Child(dd, "rPrDefault"), "rPr");
            defPPr = OfficeDoc.Child(OfficeDoc.Child(dd, "pPrDefault"), "pPr");
            foreach (var st in OfficeDoc.Children(doc.Root, "style"))
            {
                string id = OfficeDoc.Attr(st, "styleId");
                if (id == null) continue;
                styles[id] = st;
                if (OfficeDoc.Attr(st, "type") == "paragraph" && OfficeDoc.On2(OfficeDoc.Attr(st, "default"))) defaultPara = id;
            }
        }

        List<XElement> Chain(string id)
        {
            var list = new List<XElement>();
            var seen = new HashSet<string>();
            while (id != null && seen.Add(id))
            {
                XElement st;
                if (!styles.TryGetValue(id, out st)) break;
                list.Insert(0, st);
                id = OfficeDoc.Val(OfficeDoc.Child(st, "basedOn"));
            }
            return list;
        }

        void LoadNumbering()
        {
            var part = pkg.RelOfType(main, "/numbering");
            var doc = part != null ? pkg.Xml(part) : null;
            if (doc == null) return;
            foreach (var a in OfficeDoc.Children(doc.Root, "abstractNum"))
            {
                string id = OfficeDoc.Attr(a, "abstractNumId");
                if (id != null) absNums[id] = a;
            }
            foreach (var n in OfficeDoc.Children(doc.Root, "num"))
            {
                string id = OfficeDoc.Attr(n, "numId");
                string abs = OfficeDoc.Val(OfficeDoc.Child(n, "abstractNumId"));
                if (id != null && abs != null) numToAbs[id] = abs;
            }
        }

        XElement Level(string numId, string ilvl)
        {
            string abs;
            XElement a;
            if (numId == null || !numToAbs.TryGetValue(numId, out abs) || !absNums.TryGetValue(abs, out a)) return null;
            // estilos de lista que remiten a otra numeración
            var link = OfficeDoc.Val(OfficeDoc.Child(a, "numStyleLink"));
            if (link != null)
            {
                XElement st;
                if (styles.TryGetValue(link, out st))
                {
                    var np = OfficeDoc.Child(OfficeDoc.Child(st, "pPr"), "numPr");
                    string other = OfficeDoc.Val(OfficeDoc.Child(np, "numId"));
                    if (other != null && other != numId && numToAbs.TryGetValue(other, out abs) && absNums.TryGetValue(abs, out a)) { }
                }
            }
            foreach (var l in OfficeDoc.Children(a, "lvl")) if (OfficeDoc.Attr(l, "ilvl") == ilvl) return l;
            return null;
        }

        RunFmt BaseRun()
        {
            var f = new RunFmt();
            f.Font = themeFonts.Count > 0 ? themeFonts[0] : "Calibri";
            ApplyR(defRPr, f);
            return f;
        }

        void ApplyR(XElement rPr, RunFmt f)
        {
            if (rPr == null) return;
            foreach (var e in rPr.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "b": f.B = OfficeDoc.On(e); break;
                    case "i": f.I = OfficeDoc.On(e); break;
                    case "u": f.U = OfficeDoc.Val(e) != "none" && OfficeDoc.Val(e) != null; break;
                    case "strike": case "dstrike": f.S = OfficeDoc.On(e); break;
                    case "caps": f.Caps = OfficeDoc.On(e); break;
                    case "vanish": f.Hidden = OfficeDoc.On(e); break;
                    case "sz": f.Size = OfficeDoc.Num(OfficeDoc.Val(e), f.Size * 2) / 2; break;
                    case "color": { var c = OfficeDoc.Hex(OfficeDoc.Val(e)); if (c != null) f.Color = c; else if (OfficeDoc.Val(e) == "auto") f.Color = null; } break;
                    case "highlight": f.Highlight = HighlightColor(OfficeDoc.Val(e)); break;
                    case "shd": { var c = OfficeDoc.Hex(OfficeDoc.Attr(e, "fill")); if (c != null) f.Highlight = c; } break;
                    case "vertAlign": { var v = OfficeDoc.Val(e); f.Vert = v == "superscript" ? "super" : v == "subscript" ? "sub" : null; } break;
                    case "rFonts":
                        {
                            string a = OfficeDoc.Attr(e, "ascii") ?? OfficeDoc.Attr(e, "hAnsi");
                            string th = OfficeDoc.Attr(e, "asciiTheme") ?? OfficeDoc.Attr(e, "hAnsiTheme");
                            if (th != null && themeFonts.Count == 2) f.Font = th.StartsWith("major") ? themeFonts[1] : themeFonts[0];
                            else if (a != null) f.Font = a;
                        }
                        break;
                }
            }
        }

        static string HighlightColor(string v)
        {
            switch (v)
            {
                case "yellow": return "#ffff00"; case "green": return "#00ff00"; case "cyan": return "#00ffff";
                case "magenta": return "#ff00ff"; case "blue": return "#0000ff"; case "red": return "#ff0000";
                case "darkBlue": return "#000080"; case "darkCyan": return "#008080"; case "darkGreen": return "#008000";
                case "darkMagenta": return "#800080"; case "darkRed": return "#800000"; case "darkYellow": return "#808000";
                case "darkGray": return "#808080"; case "lightGray": return "#c0c0c0"; case "black": return "#000000";
                default: return null;
            }
        }

        void ApplyP(XElement pPr, ParaFmt f)
        {
            if (pPr == null) return;
            foreach (var e in pPr.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "jc":
                        {
                            var v = OfficeDoc.Val(e);
                            f.Align = v == "center" ? "center" : v == "right" || v == "end" ? "right" : v == "both" || v == "distribute" ? "justify" : "left";
                        }
                        break;
                    case "spacing":
                        {
                            var b = OfficeDoc.Attr(e, "before"); if (b != null) f.Before = OfficeDoc.Num(b, 0) / 20;
                            var a = OfficeDoc.Attr(e, "after"); if (a != null) f.After = OfficeDoc.Num(a, 0) / 20;
                            var l = OfficeDoc.Attr(e, "line");
                            if (l != null)
                            {
                                var rule = OfficeDoc.Attr(e, "lineRule");
                                if (rule == "exact" || rule == "atLeast") { f.LineExact = OfficeDoc.Num(l, 240) / 20; f.Line = 0; }
                                else { f.Line = OfficeDoc.Num(l, 240) / 240; f.LineExact = 0; }
                            }
                        }
                        break;
                    case "ind":
                        {
                            var l = OfficeDoc.Attr(e, "left") ?? OfficeDoc.Attr(e, "start"); if (l != null) f.Left = OfficeDoc.Num(l, 0) / 20;
                            var r = OfficeDoc.Attr(e, "right") ?? OfficeDoc.Attr(e, "end"); if (r != null) f.Right = OfficeDoc.Num(r, 0) / 20;
                            var h = OfficeDoc.Attr(e, "hanging"); var fl = OfficeDoc.Attr(e, "firstLine");
                            if (h != null) f.First = -OfficeDoc.Num(h, 0) / 20; else if (fl != null) f.First = OfficeDoc.Num(fl, 0) / 20;
                        }
                        break;
                    case "numPr":
                        {
                            var id = OfficeDoc.Val(OfficeDoc.Child(e, "numId")); if (id != null) f.NumId = id;
                            var lv = OfficeDoc.Val(OfficeDoc.Child(e, "ilvl")); if (lv != null) f.Ilvl = lv;
                        }
                        break;
                    case "shd": { var c = OfficeDoc.Hex(OfficeDoc.Attr(e, "fill")); if (c != null) f.Shading = c; } break;
                }
            }
        }

        // ---------- bloques: párrafos y tablas ----------

        void Block(XElement container)
        {
            if (container == null || ++depth > 40) { depth--; return; }
            foreach (var e in container.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "p": Para(e); break;
                    case "tbl": Table(e); break;
                    case "sdt": Block(OfficeDoc.Child(e, "sdtContent")); break;
                    case "customXml": case "ins": case "moveTo": Block(e); break;
                    case "AlternateContent": Block(OfficeDoc.Child(e, "Choice")); break;
                }
                if (sb.Length > (40 << 20)) break;
            }
            depth--;
        }

        void Para(XElement p)
        {
            var pPr = OfficeDoc.Child(p, "pPr");
            string sid = OfficeDoc.Val(OfficeDoc.Child(pPr, "pStyle")) ?? defaultPara;
            var chain = Chain(sid);

            // numeración: la del propio párrafo manda sobre la del estilo
            var probe = new ParaFmt();
            foreach (var st in chain) ApplyP(OfficeDoc.Child(st, "pPr"), probe);
            ApplyP(pPr, probe);
            XElement lvl = probe.NumId != null && probe.NumId != "0" ? Level(probe.NumId, probe.Ilvl) : null;

            var pf = new ParaFmt();
            var rf = BaseRun();
            ApplyP(defPPr, pf);
            foreach (var st in chain) { ApplyP(OfficeDoc.Child(st, "pPr"), pf); ApplyR(OfficeDoc.Child(st, "rPr"), rf); }
            if (lvl != null) ApplyP(OfficeDoc.Child(lvl, "pPr"), pf);
            ApplyP(pPr, pf);
            pf.NumId = probe.NumId; pf.Ilvl = probe.Ilvl;

            var css = new StringBuilder();
            if (pf.Align != null && pf.Align != "left") css.Append("text-align:").Append(pf.Align).Append(';');
            if (pf.Before > 0) css.Append("margin-top:").Append(Pt(pf.Before)).Append(';');
            if (pf.After > 0) css.Append("margin-bottom:").Append(Pt(pf.After)).Append(';');
            if (pf.LineExact > 0) css.Append("line-height:").Append(Pt(pf.LineExact)).Append(';');
            else if (pf.Line > 0) css.Append("line-height:").Append((pf.Line * 1.17).ToString("0.##", CultureInfo.InvariantCulture)).Append(';');
            if (pf.Left != 0) css.Append("padding-left:").Append(Pt(Math.Max(0, pf.Left))).Append(';');
            if (pf.Right > 0) css.Append("padding-right:").Append(Pt(pf.Right)).Append(';');
            if (pf.First != 0) css.Append("text-indent:").Append(Pt(pf.First)).Append(';');
            if (pf.Shading != null) css.Append("background:").Append(pf.Shading).Append(';');
            css.Append("font-size:").Append(Pt(rf.Size)).Append(';');
            if (rf.Font != null) css.Append("font-family:").Append(Family(rf.Font)).Append(';');

            sb.Append("<div class=\"p\" style=\"").Append(css).Append("\">");
            int start = sb.Length;
            if (lvl != null) Marker(lvl, pf, rf);
            Inline(p, rf);
            if (sb.Length == start) sb.Append("&nbsp;");
            sb.Append("</div>");
        }

        void Marker(XElement lvl, ParaFmt pf, RunFmt rf)
        {
            string fmt = OfficeDoc.Val(OfficeDoc.Child(lvl, "numFmt")) ?? "decimal";
            string text = OfficeDoc.Val(OfficeDoc.Child(lvl, "lvlText")) ?? "";
            int il = (int)OfficeDoc.Num(pf.Ilvl, 0);
            if (il < 0 || il > 8) il = 0;
            int[] cnt;
            if (!counters.TryGetValue(pf.NumId, out cnt))
            {
                cnt = new int[9];
                counters[pf.NumId] = cnt;
            }
            if (fmt == "none") return;
            string mark;
            if (fmt == "bullet")
            {
                char c = text.Length > 0 ? text[0] : '•';
                // viñetas de Symbol o Wingdings, que el navegador no tiene
                if (c == '' || c == '·') mark = "•";
                else if (c == 'o') mark = "◦";
                else if (c >= '') mark = c == '' ? "▪" : c == '' ? "➢" : c == '' ? "✓" : "•";
                else mark = c.ToString();
            }
            else
            {
                int startAt = (int)OfficeDoc.Num(OfficeDoc.Val(OfficeDoc.Child(lvl, "start")), 1);
                cnt[il] = cnt[il] == 0 ? startAt : cnt[il] + 1;
                for (int k = il + 1; k < 9; k++) cnt[k] = 0;
                mark = text;
                for (int k = 0; k <= il; k++)
                {
                    var lk = Level(pf.NumId, k.ToString());
                    string fk = k == il ? fmt : OfficeDoc.Val(OfficeDoc.Child(lk, "numFmt")) ?? "decimal";
                    int v = cnt[k] == 0 ? 1 : cnt[k];
                    mark = mark.Replace("%" + (k + 1), FormatNumber(v, fk));
                }
            }
            sb.Append("<span>").Append(OfficeDoc.Enc(mark)).Append("</span>&nbsp;&nbsp;");
        }

        static string FormatNumber(int v, string fmt)
        {
            switch (fmt)
            {
                case "lowerLetter": return Letters(v).ToLowerInvariant();
                case "upperLetter": return Letters(v);
                case "lowerRoman": return Roman(v).ToLowerInvariant();
                case "upperRoman": return Roman(v);
                case "decimalZero": return v.ToString("00");
                default: return v.ToString();
            }
        }

        static string Letters(int v)
        {
            if (v <= 0) return "";
            char c = (char)('A' + (v - 1) % 26);
            return new string(c, (v - 1) / 26 + 1);
        }

        static string Roman(int v)
        {
            if (v <= 0 || v > 3999) return v.ToString();
            var vals = new[] { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };
            var syms = new[] { "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I" };
            var s = new StringBuilder();
            for (int i = 0; i < vals.Length; i++) while (v >= vals[i]) { s.Append(syms[i]); v -= vals[i]; }
            return s.ToString();
        }

        void Inline(XElement parent, RunFmt pr)
        {
            foreach (var e in parent.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "r": Run(e, pr); break;
                    case "hyperlink": case "ins": case "moveTo": case "smartTag": case "fldSimple": case "customXml": case "bdo": case "dir":
                        Inline(e, pr); break;
                    case "sdt": Inline(OfficeDoc.Child(e, "sdtContent") ?? e, pr); break;
                    case "sdtContent": Inline(e, pr); break;
                    case "AlternateContent": { var ch = OfficeDoc.Child(e, "Choice"); if (ch != null) Inline(ch, pr); } break;
                    case "oMath": case "oMathPara":
                        sb.Append("<i>");
                        foreach (var t in e.Descendants()) if (t.Name.LocalName == "t") sb.Append(OfficeDoc.Enc(t.Value));
                        sb.Append("</i>");
                        break;
                }
            }
        }

        void Run(XElement r, RunFmt pr)
        {
            var rPr = OfficeDoc.Child(r, "rPr");
            var f = pr.Clone();
            string rs = OfficeDoc.Val(OfficeDoc.Child(rPr, "rStyle"));
            if (rs != null) foreach (var st in Chain(rs)) ApplyR(OfficeDoc.Child(st, "rPr"), f);
            ApplyR(rPr, f);
            if (f.Hidden) return;

            var css = new StringBuilder();
            if (f.B) css.Append("font-weight:bold;");
            if (f.I) css.Append("font-style:italic;");
            if (f.U || f.S) css.Append("text-decoration:").Append(f.U ? "underline" : "").Append(f.U && f.S ? " " : "").Append(f.S ? "line-through" : "").Append(';');
            if (f.Caps) css.Append("text-transform:uppercase;");
            if (f.Color != null) css.Append("color:").Append(f.Color).Append(';');
            if (f.Highlight != null) css.Append("background:").Append(f.Highlight).Append(';');
            if (Math.Abs(f.Size - pr.Size) > 0.01) css.Append("font-size:").Append(Pt(f.Size)).Append(';');
            if (f.Font != pr.Font) css.Append("font-family:").Append(Family(f.Font)).Append(';');
            if (f.Vert != null) css.Append("vertical-align:").Append(f.Vert).Append(";font-size:smaller;");
            bool span = css.Length > 0;
            if (span) sb.Append("<span style=\"").Append(css).Append("\">");

            foreach (var e in r.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "t": sb.Append(OfficeDoc.Enc(e.Value)); break;
                    case "tab": case "ptab": sb.Append("&emsp;&emsp;"); break;
                    case "br":
                        if (OfficeDoc.Attr(e, "type") == "page") sb.Append("<div class=\"pb\"></div>");
                        else sb.Append("<br>");
                        break;
                    case "cr": sb.Append("<br>"); break;
                    case "noBreakHyphen": sb.Append("-"); break;
                    case "softHyphen": break;
                    case "sym":
                        {
                            int code;
                            var ch = OfficeDoc.Attr(e, "char");
                            if (ch != null && int.TryParse(ch, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                sb.Append(code >= 0xF000 ? "•" : OfficeDoc.Enc(((char)code).ToString()));
                        }
                        break;
                    case "drawing": Drawing(e); break;
                    case "pict": case "object": Vml(e); break;
                    case "AlternateContent":
                        {
                            var choice = OfficeDoc.Child(e, "Choice");
                            if (choice != null) foreach (var d in choice.Elements())
                                {
                                    if (d.Name.LocalName == "drawing") Drawing(d);
                                    else if (d.Name.LocalName == "pict") Vml(d);
                                }
                        }
                        break;
                }
            }
            if (span) sb.Append("</span>");
        }

        void Drawing(XElement d)
        {
            var ext = OfficeDoc.Desc(d, "extent");
            double w = ext != null ? OfficeDoc.Num(OfficeDoc.Attr(ext, "cx"), 0) / 9525 : 0;
            double h = ext != null ? OfficeDoc.Num(OfficeDoc.Attr(ext, "cy"), 0) / 9525 : 0;
            var gd = OfficeDoc.Desc(d, "graphicData");
            string uri = OfficeDoc.Attr(gd, "uri") ?? "";
            var txbx = OfficeDoc.Desc(d, "txbxContent");
            if (txbx != null)
            {
                sb.Append("<div class=\"tb\">");
                Block(txbx);
                sb.Append("</div>");
                return;
            }
            var blip = OfficeDoc.Desc(d, "blip");
            if (blip != null)
            {
                string id = OfficeDoc.Attr(blip, "embed");
                string part;
                sb.Append(images.Tag(id != null && rels.TryGetValue(id, out part) ? part : null, w, h));
                return;
            }
            if (uri.EndsWith("/chart") || uri.Contains("chart")) { charts++; sb.Append("<span class=\"ph\">[Gráfico]</span>"); return; }
            if (uri.Contains("diagram")) { sb.Append("<span class=\"ph\">[Diagrama]</span>"); return; }
        }

        void Vml(XElement pict)
        {
            var txbx = OfficeDoc.Desc(pict, "txbxContent");
            if (txbx != null)
            {
                sb.Append("<div class=\"tb\">");
                Block(txbx);
                sb.Append("</div>");
                return;
            }
            var data = OfficeDoc.Desc(pict, "imagedata");
            if (data == null) return;
            string id = OfficeDoc.RelId(data) ?? OfficeDoc.Attr(data, "relid");
            string part;
            double w = 0;
            var shape = data.Parent;
            string style = OfficeDoc.Attr(shape, "style") ?? "";
            foreach (var kv in style.Split(';'))
            {
                var p = kv.Split(':');
                if (p.Length == 2 && p[0].Trim() == "width")
                {
                    string v = p[1].Trim();
                    if (v.EndsWith("pt")) w = OfficeDoc.Num(v.Substring(0, v.Length - 2), 0) * 96 / 72;
                    else if (v.EndsWith("px")) w = OfficeDoc.Num(v.Substring(0, v.Length - 2), 0);
                }
            }
            sb.Append(images.Tag(id != null && rels.TryGetValue(id, out part) ? part : null, w, 0));
        }

        void Table(XElement tbl)
        {
            if (++depth > 40) { depth--; return; }
            var tblPr = OfficeDoc.Child(tbl, "tblPr");
            string sid = OfficeDoc.Val(OfficeDoc.Child(tblPr, "tblStyle")) ?? "";
            bool grid = sid.IndexOf("Grid", StringComparison.OrdinalIgnoreCase) >= 0 || sid.IndexOf("Tabla", StringComparison.OrdinalIgnoreCase) >= 0
                     || sid.IndexOf("Cuadr", StringComparison.OrdinalIgnoreCase) >= 0;
            var borders = OfficeDoc.Child(tblPr, "tblBorders");
            if (borders == null)
                foreach (var st in Chain(sid))
                {
                    var b = OfficeDoc.Child(OfficeDoc.Child(st, "tblPr"), "tblBorders");
                    if (b != null) borders = b;
                }
            if (borders != null)
            {
                var inside = OfficeDoc.Child(borders, "insideH") ?? OfficeDoc.Child(borders, "top");
                string v = OfficeDoc.Val(inside);
                grid = v != null && v != "nil" && v != "none";
            }
            string cls = grid ? "g" : "l";

            var cols = new List<double>();
            foreach (var gc in OfficeDoc.Children(OfficeDoc.Child(tbl, "tblGrid"), "gridCol")) cols.Add(OfficeDoc.Num(OfficeDoc.Attr(gc, "w"), 0) / 15);

            // celdas con su columna de la rejilla, para las combinadas en vertical
            var rows = new List<List<Tuple<XElement, int, int>>>();
            foreach (var tr in OfficeDoc.Children(tbl, "tr"))
            {
                var row = new List<Tuple<XElement, int, int>>();
                int col = 0;
                var gb = OfficeDoc.Child(OfficeDoc.Child(tr, "trPr"), "gridBefore");
                if (gb != null) col += (int)OfficeDoc.Num(OfficeDoc.Val(gb), 0);
                foreach (var tc in CellsOf(tr))
                {
                    int span = (int)OfficeDoc.Num(OfficeDoc.Val(OfficeDoc.Child(OfficeDoc.Child(tc, "tcPr"), "gridSpan")), 1);
                    row.Add(Tuple.Create(tc, col, Math.Max(1, span)));
                    col += Math.Max(1, span);
                }
                rows.Add(row);
            }

            sb.Append("<table>");
            if (cols.Count > 0 && cols.Sum() > 0)
            {
                sb.Append("<colgroup>");
                foreach (var w in cols) sb.Append("<col style=\"width:").Append(Px(w)).Append("\">");
                sb.Append("</colgroup>");
            }
            for (int ri = 0; ri < rows.Count; ri++)
            {
                sb.Append("<tr>");
                foreach (var cell in rows[ri])
                {
                    var tcPr = OfficeDoc.Child(cell.Item1, "tcPr");
                    var vm = OfficeDoc.Child(tcPr, "vMerge");
                    if (vm != null && OfficeDoc.Val(vm) != "restart") continue; // la cubre la de arriba
                    int rowspan = 1;
                    if (vm != null)
                        for (int k = ri + 1; k < rows.Count; k++)
                        {
                            var below = rows[k].FirstOrDefault(c => c.Item2 == cell.Item2);
                            var bvm = below != null ? OfficeDoc.Child(OfficeDoc.Child(below.Item1, "tcPr"), "vMerge") : null;
                            if (bvm == null || OfficeDoc.Val(bvm) == "restart") break;
                            rowspan++;
                        }
                    sb.Append("<td class=\"").Append(cls).Append('"');
                    if (cell.Item3 > 1) sb.Append(" colspan=\"").Append(cell.Item3).Append('"');
                    if (rowspan > 1) sb.Append(" rowspan=\"").Append(rowspan).Append('"');
                    var st = new StringBuilder();
                    var shd = OfficeDoc.Hex(OfficeDoc.Attr(OfficeDoc.Child(tcPr, "shd"), "fill"));
                    if (shd != null) st.Append("background:").Append(shd).Append(';');
                    var va = OfficeDoc.Val(OfficeDoc.Child(tcPr, "vAlign"));
                    if (va == "center") st.Append("vertical-align:middle;"); else if (va == "bottom") st.Append("vertical-align:bottom;");
                    if (st.Length > 0) sb.Append(" style=\"").Append(st).Append('"');
                    sb.Append('>');
                    Block(cell.Item1);
                    sb.Append("</td>");
                }
                sb.Append("</tr>");
            }
            sb.Append("</table>");
            depth--;
        }

        static IEnumerable<XElement> CellsOf(XElement tr)
        {
            foreach (var e in tr.Elements())
            {
                string n = e.Name.LocalName;
                if (n == "tc") yield return e;
                else if (n == "sdt" || n == "customXml")
                    foreach (var tc in CellsOf(OfficeDoc.Child(e, "sdtContent") ?? e)) yield return tc;
            }
        }
    }

    // =============================================================================================
    // Excel
    // =============================================================================================

    class ExcelDoc
    {
        const int MaxRows = 1500, MaxCols = 80;
        readonly Pkg pkg;
        readonly List<string> shared = new List<string>();
        readonly List<Xf> xfs = new List<Xf>();
        readonly Dictionary<int, string> numFmts = new Dictionary<int, string>();
        List<Color> theme = new List<Color>();
        bool date1904;
        readonly CultureInfo ci = CultureInfo.CurrentCulture;

        class Xf { public int NumFmt; public bool B, I, U, Wrap; public string Color, Fill, Align; public double Size; }

        public ExcelDoc(Pkg pkg) { this.pkg = pkg; }

        public OfficeDoc.Result Render()
        {
            string wb = pkg.Main() ?? "xl/workbook.xml";
            var doc = pkg.Xml(wb);
            if (doc == null) throw new NotSupportedException("no se encuentra el libro");
            var rels = pkg.Rels(wb);
            date1904 = OfficeDoc.On2(OfficeDoc.Attr(OfficeDoc.Child(doc.Root, "workbookPr"), "date1904"));
            theme = OfficeDoc.ThemeColors(pkg, pkg.RelOfType(wb, "/theme"));
            LoadShared(pkg.RelOfType(wb, "/sharedStrings"));
            LoadStyles(pkg.RelOfType(wb, "/styles"));

            var res = new OfficeDoc.Result { Wide = true };
            int hidden = 0, charts = 0;
            foreach (var s in OfficeDoc.Children(OfficeDoc.Child(doc.Root, "sheets"), "sheet"))
            {
                if ((OfficeDoc.Attr(s, "state") ?? "visible") != "visible") { hidden++; continue; }
                string id = OfficeDoc.RelId(s), part;
                if (id == null || !rels.TryGetValue(id, out part)) continue;
                if (part.Contains("chartsheets/")) { charts++; continue; }
                bool drawings;
                string html = Sheet(part, out drawings);
                if (drawings) charts++;
                res.Names.Add(OfficeDoc.Attr(s, "name") ?? ("Hoja " + (res.Names.Count + 1)));
                res.Pages.Add(html);
                if (res.Pages.Count >= 60) break;
            }
            if (res.Pages.Count == 0) throw new NotSupportedException("el libro no tiene hojas que se puedan mostrar");
            var notes = new List<string>();
            if (charts > 0) notes.Add("Los gráficos e imágenes no se muestran.");
            if (hidden > 0) notes.Add(hidden == 1 ? "Hay 1 hoja oculta." : "Hay " + hidden + " hojas ocultas.");
            notes.Add("Las fórmulas se ven con el último resultado guardado.");
            res.Note = string.Join(" ", notes);
            return res;
        }

        void LoadShared(string part)
        {
            var doc = part != null ? pkg.Xml(part) : null;
            if (doc == null) return;
            foreach (var si in OfficeDoc.Children(doc.Root, "si"))
            {
                var t = new StringBuilder();
                foreach (var e in si.Descendants())
                    if (e.Name.LocalName == "t" && e.Parent.Name.LocalName != "rPh") t.Append(e.Value);
                shared.Add(t.ToString());
            }
        }

        void LoadStyles(string part)
        {
            var doc = part != null ? pkg.Xml(part) : null;
            if (doc == null) return;
            foreach (var nf in OfficeDoc.Children(OfficeDoc.Child(doc.Root, "numFmts"), "numFmt"))
                numFmts[(int)OfficeDoc.Num(OfficeDoc.Attr(nf, "numFmtId"), 0)] = OfficeDoc.Attr(nf, "formatCode") ?? "";
            var fonts = OfficeDoc.Children(OfficeDoc.Child(doc.Root, "fonts"), "font").ToList();
            var fills = OfficeDoc.Children(OfficeDoc.Child(doc.Root, "fills"), "fill").ToList();
            foreach (var xf in OfficeDoc.Children(OfficeDoc.Child(doc.Root, "cellXfs"), "xf"))
            {
                var x = new Xf { NumFmt = (int)OfficeDoc.Num(OfficeDoc.Attr(xf, "numFmtId"), 0), Size = 11 };
                int fi = (int)OfficeDoc.Num(OfficeDoc.Attr(xf, "fontId"), 0);
                if (fi >= 0 && fi < fonts.Count)
                {
                    var f = fonts[fi];
                    x.B = OfficeDoc.Child(f, "b") != null && OfficeDoc.On(OfficeDoc.Child(f, "b"));
                    x.I = OfficeDoc.Child(f, "i") != null && OfficeDoc.On(OfficeDoc.Child(f, "i"));
                    x.U = OfficeDoc.Child(f, "u") != null;
                    x.Size = OfficeDoc.Num(OfficeDoc.Val(OfficeDoc.Child(f, "sz")), 11);
                    x.Color = ColorOf(OfficeDoc.Child(f, "color"));
                }
                int fl = (int)OfficeDoc.Num(OfficeDoc.Attr(xf, "fillId"), 0);
                if (fl >= 2 && fl < fills.Count)
                {
                    var pf = OfficeDoc.Child(fills[fl], "patternFill");
                    if (pf != null && OfficeDoc.Attr(pf, "patternType") != "none") x.Fill = ColorOf(OfficeDoc.Child(pf, "fgColor"));
                }
                var al = OfficeDoc.Child(xf, "alignment");
                if (al != null)
                {
                    x.Align = OfficeDoc.Attr(al, "horizontal");
                    x.Wrap = OfficeDoc.On2(OfficeDoc.Attr(al, "wrapText"));
                }
                xfs.Add(x);
            }
        }

        string ColorOf(XElement c)
        {
            if (c == null) return null;
            string rgb = OfficeDoc.Attr(c, "rgb");
            if (rgb != null) return OfficeDoc.Hex(rgb);
            string th = OfficeDoc.Attr(c, "theme");
            if (th != null)
            {
                int i = (int)OfficeDoc.Num(th, -1);
                // Excel numera el tema con claro y oscuro cambiados
                if (i == 0) i = 1; else if (i == 1) i = 0; else if (i == 2) i = 3; else if (i == 3) i = 2;
                if (i >= 0 && i < theme.Count)
                    return OfficeDoc.Css(OfficeDoc.Tint(theme[i], OfficeDoc.Num(OfficeDoc.Attr(c, "tint"), 0)));
            }
            return null;
        }

        static int ColIndex(string cellRef, out int row)
        {
            int col = 0, i = 0;
            row = 0;
            while (i < cellRef.Length && char.IsLetter(cellRef[i])) { col = col * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1); i++; }
            int.TryParse(cellRef.Substring(i), out row);
            return col;
        }

        static string ColName(int col)
        {
            var s = "";
            while (col > 0) { int m = (col - 1) % 26; s = (char)('A' + m) + s; col = (col - 1) / 26; }
            return s;
        }

        string Sheet(string part, out bool drawings)
        {
            drawings = false;
            var cells = new Dictionary<long, Tuple<string, Xf, bool>>(); // valor, estilo, es número
            var widths = new Dictionary<int, double>();
            var hiddenCols = new HashSet<int>();
            var hiddenRows = new HashSet<int>();
            var merges = new List<Rectangle>();
            int maxRow = 0, maxCol = 0, totalRows = 0;

            using (var s = pkg.Open(part))
            {
                if (s == null) return Page("<p class=\"empty\">No se pudo leer esta hoja.</p>");
                using (var r = XmlReader.Create(s, Pkg.Safe))
                {
                    r.MoveToContent();
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element) continue;
                        switch (r.LocalName)
                        {
                            case "col":
                                {
                                    int min = (int)OfficeDoc.Num(r.GetAttribute("min"), 0), max = (int)OfficeDoc.Num(r.GetAttribute("max"), 0);
                                    double w = OfficeDoc.Num(r.GetAttribute("width"), 0);
                                    bool hid = r.GetAttribute("hidden") == "1" || r.GetAttribute("hidden") == "true";
                                    for (int c = min; c <= Math.Min(max, MaxCols); c++) { if (w > 0) widths[c] = w; if (hid) hiddenCols.Add(c); }
                                }
                                break;
                            case "row":
                                {
                                    totalRows++;
                                    var row = (XElement)XNode.ReadFrom(r);
                                    int rn = (int)OfficeDoc.Num(OfficeDoc.Attr(row, "r"), totalRows);
                                    if (rn > MaxRows) continue;
                                    if (OfficeDoc.On2(OfficeDoc.Attr(row, "hidden"))) hiddenRows.Add(rn);
                                    int ci2 = 0;
                                    foreach (var c in OfficeDoc.Children(row, "c"))
                                    {
                                        ci2++;
                                        int rr, col = ColIndex(OfficeDoc.Attr(c, "r") ?? "", out rr);
                                        if (col == 0) col = ci2;
                                        if (col > MaxCols) continue;
                                        bool isNum;
                                        Xf xf;
                                        string v = Value(c, out isNum, out xf);
                                        if (string.IsNullOrEmpty(v) && (xf == null || xf.Fill == null)) continue;
                                        cells[(long)rn * 100000 + col] = Tuple.Create(v, xf, isNum);
                                        if (!string.IsNullOrEmpty(v) || xf.Fill != null) { maxRow = Math.Max(maxRow, rn); maxCol = Math.Max(maxCol, col); }
                                    }
                                }
                                break;
                            case "mergeCell":
                                {
                                    var refs = (r.GetAttribute("ref") ?? "").Split(':');
                                    if (refs.Length == 2)
                                    {
                                        int r1, r2, c1 = ColIndex(refs[0], out r1), c2 = ColIndex(refs[1], out r2);
                                        merges.Add(Rectangle.FromLTRB(c1, r1, c2 + 1, r2 + 1));
                                    }
                                }
                                break;
                            case "drawing": drawings = true; break; // legacyDrawing son los comentarios: no cuenta
                        }
                    }
                }
            }

            if (maxRow == 0) return Page("<p class=\"empty\">Esta hoja está vacía.</p>");
            var html = new StringBuilder();
            html.Append("<table><colgroup><col style=\"width:44px\">");
            for (int c = 1; c <= maxCol; c++)
            {
                if (hiddenCols.Contains(c)) continue;
                double w;
                double px = widths.TryGetValue(c, out w) ? Math.Max(18, w * 7 + 5) : 72;
                html.Append("<col style=\"width:").Append(Math.Round(px)).Append("px\">");
            }
            html.Append("</colgroup><tr><th></th>");
            for (int c = 1; c <= maxCol; c++) if (!hiddenCols.Contains(c)) html.Append("<th>").Append(ColName(c)).Append("</th>");
            html.Append("</tr>");

            var covered = new HashSet<long>();
            for (int rn = 1; rn <= maxRow; rn++)
            {
                if (hiddenRows.Contains(rn)) continue;
                html.Append("<tr><th class=\"rn\">").Append(rn).Append("</th>");
                for (int c = 1; c <= maxCol; c++)
                {
                    if (hiddenCols.Contains(c)) continue;
                    long key = (long)rn * 100000 + c;
                    if (covered.Contains(key)) continue;
                    int colspan = 1, rowspan = 1;
                    foreach (var m in merges)
                        if (m.Left == c && m.Top == rn)
                        {
                            colspan = Math.Min(m.Right, maxCol + 1) - c;
                            rowspan = Math.Min(m.Bottom, maxRow + 1) - rn;
                            for (int y = rn; y < rn + rowspan; y++)
                                for (int x = c; x < c + colspan; x++)
                                    if (y != rn || x != c) covered.Add((long)y * 100000 + x);
                            break;
                        }
                    Tuple<string, Xf, bool> cell;
                    cells.TryGetValue(key, out cell);
                    html.Append("<td");
                    if (colspan > 1) html.Append(" colspan=\"").Append(colspan).Append('"');
                    if (rowspan > 1) html.Append(" rowspan=\"").Append(rowspan).Append('"');
                    if (cell != null)
                    {
                        var st = new StringBuilder();
                        var x = cell.Item2;
                        if (x != null)
                        {
                            if (x.B) st.Append("font-weight:bold;");
                            if (x.I) st.Append("font-style:italic;");
                            if (x.U) st.Append("text-decoration:underline;");
                            if (x.Color != null && x.Color != "#000000") st.Append("color:").Append(x.Color).Append(';');
                            if (x.Fill != null) st.Append("background:").Append(x.Fill).Append(';');
                            if (Math.Abs(x.Size - 11) > 0.1) st.Append("font-size:").Append(x.Size.ToString("0.#", CultureInfo.InvariantCulture)).Append("pt;");
                            if (x.Wrap) st.Append("white-space:pre-wrap;");
                        }
                        string align = x != null ? x.Align : null;
                        if (align == "center" || align == "centerContinuous") st.Append("text-align:center;");
                        else if (align == "right") st.Append("text-align:right;");
                        else if (align == "left") st.Append("text-align:left;");
                        else if (cell.Item3) st.Append("text-align:right;");
                        if (st.Length > 0) html.Append(" style=\"").Append(st).Append('"');
                        html.Append('>').Append(OfficeDoc.Enc(cell.Item1));
                    }
                    else html.Append('>');
                    html.Append("</td>");
                }
                html.Append("</tr>");
            }
            html.Append("</table>");
            if (totalRows > MaxRows || maxCol >= MaxCols)
                html.Append("<p class=\"more\">Solo se muestran las primeras ").Append(MaxRows).Append(" filas y ").Append(MaxCols).Append(" columnas.</p>");
            return Page(html.ToString());
        }

        static string Page(string body)
        {
            return OfficeDoc.Head + "<style>html,body{margin:0;background:#fff;font:10pt Calibri,'Segoe UI',Arial,sans-serif;color:#000}" +
                   "table{border-collapse:collapse;table-layout:fixed}" +
                   "td{border:1px solid #d4d4d4;padding:1px 4px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;height:18px;vertical-align:bottom;font-size:11pt}" +
                   "th{background:#f3f3f3;color:#555;border:1px solid #d4d4d4;font-weight:normal;font-size:9pt;padding:1px 4px;position:relative}" +
                   "th.rn{text-align:center}.empty,.more{font:10pt 'Segoe UI';color:#666;margin:16px}</style></head><body>" + body + "</body></html>";
        }

        string Value(XElement c, out bool isNum, out Xf xf)
        {
            isNum = false;
            int si = (int)OfficeDoc.Num(OfficeDoc.Attr(c, "s"), 0);
            xf = si >= 0 && si < xfs.Count ? xfs[si] : null;
            string t = OfficeDoc.Attr(c, "t");
            var v = OfficeDoc.Child(c, "v");
            if (t == "inlineStr")
            {
                var sb = new StringBuilder();
                foreach (var e in OfficeDoc.Child(c, "is").Descendants()) if (e.Name.LocalName == "t") sb.Append(e.Value);
                return sb.ToString();
            }
            if (v == null) return "";
            string raw = v.Value;
            switch (t)
            {
                case "s":
                    {
                        int i = (int)OfficeDoc.Num(raw, -1);
                        return i >= 0 && i < shared.Count ? shared[i] : "";
                    }
                case "str": case "e": return raw;
                case "b": return raw == "1" ? "VERDADERO" : "FALSO";
                case "d":
                    {
                        DateTime dt;
                        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt) ? dt.ToString("g", ci) : raw;
                    }
            }
            double d;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return raw;
            isNum = true;
            return FormatNumber(d, xf != null ? xf.NumFmt : 0);
        }

        string FormatNumber(double d, int id)
        {
            string code;
            if (!numFmts.TryGetValue(id, out code)) code = BuiltIn(id);
            if (code == null || code == "General" || code == "") return General(d);
            if (code == "@") return General(d);
            string sec = FirstSection(code);
            string plain = StripQuoted(sec);
            string lower = plain.ToLowerInvariant();
            bool hasDate = lower.IndexOfAny(new[] { 'd', 'y' }) >= 0 || (lower.Contains("m") && !lower.Contains("h") && !lower.Contains("s") && !lower.Contains("0"));
            bool hasTime = lower.Contains("h") || (lower.Contains("s") && !lower.Contains("0"));
            if (hasDate || hasTime)
            {
                try
                {
                    var dt = DateTime.FromOADate(d + (date1904 ? 1462 : 0));
                    if (hasDate && hasTime) return dt.ToString("dd/MM/yyyy HH:mm", ci);
                    if (hasTime) return dt.ToString(lower.Contains("s") ? "HH:mm:ss" : "HH:mm", ci);
                    if (lower.Contains("mmmm")) return dt.ToString(lower.Contains("d") ? "d 'de' MMMM 'de' yyyy" : "MMMM yyyy", ci);
                    if (lower.Contains("mmm")) return dt.ToString(lower.Contains("d") ? "dd-MMM-yy" : "MMM-yy", ci);
                    return dt.ToString("dd/MM/yyyy", ci);
                }
                catch { return General(d); }
            }
            bool pct = plain.Contains("%");
            double val = pct ? d * 100 : d;
            int dot = plain.IndexOf('.');
            int decimals = 0;
            if (dot >= 0) for (int i = dot + 1; i < plain.Length && (plain[i] == '0' || plain[i] == '#'); i++) decimals++;
            bool thousands = plain.Contains(",");
            if (plain.IndexOf("E+", StringComparison.OrdinalIgnoreCase) >= 0) return d.ToString("0." + new string('0', Math.Max(1, decimals)) + "E+00", ci);
            string fmt = (thousands ? "#,##0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : "");
            string s = Math.Abs(val).ToString(fmt, ci);
            if (val < 0) s = (sec.Contains("(") && !sec.Contains("-") ? "(" + s + ")" : "-" + s);
            if (pct) s += "%";
            string cur = Currency(sec);
            if (cur != null) s = cur == "€" ? s + " €" : cur + s;
            return s;
        }

        static string Currency(string sec)
        {
            if (sec.Contains("€")) return "€";
            if (sec.Contains("[$$") || sec.Contains("\"$\"") || sec.StartsWith("$")) return "$";
            if (sec.Contains("£")) return "£";
            return null;
        }

        static string FirstSection(string code)
        {
            bool q = false;
            for (int i = 0; i < code.Length; i++)
            {
                if (code[i] == '"') q = !q;
                else if (code[i] == ';' && !q) return code.Substring(0, i);
            }
            return code;
        }

        // quita textos entre comillas, [colores], [$€-…] y caracteres escapados
        static string StripQuoted(string s)
        {
            var sb = new StringBuilder();
            bool q = false;
            int br = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"') { q = !q; continue; }
                if (q) continue;
                if (c == '[') { br++; continue; }
                if (c == ']') { br = Math.Max(0, br - 1); continue; }
                if (br > 0) continue;
                if (c == '\\' || c == '_' || c == '*') { i++; continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        string General(double d)
        {
            if (Math.Abs(d) >= 1e11 || (d != 0 && Math.Abs(d) < 1e-9)) return d.ToString("0.#####E+00", ci);
            return Math.Round(d, 10).ToString("0.##########", ci);
        }

        static string BuiltIn(int id)
        {
            switch (id)
            {
                case 0: return "General";
                case 1: return "0"; case 2: return "0.00"; case 3: return "#,##0"; case 4: return "#,##0.00";
                case 5: case 6: return "#,##0 €"; case 7: case 8: return "#,##0.00 €";
                case 9: return "0%"; case 10: return "0.00%"; case 11: return "0.00E+00"; case 12: case 13: return "General";
                case 14: return "dd/mm/yyyy"; case 15: return "d-mmm-yy"; case 16: return "d-mmm"; case 17: return "mmm-yy";
                case 18: case 20: return "h:mm"; case 19: case 21: return "h:mm:ss"; case 22: return "dd/mm/yyyy h:mm";
                case 37: case 38: return "#,##0"; case 39: case 40: return "#,##0.00";
                case 45: return "mm:ss"; case 46: return "[h]:mm:ss"; case 47: return "mm:ss.0";
                case 48: return "##0.0E+0"; case 49: return "@";
                default: return null;
            }
        }
    }

    // =============================================================================================
    // PowerPoint: el texto, las tablas y las imágenes de cada diapositiva
    // =============================================================================================

    class SlideDoc
    {
        readonly Pkg pkg;
        StringBuilder sb;
        OfficeDoc.Images images;
        Dictionary<string, string> rels;
        double scale = 1; // px por punto
        List<Color> theme = new List<Color>();
        int charts;

        public SlideDoc(Pkg pkg) { this.pkg = pkg; }

        public OfficeDoc.Result Render()
        {
            string pres = pkg.Main() ?? "ppt/presentation.xml";
            var doc = pkg.Xml(pres);
            if (doc == null) throw new NotSupportedException("no se encuentra la presentación");
            var prels = pkg.Rels(pres);
            images = new OfficeDoc.Images(pkg);
            theme = OfficeDoc.ThemeColors(pkg, pkg.RelOfType(pres, "/theme"));
            var sz = OfficeDoc.Child(doc.Root, "sldSz");
            double cx = sz != null ? OfficeDoc.Num(OfficeDoc.Attr(sz, "cx"), 12192000) : 12192000;
            double cy = sz != null ? OfficeDoc.Num(OfficeDoc.Attr(sz, "cy"), 6858000) : 6858000;
            const double cardW = 880;
            scale = cardW / (cx / 12700);
            double cardH = cardW * cy / cx;

            sb = new StringBuilder();
            sb.Append(OfficeDoc.Head).Append("<style>html,body{margin:0;background:#141619;font-family:Calibri,'Segoe UI',Arial,sans-serif}");
            sb.Append(".s{background:#fff;color:#000;width:").Append(cardW).Append("px;min-height:").Append(Math.Round(cardH)).Append("px;margin:18px auto;padding:28px 36px;box-sizing:border-box;box-shadow:0 2px 14px rgba(0,0,0,.6);position:relative}");
            sb.Append(".n{position:absolute;right:12px;bottom:8px;color:#999;font:9pt 'Segoe UI'}.t{font-weight:bold;margin:0 0 10px}");
            sb.Append(".p{white-space:pre-wrap;word-wrap:break-word;margin:2px 0}.sh{margin:0 0 10px}table{border-collapse:collapse;margin:6px 0}td{border:1px solid #999;padding:3px 6px;vertical-align:top}");
            sb.Append("img{display:block;margin:6px 0}.ph{color:#777;background:#f1f1f1;border:1px dashed #bbb;padding:1px 6px;font:9pt Segoe UI}</style></head><body>");

            int n = 0, hidden = 0;
            foreach (var sid in OfficeDoc.Children(OfficeDoc.Child(doc.Root, "sldIdLst"), "sldId"))
            {
                string id = OfficeDoc.RelId(sid), part;
                if (id == null || !prels.TryGetValue(id, out part)) continue;
                var slide = pkg.Xml(part);
                if (slide == null) continue;
                n++;
                if (OfficeDoc.Attr(slide.Root, "show") == "0") hidden++;
                rels = pkg.Rels(part);
                sb.Append("<div class=\"s\">");
                var tree = OfficeDoc.Desc(slide.Root, "spTree");
                Shapes(tree);
                sb.Append("<div class=\"n\">").Append(n).Append(OfficeDoc.Attr(slide.Root, "show") == "0" ? " · oculta" : "").Append("</div></div>");
                if (sb.Length > (40 << 20) || n >= 300) break;
            }
            sb.Append("</body></html>");
            var res = new OfficeDoc.Result();
            res.Names.Add("Presentación");
            res.Pages.Add(sb.ToString());
            var notes = new List<string> { "Se muestra el contenido de cada diapositiva, sin el diseño." };
            if (charts > 0) notes.Add("Los gráficos no se muestran.");
            res.Note = string.Join(" ", notes);
            return res;
        }

        void Shapes(XElement tree)
        {
            if (tree == null) return;
            foreach (var e in tree.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "sp": Shape(e); break;
                    case "grpSp": Shapes(e); break;
                    case "pic":
                        {
                            var blip = OfficeDoc.Desc(e, "blip");
                            var ext = OfficeDoc.Desc(e, "ext");
                            double w = ext != null ? OfficeDoc.Num(OfficeDoc.Attr(ext, "cx"), 0) / 12700 * scale : 0;
                            string id = OfficeDoc.Attr(blip, "embed"), part;
                            sb.Append(images.Tag(id != null && rels.TryGetValue(id, out part) ? part : null, Math.Min(w, 800), 0));
                        }
                        break;
                    case "graphicFrame":
                        {
                            var tbl = OfficeDoc.Desc(e, "tbl");
                            if (tbl != null) Table(tbl);
                            else if ((OfficeDoc.Attr(OfficeDoc.Desc(e, "graphicData"), "uri") ?? "").Contains("chart")) { charts++; sb.Append("<span class=\"ph\">[Gráfico]</span>"); }
                        }
                        break;
                    case "AlternateContent": Shapes(OfficeDoc.Child(e, "Choice")); break;
                }
            }
        }

        void Shape(XElement sp)
        {
            var body = OfficeDoc.Child(sp, "txBody");
            if (body == null) return;
            var ph = OfficeDoc.Desc(OfficeDoc.Child(sp, "nvSpPr"), "ph");
            string type = ph != null ? (OfficeDoc.Attr(ph, "type") ?? "body") : null;
            bool title = type == "title" || type == "ctrTitle";
            bool bullets = type == "body";
            if (type == "sldNum" || type == "dt" || type == "ftr") return;
            double defSize = title ? 32 : type == "subTitle" ? 20 : 18;
            int before = sb.Length;
            sb.Append(title ? "<div class=\"t\">" : "<div class=\"sh\">");
            int inner = sb.Length;
            foreach (var p in OfficeDoc.Children(body, "p")) Para(p, defSize, bullets);
            if (sb.Length == inner) { sb.Length = before; return; }
            sb.Append("</div>");
        }

        void Para(XElement p, double defSize, bool bullets)
        {
            var pPr = OfficeDoc.Child(p, "pPr");
            int lvl = (int)OfficeDoc.Num(OfficeDoc.Attr(pPr, "lvl"), 0);
            var text = new StringBuilder();
            double size = defSize;
            foreach (var e in p.Elements())
            {
                string n = e.Name.LocalName;
                if (n == "r" || n == "fld")
                {
                    var rPr = OfficeDoc.Child(e, "rPr");
                    double sz = OfficeDoc.Num(OfficeDoc.Attr(rPr, "sz"), defSize * 100) / 100;
                    size = sz;
                    var css = new StringBuilder();
                    if (OfficeDoc.On2(OfficeDoc.Attr(rPr, "b"))) css.Append("font-weight:bold;");
                    if (OfficeDoc.On2(OfficeDoc.Attr(rPr, "i"))) css.Append("font-style:italic;");
                    var u = OfficeDoc.Attr(rPr, "u"); if (u != null && u != "none") css.Append("text-decoration:underline;");
                    var fill = OfficeDoc.Child(rPr, "solidFill");
                    string col = ColorOf(fill);
                    // las diapositivas se ven sobre blanco: los colores claros (pensados para fondos oscuros) no se leerían
                    if (col != null && Light(col) < 0.7) css.Append("color:").Append(col).Append(';');
                    if (Math.Abs(sz - defSize) > 0.1) css.Append("font-size:").Append(Math.Round(sz * scale)).Append("px;");
                    string t = OfficeDoc.Enc(OfficeDoc.Child(e, "t") != null ? OfficeDoc.Child(e, "t").Value : "");
                    if (css.Length > 0) text.Append("<span style=\"").Append(css).Append("\">").Append(t).Append("</span>");
                    else text.Append(t);
                }
                else if (n == "br") text.Append("<br>");
            }
            if (text.Length == 0) return;
            bool bullet = bullets && OfficeDoc.Child(pPr, "buNone") == null || OfficeDoc.Child(pPr, "buChar") != null || OfficeDoc.Child(pPr, "buAutoNum") != null;
            sb.Append("<div class=\"p\" style=\"font-size:").Append(Math.Round(defSize * scale)).Append("px;padding-left:").Append(lvl * 24 + (bullet ? 18 : 0))
              .Append("px;").Append(bullet ? "text-indent:-18px;" : "").Append("\">");
            if (bullet) sb.Append("•&nbsp;&nbsp;");
            sb.Append(text).Append("</div>");
        }

        static double Light(string hex)
        {
            try
            {
                var c = ColorTranslator.FromHtml(hex);
                return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            }
            catch { return 0; }
        }

        string ColorOf(XElement fill)
        {
            if (fill == null) return null;
            var srgb = OfficeDoc.Child(fill, "srgbClr");
            if (srgb != null) return OfficeDoc.Hex(OfficeDoc.Val(srgb));
            var sch = OfficeDoc.Child(fill, "schemeClr");
            if (sch != null)
            {
                string v = OfficeDoc.Val(sch);
                var names = new[] { "dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" };
                if (v == "tx1") v = "dk1"; else if (v == "bg1") v = "lt1"; else if (v == "tx2") v = "dk2"; else if (v == "bg2") v = "lt2";
                int i = Array.IndexOf(names, v);
                if (i >= 0 && i < theme.Count) return OfficeDoc.Css(theme[i]);
            }
            return null;
        }

        void Table(XElement tbl)
        {
            sb.Append("<table>");
            foreach (var tr in OfficeDoc.Children(tbl, "tr"))
            {
                sb.Append("<tr>");
                foreach (var tc in OfficeDoc.Children(tr, "tc"))
                {
                    if (OfficeDoc.On2(OfficeDoc.Attr(tc, "hMerge")) || OfficeDoc.On2(OfficeDoc.Attr(tc, "vMerge"))) continue;
                    sb.Append("<td");
                    var gs = OfficeDoc.Attr(tc, "gridSpan"); if (gs != null) sb.Append(" colspan=\"").Append(OfficeDoc.Enc(gs)).Append('"');
                    var rs = OfficeDoc.Attr(tc, "rowSpan"); if (rs != null) sb.Append(" rowspan=\"").Append(OfficeDoc.Enc(rs)).Append('"');
                    sb.Append('>');
                    var body = OfficeDoc.Child(tc, "txBody");
                    foreach (var p in OfficeDoc.Children(body, "p")) Para(p, 14, false);
                    sb.Append("</td>");
                }
                sb.Append("</tr>");
            }
            sb.Append("</table>");
        }
    }
}
