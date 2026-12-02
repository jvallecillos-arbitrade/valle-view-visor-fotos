using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace VisorFotos
{
    // SVG: Windows no trae un códec de imagen para SVG, así que se dibuja con el motor de Internet Explorer
    // que lleva Windows (el mismo control WebBrowser de la vista simplificada de Office).
    // El SVG va dentro de un <img> con data:, que es el modo «imagen» de los navegadores: no ejecuta scripts
    // ni carga nada de fuera. Se dibuja dos veces, sobre blanco y sobre negro, para recuperar la transparencia.
    static class Svg
    {
        public static bool Handles(string ext) { return ext == ".svg" || ext == ".svgz"; }

        const int MinLong = 1600, MaxLong = 2400;

        public static Bitmap Load(byte[] data)
        {
            string text = Decode(data);
            if (text.IndexOf("<svg", StringComparison.OrdinalIgnoreCase) < 0) throw new NotSupportedException("no es un SVG");
            CheckXml(text);
            float w, h;
            text = Normalize(text, out w, out h);
            // tamaño de dibujo: nítido para hacer zoom e imprimir, sin pasarse de memoria
            float longSide = Math.Max(w, h);
            float s = longSide < MinLong ? MinLong / longSide : longSide > MaxLong ? MaxLong / longSide : 1f;
            int pw = Math.Max(1, (int)Math.Round(w * s)), ph = Math.Max(1, (int)Math.Round(h * s));
            text = SetSize(text, pw, ph);

            Bitmap result = null;
            Exception error = null;
            var t = new Thread(() =>
            {
                try { result = Render(text, pw, ph); }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(30000)) throw new NotSupportedException("el SVG tarda demasiado en dibujarse");
            if (error != null) throw error;
            if (result == null) throw new NotSupportedException("no se pudo dibujar el SVG");
            return result;
        }

        static string Decode(byte[] data)
        {
            // .svgz: SVG comprimido con gzip
            if (data.Length > 2 && data[0] == 0x1F && data[1] == 0x8B)
            {
                using (var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[65536];
                    int n;
                    while ((n = gz.Read(buf, 0, buf.Length)) > 0)
                    {
                        ms.Write(buf, 0, n);
                        if (ms.Length > (64 << 20)) throw new NotSupportedException("el SVG es demasiado grande");
                    }
                    data = ms.ToArray();
                }
            }
            string s;
            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) s = Encoding.Unicode.GetString(data, 2, data.Length - 2);
            else if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) s = Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
            else
            {
                int start = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
                // la declaración puede decir otra codificación (p. ej. ISO-8859-1)
                Encoding enc = Encoding.UTF8;
                var decl = Regex.Match(Encoding.ASCII.GetString(data, start, Math.Min(200, data.Length - start)), @"^\s*<\?xml[^>]*encoding\s*=\s*[""']([\w.\-]+)[""']");
                if (decl.Success) try { enc = Encoding.GetEncoding(decl.Groups[1].Value); } catch (ArgumentException) { }
                s = enc.GetString(data, start, data.Length - start);
            }
            // se vuelve a codificar en UTF-8 para dibujarlo
            return Regex.Replace(s, @"^(\s*<\?xml[^>]*encoding\s*=\s*)([""'])[\w.\-]+\2", "$1$2UTF-8$2");
        }

        // Un SVG mal formado no lo dibuja ningún navegador: se avisa enseguida.
        // Se admiten las entidades internas de Illustrator, pero nada externo ni expansiones enormes.
        static void CheckXml(string text)
        {
            var st = new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Parse,
                XmlResolver = null,
                MaxCharactersFromEntities = 1 << 20,
                IgnoreComments = true
            };
            try
            {
                using (var r = System.Xml.XmlReader.Create(new StringReader(text), st))
                    while (r.Read()) { }
            }
            catch (System.Xml.XmlException ex)
            {
                throw new NotSupportedException("el SVG tiene errores (línea " + ex.LineNumber + ")");
            }
        }

        static readonly Regex RootTag = new Regex(@"<svg\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

        static string AttrOf(string tag, string name)
        {
            var m = Regex.Match(tag, @"\s" + name + @"\s*=\s*(""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase);
            return m.Success ? (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : null;
        }

        static string SetAttr(string tag, string name, string value)
        {
            var re = new Regex(@"\s" + name + @"\s*=\s*(""[^""]*""|'[^']*')", RegexOptions.IgnoreCase);
            if (re.IsMatch(tag)) return re.Replace(tag, " " + name + "=\"" + value + "\"", 1);
            return tag.Substring(0, 4) + " " + name + "=\"" + value + "\"" + tag.Substring(4);
        }

        // longitud SVG en píxeles CSS (null si es un porcentaje o no se entiende)
        static float? Length(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var m = Regex.Match(v.Trim(), @"^([+-]?[\d.]+(?:[eE][+-]?\d+)?)\s*(px|pt|pc|mm|cm|in|em|ex|%)?$");
            float n;
            if (!m.Success || !float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out n) || n <= 0) return null;
            switch (m.Groups[2].Value.ToLowerInvariant())
            {
                case "pt": return n * 4f / 3f;
                case "pc": return n * 16f;
                case "mm": return n * 96f / 25.4f;
                case "cm": return n * 96f / 2.54f;
                case "in": return n * 96f;
                case "em": return n * 16f;
                case "ex": return n * 8f;
                case "%": return null;
                default: return n;
            }
        }

        // Asegura un viewBox (para que el dibujo se escale) y devuelve el tamaño natural
        static string Normalize(string text, out float w, out float h)
        {
            var m = RootTag.Match(text);
            if (!m.Success) throw new NotSupportedException("no es un SVG");
            string tag = m.Value;
            float? aw = Length(AttrOf(tag, "width")), ah = Length(AttrOf(tag, "height"));
            float vx = 0, vy = 0, vw = 0, vh = 0;
            string vb = AttrOf(tag, "viewBox");
            if (vb != null)
            {
                var p = vb.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 4)
                {
                    float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out vx);
                    float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out vy);
                    float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out vw);
                    float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out vh);
                }
            }
            bool hasVb = vw > 0 && vh > 0;
            if (aw.HasValue && ah.HasValue) { w = aw.Value; h = ah.Value; }
            else if (hasVb)
            {
                // solo un lado: el otro sale de la proporción del viewBox
                if (aw.HasValue) { w = aw.Value; h = w * vh / vw; }
                else if (ah.HasValue) { h = ah.Value; w = h * vw / vh; }
                else { w = vw; h = vh; }
            }
            else { w = aw ?? 300; h = ah ?? 150; }
            if (!hasVb)
            {
                // sin viewBox el contenido no se escalaría; su unidad es el píxel, así que el viewBox es el tamaño en píxeles
                tag = SetAttr(tag, "viewBox", "0 0 " + w.ToString(CultureInfo.InvariantCulture) + " " + h.ToString(CultureInfo.InvariantCulture));
            }
            w = Math.Max(1, Math.Min(20000, w)); h = Math.Max(1, Math.Min(20000, h));
            return text.Substring(0, m.Index) + tag + text.Substring(m.Index + m.Length);
        }

        static string SetSize(string text, int w, int h)
        {
            var m = RootTag.Match(text);
            string tag = SetAttr(SetAttr(m.Value, "width", w + "px"), "height", h + "px");
            return text.Substring(0, m.Index) + tag + text.Substring(m.Index + m.Length);
        }

        // ---------- dibujo con el control WebBrowser (en su propio hilo STA) ----------

        class Host : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x80 /*WS_EX_TOOLWINDOW*/ | 0x08000000 /*WS_EX_NOACTIVATE*/;
                    return cp;
                }
            }
        }

        static Bitmap Render(string svg, int w, int h)
        {
            string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
            string html = "<!DOCTYPE html><html><head><meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\">" +
                "<style>html,body{margin:0;padding:0;width:100%;height:100%;overflow:hidden;background:#fff}" +
                "img{display:block;width:100%;height:100%;border:0}</style>" +
                "<script>function nat(){var i=document.getElementById('i');return i&&i.complete?String(i.naturalWidth):'-1';}" +
                "function bg(c){document.documentElement.style.background=c;document.body.style.background=c;return 'ok';}</script>" +
                "</head><body><img id=\"i\" alt=\"\" src=\"data:image/svg+xml;base64," + b64 + "\"></body></html>";

            Bitmap white = null, black = null, result = null;
            Exception error = null;
            using (var form = new Host())
            {
                form.FormBorderStyle = FormBorderStyle.None;
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Bounds = new Rectangle(-32000, -32000, 1, 1);
                var wb = new WebBrowser
                {
                    ScrollBarsEnabled = false,
                    ScriptErrorsSuppressed = true,
                    IsWebBrowserContextMenuEnabled = false,
                    AllowWebBrowserDrop = false,
                    WebBrowserShortcutsEnabled = false
                };
                wb.Bounds = new Rectangle(0, 0, w, h); // el control puede ser más grande que la ventana
                wb.Navigating += (s, e) => { if (e.Url != null && e.Url.ToString() != "about:blank") e.Cancel = true; };
                wb.NewWindow += (s, e) => e.Cancel = true;
                form.Controls.Add(wb);

                int step = 0, waited = 0;
                var timer = new System.Windows.Forms.Timer { Interval = 60 };
                timer.Tick += (s, e) =>
                {
                    try
                    {
                        waited += timer.Interval;
                        if (waited > 10000) throw new NotSupportedException("el SVG tarda demasiado en dibujarse");
                        if (wb.ReadyState != WebBrowserReadyState.Complete || wb.Document == null) return;
                        if (step == 0)
                        {
                            object n = wb.Document.InvokeScript("nat");
                            string ns = n as string;
                            // IE da naturalWidth 0 a los SVG aunque los dibuje: solo se espera a que termine de cargar
                            if ((ns == "-1" || ns == null) && waited < 1500) return;
                            white = Draw(wb, w, h);
                            wb.Document.InvokeScript("bg", new object[] { "#000" });
                            step = 1;
                        }
                        else if (step == 1)
                        {
                            black = Draw(wb, w, h);
                            timer.Stop();
                            form.Close();
                        }
                    }
                    catch (Exception ex) { error = ex; timer.Stop(); form.Close(); }
                };
                form.Shown += (s, e) => timer.Start();
                wb.DocumentText = html;
                Application.Run(form);
                timer.Dispose();
                wb.Dispose();
            }
            try
            {
                if (error != null) throw error;
                if (white == null || black == null) throw new NotSupportedException("no se pudo dibujar el SVG");
                result = Combine(white, black);
            }
            finally
            {
                if (white != null) white.Dispose();
                if (black != null) black.Dispose();
            }
            return result;
        }

        [ComImport, Guid("0000010d-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IViewObject
        {
            [PreserveSig]
            int Draw(uint aspect, int index, IntPtr aspectInfo, IntPtr targetDevice, IntPtr targetDc, IntPtr drawDc,
                     ref RECTL bounds, IntPtr wBounds, IntPtr cont, IntPtr contArg);
        }

        [StructLayout(LayoutKind.Sequential)] struct RECTL { public int Left, Top, Right, Bottom; }

        static Bitmap Draw(WebBrowser wb, int w, int h)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var vo = wb.Document.DomDocument as IViewObject;
            if (vo == null)
            {
                wb.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
                return bmp;
            }
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    var r = new RECTL { Left = 0, Top = 0, Right = w, Bottom = h };
                    vo.Draw(1 /*DVASPECT_CONTENT*/, -1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, hdc, ref r, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                }
                finally { g.ReleaseHdc(hdc); }
            }
            return bmp;
        }

        // Sobre negro, cada píxel ya es su color multiplicado por la opacidad; la diferencia
        // con el dibujo sobre blanco da la opacidad. Resultado en PArgb, como el resto de imágenes.
        static Bitmap Combine(Bitmap white, Bitmap black)
        {
            int w = white.Width, h = white.Height;
            var rect = new Rectangle(0, 0, w, h);
            var wd = white.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var bd = black.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var wrow = new byte[wd.Stride];
            var brow = new byte[bd.Stride];
            var outBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            var od = outBmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            var orow = new byte[w * 4];
            bool any = false;
            try
            {
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(wd.Scan0 + y * wd.Stride, wrow, 0, wd.Stride);
                    Marshal.Copy(bd.Scan0 + y * bd.Stride, brow, 0, bd.Stride);
                    for (int x = 0; x < w; x++)
                    {
                        int i = x * 3, o = x * 4;
                        int db = wrow[i] - brow[i], dg = wrow[i + 1] - brow[i + 1], dr = wrow[i + 2] - brow[i + 2];
                        int a = 255 - (db + dg + dr) / 3;
                        if (a < 0) a = 0; else if (a > 255) a = 255;
                        if (a > 0) any = true;
                        orow[o] = (byte)Math.Min(a, (int)brow[i]);
                        orow[o + 1] = (byte)Math.Min(a, (int)brow[i + 1]);
                        orow[o + 2] = (byte)Math.Min(a, (int)brow[i + 2]);
                        orow[o + 3] = (byte)a;
                    }
                    Marshal.Copy(orow, 0, od.Scan0 + y * od.Stride, w * 4);
                }
            }
            finally
            {
                white.UnlockBits(wd);
                black.UnlockBits(bd);
                outBmp.UnlockBits(od);
            }
            if (!any) { outBmp.Dispose(); throw new NotSupportedException("el SVG no dibuja nada (puede ser una fuente o una colección de símbolos)"); }
            return outBmp;
        }
    }
}
