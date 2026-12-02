using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VisorFotos
{
    class PrintForm : Form
    {
        readonly Bitmap source;
        readonly List<Annot> annots;
        readonly string docName;

        PrinterSettings ps;
        PageSettings pgs;
        List<PaperSize> papers = new List<PaperSize>();
        bool landscape;
        Rectangle crop;
        float cropAspectLock; // proporción fijada por un tamaño exacto (0 = ninguna)

        readonly PagePreview preview = new PagePreview();
        readonly Panel side = new Panel();
        readonly ComboBox cbPrinter = new ComboBox(), cbPaper = new ComboBox(), cbPreset = new ComboBox();
        readonly NumericUpDown nudCopies = new NumericUpDown(), nudW = new NumericUpDown(), nudH = new NumericUpDown(),
                               nudX = new NumericUpDown(), nudY = new NumericUpDown(), nudMargin = new NumericUpDown();
        readonly CheckBox chkLock = new CheckBox(), chkFill = new CheckBox(), chkAnnots = new CheckBox(), chkMarks = new CheckBox(), chkBorder = new CheckBox();
        readonly Label lblCrop = new Label(), lblDpi = new Label(), lblWarn = new Label(), lblPaperInfo = new Label();
        Button btnPortrait, btnLandscape, btnPrint;
        bool updating;

        struct Preset { public string Name; public float A, B; public int Kind; } // Kind 0 personalizado, 1 ajustar, 2 página completa, 3 tamaño
        static readonly Preset[] Presets = {
            new Preset { Name = "Personalizado", Kind = 0 },
            new Preset { Name = "Ajustar al área imprimible", Kind = 1 },
            new Preset { Name = "Página completa", Kind = 2 },
            new Preset { Name = "Carné 3,5 × 4,5 cm", A = 35, B = 45, Kind = 3 },
            new Preset { Name = "9 × 13 cm", A = 90, B = 130, Kind = 3 },
            new Preset { Name = "10 × 15 cm", A = 100, B = 150, Kind = 3 },
            new Preset { Name = "13 × 18 cm", A = 130, B = 180, Kind = 3 },
            new Preset { Name = "15 × 20 cm", A = 150, B = 200, Kind = 3 },
            new Preset { Name = "20 × 25 cm", A = 200, B = 250, Kind = 3 },
            new Preset { Name = "20 × 30 cm", A = 200, B = 300, Kind = 3 },
            new Preset { Name = "A5 (14,8 × 21 cm)", A = 148, B = 210, Kind = 3 },
            new Preset { Name = "A4 (21 × 29,7 cm)", A = 210, B = 297, Kind = 3 },
        };

        public PrintForm(Bitmap source, List<Annot> annots, string name)
        {
            this.source = source;
            this.annots = new List<Annot>(annots);
            docName = name;
            crop = new Rectangle(0, 0, source.Width, source.Height);

            Text = "Imprimir — " + name;
            Icon = Program.AppIcon;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.UI;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(Theme.S(1200), wa.Width - 40), Math.Min(Theme.S(860), wa.Height - 40));
            MinimumSize = new Size(Theme.S(860), Theme.S(600));

            BuildSide();
            preview.Dock = DockStyle.Fill;
            preview.ImgChanged += (s, e) =>
            {
                bool resized = Math.Abs(preview.Img.Width - (float)nudW.Value * 10f) > 0.05f || Math.Abs(preview.Img.Height - (float)nudH.Value * 10f) > 0.05f;
                if (resized) SetPresetCustom();
                SyncFromPreview();
            };
            Controls.Add(preview);
            Controls.Add(right);

            LoadPrinters();
            chkMarks.Checked = Settings.GetBool("print.marks", false);
            chkBorder.Checked = Settings.GetBool("print.border", false);
            nudMargin.Value = (decimal)Math.Max(0, Math.Min(5, Settings.GetFloat("print.margin", 0.5f)));
            chkAnnots.Checked = this.annots.Count > 0;
            chkAnnots.Enabled = this.annots.Count > 0;
            chkFill.Checked = Settings.GetBool("print.fill", true);

            landscape = source.Width > source.Height;
            ApplyPaper();
            RenderThumb();
            updating = true; cbPreset.SelectedIndex = 1; updating = false;
            ApplyPreset();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
            Theme.DarkScrollbars(side);
        }

        // ================= interfaz =================
        int y;
        int Inner { get { return Theme.S(360) - SystemInformation.VerticalScrollBarWidth - Theme.S(36); } }
        int Left0 { get { return Theme.S(18); } }

        void Header(string t)
        {
            y += Theme.S(y == Theme.S(14) ? 0 : 14);
            var l = new Label { Text = t, Font = Theme.UITitle, ForeColor = Theme.Text, AutoSize = true, Location = new Point(Left0, y) };
            side.Controls.Add(l);
            y += Theme.S(28);
        }

        Label SmallLabel(string t, int x, int yy)
        {
            var l = new Label { Text = t, ForeColor = Theme.TextDim, AutoSize = true, Location = new Point(x, yy) };
            side.Controls.Add(l);
            return l;
        }

        void StyleCombo(ComboBox c)
        {
            Theme.DarkCombo(c);
            c.MaxDropDownItems = 16;
        }

        void StyleNud(NumericUpDown n, decimal min, decimal max, int dec, decimal inc)
        {
            n.Minimum = min; n.Maximum = max; n.DecimalPlaces = dec; n.Increment = inc;
            n.BackColor = Theme.Input; n.ForeColor = Theme.Text; n.BorderStyle = BorderStyle.FixedSingle;
            n.TextAlign = HorizontalAlignment.Right;
        }

        void StyleCheck(CheckBox c, string text)
        {
            c.Text = text; c.AutoSize = true; c.ForeColor = Theme.Text; c.FlatStyle = FlatStyle.Flat;
            c.FlatAppearance.BorderColor = Theme.Border; c.FlatAppearance.CheckedBackColor = Theme.AccentDark;
        }

        void BuildSide()
        {
            side.Dock = DockStyle.Right;
            side.Width = Theme.S(360);
            side.BackColor = Theme.Panel;
            side.AutoScroll = true;
            int W = Inner, L = Left0;
            int rowH = Theme.S(30);
            y = Theme.S(14);

            // --- Impresora ---
            Header("Impresora");
            StyleCombo(cbPrinter);
            cbPrinter.SetBounds(L, y, W, rowH); side.Controls.Add(cbPrinter);
            cbPrinter.SelectedIndexChanged += (s, e) => { if (!updating) ChangePrinter(cbPrinter.SelectedItem as string); };
            y += rowH + Theme.S(6);
            var prefs = Theme.MakeButton("Preferencias de la impresora…", false);
            prefs.SetBounds(L, y, W, Theme.S(30)); side.Controls.Add(prefs);
            prefs.Click += (s, e) => OpenPrinterPreferences();
            y += Theme.S(36);

            // --- Papel ---
            Header("Papel");
            StyleCombo(cbPaper);
            cbPaper.SetBounds(L, y, W, rowH); side.Controls.Add(cbPaper);
            cbPaper.SelectedIndexChanged += (s, e) => { if (!updating) { ApplyPaper(); ReapplyAfterPageChange(); } };
            y += rowH + Theme.S(8);
            int half = (W - Theme.S(6)) / 2;
            btnPortrait = Theme.MakeButton("Vertical", false);
            btnLandscape = Theme.MakeButton("Horizontal", false);
            btnPortrait.SetBounds(L, y, half, Theme.S(30));
            btnLandscape.SetBounds(L + half + Theme.S(6), y, half, Theme.S(30));
            btnPortrait.Click += (s, e) => { landscape = false; ApplyPaper(); ReapplyAfterPageChange(); };
            btnLandscape.Click += (s, e) => { landscape = true; ApplyPaper(); ReapplyAfterPageChange(); };
            side.Controls.Add(btnPortrait); side.Controls.Add(btnLandscape);
            y += Theme.S(38);
            SmallLabel("Copias", L, y + Theme.S(5));
            StyleNud(nudCopies, 1, 99, 0, 1);
            nudCopies.SetBounds(L + W - Theme.S(80), y, Theme.S(80), rowH); side.Controls.Add(nudCopies);
            y += rowH + Theme.S(4);
            lblPaperInfo.AutoSize = false; lblPaperInfo.ForeColor = Theme.TextDim; lblPaperInfo.Font = Theme.UISmall;
            lblPaperInfo.SetBounds(L, y, W, Theme.S(34)); side.Controls.Add(lblPaperInfo);
            y += Theme.S(34);

            // --- Recorte ---
            Header("Recorte");
            var btnCrop = Theme.MakeButton("Recortar foto…", false);
            btnCrop.SetBounds(L, y, half, Theme.S(30)); side.Controls.Add(btnCrop);
            btnCrop.Click += (s, e) => OpenCrop();
            var btnNoCrop = Theme.MakeButton("Quitar recorte", false);
            btnNoCrop.SetBounds(L + half + Theme.S(6), y, half, Theme.S(30)); side.Controls.Add(btnNoCrop);
            btnNoCrop.Click += (s, e) => { cropAspectLock = 0; SetCrop(new Rectangle(0, 0, source.Width, source.Height), true); };
            y += Theme.S(36);
            lblCrop.AutoSize = false; lblCrop.ForeColor = Theme.TextDim; lblCrop.SetBounds(L, y, W, Theme.S(20)); side.Controls.Add(lblCrop);
            y += Theme.S(22);

            // --- Tamaño ---
            Header("Tamaño de impresión");
            StyleCombo(cbPreset);
            foreach (var p in Presets) cbPreset.Items.Add(p.Name);
            cbPreset.SetBounds(L, y, W, rowH); side.Controls.Add(cbPreset);
            cbPreset.SelectedIndexChanged += (s, e) => { if (!updating) ApplyPreset(); };
            y += rowH + Theme.S(6);
            StyleCheck(chkFill, "Recortar para llenar el tamaño exacto");
            chkFill.Location = new Point(L, y); side.Controls.Add(chkFill);
            chkFill.CheckedChanged += (s, e) => { Settings.SetBool("print.fill", chkFill.Checked); if (!updating && cbPreset.SelectedIndex >= 0 && Presets[cbPreset.SelectedIndex].Kind >= 2) ApplyPreset(); };
            y += Theme.S(28);
            int nw = Theme.S(92);
            SmallLabel("Ancho", L, y);
            SmallLabel("Alto", L + nw + Theme.S(26), y);
            y += Theme.S(20);
            StyleNud(nudW, 0.5m, 500m, 1, 0.1m); StyleNud(nudH, 0.5m, 500m, 1, 0.1m);
            nudW.SetBounds(L, y, nw, rowH);
            var x = new Label { Text = "×", AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(L + nw + Theme.S(8), y + Theme.S(5)) };
            nudH.SetBounds(L + nw + Theme.S(26), y, nw, rowH);
            SmallLabel("cm", L + 2 * nw + Theme.S(32), y + Theme.S(5));
            side.Controls.Add(nudW); side.Controls.Add(x); side.Controls.Add(nudH);
            nudW.ValueChanged += (s, e) => OnSizeEdited(true);
            nudH.ValueChanged += (s, e) => OnSizeEdited(false);
            y += rowH + Theme.S(6);
            StyleCheck(chkLock, "Mantener proporción");
            chkLock.Checked = true;
            chkLock.Location = new Point(L, y); side.Controls.Add(chkLock);
            chkLock.CheckedChanged += (s, e) => { preview.Lock = chkLock.Checked; if (chkLock.Checked) OnSizeEdited(true); };
            y += Theme.S(28);
            lblDpi.AutoSize = false; lblDpi.SetBounds(L, y, W, Theme.S(20)); side.Controls.Add(lblDpi);
            y += Theme.S(22);

            // --- Posición ---
            Header("Posición en el papel");
            SmallLabel("Desde la izquierda", L, y);
            SmallLabel("Desde arriba", L + nw + Theme.S(26), y);
            y += Theme.S(20);
            StyleNud(nudX, -500m, 500m, 1, 0.1m); StyleNud(nudY, -500m, 500m, 1, 0.1m);
            nudX.SetBounds(L, y, nw, rowH); nudY.SetBounds(L + nw + Theme.S(26), y, nw, rowH);
            SmallLabel("cm", L + 2 * nw + Theme.S(32), y + Theme.S(5));
            side.Controls.Add(nudX); side.Controls.Add(nudY);
            nudX.ValueChanged += (s, e) => OnPosEdited();
            nudY.ValueChanged += (s, e) => OnPosEdited();
            y += rowH + Theme.S(10);

            // rejilla de alineación 3x3
            int cell = Theme.S(30), gx = L, gy = y;
            string[] arrows = { "↖", "↑", "↗", "←", "•", "→", "↙", "↓", "↘" };
            string[] tips = { "Arriba a la izquierda", "Arriba al centro", "Arriba a la derecha", "Centro a la izquierda", "Centrar en la hoja",
                              "Centro a la derecha", "Abajo a la izquierda", "Abajo al centro", "Abajo a la derecha" };
            var tt = new ToolTip();
            for (int i = 0; i < 9; i++)
            {
                int col = i % 3, row = i / 3;
                var b = Theme.MakeButton(arrows[i], false);
                b.Font = new Font("Segoe UI Symbol", 10f);
                b.Padding = Padding.Empty;
                b.SetBounds(gx + col * (cell + Theme.S(3)), gy + row * (cell + Theme.S(3)), cell, cell);
                b.Click += (s, e) => Align(col, row);
                tt.SetToolTip(b, tips[i]);
                b.AccessibleName = tips[i];
                side.Controls.Add(b);
            }
            int mx = gx + 3 * (cell + Theme.S(3)) + Theme.S(14);
            SmallLabel("Margen para alinear", mx, gy);
            StyleNud(nudMargin, 0m, 5m, 1, 0.1m);
            nudMargin.SetBounds(mx, gy + Theme.S(22), Theme.S(70), rowH);
            SmallLabel("cm", mx + Theme.S(76), gy + Theme.S(27));
            side.Controls.Add(nudMargin);
            nudMargin.ValueChanged += (s, e) => { Settings.SetFloat("print.margin", (float)nudMargin.Value); UpdatePreview(); };
            y = gy + 3 * (cell + Theme.S(3)) + Theme.S(4);
            var hint = SmallLabel("También puedes arrastrar la foto y sus esquinas en la vista previa.", L, y);
            hint.AutoSize = false; hint.Font = Theme.UISmall; hint.SetBounds(L, y, W, Theme.S(34));
            y += Theme.S(36);

            // --- Opciones ---
            Header("Opciones");
            StyleCheck(chkAnnots, "Incluir anotaciones");
            chkAnnots.Location = new Point(L, y); side.Controls.Add(chkAnnots);
            chkAnnots.CheckedChanged += (s, e) => { RenderThumb(); UpdatePreview(); };
            y += Theme.S(26);
            StyleCheck(chkMarks, "Marcas de corte (para recortar con tijera)");
            chkMarks.Location = new Point(L, y); side.Controls.Add(chkMarks);
            chkMarks.CheckedChanged += (s, e) => { Settings.SetBool("print.marks", chkMarks.Checked); UpdatePreview(); };
            y += Theme.S(26);
            StyleCheck(chkBorder, "Borde fino alrededor de la foto");
            chkBorder.Location = new Point(L, y); side.Controls.Add(chkBorder);
            chkBorder.CheckedChanged += (s, e) => { Settings.SetBool("print.border", chkBorder.Checked); UpdatePreview(); };
            y += Theme.S(30);
            lblWarn.AutoSize = false; lblWarn.ForeColor = Theme.Warn; lblWarn.SetBounds(L, y, W, Theme.S(36)); side.Controls.Add(lblWarn);
            y += Theme.S(40);

            side.Controls.Add(new Label { Location = new Point(0, y), Size = new Size(1, 1) });

            // --- Botones: fijos abajo, siempre a la vista aunque el panel se desplace ---
            var footer = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(106), BackColor = Theme.Panel };
            footer.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, 0, footer.Width, 0); };
            int fy = Theme.S(14);
            var winPrev = Theme.MakeButton("Vista previa de Windows", false);
            winPrev.SetBounds(L, fy, W, Theme.S(32)); footer.Controls.Add(winPrev);
            winPrev.Click += (s, e) => ShowWindowsPreview();
            fy += Theme.S(40);
            var cancel = Theme.MakeButton("Cancelar", false);
            btnPrint = Theme.MakeButton("Imprimir", true);
            cancel.SetBounds(L, fy, half, Theme.S(38));
            btnPrint.SetBounds(L + half + Theme.S(6), fy, half, Theme.S(38));
            cancel.Click += (s, e) => Close();
            btnPrint.Click += (s, e) => DoPrint();
            footer.Controls.Add(cancel); footer.Controls.Add(btnPrint);
            CancelButton = cancel;

            right.Dock = DockStyle.Right;
            right.Width = side.Width;
            side.Dock = DockStyle.Fill;
            right.Controls.Add(side);   // el primero se acomoda al final: ocupa lo que deja la barra de abajo
            right.Controls.Add(footer);
        }

        readonly Panel right = new Panel();

        // ================= impresora y papel =================
        void LoadPrinters()
        {
            updating = true;
            cbPrinter.Items.Clear();
            foreach (string p in PrinterSettings.InstalledPrinters) cbPrinter.Items.Add(p);
            updating = false;
            string def = new PrinterSettings().PrinterName;
            string saved = Settings.Get("print.printer", def);
            string pick = cbPrinter.Items.Contains(saved) ? saved : def;
            if (cbPrinter.Items.Count == 0)
            {
                ps = new PrinterSettings();
                MessageBox.Show(this, "No hay ninguna impresora instalada en Windows.", "Imprimir", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                pgs = new PageSettings(ps);
                return;
            }
            updating = true;
            cbPrinter.SelectedItem = cbPrinter.Items.Contains(pick) ? pick : cbPrinter.Items[0];
            updating = false;
            ChangePrinter(cbPrinter.SelectedItem as string, Settings.Get("print.paper", ""));
        }

        void ChangePrinter(string name) { ChangePrinter(name, PaperName()); }

        string PaperName()
        {
            int i = cbPaper.SelectedIndex;
            return i >= 0 && i < papers.Count ? papers[i].PaperName : "";
        }

        void ChangePrinter(string name, string wantedPaper)
        {
            if (name == null) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                ps = new PrinterSettings();
                ps.PrinterName = name;
                pgs = new PageSettings(ps);
                papers = new List<PaperSize>();
                // algunos controladores (p. ej. Konica Minolta) añaden un papel sin nombre de 0 × 0: no sirve para nada
                try
                {
                    foreach (PaperSize p in ps.PaperSizes)
                        if (p.Width > 0 && p.Height > 0 && !string.IsNullOrEmpty((p.PaperName ?? "").Trim())) papers.Add(p);
                }
                catch (Exception ex) { Log.Error("Leer los papeles de " + name, ex); }
                if (papers.Count == 0) papers.Add(new PaperSize("A4", 827, 1169));
                updating = true;
                cbPaper.Items.Clear();
                foreach (var p in papers)
                    cbPaper.Items.Add(p.PaperName + "  (" + Cm(p.Width * 0.254f) + " × " + Cm(p.Height * 0.254f) + " cm)");
                int idx = string.IsNullOrEmpty(wantedPaper) ? -1 : papers.FindIndex(p => p.PaperName == wantedPaper);
                if (idx < 0)
                {
                    PaperSize d = null;
                    try { d = ps.DefaultPageSettings.PaperSize; } catch { }
                    if (d != null && !string.IsNullOrEmpty(d.PaperName)) idx = papers.FindIndex(p => p.PaperName == d.PaperName);
                    // si el predeterminado no tiene nombre, se busca uno del mismo tamaño
                    if (idx < 0 && d != null && d.Width > 0) idx = papers.FindIndex(p => Math.Abs(p.Width - d.Width) <= 2 && Math.Abs(p.Height - d.Height) <= 2);
                }
                if (idx < 0) idx = papers.FindIndex(p => p.Kind == PaperKind.A4);
                if (idx < 0) idx = 0;
                cbPaper.SelectedIndex = idx;
                updating = false;
                Settings.Set("print.printer", name);
                if (preview.PaperW > 0 && source != null) { ApplyPaper(); ReapplyAfterPageChange(); }
            }
            finally { updating = false; Cursor = Cursors.Default; }
        }

        static string Cm(float mm) { return (mm / 10f).ToString("0.#"); }

        PaperSize CurrentPaper { get { int i = cbPaper.SelectedIndex; return i >= 0 && i < papers.Count ? papers[i] : papers[0]; } }

        [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr hdc, int index);

        void ApplyPaper()
        {
            if (ps == null) return;
            var paper = CurrentPaper;
            Settings.Set("print.paper", paper.PaperName);
            pgs.PaperSize = paper;
            pgs.Landscape = landscape;
            pgs.Margins = new Margins(0, 0, 0, 0);
            float pw = paper.Width * 0.254f, ph = paper.Height * 0.254f;
            if (landscape) { float t = pw; pw = ph; ph = t; }
            RectangleF printable = new RectangleF(0, 0, pw, ph);
            bool measured = false;
            try
            {
                using (var g = ps.CreateMeasurementGraphics(pgs))
                {
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        float dx = GetDeviceCaps(hdc, 88), dy = GetDeviceCaps(hdc, 90);
                        float physW = GetDeviceCaps(hdc, 110) * 25.4f / dx, physH = GetDeviceCaps(hdc, 111) * 25.4f / dy;
                        float offX = GetDeviceCaps(hdc, 112) * 25.4f / dx, offY = GetDeviceCaps(hdc, 113) * 25.4f / dy;
                        float horz = GetDeviceCaps(hdc, 8) * 25.4f / dx, vert = GetDeviceCaps(hdc, 10) * 25.4f / dy;
                        if (physW > 10 && physH > 10 && (physW > physH) == (pw > ph)) { pw = physW; ph = physH; }
                        printable = new RectangleF(offX, offY, Math.Min(horz, pw - offX), Math.Min(vert, ph - offY));
                        measured = true;
                    }
                    finally { g.ReleaseHdc(hdc); }
                }
            }
            catch { }
            if (!measured)
            {
                try
                {
                    var pa = pgs.PrintableArea;
                    printable = new RectangleF(pgs.HardMarginX * 0.254f, pgs.HardMarginY * 0.254f, pa.Width * 0.254f, pa.Height * 0.254f);
                    if (landscape && printable.Width < printable.Height)
                        printable = new RectangleF(printable.Y, printable.X, printable.Height, printable.Width);
                }
                catch { }
            }
            preview.PaperW = pw; preview.PaperH = ph; preview.Printable = printable;
            btnPortrait.BackColor = !landscape ? Theme.AccentDark : Theme.Input;
            btnLandscape.BackColor = landscape ? Theme.AccentDark : Theme.Input;
            float ml = printable.Left, mt = printable.Top, mr = pw - printable.Right, mb = ph - printable.Bottom;
            lblPaperInfo.Text = "Zona no imprimible de la impresora: " + Mm(ml) + " / " + Mm(mt) + " / " + Mm(mr) + " / " + Mm(mb) + " mm (izq / arriba / der / abajo)";
        }

        static string Mm(float v) { return Math.Max(0, v).ToString("0.#"); }

        void ReapplyAfterPageChange()
        {
            var k = Presets[Math.Max(0, cbPreset.SelectedIndex)].Kind;
            if (k == 1 || k == 2) ApplyPreset();
            else
            {
                // mantener tamaño y posición; si ya no cabe en el papel, encoger y centrar
                var r = preview.Img;
                bool fits = r.Left >= -0.1f && r.Top >= -0.1f && r.Right <= preview.PaperW + 0.1f && r.Bottom <= preview.PaperH + 0.1f;
                if (!fits)
                {
                    float s = Math.Min(1f, Math.Min(preview.PaperW / r.Width, preview.PaperH / r.Height));
                    r.Width *= s; r.Height *= s;
                    preview.Img = r;
                    AlignInternal(1, 1);
                }
                SyncFromPreview();
            }
        }

        // ---- Preferencias del controlador de la impresora ----
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool OpenPrinter(string name, out IntPtr h, IntPtr defaults);
        [DllImport("winspool.drv", SetLastError = true)]
        static extern bool ClosePrinter(IntPtr h);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int DocumentProperties(IntPtr hwnd, IntPtr hPrinter, string device, IntPtr outDm, IntPtr inDm, int mode);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);

        void OpenPrinterPreferences()
        {
            if (ps == null) return;
            IntPtr hPrinter;
            if (!OpenPrinter(ps.PrinterName, out hPrinter, IntPtr.Zero)) { MessageBox.Show(this, "No se pudo abrir la impresora.", "Imprimir"); return; }
            IntPtr hDevMode = IntPtr.Zero, outBuf = IntPtr.Zero;
            try
            {
                ps.Copies = (short)nudCopies.Value;
                hDevMode = ps.GetHdevmode(pgs);
                IntPtr pIn = GlobalLock(hDevMode);
                int size = DocumentProperties(Handle, hPrinter, ps.PrinterName, IntPtr.Zero, IntPtr.Zero, 0);
                if (size <= 0) return;
                outBuf = Marshal.AllocHGlobal(size);
                int r = DocumentProperties(Handle, hPrinter, ps.PrinterName, outBuf, pIn, 14); // IN_BUFFER | PROMPT | OUT_BUFFER
                GlobalUnlock(hDevMode);
                if (r == 1)
                {
                    ps.SetHdevmode(outBuf);
                    pgs.SetHdevmode(outBuf);
                    landscape = pgs.Landscape;
                    nudCopies.Value = Math.Max(1, Math.Min(99, (int)ps.Copies));
                    string pn = pgs.PaperSize.PaperName;
                    int idx = papers.FindIndex(p => p.PaperName == pn);
                    if (idx < 0) idx = papers.FindIndex(p => p.RawKind == pgs.PaperSize.RawKind);
                    updating = true;
                    if (idx >= 0) cbPaper.SelectedIndex = idx;
                    updating = false;
                    ApplyPaper();
                    ReapplyAfterPageChange();
                }
            }
            catch (Exception ex) { MessageBox.Show(this, "No se pudieron abrir las preferencias:\n" + ex.Message, "Imprimir"); }
            finally
            {
                if (hDevMode != IntPtr.Zero) GlobalFree(hDevMode);
                if (outBuf != IntPtr.Zero) Marshal.FreeHGlobal(outBuf);
                ClosePrinter(hPrinter);
            }
        }

        // ================= recorte =================
        void OpenCrop()
        {
            using (var disp = chkAnnots.Checked ? Annot.Flatten(source, annots) : null)
            using (var cf = new CropForm(disp ?? source, crop, cropAspectLock))
            {
                if (cf.ShowDialog(this) != DialogResult.OK) return;
                var c = cf.Crop;
                c.Intersect(new Rectangle(0, 0, source.Width, source.Height));
                if (c.Width < 4 || c.Height < 4) return;
                if (cropAspectLock > 0 && Math.Abs((float)c.Width / c.Height - cropAspectLock) > 0.02f)
                {
                    cropAspectLock = 0;
                    SetPresetCustom();
                }
                SetCrop(c, false);
            }
        }

        void SetCrop(Rectangle c, bool userReset)
        {
            crop = c;
            RenderThumb();
            float aspect = (float)crop.Width / crop.Height;
            preview.Aspect = aspect;
            var k = Presets[Math.Max(0, cbPreset.SelectedIndex)].Kind;
            if (userReset && k == 3 && chkFill.Checked) { SetPresetCustom(); k = 0; }
            if (k == 1 || (k == 2 && !chkFill.Checked)) { ApplyPreset(); return; }
            var r = preview.Img;
            var center = new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);
            if (chkLock.Checked)
            {
                float w = r.Width, h = w / aspect;
                // si al conservar el ancho no cabe, conservar el alto
                if (h > preview.PaperH) { h = r.Height; w = h * aspect; }
                FitToBox(ref w, ref h, preview.PaperW, preview.PaperH);
                r = new RectangleF(center.X - w / 2, center.Y - h / 2, w, h);
            }
            preview.Img = r;
            SyncFromPreview();
        }

        static void FitToBox(ref float w, ref float h, float bw, float bh)
        {
            float s = Math.Min(1f, Math.Min(bw / w, bh / h));
            w *= s; h *= s;
        }

        Rectangle MaxCrop(float aspect)
        {
            float w = source.Width, h = w / aspect;
            if (h > source.Height) { h = source.Height; w = h * aspect; }
            int iw = Math.Max(1, (int)Math.Round(w)), ih = Math.Max(1, (int)Math.Round(h));
            return new Rectangle((source.Width - iw) / 2, (source.Height - ih) / 2, iw, ih);
        }

        void RenderThumb()
        {
            var old = preview.Thumb;
            preview.Thumb = RenderCrop(1400);
            if (old != null) old.Dispose();
            preview.Invalidate();
        }

        Bitmap RenderCrop(int maxDim)
        {
            float s = maxDim > 0 ? Math.Min(1f, (float)maxDim / Math.Max(crop.Width, crop.Height)) : 1f;
            int w = Math.Max(1, (int)Math.Round(crop.Width * s)), h = Math.Max(1, (int)Math.Round(crop.Height * s));
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var ia = new ImageAttributes())
            {
                g.Clear(Color.White);
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = s < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(source, new Rectangle(0, 0, w, h), crop.X, crop.Y, crop.Width, crop.Height, GraphicsUnit.Pixel, ia);
                if (chkAnnots.Checked && annots.Count > 0)
                {
                    g.PixelOffsetMode = PixelOffsetMode.Default;
                    g.ScaleTransform(s, s);
                    g.TranslateTransform(-crop.X, -crop.Y);
                    Annot.DrawAll(g, annots);
                }
            }
            return bmp;
        }

        // ================= tamaño y posición =================
        void SetPresetCustom()
        {
            if (cbPreset.SelectedIndex == 0) return;
            updating = true; cbPreset.SelectedIndex = 0; updating = false;
            cropAspectLock = 0;
        }

        RectangleF AlignBox()
        {
            float m = (float)nudMargin.Value * 10f;
            var p = preview.Printable;
            float l = Math.Max(m, p.Left), t = Math.Max(m, p.Top);
            float r = Math.Min(preview.PaperW - m, p.Right), b = Math.Min(preview.PaperH - m, p.Bottom);
            if (r - l < 10) { l = p.Left; r = p.Right; }
            if (b - t < 10) { t = p.Top; b = p.Bottom; }
            return RectangleF.FromLTRB(l, t, r, b);
        }

        void ApplyPreset()
        {
            int i = Math.Max(0, cbPreset.SelectedIndex);
            var p = Presets[i];
            if (p.Kind == 0) return;
            float pw = preview.PaperW, ph = preview.PaperH;
            var box = AlignBox();
            float aspect = (float)crop.Width / crop.Height;
            float w, h;
            if (p.Kind == 1)
            {
                if (cropAspectLock > 0) { cropAspectLock = 0; }
                w = box.Width; h = w / aspect;
                if (h > box.Height) { h = box.Height; w = h * aspect; }
                preview.Img = new RectangleF((pw - w) / 2, (ph - h) / 2, w, h);
            }
            else
            {
                float bw, bh;
                if (p.Kind == 2) { bw = pw; bh = ph; }
                else
                {
                    bool photoLandscape = crop.Width >= crop.Height;
                    if (cropAspectLock > 0) photoLandscape = cropAspectLock >= 1;
                    bw = photoLandscape ? Math.Max(p.A, p.B) : Math.Min(p.A, p.B);
                    bh = photoLandscape ? Math.Min(p.A, p.B) : Math.Max(p.A, p.B);
                }
                if (chkFill.Checked)
                {
                    float target = bw / bh;
                    if (Math.Abs(aspect - target) > 0.005f)
                    {
                        crop = MaxCrop(target);
                        RenderThumb();
                        aspect = target;
                    }
                    cropAspectLock = target;
                    w = bw; h = bh;
                }
                else
                {
                    cropAspectLock = 0;
                    w = bw; h = w / aspect;
                    if (h > bh) { h = bh; w = h * aspect; }
                }
                if (p.Kind == 2 && chkFill.Checked) preview.Img = new RectangleF(0, 0, w, h);
                else preview.Img = new RectangleF((pw - w) / 2, (ph - h) / 2, w, h);
            }
            preview.Aspect = aspect;
            SyncFromPreview();
        }

        void Align(int col, int row)
        {
            AlignInternal(col, row);
            SyncFromPreview();
        }

        void AlignInternal(int col, int row)
        {
            var box = AlignBox();
            var r = preview.Img;
            if (col == 0) r.X = box.Left; else if (col == 1) r.X = (preview.PaperW - r.Width) / 2; else r.X = box.Right - r.Width;
            if (row == 0) r.Y = box.Top; else if (row == 1) r.Y = (preview.PaperH - r.Height) / 2; else r.Y = box.Bottom - r.Height;
            preview.Img = r;
        }

        void OnSizeEdited(bool widthChanged)
        {
            if (updating) return;
            SetPresetCustom();
            var r = preview.Img;
            float aspect = (float)crop.Width / crop.Height;
            float w = (float)nudW.Value * 10f, h = (float)nudH.Value * 10f;
            if (chkLock.Checked)
            {
                if (widthChanged) h = w / aspect; else w = h * aspect;
            }
            // conserva el centro
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            preview.Img = new RectangleF(cx - w / 2, cy - h / 2, w, h);
            SyncFromPreview();
        }

        void OnPosEdited()
        {
            if (updating) return;
            var r = preview.Img;
            r.X = (float)nudX.Value * 10f; r.Y = (float)nudY.Value * 10f;
            preview.Img = r;
            UpdatePreview();
        }

        static decimal Clamp(NumericUpDown n, float v)
        {
            decimal d = (decimal)Math.Round(v, 3);
            return Math.Max(n.Minimum, Math.Min(n.Maximum, d));
        }

        void SyncFromPreview()
        {
            updating = true;
            var r = preview.Img;
            nudW.Value = Clamp(nudW, r.Width / 10f);
            nudH.Value = Clamp(nudH, r.Height / 10f);
            nudX.Value = Clamp(nudX, r.X / 10f);
            nudY.Value = Clamp(nudY, r.Y / 10f);
            updating = false;
            UpdatePreview();
        }

        void UpdatePreview()
        {
            chkFill.Enabled = Presets[Math.Max(0, cbPreset.SelectedIndex)].Kind >= 2;
            preview.Marks = chkMarks.Checked;
            preview.Border = chkBorder.Checked;
            preview.Lock = chkLock.Checked;
            preview.Aspect = (float)crop.Width / crop.Height;
            preview.Snap = AlignBox();
            var r = preview.Img;

            bool full = crop.X == 0 && crop.Y == 0 && crop.Width == source.Width && crop.Height == source.Height;
            lblCrop.Text = full ? "Foto completa (" + source.Width + " × " + source.Height + " px)"
                                : "Recortada a " + crop.Width + " × " + crop.Height + " px";

            float dpi = r.Width > 0 ? crop.Width / (r.Width / 25.4f) : 0;
            string q; Color qc = Theme.TextDim;
            if (dpi >= 250) q = "excelente";
            else if (dpi >= 150) q = "buena";
            else if (dpi >= 100) { q = "aceptable"; qc = Theme.Warn; }
            else { q = "baja, puede verse pixelada"; qc = Theme.Warn; }
            lblDpi.Text = "Resolución: " + Math.Round(dpi) + " ppp — " + q;
            lblDpi.ForeColor = qc;

            var page = new RectangleF(0, 0, preview.PaperW, preview.PaperH);
            const float tol = 0.2f;
            string warn = "";
            if (r.Left < -tol || r.Top < -tol || r.Right > page.Right + tol || r.Bottom > page.Bottom + tol)
                warn = "⚠ La foto se sale del papel: la parte de fuera no se imprimirá.";
            else
            {
                var p = preview.Printable;
                if (r.Left < p.Left - tol || r.Top < p.Top - tol || r.Right > p.Right + tol || r.Bottom > p.Bottom + tol)
                    warn = "⚠ Parte de la foto cae en la zona que esta impresora no puede imprimir (rayada).";
            }
            lblWarn.Text = warn;
            preview.Invalidate();
        }

        // ================= impresión =================
        PrintDocument MakeDocument()
        {
            var doc = new PrintDocument();
            doc.PrinterSettings = ps;
            ps.Copies = (short)nudCopies.Value;
            doc.DocumentName = docName;
            doc.OriginAtMargins = false;
            var page = (PageSettings)pgs.Clone();
            page.PaperSize = CurrentPaper;
            page.Landscape = landscape;
            page.Margins = new Margins(0, 0, 0, 0);
            doc.DefaultPageSettings = page;

            Bitmap full = null;
            var rect = preview.Img;
            bool marks = chkMarks.Checked, border = chkBorder.Checked;
            doc.BeginPrint += (s, e) => { full = RenderCrop(0); };
            doc.EndPrint += (s, e) => { if (full != null) { full.Dispose(); full = null; } };
            doc.PrintPage += (s, e) =>
            {
                var g = e.Graphics;
                float offX = 0, offY = 0;
                if (!doc.PrintController.IsPreview)
                {
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        float dx = GetDeviceCaps(hdc, 88), dy = GetDeviceCaps(hdc, 90);
                        offX = GetDeviceCaps(hdc, 112) * 25.4f / dx;
                        offY = GetDeviceCaps(hdc, 113) * 25.4f / dy;
                    }
                    finally { g.ReleaseHdc(hdc); }
                }
                g.PageUnit = GraphicsUnit.Millimeter;
                g.TranslateTransform(-offX, -offY);
                PagePreview.DrawPhoto(g, full, rect, marks, border, 0.12f);
                e.HasMorePages = false;
            };
            return doc;
        }

        void DoPrint()
        {
            if (ps == null || !ps.IsValid) { MessageBox.Show(this, "La impresora seleccionada no está disponible.", "Imprimir", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            try
            {
                Cursor = Cursors.WaitCursor;
                btnPrint.Enabled = false;
                using (var doc = MakeDocument()) doc.Print();
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "No se pudo imprimir:\n" + ex.Message, "Imprimir", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Cursor = Cursors.Default; btnPrint.Enabled = true; }
        }

        void ShowWindowsPreview()
        {
            using (var doc = MakeDocument())
            using (var dlg = new PrintPreviewDialog())
            {
                dlg.Document = doc;
                dlg.UseAntiAlias = true;
                dlg.Icon = Program.AppIcon;
                dlg.Text = "Vista previa — " + docName;
                dlg.WindowState = FormWindowState.Maximized;
                dlg.ShowDialog(this);
            }
        }

        // Para pruebas: genera la página tal como sale por la impresora
        public Bitmap RenderPreviewPage(float pxPerMm)
        {
            using (var doc = MakeDocument())
            {
                var ctl = new PreviewPrintController();
                doc.PrintController = ctl;
                doc.Print();
                var info = ctl.GetPreviewPageInfo();
                var meta = info[0].Image;
                int w = (int)(preview.PaperW * pxPerMm), h = (int)(preview.PaperH * pxPerMm);
                var bmp = new Bitmap(w, h);
                using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.DrawImage(meta, 0, 0, w, h); }
                return bmp;
            }
        }

        public bool TestPrintPdf(string path)
        {
            const string pdf = "Microsoft Print to PDF";
            if (!cbPrinter.Items.Contains(pdf)) return false;
            string prevPrinter = Settings.Get("print.printer", ""), prevPaper = Settings.Get("print.paper", "");
            try
            {
                cbPrinter.SelectedItem = pdf;
                ps.PrintToFile = true;
                ps.PrintFileName = path;
                using (var doc = MakeDocument())
                {
                    doc.PrintController = new StandardPrintController();
                    doc.Print();
                }
            }
            finally { Settings.Set("print.printer", prevPrinter); Settings.Set("print.paper", prevPaper); }
            return true;
        }

        public void TestSetup(int presetIndex, int col, int row, bool marks)
        {
            cbPreset.SelectedIndex = presetIndex;
            chkMarks.Checked = marks;
            Align(col, row);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && preview.Thumb != null) { preview.Thumb.Dispose(); preview.Thumb = null; }
            base.Dispose(disposing);
        }
    }

    // ================= vista previa de la página =================
    class PagePreview : Control
    {
        public float PaperW, PaperH;
        public RectangleF Printable, Img, Snap;
        public Bitmap Thumb;
        public bool Lock = true, Marks, Border;
        public float Aspect = 1;
        public event EventHandler ImgChanged;

        float scale; PointF origin;
        int mode; int cx, cy; // 1 mover, 2 esquina
        PointF startMm; RectangleF startImg;
        bool guideX, guideY, dragging;

        public PagePreview()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }

        void Layout_()
        {
            float pad = Theme.SF(36);
            if (PaperW <= 0 || PaperH <= 0) { scale = 1; return; }
            scale = Math.Max(0.01f, Math.Min((Width - 2 * pad) / PaperW, (Height - 2 * pad - Theme.SF(20)) / PaperH));
            origin = new PointF((Width - PaperW * scale) / 2f, (Height - PaperH * scale - Theme.SF(20)) / 2f);
        }

        PointF ToMm(Point p) { return new PointF((p.X - origin.X) / scale, (p.Y - origin.Y) / scale); }
        RectangleF ToScr(RectangleF r) { return new RectangleF(origin.X + r.X * scale, origin.Y + r.Y * scale, r.Width * scale, r.Height * scale); }

        public static void DrawPhoto(Graphics g, Bitmap bmp, RectangleF r, bool marks, bool border, float minPen)
        {
            if (bmp != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    var pts = new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom) };
                    g.DrawImage(bmp, pts, new RectangleF(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel, ia);
                }
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
            if (border)
                using (var p = new Pen(Color.FromArgb(90, 90, 90), Math.Max(0.2f, minPen)))
                    g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            if (marks)
            {
                float gap = 2f, len = 5f;
                using (var p = new Pen(Color.Black, Math.Max(0.15f, minPen)))
                {
                    foreach (var x in new[] { r.Left, r.Right })
                        foreach (var sy in new[] { -1, 1 })
                        {
                            float y0 = sy < 0 ? r.Top - gap : r.Bottom + gap;
                            g.DrawLine(p, x, y0, x, y0 + sy * len);
                        }
                    foreach (var y in new[] { r.Top, r.Bottom })
                        foreach (var sx in new[] { -1, 1 })
                        {
                            float x0 = sx < 0 ? r.Left - gap : r.Right + gap;
                            g.DrawLine(p, x0, y, x0 + sx * len, y);
                        }
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (PaperW <= 0) return;
            Layout_();
            var page = ToScr(new RectangleF(0, 0, PaperW, PaperH));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 1; i <= 6; i++)
                using (var b = new SolidBrush(Color.FromArgb(14, 0, 0, 0)))
                    g.FillRectangle(b, page.X - i + Theme.SF(2), page.Y - i + Theme.SF(4), page.Width + 2 * i, page.Height + 2 * i);
            g.FillRectangle(Brushes.White, page);

            // zona no imprimible
            var pr = ToScr(Printable);
            using (var reg = new Region(page))
            {
                reg.Exclude(pr);
                using (var hb = new HatchBrush(HatchStyle.WideDownwardDiagonal, Color.FromArgb(55, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)))
                    g.FillRegion(hb, reg);
            }

            // foto (en milímetros)
            var st = g.Save();
            g.SetClip(page);
            g.TranslateTransform(origin.X, origin.Y);
            g.ScaleTransform(scale, scale);
            DrawPhoto(g, Thumb, Img, Marks, Border, 1f / scale);
            g.Restore(st);

            using (var p = new Pen(Color.FromArgb(150, 120, 120, 120), 1f) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(p, pr.X, pr.Y, pr.Width, pr.Height);

            // marco de selección y asas
            var ir = ToScr(Img);
            using (var p = new Pen(Theme.AccentDark, Theme.SF(1.5f)))
                g.DrawRectangle(p, ir.X, ir.Y, ir.Width, ir.Height);
            float hs = Theme.SF(9);
            foreach (var x in new[] { ir.Left, ir.Right })
                foreach (var y in new[] { ir.Top, ir.Bottom })
                {
                    var hr = new RectangleF(x - hs / 2, y - hs / 2, hs, hs);
                    g.FillRectangle(Brushes.White, hr);
                    using (var p = new Pen(Theme.AccentDark, Theme.SF(1.5f))) g.DrawRectangle(p, hr.X, hr.Y, hr.Width, hr.Height);
                }

            if (dragging)
            {
                using (var p = new Pen(Color.FromArgb(230, 0, 140, 255), 1f) { DashStyle = DashStyle.Dash })
                {
                    if (guideX) { float x = origin.X + PaperW / 2 * scale; g.DrawLine(p, x, page.Top, x, page.Bottom); }
                    if (guideY) { float yv = origin.Y + PaperH / 2 * scale; g.DrawLine(p, page.Left, yv, page.Right, yv); }
                }
                string txt = (Img.Width / 10f).ToString("0.0") + " × " + (Img.Height / 10f).ToString("0.0") + " cm   ·   " +
                             (Img.X / 10f).ToString("0.0") + ", " + (Img.Y / 10f).ToString("0.0") + " cm";
                var sz = g.MeasureString(txt, Theme.UISmall);
                var lr = new RectangleF(ir.X + ir.Width / 2 - sz.Width / 2 - Theme.SF(8), ir.Bottom + Theme.SF(10), sz.Width + Theme.SF(16), sz.Height + Theme.SF(6));
                using (var path = Theme.RoundRect(lr, Theme.SF(5)))
                using (var b = new SolidBrush(Color.FromArgb(230, 30, 30, 30))) g.FillPath(b, path);
                using (var b = new SolidBrush(Color.White)) g.DrawString(txt, Theme.UISmall, b, lr.X + Theme.SF(8), lr.Y + Theme.SF(3));
            }

            string pinfo = (PaperW / 10f).ToString("0.#") + " × " + (PaperH / 10f).ToString("0.#") + " cm   ·   rayado: zona que la impresora no puede imprimir";
            using (var b = new SolidBrush(Theme.TextDim))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString(pinfo, Theme.UISmall, b, new RectangleF(0, page.Bottom + Theme.SF(12), Width, Theme.SF(20)), sf);
        }

        bool HitCorner(Point p, out int hx, out int hy)
        {
            var ir = ToScr(Img);
            float tol = Theme.SF(9);
            hx = Math.Abs(p.X - ir.Left) <= tol ? -1 : Math.Abs(p.X - ir.Right) <= tol ? 1 : 0;
            hy = Math.Abs(p.Y - ir.Top) <= tol ? -1 : Math.Abs(p.Y - ir.Bottom) <= tol ? 1 : 0;
            return hx != 0 && hy != 0;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || PaperW <= 0) return;
            Layout_();
            startMm = ToMm(e.Location); startImg = Img;
            if (HitCorner(e.Location, out cx, out cy)) mode = 2;
            else if (ToScr(Img).Contains(e.Location)) mode = 1;
            else mode = 0;
            dragging = mode != 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (PaperW <= 0) return;
            Layout_();
            if (mode == 0)
            {
                int hx, hy;
                if (HitCorner(e.Location, out hx, out hy)) Cursor = hx == hy ? Cursors.SizeNWSE : Cursors.SizeNESW;
                else Cursor = ToScr(Img).Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
                return;
            }
            var m = ToMm(e.Location);
            float snapTol = Theme.SF(7) / scale;
            if (mode == 1)
            {
                float x = startImg.X + m.X - startMm.X, y = startImg.Y + m.Y - startMm.Y;
                guideX = guideY = false;
                if ((ModifierKeys & Keys.Alt) == 0)
                {
                    float ccx = x + Img.Width / 2 - PaperW / 2;
                    if (Math.Abs(ccx) < snapTol) { x = PaperW / 2 - Img.Width / 2; guideX = true; }
                    else if (Math.Abs(x - Snap.Left) < snapTol) x = Snap.Left;
                    else if (Math.Abs(x + Img.Width - Snap.Right) < snapTol) x = Snap.Right - Img.Width;
                    float ccy = y + Img.Height / 2 - PaperH / 2;
                    if (Math.Abs(ccy) < snapTol) { y = PaperH / 2 - Img.Height / 2; guideY = true; }
                    else if (Math.Abs(y - Snap.Top) < snapTol) y = Snap.Top;
                    else if (Math.Abs(y + Img.Height - Snap.Bottom) < snapTol) y = Snap.Bottom - Img.Height;
                }
                Img = new RectangleF(x, y, Img.Width, Img.Height);
            }
            else
            {
                var anchor = new PointF(cx < 0 ? startImg.Right : startImg.Left, cy < 0 ? startImg.Bottom : startImg.Top);
                float w = Math.Max(5f, cx > 0 ? m.X - anchor.X : anchor.X - m.X);
                float h = Math.Max(5f, cy > 0 ? m.Y - anchor.Y : anchor.Y - m.Y);
                if (Lock && Aspect > 0)
                {
                    if (w / h > Aspect) h = w / Aspect; else w = h * Aspect;
                }
                float x = cx > 0 ? anchor.X : anchor.X - w;
                float y = cy > 0 ? anchor.Y : anchor.Y - h;
                Img = new RectangleF(x, y, w, h);
                guideX = guideY = false;
            }
            if (ImgChanged != null) ImgChanged(this, EventArgs.Empty);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            mode = 0; dragging = false; guideX = guideY = false;
            Invalidate();
        }
    }
}
