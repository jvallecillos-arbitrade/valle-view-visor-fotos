using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("ValleView")]
[assembly: AssemblyProduct("ValleView")]
[assembly: AssemblyDescription("Ver, anotar e imprimir fotos")]
[assembly: AssemblyVersion("1.7.4.0")]
[assembly: AssemblyFileVersion("1.7.4.0")]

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
            Installer.CleanAside();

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

            // prueba: lee <carpeta>\release.json (si está), consulta GitHub, descarga sin instalar y captura la ventana con una versión disponible
            string updTest = Environment.GetEnvironmentVariable("VISOR_TEST_UPDATE");
            if (!string.IsNullOrEmpty(updTest)) { Tests.Update(updTest); return; }

            // prueba: pantalla de recorte (con lupa y última zona) sobre la foto dada, cuenta atrás y limpieza de recortes antiguos
            string snipTest = Environment.GetEnvironmentVariable("VISOR_TEST_SNIP");
            if (!string.IsNullOrEmpty(snipTest)) { Tests.Snip(snipTest, args.FirstOrDefault(a => !a.StartsWith("/"))); return; }

            int pv = Array.FindIndex(args, a => a.Equals("/vistaprevia", StringComparison.OrdinalIgnoreCase));
            if (pv >= 0)
            {
                if (pv + 1 < args.Length) QuickPreviewForm.RunStandalone(args[pv + 1]);
                return;
            }

            bool print = args.Any(a => a.Equals("/print", StringComparison.OrdinalIgnoreCase));
            if (args.Any(a => a.Equals("/install", StringComparison.OrdinalIgnoreCase)))
            {
                try { Installer.Install(); }
                catch (Exception ex)
                {
                    Log.Error("Instalar", ex);
                    MessageBox.Show("No se pudo instalar " + Installer.AppName + ":\n" + ex.Message, Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                // tras una actualización desde la propia app: se enseñan las novedades
                if (args.Any(a => a.Equals("/novedades", StringComparison.OrdinalIgnoreCase))) AboutForm.ShowIfJustUpdated(null);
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
            string editDir = Environment.GetEnvironmentVariable("VISOR_TEST_EDIT");
            if (!string.IsNullOrEmpty(editDir)) { Tests.Edit(editDir, file); return; }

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
                        // varias por hoja: carné (las que quepan) y 4 por hoja
                        var info = new System.Text.StringBuilder();
                        pf.TestLayout(0, 3, true);
                        Shot(pf, Path.Combine(dir, "6b-print-carne.png"));
                        using (var p = pf.RenderPreviewPage(4f)) p.Save(Path.Combine(dir, "7b-page-carne.png"), ImageFormat.Png);
                        info.AppendLine("carné: " + pf.LayoutInfo);
                        pf.TestLayout(4, 3, false);
                        Shot(pf, Path.Combine(dir, "6c-print-4.png"));
                        using (var p = pf.RenderPreviewPage(4f)) p.Save(Path.Combine(dir, "7c-page-4.png"), ImageFormat.Png);
                        info.AppendLine("4: " + pf.LayoutInfo);
                        pf.TestLayout(6, 3, true);
                        using (var p = pf.RenderPreviewPage(4f)) p.Save(Path.Combine(dir, "7d-page-6.png"), ImageFormat.Png);
                        info.AppendLine("6: " + pf.LayoutInfo);
                        if (Environment.GetEnvironmentVariable("VISOR_TEST_PDF") == "1")
                            pf.TestPrintPdf(Path.Combine(dir, "9b-varias.pdf"));
                        File.WriteAllText(Path.Combine(dir, "varias.txt"), info.ToString());
                        pf.TestLayout(-1, 5, true); // vuelve a una por hoja
                        pf.TestScrollEnd();
                        Shot(pf, Path.Combine(dir, "6d-print-abajo.png"));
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

        // prueba de las herramientas de edición: recorte con enderezado, voltear, ajustes, curvas, tapar, tamaño y mejora
        public static void Edit(string dir, string file)
        {
            Directory.CreateDirectory(dir);
            var form = new MainForm();
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(40, 40, Theme.S(1280), Theme.S(820));
            if (file != null) form.OpenFile(file);
            var c = form.Canvas;
            var log = new System.Text.StringBuilder();
            Func<string> dims = () => c.Image.Width + "x" + c.Image.Height;
            var timer = new Timer { Interval = 700 };
            int step = 0;
            ResizeForm rf = null;
            timer.Tick += (s, e) =>
            {
                try
                {
                    step++;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    if (step == 1) { log.AppendLine("original: " + dims()); Shot(form, Path.Combine(dir, "e1-basica.png")); AddDemoAnnots(c); c.BeginCrop(); }
                    else if (step == 2)
                    {
                        c.SetCropAspect(4f / 3f); c.SetCropAngle(6f);
                        var sr = c.TestCropScreen; var r0 = c.TestCropRect;
                        // estirar la esquina de abajo a la derecha hacia dentro y luego mover el recorte arriba a la izquierda
                        var br = new Point((int)sr.Right, (int)sr.Bottom);
                        c.TestMouse(0, br); c.TestMouse(1, new Point(br.X - 160, br.Y - 20)); c.TestMouse(2, new Point(br.X - 160, br.Y - 20));
                        var r1 = c.TestCropRect;
                        var inside = new Point((int)(sr.X + 60), (int)(sr.Y + 60));
                        c.TestMouse(0, inside); c.TestMouse(1, new Point(inside.X - 400, inside.Y - 400)); c.TestMouse(2, new Point(inside.X - 400, inside.Y - 400));
                        var r2 = c.TestCropRect;
                        log.AppendLine("recorte 4:3 a 6°: " + r0 + " → esquina: " + r1 + " (proporción " + (r1.Width / r1.Height).ToString("0.000") + ") → movido: " + r2);
                    }
                    else if (step == 3) { Shot(form, Path.Combine(dir, "e2-recorte.png")); sw.Restart(); c.ApplyCrop(); log.AppendLine("recortada: " + dims() + " en " + sw.ElapsedMilliseconds + " ms"); }
                    else if (step == 4)
                    {
                        Shot(form, Path.Combine(dir, "e3-recortada.png"));
                        c.Undo(); log.AppendLine("deshacer: " + dims());
                        c.Redo(); log.AppendLine("rehacer: " + dims());
                        c.Flip(true); log.AppendLine("volteada: " + dims() + ", deshacer posible: " + c.CanUndo);
                    }
                    else if (step == 5)
                    {
                        Shot(form, Path.Combine(dir, "e3b-volteada.png"));
                        c.Undo();
                        form.SetView(ViewMode.Studio);
                        log.AppendLine("vista estudio abre en Editar: " + form.TestSideEditing);
                        form.TestEditTab(0);
                    }
                    else if (step == 6)
                    {
                        Shot(form, Path.Combine(dir, "e4-editar.png"));
                        // con el ratón (simulado dentro del proceso): exposición y saturación, y un punto en la curva
                        var es = form.TestEditSide;
                        form.TestEditTab(560); es.Refresh();
                        es.TestSlide(0, 0.65f); es.TestSlide(4, 0.6f);
                        form.TestEditTab(5000); es.Refresh();
                        es.TestCurvePoint(128, 128, 150);
                        var ta = es.TestAdjust;
                        log.AppendLine("con el ratón: exposición " + ta.Exposure + ", saturación " + ta.Saturation + ", puntos de la curva " + ta.Curves[0].Count +
                            " (medio en " + ta.Curves[0][1] + "), pendiente: " + c.HasPendingAdjust);
                        Shot(form, Path.Combine(dir, "e4b-raton.png"));
                        c.DiscardAdjust();
                        var a = new Adjust { Exposure = 25, Contrast = 20, Shadows = 30, Saturation = 15, Temperature = 20, Sharpness = 30, Filter = 1 };
                        a.Curves[0] = new List<PointF> { new PointF(0, 0), new PointF(70, 55), new PointF(185, 205), new PointF(255, 255) };
                        a.Black = 8; a.Gamma = 1.1f;
                        sw.Restart(); c.SetPendingAdjust(a); c.Refresh(); log.AppendLine("vista previa: " + sw.ElapsedMilliseconds + " ms");
                        form.TestEditTab(0);
                    }
                    else if (step == 7) { Shot(form, Path.Combine(dir, "e5-ajustes.png")); form.TestEditTab(560); }
                    else if (step == 8) { Shot(form, Path.Combine(dir, "e6-filtros.png")); form.TestEditTab(5000); }
                    else if (step == 9)
                    {
                        Shot(form, Path.Combine(dir, "e7-curvas.png"));
                        sw.Restart(); c.CommitAdjust(); log.AppendLine("ajustes aplicados: " + dims() + " en " + sw.ElapsedMilliseconds + " ms, pendientes: " + c.HasPendingAdjust);
                        int w = c.Image.Width, h = c.Image.Height;
                        c.ReplaceImage(ImageOps.Redact(c.Image, new Rectangle(w / 8, h / 6, w / 4, h / 5), false), null, 1f, false);
                        c.ReplaceImage(ImageOps.Redact(c.Image, new Rectangle(w * 5 / 8, h / 2, w / 4, h / 5), true), null, 1f, false);
                    }
                    else if (step == 10)
                    {
                        Shot(form, Path.Combine(dir, "e8-tapado.png"));
                        rf = new ResizeForm(c.Image.Width, c.Image.Height);
                        rf.StartPosition = FormStartPosition.Manual; rf.Location = new Point(120, 120);
                        rf.Show(form);
                    }
                    else if (step == 11)
                    {
                        Shot(rf, Path.Combine(dir, "e9-tamano.png"));
                        rf.Close();
                        sw.Restart(); c.ResizeTo(c.Image.Width / 2, c.Image.Height / 2); log.AppendLine("mitad: " + dims() + " en " + sw.ElapsedMilliseconds + " ms, anotaciones: " + c.Annots.Count);
                        form.SetView(ViewMode.Basic);
                        int n = 0; while (c.CanUndo && n < 30) { c.Undo(); n++; }
                        log.AppendLine("deshecho todo (" + n + " pasos): " + dims() + ", anotaciones: " + c.Annots.Count);
                        sw.Restart(); c.AutoEnhanceNow(); log.AppendLine("mejora automática en " + sw.ElapsedMilliseconds + " ms");
                    }
                    else if (step == 12)
                    {
                        Shot(form, Path.Combine(dir, "e10-mejora.png"));
                        c.Undo();
                        form.SetView(ViewMode.Immersive);
                        c.BeginCrop();
                    }
                    else if (step == 13)
                    {
                        Shot(form, Path.Combine(dir, "e11-inmersiva-recorte.png"));
                        // los botones de la barra de recorte, pulsados con el ratón (repintando entre pulsar y soltar)
                        var bar = form.TestCropBar;
                        bool hit = bar.TestClick("1:1");
                        var cr = c.TestCropRect;
                        log.AppendLine("barra de recorte, 1:1: pulsado " + hit + ", proporción " + (cr.Width / cr.Height).ToString("0.000"));
                        bar.TestClick("Cancelar");
                        log.AppendLine("barra de recorte, Cancelar: recortando " + c.CropActive);
                        if (c.CropActive) c.CancelCrop();
                        File.WriteAllText(Path.Combine(dir, "edicion.txt"), log.ToString());
                        c.Dirty = false;
                        timer.Stop();
                        form.Close();
                    }
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(dir, "error.txt"), ex + "\n\n" + log);
                    timer.Stop();
                    c.Dirty = false; c.DiscardAdjust();
                    form.Close();
                }
            };
            form.Shown += (s, e) => timer.Start();
            Application.Run(form);
        }

        public static void Dialogs(string dir)
        {
            Directory.CreateDirectory(dir);
            var forms = new Form[] {
                new Choice("Guardar", "Los cambios (anotaciones y giros) se guardarán dentro de la foto.\n\n" +
                    "«Guardar copia» deja intacto el original. «Sobrescribir» reemplaza «IMG_2041.jpg» y no se puede deshacer.",
                    new[] { "Guardar copia…", "Sobrescribir", "Cancelar" }, 0),
                KeyRecordForm.ForTest(true),
                KeyRecordForm.ForTest(false),
                new AboutForm(null),
                new AboutForm("1.2.0")
            };
            string[] names = { "dlg-guardar.png", "dlg-bienvenida.png", "dlg-tecla.png", "dlg-acerca.png", "dlg-novedades.png" };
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

        public static void Snip(string dir, string photo)
        {
            Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder();
            try
            {
                // una «pantalla» falsa hecha con la foto, fuera de la pantalla de verdad
                var vs = new Rectangle(-6000, -6000, 1600, 900);
                using (var shot = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppPArgb))
                {
                    using (var g = Graphics.FromImage(shot))
                    {
                        g.Clear(Color.DimGray);
                        if (photo != null) using (var img = ImageIO.Load(photo).Bitmap) g.DrawImage(img, new Rectangle(0, 0, vs.Width, vs.Height));
                    }
                    var mons = new List<Rectangle> { vs };
                    var wins = new List<Rectangle> { new Rectangle(vs.X + 200, vs.Y + 150, 700, 450) };
                    var tests = new[] {
                        new { Name = "recorte-lupa.png", Mouse = new Point(520, 330), From = (Point?)null, Last = new Rectangle(vs.X + 900, vs.Y + 500, 400, 250) },
                        new { Name = "recorte-arrastre.png", Mouse = new Point(1500, 840), From = (Point?)new Point(1100, 560), Last = Rectangle.Empty }
                    };
                    foreach (var t in tests)
                    {
                        var last = t.Last;
                        if (!last.IsEmpty) last.Offset(-vs.X, -vs.Y);
                        using (var ov = new SnipOverlay(shot, vs, wins, mons, last, true))
                        {
                            ov.TestOnly = true;
                            ov.Show();
                            ov.TestMouse(t.Mouse, t.From);
                            Application.DoEvents();
                            Shot(ov, Path.Combine(dir, t.Name));
                            ov.Close();
                        }
                    }
                }
                using (var c = new SnipCountdown(3))
                {
                    c.Location = new Point(-5000, -5000);
                    c.Show();
                    Application.DoEvents();
                    Shot(c, Path.Combine(dir, "cuenta-atras.png"));
                }

                // limpieza: dos recortes viejos, uno nuevo y un archivo ajeno; solo deben irse los dos viejos
                string folder = Path.Combine(dir, "recortes");
                Directory.CreateDirectory(folder);
                foreach (var n in new[] { "Recorte 2020-01-01 10.00.00.png", "Recorte 2020-01-02 10.00.00.png", "Recorte hoy.png", "Mi foto.png" })
                {
                    string p = Path.Combine(folder, n);
                    File.WriteAllBytes(p, new byte[] { 1, 2, 3 });
                    if (n.Contains("2020") || n.StartsWith("Mi")) File.SetLastWriteTime(p, new DateTime(2020, 1, 1));
                }
                int gone = SnipHost.CleanFolder(folder, 30);
                log.AppendLine("a la papelera: " + gone);
                foreach (var f in Directory.GetFiles(folder)) log.AppendLine("queda: " + Path.GetFileName(f));
                log.AppendLine("tecla con retardo: " + SnipHost.DelayedKey(SnipKey.PrintScreen).Display());

                // carpeta en la que no se puede escribir (como Imágenes con el acceso controlado a carpetas): va a la de reserva
                string oldFolder = Settings.Get("snip.folder", ""), oldSave = Settings.Get("snip.save", "1");
                string file = Path.Combine(dir, "no-es-carpeta");
                File.WriteAllText(file, "x");
                Settings.Set("snip.folder", Path.Combine(file, "Recortes"));
                Settings.Set("snip.save", "1");
                SnipHost.fallbackForTest = Path.Combine(dir, "reserva");
                using (var bmp = new Bitmap(200, 120))
                {
                    using (var g = Graphics.FromImage(bmp)) g.Clear(Color.IndianRed);
                    for (int i = 1; i <= 2; i++)
                    {
                        bool saved; string problem;
                        var t0 = DateTime.Now;
                        string p = SnipHost.SaveSnipFile(bmp, out saved, out problem);
                        log.AppendLine("reserva " + i + ": guardado=" + saved + " ruta=" + p + " existe=" + (p != null && File.Exists(p)) +
                                       " problema=" + problem + " carpeta activa=" + SnipHost.ActiveFolder + " (" + (int)(DateTime.Now - t0).TotalMilliseconds + " ms)");
                        if (i == 1)
                        {
                            using (var t = new SnipToast(bmp, p, saved, true, problem))
                                Shot(t, Path.Combine(dir, "aviso-otra-carpeta.png"));
                            using (var t = new SnipToast(bmp, @"C:\Users\jvallecillos\Recortes\Recorte 2026-12-14 09.10.28.png", true, true,
                                       "Seguridad de Windows no deja guardar en Imágenes\\Recortes"))
                                Shot(t, Path.Combine(dir, "aviso-acceso-controlado.png"));
                        }
                    }
                }
                log.AppendLine("acceso controlado a carpetas en este equipo: " + SnipHost.ControlledFolderAccessOn());

                // aviso casi fuera de la pantalla (como en un equipo con otra escala): debe volver a la esquina
                using (var bmp = new Bitmap(300, 160))
                using (var t = new SnipToast(bmp, null, true, true))
                {
                    var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                    t.StartPosition = FormStartPosition.Manual;
                    t.Location = new Point(wa.Right - 20, wa.Bottom - t.Height - 16);
                    t.Show();
                    Application.DoEvents();
                    var before = t.Bounds;
                    string moved = Native.PlaceBottomRight(t.Handle, 16);
                    string again = Native.PlaceBottomRight(t.Handle, 16);
                    var after = t.Bounds;
                    log.AppendLine("aviso fuera: " + before + " -> " + after + " dentro=" + wa.Contains(after) + " | " + moved + " | segunda vez: " + (again ?? "no se mueve"));
                    t.Close();
                }
                SnipHost.fallbackForTest = null;
                Settings.Set("snip.folder", oldFolder);
                Settings.Set("snip.save", oldSave);
            }
            catch (Exception ex) { log.AppendLine(ex.ToString()); }
            File.WriteAllText(Path.Combine(dir, "recortes.txt"), log.ToString());
        }

        public static void Update(string dir)
        {
            Directory.CreateDirectory(dir);
            var sb = new System.Text.StringBuilder();
            Updater.Info sample = null;
            try
            {
                string json = Path.Combine(dir, "release.json");
                if (File.Exists(json))
                {
                    sample = Updater.Parse(File.ReadAllText(json));
                    sb.AppendLine("json: " + sample.Version + " | " + sample.Title + " | " + sample.ExeUrl + " | " + sample.Size + " bytes");
                }
            }
            catch (Exception ex) { sb.AppendLine("json: " + ex.Message); }
            try
            {
                var live = Updater.Latest();
                sb.AppendLine("GitHub: " + live.Version + " | " + live.ExeUrl);
                sb.AppendLine("más nueva que esta: " + Updater.IsNewer(live.Version, Log.Version));
                if (live.ExeUrl != null)
                {
                    string f = Updater.Download(live, null);
                    sb.AppendLine("descargada y comprobada: " + f + " (" + new FileInfo(f).Length + " bytes)");
                    File.Delete(f);
                }
            }
            catch (Exception ex) { sb.AppendLine("GitHub: " + ex.GetType().Name + ": " + ex.Message); }
            if (sample != null)
            {
                // la ventana como si esa versión fuera nueva
                sample.Version = "9.9.0";
                var f = new AboutForm(null, sample, false);
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-5000, -5000);
                f.Show();
                Application.DoEvents();
                Shot(f, Path.Combine(dir, "acerca-disponible.png"));
                f.Close();
            }
            File.WriteAllText(Path.Combine(dir, "actualizacion.txt"), sb.ToString());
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
