using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VisorFotos
{
    // Tecla (o combinación) que lanza el recorte
    struct SnipKey
    {
        public int Vk;
        public bool Ctrl, Alt, Shift, Win;

        public static readonly SnipKey PrintScreen = new SnipKey { Vk = 0x2C };

        public bool IsEmpty { get { return Vk == 0; } }

        public bool Same(SnipKey o)
        {
            return Vk == o.Vk && Ctrl == o.Ctrl && Alt == o.Alt && Shift == o.Shift && Win == o.Win;
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            if (Ctrl) sb.Append('C');
            if (Alt) sb.Append('A');
            if (Shift) sb.Append('S');
            if (Win) sb.Append('W');
            sb.Append(':').Append(Vk);
            return sb.ToString();
        }

        public static SnipKey Parse(string s)
        {
            var k = new SnipKey();
            if (string.IsNullOrEmpty(s)) return PrintScreen;
            int i = s.IndexOf(':');
            if (i < 0 || !int.TryParse(s.Substring(i + 1), out k.Vk) || k.Vk <= 0) return PrintScreen;
            string m = s.Substring(0, i);
            k.Ctrl = m.IndexOf('C') >= 0; k.Alt = m.IndexOf('A') >= 0;
            k.Shift = m.IndexOf('S') >= 0; k.Win = m.IndexOf('W') >= 0;
            return k;
        }

        public string Display()
        {
            var sb = new StringBuilder();
            if (Ctrl) sb.Append("Ctrl+");
            if (Alt) sb.Append("Alt+");
            if (Shift) sb.Append("Mayús+");
            if (Win) sb.Append("Win+");
            sb.Append(KeyName(Vk));
            return sb.ToString();
        }

        static string KeyName(int vk)
        {
            if (vk == 0x2C) return "Impr Pant";
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A)) return ((char)vk).ToString();
            switch (vk)
            {
                case 0x13: return "Pausa";
                case 0x91: return "Bloq Despl";
                case 0x2D: return "Insert";
                case 0x24: return "Inicio";
                case 0x23: return "Fin";
                case 0x5D: return "Menú";
            }
            uint scan = Native.MapVirtualKey((uint)vk, 0);
            var name = new StringBuilder(64);
            if (scan != 0 && Native.GetKeyNameText((int)(scan << 16), name, 64) > 0) return name.ToString();
            return "tecla " + vk;
        }
    }

    // Gancho de teclado de bajo nivel en un hilo propio (así no lo retrasan las ventanas de la app)
    class KeyHook
    {
        const int WH_KEYBOARD_LL = 13;
        static readonly IntPtr Mine = new IntPtr(0x56564B48); // marca las pulsaciones que inyecta este gancho

        public SnipKey Key, Key2;
        public volatile bool Recording;
        public volatile bool Paused;
        public volatile bool SpacePreview;   // Espacio en el Explorador abre la vista previa
        public IntPtr PreviewWindow;          // ventana de vista previa abierta (sus teclas también pasan por aquí)
        public event Action Fired;
        public event Action<SnipKey> Recorded;
        public event Action<IntPtr> ExplorerSpace;
        public event Action<int> PreviewKey;
        int lastTyped;

        // vuelve a enviar una tecla que se había retenido; este gancho la deja pasar
        public static void Replay(int vk) { Native.SendKey((ushort)vk, Mine); }

        readonly Control ui;
        Thread thread;
        uint threadId;
        Native.LowLevelKeyboardProc proc;
        int swallowVk;
        bool lctrl, rctrl, lalt, ralt, lshift, rshift, lwin, rwin;

        public KeyHook(Control ui) { this.ui = ui; }

        public void Start()
        {
            var ready = new ManualResetEvent(false);
            thread = new Thread(() =>
            {
                threadId = Native.GetCurrentThreadId();
                proc = HookProc;
                IntPtr hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
                ready.Set();
                Native.MSG m;
                while (Native.GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { }
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            });
            thread.IsBackground = true;
            thread.Name = "Teclado";
            thread.Start();
            ready.WaitOne(2000);
        }

        public void Stop()
        {
            if (thread == null) return;
            Native.PostThreadMessage(threadId, 0x0012 /*WM_QUIT*/, IntPtr.Zero, IntPtr.Zero);
            thread.Join(1000);
            thread = null;
        }

        static bool IsModifier(int vk)
        {
            return (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C;
        }

        IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                if (k.dwExtraInfo != Mine)
                {
                    int msg = wParam.ToInt32();
                    bool down = msg == 0x100 || msg == 0x104;
                    bool up = msg == 0x101 || msg == 0x105;
                    int vk = (int)k.vkCode;
                    switch (vk)
                    {
                        case 0xA2: lctrl = down; break;
                        case 0xA3: rctrl = down; break;
                        case 0xA4: lalt = down; break;
                        case 0xA5: ralt = down; break;
                        case 0xA0: lshift = down; break;
                        case 0xA1: rshift = down; break;
                        case 0x5B: lwin = down; break;
                        case 0x5C: rwin = down; break;
                    }
                    if (swallowVk == vk)
                    {
                        if (up) swallowVk = 0;
                        return new IntPtr(1);
                    }
                    if (down && !IsModifier(vk) && !Paused)
                    {
                        var cur = new SnipKey { Vk = vk, Ctrl = lctrl || rctrl, Alt = lalt || ralt, Shift = lshift || rshift, Win = lwin || rwin };
                        // Esc, Intro y Tab no se pueden elegir: sirven para manejar la ventana
                        if (Recording && vk != 0x1B && vk != 0x0D && vk != 0x09)
                        {
                            Recording = false;
                            swallowVk = vk;
                            MaskWin(cur);
                            var h = Recorded;
                            if (h != null) Post(() => h(cur));
                            return new IntPtr(1);
                        }
                        bool plain = !cur.Ctrl && !cur.Alt && !cur.Shift && !cur.Win;
                        // con la vista previa delante: Espacio y Esc la cierran, ← → cambian de archivo, Intro lo abre
                        IntPtr pw = PreviewWindow;
                        if (plain && pw != IntPtr.Zero && (vk == 0x20 || vk == 0x1B || vk == 0x0D || vk == 0x25 || vk == 0x27)
                            && W.GetForegroundWindow() == pw)
                        {
                            if (vk != 0x25 && vk != 0x27) swallowVk = vk; // las flechas se pueden mantener pulsadas
                            var h = PreviewKey;
                            if (h != null) Post(() => h(vk));
                            return new IntPtr(1);
                        }
                        // Espacio en la lista de archivos del Explorador, salvo si se está escribiendo un nombre para buscarlo
                        if (plain && vk == 0x20 && SpacePreview && unchecked(Environment.TickCount - lastTyped) > 800)
                        {
                            IntPtr fg;
                            if (ExplorerView.FileViewHasFocus(out fg))
                            {
                                swallowVk = vk;
                                var h = ExplorerSpace;
                                if (h != null) Post(() => h(fg));
                                return new IntPtr(1);
                            }
                        }
                        if (vk != 0x20 && ((vk >= 0x30 && vk <= 0x5A) || (vk >= 0x60 && vk <= 0x6F) || (vk >= 0xBA && vk <= 0xE2)))
                            lastTyped = Environment.TickCount;
                        if ((!Key.IsEmpty && cur.Same(Key)) || (!Key2.IsEmpty && cur.Same(Key2)))
                        {
                            swallowVk = vk;
                            MaskWin(cur);
                            var h = Fired;
                            if (h != null) Post(() => h());
                            return new IntPtr(1);
                        }
                    }
                }
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        void Post(Action a)
        {
            try { ui.BeginInvoke(a); } catch { }
        }

        // Si la combinación lleva Win, una pulsación neutra evita que al soltar Win se abra el menú Inicio
        static void MaskWin(SnipKey k)
        {
            if (!k.Win && !k.Alt) return;
            Native.SendKey(0xE8, Mine);
        }
    }

    // Se ejecuta en segundo plano (ValleView.exe /recortes) con un icono junto al reloj
    class SnipHost : ApplicationContext
    {
        const string MutexName = "ValleView.Recortes";
        const string ExitEventName = "ValleView.Recortes.Salir";
        public const string RunValue = "ValleView Recortes";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static SnipHost Current;
        static readonly SnipKey WinShiftS = new SnipKey { Vk = 0x53, Shift = true, Win = true };

        readonly Control invoker;
        readonly NotifyIcon icon;
        readonly KeyHook hook;
        readonly EventWaitHandle exitEvent;
        readonly QuickPreview preview;
        SnipToast toast;
        bool busy;
        SnipKey key;
        ToolStripMenuItem snipItem, snipToggle, previewToggle;

        // ---------- control desde fuera ----------

        public static SnipKey ConfiguredKey { get { return SnipKey.Parse(Settings.Get("snip.key", "")); } }
        public static bool Enabled { get { return Settings.GetBool("snip.enabled", true); } }
        // el proceso en segundo plano hace falta si están activos los recortes o la vista previa
        public static bool ShouldRun { get { return Enabled || QuickPreview.Enabled; } }

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Recortes"); }
        }

        public static bool IsRunning
        {
            get
            {
                Mutex m;
                if (!Mutex.TryOpenExisting(MutexName, out m)) return false;
                m.Dispose();
                return true;
            }
        }

        static string Exe { get { return Installer.IsInstalled ? Installer.InstalledExe : Application.ExecutablePath; } }

        public static void StartProcess(bool welcome)
        {
            if (IsRunning) return;
            try { Process.Start(Exe, welcome ? "/recortes /aviso" : "/recortes"); } catch { }
        }

        // pide al proceso de recortes que se cierre y espera a que lo haga
        public static void StopRunning()
        {
            try
            {
                EventWaitHandle ev;
                if (EventWaitHandle.TryOpenExisting(ExitEventName, out ev)) { ev.Set(); ev.Dispose(); }
            }
            catch { }
            for (int i = 0; i < 40 && IsRunning; i++) Thread.Sleep(100);
        }

        public static void SetAutostart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunValue, "\"" + Exe + "\" /recortes");
                    else k.DeleteValue(RunValue, false);
                }
            }
            catch { }
        }

        // activa o desactiva «snip.enabled» o «preview.enabled» y deja el proceso en segundo plano como corresponde
        public static void SetOption(string name, bool on)
        {
            Settings.SetBool(name, on);
            Settings.Save();
            if (Current != null) { Current.Reload(); return; } // esta ventana es del propio proceso en segundo plano
            SetAutostart(ShouldRun);
            StopRunning();
            if (ShouldRun) StartProcess(false);
        }

        // ---------- proceso en segundo plano ----------

        public static void Run(bool welcome)
        {
            bool created;
            using (var m = new Mutex(true, MutexName, out created))
            {
                if (!created) return;
                var host = new SnipHost(welcome);
                Application.Run(host);
                GC.KeepAlive(m);
            }
        }

        SnipHost(bool welcome)
        {
            Current = this;
            invoker = new Control();
            invoker.CreateControl();
            var h = invoker.Handle;

            key = ConfiguredKey;
            hook = new KeyHook(invoker);
            hook.Fired += TakeSnip;
            preview = new QuickPreview(p => OpenEditor(p));
            preview.WindowChanged += h2 => hook.PreviewWindow = h2;
            hook.ExplorerSpace += preview.FromExplorer;
            hook.PreviewKey += preview.Key;

            var menu = new ContextMenuStrip();
            menu.Renderer = new DarkRenderer();
            menu.BackColor = Theme.Panel2;
            menu.ForeColor = Theme.Text;
            menu.Font = Theme.UI;
            snipItem = MenuItem(menu, "", TakeSnip);
            snipItem.Font = Theme.UIBold;
            MenuItem(menu, "Abrir carpeta de recortes", OpenFolder);
            MenuItem(menu, "Abrir " + Installer.AppName, () => OpenEditor(null));
            menu.Items.Add(new ToolStripSeparator());
            snipToggle = MenuItem(menu, "", () => Toggle("snip.enabled"));
            previewToggle = MenuItem(menu, "Vista previa con Espacio en el Explorador", () => Toggle("preview.enabled"));
            MenuItem(menu, "Cambiar tecla de recorte…", () => ChangeKey(false));

            icon = new NotifyIcon();
            icon.Icon = Program.AppIcon ?? SystemIcons.Application;
            icon.ContextMenuStrip = menu;
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TakeSnip(); };
            ApplyOptions();
            hook.Start();
            icon.Visible = true;

            exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
            ThreadPool.RegisterWaitForSingleObject(exitEvent, (s, t) =>
            {
                try { invoker.BeginInvoke(new Action(Quit)); } catch { }
            }, null, -1, true);

            if (welcome) invoker.BeginInvoke(new Action(() => ChangeKey(true)));
        }

        static ToolStripMenuItem MenuItem(ContextMenuStrip menu, string text, Action a)
        {
            var it = new ToolStripMenuItem(text);
            it.Padding = new Padding(0, Theme.S(3), 0, Theme.S(3));
            it.Click += (s, e) => a();
            menu.Items.Add(it);
            return it;
        }

        // lleva las opciones guardadas al gancho, al menú y al texto del icono
        void ApplyOptions()
        {
            bool snip = Enabled, prev = QuickPreview.Enabled;
            // muchos teclados con tecla de recorte envían Win+Mayús+S: también se recoge
            hook.Key = snip ? key : new SnipKey();
            hook.Key2 = snip ? WinShiftS : new SnipKey();
            hook.SpacePreview = prev;
            snipToggle.Checked = snip;
            previewToggle.Checked = prev;
            UpdateKeyTexts();
        }

        void UpdateKeyTexts()
        {
            string k = key.Display();
            snipItem.Text = "Recortar ahora";
            snipItem.ShortcutKeyDisplayString = k;
            snipToggle.Text = "Recortes con " + k;
            var parts = new List<string>();
            if (Enabled) parts.Add("recortes con " + k);
            if (QuickPreview.Enabled) parts.Add("vista previa con Espacio");
            string tip = Installer.AppName + (parts.Count > 0 ? " · " + string.Join(" · ", parts.ToArray()) : "");
            icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        // otra ventana de la app ha cambiado las opciones dentro de este mismo proceso
        void Reload()
        {
            Settings.Load();
            key = ConfiguredKey;
            ApplyOptions();
            SetAutostart(ShouldRun);
            icon.Visible = ShouldRun;
        }

        void Quit()
        {
            hook.Stop();
            icon.Visible = false;
            foreach (Form f in new List<Form>(EnumerateForms())) { try { f.Close(); } catch { } }
            ExitThread();
        }

        static IEnumerable<Form> EnumerateForms()
        {
            foreach (Form f in Application.OpenForms) yield return f;
        }

        void Toggle(string name)
        {
            Settings.Load();
            bool on = !Settings.GetBool(name, true);
            bool other = name == "snip.enabled" ? QuickPreview.Enabled : Enabled;
            if (!on && !other)
            {
                var r = MessageBox.Show("Con los recortes y la vista previa desactivados, " + Installer.AppName +
                    " dejará de funcionar en segundo plano y la tecla de recorte volverá a abrir la herramienta de Windows.\n\n" +
                    "Puedes activarlos otra vez en ⋯ › Configuración. ¿Desactivar?",
                    Installer.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
                Settings.SetBool(name, false);
                Settings.Save();
                SetAutostart(false);
                Quit();
                return;
            }
            Settings.SetBool(name, on);
            Settings.Save();
            ApplyOptions();
        }

        static void OpenFolder()
        {
            try { Directory.CreateDirectory(Folder); Process.Start("explorer.exe", "\"" + Folder + "\""); } catch { }
        }

        // ---------- cambiar la tecla ----------

        void ChangeKey(bool welcome)
        {
            hook.Paused = true;
            try
            {
                SnipKey k;
                if (KeyRecordForm.Ask(null, key, welcome, out k))
                {
                    key = k;
                    Settings.Set("snip.key", k.ToString());
                    Settings.Save();
                    ApplyOptions();
                }
                if (welcome)
                    icon.ShowBalloonTip(6000, "Recortes de " + Installer.AppName,
                        "Pulsa " + key.Display() + " para recortar. El icono junto al reloj tiene más opciones.", ToolTipIcon.Info);
            }
            finally { hook.Paused = false; }
        }

        // desde la ventana normal de la app: para el proceso de recortes, pregunta la tecla y lo vuelve a arrancar
        public static void ChangeKeyFrom(IWin32Window owner)
        {
            if (Current != null) { Current.ChangeKey(false); return; } // esta ventana es del propio proceso en segundo plano
            StopRunning();
            SnipKey k;
            if (KeyRecordForm.Ask(owner, ConfiguredKey, false, out k))
            {
                Settings.Set("snip.key", k.ToString());
                Settings.Save();
            }
            if (ShouldRun) StartProcess(false);
        }

        // ---------- recorte ----------

        void TakeSnip()
        {
            if (busy) return;
            busy = true;
            Bitmap result = null;
            try
            {
                if (toast != null && !toast.IsDisposed) toast.Close();
                IntPtr old = Native.SetPerMonitorDpi();
                try
                {
                    var mons = Native.Monitors();
                    Rectangle vs = Rectangle.Empty;
                    foreach (var r in mons) vs = vs.IsEmpty ? r : Rectangle.Union(vs, r);
                    if (vs.IsEmpty) return;
                    var wins = Native.TopWindows(vs);
                    using (var shot = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppPArgb))
                    {
                        using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(vs.Location, Point.Empty, vs.Size, CopyPixelOperation.SourceCopy);
                        using (var ov = new SnipOverlay(shot, vs, wins, mons))
                        {
                            ov.ShowDialog();
                            result = ov.Result;
                        }
                    }
                }
                finally { Native.RestoreDpi(old); }
                if (result != null) Deliver(result);
            }
            catch (Exception ex)
            {
                try { icon.ShowBalloonTip(4000, Installer.AppName, "No se pudo hacer el recorte: " + ex.Message, ToolTipIcon.Warning); } catch { }
            }
            finally
            {
                if (result != null) result.Dispose();
                busy = false;
            }
        }

        public static string SaveSnip(Bitmap bmp)
        {
            Directory.CreateDirectory(Folder);
            string baseName = "Recorte " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
            string path = Path.Combine(Folder, baseName + ".png");
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(Folder, baseName + " (" + i + ").png");
            bmp.Save(path, ImageFormat.Png);
            return path;
        }

        public static void CopyToClipboard(Bitmap bmp)
        {
            var data = new DataObject();
            data.SetData(DataFormats.Bitmap, true, bmp);
            var png = new MemoryStream();
            bmp.Save(png, ImageFormat.Png);
            data.SetData("PNG", false, png);
            Clipboard.SetDataObject(data, true, 10, 100);
        }

        void Deliver(Bitmap bmp)
        {
            string path = null;
            try { path = SaveSnip(bmp); } catch { }
            try { CopyToClipboard(bmp); } catch { }
            toast = new SnipToast(bmp, path);
            toast.Open += p => OpenEditor(p);
            toast.ShowNear(Cursor.Position);
        }

        void OpenEditor(string path)
        {
            var f = new MainForm();
            if (path != null && File.Exists(path)) f.OpenFile(path);
            f.Show();
            Native.ForceForeground(f.Handle);
        }
    }

    // Pantalla oscurecida donde se elige la zona: arrastrar para un rectángulo, clic para una ventana o la pantalla
    class SnipOverlay : Form
    {
        readonly Bitmap shot, dim;
        readonly List<Rectangle> wins = new List<Rectangle>();
        readonly List<Rectangle> mons = new List<Rectangle>();
        Point start, mouse;
        bool pressed, dragging;
        Rectangle hover, sel;
        readonly Font font, fontBold;
        public Bitmap Result;

        public SnipOverlay(Bitmap shot, Rectangle vs, List<Rectangle> windows, List<Rectangle> monitors)
        {
            this.shot = shot;
            foreach (var r in windows) { var c = r; c.Offset(-vs.X, -vs.Y); wins.Add(c); }
            foreach (var r in monitors) { var c = r; c.Offset(-vs.X, -vs.Y); mons.Add(c); }

            dim = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(dim))
            {
                g.DrawImageUnscaled(shot, 0, 0);
                using (var b = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(b, 0, 0, dim.Width, dim.Height);
            }

            float dpi = Native.DpiAt(Cursor.Position);
            font = new Font("Segoe UI", 13f * dpi / 96f, FontStyle.Regular, GraphicsUnit.Pixel);
            fontBold = new Font("Segoe UI Semibold", 13f * dpi / 96f, FontStyle.Regular, GraphicsUnit.Pixel);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Color.Black;
            Cursor = Cursors.Cross;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = vs;
            Text = "Recorte";
            mouse = PointToClientSafe(Cursor.Position, vs);
            UpdateHover();
        }

        static Point PointToClientSafe(Point screen, Rectangle vs) { return new Point(screen.X - vs.X, screen.Y - vs.Y); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Native.ForceForeground(Handle);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { dim.Dispose(); font.Dispose(); fontBold.Dispose(); }
            base.Dispose(disposing);
        }

        Rectangle Active { get { return dragging ? sel : hover; } }

        void UpdateHover()
        {
            Rectangle r = Rectangle.Empty, mon = Rectangle.Empty;
            foreach (var m in mons) if (m.Contains(mouse)) { mon = m; break; }
            foreach (var w in wins) if (w.Contains(mouse)) { r = w; break; }
            if (r.IsEmpty) r = mon;
            else if (!mon.IsEmpty)
            {
                // las ventanas maximizadas sobresalen unos píxeles de la pantalla: se ajustan a ella
                int L = r.Left, T = r.Top, R = r.Right, B = r.Bottom, d = 12;
                if (L < mon.Left && mon.Left - L <= d) L = mon.Left;
                if (T < mon.Top && mon.Top - T <= d) T = mon.Top;
                if (R > mon.Right && R - mon.Right <= d) R = mon.Right;
                if (B > mon.Bottom && B - mon.Bottom <= d) B = mon.Bottom;
                r = Rectangle.FromLTRB(L, T, R, B);
            }
            r.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            hover = r;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Cancel(); return; }
            if (e.Button != MouseButtons.Left) return;
            pressed = true;
            start = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            if (pressed && !dragging && (Math.Abs(e.X - start.X) > 4 || Math.Abs(e.Y - start.Y) > 4)) dragging = true;
            if (dragging)
            {
                sel = Rectangle.FromLTRB(Math.Min(start.X, e.X), Math.Min(start.Y, e.Y), Math.Max(start.X, e.X) + 1, Math.Max(start.Y, e.Y) + 1);
                sel.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            }
            else UpdateHover();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !pressed) return;
            pressed = false;
            var r = dragging ? sel : hover;
            dragging = false;
            if (r.Width < 3 || r.Height < 3) { Invalidate(); return; }
            Result = shot.Clone(r, PixelFormat.Format24bppRgb);
            DialogResult = DialogResult.OK;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Cancel();
            else if (e.KeyCode == Keys.Enter && !hover.IsEmpty)
            {
                Result = shot.Clone(hover, PixelFormat.Format24bppRgb);
                DialogResult = DialogResult.OK;
            }
        }

        void Cancel() { Result = null; DialogResult = DialogResult.Cancel; }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(dim, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
            var r = Active;
            if (!r.IsEmpty) g.DrawImage(shot, r, r, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            float k = font.Size / 13f;
            if (!r.IsEmpty)
            {
                using (var pen = new Pen(Theme.Accent, Math.Max(2f, 2f * k)))
                {
                    pen.Alignment = PenAlignment.Inset;
                    g.SmoothingMode = SmoothingMode.None;
                    g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                }
                string size = r.Width + " × " + r.Height;
                var sz = g.MeasureString(size, font);
                float lx = r.X, ly = r.Bottom + 6 * k;
                if (ly + sz.Height + 8 * k > ClientSize.Height) ly = r.Bottom - sz.Height - 14 * k;
                if (lx + sz.Width + 16 * k > ClientSize.Width) lx = ClientSize.Width - sz.Width - 16 * k;
                Pill(g, size, font, Theme.Text, new PointF(lx, ly), k);
            }

            // ayuda arriba, en la pantalla donde está el ratón
            Rectangle mon = mons.Count > 0 ? mons[0] : ClientRectangle;
            foreach (var m in mons) if (m.Contains(mouse)) { mon = m; break; }
            string hint = "Arrastra para recortar  ·  Clic: ventana o pantalla entera  ·  Esc: cancelar";
            var hs = g.MeasureString(hint, fontBold);
            Pill(g, hint, fontBold, Theme.Text, new PointF(mon.X + (mon.Width - hs.Width) / 2f - 12 * k, mon.Y + 24 * k), k);
        }

        static void Pill(Graphics g, string text, Font f, Color c, PointF at, float k)
        {
            var sz = g.MeasureString(text, f);
            var rect = new RectangleF(at.X, at.Y, sz.Width + 24 * k, sz.Height + 12 * k);
            using (var path = Theme.RoundRect(rect, rect.Height / 2f))
            using (var b = new SolidBrush(Color.FromArgb(235, Theme.Panel2)))
            using (var p = new Pen(Theme.Border, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            using (var tb = new SolidBrush(c)) g.DrawString(text, f, tb, rect.X + 12 * k, rect.Y + 6 * k);
        }
    }

    // Aviso abajo a la derecha con la miniatura del recorte
    class SnipToast : Form
    {
        readonly Bitmap thumb;
        readonly string path;
        readonly System.Windows.Forms.Timer timer;
        int ticks;
        bool overClose;
        public event Action<string> Open;

        public SnipToast(Bitmap bmp, string path)
        {
            this.path = path;
            int tw = Theme.S(300), th = Theme.S(150);
            float sc = Math.Min(1f, Math.Min(tw / (float)bmp.Width, th / (float)bmp.Height));
            int w = Math.Max(1, (int)(bmp.Width * sc)), h = Math.Max(1, (int)(bmp.Height * sc));
            thumb = new Bitmap(w, h);
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(bmp, 0, 0, w, h);
            }

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Theme.Panel;
            Font = Theme.UI;
            Cursor = Cursors.Hand;
            Size = new Size(Theme.S(332), Theme.S(16) + Math.Max(h, Theme.S(60)) + Theme.S(64));
            Text = "Recorte copiado";

            timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Tick += (s, e) =>
            {
                if (Bounds.Contains(Cursor.Position)) { ticks = 0; return; }
                if (++ticks >= 16) Close();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/;
                return cp;
            }
        }

        public void ShowNear(Point cursor)
        {
            var wa = Screen.FromPoint(cursor).WorkingArea;
            Location = new Point(wa.Right - Width - Theme.S(16), wa.Bottom - Height - Theme.S(16));
            Show();
            timer.Start();
        }

        Rectangle CloseRect { get { return new Rectangle(Width - Theme.S(36), Theme.S(8), Theme.S(28), Theme.S(28)); } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool o = CloseRect.Contains(e.Location);
            if (o != overClose) { overClose = o; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (overClose) { overClose = false; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && !CloseRect.Contains(e.Location))
            {
                var h = Open;
                Close();
                if (h != null) h(path);
                return;
            }
            Close();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, 0, 0, Width, Theme.S(3));

            int pad = Theme.S(16);
            using (var b = new SolidBrush(Theme.Text)) g.DrawString("Recorte copiado", Theme.UIBold, b, pad, Theme.S(12));
            using (var b = new SolidBrush(Theme.TextDim))
                g.DrawString("Pulsa aquí para anotarlo", Theme.UISmall ?? Theme.UI, b, pad, Theme.S(34));

            // botón cerrar
            var cr = CloseRect;
            if (overClose) using (var b = new SolidBrush(Theme.Hover)) using (var path = Theme.RoundRect(cr, Theme.S(4))) g.FillPath(b, path);
            using (var p = new Pen(Theme.TextDim, Theme.SF(1.4f)))
            {
                int c = Theme.S(5);
                var m = new Point(cr.X + cr.Width / 2, cr.Y + cr.Height / 2);
                g.DrawLine(p, m.X - c, m.Y - c, m.X + c, m.Y + c);
                g.DrawLine(p, m.X - c, m.Y + c, m.X + c, m.Y - c);
            }

            int top = Theme.S(64);
            var area = new Rectangle(pad, top, Width - pad * 2, Height - top - pad);
            using (var b = new SolidBrush(Theme.CanvasBg)) g.FillRectangle(b, area);
            int x = area.X + (area.Width - thumb.Width) / 2, y = area.Y + (area.Height - thumb.Height) / 2;
            g.DrawImage(thumb, x, y, thumb.Width, thumb.Height);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); thumb.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // Pregunta qué tecla usar: se pulsa y se queda con lo que envíe el teclado
    class KeyRecordForm : Form
    {
        readonly KeyHook hook;
        readonly Label detected;
        readonly Button ok;
        SnipKey key;
        bool got;

        public static bool Ask(IWin32Window owner, SnipKey current, bool welcome, out SnipKey result)
        {
            using (var f = new KeyRecordForm(current, welcome))
            {
                bool r = (owner != null ? f.ShowDialog(owner) : f.ShowDialog()) == DialogResult.OK;
                result = f.key;
                return r && !f.key.IsEmpty;
            }
        }

        KeyRecordForm(SnipKey current, bool welcome)
        {
            key = current;
            Text = welcome ? "Recortes de " + Installer.AppName : "Tecla de recorte";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = welcome;
            TopMost = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.UI;
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            ClientSize = new Size(Theme.S(460), Theme.S(230));

            var title = new Label
            {
                Text = welcome ? "¿Con qué tecla haces los recortes?" : "Pulsa la tecla que quieres usar para recortar",
                Font = Theme.UITitle ?? Theme.UIBold, AutoSize = false,
                Location = new Point(Theme.S(20), Theme.S(18)), Size = new Size(Theme.S(420), Theme.S(30))
            };
            var info = new Label
            {
                Text = "Púlsala ahora (por ejemplo, Impr Pant o F7). " + Installer.AppName +
                       " se quedará con lo que envíe tu teclado y ya no se abrirá la herramienta de recortes de Windows con ella.",
                ForeColor = Theme.TextDim, AutoSize = false,
                Location = new Point(Theme.S(20), Theme.S(52)), Size = new Size(Theme.S(420), Theme.S(58))
            };
            detected = new Label
            {
                Text = "Tecla actual: " + current.Display(),
                Font = Theme.UIBold, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Theme.Panel2, ForeColor = Theme.Text,
                Location = new Point(Theme.S(20), Theme.S(116)), Size = new Size(Theme.S(420), Theme.S(44))
            };
            ok = Theme.MakeButton(welcome ? "Usar esta tecla" : "Guardar", true);
            ok.Size = new Size(Theme.S(140), Theme.S(34));
            ok.Location = new Point(Theme.S(300), Theme.S(178));
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; };
            var cancel = Theme.MakeButton(welcome ? "Usar Impr Pant" : "Cancelar", false);
            cancel.Size = new Size(Theme.S(140), Theme.S(34));
            cancel.Location = new Point(Theme.S(150), Theme.S(178));
            cancel.Click += (s, e) =>
            {
                if (welcome) { key = SnipKey.PrintScreen; DialogResult = DialogResult.OK; }
                else DialogResult = DialogResult.Cancel;
            };
            Controls.AddRange(new Control[] { title, info, detected, ok, cancel });
            AcceptButton = null;

            hook = new KeyHook(this);
            hook.Recorded += k =>
            {
                key = k; got = true;
                detected.Text = "Detectada: " + k.Display() + "   (pulsa otra para cambiarla)";
                detected.ForeColor = Theme.Accent;
                hook.Recording = true;
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Theme.DarkTitleBar(Handle);
            hook.Recording = true;
            hook.Start();
            Native.ForceForeground(Handle);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            hook.Stop();
            base.OnFormClosed(e);
        }

        // las teclas las recoge el gancho; aquí no deben activar los botones
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            return true;
        }

        public bool Got { get { return got; } }
    }

    static class Native
    {
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Explicit)]
        struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public INPUTUNION u; }

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetKeyNameText(int lParam, StringBuilder sb, int size);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc fn, IntPtr data);
        delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc fn, IntPtr data);
        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT r, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int v, int size);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmon, int type, out uint dpiX, out uint dpiY);

        public static void SendKey(ushort vk, IntPtr extra)
        {
            var inputs = new INPUT[2];
            inputs[0].type = 1; inputs[0].u.ki = new KEYBDINPUT { wVk = vk, dwExtraInfo = extra };
            inputs[1].type = 1; inputs[1].u.ki = new KEYBDINPUT { wVk = vk, dwFlags = 2 /*KEYUP*/, dwExtraInfo = extra };
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        // Windows no deja traer ventanas al frente sin más; una pulsación de Alt neutra lo permite
        public static void ForceForeground(IntPtr hwnd)
        {
            if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return;
            var extra = new IntPtr(0x56564B48);
            var inputs = new INPUT[2];
            inputs[0].type = 1; inputs[0].u.ki = new KEYBDINPUT { wVk = 0x12, dwExtraInfo = extra };
            inputs[1].type = 1; inputs[1].u.ki = new KEYBDINPUT { wVk = 0x12, dwFlags = 2, dwExtraInfo = extra };
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
            SetForegroundWindow(hwnd);
            BringWindowToTop(hwnd);
        }

        static readonly IntPtr PerMonitorV2 = new IntPtr(-4);

        public static IntPtr SetPerMonitorDpi()
        {
            try { return SetThreadDpiAwarenessContext(PerMonitorV2); } catch { return IntPtr.Zero; }
        }

        public static void RestoreDpi(IntPtr old)
        {
            if (old == IntPtr.Zero) return;
            try { SetThreadDpiAwarenessContext(old); } catch { }
        }

        public static float DpiAt(Point p)
        {
            try
            {
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out x, out y) == 0) return x;
            }
            catch { }
            return 96f;
        }

        public static List<Rectangle> Monitors()
        {
            var list = new List<Rectangle>();
            MonitorEnumProc fn = (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) =>
            {
                list.Add(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, fn, IntPtr.Zero);
            GC.KeepAlive(fn);
            return list;
        }

        // Ventanas visibles de arriba abajo, para elegir una con un clic
        public static List<Rectangle> TopWindows(Rectangle vs)
        {
            var list = new List<Rectangle>();
            uint me = (uint)Process.GetCurrentProcess().Id;
            var cls = new StringBuilder(64);
            EnumWindowsProc fn = (h, d) =>
            {
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (pid == me) return true;
                int ex = GetWindowLong(h, -20);
                if ((ex & 0x20) != 0) return true; // WS_EX_TRANSPARENT
                int cloaked;
                if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                cls.Length = 0; GetClassName(h, cls, 64);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW") return true;
                RECT r;
                if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))) != 0 && !GetWindowRect(h, out r)) return true;
                var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                rect.Intersect(vs);
                if (rect.Width < 8 || rect.Height < 8) return true;
                list.Add(rect);
                return true;
            };
            EnumWindows(fn, IntPtr.Zero);
            GC.KeepAlive(fn);
            return list;
        }
    }
}
