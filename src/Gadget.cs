// デスクトップに出る時計の本体
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Blend { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPpm, YPpm, Used, Important, Color; }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool UpdateLayeredWindow(IntPtr w, IntPtr screen, ref Pt pos, ref Pt size, IntPtr src, ref Pt from, int key, ref Blend b, int flags);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int a, ref bool value, int flags);
    // Windowsの設定で「アニメーション効果」が切られていたら動かさない
    public static bool Animations() { bool on = true; return Linux.On || !SystemParametersInfo(0x1042, 0, ref on, 0) || on; }
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    // 次の画面の書き換えまで待つ
    public static void WaitFrame()
    {
        Stopwatch w = Stopwatch.StartNew();
        if (Linux.On || DwmFlush() != 0 || w.ElapsedMilliseconds < 2) Thread.Sleep(12);
    }
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo i, int usage, out IntPtr bits, IntPtr section, int offset);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
}

public class Gadget : Form
{
    public const string App = "時計ガジェット";
    public const string HomePage = "https://github.com/hidetako/watch_app";

    public readonly Config Cfg;
    public Mode Mode;
    public readonly Meter Timer = new Meter(), Watch = new Meter();
    public readonly List<TimeSpan> Laps = new List<TimeSpan>();
    public List<CalEvent> Schedule = new List<CalEvent>();
    public string CalendarStatus = "";
    public DateTime CalendarRead;

    class Hit { public RectangleF Area; public Action Act; public string Text; }
    class Pending { public DateTime At; public string Label; public int Sound; }

    readonly List<Hit> hits = new List<Hit>();
    readonly List<Pending> snoozed = new List<Pending>();
    readonly HashSet<string> told = new HashSet<string>();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 100 };
    readonly NotifyIcon tray = Linux.On ? null : new NotifyIcon(); // Linuxは通知領域のない環境が多いので使わない
    readonly Overlay overlay;       // Linuxでの時計の窓。このフォームは表に出さず、操作を受け取るだけにする
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly List<AlertForm> alerts = new List<AlertForm>();
    SettingsForm settings;

    IntPtr dc, dib, oldObject;
    Bitmap canvas, back;
    string backKey, frameKey;
    DateTime checkedTo, nextCalendar, nextUpdate;
    bool hover, unsaved, dirty = true, reading, checking, moved, sizing, pressed;
    Point grab;
    int corner;         // 角を引き始めたときの、盤面の右端
    Hit down;
    int startSize;
    RectangleF faceArea, grip;
    static readonly float Dpi = ReadDpi();

    static float ReadDpi() { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96; }

    public Gadget(Config c)
    {
        Cfg = Photo.Cfg = c;
        Text = App;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = Cfg.TopMost;
        Icon = Linux.On ? Linux.AppIcon() : Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ContextMenuStrip = menu;
        menu.Opening += delegate(object s, CancelEventArgs e) { BuildMenu(); e.Cancel = false; };
        if (Linux.On)
        {
            overlay = new Overlay(App, delegate { Later(overlay.Pump); });
            overlay.Top(Cfg.TopMost);
            menu.Font = new Font("Noto Sans CJK JP", 10);
            Listen();
        }
        else
        {
            tray.Icon = Icon;
            tray.Text = App;
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Open(); };
            tray.Visible = true;
        }
        checkedTo = DateTime.Now;
        nextUpdate = DateTime.Now.AddSeconds(30);
        tick.Tick += delegate { Tick(DateTime.Now); };
        SystemEvents.DisplaySettingsChanged += Displays;
        SystemEvents.PowerModeChanged += Power;
        if (Cfg.X == int.MinValue)
        {
            Rectangle w = Screen.PrimaryScreen.WorkingArea;
            Cfg.Size = (int)(Cfg.Size * Dpi);
            Size z = Measure();
            Cfg.X = w.Right - (z.Width + FaceSize.Width) / 2 - 24;
            Cfg.Y = w.Top + 24;
            unsaved = true;
        }
        KeepOnScreen();
    }

    // ---- Linuxの窓 ----

    // 時計が画面に出ているか
    public bool Out { get { return Linux.On ? overlay.Shown : Visible; } }
    Point Mouse { get { return Linux.On ? overlay.Pointer : Cursor.Position; } }

    protected override void SetVisibleCore(bool value)
    {
        if (!Linux.On) { base.SetVisibleCore(value); return; }
        base.SetVisibleCore(false);
        if (value == overlay.Shown || quit) return;
        if (!value) { overlay.Hide(); return; }
        bool first = !IsHandleCreated;
        if (first) CreateHandle();
        Arrange(Measure());
        overlay.Show(new Rectangle(origin, Measure()));
        dirty = true;
        if (first) Begin();
    }

    void Vanish() { SetVisibleCore(false); }

    readonly System.Windows.Forms.Timer outside = new System.Windows.Forms.Timer { Interval = 30 };

    static bool InMenu(ToolStripDropDown m, Point p)
    {
        return m.Visible && (m.Bounds.Contains(p) || m.Items.OfType<ToolStripMenuItem>().Any(i => i.HasDropDownItems && InMenu(i.DropDown, p)));
    }

    void Listen()
    {
        DateTime clicked = DateTime.MinValue;
        Point at = Point.Empty;
        overlay.Pressed += delegate(int button, Point p, Point on, bool control)
        {
            if (menu.Visible) { menu.Close(); if (button != 3) return; }
            if (button == 4 || button == 5) { if (control) Wheel(button == 4); return; }
            if (button == 3) { BuildMenu(); menu.Show(on); outside.Start(); return; }
            if (button != 1) return;
            bool twice = (DateTime.Now - clicked).TotalMilliseconds < 400 && Math.Abs(on.X - at.X) + Math.Abs(on.Y - at.Y) < 6;
            clicked = twice ? DateTime.MinValue : DateTime.Now;
            at = on;
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
            if (twice) OnMouseDoubleClick(new MouseEventArgs(MouseButtons.Left, 2, p.X, p.Y, 0));
        };
        overlay.Released += delegate(int button, Point p, Point on, bool control) { if (button == 1) OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); };
        overlay.Dragged += delegate(Point p) { OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0)); };
        overlay.Closing += Vanish;
        // メニューの外を押したら閉じる。Monoのメニューは、ほかのアプリの画面を押しても閉じないため
        overlay.FocusLost += delegate { if (menu.Visible) menu.Close(); };
        overlay.Escape += delegate { if (menu.Visible) menu.Close(); };
        outside.Tick += delegate
        {
            if (!menu.Visible) { outside.Stop(); return; }
            Point? p = overlay.Clicked();
            if (p != null && !InMenu(menu, p.Value)) menu.Close();
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            if (Linux.On) return p;
            p.ExStyle |= 0x80000 | 0x80; // WS_EX_LAYERED(半透明の形)と WS_EX_TOOLWINDOW(Alt+Tabに出さない)
            return p;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Begin();
    }

    void Begin()
    {
        MissedOnce();
        Tick(DateTime.Now);
        tick.Start();
        Updater.CleanUp();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        tick.Stop();
        SystemEvents.DisplaySettingsChanged -= Displays;
        SystemEvents.PowerModeChanged -= Power;
        Sound.Stop();
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        if (overlay != null) overlay.Dispose();
        Cfg.Save();
        FreeCanvas();
        base.OnFormClosed(e);
    }

    void Displays(object s, EventArgs e) { Later(delegate { KeepOnScreen(); dirty = true; }); }
    void Power(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) Later(delegate { nextCalendar = DateTime.Now.AddSeconds(15); }); }

    void Later(Action a)
    {
        try { BeginInvoke(a); }
        catch (InvalidOperationException) { } // 起動直後か終了中
    }

    void Background(Action work, Action<Exception> done)
    {
        ThreadPool.QueueUserWorkItem(delegate
        {
            Exception x = null;
            try { work(); } catch (Exception e) { x = e; }
            Later(delegate { done(x); });
        });
    }

    public void Open()
    {
        KeepOnScreen();
        if (Linux.On && overlay.Shown) overlay.Raise();
        Show();
        if (!Linux.On) { BringToFront(); Activate(); }
        dirty = true;
    }

    // 設定を変えたあとに呼ぶ
    public void Apply()
    {
        if (TopMost != Cfg.TopMost) { TopMost = Cfg.TopMost; if (overlay != null) overlay.Top(Cfg.TopMost); }
        dirty = true;
        Cfg.Save();
        Tick(DateTime.Now);
    }

    // ---- 大きさと配置 ----

    float K { get { return Cfg.Size / 200f; } }
    // 小さくしてもボタンと予定の文字が読めるように、下段は盤面とは別の倍率にする
    float U { get { return Math.Max(Dpi, Math.Min(K, Dpi * 1.5f)); } }
    Face Face { get { return Faces.Get(Cfg.Analog, Cfg.Analog ? Cfg.AnalogFace : Cfg.DigitalFace); } }

    Size Measure()
    {
        SizeF f = Face.Unit;
        float h = f.Height * K + 4 * U;
        if (Mode != Mode.Clock) h += 32 * U;
        int n = Lines(DateTime.Now).Count;
        if (n > 0) h += (n * 20 + 14) * U;
        return new Size((int)Math.Ceiling(Math.Max(f.Width * K, 236 * U)), (int)Math.Ceiling(h + 32 * U));
    }

    Size FaceSize { get { return new Size((int)Math.Ceiling(Face.Unit.Width * K), (int)Math.Ceiling(Face.Unit.Height * K)); } }

    // Cfg.X と Cfg.Y は盤面の左上。盤面の全体が必ず画面内に収まるようにする
    void KeepOnScreen() { KeepIn(Work); }

    // 時計がある画面の、タスクバーを除いた範囲
    Rectangle Work { get { return Screen.FromRectangle(new Rectangle(new Point(Cfg.X, Cfg.Y), FaceSize)).WorkingArea; } }

    // 盤面が画面より大きくならないようにする
    void Fit(Rectangle w)
    {
        SizeF unit = Face.Unit;
        Cfg.Size = Math.Max(Config.MinSize, Math.Min(Cfg.Size, (int)(200 * Math.Min(w.Width / unit.Width, w.Height / unit.Height))));
    }

    // 大きさやデザインを、盤面の右上の角を動かさずに変える
    void FromCorner(Action change)
    {
        Rectangle w = Work;
        int right = sizing ? corner : Cfg.X + FaceSize.Width;
        change();
        Fit(w);
        Cfg.X = right - FaceSize.Width;
        KeepIn(w);
    }

    // 動かしている時計を、画面の端の近くで端にそろえる
    public static int Snap(int at, int length, int from, int to, int near)
    {
        return at < from + near ? from : at + length > to - near ? to - length : at;
    }

    void KeepIn(Rectangle w)
    {
        Fit(w);
        Size f = FaceSize;
        Cfg.X = Math.Max(w.Left, Math.Min(w.Right - f.Width, Cfg.X));
        Cfg.Y = Math.Max(w.Top, Math.Min(w.Bottom - f.Height, Cfg.Y));
        Arrange(Measure());
        Location = origin;
        dirty = unsaved = true;
    }

    readonly Motion motion = new Motion();
    public bool Moving { get { return motion.Active; } }
    public int Frames;                  // 描いた回数(自動テスト用)
    volatile bool pacing, posted;
    volatile int pacer;

    // 数字が動いている間は、画面の書き換えに合わせて描く。通常のタイマーは間隔が粗く、動きがカクつくため
    void Pace()
    {
        if (pacing) return;
        pacing = true;
        int me = ++pacer; // すぐに動き直したとき、前の係が残って二重にならないように
        new Thread(delegate()
        {
            while (pacing && me == pacer)
            {
                Native.WaitFrame();
                if (posted) continue; // 前のコマがまだなら、ためずに飛ばす
                posted = true;
                try { BeginInvoke((Action)delegate { posted = false; if (!IsDisposed && Out) Compose(DateTime.Now); if (!motion.Active || !Out) pacing = false; }); }
                catch (InvalidOperationException) { posted = pacing = false; } // 終了中
            }
        }) { IsBackground = true }.Start();
    }
    public static bool WindowsAnimations { get { return Native.Animations(); } }
    readonly Stopwatch clock = Stopwatch.StartNew();
    Point origin;       // ウィンドウの左上
    bool above;         // 下に余裕がないので、ボタンや予定を盤面の上に出している

    // ボタンや予定は盤面より幅が広いことがある。画面の端では、盤面はそのままで、ボタンや予定だけを内側に寄せる
    void Arrange(Size z)
    {
        Size f = FaceSize;
        Rectangle w = Screen.FromRectangle(new Rectangle(new Point(Cfg.X, Cfg.Y), f)).WorkingArea;
        int x = Math.Max(w.Left, Math.Min(w.Right - z.Width, Cfg.X - (z.Width - f.Width) / 2));
        x = Math.Min(Cfg.X, Math.Max(Cfg.X + f.Width - z.Width, x)); // 引いている途中でも盤面が欠けないように
        above = Cfg.Y + z.Height > w.Bottom && Cfg.Y + f.Height - z.Height >= w.Top;
        origin = new Point(x, above ? Cfg.Y + f.Height - z.Height : Cfg.Y);
    }

    public void Resize2(int size)
    {
        FromCorner(delegate { Cfg.Size = Math.Max(Config.MinSize, Math.Min(Config.MaxSize, size)); });
        Compose(DateTime.Now);
    }

    // ---- 時間の進行 ----

    public void Tick(DateTime now)
    {
        if (Linux.On) { overlay.Pump(); if (Linux.AskedToShow()) Open(); }
        CheckAlarms(now);
        if (unsaved && !pressed) Cfg.Save();
        unsaved &= pressed;
        if (Timer.Running && Rest() <= TimeSpan.Zero)
        {
            Timer.Reset();
            Alert("タイマー", "時間になりました(" + Span(TimeSpan.FromSeconds(Cfg.TimerSeconds)) + ")", Cfg.TimerSound, false);
        }
        if (Cfg.HasCalendar && now >= nextCalendar) ReadCalendar();
        if (Cfg.AutoUpdate && now >= nextUpdate && !checking) CheckUpdate(false);

        Point c = Mouse;
        c.Offset(-origin.X, -origin.Y);
        bool over = Out && canvas != null && (hover ? new Rectangle(Point.Empty, canvas.Size).Contains(c) : faceArea.Contains(c));
        if (over != hover) { hover = over; dirty = true; }
        Stopwatch cost = Stopwatch.StartNew();
        if (Out) Compose(now);
        // 1秒で回る針や、数字の動きをなめらかに動かす。大きな時計で描画が重いときは、PCの負担を抑えるため間隔を空ける
        int wait = Mode == Mode.Stopwatch && Watch.Running ? Math.Max(Cfg.Analog ? 15 : 40, Math.Min(100, (int)cost.ElapsedMilliseconds * 3)) : 100;
        if (Math.Abs(tick.Interval - wait) > 5) tick.Interval = wait;
    }

    TimeSpan Rest() { return TimeSpan.FromSeconds(Cfg.TimerSeconds) - Timer.Elapsed; }

    public static string Span(TimeSpan t)
    {
        int h = (int)t.TotalHours;
        return h > 0 ? h + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
    }

    // 残り時間は切り上げて表示し、0になった瞬間に鳴る
    static string Remain(TimeSpan t) { return Span(TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(t.TotalSeconds)))); }

    public View Current(DateTime now)
    {
        const string week = "日月火水木金土";
        char w = week[(int)now.DayOfWeek];
        View v = new View { Mode = Mode, Now = now, Seconds = Cfg.Seconds, ShortDate = Cfg.Date ? now.Month + "/" + now.Day + " " + w : "" };
        if (Mode == Mode.Clock)
        {
            int h = Cfg.Hour24 ? now.Hour : (now.Hour + 11) % 12 + 1;
            v.Main = h.ToString(Cfg.Hour24 ? "00" : "0") + ":" + now.Minute.ToString("00");
            v.Sec = Cfg.Seconds ? now.Second.ToString("00") : "";
            v.Caption = (Cfg.Hour24 ? "" : now.Hour < 12 ? "午前  " : "午後  ") + (Cfg.Date ? now.Year + "年" + now.Month + "月" + now.Day + "日(" + w + ")" : "");
        }
        else if (Mode == Mode.Timer)
        {
            v.Running = Timer.Running;
            v.Main = Remain(Rest());
            v.Caption = Timer.Running ? "タイマー" : Timer.Elapsed > TimeSpan.Zero ? "一時停止中" : "タイマー";
            v.Progress = Math.Ceiling(Rest().TotalSeconds) / Cfg.TimerSeconds;
        }
        else
        {
            TimeSpan t = Watch.Elapsed;
            v.Running = Watch.Running;
            v.Main = Span(t);
            v.Sec = (t.Milliseconds / 10).ToString("00");
            v.Caption = "ストップウォッチ";
            v.Progress = t.TotalSeconds % 60 / 60;
            v.Spin = t.TotalSeconds % 1;
        }
        return v;
    }

    // 盤面の下に出す行(動作中のタイマー、ラップ、予定)
    public List<string> Lines(DateTime now)
    {
        List<string> l = new List<string>();
        if (Mode != Mode.Timer && Timer.Elapsed > TimeSpan.Zero) l.Add("タイマー  残り " + Remain(Rest()) + (Timer.Running ? "" : "(停止中)"));
        if (Mode != Mode.Stopwatch && Watch.Running) l.Add("ストップウォッチ  " + Span(Watch.Elapsed));
        if (Mode == Mode.Stopwatch)
            for (int i = Laps.Count - 1; i >= Math.Max(0, Laps.Count - 5); i--)
                l.Add("ラップ" + (i + 1) + "  " + Lap(Laps[i] - (i > 0 ? Laps[i - 1] : TimeSpan.Zero)) + "  /  " + Lap(Laps[i]));
        if (Mode == Mode.Clock && Cfg.HasCalendar)
        {
            List<CalEvent> e = Schedule.Where(x => x.End > now || x.Start >= now).Take(Cfg.CalendarLines).ToList();
            l.AddRange(e.Select(x => When(x, now) + "  " + x.Title));
            if (e.Count == 0 && Cfg.CalendarLines > 0) l.Add(CalendarRead == DateTime.MinValue ? (CalendarStatus.Length > 0 ? "予定を読み込めません" : "予定を読み込み中...") : "7日以内の予定はありません");
        }
        return l;
    }

    static string Lap(TimeSpan t) { return Span(t) + "." + (t.Milliseconds / 10).ToString("00"); }

    public string When(CalEvent e, DateTime now)
    {
        if (e.Start <= now && !e.AllDay) return "進行中 ～" + Clock(e.End);
        DateTime d = e.Start.Date < now.Date ? now.Date : e.Start.Date;
        string day = d == now.Date ? "今日" : d == now.Date.AddDays(1) ? "明日" : d.Month + "/" + d.Day + "(" + "日月火水木金土"[(int)d.DayOfWeek] + ")";
        return day + " " + (e.AllDay ? "終日" : Clock(e.Start));
    }
    string Clock(DateTime t) { return Cfg.Hour24 ? t.ToString("H:mm") : (t.Hour < 12 ? "午前" : "午後") + ((t.Hour + 11) % 12 + 1) + ":" + t.Minute.ToString("00"); }

    // ---- 描画 ----

    void FreeCanvas()
    {
        if (canvas != null) { canvas.Dispose(); canvas = null; }
        if (dc != IntPtr.Zero) { Native.SelectObject(dc, oldObject); Native.DeleteObject(dib); Native.DeleteDC(dc); dc = IntPtr.Zero; }
    }

    void MakeCanvas(Size z)
    {
        if (canvas != null && canvas.Size == z) return;
        FreeCanvas();
        if (Linux.On) { canvas = new Bitmap(z.Width, z.Height, PixelFormat.Format32bppPArgb); return; }
        Native.BitmapInfo i = new Native.BitmapInfo { Size = 40, Width = z.Width, Height = -z.Height, Planes = 1, Bits = 32 };
        IntPtr bits;
        dc = Native.CreateCompatibleDC(IntPtr.Zero);
        dib = Native.CreateDIBSection(dc, ref i, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) throw new Win32Exception("描画領域を確保できません。");
        oldObject = Native.SelectObject(dc, dib);
        canvas = new Bitmap(z.Width, z.Height, z.Width * 4, PixelFormat.Format32bppPArgb, bits);
    }

    void Compose(DateTime now)
    {
        if (!IsHandleCreated) return;
        View v = Current(now);
        List<string> lines = Lines(now);
        DigitalFace d = Face as DigitalFace;
        v.Motion = motion;
        motion.Update(d == null || !(Motion.Force || Native.Animations()) ? MotionKind.None : d.Moves, v, clock.Elapsed.TotalSeconds);
        dirty |= motion.Active;
        if (motion.Active) Pace();
        string key = v.Main + v.Sec + v.Caption + v.ShortDate + v.Mode + now.Minute + (Cfg.Seconds ? now.Second : 0) + v.Running + string.Join("\n", lines);
        if (!dirty && key == frameKey) return;
        Size z = Measure();
        MakeCanvas(z);
        Arrange(z);
        using (Graphics g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Transparent);
            DrawAll(g, v, lines, z);
        }
        if (Linux.On)
        {
            BitmapData bits = canvas.LockBits(new Rectangle(Point.Empty, z), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            overlay.Draw(bits.Scan0, new Rectangle(origin, z), Cfg.Opacity);
            canvas.UnlockBits(bits);
            frameKey = key;
            dirty = false;
            Frames++;
            return;
        }
        Native.Pt pos = new Native.Pt { X = origin.X, Y = origin.Y }, size = new Native.Pt { X = z.Width, Y = z.Height }, from = new Native.Pt();
        Native.Blend b = new Native.Blend { Alpha = (byte)(255 * Cfg.Opacity / 100), Format = 1 };
        if (!Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, dc, ref from, 0, ref b, 2)) return; // 画面ロック中などは次の回に描く
        frameKey = key;
        dirty = false;
        Frames++;
    }

    void DrawAll(Graphics g, View v, List<string> lines, Size z)
    {
        Face face = Face;
        Face.Quality(g);
        float w = FaceSize.Width, h = FaceSize.Height, x = Cfg.X - origin.X, top = Cfg.Y - origin.Y, u = U;
        faceArea = new RectangleF(x, top, w, h);
        // 動かない部分は描いたものを使い回す
        string key = face.Name + Cfg.Analog + Cfg.Size + Mode + v.Now.Hour + (face.IsPhoto ? "|" + Photo.Version : "");
        if (key != backKey)
        {
            if (back != null) back.Dispose();
            back = new Bitmap((int)w, (int)h, PixelFormat.Format32bppPArgb);
            using (Graphics b = Graphics.FromImage(back)) { Face.Quality(b); b.ScaleTransform(K, K); face.Back(b, v); }
            backKey = key;
        }
        g.DrawImageUnscaled(back, (int)x, (int)top);
        GraphicsState st = g.Save();
        g.TranslateTransform(x, top);
        g.ScaleTransform(K, K);
        face.Front(g, v);
        g.Restore(st);

        hits.Clear();
        float full = z.Width, left = 0, list = lines.Count > 0 ? (lines.Count * 20 + 14) * u : 0;
        // 上から順に、下に出すとき: 盤面、操作、予定、切り替え。上に出すとき: 切り替え、予定、操作、盤面
        float y = above ? 32 * u + list : top + h + 4 * u;
        if (Mode == Mode.Timer)
        {
            Buttons(g, new RectangleF(left, y, full, 28 * u), -1,
                new Hit { Text = Timer.Running ? "一時停止" : Timer.Elapsed > TimeSpan.Zero ? "再開" : "開始", Act = Timer.Toggle },
                new Hit { Text = "リセット", Act = Timer.Reset }, new Hit { Text = "時間を設定", Act = AskTimer });
            y += 32 * u;
        }
        else if (Mode == Mode.Stopwatch)
        {
            Buttons(g, new RectangleF(left, y, full, 28 * u), -1,
                new Hit { Text = Watch.Running ? "停止" : Watch.Elapsed > TimeSpan.Zero ? "再開" : "開始", Act = Watch.Toggle },
                Watch.Running ? new Hit { Text = "ラップ", Act = delegate { Laps.Add(Watch.Elapsed); } } : new Hit { Text = "リセット", Act = delegate { Watch.Reset(); Laps.Clear(); } });
            y += 32 * u;
        }
        if (above) y = 32 * u;
        if (lines.Count > 0)
        {
            RectangleF r = new RectangleF(left, y, full, (lines.Count * 20 + 10) * u);
            Draw.Box(g, Draw.B(0x1b1f26, 215), r, 9 * u);
            using (StringFormat f = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (Brush b = Draw.B(0xf2f4f7))
                for (int i = 0; i < lines.Count; i++) g.DrawString(lines[i], Draw.F(Draw.Jp, 12.5f * u), b, new RectangleF(r.X + 10 * u, r.Y + (5 + i * 20) * u, r.Width - 20 * u, 20 * u), f);
        }
        y += list;
        grip = RectangleF.Empty;
        if (!hover) return;

        // カーソルを乗せている間だけ出す操作ボタン
        Rectangle work = Screen.FromPoint(new Point(Cfg.X + (int)w / 2, Cfg.Y + (int)h / 2)).WorkingArea;
        float bar = above ? 0 : Math.Max(0, Math.Min(y, work.Bottom - origin.Y - 28 * u));
        // 盤面からボタンへ移る途中でカーソルが外れないように、ごく薄く塗っておく
        float from = above ? 0 : top + h * .8f, to = above ? top + h * .2f : bar + 28 * u;
        // 透明度を上げても0にならない濃さにする。0になると、クリックが後ろの画面に抜ける
        using (Brush b = new SolidBrush(Color.FromArgb(1 + (int)Math.Ceiling(100.0 / Cfg.Opacity), 0, 0, 0))) g.FillRectangle(b, left, from, full, to - from);
        Buttons(g, new RectangleF(left, bar, full, 28 * u), (int)Mode,
            new Hit { Text = "時計", Act = delegate { Mode = Mode.Clock; } }, new Hit { Text = "タイマー", Act = delegate { Mode = Mode.Timer; } },
            new Hit { Text = "計測", Act = delegate { Mode = Mode.Stopwatch; } }, new Hit { Text = "アラーム", Act = delegate { OpenSettings(2); } }, new Hit { Text = "設定", Act = delegate { OpenSettings(0); } });
        if (!Cfg.Locked)
        {
            float s = 18 * u;
            grip = new RectangleF(x, top + h - s, s, s); // 右上の角が基準なので、向かい合う左下を引く
            Draw.Box(g, Draw.B(0x1b1f26, 215), grip, 4 * u);
            using (Pen p = new Pen(Color.White, 1.5f * u))
                foreach (float d in new[] { 4f, 8f, 12f }) g.DrawLine(p, grip.X + d * u + 1 * u, grip.Bottom - 3.5f * u, grip.X + 3.5f * u, grip.Bottom - d * u - 1 * u);
        }
    }

    void Buttons(Graphics g, RectangleF r, int chosen, params Hit[] b)
    {
        float u = U;
        float[] need = b.Select(x => (float)x.Text.Length + 1.4f).ToArray();
        float sum = need.Sum(), at = r.X, gap = 3 * u, room = r.Width - gap * (b.Length - 1);
        for (int i = 0; i < b.Length; i++)
        {
            b[i].Area = new RectangleF(at, r.Y, room * need[i] / sum, r.Height);
            Draw.Box(g, i == chosen ? Draw.B(0x2f7de1, 240) : Draw.B(0x1b1f26, 225), b[i].Area, 7 * u);
            Draw.Text(g, b[i].Text, Draw.F(Draw.Jp, 12 * u), Color.White, b[i].Area.X + b[i].Area.Width / 2, r.Y + r.Height / 2);
            hits.Add(b[i]);
            at += b[i].Area.Width + gap;
        }
    }

    // ---- 操作 ----

    // 自動テストからも使う
    public bool Press(string text)
    {
        Hit t = hits.LastOrDefault(x => x.Text == text);
        if (t == null) return false;
        t.Act();
        dirty = true;
        Tick(DateTime.Now);
        return true;
    }
    public Rectangle Area(string text) { RectangleF r = hits.Last(x => x.Text == text).Area; return RectangleToScreen(Rectangle.Round(r)); }
    public Point Where(string text) { RectangleF r = hits.Last(x => x.Text == text).Area; return PointToScreen(new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2))); }
    public void Redraw() { dirty = true; }
    public void Hover(bool on) { hover = on; dirty = true; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        down = hits.LastOrDefault(x => x.Area.Contains(e.Location));
        if (down != null) return;
        moved = false;
        pressed = true;
        sizing = grip.Contains(e.Location);
        grab = Mouse;
        startSize = Cfg.Size;
        corner = Cfg.X + FaceSize.Width;
        grab.Offset(sizing ? 0 : -Cfg.X, sizing ? 0 : -Cfg.Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool edge = !hits.Any(x => x.Area.Contains(e.Location)) && grip.Contains(e.Location);
        if (Linux.On) overlay.ResizeCursor(edge || sizing); else Cursor = edge || sizing ? Cursors.SizeNESW : Cursors.Default;
        if (!pressed || Cfg.Locked) return;
        Point p = Mouse;
        if (sizing)
        {
            SizeF u = Face.Unit;
            Resize2(startSize + (int)(((grab.X - p.X) / u.Width + (p.Y - grab.Y) / u.Height) * 100));
            return;
        }
        if (!moved && Math.Abs(p.X - grab.X - Cfg.X) + Math.Abs(p.Y - grab.Y - Cfg.Y) < 5) return;
        moved = true;
        Rectangle w = Screen.FromPoint(p).WorkingArea;
        int near = (int)(20 * Dpi);
        Cfg.X = Snap(p.X - grab.X, FaceSize.Width, w.Left, w.Right, near);
        Cfg.Y = Snap(p.Y - grab.Y, FaceSize.Height, w.Top, w.Bottom, near);
        dirty = true;
        Compose(DateTime.Now);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        Hit t = down;
        down = null;
        if (t != null)
        {
            if (t.Area.Contains(e.Location)) { t.Act(); dirty = true; Tick(DateTime.Now); }
            return;
        }
        if (pressed && (moved || sizing)) { KeepOnScreen(); Apply(); }
        pressed = sizing = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || hits.Any(x => x.Area.Contains(e.Location)) || !faceArea.Contains(e.Location)) return;
        FromCorner(delegate { Cfg.Analog = !Cfg.Analog; });
        Apply();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (ModifierKeys == Keys.Control) Wheel(e.Delta > 0);
    }
    void Wheel(bool larger) { if (!Cfg.Locked) Resize2(Cfg.Size + (larger ? 12 : -12)); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4 で時計が消えると戻し方が分かりにくいので、通知領域に残す
        if (e.CloseReason == CloseReason.UserClosing && !quit) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }
    bool quit;
    public void Quit()
    {
        quit = true;
        if (Linux.On) { OnFormClosed(new FormClosedEventArgs(CloseReason.UserClosing)); Application.Exit(); } // 表に出していないフォームは Close では終わらない
        else Close();
    }

    ToolStripMenuItem Item(string text, Action act, bool check = false)
    {
        ToolStripMenuItem i = new ToolStripMenuItem(text) { Checked = check };
        if (act != null) i.Click += delegate { act(); Apply(); };
        return i;
    }

    void BuildMenu()
    {
        menu.Items.Clear();
        menu.Items.Add(Item("時計", delegate { Mode = Mode.Clock; }, Mode == Mode.Clock));
        ToolStripMenuItem t = Item("タイマー", null, Mode == Mode.Timer);
        foreach (int m in new[] { 1, 3, 5, 10, 15, 30, 60 }) { int k = m; t.DropDownItems.Add(Item(m + "分で開始", delegate { StartTimer(k * 60); })); }
        t.DropDownItems.Add(Item("時間を設定...", AskTimer));
        t.DropDownItems.Add(Item("タイマーを表示", delegate { Mode = Mode.Timer; }));
        menu.Items.Add(t);
        menu.Items.Add(Item("ストップウォッチ", delegate { Mode = Mode.Stopwatch; }, Mode == Mode.Stopwatch));
        menu.Items.Add(Item("アラーム...", delegate { OpenSettings(2); }));
        menu.Items.Add(new ToolStripSeparator());
        foreach (bool a in new[] { true, false })
        {
            bool analog = a;
            ToolStripMenuItem d = Item(a ? "アナログのデザイン" : "デジタルのデザイン", null, Cfg.Analog == a);
            for (int i = 0; i < 16; i++)
            {
                int k = i;
                d.DropDownItems.Add(Item((i + 1) + ". " + Faces.Get(a, i).Name, delegate { Pick(analog, k); if (Face.IsPhoto && !Photo.Has) EditPhoto(this); }, Cfg.Analog == a && (a ? Cfg.AnalogFace : Cfg.DigitalFace) == i));
            }
            menu.Items.Add(d);
        }
        if (Face.IsPhoto) menu.Items.Add(Item("写真を選ぶ・調整...", delegate { EditPhoto(this); }));
        ToolStripMenuItem z = Item("大きさ", null);
        foreach (KeyValuePair<string, int> s in new Dictionary<string, int> { { "小", 130 }, { "中", 220 }, { "大", 320 }, { "特大", 480 } }) { int k = (int)(s.Value * Dpi); z.DropDownItems.Add(Item(s.Key, delegate { Resize2(k); KeepOnScreen(); }, Cfg.Size == k)); }
        menu.Items.Add(z);
        ToolStripMenuItem o = Item("透明度", null);
        foreach (int m in new[] { 0, 20, 40, 60, 80 }) { int k = 100 - m; o.DropDownItems.Add(Item(m == 0 ? "なし" : m + " %", delegate { Cfg.Opacity = k; }, Cfg.Opacity == k)); }
        menu.Items.Add(o);
        menu.Items.Add(Item("常に手前に表示", delegate { Cfg.TopMost = !Cfg.TopMost; }, Cfg.TopMost));
        menu.Items.Add(Item("位置と大きさを固定", delegate { Cfg.Locked = !Cfg.Locked; }, Cfg.Locked));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Googleカレンダー...", delegate { OpenSettings(3); }));
        menu.Items.Add(Item("設定...", delegate { OpenSettings(0); }));
        menu.Items.Add(Item("取扱説明書", OpenManual));
        if (Out) menu.Items.Add(Item(Linux.On ? "隠す(アプリの一覧から開くと戻ります)" : "隠す(通知領域に残す)", Vanish)); else menu.Items.Add(Item("表示する", Open));
        ToolStripMenuItem q = new ToolStripMenuItem("終了");
        q.Click += delegate { Quit(); };
        menu.Items.Add(q);
    }

    public void Pick(bool analog, int index)
    {
        FromCorner(delegate
        {
            Cfg.Analog = analog;
            if (analog) Cfg.AnalogFace = index; else Cfg.DigitalFace = index;
        });
    }

    public void EditPhoto(IWin32Window owner)
    {
        using (PhotoForm f = new PhotoForm(this) { TopMost = Cfg.TopMost }) f.ShowDialog(owner);
    }

    public void OpenManual()
    {
        string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WatchApp-manual.pdf");
        Browse(File.Exists(f) ? f : HomePage);
    }

    public static void Browse(string target)
    {
        try { Process.Start(target); }
        catch (Win32Exception e) { MessageBox.Show("開けませんでした。\r\n" + e.Message, App); }
    }

    public void OpenSettings(int tab)
    {
        if (settings == null || settings.IsDisposed) settings = new SettingsForm(this);
        if (!settings.Visible)
        {
            // 時計に隠れないよう、空いている側に開く
            Rectangle w = Screen.FromPoint(new Point(Cfg.X + FaceSize.Width / 2, Cfg.Y + 20)).WorkingArea;
            int right = origin.X + canvas.Width + 12, left = origin.X - settings.Width - 12, x = left >= w.Left ? left : right + settings.Width <= w.Right ? right : w.Left + (w.Width - settings.Width) / 2;
            settings.Location = new Point(x, w.Top + Math.Max(0, (w.Height - settings.Height) / 3));
        }
        settings.TopMost = Cfg.TopMost; // 画面が狭くて重なるときも、設定を時計より手前に出す
        settings.Tab(tab);
        settings.Show();
        if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal; // しまわれていたら元に戻す
        settings.Activate();
    }

    public void StartTimer(int seconds)
    {
        Cfg.TimerSeconds = seconds;
        Timer.Reset();
        Timer.Toggle();
        Mode = Mode.Timer;
    }

    void AskTimer()
    {
        using (TimerForm f = new TimerForm(Cfg))
        {
            if (f.ShowDialog(this) != DialogResult.OK) return;
            Cfg.TimerSeconds = f.Seconds;
            Cfg.TimerSound = f.SoundKind;
            Timer.Reset();
            Mode = Mode.Timer;
            if (f.StartNow) Timer.Toggle();
            Cfg.Save();
        }
    }

    // ---- アラーム ----

    static readonly TimeSpan Late = TimeSpan.FromMinutes(10);

    // アプリが動いていない間に過ぎた1回だけのアラーム
    void MissedOnce()
    {
        foreach (AlarmItem a in Cfg.Alarms.Where(a => a.Enabled && a.Days == 0 && a.At <= checkedTo).ToList())
        {
            a.Enabled = false;
            Balloon("鳴らせなかったアラームがあります: " + a.At.ToString("M/d H:mm") + " " + a.Label);
        }
    }

    public void CheckAlarms(DateTime now)
    {
        if (now < checkedTo) { checkedTo = now; return; } // PCの時計が戻された
        foreach (AlarmItem a in Cfg.Alarms.ToList())
        {
            DateTime t = a.Next(checkedTo);
            if (t > now) continue;
            if (a.Days == 0) { a.Enabled = false; Cfg.Save(); if (settings != null && !settings.IsDisposed) settings.FillAlarms(); }
            Ring(t, now, a.Label.Length > 0 ? a.Label : "アラーム", a.Sound);
        }
        foreach (Pending p in snoozed.Where(p => p.At <= now).ToList()) { snoozed.Remove(p); Ring(p.At, now, p.Label, p.Sound); }
        if (Cfg.CalendarNotify >= 0)
            foreach (CalEvent e in Schedule.Where(e => !e.AllDay && e.Start > now && e.Start.AddMinutes(-Cfg.CalendarNotify) <= now || !e.AllDay && Cfg.CalendarNotify == 0 && e.Start <= now && e.Start > checkedTo).ToList())
                if (told.Add(e.Start.Ticks + e.Title))
                    Alert("予定  " + Clock(e.Start) + "～", e.Title + (e.Place.Length > 0 ? "\r\n場所: " + e.Place : ""), 2, true);
        checkedTo = now;
    }

    // スリープなどで大きく遅れたときは、音は鳴らさずに知らせる
    void Ring(DateTime t, DateTime now, string label, int sound)
    {
        if (now - t > Late) Balloon("鳴らせなかったアラームがあります: " + t.ToString("M/d H:mm") + " " + label);
        else Alert("アラーム  " + Clock(t), label, sound, false);
    }

    void Balloon(string text) { if (Linux.On) Linux.Notify(App, text); else tray.ShowBalloonTip(10000, App, text, ToolTipIcon.Info); }

    // once = true は音を1回だけ鳴らす(予定のお知らせ)
    public AlertForm Alert(string head, string text, int sound, bool once)
    {
        AlertForm f = new AlertForm(head, text, alerts.Count);
        alerts.Add(f);
        f.Snoozed += delegate { snoozed.Add(new Pending { At = DateTime.Now.AddMinutes(5), Label = text, Sound = sound }); };
        f.FormClosed += delegate { alerts.Remove(f); if (alerts.Count == 0) Sound.Stop(); f.Dispose(); };
        f.Show();
        try { Sound.Play(sound, Cfg.Volume, !once); }
        catch (Exception) { } // 音を出せないPCでも画面の知らせは出す
        return f;
    }

    // ---- カレンダー ----

    List<CalSource> sources = new List<CalSource>();
    bool readAgain;

    // 設定にあるカレンダーと一覧を合わせる。前からあるものは、読めた予定と待ち時間を引き継ぐ
    void SyncSources()
    {
        List<CalSource> now = new List<CalSource>();
        foreach (Feed f in Cfg.Feeds)
        {
            Feed x = f;
            now.Add(new CalSource
            {
                Key = f.Secret, Name = f.Name,
                Fetch = () => ICal.Read(ICal.Fetch(x.Url()), DateTime.Today, DateTime.Today.AddDays(8))
            });
            now[now.Count - 1].Cache = delegate(out DateTime read)
            {
                string t = ICal.Cached(x.Url(), out read);
                return t == null ? null : ICal.Read(t, DateTime.Today, DateTime.Today.AddDays(8));
            };
        }
        GoogleAccount google = Cfg.Google;
        if (google != null) foreach (GoogleCalendar c in google.Calendars)
        {
            string id = c.Id;
            now.Add(new CalSource { Key = "google:" + id, Name = c.Name, Fetch = () => Google.Events(Feed.Open(google.Secret), id, DateTime.Today, DateTime.Today.AddDays(8)) });
        }
        for (int i = 0; i < now.Count; i++)
        {
            CalSource old = sources.FirstOrDefault(s => s.Key == now[i].Key);
            if (old == null) continue;
            old.Name = now[i].Name;
            old.Fetch = now[i].Fetch;
            now[i] = old;
        }
        sources = now;
    }

    public void ReadCalendar(bool manual = false)
    {
        if (reading) { readAgain = true; return; }
        SyncSources();
        DateTime start = DateTime.Now;
        List<CalSource> due = sources.Where(s => s.Due(start, manual)).ToList();
        if (due.Count == 0) { ShowCalendar(); return; }
        reading = true;
        List<Action> results = new List<Action>(); // 結果は画面のスレッドで入れる
        Background(delegate
        {
            foreach (CalSource s in due)
            {
                CalSource x = s;
                try
                {
                    if (x.Events == null && x.Cache != null)
                    {
                        DateTime read;
                        List<CalEvent> kept = x.Cache(out read);
                        if (kept != null)
                        {
                            results.Add(delegate { x.Restored(kept, read); });
                            if (!manual && DateTime.Now - read < CalSource.Every) continue; // 起動し直しただけなら、読みに行かない
                        }
                    }
                    List<CalEvent> e = x.Fetch();
                    results.Add(delegate { x.Done(DateTime.Now, e, null); });
                }
                catch (Exception e) { results.Add(delegate { x.Done(DateTime.Now, null, e); }); }
            }
        }, delegate
        {
            reading = false;
            foreach (Action a in results) a();
            ShowCalendar();
            if (readAgain) { readAgain = false; ReadCalendar(); } // 読んでいる間に選び直された
        });
    }

    // 読めた予定をまとめて表示に使う。読めなかったカレンダーは、前に読めた予定を使う
    void ShowCalendar()
    {
        List<CalSource> read = sources.Where(s => s.Events != null).ToList();
        Schedule = ICal.Sort(read.SelectMany(s => s.Events).GroupBy(x => x.Start.Ticks + "|" + x.End.Ticks + "|" + x.Title).Select(x => x.First())); // 複数のカレンダーにある同じ予定は1つにまとめる
        CalendarRead = read.Count == 0 ? DateTime.MinValue : read.Min(s => s.Read);
        CalendarStatus = string.Join("\r\n", sources.Where(s => s.Error.Length > 0).Select(s => s.Name + ": " + s.Error));
        nextCalendar = sources.Count == 0 ? DateTime.MaxValue : sources.Min(s => s.Next);
        dirty = true;
        if (settings != null && !settings.IsDisposed) settings.ShowCalendarStatus();
    }

    public void FeedsChanged()
    {
        Cfg.Save();
        SyncSources();
        try { ICal.Keep(Cfg.Feeds.Select(f => f.Url())); }
        catch (Exception) { } // 控えの掃除は、できなくても困らない
        ShowCalendar();
        if (Cfg.HasCalendar) ReadCalendar();
    }

    // ---- 更新 ----

    // 使っている最中には更新で再起動しない
    bool Idle(DateTime now)
    {
        return Timer.Elapsed == TimeSpan.Zero && Watch.Elapsed == TimeSpan.Zero && alerts.Count == 0 && snoozed.Count == 0 && (settings == null || settings.IsDisposed || !settings.Visible)
            && !hover && OwnedForms.Length == 0 && !Cfg.Alarms.Any(a => a.Next(now) < now.AddMinutes(5));
    }

    IWin32Window Owner2 { get { return settings != null && !settings.IsDisposed ? settings : null; } }

    // manual = false のときは、つながらなくても何も表示しない
    public void CheckUpdate(bool manual)
    {
        if (checking) return;
        checking = true;
        nextUpdate = DateTime.Now.AddHours(6);
        ReleaseInfo r = null;
        Background(delegate { r = Updater.Latest(); }, delegate(Exception e)
        {
            checking = false;
            if (e != null) { if (manual) MessageBox.Show(Owner2, "更新を確認できませんでした。インターネットへの接続を確認し、時間をおいてもう一度お試しください。\r\n" + e.Message, App); return; }
            if (r.Version <= Updater.Current) { if (manual) MessageBox.Show(Owner2, "最新版です(v" + Updater.Current + ")。", App); return; }
            if (manual)
            {
                if (MessageBox.Show(Owner2, "新しい版 v" + r.Version + " があります(現在 v" + Updater.Current + ")。\r\n今すぐ更新しますか。設定は残ります。", App, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Install(r, false);
                return;
            }
            // 自動更新に一度失敗した版は、繰り返さずに知らせるだけにする
            if (Cfg.TriedVersion == r.Version.ToString()) { Balloon("新しい版 v" + r.Version + " があります。設定の「更新・情報」から更新できます。"); nextUpdate = DateTime.Now.AddDays(1); return; }
            if (!Idle(DateTime.Now)) { nextUpdate = DateTime.Now.AddMinutes(10); return; }
            Install(r, true);
        });
    }

    void Install(ReleaseInfo r, bool quiet)
    {
        checking = true;
        string file = null;
        Background(delegate { file = Updater.Download(r); }, delegate(Exception e)
        {
            checking = false;
            if (e == null && quiet && !Idle(DateTime.Now)) { nextUpdate = DateTime.Now.AddMinutes(10); return; }
            try
            {
                if (e != null) throw e;
                Cfg.TriedVersion = r.Version.ToString();
                Cfg.Save();
                Updater.Install(file, quiet).Dispose();
                Quit();
            }
            catch (Exception x)
            {
                if (!quiet) MessageBox.Show(Owner2, "更新できませんでした。今の版はそのまま使えます。\r\n" + x.Message, App, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        });
    }
}

public static class Program
{
    [STAThread]
    public static void Main(string[] a)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (Linux.On)
        {
            Linux.Colors();
            Linux.Certificates();
            if (!Linux.First(a.Contains("--wait"))) return;
            using (Gadget g = new Gadget(Config.Load())) { g.Show(); Application.Run(); }
            return;
        }
        bool first;
        using (Mutex m = new Mutex(false, "WatchApp", out first))
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "WatchApp.Show"))
        {
            if (!first) { show.Set(); return; } // 二重に起動したときは、動いている時計を手前に出す
            Gadget f = new Gadget(Config.Load());
            RegisteredWaitHandle w = ThreadPool.RegisterWaitForSingleObject(show, delegate
            {
                try { f.BeginInvoke((Action)f.Open); }
                catch (InvalidOperationException) { } // 起動直後か終了中
            }, null, -1, false);
            Application.Run(f);
            w.Unregister(null);
        }
    }
}
