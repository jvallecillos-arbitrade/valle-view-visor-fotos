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
        public SnipKey[] Delayed = new SnipKey[0];   // combinaciones que recortan con cuenta atrás
        public volatile bool Recording;
        public volatile bool Paused;
        public volatile bool SpacePreview;   // Espacio en el Explorador abre la vista previa
        public IntPtr PreviewWindow;          // ventana de vista previa abierta (sus teclas también pasan por aquí)
        public event Action<int> Fired;   // 0: recorte ahora; 1: recorte con cuenta atrás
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
        int swallowVk, fakeShifts;
        bool lctrl, rctrl, lalt, ralt, lshift, rshift, lwin, rwin;

        public KeyHook(Control ui) { this.ui = ui; }

        const uint WM_REHOOK = 0x8001; // WM_APP + 1

        // si se pudo poner el gancho y, si no, el error de Windows
        public volatile bool Installed;
        public int LastError;
        // la pulsación más lenta desde la última consulta (en microsegundos)
        long slowest;
        static readonly double TicksToMicros = 1000000.0 / Stopwatch.Frequency;

        public void Start()
        {
            var ready = new ManualResetEvent(false);
            thread = new Thread(() =>
            {
                threadId = Native.GetCurrentThreadId();
                proc = HookProc;
                IntPtr hook = Install();
                ready.Set();
                Native.MSG m;
                while (Native.GetMessage(out m, IntPtr.Zero, 0, 0) > 0)
                {
                    // Windows retira sin avisar un gancho que una vez tardó en responder: se vuelve a poner de vez en cuando
                    if (m.message == WM_REHOOK)
                    {
                        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
                        hook = Install();
                        SyncModifiers(true);
                    }
                }
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            });
            thread.IsBackground = true;
            thread.Name = "Teclado";
            thread.Start();
            ready.WaitOne(2000);
        }

        IntPtr Install()
        {
            IntPtr h = Native.SetWindowsHookEx(WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
            LastError = h == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            Installed = h != IntPtr.Zero;
            return h;
        }

        // vuelve a poner el gancho desde su propio hilo
        public void Rehook()
        {
            if (thread != null) Native.PostThreadMessage(threadId, WM_REHOOK, IntPtr.Zero, IntPtr.Zero);
        }

        // devuelve y reinicia el tiempo de la pulsación más lenta, en milisegundos
        public double TakeSlowestMs()
        {
            long t = Interlocked.Exchange(ref slowest, 0);
            return t * TicksToMicros / 1000.0;
        }

        public void Stop()
        {
            if (thread == null) return;
            Native.PostThreadMessage(threadId, 0x0012 /*WM_QUIT*/, IntPtr.Zero, IntPtr.Zero);
            thread.Join(1000);
            thread = null;
        }

        static bool Down(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

        // El gancho no ve las teclas que se sueltan en la pantalla de bloqueo o en Ctrl+Alt+Supr: tras Win+L,
        // Win se quedaba «pulsada» y ni el Espacio ni Impr Pant volvían a funcionar hasta pulsar Win otra vez.
        // Se corrige con el estado que lleva Windows: al renovar el gancho se copia entero; antes de cada tecla
        // solo se sueltan las que Windows ya da por soltadas (Mayús no siempre: ver las Mayús falsas de Impr Pant).
        void SyncModifiers(bool all)
        {
            bool before = lctrl || rctrl || lalt || ralt || lshift || rshift || lwin || rwin;
            if (all)
            {
                lctrl = Down(0xA2); rctrl = Down(0xA3); lalt = Down(0xA4); ralt = Down(0xA5);
                lshift = Down(0xA0); rshift = Down(0xA1); lwin = Down(0x5B); rwin = Down(0x5C);
            }
            else
            {
                lctrl &= Down(0xA2); rctrl &= Down(0xA3); lalt &= Down(0xA4); ralt &= Down(0xA5);
                lshift &= Down(0xA0); rshift &= Down(0xA1); lwin &= Down(0x5B); rwin &= Down(0x5C);
            }
            bool after = lctrl || rctrl || lalt || ralt || lshift || rshift || lwin || rwin;
            if (before && !after) Post(() => Log.Info("Teclas modificadoras que se habían quedado pulsadas: corregido."));
        }

        static bool IsModifier(int vk)
        {
            return (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C;
        }

        IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            long t0 = Stopwatch.GetTimestamp();
            IntPtr r = Handle(code, wParam, lParam);
            long dt = Stopwatch.GetTimestamp() - t0;
            if (dt > slowest) slowest = dt;
            return r;
        }

        IntPtr Handle(int code, IntPtr wParam, IntPtr lParam)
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
                    // con Mayús pulsada, muchos teclados mandan antes de Impr Pant una «Mayús suelta» falsa
                    // (código extendido E0 2A / E0 36); no es la tecla de verdad y no debe cambiar su estado
                    bool fakeShift = (vk == 0xA0 || vk == 0xA1 || vk == 0x10) && (k.flags & 1) != 0 && (k.scanCode == 0x2A || k.scanCode == 0x36);
                    if (fakeShift) fakeShifts++;
                    else switch (vk)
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
                    // registro de cada Impr Pant (solo esa tecla) para poder ver qué llega con ella
                    if (vk == 0x2C && down && !Recording)
                    {
                        string info = "Impr Pant recibida: Mayús " + (lshift || rshift ? "sí" : "no") + ", Ctrl " + (lctrl || rctrl ? "sí" : "no") +
                                      ", Alt " + (lalt || ralt ? "sí" : "no") + ", Win " + (lwin || rwin ? "sí" : "no") +
                                      ", Mayús real según Windows " + ((Native.GetAsyncKeyState(0x10) & 0x8000) != 0 ? "sí" : "no") +
                                      ", falsas ignoradas " + fakeShifts + ", código 0x" + k.scanCode.ToString("X") + " flags 0x" + k.flags.ToString("X") + ".";
                        Post(() => Log.Info(info));
                    }
                    if (swallowVk == vk)
                    {
                        if (up) swallowVk = 0;
                        return new IntPtr(1);
                    }
                    if (down && !IsModifier(vk) && !Paused)
                    {
                        if (vk != 0x2C) SyncModifiers(false);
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
                        int which = (!Key.IsEmpty && cur.Same(Key)) || (!Key2.IsEmpty && cur.Same(Key2)) ? 0 : -1;
                        if (which < 0)
                            foreach (var d in Delayed) if (!d.IsEmpty && cur.Same(d)) { which = 1; break; }
                        if (which >= 0)
                        {
                            string combo = cur.Display();
                            Post(() => Log.Info("Recorte con " + combo + (which == 1 ? " (con cuenta atrás)." : ".")));
                            swallowVk = vk;
                            MaskWin(cur);
                            var h = Fired;
                            if (h != null) Post(() => h(which));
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
        public static readonly SnipKey WinShiftS = new SnipKey { Vk = 0x53, Shift = true, Win = true };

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

        // la tecla de recorte con Ctrl: recorte dentro de 3 segundos (vacía si la tecla ya lleva Ctrl).
        // Es la que se enseña porque funciona también en los teclados cuya tecla de recorte manda Win+Mayús+S.
        public static SnipKey DelayedKey(SnipKey k)
        {
            if (k.IsEmpty || k.Ctrl) return new SnipKey();
            var d = k;
            d.Ctrl = true;
            return d;
        }

        // todas las combinaciones con cuenta atrás: Ctrl + tecla, Mayús + tecla y Ctrl + Win+Mayús+S
        // (lo que llega al pulsar Ctrl con una tecla de recorte que manda Win+Mayús+S)
        public static SnipKey[] DelayedKeys(SnipKey k)
        {
            var list = new List<SnipKey>();
            var c = DelayedKey(k);
            if (!c.IsEmpty) list.Add(c);
            if (!k.IsEmpty && !k.Shift) { var s = k; s.Shift = true; if (!s.Same(WinShiftS)) list.Add(s); }
            var w = WinShiftS; w.Ctrl = true;
            if (!list.Exists(x => x.Same(w)) && !w.Same(k)) list.Add(w);
            return list.ToArray();
        }

        // si se guardó Win+Mayús+S (que ya se recoge siempre), la tecla propia vuelve a ser Impr Pant
        public static SnipKey ConfiguredKey
        {
            get
            {
                var k = SnipKey.Parse(Settings.Get("snip.key", ""));
                return k.Same(WinShiftS) ? SnipKey.PrintScreen : k;
            }
        }
        public static bool Enabled { get { return Settings.GetBool("snip.enabled", true); } }
        // el proceso en segundo plano hace falta si están activos los recortes o la vista previa
        public static bool ShouldRun { get { return Enabled || QuickPreview.Enabled; } }

        public static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Recortes"); }
        }

        // carpeta donde se guardan los recortes (snip.folder; si no hay, Imágenes\Recortes)
        public static string Folder
        {
            get
            {
                string f = Settings.Get("snip.folder", "");
                return string.IsNullOrEmpty(f) ? DefaultFolder : f;
            }
        }

        // Si Windows no deja guardar en la carpeta elegida (el «acceso controlado a carpetas» de Seguridad de Windows protege
        // Imágenes, Documentos y Escritorio de los programas que no conoce, y el error que llega es «no se encuentra el archivo»),
        // los recortes van a Recortes dentro de la carpeta personal, que no está protegida. La carpeta que falló no se vuelve a
        // probar hasta que se reinicie este proceso (cada aviso de Windows sale también junto al reloj y tapa el de la app).
        public static string FallbackFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Recortes"); }
        }
        static string blockedFolder;

        static bool IsBlocked(string folder)
        {
            return blockedFolder != null && string.Equals(folder.TrimEnd('\\'), blockedFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        // donde están de verdad los recortes de ahora: la carpeta elegida o, si Windows no deja escribir en ella, la de reserva
        public static string ActiveFolder { get { return IsBlocked(Folder) ? FallbackFolder : Folder; } }

        // Imágenes\Recortes o la ruta elegida, para los avisos
        static string FolderDisplay(string folder)
        {
            return string.Equals(folder.TrimEnd('\\'), DefaultFolder, StringComparison.OrdinalIgnoreCase) ? "Imágenes\\Recortes" : folder;
        }

        // el acceso controlado a carpetas de Seguridad de Windows (1 = bloquear); se lee sin permisos de administrador
        public static bool ControlledFolderAccessOn()
        {
            string[] keys = {
                @"SOFTWARE\Policies\Microsoft\Windows Defender\Windows Defender Exploit Guard\Controlled Folder Access",
                @"SOFTWARE\Microsoft\Windows Defender\Windows Defender Exploit Guard\Controlled Folder Access" };
            foreach (var p in keys)
            {
                try
                {
                    using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var k = hk.OpenSubKey(p))
                    {
                        if (k == null) continue;
                        var v = k.GetValue("EnableControlledFolderAccess");
                        if (v is int) return (int)v == 1;
                    }
                }
                catch { }
            }
            return false;
        }

        // si se guarda cada recorte en la carpeta o solo se copia al portapapeles
        public static bool SaveToFolder { get { return Settings.GetBool("snip.save", true); } }
        // los recortes de más de estos días van a la papelera (0: nunca)
        public static int KeepDays { get { return Math.Max(0, Settings.GetInt("snip.keepDays", 0)); } }
        // lupa junto al cursor al elegir la zona
        public static bool Magnifier { get { return Settings.GetBool("snip.magnifier", true); } }

        // recortes que no se guardan en la carpeta: se dejan aquí para poder abrirlos y anotarlos
        static string TempFolder { get { return Path.Combine(Path.GetTempPath(), "ValleView Recortes"); } }

        // la última zona recortada, en coordenadas de pantalla
        public static Rectangle LastZone
        {
            get
            {
                var p = Settings.Get("snip.last", "").Split(',');
                int x, y, w, h;
                if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h) && w > 2 && h > 2)
                    return new Rectangle(x, y, w, h);
                return Rectangle.Empty;
            }
            set
            {
                Settings.Set("snip.last", value.X + "," + value.Y + "," + value.Width + "," + value.Height);
                Settings.Save();
            }
        }

        // manda a la papelera los recortes antiguos (solo los «Recorte ….png» que crea la app) y vacía los temporales
        public static int CleanOld()
        {
            int n = 0;
            try
            {
                n = CleanFolder(Folder, KeepDays);
                if (!string.Equals(Folder.TrimEnd('\\'), FallbackFolder, StringComparison.OrdinalIgnoreCase))
                    n += CleanFolder(FallbackFolder, KeepDays);
                if (Directory.Exists(TempFolder))
                    foreach (var f in Directory.GetFiles(TempFolder, "Recorte *.png"))
                        if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-1)) try { File.Delete(f); } catch { }
            }
            catch (Exception ex) { Log.Error("Borrar los recortes antiguos", ex); }
            return n;
        }

        internal static int CleanFolder(string folder, int days)
        {
            if (days <= 0 || !Directory.Exists(folder)) return 0;
            var old = new List<string>();
            DateTime limit = DateTime.Now.AddDays(-days);
            foreach (var f in Directory.GetFiles(folder, "Recorte *.png"))
                if (File.GetLastWriteTime(f) < limit) old.Add(f);
            if (old.Count == 0) return 0;
            Native.Recycle(old);
            Log.Info(old.Count + " recortes de más de " + days + " días enviados a la papelera.");
            return old.Count;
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
            try { Process.Start(Exe, welcome ? "/recortes /aviso" : "/recortes"); }
            catch (Exception ex) { Log.Error("Arrancar el proceso de recortes (" + Exe + ")", ex); }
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
            catch (Exception ex) { Log.Error("Cambiar el arranque con Windows", ex); }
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
                if (!created) { Log.Info("Ya había otro proceso de recortes en marcha; este se cierra."); return; }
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
            hook.Fired += which => { if (which == 1) SnipIn(3); else TakeSnip(); };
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
            delayItem = MenuItem(menu, "Recortar dentro de 3 segundos", () => SnipIn(3));
            MenuItem(menu, "Recortar dentro de 5 segundos", () => SnipIn(5));
            repeatItem = MenuItem(menu, "Repetir la última zona", () => Later(250, RepeatLast));
            MenuItem(menu, "Abrir carpeta de recortes", OpenFolder);
            MenuItem(menu, "Abrir " + Installer.AppName, () => OpenEditor(null));
            menu.Items.Add(new ToolStripSeparator());
            snipToggle = MenuItem(menu, "", () => Toggle("snip.enabled"));
            previewToggle = MenuItem(menu, "Vista previa con Espacio en el Explorador", () => Toggle("preview.enabled"));
            MenuItem(menu, "Cambiar tecla de recorte…", () => ChangeKey(false));
            menu.Items.Add(new ToolStripSeparator());
            MenuItem(menu, "Buscar actualizaciones…", () => AboutForm.ShowCheck(null, null));
            MenuItem(menu, "Acerca de " + Installer.AppName + " y novedades", () => AboutForm.ShowFor(null));

            icon = new NotifyIcon();
            icon.Icon = Program.AppIcon ?? SystemIcons.Application;
            icon.ContextMenuStrip = menu;
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TakeSnip(); };
            menu.Opening += (s, e) =>
            {
                Settings.Load();
                repeatItem.Enabled = Enabled && !LastZone.IsEmpty;
            };
            ApplyOptions();
            hook.Start();
            if (hook.Installed) Log.Info("Gancho de teclado puesto. Recortes: " + (Enabled ? key.Display() : "no") + ". Vista previa: " + (QuickPreview.Enabled ? "sí" : "no") + ".");
            else Log.Warn("No se pudo poner el gancho de teclado (error " + hook.LastError + "). Se reintentará.");
            try { icon.Visible = true; }
            catch (Exception ex) { Log.Error("Mostrar el icono junto al reloj", ex); }

            exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
            ThreadPool.RegisterWaitForSingleObject(exitEvent, (s, t) =>
            {
                try { invoker.BeginInvoke(new Action(() => { Log.Info("El instalador pide cerrar el proceso."); Quit(); })); } catch { }
            }, null, -1, true);

            // vigilancia del gancho: se vuelve a poner cada 5 minutos, al desbloquear la sesión y al volver de suspensión
            watchdog = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };
            watchdog.Tick += (s, e) => CheckHook("periódico");
            watchdog.Start();
            sessionSwitch = (s, e) =>
            {
                if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect || e.Reason == SessionSwitchReason.RemoteConnect)
                    invoker.BeginInvoke(new Action(() => CheckHook("sesión desbloqueada")));
            };
            powerChanged = (s, e) =>
            {
                if (e.Mode == PowerModes.Resume) invoker.BeginInvoke(new Action(() => CheckHook("vuelta de suspensión")));
            };
            SystemEvents.SessionSwitch += sessionSwitch;
            SystemEvents.PowerModeChanged += powerChanged;
            SystemEvents.SessionEnding += (s, e) => Log.Info("Windows se apaga o cierra la sesión (" + e.Reason + ").");

            if (welcome) invoker.BeginInvoke(new Action(() => ChangeKey(true)));

            // QuickLook arranca con Windows a la vez que este proceso: se mira un poco después
            var ql = new System.Windows.Forms.Timer { Interval = 45000 };
            ql.Tick += (s, e) => { ql.Dispose(); WarnQuickLook(); };
            ql.Start();

            // recortes antiguos: un minuto después de arrancar y luego cada 6 horas
            cleaner = new System.Windows.Forms.Timer { Interval = 60 * 1000 };
            cleaner.Tick += (s, e) =>
            {
                cleaner.Interval = 6 * 60 * 60 * 1000;
                Settings.Load();
                ThreadPool.QueueUserWorkItem(_ => CleanOld());
            };
            cleaner.Start();

            // versiones nuevas: se mira 2 minutos después de arrancar y luego cada hora si toca (una vez al día)
            updates = new System.Windows.Forms.Timer { Interval = 2 * 60 * 1000 };
            updates.Tick += (s, e) => { updates.Interval = 60 * 60 * 1000; CheckUpdates(); };
            updates.Start();
            icon.BalloonTipClicked += (s, e) => { if (balloonUpdate != null) { var u = balloonUpdate; balloonUpdate = null; AboutForm.ShowCheck(null, u); } };
            icon.BalloonTipClosed += (s, e) => balloonUpdate = null;
        }

        readonly System.Windows.Forms.Timer updates;
        Updater.Info balloonUpdate;   // la versión nueva del último aviso (al pulsarlo se abre la ventana para instalarla)

        void CheckUpdates()
        {
            Settings.Load();
            if (!Updater.Due) return;
            Updater.CheckAsync(invoker, (info, err) =>
            {
                if (info == null) return;
                balloonUpdate = info;
                try
                {
                    icon.ShowBalloonTip(15000, "Hay una versión nueva de " + Installer.AppName,
                        "La " + info.Version + " ya está disponible (tienes la " + Log.Version + "). Pulsa aquí para ver qué trae e instalarla.",
                        ToolTipIcon.Info);
                }
                catch { }
            });
        }

        readonly System.Windows.Forms.Timer cleaner;
        ToolStripMenuItem delayItem, repeatItem;
        SnipCountdown countdown;

        // ejecuta algo al cabo de un momento (para que se cierre el menú antes de capturar la pantalla)
        void Later(int ms, Action a)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (s, e) => { t.Dispose(); a(); };
            t.Start();
        }

        // recorte con cuenta atrás, para abrir antes un menú desplegable
        void SnipIn(int seconds)
        {
            if (busy || (countdown != null && !countdown.IsDisposed)) return;
            countdown = new SnipCountdown(seconds);
            var c = countdown;
            c.Done += () => { if (countdown == c) countdown = null; Later(150, TakeSnip); };
            c.FormClosed += (s, e) => { if (countdown == c) countdown = null; };
            c.ShowAt(Cursor.Position);
        }

        // recorta otra vez la misma zona de la pantalla, sin elegirla
        void RepeatLast()
        {
            Settings.Load();
            var z = LastZone;
            if (z.IsEmpty) { TakeSnip(); return; }
            TakeSnipCore(z);
        }

        bool quickLookWarned;

        void WarnQuickLook()
        {
            if (quickLookWarned || !QuickPreview.Enabled || !QuickPreview.QuickLookRunning) return;
            quickLookWarned = true;
            Log.Warn("QuickLook está en marcha y también usa el Espacio en el Explorador.");
            try
            {
                icon.ShowBalloonTip(10000, Installer.AppName,
                    "QuickLook también usa el Espacio en el Explorador. Ciérralo o desactiva la vista previa de " + Installer.AppName + " en este menú.",
                    ToolTipIcon.Warning);
            }
            catch { }
        }

        readonly System.Windows.Forms.Timer watchdog;
        readonly SessionSwitchEventHandler sessionSwitch;
        readonly PowerModeChangedEventHandler powerChanged;

        void CheckHook(string why)
        {
            double ms = hook.TakeSlowestMs();
            if (ms > 50) Log.Warn("Una pulsación tardó " + ms.ToString("0") + " ms en el gancho de teclado.");
            bool was = hook.Installed;
            hook.Rehook();
            // el gancho se vuelve a poner en su hilo; se comprueba un momento después
            var t = new System.Windows.Forms.Timer { Interval = 300 };
            t.Tick += (s, e) =>
            {
                t.Dispose();
                if (!hook.Installed) Log.Warn("No se pudo volver a poner el gancho de teclado (" + why + ", error " + hook.LastError + ").");
                else if (!was) Log.Info("Gancho de teclado puesto de nuevo (" + why + ").");
                else if (why != "periódico") Log.Info("Gancho de teclado renovado (" + why + ").");
            };
            t.Start();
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
            // la misma tecla con Ctrl (o con Mayús) recorta dentro de 3 segundos
            hook.Delayed = snip ? DelayedKeys(key) : new SnipKey[0];
            delayItem.Visible = snip;
            repeatItem.Visible = snip;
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
            var dk = DelayedKey(key);
            delayItem.ShortcutKeyDisplayString = dk.IsEmpty ? "" : dk.Display();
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
            watchdog.Stop();
            cleaner.Stop();
            updates.Stop();
            SystemEvents.SessionSwitch -= sessionSwitch;
            SystemEvents.PowerModeChanged -= powerChanged;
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
            if (on && name == "preview.enabled" && QuickPreview.QuickLookRunning)
                MessageBox.Show(QuickPreview.QuickLookWarning, Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        static void OpenFolder()
        {
            string f = ActiveFolder;
            try { Directory.CreateDirectory(f); Process.Start("explorer.exe", "\"" + f + "\""); } catch { }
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

        void TakeSnip() { TakeSnipCore(Rectangle.Empty); }

        // zone vacía: se elige la zona sobre la pantalla oscurecida; si no, se recorta esa zona directamente
        void TakeSnipCore(Rectangle zone)
        {
            if (busy) return;
            // la tecla normal durante una cuenta atrás recorta ya
            if (countdown != null && !countdown.IsDisposed) { var c = countdown; countdown = null; c.Close(); }
            busy = true;
            Bitmap result = null;
            try
            {
                Settings.Load(); // la carpeta, la lupa y demás se pueden haber cambiado desde la ventana normal
                if (toast != null && !toast.IsDisposed) toast.Close();
                IntPtr old = Native.SetPerMonitorDpi();
                try
                {
                    var mons = Native.Monitors();
                    Rectangle vs = Rectangle.Empty;
                    foreach (var r in mons) vs = vs.IsEmpty ? r : Rectangle.Union(vs, r);
                    if (vs.IsEmpty) return;
                    if (!zone.IsEmpty)
                    {
                        zone.Intersect(vs);
                        if (zone.Width < 3 || zone.Height < 3) { busy = false; TakeSnipCore(Rectangle.Empty); return; }
                        result = new Bitmap(zone.Width, zone.Height, PixelFormat.Format24bppRgb);
                        using (var g = Graphics.FromImage(result)) g.CopyFromScreen(zone.Location, Point.Empty, zone.Size, CopyPixelOperation.SourceCopy);
                    }
                    else
                    {
                        var wins = Native.TopWindows(vs);
                        var last = LastZone;
                        if (!last.IsEmpty) last.Offset(-vs.X, -vs.Y);
                        using (var shot = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppPArgb))
                        {
                            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(vs.Location, Point.Empty, vs.Size, CopyPixelOperation.SourceCopy);
                            using (var ov = new SnipOverlay(shot, vs, wins, mons, last, Magnifier))
                            {
                                ov.ShowDialog();
                                result = ov.Result;
                                if (result != null)
                                {
                                    var z = ov.ResultRect;
                                    z.Offset(vs.X, vs.Y);
                                    LastZone = z;
                                }
                            }
                        }
                    }
                }
                finally { Native.RestoreDpi(old); }
                if (result != null) Deliver(result);
            }
            catch (Exception ex)
            {
                Log.Error("Hacer el recorte", ex);
                try { icon.ShowBalloonTip(4000, Installer.AppName, "No se pudo hacer el recorte: " + ex.Message, ToolTipIcon.Warning); } catch { }
            }
            finally
            {
                if (result != null) result.Dispose();
                busy = false;
            }
        }

        static string SaveSnipIn(string folder, Bitmap bmp)
        {
            Directory.CreateDirectory(folder);
            string baseName = "Recorte " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
            string path = Path.Combine(folder, baseName + ".png");
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, baseName + " (" + i + ").png");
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
            string problem;
            bool saved, copied = false;
            string path = SaveSnipFile(bmp, out saved, out problem);
            try { CopyToClipboard(bmp); copied = true; }
            catch (Exception ex) { Log.Error("Copiar el recorte al portapapeles", ex); }
            toast = new SnipToast(bmp, path, saved, copied, problem);
            toast.Open += p => OpenEditor(p);
            toast.ShowNear(Cursor.Position);
        }

        internal static string fallbackForTest; // las pruebas no escriben en la carpeta personal

        // guarda el recorte donde toque; devuelve la ruta (o null). saved: si se guardó donde se pide (o no se pide guardar);
        // problem: si hubo que usar la carpeta de reserva, el porqué
        internal static string SaveSnipFile(Bitmap bmp, out bool saved, out string problem)
        {
            string path = null;
            string fallback = fallbackForTest ?? FallbackFolder;
            problem = null;
            saved = false;
            if (SaveToFolder)
            {
                string folder = Folder;
                bool blocked = IsBlocked(folder);
                if (!blocked)
                {
                    try { path = SaveSnipIn(folder, bmp); saved = true; }
                    catch (Exception ex)
                    {
                        blocked = true;
                        blockedFolder = folder;
                        bool cfa = ControlledFolderAccessOn();
                        Log.Error("Guardar el recorte en " + folder + (cfa ? " (el acceso controlado a carpetas de Windows está activado)" : ""), ex);
                    }
                }
                if (blocked && !string.Equals(folder.TrimEnd('\\'), fallback, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        path = SaveSnipIn(fallback, bmp);
                        saved = true;
                        problem = ControlledFolderAccessOn()
                            ? "Seguridad de Windows no deja guardar en " + FolderDisplay(folder)
                            : "No se pudo guardar en " + FolderDisplay(folder);
                    }
                    catch (Exception ex) { Log.Error("Guardar el recorte en " + fallback, ex); }
                }
            }
            else saved = true; // no se pide guardarlo: no hay nada de qué avisar
            if (path == null)
            {
                // en la carpeta temporal, para poder abrirlo y anotarlo igualmente
                try { path = SaveSnipIn(TempFolder, bmp); }
                catch (Exception ex2) { Log.Error("Guardar el recorte en la carpeta temporal", ex2); }
            }
            return path;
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
        readonly Rectangle last;   // última zona recortada (en coordenadas de esta ventana), o vacía
        bool magnifier;
        public Bitmap Result;
        public Rectangle ResultRect;

        public SnipOverlay(Bitmap shot, Rectangle vs, List<Rectangle> windows, List<Rectangle> monitors, Rectangle lastZone, bool magnifier)
        {
            this.shot = shot;
            this.magnifier = magnifier;
            if (!lastZone.IsEmpty)
            {
                lastZone.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
                if (lastZone.Width >= 3 && lastZone.Height >= 3) last = lastZone;
            }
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
            if (!TestOnly) Native.ForceForeground(Handle);
        }

        // para las capturas de prueba: no se trae delante y el ratón se coloca a mano
        internal bool TestOnly;
        internal void TestMouse(Point p, Point? dragFrom)
        {
            mouse = p;
            if (dragFrom.HasValue)
            {
                dragging = true;
                var s = dragFrom.Value;
                sel = Rectangle.FromLTRB(Math.Min(s.X, p.X), Math.Min(s.Y, p.Y), Math.Max(s.X, p.X) + 1, Math.Max(s.Y, p.Y) + 1);
            }
            else UpdateHover();
            Invalidate();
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
            Finish(r);
        }

        void Finish(Rectangle r)
        {
            Result = shot.Clone(r, PixelFormat.Format24bppRgb);
            ResultRect = r;
            DialogResult = DialogResult.OK;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Cancel();
            else if (e.KeyCode == Keys.Enter && !hover.IsEmpty && !dragging) Finish(hover);
            else if (e.KeyCode == Keys.R && !last.IsEmpty && !pressed) Finish(last);
            else if (e.KeyCode == Keys.L)
            {
                magnifier = !magnifier;
                Settings.SetBool("snip.magnifier", magnifier);
                Settings.Save();
                Invalidate();
            }
            else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                // las flechas mueven el cursor un píxel (con Mayús, diez) para afinar el borde con la lupa
                int d = e.Shift ? 10 : 1;
                var p = Cursor.Position;
                if (e.KeyCode == Keys.Left) p.X -= d;
                else if (e.KeyCode == Keys.Right) p.X += d;
                else if (e.KeyCode == Keys.Up) p.Y -= d;
                else p.Y += d;
                Cursor.Position = p;
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var k = keyData & Keys.KeyCode;
            return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(keyData);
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
            string hint = "Arrastra para recortar  ·  Clic: ventana o pantalla entera" +
                          (last.IsEmpty ? "" : "  ·  R: última zona") + "  ·  L: lupa  ·  Esc: cancelar";
            var hs = g.MeasureString(hint, fontBold);
            Pill(g, hint, fontBold, Theme.Text, new PointF(mon.X + (mon.Width - hs.Width) / 2f - 12 * k, mon.Y + 24 * k), k);

            if (magnifier) DrawMagnifier(g, mon, k);
        }

        // lupa junto al cursor: los píxeles de alrededor ampliados, con el del centro marcado
        void DrawMagnifier(Graphics g, Rectangle mon, float k)
        {
            const int cells = 17;
            int z = Math.Max(6, (int)Math.Round(8 * k));
            int size = cells * z;
            int gap = (int)(22 * k), textH = (int)(26 * k);
            int x = mouse.X + gap, y = mouse.Y + gap;
            if (x + size > mon.Right) x = mouse.X - gap - size;
            if (y + size + textH > mon.Bottom) y = mouse.Y - gap - size - textH;
            var dst = new Rectangle(x, y, size, size);

            using (var bg = new SolidBrush(Color.Black)) g.FillRectangle(bg, dst);
            // solo la parte que cae dentro de la captura
            var src = new Rectangle(mouse.X - cells / 2, mouse.Y - cells / 2, cells, cells);
            var inside = Rectangle.Intersect(src, new Rectangle(0, 0, shot.Width, shot.Height));
            if (!inside.IsEmpty)
            {
                var d = new Rectangle(dst.X + (inside.X - src.X) * z, dst.Y + (inside.Y - src.Y) * z, inside.Width * z, inside.Height * z);
                var im = g.InterpolationMode; var pm = g.PixelOffsetMode; var sm = g.SmoothingMode;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.SmoothingMode = SmoothingMode.None;
                g.DrawImage(shot, d, inside, GraphicsUnit.Pixel);
                g.InterpolationMode = im; g.PixelOffsetMode = pm; g.SmoothingMode = sm;
            }
            var sm2 = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            int c0 = (cells / 2) * z;
            using (var cross = new Pen(Color.FromArgb(90, 255, 255, 255), 1f))
            {
                g.DrawLine(cross, dst.X, dst.Y + c0 + z / 2, dst.Right - 1, dst.Y + c0 + z / 2);
                g.DrawLine(cross, dst.X + c0 + z / 2, dst.Y, dst.X + c0 + z / 2, dst.Bottom - 1);
            }
            using (var p = new Pen(Theme.Accent, Math.Max(1f, k))) g.DrawRectangle(p, dst.X + c0, dst.Y + c0, z - 1, z - 1);
            using (var p = new Pen(Theme.Border, 1f)) g.DrawRectangle(p, dst.X, dst.Y, dst.Width - 1, dst.Height - 1);
            g.SmoothingMode = sm2;

            // coordenadas y color del píxel del centro
            string info = mouse.X + ", " + mouse.Y;
            if (mouse.X >= 0 && mouse.Y >= 0 && mouse.X < shot.Width && mouse.Y < shot.Height)
            {
                var c = shot.GetPixel(mouse.X, mouse.Y);
                info += "   #" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            }
            var bar = new Rectangle(dst.X, dst.Bottom, dst.Width, textH);
            using (var b = new SolidBrush(Color.FromArgb(240, Theme.Panel2))) g.FillRectangle(b, bar);
            using (var p = new Pen(Theme.Border, 1f)) g.DrawRectangle(p, bar.X, bar.Y, bar.Width - 1, bar.Height - 1);
            TextRenderer.DrawText(g, info, font, bar, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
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

    // Cuenta atrás antes de un recorte con retardo. No se activa: así no cierra los menús abiertos.
    // Se cierra justo antes de capturar, para que no salga en el recorte. Un clic la cancela.
    class SnipCountdown : Form
    {
        int left;
        readonly System.Windows.Forms.Timer timer;
        public event Action Done;

        public SnipCountdown(int seconds)
        {
            left = seconds;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Theme.Panel2;
            Font = Theme.UI;
            Cursor = Cursors.Hand;
            Size = new Size(Theme.S(330), Theme.S(64));
            Text = "Recorte";
            timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += (s, e) =>
            {
                if (--left > 0) { Invalidate(); return; }
                timer.Stop();
                Close();
                var h = Done;
                if (h != null) h();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        // arriba en el centro de la pantalla donde está el ratón
        public void ShowAt(Point cursor)
        {
            var wa = Screen.FromPoint(cursor).WorkingArea;
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + Theme.S(24));
            Show();
            timer.Start();
        }

        protected override void OnMouseClick(MouseEventArgs e) { timer.Stop(); Close(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, 0, 0, Width, Theme.S(3));
            int pad = Theme.S(14);
            var num = new Rectangle(pad, Theme.S(8), Theme.S(44), Height - Theme.S(14));
            using (var f = new Font("Segoe UI Semibold", 22f))
                TextRenderer.DrawText(g, left.ToString(), f, num, Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            int tx = num.Right + Theme.S(8);
            TextRenderer.DrawText(g, "Recorte en " + left + (left == 1 ? " segundo" : " segundos"), Theme.UIBold,
                new Point(tx, Theme.S(14)), Theme.Text);
            TextRenderer.DrawText(g, "Abre ahora el menú · clic aquí para cancelar", Theme.UISmall ?? Theme.UI,
                new Point(tx, Theme.S(36)), Theme.TextDim);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    // Aviso abajo a la derecha con la miniatura del recorte
    class SnipToast : Form
    {
        readonly Bitmap thumb;
        readonly Bitmap full;    // copia del recorte, solo si hay que reintentar la copia al portapapeles
        readonly string path;
        readonly bool saved;
        readonly string problem; // la carpeta elegida no se pudo usar y se guardó en la de reserva: el porqué
        bool copied, retryFailed;
        readonly System.Windows.Forms.Timer timer;
        int ticks;
        bool overClose, overRetry;
        public event Action<string> Open;

        public SnipToast(Bitmap bmp, string path, bool saved, bool copied, string problem = null)
        {
            this.path = path;
            this.saved = saved;
            this.copied = copied;
            this.problem = problem;
            if (!copied) full = new Bitmap(bmp);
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
            Size = new Size(Theme.S(copied && problem == null ? 332 : 400), Theme.S(16) + Math.Max(h, Theme.S(60)) + Top0 + Theme.S(64));
            Text = Title;

            timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Tick += (s, e) =>
            {
                if (Bounds.Contains(Cursor.Position)) { ticks = 0; return; }
                // si no se copió, el aviso se queda más tiempo para dar ocasión de reintentar; si hubo que guardar en
                // otra carpeta, también (el aviso de Seguridad de Windows sale en el mismo sitio y lo tapa unos segundos)
                if (++ticks >= (this.copied && this.problem == null ? 16 : 40)) Close();
            };
        }

        // altura de más para las dos líneas que explican dónde se ha guardado
        int Top0 { get { return problem != null && copied ? Theme.S(38) : 0; } }

        string Title { get { return copied ? "Recorte copiado" : "No se pudo copiar el recorte"; } }

        string Subtitle
        {
            get
            {
                if (!copied) return retryFailed ? "El portapapeles sigue ocupado por otro programa" : "El portapapeles está ocupado por otro programa";
                if (!saved) return path != null ? "No se pudo guardar en Recortes · pulsa para anotarlo" : "No se pudo guardar el archivo";
                return "Pulsa aquí para anotarlo";
            }
        }

        void RetryCopy()
        {
            try
            {
                SnipHost.CopyToClipboard(full);
                copied = true;
                Log.Info("Recorte copiado al reintentar.");
            }
            catch (Exception ex)
            {
                retryFailed = true;
                Log.Error("Reintentar la copia del recorte", ex);
            }
            ticks = 0;
            Text = Title;
            Invalidate();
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

        static bool loggedPlacement; // se apunta una vez por proceso, para saber qué pasa en ese equipo

        public void ShowNear(Point cursor)
        {
            var wa = Screen.FromPoint(cursor).WorkingArea;
            Location = new Point(wa.Right - Width - Theme.S(16), wa.Bottom - Height - Theme.S(16));
            Show();
            string moved = Native.PlaceBottomRight(Handle, 16);
            if (moved != null && !loggedPlacement) { loggedPlacement = true; Log.Info(moved); }
            timer.Start();
        }

        Rectangle CloseRect { get { return new Rectangle(Width - Theme.S(36), Theme.S(8), Theme.S(28), Theme.S(28)); } }
        Rectangle RetryRect { get { return copied ? Rectangle.Empty : new Rectangle(Width - Theme.S(36) - Theme.S(98), Theme.S(8), Theme.S(92), Theme.S(28)); } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool o = CloseRect.Contains(e.Location);
            bool r = RetryRect.Contains(e.Location);
            if (o != overClose || r != overRetry) { overClose = o; overRetry = r; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (overClose || overRetry) { overClose = false; overRetry = false; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && RetryRect.Contains(e.Location)) { RetryCopy(); return; }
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
            using (var b = new SolidBrush(copied ? Theme.Text : Theme.Warn)) g.DrawString(Title, Theme.UIBold, b, pad, Theme.S(12));
            using (var b = new SolidBrush(Theme.TextDim))
                g.DrawString(Subtitle, Theme.UISmall ?? Theme.UI, b, pad, Theme.S(34));
            if (Top0 > 0)
            {
                var small = Theme.UISmall ?? Theme.UI;
                int w = Width - pad * 2;
                using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
                using (var b = new SolidBrush(Theme.Warn))
                    g.DrawString(problem, small, b, new RectangleF(pad, Theme.S(56), w, Theme.S(18)), sf);
                using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisPath })
                using (var b = new SolidBrush(Theme.TextDim))
                    g.DrawString("Guardado en " + Path.GetDirectoryName(path), small, b, new RectangleF(pad, Theme.S(75), w, Theme.S(18)), sf);
            }

            // botón para reintentar la copia
            var rr = RetryRect;
            if (!rr.IsEmpty)
            {
                using (var b = new SolidBrush(overRetry ? Theme.Accent : Theme.Panel2))
                using (var p = Theme.RoundRect(rr, Theme.S(4))) g.FillPath(b, p);
                using (var b = new SolidBrush(overRetry ? Color.White : Theme.Text))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("Reintentar", Theme.UI, b, rr, sf);
            }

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

            int top = Theme.S(64) + Top0;
            var area = new Rectangle(pad, top, Width - pad * 2, Height - top - pad);
            using (var b = new SolidBrush(Theme.CanvasBg)) g.FillRectangle(b, area);
            int x = area.X + (area.Width - thumb.Width) / 2, y = area.Y + (area.Height - thumb.Height) / 2;
            g.DrawImage(thumb, x, y, thumb.Width, thumb.Height);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); thumb.Dispose(); if (full != null) full.Dispose(); }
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

        // para las capturas de prueba: la ventana sin mostrarla (no pone el gancho)
        internal static Form ForTest(bool welcome) { return new KeyRecordForm(SnipKey.PrintScreen, welcome) { testOnly = true }; }
        bool testOnly;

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

            // la primera vez ya viene elegida Impr Pant: basta con aceptar
            if (welcome && current.IsEmpty) key = SnipKey.PrintScreen;
            var title = new Label
            {
                Text = welcome ? "Recortes de pantalla con " + key.Display() : "Pulsa la tecla que quieres usar para recortar",
                Font = Theme.UITitle ?? Theme.UIBold, AutoSize = false,
                Location = new Point(Theme.S(20), Theme.S(18)), Size = new Size(Theme.S(420), Theme.S(30))
            };
            var info = new Label
            {
                Text = welcome
                    ? "Pulsa " + key.Display() + " cuando quieras recortar una zona de la pantalla. Si prefieres otra tecla, púlsala ahora. Win+Mayús+S también funciona siempre."
                    : "Púlsala ahora (por ejemplo, Impr Pant o F7). " + Installer.AppName +
                      " se quedará con lo que envíe tu teclado y ya no se abrirá la herramienta de recortes de Windows con ella.",
                ForeColor = Theme.TextDim, AutoSize = false,
                Location = new Point(Theme.S(20), Theme.S(52)), Size = new Size(Theme.S(420), Theme.S(58))
            };
            detected = new Label
            {
                Text = "Tecla: " + key.Display(),
                Font = Theme.UIBold, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Theme.Panel2, ForeColor = Theme.Text,
                Location = new Point(Theme.S(20), Theme.S(116)), Size = new Size(Theme.S(420), Theme.S(44))
            };
            ok = Theme.MakeButton(welcome ? "Aceptar" : "Guardar", true);
            ok.Size = new Size(Theme.S(140), Theme.S(34));
            ok.Location = new Point(Theme.S(300), Theme.S(178));
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; };
            var cancel = Theme.MakeButton(welcome ? "Volver a Impr Pant" : "Cancelar", false);
            cancel.Size = new Size(Theme.S(140), Theme.S(34));
            cancel.Location = new Point(Theme.S(150), Theme.S(178));
            cancel.Visible = !welcome;
            cancel.Click += (s, e) =>
            {
                if (welcome)
                {
                    key = SnipKey.PrintScreen;
                    detected.Text = "Tecla: " + key.Display();
                    detected.ForeColor = Theme.Text;
                    cancel.Visible = false;
                }
                else DialogResult = DialogResult.Cancel;
            };
            Controls.AddRange(new Control[] { title, info, detected, ok, cancel });
            AcceptButton = null;

            hook = new KeyHook(this);
            hook.Recorded += k =>
            {
                hook.Recording = true;
                // Win+Mayús+S ya la recoge siempre la app: elegirla dejaría Impr Pant para Windows
                if (k.Same(SnipHost.WinShiftS))
                {
                    detected.Text = "Win+Mayús+S ya funciona siempre. Pulsa otra tecla o acepta " + key.Display() + ".";
                    detected.ForeColor = Theme.Warn;
                    return;
                }
                key = k; got = true;
                detected.Text = "Detectada: " + k.Display() + "   (pulsa otra para cambiarla)";
                detected.ForeColor = Theme.Accent;
                if (welcome) cancel.Visible = !k.Same(SnipKey.PrintScreen);
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Theme.DarkTitleBar(Handle);
            if (testOnly) return;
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
            if (keyData == Keys.Enter) { DialogResult = DialogResult.OK; return true; }
            return true;
        }

        public bool Got { get { return got; } }
    }

    static class Native
    {
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        // ---------- papelera ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT64
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public int fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        // en 32 bits la estructura va sin relleno
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        struct SHFILEOPSTRUCT32
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public int fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 op);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);

        // manda los archivos a la papelera sin preguntar ni mostrar ventanas
        public static void Recycle(List<string> files)
        {
            if (files.Count == 0) return;
            string from = string.Join("\0", files.ToArray()) + "\0\0";
            const uint FO_DELETE = 3;
            const ushort flags = 0x40 /*ALLOWUNDO*/ | 0x10 /*NOCONFIRMATION*/ | 0x4 /*SILENT*/ | 0x400 /*NOERRORUI*/;
            int r;
            if (IntPtr.Size == 8)
            {
                var op = new SHFILEOPSTRUCT64 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                r = SHFileOperation64(ref op);
            }
            else
            {
                var op = new SHFILEOPSTRUCT32 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                r = SHFileOperation32(ref op);
            }
            if (r != 0) throw new IOException("No se pudieron mandar los recortes a la papelera (código " + r + ").");
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);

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

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hmon, ref MONITORINFO mi);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        // Coloca la ventana en la esquina inferior derecha del área de trabajo del monitor donde está el cursor.
        // Todo en píxeles físicos (hilo con DPI por monitor): el proceso usa un solo DPI, el del sistema al arrancar,
        // y si una pantalla tiene otra escala o la escala cambió después (Escritorio remoto) las coordenadas de
        // WinForms no cuadran y el aviso quedaba casi entero fuera de la pantalla, por la derecha.
        // Devuelve un texto para el registro si hubo que moverla, o null.
        public static string PlaceBottomRight(IntPtr hwnd, int marginAt96)
        {
            IntPtr old = SetPerMonitorDpi();
            try
            {
                Point c;
                if (!GetCursorPos(out c)) return null;
                IntPtr mon = MonitorFromPoint(c, 2);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(mon, ref mi)) return null;
                RECT r;
                if (!GetWindowRect(hwnd, out r)) return null;
                uint dx, dy;
                float dpi = GetDpiForMonitor(mon, 0, out dx, out dy) == 0 ? dx : 96f;
                int m = (int)Math.Round(marginAt96 * dpi / 96f);
                int w = r.Right - r.Left, h = r.Bottom - r.Top;
                var wa = mi.rcWork;
                int x = Math.Max(wa.Left, wa.Right - w - m), y = Math.Max(wa.Top, wa.Bottom - h - m);
                if (Math.Abs(x - r.Left) <= 2 && Math.Abs(y - r.Top) <= 2) return null;
                SetWindowPos(hwnd, new IntPtr(-1) /*TOPMOST*/, x, y, 0, 0, 0x0001 /*NOSIZE*/ | 0x0010 /*NOACTIVATE*/);
                RECT n;
                GetWindowRect(hwnd, out n);
                return "Aviso recolocado (píxeles físicos): estaba en " + r.Left + "," + r.Top + " y queda en " + n.Left + "," + n.Top +
                       " (" + w + "×" + h + "); área de trabajo " + wa.Left + "," + wa.Top + "-" + wa.Right + "," + wa.Bottom +
                       ", DPI del monitor " + dpi + ", del sistema " + (int)Math.Round(Theme.Scale * 96) + ".";
            }
            catch (Exception ex) { return "No se pudo colocar el aviso: " + ex.Message; }
            finally { RestoreDpi(old); }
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
