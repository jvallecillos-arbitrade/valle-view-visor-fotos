using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisorFotos
{
    class MainForm : Form
    {
        public readonly ImageCanvas Canvas = new ImageCanvas();
        readonly ToolStrip bar = new ToolStrip();
        readonly StatusStrip status = new StatusStrip();
        readonly ToolStripStatusLabel lblFile = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblDims = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblSize = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblIndex = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblZoom = new ToolStripStatusLabel();
        readonly Dictionary<Tool, ToolStripButton> toolButtons = new Dictionary<Tool, ToolStripButton>();
        ToolStripDropDownButton colorBtn, widthBtn;
        ToolStripButton undoBtn, redoBtn, saveBtn, prevBtn, nextBtn;

        List<string> files = new List<string>();
        int index = -1;
        public string CurrentPath;
        LoadedImage currentLi;
        readonly Dictionary<string, Task<LoadedImage>> prefetch = new Dictionary<string, Task<LoadedImage>>(StringComparer.OrdinalIgnoreCase);

        bool fullscreen; FormWindowState prevState; Rectangle prevBounds;
        public bool PrintOnStart;

        static readonly Color[] Palette = {
            Color.FromArgb(232, 17, 35), Color.FromArgb(255, 140, 0), Color.FromArgb(255, 214, 0),
            Color.FromArgb(16, 180, 80), Color.FromArgb(0, 120, 215), Color.FromArgb(136, 23, 152),
            Color.White, Color.Black
        };
        static readonly string[] PaletteNames = { "Rojo", "Naranja", "Amarillo", "Verde", "Azul", "Morado", "Blanco", "Negro" };

        public MainForm()
        {
            Text = "Visor de Fotos";
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.UI;
            KeyPreview = true;
            AllowDrop = true;
            Icon = Program.AppIcon;
            MinimumSize = new Size(Theme.S(640), Theme.S(420));
            StartPosition = FormStartPosition.Manual;

            Canvas.Dock = DockStyle.Fill;
            Canvas.AllowDrop = true;
            Canvas.DrawColor = Color.FromArgb(Settings.GetInt("color", Palette[0].ToArgb()));
            Canvas.StrokeWidth = Settings.GetFloat("width", 4f);
            Canvas.ViewChanged += (s, e) => UpdateStatus();
            Canvas.AnnotsChanged += (s, e) => { UpdateTitle(); UpdateUndo(); };

            BuildToolbar();
            BuildStatus();

            Controls.Add(Canvas);
            Controls.Add(bar);
            Controls.Add(status);

            DragEnter += OnDragEnter; DragDrop += OnDragDrop;
            Canvas.DragEnter += OnDragEnter; Canvas.DragDrop += OnDragDrop;

            RestoreBounds_();
            UpdateTitle(); UpdateStatus(); UpdateUndo();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Canvas.Focus();
            if (PrintOnStart && Canvas.Image != null) BeginInvoke(new Action(ShowPrint));
        }

        void RestoreBounds_()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            int w = Settings.GetInt("win.w", Math.Min(Theme.S(1280), wa.Width - 80));
            int h = Settings.GetInt("win.h", Math.Min(Theme.S(820), wa.Height - 80));
            int x = Settings.GetInt("win.x", wa.X + (wa.Width - w) / 2);
            int y = Settings.GetInt("win.y", wa.Y + (wa.Height - h) / 2);
            var r = new Rectangle(x, y, w, h);
            bool visible = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r));
            if (!visible) r = new Rectangle(wa.X + 40, wa.Y + 40, Math.Min(w, wa.Width - 80), Math.Min(h, wa.Height - 80));
            Bounds = r;
            if (Settings.GetBool("win.max", false)) WindowState = FormWindowState.Maximized;
        }

        // ---------------- barra de herramientas ----------------
        ToolStripButton Btn(string glyph, string tip, EventHandler click)
        {
            return Btn(Theme.Glyph(glyph, Theme.S(20), Theme.Text), tip, click);
        }

        ToolStripButton Btn(Image img, string tip, EventHandler click)
        {
            var b = new ToolStripButton();
            b.Image = img;
            b.DisplayStyle = ToolStripItemDisplayStyle.Image;
            b.ToolTipText = tip;
            b.AutoSize = false;
            b.Size = new Size(Theme.S(38), Theme.S(36));
            b.Margin = new Padding(Theme.S(1), Theme.S(2), Theme.S(1), Theme.S(2));
            if (click != null) b.Click += click;
            return b;
        }

        static Bitmap ShapeIcon(Tool t)
        {
            int px = Theme.S(20);
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(Theme.Text, Math.Max(1.5f, px / 12f)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                pen.StartCap = pen.EndCap = LineCap.Round;
                float m = px * 0.18f, e = px - m;
                switch (t)
                {
                    case Tool.Line: g.DrawLine(pen, m, e, e, m); break;
                    case Tool.Arrow:
                        g.DrawLine(pen, m, e, e - px * 0.08f, m + px * 0.08f);
                        using (var b = new SolidBrush(Theme.Text))
                            g.FillPolygon(b, new[] { new PointF(e + 1, m - 1), new PointF(e - px * 0.38f, m + px * 0.04f), new PointF(e - px * 0.04f, m + px * 0.38f) });
                        break;
                    case Tool.Rect: g.DrawRectangle(pen, m, m + px * 0.08f, e - m, e - m - px * 0.16f); break;
                    case Tool.Ellipse: g.DrawEllipse(pen, m, m + px * 0.06f, e - m, e - m - px * 0.12f); break;
                }
            }
            return bmp;
        }

        static Bitmap WidthIcon(float w)
        {
            int px = Theme.S(20);
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(Theme.Text, Math.Min(px * 0.6f, Math.Max(1f, Theme.SF(w)))))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.DrawLine(pen, px * 0.2f, px / 2f, px * 0.8f, px / 2f);
            }
            return bmp;
        }

        void BuildToolbar()
        {
            bar.Renderer = new DarkRenderer();
            bar.GripStyle = ToolStripGripStyle.Hidden;
            bar.BackColor = Theme.Panel;
            bar.ForeColor = Theme.Text;
            bar.Font = Theme.UI;
            bar.ImageScalingSize = new Size(Theme.S(20), Theme.S(20));
            bar.Padding = new Padding(Theme.S(6), Theme.S(3), Theme.S(6), Theme.S(3));
            bar.Dock = DockStyle.Top;
            bar.CanOverflow = true;

            bar.Items.Add(Btn("", "Abrir foto (Ctrl+O)", (s, e) => OpenDialog()));
            saveBtn = Btn("", "Guardar (Ctrl+S)", (s, e) => SaveCurrent(false));
            bar.Items.Add(saveBtn);
            var print = Btn("", "Imprimir (Ctrl+P)", (s, e) => ShowPrint());
            print.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            print.Text = "Imprimir";
            print.AutoSize = true;
            print.Padding = new Padding(Theme.S(4), 0, Theme.S(6), 0);
            bar.Items.Add(print);
            bar.Items.Add(new ToolStripSeparator());

            prevBtn = Btn("", "Foto anterior (←)", (s, e) => Navigate(-1));
            nextBtn = Btn("", "Foto siguiente (→)", (s, e) => Navigate(1));
            bar.Items.Add(prevBtn); bar.Items.Add(nextBtn);
            bar.Items.Add(new ToolStripSeparator());

            bar.Items.Add(Btn("", "Alejar (−)", (s, e) => Canvas.ZoomStep(-1)));
            bar.Items.Add(Btn("", "Acercar (+)", (s, e) => Canvas.ZoomStep(1)));
            bar.Items.Add(Btn("", "Ajustar a la ventana (0)", (s, e) => Canvas.Fit()));
            var actual = Btn((Image)null, "Tamaño real 100% (1)", (s, e) => Canvas.ActualSize());
            actual.DisplayStyle = ToolStripItemDisplayStyle.Text;
            actual.Text = "1:1";
            actual.Font = Theme.UIBold;
            bar.Items.Add(actual);
            bar.Items.Add(new ToolStripSeparator());

            var rotL = Theme.Glyph("", Theme.S(20), Theme.Text);
            rotL.RotateFlip(RotateFlipType.RotateNoneFlipX);
            bar.Items.Add(Btn(rotL, "Girar a la izquierda (Ctrl+L)", (s, e) => Canvas.Rotate(false)));
            bar.Items.Add(Btn("", "Girar a la derecha (Ctrl+R)", (s, e) => Canvas.Rotate(true)));
            bar.Items.Add(new ToolStripSeparator());

            AddTool(Tool.Pan, Theme.Glyph("", Theme.S(20), Theme.Text), "Mover / ver (V)");
            AddTool(Tool.Pen, Theme.Glyph("", Theme.S(20), Theme.Text), "Lápiz (P)");
            AddTool(Tool.Highlighter, Theme.Glyph("", Theme.S(20), Theme.Text), "Resaltador (M)");
            AddTool(Tool.Line, ShapeIcon(Tool.Line), "Línea (L) — Mayús para ángulos rectos");
            AddTool(Tool.Arrow, ShapeIcon(Tool.Arrow), "Flecha (A)");
            AddTool(Tool.Rect, ShapeIcon(Tool.Rect), "Rectángulo (R) — Mayús para cuadrado");
            AddTool(Tool.Ellipse, ShapeIcon(Tool.Ellipse), "Elipse (E) — Mayús para círculo");
            AddTool(Tool.Text, Theme.Glyph("", Theme.S(20), Theme.Text), "Texto (T) — Intro para terminar");
            AddTool(Tool.Eraser, Theme.Glyph("", Theme.S(20), Theme.Text), "Borrador: clic sobre una anotación (B)");

            colorBtn = new ToolStripDropDownButton();
            colorBtn.DisplayStyle = ToolStripItemDisplayStyle.Image;
            colorBtn.ToolTipText = "Color";
            colorBtn.Image = Theme.Swatch(Canvas.DrawColor, Theme.S(20));
            colorBtn.Margin = new Padding(Theme.S(4), Theme.S(2), Theme.S(1), Theme.S(2));
            StyleDropDown(colorBtn);
            for (int i = 0; i < Palette.Length; i++)
            {
                var c = Palette[i];
                var it = new ToolStripMenuItem(PaletteNames[i], Theme.Swatch(c, Theme.S(18)));
                it.Click += (s, e) => SetColor(c);
                colorBtn.DropDownItems.Add(it);
            }
            colorBtn.DropDownItems.Add(new ToolStripSeparator());
            var more = new ToolStripMenuItem("Más colores…");
            more.Click += (s, e) =>
            {
                using (var cd = new ColorDialog { Color = Canvas.DrawColor, FullOpen = true })
                    if (cd.ShowDialog(this) == DialogResult.OK) SetColor(cd.Color);
            };
            colorBtn.DropDownItems.Add(more);
            bar.Items.Add(colorBtn);

            widthBtn = new ToolStripDropDownButton();
            widthBtn.DisplayStyle = ToolStripItemDisplayStyle.Image;
            widthBtn.ToolTipText = "Grosor del trazo y tamaño del texto";
            widthBtn.Image = WidthIcon(Canvas.StrokeWidth);
            StyleDropDown(widthBtn);
            foreach (float w in new float[] { 1, 2, 3, 4, 6, 8, 12, 16 })
            {
                float ww = w;
                var it = new ToolStripMenuItem(w + " px", WidthIcon(w));
                it.Click += (s, e) => SetWidth(ww);
                widthBtn.DropDownItems.Add(it);
            }
            bar.Items.Add(widthBtn);
            bar.Items.Add(new ToolStripSeparator());

            undoBtn = Btn("", "Deshacer (Ctrl+Z)", (s, e) => Canvas.Undo());
            redoBtn = Btn("", "Rehacer (Ctrl+Y)", (s, e) => Canvas.Redo());
            bar.Items.Add(undoBtn); bar.Items.Add(redoBtn);

            var menu = new ToolStripDropDownButton();
            menu.Image = Theme.Glyph("", Theme.S(20), Theme.Text);
            menu.DisplayStyle = ToolStripItemDisplayStyle.Image;
            menu.ShowDropDownArrow = false;
            menu.ToolTipText = "Más opciones";
            menu.Alignment = ToolStripItemAlignment.Right;
            menu.AutoSize = false;
            menu.Size = new Size(Theme.S(38), Theme.S(36));
            StyleDropDown(menu);
            AddMenu(menu, "Abrir…", "Ctrl+O", OpenDialog);
            AddMenu(menu, "Guardar", "Ctrl+S", () => SaveCurrent(false));
            AddMenu(menu, "Guardar como…", "Ctrl+Mayús+S", () => SaveCurrent(true));
            AddMenu(menu, "Imprimir…", "Ctrl+P", ShowPrint);
            menu.DropDownItems.Add(new ToolStripSeparator());
            AddMenu(menu, "Copiar imagen", "Ctrl+C", CopyImage);
            AddMenu(menu, "Abrir ubicación del archivo", "", OpenLocation);
            AddMenu(menu, "Mover a la papelera", "Supr", DeleteCurrent);
            menu.DropDownItems.Add(new ToolStripSeparator());
            AddMenu(menu, "Borrar todas las anotaciones", "", () => Canvas.ClearAnnots());
            AddMenu(menu, "Pantalla completa", "F11", ToggleFullscreen);
            menu.DropDownItems.Add(new ToolStripSeparator());
            AddMenu(menu, Installer.IsInstalled ? "Usar como visor predeterminado…" : "Instalar en este equipo…", "", InstallerMenu);
            AddMenu(menu, "Atajos de teclado", "F1", ShowHelp);
            bar.Items.Add(menu);

            SelectTool(Tool.Pan);
        }

        void StyleDropDown(ToolStripDropDownItem dd)
        {
            dd.DropDown.BackColor = Theme.Panel2;
            dd.DropDown.ForeColor = Theme.Text;
            dd.DropDown.Font = Theme.UI;
            ((ToolStripDropDownMenu)dd.DropDown).ImageScalingSize = new Size(Theme.S(18), Theme.S(18));
            dd.DropDown.Renderer = new DarkRenderer();
        }

        void AddMenu(ToolStripDropDownButton menu, string text, string keys, Action a)
        {
            var it = new ToolStripMenuItem(text);
            it.ShortcutKeyDisplayString = keys;
            it.Click += (s, e) => a();
            it.Padding = new Padding(0, Theme.S(3), 0, Theme.S(3));
            menu.DropDownItems.Add(it);
        }

        void AddTool(Tool t, Image img, string tip)
        {
            var b = Btn(img, tip, (s, e) => SelectTool(t));
            toolButtons[t] = b;
            bar.Items.Add(b);
        }

        void SelectTool(Tool t)
        {
            Canvas.Tool = t;
            foreach (var kv in toolButtons) kv.Value.Checked = kv.Key == t;
        }

        void SetColor(Color c)
        {
            Canvas.DrawColor = c;
            var old = colorBtn.Image; colorBtn.Image = Theme.Swatch(c, Theme.S(20)); if (old != null) old.Dispose();
            Settings.SetInt("color", c.ToArgb());
            if (Canvas.Tool == Tool.Pan || Canvas.Tool == Tool.Eraser) SelectTool(Tool.Pen);
        }

        void SetWidth(float w)
        {
            Canvas.StrokeWidth = w;
            var old = widthBtn.Image; widthBtn.Image = WidthIcon(w); if (old != null) old.Dispose();
            Settings.SetFloat("width", w);
        }

        void BuildStatus()
        {
            status.Renderer = new DarkRenderer();
            status.BackColor = Theme.Panel;
            status.ForeColor = Theme.TextDim;
            status.Font = Theme.UISmall;
            status.SizingGrip = false;
            status.Padding = new Padding(Theme.S(8), Theme.S(2), Theme.S(8), Theme.S(2));
            lblFile.Spring = true;
            lblFile.TextAlign = ContentAlignment.MiddleLeft;
            foreach (var l in new[] { lblFile, lblDims, lblSize, lblIndex, lblZoom })
            {
                l.ForeColor = Theme.TextDim;
                l.Margin = new Padding(Theme.S(10), 0, 0, 0);
                status.Items.Add(l);
            }
            lblFile.ForeColor = Theme.Text;
        }

        void UpdateTitle()
        {
            string name = CurrentPath != null ? Path.GetFileName(CurrentPath) : null;
            Text = (Canvas.Dirty ? "● " : "") + (name != null ? name + " — " : "") + "Visor de Fotos";
        }

        void UpdateStatus()
        {
            lblFile.Text = CurrentPath != null ? Path.GetFileName(CurrentPath) : "";
            lblDims.Text = Canvas.Image != null ? Canvas.Image.Width + " × " + Canvas.Image.Height + " px" : "";
            lblSize.Text = currentLi != null ? ImageIO.FormatSize(currentLi.FileSize) : "";
            lblIndex.Text = files.Count > 0 && index >= 0 ? (index + 1) + " / " + files.Count : "";
            lblZoom.Text = Canvas.Image != null ? Math.Round(Canvas.Zoom * 100) + " %" : "";
            if (prevBtn != null) { prevBtn.Enabled = files.Count > 1; nextBtn.Enabled = files.Count > 1; }
        }

        void UpdateUndo()
        {
            if (undoBtn == null) return;
            undoBtn.Enabled = Canvas.CanUndo;
            redoBtn.Enabled = Canvas.CanRedo;
        }

        // ---------------- archivos ----------------
        void OnDragEnter(object s, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        void OnDragDrop(object s, DragEventArgs e)
        {
            var arr = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (arr != null && arr.Length > 0) BeginInvoke(new Action(() => OpenFile(arr[0])));
        }

        void OpenDialog()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = ImageIO.OpenFilter;
                dlg.Title = "Abrir foto";
                if (CurrentPath != null) dlg.InitialDirectory = Path.GetDirectoryName(CurrentPath);
                if (dlg.ShowDialog(this) == DialogResult.OK) OpenFile(dlg.FileName);
            }
        }

        public void OpenFile(string path)
        {
            if (!ConfirmDiscard()) return;
            try { path = Path.GetFullPath(path); } catch { }
            if (Directory.Exists(path))
            {
                var imgs = ImageIO.SiblingImages(Path.Combine(path, "x"));
                if (imgs.Count == 0) { MessageBox.Show(this, "No hay fotos en esa carpeta.", "Visor de Fotos"); return; }
                path = imgs[0];
            }
            files = ImageIO.SiblingImages(path);
            index = files.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
            if (index < 0) { files.Insert(0, path); index = 0; }
            ShowCurrent();
        }

        void Navigate(int d)
        {
            if (files.Count < 2) return;
            if (!ConfirmDiscard()) return;
            index = (index + d + files.Count) % files.Count;
            ShowCurrent();
        }

        void NavigateTo(int i)
        {
            if (files.Count == 0) return;
            if (!ConfirmDiscard()) return;
            index = Math.Max(0, Math.Min(files.Count - 1, i));
            ShowCurrent();
        }

        void ShowCurrent()
        {
            if (index < 0 || index >= files.Count) return;
            string p = files[index];
            LoadedImage li = null;
            string error = null;
            Task<LoadedImage> t;
            if (prefetch.TryGetValue(p, out t))
            {
                prefetch.Remove(p);
                try { li = t.Result; } catch { li = null; }
            }
            if (li == null)
            {
                Cursor = Cursors.WaitCursor;
                try { li = ImageIO.Load(p); }
                catch (Exception ex)
                {
                    string ext = Path.GetExtension(p).ToLowerInvariant();
                    error = "No se puede abrir «" + Path.GetFileName(p) + "».";
                    if (ext == ".heic" || ext == ".heif") error += "\nInstala «Extensiones de imagen HEIF» desde Microsoft Store.";
                    else if (ext == ".avif") error += "\nInstala «Extensión AV1 Video» desde Microsoft Store.";
                    else if (ex is FileNotFoundException) error += "\nEl archivo ya no existe.";
                }
                Cursor = Cursors.Default;
            }
            var old = currentLi;
            currentLi = li;
            CurrentPath = p;
            Canvas.Message = error;
            Canvas.SetImage(li != null ? li.Bitmap : null);
            if (old != null && old.Bitmap != null) old.Bitmap.Dispose();
            UpdateTitle(); UpdateStatus(); UpdateUndo();
            Prefetch();
        }

        void Prefetch()
        {
            var want = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (files.Count > 1)
            {
                want.Add(files[(index + 1) % files.Count]);
                want.Add(files[(index - 1 + files.Count) % files.Count]);
            }
            want.Remove(CurrentPath);
            foreach (var key in prefetch.Keys.ToList())
            {
                if (want.Contains(key)) continue;
                var old = prefetch[key];
                prefetch.Remove(key);
                old.ContinueWith(x => { if (x.Status == TaskStatus.RanToCompletion && x.Result != null) x.Result.Bitmap.Dispose(); });
            }
            foreach (var f in want)
            {
                if (prefetch.ContainsKey(f)) continue;
                string path = f;
                prefetch[f] = Task.Run(() => { try { return ImageIO.Load(path); } catch { return null; } });
            }
        }

        bool ConfirmDiscard()
        {
            Canvas.CommitText();
            if (!Canvas.Dirty || Canvas.Image == null) return true;
            var r = MessageBox.Show(this, "Hay cambios sin guardar en «" + Path.GetFileName(CurrentPath) + "».\n¿Quieres guardarlos?",
                "Visor de Fotos", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.No) return true;
            return SaveCurrent(false);
        }

        bool SaveCurrent(bool saveAs)
        {
            if (Canvas.Image == null) return false;
            Canvas.CommitText();
            string target = CurrentPath;
            if (!saveAs && ImageIO.IsWritable(CurrentPath))
            {
                var r = MessageBox.Show(this,
                    "Los cambios (anotaciones y giros) se guardarán dentro de la foto.\n\n" +
                    "Sí: sobrescribir el original «" + Path.GetFileName(CurrentPath) + "»\nNo: guardar una copia nueva\nCancelar: no guardar",
                    "Guardar", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (r == DialogResult.Cancel) return false;
                if (r == DialogResult.No) saveAs = true;
            }
            else saveAs = true;

            if (saveAs)
            {
                using (var dlg = new SaveFileDialog())
                {
                    string ext = ImageIO.IsWritable(CurrentPath) ? Path.GetExtension(CurrentPath) : ".jpg";
                    dlg.InitialDirectory = Path.GetDirectoryName(CurrentPath);
                    dlg.FileName = Path.GetFileNameWithoutExtension(CurrentPath) + " (editada)" + ext;
                    dlg.Filter = "JPEG (*.jpg)|*.jpg;*.jpeg|PNG (*.png)|*.png|BMP (*.bmp)|*.bmp|TIFF (*.tif)|*.tif;*.tiff";
                    string le = ext.ToLowerInvariant();
                    dlg.FilterIndex = le == ".png" ? 2 : le == ".bmp" ? 3 : (le == ".tif" || le == ".tiff") ? 4 : 1;
                    dlg.Title = "Guardar copia";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                    target = dlg.FileName;
                }
            }

            try
            {
                Cursor = Cursors.WaitCursor;
                var flat = Annot.Flatten(Canvas.Image, Canvas.Annots);
                ImageIO.Save(flat, currentLi != null ? currentLi.Props : null, target);
                if (string.Equals(target, CurrentPath, StringComparison.OrdinalIgnoreCase))
                {
                    var oldBmp = currentLi.Bitmap;
                    currentLi.Bitmap = flat;
                    currentLi.FileSize = new FileInfo(target).Length;
                    Canvas.SetImage(flat);
                    oldBmp.Dispose();
                }
                else
                {
                    flat.Dispose();
                    Canvas.MarkSaved();
                    files = ImageIO.SiblingImages(CurrentPath);
                    index = files.FindIndex(f => string.Equals(f, CurrentPath, StringComparison.OrdinalIgnoreCase));
                }
                UpdateTitle(); UpdateStatus(); UpdateUndo();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "No se pudo guardar:\n" + ex.Message, "Visor de Fotos", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally { Cursor = Cursors.Default; }
        }

        void CopyImage()
        {
            if (Canvas.Image == null) return;
            Canvas.CommitText();
            using (var flat = Annot.Flatten(Canvas.Image, Canvas.Annots))
            using (var rgb = new Bitmap(flat.Width, flat.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(rgb)) { g.Clear(Color.White); g.DrawImage(flat, 0, 0, flat.Width, flat.Height); }
                Clipboard.SetImage(rgb);
            }
        }

        void OpenLocation()
        {
            if (CurrentPath == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + CurrentPath + "\""); } catch { }
        }

        void DeleteCurrent()
        {
            if (CurrentPath == null || !File.Exists(CurrentPath)) return;
            var r = MessageBox.Show(this, "¿Mover «" + Path.GetFileName(CurrentPath) + "» a la papelera de reciclaje?",
                "Mover a la papelera", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            try
            {
                string p = CurrentPath;
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                Canvas.Dirty = false;
                files.RemoveAt(index);
                if (files.Count == 0)
                {
                    index = -1; CurrentPath = null;
                    var old = currentLi; currentLi = null;
                    Canvas.Message = null;
                    Canvas.SetImage(null);
                    if (old != null && old.Bitmap != null) old.Bitmap.Dispose();
                    UpdateTitle(); UpdateStatus();
                }
                else
                {
                    if (index >= files.Count) index = 0;
                    ShowCurrent();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "No se pudo mover a la papelera:\n" + ex.Message, "Visor de Fotos");
            }
        }

        public void ShowPrint()
        {
            if (Canvas.Image == null) { MessageBox.Show(this, "Abre primero una foto.", "Imprimir"); return; }
            Canvas.CommitText();
            using (var pf = new PrintForm(Canvas.Image, Canvas.Annots, CurrentPath != null ? Path.GetFileName(CurrentPath) : "Foto"))
                pf.ShowDialog(this);
        }

        void ToggleFullscreen()
        {
            if (!fullscreen)
            {
                prevState = WindowState; prevBounds = Bounds;
                bar.Visible = false; status.Visible = false;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
                fullscreen = true;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = prevBounds;
                WindowState = prevState;
                bar.Visible = true; status.Visible = true;
                fullscreen = false;
            }
            Canvas.Fit();
        }

        void InstallerMenu()
        {
            if (!Installer.IsInstalled) { Program.AskInstall(this, true); return; }
            Installer.OpenDefaultApps();
        }

        void ShowHelp()
        {
            MessageBox.Show(this,
                "Abrir: Ctrl+O      Guardar: Ctrl+S      Guardar como: Ctrl+Mayús+S\n" +
                "Imprimir: Ctrl+P      Copiar: Ctrl+C      Papelera: Supr\n\n" +
                "Foto anterior / siguiente: ← →  (también Re Pág / Av Pág)\n" +
                "Primera / última: Inicio / Fin\n" +
                "Zoom: rueda del ratón, + y −      Ajustar: 0      100 %: 1\n" +
                "Doble clic: alternar ajustar / 100 %      Pantalla completa: F11\n" +
                "Girar: Ctrl+L / Ctrl+R\n\n" +
                "Herramientas: V mover · P lápiz · M resaltador · L línea · A flecha\n" +
                "R rectángulo · E elipse · T texto · B borrador\n" +
                "Deshacer: Ctrl+Z      Rehacer: Ctrl+Y\n" +
                "Botón central del ratón: mover la foto con cualquier herramienta",
                "Atajos de teclado", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (Canvas.IsEditingText || ActiveControl is TextBox) return base.ProcessCmdKey(ref msg, keyData);
            switch (keyData)
            {
                case Keys.Control | Keys.O: OpenDialog(); return true;
                case Keys.Control | Keys.S: SaveCurrent(false); return true;
                case Keys.Control | Keys.Shift | Keys.S: SaveCurrent(true); return true;
                case Keys.Control | Keys.P: ShowPrint(); return true;
                case Keys.Control | Keys.Z: Canvas.Undo(); return true;
                case Keys.Control | Keys.Y:
                case Keys.Control | Keys.Shift | Keys.Z: Canvas.Redo(); return true;
                case Keys.Control | Keys.C: CopyImage(); return true;
                case Keys.Control | Keys.R: Canvas.Rotate(true); return true;
                case Keys.Control | Keys.L: Canvas.Rotate(false); return true;
                case Keys.Left: case Keys.PageUp: Navigate(-1); return true;
                case Keys.Right: case Keys.PageDown: Navigate(1); return true;
                case Keys.Home: NavigateTo(0); return true;
                case Keys.End: NavigateTo(files.Count - 1); return true;
                case Keys.Add: case Keys.Oemplus: case Keys.Control | Keys.Add: case Keys.Control | Keys.Oemplus: Canvas.ZoomStep(1); return true;
                case Keys.Subtract: case Keys.OemMinus: case Keys.Control | Keys.Subtract: case Keys.Control | Keys.OemMinus: Canvas.ZoomStep(-1); return true;
                case Keys.D0: case Keys.NumPad0: Canvas.Fit(); return true;
                case Keys.D1: case Keys.NumPad1: Canvas.ActualSize(); return true;
                case Keys.F11: ToggleFullscreen(); return true;
                case Keys.F1: ShowHelp(); return true;
                case Keys.Escape: if (fullscreen) { ToggleFullscreen(); return true; } SelectTool(Tool.Pan); return true;
                case Keys.Delete: DeleteCurrent(); return true;
                case Keys.V: SelectTool(Tool.Pan); return true;
                case Keys.P: SelectTool(Tool.Pen); return true;
                case Keys.M: SelectTool(Tool.Highlighter); return true;
                case Keys.L: SelectTool(Tool.Line); return true;
                case Keys.A: SelectTool(Tool.Arrow); return true;
                case Keys.R: SelectTool(Tool.Rect); return true;
                case Keys.E: SelectTool(Tool.Ellipse); return true;
                case Keys.T: SelectTool(Tool.Text); return true;
                case Keys.B: SelectTool(Tool.Eraser); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!ConfirmDiscard()) { e.Cancel = true; return; }
            if (fullscreen) ToggleFullscreen();
            Settings.SetBool("win.max", WindowState == FormWindowState.Maximized);
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Settings.SetInt("win.x", b.X); Settings.SetInt("win.y", b.Y);
            Settings.SetInt("win.w", b.Width); Settings.SetInt("win.h", b.Height);
            Settings.Save();
            base.OnFormClosing(e);
        }
    }
}
