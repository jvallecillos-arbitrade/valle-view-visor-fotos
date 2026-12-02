using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("ValleView")]
[assembly: AssemblyProduct("ValleView")]
[assembly: AssemblyDescription("Ver, anotar e imprimir fotos")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]

namespace VisorFotos
{
    static class Program
    {
        public static Icon AppIcon;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool background = args.Any(a => a.Equals("/recortes", StringComparison.OrdinalIgnoreCase));
            Log.Start(background ? "recortes" : "visor", args);
            Theme.Init();
            Settings.Load();
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("VisorFotos.app.ico"))
                    if (s != null) AppIcon = new Icon(s);
            }
            catch (Exception ex) { Log.Error("Cargar el icono", ex); }

            if (background)
            {
                SnipHost.Run(args.Any(a => a.Equals("/aviso", StringComparison.OrdinalIgnoreCase)));
                return;
            }

            // prueba: lee lo seleccionado en la ventana que esté delante (Explorador) y lo escribe en <carpeta>\explorador.txt
            string probe = Environment.GetEnvironmentVariable("VISOR_TEST_EXPLORER");
            if (!string.IsNullOrEmpty(probe)) { Tests.ProbeExplorer(probe); return; }

            // prueba: capturas de los diálogos pequeños (guardar, tecla de recorte, aviso de recorte) sin mostrarlos
            string dialogs = Environment.GetEnvironmentVariable("VISOR_TEST_DIALOGS");
            if (!string.IsNullOrEmpty(dialogs)) { Tests.Dialogs(dialogs); return; }

            // prueba: pone el gancho de teclado, lo vuelve a poner varias veces y anota el resultado (sin pulsar teclas)
            string hookTest = Environment.GetEnvironmentVariable("VISOR_TEST_HOOK");
            if (!string.IsNullOrEmpty(hookTest)) { Tests.Hook(hookTest); return; }

            int pv = Array.FindIndex(args, a => a.Equals("/vistaprevia", StringComparison.OrdinalIgnoreCase));
            if (pv >= 0)
            {
                if (pv + 1 < args.Length) QuickPreviewForm.RunStandalone(args[pv + 1]);
                return;
            }

            bool print = args.Any(a => a.Equals("/print", StringComparison.OrdinalIgnoreCase));
            if (args.Any(a => a.Equals("/install", StringComparison.OrdinalIgnoreCase)))
            {
                Installer.Install();
                return;
            }
            if (args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase)))
            {
                var r = MessageBox.Show("¿Desinstalar " + Installer.AppName + " de este equipo?\nTus fotos no se tocan.", Installer.AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes)
                {
                    Installer.Uninstall();
                    MessageBox.Show(Installer.AppName + " se ha desinstalado.", Installer.AppName);
                }
                return;
            }

            string file = args.FirstOrDefault(a => !a.StartsWith("/"));

            string testDir = Environment.GetEnvironmentVariable("VISOR_TEST");
            if (!string.IsNullOrEmpty(testDir)) { Tests.Run(testDir, file); return; }

            if (!Installer.RunningInstalled)
            {
                bool installed = Installer.IsInstalled;
                if (!installed && !Settings.GetBool("install.declined", false)) AskInstall(null, false);
                else if (installed && !Installer.InstalledIsSameBuild) AskUpdate();
            }

            // si los recortes o la vista previa están activos pero su proceso no arrancó con Windows, se arranca ahora
            if (Installer.IsInstalled && SnipHost.ShouldRun && !SnipHost.IsRunning)
            {
                Log.Warn("El proceso de recortes y vista previa no estaba en marcha; se arranca.");
                SnipHost.StartProcess(false);
            }

            var form = new MainForm();
            form.PrintOnStart = print;
            if (file != null) form.OpenFile(file);
            Application.Run(form);
        }

        public static void AskInstall(IWin32Window owner, bool fromMenu)
        {
            var r = MessageBox.Show(owner,
                "¿Quieres instalar " + Installer.AppName + " en este equipo?\n\n" +
                "• Aparecerá en el menú Inicio y en el escritorio.\n" +
                "• Saldrá en «Abrir con» de tus fotos y en el menú «Imprimir con " + Installer.AppName + "».\n" +
                "• No necesita permisos de administrador y se puede desinstalar desde Configuración › Aplicaciones.",
                Installer.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes)
            {
                if (!fromMenu) { Settings.SetBool("install.declined", true); Settings.Save(); }
                return;
            }
            try { Installer.Install(); }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "No se pudo instalar:\n" + ex.Message, Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var r2 = MessageBox.Show(owner,
                "¡Instalado!\n\n¿Quieres que las fotos se abran siempre con " + Installer.AppName + "?\n" +
                "Se abrirá la configuración de Windows: elige «" + Installer.AppName + "» para .jpg, .png y los demás formatos.",
                Installer.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r2 == DialogResult.Yes) Installer.OpenDefaultApps();
        }

        static void AskUpdate()
        {
            var r = MessageBox.Show("Ya tienes instalado " + Installer.AppName + ". ¿Quieres actualizarlo con esta versión?",
                Installer.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            try { Installer.Install(); MessageBox.Show("Actualizado.", Installer.AppName); }
            catch (Exception ex) { MessageBox.Show("No se pudo actualizar (¿está abierto?):\n" + ex.Message, Installer.AppName); }
        }
    }

    // Capturas automáticas para comprobar la interfaz sin intervención
    static class Tests
    {
        static void Shot(Control c, string path)
        {
            using (var bmp = new Bitmap(c.Width, c.Height))
            {
                c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
                bmp.Save(path, ImageFormat.Png);
            }
        }

        public static void Run(string dir, string file)
        {
            Directory.CreateDirectory(dir);
            var form = new MainForm();
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(40, 40, Theme.S(1280), Theme.S(800));
            if (file != null) form.OpenFile(file);
            var timer = new Timer { Interval = 900 };
            int step = 0;
            PrintForm pf = null;
            timer.Tick += (s, e) =>
            {
                try
                {
                    step++;
                    if (step == 1) { form.Canvas.ForceShowOverlays = true; form.Canvas.Invalidate(); }
                    else if (step == 2) { Shot(form, Path.Combine(dir, "1-main.png")); AddDemoAnnots(form.Canvas); }
                    else if (step == 3) { Shot(form, Path.Combine(dir, "2-annots.png")); form.SetView(ViewMode.Studio); }
                    else if (step == 4) { Shot(form, Path.Combine(dir, "2b-estudio.png")); form.SetView(ViewMode.Immersive); }
                    else if (step == 5) { Shot(form, Path.Combine(dir, "2c-inmersiva.png")); form.TestOpenAnnotate(); form.Canvas.Invalidate(); }
                    else if (step == 6)
                    {
                        Shot(form, Path.Combine(dir, "2d-inmersiva-anotar.png"));
                        form.SetView(ViewMode.Basic);
                        form.Canvas.ForceShowOverlays = false;
                        // girar, guardar y volver a abrir
                        form.Canvas.Rotate(true);
                        string saved = Path.Combine(dir, "guardada.jpg");
                        using (var flat = Annot.Flatten(form.Canvas.Image, form.Canvas.Annots)) ImageIO.Save(flat, null, saved);
                        var back = ImageIO.Load(saved);
                        File.WriteAllText(Path.Combine(dir, "guardado.txt"), "girada+guardada: " + back.Bitmap.Width + "x" + back.Bitmap.Height);
                        using (var sm = new Bitmap(back.Bitmap, back.Bitmap.Width / 6, back.Bitmap.Height / 6)) sm.Save(Path.Combine(dir, "guardada-mini.png"), ImageFormat.Png);
                        back.Bitmap.Dispose();
                        form.Canvas.Rotate(false);
                        form.Canvas.ZoomAt(2f, new PointF(form.Canvas.Width / 2f, form.Canvas.Height / 2f));
                    }
                    else if (step == 7)
                    {
                        Shot(form, Path.Combine(dir, "3-zoom.png"));
                        form.Canvas.Fit();
                        pf = new PrintForm(form.Canvas.Image, form.Canvas.Annots, "prueba.jpg");
                        pf.StartPosition = FormStartPosition.Manual;
                        pf.Location = new Point(60, 60);
                        pf.Show(form);
                    }
                    else if (step == 8)
                    {
                        Shot(pf, Path.Combine(dir, "4-print.png"));
                        using (var p = pf.RenderPreviewPage(4f)) p.Save(Path.Combine(dir, "5-page.png"), ImageFormat.Png);
                        pf.TestSetup(5, 0, 0, true); // 10x15 arriba a la izquierda con marcas
                    }
                    else if (step == 9)
                    {
                        Shot(pf, Path.Combine(dir, "6-print-10x15.png"));
                        using (var p = pf.RenderPreviewPage(4f)) p.Save(Path.Combine(dir, "7-page-10x15.png"), ImageFormat.Png);
                        if (Environment.GetEnvironmentVariable("VISOR_TEST_PDF") == "1")
                        {
                            pf.TestSetup(5, 2, 2, true); // abajo a la derecha
                            pf.TestPrintPdf(Path.Combine(dir, "9-impresion.pdf"));
                        }
                        pf.Close();
                        var cf = new CropForm(form.Canvas.Image, new Rectangle(0, 0, form.Canvas.Image.Width, form.Canvas.Image.Height), 1.5f);
                        cf.StartPosition = FormStartPosition.Manual; cf.Location = new Point(80, 80);
                        cf.Show(form);
                        pfCrop = cf;
                    }
                    else if (step == 10)
                    {
                        Shot(pfCrop, Path.Combine(dir, "8-crop.png"));
                        pfCrop.Close();
                        form.Canvas.Dirty = false;
                        timer.Stop();
                        form.Close();
                    }
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString());
                    timer.Stop();
                    form.Canvas.Dirty = false;
                    form.Close();
                }
            };
            form.Shown += (s, e) => timer.Start();
            Application.Run(form);
        }

        static CropForm pfCrop;

        public static void Dialogs(string dir)
        {
            Directory.CreateDirectory(dir);
            var forms = new Form[] {
                new Choice("Guardar", "Los cambios (anotaciones y giros) se guardarán dentro de la foto.\n\n" +
                    "«Guardar copia» deja intacto el original. «Sobrescribir» reemplaza «IMG_2041.jpg» y no se puede deshacer.",
                    new[] { "Guardar copia…", "Sobrescribir", "Cancelar" }, 0),
                KeyRecordForm.ForTest(true),
                KeyRecordForm.ForTest(false)
            };
            string[] names = { "dlg-guardar.png", "dlg-bienvenida.png", "dlg-tecla.png" };
            for (int i = 0; i < forms.Length; i++)
            {
                // se muestran fuera de la pantalla para que se creen sus controles
                forms[i].StartPosition = FormStartPosition.Manual;
                forms[i].Location = new Point(-5000, -5000);
                forms[i].ShowInTaskbar = false;
                forms[i].Show();
                Application.DoEvents();
                try { Shot(forms[i], Path.Combine(dir, names[i])); }
                catch (Exception ex) { File.AppendAllText(Path.Combine(dir, "error.txt"), names[i] + ": " + ex + "\r\n"); }
                forms[i].Dispose();
            }
            using (var bmp = new Bitmap(900, 500))
            {
                using (var g = Graphics.FromImage(bmp)) g.Clear(Color.SteelBlue);
                foreach (var copied in new[] { true, false })
                    using (var t = new SnipToast(bmp, @"C:\x.png", true, copied))
                    {
                        try { Shot(t, Path.Combine(dir, copied ? "aviso-copiado.png" : "aviso-no-copiado.png")); }
                        catch (Exception ex) { File.AppendAllText(Path.Combine(dir, "error.txt"), "aviso: " + ex + "\r\n"); }
                    }
            }
        }

        public static void Hook(string dir)
        {
            Directory.CreateDirectory(dir);
            var sb = new System.Text.StringBuilder();
            var ui = new Control();
            ui.CreateControl();
            var h = new KeyHook(ui);
            h.Start();
            sb.AppendLine("inicio: " + h.Installed + " error " + h.LastError);
            for (int i = 1; i <= 3; i++)
            {
                h.Installed = false;
                h.Rehook();
                for (int w = 0; w < 50 && !h.Installed; w++) System.Threading.Thread.Sleep(20);
                sb.AppendLine("renovado " + i + ": " + h.Installed + " error " + h.LastError);
            }
            sb.AppendLine("pulsación más lenta: " + h.TakeSlowestMs().ToString("0.000") + " ms");
            h.Stop();
            File.WriteAllText(Path.Combine(dir, "gancho.txt"), sb.ToString());
        }

        public static void ProbeExplorer(string dir)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                // la ventana del Explorador más reciente, sin traerla delante
                IntPtr fg = W.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "CabinetWClass", null);
                IntPtr fo = W.FocusOf(fg, false);
                sb.AppendLine("ventana: " + W.ClassOf(fg) + "  lista con foco: " + ExplorerView.ListHasFocus(fg));
                sb.AppendLine("foco: " + W.ClassOf(fo) + " < " + W.ClassOf(W.GetParent(fo)) + " < " + W.ClassOf(W.GetParent(W.GetParent(fo))));
                var v = ExplorerView.From(fg);
                if (v == null) sb.AppendLine("sin vista");
                else
                {
                    sb.AppendLine("seleccionados: " + v.Selected.Count);
                    foreach (var s in v.Selected) sb.AppendLine("  " + s);
                    sb.AppendLine("en la carpeta: " + v.All.Count + "  primero: " + (v.All.Count > 0 ? v.All[0] : ""));
                    v.Dispose();
                }
            }
            catch (Exception ex) { sb.AppendLine(ex.ToString()); }
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "explorador.txt"), sb.ToString());
        }

        static void AddDemoAnnots(ImageCanvas c)
        {
            if (c.Image == null) return;
            float w = c.Image.Width, h = c.Image.Height, sw = Math.Max(w, h) / 250f;
            var stroke = new StrokeAnnot { Color = Color.FromArgb(255, 214, 0), Highlighter = true, Width = sw * 5 };
            for (int i = 0; i <= 20; i++) stroke.Points.Add(new PointF(w * 0.1f + i * w * 0.02f, h * 0.15f + (float)Math.Sin(i / 3.0) * h * 0.02f));
            c.Annots.Add(stroke);
            c.Annots.Add(new ShapeAnnot { Kind = Tool.Arrow, P1 = new PointF(w * 0.2f, h * 0.8f), P2 = new PointF(w * 0.45f, h * 0.55f), Color = Color.FromArgb(232, 17, 35), Width = sw });
            c.Annots.Add(new ShapeAnnot { Kind = Tool.Rect, P1 = new PointF(w * 0.5f, h * 0.3f), P2 = new PointF(w * 0.8f, h * 0.6f), Color = Color.FromArgb(0, 120, 215), Width = sw });
            c.Annots.Add(new ShapeAnnot { Kind = Tool.Ellipse, P1 = new PointF(w * 0.6f, h * 0.65f), P2 = new PointF(w * 0.9f, h * 0.9f), Color = Color.White, Width = sw });
            c.Annots.Add(new TextAnnot { Pos = new PointF(w * 0.08f, h * 0.85f), Text = "¡Mira aquí!", Size = h / 14f, Color = Color.White, Width = 1 });
            c.Dirty = true;
            c.Invalidate();
        }
    }
}
