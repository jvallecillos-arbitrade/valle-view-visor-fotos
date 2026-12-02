using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VisorFotos
{
    // Muestra el HTML de OfficeDoc: barra de aviso arriba (con «Desbloquear y ver como en Office»
    // si el archivo viene de internet), el documento y, en Excel, las pestañas de las hojas abajo.
    class OfficeView : Control
    {
        readonly OfficeDoc.Result doc;
        readonly WebBrowser web;
        readonly Panel bar, tabs;
        readonly List<RoundButton> tabButtons = new List<RoundButton>();
        int page = -1;

        public OfficeView(OfficeDoc.Result doc, bool internet, Action unblock)
        {
            this.doc = doc;
            BackColor = Theme.CanvasBg;

            web = new WebBrowser
            {
                Dock = DockStyle.Fill,
                AllowWebBrowserDrop = false,
                IsWebBrowserContextMenuEnabled = false,
                ScriptErrorsSuppressed = true,
                WebBrowserShortcutsEnabled = false
            };
            // el documento no puede llevar a ningún sitio: solo se carga el HTML generado
            web.Navigating += (s, e) =>
            {
                if (e.Url != null && e.Url.ToString() != "about:blank") e.Cancel = true;
            };
            web.NewWindow += (s, e) => e.Cancel = true;

            bar = new Panel { Dock = DockStyle.Top, Height = Theme.S(internet ? 52 : 38), BackColor = Theme.Panel2 };
            var text = new Label
            {
                AutoSize = false, ForeColor = Theme.Text, BackColor = Theme.Panel2, Font = Theme.UI,
                AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
            };
            string main = internet
                ? "Vista simplificada: este archivo viene de internet y Windows bloquea la vista previa de Office."
                : "Vista simplificada de " + Installer.AppName + ".";
            text.Text = main + (doc.Note.Length > 0 ? "\n" + doc.Note : "");
            var tip = new ToolTip();
            tip.SetToolTip(text, text.Text);
            bar.Controls.Add(text);
            RoundButton btn = null;
            if (internet && unblock != null)
            {
                btn = new RoundButton { Text = "Desbloquear y ver como en Office", Font = Theme.UI };
                btn.Click += (s, e) => unblock();
                bar.Controls.Add(btn);
                tip.SetToolTip(btn, "Quita la marca «descargado de internet», como Propiedades › Desbloquear");
            }
            bar.Resize += (s, e) =>
            {
                int bw = btn != null ? TextRenderer.MeasureText(btn.Text, btn.Font).Width + Theme.S(28) : 0;
                if (btn != null) btn.SetBounds(bar.Width - bw - Theme.S(10), (bar.Height - Theme.S(32)) / 2, bw, Theme.S(32));
                text.SetBounds(Theme.S(12), 0, bar.Width - Theme.S(24) - (bw > 0 ? bw + Theme.S(10) : 0), bar.Height);
            };
            bar.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, bar.Height - 1, bar.Width, bar.Height - 1); };
            if (doc.Note.Length > 0 && !internet) bar.Height = Theme.S(52);

            tabs = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(40), BackColor = Theme.Panel, Visible = doc.Pages.Count > 1, AutoScroll = true };
            if (doc.Pages.Count > 1)
            {
                int x = Theme.S(8);
                for (int i = 0; i < doc.Pages.Count; i++)
                {
                    int idx = i;
                    var b = new RoundButton { Text = doc.Names[i], Font = Theme.UI };
                    int w = Math.Min(Theme.S(220), TextRenderer.MeasureText(doc.Names[i], Theme.UIBold).Width + Theme.S(24));
                    b.SetBounds(x, Theme.S(5), w, Theme.S(28));
                    b.Click += (s, e) => ShowPage(idx);
                    tabs.Controls.Add(b);
                    tabButtons.Add(b);
                    x += w + Theme.S(4);
                }
            }

            Controls.Add(web);
            Controls.Add(tabs);
            Controls.Add(bar);
            ShowPage(0);
        }

        void ShowPage(int i)
        {
            if (i == page || i < 0 || i >= doc.Pages.Count) return;
            page = i;
            for (int k = 0; k < tabButtons.Count; k++) tabButtons[k].Checked = k == i;
            web.DocumentText = doc.Pages[i];
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) web.Dispose();
            base.Dispose(disposing);
        }
    }

    // Archivos de internet que solo puede mostrar Windows (.doc, .xls antiguos, PDF…): aviso y botón
    class BlockedView : Control
    {
        public BlockedView(string message, Action unblock)
        {
            BackColor = Theme.CanvasBg;
            var lbl = new Label
            {
                Text = message, ForeColor = Theme.Text, Font = Theme.UI, AutoSize = false,
                TextAlign = ContentAlignment.BottomCenter, UseMnemonic = false
            };
            var btn = new RoundButton { Text = "Desbloquear y ver", Font = Theme.UI };
            btn.Click += (s, e) => unblock();
            Controls.Add(lbl);
            Controls.Add(btn);
            Resize += (s, e) =>
            {
                int w = Math.Min(Width - Theme.S(40), Theme.S(460));
                lbl.SetBounds((Width - w) / 2, Height / 2 - Theme.S(80), w, Theme.S(64));
                int bw = Theme.S(180);
                btn.SetBounds((Width - bw) / 2, Height / 2 - Theme.S(4), bw, Theme.S(34));
            };
        }
    }
}
