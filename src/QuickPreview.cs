using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace VisorFotos
{
    // Vista previa rápida: se marca un archivo en el Explorador, se pulsa Espacio y se abre una ventana con él.
    // Vive en el proceso de segundo plano (ValleView.exe /recortes); el gancho de teclado avisa de las pulsaciones.
    class QuickPreview
    {
        readonly Action<string> openEditor;
        QuickPreviewForm form;
        public event Action<IntPtr> WindowChanged;

        public QuickPreview(Action<string> openEditor) { this.openEditor = openEditor; }

        public static bool Enabled { get { return Settings.GetBool("preview.enabled", true); } }

        // QuickLook también usa el Espacio en el Explorador: si están los dos, se pelean por la tecla
        public static bool QuickLookRunning
        {
            get
            {
                try
                {
                    var ps = Process.GetProcessesByName("QuickLook");
                    foreach (var p in ps) p.Dispose();
                    return ps.Length > 0;
                }
                catch { return false; }
            }
        }

        public const string QuickLookWarning =
            "QuickLook está abierto en este equipo y también usa la tecla Espacio en el Explorador, así que los dos se pelearán por ella.\n\n" +
            "Para usar la vista previa de ValleView, cierra QuickLook y quítalo del inicio de Windows (o desinstálalo). " +
            "Si prefieres QuickLook, desactiva la de ValleView en ⋯ › Configuración.";

        public IntPtr WindowHandle
        {
            get { return form != null && !form.IsDisposed && form.IsHandleCreated ? form.Handle : IntPtr.Zero; }
        }

        // Espacio con el foco en la lista de archivos del Explorador o del escritorio
        public void FromExplorer(IntPtr fg)
        {
            ExplorerView v = null;
            try { v = ExplorerView.From(fg); }
            catch (Exception ex) { v = null; Log.Error("Leer la selección del Explorador", ex); }
            if (v == null || v.Selected.Count == 0)
            {
                if (v != null) v.Dispose();
                KeyHook.Replay(0x20); // no había nada que mostrar: el Explorador recibe su Espacio
                return;
            }
            bool open = form != null && !form.IsDisposed;
            if (open && v.Selected.Count == 1 && string.Equals(form.CurrentPath, v.Selected[0], StringComparison.OrdinalIgnoreCase))
            {
                v.Dispose();
                form.Close();
                return;
            }
            if (!open)
            {
                var f = new QuickPreviewForm(openEditor);
                f.FormClosed += (s, e) => { if (form == f) form = null; Notify(); };
                form = f;
            }
            form.ShowFrom(v);
            Notify();
        }

        // Teclas con la ventana de vista previa delante
        public void Key(int vk)
        {
            if (form != null && !form.IsDisposed) form.HandleKey(vk);
        }

        void Notify()
        {
            var h = WindowChanged;
            if (h != null) h(WindowHandle);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Lo que hay seleccionado en una ventana del Explorador o en el escritorio

    class ExplorerView : IDisposable
    {
        public readonly List<string> Selected = new List<string>();
        public string Focused;
        public IntPtr Window;
        Shell.IFolderView view;
        List<string> all, byIndex;

        // Se llama desde el gancho de teclado: solo mira clases de ventana, tiene que ser inmediato
        public static bool FileViewHasFocus(out IntPtr fg)
        {
            fg = W.GetForegroundWindow();
            return ListHasFocus(fg);
        }

        public static bool ListHasFocus(IntPtr fg)
        {
            string c = W.ClassOf(fg);
            if (c != "CabinetWClass" && c != "ExploreWClass" && c != "Progman" && c != "WorkerW") return false;
            IntPtr focus = W.FocusOf(fg, true);
            if (focus == IntPtr.Zero) return false;
            string fc = W.ClassOf(focus);
            if (fc != "DirectUIHWND" && fc != "SysListView32") return false;
            return W.ClassOf(W.GetParent(focus)) == "SHELLDLL_DefView";
        }

        public static ExplorerView From(IntPtr fg)
        {
            string c = W.ClassOf(fg);
            bool desktop = c == "Progman" || c == "WorkerW";
            var sw = (Shell.IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(Shell.CLSID_ShellWindows));
            Shell.IShellBrowser browser = null;
            try
            {
                if (desktop)
                {
                    object loc = 0, root = null; // CSIDL_DESKTOP
                    int h;
                    object disp = sw.FindWindowSW(ref loc, ref root, 8 /*SWC_DESKTOP*/, out h, 1 /*SWFO_NEEDDISPATCH*/);
                    browser = Shell.BrowserOf(disp);
                }
                else
                {
                    // con pestañas, todas comparten ventana: vale la pestaña que tiene el foco
                    IntPtr tab = ActiveTab(fg);
                    int n = sw.Count;
                    for (int i = 0; i < n && browser == null; i++)
                    {
                        object disp;
                        try { disp = sw.Item(i); } catch { continue; }
                        var b = Shell.BrowserOf(disp);
                        if (b == null) continue;
                        IntPtr w;
                        if (b.GetWindow(out w) == 0 && (w == tab || (tab == IntPtr.Zero && W.GetAncestor(w, 2) == fg))) browser = b;
                        else Marshal.ReleaseComObject(b);
                    }
                }
            }
            finally { Marshal.ReleaseComObject(sw); }
            if (browser == null) return null;

            object sv;
            if (browser.QueryActiveShellView(out sv) != 0 || sv == null) return null;
            var fv = sv as Shell.IFolderView;
            if (fv == null) return null;
            var v = new ExplorerView { Window = fg, view = fv };
            v.Selected.AddRange(v.Paths(1 /*SVGIO_SELECTION*/).Where(p => p != null));
            int focused;
            if (v.Selected.Count > 1 && fv.GetFocusedItem(out focused) == 0 && focused >= 0)
            {
                var idx = v.ByIndex;
                if (focused < idx.Count) v.Focused = idx[focused];
            }
            return v;
        }

        static IntPtr ActiveTab(IntPtr fg)
        {
            for (IntPtr h = W.FocusOf(fg, false); h != IntPtr.Zero && h != fg; h = W.GetParent(h))
                if (W.ClassOf(h) == "ShellTabWindowClass") return h;
            return W.FindWindowEx(fg, IntPtr.Zero, "ShellTabWindowClass", null);
        }

        // todos los elementos, en el orden en que se ven
        public List<string> All
        {
            get
            {
                if (all == null) all = Paths(2 | 0x80000000 /*SVGIO_ALLVIEW | SVGIO_FLAG_VIEWORDER*/).Where(p => p != null).ToList();
                return all;
            }
        }

        // todos los elementos, en el orden interno que usa SelectItem
        List<string> ByIndex
        {
            get { if (byIndex == null) byIndex = Paths(2 /*SVGIO_ALLVIEW*/); return byIndex; }
        }

        // marca el archivo en el Explorador, para que al cerrar quede seleccionado el último que se ha visto
        public void Select(string path)
        {
            try
            {
                int i = ByIndex.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) view.SelectItem(i, 1 | 4 | 8 | 16); // SELECT | DESELECTOTHERS | ENSUREVISIBLE | FOCUSED
            }
            catch { }
        }

        List<string> Paths(uint flags)
        {
            var list = new List<string>();
            object o;
            Guid iid = typeof(ComTypes.IDataObject).GUID;
            try
            {
                if (view.Items(flags, ref iid, out o) != 0 || o == null) return list;
            }
            catch { return list; }
            var data = o as ComTypes.IDataObject;
            if (data == null) return list;
            try { Shell.ReadIdListArray(data, list); }
            catch { }
            finally { Marshal.ReleaseComObject(data); }
            return list;
        }

        public void Dispose()
        {
            if (view != null) { try { Marshal.ReleaseComObject(view); } catch { } view = null; }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // La ventana

    class QuickPreviewForm : Form
    {
        enum Kind { None, Image, Info }

        static readonly string[] TextExts = {
            ".txt", ".md", ".markdown", ".log", ".csv", ".tsv", ".json", ".xml", ".ini", ".cfg", ".conf", ".yml", ".yaml",
            ".toml", ".cs", ".js", ".ts", ".tsx", ".jsx", ".py", ".ps1", ".psm1", ".cmd", ".bat", ".sh", ".sql", ".css",
            ".scss", ".java", ".c", ".cpp", ".h", ".hpp", ".go", ".rs", ".rb", ".php", ".vb", ".srt", ".vtt", ".reg", ".gitignore"
        };

        readonly Action<string> openEditor;
        readonly int header, pad;
        ExplorerView source;
        List<string> multi;
        string current;
        int token;
        bool placed, resizing;

        Kind kind;
        Control body;
        Bitmap image, scaled, thumb;
        string subtitle = "", counter = "", message;
        bool loading;

        Rectangle openRect, closeRect;
        int hot; // 1 abrir, 2 cerrar
        Bitmap closeGlyph;

        public string CurrentPath { get { return current; } }

        public QuickPreviewForm(Action<string> openEditor)
        {
            this.openEditor = openEditor;
            header = Theme.S(48);
            pad = Theme.S(6);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.UI;
            KeyPreview = true;
            MinimumSize = new Size(Theme.S(380), Theme.S(260));
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            Text = "Vista previa";
            closeGlyph = Theme.Glyph("", Theme.S(14), Theme.TextDim);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int round = 2; W.DwmSetWindowAttribute(Handle, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref round, 4); } catch { }
        }

        Rectangle ContentRect
        {
            get { return new Rectangle(pad, header, Math.Max(1, ClientSize.Width - pad * 2), Math.Max(1, ClientSize.Height - header - pad)); }
        }

        // ---------- abrir ----------

        public void ShowFrom(ExplorerView v)
        {
            var h = Handle; // la ventana tiene que existir para BeginInvoke
            if (source != null) source.Dispose();
            source = v;
            multi = v.Selected.Count > 1 ? v.Selected : null;
            string start = v.Selected[0];
            if (v.Focused != null && v.Selected.Contains(v.Focused, StringComparer.OrdinalIgnoreCase)) start = v.Focused;
            ShowFile(start);
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            shownAt = Environment.TickCount;
            Native.ForceForeground(Handle);
        }

        // sin Explorador: ValleView.exe /vistaprevia <archivo> recorre los archivos de su carpeta
        public static void RunStandalone(string file)
        {
            file = Path.GetFullPath(file);
            var list = new List<string>();
            try
            {
                string dir = Path.GetDirectoryName(file);
                list.AddRange(Directory.GetDirectories(dir).OrderBy(p => p, new LogicalComparer()));
                list.AddRange(Directory.GetFiles(dir).OrderBy(p => p, new LogicalComparer()));
            }
            catch { }
            if (!list.Contains(file, StringComparer.OrdinalIgnoreCase)) list.Insert(0, file);
            var f = new QuickPreviewForm(p =>
            {
                try { Process.Start(Application.ExecutablePath, "\"" + p + "\""); } catch { }
            });
            f.multi = list;
            var h = f.Handle;
            f.ShowFile(file);
            // VISOR_TEST=<carpeta>: guarda una captura de la ventana y se cierra
            string testDir = Environment.GetEnvironmentVariable("VISOR_TEST");
            if (!string.IsNullOrEmpty(testDir))
            {
                var t = new System.Windows.Forms.Timer { Interval = 4000 };
                int waited = 0;
                t.Tick += (s, e) =>
                {
                    // los documentos grandes tardan en leerse: se espera hasta 30 s
                    if (f.loading && (waited += t.Interval) < 30000) { t.Interval = 1000; return; }
                    t.Stop();
                    try
                    {
                        Directory.CreateDirectory(testDir);
                        var b = f.Bounds;
                        using (var bmp = new Bitmap(b.Width, b.Height))
                        {
                            // solo esta ventana, aunque haya otras encima
                            using (var g = Graphics.FromImage(bmp))
                            {
                                IntPtr dc = g.GetHdc();
                                W.PrintWindow(f.Handle, dc, 2 /*PW_RENDERFULLCONTENT*/);
                                g.ReleaseHdc(dc);
                            }
                            string ext = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
                            bmp.Save(Path.Combine(testDir, "vistaprevia-" + ext + ".png"), ImageFormat.Png);
                        }
                    }
                    catch (Exception ex) { File.WriteAllText(Path.Combine(testDir, "vistaprevia-error.txt"), ex.ToString()); }
                    f.Close();
                };
                f.Shown += (s, e) => t.Start();
            }
            Application.Run(f);
        }

        class LogicalComparer : IComparer<string>
        {
            public int Compare(string a, string b) { return W.StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)); }
        }

        List<string> Items { get { return multi ?? (source != null ? source.All : new List<string>()); } }

        void Navigate(int dir)
        {
            var list = Items;
            int i = list.FindIndex(p => string.Equals(p, current, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            int j = i + dir;
            if (j < 0 || j >= list.Count) return;
            ShowFile(list[j]);
            if (multi == null && source != null) source.Select(list[j]);
        }

        public void HandleKey(int vk)
        {
            switch (vk)
            {
                case 0x20: case 0x1B: Close(); break;
                case 0x25: Navigate(-1); break;
                case 0x27: Navigate(1); break;
                case 0x0D: OpenCurrent(); break;
            }
        }

        // por si las teclas llegan sin pasar por el gancho (por ejemplo, con /vistaprevia)
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Space: HandleKey(0x20); return true;
                case Keys.Escape: HandleKey(0x1B); return true;
                case Keys.Enter: HandleKey(0x0D); return true;
                case Keys.Left: HandleKey(0x25); return true;
                case Keys.Right: HandleKey(0x27); return true;
                case Keys.F: ToggleBackdrop(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void ShowFile(string path)
        {
            Settings.Load(); // el fondo de las transparencias se elige en la ventana normal
            ClearContent();
            current = path;
            token++;
            message = null;
            subtitle = "";
            Text = Path.GetFileName(path.TrimEnd('\\'));
            if (Text.Length == 0) Text = path;
            string ext = Path.GetExtension(path).ToLowerInvariant();

            if (Directory.Exists(path)) ShowInfo(null);
            else if (!File.Exists(path)) ShowInfo("El archivo ya no existe.");
            else if (ImageIO.IsImage(path)) ShowImage();
            else if (MediaView.Handles(ext)) ShowMedia(ext);
            else if (TextExts.Contains(ext)) ShowText(path, false);
            else if (ext == ".zip") ShowText(path, true);
            // Word, Excel y PowerPoint de internet (adjuntos del correo): Windows y Office los bloquean,
            // así que se leen con el lector propio; también si no hay Office
            else if (OfficeDoc.Handles(ext) && (ShellFile.FromInternet(path) || !PreviewHandlerView.Find(ext, out handlerProbe))) ShowOffice(path);
            else if (!ShowHandler(ext)) ShowInfo(null);

            UpdateCounter();
            Invalidate();
        }

        void UpdateCounter()
        {
            counter = "";
            var list = multi;
            if (list == null && source != null) list = source.All;
            if (list == null || list.Count < 2) return;
            int i = list.FindIndex(p => string.Equals(p, current, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) counter = (i + 1) + " de " + list.Count;
        }

        void ClearContent()
        {
            kind = Kind.None;
            loading = false;
            if (body != null)
            {
                var b = body;
                body = null;
                Controls.Remove(b);
                b.Dispose();
            }
            if (image != null) { image.Dispose(); image = null; }
            if (scaled != null) { scaled.Dispose(); scaled = null; }
            if (thumb != null) { thumb.Dispose(); thumb = null; }
        }

        void SetBody(Control c)
        {
            body = c;
            c.Bounds = ContentRect;
            Controls.Add(c);
        }

        // ---------- tamaño de la ventana según el contenido ----------

        Rectangle WorkArea
        {
            get { return Screen.FromHandle(source != null && W.IsWindow(source.Window) ? source.Window : Handle).WorkingArea; }
        }

        void FitTo(Size want)
        {
            var wa = WorkArea;
            int cw = pad * 2, ch = header + pad;
            int maxW = (int)(wa.Width * 0.8) - cw, maxH = (int)(wa.Height * 0.85) - ch;
            float z = Math.Min(1f, Math.Min(maxW / (float)Math.Max(1, want.Width), maxH / (float)Math.Max(1, want.Height)));
            int w = Math.Max(MinimumSize.Width, (int)(want.Width * z) + cw);
            int h = Math.Max(MinimumSize.Height, (int)(want.Height * z) + ch);
            Rectangle r;
            if (!placed) r = new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
            else
            {
                var b = Bounds;
                r = new Rectangle(b.X + b.Width / 2 - w / 2, b.Y + b.Height / 2 - h / 2, w, h);
                if (r.Right > wa.Right) r.X = wa.Right - r.Width;
                if (r.Bottom > wa.Bottom) r.Y = wa.Bottom - r.Height;
                if (r.X < wa.X) r.X = wa.X;
                if (r.Y < wa.Y) r.Y = wa.Y;
            }
            placed = true;
            Bounds = r;
        }

        Size DocumentSize
        {
            get
            {
                var wa = WorkArea;
                return new Size(Math.Min((int)(wa.Width * 0.6), Theme.S(1000)), (int)(wa.Height * 0.85));
            }
        }

        // ---------- fotos ----------

        void ShowImage()
        {
            kind = Kind.Image;
            loading = true;
            if (!placed) FitTo(new Size(Theme.S(900), Theme.S(600)));
            string p = current;
            int t = token;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                LoadedImage li = null;
                string why = null;
                bool alpha = false, darkImg = false;
                try { li = ImageIO.Load(p); Backdrop.Analyze(li.Bitmap, out alpha, out darkImg); }
                catch (Exception ex)
                {
                    li = null;
                    why = ex is NotSupportedException ? ex.Message : null;
                    Log.Error("Vista previa de " + Path.GetFileName(p), ex);
                }
                Post(() =>
                {
                    if (t != token) { if (li != null) li.Bitmap.Dispose(); return; }
                    loading = false;
                    if (li == null || li.Bitmap == null)
                    {
                        ShowInfo(why != null ? "No se puede mostrar: " + why : "No se pudo abrir la imagen.");
                        Invalidate();
                        return;
                    }
                    image = li.Bitmap;
                    imageAlpha = alpha; imageDark = darkImg;
                    subtitle = image.Width + " × " + image.Height + "  ·  " + ImageIO.FormatSize(li.FileSize);
                    FitTo(image.Size);
                    Invalidate();
                }, () => { if (li != null) li.Bitmap.Dispose(); });
            });
        }

        Rectangle ImageRect(Rectangle area)
        {
            float z = Math.Min(1f, Math.Min(area.Width / (float)image.Width, area.Height / (float)image.Height));
            int w = Math.Max(1, (int)Math.Round(image.Width * z)), h = Math.Max(1, (int)Math.Round(image.Height * z));
            return new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }

        // ---------- vídeo y audio ----------

        void ShowMedia(string ext)
        {
            bool audio = MediaView.IsAudio(ext);
            subtitle = ShellFile.Describe(current);
            FitTo(audio ? new Size(Theme.S(560), Theme.S(360)) : new Size(Theme.S(960), Theme.S(540) + MediaView.BarHeight));
            var mv = new MediaView(audio);
            SetBody(mv);
            int t = token;
            string p = current;
            mv.VideoSize += sz =>
            {
                if (t != token) return;
                FitTo(new Size(sz.Width, sz.Height + MediaView.BarHeight));
            };
            mv.Info += s => { if (t == token) { subtitle = s; Invalidate(); } };
            mv.Failed += () => BeginInvoke(new Action(() =>
            {
                if (t != token) return;
                ClearContent();
                ShowInfo("Windows no puede reproducir este archivo (puede que le falte el códec).");
                Invalidate();
            }));
            BeginInvoke(new Action(() => { if (t == token && body == mv) mv.Start(p); }));
        }

        // ---------- texto y ZIP ----------

        void ShowText(string path, bool zip)
        {
            string s;
            try { s = zip ? ZipListing(path) : ReadText(path); }
            catch (Exception ex) { ShowInfo("No se pudo leer: " + ex.Message); return; }
            subtitle = ShellFile.Describe(path);
            var size = DocumentSize;
            FitTo(new Size(Math.Min(size.Width, Theme.S(900)), (int)(size.Height * 0.9)));
            var tb = new TextBox
            {
                Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, MaxLength = 0,
                ScrollBars = ScrollBars.Vertical, WordWrap = true,
                BackColor = Theme.CanvasBg, ForeColor = Theme.Text,
                Font = new Font("Consolas", Theme.SF(13f), GraphicsUnit.Pixel)
            };
            tb.Text = s;
            tb.Select(0, 0);
            // un margen alrededor del texto
            var holder = new Panel { BackColor = Theme.CanvasBg, Padding = new Padding(Theme.S(14), Theme.S(10), Theme.S(4), Theme.S(4)) };
            tb.Dock = DockStyle.Fill;
            holder.Controls.Add(tb);
            SetBody(holder);
            try { Theme.DarkScrollbars(tb); } catch { }
        }

        static string ReadText(string path)
        {
            const int max = 1 << 20;
            byte[] data;
            bool cut;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                int n = (int)Math.Min(fs.Length, max);
                data = new byte[n];
                int read = 0;
                while (read < n) { int r = fs.Read(data, read, n - read); if (r <= 0) break; read += r; }
                cut = fs.Length > max;
            }
            int len = data.Length;
            if (cut) { int nl = Array.LastIndexOf(data, (byte)10); if (nl > 0) len = nl + 1; }
            string s;
            if (len >= 2 && data[0] == 0xFF && data[1] == 0xFE) s = Encoding.Unicode.GetString(data, 2, len - 2);
            else if (len >= 2 && data[0] == 0xFE && data[1] == 0xFF) s = Encoding.BigEndianUnicode.GetString(data, 2, len - 2);
            else
            {
                int start = len >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
                try { s = new UTF8Encoding(false, true).GetString(data, start, len - start); }
                catch (DecoderFallbackException) { s = Encoding.Default.GetString(data, start, len - start); }
            }
            s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n").Replace('\0', ' ');
            if (cut) s += "\r\n\r\n… (solo se muestra el principio del archivo)";
            return s;
        }

        static string ZipListing(string path)
        {
            var sb = new StringBuilder();
            using (var z = ZipFile.OpenRead(path))
            {
                var files = z.Entries.Where(e => !e.FullName.EndsWith("/")).OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).ToList();
                long total = 0;
                foreach (var e in files) total += e.Length;
                sb.Append(files.Count == 1 ? "1 archivo" : files.Count + " archivos").Append(" · ").Append(ImageIO.FormatSize(total)).AppendLine(" sin comprimir");
                sb.AppendLine();
                foreach (var e in files)
                {
                    sb.Append(ImageIO.FormatSize(e.Length).PadLeft(10)).Append("   ").AppendLine(e.FullName);
                    if (sb.Length > (1 << 20)) { sb.AppendLine("…"); break; }
                }
            }
            return sb.ToString();
        }

        // ---------- documentos: los visores del panel de vista previa de Windows ----------

        static bool StartsWithPdf(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var b = new byte[5];
                    return fs.Read(b, 0, 5) == 5 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F' && b[4] == '-';
                }
            }
            catch { return false; }
        }

        bool ShowHandler(string ext)
        {
            Guid clsid;
            // los .ai llevan dentro un PDF: el visor de PDF los muestra ajustados a la mesa de trabajo, mucho más grandes
            // que el de Illustrator, que dibuja todo el lienzo
            if ((ext == ".ai" || ext == ".ait") && StartsWithPdf(current) && PreviewHandlerView.Find(".pdf", out clsid)) { }
            else if (!PreviewHandlerView.Find(ext, out clsid)) return false;
            subtitle = ShellFile.Describe(current);
            FitTo(DocumentSize);
            var hv = new PreviewHandlerView();
            SetBody(hv);
            loading = true;
            int t = token;
            string p = current;
            BeginInvoke(new Action(() =>
            {
                if (t != token || body != hv) return;
                Update(); // que se vea la ventana antes de que el visor empiece a trabajar
                bool ok = false;
                string why = "";
                try { ok = hv.Open(p, clsid); } catch (Exception ex) { ok = false; why = ex.Message; }
                if (t != token) return;
                loading = false;
                if (!ok)
                {
                    why = hv.LastError + " " + why;
                    Log.Warn("El visor de Windows no pudo mostrar " + Path.GetFileName(p) + ": " + why.Trim());
                    string td = Environment.GetEnvironmentVariable("VISOR_TEST");
                    if (!string.IsNullOrEmpty(td)) try { File.WriteAllText(Path.Combine(td, "vistaprevia-handler.txt"), p + "\r\n" + why); } catch { }
                    ClearContent();
                    // Windows y Office no muestran documentos descargados de internet hasta que se desbloquean
                    if (OfficeDoc.Handles(Path.GetExtension(p).ToLowerInvariant())) ShowOffice(p);
                    else if (ShellFile.FromInternet(p)) ShowBlocked();
                    else ShowInfo("No se pudo mostrar la vista previa de este archivo.");
                }
                Invalidate();
            }));
            return true;
        }

        Guid handlerProbe;

        // ---------- Word, Excel y PowerPoint con el lector propio ----------

        void ShowOffice(string path)
        {
            subtitle = ShellFile.Describe(path);
            bool internet = ShellFile.FromInternet(path);
            FitTo(DocumentSize);
            loading = true;
            int t = token;
            string p = path;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                OfficeDoc.Result res = null;
                string why = null;
                try { res = OfficeDoc.Load(p); }
                catch (Exception ex)
                {
                    why = ex is NotSupportedException ? ex.Message : "no se pudo leer";
                    if (!(ex is NotSupportedException)) Log.Error("Vista simplificada de " + Path.GetFileName(p), ex);
                }
                Post(() =>
                {
                    if (t != token) return;
                    loading = false;
                    if (res == null)
                    {
                        if (internet) ShowBlocked("No se puede mostrar una vista simplificada: " + why + ".");
                        else ShowInfo("No se puede mostrar: " + why + ".");
                        Invalidate();
                        return;
                    }
                    string td = Environment.GetEnvironmentVariable("VISOR_TEST");
                    if (!string.IsNullOrEmpty(td))
                        try { File.WriteAllText(Path.Combine(td, "vistaprevia-" + Path.GetExtension(p).TrimStart('.') + ".html"), res.Pages[0]); } catch { }
                    if (res.Wide)
                    {
                        var wa = WorkArea;
                        FitTo(new Size((int)(wa.Width * 0.75), (int)(wa.Height * 0.8)));
                    }
                    SetBody(new OfficeView(res, internet, Unblock));
                    Invalidate();
                }, () => { });
            });
        }

        void ShowBlocked() { ShowBlocked(null); }

        void ShowBlocked(string extra)
        {
            subtitle = ShellFile.Describe(current);
            FitTo(new Size(Theme.S(560), Theme.S(380)));
            string msg = "Este archivo viene de internet y Windows bloquea su vista previa.";
            if (extra != null) msg = extra + "\n" + msg;
            SetBody(new BlockedView(msg + "\nSi confías en quien te lo envió, puedes desbloquearlo.", Unblock));
        }

        // Quita la marca «descargado de internet» (como Propiedades › Desbloquear), con confirmación
        void Unblock()
        {
            string p = current;
            if (p == null || !File.Exists(p)) return;
            int r = Choice.Ask(this, "Desbloquear",
                "«" + Path.GetFileName(p) + "» viene de internet.\n\n" +
                "Si lo desbloqueas, Windows dejará de tratarlo como descargado: la vista previa de Office lo mostrará tal cual " +
                "y se abrirá sin Vista protegida, con macros si las tiene.\n\nHazlo solo si confías en quien te lo envió.",
                new[] { "Desbloquear", "Cancelar" }, 1);
            if (r != 0) return;
            if (!W.DeleteFile(p + ":Zone.Identifier") && ShellFile.FromInternet(p))
            {
                MessageBox.Show(this, "No se pudo desbloquear el archivo (puede que esté abierto o en una carpeta de solo lectura).", Installer.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Log.Info("Desbloqueado desde la vista previa: " + Path.GetFileName(p));
            ShowFile(p);
        }

        // ---------- cualquier otro archivo: miniatura de Windows y datos ----------

        void ShowInfo(string msg)
        {
            kind = Kind.Info;
            message = msg;
            subtitle = ShellFile.Describe(current);
            FitTo(new Size(Theme.S(560), Theme.S(380)));
            string p = current;
            int t = token;
            int px = Theme.S(256);
            var wa = WorkArea;
            int bigPx = Math.Min(Theme.S(1280), Math.Max(wa.Width, wa.Height));
            bool isFile = File.Exists(p);
            var th = new Thread(() =>
            {
                Bitmap b = null;
                bool big = false;
                try
                {
                    // si el programa del formato da una miniatura de verdad (Illustrator, InDesign…), se pide grande
                    if (isFile)
                    {
                        b = ShellFile.Thumbnail(p, bigPx, 0x08 /*SIIGBF_THUMBNAILONLY*/);
                        if (b != null && Math.Max(b.Width, b.Height) <= Theme.S(300)) { b.Dispose(); b = null; }
                        big = b != null;
                    }
                }
                catch { b = null; }
                try { if (b == null) b = ShellFile.Thumbnail(p, px, 0); }
                catch (Exception ex)
                {
                    b = null;
                    Log.Error("Miniatura de " + Path.GetFileName(p), ex);
                    string td = Environment.GetEnvironmentVariable("VISOR_TEST");
                    if (!string.IsNullOrEmpty(td)) try { File.WriteAllText(Path.Combine(td, "vistaprevia-miniatura.txt"), ex.ToString()); } catch { }
                }
                Post(() =>
                {
                    if (t != token || kind != Kind.Info) { if (b != null) b.Dispose(); return; }
                    thumb = b;
                    if (big) FitTo(new Size(b.Width, b.Height + Theme.S(message != null ? 112 : 86)));
                    Invalidate();
                }, () => { if (b != null) b.Dispose(); });
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
        }

        // ---------- acciones ----------

        void OpenCurrent()
        {
            string p = current;
            if (p == null) return;
            Close();
            try
            {
                if (File.Exists(p) && ImageIO.IsImage(p)) openEditor(p);
                else Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("No se pudo abrir:\n" + ex.Message, Installer.AppName);
            }
        }

        string OpenLabel
        {
            get
            {
                if (current == null) return "Abrir";
                if (Directory.Exists(current)) return "Abrir carpeta";
                return ImageIO.IsImage(current) ? "Abrir con " + Installer.AppName : "Abrir";
            }
        }

        void Post(Action a, Action ifClosed)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) { ifClosed(); return; }
                BeginInvoke(new Action(() => { if (IsDisposed) ifClosed(); else a(); }));
            }
            catch { ifClosed(); }
        }

        // ---------- cerrar al hacer clic fuera ----------

        public static bool CloseOnBlur { get { return Settings.GetBool("preview.closeOnBlur", true); } }
        int shownAt;
        bool blurClosed;

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!CloseOnBlur || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VISOR_TEST"))) return;
            // se mira un momento después qué ventana ha quedado delante
            var t = new System.Windows.Forms.Timer { Interval = 150 };
            t.Tick += (s, a) =>
            {
                t.Dispose();
                if (IsDisposed || !Visible || unchecked(Environment.TickCount - shownAt) < 600) return;
                IntPtr fg = W.GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == Handle) return;
                // los visores de documentos (Word, PDF…) son ventanas hijas de esta, aunque sean de otro proceso
                if (W.GetAncestor(fg, 2 /*GA_ROOT*/) == Handle || W.GetAncestor(fg, 3 /*GA_ROOTOWNER*/) == Handle) return;
                blurClosed = true;
                Close();
            };
            t.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ClearContent();
            // si se cerró por hacer clic en otra ventana, no se le quita el foco
            IntPtr back = source != null && !blurClosed ? source.Window : IntPtr.Zero;
            if (source != null) { source.Dispose(); source = null; }
            base.OnFormClosed(e);
            if (back != IntPtr.Zero && W.IsWindow(back)) W.SetForegroundWindow(back);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { ClearContent(); if (closeGlyph != null) closeGlyph.Dispose(); }
            base.Dispose(disposing);
        }

        // ---------- ventana sin bordes: mover y cambiar de tamaño ----------

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 /*WM_NCHITTEST*/)
            {
                long lp = m.LParam.ToInt64();
                var pt = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                int g = Theme.S(6);
                bool l = pt.X < g, r = pt.X >= ClientSize.Width - g, t = pt.Y < g, b = pt.Y >= ClientSize.Height - g;
                int hit = 0;
                if (t && l) hit = 13; else if (t && r) hit = 14; else if (b && l) hit = 16; else if (b && r) hit = 17;
                else if (l) hit = 10; else if (r) hit = 11; else if (t) hit = 12; else if (b) hit = 15;
                else if (pt.Y < header && !openRect.Contains(pt) && !closeRect.Contains(pt)) hit = 2; // HTCAPTION
                if (hit != 0) { m.Result = new IntPtr(hit); return; }
            }
            else if (m.Msg == 0xA3 /*WM_NCLBUTTONDBLCLK*/) return; // sin maximizar
            base.WndProc(ref m);
        }

        protected override void OnResizeBegin(EventArgs e) { resizing = true; base.OnResizeBegin(e); }

        protected override void OnResizeEnd(EventArgs e)
        {
            resizing = false;
            base.OnResizeEnd(e);
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (body != null) body.Bounds = ContentRect;
            Invalidate();
        }

        // ---------- ratón ----------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = openRect.Contains(e.Location) ? 1 : closeRect.Contains(e.Location) ? 2 : 0;
            if (h != hot) { hot = h; Invalidate(new Rectangle(0, 0, ClientSize.Width, header)); }
            Cursor = h != 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot != 0) { hot = 0; Invalidate(new Rectangle(0, 0, ClientSize.Width, header)); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (closeRect.Contains(e.Location)) Close();
            else if (openRect.Contains(e.Location)) OpenCurrent();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && ContentRect.Contains(e.Location) && (kind == Kind.Image || kind == Kind.Info)) OpenCurrent();
        }

        // ---------- pintar ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            int W_ = ClientSize.Width;

            // cabecera
            var closeSz = Theme.S(36);
            closeRect = new Rectangle(W_ - Theme.S(8) - closeSz, (header - Theme.S(32)) / 2, closeSz, Theme.S(32));
            string label = OpenLabel;
            var ls = TextRenderer.MeasureText(g, label, Theme.UI);
            openRect = new Rectangle(closeRect.X - Theme.S(8) - ls.Width - Theme.S(24), (header - Theme.S(30)) / 2, ls.Width + Theme.S(24), Theme.S(30));

            using (var b = new SolidBrush(hot == 1 ? Theme.Hover : Theme.Panel2))
            using (var path = Theme.RoundRect(openRect, Theme.S(6)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(b, path);
                g.SmoothingMode = SmoothingMode.None;
            }
            TextRenderer.DrawText(g, label, Theme.UI, openRect, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (hot == 2)
                using (var b = new SolidBrush(Color.FromArgb(196, 43, 28)))
                using (var path = Theme.RoundRect(closeRect, Theme.S(6)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillPath(b, path);
                    g.SmoothingMode = SmoothingMode.None;
                }
            g.DrawImage(closeGlyph, closeRect.X + (closeRect.Width - closeGlyph.Width) / 2, closeRect.Y + (closeRect.Height - closeGlyph.Height) / 2);

            int right = openRect.X - Theme.S(12);
            if (counter.Length > 0)
            {
                var cs = TextRenderer.MeasureText(g, counter, Theme.UI);
                TextRenderer.DrawText(g, counter, Theme.UI, new Rectangle(right - cs.Width, 0, cs.Width, header), Theme.TextDim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                right -= cs.Width + Theme.S(16);
            }

            int x = Theme.S(16);
            int avail = Math.Max(0, right - x);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            var ns = TextRenderer.MeasureText(g, Text, Theme.UIBold);
            int nameW = Math.Min(ns.Width, avail);
            TextRenderer.DrawText(g, Text, Theme.UIBold, new Rectangle(x, 0, nameW, header), Theme.Text, flags);
            int sx = x + nameW + Theme.S(10);
            if (subtitle.Length > 0 && right - sx > Theme.S(60))
                TextRenderer.DrawText(g, subtitle, Theme.UI, new Rectangle(sx, 0, right - sx, header), Theme.TextDim, flags);

            // contenido
            var cr = ContentRect;
            if (body == null)
            {
                using (var b = new SolidBrush(Theme.CanvasBg)) g.FillRectangle(b, cr);
                if (kind == Kind.Image && image != null) PaintImage(g, cr);
                else if (kind == Kind.Info) PaintInfo(g, cr);
                if (loading && image == null)
                    TextRenderer.DrawText(g, "Cargando…", Theme.UI, cr, Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }

        bool imageAlpha, imageDark; // transparencia de la imagen mostrada (ver Backdrop)

        void ToggleBackdrop()
        {
            if (kind != Kind.Image || image == null) return;
            Settings.Load();
            Settings.Set("view.alphaBg", Backdrop.WantsLight(imageAlpha, imageDark) ? "dark" : "light");
            Settings.Save();
            Invalidate();
        }

        void PaintImage(Graphics g, Rectangle cr)
        {
            var r = ImageRect(cr);
            if (Backdrop.WantsLight(imageAlpha, imageDark)) Backdrop.Paint(g, r);
            if (resizing || r.Width * r.Height > 9000000)
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(image, r);
                return;
            }
            if (scaled == null || scaled.Width != r.Width || scaled.Height != r.Height)
            {
                if (scaled != null) scaled.Dispose();
                if (r.Width == image.Width && r.Height == image.Height) scaled = new Bitmap(image);
                else
                {
                    scaled = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb);
                    using (var sg = Graphics.FromImage(scaled))
                    {
                        sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        using (var ia = new ImageAttributes())
                        {
                            ia.SetWrapMode(WrapMode.TileFlipXY);
                            sg.DrawImage(image, new Rectangle(0, 0, r.Width, r.Height), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, ia);
                        }
                    }
                }
            }
            g.DrawImageUnscaled(scaled, r.X, r.Y);
        }

        void PaintInfo(Graphics g, Rectangle cr)
        {
            int textH = Theme.S(message != null ? 96 : 70);
            var area = new Rectangle(cr.X, cr.Y + Theme.S(16), cr.Width, Math.Max(10, cr.Height - textH - Theme.S(16)));
            if (thumb != null)
            {
                float z = Math.Min(1f, Math.Min(area.Width / (float)thumb.Width, area.Height / (float)thumb.Height));
                int w = (int)(thumb.Width * z), h = (int)(thumb.Height * z);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(thumb, area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
            }
            int y = area.Bottom + Theme.S(4);
            var f = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, Text, Theme.UIBold, new Rectangle(cr.X + Theme.S(12), y, cr.Width - Theme.S(24), Theme.S(24)), Theme.Text, f);
            TextRenderer.DrawText(g, subtitle, Theme.UI, new Rectangle(cr.X + Theme.S(12), y + Theme.S(24), cr.Width - Theme.S(24), Theme.S(22)), Theme.TextDim, f);
            if (message != null)
                TextRenderer.DrawText(g, message, Theme.UI, new Rectangle(cr.X + Theme.S(12), y + Theme.S(50), cr.Width - Theme.S(24), Theme.S(40)), Theme.Warn,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Datos y miniatura de un archivo, como los muestra el Explorador

    static class ShellFile
    {
        public static string Describe(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    int n = 0;
                    try { foreach (var e in Directory.EnumerateFileSystemEntries(path)) { if (++n >= 10000) break; } } catch { }
                    return "Carpeta  ·  " + (n == 1 ? "1 elemento" : (n >= 10000 ? "más de 10.000" : n.ToString("N0")) + " elementos");
                }
                var fi = new FileInfo(path);
                return TypeName(path) + "  ·  " + ImageIO.FormatSize(fi.Length) + "  ·  " + fi.LastWriteTime.ToString("d MMM yyyy, HH:mm");
            }
            catch { return ""; }
        }

        // marca «descargado de internet» (flujo Zone.Identifier)
        public static bool FromInternet(string path)
        {
            try { return W.GetFileAttributes(path + ":Zone.Identifier") != -1; } catch { return false; }
        }

        public static string TypeName(string path)
        {
            var info = new W.SHFILEINFO();
            if (W.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(typeof(W.SHFILEINFO)), 0x400 /*SHGFI_TYPENAME*/) != IntPtr.Zero
                && !string.IsNullOrEmpty(info.szTypeName)) return info.szTypeName;
            string ext = Path.GetExtension(path);
            return ext.Length > 1 ? "Archivo " + ext.Substring(1).ToUpperInvariant() : "Archivo";
        }

        // miniatura (o icono grande) conservando la transparencia
        public static Bitmap Thumbnail(string path, int px) { return Thumbnail(path, px, 0); }

        public static Bitmap Thumbnail(string path, int px, int flags)
        {
            object o;
            Guid iid = typeof(Shell.IShellItemImageFactory).GUID;
            if (Shell.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out o) != 0 || o == null) return null;
            var f = (Shell.IShellItemImageFactory)o;
            IntPtr hbm;
            try
            {
                if (f.GetImage(new W.SIZE { cx = px, cy = px }, flags, out hbm) != 0 || hbm == IntPtr.Zero) return null;
            }
            finally { Marshal.ReleaseComObject(f); }
            try
            {
                using (var raw = Image.FromHbitmap(hbm))
                {
                    if (raw.PixelFormat != PixelFormat.Format32bppRgb) return new Bitmap(raw);
                    var rect = new Rectangle(0, 0, raw.Width, raw.Height);
                    var bd = raw.LockBits(rect, ImageLockMode.ReadOnly, raw.PixelFormat);
                    // la imagen puede venir de abajo arriba (paso negativo): se copia fila a fila
                    int stride = raw.Width * 4;
                    byte[] bytes = new byte[stride * raw.Height];
                    for (int y = 0; y < raw.Height; y++)
                        Marshal.Copy(bd.Scan0 + y * bd.Stride, bytes, y * stride, stride);
                    raw.UnlockBits(bd);
                    bool anyAlpha = false, allOpaque = true;
                    for (int i = 3; i < bytes.Length; i += 4)
                    {
                        if (bytes[i] != 0) anyAlpha = true;
                        if (bytes[i] != 255) allOpaque = false;
                    }
                    if (!anyAlpha || allOpaque) return new Bitmap(raw);
                    var bmp = new Bitmap(raw.Width, raw.Height, PixelFormat.Format32bppPArgb);
                    var od = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                    for (int y = 0; y < raw.Height; y++)
                        Marshal.Copy(bytes, y * stride, od.Scan0 + y * od.Stride, stride);
                    bmp.UnlockBits(od);
                    return bmp;
                }
            }
            finally { W.DeleteObject(hbm); }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Visor de documentos de Windows (el mismo que el panel de vista previa del Explorador)

    class PreviewHandlerView : Control
    {
        object handler;
        Shell.IPreviewHandler ph;
        ComTypes.IStream stream;

        public PreviewHandlerView()
        {
            BackColor = Theme.CanvasBg;
            SetStyle(ControlStyles.Selectable, true);
        }

        public static bool Find(string ext, out Guid clsid)
        {
            clsid = Guid.Empty;
            if (string.IsNullOrEmpty(ext)) return false;
            var sb = new StringBuilder(64);
            int len = sb.Capacity;
            // ASSOCF_INIT_DEFAULTTOSTAR, ASSOCSTR_SHELLEXTENSION
            if (W.AssocQueryString(0x4, 16, ext, "{8895b1c6-b41f-4c1c-a562-0d564250836f}", sb, ref len) != 0) return false;
            try { clsid = new Guid(sb.ToString()); return true; } catch { return false; }
        }

        public string LastError = "";

        public bool Open(string path, Guid clsid)
        {
            object o;
            Guid unk = new Guid("00000000-0000-0000-C000-000000000046");
            // en un proceso aparte (prevhost), como hace el Explorador; si no se puede, dentro de este
            int hr = W.CoCreateInstance(ref clsid, IntPtr.Zero, 4 /*CLSCTX_LOCAL_SERVER*/, ref unk, out o);
            LastError = clsid.ToString("B") + " local=" + hr.ToString("X8");
            if (hr != 0 || o == null)
            {
                hr = W.CoCreateInstance(ref clsid, IntPtr.Zero, 1 /*CLSCTX_INPROC_SERVER*/, ref unk, out o);
                LastError += " inproc=" + hr.ToString("X8");
                if (hr != 0 || o == null) return false;
            }
            handler = o;

            bool init = false;
            var wf = o as Shell.IInitializeWithFile;
            if (wf != null) { hr = wf.Initialize(path, 0); init = hr == 0; LastError += " file=" + hr.ToString("X8"); }
            if (!init)
            {
                var wi = o as Shell.IInitializeWithItem;
                if (wi != null)
                {
                    object item;
                    Guid iid = typeof(Shell.IShellItem).GUID;
                    if (Shell.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item) == 0 && item != null)
                    {
                        IntPtr pi = Marshal.GetComInterfaceForObject(item, typeof(Shell.IShellItem));
                        try { hr = wi.Initialize(pi, 0); init = hr == 0; LastError += " item=" + hr.ToString("X8"); }
                        finally { Marshal.Release(pi); Marshal.ReleaseComObject(item); }
                    }
                }
            }
            if (!init)
            {
                var ws = o as Shell.IInitializeWithStream;
                if (ws == null) LastError += " nostream";
                int hs = ws == null ? -1 : W.SHCreateStreamOnFileEx(path, 0x40 /*STGM_READ | STGM_SHARE_DENY_NONE*/, 0, false, IntPtr.Zero, out stream);
                if (ws != null && hs != 0) LastError += " shstream=" + hs.ToString("X8");
                if (ws != null && hs == 0)
                {
                    hr = ws.Initialize(stream, 0);
                    init = hr == 0;
                    LastError += " stream=" + hr.ToString("X8");
                }
            }
            if (!init) { Release(); return false; }

            ph = o as Shell.IPreviewHandler;
            if (ph == null) { Release(); return false; }
            try
            {
                var vis = o as Shell.IPreviewHandlerVisuals;
                if (vis != null)
                {
                    vis.SetBackgroundColor(ColorTranslator.ToWin32(Theme.CanvasBg));
                    vis.SetTextColor(ColorTranslator.ToWin32(Theme.Text));
                }
            }
            catch { }
            var r = Rect();
            hr = ph.SetWindow(Handle, ref r);
            LastError += " window=" + hr.ToString("X8");
            if (hr != 0) { Release(); return false; }
            hr = ph.DoPreview();
            LastError += " preview=" + hr.ToString("X8");
            if (hr != 0) { Release(); return false; }
            return true;
        }

        W.RECT Rect() { return new W.RECT { Left = 0, Top = 0, Right = ClientSize.Width, Bottom = ClientSize.Height }; }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (ph != null) { var r = Rect(); try { ph.SetRect(ref r); } catch { } }
        }

        void Release()
        {
            if (ph != null) { try { ph.Unload(); } catch { } }
            ph = null;
            if (handler != null) { try { Marshal.FinalReleaseComObject(handler); } catch { } handler = null; }
            if (stream != null) { try { Marshal.ReleaseComObject(stream); } catch { } stream = null; }
        }

        protected override void Dispose(bool disposing)
        {
            Release();
            base.Dispose(disposing);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Vídeo y audio con Media Foundation (MFPlay), el reproductor que trae Windows

    class MediaView : Control
    {
        static readonly string[] VideoExts = { ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".asf", ".mkv", ".webm", ".3gp", ".3g2", ".mts", ".m2ts", ".ts", ".mpg", ".mpeg" };
        static readonly string[] AudioExts = { ".mp3", ".wav", ".m4a", ".aac", ".wma", ".flac" };
        static bool started;

        public static bool Handles(string ext) { return VideoExts.Contains(ext) || AudioExts.Contains(ext); }
        public static bool IsAudio(string ext) { return AudioExts.Contains(ext); }
        public static int BarHeight { get { return Theme.S(48); } }

        public event Action<Size> VideoSize;
        public event Action<string> Info;
        public event Action Failed;

        readonly bool audio;
        readonly VideoSurface video;
        readonly System.Windows.Forms.Timer timer;
        Mf.IMFPMediaPlayer player;
        Mf.Callback callback;
        string path;
        long duration, position;
        bool playing, muted, seeking, failed;
        Rectangle playRect, muteRect, trackRect;
        readonly Bitmap gPlay, gPause, gVolume, gMute, gNote;

        public MediaView(bool audio)
        {
            this.audio = audio;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.CanvasBg;
            video = new VideoSurface(this);
            video.Visible = !audio;
            video.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TogglePlay(); };
            Controls.Add(video);
            gPlay = Theme.Glyph("", Theme.S(18), Theme.Text);
            gPause = Theme.Glyph("", Theme.S(18), Theme.Text);
            gVolume = Theme.Glyph("", Theme.S(18), Theme.Text);
            gMute = Theme.Glyph("", Theme.S(18), Theme.Text);
            gNote = Theme.Glyph("", Theme.S(96), Theme.TextDim);
            timer = new System.Windows.Forms.Timer { Interval = 250 };
            timer.Tick += (s, e) => Poll();
        }

        public void Start(string file)
        {
            path = file;
            if (!started) { try { Mf.MFStartup(0x20070, 0); } catch { } started = true; }
            callback = new Mf.Callback();
            callback.Event += OnEvent;
            Mf.IMFPMediaPlayer p;
            int hr;
            try { hr = Mf.MFPCreateMediaPlayer(file, 1, 0, callback, video.Handle, out p); }
            catch (Exception ex) { hr = -1; p = null; Log.Error("Abrir el vídeo " + Path.GetFileName(file), ex); }
            if (hr != 0 || p == null)
            {
                Log.Warn("Media Foundation no pudo abrir " + Path.GetFileName(file) + " (0x" + hr.ToString("X8") + ").");
                Fail();
                return;
            }
            player = p;
            try { player.SetBorderColor(ColorTranslator.ToWin32(Theme.CanvasBg)); } catch { }
            playing = true;
            timer.Start();
        }

        void OnEvent(int type, int hr)
        {
            if (player == null) return;
            if (hr < 0 || type == 10 /*ERROR*/) { Fail(); return; }
            switch (type)
            {
                case 6: // MEDIAITEM_SET
                {
                    Mf.PROPVARIANT pv;
                    Guid g = Guid.Empty;
                    if (player.GetDuration(ref g, out pv) == 0) duration = pv.hVal;
                    W.SIZE v, ar;
                    bool hasVideo = player.GetNativeVideoSize(out v, out ar) == 0 && v.cx > 0 && v.cy > 0;
                    string s = ShellFile.Describe(path);
                    if (hasVideo)
                    {
                        int w = v.cx, h = v.cy;
                        if (ar.cx > 0 && ar.cy > 0) w = (int)Math.Round(h * (double)ar.cx / ar.cy);
                        s = w + " × " + h + "  ·  " + Time(duration) + "  ·  " + s.Substring(s.IndexOf('·') + 1).Trim();
                        if (!audio)
                        {
                            var hnd = VideoSize; if (hnd != null) hnd(new Size(w, h));
                        }
                    }
                    else
                    {
                        video.Visible = false;
                        s = Time(duration) + "  ·  " + s;
                    }
                    var ih = Info; if (ih != null) ih(s);
                    Invalidate();
                    break;
                }
                case 0: playing = true; Invalidate(); break;      // PLAY
                case 1: case 2: playing = false; Invalidate(); break; // PAUSE, STOP
                case 11: playing = false; position = duration; Invalidate(); break; // PLAYBACK_ENDED
            }
        }

        void Fail()
        {
            if (failed) return;
            failed = true;
            timer.Stop();
            var h = Failed; if (h != null) h();
        }

        void Poll()
        {
            if (player == null || seeking) return;
            Mf.PROPVARIANT pv;
            Guid g = Guid.Empty;
            if (playing && player.GetPosition(ref g, out pv) == 0) { position = pv.hVal; Invalidate(BarRect); }
        }

        void TogglePlay()
        {
            if (player == null) return;
            if (playing) { player.Pause(); playing = false; }
            else
            {
                if (duration > 0 && position >= duration - 2000000) SeekTo(0);
                player.Play();
                playing = true;
            }
            Invalidate(BarRect);
        }

        void SeekTo(long t)
        {
            if (player == null) return;
            var pv = new Mf.PROPVARIANT { vt = 20 /*VT_I8*/, hVal = Math.Max(0, Math.Min(duration, t)) };
            Guid g = Guid.Empty;
            player.SetPosition(ref g, ref pv);
            position = pv.hVal;
            Invalidate(BarRect);
        }

        static string Time(long t100ns)
        {
            long s = t100ns / 10000000;
            return s >= 3600 ? string.Format("{0}:{1:00}:{2:00}", s / 3600, (s / 60) % 60, s % 60) : string.Format("{0}:{1:00}", s / 60, s % 60);
        }

        Rectangle BarRect { get { return new Rectangle(0, ClientSize.Height - BarHeight, ClientSize.Width, BarHeight); } }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            video.Bounds = new Rectangle(0, 0, ClientSize.Width, Math.Max(1, ClientSize.Height - BarHeight));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (playRect.Contains(e.Location)) TogglePlay();
            else if (muteRect.Contains(e.Location))
            {
                muted = !muted;
                if (player != null) player.SetMute(muted ? 1 : 0);
                Invalidate(BarRect);
            }
            else if (trackRect.Width > 0 && new Rectangle(trackRect.X - Theme.S(6), BarRect.Y, trackRect.Width + Theme.S(12), BarHeight).Contains(e.Location))
            {
                seeking = true;
                SeekAt(e.X);
            }
            else if (audio || !video.Visible) TogglePlay();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (seeking) SeekAt(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            seeking = false;
        }

        void SeekAt(int x)
        {
            if (duration <= 0 || trackRect.Width <= 0) return;
            double f = Math.Max(0, Math.Min(1, (x - trackRect.X) / (double)trackRect.Width));
            SeekTo((long)(duration * f));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var b = new SolidBrush(Theme.CanvasBg)) g.FillRectangle(b, 0, 0, ClientSize.Width, ClientSize.Height - BarHeight);
            if (!video.Visible)
                g.DrawImage(gNote, (ClientSize.Width - gNote.Width) / 2, (ClientSize.Height - BarHeight - gNote.Height) / 2);

            var bar = BarRect;
            using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, bar);
            int s = Theme.S(36);
            playRect = new Rectangle(bar.X + Theme.S(8), bar.Y + (bar.Height - s) / 2, s, s);
            muteRect = new Rectangle(bar.Right - Theme.S(8) - s, playRect.Y, s, s);
            var gp = playing ? gPause : gPlay;
            g.DrawImage(gp, playRect.X + (s - gp.Width) / 2, playRect.Y + (s - gp.Height) / 2);
            var gm = muted ? gMute : gVolume;
            g.DrawImage(gm, muteRect.X + (s - gm.Width) / 2, muteRect.Y + (s - gm.Height) / 2);

            string t = Time(position) + " / " + Time(duration);
            var ts = TextRenderer.MeasureText(g, "00:00:00 / 00:00:00", Theme.UI);
            if (duration < 36000000000L) ts = TextRenderer.MeasureText(g, "00:00 / 00:00", Theme.UI);
            var tr = new Rectangle(playRect.Right + Theme.S(8), bar.Y, ts.Width, bar.Height);
            TextRenderer.DrawText(g, t, Theme.UI, tr, Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            int tx = tr.Right + Theme.S(12), tw = muteRect.X - Theme.S(12) - tx;
            trackRect = new Rectangle(tx, bar.Y + bar.Height / 2 - Theme.S(2), Math.Max(0, tw), Theme.S(4));
            if (tw > 10)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(Theme.Border)) using (var p = Theme.RoundRect(trackRect, Theme.S(2))) g.FillPath(b, p);
                float f = duration > 0 ? Math.Min(1f, position / (float)duration) : 0f;
                var done = new RectangleF(trackRect.X, trackRect.Y, trackRect.Width * f, trackRect.Height);
                if (done.Width > 1) using (var b = new SolidBrush(Theme.Accent)) using (var p = Theme.RoundRect(done, Theme.S(2))) g.FillPath(b, p);
                float kx = trackRect.X + trackRect.Width * f;
                int k = Theme.S(12);
                using (var b = new SolidBrush(Theme.Text)) g.FillEllipse(b, kx - k / 2f, bar.Y + bar.Height / 2f - k / 2f, k, k);
                g.SmoothingMode = SmoothingMode.None;
            }
        }

        public void UpdateVideo()
        {
            if (player != null) { try { player.UpdateVideo(); } catch { } }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Stop();
                timer.Dispose();
                if (player != null)
                {
                    var p = player;
                    player = null;
                    try { p.Shutdown(); } catch { }
                    try { Marshal.ReleaseComObject(p); } catch { }
                }
                if (callback != null) callback.Event -= OnEvent;
                gPlay.Dispose(); gPause.Dispose(); gVolume.Dispose(); gMute.Dispose(); gNote.Dispose();
            }
            base.Dispose(disposing);
        }

        // ventana donde Media Foundation dibuja el vídeo
        class VideoSurface : Control
        {
            readonly MediaView owner;
            public VideoSurface(MediaView owner)
            {
                this.owner = owner;
                SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
                BackColor = Theme.CanvasBg;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (owner.player == null) using (var b = new SolidBrush(Theme.CanvasBg)) e.Graphics.FillRectangle(b, ClientRectangle);
                owner.UpdateVideo();
            }
            protected override void OnResize(EventArgs e) { base.OnResize(e); owner.UpdateVideo(); Invalidate(); }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Interfaces de Windows

    static class Mf
    {
        [DllImport("mfplay.dll")]
        public static extern int MFPCreateMediaPlayer([MarshalAs(UnmanagedType.LPWStr)] string url, int startPlayback, int options,
            IMFPMediaPlayerCallback callback, IntPtr hwnd, out IMFPMediaPlayer player);

        [DllImport("mfplat.dll")]
        public static extern int MFStartup(int version, int flags);

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        public struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public long hVal;
        }

        [ComImport, Guid("A714590A-58AF-430a-85BF-44F5EC838D85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFPMediaPlayer
        {
            [PreserveSig] int Play();
            [PreserveSig] int Pause();
            [PreserveSig] int Stop();
            [PreserveSig] int FrameStep();
            [PreserveSig] int SetPosition(ref Guid positionType, ref PROPVARIANT value);
            [PreserveSig] int GetPosition(ref Guid positionType, out PROPVARIANT value);
            [PreserveSig] int GetDuration(ref Guid positionType, out PROPVARIANT value);
            [PreserveSig] int SetRate(float rate);
            [PreserveSig] int GetRate(out float rate);
            [PreserveSig] int GetSupportedRates(int forward, out float slowest, out float fastest);
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int CreateMediaItemFromURL();
            [PreserveSig] int CreateMediaItemFromObject();
            [PreserveSig] int SetMediaItem();
            [PreserveSig] int ClearMediaItem();
            [PreserveSig] int GetMediaItem();
            [PreserveSig] int GetVolume(out float volume);
            [PreserveSig] int SetVolume(float volume);
            [PreserveSig] int GetBalance(out float balance);
            [PreserveSig] int SetBalance(float balance);
            [PreserveSig] int GetMute(out int mute);
            [PreserveSig] int SetMute(int mute);
            [PreserveSig] int GetNativeVideoSize(out W.SIZE video, out W.SIZE aspect);
            [PreserveSig] int GetIdealVideoSize(out W.SIZE min, out W.SIZE max);
            [PreserveSig] int SetVideoSourceRect(IntPtr rect);
            [PreserveSig] int GetVideoSourceRect(IntPtr rect);
            [PreserveSig] int SetAspectRatioMode(int mode);
            [PreserveSig] int GetAspectRatioMode(out int mode);
            [PreserveSig] int GetVideoWindow(out IntPtr hwnd);
            [PreserveSig] int UpdateVideo();
            [PreserveSig] int SetBorderColor(int color);
            [PreserveSig] int GetBorderColor(out int color);
            [PreserveSig] int InsertEffect();
            [PreserveSig] int RemoveEffect();
            [PreserveSig] int RemoveAllEffects();
            [PreserveSig] int Shutdown();
        }

        [ComImport, Guid("766C8FFB-5FDB-4fea-A28D-B912996F51BD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFPMediaPlayerCallback
        {
            [PreserveSig] void OnMediaPlayerEvent(IntPtr eventHeader);
        }

        // MFPlay llama aquí en el mismo hilo de la ventana
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public class Callback : IMFPMediaPlayerCallback
        {
            public event Action<int, int> Event;
            public void OnMediaPlayerEvent(IntPtr header)
            {
                if (header == IntPtr.Zero) return;
                int type = Marshal.ReadInt32(header);
                int hr = Marshal.ReadInt32(header, 4);
                var h = Event;
                if (h != null) { try { h(type, hr); } catch { } }
            }
        }
    }

    static class Shell
    {
        public static readonly Guid CLSID_ShellWindows = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
        static readonly Guid SID_STopLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");

        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        public interface IShellWindows
        {
            int Count { get; }
            [return: MarshalAs(UnmanagedType.IDispatch)] object Item([MarshalAs(UnmanagedType.Struct)] object index);
            [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
            void Register();
            void RegisterPending();
            void Revoke();
            void OnNavigate();
            void OnActivated();
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object loc, [MarshalAs(UnmanagedType.Struct)] ref object locRoot,
                int swClass, out int hwnd, int options);
        }

        [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IOleServiceProvider
        {
            [PreserveSig] int QueryService(ref Guid service, ref Guid riid, out IntPtr obj);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellBrowser
        {
            [PreserveSig] int GetWindow(out IntPtr hwnd);
            void ContextSensitiveHelp();
            void InsertMenusSB();
            void SetMenuSB();
            void RemoveMenusSB();
            void SetStatusTextSB();
            void EnableModelessSB();
            void TranslateAcceleratorSB();
            void BrowseObject();
            void GetViewStateStream();
            void GetControlWindow();
            void SendControlMsg();
            [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
        }

        [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IFolderView
        {
            void GetCurrentViewMode();
            void SetCurrentViewMode();
            void GetFolder();
            void Item();
            [PreserveSig] int ItemCount(uint flags, out int count);
            [PreserveSig] int Items(uint flags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object items);
            void GetSelectionMarkedItem();
            [PreserveSig] int GetFocusedItem(out int index);
            void GetItemPosition();
            void GetSpacing();
            void GetDefaultSpacing();
            void GetAutoArrange();
            [PreserveSig] int SelectItem(int index, uint flags);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItem { }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItemImageFactory { [PreserveSig] int GetImage(W.SIZE size, int flags, out IntPtr hbm); }

        [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IPreviewHandler
        {
            [PreserveSig] int SetWindow(IntPtr hwnd, ref W.RECT rect);
            [PreserveSig] int SetRect(ref W.RECT rect);
            [PreserveSig] int DoPreview();
            [PreserveSig] int Unload();
            [PreserveSig] int SetFocus();
            [PreserveSig] int QueryFocus(out IntPtr hwnd);
            [PreserveSig] int TranslateAccelerator(IntPtr msg);
        }

        [ComImport, Guid("196bf9a5-b346-4ef0-aa1e-5dcdb76768b1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IPreviewHandlerVisuals
        {
            [PreserveSig] int SetBackgroundColor(int color);
            [PreserveSig] int SetFont(IntPtr logfont);
            [PreserveSig] int SetTextColor(int color);
        }

        [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IInitializeWithFile { [PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode); }

        [ComImport, Guid("7f73be3f-fb79-493c-a6c7-7ee14e245841"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IInitializeWithItem { [PreserveSig] int Initialize(IntPtr item, uint mode); }

        [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IInitializeWithStream { [PreserveSig] int Initialize(ComTypes.IStream stream, uint mode); }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object item);

        [DllImport("shell32.dll")] static extern IntPtr ILCombine(IntPtr a, IntPtr b);
        [DllImport("shell32.dll")] static extern void ILFree(IntPtr pidl);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool SHGetPathFromIDListEx(IntPtr pidl, StringBuilder path, int len, int opts);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
        [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref ComTypes.STGMEDIUM m);

        public static IShellBrowser BrowserOf(object disp)
        {
            var sp = disp as IOleServiceProvider;
            if (sp == null) return null;
            Guid sid = SID_STopLevelBrowser, iid = typeof(IShellBrowser).GUID;
            IntPtr p;
            if (sp.QueryService(ref sid, ref iid, out p) != 0 || p == IntPtr.Zero) return null;
            try { return Marshal.GetObjectForIUnknown(p) as IShellBrowser; }
            finally { Marshal.Release(p); }
        }

        // «Shell IDList Array»: la carpeta y los elementos, que se convierten a rutas
        public static void ReadIdListArray(ComTypes.IDataObject data, List<string> list)
        {
            var fmt = new ComTypes.FORMATETC
            {
                cfFormat = unchecked((short)RegisterClipboardFormat("Shell IDList Array")),
                dwAspect = ComTypes.DVASPECT.DVASPECT_CONTENT,
                lindex = -1,
                tymed = ComTypes.TYMED.TYMED_HGLOBAL
            };
            ComTypes.STGMEDIUM med;
            data.GetData(ref fmt, out med);
            try
            {
                IntPtr p = GlobalLock(med.unionmember);
                if (p == IntPtr.Zero) return;
                try
                {
                    int n = Marshal.ReadInt32(p);
                    IntPtr parent = p + Marshal.ReadInt32(p, 4);
                    var sb = new StringBuilder(32768);
                    for (int i = 1; i <= n; i++)
                    {
                        IntPtr full = ILCombine(parent, p + Marshal.ReadInt32(p, 4 + 4 * i));
                        if (full == IntPtr.Zero) continue;
                        sb.Length = 0;
                        // null para lo que no es un archivo (Papelera, Este equipo…): así no se descuadran los índices
                        list.Add(SHGetPathFromIDListEx(full, sb, sb.Capacity, 0) ? sb.ToString() : null);
                        ILFree(full);
                    }
                }
                finally { GlobalUnlock(med.unionmember); }
            }
            finally { ReleaseStgMedium(ref med); }
        }
    }

    static class W
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential)]
        struct GUITHREADINFO
        {
            public int cbSize, flags;
            public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
            public RECT rcCaret;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int StrCmpLogicalW(string a, string b);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern int GetFileAttributes(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool DeleteFile(string path);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, int flags);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder outStr, ref int len);
        [DllImport("ole32.dll")] public static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint ctx, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int SHCreateStreamOnFileEx(string file, uint mode, uint attrs, bool create, IntPtr template, out ComTypes.IStream stream);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);

        public static string ClassOf(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            var sb = new StringBuilder(64);
            GetClassName(h, sb, 64);
            return sb.ToString();
        }

        // ventana con el foco del hilo de otra ventana; con strict, nada si hay un menú abierto o se mueve la ventana
        // (al renombrar, el foco pasa a un cuadro «Edit», que ya no es la lista)
        public static IntPtr FocusOf(IntPtr top, bool strict)
        {
            uint pid;
            uint tid = GetWindowThreadProcessId(top, out pid);
            if (tid == 0) return IntPtr.Zero;
            var gi = new GUITHREADINFO();
            gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
            if (!GetGUIThreadInfo(tid, ref gi)) return IntPtr.Zero;
            if (strict && (gi.flags & (0x2 | 0x4 | 0x10)) != 0) return IntPtr.Zero;
            return gi.hwndFocus;
        }
    }
}
