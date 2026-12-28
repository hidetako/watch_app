// ニキシー管とパタパタの、数字が変わるときの動き
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

public enum MotionKind { None, Flip, Nixie }

// 数字1桁分の状態
public class Slot
{
    public char Target, Shown, Next;    // パタパタ: 見えている札と、次に落ちてくる札
    public bool Falling;
    public double Start, Duration, Changed = -10, Interval = 10;
    public bool Cascade;                // 途中の札を1枚ずつめくる
    public double Fall;                 // 落ちる札の進み具合(0～1)
    public readonly double[] Glow = new double[10];     // ニキシー管: 電極ごとの明るさ
    public double Dip = 1;              // 放電の一瞬のゆらぎ
}

public class Motion
{
    public const double FlipTime = .62;
    readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>();
    readonly Random random = new Random();
    MotionKind kind;
    Mode mode;
    double last, nextFlicker = 5, flickerEnd;
    string flickerSlot = "";
    public bool Active { get; private set; }
    public static bool Force;       // 自動テスト用。Windowsの設定に関係なく動かす

    static char Digit(int n) { return (char)('0' + (n % 10 + 10) % 10); }

    public Slot Get(string key) { Slot s; return slots.TryGetValue(key, out s) ? s : null; }

    // main は右端から数えて桁を決める(9:59 が 10:00 になっても、同じ桁は同じ札のまま)
    public void Update(MotionKind k, View v, double t)
    {
        if (k != kind) { slots.Clear(); kind = k; }
        Active = false;
        if (k == MotionKind.None) return;
        bool jump = v.Mode != mode;
        mode = v.Mode;
        double dt = Math.Max(0, Math.Min(.2, t - last));
        last = t;
        // 毎正時の2秒間、すべての数字を順に光らせる。本物では、使わない数字の電極が汚れて光らなくなるのを防ぐ動作
        bool clean = k == MotionKind.Nixie && v.Mode == Mode.Clock && v.Now.Minute == 0 && v.Now.Second < 2;
        HashSet<string> used = new HashSet<string>();
        Action<string, string> each = delegate(string text, string prefix)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9') continue;
                string key = prefix + (text.Length - i);
                used.Add(key);
                Slot s;
                char c = text[i];
                if (!slots.TryGetValue(key, out s))
                {
                    slots[key] = s = new Slot { Target = c, Shown = c };
                    s.Glow[c - '0'] = 1;
                }
                if (clean) c = Digit((int)(t * 11) + i * 3);
                if (c != s.Target)
                {
                    s.Interval = t - s.Changed;
                    s.Changed = t;
                    s.Target = c;
                    s.Cascade = jump;
                }
                if (k == MotionKind.Flip) Flip(s, t); else Nixie(s, t, dt, key);
            }
        };
        if (k == MotionKind.Nixie && t > nextFlicker)
        {
            // ときどき、どれか1本だけ放電が揺らぐ
            string[] all = slots.Keys.ToArray();
            flickerSlot = all.Length > 0 ? all[random.Next(all.Length)] : "";
            flickerEnd = t + .18 + random.NextDouble() * .25;
            nextFlicker = t + 7 + random.NextDouble() * 14;
        }
        each(v.Main, "m");
        each(v.Sec, "s");
        foreach (string x in slots.Keys.Where(x => !used.Contains(x)).ToList()) slots.Remove(x);
        if (clean) Active = true;
    }

    void Flip(Slot s, double t)
    {
        if (s.Falling)
        {
            if (t >= s.Start + s.Duration) { s.Falling = false; s.Shown = s.Next; Active = true; }
        }
        if (!s.Falling && s.Shown != s.Target)
        {
            s.Falling = true;
            s.Start = t;
            s.Next = s.Cascade ? Digit(s.Shown - '0' + 1) : s.Target;
            // 札が落ちる速さは重力で決まる。それより速く変わる桁は、機械が無理に送るので速く落ちる
            s.Duration = s.Cascade ? .085 : Math.Max(.06, Math.Min(FlipTime, s.Interval * .7));
        }
        s.Fall = s.Falling ? Math.Max(0, Math.Min(1, (t - s.Start) / s.Duration)) : 0;
        if (s.Falling) Active = true;
    }

    void Nixie(Slot s, double t, double dt, string key)
    {
        for (int d = 0; d < 10; d++)
        {
            bool on = Digit(d) == s.Target;
            // 放電は切り替えの少しあとに始まり、消えるほうは尾を引く。同時に2つの数字が見える瞬間がある
            double want = on && t - s.Changed > .025 ? 1 + .35 * Math.Exp(-(t - s.Changed - .025) / .09) : on ? s.Glow[d] : 0;
            s.Glow[d] += (want - s.Glow[d]) * (1 - Math.Exp(-dt / (on ? .03 : .075)));
            if (!on && s.Glow[d] < .012) s.Glow[d] = 0;
            if (on && t - s.Changed > .6) s.Glow[d] = 1;
            else if (on || s.Glow[d] > 0) Active = true;
        }
        if (key == flickerSlot && t < flickerEnd) { s.Dip = .55 + random.NextDouble() * .45; Active = true; }
        else if (s.Dip < 1) { s.Dip = 1; Active = true; }
    }

    // ---- パタパタ ----

    // 落ちる角度。0 は上に立った状態、180 は下まで落ちた状態。
    // 留め具がはじくので最初から動きが見え、重力で加速し、下で当たって2回小さく跳ねる
    public static double Angle(double p)
    {
        const double hit = .66, second = .88;
        if (p < hit) { double u = p / hit; return 180 * (.5 * u + .5 * u * u * u); }
        if (p < second) { double q = (p - hit) / (second - hit); return 180 - 17 * 4 * q * (1 - q); }
        double w = (p - second) / (1 - second);
        return 180 - 4 * 4 * w * (1 - w);
    }

    // 軸を中心に回る札を、少し手前から見た形に変える
    static GraphicsPath Turn(GraphicsPath p, RectangleF r, double angle, bool lower)
    {
        p.Flatten(new Matrix(), .15f);
        double a = angle * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        PointF[] pts = p.PathPoints;
        for (int i = 0; i < pts.Length; i++)
        {
            double d = lower ? pts[i].Y - cy : cy - pts[i].Y;               // 軸からの距離
            double near = 1 / (1 - .26 * Math.Max(0, d) / r.Height * sin);   // 手前に来た部分ほど大きく見える
            pts[i] = new PointF((float)(cx + (pts[i].X - cx) * near), (float)(cy - d * (lower ? -Math.Abs(cos) : cos) * near));
        }
        byte[] types = p.PathTypes;
        p.Dispose();
        return new GraphicsPath(pts, types, FillMode.Winding);
    }

    // 上下の札のすき間。小さな時計でも、線としてはっきり見える太さにする
    static float pixel = 1;
    static float Gap(RectangleF r) { return Math.Max(r.Height * .009f, .5f * pixel); }

    static GraphicsPath Half(RectangleF r, bool lower)
    {
        // 上下の札の間にはわずかなすき間がある
        float k = r.Height * .08f, gap = Gap(r), m = r.Y + r.Height / 2;
        RectangleF h = lower ? new RectangleF(r.X, m + gap, r.Width, r.Height / 2 - gap) : new RectangleF(r.X, r.Y, r.Width, r.Height / 2 - gap);
        GraphicsPath p = new GraphicsPath(FillMode.Winding);
        float d = k * 2;
        if (lower)
        {
            p.AddLine(h.X, h.Y, h.Right, h.Y);
            p.AddArc(h.Right - d, h.Bottom - d, d, d, 0, 90);
            p.AddArc(h.X, h.Bottom - d, d, d, 90, 90);
        }
        else
        {
            p.AddArc(h.X, h.Y, d, d, 180, 90);
            p.AddArc(h.Right - d, h.Y, d, d, 270, 90);
            p.AddLine(h.Right, h.Bottom, h.X, h.Bottom);
        }
        p.CloseFigure();
        return p;
    }

    // 図形を軸の線で切り、上か下の半分だけを残す。クリップで隠すと切り口がギザギザになるため、形そのものを切る
    static GraphicsPath Cut(GraphicsPath p, float y, bool lower)
    {
        p.Flatten(new Matrix(), .08f);
        GraphicsPath r = new GraphicsPath(FillMode.Winding);
        PointF[] all = p.PathPoints;
        byte[] types = p.PathTypes;
        for (int i = 0; i < all.Length; )
        {
            int n = i + 1;
            while (n < all.Length && (types[n] & 7) != 0) n++;
            List<PointF> o = new List<PointF>();
            for (int k = i; k < n; k++)
            {
                PointF u = all[k], v = all[k + 1 < n ? k + 1 : i];
                bool a = lower ? u.Y >= y : u.Y <= y, c = lower ? v.Y >= y : v.Y <= y;
                if (a) o.Add(u);
                if (a != c) o.Add(new PointF(u.X + (v.X - u.X) * (y - u.Y) / (v.Y - u.Y), y));
            }
            if (o.Count > 2) r.AddPolygon(o.ToArray());
            i = n;
        }
        p.Dispose();
        return r;
    }

    // 札の半分を描く。turn は軸まわりの角度、light は明るさ(1 が普通)、moving は落ちている札
    static void Leaf(Graphics g, char c, RectangleF r, bool lower, double turn, double light, bool moving)
    {
        float m = r.Y + r.Height / 2, gap = Gap(r);
        GraphicsPath card = Half(r, lower);
        GraphicsPath glyph = Cut(Digits.Char(c, new RectangleF(r.X, r.Y + r.Height * .16f, r.Width, r.Height * .68f), Draw.Condensed, true), lower ? m + gap : m - gap, lower);
        if (moving) { card = Turn(card, r, turn, lower); glyph = Turn(glyph, r, turn, lower); }
        RectangleF b = card.GetBounds();
        // 真横を向いた札は、厚みだけが線になって見える
        float thick = Math.Max(r.Height * .022f, pixel);
        if (moving && b.Height < thick)
        {
            using (Brush f = new SolidBrush(Lit(0x6a6e76, light))) g.FillRectangle(f, b.X, m - thick / 2, b.Width, thick);
        }
        else
        {
            RectangleF full = b;
            full.Inflate(1, 1);
            using (LinearGradientBrush f = new LinearGradientBrush(full, Lit(lower ? 0x34363b : 0x4a4d54, light), Lit(lower ? 0x2a2c30 : 0x3d4046, light), 90f)) g.FillPath(f, card);
            using (Brush w = new SolidBrush(Lit(0xf7f7f2, light))) g.FillPath(w, glyph);
            if (moving)
            {
                // 札の先の、厚みの部分。光を受けて、後ろの札との境目になる
                float y = lower ? b.Bottom : b.Y, k = r.Height * .08f;
                using (Pen p = new Pen(Color.FromArgb((int)(255 * Math.Min(1, Math.Sin(turn * Math.PI / 180) * 1.6)), Lit(0x8b9099, light)), thick * .7f)) g.DrawLine(p, b.X + k, y, b.Right - k, y);
            }
        }
        card.Dispose();
        glyph.Dispose();
    }

    static Color Lit(int rgb, double light)
    {
        return light <= 1 ? Draw.Mix(Color.Black, Draw.C(rgb), Math.Max(0, light)) : Draw.Mix(Draw.C(rgb), Color.White, Math.Min(1, light - 1));
    }

    // 落ちる札が、後ろの札に落とす影。軸のところがいちばん濃く、length の先で消える
    static void Shadow(Graphics g, RectangleF r, bool lower, double length, double dark)
    {
        float m = r.Y + r.Height / 2, h = (float)(r.Height / 2 * length);
        if (h < pixel || dark <= 0) return;
        RectangleF a = lower ? new RectangleF(r.X, m, r.Width, h) : new RectangleF(r.X, m - h, r.Width, h);
        using (GraphicsPath card = Half(r, lower))
        {
            GraphicsState st = g.Save();
            g.SetClip(a, CombineMode.Intersect);
            a.Inflate(1, 1);
            Color near = Color.FromArgb((int)(255 * Math.Min(1, dark)), 0, 0, 0), far = Color.FromArgb(0, 0, 0, 0);
            using (LinearGradientBrush f = new LinearGradientBrush(a, lower ? near : far, lower ? far : near, 90f)) g.FillPath(f, card);
            g.Restore(st);
        }
    }

    public static void FlipCard(Graphics g, char c, RectangleF r, Slot s)
    {
        float h = r.Height;
        // 軸の線を画面の点の境目に合わせ、にじまないようにする
        float scale = g.Transform.Elements[3], shift = g.Transform.Elements[5];
        pixel = 1 / scale;
        r.Y += (float)(Math.Round((r.Y + h / 2) * scale + shift) - shift) / scale - (r.Y + h / 2);
        bool fall = s != null && s.Falling;
        char now = s == null ? c : s.Shown, next = fall ? s.Next : now;
        double a = fall ? Angle(s.Fall) : 0, rad = a * Math.PI / 180, sin = Math.Sin(rad), cos = Math.Cos(rad);
        // 上は次の札がもう見えている。落ちる札が離れるまでは陰の中にある
        Leaf(g, next, r, false, 0, 1, false);
        if (fall && a < 90) Shadow(g, r, false, 1, .75 * cos);
        // 下は前の札のまま。落ちてくる札の影が、軸から下へ伸びる
        Leaf(g, now, r, true, 0, 1, false);
        if (!fall) return;
        Shadow(g, r, true, a < 90 ? sin : 1, a < 90 ? .7 * sin : .7);
        // 倒れるほど上からの光が当たらなくなり、裏返った札は光を受けてから落ち着く
        if (a < 90) Leaf(g, now, r, false, a, 1 - .5 * sin, true);
        else Leaf(g, next, r, true, 180 - a, 1 + .16 * sin, true);
    }

    // ---- ニキシー管 ----

    // 管の中で、数字の形の電極が前から順に重なっている
    const string depth = "1627504983";
    static readonly Dictionary<string, GraphicsPath> wires = new Dictionary<string, GraphicsPath>();

    static RectangleF Place(RectangleF r, int digit)
    {
        // 奥の電極ほど、わずかに小さく上に見える
        float z = depth.IndexOf(Digit(digit)) - 4.5f, k = 1 - z * .008f;
        float h = r.Height * .7f * k;
        return new RectangleF(r.X, r.Y + r.Height * .5f - h / 2 - z * r.Height * .0035f, r.Width, h);
    }

    // 光っていない電極。形は変わらないので使い回す
    static GraphicsPath Wires(RectangleF r)
    {
        string key = r.X.ToString("0.0") + "|" + r.Y.ToString("0.0") + "|" + r.Height.ToString("0.0");
        GraphicsPath p;
        if (wires.TryGetValue(key, out p)) return p;
        if (wires.Count > 60) { foreach (GraphicsPath o in wires.Values) o.Dispose(); wires.Clear(); }
        p = new GraphicsPath(FillMode.Winding);
        for (int d = 0; d < 10; d++) using (GraphicsPath q = Digits.Char(Digit(d), Place(r, d), Draw.Light, false)) p.AddPath(q, false);
        return wires[key] = p;
    }

    public static void NixieTube(Graphics g, char c, RectangleF r, Slot s)
    {
        float h = r.Height;
        RectangleF t = new RectangleF(r.X + 1, r.Y - h * .06f, r.Width - 2, h * 1.1f);
        double dip = s == null ? 1 : s.Dip, total = 0;
        double[] glow = new double[10];
        for (int d = 0; d < 10; d++) { glow[d] = (s != null ? s.Glow[d] : Digit(d) == c ? 1 : 0) * dip; total += glow[d]; }
        Draw.Box(g, Draw.Slope(t, 0x3a2a22, 0x120c0a, 90), t, r.Width * .42f);
        GraphicsState st = g.Save();
        using (GraphicsPath glass = Draw.Round(t, r.Width * .42f)) g.SetClip(glass, CombineMode.Intersect);
        // 管の中に広がる光
        if (total > .02)
            using (GraphicsPath e = new GraphicsPath())
            {
                e.AddEllipse(r.X - r.Width * .25f, r.Y - h * .05f, r.Width * 1.5f, h * 1.1f);
                using (PathGradientBrush b = new PathGradientBrush(e) { CenterColor = Draw.C(0xff7a20, (int)(70 * Math.Min(1.3, total))), SurroundColors = new[] { Draw.C(0xff7a20, 0) } }) g.FillPath(b, e);
            }
        using (Pen p = new Pen(Draw.C(0xc9a07a, 30), h * .006f)) g.DrawPath(p, Wires(r));
        // 奥の数字から順に描く
        for (int z = 9; z >= 0; z--)
        {
            int d = depth[z] - '0';
            double b = glow[d];
            if (b < .01) continue;
            using (GraphicsPath p = Digits.Char(Digit(d), Place(r, d), Draw.Light, false))
            {
                Draw.Glow(g, p, Draw.C(0xff6a10), h * .07f, b);
                using (Brush f = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, b)), Draw.Mix(Draw.C(0xff8a3c), Draw.C(0xffd2a0), Math.Min(1, b * .85))))) g.FillPath(f, p);
            }
        }
        // 手前の網(陽極)
        using (Pen p = new Pen(Draw.C(0x0a0605, 70), h * .007f))
        {
            float step = h * .075f;
            for (float x = t.X + step / 2; x < t.Right; x += step) g.DrawLine(p, x, t.Y, x, t.Bottom);
        }
        g.Restore(st);
        Draw.Frame(g, Draw.C(0xffe6cf, 70), .9f, t, r.Width * .42f);
        Draw.Box(g, Draw.B(0xffffff, 26), new RectangleF(t.X + t.Width * .14f, t.Y + t.Height * .16f, t.Width * .09f, t.Height * .6f), 3);
    }
}
