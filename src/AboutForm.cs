using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VisorFotos
{
    // Novedades de cada versión, de la más reciente a la más antigua.
    // Al publicar una versión nueva, se añade aquí arriba (y se sube AssemblyVersion en Program.cs).
    static class Changelog
    {
        public class Entry
        {
            public string Version, Date, Title;
            public string[] Items;
        }

        public static readonly Entry[] All = {
            new Entry { Version = "1.4.0", Date = "2 de diciembre de 2026", Title = "Opciones de recortes", Items = new[] {
                "Ctrl + la tecla de recorte recorta dentro de 3 segundos, para capturar menús desplegables. Desde el icono junto al reloj, también con 5 segundos.",
                "Repetir la última zona: R al elegir la zona, o desde el icono junto al reloj.",
                "Lupa junto al cursor con las coordenadas y el color del píxel. L la oculta y las flechas mueven el cursor un píxel.",
                "Se puede elegir la carpeta de los recortes, no guardarlos (solo se copian) o mandar a la papelera los de más de 7, 30 o 90 días.",
                "Esta ventana, con la versión instalada y las novedades."
            } },
            new Entry { Version = "1.3.0", Date = "2 de diciembre de 2026", Title = "PSD, registro de errores y mejoras", Items = new[] {
                "La vista previa enseña los PSD de Photoshop y los archivos de Illustrator a tamaño completo.",
                "La vista previa se cierra al hacer clic en otra ventana, y avisa si QuickLook está abierto.",
                "Registro de errores en %APPDATA%\\ValleView\\registro.txt para saber qué ha fallado.",
                "El aviso del recorte dice si no se pudo copiar o guardar, y permite reintentar.",
                "La primera vez, Impr Pant ya viene elegida como tecla de recorte.",
                "Guardar pregunta con botones claros: «Guardar copia», «Sobrescribir» o «Cancelar».",
                "Impresión: los botones quedan siempre a la vista y desaparecen los papeles sin nombre."
            } },
            new Entry { Version = "1.2.0", Date = "1 de diciembre de 2026", Title = "Vista previa con Espacio", Items = new[] {
                "Marca un archivo en el Explorador o en el escritorio y pulsa Espacio: fotos, vídeo, audio, PDF, Word, Excel, PowerPoint, texto y ZIP.",
                "← → cambian de archivo, Intro lo abre, y Espacio o Esc cierran."
            } },
            new Entry { Version = "1.1.0", Date = "1 de diciembre de 2026", Title = "Recortes de pantalla", Items = new[] {
                "Impr Pant oscurece la pantalla para recortar una zona, una ventana o la pantalla entera.",
                "El recorte se copia al portapapeles y se guarda; el aviso de abajo lo abre en ValleView para anotarlo."
            } },
            new Entry { Version = "1.0.0", Date = "29 de noviembre de 2026", Title = "Primera versión", Items = new[] {
                "Visor con zoom, giro, pantalla completa y tres vistas: básica, estudio e inmersiva.",
                "Anotaciones: lápiz, resaltador, líneas, flechas, formas y texto, con deshacer.",
                "Impresión con recorte, tamaño exacto en cm y posición en el papel."
            } }
        };
    }

    // Acerca de ValleView: versión de este programa, versión instalada y novedades
    class AboutForm : Form
    {
        public const string ReleasesUrl = "https://github.com/jvallecillos-arbitrade/valle-view-visor-fotos/releases";

        public static void ShowFor(IWin32Window owner) { ShowFor(owner, null); }

        static void ShowFor(IWin32Window owner, string updatedFrom)
        {
            using (var f = new AboutForm(updatedFrom))
            {
                if (owner != null) f.ShowDialog(owner); else f.ShowDialog();
            }
        }

        // tras actualizar, la primera ventana que se abre enseña las novedades (una sola vez)
        public static void ShowIfJustUpdated(IWin32Window owner)
        {
            Settings.Load();
            string to = Settings.Get("update.to", ""), from = Settings.Get("update.from", "");
            if (to == "" || to != Log.Version) return;
            ClearPending();
            Log.Info("Se enseñan las novedades de la " + to + " (antes: " + from + ").");
            ShowFor(owner, from);
        }

        static void ClearPending()
        {
            Settings.Set("update.to", "");
            Settings.Set("update.from", "");
            Settings.Save();
        }

        // la versión del ValleView instalado en este equipo (vacía si no está instalado)
        public static string InstalledVersion
        {
            get
            {
                try
                {
                    if (!File.Exists(Installer.InstalledExe)) return "";
                    var v = FileVersionInfo.GetVersionInfo(Installer.InstalledExe);
                    return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
                }
                catch { return ""; }
            }
        }

        internal AboutForm(string updatedFrom)
        {
            Text = updatedFrom != null ? Installer.AppName + " · Novedades" : "Acerca de " + Installer.AppName;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.UI;
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            ClientSize = new Size(Theme.S(580), Theme.S(620));
            int pad = Theme.S(24), W = ClientSize.Width - pad * 2;

            // --- cabecera ---
            var logo = new PictureBox
            {
                Location = new Point(pad, pad), Size = new Size(Theme.S(48), Theme.S(48)),
                SizeMode = PictureBoxSizeMode.Zoom
            };
            logo.Image = AppLogo(Theme.S(48));
            Controls.Add(logo);
            int tx = pad + Theme.S(64);
            Controls.Add(new Label
            {
                Text = Installer.AppName, Font = new Font("Segoe UI Semibold", 16f), AutoSize = true,
                Location = new Point(tx, pad - Theme.S(6))
            });
            string mine = Log.Version, inst = InstalledVersion;
            Controls.Add(new Label
            {
                Text = "Ver, anotar e imprimir fotos, recortes de pantalla y vista previa con Espacio.",
                ForeColor = Theme.TextDim, AutoSize = true, Location = new Point(tx, pad + Theme.S(28))
            });

            // --- versiones ---
            int y = pad + Theme.S(66);
            var box = new Panel { Location = new Point(pad, y), Size = new Size(W, Theme.S(64)), BackColor = Theme.Panel };
            Controls.Add(box);
            string line1, line2;
            Color c2 = Theme.TextDim;
            if (updatedFrom != null)
            {
                line1 = "¡Actualizado a la " + mine + "!";
                line2 = (updatedFrom != "" ? "Antes tenías la " + updatedFrom + ". " : "") + "Esto es lo nuevo:";
                c2 = Theme.Accent;
            }
            else if (inst == "")
            {
                line1 = "Versión " + mine;
                line2 = "No está instalada en este equipo.";
            }
            else if (inst == mine)
            {
                line1 = "Versión instalada: " + inst;
                line2 = Installer.RunningInstalled ? "Es la que estás usando." : "Este archivo es la misma versión.";
            }
            else
            {
                line1 = "Versión instalada: " + inst;
                line2 = "Este archivo es la " + mine + (Newer(mine, inst) ? ": más nueva que la instalada." : ": más antigua que la instalada.");
                c2 = Theme.Warn;
            }
            box.Controls.Add(new Label { Text = line1, Font = Theme.UITitle ?? Theme.UIBold, AutoSize = true, Location = new Point(Theme.S(14), Theme.S(10)) });
            box.Controls.Add(new Label { Text = line2, ForeColor = c2, AutoSize = true, Location = new Point(Theme.S(14), Theme.S(36)) });
            if (updatedFrom == null && inst != "" && inst != mine && Newer(mine, inst))
            {
                var upd = Theme.MakeButton("Actualizar", true);
                upd.SetBounds(W - Theme.S(14) - Theme.S(110), Theme.S(15), Theme.S(110), Theme.S(34));
                upd.Click += (s, e) =>
                {
                    try
                    {
                        Installer.Install();
                        ClearPending(); // las novedades ya están a la vista en esta ventana
                        MessageBox.Show(this, "Actualizado a la " + mine + ".", Installer.AppName);
                        Close();
                    }
                    catch (Exception ex) { MessageBox.Show(this, "No se pudo actualizar (¿está abierto?):\n" + ex.Message, Installer.AppName); }
                };
                box.Controls.Add(upd);
            }
            y += box.Height + Theme.S(20);

            // --- novedades ---
            Controls.Add(new Label { Text = "Novedades", Font = Theme.UITitle ?? Theme.UIBold, AutoSize = true, Location = new Point(pad, y) });
            y += Theme.S(30);
            int bottom = ClientSize.Height - pad - Theme.S(34) - Theme.S(16);
            var list = new Panel
            {
                Location = new Point(pad, y), Size = new Size(W, bottom - y),
                AutoScroll = true, BackColor = Theme.Bg
            };
            Controls.Add(list);
            FillChangelog(list, W - SystemInformation.VerticalScrollBarWidth - Theme.S(8), mine, updatedFrom);

            // --- botones ---
            var web = Theme.MakeButton("Todas las versiones en GitHub", false);
            web.SetBounds(pad, ClientSize.Height - pad - Theme.S(34), Theme.S(230), Theme.S(34));
            web.Click += (s, e) =>
            {
                try { Process.Start(ReleasesUrl); }
                catch (Exception ex) { Log.Error("Abrir la página de versiones", ex); }
            };
            var logBtn = Theme.MakeButton("Registro de errores", false);
            logBtn.SetBounds(pad + Theme.S(238), ClientSize.Height - pad - Theme.S(34), Theme.S(150), Theme.S(34));
            logBtn.Click += (s, e) => Log.OpenFile();
            var close = Theme.MakeButton("Cerrar", true);
            close.SetBounds(ClientSize.Width - pad - Theme.S(110), ClientSize.Height - pad - Theme.S(34), Theme.S(110), Theme.S(34));
            close.Click += (s, e) => Close();
            Controls.AddRange(new Control[] { web, logBtn, close });
            AcceptButton = close;
            CancelButton = close;
        }

        static void FillChangelog(Panel list, int width, string mine, string updatedFrom)
        {
            int y = 0;
            foreach (var e in Changelog.All)
            {
                bool current = e.Version == mine;
                // tras actualizar, se marcan todas las versiones nuevas desde la que había
                bool fresh = updatedFrom != null && (updatedFrom == "" ? current : Newer(e.Version, updatedFrom) && !Newer(e.Version, mine));
                var title = new Label
                {
                    Text = e.Version + "  ·  " + e.Title + (current ? "   (esta versión)" : fresh ? "   (nueva)" : ""),
                    Font = Theme.UIBold, ForeColor = current || fresh ? Theme.Accent : Theme.Text,
                    AutoSize = true, Location = new Point(0, y)
                };
                list.Controls.Add(title);
                y += Theme.S(22);
                list.Controls.Add(new Label { Text = e.Date, ForeColor = Theme.TextDim, Font = Theme.UISmall ?? Theme.UI, AutoSize = true, Location = new Point(0, y) });
                y += Theme.S(22);
                foreach (var it in e.Items)
                {
                    var bullet = new Label { Text = "•", ForeColor = Theme.TextDim, AutoSize = true, Location = new Point(Theme.S(4), y) };
                    var text = new Label
                    {
                        Text = it, AutoSize = true, UseMnemonic = false,
                        MaximumSize = new Size(width - Theme.S(20), 0),
                        Location = new Point(Theme.S(20), y)
                    };
                    list.Controls.Add(bullet);
                    list.Controls.Add(text);
                    y += TextRenderer.MeasureText(it, Theme.UI, new Size(width - Theme.S(20), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Theme.S(6);
                }
                y += Theme.S(16);
            }
            list.Controls.Add(new Label { Location = new Point(0, y), Size = new Size(1, 1) });
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[] ids, uint n, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        // el icono de la app al tamaño pedido, sacado del exe por Windows (GDI+ lee mal algunos tamaños del .ico)
        static Bitmap AppLogo(int px)
        {
            var bmp = new Bitmap(px, px);
            try
            {
                var h = new IntPtr[1];
                if (PrivateExtractIcons(Application.ExecutablePath, 0, px, px, h, new uint[1], 1, 0) == 1 && h[0] != IntPtr.Zero)
                {
                    using (var ic = Icon.FromHandle(h[0]))
                    using (var g = Graphics.FromImage(bmp)) g.DrawIcon(ic, new Rectangle(0, 0, px, px));
                    DestroyIcon(h[0]);
                }
            }
            catch (Exception ex) { Log.Error("Icono de Acerca de", ex); }
            return bmp;
        }

        // a es más nueva que b (versiones «1.2.3»)
        static bool Newer(string a, string b)
        {
            try { return new Version(a) > new Version(b); } catch { return false; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
            foreach (Control c in Controls) if (c is Panel && ((Panel)c).AutoScroll) Theme.DarkScrollbars(c);
        }
    }
}
