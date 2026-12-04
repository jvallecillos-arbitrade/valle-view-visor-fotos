using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;

namespace VisorFotos
{
    enum Tool { Pan, Pen, Highlighter, Line, Arrow, Rect, Ellipse, Text, Eraser, Redact }

    // Todas las coordenadas y grosores están en píxeles de la imagen
    abstract class Annot
    {
        public Color Color;
        public float Width;
        public abstract void Draw(Graphics g);
        public abstract RectangleF Bounds { get; }
        public abstract bool Hit(PointF p, float tol);
        public abstract void Transform(Func<PointF, PointF> f);

        // copia independiente (las ediciones de la foto transforman copias, y el historial guarda las originales)
        public Annot Clone() { var c = (Annot)MemberwiseClone(); c.CloneParts(); return c; }
        protected virtual void CloneParts() { }

        // al cambiar el tamaño de la foto, los grosores y el texto cambian en la misma proporción
        public virtual void ScaleBy(float s) { Width *= s; }

        protected static float SegDist(PointF p, PointF a, PointF b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float len2 = dx * dx + dy * dy;
            float t = len2 == 0 ? 0 : ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
            t = Math.Max(0, Math.Min(1, t));
            float x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
            return (float)Math.Sqrt(x * x + y * y);
        }

        public static void DrawAll(Graphics g, IEnumerable<Annot> list)
        {
            var sm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var a in list) a.Draw(g);
            g.SmoothingMode = sm;
        }

        public static Bitmap Flatten(Bitmap src, IList<Annot> list)
        {
            var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            bmp.SetResolution(96, 96);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height));
                g.CompositingMode = CompositingMode.SourceOver;
                if (list != null) DrawAll(g, list);
            }
            return bmp;
        }
    }

    class StrokeAnnot : Annot
    {
        public List<PointF> Points = new List<PointF>();
        public bool Highlighter;

        public override void Draw(Graphics g)
        {
            if (Points.Count == 0) return;
            Color c = Highlighter ? Color.FromArgb(110, Color) : Color;
            using (var pen = new Pen(c, Width))
            {
                pen.StartCap = Highlighter ? LineCap.Square : LineCap.Round;
                pen.EndCap = pen.StartCap;
                pen.LineJoin = LineJoin.Round;
                if (Points.Count == 1)
                {
                    using (var b = new SolidBrush(c))
                        g.FillEllipse(b, Points[0].X - Width / 2, Points[0].Y - Width / 2, Width, Width);
                    return;
                }
                using (var path = new GraphicsPath())
                {
                    path.AddLines(Points.ToArray());
                    g.DrawPath(pen, path);
                }
            }
        }

        public override RectangleF Bounds
        {
            get
            {
                if (Points.Count == 0) return RectangleF.Empty;
                float x1 = Points.Min(p => p.X), y1 = Points.Min(p => p.Y), x2 = Points.Max(p => p.X), y2 = Points.Max(p => p.Y);
                var r = RectangleF.FromLTRB(x1, y1, x2, y2);
                r.Inflate(Width / 2, Width / 2);
                return r;
            }
        }

        public override bool Hit(PointF p, float tol)
        {
            if (Points.Count == 1) return SegDist(p, Points[0], Points[0]) <= tol + Width / 2;
            for (int i = 1; i < Points.Count; i++)
                if (SegDist(p, Points[i - 1], Points[i]) <= tol + Width / 2) return true;
            return false;
        }

        public override void Transform(Func<PointF, PointF> f)
        {
            for (int i = 0; i < Points.Count; i++) Points[i] = f(Points[i]);
        }

        protected override void CloneParts() { Points = new List<PointF>(Points); }
    }

    class ShapeAnnot : Annot
    {
        public Tool Kind;
        public PointF P1, P2;

        RectangleF Norm { get { return RectangleF.FromLTRB(Math.Min(P1.X, P2.X), Math.Min(P1.Y, P2.Y), Math.Max(P1.X, P2.X), Math.Max(P1.Y, P2.Y)); } }

        public override void Draw(Graphics g)
        {
            using (var pen = new Pen(Color, Width))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                var r = Norm;
                switch (Kind)
                {
                    case Tool.Line: g.DrawLine(pen, P1, P2); break;
                    case Tool.Rect: g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); break;
                    case Tool.Ellipse: g.DrawEllipse(pen, r); break;
                    case Tool.Arrow: DrawArrow(g, pen); break;
                }
            }
        }

        void DrawArrow(Graphics g, Pen pen)
        {
            float dx = P2.X - P1.X, dy = P2.Y - P1.Y;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.5f) return;
            float ux = dx / len, uy = dy / len;
            float head = Math.Min(len * 0.6f, Width * 3.2f + 8);
            float half = head * 0.6f;
            var bx = P2.X - ux * head; var by = P2.Y - uy * head;
            g.DrawLine(pen, P1, new PointF(P2.X - ux * head * 0.6f, P2.Y - uy * head * 0.6f));
            var pts = new[] {
                P2,
                new PointF(bx - uy * half, by + ux * half),
                new PointF(bx + uy * half, by - ux * half)
            };
            using (var b = new SolidBrush(Color)) g.FillPolygon(b, pts);
        }

        public override RectangleF Bounds
        {
            get { var r = Norm; float w = Width * 4 + 8; r.Inflate(w, w); return r; }
        }

        public override bool Hit(PointF p, float tol)
        {
            float t = tol + Width / 2;
            var r = Norm;
            switch (Kind)
            {
                case Tool.Line:
                case Tool.Arrow:
                    return SegDist(p, P1, P2) <= t;
                case Tool.Rect:
                    return SegDist(p, new PointF(r.Left, r.Top), new PointF(r.Right, r.Top)) <= t ||
                           SegDist(p, new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom)) <= t ||
                           SegDist(p, new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom)) <= t ||
                           SegDist(p, new PointF(r.Left, r.Bottom), new PointF(r.Left, r.Top)) <= t;
                default:
                    {
                        float rx = r.Width / 2, ry = r.Height / 2;
                        if (rx < 1 || ry < 1) return r.Contains(p);
                        float cx = r.X + rx, cy = r.Y + ry;
                        double nx = (p.X - cx) / rx, ny = (p.Y - cy) / ry;
                        double d = Math.Sqrt(nx * nx + ny * ny);
                        return Math.Abs(d - 1) * Math.Min(rx, ry) <= t;
                    }
            }
        }

        public override void Transform(Func<PointF, PointF> f) { P1 = f(P1); P2 = f(P2); }
    }

    class TextAnnot : Annot
    {
        public PointF Pos;
        public string Text = "";
        public float Size; // altura de fuente en píxeles de imagen

        GraphicsPath MakePath()
        {
            var path = new GraphicsPath();
            using (var ff = new FontFamily("Segoe UI"))
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
                path.AddString(Text, ff, (int)FontStyle.Bold, Size, Pos, sf);
            return path;
        }

        public override void Draw(Graphics g)
        {
            if (string.IsNullOrEmpty(Text)) return;
            using (var path = MakePath())
            {
                bool dark = Color.GetBrightness() < 0.45f;
                using (var outline = new Pen(dark ? Color.FromArgb(200, 255, 255, 255) : Color.FromArgb(170, 0, 0, 0), Math.Max(1f, Size / 9f)))
                {
                    outline.LineJoin = LineJoin.Round;
                    g.DrawPath(outline, path);
                }
                using (var b = new SolidBrush(Color)) g.FillPath(b, path);
            }
        }

        public override RectangleF Bounds
        {
            get { using (var p = MakePath()) { var r = p.GetBounds(); r.Inflate(Size / 8, Size / 8); return r; } }
        }

        public override bool Hit(PointF p, float tol)
        {
            var r = Bounds; r.Inflate(tol, tol); return r.Contains(p);
        }

        public override void Transform(Func<PointF, PointF> f)
        {
            // gira la esquina del bloque de texto manteniendo el texto horizontal
            var b = Bounds;
            var c = f(new PointF(b.X + b.Width / 2, b.Y + b.Height / 2));
            var off = new PointF(Pos.X - (b.X + b.Width / 2), Pos.Y - (b.Y + b.Height / 2));
            Pos = new PointF(c.X + off.X, c.Y + off.Y);
        }

        public override void ScaleBy(float s)
        {
            // se escala alrededor del centro del bloque, que ya está en su sitio
            var b = Bounds;
            var c = new PointF(b.X + b.Width / 2, b.Y + b.Height / 2);
            Size *= s;
            var nb = Bounds;
            Pos = new PointF(Pos.X + c.X - (nb.X + nb.Width / 2), Pos.Y + c.Y - (nb.Y + nb.Height / 2));
        }
    }
}
