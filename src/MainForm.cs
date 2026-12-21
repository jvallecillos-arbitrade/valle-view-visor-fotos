using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisorFotos
{
    enum ViewMode { Basic, Studio, Immersive }

    class MainForm : Form
    {
        public readonly ImageCanvas Canvas = new ImageCanvas();
        readonly ToolStrip bar = new ToolStrip();
        readonly ToolStrip rail = new ToolStrip();
        readonly StatusStrip status = new StatusStrip();
        readonly StudioSide side = new StudioSide();
        readonly EditSide editSide;
        readonly SideHost sideHost;
        readonly CropBar cropBar;
        readonly ContextMenuStrip editMenu = new ContextMenuStrip();
        readonly Filmstrip film = new Filmstrip();
        readonly ToolStripStatusLabel lblFile = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblDims = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblSize = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblIndex = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lblZoom = new ToolStripStatusLabel();
        readonly ToolStripLabel lblZoomBar = new ToolStripLabel();
        readonly Dictionary<Tool, List<ToolStripButton>> toolButtons = new Dictionary<Tool, List<ToolStripButton>>();
        readonly Dictionary<ViewMode, ToolStripButton> viewButtons = new Dictionary<ViewMode, ToolStripButton>();
        readonly Dictionary<string, ToolStripMenuItem> startViewItems = new Dictionary<string, ToolStripMenuItem>();
        readonly List<ToolStripItem> basicOnly = new List<ToolStripItem>();
        readonly List<ToolStripItem> studioOnly = new List<ToolStripItem>();
        readonly ContextMenuStrip widthMenu = new ContextMenuStrip();
        ToolStripDropDownButton colorBtn, widthBtn, menu;
        ToolStripButton undoBtn, redoBtn, saveBtn, prevBtn, nextBtn;
        OverlayBar navL, navR;

        ViewMode view = ViewMode.Basic;
        bool annotateOpen;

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
        static readonly Color[] StudioColors = {
            Color.FromArgb(232, 17, 35), Color.FromArgb(255, 140, 0), Color.FromArgb(255, 214, 0),
            Color.FromArgb(16, 180, 80), Color.FromArgb(0, 120, 215), Color.FromArgb(136, 23, 152),
            Color.FromArgb(244, 114, 182), Color.FromArgb(34, 211, 238), Color.FromArgb(132, 204, 22),
            Color.White, Color.Black
        };
        static readonly float[] Widths = { 1, 2, 3, 4, 6, 8, 12, 16 };
        const string GEdit = "";

        // Glifos de Segoe Fluent Icons / MDL2
        const string GOpen = "", GSave = "", GPrint = "", GPrev = "", GNext = "";
        const string GZoomOut = "", GZoomIn = "", GFit = "", GRotate = "", GPan = "";
        const string GPen = "", GHighlighter = "", GText = "", GEraser = "";
        const string GUndo = "", GRedo = "", GMore = "";

        public MainForm()
        {
            Text = Installer.AppName;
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
            editSide = new EditSide(Canvas);
            sideHost = new SideHost(side, editSide);
            cropBar = new CropBar(Canvas);
            Canvas.Controls.Add(cropBar);
            Canvas.EditChanged += (s, e) => OnEditChanged();
            Canvas.Resize += (s, e) => PlaceCropBar();

            BuildToolbar();
            BuildRail();
            BuildStatus();
            BuildStudio();
            BuildOverlays();

            // El orden importa: lo último que se añade se acopla primero (más al borde)
            Controls.Add(Canvas);
            Controls.Add(rail);
            Controls.Add(sideHost);
            Controls.Add(film);
            Controls.Add(status);
            Controls.Add(bar);

            DragEnter += OnDragEnter; DragDrop += OnDragDrop;
            Canvas.DragEnter += OnDragEnter; Canvas.DragDrop += OnDragDrop;

            RestoreBounds_();
            view = ParseView(Settings.Get("view.start", "basic"));
            ApplyView();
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
            Theme.NameIconButtons(this);
            Canvas.Focus();
            if (PrintOnStart && Canvas.Image != null) BeginInvoke(new Action(ShowPrint));
            else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VISOR_TEST")))
                BeginInvoke(new Action(() => AboutForm.ShowIfJustUpdated(this))); // novedades, la primera vez tras actualizar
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

        // ---------------- vistas ----------------
        static ViewMode ParseView(string s)
        {
            if (s == "studio") return ViewMode.Studio;
            if (s == "immersive") return ViewMode.Immersive;
            return ViewMode.Basic;
        }

        static string ViewKey(ViewMode m)
        {
            return m == ViewMode.Studio ? "studio" : m == ViewMode.Immersive ? "immersive" : "basic";
        }

        bool Immersive { get { return view == ViewMode.Immersive || fullscreen; } }

        public ViewMode View { get { return view; } }

        public void SetView(ViewMode m)
        {
            if (fullscreen && m != ViewMode.Immersive) ToggleFullscreen();
            view = m;
            ApplyView();
            Canvas.Focus();
        }

        void ApplyView()
        {
            bool imm = Immersive;
            bool studio = view == ViewMode.Studio && !fullscreen;
            bool basic = view == ViewMode.Basic && !fullscreen;
            SuspendLayout();
            bar.Visible = !imm;
            foreach (var it in basicOnly) it.Visible = view == ViewMode.Basic;
            foreach (var it in studioOnly) it.Visible = view == ViewMode.Studio;
            rail.Visible = studio;
            sideHost.Visible = studio;
            film.Visible = studio;
            status.Visible = basic;
            foreach (var kv in viewButtons) kv.Value.Checked = kv.Key == view;
            Canvas.BackColor = imm ? Color.Black : Theme.CanvasBg;
            Canvas.FitMargin = imm ? 0 : Theme.S(studio ? 18 : 22);
            Canvas.PhotoShadow = !imm;
            Canvas.AutoHideOverlays = imm;
            navL.HoverOnly = navR.HoverOnly = !imm;
            navL.Margin = navR.Margin = Theme.S(imm ? 18 : 14);
            if (imm) annotateOpen = Canvas.Tool != Tool.Pan;
            ResumeLayout(true);
            if (studio) { UpdateFilm(); UpdateInfo(); }
            if (Canvas.FitMode) Canvas.Fit();
            Canvas.ShowOverlaysNow();
            Canvas.Invalidate();
        }

        static Bitmap ViewIcon(ViewMode m, Color c)
        {
            int px = Theme.S(20);
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(c, Math.Max(1.3f, px / 14f)))
            using (var br = new SolidBrush(c))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float l = px * 0.12f, t = px * 0.2f, r = px * 0.88f, b = px * 0.8f;
                using (var path = Theme.RoundRect(new RectangleF(l, t, r - l, b - t), px * 0.08f)) g.DrawPath(pen, path);
                switch (m)
                {
                    case ViewMode.Basic:
                        g.FillRectangle(br, l, t, r - l, px * 0.14f);
                        break;
                    case ViewMode.Studio:
                        g.DrawLine(pen, l + px * 0.2f, t, l + px * 0.2f, b - px * 0.16f);
                        g.DrawLine(pen, r - px * 0.22f, t, r - px * 0.22f, b - px * 0.16f);
                        g.DrawLine(pen, l, b - px * 0.16f, r, b - px * 0.16f);
                        break;
                    default:
                        using (var path = Theme.RoundRect(new RectangleF(px * 0.32f, b - px * 0.2f, px * 0.36f, px * 0.1f), px * 0.05f)) g.FillPath(br, path);
                        break;
                }
            }
            return bmp;
        }

        static string ViewName(ViewMode m)
        {
            return m == ViewMode.Studio ? "Vista estudio (Ctrl+2)" : m == ViewMode.Immersive ? "Vista inmersiva (Ctrl+3)" : "Vista básica (Ctrl+1)";
        }

        // ---------------- barra de herramientas ----------------
        static Bitmap G(string glyph) { return Theme.Glyph(glyph, Theme.S(20), Theme.Text); }

        static Bitmap RotLeftIcon(Color c)
        {
            var b = Theme.Glyph(GRotate, Theme.S(20), c);
            b.RotateFlip(RotateFlipType.RotateNoneFlipX);
            return b;
        }

        ToolStripButton Btn(string glyph, string tip, EventHandler click)
        {
            return Btn(G(glyph), tip, click);
        }

        ToolStripButton Btn(Image img, string tip, EventHandler click)
        {
            var b = new ToolStripButton();
            b.Image = img;
            b.DisplayStyle = ToolStripItemDisplayStyle.Image;
            b.ToolTipText = tip;
            b.AccessibleName = tip; // para los lectores de pantalla, que no ven el icono
            b.AutoSize = false;
            b.Size = new Size(Theme.S(34), Theme.S(36));
            b.Margin = new Padding(Theme.S(1), Theme.S(2), Theme.S(1), Theme.S(2));
            if (click != null) b.Click += click;
            return b;
        }

        ToolStripButton TextBtn(Image img, string text, string tip, EventHandler click)
        {
            var b = Btn(img, tip, click);
            b.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            b.Text = text;
            b.TextImageRelation = TextImageRelation.ImageBeforeText;
            b.Font = Theme.UIBold;
            b.Size = new Size(TextRenderer.MeasureText(text, Theme.UIBold).Width + Theme.S(38), Theme.S(36));
            return b;
        }

        ToolStripSeparator Sep(bool basic)
        {
            var s = new ToolStripSeparator();
            s.Margin = new Padding(Theme.S(4), 0, Theme.S(4), 0);
            if (basic) basicOnly.Add(s);
            return s;
        }

        void AddBasic(ToolStripItem it) { bar.Items.Add(it); basicOnly.Add(it); }

        static Bitmap ShapeIcon(Tool t, Color c)
        {
            int px = Theme.S(20);
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(c, Math.Max(1.5f, px / 12f)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                pen.StartCap = pen.EndCap = LineCap.Round;
                float m = px * 0.18f, e = px - m;
                switch (t)
                {
                    case Tool.Line: g.DrawLine(pen, m, e, e, m); break;
                    case Tool.Arrow:
                        g.DrawLine(pen, m, e, e - px * 0.08f, m + px * 0.08f);
                        using (var b = new SolidBrush(c))
                            g.FillPolygon(b, new[] { new PointF(e + 1, m - 1), new PointF(e - px * 0.38f, m + px * 0.04f), new PointF(e - px * 0.04f, m + px * 0.38f) });
                        break;
                    case Tool.Rect: g.DrawRectangle(pen, m, m + px * 0.08f, e - m, e - m - px * 0.16f); break;
                    case Tool.Ellipse: g.DrawEllipse(pen, m, m + px * 0.06f, e - m, e - m - px * 0.12f); break;
                    case Tool.Redact:
                        // cuadrícula de píxeles a medio rellenar
                        {
                            float cs = (e - m) / 3f;
                            g.SmoothingMode = SmoothingMode.None;
                            using (var b = new SolidBrush(c))
                            using (var b2 = new SolidBrush(Color.FromArgb(110, c)))
                                for (int i = 0; i < 3; i++)
                                    for (int j = 0; j < 3; j++)
                                        g.FillRectangle((i + j) % 2 == 0 ? b : b2, m + i * cs + 0.5f, m + j * cs + 0.5f, cs - 1f, cs - 1f);
                        }
                        break;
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

        static readonly Tool[] AllTools = { Tool.Pan, Tool.Pen, Tool.Highlighter, Tool.Line, Tool.Arrow, Tool.Rect, Tool.Ellipse, Tool.Text, Tool.Eraser };

        static string ToolGlyph(Tool t)
        {
            switch (t)
            {
                case Tool.Pan: return GPan;
                case Tool.Pen: return GPen;
                case Tool.Highlighter: return GHighlighter;
                case Tool.Text: return GText;
                case Tool.Eraser: return GEraser;
            }
            return null;
        }

        static string ToolTipFor(Tool t)
        {
            switch (t)
            {
                case Tool.Pan: return "Mover / ver (V)";
                case Tool.Pen: return "Lápiz (P)";
                case Tool.Highlighter: return "Resaltador (M)";
                case Tool.Line: return "Línea (L) — Mayús para ángulos rectos";
                case Tool.Arrow: return "Flecha (A)";
                case Tool.Rect: return "Rectángulo (R) — Mayús para cuadrado";
                case Tool.Ellipse: return "Elipse (E) — Mayús para círculo";
                case Tool.Text: return "Texto (T) — Intro para terminar";
                case Tool.Redact: return "Tapar una zona: pixelar o desenfocar (D)";
                default: return "Borrador: clic sobre una anotación (B)";
            }
        }

        static Image ToolIcon(Tool t, Color c)
        {
            string g = ToolGlyph(t);
            return g != null ? (Image)Theme.Glyph(g, Theme.S(20), c) : ShapeIcon(t, c);
        }

        ToolStripButton ToolButton(Tool t)
        {
            var b = Btn(ToolIcon(t, Theme.Text), ToolTipFor(t), (s, e) => SelectTool(t));
            List<ToolStripButton> list;
            if (!toolButtons.TryGetValue(t, out list)) { list = new List<ToolStripButton>(); toolButtons[t] = list; }
            list.Add(b);
            return b;
        }

        void BuildToolbar()
        {
            bar.Renderer = new GroupRenderer();
            bar.GripStyle = ToolStripGripStyle.Hidden;
            bar.BackColor = Theme.Bg;
            bar.ForeColor = Theme.Text;
            bar.Font = Theme.UI;
            bar.ImageScalingSize = new Size(Theme.S(20), Theme.S(20));
            bar.Padding = new Padding(Theme.S(10), Theme.S(7), Theme.S(10), Theme.S(8));
            bar.Dock = DockStyle.Top;
            bar.CanOverflow = true;

            // Archivo: el bloque destacado
            var open = TextBtn(G(GOpen), "Abrir", "Abrir foto (Ctrl+O)", (s, e) => OpenDialog());
            open.Tag = "file";
            saveBtn = TextBtn(G(GSave), "Guardar", "Guardar (Ctrl+S)", (s, e) => SaveCurrent(false));
            saveBtn.Tag = "file";
            var print = TextBtn(Theme.Glyph(GPrint, Theme.S(20), Theme.OnAccent), "Imprimir", "Imprimir (Ctrl+P)", (s, e) => ShowPrint());
            print.Tag = "primary";
            print.Margin = new Padding(Theme.S(4), Theme.S(2), Theme.S(1), Theme.S(2));
            bar.Items.Add(open); bar.Items.Add(saveBtn); bar.Items.Add(print);
            bar.Items.Add(Sep(false));

            prevBtn = Btn(GPrev, "Foto anterior (←)", (s, e) => Navigate(-1));
            nextBtn = Btn(GNext, "Foto siguiente (→)", (s, e) => Navigate(1));
            bar.Items.Add(prevBtn); bar.Items.Add(nextBtn);
            var sepNav = Sep(false);
            bar.Items.Add(sepNav);
            studioOnly.Add(prevBtn); studioOnly.Add(nextBtn); studioOnly.Add(sepNav); studioOnly.Add(lblZoomBar);

            bar.Items.Add(Btn(GZoomOut, "Alejar (−)", (s, e) => Canvas.ZoomStep(-1)));
            lblZoomBar.ForeColor = Theme.TextDim;
            lblZoomBar.AutoSize = false;
            lblZoomBar.Size = new Size(Theme.S(48), Theme.S(36));
            lblZoomBar.ToolTipText = "Zoom";
            bar.Items.Add(lblZoomBar);
            bar.Items.Add(Btn(GZoomIn, "Acercar (+)", (s, e) => Canvas.ZoomStep(1)));
            bar.Items.Add(Btn(GFit, "Ajustar a la ventana (0)", (s, e) => Canvas.Fit()));
            var actual = Btn((Image)null, "Tamaño real 100% (1)", (s, e) => Canvas.ActualSize());
            actual.DisplayStyle = ToolStripItemDisplayStyle.Text;
            actual.Text = "1:1";
            actual.Font = Theme.UIBold;
            bar.Items.Add(actual);

            bar.Items.Add(Sep(true));
            AddBasic(Btn(RotLeftIcon(Theme.Text), "Girar a la izquierda (Ctrl+L)", (s, e) => Canvas.Rotate(false)));
            AddBasic(Btn(GRotate, "Girar a la derecha (Ctrl+R)", (s, e) => Canvas.Rotate(true)));
            AddBasic(Btn(EditPaint.GCrop, "Recortar y enderezar (C)", (s, e) => StartCrop()));
            var editDrop = new ToolStripDropDownButton();
            editDrop.Image = G(GEdit);
            editDrop.DisplayStyle = ToolStripItemDisplayStyle.Image;
            editDrop.ToolTipText = "Editar: voltear, tamaño, mejora automática, tapar zonas…";
            editDrop.AccessibleName = "Editar";
            editDrop.Margin = new Padding(Theme.S(1), Theme.S(2), Theme.S(1), Theme.S(2));
            StyleDropDown(editDrop);
            FillEditMenu(editDrop.DropDownItems);
            AddBasic(editDrop);

            bar.Items.Add(Sep(true));
            foreach (var t in AllTools) AddBasic(ToolButton(t));

            bar.Items.Add(Sep(true));
            colorBtn = new ToolStripDropDownButton();
            colorBtn.DisplayStyle = ToolStripItemDisplayStyle.Image;
            colorBtn.ToolTipText = "Color";
            colorBtn.Image = Theme.Swatch(Canvas.DrawColor, Theme.S(20));
            colorBtn.Margin = new Padding(Theme.S(1), Theme.S(2), Theme.S(1), Theme.S(2));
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
            more.Click += (s, e) => MoreColors();
            colorBtn.DropDownItems.Add(more);
            AddBasic(colorBtn);

            widthBtn = new ToolStripDropDownButton();
            widthBtn.DisplayStyle = ToolStripItemDisplayStyle.Image;
            widthBtn.ToolTipText = "Grosor del trazo y tamaño del texto";
            widthBtn.Image = WidthIcon(Canvas.StrokeWidth);
            StyleDropDown(widthBtn);
            foreach (float w in Widths)
            {
                float ww = w;
                var it = new ToolStripMenuItem(w + " px", WidthIcon(w));
                it.Click += (s, e) => SetWidth(ww);
                widthBtn.DropDownItems.Add(it);
            }
            AddBasic(widthBtn);

            bar.Items.Add(Sep(true));
            undoBtn = Btn(GUndo, "Deshacer (Ctrl+Z)", (s, e) => Canvas.Undo());
            redoBtn = Btn(GRedo, "Rehacer (Ctrl+Y)", (s, e) => Canvas.Redo());
            AddBasic(undoBtn); AddBasic(redoBtn);

            // A la derecha (se colocan de derecha a izquierda): menú, separación y vistas
            menu = new ToolStripDropDownButton();
            menu.Image = G(GMore);
            menu.DisplayStyle = ToolStripItemDisplayStyle.Image;
            menu.ShowDropDownArrow = false;
            menu.ToolTipText = "Más opciones";
            menu.Alignment = ToolStripItemAlignment.Right;
            menu.AutoSize = false;
            menu.Size = new Size(Theme.S(38), Theme.S(36));
            menu.Tag = "nogroup";
            menu.Overflow = ToolStripItemOverflow.Never;
            StyleDropDown(menu);
            BuildMenu();
            bar.Items.Add(menu);
            var sepR = Sep(false);
            sepR.Alignment = ToolStripItemAlignment.Right;
            sepR.Overflow = ToolStripItemOverflow.Never;
            bar.Items.Add(sepR);
            foreach (var m in new[] { ViewMode.Immersive, ViewMode.Studio, ViewMode.Basic })
            {
                var mm = m;
                var b = Btn(ViewIcon(m, Theme.Text), ViewName(m), (s, e) => SetView(mm));
                b.Alignment = ToolStripItemAlignment.Right;
                b.Overflow = ToolStripItemOverflow.Never;
                viewButtons[m] = b;
                bar.Items.Add(b);
            }

            widthMenu.Renderer = new DarkRenderer();
            widthMenu.BackColor = Theme.Panel2;
            widthMenu.ForeColor = Theme.Text;
            widthMenu.Font = Theme.UI;
            widthMenu.ImageScalingSize = new Size(Theme.S(18), Theme.S(18));
            foreach (float w in Widths)
            {
                float ww = w;
                var it = new ToolStripMenuItem(w + " px", WidthIcon(w));
                it.Click += (s, e) => SetWidth(ww);
                widthMenu.Items.Add(it);
            }

            SelectTool(Tool.Pan);
        }

        void BuildMenu()
        {
            AddMenu("Abrir…", "Ctrl+O", OpenDialog);
            AddMenu("Guardar", "Ctrl+S", () => SaveCurrent(false));
            AddMenu("Guardar como…", "Ctrl+Mayús+S", () => SaveCurrent(true));
            AddMenu("Imprimir…", "Ctrl+P", ShowPrint);
            menu.DropDownItems.Add(new ToolStripSeparator());
            AddMenu("Copiar imagen", "Ctrl+C", CopyImage);
            AddMenu("Abrir ubicación del archivo", "", OpenLocation);
            AddMenu("Mover a la papelera", "Supr", DeleteCurrent);
            menu.DropDownItems.Add(new ToolStripSeparator());
            AddMenu("Borrar todas las anotaciones", "", () => Canvas.ClearAnnots());
            AddMenu("Pantalla completa", "F11", ToggleFullscreen);
            menu.DropDownItems.Add(new ToolStripSeparator());

            var config = new ToolStripMenuItem("Configuración");
            config.Padding = new Padding(0, Theme.S(3), 0, Theme.S(3));
            var startView = new ToolStripMenuItem("Vista al abrir la app");
            foreach (var m in new[] { ViewMode.Basic, ViewMode.Studio, ViewMode.Immersive })
            {
                string key = ViewKey(m);
                var it = new ToolStripMenuItem(m == ViewMode.Basic ? "Básica (predeterminada)" : m == ViewMode.Studio ? "Estudio" : "Inmersiva");
                it.Click += (s, e) => SetStartView(key);
                startViewItems[key] = it;
                startView.DropDownItems.Add(it);
            }
            StyleSub(startView);
            config.DropDownItems.Add(startView);

            var alphaBg = new ToolStripMenuItem("Fondo de las imágenes transparentes");
            var alphaItems = new List<ToolStripMenuItem>();
            foreach (var opt in new[] {
                new[] { "auto", "Automático: claro si la imagen es oscura" },
                new[] { "light", "Claro (cuadros) siempre" },
                new[] { "dark", "Oscuro siempre" } })
            {
                string key = opt[0];
                var it = new ToolStripMenuItem(opt[1]) { Tag = key };
                it.Click += (s, e) => SetBackdrop(key);
                alphaItems.Add(it);
                alphaBg.DropDownItems.Add(it);
            }
            alphaBg.DropDownItems.Add(new ToolStripMenuItem("F cambia entre claro y oscuro") { Enabled = false });
            alphaBg.DropDownOpening += (s, e) => { foreach (var it in alphaItems) it.Checked = (string)it.Tag == Backdrop.Mode; };
            StyleSub(alphaBg);
            config.DropDownItems.Add(alphaBg);

            var snip = new ToolStripMenuItem("Recortes de pantalla");
            var snipOn = new ToolStripMenuItem("");
            snipOn.Click += (s, e) =>
            {
                if (!SnipHost.Enabled && !Installer.IsInstalled)
                {
                    MessageBox.Show(this, "Para usar los recortes, instala primero " + Installer.AppName + " en este equipo (⋯ › Instalar en este equipo…).", Installer.AppName);
                    return;
                }
                SnipHost.SetOption("snip.enabled", !SnipHost.Enabled);
            };
            var snipKey = new ToolStripMenuItem("Cambiar tecla de recorte…");
            snipKey.Click += (s, e) => SnipHost.ChangeKeyFrom(this);
            var snipFolder = new ToolStripMenuItem("Abrir carpeta de recortes");
            snipFolder.Click += (s, e) =>
            {
                try { Directory.CreateDirectory(SnipHost.Folder); Process.Start("explorer.exe", "\"" + SnipHost.Folder + "\""); }
                catch (Exception ex) { Log.Error("Abrir la carpeta de recortes", ex); }
            };
            var snipSave = new ToolStripMenuItem("Guardar cada recorte en la carpeta");
            snipSave.Click += (s, e) => { Settings.SetBool("snip.save", !SnipHost.SaveToFolder); Settings.Save(); };
            var snipChoose = new ToolStripMenuItem("Cambiar la carpeta…");
            snipChoose.Click += (s, e) => ChooseSnipFolder();
            var snipClean = new ToolStripMenuItem("Mandar a la papelera los recortes de más de");
            var cleanItems = new List<ToolStripMenuItem>();
            foreach (int days in new[] { 0, 7, 30, 90 })
            {
                int d = days;
                var it = new ToolStripMenuItem(d == 0 ? "Nunca (guardarlos todos)" : d + " días");
                it.Tag = d;
                it.Click += (s, e) => SetSnipKeepDays(d);
                cleanItems.Add(it);
                snipClean.DropDownItems.Add(it);
            }
            StyleSub(snipClean);
            var snipMag = new ToolStripMenuItem("Lupa al elegir la zona");
            snipMag.Click += (s, e) => { Settings.SetBool("snip.magnifier", !SnipHost.Magnifier); Settings.Save(); };
            var snipHelp = new ToolStripMenuItem("") { Enabled = false };
            snip.DropDownItems.AddRange(new ToolStripItem[] {
                snipOn, snipKey, snipHelp, new ToolStripSeparator(),
                snipSave, snipChoose, snipClean, snipFolder, new ToolStripSeparator(), snipMag });
            snip.DropDownOpening += (s, e) =>
            {
                Settings.Load();
                bool on = SnipHost.Enabled && Installer.IsInstalled;
                var k = SnipHost.ConfiguredKey;
                snipOn.Text = "Recortar con " + k.Display();
                snipOn.Checked = on;
                var dk = SnipHost.DelayedKey(k);
                snipHelp.Text = dk.IsEmpty ? "Desde el icono junto al reloj: recorte con retardo y repetir zona"
                                           : dk.Display() + ": recorte dentro de 3 s  ·  R en la pantalla: última zona";
                snipSave.Checked = SnipHost.SaveToFolder;
                string folder = SnipHost.Folder;
                snipChoose.Text = "Cambiar la carpeta… (" + Path.GetFileName(folder.TrimEnd('\\')) + ")";
                snipChoose.ToolTipText = folder;
                snipChoose.Enabled = snipSave.Checked;
                snipClean.Enabled = snipSave.Checked;
                foreach (var it in cleanItems) it.Checked = (int)it.Tag == SnipHost.KeepDays;
                snipMag.Checked = SnipHost.Magnifier;
            };
            StyleSub(snip);
            config.DropDownItems.Add(snip);

            var preview = new ToolStripMenuItem("Vista previa con Espacio");
            var previewOn = new ToolStripMenuItem("Activada en el Explorador y el escritorio");
            previewOn.Click += (s, e) =>
            {
                if (!QuickPreview.Enabled && !Installer.IsInstalled)
                {
                    MessageBox.Show(this, "Para usar la vista previa, instala primero " + Installer.AppName + " en este equipo (⋯ › Instalar en este equipo…).", Installer.AppName);
                    return;
                }
                bool on = !QuickPreview.Enabled;
                SnipHost.SetOption("preview.enabled", on);
                if (on && QuickPreview.QuickLookRunning)
                    MessageBox.Show(this, QuickPreview.QuickLookWarning, Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            var previewBlur = new ToolStripMenuItem("Cerrarla al hacer clic en otra ventana");
            previewBlur.Click += (s, e) => SnipHost.SetOption("preview.closeOnBlur", !QuickPreviewForm.CloseOnBlur);
            preview.DropDownItems.AddRange(new ToolStripItem[] { previewOn, previewBlur });
            preview.DropDownOpening += (s, e) =>
            {
                Settings.Load();
                previewOn.Checked = QuickPreview.Enabled && Installer.IsInstalled;
                previewBlur.Checked = QuickPreviewForm.CloseOnBlur;
                previewBlur.Enabled = previewOn.Checked;
            };
            StyleSub(preview);
            config.DropDownItems.Add(preview);
            config.DropDownItems.Add(new ToolStripSeparator());
            var autoUpd = new ToolStripMenuItem("Avisar de versiones nuevas (una vez al día)");
            autoUpd.Click += (s, e) => { Settings.Load(); Settings.SetBool("update.auto", !Updater.Auto); Settings.Save(); };
            config.DropDownItems.Add(autoUpd);
            config.DropDownOpening += (s, e) => { Settings.Load(); autoUpd.Checked = Updater.Auto; };
            var logItem = new ToolStripMenuItem("Abrir el registro de errores");
            logItem.Click += (s, e) => Log.OpenFile();
            config.DropDownItems.Add(logItem);
            StyleSub(config);
            menu.DropDownItems.Add(config);
            UpdateStartViewChecks();

            AddMenu(Installer.IsInstalled ? "Usar como visor predeterminado…" : "Instalar en este equipo…", "", InstallerMenu);
            AddMenu("Atajos de teclado", "F1", ShowHelp);
            AddMenu("Buscar actualizaciones…", "", () => AboutForm.ShowCheck(this, null));
            AddMenu("Acerca de " + Installer.AppName + " y novedades", "", () => AboutForm.ShowFor(this));
        }

        void ChooseSnipFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Carpeta donde se guardan los recortes de pantalla";
                dlg.ShowNewFolderButton = true;
                Settings.Load();
                if (Directory.Exists(SnipHost.Folder)) dlg.SelectedPath = SnipHost.Folder;
                if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return;
                string f = dlg.SelectedPath;
                // la carpeta predeterminada se guarda vacía, por si cambia la ubicación de Imágenes
                Settings.Set("snip.folder", string.Equals(f.TrimEnd('\\'), SnipHost.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? "" : f);
                Settings.Save();
                Log.Info("Carpeta de recortes: " + SnipHost.Folder);
            }
        }

        void SetSnipKeepDays(int days)
        {
            Settings.Load();
            if (days > 0)
            {
                int r = Choice.Ask(this, "Recortes antiguos",
                    "Los recortes de más de " + days + " días de «" + SnipHost.Folder + "» irán a la papelera de reciclaje, ahora y cada día.\n\n" +
                    "Solo se tocan los archivos «Recorte ….png» que crea " + Installer.AppName + "; el resto de la carpeta no se toca.",
                    new[] { "Activar", "Cancelar" }, 0);
                if (r != 0) return;
            }
            Settings.SetInt("snip.keepDays", days);
            Settings.Save();
            if (days > 0)
            {
                int n = SnipHost.CleanOld();
                if (n > 0) MessageBox.Show(this, n + (n == 1 ? " recorte antiguo ha ido" : " recortes antiguos han ido") + " a la papelera.", Installer.AppName);
            }
        }

        void StyleSub(ToolStripMenuItem it)
        {
            it.DropDown.BackColor = Theme.Panel2;
            it.DropDown.ForeColor = Theme.Text;
            it.DropDown.Font = Theme.UI;
            it.DropDown.Renderer = new DarkRenderer();
        }

        void SetStartView(string key)
        {
            Settings.Set("view.start", key);
            Settings.Save();
            UpdateStartViewChecks();
        }

        void UpdateStartViewChecks()
        {
            string cur = ViewKey(ParseView(Settings.Get("view.start", "basic")));
            foreach (var kv in startViewItems) kv.Value.Checked = kv.Key == cur;
        }

        void StyleDropDown(ToolStripDropDownItem dd)
        {
            dd.DropDown.BackColor = Theme.Panel2;
            dd.DropDown.ForeColor = Theme.Text;
            dd.DropDown.Font = Theme.UI;
            ((ToolStripDropDownMenu)dd.DropDown).ImageScalingSize = new Size(Theme.S(18), Theme.S(18));
            dd.DropDown.Renderer = new DarkRenderer();
        }

        void AddMenu(string text, string keys, Action a)
        {
            var it = new ToolStripMenuItem(text);
            it.ShortcutKeyDisplayString = keys;
            it.Click += (s, e) => a();
            it.Padding = new Padding(0, Theme.S(3), 0, Theme.S(3));
            menu.DropDownItems.Add(it);
        }

        void BuildRail()
        {
            rail.Renderer = new GroupRenderer();
            rail.GripStyle = ToolStripGripStyle.Hidden;
            rail.BackColor = Theme.Bg;
            rail.ForeColor = Theme.Text;
            rail.ImageScalingSize = new Size(Theme.S(20), Theme.S(20));
            rail.LayoutStyle = ToolStripLayoutStyle.VerticalStackWithOverflow;
            rail.Dock = DockStyle.Left;
            rail.AutoSize = false;
            rail.Width = Theme.S(58);
            rail.Padding = new Padding(Theme.S(9), Theme.S(12), Theme.S(9), Theme.S(12));
            foreach (var t in AllTools) rail.Items.Add(ToolButton(t));
            var s1 = new ToolStripSeparator(); s1.Margin = new Padding(0, Theme.S(6), 0, Theme.S(6));
            rail.Items.Add(s1);
            rail.Items.Add(Btn(RotLeftIcon(Theme.Text), "Girar a la izquierda (Ctrl+L)", (s, e) => Canvas.Rotate(false)));
            rail.Items.Add(Btn(GRotate, "Girar a la derecha (Ctrl+R)", (s, e) => Canvas.Rotate(true)));
            rail.Items.Add(Btn(EditPaint.GCrop, "Recortar y enderezar (C)", (s, e) => StartCrop()));
            rail.Items.Add(ToolButton(Tool.Redact));
            rail.Visible = false;
            SelectTool(Canvas.Tool);
        }

        void BuildStudio()
        {
            sideHost.Dock = DockStyle.Right;
            sideHost.Visible = false;
            sideHost.TabChanged += (s, e) =>
            {
                if (!sideHost.Editing && Canvas.Tool == Tool.Redact) SelectTool(Tool.Pan);
                Canvas.Focus();
            };
            editSide.StartCrop = StartCrop;
            editSide.ShowResize = ShowResize;
            editSide.AutoEnhance = AutoEnhance;
            editSide.Redact = blur => { Canvas.RedactBlur = blur; SelectTool(Tool.Redact); };
            editSide.RedactActive = () => Canvas.Tool == Tool.Redact;
            FillEditMenu(editMenu.Items);
            editMenu.BackColor = Theme.Panel2; editMenu.ForeColor = Theme.Text; editMenu.Font = Theme.UI;
            editMenu.ImageScalingSize = new Size(Theme.S(18), Theme.S(18));
            editMenu.Renderer = new DarkRenderer();
            side.Colors = StudioColors;
            side.GetColor = () => Canvas.DrawColor;
            side.SetColor = SetColor;
            side.MoreColors = MoreColors;
            side.Widths = Widths;
            side.GetWidth = () => Canvas.StrokeWidth;
            side.SetWidth = SetWidth;
            side.Undo = () => Canvas.Undo();
            side.Redo = () => Canvas.Redo();
            side.ClearAll = () => Canvas.ClearAnnots();
            side.CanUndo = () => Canvas.CanUndo;
            side.CanRedo = () => Canvas.CanRedo;

            film.Dock = DockStyle.Bottom;
            film.Pick = i => NavigateTo(i);
            film.Visible = false;
        }

        void BuildOverlays()
        {
            navL = new OverlayBar { Anchor = OverlayAnchor.LeftMiddle, Round = true, Margin = Theme.S(14), When = () => files.Count > 1 };
            navL.Add(new OverlayItem { Glyph = GPrev, Tip = "Foto anterior (←)", Click = () => Navigate(-1) });
            navR = new OverlayBar { Anchor = OverlayAnchor.RightMiddle, Round = true, Margin = Theme.S(14), When = () => files.Count > 1 };
            navR.Add(new OverlayItem { Glyph = GNext, Tip = "Foto siguiente (→)", Click = () => Navigate(1) });

            var info = new OverlayBar { Anchor = OverlayAnchor.TopLeft, IsLabel = true, Margin = Theme.S(16), When = () => Immersive && Canvas.Image != null };
            info.Add(new OverlayItem { TextFunc = () => CurrentPath != null ? Path.GetFileName(CurrentPath) : "" });
            info.Add(new OverlayItem
            {
                TextFunc = () => (files.Count > 0 && index >= 0 ? (index + 1) + " de " + files.Count + "  ·  " : "") +
                    (Canvas.Image != null ? Canvas.Image.Width + " × " + Canvas.Image.Height + " px" : "")
            });

            var white = Color.FromArgb(238, 238, 238);
            var dark = Color.FromArgb(17, 17, 17);
            var dock = new OverlayBar { Anchor = OverlayAnchor.BottomCenter, Margin = Theme.S(20), When = () => Immersive };
            dock.Add(new OverlayItem { Glyph = GOpen, Tip = "Abrir (Ctrl+O)", Click = OpenDialog });
            dock.Add(new OverlayItem { Glyph = GSave, Tip = "Guardar (Ctrl+S)", Click = () => SaveCurrent(false), IsEnabled = () => Canvas.Image != null });
            dock.Add(new OverlayItem { Glyph = GPrint, Text = "Imprimir", Tip = "Imprimir (Ctrl+P)", Click = ShowPrint });
            dock.Sep();
            dock.Add(new OverlayItem { Glyph = GZoomOut, Tip = "Alejar (−)", Click = () => Canvas.ZoomStep(-1) });
            dock.Add(new OverlayItem
            {
                TextFunc = () => Canvas.Image != null ? Math.Round(Canvas.Zoom * 100) + " %" : "—",
                Tip = "Alternar ajustar / 100 %",
                Click = () => { if (Canvas.FitMode) Canvas.ActualSize(); else Canvas.Fit(); }
            });
            dock.Add(new OverlayItem { Glyph = GZoomIn, Tip = "Acercar (+)", Click = () => Canvas.ZoomStep(1) });
            dock.Add(new OverlayItem { Glyph = GFit, Tip = "Ajustar a la ventana (0)", Click = () => Canvas.Fit() });
            dock.Sep();
            dock.Add(new OverlayItem { Icon = RotLeftIcon(white), Tip = "Girar a la izquierda (Ctrl+L)", Click = () => Canvas.Rotate(false) });
            dock.Add(new OverlayItem { Glyph = GRotate, Tip = "Girar a la derecha (Ctrl+R)", Click = () => Canvas.Rotate(true) });
            dock.Add(new OverlayItem { Glyph = EditPaint.GCrop, Tip = "Recortar y enderezar (C)", Click = StartCrop, IsEnabled = () => Canvas.Image != null });
            OverlayItem editItem = null;
            editItem = dock.Add(new OverlayItem
            {
                Glyph = GEdit, Tip = "Editar: voltear, tamaño, mejora automática…", IsEnabled = () => Canvas.Image != null,
                Click = () => editMenu.Show(Canvas, new Point(editItem.Bounds.Left, editItem.Bounds.Top - Theme.S(6)), ToolStripDropDownDirection.AboveRight)
            });
            dock.Sep();
            dock.Add(new OverlayItem { Glyph = GPen, Text = "Anotar", Tip = "Mostrar u ocultar las herramientas de anotación", Click = ToggleAnnotate, IsChecked = () => annotateOpen });
            dock.Sep();
            foreach (var m in new[] { ViewMode.Basic, ViewMode.Studio, ViewMode.Immersive })
            {
                var mm = m;
                dock.Add(new OverlayItem { Icon = ViewIcon(m, white), IconOn = ViewIcon(m, dark), Tip = ViewName(m), Click = () => SetView(mm), IsChecked = () => view == mm });
            }
            dock.Sep();
            OverlayItem moreItem = null;
            moreItem = dock.Add(new OverlayItem
            {
                Glyph = GMore, Tip = "Más opciones",
                Click = () => menu.DropDown.Show(Canvas, new Point(moreItem.Bounds.Right, moreItem.Bounds.Top - Theme.S(6)), ToolStripDropDownDirection.AboveLeft)
            });

            var tools = new OverlayBar { Anchor = OverlayAnchor.BottomCenter, Margin = Theme.S(20 + 46 + 10), When = () => Immersive && annotateOpen };
            foreach (var t in AllTools)
            {
                if (t == Tool.Pan) continue;
                var tt = t;
                var it = new OverlayItem { Tip = ToolTipFor(t), Click = () => SelectTool(tt), IsChecked = () => Canvas.Tool == tt };
                string g = ToolGlyph(t);
                if (g != null) it.Glyph = g; else { it.Icon = ShapeIcon(t, white); it.IconOn = ShapeIcon(t, dark); }
                tools.Add(it);
            }
            tools.Sep();
            for (int i = 0; i < Palette.Length; i++)
            {
                var c = Palette[i];
                tools.Add(new OverlayItem { Dot = () => c, Tip = PaletteNames[i], Click = () => SetColor(c), IsChecked = () => Canvas.DrawColor.ToArgb() == c.ToArgb() });
            }
            tools.Add(new OverlayItem { Text = "+", Tip = "Más colores…", Click = MoreColors });
            tools.Sep();
            OverlayItem widthItem = null;
            widthItem = tools.Add(new OverlayItem
            {
                TextFunc = () => Canvas.StrokeWidth + " px", Tip = "Grosor del trazo y tamaño del texto",
                Click = () => widthMenu.Show(Canvas, new Point(widthItem.Bounds.Left, widthItem.Bounds.Top - Theme.S(6)), ToolStripDropDownDirection.AboveRight)
            });
            tools.Sep();
            tools.Add(new OverlayItem { Glyph = GUndo, Tip = "Deshacer (Ctrl+Z)", Click = () => Canvas.Undo(), IsEnabled = () => Canvas.CanUndo });
            tools.Add(new OverlayItem { Glyph = GRedo, Tip = "Rehacer (Ctrl+Y)", Click = () => Canvas.Redo(), IsEnabled = () => Canvas.CanRedo });

            Canvas.Overlays.Add(navL);
            Canvas.Overlays.Add(navR);
            Canvas.Overlays.Add(info);
            Canvas.Overlays.Add(tools);
            Canvas.Overlays.Add(dock);
        }

        public void TestOpenAnnotate() { annotateOpen = true; SelectTool(Tool.Pen); }

        void ToggleAnnotate()
        {
            annotateOpen = !annotateOpen;
            if (annotateOpen && Canvas.Tool == Tool.Pan) SelectTool(Tool.Pen);
            else if (!annotateOpen) SelectTool(Tool.Pan);
            Canvas.Invalidate();
        }

        void SelectTool(Tool t)
        {
            Canvas.Tool = t;
            foreach (var kv in toolButtons) foreach (var b in kv.Value) b.Checked = kv.Key == t;
            if (Immersive) annotateOpen = t != Tool.Pan && t != Tool.Redact;
            Canvas.Invalidate();
            editSide.Invalidate();
        }

        // ---------------- edición ----------------
        void FillEditMenu(ToolStripItemCollection items)
        {
            Action<string, string, string, Action> add = (glyph, text, keys, a) =>
            {
                var it = new ToolStripMenuItem(text, glyph != null ? Theme.Glyph(glyph, Theme.S(18), Theme.Text) : null);
                it.ShortcutKeyDisplayString = keys;
                it.Padding = new Padding(0, Theme.S(3), 0, Theme.S(3));
                it.Click += (s, e) => a();
                items.Add(it);
            };
            add(EditPaint.GCrop, "Recortar y enderezar", "C", StartCrop);
            add(EditPaint.GFlipH, "Voltear horizontal (espejo)", "", () => Canvas.Flip(true));
            add(EditPaint.GFlipV, "Voltear vertical", "", () => Canvas.Flip(false));
            add(EditPaint.GResize, "Cambiar tamaño…", "", ShowResize);
            add(EditPaint.GAuto, "Mejora automática", "", AutoEnhance);
            items.Add(new ToolStripSeparator());
            add(null, "Tapar una zona (pixelar)", "D", () => { Canvas.RedactBlur = false; SelectTool(Tool.Redact); });
            add(null, "Tapar una zona (desenfocar)", "", () => { Canvas.RedactBlur = true; SelectTool(Tool.Redact); });
            items.Add(new ToolStripSeparator());
            add(null, "Luz, color, filtros y curvas…", "", OpenStudioEdit);
        }

        void StartCrop()
        {
            if (Canvas.Image == null) return;
            if (Canvas.CropActive) { Canvas.ApplyCrop(); return; }
            SelectTool(Tool.Pan);
            Canvas.BeginCrop();
        }

        void ShowResize()
        {
            if (Canvas.Image == null) return;
            if (Canvas.CropActive) Canvas.ApplyCrop();
            Canvas.CommitAdjust();
            using (var f = new ResizeForm(Canvas.Image.Width, Canvas.Image.Height))
                if (f.ShowDialog(this) == DialogResult.OK) Canvas.ResizeTo(f.NewWidth, f.NewHeight);
        }

        // en la pestaña Editar, la mejora se queda en los deslizadores para retocarla; en el resto se aplica
        void AutoEnhance()
        {
            if (Canvas.Image == null) return;
            if (sideHost.Visible && sideHost.Editing)
            {
                var a = Canvas.PendingAdjust;
                var auto = Canvas.AutoEnhanceSettings();
                a.BalanceLo = auto.BalanceLo; a.BalanceHi = auto.BalanceHi; a.Gamma = auto.Gamma;
                if (a.Contrast == 0) a.Contrast = auto.Contrast;
                if (a.Saturation == 0) a.Saturation = auto.Saturation;
                Canvas.SetPendingAdjust(a);
            }
            else Canvas.AutoEnhanceNow();
        }

        void OpenStudioEdit()
        {
            SetView(ViewMode.Studio);
            sideHost.ShowTab(1);
        }

        public void TestEditTab(int scroll) { sideHost.ShowTab(1); editSide.TestScroll(scroll); }
        public EditSide TestEditSide { get { return editSide; } }
        public CropBar TestCropBar { get { return cropBar; } }
        public bool TestSideEditing { get { return sideHost.Editing; } }

        void OnEditChanged()
        {
            bool crop = Canvas.CropActive;
            if (crop != cropBar.Visible)
            {
                if (crop) cropBar.Reset();
                cropBar.Visible = crop;
                Canvas.BottomReserve = crop ? cropBar.Height + Theme.S(28) : 0;
                PlaceCropBar();
            }
            UpdateTitle(); UpdateUndo(); UpdateStatus();
            editSide.Invalidate();
        }

        void PlaceCropBar()
        {
            cropBar.Width = Math.Max(Theme.S(420), Math.Min(Theme.S(680), Canvas.Width - Theme.S(24)));
            cropBar.Location = new Point((Canvas.Width - cropBar.Width) / 2, Canvas.Height - cropBar.Height - Theme.S(16));
            cropBar.Invalidate();
        }

        void MoreColors()
        {
            using (var cd = new ColorDialog { Color = Canvas.DrawColor, FullOpen = true })
                if (cd.ShowDialog(this) == DialogResult.OK) SetColor(cd.Color);
        }

        void SetColor(Color c)
        {
            Canvas.DrawColor = c;
            var old = colorBtn.Image; colorBtn.Image = Theme.Swatch(c, Theme.S(20)); if (old != null) old.Dispose();
            Settings.SetInt("color", c.ToArgb());
            Settings.Save();
            if (Canvas.Tool == Tool.Pan || Canvas.Tool == Tool.Eraser) SelectTool(Tool.Pen);
            side.Invalidate(); Canvas.Invalidate();
        }

        void SetWidth(float w)
        {
            Canvas.StrokeWidth = w;
            var old = widthBtn.Image; widthBtn.Image = WidthIcon(w); if (old != null) old.Dispose();
            Settings.SetFloat("width", w);
            Settings.Save();
            side.Invalidate(); Canvas.Invalidate();
        }

        void BuildStatus()
        {
            status.Renderer = new StatusRenderer();
            status.BackColor = Theme.Bg;
            status.ForeColor = Theme.TextDim;
            status.Font = Theme.UISmall;
            status.SizingGrip = false;
            status.Padding = new Padding(Theme.S(10), Theme.S(3), Theme.S(10), Theme.S(3));
            lblFile.Spring = true;
            lblFile.TextAlign = ContentAlignment.MiddleLeft;
            foreach (var l in new[] { lblFile, lblDims, lblSize, lblIndex, lblZoom })
            {
                l.ForeColor = Theme.TextDim;
                l.Margin = new Padding(Theme.S(12), 0, 0, 0);
                status.Items.Add(l);
            }
            lblFile.ForeColor = Theme.Text;
            lblFile.Font = new Font(Theme.UISmall, FontStyle.Bold);
        }

        void UpdateTitle()
        {
            string name = CurrentPath != null ? Path.GetFileName(CurrentPath) : null;
            Text = (Canvas.Modified ? "● " : "") + (name != null ? name + " — " : "") + Installer.AppName;
        }

        void UpdateStatus()
        {
            lblFile.Text = CurrentPath != null ? Path.GetFileName(CurrentPath) : "";
            lblDims.Text = Canvas.Image != null ? Canvas.Image.Width + " × " + Canvas.Image.Height + " px" : "";
            lblSize.Text = currentLi != null ? ImageIO.FormatSize(currentLi.FileSize) : "";
            lblIndex.Text = files.Count > 0 && index >= 0 ? (index + 1) + " de " + files.Count : "";
            lblZoom.Text = Canvas.Image != null ? Math.Round(Canvas.Zoom * 100) + " %" : "";
            lblZoomBar.Text = lblZoom.Text;
            if (prevBtn != null) { prevBtn.Enabled = files.Count > 1; nextBtn.Enabled = files.Count > 1; }
            if (side.Visible) UpdateInfo();
        }

        void UpdateFilm()
        {
            if (film.Visible) film.SetFiles(files, index);
        }

        string ExifText(int id)
        {
            if (currentLi == null || currentLi.Props == null) return null;
            foreach (var p in currentLi.Props)
                if (p.Id == id && p.Type == 2 && p.Value != null)
                {
                    string s = Encoding.ASCII.GetString(p.Value).TrimEnd('\0', ' ').Trim();
                    return s.Length > 0 ? s : null;
                }
            return null;
        }

        void UpdateInfo()
        {
            var rows = new List<KeyValuePair<string, string>>();
            if (Canvas.Image != null)
            {
                var es = new CultureInfo("es-ES");
                string date = ExifText(0x9003) ?? ExifText(0x0132);
                DateTime dt;
                if (date != null && DateTime.TryParseExact(date, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                    date = dt.ToString("d MMM yyyy, HH:mm", es);
                else if (CurrentPath != null && File.Exists(CurrentPath))
                    date = File.GetLastWriteTime(CurrentPath).ToString("d MMM yyyy, HH:mm", es);
                if (date != null) rows.Add(new KeyValuePair<string, string>("Fecha", date));
                string make = ExifText(0x010F), model = ExifText(0x0110);
                string cam = model != null && make != null && !model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? make + " " + model : (model ?? make);
                if (cam != null) rows.Add(new KeyValuePair<string, string>("Cámara", cam));
                rows.Add(new KeyValuePair<string, string>("Tamaño", Canvas.Image.Width + " × " + Canvas.Image.Height + " px"));
                if (currentLi != null && CurrentPath != null)
                    rows.Add(new KeyValuePair<string, string>("Archivo", Path.GetExtension(CurrentPath).TrimStart('.').ToUpperInvariant() + " · " + ImageIO.FormatSize(currentLi.FileSize)));
                double wcm = Canvas.Image.Width / 300.0 * 2.54, hcm = Canvas.Image.Height / 300.0 * 2.54;
                rows.Add(new KeyValuePair<string, string>("Imprime nítida", "hasta " + wcm.ToString(wcm >= 10 ? "0" : "0.#", es) + " × " + hcm.ToString(hcm >= 10 ? "0" : "0.#", es) + " cm"));
                if (CurrentPath != null)
                    rows.Add(new KeyValuePair<string, string>("Carpeta", Path.GetFileName(Path.GetDirectoryName(CurrentPath)) ?? ""));
            }
            side.Info = rows;
            side.Invalidate();
        }

        void UpdateUndo()
        {
            if (undoBtn == null) return;
            undoBtn.Enabled = Canvas.CanUndo;
            redoBtn.Enabled = Canvas.CanRedo;
            side.Invalidate();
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
                if (imgs.Count == 0) { MessageBox.Show(this, "No hay fotos en esa carpeta.", Installer.AppName); return; }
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
            UpdateTitle(); UpdateStatus(); UpdateUndo(); UpdateFilm();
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
            if (!Canvas.Modified || Canvas.Image == null) return true;
            int r = Choice.Ask(this, Installer.AppName, "Hay cambios sin guardar en «" + Path.GetFileName(CurrentPath) + "».",
                new[] { "Guardar…", "Descartar cambios", "Cancelar" }, 0);
            if (r == 2) return false;
            if (r == 1) return true;
            return SaveCurrent(false);
        }

        bool SaveCurrent(bool saveAs)
        {
            if (Canvas.Image == null) return false;
            Canvas.FinishEdits();
            string target = CurrentPath;
            if (!saveAs && ImageIO.IsWritable(CurrentPath))
            {
                int r = Choice.Ask(this, "Guardar",
                    "Los cambios (ediciones y anotaciones) se guardarán dentro de la foto.\n\n" +
                    "«Guardar copia» deja intacto el original. «Sobrescribir» reemplaza «" + Path.GetFileName(CurrentPath) + "» y no se puede deshacer.",
                    new[] { "Guardar copia…", "Sobrescribir", "Cancelar" }, 0);
                if (r == 2) return false;
                if (r == 0) saveAs = true;
            }
            else saveAs = true;

            if (saveAs)
            {
                using (var dlg = new SaveFileDialog())
                {
                    // los SVG suelen tener fondo transparente: la copia, en PNG para conservarlo
                    string ext = ImageIO.IsWritable(CurrentPath) ? Path.GetExtension(CurrentPath)
                               : Svg.Handles(Path.GetExtension(CurrentPath).ToLowerInvariant()) ? ".png" : ".jpg";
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
                UpdateTitle(); UpdateStatus(); UpdateUndo(); UpdateFilm();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "No se pudo guardar:\n" + ex.Message, Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally { Cursor = Cursors.Default; }
        }

        void CopyImage()
        {
            if (Canvas.Image == null) return;
            Canvas.FinishEdits();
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
                    UpdateTitle(); UpdateStatus(); UpdateFilm();
                }
                else
                {
                    if (index >= files.Count) index = 0;
                    ShowCurrent();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "No se pudo mover a la papelera:\n" + ex.Message, Installer.AppName);
            }
        }

        public void ShowPrint()
        {
            if (Canvas.Image == null) { MessageBox.Show(this, "Abre primero una foto.", "Imprimir"); return; }
            Canvas.FinishEdits();
            using (var pf = new PrintForm(Canvas.Image, Canvas.Annots, CurrentPath != null ? Path.GetFileName(CurrentPath) : "Foto"))
                pf.ShowDialog(this);
            Settings.Save(); // impresora, papel, margen, columnas… se guardan ya, no solo al cerrar la ventana
        }

        void ToggleFullscreen()
        {
            if (!fullscreen)
            {
                prevState = WindowState; prevBounds = Bounds;
                fullscreen = true;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                fullscreen = false;
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = prevBounds;
                WindowState = prevState;
            }
            ApplyView();
            Canvas.Fit();
        }

        void InstallerMenu()
        {
            if (!Installer.IsInstalled) { Program.AskInstall(this, true); return; }
            Installer.OpenDefaultApps();
        }

        void SetBackdrop(string mode)
        {
            Settings.Set("view.alphaBg", mode);
            Settings.Save();
            Canvas.Invalidate();
        }

        // F: fondo claro u oscuro detrás de las imágenes transparentes (lo contrario de lo que se ve ahora)
        void ToggleBackdrop()
        {
            if (Canvas.Image == null) return;
            SetBackdrop(Canvas.ShowsLightBackdrop ? "dark" : "light");
        }

        void ShowHelp()
        {
            MessageBox.Show(this,
                "Abrir: Ctrl+O      Guardar: Ctrl+S      Guardar como: Ctrl+Mayús+S\n" +
                "Imprimir: Ctrl+P      Copiar: Ctrl+C      Papelera: Supr\n\n" +
                "Vistas: Ctrl+1 básica · Ctrl+2 estudio · Ctrl+3 inmersiva\n" +
                "(la vista con la que se abre la app se elige en ⋯ › Configuración)\n\n" +
                "Foto anterior / siguiente: ← →  (también Re Pág / Av Pág)\n" +
                "Primera / última: Inicio / Fin\n" +
                "Zoom: rueda del ratón, + y −      Ajustar: 0      100 %: 1\n" +
                "Doble clic: alternar ajustar / 100 %      Pantalla completa: F11\n" +
                "Girar: Ctrl+L / Ctrl+R      Recortar y enderezar: C (Intro aplica, Esc cancela)\n" +
                "Tapar una zona (pixelar o desenfocar): D      Ajustes de luz, color, filtros y curvas: vista estudio › Editar\n" +
                "Fondo claro u oscuro en imágenes transparentes (logotipos, SVG): F\n\n" +
                "Herramientas: V mover · P lápiz · M resaltador · L línea · A flecha\n" +
                "R rectángulo · E elipse · T texto · B borrador\n" +
                "Deshacer: Ctrl+Z      Rehacer: Ctrl+Y\n" +
                "Botón central del ratón: mover la foto con cualquier herramienta\n\n" +
                "Recorte de pantalla: " + SnipHost.ConfiguredKey.Display() + " (se cambia en ⋯ › Configuración › Recortes de pantalla)\n" +
                (SnipHost.DelayedKey(SnipHost.ConfiguredKey).IsEmpty ? "" : "Recorte dentro de 3 segundos: " + SnipHost.DelayedKey(SnipHost.ConfiguredKey).Display() + "\n") +
                "Al elegir la zona: R repite la última, L muestra u oculta la lupa, las flechas mueven el cursor un píxel\n" +
                "Vista previa: marca un archivo en el Explorador y pulsa Espacio (← → cambian de archivo, Intro lo abre)",
                "Atajos de teclado", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (Canvas.IsEditingText || ActiveControl is TextBox || ActiveControl is NumericUpDown) return base.ProcessCmdKey(ref msg, keyData);
            if (Canvas.CropActive)
                switch (keyData)
                {
                    case Keys.Enter: Canvas.ApplyCrop(); return true;
                    case Keys.Escape: Canvas.CancelCrop(); return true;
                    case Keys.C: Canvas.ApplyCrop(); return true;
                    case Keys.Left: case Keys.Right: case Keys.PageUp: case Keys.PageDown:
                    case Keys.Home: case Keys.End: case Keys.Delete:
                        return true; // no se cambia de foto a mitad de un recorte
                }
            switch (keyData)
            {
                case Keys.C: StartCrop(); return true;
                case Keys.D: SelectTool(Tool.Redact); return true;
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
                case Keys.Control | Keys.D1: case Keys.Control | Keys.NumPad1: SetView(ViewMode.Basic); return true;
                case Keys.Control | Keys.D2: case Keys.Control | Keys.NumPad2: SetView(ViewMode.Studio); return true;
                case Keys.Control | Keys.D3: case Keys.Control | Keys.NumPad3: SetView(ViewMode.Immersive); return true;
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
                case Keys.F: ToggleBackdrop(); return true;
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
