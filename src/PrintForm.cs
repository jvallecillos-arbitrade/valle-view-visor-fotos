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
        readonly ComboBox cbPrinter = new DarkComboBox(), cbPaper = new DarkComboBox(), cbPreset = new DarkComboBox(), cbLayout = new DarkComboBox();
        readonly NumericUpDown nudCopies = new NumericUpDown(), nudW = new NumericUpDown(), nudH = new NumericUpDown(),
                               nudX = new NumericUpDown(), nudY = new NumericUpDown(), nudMargin = new NumericUpDown(),
                               nudCols = new NumericUpDown(), nudRows = new NumericUpDown(), nudGap = new NumericUpDown();
        readonly CheckBox chkLock = new DarkCheck(), chkFill = new DarkCheck(), chkAnnots = new DarkCheck(), chkMarks = new DarkCheck(), chkBorder = new DarkCheck();
        readonly Label lblCrop = new Label(), lblDpi = new Label(), lblWarn = new Label(), lblPaperInfo = new Label(), lblLayout = new Label();
        Label lblCopies, lblPosHint;
        readonly Segmented segOrient = new Segmented("Vertical", "Horizontal");
        readonly List<Control> posControls = new List<Control>(), gridControls = new List<Control>();
        Button btnPrint;
        bool updating;

        // varias fotos por hoja: null = una sola foto, colocada a mano
        List<RectangleF> cells;
        int lastLayout;
        static readonly int[] PerPage = { 2, 3, 4, 6, 8, 9, 10, 12, 15, 16, 20, 24, 30 };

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
            updating = true;
            nudGap.Value = (decimal)Math.Max(0, Math.Min(5, Settings.GetFloat("print.gap", 0.3f)));
            nudCols.Value = Math.Max(1, Math.Min(10, Settings.GetInt("print.cols", 2)));
            nudRows.Value = Math.Max(1, Math.Min(10, Settings.GetInt("print.rows", 2)));
            cbLayout.SelectedIndex = 0;
            updating = false;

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
        int Inner { get { return Theme.S(372) - SystemInformation.VerticalScrollBarWidth - Theme.S(40); } }
        int Left0 { get { return Theme.S(20); } }
        bool firstHeader = true;

        // título de sección; las secciones se separan con una línea fina
        void Header(string t)
        {
            if (!firstHeader)
            {
                y += Theme.S(14);
                side.Controls.Add(new Label { BackColor = Theme.Line, Location = new Point(Left0, y), Size = new Size(Inner, 1) });
                y += Theme.S(14);
            }
            else y += Theme.S(4);
            firstHeader = false;
            var l = new Label { Text = t, Font = Theme.UITitle, ForeColor = Theme.Text, AutoSize = true, Location = new Point(Left0 - Theme.S(2), y) };
            side.Controls.Add(l);
            y += Theme.S(30);
        }

        Label SmallLabel(string t, int x, int yy)
        {
            var l = new Label { Text = t, ForeColor = Theme.TextDim, AutoSize = true, Location = new Point(x, yy) };
            side.Controls.Add(l);
            return l;
        }

        void StyleCombo(ComboBox c)
        {
            c.ItemHeight = Theme.S(24);
            c.MaxDropDownItems = 16;
        }

        void StyleNud(NumericUpDown n, decimal min, decimal max, int dec, decimal inc)
        {
            n.Minimum = min; n.Maximum = max; n.DecimalPlaces = dec; n.Increment = inc;
            n.TextAlign = HorizontalAlignment.Right;
        }

        NumField AddNum(NumericUpDown n, int x, int yy, int w)
        {
            var f = new NumField(n);
            f.SetBounds(x, yy, w, Theme.S(30));
            side.Controls.Add(f);
            return f;
        }

        void StyleCheck(CheckBox c, string text)
        {
            c.Text = text; c.AutoSize = false;
            c.Size = new Size(Inner, Theme.S(26));
        }

        void BuildSide()
        {
            side.Dock = DockStyle.Right;
            side.Width = Theme.S(372);
            side.BackColor = Theme.Panel;
            side.AutoScroll = true;
            int W = Inner, L = Left0;
            int rowH = Theme.S(30), gapS = Theme.S(8);
            int half = (W - gapS) / 2;
            y = Theme.S(16);

            // --- Impresora ---
            Header("Impresora");
            StyleCombo(cbPrinter);
            cbPrinter.SetBounds(L, y, W, rowH); side.Controls.Add(cbPrinter);
            cbPrinter.SelectedIndexChanged += (s, e) => { if (!updating) ChangePrinter(cbPrinter.SelectedItem as string); };
            y += rowH + gapS;
            var prefs = Theme.MakeButton("Preferencias de la impresora…", false);
            ((RoundButton)prefs).Ghost = true;
            prefs.SetBounds(L, y, W, rowH); side.Controls.Add(prefs);
            prefs.Click += (s, e) => OpenPrinterPreferences();
            y += rowH;

            // --- Papel ---
            Header("Papel");
            StyleCombo(cbPaper);
            cbPaper.SetBounds(L, y, W, rowH); side.Controls.Add(cbPaper);
            cbPaper.SelectedIndexChanged += (s, e) => { if (!updating) { ApplyPaper(); ReapplyAfterPageChange(); } };
            y += rowH + gapS;
            segOrient.SetBounds(L, y, W - Theme.S(136), Theme.S(32));
            segOrient.AccessibleName = "Orientación del papel";
            segOrient.SelectedIndexChanged += (s, e) => { landscape = segOrient.SelectedIndex == 1; ApplyPaper(); ReapplyAfterPageChange(); };
            side.Controls.Add(segOrient);
            lblCopies = SmallLabel("Copias", L + W - Theme.S(126), y + Theme.S(8));
            StyleNud(nudCopies, 1, 99, 0, 1);
            AddNum(nudCopies, L + W - Theme.S(72), y + Theme.S(1), Theme.S(72));
            nudCopies.AccessibleName = "Copias";
            y += Theme.S(32) + gapS;
            lblPaperInfo.AutoSize = false; lblPaperInfo.ForeColor = Theme.TextDim; lblPaperInfo.Font = Theme.UISmall;
            lblPaperInfo.SetBounds(L, y, W, Theme.S(32)); side.Controls.Add(lblPaperInfo);
            y += Theme.S(32);

            // --- Recorte ---
            Header("Recorte");
            var btnCrop = Theme.MakeButton("Recortar foto…", false);
            btnCrop.SetBounds(L, y, half, rowH); side.Controls.Add(btnCrop);
            btnCrop.Click += (s, e) => OpenCrop();
            var btnNoCrop = Theme.MakeButton("Quitar recorte", false);
            btnNoCrop.SetBounds(L + half + gapS, y, half, rowH); side.Controls.Add(btnNoCrop);
            btnNoCrop.Click += (s, e) => { cropAspectLock = 0; SetCrop(new Rectangle(0, 0, source.Width, source.Height), true); };
            y += rowH + Theme.S(6);
            lblCrop.AutoSize = false; lblCrop.ForeColor = Theme.TextDim; lblCrop.Font = Theme.UISmall; lblCrop.SetBounds(L, y, W, Theme.S(20)); side.Controls.Add(lblCrop);
            y += Theme.S(20);

            // --- Varias por hoja ---
            Header("Fotos por hoja");
            StyleCombo(cbLayout);
            cbLayout.Items.Add("Una por hoja");
            cbLayout.Items.Add("Las que quepan del tamaño elegido");
            foreach (int n in PerPage) cbLayout.Items.Add(n + " por hoja");
            cbLayout.Items.Add("Columnas y filas a mano");
            cbLayout.SetBounds(L, y, W, rowH); side.Controls.Add(cbLayout);
            cbLayout.SelectedIndexChanged += (s, e) => { if (!updating) OnLayoutChanged(); };
            y += rowH + gapS;
            int sw = Theme.S(66);
            gridControls.Add(SmallLabel("Columnas", L, y));
            gridControls.Add(SmallLabel("Filas", L + sw + Theme.S(20), y));
            gridControls.Add(SmallLabel("Separación", L + 2 * sw + Theme.S(40), y));
            y += Theme.S(20);
            StyleNud(nudCols, 1, 10, 0, 1); StyleNud(nudRows, 1, 10, 0, 1); StyleNud(nudGap, 0m, 5m, 1, 0.1m);
            nudCols.AccessibleName = "Columnas"; nudRows.AccessibleName = "Filas"; nudGap.AccessibleName = "Separación entre fotos en cm";
            gridControls.Add(AddNum(nudCols, L, y, sw));
            var times = new Label { Text = "×", AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(L + sw + Theme.S(5), y + Theme.S(6)) };
            side.Controls.Add(times); gridControls.Add(times);
            gridControls.Add(AddNum(nudRows, L + sw + Theme.S(20), y, sw));
            gridControls.Add(AddNum(nudGap, L + 2 * sw + Theme.S(40), y, Theme.S(70)));
            gridControls.Add(SmallLabel("cm", L + 2 * sw + Theme.S(114), y + Theme.S(7)));
            // al tocar columnas o filas se pasa a «a mano»
            EventHandler grid = (s, e) =>
            {
                if (updating) return;
                Settings.SetInt("print.cols", (int)nudCols.Value); Settings.SetInt("print.rows", (int)nudRows.Value);
                if (LayoutKind != 3) { updating = true; cbLayout.SelectedIndex = cbLayout.Items.Count - 1; updating = false; OnLayoutChanged(); }
                else UpdatePreview();
            };
            nudCols.ValueChanged += grid; nudRows.ValueChanged += grid;
            nudGap.ValueChanged += (s, e) => { if (updating) return; Settings.SetFloat("print.gap", (float)nudGap.Value); UpdatePreview(); };
            y += rowH + Theme.S(6);
            lblLayout.AutoSize = false; lblLayout.ForeColor = Theme.TextDim; lblLayout.Font = Theme.UISmall;
            lblLayout.SetBounds(L, y, W, Theme.S(32)); side.Controls.Add(lblLayout);
            y += Theme.S(32);

            // --- Tamaño ---
            Header("Tamaño de cada foto");
            StyleCombo(cbPreset);
            foreach (var p in Presets) cbPreset.Items.Add(p.Name);
            cbPreset.SetBounds(L, y, W, rowH); side.Controls.Add(cbPreset);
            cbPreset.SelectedIndexChanged += (s, e) => { if (!updating) ApplyPreset(); };
            y += rowH + gapS;
            StyleCheck(chkFill, "Recortar para llenar el tamaño exacto");
            chkFill.Location = new Point(L, y); side.Controls.Add(chkFill);
            chkFill.CheckedChanged += (s, e) => { Settings.SetBool("print.fill", chkFill.Checked); if (!updating && cbPreset.SelectedIndex >= 0 && Presets[cbPreset.SelectedIndex].Kind >= 2) ApplyPreset(); };
            y += Theme.S(32);
            int nw = Theme.S(100);
            SmallLabel("Ancho", L, y);
            SmallLabel("Alto", L + nw + Theme.S(22), y);
            y += Theme.S(20);
            StyleNud(nudW, 0.5m, 500m, 1, 0.1m); StyleNud(nudH, 0.5m, 500m, 1, 0.1m);
            nudW.AccessibleName = "Ancho en cm"; nudH.AccessibleName = "Alto en cm";
            AddNum(nudW, L, y, nw);
            side.Controls.Add(new Label { Text = "×", AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(L + nw + Theme.S(6), y + Theme.S(6)) });
            AddNum(nudH, L + nw + Theme.S(22), y, nw);
            SmallLabel("cm", L + 2 * nw + Theme.S(30), y + Theme.S(7));
            nudW.ValueChanged += (s, e) => OnSizeEdited(true);
            nudH.ValueChanged += (s, e) => OnSizeEdited(false);
            y += rowH + gapS;
            StyleCheck(chkLock, "Mantener proporción");
            chkLock.Checked = true;
            chkLock.Location = new Point(L, y); side.Controls.Add(chkLock);
            chkLock.CheckedChanged += (s, e) => { preview.Lock = chkLock.Checked; if (chkLock.Checked) OnSizeEdited(true); };
            y += Theme.S(30);
            lblDpi.AutoSize = false; lblDpi.Font = Theme.UISmall; lblDpi.SetBounds(L, y, W, Theme.S(20)); side.Controls.Add(lblDpi);
            y += Theme.S(20);

            // --- Posición ---
            Header("Posición en el papel");
            posControls.Add(SmallLabel("Desde la izquierda", L, y));
            posControls.Add(SmallLabel("Desde arriba", L + nw + Theme.S(22), y));
            y += Theme.S(20);
            StyleNud(nudX, -500m, 500m, 1, 0.1m); StyleNud(nudY, -500m, 500m, 1, 0.1m);
            nudX.AccessibleName = "Desde la izquierda en cm"; nudY.AccessibleName = "Desde arriba en cm";
            posControls.Add(AddNum(nudX, L, y, nw));
            posControls.Add(AddNum(nudY, L + nw + Theme.S(22), y, nw));
            posControls.Add(SmallLabel("cm", L + 2 * nw + Theme.S(30), y + Theme.S(7)));
            nudX.ValueChanged += (s, e) => OnPosEdited();
            nudY.ValueChanged += (s, e) => OnPosEdited();
            y += rowH + Theme.S(12);

            // rejilla de alineación 3x3: cada botón enseña una hoja con la foto en ese sitio
            int cell = Theme.S(32), cg = Theme.S(4), gx = L, gy = y;
            string[] tips = { "Arriba a la izquierda", "Arriba al centro", "Arriba a la derecha", "Centro a la izquierda", "Centrar en la hoja",
                              "Centro a la derecha", "Abajo a la izquierda", "Abajo al centro", "Abajo a la derecha" };
            var tt = new ToolTip();
            for (int i = 0; i < 9; i++)
            {
                int col = i % 3, row = i / 3;
                var b = new RoundButton();
                b.Glyph = AlignGlyph.For(col, row);
                b.SetBounds(gx + col * (cell + cg), gy + row * (cell + cg), cell, cell);
                b.Click += (s, e) => Align(col, row);
                tt.SetToolTip(b, tips[i]);
                b.AccessibleName = tips[i];
                side.Controls.Add(b);
                posControls.Add(b);
            }
            int mx = gx + 3 * (cell + cg) + Theme.S(16);
            SmallLabel("Margen del papel", mx, gy);
            StyleNud(nudMargin, 0m, 5m, 1, 0.1m);
            nudMargin.AccessibleName = "Margen del papel en cm";
            AddNum(nudMargin, mx, gy + Theme.S(22), Theme.S(76));
            SmallLabel("cm", mx + Theme.S(82), gy + Theme.S(29));
            var mhint = SmallLabel("Para alinear y para repartir varias fotos.", mx, gy + Theme.S(58));
            mhint.AutoSize = false; mhint.Font = Theme.UISmall; mhint.SetBounds(mx, gy + Theme.S(58), L + W - mx, Theme.S(34));
            nudMargin.ValueChanged += (s, e) => { Settings.SetFloat("print.margin", (float)nudMargin.Value); UpdatePreview(); };
            y = gy + 3 * (cell + cg) + Theme.S(6);
            lblPosHint = SmallLabel("También puedes arrastrar la foto y sus esquinas en la vista previa.", L, y);
            lblPosHint.AutoSize = false; lblPosHint.Font = Theme.UISmall; lblPosHint.SetBounds(L, y, W, Theme.S(32));
            y += Theme.S(32);

            // --- Opciones ---
            Header("Opciones");
            StyleCheck(chkAnnots, "Incluir anotaciones");
            chkAnnots.Location = new Point(L, y); side.Controls.Add(chkAnnots);
            chkAnnots.CheckedChanged += (s, e) => { RenderThumb(); UpdatePreview(); };
            y += Theme.S(28);
            StyleCheck(chkMarks, "Marcas de corte (para recortar con tijera)");
            chkMarks.Location = new Point(L, y); side.Controls.Add(chkMarks);
            chkMarks.CheckedChanged += (s, e) => { Settings.SetBool("print.marks", chkMarks.Checked); UpdatePreview(); };
            y += Theme.S(28);
            StyleCheck(chkBorder, "Borde fino alrededor de la foto");
            chkBorder.Location = new Point(L, y); side.Controls.Add(chkBorder);
            chkBorder.CheckedChanged += (s, e) => { Settings.SetBool("print.border", chkBorder.Checked); UpdatePreview(); };
            y += Theme.S(32);
            lblWarn.AutoSize = false; lblWarn.ForeColor = Theme.Warn; lblWarn.SetBounds(L, y, W, Theme.S(36)); side.Controls.Add(lblWarn);
            y += Theme.S(40);

            side.Controls.Add(new Label { Location = new Point(0, y), Size = new Size(1, 1) });

            // --- Botones: fijos abajo, siempre a la vista aunque el panel se desplace ---
            var footer = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(104), BackColor = Theme.Panel2 };
            footer.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, 0, footer.Width, 0); };
            int fy = Theme.S(14);
            int FW = W; // alineado con el contenido del panel (que deja sitio a la barra de desplazamiento)
            int fhalf = (FW - gapS) / 2;
            var winPrev = Theme.MakeButton("Vista previa de Windows", false);
            ((RoundButton)winPrev).Ghost = true;
            winPrev.SetBounds(L, fy, FW, Theme.S(30)); footer.Controls.Add(winPrev);
            winPrev.Click += (s, e) => ShowWindowsPreview();
            fy += Theme.S(38);
            var cancel = Theme.MakeButton("Cancelar", false);
            btnPrint = Theme.MakeButton("Imprimir", true);
            cancel.SetBounds(L, fy, fhalf, Theme.S(38));
            btnPrint.SetBounds(L + fhalf + gapS, fy, fhalf, Theme.S(38));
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
            segOrient.SelectedIndex = landscape ? 1 : 0;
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

        // ================= varias fotos por hoja =================
        // 0 una foto, 1 las que quepan del tamaño elegido, 2 un número fijo por hoja, 3 columnas y filas a mano
        int LayoutKind
        {
            get
            {
                int i = cbLayout.SelectedIndex;
                if (i <= 0) return 0;
                if (i == 1) return 1;
                return i == cbLayout.Items.Count - 1 ? 3 : 2;
            }
        }

        void OnLayoutChanged()
        {
            int k = LayoutKind;
            // al volver de un número fijo (que calcula el tamaño) se recupera el tamaño elegido
            if ((lastLayout == 2 || lastLayout == 3) && (k == 0 || k == 1))
            {
                cells = null;
                if (Presets[Math.Max(0, cbPreset.SelectedIndex)].Kind != 0) ApplyPreset();
                else { AlignInternal(1, 1); SyncFromPreview(); }
            }
            else if (k == 0 && lastLayout != 0)
            {
                cells = null;
                AlignInternal(1, 1);
                SyncFromPreview();
            }
            lastLayout = k;
            UpdatePreview();
        }

        // Calcula dónde va cada foto. En los modos de número fijo también calcula su tamaño.
        void ComputeLayout()
        {
            int k = LayoutKind;
            if (k == 0) { cells = null; preview.Cells = null; return; }
            var box = AlignBox();
            float gap = (float)nudGap.Value * 10f;
            float aspect = (float)crop.Width / crop.Height;
            float w, h; int c, r;
            if (k == 1)
            {
                w = preview.Img.Width; h = preview.Img.Height;
                c = FitCount(box.Width, w, gap); r = FitCount(box.Height, h, gap);
            }
            else
            {
                if (k == 2) BestGrid(PerPage[cbLayout.SelectedIndex - 2], box, gap, aspect, out c, out r);
                else { c = (int)nudCols.Value; r = (int)nudRows.Value; }
                CellSize(box, c, r, gap, aspect, out w, out h);
            }
            cells = new List<RectangleF>();
            if (c > 0 && r > 0 && w >= 1f && h >= 1f)
            {
                float x0, sx, y0, sy;
                Spread(box.Left, box.Width, c, w, gap, out x0, out sx);
                Spread(box.Top, box.Height, r, h, gap, out y0, out sy);
                for (int row = 0; row < r; row++)
                    for (int col = 0; col < c; col++)
                        cells.Add(new RectangleF(x0 + col * (w + sx), y0 + row * (h + sy), w, h));
            }
            bool was = updating;
            updating = true;
            if (k != 3)
            {
                nudCols.Value = Math.Max(nudCols.Minimum, Math.Min(nudCols.Maximum, c));
                nudRows.Value = Math.Max(nudRows.Minimum, Math.Min(nudRows.Maximum, r));
            }
            if (cells.Count > 0)
            {
                preview.Img = cells[0];
                nudW.Value = Clamp(nudW, w / 10f); nudH.Value = Clamp(nudH, h / 10f);
                nudX.Value = Clamp(nudX, cells[0].X / 10f); nudY.Value = Clamp(nudY, cells[0].Y / 10f);
            }
            updating = was;
            preview.Cells = cells;
        }

        // cuántas caben en una dimensión con esa separación entre ellas
        static int FitCount(float len, float item, float gap)
        {
            if (item <= 0) return 0;
            return Math.Max(0, (int)Math.Floor((len + gap + 0.01f) / (item + gap)));
        }

        // Reparte el espacio sobrante a partes iguales entre las fotos y los bordes;
        // si así quedaría menos separación de la pedida, se juntan con esa separación y se centran.
        static void Spread(float start, float len, int n, float item, float gap, out float first, out float step)
        {
            float free = len - n * item;
            float even = free / (n + 1);
            if (even >= gap || n == 1) { first = start + even; step = even; }
            else { first = start + (free - (n - 1) * gap) / 2f; step = gap; }
        }

        static void CellSize(RectangleF box, int c, int r, float gap, float aspect, out float w, out float h)
        {
            float cw = (box.Width - (c - 1) * gap) / c, ch = (box.Height - (r - 1) * gap) / r;
            w = cw; h = w / aspect;
            if (h > ch) { h = ch; w = h * aspect; }
            if (w <= 0 || h <= 0) { w = h = 0; }
        }

        // la distribución en columnas y filas que da las fotos más grandes
        static void BestGrid(int n, RectangleF box, float gap, float aspect, out int bc, out int br)
        {
            bc = 1; br = n;
            float best = -1;
            for (int c = 1; c <= n; c++)
            {
                if (n % c != 0) continue;
                int r = n / c;
                float w, h;
                CellSize(box, c, r, gap, aspect, out w, out h);
                if (w * h > best + 0.01f) { best = w * h; bc = c; br = r; }
            }
        }

        void UpdatePreview()
        {
            ComputeLayout();
            int lk = LayoutKind;
            bool fixedSize = lk == 2 || lk == 3;
            int pk = Presets[Math.Max(0, cbPreset.SelectedIndex)].Kind;
            chkFill.Enabled = !fixedSize && pk >= 2;
            cbPreset.Enabled = nudW.Enabled = nudH.Enabled = chkLock.Enabled = !fixedSize;
            foreach (var c in posControls) c.Enabled = lk == 0;
            lblPosHint.Text = lk == 0 ? "También puedes arrastrar la foto y sus esquinas en la vista previa."
                                      : "Con varias fotos por hoja se reparten solas en el papel.";
            lblCopies.Text = lk == 0 ? "Copias" : "Hojas";
            foreach (var c in gridControls) c.Enabled = lk != 0;
            if (lk == 0) lblLayout.Text = "Para varias copias en la misma hoja (carné, 4 o 6 por hoja…): se reparten solas.";
            else if (cells.Count == 0) lblLayout.Text = "";
            else
            {
                string t = cells.Count + (cells.Count == 1 ? " foto de " : " fotos de ") +
                           (cells[0].Width / 10f).ToString("0.0") + " × " + (cells[0].Height / 10f).ToString("0.0") + " cm  ·  " +
                           nudCols.Value + (nudCols.Value == 1 ? " columna" : " columnas") + " × " + nudRows.Value + (nudRows.Value == 1 ? " fila" : " filas");
                if (lk == 1 && cells.Count == 1) t += "\nElige el tamaño de cada foto más abajo (p. ej. Carné).";
                lblLayout.Text = t;
            }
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
            if (cells != null)
            {
                if (cells.Count == 0) { warn = "⚠ No cabe ninguna foto: reduce el tamaño, la separación o el margen."; r = RectangleF.Empty; }
                else { r = cells[0]; foreach (var c in cells) r = RectangleF.Union(r, c); }
            }
            if (r.IsEmpty) { }
            else if (r.Left < -tol || r.Top < -tol || r.Right > page.Right + tol || r.Bottom > page.Bottom + tol)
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
            var sheet = cells != null ? new List<RectangleF>(cells) : null;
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
                PagePreview.DrawSheet(g, full, rect, sheet, marks, border, 0.12f);
                e.HasMorePages = false;
            };
            return doc;
        }

        void DoPrint()
        {
            if (ps == null || !ps.IsValid) { MessageBox.Show(this, "La impresora seleccionada no está disponible.", "Imprimir", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (cells != null && cells.Count == 0) { MessageBox.Show(this, "No cabe ninguna foto en el papel con ese tamaño. Reduce el tamaño, la separación o el margen.", "Imprimir", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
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

        // Para pruebas: varias por hoja. perPage 0 = las que quepan del tamaño de presetIndex
        public void TestLayout(int perPage, int presetIndex, bool marks)
        {
            cbPreset.SelectedIndex = presetIndex;
            chkMarks.Checked = marks;
            int idx = perPage < 0 ? 0 : perPage == 0 ? 1 : 2 + Array.IndexOf(PerPage, perPage);
            if (idx < 0) idx = 0;
            cbLayout.SelectedIndex = idx;
        }

        public void TestScrollEnd() { side.AutoScrollPosition = new Point(0, side.DisplayRectangle.Height); }

        public string LayoutInfo { get { return lblLayout.Text.Replace("\n", " ") + " | " + lblWarn.Text; } }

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
        public List<RectangleF> Cells; // varias por hoja (se colocan solas: no se arrastran)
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

        // Una foto en «single», o una en cada hueco de «cells». Con varias, las marcas de corte
        // van por fuera del bloque, en la prolongación de cada borde, para no pisar las fotos vecinas.
        public static void DrawSheet(Graphics g, Bitmap bmp, RectangleF single, List<RectangleF> cells, bool marks, bool border, float minPen)
        {
            if (cells == null) { DrawPhoto(g, bmp, single, marks, border, minPen); return; }
            foreach (var c in cells) DrawPhoto(g, bmp, c, false, border, minPen);
            if (!marks || cells.Count == 0) return;
            var xs = new List<float>(); var ys = new List<float>();
            RectangleF u = cells[0];
            foreach (var c in cells)
            {
                u = RectangleF.Union(u, c);
                AddEdge(xs, c.Left); AddEdge(xs, c.Right);
                AddEdge(ys, c.Top); AddEdge(ys, c.Bottom);
            }
            float gap = 2f, len = 5f;
            using (var p = new Pen(Color.Black, Math.Max(0.15f, minPen)))
            {
                foreach (var x in xs)
                {
                    g.DrawLine(p, x, u.Top - gap, x, u.Top - gap - len);
                    g.DrawLine(p, x, u.Bottom + gap, x, u.Bottom + gap + len);
                }
                foreach (var y in ys)
                {
                    g.DrawLine(p, u.Left - gap, y, u.Left - gap - len, y);
                    g.DrawLine(p, u.Right + gap, y, u.Right + gap + len, y);
                }
            }
        }

        static void AddEdge(List<float> list, float v)
        {
            foreach (var e in list) if (Math.Abs(e - v) < 0.05f) return;
            list.Add(v);
        }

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
            DrawSheet(g, Thumb, Img, Cells, Marks, Border, 1f / scale);
            g.Restore(st);

            using (var p = new Pen(Color.FromArgb(150, 120, 120, 120), 1f) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(p, pr.X, pr.Y, pr.Width, pr.Height);

            if (Cells != null)
            {
                DrawInfo(g, page);
                return;
            }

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

            DrawInfo(g, page);
        }

        void DrawInfo(Graphics g, RectangleF page)
        {
            string pinfo = (PaperW / 10f).ToString("0.#") + " × " + (PaperH / 10f).ToString("0.#") + " cm   ·   rayado: zona que la impresora no puede imprimir";
            if (Cells != null && Cells.Count > 0) pinfo = Cells.Count + " fotos por hoja   ·   " + pinfo;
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
            if (e.Button != MouseButtons.Left || PaperW <= 0 || Cells != null) return;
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
            if (Cells != null) { Cursor = Cursors.Default; return; }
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
