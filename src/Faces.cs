// 時計の盤面(アナログ・デジタル各15種と、写真)の描画
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;

public enum Mode { Clock, Timer, Stopwatch }

// 盤面に表示する内容
public class View
{
    public Mode Mode;
    public DateTime Now;
    public string Main = "", Sec = "", Caption = "", ShortDate = "";
    public double Progress = -1;   // 0～1。負なら出さない
    public double Spin;            // ストップウォッチの1秒未満(0～1)。1秒で1周する針に使う
    public bool Seconds = true;
    public bool Running;
    public Motion Motion;          // 数字の動き。null なら止まった絵
}

public static class Draw
{
    public static readonly string[] Sans = { "Segoe UI", "Yu Gothic UI", "Meiryo", "Noto Sans CJK JP" };
    public static readonly string[] SansBold = { "Segoe UI Semibold", "Segoe UI", "Yu Gothic UI", "Noto Sans CJK JP" };
    public static readonly string[] Light = { "Segoe UI Light", "Segoe UI", "Noto Sans CJK JP" };
    public static readonly string[] Condensed = { "Bahnschrift", "Segoe UI", "Noto Sans CJK JP" };
    public static readonly string[] Serif = { "Georgia", "Times New Roman", "Noto Serif CJK JP" };
    public static readonly string[] Mono = { "Consolas", "Courier New", "Noto Sans Mono CJK JP" };
    public static readonly string[] Jp = { "Yu Gothic UI", "Meiryo", "MS UI Gothic", "Noto Sans CJK JP" };
    public static readonly string[] Mincho = { "Yu Mincho", "MS PMincho", "BIZ UDPMincho", "Noto Serif CJK JP", "Noto Sans CJK JP" };
    public static readonly string[] Kyokasho = { "UD デジタル 教科書体 NP-R", "UD Digi Kyokasho NP-R", "Yu Gothic UI", "Noto Sans CJK JP" };

    static readonly Dictionary<string, FontFamily> families = new Dictionary<string, FontFamily>();
    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

    static FontFamily Family(string[] names)
    {
        FontFamily f;
        if (families.TryGetValue(names[0], out f)) return f;
        foreach (string n in names)
        {
            if (Linux.On && !Linux.HasFont(n)) continue; // ない書体を頼むと、環境によって違う書体になるため
            try { f = new FontFamily(n); break; }
            catch (ArgumentException) { }
        }
        return families[names[0]] = f ?? FontFamily.GenericSansSerif;
    }

    // 盤面の座標(拡大縮小前)での文字サイズ
    public static Font F(string[] names, float size, bool bold = false)
    {
        string key = names[0] + "|" + size + "|" + bold;
        Font f;
        if (fonts.TryGetValue(key, out f)) return f;
        FontFamily m = Family(names);
        FontStyle s = bold ? FontStyle.Bold : FontStyle.Regular;
        if (!m.IsStyleAvailable(s)) s = m.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
        return fonts[key] = new Font(m, size, s, GraphicsUnit.Pixel);
    }

    public static Color C(int rgb, int a = 255) { return Color.FromArgb(a, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
    public static SolidBrush B(int rgb, int a = 255) { return new SolidBrush(C(rgb, a)); }
    public static Color Mix(Color a, Color b, double t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
    public static PointF P(double deg, double r)
    {
        double a = deg * Math.PI / 180;
        return new PointF((float)(r * Math.Sin(a)), (float)(-r * Math.Cos(a)));
    }

    public static readonly StringFormat Center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    public static readonly StringFormat Near = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center };
    public static readonly StringFormat Far = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };

    public static void Text(Graphics g, string s, Font f, Color c, float x, float y, StringFormat fmt = null)
    {
        if (string.IsNullOrEmpty(s)) return;
        using (Brush b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, fmt ?? Center);
    }

    public static void Disc(Graphics g, Brush b, double r, double x = 0, double y = 0)
    {
        g.FillEllipse(b, (float)(x - r), (float)(y - r), (float)(r * 2), (float)(r * 2));
        b.Dispose();
    }
    public static void Ring(Graphics g, Color c, float w, double r, double x = 0, double y = 0)
    {
        using (Pen p = new Pen(c, w)) g.DrawEllipse(p, (float)(x - r), (float)(y - r), (float)(r * 2), (float)(r * 2));
    }
    // 中心から外へ色が変わる円
    public static void Radial(Graphics g, int inner, int outer, double r, double x = 0, double y = 0)
    {
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse((float)(x - r), (float)(y - r), (float)(r * 2), (float)(r * 2));
            using (PathGradientBrush b = new PathGradientBrush(p))
            {
                b.CenterPoint = new PointF((float)(x - r * .15), (float)(y - r * .25));
                b.CenterColor = C(inner);
                b.SurroundColors = new[] { C(outer) };
                Disc(g, B(outer), r, x, y);
                g.FillPath(b, p);
            }
        }
    }
    public static LinearGradientBrush Slope(RectangleF r, int a, int b, float angle)
    {
        r.Inflate(1, 1);
        return new LinearGradientBrush(r, C(a), C(b), angle);
    }
    public static void Rim(Graphics g, int light, int dark, double r = 97, double w = 6)
    {
        RectangleF q = new RectangleF((float)-r, (float)-r, (float)r * 2, (float)r * 2);
        Disc(g, Slope(q, light, dark, 60), r);
        Disc(g, Slope(q, dark, light, 60), r - w * .55);
    }
    public static GraphicsPath Round(RectangleF r, float d)
    {
        GraphicsPath p = new GraphicsPath();
        d = Math.Min(d * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    public static void Box(Graphics g, Brush b, RectangleF r, float radius)
    {
        using (GraphicsPath p = Round(r, radius)) g.FillPath(b, p);
        b.Dispose();
    }
    public static void Frame(Graphics g, Color c, float w, RectangleF r, float radius)
    {
        using (GraphicsPath p = Round(r, radius)) using (Pen n = new Pen(c, w)) g.DrawPath(n, p);
    }
    public static void Glow(Graphics g, GraphicsPath p, Color c, float w, double strength = 1)
    {
        float[] k = { 3.2f, 2f, 1f };
        int[] a = { 26, 44, 70 };
        for (int i = 0; i < 3; i++)
            using (Pen n = new Pen(Color.FromArgb((int)Math.Min(255, a[i] * strength), c), w * k[i]) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawPath(n, p);
    }
    public static void Ticks(Graphics g, Color c, double r, double in5, float w5, double in1, float w1)
    {
        for (int i = 0; i < 60; i++)
        {
            bool h = i % 5 == 0;
            float w = h ? w5 : w1;
            if (w <= 0) continue;
            using (Pen p = new Pen(c, w)) g.DrawLine(p, P(i * 6, r), P(i * 6, h ? in5 : in1));
        }
    }
    public static void Numbers(Graphics g, Font f, Color c, double r, Func<int, string> name, bool turn = false)
    {
        for (int i = 1; i <= 12; i++)
        {
            string s = name(i);
            if (s == null) continue;
            PointF p = P(i * 30, r);
            GraphicsState st = g.Save();
            g.TranslateTransform(p.X, p.Y);
            if (turn) g.RotateTransform(i * 30);
            Text(g, s, f, c, 0, 0);
            g.Restore(st);
        }
    }
    public static string Roman(int i) { return new[] { "", "I", "II", "III", "IIII", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII" }[i]; }
    public static string Kanji(int i) { return new[] { "", "一", "二", "三", "四", "五", "六", "七", "八", "九", "十", "十一", "十二" }[i]; }

    // 文中の数字を漢数字にする(西暦は「二〇二六」、ほかは「二十五」)
    public static string KanjiText(string s)
    {
        return System.Text.RegularExpressions.Regex.Replace(s, "[0-9]+", delegate(System.Text.RegularExpressions.Match m)
        {
            int n = int.Parse(m.Value);
            if (m.Length > 2 || n == 0) return string.Concat(m.Value.Select(c => KanjiDigits[c - '0'].ToString()));
            return (n >= 20 ? KanjiDigits[n / 10].ToString() : "") + (n >= 10 ? "十" : "") + (n % 10 > 0 ? KanjiDigits[n % 10].ToString() : "");
        });
    }
    public const string KanjiDigits = "〇一二三四五六七八九";

    // 時刻の1文字を漢数字で描く。コロンは朱色の点
    public static void KanjiGlyph(Graphics g, char c, RectangleF r)
    {
        if (c == ':') { foreach (float y in new[] { .32f, .68f }) Disc(g, B(0xb03a2e), r.Height * .055, r.X + r.Width / 2, r.Y + r.Height * y); return; }
        GraphicsState st = g.Save();
        g.TranslateTransform(r.X + r.Width / 2, r.Y + r.Height / 2);
        g.ScaleTransform(r.Height / 50, r.Height / 50);
        Text(g, c >= '0' && c <= '9' ? KanjiDigits[c - '0'].ToString() : c.ToString(), F(Mincho, 48, true), C(0x2b211a), 0, 1);
        g.Restore(st);
    }

    public static void Gear(Graphics g, double x, double y, double r, int teeth, double angle, Color c, Color hole)
    {
        List<PointF> pts = new List<PointF>();
        for (int i = 0; i < teeth; i++)
        {
            double a = angle + 360.0 * i / teeth, s = 360.0 / teeth;
            pts.Add(P(a, r * .86)); pts.Add(P(a + s * .22, r)); pts.Add(P(a + s * .5, r)); pts.Add(P(a + s * .72, r * .86));
        }
        GraphicsState st = g.Save();
        g.TranslateTransform((float)x, (float)y);
        using (GraphicsPath p = new GraphicsPath(FillMode.Alternate))
        {
            p.AddPolygon(pts.ToArray());
            for (int i = 0; i < 5; i++)
            {
                PointF q = P(angle + i * 72, r * .48);
                float d = (float)(r * .2);
                p.AddEllipse(q.X - d, q.Y - d, d * 2, d * 2);
            }
            using (Brush b = new SolidBrush(c)) g.FillPath(b, p);
            using (Pen n = new Pen(Color.FromArgb(120, 0, 0, 0), .6f)) g.DrawPath(n, p);
        }
        Disc(g, new SolidBrush(hole), r * .12);
        g.Restore(st);
    }
}

public abstract class Face
{
    public string Name;
    public bool IsPhoto;    // 選んだ写真を背景にする
    public bool Kanji;      // 数字をすべて漢数字で出す
    public abstract SizeF Unit { get; }
    public abstract void Back(Graphics g, View v);
    public abstract void Front(Graphics g, View v);

    public static void Quality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias; // 透過ウィンドウではClearTypeが使えない
    }

    public Bitmap Render(View v, float scale)
    {
        Bitmap b = new Bitmap((int)Math.Ceiling(Unit.Width * scale), (int)Math.Ceiling(Unit.Height * scale), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            Quality(g);
            g.ScaleTransform(scale, scale);
            GraphicsState st = g.Save();
            Back(g, v);
            g.Restore(st);
            Front(g, v);
        }
        return b;
    }
}

public enum Hands { Taper, Bar, Breguet, Lume, Thin, Outline }

// 盤面の座標は中心が原点、半径100
public class AnalogFace : Face
{
    public Action<Graphics> Dial;
    public Action<Graphics, View> Extra;      // 小さな針など、動く部分
    public Hands Kind;
    public int Hand = 0x202020, Accent = 0xd8312a, Ink = 0x333333, Center = 0xffffff;
    public string[] Font = Draw.Sans;
    public float DateY = 34;
    public float RingR = 53;                  // タイマーの環の半径。文字盤の数字に重ならない大きさ
    public bool OwnDate, ExtraAlways;
    public float OffsetY, Zoom = 1;           // 文字盤が中央にないデザインの、針の中心と倍率

    public override SizeF Unit { get { return new SizeF(200, 200); } }

    public override void Back(Graphics g, View v)
    {
        g.TranslateTransform(100, 100);
        Dial(g);
    }

    void DrawHand(Graphics g, double deg, float len, float w)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            GraphicsState st = g.Save();
            if (pass == 0) g.TranslateTransform(1.2f, 1.8f);
            g.RotateTransform((float)deg);
            Color c = pass == 0 ? Color.FromArgb(60, 0, 0, 0) : Draw.C(Hand);
            using (Brush b = new SolidBrush(c))
            using (GraphicsPath p = new GraphicsPath())
            {
                switch (Kind)
                {
                    case Hands.Taper:
                        p.AddPolygon(new[] { new PointF(-w * .62f, 14), new PointF(-w * .5f, 0), new PointF(-w * .28f, -len), new PointF(w * .28f, -len), new PointF(w * .5f, 0), new PointF(w * .62f, 14) });
                        break;
                    case Hands.Bar:
                        p.AddPath(Draw.Round(new RectangleF(-w / 2, -len, w, len + 11), w * .2f), false);
                        break;
                    case Hands.Thin:
                        p.AddPath(Draw.Round(new RectangleF(-w * .32f, -len, w * .64f, len), w * .32f), false);
                        break;
                    case Hands.Breguet:
                        p.FillMode = FillMode.Winding;
                        p.AddPolygon(new[] { new PointF(-w * .22f, 12), new PointF(-w * .22f, -len * .68f), new PointF(w * .22f, -len * .68f), new PointF(w * .22f, 12) });
                        p.AddPolygon(new[] { new PointF(-w * .42f, -len * .78f), new PointF(0, -len), new PointF(w * .42f, -len * .78f) });
                        break;
                    default:
                        p.AddPolygon(new[] { new PointF(-w * .22f, 10), new PointF(-w * .22f, -len * .25f), new PointF(-w * .5f, -len * .34f), new PointF(-w * .5f, -len * .88f), new PointF(0, -len), new PointF(w * .5f, -len * .88f), new PointF(w * .5f, -len * .34f), new PointF(w * .22f, -len * .25f), new PointF(w * .22f, 10) });
                        break;
                }
                g.FillPath(b, p);
                if (Kind == Hands.Breguet)
                    using (Pen n = new Pen(c, w * .3f)) g.DrawEllipse(n, -w * .55f, -len * .78f, w * 1.1f, w * 1.1f);
                if (pass == 1 && (Kind == Hands.Lume || Kind == Hands.Outline))
                    using (Brush l = Draw.B(Kind == Hands.Lume ? 0xdff5d0 : 0x1a1a1e, Kind == Hands.Lume ? 255 : 150))
                        g.FillPolygon(l, new[] { new PointF(-w * .28f, -len * .38f), new PointF(-w * .28f, -len * .85f), new PointF(0, -len * .92f), new PointF(w * .28f, -len * .85f), new PointF(w * .28f, -len * .38f) });
            }
            g.Restore(st);
        }
    }

    public override void Front(Graphics g, View v)
    {
        GraphicsState st = g.Save();
        g.TranslateTransform(100, 100 + OffsetY);
        g.ScaleTransform(Zoom, Zoom);
        if (v.Mode == Mode.Clock)
        {
            if (Extra != null) Extra(g, v);
            if (Kanji && v.ShortDate.Length > 0)
            {
                Draw.Text(g, Draw.KanjiText(v.Now.Month + "月" + v.Now.Day + "日"), Draw.F(Font, 9.5f, true), Draw.C(Ink), 0, DateY - 4);
                Draw.Text(g, "日月火水木金土"[(int)v.Now.DayOfWeek] + "曜日", Draw.F(Font, 9.5f, true), Draw.C(Ink), 0, DateY + 9);
            }
            else if (!OwnDate) Draw.Text(g, v.ShortDate, Draw.F(Draw.Jp, 9), Draw.C(Ink, 220), 0, DateY);
            double s = v.Now.Second, m = v.Now.Minute + (v.Seconds ? s / 60 : 0), h = v.Now.Hour % 12 + m / 60;
            DrawHand(g, h * 30, 48, 8.5f);
            DrawHand(g, m * 6, 73, 6.5f);
            if (v.Seconds) Second(g, s * 6, 0, 80, 1.5f, Accent);
            Draw.Disc(g, Draw.B(v.Seconds ? Accent : Hand), 4.2);
            Draw.Disc(g, Draw.B(Center), 1.4);
        }
        else
        {
            // タイマーとストップウォッチは、盤面の内側に残りや経過を環で示す
            if (ExtraAlways) Extra(g, v);
            double k = Math.Max(0, Math.Min(1, v.Progress));
            if (v.Mode == Mode.Stopwatch)
            {
                // 太い針は1分で1周、細い針は1秒で1周する
                Second(g, k * 360, RingR + 6, 80, 3.6f, Accent);
                Second(g, v.Spin * 360, RingR + 6, 90, 2.4f, Hand);
            }
            g.ScaleTransform(RingR / 54, RingR / 54);
            Draw.Disc(g, Draw.B(Center), 58);
            Draw.Ring(g, Draw.C(Accent, 50), 6, 54);
            // 円弧が短すぎると、GDI+ が OutOfMemoryException を出す
            if (k * 360 >= 1)
                using (Pen p = new Pen(Draw.C(Accent), 6) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(p, -54, -54, 108, 108, -90, (float)(360 * k));
            Color ink = Draw.C(Readable(Ink, Center));
            if (Kanji)
            {
                foreach (KeyValuePair<char, RectangleF> c in Digits.Cells(v.Main, new RectangleF(-45, -15, 90, 30), 1, 0)) Draw.KanjiGlyph(g, c.Key, c.Value);
                foreach (KeyValuePair<char, RectangleF> c in Digits.Cells(v.Sec, new RectangleF(-20, 17, 40, 14), 1, 0)) Draw.KanjiGlyph(g, c.Key, c.Value);
                Draw.Text(g, v.Caption, Draw.F(Font, 9, true), ink, 0, -28);
                g.Restore(st);
                return;
            }
            Digits.Text(g, v.Main, new RectangleF(-42, -16, 84, 30), Draw.SansBold, ink, 0);
            Draw.Text(g, v.Sec.Length > 0 ? "." + v.Sec : "", Draw.F(Draw.Sans, 12), ink, 0, 24);
            Draw.Text(g, v.Caption, Draw.F(Draw.Jp, 8.5f), Color.FromArgb(200, ink), 0, -28);
        }
        g.Restore(st);
    }

    static int Readable(int ink, int back)
    {
        Color a = Draw.C(ink), b = Draw.C(back);
        return Math.Abs(a.GetBrightness() - b.GetBrightness()) > .4 ? ink : b.GetBrightness() > .5 ? 0x202020 : 0xf2f2f2;
    }

    void Second(Graphics g, double deg, float from, float len, float width, int color)
    {
        GraphicsState st = g.Save();
        g.RotateTransform((float)deg);
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddLine(0, from == 0 ? 18 : -from, 0, -len);
            using (Pen n = new Pen(Draw.C(color), width) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawPath(n, p);
        }
        g.Restore(st);
    }
}

// 数字の描き方。時刻が変わっても幅が揺れないよう、1文字ずつ同じ幅の枠に置く
public static class Digits
{
    const float ColonWidth = .46f;

    public static List<KeyValuePair<char, RectangleF>> Cells(string s, RectangleF r, float aspect, int align, float gap = 0)
    {
        float units = s.Sum(c => c == ':' ? ColonWidth : 1f) + gap * (s.Length - 1);
        float h = Math.Min(r.Height, r.Width / (units * aspect)), w = h * aspect;
        float x = align < 0 ? r.X : align > 0 ? r.Right - units * w : r.X + (r.Width - units * w) / 2;
        float y = align == 0 ? r.Y + (r.Height - h) / 2 : r.Bottom - h;
        List<KeyValuePair<char, RectangleF>> list = new List<KeyValuePair<char, RectangleF>>();
        foreach (char c in s)
        {
            float k = c == ':' ? w * ColonWidth : w;
            list.Add(new KeyValuePair<char, RectangleF>(c, new RectangleF(x, y, k, h)));
            x += k + gap * w;
        }
        return list;
    }

    static readonly Dictionary<string, RectangleF> zero = new Dictionary<string, RectangleF>();

    static readonly Dictionary<string, GraphicsPath> glyphs = new Dictionary<string, GraphicsPath>();

    static GraphicsPath Glyph(string s, string[] font, bool bold)
    {
        string key = s + font[0] + bold;
        GraphicsPath made;
        if (glyphs.TryGetValue(key, out made)) return (GraphicsPath)made.Clone();
        Font f = Draw.F(font, 100, bold);
        GraphicsPath p = new GraphicsPath(FillMode.Winding); // 線が重なる字形(4など)に穴をあけない
        p.AddString(s, f.FontFamily, (int)f.Style, 100, new PointF(0, 0), StringFormat.GenericTypographic);
        glyphs[key] = p;
        return (GraphicsPath)p.Clone();
    }

    static RectangleF Zero(string[] font, bool bold)
    {
        string key = font[0] + bold;
        RectangleF z;
        if (zero.TryGetValue(key, out z)) return z;
        using (GraphicsPath p = Glyph("0", font, bold)) z = p.GetBounds();
        return zero[key] = z;
    }

    public static float Aspect(string[] font, bool bold)
    {
        RectangleF z = Zero(font, bold);
        return z.Width * 1.16f / z.Height;
    }

    // 「0」の高さがちょうど枠の高さになるように置く
    public static GraphicsPath Char(char c, RectangleF r, string[] font, bool bold)
    {
        RectangleF z = Zero(font, bold);
        GraphicsPath p = Glyph(c.ToString(), font, bold);
        RectangleF b = p.GetBounds();
        float k = r.Height / z.Height;
        // コロンは数字の高さの中央に合わせる
        float cy = c == ':' ? b.Y + b.Height / 2 : z.Y + z.Height / 2;
        using (Matrix m = new Matrix(k, 0, 0, k, r.X + r.Width / 2 - (b.X + b.Width / 2) * k, r.Y + r.Height / 2 - cy * k)) p.Transform(m);
        return p;
    }

    public static void Text(Graphics g, string s, RectangleF r, string[] font, Color c, int align, bool bold = false, float glow = 0)
    {
        using (Brush b = new SolidBrush(c))
            foreach (KeyValuePair<char, RectangleF> k in Cells(s, r, Aspect(font, bold), align))
                using (GraphicsPath p = Char(k.Key, k.Value, font, bold))
                {
                    if (glow > 0) Draw.Glow(g, p, c, glow);
                    g.FillPath(b, p);
                }
    }

    static readonly int[] seg = { 0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x27, 0x7f, 0x6f };

    // 7セグメント
    public static void Segment(Graphics g, char c, RectangleF r, Color on, Color off, bool glow)
    {
        float h = r.Height, w = Math.Min(r.Width * .8f, h * .52f), t = h * .105f, s = -.09f;
        GraphicsState st = g.Save();
        using (Matrix m = new Matrix(1, 0, s, 1, r.X + (r.Width - w) / 2 - s * h / 2, r.Y)) g.MultiplyTransform(m);
        if (c == ':')
        {
            float d = t * 1.25f;
            foreach (float y in new[] { h * .3f, h * .7f })
                using (GraphicsPath p = new GraphicsPath())
                using (Brush b = new SolidBrush(on))
                {
                    p.AddRectangle(new RectangleF(w / 2 - d / 2, y - d / 2, d, d));
                    if (glow) Draw.Glow(g, p, on, t * .5f);
                    g.FillPath(b, p);
                }
        }
        else if (c >= '0' && c <= '9')
        {
            float e = t * .12f, m2 = h / 2;
            RectangleF[] q =
            {
                new RectangleF(0, 0, w, 0), new RectangleF(w, 0, 0, m2), new RectangleF(w, m2, 0, m2), new RectangleF(0, h, w, 0),
                new RectangleF(0, m2, 0, m2), new RectangleF(0, 0, 0, m2), new RectangleF(0, m2, w, 0)
            };
            for (int i = 0; i < 7; i++)
            {
                bool lit = (seg[c - '0'] >> i & 1) == 1;
                if (!lit && off.A == 0) continue;
                float k = t / 2;
                // 線の中心を枠の内側に寄せる
                float x1 = k + q[i].X / w * (w - t), y1 = k + q[i].Y / h * (h - t), x2 = k + q[i].Right / w * (w - t), y2 = k + q[i].Bottom / h * (h - t);
                PointF[] pts = q[i].Height == 0
                    ? new[] { new PointF(x1 + e, y1), new PointF(x1 + k + e, y1 - k), new PointF(x2 - k - e, y1 - k), new PointF(x2 - e, y1), new PointF(x2 - k - e, y1 + k), new PointF(x1 + k + e, y1 + k) }
                    : new[] { new PointF(x1, y1 + e), new PointF(x1 + k, y1 + k + e), new PointF(x1 + k, y2 - k - e), new PointF(x1, y2 - e), new PointF(x1 - k, y2 - k - e), new PointF(x1 - k, y1 + k + e) };
                using (GraphicsPath p = new GraphicsPath())
                using (Brush b = new SolidBrush(lit ? on : off))
                {
                    p.AddPolygon(pts);
                    if (lit && glow) Draw.Glow(g, p, on, t * .5f);
                    g.FillPath(b, p);
                }
            }
        }
        g.Restore(st);
    }

    static readonly string[] dots =
    {
        "01110100011001110101110011000101110", "00100011000010000100001000010001110", "01110100010000100010001000100011111", "11111000100010000010000011000101110",
        "00010001100101010010111110001000010", "11111100001111000001000011000101110", "00110010001000011110100011000101110", "11111000010001000100010000100001000",
        "01110100011000101110100011000101110", "01110100011000101111000010001001100"
    };

    public static void Matrix57(Graphics g, char c, RectangleF r, Color on, Color off)
    {
        int cols = c == ':' ? 1 : 5;
        float p = r.Height / 7, d = p * .8f, x0 = r.X + (r.Width - cols * p) / 2;
        using (Brush a = new SolidBrush(on))
        using (Brush b = new SolidBrush(off))
            for (int y = 0; y < 7; y++)
                for (int x = 0; x < cols; x++)
                {
                    bool lit = c == ':' ? y == 2 || y == 4 : c >= '0' && c <= '9' && dots[c - '0'][y * 5 + x] == '1';
                    g.FillEllipse(lit ? a : b, x0 + x * p, r.Y + y * p, d, d);
                }
    }
}

// 盤面の座標は左上が原点、320×140
public class DigitalFace : Face
{
    public Action<Graphics, View> Panel;
    public Action<Graphics, char, RectangleF> Glyph;
    public MotionKind Moves;       // 数字が変わるときに動くデザイン
    public Action<Graphics, char, RectangleF, Slot> Moving;
    public float Aspect = .56f, Gap;
    public int Ink = 0xffffff, Accent = 0xffffff;
    public string[] Font = Draw.Jp;
    public RectangleF Area = new RectangleF(20, 46, 280, 72);

    public override SizeF Unit { get { return new SizeF(320, 140); } }

    public override void Back(Graphics g, View v)
    {
        Panel(g, v);
    }

    void One(Graphics g, View v, KeyValuePair<char, RectangleF> c, string slot)
    {
        if (Moving != null && c.Key != ':') Moving(g, c.Key, c.Value, v.Motion == null ? null : v.Motion.Get(slot));
        else Glyph(g, c.Key, c.Value);
    }

    public override void Front(Graphics g, View v)
    {
        // 日付。長いとき(漢数字や「午後」が付くとき)は、幅に収まる大きさにする
        string caption = Kanji ? Draw.KanjiText(v.Caption) : v.Caption;
        float size = 21, wide = g.MeasureString(caption, Draw.F(Font, size), PointF.Empty, Draw.Near).Width;
        if (wide > 274) size = (float)Math.Floor(size * 274 / wide * 2) / 2;
        Draw.Text(g, caption, Draw.F(Font, size), Draw.C(Ink, 235), 20, 25, Draw.Near);
        RectangleF a = Area;
        bool sec = v.Sec.Length > 0;
        float k = .46f, room = sec ? 2 * k * a.Height * Aspect + 8 : 0;
        List<KeyValuePair<char, RectangleF>> main = Digits.Cells(v.Main, new RectangleF(a.X, a.Y, a.Width - room, a.Height), Aspect, 0, Gap);
        if (sec)
        {
            // 時刻と秒をひとまとまりで中央に置く
            float left = main[0].Value.X, right = main[main.Count - 1].Value.Right;
            float shift = a.X + (a.Width - (right - left) - room) / 2 - left;
            main = main.Select(c => new KeyValuePair<char, RectangleF>(c.Key, new RectangleF(c.Value.X + shift, c.Value.Y, c.Value.Width, c.Value.Height))).ToList();
        }
        for (int i = 0; i < main.Count; i++) One(g, v, main[i], "m" + (main.Count - i));
        if (sec)
        {
            RectangleF e = main[main.Count - 1].Value;
            List<KeyValuePair<char, RectangleF>> small = Digits.Cells(v.Sec, new RectangleF(e.Right + 8, e.Bottom - e.Height * k, room, e.Height * k), Aspect, -1, Gap);
            for (int i = 0; i < small.Count; i++) One(g, v, small[i], "s" + (small.Count - i));
        }
        if (v.Progress >= 0 && v.Mode == Mode.Timer)
        {
            Draw.Box(g, Draw.B(Accent, 60), new RectangleF(20, 123, 280, 6), 3);
            float w = (float)(280 * Math.Min(1, v.Progress));
            if (w > 1) Draw.Box(g, Draw.B(Accent), new RectangleF(20, 123, w, 6), 3);
        }
    }
}

public static class Faces
{
    static readonly RectangleF Whole = new RectangleF(3, 3, 314, 134);

    static void Panel(Graphics g, int a, int b, int border, float radius = 16)
    {
        Draw.Box(g, Draw.Slope(Whole, a, b, 90), Whole, radius);
        Draw.Frame(g, Draw.C(border), 2, Whole, radius);
    }
    static Action<Graphics, char, RectangleF> Font(string[] f, int color, bool bold = false, float glow = 0)
    {
        return delegate(Graphics g, char c, RectangleF r)
        {
            using (GraphicsPath p = Digits.Char(c, r, f, bold))
            using (Brush b = Draw.B(color))
            {
                if (glow > 0) Draw.Glow(g, p, Draw.C(color), glow * r.Height / 70);
                g.FillPath(b, p);
            }
        };
    }
    static Action<Graphics, char, RectangleF> Seg(int on, int off, int offAlpha, bool glow)
    {
        return delegate(Graphics g, char c, RectangleF r) { Digits.Segment(g, c, r, Draw.C(on), Draw.C(off, offAlpha), glow); };
    }

    public static readonly AnalogFace[] Analog =
    {
        new AnalogFace { Name = "スタンダード", Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0xf4f6f8, 0x8b9299);
            Draw.Radial(g, 0xffffff, 0xe9ecf0, 91);
            Draw.Ticks(g, Draw.C(0x333333), 87, 80, 2.2f, 84, .8f);
            Draw.Numbers(g, Draw.F(Draw.SansBold, 17), Draw.C(0x2a2a2a), 68, i => i.ToString());
        } },
        new AnalogFace { Name = "ミッドナイト", Hand = 0xe8edf2, Accent = 0x5ec8ff, Ink = 0xc9d3de, Center = 0x111722, Kind = Hands.Bar, Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0x4a5566, 0x11151d);
            Draw.Radial(g, 0x2b374a, 0x0a0e16, 91);
            Draw.Ticks(g, Draw.C(0xdfe6ee), 86, 70, 3.4f, 83, .7f);
            using (Pen p = new Pen(Draw.C(0xdfe6ee), 3.4f)) { g.DrawLine(p, -4, -86, -4, -70); g.DrawLine(p, 4, -86, 4, -70); }
        } },
        new AnalogFace { Name = "ローマン", RingR = 52, Hand = 0x1c2c5b, Accent = 0x9c2b22, Ink = 0x3a2d1a, Center = 0xfbf5e4, Kind = Hands.Breguet, Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0xf7e3a1, 0x94691f, 97, 8);
            Draw.Radial(g, 0xfffdf4, 0xf1e6c8, 89);
            Draw.Ring(g, Draw.C(0x3a2d1a), .7f, 86);
            Draw.Ring(g, Draw.C(0x3a2d1a), .7f, 81);
            Draw.Ticks(g, Draw.C(0x3a2d1a), 86, 81, 2.4f, 81, .6f);
            Draw.Numbers(g, Draw.F(Draw.Serif, 17), Draw.C(0x2a2014), 69, Draw.Roman, true);
            Draw.Ring(g, Draw.C(0xb58a3c, 150), .8f, 55);
        } },
        new AnalogFace { Name = "ミニマル", Hand = 0xffffff, Accent = 0xff7a59, Ink = 0xffffff, Center = 0x20252c, Kind = Hands.Thin, Dial = delegate(Graphics g)
        {
            Draw.Disc(g, Draw.B(0x20252c, 165), 95);
            Draw.Ring(g, Draw.C(0xffffff, 235), 2.4f, 94);
            for (int i = 0; i < 4; i++) using (Pen p = new Pen(Color.White, 2.6f)) g.DrawLine(p, Draw.P(i * 90, 86), Draw.P(i * 90, 76));
        } },
        new AnalogFace { Name = "ステーション", RingR = 45, Hand = 0x111111, Accent = 0xf07818, Ink = 0x222222, Kind = Hands.Bar, Dial = delegate(Graphics g)
        {
            Draw.Disc(g, Draw.B(0x23272b), 97);
            Draw.Disc(g, Draw.B(0xffffff), 90);
            Draw.Ticks(g, Draw.C(0x111111), 87, 78, 4.6f, 83, 1.5f);
            Draw.Numbers(g, Draw.F(Draw.Sans, 21, true), Draw.C(0x111111), 65, i => i.ToString());
        } },
        new AnalogFace { Name = "パイロット", Hand = 0xf5f5ee, Accent = 0xffb000, Ink = 0xe9ecdf, Center = 0x15171a, Kind = Hands.Lume, DateY = 30, Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0x8a8f94, 0x2c3035);
            Draw.Disc(g, Draw.B(0x15171a), 91);
            Draw.Ticks(g, Draw.C(0xe9f2dc), 89, 81, 2.6f, 85, 1);
            Draw.Numbers(g, Draw.F(Draw.Condensed, 15, true), Draw.C(0xe9f2dc), 71, i => i == 12 ? null : (i * 5).ToString("00"));
            using (Brush b = Draw.B(0xe9f2dc)) g.FillPolygon(b, new[] { new PointF(-8, -78), new PointF(8, -78), new PointF(0, -63) });
            Draw.Numbers(g, Draw.F(Draw.Condensed, 8.5f), Draw.C(0xa9b09d), 50, i => i.ToString());
        } },
        new AnalogFace { Name = "ダイバー", RingR = 50, Hand = 0xf2f6fa, Accent = 0xff8a2a, Ink = 0xe6f0fa, Center = 0x0d2f57, Kind = Hands.Lume, DateY = 32, Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0xe2e7ec, 0x6d757e, 98, 4);
            Draw.Disc(g, Draw.B(0x0a1a33), 94);
            for (int i = 0; i < 12; i++)
            {
                if (i % 2 == 0 && i > 0) { GraphicsState st = g.Save(); g.RotateTransform(i * 30); Draw.Text(g, (i * 5).ToString(), Draw.F(Draw.Condensed, 12, true), Draw.C(0xf2f6fa), 0, -86); g.Restore(st); }
                else if (i > 0) using (Pen p = new Pen(Draw.C(0xf2f6fa), 2.5f)) g.DrawLine(p, Draw.P(i * 30, 91), Draw.P(i * 30, 82));
            }
            using (Brush b = Draw.B(0xdff5d0)) g.FillPolygon(b, new[] { new PointF(-7, -92), new PointF(7, -92), new PointF(0, -81) });
            Draw.Ring(g, Draw.C(0xaeb9c4), 1.4f, 78.5);
            Draw.Radial(g, 0x1f6fb8, 0x07203f, 78);
            Draw.Ticks(g, Draw.C(0xf2f6fa), 76, 72, 0, 73, .8f);
            for (int i = 1; i < 12; i++)
            {
                PointF q = Draw.P(i * 30, 63);
                if (i % 3 == 0) { GraphicsState st = g.Save(); g.RotateTransform(i * 30); Draw.Box(g, Draw.B(0xdff5d0), new RectangleF(-3.4f, -71, 6.8f, 17), 2); g.Restore(st); }
                else Draw.Disc(g, Draw.B(0xdff5d0), 5.2, q.X, q.Y);
            }
            using (Brush b = Draw.B(0xdff5d0)) g.FillPolygon(b, new[] { new PointF(-9, -71), new PointF(9, -71), new PointF(0, -54) });
        } },
        new AnalogFace { Name = "クロノグラフ", Hand = 0x23282e, Accent = 0xc8102e, Ink = 0x2a2f35, Center = 0xf1f3f5, Kind = Hands.Outline, OwnDate = true, Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0xf2f4f6, 0x707880);
            Draw.Radial(g, 0xf6f7f9, 0xc3c9d0, 91);
            Draw.Ticks(g, Draw.C(0x23282e), 88, 82, 1.6f, 85, .6f);
            for (int i = 0; i < 12; i++) if (i % 3 != 0 || i == 0) using (Pen p = new Pen(Draw.C(0x23282e), 3.6f)) g.DrawLine(p, Draw.P(i * 30, 79), Draw.P(i * 30, 66));
        }, Extra = delegate(Graphics g, View v)
        {
            foreach (PointF c in new[] { new PointF(-42, 0), new PointF(42, 0), new PointF(0, 42) })
            {
                Draw.Disc(g, Draw.B(0x2b3138), 23, c.X, c.Y);
                Draw.Ring(g, Draw.C(0xffffff, 120), .8f, 21.5, c.X, c.Y);
            }
            string[] week = { "日", "月", "火", "水", "木", "金", "土" };
            for (int i = 0; i < 7; i++) { PointF p = Draw.P(i * 360 / 7.0, 16); Draw.Text(g, week[i], Draw.F(Draw.Jp, 6.5f), Draw.C(i == 0 ? 0xff9a9a : i == 6 ? 0x9ccbff : 0xffffff), 42 + p.X, p.Y); }
            for (int i = 0; i < 4; i++) { PointF p = Draw.P(i * 90, 15.5); Draw.Text(g, (i == 0 ? 24 : i * 6).ToString(), Draw.F(Draw.Sans, 7), Color.White, p.X, 42 + p.Y); }
            Draw.Text(g, "日付", Draw.F(Draw.Jp, 5.5f), Draw.C(0xffffff, 170), -42, -11);
            Draw.Text(g, v.Now.Day.ToString(), Draw.F(Draw.SansBold, 17), Color.White, -42, 2);
            using (Pen p = new Pen(Draw.C(0xff5a4f), 1.6f))
            {
                PointF a = Draw.P((int)v.Now.DayOfWeek * 360 / 7.0, 10), b = Draw.P((v.Now.Hour + v.Now.Minute / 60.0) * 15, 11);
                g.DrawLine(p, 42, 0, 42 + a.X, a.Y);
                g.DrawLine(p, 0, 42, b.X, 42 + b.Y);
            }
            Draw.Disc(g, Draw.B(0xff5a4f), 2, 42, 0);
            Draw.Disc(g, Draw.B(0xff5a4f), 2, 0, 42);
        } },
        new AnalogFace { Name = "和時計", Kanji = true, Font = Draw.Mincho, RingR = 52, Hand = 0x2b2320, Accent = 0xc0392b, Ink = 0x4a3a2c, Center = 0xf6eedb, Dial = delegate(Graphics g)
        {
            Draw.Disc(g, Draw.B(0x3b2a20), 97);
            Draw.Disc(g, Draw.B(0xb03a2e), 92.5);
            Draw.Radial(g, 0xfbf6e9, 0xe9dcbc, 90.5);
            Random r = new Random(7);
            for (int i = 0; i < 70; i++)
            {
                PointF a = Draw.P(r.Next(360), r.Next(80));
                using (Pen p = new Pen(Draw.C(0x9c8458, 45), .6f)) g.DrawBezier(p, a.X, a.Y, a.X + r.Next(-6, 7), a.Y + r.Next(-6, 7), a.X + r.Next(-9, 10), a.Y + r.Next(-9, 10), a.X + r.Next(-10, 11), a.Y + r.Next(-10, 11));
            }
            Draw.Numbers(g, Draw.F(Draw.Mincho, 17, true), Draw.C(0x2b2320), 71, i => i > 10 ? null : Draw.Kanji(i));
            foreach (int i in new[] { 11, 12 })
            {
                PointF p = Draw.P(i * 30, 71);
                Draw.Text(g, "十", Draw.F(Draw.Mincho, 13, true), Draw.C(0x2b2320), p.X, p.Y - 6);
                Draw.Text(g, i == 11 ? "一" : "二", Draw.F(Draw.Mincho, 13, true), Draw.C(0x2b2320), p.X, p.Y + 6);
            }
        } },
        new AnalogFace { Name = "駅ホーム", Hand = 0xc6f135, Accent = 0xf4ffc2, Ink = 0xc6f135, Center = 0x15603c, Kind = Hands.Bar, RingR = 46, DateY = 29, Dial = delegate(Graphics g)
        {
            // ホームの天井から下がる、金属の箱に入った緑の時計。文字と針は蛍光の黄緑
            foreach (int x in new[] { -40, 40 }) { RectangleF p = new RectangleF(x - 4, -100, 8, 14); Draw.Box(g, Draw.Slope(p, 0xb9bfc4, 0x5f666c, 0), p, 1); }
            RectangleF r = new RectangleF(-97, -91, 194, 190), w = new RectangleF(-84, -79, 168, 166);
            Draw.Box(g, Draw.Slope(r, 0xd3d8dc, 0x868d94, 75), r, 9);
            using (Pen p = new Pen(Draw.C(0xffffff, 34), .5f)) for (float y = r.Y + 3; y < r.Bottom - 2; y += 2.6f) g.DrawLine(p, r.X + 3, y, r.Right - 3, y);
            Draw.Frame(g, Draw.C(0xeef1f3, 170), 1.2f, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 8);
            using (Pen p = new Pen(Draw.C(0x5f666c, 150), .8f)) g.DrawLine(p, r.X + 2, 92.5f, r.Right - 2, 92.5f);
            Draw.Box(g, Draw.B(0x4d5358), new RectangleF(w.X - 1.8f, w.Y - 1.8f, w.Width + 3.6f, w.Height + 3.6f), 4);
            Draw.Box(g, Draw.Slope(w, 0x1c7a4a, 0x0e4a2d, 65), w, 3);
            GraphicsState st = g.Save();
            using (GraphicsPath glass = Draw.Round(w, 3)) g.SetClip(glass, CombineMode.Intersect);
            // ガラスへの映り込み
            foreach (int x in new[] { -58, 34 }) using (Brush b = Draw.B(0xffffff, x < 0 ? 15 : 10)) g.FillPolygon(b, new[] { new PointF(x, w.Y), new PointF(x + 44, w.Y), new PointF(x - 26, w.Bottom), new PointF(x - 70, w.Bottom) });
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(w.X, w.Y - 1, w.Width, 14), Draw.C(0x000000, 90), Draw.C(0x000000, 0), 90f)) g.FillRectangle(b, w.X, w.Y, w.Width, 12);
            g.Restore(st);
            g.TranslateTransform(0, 4);
            for (int i = 0; i < 60; i++)
            {
                GraphicsState t = g.Save();
                g.RotateTransform(i * 6);
                if (i % 5 == 0) Draw.Box(g, Draw.B(0xc6f135), new RectangleF(-2.4f, -80, 4.8f, 6.5f), 1.2f);
                else Draw.Disc(g, Draw.B(0xc6f135), .95, 0, -76.8);
                g.Restore(t);
            }
            Draw.Numbers(g, Draw.F(Draw.Condensed, 19), Draw.C(0xc6f135), 62, i => i.ToString());
        }, OffsetY = 4 },
        new AnalogFace { Name = "ウッド", Hand = 0xfff3dc, Accent = 0xffc65c, Ink = 0xffeccb, Center = 0x5b3517, Kind = Hands.Bar, Dial = delegate(Graphics g)
        {
            Draw.Disc(g, Draw.B(0x3f230e), 97);
            Draw.Disc(g, Draw.B(0x8a5528), 93);
            using (GraphicsPath c = new GraphicsPath())
            {
                c.AddEllipse(-93, -93, 186, 186);
                GraphicsState st = g.Save();
                g.SetClip(c);
                Random r = new Random(3);
                for (int i = 0; i < 34; i++)
                {
                    float d = 8 + i * 6.4f + r.Next(3);
                    using (Pen p = new Pen(Draw.C(i % 3 == 0 ? 0x5b3214 : 0x6f411c, 130), 1 + r.Next(3) * .8f)) g.DrawEllipse(p, -38 - d, 26 - d * .82f, d * 2, d * 1.64f);
                }
                g.Restore(st);
            }
            Draw.Ring(g, Draw.C(0x3f230e), 1.5f, 93);
            for (int i = 1; i <= 12; i++) { PointF p = Draw.P(i * 30, 79); Draw.Disc(g, Draw.B(0xfff3dc), i % 3 == 0 ? 4.6 : 2.6, p.X, p.Y); }
        } },
        new AnalogFace { Name = "スケルトン", ExtraAlways = true, OwnDate = true, Hand = 0xe9c46a, Accent = 0xe76f51, Ink = 0xf3dfae, Center = 0x1d1b1a, Kind = Hands.Outline, Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0xf3d78d, 0x7a5a1e);
            Draw.Radial(g, 0x3a3531, 0x161413, 90);
        }, Extra = delegate(Graphics g, View v)
        {
            double t = v.Seconds ? v.Now.Second * 6 : v.Now.Minute * 6;
            Draw.Gear(g, -22, 20, 35, 28, t, Draw.C(0xa67c33), Draw.C(0x7a1f3d));
            Draw.Gear(g, 30, 5, 23.5, 18, -t * 28 / 18 + 8, Draw.C(0x9aa0a6), Draw.C(0x7a1f3d));
            Draw.Gear(g, 6, -34, 21, 16, t * 28 / 16 + 5, Draw.C(0xb98b3e), Draw.C(0x7a1f3d));
            Draw.Ring(g, Draw.C(0x211e1c, 235), 26, 76);
            Draw.Ring(g, Draw.C(0xe9c46a), .8f, 63);
            Draw.Ticks(g, Draw.C(0xe9c46a), 88, 84, 1.8f, 86, .6f);
            Draw.Numbers(g, Draw.F(Draw.Serif, 14), Draw.C(0xf3dfae), 73.5, Draw.Roman, true);
            if (v.Mode != Mode.Clock || v.ShortDate.Length == 0) return;
            Draw.Box(g, Draw.B(0x161413, 215), new RectangleF(-23, 29, 46, 14), 4);
            Draw.Text(g, v.ShortDate, Draw.F(Draw.Jp, 9), Draw.C(0xfff2cf), 0, 36);
        } },
        new AnalogFace { Name = "学校", Hand = 0x1a1a1a, Accent = 0x2b2f33, Ink = 0x3a3a3a, Center = 0xffffff, Kind = Hands.Taper, RingR = 43, DateY = 29, Dial = delegate(Graphics g)
        {
            // 教室の壁にかかっているような、細い銀の枠に大きな数字の掛け時計
            Draw.Rim(g, 0xe4e7e9, 0x7c8286, 97, 9);
            Draw.Ring(g, Draw.C(0xffffff, 150), .9f, 96);
            Draw.Disc(g, Draw.B(0x8d9397), 88.5);
            Draw.Radial(g, 0xffffff, 0xf4f5f5, 87.5);
            for (int i = 0; i < 60; i++) { PointF p = Draw.P(i * 6, 82); Draw.Disc(g, Draw.B(0x1a1a1a), i % 5 == 0 ? 1.9 : .85, p.X, p.Y); }
            Draw.Numbers(g, Draw.F(Draw.Sans, 25, true), Draw.C(0x1a1a1a), 63, i => i.ToString());
        } },
        new AnalogFace { Name = "スクエア", Hand = 0x2d3436, Accent = 0x00a88f, Ink = 0x4b5457, Center = 0xf4f5f4, Kind = Hands.Bar, Dial = delegate(Graphics g)
        {
            RectangleF r = new RectangleF(-94, -94, 188, 188);
            Draw.Box(g, Draw.Slope(r, 0xfbfbfa, 0xd9dcda, 60), r, 34);
            Draw.Frame(g, Draw.C(0xaeb4b1), 1.6f, r, 34);
            for (int i = 0; i < 60; i++)
            {
                PointF a = Draw.P(i * 6, 1);
                float k = 84 / Math.Max(Math.Abs(a.X), Math.Abs(a.Y)), e = Math.Min(k, 98);
                float d = i % 15 == 0 ? 0 : i % 5 == 0 ? 11 : 4;
                if (d > 0) using (Pen p = new Pen(Draw.C(0x4b5457), i % 5 == 0 ? 2.6f : .8f)) g.DrawLine(p, a.X * e, a.Y * e, a.X * (e - d), a.Y * (e - d));
            }
            Draw.Numbers(g, Draw.F(Draw.Light, 26), Draw.C(0x2d3436), 72, i => i % 3 == 0 ? i.ToString() : null);
        } },
        new AnalogFace { Name = "レトロ計器", RingR = 44, Hand = 0x1c120a, Accent = 0xb3170d, Ink = 0x3a2208, Center = 0xffe9b0, Kind = Hands.Thin, Dial = delegate(Graphics g)
        {
            RectangleF r = new RectangleF(-96, -96, 192, 192);
            Draw.Box(g, Draw.Slope(r, 0x3b3f44, 0x17191c, 70), r, 12);
            Draw.Frame(g, Draw.C(0x5e646b), 1.2f, r, 12);
            foreach (int a in new[] { 45, 135, 225, 315 })
            {
                PointF p = Draw.P(a, 120);
                Draw.Radial(g, 0xe3e6ea, 0x6b7178, 6, p.X, p.Y);
                using (Pen n = new Pen(Draw.C(0x33373c), 1.4f)) g.DrawLine(n, p.X - 3.6f, p.Y - 2, p.X + 3.6f, p.Y + 2);
            }
            Draw.Disc(g, Draw.B(0x0c0d0e), 90);
            Draw.Radial(g, 0xfff3cf, 0xe49a35, 85);
            Draw.Ring(g, Draw.C(0x1c120a), 1.2f, 78);
            Draw.Ticks(g, Draw.C(0x1c120a), 78, 68, 2, 73, .8f);
            using (Pen p = new Pen(Draw.C(0xb3170d), 4)) g.DrawArc(p, -80.5f, -80.5f, 161, 161, -120, 30);
            Draw.Numbers(g, Draw.F(Draw.Condensed, 13), Draw.C(0x1c120a), 58, i => i.ToString());
        }, DateY = 28 },
        new AnalogFace { Name = "写真", IsPhoto = true, Hand = 0xffffff, Accent = 0xffb347, Ink = 0xffffff, Center = 0x20252c, Kind = Hands.Bar, DateY = 36, Dial = delegate(Graphics g)
        {
            Draw.Rim(g, 0xf4f6f8, 0x8b9299, 97, 5);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(-92, -92, 184, 184);
                Photo.Fill(g, new RectangleF(-92, -92, 184, 184), p, Photo.Cfg.PhotoAnalog);
            }
            // どんな写真でも読めるように、目盛りと数字に影を付ける
            foreach (bool shade in new[] { true, false })
            {
                GraphicsState st = g.Save();
                if (shade) g.TranslateTransform(.8f, 1);
                Color c = shade ? Draw.C(0x000000, 120) : Color.White;
                Draw.Ticks(g, c, 87, 79, 2.6f, 84, .9f);
                Draw.Numbers(g, Draw.F(Draw.SansBold, 17), c, 67, i => i.ToString());
                g.Restore(st);
            }
        } }
    };

    public static readonly DigitalFace[] Digital =
    {
        new DigitalFace { Name = "液晶", Ink = 0x27301f, Accent = 0x27301f, Glyph = Seg(0x1f2819, 0x1f2819, 16, false), Panel = delegate(Graphics g, View v)
        {
            Panel(g, 0x55595c, 0x2f3235, 0x1d1f21);
            RectangleF r = new RectangleF(11, 10, 298, 120);
            Draw.Box(g, Draw.Slope(r, 0xb9c7a4, 0xa3b38c, 90), r, 8);
            Draw.Frame(g, Draw.C(0x6f7c5c), 1.4f, r, 8);
        } },
        new DigitalFace { Name = "赤色LED", Ink = 0xff8a80, Accent = 0xff2a1a, Glyph = Seg(0xff2a1a, 0xff2a1a, 22, true), Panel = (g, v) => Panel(g, 0x1d0a0a, 0x0b0303, 0x3a1616) },
        new DigitalFace { Name = "青色LED", Ink = 0x9fd0ff, Accent = 0x2f9bff, Glyph = Seg(0x4fb0ff, 0x2f7bff, 22, true), Panel = (g, v) => Panel(g, 0x0a1426, 0x03070f, 0x1c3357) },
        new DigitalFace { Name = "ニキシー管", Ink = 0xe8b98a, Accent = 0xff8a30, Moves = MotionKind.Nixie, Moving = Motion.NixieTube, Aspect = .62f, Gap = .05f, Glyph = delegate(Graphics g, char c, RectangleF r)
        {
            foreach (float y in new[] { .32f, .68f }) { Draw.Disc(g, Draw.B(0xff7a20, 60), r.Height * .09, r.X + r.Width / 2, r.Y + r.Height * y); Draw.Disc(g, Draw.B(0xffb066), r.Height * .045, r.X + r.Width / 2, r.Y + r.Height * y); }
        }, Panel = delegate(Graphics g, View v)
        {
            Panel(g, 0x5a3820, 0x2a180c, 0x7d5230, 10);
            using (Pen p = new Pen(Draw.C(0x1f1108, 70), 1)) for (int i = 0; i < 9; i++) g.DrawBezier(p, 6, 14 + i * 14, 110, 6 + i * 15, 210, 24 + i * 13, 314, 12 + i * 14);
        } },
        new DigitalFace { Name = "パタパタ", Ink = 0xe8e8e8, Accent = 0xf2c14e, Moves = MotionKind.Flip, Moving = Motion.FlipCard, Aspect = .66f, Gap = .06f, Glyph = delegate(Graphics g, char c, RectangleF r)
        {
            foreach (float y in new[] { .33f, .67f }) Draw.Disc(g, Draw.B(0xd0d0d0), r.Height * .05, r.X + r.Width / 2, r.Y + r.Height * y);
        }, Panel = (g, v) => Panel(g, 0x1c1d20, 0x101113, 0x34363b) },
        new DigitalFace { Name = "ドットマトリクス", Ink = 0xffc46b, Accent = 0xffa21f, Aspect = .82f, Glyph = (g, c, r) => Digits.Matrix57(g, c, r, Draw.C(0xffa21f), Draw.C(0xffa21f, 24)), Panel = (g, v) => Panel(g, 0x15120d, 0x0b0906, 0x3b3222, 6) },
        new DigitalFace { Name = "ターミナル", Ink = 0x7dff9a, Accent = 0x39ff6a, Font = Draw.Jp, Aspect = Digits.Aspect(Draw.Mono, false), Glyph = Font(Draw.Mono, 0x39ff6a, false, 1.6f), Panel = delegate(Graphics g, View v)
        {
            Panel(g, 0x04140a, 0x020a05, 0x1c5a30, 6);
            using (Pen p = new Pen(Draw.C(0x39ff6a, 14), 1)) for (int y = 8; y < 134; y += 4) g.DrawLine(p, 6, y, 314, y);
        } },
        new DigitalFace { Name = "ライト", Ink = 0x5a6470, Accent = 0x2f7de1, Aspect = Digits.Aspect(Draw.Light, false), Glyph = Font(Draw.Light, 0x20262d), Panel = (g, v) => Panel(g, 0xffffff, 0xf3f5f8, 0xd5dae0, 22) },
        new DigitalFace { Name = "ダーク", Ink = 0xa6afba, Accent = 0x7aa2ff, Aspect = Digits.Aspect(Draw.Light, false), Glyph = Font(Draw.Light, 0xf4f6f8), Panel = (g, v) => Panel(g, 0x24272d, 0x17191d, 0x3a3f47, 22) },
        new DigitalFace { Name = "ネオンサイン", Ink = 0xffc4ee, Accent = 0x3df5ff, Aspect = Digits.Aspect(Draw.Sans, false), Glyph = delegate(Graphics g, char c, RectangleF r)
        {
            using (GraphicsPath p = Digits.Char(c, r, Draw.Sans, false))
            {
                Draw.Glow(g, p, Draw.C(0xff2fa8), r.Height * .1f);
                using (Pen n = new Pen(Draw.C(0xffd0ec), Math.Max(.8f, r.Height * .03f))) g.DrawPath(n, p);
            }
        }, Panel = delegate(Graphics g, View v)
        {
            Panel(g, 0x181030, 0x0a0618, 0x181030);
            using (GraphicsPath p = Draw.Round(new RectangleF(9, 9, 302, 122), 13))
            {
                Draw.Glow(g, p, Draw.C(0x3df5ff), 2.6f);
                using (Pen n = new Pen(Draw.C(0xc9fdff), 1.5f)) g.DrawPath(n, p);
            }
        } },
        new DigitalFace { Name = "和紙", Ink = 0x5a4632, Accent = 0xb03a2e, Font = Draw.Mincho, Aspect = 1.02f, Kanji = true, Glyph = Draw.KanjiGlyph, Panel = delegate(Graphics g, View v)
        {
            Panel(g, 0xfaf4e4, 0xeee2c6, 0xb79c6c, 6);
            Random r = new Random(5);
            using (Pen p = new Pen(Draw.C(0x9c8458, 50), .7f))
                for (int i = 0; i < 90; i++)
                {
                    float x = r.Next(14, 300), y = r.Next(12, 126);
                    g.DrawBezier(p, x, y, x + r.Next(-7, 8), y + r.Next(-5, 6), x + r.Next(-9, 10), y + r.Next(-6, 7), x + r.Next(-10, 11), y + r.Next(-7, 8));
                }
        } },
        new DigitalFace { Name = "ガラス", Ink = 0xffffff, Accent = 0xffffff, Aspect = Digits.Aspect(Draw.Sans, false), Glyph = Font(Draw.Sans, 0xffffff), Panel = delegate(Graphics g, View v)
        {
            Draw.Box(g, Draw.B(0x2a3f5f, 120), Whole, 22);
            using (GraphicsPath p = Draw.Round(new RectangleF(3, 3, 314, 60), 22))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, 2, 320, 62), Draw.C(0xffffff, 85), Draw.C(0xffffff, 0), 90f)) g.FillPath(b, p);
            Draw.Frame(g, Draw.C(0xffffff, 150), 1.5f, Whole, 22);
        } },
        new DigitalFace { Name = "黒板", Ink = 0xf3f1e4, Accent = 0xffe08a, Font = Draw.Kyokasho, Aspect = Digits.Aspect(Draw.Kyokasho, false), Glyph = delegate(Graphics g, char c, RectangleF r)
        {
            using (GraphicsPath p = Digits.Char(c, r, Draw.Kyokasho, false))
            using (Brush b = Draw.B(0xf8f6ea, 225))
            using (Pen n = new Pen(Draw.C(0xf8f6ea, 70), r.Height * .035f) { DashStyle = DashStyle.Dot }) { g.DrawPath(n, p); g.FillPath(b, p); }
        }, Panel = delegate(Graphics g, View v)
        {
            Draw.Box(g, Draw.Slope(Whole, 0xb98347, 0x8a5a2b, 90), Whole, 5);
            RectangleF r = new RectangleF(10, 10, 300, 120);
            Draw.Box(g, Draw.Slope(r, 0x2f5d49, 0x24493a, 40), r, 2);
            Random k = new Random(2);
            for (int i = 0; i < 9; i++) using (Pen p = new Pen(Draw.C(0xffffff, 9), 9)) { float y = k.Next(20, 120); g.DrawLine(p, k.Next(16, 120), y, k.Next(170, 300), y + k.Next(-9, 10)); }
        } },
        new DigitalFace { Name = "蛍光表示管", Ink = 0x9ff5e6, Accent = 0x4ff0d8, Glyph = Seg(0x5ff5de, 0x5ff5de, 12, true), Panel = delegate(Graphics g, View v)
        {
            Panel(g, 0x20262a, 0x0d1113, 0x495157, 8);
            RectangleF r = new RectangleF(11, 10, 298, 120);
            Draw.Box(g, Draw.B(0x06100f), r, 4);
            using (Pen p = new Pen(Draw.C(0x7fb0a8, 22), .6f)) for (int x = 16; x < 306; x += 5) g.DrawLine(p, x, 12, x, 128);
        } },
        new DigitalFace { Name = "空の色", Ink = 0xffffff, Accent = 0xffffff, Aspect = Digits.Aspect(Draw.SansBold, false), Glyph = Font(Draw.SansBold, 0xffffff), Panel = delegate(Graphics g, View v)
        {
            // 実際の時刻に合わせて空の色が変わる
            int[] hour = { 0, 5, 7, 10, 15, 17, 19, 24 };
            int[] top = { 0x0b1437, 0x2a2f6b, 0x4f8fd0, 0x2f86d6, 0x2f7fd0, 0x4a4b93, 0x141b47, 0x0b1437 };
            int[] low = { 0x24305f, 0xd98a7a, 0xe3b98a, 0x6fb6e6, 0x6db0dd, 0xe07a4b, 0x3b3a75, 0x24305f };
            int i = 0;
            while (v.Now.Hour >= hour[i + 1]) i++;
            double t = (v.Now.Hour - hour[i]) / (double)(hour[i + 1] - hour[i]);
            Color a = Draw.Mix(Draw.C(top[i]), Draw.C(top[i + 1]), t), b = Draw.Mix(Draw.C(low[i]), Draw.C(low[i + 1]), t);
            Panel(g, a.ToArgb() & 0xffffff, b.ToArgb() & 0xffffff, a.ToArgb() & 0xffffff, 22);
            if (v.Now.Hour < 5 || v.Now.Hour >= 19)
            {
                Random r = new Random(9);
                for (int k = 0; k < 34; k++) Draw.Disc(g, Draw.B(0xffffff, 60 + r.Next(130)), .5 + r.NextDouble() * .7, r.Next(12, 308), r.Next(10, 100));
            }
        } },
        new DigitalFace { Name = "写真パネル", IsPhoto = true, Ink = 0xffffff, Accent = 0xffb347, Aspect = Digits.Aspect(Draw.Sans, false), Panel = delegate(Graphics g, View v)
        {
            using (GraphicsPath p = Draw.Round(Whole, 18)) Photo.Fill(g, Whole, p, Photo.Cfg.PhotoDigital);
            Draw.Frame(g, Draw.C(0xffffff, 150), 1.6f, Whole, 18);
        }, Glyph = delegate(Graphics g, char c, RectangleF r)
        {
            using (GraphicsPath p = Digits.Char(c, r, Draw.Sans, false))
            using (GraphicsPath q = (GraphicsPath)p.Clone())
            using (Matrix m = new Matrix(1, 0, 0, 1, 1.2f, 1.6f))
            using (Brush shade = Draw.B(0, 120))
            using (Brush b = Draw.B(0xffffff))
            {
                q.Transform(m);
                g.FillPath(shade, q);
                g.FillPath(b, p);
            }
        } }
    };

    public static Face Get(bool analog, int index)
    {
        Face[] a = analog ? (Face[])Analog : Digital;
        return a[Math.Max(0, Math.Min(a.Length - 1, index))];
    }
}
