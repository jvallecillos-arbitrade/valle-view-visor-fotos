using System;
using System.Drawing;
using System.Windows.Forms;

namespace VisorFotos
{
    // Pregunta con botones que dicen lo que hacen (en vez de Sí / No / Cancelar).
    // Devuelve el índice del botón pulsado; Esc o cerrar la ventana devuelven el último (el de cancelar).
    class Choice : Form
    {
        int result;

        public static int Ask(IWin32Window owner, string title, string text, string[] buttons, int primary)
        {
            using (var f = new Choice(title, text, buttons, primary))
            {
                f.result = buttons.Length - 1;
                if (owner != null) f.ShowDialog(owner); else f.ShowDialog();
                return f.result;
            }
        }

        internal Choice(string title, string text, string[] buttons, int primary)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.UI;
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            KeyPreview = true;

            int pad = Theme.S(20), bh = Theme.S(34), gap = Theme.S(8);
            var bw = new int[buttons.Length];
            int total = 0;
            for (int i = 0; i < buttons.Length; i++)
            {
                bw[i] = Math.Max(Theme.S(96), TextRenderer.MeasureText(buttons[i], i == primary ? Theme.UIBold : Theme.UI).Width + Theme.S(28));
                total += bw[i] + (i > 0 ? gap : 0);
            }
            int width = Math.Max(Theme.S(440), total + pad * 2);
            var sz = TextRenderer.MeasureText(text, Theme.UI, new Size(width - pad * 2, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            var label = new Label
            {
                Text = text, AutoSize = false, UseMnemonic = false,
                Location = new Point(pad, pad), Size = new Size(width - pad * 2, sz.Height + Theme.S(4))
            };
            Controls.Add(label);
            int by = label.Bottom + Theme.S(20);
            int x = width - pad - total;
            for (int i = 0; i < buttons.Length; i++)
            {
                int idx = i;
                var b = Theme.MakeButton(buttons[i], i == primary);
                b.SetBounds(x, by, bw[i], bh);
                b.Click += (s, e) => { result = idx; Close(); };
                Controls.Add(b);
                if (i == primary) AcceptButton = b;
                if (i == buttons.Length - 1) CancelButton = b;
                x += bw[i] + gap;
            }
            ClientSize = new Size(width, by + bh + pad);
            Shown += (s, e) => { if (AcceptButton != null) ((Control)AcceptButton).Focus(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
        }
    }
}
