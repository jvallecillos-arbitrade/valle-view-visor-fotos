using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
            new Entry { Version = "1.7.4", Date = "21 de diciembre de 2026", Title = "Los botones del recorte vuelven a funcionar", Items = new[] {
                "En la barra de recortar y enderezar, los botones (Libre, Original, 1:1, 4:3, 3:2, 16:9, girar la proporción, voltear, volver a toda la foto, Cancelar y Aplicar) no hacían nada al pulsarlos. Ya funcionan.",
                "La vista estudio se abre en la pestaña Editar en lugar de Anotar."
            } },
            new Entry { Version = "1.7.3", Date = "14 de diciembre de 2026", Title = "El aviso del recorte, siempre a la vista", Items = new[] {
                "En algunos equipos, sobre todo con pantallas a otra escala o por Escritorio remoto, el aviso que sale al hacer un recorte quedaba casi entero fuera de la pantalla, por la derecha. Ahora se coloca siempre en la esquina de la pantalla donde está el ratón."
            } },
            new Entry { Version = "1.7.2", Date = "14 de diciembre de 2026", Title = "Recortes aunque Windows proteja Imágenes", Items = new[] {
                "En los equipos con el «acceso controlado a carpetas» de Seguridad de Windows, los recortes no se podían guardar en Imágenes\\Recortes y el aviso para anotarlos quedaba tapado por el de Windows. Ahora se guardan en la carpeta Recortes de tu carpeta personal y el aviso explica por qué.",
                "Ese aviso se queda más tiempo en pantalla, y «Abrir carpeta de recortes» abre la carpeta donde están de verdad.",
                "Si permites ValleView en Seguridad de Windows, al reiniciar el equipo vuelven a guardarse en la carpeta de siempre."
            } },
            new Entry { Version = "1.7.1", Date = "4 de diciembre de 2026", Title = "Las opciones ya no se pierden", Items = new[] {
                "Algunas opciones, como quitar la lupa de los recortes o desactivar la vista previa con Espacio, volvían a su valor anterior al hacer otro recorte o al reiniciar. Ahora se guardan bien.",
                "La configuración ya no se puede borrar si la ventana normal y la de recortes la guardan a la vez.",
                "Si al encender el equipo la carpeta de datos aún no estaba disponible (AppData en la red), los recortes arrancaban sin tu configuración y sin apuntar nada en el registro. Ahora se busca de otras formas.",
                "El color y el grosor de las anotaciones y las opciones de impresión se guardan al momento, no solo al cerrar la ventana."
            } },
            new Entry { Version = "1.7.0", Date = "3 de diciembre de 2026", Title = "Editar fotos", Items = new[] {
                "Recortar y enderezar (tecla C): libre o con proporción (1:1, 4:3, 3:2, 16:9…), y un deslizador para enderezar el horizonte sin dejar esquinas vacías.",
                "Voltear, cambiar el tamaño (con tamaños para correo, web y redes) y mejora automática, en el botón de editar de la barra.",
                "En la vista estudio, pestaña Editar: luz y color (exposición, contraste, luces, sombras, saturación, temperatura y nitidez), filtros, curvas y niveles con histograma, y tapar zonas pixelando o desenfocando (tecla D).",
                "Los ajustes se ven antes de aplicarlos y el botón del ojo enseña la foto sin ellos. Todo se puede deshacer, también los giros.",
                "Después de bloquear el equipo con Win+L, la vista previa con Espacio y el recorte con Impr Pant dejaban de funcionar hasta pulsar otra vez la tecla Windows. Ya no pasa."
            } },
            new Entry { Version = "1.6.1", Date = "2 de diciembre de 2026", Title = "Logotipos oscuros visibles", Items = new[] {
                "Las imágenes con fondo transparente y contenido oscuro (logotipos negros, SVG, PNG recortados) se ven sobre un fondo claro de cuadros en vez de perderse en el gris de la app.",
                "La tecla F cambia entre fondo claro y oscuro, también en la vista previa con Espacio. Se elige en ⋯ › Configuración › Fondo de las imágenes transparentes."
            } },
            new Entry { Version = "1.6.0", Date = "2 de diciembre de 2026", Title = "SVG", Items = new[] {
                "ValleView abre los SVG y SVGZ (logotipos, iconos, ilustraciones), también en la vista previa con Espacio, con su transparencia.",
                "Se dibujan con el motor que trae Windows, nítidos para hacer zoom e imprimir, sin ejecutar scripts ni cargar nada de internet.",
                "Se pueden anotar, imprimir y guardar como copia en PNG o JPG."
            } },
            new Entry { Version = "1.5.0", Date = "2 de diciembre de 2026", Title = "Varias fotos por hoja y adjuntos de Office", Items = new[] {
                "Vista previa con Espacio de Word, Excel y PowerPoint recibidos por correo o descargados, que Windows y Office bloquean: ValleView los lee él mismo, sin Office, sin macros y sin conectarse a nada.",
                "Word con su texto, formato, listas, tablas e imágenes; Excel con cada hoja en una pestaña; PowerPoint con el contenido de cada diapositiva.",
                "Botón «Desbloquear y ver como en Office» (pide confirmación) para quitar la marca de internet cuando te fías del archivo.",
                "Imprimir: nueva sección «Fotos por hoja». Las que quepan del tamaño elegido (p. ej. 30 de carné en un A4), un número fijo (2, 4, 6, 9…) o columnas y filas a mano.",
                "Las fotos se reparten solas y por igual en el papel, con la separación que elijas; con un número fijo se agrandan todo lo posible.",
                "Las marcas de corte se ponen por fuera del bloque, alineadas con cada borde, para cortar en línea recta.",
                "Panel de impresión rediseñado: botones redondeados, selector Vertical / Horizontal, desplegables y casillas oscuros y botones de alineación con dibujo."
            } },
            new Entry { Version = "1.4.0", Date = "2 de diciembre de 2026", Title = "Opciones de recortes", Items = new[] {
                "Ctrl + la tecla de recorte recorta dentro de 3 segundos, para capturar menús desplegables. Desde el icono junto al reloj, también con 5 segundos.",
                "Repetir la última zona: R al elegir la zona, o desde el icono junto al reloj.",
                "Lupa junto al cursor con las coordenadas y el color del píxel. L la oculta y las flechas mueven el cursor un píxel.",
                "Se puede elegir la carpeta de los recortes, no guardarlos (solo se copian) o mandar a la papelera los de más de 7, 30 o 90 días.",
                "Esta ventana, con la versión instalada y las novedades. Después de actualizar se abre sola una vez.",
                "Buscar actualizaciones: botón aquí y en el icono junto al reloj, y aviso automático una vez al día. La versión nueva se descarga e instala sin ir a la web.",
                "Se puede actualizar aunque haya una ventana de ValleView abierta."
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

        // ---------- buscar e instalar versiones nuevas ----------

        Panel box, list;
        Label status;
        Button action;
        int boxW;
        string mine, updatedFrom;
        Changelog.Entry available; // la versión nueva encontrada, para enseñarla arriba de la lista

        void SetAction(string text, bool primary, Action click)
        {
            if (action != null) { box.Controls.Remove(action); action.Dispose(); action = null; }
            if (text == null) return;
            action = Theme.MakeButton(text, primary);
            action.SetBounds(boxW - Theme.S(14) - Theme.S(190), Theme.S(15), Theme.S(190), Theme.S(34));
            action.Click += (s, e) => click();
            box.Controls.Add(action);
        }

        void SetStatus(string text, Color c)
        {
            status.Text = text;
            status.ForeColor = c;
        }

        void CheckNow()
        {
            SetStatus("Buscando en GitHub…", Theme.TextDim);
            if (action != null) action.Enabled = false;
            Updater.CheckAsync(this, (info, err) =>
            {
                if (IsDisposed) return;
                if (err != null)
                {
                    SetStatus("No se pudo comprobar: " + err.Message, Theme.Warn);
                    SetAction("Reintentar", false, CheckNow);
                }
                else if (info == null)
                {
                    SetStatus("Tienes la última versión.", Theme.Accent);
                    SetAction(null, false, null);
                }
                else ShowAvailable(info);
            });
        }

        void ShowAvailable(Updater.Info info)
        {
            SetStatus("Hay una versión nueva: la " + info.Version + ".", Theme.Warn);
            SetAction("Instalar la " + info.Version, true, () => DownloadAndInstall(info));
            available = new Changelog.Entry
            {
                // «ValleView 1.5.0 · Algo» → «Algo»
                Version = info.Version, Title = System.Text.RegularExpressions.Regex.Replace(info.Title ?? "", @"^\s*ValleView\s+v?[\d.]+\s*", "").Trim(' ', '·'),
                Date = "Disponible para instalar", Items = NotesToItems(info.Notes)
            };
            if (list != null) Refill();
        }

        void Refill()
        {
            list.SuspendLayout();
            foreach (Control c in new System.Collections.Generic.List<Control>(list.Controls.Cast<Control>())) { list.Controls.Remove(c); c.Dispose(); }
            FillChangelog(list, boxW - SystemInformation.VerticalScrollBarWidth - Theme.S(8), mine, updatedFrom, available);
            list.ResumeLayout();
        }

        // las líneas «- …» de las notas de GitHub, sin las marcas de negrita
        static string[] NotesToItems(string notes)
        {
            var items = new System.Collections.Generic.List<string>();
            foreach (var raw in (notes ?? "").Replace("\r", "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.StartsWith("- ") || l.StartsWith("* ")) items.Add(l.Substring(2).Replace("**", "").Trim());
            }
            if (items.Count == 0) items.Add("Las novedades están en la página de la versión en GitHub.");
            return items.ToArray();
        }

        void DownloadAndInstall(Updater.Info info)
        {
            if (action != null) action.Enabled = false;
            SetStatus("Descargando la " + info.Version + "…", Theme.TextDim);
            var t = new System.Threading.Thread(() =>
            {
                string file = null; Exception err = null;
                try
                {
                    file = Updater.Download(info, pct =>
                    {
                        try { BeginInvoke(new Action(() => { if (!IsDisposed) status.Text = "Descargando la " + info.Version + "… " + pct + " %"; })); } catch { }
                    });
                }
                catch (Exception ex) { err = ex; Log.Error("Descargar la " + info.Version, ex); }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        if (err != null)
                        {
                            SetStatus("No se pudo descargar: " + err.Message, Theme.Warn);
                            SetAction("Reintentar", true, () => DownloadAndInstall(info));
                            return;
                        }
                        SetStatus("Instalando…", Theme.TextDim);
                        try { Updater.RunInstaller(file); Close(); }
                        catch (Exception ex)
                        {
                            Log.Error("Lanzar la instalación", ex);
                            SetStatus("No se pudo instalar: " + ex.Message, Theme.Warn);
                            SetAction("Reintentar", true, () => DownloadAndInstall(info));
                        }
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        public static void ShowCheck(IWin32Window owner, Updater.Info known)
        {
            using (var f = new AboutForm(null, known, known == null))
            {
                if (owner != null) f.ShowDialog(owner); else f.ShowDialog();
            }
        }

        internal AboutForm(string updatedFrom) : this(updatedFrom, null, false) { }

        internal AboutForm(string updatedFrom, Updater.Info known, bool checkNow)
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
            this.box = box;
            boxW = W;
            box.Controls.Add(new Label { Text = line1, Font = Theme.UITitle ?? Theme.UIBold, AutoSize = true, Location = new Point(Theme.S(14), Theme.S(10)) });
            status = new Label
            {
                Text = line2, ForeColor = c2, AutoSize = false, AutoEllipsis = true, UseMnemonic = false,
                Location = new Point(Theme.S(14), Theme.S(36)), Size = new Size(W - Theme.S(14) - Theme.S(206), Theme.S(22))
            };
            box.Controls.Add(status);
            if (updatedFrom == null && inst != "" && inst != mine && Newer(mine, inst))
                SetAction("Actualizar", true, () =>
                {
                    try
                    {
                        Installer.Install();
                        ClearPending(); // las novedades ya están a la vista en esta ventana
                        MessageBox.Show(this, "Actualizado a la " + mine + ".", Installer.AppName);
                        Close();
                    }
                    catch (Exception ex) { MessageBox.Show(this, "No se pudo actualizar:\n" + ex.Message, Installer.AppName); }
                });
            else if (known != null) ShowAvailable(known);
            else if (updatedFrom == null)
            {
                SetAction("Buscar actualizaciones", false, CheckNow);
                if (checkNow) Shown += (s, e) => CheckNow();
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
            this.list = list;
            this.mine = mine;
            this.updatedFrom = updatedFrom;
            FillChangelog(list, W - SystemInformation.VerticalScrollBarWidth - Theme.S(8), mine, updatedFrom, available);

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

        static void FillChangelog(Panel list, int width, string mine, string updatedFrom, Changelog.Entry available)
        {
            int y = 0;
            var entries = new System.Collections.Generic.List<Changelog.Entry>();
            if (available != null) entries.Add(available);
            entries.AddRange(Changelog.All);
            foreach (var e in entries)
            {
                if (e == available)
                {
                    // la versión que se puede instalar, arriba y destacada
                    list.Controls.Add(new Label
                    {
                        Text = e.Version + (e.Title != "" ? "  ·  " + e.Title : "") + "   (disponible)",
                        Font = Theme.UIBold, ForeColor = Theme.Warn, AutoSize = true, Location = new Point(0, y)
                    });
                    y += Theme.S(22);
                    list.Controls.Add(new Label { Text = e.Date, ForeColor = Theme.TextDim, Font = Theme.UISmall ?? Theme.UI, AutoSize = true, Location = new Point(0, y) });
                    y += Theme.S(22);
                    y = AddItems(list, e.Items, width, y) + Theme.S(16);
                    continue;
                }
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
                y = AddItems(list, e.Items, width, y) + Theme.S(16);
            }
            list.Controls.Add(new Label { Location = new Point(0, y), Size = new Size(1, 1) });
        }

        static int AddItems(Panel list, string[] items, int width, int y)
        {
            foreach (var it in items)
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
            return y;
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
